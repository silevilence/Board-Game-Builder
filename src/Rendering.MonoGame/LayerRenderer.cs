using System.Buffers;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SkiaSharp;
using Matrix4 = System.Numerics.Matrix4x4;

namespace BoardGame.Rendering;

// Compiled into each MonoGame backend so neither backend leaks its device types to games.
internal sealed class LayerRenderer(GraphicsDevice device, SpriteBatch batch, bool supportsBgra = false) : IDisposable
{
    private readonly SKTypeface regular = SKTypeface.FromFamilyName("Microsoft YaHei UI", SKFontStyle.Normal);
    private readonly SKTypeface bold = SKTypeface.FromFamilyName("Microsoft YaHei UI", SKFontStyle.Bold);
    private readonly SvgPictures pictures = new();
    private readonly LayerFonts fonts = new();
    private readonly BasicEffect effect = new(device) { LightingEnabled = true, PreferPerPixelLighting = false };
    private readonly Dictionary<(CanvasTexture Image, bool Mipmaps), Surface> images = [];
    private readonly Dictionary<MeshPart, VertexBuffer> geometry = [];
    private readonly HashSet<(CanvasTexture Image, bool Mipmaps)> usedImages = [];
    private readonly HashSet<MeshPart> usedGeometry = [];
    private Surface? spare;
    // Use the platform layout only when the backend supports the matching texture format.
    // Mip generation averages each channel independently, including premultiplied alpha.
    private readonly SurfaceFormat format = supportsBgra && SKImageInfo.PlatformColorType == SKColorType.Bgra8888
        ? SurfaceFormat.Bgra32 : SurfaceFormat.Color;

    // Retain only active resources and one upload buffer for animated layers. Do not replace
    // a texture until the previous batch referencing it has been flushed.
    private sealed class Surface(GraphicsDevice device, int width, int height, bool mipmaps, SurfaceFormat format) : IDisposable
    {
        public readonly Texture2D Texture = new(device, width, height, mipmaps, format);
        public void Upload(CanvasTexture source, SKTypeface regular, SKTypeface bold, SvgPictures pictures, LayerFonts fonts)
        {
            // A scene can contain many large textures. Retain only the GPU copy between frames.
            int length = checked(width * height * 4);
            byte[] pixels = ArrayPool<byte>.Shared.Rent(length);
            try
            {
                var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                try
                {
                    var color = Texture.Format == SurfaceFormat.Bgra32 ? SKColorType.Bgra8888 : SKColorType.Rgba8888;
                    var info = new SKImageInfo(width, height, color, SKAlphaType.Premul);
                    using var surface = SKSurface.Create(info, pin.AddrOfPinnedObject(), info.RowBytes)
                        ?? throw new InvalidOperationException("Could not create the raster surface");
                    fonts.Select(source);
                    using var vector = new VectorCanvas(surface.Canvas, regular, bold, pictures, fonts);
                    surface.Canvas.Clear(SKColors.Transparent);
                    source.Paint(vector);
                }
                finally { pin.Free(); }
                Texture.SetData(0, null, pixels, 0, length);
                MipLevels(pixels);
            }
            finally { ArrayPool<byte>.Shared.Return(pixels); }
        }

        private void MipLevels(byte[] pixels)
        {
            // Premultiplied colour avoids dark halos around transparent details at grazing angles.
            int w = width, h = height;
            for (int level = 1; level < Texture.LevelCount; level++)
            {
                int nextWidth = Math.Max(1, w / 2), nextHeight = Math.Max(1, h / 2);
                for (int y = 0; y < nextHeight; y++)
                for (int x = 0; x < nextWidth; x++)
                {
                    int a = (2 * y * w + 2 * x) * 4;
                    int b = a + (w > 1 ? 4 : 0);
                    int dy = h > 1 ? w * 4 : 0;
                    int dst = (y * nextWidth + x) * 4;
                    for (int i = 0; i < 4; i++)
                        pixels[dst + i] = (byte)((pixels[a + i] + pixels[b + i] + pixels[a + dy + i] + pixels[b + dy + i] + 2) / 4);
                }
                w = nextWidth;
                h = nextHeight;
                Texture.SetData(level, null, pixels, 0, w * h * 4);
            }
        }

        public void Dispose() => Texture.Dispose();
    }

    private Texture2D Texture(CanvasTexture source, bool mipmaps = false)
    {
        var key = (source, mipmaps);
        usedImages.Add(key);
        if (images.TryGetValue(key, out var cached)) return cached.Texture;
        Surface surface;
        if (!mipmaps && spare != null && spare.Texture.Width == source.Width && spare.Texture.Height == source.Height)
        {
            surface = spare;
            spare = null;
        }
        else surface = new(device, source.Width, source.Height, mipmaps, format);
        try { surface.Upload(source, regular, bold, pictures, fonts); }
        catch { surface.Dispose(); throw; }
        images.Add(key, surface);
        return surface.Texture;
    }

    private VertexBuffer Buffer(MeshPart part)
    {
        usedGeometry.Add(part);
        if (geometry.TryGetValue(part, out var buffer)) return buffer;
        var vertices = new VertexPositionNormalTexture[part.Vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            var v = part.Vertices.Span[i];
            vertices[i] = new(new(v.Position.X, v.Position.Y, v.Position.Z),
                new(v.Normal.X, v.Normal.Y, v.Normal.Z), new(v.Uv.X, v.Uv.Y));
        }
        buffer = new(device, VertexPositionNormalTexture.VertexDeclaration, vertices.Length, BufferUsage.WriteOnly);
        try { buffer.SetData(vertices); }
        catch { buffer.Dispose(); throw; }
        geometry.Add(part, buffer);
        return buffer;
    }

    public void EndFrame()
    {
        foreach (var key in images.Keys.Where(key => !usedImages.Contains(key)).ToArray())
        {
            if (key.Mipmaps) images[key].Dispose();
            else
            {
                spare?.Dispose();
                spare = images[key];
            }
            images.Remove(key);
        }
        foreach (var key in geometry.Keys.Where(key => !usedGeometry.Contains(key)).ToArray())
        {
            geometry[key].Dispose();
            geometry.Remove(key);
        }
        usedImages.Clear();
        usedGeometry.Clear();
    }

    private static Matrix Convert(Matrix4 m) => new(
        m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24,
        m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);

    public void Layer(DrawRect rect, CanvasTexture image, Matrix transform)
    {
        var texture = Texture(image);
        batch.End();
        try
        {
            batch.Begin(blendState: BlendState.AlphaBlend, transformMatrix: transform);
            try { batch.Draw(texture, new Rectangle(rect.X, rect.Y, rect.Width, rect.Height), Color.White); }
            finally { batch.End(); }
        }
        finally { batch.Begin(blendState: BlendState.NonPremultiplied, transformMatrix: transform); }
    }

    public void Scene(DrawRect rect, MeshScene scene, Matrix transform)
    {
        var old = device.Viewport;
        int X(int value) => (int)MathF.Round(value * transform.M11 + transform.M41);
        int Y(int value) => (int)MathF.Round(value * transform.M22 + transform.M42);
        int x = X(rect.X), y = Y(rect.Y), w = X(rect.Right) - x, h = Y(rect.Bottom) - y;
        if (w <= 0 || h <= 0) return;
        int left = Math.Max(0, x), top = Math.Max(0, y);
        int right = Math.Min(old.Width, x + w), bottom = Math.Min(old.Height, y + h);
        if (right <= left || bottom <= top) return;

        batch.End();
        try
        {
            device.Viewport = new(left, top, right - left, bottom - top);
            device.DepthStencilState = DepthStencilState.Default;
            device.Clear(ClearOptions.DepthBuffer, Color.Transparent, 1, 0);
            device.RasterizerState = RasterizerState.CullNone;
            device.BlendState = BlendState.AlphaBlend;
            device.SamplerStates[0] = SamplerState.LinearClamp;
            effect.World = Convert(scene.World);
            effect.View = Convert(scene.View);
            // Cropping a panned viewport must not change the apparent size of its content.
            effect.Projection = Convert(scene.Projection)
                * Matrix.CreateScale((float)w / (right - left), (float)h / (bottom - top), 1)
                * Matrix.CreateTranslation((2f * (x - left) + w) / (right - left) - 1,
                    1 - (2f * (y - top) + h) / (bottom - top), 0);
            var ambient = Math.Clamp(scene.Ambient, 0, 1);
            var light = scene.LightDirection;
            effect.AmbientLightColor = new(ambient);
            effect.DirectionalLight0.Enabled = true;
            effect.DirectionalLight0.Direction = light.LengthSquared() > 0
                ? Vector3.Normalize(new(light.X, light.Y, light.Z)) : Vector3.Forward;
            effect.DirectionalLight0.DiffuseColor = new(1.07f - ambient);
            effect.DirectionalLight0.SpecularColor = Vector3.One;
            effect.DirectionalLight1.Enabled = false;
            effect.DirectionalLight2.Enabled = false;
            foreach (var part in scene.Parts)
            {
                var buffer = Buffer(part);
                var color = part.Color;
                effect.DiffuseColor = new Vector3(color.R, color.G, color.B) / 255f;
                effect.Alpha = color.A / 255f;
                effect.SpecularColor = new(part.Gloss);
                effect.SpecularPower = 24;
                effect.TextureEnabled = part.Texture != null;
                effect.Texture = part.Texture == null ? null : Texture(part.Texture, true);
                device.DepthStencilState = color.A == 255 ? DepthStencilState.Default : DepthStencilState.DepthRead;
                device.SetVertexBuffer(buffer);
                foreach (var pass in effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    device.DrawPrimitives(PrimitiveType.TriangleList, 0, buffer.VertexCount / 3);
                }
            }
        }
        finally
        {
            device.SetVertexBuffer(null);
            device.Viewport = old;
            batch.Begin(blendState: BlendState.NonPremultiplied, transformMatrix: transform);
        }
    }

    public void Dispose()
    {
        foreach (var image in images.Values) image.Dispose();
        foreach (var buffer in geometry.Values) buffer.Dispose();
        spare?.Dispose();
        effect.Dispose();
        fonts.Dispose();
        pictures.Dispose();
        regular.Dispose();
        bold.Dispose();
    }
}

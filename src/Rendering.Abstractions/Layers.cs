using System.Numerics;

namespace BoardGame.Rendering;

/// <summary>Optional device capability. Like IDraw2D, only valid inside the render callback.</summary>
public interface IDrawLayers
{
    void Layer(DrawRect destination, CanvasTexture image);
    void Scene(DrawRect destination, MeshScene scene);
}

/// <summary>Immutable, device-independent drawing. Reuse the same instance while unchanged.
/// A device can replay Paint after recreation. Paint must not mutate application state.</summary>
public sealed class CanvasTexture(int width, int height, Action<IVectorCanvas> paint)
{
    public int Width { get; } = width is > 0 and <= 4096 ? width : throw new ArgumentOutOfRangeException(nameof(width));
    public int Height { get; } = height is > 0 and <= 4096 ? height : throw new ArgumentOutOfRangeException(nameof(height));
    public Action<IVectorCanvas> Paint { get; } = paint ?? throw new ArgumentNullException(nameof(paint));
    /// <summary>Optional package typefaces used for Measure and Text, including fallback from SystemFamily.</summary>
    public CanvasFont? Font { get; init; }
    /// <summary>Prefer this locally installed family when it covers the entire text run.</summary>
    public string? SystemFamily { get; init; }
}

/// <summary>Owned, immutable font data. Share one instance across textures. No platform or path references.</summary>
public sealed class CanvasFont
{
    private readonly byte[] regular;
    private readonly byte[] bold;
    public ReadOnlySpan<byte> Regular => regular;
    public ReadOnlySpan<byte> Bold => bold;

    public CanvasFont(ReadOnlySpan<byte> regular, ReadOnlySpan<byte> bold = default)
    {
        const int limit = 32 * 1024 * 1024;
        if (regular.Length is 0 or > limit) throw new ArgumentOutOfRangeException(nameof(regular));
        if (bold.Length > limit) throw new ArgumentOutOfRangeException(nameof(bold));
        this.regular = regular.ToArray();
        this.bold = bold.ToArray();
    }
}

public enum TextAnchor { Left, Center, Right }

/// <summary>Typeface selection for one text run. A null font uses the device default.</summary>
public readonly record struct CanvasTextStyle(CanvasFont? Font, string? SystemFamily = null);

/// <summary>Optional per-run override of the texture font. Does not change subsequent drawing.</summary>
public interface ICanvasTextRuns
{
    float Measure(CanvasTextStyle style, string text, float size, bool bold = false);
    void Text(CanvasTextStyle style, string text, float x, float y, float size, DrawColor color,
        TextAnchor align = TextAnchor.Left, bool bold = false, float maxWidth = float.PositiveInfinity);
}

/// <summary>Valid only during CanvasTexture.Paint on the graphics thread.
/// Pixel coordinates, y down. Stroke 0 means fill. Text is aligned to the top of the line.</summary>
public interface IVectorCanvas
{
    void Save();
    void Restore();
    void Clip(float x, float y, float width, float height);
    void Translate(float x, float y);
    void Rotate(float degrees);
    void Scale(float x, float y);
    void Rect(float x, float y, float width, float height, DrawColor color, float radius = 0, float stroke = 0);
    void Oval(float x, float y, float width, float height, DrawColor color, float stroke = 0);
    void Line(float x1, float y1, float x2, float y2, DrawColor color, float stroke = 1);
    void Polygon(ReadOnlySpan<DrawPoint> points, DrawColor color, float stroke = 0);
    float Measure(string text, float size, bool bold = false);
    void Text(string text, float x, float y, float size, DrawColor color,
        TextAnchor align = TextAnchor.Left, bool bold = false, float maxWidth = float.PositiveInfinity);
    /// <summary>Raster image or static SVG with simple paths, shapes and text. No external references.
    /// Set contain to fit the original aspect ratio within the destination.</summary>
    void Image(ReadOnlySpan<byte> encoded, float x, float y, float width, float height, bool contain = false);
}

public readonly record struct MeshVertex(Vector3 Position, Vector3 Normal, Vector2 Uv);

/// <summary>Triangle list in object space. Vertices, UVs and texture remain fixed across poses.</summary>
public sealed class MeshPart
{
    public ReadOnlyMemory<MeshVertex> Vertices { get; }
    public CanvasTexture? Texture { get; }
    public DrawColor Color { get; }
    public float Gloss { get; }
    public MeshPart(ReadOnlySpan<MeshVertex> triangles, DrawColor color, CanvasTexture? texture = null, float gloss = 0)
    {
        if (triangles.Length is 0 or > 196605 || triangles.Length % 3 != 0)
            throw new ArgumentException("Expected a triangle list with 1..65535 faces", nameof(triangles));
        Vertices = triangles.ToArray();
        Color = color;
        Texture = texture;
        Gloss = Math.Clamp(gloss, 0, 1);
    }
}

/// <summary>Row-vector transforms. Projection maps the scene into the destination viewport.
/// Draw opaque parts first, then translucent parts in back-to-front order.</summary>
public sealed record MeshScene(IReadOnlyList<MeshPart> Parts, Matrix4x4 World, Matrix4x4 View,
    Matrix4x4 Projection, Vector3 LightDirection, float Ambient = .5f);

using System.Numerics;
using System.Runtime.InteropServices;
using BoardGame.Rendering;
using SkiaSharp;

// Run on both real devices. No game or board-specific content is involved.
internal sealed class LayerChecks
{
    private readonly CanvasTexture layer;
    private readonly CanvasTexture tint = new(31, 15, c =>
    {
        c.Rect(0, 0, 15, 15, new(12, 60, 240, 128));
        c.Rect(15, 0, 16, 15, new(204, 34, 12, 64));
    });
    private readonly MeshScene scene;
    private IVectorCanvas? canvas;
    private IDrawLayers? lease;
    private int paints;
    private int frames;
    private long repeatedIconBytes;

    private readonly CanvasTexture[] fontLayers;

    public LayerChecks(ReadOnlyMemory<byte> data)
    {
        var face = new CanvasFont(data.Span);
        using var encoded = SKData.CreateCopy(data.Span);
        using var bundled = SKTypeface.FromData(encoded);
        using var installed = SKFontManager.Default.MatchFamily("Arial", SKFontStyle.Normal);
        const string mixed = "A 窗口测试";
        const string letters = "WAia1mm";
        using var expected = new SKFont(bundled, 22) { Edging = SKFontEdging.Antialias, Subpixel = true };
        var bundledMixed = expected.MeasureText(mixed);
        var bundledLatin = expected.MeasureText(letters);
        expected.Typeface = installed ?? bundled;
        var localLatin = expected.MeasureText(letters);
        var localMixed = expected.ContainsGlyphs(mixed.AsSpan()) ? expected.MeasureText(mixed) : bundledMixed;
        var overrides = Enumerable.Range(0, 5).Select(_ => new CanvasFont(data.Span)).ToArray();
        CanvasTexture Test(string? family, float latin, float chinese) => new(90, 24, c =>
        {
            if (Math.Abs(c.Measure(letters, 22) - latin) > .01f || Math.Abs(c.Measure(mixed, 22) - chinese) > .01f)
                throw new Exception($"Unexpected canvas typeface for {family ?? "content"}");
            var runs = c as ICanvasTextRuns ?? throw new Exception("Text run overrides missing");
            foreach (var item in overrides)
            {
                var style = new CanvasTextStyle(item, "Arial");
                if (Math.Abs(runs.Measure(style, letters, 22) - localLatin) > .01f ||
                    Math.Abs(runs.Measure(style, mixed, 22) - localMixed) > .01f ||
                    Math.Abs(runs.Measure(new CanvasTextStyle(item), letters, 22, true) - bundledLatin) > .01f)
                    throw new Exception("Mixed font runs do not respect fallback");
                runs.Text(style, letters, 0, 0, 22, DrawColor.White, maxWidth: 88);
            }
            try { runs.Measure(new CanvasTextStyle(new CanvasFont([1, 2, 3])), letters, 22); throw new Exception("Invalid font accepted"); }
            catch (InvalidDataException) { }
            if (Math.Abs(c.Measure(letters, 22) - latin) > .01f)
                throw new Exception("Text run changed the texture default");
            c.Text(mixed, 0, 0, 22, DrawColor.White, maxWidth: 88);
        }) { Font = face, SystemFamily = family };
        fontLayers = [Test(null,bundledLatin,bundledMixed),Test("Arial",localLatin,localMixed),
            Test("MissingFamily-X1975",bundledLatin,bundledMixed),Test(null,bundledLatin,bundledMixed)];
        layer = new(64, 64, c =>
        {
            canvas = c;
            paints++;
            c.Save();
            c.Clip(0, 0, 32, 64);
            c.Rect(0, 0, 64, 64, new(228, 30, 40));
            c.Restore();
            c.Oval(40, 16, 16, 16, DrawColor.White);
            c.Image("""<svg viewBox="0 0 20 10"><path d="M0 0H20V10H0Z" fill="#ffde12"/></svg>"""u8, 44, 0, 20, 16, contain: true);
            CheckIcons(c);
            c.Text("A", 48, 36, 11, DrawColor.White, TextAnchor.Center);
            if (c.Measure("A", 11) <= 0) throw new Exception("Missing font metrics");
        });
        MeshPart Triangle(float z, DrawColor color, CanvasTexture? texture = null) => new(
        [
            new(new(-1, -1, z), Vector3.UnitZ, new(0, 1)),
            new(new(0, 1, z), Vector3.UnitZ, new(.5f, 0)),
            new(new(1, -1, z), Vector3.UnitZ, new(1, 1))
        ], color, texture);
        var green = new CanvasTexture(32, 32, c => c.Rect(0, 0, 32, 32, new(150, 225, 12)));
        // Submit the far triangle last. With no depth attachment the centre would be blue.
        scene = new([Triangle(.2f, DrawColor.White, green), Triangle(.8f, new(0, 0, 255))],
            Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity, -Vector3.UnitZ, 1);
    }
    private void CheckIcons(IVectorCanvas c)
    {
        byte[] bytes = """<svg viewBox="5 5 40 20"><path d="M5 5H45V25H5Z" fill="#00ff00"/></svg>"""u8.ToArray();
        c.Image(bytes, 32, 48, 15, 15, contain: true);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i=0;i<160;i++) c.Image(bytes, 32, 48, 15, 15, contain: true);
        repeatedIconBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        // Reuse and mutate the caller's byte buffer. Both images must retain their colours.
        "#0000ff"u8.CopyTo(bytes.AsSpan(bytes.AsSpan().IndexOf("#00ff00"u8)));
        c.Image(bytes, 48, 48, 15, 15);
        // Exercise eviction and the failure path on a real device.
        for (int i=0;i<80;i++)
            c.Image(System.Text.Encoding.UTF8.GetBytes($"<svg width='2' height='2'><circle cx='1' cy='1' r='1' fill='#{i:x6}'/></svg>"),0,0,2,2);
        for (int i=0;i<2;i++)
        {
            try { c.Image("<svg width='1' height='1'><unsupported/></svg>"u8,0,0,4,4); throw new Exception("Invalid SVG accepted"); }
            catch (InvalidDataException) { }
        }
        c.Image(bytes, 48, 48, 15, 15);
    }

    public void Draw(IDraw2D drawing)
    {
        frames++;
        lease = drawing as IDrawLayers ?? throw new Exception("Layer capability missing");
        for (int i=0; i<fontLayers.Length; i++) lease.Layer(new(215,180+24*i,90,24),fontLayers[i]);
        lease.Layer(new(20, 220, 64, 64), layer);
        lease.Layer(new(20, 268, 31, 15), tint);
        lease.Scene(new(104, 220, 64, 64), scene);
        drawing.Box(new(185, 230, 20, 20), new(30, 70, 235));
    }

    public void Verify(PlatformViewport view, SKBitmap bitmap)
    {
        if (paints < 1 || paints >= frames) throw new Exception("Unchanged textures were not cached");
        if (repeatedIconBytes > 256*1024) throw new Exception($"Repeated small SVG allocated {repeatedIconBytes} bytes");
        SKColor At(int x, int y) => bitmap.GetPixel((int)(view.PanX + x * view.Zoom), (int)(view.PanY + y * view.Zoom));
        // Check an odd stride, both channel orders and alpha over an opaque red base.
        if (At(27, 275) is not { Red: >= 117 and <= 123, Green: >= 42 and <= 48, Blue: >= 137 and <= 143 }
            || At(44, 275) is not { Red: >= 219 and <= 225, Green: >= 28 and <= 34, Blue: >= 30 and <= 36 })
            throw new Exception($"Unexpected premultiplied layer colours: {At(27,275)} {At(44,275)}");
        if (At(30, 248) is not { Red: > 195, Green: < 70 } || At(59, 227).Red > 120 ||
            At(74, 228) is not { Red: > 200, Green: > 180, Blue: < 70 } || At(74, 221).Red > 120 ||
            At(59, 275) is not { Green: > 200, Blue: < 70 } || At(59, 269).Green > 150 ||
            At(76, 275) is not { Blue: > 190, Green: < 90 } ||
            At(136, 252) is not { Red: > 105, Green: > 175, Blue: < 70 } || At(195, 240).Blue < 185)
            throw new Exception($"Bad layer, clip, scene depth or sprite state: {At(30,248)} {At(59,227)} {At(136,252)} {At(195,240)}");
        try { canvas!.Rect(0, 0, 1, 1, DrawColor.Black); throw new Exception("Canvas escaped callback"); }
        catch (ObjectDisposedException) { }
        try { ((ICanvasTextRuns)canvas!).Measure(default, "A", 12); throw new Exception("Font run escaped callback"); }
        catch (ObjectDisposedException) { }
        try { lease!.Layer(new(0, 0, 1, 1), layer); throw new Exception("Layer lease escaped frame"); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("expired")) { }
    }

    public static void VerifyInput(PlatformViewport view, nint input)
    {
        var pos = new System.Drawing.Point(53, 73);
        if (!ClientToScreen(view.NativeHandle, ref pos)) throw new Exception("ClientToScreen failed");
        var zoom = view.Zoom;
        List<(string Kind, float X, float Y)> received = [];
        void Record(string kind, float x, float y) => received.Add((kind, x, y));
        view.Input += Record;
        // Unconfigured views retain host zoom and panning, with no secondary pointer delivered.
        SendMessage(input, 0x20A, 120 << 16, (pos.Y << 16) | (pos.X & 0xffff));
        if (view.Zoom <= zoom || received.Any(e => e.Kind.StartsWith("wheel")))
            throw new Exception("Default wheel routing failed");
        view.ChangeZoom(1 / 1.1f);
        var pan = (view.PanX, view.PanY);
        SendMessage(input, 0x204, 0, (73 << 16) | 53);
        SendMessage(input, 0x200, 0, (81 << 16) | 64);
        SendMessage(input, 0x205, 0, (81 << 16) | 64);
        if (view.PanX != pan.PanX + 11 || view.PanY != pan.PanY + 8 || received.Any(e => e.Kind == "right-down"))
            throw new Exception("Default secondary drag routing failed");
        received.Clear();
        zoom = view.Zoom;
        pan = (view.PanX, view.PanY);
        view.FixedCanvas = view.RouteWheelToView = true;
        view.UsesSecondaryPointer = (_, _) => true;
        SendMessage(input, 0x204, 0, (73 << 16) | 53);
        SendMessage(input, 0x200, 0, (41 << 16) | 76);
        SendMessage(input, 0x205, 0, (41 << 16) | 76);
        SendMessage(input, 0x20A, 120 << 16, (pos.Y << 16) | (pos.X & 0xffff));
        view.Input -= Record;
        view.FixedCanvas = view.RouteWheelToView = false;
        view.UsesSecondaryPointer = null;
        if (!received.Any(e => e.Kind == "right-down") || !received.Any(e => e.Kind == "right-up")
            || (view.PanX, view.PanY) != pan || !received.Any(e => e.Kind == "move")
            || !received.Any(e => e.Kind == "wheel-up" && Math.Abs(e.X * zoom + view.PanX - 53) < .01
                && Math.Abs(e.Y * zoom + view.PanY - 73) < .01) || view.Zoom != zoom)
            throw new Exception("Mouse routing changed the camera or lost canvas coordinates");
    }

    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd, ref System.Drawing.Point point);
    [DllImport("user32.dll")] private static extern nint SendMessage(nint hwnd, uint msg, nuint w, nint l);
}

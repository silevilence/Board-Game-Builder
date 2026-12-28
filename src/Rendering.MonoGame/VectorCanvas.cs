using SkiaSharp;

namespace BoardGame.Rendering;

/// <summary>Short-lived drawing context. Skia resources never cross a device/thread boundary.</summary>
internal sealed partial class VectorCanvas(SKCanvas target, SKTypeface regular, SKTypeface strong,
    SvgPictures? pictures = null, LayerFonts? faces = null) : IVectorCanvas, ICanvasTextRuns, IDisposable
{
    private readonly int thread = Environment.CurrentManagedThreadId;
    private bool disposed;
    private void Check()
    {
        if (Environment.CurrentManagedThreadId != thread)
            throw new InvalidOperationException("Canvas requires its graphics thread");
        ObjectDisposedException.ThrowIf(disposed, this);
    }
    private SKCanvas Canvas { get { Check(); return target; } }
    private readonly SKPaint paint = new() { IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
    private readonly SKFont font = new(regular, 16) { Edging = SKFontEdging.Antialias, Subpixel = true };

    private SKPaint Paint(DrawColor color, float stroke)
    {
        paint.Color = new(color.R, color.G, color.B, color.A);
        paint.Style = stroke > 0 ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
        paint.StrokeWidth = stroke;
        return paint;
    }

    public void Save() => Canvas.Save();
    public void Restore() => Canvas.Restore();
    public void Clip(float x, float y, float width, float height) => Canvas.ClipRect(SKRect.Create(x, y, width, height));
    public void Translate(float x, float y) => Canvas.Translate(x, y);
    public void Rotate(float degrees) => Canvas.RotateDegrees(degrees);
    public void Scale(float x, float y) => Canvas.Scale(x, y);
    public void Rect(float x, float y, float width, float height, DrawColor color, float radius = 0, float stroke = 0)
    {
        if (width <= 0 || height <= 0) return;
        if (radius <= 0) Canvas.DrawRect(x, y, width, height, Paint(color, stroke));
        else Canvas.DrawRoundRect(SKRect.Create(x, y, width, height), radius, radius, Paint(color, stroke));
    }

    public void Oval(float x, float y, float width, float height, DrawColor color, float stroke = 0) =>
        Canvas.DrawOval(SKRect.Create(x, y, width, height), Paint(color, stroke));

    public void Line(float x1, float y1, float x2, float y2, DrawColor color, float stroke = 1) =>
        Canvas.DrawLine(x1, y1, x2, y2, Paint(color, stroke));

    public void Polygon(ReadOnlySpan<DrawPoint> points, DrawColor color, float stroke = 0)
    {
        if (points.Length < 3) return;
        using var path = new SKPath();
        path.MoveTo(points[0].X, points[0].Y);
        foreach (var point in points[1..]) path.LineTo(point.X, point.Y);
        path.Close();
        Canvas.DrawPath(path, Paint(color, stroke));
    }

    public float Measure(string text, float size, bool bold = false) =>
        Measure(faces?.Default ?? default, text, size, bold);

    public float Measure(CanvasTextStyle style, string text, float size, bool bold = false)
    {
        Check();
        var fallback = faces?.Content(style, bold) ?? (bold ? strong : regular);
        var local = faces?.Installed(style, bold);
        font.Typeface = local ?? fallback;
        if (local != null && !font.ContainsGlyphs(text.AsSpan())) font.Typeface = fallback;
        font.Size = size;
        return font.MeasureText(text);
    }

    public void Text(string text, float x, float y, float size, DrawColor color,
        TextAnchor align = TextAnchor.Left, bool bold = false, float maxWidth = float.PositiveInfinity) =>
        Text(faces?.Default ?? default, text, x, y, size, color, align, bold, maxWidth);

    public void Text(CanvasTextStyle style, string text, float x, float y, float size, DrawColor color,
        TextAnchor align = TextAnchor.Left, bool bold = false, float maxWidth = float.PositiveInfinity)
    {
        Check();
        if (text.Length == 0 || maxWidth <= 0) return;
        var width = Measure(style, text, size, bold);
        var anchor = align switch { TextAnchor.Center => SKTextAlign.Center, TextAnchor.Right => SKTextAlign.Right, _ => SKTextAlign.Left };
        var metrics = font.Metrics;
        Canvas.Save();
        Canvas.Translate(x, y + (size - metrics.Ascent - metrics.Descent) * .5f);
        if (width > maxWidth) Canvas.Scale(maxWidth / width, 1);
        Canvas.DrawText(text, 0, 0, anchor, font, Paint(color, 0));
        Canvas.Restore();
    }

    private static SKRect Fit(SKRect rect, float w, float h, bool contain)
    {
        if (!contain) return rect;
        float scale = Math.Min(rect.Width / w, rect.Height / h);
        w *= scale;
        h *= scale;
        return SKRect.Create(rect.MidX - w / 2, rect.MidY - h / 2, w, h);
    }

    public void Image(ReadOnlySpan<byte> encoded, float x, float y, float width, float height, bool contain = false)
    {
        Check();
        if (width <= 0 || height <= 0) return;
        var dest = SKRect.Create(x, y, width, height);
        var header = encoded.StartsWith([ (byte)0xef, (byte)0xbb, (byte)0xbf ]) ? encoded[3..] : encoded;
        foreach (byte value in header)
        {
            if (value is 9 or 10 or 13 or 32) continue;
            if (value == '<') { DrawSvg(encoded, dest, contain); return; }
            break;
        }
        using var data = SKData.CreateCopy(encoded);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("Unknown encoded image format");
        if (codec.Info.Width is < 1 or > 8192 || codec.Info.Height is < 1 or > 8192)
            throw new InvalidDataException("Image dimensions must be in 1..8192");
        using var bitmap = SKBitmap.Decode(codec) ?? throw new InvalidDataException("Could not decode image");
        using var image = SKImage.FromBitmap(bitmap);
        Canvas.DrawImage(image, Fit(dest, bitmap.Width, bitmap.Height, contain), new SKSamplingOptions(SKFilterMode.Linear));
    }

    public void Dispose()
    {
        disposed = true;
        paint.Dispose();
        font.Dispose();
    }
}

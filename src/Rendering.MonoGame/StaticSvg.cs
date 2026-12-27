using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using SkiaSharp;

namespace BoardGame.Rendering;

internal sealed partial class VectorCanvas
{
    // A deliberately small, static vector subset for author-supplied icons and textures.
    // Never resolve references, load fonts from files or evaluate active content.
    private void DrawSvg(ReadOnlySpan<byte> encoded, SKRect dest, bool contain)
    {
        if (encoded.Length > 2_000_000) throw new InvalidDataException("SVG exceeds 2 MB");
        var cache = encoded.Length <= 4096 ? pictures : null;
        if (cache?.Find(encoded) is { } known)
        {
            var box = known.Bounds;
            using var restore = new SKAutoCanvasRestore(Canvas, true);
            PlaceSvg(dest, contain, box.Left, box.Top, box.Width, box.Height);
            Canvas.DrawPicture(known.Picture);
            return;
        }
        var data = encoded.ToArray();
        using var input = new MemoryStream(data);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2_000_000
        });
        var root = XElement.Load(reader);
        if (root.Name.LocalName != "svg") throw new InvalidDataException("Expected an SVG document");
        var bounds = ((string?)root.Attribute("viewBox"))?.Split([' ', ',', '\n', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);
        if (bounds is { Length: not 4 }) throw new InvalidDataException("Invalid SVG viewBox");
        float x = bounds == null ? 0 : Number(bounds[0]), y = bounds == null ? 0 : Number(bounds[1]);
        float w = bounds == null ? Get(root, "width") : Number(bounds[2]);
        float h = bounds == null ? Get(root, "height") : Number(bounds[3]);
        using var scope = new SKAutoCanvasRestore(Canvas, true);
        PlaceSvg(dest, contain, x, y, w, h);
        var region = SKRect.Create(x, y, w, h);
        if (cache == null || region.Width != w || region.Height != h || w > 4096 || h > 4096)
        {
            DrawElements(root);
            return;
        }

        using var recorder = new SKPictureRecorder();
        using (var recording = new VectorCanvas(recorder.BeginRecording(region), regular, strong))
            recording.DrawElements(root);
        var picture = recorder.EndRecording();
        try
        {
            Canvas.DrawPicture(picture);
            if (picture.ApproximateBytesUsed > 65536) return;
            cache.Add(new(data, region, picture));
            picture = null;
        }
        finally { picture?.Dispose(); }
    }

    private void PlaceSvg(SKRect dest, bool contain, float x, float y, float w, float h)
    {
        if (w <= 0 || h <= 0 || !float.IsFinite(dest.Width / w) || !float.IsFinite(dest.Height / h))
            throw new InvalidDataException("Invalid SVG dimensions");
        var targetRect = Fit(dest, w, h, contain);
        Canvas.ClipRect(targetRect);
        Canvas.Translate(targetRect.Left, targetRect.Top);
        Canvas.Scale(targetRect.Width / w, targetRect.Height / h);
        Canvas.Translate(-x, -y);
    }

    private void DrawElements(XElement root)
    {
        foreach (var element in root.Elements())
        {
            var name = element.Name.LocalName;
            if (name is "title" or "desc") continue;
            if (element.HasElements || element.Attribute("transform") != null || element.Attribute("style") != null)
                throw new InvalidDataException("Flatten SVG shapes and styles before importing");
            string fill = (string?)element.Attribute("fill") ?? "black";
            string stroke = (string?)element.Attribute("stroke") ?? "none";
            if (fill != "none" && name != "line") DrawElement(element, name, ColorOf(fill), 0);
            if (stroke != "none" && Get(element, "stroke-width", 1) is > 0 and var width)
                DrawElement(element, name, ColorOf(stroke), width);
        }
    }

    private void DrawElement(XElement e, string name, DrawColor color, float stroke)
    {
        float x = Get(e, "x"), y = Get(e, "y");
        switch (name)
        {
            case "rect":
                Rect(x, y, Get(e, "width"), Get(e, "height"), color, Get(e, "rx"), stroke);
                break;
            case "circle" or "ellipse":
                float rx = Get(e, "rx", Get(e, "r")), ry = Get(e, "ry", rx);
                Oval(Get(e, "cx") - rx, Get(e, "cy") - ry, rx * 2, ry * 2, color, stroke);
                break;
            case "line":
                Line(Get(e, "x1"), Get(e, "y1"), Get(e, "x2"), Get(e, "y2"), color, stroke);
                break;
            case "path":
                using (var path = SKPath.ParseSvgPathData((string?)e.Attribute("d") ?? ""))
                {
                    if (path == null) throw new InvalidDataException("Invalid SVG path");
                    Canvas.DrawPath(path, Paint(color, stroke));
                }
                break;
            case "text":
                font.Typeface = (string?)e.Attribute("font-weight") == "bold" ? strong : regular;
                font.Size = Get(e, "font-size", 16);
                var align = (string?)e.Attribute("text-anchor") switch
                {
                    "middle" => SKTextAlign.Center, "end" => SKTextAlign.Right, _ => SKTextAlign.Left
                };
                Canvas.DrawText(e.Value, x, y, align, font, Paint(color, stroke));
                break;
            default: throw new InvalidDataException($"Unsupported static SVG element {name}");
        }
    }

    private static float Get(XElement e, string key, float fallback = 0) =>
        e.Attribute(key) is { } value ? Number(value.Value) : fallback;
    private static float Number(string value)
    {
        if (value.EndsWith("px", StringComparison.Ordinal)) value = value[..^2];
        if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) || !float.IsFinite(number))
            throw new InvalidDataException("Expected a finite SVG coordinate");
        return number;
    }
    private static DrawColor ColorOf(string value)
    {
        if (value == "white") return DrawColor.White;
        if (value == "black") return DrawColor.Black;
        if (value.Length is not (4 or 7) || value[0] != '#' || !SKColor.TryParse(value, out var c))
            throw new InvalidDataException("Expected a solid SVG colour (#rgb or #rrggbb)");
        return new(c.Red, c.Green, c.Blue);
    }
}

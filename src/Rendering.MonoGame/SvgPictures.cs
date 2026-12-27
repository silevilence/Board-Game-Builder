using SkiaSharp;

namespace BoardGame.Rendering;

// Owned by one LayerRenderer on its graphics thread. Dynamic layers often include the
// same small icons. Retain the validated drawing, never the caller's mutable buffer.
internal sealed class SvgPictures : IDisposable
{
    internal sealed record Icon(byte[] Source, SKRect Bounds, SKPicture Picture);
    private readonly Icon?[] icons = new Icon?[64];
    private int cursor;

    public Icon? Find(ReadOnlySpan<byte> source)
    {
        foreach (var icon in icons)
        {
            if (icon == null) break;
            if (source.SequenceEqual(icon.Source)) return icon;
        }
        return null;
    }

    public void Add(Icon icon)
    {
        icons[cursor]?.Picture.Dispose();
        icons[cursor] = icon;
        cursor = (cursor + 1) % icons.Length;
    }

    public void Dispose()
    {
        foreach (var icon in icons) icon?.Picture.Dispose();
        Array.Clear(icons);
    }
}

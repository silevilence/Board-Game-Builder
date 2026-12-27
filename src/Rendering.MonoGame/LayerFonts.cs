using SkiaSharp;

namespace BoardGame.Rendering;

// Only the last package and system pair are retained per device. Plain graphics layers do not evict them.
internal sealed class LayerFonts : IDisposable
{
    private CanvasFont? cached;
    private string? family;
    private SKTypeface? regular, bold, local, strong;
    private bool useContent, useInstalled;

    public SKTypeface? Content(bool heavy) => useContent ? heavy ? bold ?? regular : regular : null;
    public SKTypeface? Installed(bool heavy) => useInstalled ? heavy ? strong ?? local : local : null;

    public void Select(CanvasTexture source)
    {
        useContent = source.Font != null;
        if (source.Font is {} font && !ReferenceEquals(cached, font))
        {
            var next = Decode(font.Regular);
            SKTypeface? other;
            try { other = font.Bold.IsEmpty ? null : Decode(font.Bold); }
            catch { next.Dispose(); throw; }
            regular?.Dispose();
            bold?.Dispose();
            regular = next;
            bold = other;
            cached = font;
        }
        var name = source.SystemFamily;
        useInstalled = !string.IsNullOrWhiteSpace(name) && name.Length <= 128 && !name.Any(char.IsControl);
        if (useInstalled && family != name)
        {
            var manager = SKFontManager.Default;
            var next = manager.MatchFamily(name, SKFontStyle.Normal);
            SKTypeface? other;
            try { other = next == null ? null : manager.MatchFamily(name, SKFontStyle.Bold); }
            catch { next?.Dispose(); throw; }
            local?.Dispose();
            strong?.Dispose();
            local = next;
            strong = other;
            family = name;
        }
    }

    private static SKTypeface Decode(ReadOnlySpan<byte> bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        return SKTypeface.FromData(data) ?? throw new InvalidDataException("Invalid canvas font data");
    }

    public void Dispose()
    {
        regular?.Dispose();
        bold?.Dispose();
        local?.Dispose();
        strong?.Dispose();
        cached = null;
    }
}

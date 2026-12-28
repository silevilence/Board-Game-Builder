using SkiaSharp;

namespace BoardGame.Rendering;

// Small per-device LRUs. Plain layers do not evict text resources. Keep package
// and family keys separate so different system preferences share one fallback.
internal sealed class LayerFonts : IDisposable
{
    private sealed record Pair(SKTypeface? Regular, SKTypeface? Bold) : IDisposable
    {
        public SKTypeface? Pick(bool heavy) => heavy ? Bold ?? Regular : Regular;
        public void Dispose()
        {
            Regular?.Dispose();
            Bold?.Dispose();
        }
    }

    private sealed class Cache<T>(Func<T,Pair> create) : IDisposable where T : class
    {
        private readonly List<(T Key, Pair Faces)> entries = new(4);

        public Pair Get(T key)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (!EqualityComparer<T>.Default.Equals(entry.Key, key)) continue;
                if (i != 0)
                {
                    entries.RemoveAt(i);
                    entries.Insert(0, entry);
                }
                return entry.Faces;
            }
            var pair = create(key);
            if (entries.Count == 4)
            {
                entries[^1].Faces.Dispose();
                entries.RemoveAt(3);
            }
            entries.Insert(0, (key, pair));
            return pair;
        }

        public void Dispose()
        {
            foreach (var entry in entries) entry.Faces.Dispose();
            entries.Clear();
        }
    }

    private readonly Cache<CanvasFont> packages = new(Load);
    private readonly Cache<string> families = new(Match);
    public CanvasTextStyle Default { get; private set; }

    public void Select(CanvasTexture source)
    {
        Default = new(source.Font, source.SystemFamily);
        // Validate the package as soon as the layer is uploaded, as for single-font layers.
        if (source.Font is {} font) packages.Get(font);
    }

    public SKTypeface? Content(CanvasTextStyle style, bool bold) =>
        style.Font is {} font ? packages.Get(font).Pick(bold) : null;

    public SKTypeface? Installed(CanvasTextStyle style, bool bold)
    {
        var name = style.SystemFamily;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl)) return null;
        return families.Get(name).Pick(bold);
    }

    private static Pair Load(CanvasFont font)
    {
        var regular = Decode(font.Regular);
        try { return new(regular, font.Bold.IsEmpty ? null : Decode(font.Bold)); }
        catch { regular.Dispose(); throw; }
    }

    private static Pair Match(string family)
    {
        var manager = SKFontManager.Default;
        var local = manager.MatchFamily(family, SKFontStyle.Normal);
        try { return new(local, local == null ? null : manager.MatchFamily(family, SKFontStyle.Bold)); }
        catch { local?.Dispose(); throw; }
    }

    private static SKTypeface Decode(ReadOnlySpan<byte> bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        return SKTypeface.FromData(data) ?? throw new InvalidDataException("Invalid canvas font data");
    }

    public void Dispose()
    {
        packages.Dispose();
        families.Dispose();
        Default = default;
    }
}

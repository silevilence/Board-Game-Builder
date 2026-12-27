using System.Text.Json;

namespace BoardGame.Authoring;

// Author-only top-level directories. No pattern expansion, path traversal or rule
// inheritance. Runtime content discovery and package limits remain independent.
internal sealed class ProjectExclusions
{
    public const string FileName = "author.exclude.json";
    public const int Limit = 16 * 1024;
    private readonly HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);

    public ProjectExclusions(byte[]? definition)
    {
        if (definition == null) return;
        if (definition.Length > Limit) throw new InvalidDataException(FileName + ": file too large");
        try
        {
            foreach (var name in JsonSerializer.Deserialize<string[]>(definition) ?? throw new InvalidDataException(FileName + ": expected a directory list"))
            {
                ProjectPaths.Validate(name);
                if (name.Contains('/') || !names.Add(name))
                    throw new InvalidDataException(FileName + ": expected unique root directory names, got " + name);
            }
        }
        catch (JsonException error) { throw new InvalidDataException(FileName + ": " + error.Message, error); }
    }

    public bool Contains(string path)
    {
        var end = path.IndexOf('/');
        return end > 0 && names.Contains(path[..end]);
    }

    public void Check(string path)
    {
        if (Contains(path)) throw new InvalidDataException("Excluded authoring directory: " + path);
    }
}

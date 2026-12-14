using System.Globalization;

namespace Hi3Helper.GF2.Core.Api;

public sealed record ResourceFile(string RelativePath, string Md5, long Size, Uri Url)
{
    public bool IsArchive => RelativePath.EndsWith(".gf", StringComparison.OrdinalIgnoreCase);
    public string IndexKey => "{0}/" + RelativePath;
}

public static class ResourceManifest
{
    public static IReadOnlyList<ResourceFile> Parse(string text, LauncherConfig config)
    {
        List<ResourceFile> result = [];
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (string line in text.TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] p = line.Split('#');
            if (p.Length is not (3 or 4) || !p[0].StartsWith("{0}/", StringComparison.Ordinal) || p[1].Length != 32
                || !p[1].All(Uri.IsHexDigit) || !long.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out long size))
                throw new InvalidDataException("Malformed resource manifest row.");
            string relative = p[0][4..];
            SafePaths.ValidateRelative(relative);
            if (!names.Add(relative)) throw new InvalidDataException("Duplicate manifest path.");
            string id = p.Length == 4 ? p[3] : config.ResourceId;
            if (!id.All(char.IsAsciiDigit) || id.Length == 0) throw new InvalidDataException("Invalid resource directory.");
            string extension = Path.GetExtension(relative);
            if (extension is not (".bundle" or ".json" or ".bin" or ".hash" or ".cfg" or ".gf"))
                throw new InvalidDataException("Unrecognized resource kind; review the launcher protocol first.");
            result.Add(new(relative, p[1].ToUpperInvariant(), size,
                Gf2Api.Https(config.ResourceBase.TrimEnd('/') + "/AssetBundles_Windows/" + id + "/" + relative)));
        }
        if (result.Count == 0) throw new InvalidDataException("Empty resource manifest.");
        return result;
    }
}

public static class SafePaths
{
    public static void ValidateRelative(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || path.Contains(':') || path.Contains('%') || path.Contains('?') || path.Contains('#')
            || path.Split('/').Any(x => x.Length == 0 || x is "." or ".." || x.EndsWith('.') || x.EndsWith(' ') || x.Any(c => c < 32 || "<>\"|*".Contains(c))))
            throw new InvalidDataException("Unsafe relative path: " + path);
        foreach (string part in path.Split('/'))
        {
            string stem = part.Split('.')[0].ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] is >= '0' and <= '9'))
                throw new InvalidDataException("Reserved Windows path.");
        }
    }

    public static string Resolve(string root, string relative)
    {
        ValidateRelative(relative);
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(fullRoot, relative));
        if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Path escapes root.");
        for (string? current = full; current != null; current = Path.GetDirectoryName(current))
        {
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Reparse points are not allowed in installation paths.");
        }
        return full;
    }
}

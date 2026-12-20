namespace Atlas.Core;

/// <summary>Portable, slash-separated, root-relative index keys. Check links separately at the point of use.</summary>
public static class RelativePath
{
    public static StringComparison Comparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    public static StringComparer Comparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static string Name(string key) => key[(key.LastIndexOf('/') + 1)..];
    public static string Parent(string key)
    {
        var i = key.LastIndexOf('/');
        return i < 0 ? "" : key[..i];
    }

    public static string Validate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 32000) throw new InvalidDataException("Invalid path.");
        var path = value.Replace('\\', '/');
        foreach (var part in path.Split('/')) ValidateName(part);
        return path;
    }

    public static string ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.EndsWith(' ') || name.EndsWith('.')
            || name.AsSpan().IndexOfAny("<>:\"/\\|?*") >= 0 || name.Any(char.IsControl))
            throw new InvalidDataException("Unsafe file name.");
        var stem = name.AsSpan();
        var dot = stem.IndexOf('.');
        if (dot >= 0) stem = stem[..dot];
        stem = stem.TrimEnd();
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) || stem.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase)
            || (stem.Length == 4 && "0123456789¹²³".Contains(stem[3]) &&
               (stem[..3].Equals("COM", StringComparison.OrdinalIgnoreCase) || stem[..3].Equals("LPT", StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException("Reserved file name.");
        return name;
    }

    public static bool Under(string path, string root, bool allowRoot = false)
    {
        var canonical = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var anchor = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (canonical.Equals(anchor, Comparison)) return allowRoot;
        return canonical.StartsWith(Path.EndsInDirectorySeparator(anchor) ? anchor : anchor + Path.DirectorySeparatorChar, Comparison);
    }

    public static string Resolve(string root, string relative)
    {
        var full = Path.GetFullPath(Validate(relative).Replace('/', Path.DirectorySeparatorChar), root);
        if (!Under(full, root)) throw new InvalidDataException("Path escaped the selected directory.");
        return full;
    }
}

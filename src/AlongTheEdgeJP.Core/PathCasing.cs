namespace AlongTheEdgeJP.Core;

/// <summary>
/// Restores the on-disk casing of a path (Steam stores e.g. "c:/program files (x86)/steam" in the registry).
/// Purely cosmetic; returns the input when anything goes wrong.
/// </summary>
public static class PathCasing
{
    public static string Normalize(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root))
            {
                return full;
            }

            var result = root.Length >= 2 && root[1] == ':' ? char.ToUpperInvariant(root[0]) + root[1..] : root;
            foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                // An element that matches no entry is kept as it is and the next ones are still matched: an 8.3 short name
                // (C:\Users\RUNNER~1 on GitHub Actions) is a valid folder, but enumeration only matches long names.
                var match = Directory.Exists(result)
                    ? Directory.EnumerateFileSystemEntries(result, part).FirstOrDefault()
                    : null;
                result = match ?? Path.Combine(result, part);
            }

            return result;
        }
        catch (Exception)
        {
            return path;
        }
    }
}

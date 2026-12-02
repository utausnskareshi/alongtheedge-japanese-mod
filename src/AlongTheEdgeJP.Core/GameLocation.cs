namespace AlongTheEdgeJP.Core;

/// <summary>An Along the Edge installation folder and the paths inside it that the patcher uses.</summary>
public sealed class GameLocation
{
    public GameLocation(string rootDirectory, string detectedBy, string? buildId = null)
    {
        RootDirectory = PathCasing.Normalize(Path.GetFullPath(rootDirectory));
        DetectedBy = detectedBy;
        BuildId = buildId;
    }

    /// <summary>Folder that contains Along-the-Edge.exe.</summary>
    public string RootDirectory { get; }

    /// <summary>Human readable description of how the folder was found (for logs).</summary>
    public string DetectedBy { get; }

    /// <summary>Steam build id from the app manifest, if known.</summary>
    public string? BuildId { get; }

    public string ExePath => Path.Combine(RootDirectory, GameConstants.ExeFileName);
    public string DataDirectory => Path.Combine(RootDirectory, GameConstants.DataDirectoryName);
    public string StreamingAssetsDirectory => Path.Combine(DataDirectory, "StreamingAssets");
    public string LocalesDirectory => Path.Combine(StreamingAssetsDirectory, "locales");
    public string FontsDirectory => Path.Combine(StreamingAssetsDirectory, "fonts");
    public string SourceStringsPath => Path.Combine(LocalesDirectory, GameConstants.SourceLocale, GameConstants.StringsFileName);
    public string SourceConfigPath => Path.Combine(LocalesDirectory, GameConstants.SourceLocale, GameConstants.LocaleConfigFileName);
    public string TargetLocaleDirectory => Path.Combine(LocalesDirectory, GameConstants.TargetLocale);
    public string TargetStringsPath => Path.Combine(TargetLocaleDirectory, GameConstants.StringsFileName);
    public string TargetConfigPath => Path.Combine(TargetLocaleDirectory, GameConstants.LocaleConfigFileName);
    public string ManifestPath => Path.Combine(TargetLocaleDirectory, GameConstants.ManifestFileName);

    /// <summary>
    /// The folders the patcher writes to or deletes from, outermost first. The game folder itself is not included:
    /// it may be a link (a moved Steam library), but nothing below it may be.
    /// </summary>
    internal IReadOnlyList<string> ManagedFolders =>
        new[] { DataDirectory, StreamingAssetsDirectory, LocalesDirectory, TargetLocaleDirectory, FontsDirectory };

    /// <summary>
    /// True when the folder contains the game executable and either the English text the patcher needs or this tool's
    /// manifest (so that a patched game whose English text went missing can still be restored).
    /// </summary>
    public static bool LooksLikeGame(string? rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
        {
            return false;
        }

        var probe = new GameLocation(rootDirectory, "probe");
        return File.Exists(probe.ExePath) && (File.Exists(probe.SourceStringsPath) || File.Exists(probe.ManifestPath));
    }

    /// <summary>Path relative to the game root with forward slashes (stable format for the manifest).</summary>
    public string ToRelative(string fullPath) =>
        Path.GetRelativePath(RootDirectory, fullPath).Replace('\\', '/');

    /// <summary>
    /// Resolves a manifest path back to a full path, refusing anything that would escape the
    /// folders the patcher is allowed to touch (protects against a tampered manifest).
    /// </summary>
    public string ResolveManagedPath(string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(RootDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!IsUnder(full, TargetLocaleDirectory) && !IsUnder(full, FontsDirectory))
        {
            throw new PatchException($"管理外のパスが記録されています: {relativePath}");
        }

        return full;
    }

    /// <summary>
    /// True for a file the manifest may list: a file directly in the ja-JP folder (other than the manifest itself), or a
    /// .ttf/.otf font directly in the fonts folder (the folder is shared with the game, so nothing else may be removed there).
    /// </summary>
    internal bool IsAllowedManifestFile(string fullPath)
    {
        var folder = Path.GetDirectoryName(fullPath);
        var name = Path.GetFileName(fullPath);
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        if (SamePath(folder, TargetLocaleDirectory))
        {
            return !name.Equals(GameConstants.ManifestFileName, StringComparison.OrdinalIgnoreCase);
        }

        return SamePath(folder, FontsDirectory) && IsFontFileName(name);
    }

    /// <summary>True for a bare .ttf/.otf file name (no folder part), as config.json and the fonts folder use.</summary>
    internal static bool IsFontFileName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name == Path.GetFileName(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && Path.GetFileNameWithoutExtension(name).Trim().Length > 0
        && (name.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".otf", StringComparison.OrdinalIgnoreCase));

    internal static bool SamePath(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b)
        && string.Equals(
            Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);

    private static bool IsUnder(string path, string directory)
    {
        var dir = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path.TrimEnd(Path.DirectorySeparatorChar), dir.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    }
}

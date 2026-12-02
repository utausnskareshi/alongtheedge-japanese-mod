using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AlongTheEdgeJP.Core.Strings;

namespace AlongTheEdgeJP.Core.Patching;

/// <summary>Record of what the patcher added, stored next to the added files.</summary>
public sealed class PatchManifest
{
    /// <summary>
    /// Format written by this version. Format 1 manifests written by earlier versions are read as they are
    /// (<see cref="InProgress"/> did not exist and is then false).
    /// </summary>
    public const int CurrentFormat = 1;

    public const string ToolName = "AlongTheEdgeJP";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public int Format { get; set; } = CurrentFormat;

    public string Tool { get; set; } = ToolName;

    public string Version { get; set; } = string.Empty;

    public string PayloadHash { get; set; } = string.Empty;

    public DateTimeOffset InstalledAt { get; set; }

    public string? GameBuildId { get; set; }

    /// <summary>SHA-256 of the user's en-US file when the patch was applied (detects game updates).</summary>
    public string SourceStringsSha256 { get; set; } = string.Empty;

    public int TranslatedEntries { get; set; }

    public int FilledFromSourceEntries { get; set; }

    /// <summary>
    /// True while the patcher is still writing the listed files: the manifest is written before the files, so an
    /// interrupted apply leaves a record of everything that may have been added.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool InProgress { get; set; }

    /// <summary>Files added by the patcher, relative to the game folder.</summary>
    public List<ManifestFile> Files { get; set; } = new();

    /// <summary>Folders created by the patcher, relative to the game folder (removed when empty).</summary>
    public List<string> CreatedDirectories { get; set; } = new();

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static PatchManifest FromJson(string json) =>
        JsonSerializer.Deserialize<PatchManifest>(json, JsonOptions)
        ?? throw new JsonException("empty manifest");
}

public sealed class ManifestFile
{
    public string Path { get; set; } = string.Empty;

    public string Sha256 { get; set; } = string.Empty;

    public long Size { get; set; }
}

internal enum ManifestState
{
    /// <summary>There is no manifest file.</summary>
    Missing,

    /// <summary>The manifest was read and passed every check.</summary>
    Valid,

    /// <summary>The manifest file exists but is broken or not trustworthy (see <see cref="ManifestRead.Problem"/>).</summary>
    Invalid,

    /// <summary>The manifest was written by a newer version of this tool in a format this version does not know.</summary>
    NewerFormat,

    /// <summary>The manifest file could not be read (in use, no permission...).</summary>
    Unreadable,
}

internal sealed record ManifestRead(ManifestState State, PatchManifest? Manifest = null, string? Problem = null, Exception? Error = null, int Format = 0);

/// <summary>Reads and checks the manifest; Inspect, Restore and Reapply all go through here.</summary>
internal static class ManifestReader
{
    public static ManifestRead Read(GameLocation game)
    {
        string json;
        try
        {
            if (!File.Exists(game.ManifestPath))
            {
                return new ManifestRead(ManifestState.Missing);
            }

            json = File.ReadAllText(game.ManifestPath, StringsFile.Encoding);
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            return new ManifestRead(ManifestState.Unreadable, Error: ex);
        }

        // Look at the format first: a newer format may not even deserialize into this version's classes.
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("format", out var format)
                && format.ValueKind == JsonValueKind.Number
                && format.TryGetInt32(out var number)
                && number > PatchManifest.CurrentFormat)
            {
                return new ManifestRead(ManifestState.NewerFormat, Format: number);
            }
        }
        catch (JsonException ex)
        {
            return Invalid("JSON の形式が正しくありません", ex);
        }

        PatchManifest manifest;
        try
        {
            manifest = PatchManifest.FromJson(json);
        }
        catch (JsonException ex)
        {
            return Invalid("項目の形式が正しくありません", ex);
        }

        var problem = FindProblem(game, manifest);
        return problem is null
            ? new ManifestRead(ManifestState.Valid, manifest)
            : Invalid(problem, null);
    }

    /// <summary>Why the manifest cannot be trusted, or null when it is fine.</summary>
    internal static string? FindProblem(GameLocation game, PatchManifest manifest)
    {
        if (manifest.Format < 1)
        {
            return "形式の番号が正しくありません";
        }

        if (manifest.Tool != PatchManifest.ToolName)
        {
            return "このツールの記録ではありません";
        }

        if (string.IsNullOrWhiteSpace(manifest.Version) || manifest.PayloadHash is null || manifest.SourceStringsSha256 is null)
        {
            return "必要な項目がありません";
        }

        if (manifest.Files is null || manifest.Files.Count == 0 || manifest.CreatedDirectories is null)
        {
            return "ファイルの一覧がありません";
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            if (file is null || string.IsNullOrWhiteSpace(file.Path) || !IsSha256(file.Sha256) || file.Size < 0)
            {
                return "ファイルの記録が正しくありません";
            }

            string full;
            try
            {
                full = game.ResolveManagedPath(file.Path);
            }
            catch (Exception ex) when (ex is PatchException or ArgumentException or NotSupportedException or PathTooLongException)
            {
                return $"管理外のパスが記録されています: {file.Path}";
            }

            if (!game.IsAllowedManifestFile(full))
            {
                return $"記録できないファイルが記録されています: {file.Path}";
            }

            if (!seen.Add(full))
            {
                return $"同じファイルが2回記録されています: {file.Path}";
            }
        }

        foreach (var dir in manifest.CreatedDirectories)
        {
            string full;
            try
            {
                full = dir is null ? string.Empty : game.ResolveManagedPath(dir);
            }
            catch (Exception ex) when (ex is PatchException or ArgumentException or NotSupportedException or PathTooLongException)
            {
                full = string.Empty;
            }

            if (!GameLocation.SamePath(full, game.TargetLocaleDirectory) && !GameLocation.SamePath(full, game.FontsDirectory))
            {
                return $"管理外のフォルダが記録されています: {dir}";
            }
        }

        return null;
    }

    private static ManifestRead Invalid(string problem, Exception? error) =>
        new(ManifestState.Invalid, Problem: problem, Error: error);

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);
}

internal static class FileHash
{
    public static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    public static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}

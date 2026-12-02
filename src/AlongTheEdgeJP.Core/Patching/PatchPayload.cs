using System.Reflection;
using System.Text.Json;

namespace AlongTheEdgeJP.Core.Patching;

/// <summary>Everything the patcher adds to the game: our translation, the locale config and fonts.</summary>
public sealed class PatchPayload
{
    private const string ResourcePrefix = "Payload/";
    private const string FontPrefix = "Payload/fonts/";

    public required string Version { get; init; }

    /// <summary>Japanese translation in the game's .strings format (keys + Japanese text only).</summary>
    public required string TranslationText { get; init; }

    /// <summary>config.json for the ja-JP locale folder.</summary>
    public required string LocaleConfigText { get; init; }

    /// <summary>Font file name → content. Installed into StreamingAssets/fonts.</summary>
    public required IReadOnlyDictionary<string, byte[]> Fonts { get; init; }

    private string? contentHash;

    /// <summary>Hash of the whole payload, used to detect that a newer translation is available.</summary>
    public string ContentHash => contentHash ??= ComputeContentHash();

    private string ComputeContentHash()
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        sha.AppendData(Core.Strings.StringsFile.Encoding.GetBytes(TranslationText));
        sha.AppendData(Core.Strings.StringsFile.Encoding.GetBytes(LocaleConfigText));
        foreach (var (name, bytes) in Fonts.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            sha.AppendData(Core.Strings.StringsFile.Encoding.GetBytes(name));
            sha.AppendData(bytes);
        }

        return Convert.ToHexString(sha.GetHashAndReset());
    }

    public static PatchPayload LoadEmbedded()
    {
        var assembly = typeof(PatchPayload).Assembly;
        var fonts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(FontPrefix, StringComparison.Ordinal)))
        {
            fonts[name[FontPrefix.Length..]] = ReadBytes(assembly, name);
        }

        var payload = new PatchPayload
        {
            Version = GetVersion(assembly),
            TranslationText = Core.Strings.StringsFile.Encoding.GetString(ReadBytes(assembly, ResourcePrefix + "ja-JP.strings")),
            LocaleConfigText = Core.Strings.StringsFile.Encoding.GetString(ReadBytes(assembly, ResourcePrefix + "config.json")),
            Fonts = fonts,
        };
        payload.Validate();
        return payload;
    }

    /// <summary>
    /// Checks that the payload can be installed as is: a version, fonts that are bare .ttf/.otf file names, and a valid
    /// config.json whose fonts are all part of the payload (names compared exactly, as other platforms do).
    /// </summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Version))
        {
            throw new PatchException("同梱データのバージョンがありません。");
        }

        if (string.IsNullOrWhiteSpace(TranslationText))
        {
            throw new PatchException("翻訳データが空です。");
        }

        foreach (var (name, data) in Fonts)
        {
            if (!GameLocation.IsFontFileName(name))
            {
                throw new PatchException($"同梱データのフォント名 {name} が正しくありません（.ttf か .otf のファイル名だけにしてください）。");
            }

            if (data.Length == 0)
            {
                throw new PatchException($"同梱データのフォント {name} が空です。");
            }
        }

        if (Fonts.Keys.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
        {
            throw new PatchException("同梱データに、大文字と小文字だけが違う名前のフォントがあります。");
        }

        foreach (var font in GetConfigFontFiles())
        {
            if (!Fonts.Keys.Contains(font, StringComparer.Ordinal))
            {
                throw new PatchException($"同梱データにフォント {font} がありません。");
            }
        }
    }

    /// <summary>The font files named in config.json (each once, in order of appearance).</summary>
    public IReadOnlyList<string> GetConfigFontFiles()
    {
        List<string?> names;
        try
        {
            using var doc = JsonDocument.Parse(LocaleConfigText);
            names = doc.RootElement.GetProperty("Fonts").EnumerateArray()
                .Select(f => f.GetProperty("Filename").GetString())
                .ToList();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new PatchException("同梱データの config.json が壊れています。", ex);
        }

        if (names.Count == 0 || names.Any(n => !GameLocation.IsFontFileName(n)))
        {
            throw new PatchException("同梱データの config.json のフォントの指定が正しくありません。");
        }

        return names.OfType<string>().Distinct(StringComparer.Ordinal).ToList();
    }

    private static byte[] ReadBytes(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new PatchException($"同梱データ {name} が見つかりません。");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static string GetVersion(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return string.IsNullOrEmpty(info) ? assembly.GetName().Version?.ToString() ?? "0.0.0" : info.Split('+')[0];
    }
}

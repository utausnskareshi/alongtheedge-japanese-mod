using System.Text.Json;
using System.Text.RegularExpressions;

namespace AlongTheEdgeJP.Core.Patching;

/// <summary>
/// What the patcher needs from a locale's config.json: the locale code and the fonts it uses.
/// The game's own files are hand-written, so they are read leniently (comments, trailing commas, or even broken JSON).
/// </summary>
internal sealed partial record LocaleConfig(string? Locale, IReadOnlyList<string> FontFiles, IReadOnlyList<string> FontIdentifiers)
{
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>True for a Japanese locale code ("ja", "ja-JP", "ja_JP"...).</summary>
    public bool IsJapanese =>
        Locale is { } code
        && (code.Equals("ja", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("ja-", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("ja_", StringComparison.OrdinalIgnoreCase));

    public static LocaleConfig Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, Lenient);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return FromText(json);
            }

            var fonts = root.TryGetProperty("Fonts", out var array) && array.ValueKind == JsonValueKind.Array
                ? array.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.Object).ToList()
                : new List<JsonElement>();
            return new LocaleConfig(
                StringProperty(root, "Locale"),
                fonts.Select(f => StringProperty(f, "Filename")).OfType<string>().ToList(),
                fonts.Select(f => StringProperty(f, "Identifier")).OfType<string>().ToList());
        }
        catch (JsonException)
        {
            return FromText(json);
        }
    }

    /// <summary>Reads a config.json, or returns null when there is none. I/O errors are thrown.</summary>
    public static LocaleConfig? Read(string path) =>
        File.Exists(path) ? Parse(File.ReadAllText(path)) : null;

    private static string? StringProperty(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // Fallback for files that are not valid JSON: pick the values out of the text.
    private static LocaleConfig FromText(string text) => new(
        LocaleRegex().Match(text) is { Success: true } m ? m.Groups[1].Value : null,
        FilenameRegex().Matches(text).Select(x => x.Groups[1].Value).ToList(),
        IdentifierRegex().Matches(text).Select(x => x.Groups[1].Value).ToList());

    [GeneratedRegex("\"Locale\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex LocaleRegex();

    [GeneratedRegex("\"Filename\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex FilenameRegex();

    [GeneratedRegex("\"Identifier\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierRegex();
}

namespace AlongTheEdgeJP.Core.Strings;

public sealed record MergeResult(
    IReadOnlyList<StringsEntry> Entries,
    int Translated,
    IReadOnlyList<string> FilledFromSource,
    int TranslationOnly);

/// <summary>
/// Builds the file the game loads for Japanese: every key of the user's own English file,
/// with the Japanese text where we have it and the English text otherwise.
/// This keeps the game from showing "TEXT NOT FOUND" after an update adds new lines,
/// while our distributed files never contain the original English text.
/// </summary>
public static class TranslationMerger
{
    public static MergeResult Merge(IReadOnlyList<StringsEntry> source, IReadOnlyList<StringsEntry> translation)
    {
        var translated = StringsFile.ToDictionary(translation);
        var sourceValues = StringsFile.ToDictionary(source);
        var output = new List<StringsEntry>(sourceValues.Count + 16);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var filled = new List<string>();
        var translatedCount = 0;

        foreach (var entry in source)
        {
            if (!seen.Add(entry.Key))
            {
                continue;
            }

            if (translated.TryGetValue(entry.Key, out var ja))
            {
                output.Add(new StringsEntry(entry.Key, ja));
                translatedCount++;
            }
            else
            {
                output.Add(new StringsEntry(entry.Key, sourceValues[entry.Key]));
                filled.Add(entry.Key);
            }
        }

        var translationOnly = 0;
        foreach (var entry in translation)
        {
            if (seen.Add(entry.Key))
            {
                output.Add(new StringsEntry(entry.Key, translated[entry.Key]));
                translationOnly++;
            }
        }

        return new MergeResult(output, translatedCount, filled, translationOnly);
    }
}

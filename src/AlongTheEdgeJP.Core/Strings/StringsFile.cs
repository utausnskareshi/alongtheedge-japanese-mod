using System.Text;

namespace AlongTheEdgeJP.Core.Strings;

public readonly record struct StringsEntry(string Key, string Value);

/// <summary>
/// Reads and writes the game's <c>"key" = "value";</c> text files.
/// The reader follows the same rules as the game so that we see exactly what the game sees:
/// <list type="bullet">
/// <item><c>//</c> and <c>/* */</c> comments are allowed between tokens;</item>
/// <item>there are no escape sequences: a value ends at the next <c>"</c>, line breaks included;</item>
/// <item>entries whose key or value is empty are ignored;</item>
/// <item>any stray character before the next key is skipped (e.g. <c>;;</c>).</item>
/// </list>
/// </summary>
public static class StringsFile
{
    /// <summary>UTF-8 without BOM, which is what the game ships.</summary>
    public static readonly Encoding Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly char[] LineBreaks = ['\r', '\n'];

    public static IReadOnlyList<StringsEntry> Parse(string text)
    {
        var entries = new List<StringsEntry>();
        var pos = 0;
        while (true)
        {
            if (!SkipPast(text, ref pos, '"'))
            {
                break;
            }

            var keyEnd = text.IndexOf('"', pos);
            if (keyEnd < 0)
            {
                break;
            }

            var key = text[pos..keyEnd];
            pos = keyEnd + 1;

            if (!SkipPast(text, ref pos, '=') || !SkipPast(text, ref pos, '"'))
            {
                break;
            }

            var valueEnd = text.IndexOf('"', pos);
            if (valueEnd < 0)
            {
                break;
            }

            var value = text[pos..valueEnd];
            pos = valueEnd + 1;
            SkipPast(text, ref pos, ';');

            if (key.Length > 0 && value.Length > 0)
            {
                entries.Add(new StringsEntry(key, value));
            }
        }

        return entries;
    }

    public static IReadOnlyList<StringsEntry> ReadFile(string path) =>
        Parse(File.ReadAllText(path, Encoding));

    /// <summary>Last value wins, like the game's dictionary.</summary>
    public static Dictionary<string, string> ToDictionary(IEnumerable<StringsEntry> entries)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in entries)
        {
            dict[e.Key] = e.Value;
        }

        return dict;
    }

    /// <summary>Formats entries; throws when an entry could not be read back by the game.</summary>
    public static string Write(IEnumerable<StringsEntry> entries, IEnumerable<string>? headerLines = null)
    {
        var sb = new StringBuilder();
        if (headerLines is not null)
        {
            sb.Append("/*\n");
            foreach (var line in headerLines)
            {
                if (line.Contains("*/", StringComparison.Ordinal))
                {
                    throw new ArgumentException("Header lines must not contain '*/'.", nameof(headerLines));
                }

                sb.Append(" * ").Append(line).Append('\n');
            }

            sb.Append(" */\n\n");
        }

        foreach (var entry in entries)
        {
            var problem = GetProblem(entry);
            if (problem is not null)
            {
                throw new FormatException($"{entry.Key}: {problem}");
            }

            sb.Append('"').Append(entry.Key).Append("\" = \"")
              .Append(entry.Value.Replace("\r\n", "\n"))
              .Append("\";\n");
        }

        return sb.ToString();
    }

    /// <summary>Returns why the game could not read this entry back, or null when it is fine.</summary>
    public static string? GetProblem(StringsEntry entry)
    {
        if (entry.Key.Length == 0)
        {
            return "キーが空です";
        }

        if (entry.Key.Contains('"'))
        {
            return "キーに \" が含まれています";
        }

        if (entry.Value.Length == 0)
        {
            return "値が空です（ゲームでは TEXT NOT FOUND になります）";
        }

        if (entry.Value.Contains('"'))
        {
            return "値に半角の \" が含まれています（「」を使ってください）";
        }

        return null;
    }

    /// <summary>Moves <paramref name="pos"/> just past the next <paramref name="target"/>, skipping comments.</summary>
    private static bool SkipPast(string text, ref int pos, char target)
    {
        while (pos < text.Length)
        {
            var c = text[pos++];
            if (c == target)
            {
                return true;
            }

            if (c != '/' || pos >= text.Length)
            {
                continue;
            }

            if (text[pos] == '/')
            {
                // A // comment runs to the end of the line: CR, LF or CRLF, as the game reads it.
                var lineEnd = text.IndexOfAny(LineBreaks, pos);
                pos = lineEnd < 0 ? text.Length
                    : text[lineEnd] == '\r' && lineEnd + 1 < text.Length && text[lineEnd + 1] == '\n' ? lineEnd + 2
                    : lineEnd + 1;
            }
            else if (text[pos] == '*')
            {
                var close = text.IndexOf("*/", pos + 1, StringComparison.Ordinal);
                pos = close < 0 ? text.Length : close + 2;
            }
        }

        return false;
    }
}

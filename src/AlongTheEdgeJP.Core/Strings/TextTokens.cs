using System.Text.RegularExpressions;

namespace AlongTheEdgeJP.Core.Strings;

/// <summary>Markup that the game replaces or interprets at runtime and that a translation must keep.</summary>
public static partial class TextTokens
{
    /// <summary>Tags that always come in pairs in the game's text.</summary>
    private static readonly string[] AlwaysPaired = { "b", "i" };

    // {0}; tags as the game's TextMeshPro reads them, a name or # after < or </ and anything up to > (<ok>, <b>, </b>,
    // <color=#FF0000>, <#FF0000>, <line-height=50%>, <sprite index=0> ...); and the escapes TextMeshPro replaces in the text:
    // \n \r \t \v \\ \uXXXX \UXXXXXXXX (a backslash before anything else is shown as it is).
    [GeneratedRegex(@"\{\d+\}|</?[#A-Za-z][^<>]*>|\\(?:[nrtv\\]|u[0-9A-Fa-f]{4}|U[0-9A-Fa-f]{8})", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();

    /// <summary>Tokens in order of appearance.</summary>
    public static IReadOnlyList<string> Extract(string text) =>
        TokenRegex().Matches(text).Select(m => m.Value).ToList();

    /// <summary>Tokens as a sorted multiset, so word order changes in Japanese are allowed.</summary>
    /// <remarks>The order of paired tags is not part of the signature; check it with <see cref="FindPairingProblem"/>.</remarks>
    public static string Signature(string text) =>
        string.Join(" ", Extract(text).OrderBy(t => t, StringComparer.Ordinal));

    /// <summary>
    /// Checks that paired tags are opened before they are closed and properly nested:
    /// <c>&lt;b&gt;&lt;i&gt;x&lt;/i&gt;&lt;/b&gt;</c> is fine, <c>&lt;/b&gt;x&lt;b&gt;</c> and <c>&lt;b&gt;&lt;i&gt;x&lt;/b&gt;&lt;/i&gt;</c> are not.
    /// <c>&lt;b&gt;</c> and <c>&lt;i&gt;</c> are always paired; another tag is paired when its closing tag appears in the text,
    /// so stand-alone tags such as <c>&lt;ok&gt;</c> are ignored.
    /// </summary>
    /// <returns>null when the tags are fine, otherwise a description of the first problem (Japanese).</returns>
    public static string? FindPairingProblem(string text)
    {
        var tags = Extract(text)
            .Where(t => t[0] == '<')
            .Select(t => (Closing: t[1] == '/', Name: TagName(t)))
            .ToList();
        var paired = new HashSet<string>(AlwaysPaired, StringComparer.OrdinalIgnoreCase);
        paired.UnionWith(tags.Where(t => t.Closing).Select(t => t.Name));

        var open = new Stack<string>();
        foreach (var (closing, name) in tags.Where(t => paired.Contains(t.Name)))
        {
            if (!closing)
            {
                open.Push(name);
            }
            else if (open.Count == 0)
            {
                return $"</{name}> の前に <{name}> がありません";
            }
            else if (!string.Equals(open.Peek(), name, StringComparison.OrdinalIgnoreCase))
            {
                return $"<{open.Peek()}> を閉じる前に </{name}> があります（タグの入れ子が崩れています）";
            }
            else
            {
                open.Pop();
            }
        }

        return open.Count == 0 ? null : $"<{open.Peek()}> が閉じられていません";
    }

    /// <summary>The name of a tag: before = or the first space; the short colour tag &lt;#FF0000&gt; is closed by &lt;/color&gt;.</summary>
    private static string TagName(string tag)
    {
        var name = tag.TrimStart('<', '/').TrimEnd('>').Split('=', ' ')[0];
        return name.StartsWith('#') ? "color" : name;
    }
}

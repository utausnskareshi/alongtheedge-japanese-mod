using System.Text;

namespace AlongTheEdgeJP.Core.Steam;

/// <summary>A node of a Valve KeyValues (VDF/ACF) document: either a string value or a list of children.</summary>
public sealed class KvNode
{
    public KvNode(string name, string? value = null)
    {
        Name = name;
        Value = value;
    }

    public string Name { get; }

    public string? Value { get; }

    public List<KvNode> Children { get; } = new();

    public KvNode? this[string name] =>
        Children.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    public string? GetString(string name) => this[name]?.Value;
}

/// <summary>Minimal reader for Steam's text KeyValues files (libraryfolders.vdf, appmanifest_*.acf).</summary>
public static class KeyValues
{
    public static KvNode Parse(string text)
    {
        var root = new KvNode("<root>");
        var stack = new Stack<KvNode>();
        stack.Push(root);
        var reader = new Tokenizer(text);
        string? pendingKey = null;

        while (reader.Next(out var token, out var quoted))
        {
            if (!quoted && token == "{")
            {
                var section = new KvNode(pendingKey ?? string.Empty);
                stack.Peek().Children.Add(section);
                stack.Push(section);
                pendingKey = null;
            }
            else if (!quoted && token == "}")
            {
                pendingKey = null;
                if (stack.Count > 1)
                {
                    stack.Pop();
                }
            }
            else if (!quoted && token.StartsWith('[') && token.EndsWith(']'))
            {
                // Platform conditional such as [$WIN32]; not used by the files we read.
            }
            else if (pendingKey is null)
            {
                pendingKey = token;
            }
            else
            {
                stack.Peek().Children.Add(new KvNode(pendingKey, token));
                pendingKey = null;
            }
        }

        return root;
    }

    private sealed class Tokenizer
    {
        private readonly string text;
        private int pos;

        public Tokenizer(string text) => this.text = text;

        public bool Next(out string token, out bool quoted)
        {
            SkipWhitespaceAndComments();
            token = string.Empty;
            quoted = false;
            if (pos >= text.Length)
            {
                return false;
            }

            var c = text[pos];
            if (c is '{' or '}')
            {
                token = c.ToString();
                pos++;
                return true;
            }

            if (c == '"')
            {
                quoted = true;
                pos++;
                var sb = new StringBuilder();
                while (pos < text.Length && text[pos] != '"')
                {
                    if (text[pos] == '\\' && pos + 1 < text.Length)
                    {
                        pos++;
                        sb.Append(text[pos] switch
                        {
                            'n' => '\n',
                            't' => '\t',
                            _ => text[pos],
                        });
                    }
                    else
                    {
                        sb.Append(text[pos]);
                    }

                    pos++;
                }

                pos++; // closing quote
                token = sb.ToString();
                return true;
            }

            var start = pos;
            while (pos < text.Length && !char.IsWhiteSpace(text[pos]) && text[pos] is not ('{' or '}' or '"'))
            {
                pos++;
            }

            token = text[start..pos];
            return true;
        }

        private void SkipWhitespaceAndComments()
        {
            while (pos < text.Length)
            {
                if (char.IsWhiteSpace(text[pos]))
                {
                    pos++;
                }
                else if (text[pos] == '/' && pos + 1 < text.Length && text[pos + 1] == '/')
                {
                    while (pos < text.Length && text[pos] != '\n')
                    {
                        pos++;
                    }
                }
                else
                {
                    break;
                }
            }
        }
    }
}

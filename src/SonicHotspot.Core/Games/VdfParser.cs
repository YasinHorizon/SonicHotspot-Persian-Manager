using System.Text;

namespace SonicHotspot.Core;

/// <summary>Minimal parser for Valve KeyValues text (libraryfolders.vdf, appmanifest_*.acf).</summary>
public sealed class VdfNode
{
    public Dictionary<string, object> Items { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string? Str(string key) => Items.TryGetValue(key, out var v) ? v as string : null;
    public VdfNode? Node(string key) => Items.TryGetValue(key, out var v) ? v as VdfNode : null;
}

public static class VdfParser
{
    public static VdfNode Parse(string text)
    {
        var tokens = Tokenize(text);
        int i = 0;
        var root = new VdfNode();
        ReadBlock(tokens, ref i, root, topLevel: true);
        return root;
    }

    static void ReadBlock(List<(char kind, string text)> t, ref int i, VdfNode node, bool topLevel)
    {
        while (i < t.Count)
        {
            var (kind, text) = t[i];
            if (kind == '}')
            {
                if (topLevel) throw new FormatException("unbalanced }");
                i++;
                return;
            }
            if (kind != 's') throw new FormatException("expected key");
            var key = text;
            i++;
            if (i >= t.Count) throw new FormatException("unexpected end");
            if (t[i].kind == '{')
            {
                i++;
                var child = new VdfNode();
                ReadBlock(t, ref i, child, topLevel: false);
                node.Items[key] = child;
            }
            else if (t[i].kind == 's')
            {
                node.Items[key] = t[i].text;
                i++;
            }
            else throw new FormatException("bad token");
        }
        if (!topLevel) throw new FormatException("missing }");
    }

    static List<(char, string)> Tokenize(string s)
    {
        var res = new List<(char, string)>();
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (c == '{' || c == '}') { res.Add((c, c.ToString())); i++; continue; }
            if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        i++;
                        sb.Append(s[i] switch { 'n' => '\n', 't' => '\t', _ => s[i] });
                    }
                    else sb.Append(s[i]);
                    i++;
                }
                if (i >= s.Length) throw new FormatException("unterminated string");
                i++;
                res.Add(('s', sb.ToString()));
                continue;
            }
            throw new FormatException($"unexpected character '{c}'");
        }
        return res;
    }
}

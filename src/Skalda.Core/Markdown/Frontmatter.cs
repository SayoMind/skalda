using System.Text;

namespace Skalda.Core.Markdown;

/// <summary>
/// The YAML front matter of a Markdown file (<c>---</c> … <c>---</c> at the very top), as written by Obsidian, Jekyll, Hugo and
/// the Skalda export. Only the simple YAML these tools write is read: <c>key: value</c>, quoted strings, inline lists
/// (<c>[a, b]</c>) and block lists (<c>- a</c>). Anything else is ignored rather than guessed.
/// </summary>
public sealed class Frontmatter
{
    private readonly Dictionary<string, object> _values = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, object> Values => _values;
    public bool IsEmpty => _values.Count == 0;

    public string? Text(string key) => _values.TryGetValue(key, out var v) && v is string s && s.Length > 0 ? s : null;

    public IReadOnlyList<string> List(string key) => _values.TryGetValue(key, out var v)
        ? v switch
        {
            List<string> l => l,
            string s when s.Length > 0 => [.. s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            _ => [],
        }
        : [];

    /// <summary>Splits a file into its front matter and the Markdown after it (the input when there is none).</summary>
    public static (Frontmatter Meta, string Body) Split(string markdown)
    {
        var meta = new Frontmatter();
        var text = markdown.Length > 0 && markdown[0] == '\uFEFF' ? markdown[1..] : markdown;
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (!text.StartsWith("---\n", StringComparison.Ordinal)) return (meta, text);
        var end = text.IndexOf("\n---", 3, StringComparison.Ordinal);
        while (end >= 0 && !(end + 4 == text.Length || text[end + 4] == '\n'))
            end = text.IndexOf("\n---", end + 4, StringComparison.Ordinal);
        if (end < 0) return (meta, text);
        var yaml = text[4..end];
        var body = end + 5 <= text.Length ? text[Math.Min(text.Length, end + 5)..] : "";
        meta.Parse(yaml);
        return (meta, body);
    }

    private void Parse(string yaml)
    {
        string? listKey = null;
        foreach (var raw in yaml.Split('\n'))
        {
            if (raw.Trim().Length == 0 || raw.TrimStart().StartsWith('#')) continue;
            var trimmed = raw.Trim();
            if (listKey is not null && trimmed.StartsWith("- ", StringComparison.Ordinal) || listKey is not null && trimmed == "-")
            {
                var item = Unquote(trimmed.Length > 1 ? trimmed[2..].Trim() : "");
                if (item.Length > 0) ((List<string>)_values[listKey!]).Add(item);
                continue;
            }
            listKey = null;
            if (raw.StartsWith(' ') || raw.StartsWith('\t')) continue; // nested maps are not read
            var colon = trimmed.IndexOf(':');
            if (colon <= 0) continue;
            var key = trimmed[..colon].Trim();
            var value = trimmed[(colon + 1)..].Trim();
            if (value.Length == 0)
            {
                _values[key] = new List<string>();
                listKey = key;
                continue;
            }
            if (value.StartsWith('[') && value.EndsWith(']'))
            {
                _values[key] = value[1..^1].Split(',').Select(v => Unquote(v.Trim())).Where(v => v.Length > 0).ToList();
                continue;
            }
            _values[key] = Unquote(value);
        }
    }

    private static string Unquote(string v)
    {
        if (v.Length >= 2 && v[0] == '"' && v[^1] == '"')
        {
            var sb = new StringBuilder();
            for (var i = 1; i < v.Length - 1; i++)
            {
                if (v[i] == '\\' && i + 1 < v.Length - 1)
                {
                    i++;
                    sb.Append(v[i] switch { 'n' => '\n', 't' => '\t', var c => c });
                }
                else sb.Append(v[i]);
            }
            return sb.ToString();
        }
        if (v.Length >= 2 && v[0] == '\'' && v[^1] == '\'') return v[1..^1].Replace("''", "'");
        // a trailing comment (" # …") is not part of a plain value
        var hash = v.IndexOf(" #", StringComparison.Ordinal);
        return hash > 0 ? v[..hash].TrimEnd() : v;
    }

    /// <summary>A YAML scalar safe for any text: double-quoted with backslash escapes.</summary>
    public static string Quote(string value) =>
        "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
}

using System.Text;
using System.Text.RegularExpressions;

namespace Skalda.Core.NotionCompat;

/// <summary>
/// File naming used by Notion exports: "Title 1a2b3c….md" (a 32-hex id after the title), a sibling folder
/// with the same stem for subpages and attachments, "Database ….csv" (plus "…_all.csv" in newer exports).
/// </summary>
public static partial class NotionNames
{
    /// <summary>Splits "Meeting notes 1a2b…(32 hex)" into ("Meeting notes", "1a2b…"); id is null when absent.</summary>
    public static (string Title, string? Id) Split(string stem)
    {
        var m = IdSuffix().Match(stem);
        return m.Success ? (stem[..m.Index].TrimEnd(), m.Groups[1].Value.ToLowerInvariant()) : (stem.Trim(), null);
    }

    public static string TitleOf(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        if (stem.EndsWith("_all", StringComparison.Ordinal)) stem = stem[..^4];
        return Split(stem).Title;
    }

    /// <summary>File-system-safe stem "Title id" (used by the exporter, Notion-compatible).</summary>
    public static string Stem(string title, string id)
    {
        var clean = new StringBuilder();
        foreach (var ch in title.Length == 0 ? "Untitled" : title)
            clean.Append(Path.GetInvalidFileNameChars().Contains(ch) || ch is '#' or '%' ? ' ' : ch);
        var t = Spaces().Replace(clean.ToString(), " ").Trim();
        if (t.Length > 60) t = t[..60].TrimEnd();
        return $"{t} {id.Replace("-", "")}";
    }

    /// <summary>Encodes a relative path the way Notion writes links in Markdown (spaces as %20).</summary>
    public static string LinkPath(string relativePath) =>
        string.Join("/", relativePath.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));

    [GeneratedRegex(@"\s+([0-9a-fA-F]{32})$")] private static partial Regex IdSuffix();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}

/// <summary>RFC 4180 CSV reading/writing (quoted fields, embedded commas, quotes and newlines; BOM tolerant).</summary>
public static class Csv
{
    public static List<List<string>> Parse(string text)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
                continue;
            }
            switch (c)
            {
                case '"' when field.Length == 0: quoted = true; break;
                case ',': row.Add(field.ToString()); field.Clear(); break;
                case '\r': break;
                case '\n':
                    row.Add(field.ToString()); field.Clear();
                    rows.Add(row); row = [];
                    break;
                default: field.Append(c); break;
            }
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }
        return rows.Where(r => !(r.Count == 1 && r[0].Length == 0)).ToList();
    }

    public static string Field(string value) =>
        value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

    public static string Write(IEnumerable<IEnumerable<string>> rows) =>
        "﻿" + string.Join("\r\n", rows.Select(r => string.Join(",", r.Select(Field)))) + "\r\n";
}

using System.Text;
using Skalda.Core.Databases;
using Skalda.Core.Model;

namespace Skalda.Core.NotionCompat;

/// <summary>
/// Exports pages (with subpages) and databases as Notion-style Markdown &amp; CSV: "Title id.md", databases as
/// "Title id.csv" with row pages in the sibling folder, attachments copied next to the pages, page mentions as
/// relative links. The result can be imported back by <see cref="NotionImporter"/> (and by Notion).
/// </summary>
public sealed class MarkdownExporter(Workspace ws)
{
    private ExportPlan _plan = null!;
    private string _root = "";
    private readonly Dictionary<string, string> _copied = new(StringComparer.Ordinal);

    public ExportResult Export(IEnumerable<string> pageIds, string output)
    {
        _plan = new ExportPlan(ws, pageIds, ".md");
        var path = ExportPlan.Write(output, root =>
        {
            _root = root;
            foreach (var e in _plan.Order) WriteEntry(e);
        });
        return new ExportResult(path, _plan.Order.Count(e => !e.IsDatabase), _plan.Order.Count(e => e.IsDatabase), _copied.Count);
    }

    private void Save(string relPath, string text)
    {
        var path = Path.Combine(_root, relPath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    private void WriteEntry(ExportPlan.Entry e)
    {
        if (e.IsDatabase) { WriteCsv(e); return; }
        var sb = new StringBuilder();
        sb.Append("# ").Append(Escape(ws.Blocks.GetTitle(e.PageId))).Append("\n\n");
        if (e.IsRow && ws.Databases.GetDatabaseOfRow(e.PageId) is { } db)
        {
            var any = false;
            foreach (var p in ws.Databases.GetProperties(db).Where(p => p.Type != PropertyTypes.Title))
            {
                var text = CsvSchema.Text(ws.Databases.GetValue(e.PageId, p.Id), p);
                if (text.Length == 0) continue;
                sb.Append(p.Name).Append(": ").Append(text.Replace('\n', ' ')).Append('\n');
                any = true;
            }
            if (any) sb.Append('\n');
        }
        RenderChildren(e, e.PageId, 0, sb);
        Save(e.RelPath, sb.ToString().TrimEnd() + "\n");
    }

    private void WriteCsv(ExportPlan.Entry e)
    {
        var props = ws.Databases.GetProperties(e.PageId);
        var rows = new List<IEnumerable<string>> { props.Select(p => p.Name) };
        foreach (var r in ws.Databases.GetRows(e.PageId))
            rows.Add(props.Select(p => p.Type == PropertyTypes.Title ? r.Title : CsvSchema.Text(ws.Databases.GetValue(r.PageId, p.Id), p)));
        Save(e.RelPath, Csv.Write(rows));
    }

    private void RenderChildren(ExportPlan.Entry page, string parentId, int depth, StringBuilder sb)
    {
        var number = 0;
        foreach (var b in ws.Blocks.GetChildren(parentId))
        {
            number = b.Type == BlockTypes.Numbered ? number + 1 : 0;
            Render(page, b, depth, number, sb);
        }
    }

    private void Render(ExportPlan.Entry page, Block b, int depth, int number, StringBuilder sb)
    {
        var pad = new string(' ', depth * 4);
        var props = b.Props;
        string Inl() => Inline(page, b.Content);
        void Line(string text) => sb.Append(pad).Append(text.Replace("\n", "\n" + pad)).Append("\n\n");
        var childrenIndented = true;

        switch (b.Type)
        {
            case BlockTypes.Heading1 or BlockTypes.ToggleHeading1: Line("# " + Inl()); break;
            case BlockTypes.Heading2 or BlockTypes.ToggleHeading2: Line("## " + Inl()); break;
            case BlockTypes.Heading3 or BlockTypes.ToggleHeading3: Line("### " + Inl()); break;
            case BlockTypes.Bulleted or BlockTypes.Toggle: Line("- " + Inl()); break;
            case BlockTypes.Numbered: Line($"{Math.Max(1, number)}. " + Inl()); break;
            case BlockTypes.Todo: Line((props["checked"]?.GetValue<bool>() == true ? "- [x] " : "- [ ] ") + Inl()); break;
            case BlockTypes.Quote: Line("> " + Inl().Replace("\n", "\n> ")); break;
            case BlockTypes.Callout:
                sb.Append(pad).Append("<aside>\n").Append(pad).Append(props["icon"]?.GetValue<string>() ?? "💡").Append(' ').Append(Inl().Replace("\n", "\n" + pad)).Append('\n');
                if (ws.Blocks.GetChildren(b.Id).Count > 0) { sb.Append('\n'); RenderChildren(page, b.Id, depth, sb); }
                sb.Append(pad).Append("</aside>\n\n");
                childrenIndented = false;
                return;
            case BlockTypes.Divider: Line("---"); break;
            case BlockTypes.Code:
                sb.Append(pad).Append("```").Append(Lang(props["language"]?.GetValue<string>())).Append('\n');
                foreach (var l in b.Content.PlainText.Split('\n')) sb.Append(pad).Append(l).Append('\n');
                sb.Append(pad).Append("```\n\n");
                break;
            case BlockTypes.Equation:
                sb.Append(pad).Append("$$\n").Append(pad).Append(props["expression"]?.GetValue<string>() ?? b.Content.PlainText).Append('\n').Append(pad).Append("$$\n\n");
                break;
            case BlockTypes.Toc: break;
            case BlockTypes.Table:
                RenderTable(b, pad, sb);
                return;
            case BlockTypes.Image:
            case BlockTypes.File:
            {
                var link = _plan.CopyAsset(_root, page, props["src"]?.GetValue<string>(), _copied);
                var name = props["name"]?.GetValue<string>() ?? "file";
                if (link is null) break;
                Line((b.Type == BlockTypes.Image ? "!" : "") + $"[{Escape(name)}]({link})");
                if (props["caption"]?.GetValue<string>() is { Length: > 0 } cap) Line(Escape(cap));
                break;
            }
            case BlockTypes.Bookmark:
            {
                var url = props["url"]?.GetValue<string>() ?? "";
                if (url.Length > 0) Line(props["caption"]?.GetValue<string>() is { Length: > 0 } cap ? $"[{Escape(cap)}]({url})" : url);
                break;
            }
            case BlockTypes.Page:
            case BlockTypes.Database:
                if (_plan.Entries.TryGetValue(b.Id, out var target))
                    Line($"[{Escape(ws.Blocks.GetTitle(b.Id))}]({ExportPlan.Relative(page.RelPath, target.RelPath)})");
                return; // its content is in its own file
            case BlockTypes.LinkToPage:
            {
                var linked = PageLinks.TargetOf(b);
                if (linked is not null && _plan.Entries.TryGetValue(linked, out var linkedTarget))
                    Line($"[{Escape(ws.Blocks.GetTitle(linked))}]({ExportPlan.Relative(page.RelPath, linkedTarget.RelPath)})");
                else if (linked is not null) Line(Escape(ws.Blocks.GetTitle(linked)));
                break;
            }
            case BlockTypes.LinkedView:
            {
                var dbId = props["database"]?.GetValue<string>();
                if (dbId is not null && _plan.Entries.TryGetValue(dbId, out var db))
                    Line($"[{Escape(ws.Blocks.GetTitle(dbId))}]({ExportPlan.Relative(page.RelPath, db.RelPath)})");
                else if (dbId is not null) Line(Escape(ws.Blocks.GetTitle(dbId)));
                return;
            }
            case BlockTypes.ColumnList or BlockTypes.Column or BlockTypes.SyncedSource:
                RenderChildren(page, b.Id, depth, sb);
                return;
            case BlockTypes.SyncedRef:
                if (props["source"]?.GetValue<string>() is { } src) RenderChildren(page, src, depth, sb);
                return;
            default:
                if (b.Content.IsEmpty) sb.Append(pad).Append("\n");
                else Line(Inl());
                break;
        }
        if (childrenIndented) RenderChildren(page, b.Id, depth + 1, sb);
    }

    private void RenderTable(Block table, string pad, StringBuilder sb)
    {
        var rows = ws.Blocks.GetChildren(table.Id).Select(r => (r.Props["cells"] as System.Text.Json.Nodes.JsonArray)?.Select(c => c?.GetValue<string>() ?? "").ToList() ?? []).ToList();
        if (rows.Count == 0) return;
        var cols = Math.Max(1, rows.Max(r => r.Count));
        string Row(List<string> r) => "| " + string.Join(" | ", Enumerable.Range(0, cols).Select(c => c < r.Count ? Escape(r[c]).Replace("|", "\\|").Replace("\n", " ") : "")) + " |";
        sb.Append(pad).Append(Row(rows[0])).Append('\n');
        sb.Append(pad).Append("| ").Append(string.Join(" | ", Enumerable.Repeat("---", cols))).Append(" |\n");
        foreach (var r in rows.Skip(1)) sb.Append(pad).Append(Row(r)).Append('\n');
        sb.Append('\n');
    }

    private string Inline(ExportPlan.Entry page, RichText rt)
    {
        var sb = new StringBuilder();
        foreach (var s in rt.Spans)
        {
            if (s.Equation is not null) { sb.Append('$').Append(s.Equation).Append('$'); continue; }
            if (s.Mention is not null)
            {
                sb.Append(_plan.Entries.TryGetValue(s.Mention, out var target)
                    ? $"[{Escape(s.Text)}]({ExportPlan.Relative(page.RelPath, target.RelPath)})"
                    : Escape(s.Text));
                continue;
            }
            var m = s.EffectiveMarks;
            var t = m.Code ? s.Text.Replace("`", "'") : Escape(s.Text);
            // keep surrounding spaces outside the markers (Markdown requires it)
            var lead = t.Length - t.TrimStart().Length;
            var trail = t.Length - t.TrimEnd().Length;
            var core = t.Trim();
            if (core.Length > 0)
            {
                if (m.Code) core = $"`{core}`";
                if (m.Strike) core = $"~~{core}~~";
                if (m.Italic) core = $"*{core}*";
                if (m.Bold) core = $"**{core}**";
                if (m.Link is not null) core = $"[{core}]({m.Link})";
            }
            if (core.Length == 0) sb.Append(t); // whitespace only: no markers, no doubled spaces
            else sb.Append(t[..lead]).Append(core).Append(t[(t.Length - trail)..]);
        }
        return sb.ToString();
    }

    private static string Escape(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c is '\\' or '*' or '_' or '`' or '[' or ']' or '$' or '~') sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string Lang(string? lang) => lang switch { null or "plain" => "", "c#" => "csharp", "c++" => "cpp", var l => l };
}

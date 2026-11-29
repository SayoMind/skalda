using System.Net;
using System.Text;
using Skalda.Core.Databases;
using Skalda.Core.Model;

namespace Skalda.Core.NotionCompat;

/// <summary>
/// Exports pages and databases as standalone HTML files in Notion's layout ("Title id.html", sibling folders),
/// using the class names Notion uses, so the files read well in a browser and import back into Skalda.
/// </summary>
public sealed class HtmlExporter(Workspace ws)
{
    private const string Css = """
        body{font-family:"Segoe UI",system-ui,sans-serif;max-width:900px;margin:40px auto;padding:0 24px;line-height:1.5;color:#37352f}
        .page-title{font-size:2.5em;margin:.2em 0}.page-header-icon{font-size:3em}
        pre.code{background:#f7f6f3;padding:12px;border-radius:4px;overflow:auto}
        figure.callout{display:flex;gap:8px;background:#f1f1ef;padding:12px;border-radius:4px;margin:8px 0}
        blockquote{border-left:3px solid currentColor;padding-left:14px;margin:4px 0}
        table{border-collapse:collapse}td,th{border:1px solid #e9e9e7;padding:4px 8px;text-align:left}
        .checkbox{display:inline-block;width:12px;height:12px;border:1px solid #888;margin-right:6px}.checkbox-on{background:#2383e2}
        .column-list{display:flex;gap:24px}.column{flex:1}
        img{max-width:100%}code{background:#f0efed;padding:0 4px;border-radius:3px}
        """;

    private ExportPlan _plan = null!;
    private string _root = "";
    private readonly Dictionary<string, string> _copied = new(StringComparer.Ordinal);

    public ExportResult Export(IEnumerable<string> pageIds, string output)
    {
        _plan = new ExportPlan(ws, pageIds, ".html");
        var path = ExportPlan.Write(output, root =>
        {
            _root = root;
            foreach (var e in _plan.Order) WritePage(e);
        });
        return new ExportResult(path, _plan.Order.Count(e => !e.IsDatabase), _plan.Order.Count(e => e.IsDatabase), _copied.Count);
    }

    private static string H(string s) => WebUtility.HtmlEncode(s);

    private void WritePage(ExportPlan.Entry e)
    {
        var title = ws.Blocks.GetTitle(e.PageId);
        var meta = ws.Blocks.GetPageMeta(e.PageId) ?? PageMeta.Default;
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"/><title>").Append(H(title)).Append("</title><style>").Append(Css).Append("</style></head><body>\n");
        sb.Append("<article class=\"page\"><header>");
        if (meta.Icon is { Length: > 0 } icon && !icon.StartsWith("asset:", StringComparison.Ordinal))
            sb.Append("<div class=\"page-header-icon\"><span class=\"icon\">").Append(H(icon)).Append("</span></div>");
        sb.Append("<h1 class=\"page-title\">").Append(H(title)).Append("</h1>");
        if (e.IsRow && ws.Databases.GetDatabaseOfRow(e.PageId) is { } db)
        {
            sb.Append("<table class=\"properties\"><tbody>");
            foreach (var p in ws.Databases.GetProperties(db).Where(p => p.Type != PropertyTypes.Title))
                sb.Append("<tr><th>").Append(H(p.Name)).Append("</th><td>").Append(H(CsvSchema.Text(ws.Databases.GetValue(e.PageId, p.Id), p))).Append("</td></tr>");
            sb.Append("</tbody></table>");
        }
        sb.Append("</header>\n");
        if (e.IsDatabase) sb.Append(Collection(e));
        else
        {
            sb.Append("<div class=\"page-body\">");
            Children(e, e.PageId, sb);
            sb.Append("</div>");
        }
        sb.Append("</article></body></html>\n");
        var path = Path.Combine(_root, e.RelPath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    private string Collection(ExportPlan.Entry e)
    {
        var props = ws.Databases.GetProperties(e.PageId);
        var sb = new StringBuilder("<table class=\"collection-content\"><thead><tr>");
        foreach (var p in props) sb.Append("<th>").Append(H(p.Name)).Append("</th>");
        sb.Append("</tr></thead><tbody>");
        foreach (var r in ws.Databases.GetRows(e.PageId))
        {
            sb.Append("<tr>");
            foreach (var p in props)
            {
                sb.Append("<td>");
                if (p.Type == PropertyTypes.Title && _plan.Entries.TryGetValue(r.PageId, out var row))
                    sb.Append("<a href=\"").Append(ExportPlan.Relative(e.RelPath, row.RelPath)).Append("\">").Append(H(r.Title)).Append("</a>");
                else sb.Append(H(p.Type == PropertyTypes.Title ? r.Title : CsvSchema.Text(ws.Databases.GetValue(r.PageId, p.Id), p)));
                sb.Append("</td>");
            }
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");
        return sb.ToString();
    }

    private void Children(ExportPlan.Entry page, string parentId, StringBuilder sb)
    {
        var kids = ws.Blocks.GetChildren(parentId);
        for (var i = 0; i < kids.Count; i++)
        {
            var b = kids[i];
            if (b.Type is BlockTypes.Bulleted or BlockTypes.Numbered or BlockTypes.Todo)
            {
                // group consecutive list items of the same kind
                var tag = b.Type == BlockTypes.Numbered ? "ol" : "ul";
                var cls = b.Type switch { BlockTypes.Numbered => "numbered-list", BlockTypes.Todo => "to-do-list", _ => "bulleted-list" };
                sb.Append('<').Append(tag).Append(" class=\"").Append(cls).Append("\">");
                for (; i < kids.Count && kids[i].Type == b.Type; i++) ListItem(page, kids[i], sb);
                i--;
                sb.Append("</").Append(tag).Append('>');
                continue;
            }
            Render(page, b, sb);
        }
    }

    private void ListItem(ExportPlan.Entry page, Block b, StringBuilder sb)
    {
        sb.Append("<li>");
        if (b.Type == BlockTypes.Todo)
        {
            var on = b.Props["checked"]?.GetValue<bool>() == true;
            sb.Append("<div class=\"checkbox ").Append(on ? "checkbox-on" : "checkbox-off").Append("\"></div> <span class=\"to-do-children-").Append(on ? "checked" : "unchecked").Append("\">")
              .Append(Inline(page, b.Content)).Append("</span>");
            if (ws.Blocks.GetChildren(b.Id).Count > 0) { sb.Append("<div class=\"indented\">"); Children(page, b.Id, sb); sb.Append("</div>"); }
        }
        else
        {
            sb.Append(Inline(page, b.Content));
            Children(page, b.Id, sb);
        }
        sb.Append("</li>");
    }

    private void Render(ExportPlan.Entry page, Block b, StringBuilder sb)
    {
        var props = b.Props;
        var text = Inline(page, b.Content);
        switch (b.Type)
        {
            case BlockTypes.Heading1: sb.Append("<h1>").Append(text).Append("</h1>"); break;
            case BlockTypes.Heading2: sb.Append("<h2>").Append(text).Append("</h2>"); break;
            case BlockTypes.Heading3: sb.Append("<h3>").Append(text).Append("</h3>"); break;
            case BlockTypes.Toggle or BlockTypes.ToggleHeading1 or BlockTypes.ToggleHeading2 or BlockTypes.ToggleHeading3:
            {
                var h = b.Type switch { BlockTypes.ToggleHeading1 => "h1", BlockTypes.ToggleHeading2 => "h2", BlockTypes.ToggleHeading3 => "h3", _ => null };
                sb.Append("<ul class=\"toggle\"><li><details open=\"\"><summary>").Append(h is null ? text : $"<{h}>{text}</{h}>").Append("</summary>");
                Children(page, b.Id, sb);
                sb.Append("</details></li></ul>");
                return;
            }
            case BlockTypes.Quote: sb.Append("<blockquote>").Append(text).Append("</blockquote>"); break;
            case BlockTypes.Callout:
                sb.Append("<figure class=\"callout\"><div><span class=\"icon\">").Append(H(props["icon"]?.GetValue<string>() ?? "💡")).Append("</span></div><div><p>").Append(text).Append("</p>");
                Children(page, b.Id, sb);
                sb.Append("</div></figure>");
                return;
            case BlockTypes.Divider: sb.Append("<hr/>"); break;
            case BlockTypes.Code:
                sb.Append("<pre class=\"code\"><code class=\"language-").Append(H(props["language"]?.GetValue<string>() ?? "plain")).Append("\">")
                  .Append(H(b.Content.PlainText)).Append("</code></pre>");
                break;
            case BlockTypes.Equation:
                sb.Append("<figure class=\"equation\"><annotation encoding=\"application/x-tex\">").Append(H(props["expression"]?.GetValue<string>() ?? "")).Append("</annotation></figure>");
                break;
            case BlockTypes.Toc: sb.Append("<nav class=\"table_of_contents\"></nav>"); break;
            case BlockTypes.Table:
                sb.Append("<table class=\"simple-table\"><tbody>");
                foreach (var row in ws.Blocks.GetChildren(b.Id))
                {
                    sb.Append("<tr>");
                    foreach (var c in (row.Props["cells"] as System.Text.Json.Nodes.JsonArray) ?? []) sb.Append("<td>").Append(H(c?.GetValue<string>() ?? "")).Append("</td>");
                    sb.Append("</tr>");
                }
                sb.Append("</tbody></table>");
                return;
            case BlockTypes.Image:
            case BlockTypes.File:
            {
                var link = _plan.CopyAsset(_root, page, props["src"]?.GetValue<string>(), _copied);
                if (link is null) break;
                var name = H(props["name"]?.GetValue<string>() ?? "file");
                var caption = props["caption"]?.GetValue<string>() is { Length: > 0 } c ? $"<figcaption>{H(c)}</figcaption>" : "";
                sb.Append(b.Type == BlockTypes.Image
                    ? $"<figure class=\"image\"><a href=\"{link}\"><img src=\"{link}\" alt=\"{name}\"/></a>{caption}</figure>"
                    : $"<figure><div class=\"source\"><a href=\"{link}\">{name}</a></div>{caption}</figure>");
                break;
            }
            case BlockTypes.Bookmark:
            {
                var url = H(props["url"]?.GetValue<string>() ?? "");
                sb.Append("<figure class=\"bookmark source\"><a href=\"").Append(url).Append("\">").Append(url).Append("</a></figure>");
                break;
            }
            case BlockTypes.LinkToPage:
                if (PageLinks.TargetOf(b) is { } linked)
                {
                    var href = _plan.Entries.TryGetValue(linked, out var linkedTarget) ? ExportPlan.Relative(page.RelPath, linkedTarget.RelPath) : "#";
                    sb.Append("<figure class=\"link-to-page\"><a href=\"").Append(href).Append("\">").Append(H(ws.Blocks.GetTitle(linked))).Append("</a></figure>");
                }
                break;
            case BlockTypes.Page:
            case BlockTypes.Database:
                if (_plan.Entries.TryGetValue(b.Id, out var target))
                    sb.Append("<figure class=\"link-to-page\"><a href=\"").Append(ExportPlan.Relative(page.RelPath, target.RelPath)).Append("\">")
                      .Append(H(ws.Blocks.GetTitle(b.Id))).Append("</a></figure>");
                return;
            case BlockTypes.LinkedView:
                if (props["database"]?.GetValue<string>() is { } dbId && _plan.Entries.TryGetValue(dbId, out var db))
                    sb.Append("<figure class=\"link-to-page\"><a href=\"").Append(ExportPlan.Relative(page.RelPath, db.RelPath)).Append("\">").Append(H(ws.Blocks.GetTitle(dbId))).Append("</a></figure>");
                return;
            case BlockTypes.ColumnList:
                sb.Append("<div class=\"column-list\">");
                foreach (var col in ws.Blocks.GetChildren(b.Id)) { sb.Append("<div class=\"column\">"); Children(page, col.Id, sb); sb.Append("</div>"); }
                sb.Append("</div>");
                return;
            case BlockTypes.SyncedSource: Children(page, b.Id, sb); return;
            case BlockTypes.SyncedRef: if (props["source"]?.GetValue<string>() is { } s) Children(page, s, sb); return;
            default: sb.Append("<p>").Append(text).Append("</p>"); break;
        }
        if (ws.Blocks.GetChildren(b.Id).Count > 0) { sb.Append("<div class=\"indented\">"); Children(page, b.Id, sb); sb.Append("</div>"); }
    }

    private string Inline(ExportPlan.Entry page, RichText rt)
    {
        var sb = new StringBuilder();
        foreach (var s in rt.Spans)
        {
            if (s.Equation is not null)
            {
                sb.Append("<span class=\"notion-text-equation-token\"><annotation encoding=\"application/x-tex\">").Append(H(s.Equation)).Append("</annotation></span>");
                continue;
            }
            if (s.Mention is not null)
            {
                sb.Append(_plan.Entries.TryGetValue(s.Mention, out var t)
                    ? $"<a href=\"{ExportPlan.Relative(page.RelPath, t.RelPath)}\">{H(s.Text)}</a>"
                    : H(s.Text));
                continue;
            }
            var m = s.EffectiveMarks;
            var html = H(s.Text).Replace("\n", "<br/>");
            if (m.Code) html = $"<code>{html}</code>";
            if (m.Strike) html = $"<del>{html}</del>";
            if (m.Underline) html = $"<u>{html}</u>";
            if (m.Italic) html = $"<em>{html}</em>";
            if (m.Bold) html = $"<strong>{html}</strong>";
            if (m.Color is not null) html = $"<mark class=\"highlight-{H(m.Color)}\">{html}</mark>";
            else if (m.Bg is not null) html = $"<mark class=\"highlight-{H(m.Bg)}_background\">{html}</mark>";
            if (m.Link is not null) html = $"<a href=\"{H(m.Link)}\">{html}</a>";
            sb.Append(html);
        }
        return sb.ToString();
    }
}

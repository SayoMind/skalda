using System.Text.Json.Nodes;
using Skalda.Core.Model;

namespace Skalda.Core.NotionCompat;

/// <summary>
/// Reads a page from Notion's HTML export: title (h1.page-title or &lt;title&gt;), icon, and the blocks of
/// div.page-body. Database tables (table.collection-content) become a <c>__collection__</c> block that the
/// importer turns into an inline database.
/// </summary>
public static class NotionHtml
{
    public const string CollectionType = "__collection__";

    public sealed record HtmlPage(string? Title, string? Icon, List<ImportBlock> Blocks);

    public static HtmlPage Parse(string html, IImportLinks links)
    {
        var doc = HtmlDom.Parse(html);
        var title = doc.Find(n => n.Tag == "h1" && n.HasClass("page-title"))?.InnerText.Trim()
                    ?? doc.Find(n => n.Tag == "title")?.InnerText.Trim();
        var icon = doc.Find(n => n.HasClass("page-header-icon"))?.InnerText.Trim();
        var body = doc.Find(n => n.HasClass("page-body"))
                   ?? doc.Find(n => n.Tag == "article")
                   ?? doc.Find(n => n.Tag == "body")
                   ?? doc;
        var blocks = new Converter(links).Blocks(body);
        // a full-page database export has the collection table outside .page-body
        if (body.Find(n => n.Tag == "table" && n.HasClass("collection-content")) is null
            && doc.Find(n => n.Tag == "table" && n.HasClass("collection-content")) is { } table)
            blocks.Add(new Converter(links).Collection(table));
        return new HtmlPage(title, string.IsNullOrWhiteSpace(icon) ? null : icon, blocks);
    }

    private sealed class Converter(IImportLinks links)
    {
        public List<ImportBlock> Blocks(HtmlNode container)
        {
            var result = new List<ImportBlock>();
            foreach (var n in container.Children) Convert(n, result);
            return result;
        }

        private void Convert(HtmlNode n, List<ImportBlock> into)
        {
            if (n.IsText)
            {
                if (n.Text.Trim().Length > 0) into.Add(new ImportBlock(BlockTypes.Paragraph, RichText.Plain(n.Text.Trim())));
                return;
            }
            switch (n.Tag)
            {
                case "header" or "style" or "script" or "head" or "title" or "meta": return;
                case not null when n.HasClass("collection-title"): return; // used as the database title
                case "h1": into.Add(Heading(n, n.HasClass("page-title") ? BlockTypes.Heading1 : BlockTypes.Heading1)); return;
                case "h2": into.Add(Heading(n, BlockTypes.Heading2)); return;
                case "h3" or "h4" or "h5" or "h6": into.Add(Heading(n, BlockTypes.Heading3)); return;
                case "p":
                    if (n.Find(c => c.Tag == "img") is not null && Inline(n).IsEmpty) { foreach (var c in n.Children) Convert(c, into); return; }
                    into.Add(new ImportBlock(BlockTypes.Paragraph, Inline(n)));
                    return;
                case "hr": into.Add(new ImportBlock(BlockTypes.Divider)); return;
                case "blockquote": into.Add(new ImportBlock(BlockTypes.Quote, Inline(n))); return;
                case "pre":
                {
                    var code = n.Find(c => c.Tag == "code") ?? n;
                    var lang = (code["class"] ?? "").Split(' ').FirstOrDefault(c => c.StartsWith("language-", StringComparison.Ordinal))?[9..].ToLowerInvariant() ?? "plain";
                    into.Add(new ImportBlock(BlockTypes.Code, RichText.Plain(code.InnerText.Trim('\n')), new JsonObject { ["language"] = lang.Length == 0 ? "plain" : lang }));
                    return;
                }
                case "ul" or "ol":
                    List(n, into);
                    return;
                case "details":
                    into.Add(Toggle(n));
                    return;
                case "figure":
                    Figure(n, into);
                    return;
                case "img":
                    into.Add(Media(BlockTypes.Image, n["src"] ?? "", n["alt"] ?? ""));
                    return;
                case "table":
                    into.Add(n.HasClass("collection-content") ? Collection(n) : SimpleTable(n));
                    return;
                case "nav" when n.HasClass("table_of_contents"):
                    into.Add(new ImportBlock(BlockTypes.Toc));
                    return;
                case "div" when n.HasClass("column-list"):
                {
                    var list = new ImportBlock(BlockTypes.ColumnList);
                    var cols = n.Elements.Where(c => c.HasClass("column")).ToList();
                    foreach (var col in cols)
                    {
                        var column = new ImportBlock(BlockTypes.Column, null, new JsonObject { ["ratio"] = 1.0 / Math.Max(1, cols.Count) });
                        column.Children.AddRange(Blocks(col));
                        if (column.Children.Count == 0) column.Children.Add(new ImportBlock(BlockTypes.Paragraph));
                        list.Children.Add(column);
                    }
                    if (list.Children.Count > 0) into.Add(list);
                    return;
                }
                case "a" when n["href"] is { } href && !NotionMarkdown.IsWebLink(href) && links.PageId(href) is { } pageId:
                    into.Add(ImportBlock.ChildRef(pageId));
                    return;
                default:
                    foreach (var c in n.Children) Convert(c, into); // div, span, section, article…
                    return;
            }
        }

        private ImportBlock Heading(HtmlNode n, string type) => new(type, Inline(n));

        private void List(HtmlNode list, List<ImportBlock> into)
        {
            var todo = list.HasClass("to-do-list");
            var toggle = list.HasClass("toggle");
            foreach (var li in list.Elements.Where(e => e.Tag == "li"))
            {
                if (toggle || li.Find(c => c.Tag == "details") is { } && li.Elements.FirstOrDefault()?.Tag == "details")
                {
                    if (li.Find(c => c.Tag == "details") is { } det) into.Add(Toggle(det));
                    continue;
                }
                ImportBlock item;
                if (todo)
                {
                    var checkedBox = li.Find(c => c.HasClass("checkbox-on")) is not null;
                    var textNode = li.Find(c => c.Tag == "span" && ((c["class"] ?? "").StartsWith("to-do-children", StringComparison.Ordinal))) ?? li;
                    item = new ImportBlock(BlockTypes.Todo, Inline(textNode, skipBlocks: true), new JsonObject { ["checked"] = checkedBox });
                }
                else
                {
                    item = new ImportBlock(list.Tag == "ol" ? BlockTypes.Numbered : BlockTypes.Bulleted, Inline(li, skipBlocks: true));
                }
                foreach (var nested in li.Elements.Where(e => e.Tag is "ul" or "ol" or "details" or "figure" or "pre" or "blockquote" || e.HasClass("indented")))
                {
                    if (nested.HasClass("indented")) item.Children.AddRange(Blocks(nested));
                    else Convert(nested, item.Children);
                }
                into.Add(item);
            }
        }

        private ImportBlock Toggle(HtmlNode details)
        {
            var summary = details.Elements.FirstOrDefault(e => e.Tag == "summary");
            var heading = summary?.Elements.FirstOrDefault(e => e.Tag is "h1" or "h2" or "h3");
            var type = heading?.Tag switch { "h1" => BlockTypes.ToggleHeading1, "h2" => BlockTypes.ToggleHeading2, "h3" => BlockTypes.ToggleHeading3, _ => BlockTypes.Toggle };
            var block = new ImportBlock(type, summary is null ? RichText.Empty : Inline(heading ?? summary));
            foreach (var c in details.Children.Where(c => c != summary))
            {
                if (c.Tag == "div" && c.HasClass("indented")) block.Children.AddRange(Blocks(c));
                else Convert(c, block.Children);
            }
            return block;
        }

        private void Figure(HtmlNode f, List<ImportBlock> into)
        {
            if (f.HasClass("callout"))
            {
                var icon = f.Find(c => c.HasClass("icon"))?.InnerText.Trim() ?? "💡";
                var textDiv = f.Elements.LastOrDefault() ?? f;
                var callout = new ImportBlock(BlockTypes.Callout, null, new JsonObject { ["icon"] = icon.Length == 0 ? "💡" : icon });
                var inner = Blocks(textDiv);
                if (inner.Count > 0 && inner[0].Type == BlockTypes.Paragraph) { callout.Content = inner[0].Content; inner.RemoveAt(0); }
                else if (inner.Count == 0) callout.Content = RichText.Plain(textDiv.InnerText.Trim());
                callout.Children.AddRange(inner);
                into.Add(callout);
                return;
            }
            if (f.HasClass("equation"))
            {
                var tex = f.Find(c => c.Tag == "annotation")?.InnerText.Trim() ?? f.InnerText.Trim();
                into.Add(new ImportBlock(BlockTypes.Equation, null, new JsonObject { ["expression"] = tex }));
                return;
            }
            if (f.HasClass("link-to-page"))
            {
                var a = f.Find(c => c.Tag == "a");
                if (a?["href"] is { } href && links.PageId(href) is { } id) { into.Add(ImportBlock.ChildRef(id)); return; }
            }
            if (f.HasClass("bookmark") || f.HasClass("embed"))
            {
                var url = f.Find(c => c.Tag == "a")?["href"];
                if (url is not null) { into.Add(new ImportBlock(BlockTypes.Bookmark, null, new JsonObject { ["url"] = url })); return; }
            }
            var img = f.Find(c => c.Tag == "img");
            var caption = f.Find(c => c.Tag == "figcaption")?.InnerText.Trim() ?? "";
            if (img is not null) { into.Add(Media(BlockTypes.Image, img["src"] ?? "", caption)); return; }
            var file = f.Find(c => c.Tag == "a");
            if (file?["href"] is { } fileHref && !NotionMarkdown.IsWebLink(fileHref)) { into.Add(Media(BlockTypes.File, fileHref, file.InnerText.Trim())); return; }
            foreach (var c in f.Children) Convert(c, into);
        }

        private ImportBlock Media(string type, string src, string caption)
        {
            if (src.StartsWith("data:", StringComparison.Ordinal) || src.Length == 0) return new ImportBlock(BlockTypes.Paragraph, RichText.Plain(caption));
            if (NotionMarkdown.IsWebLink(src)) return new ImportBlock(BlockTypes.Bookmark, null, new JsonObject { ["url"] = src, ["caption"] = caption });
            var asset = links.Asset(src);
            if (asset is null) return new ImportBlock(BlockTypes.Paragraph, RichText.Plain($"[missing file: {Uri.UnescapeDataString(src)}]"));
            return new ImportBlock(type, null, new JsonObject { ["src"] = asset, ["name"] = Uri.UnescapeDataString(Path.GetFileName(src)), ["caption"] = caption });
        }

        private static ImportBlock SimpleTable(HtmlNode table)
        {
            var rows = table.Descendants().Where(d => d.Tag == "tr").Select(tr => tr.Elements.Where(c => c.Tag is "td" or "th").Select(c => c.InnerText.Trim()).ToList()).ToList();
            var columns = Math.Max(1, rows.Count == 0 ? 1 : rows.Max(r => r.Count));
            var block = new ImportBlock(BlockTypes.Table, null, new JsonObject { ["columns"] = columns, ["header_row"] = table.Find(c => c.Tag == "thead" || c.Tag == "th") is not null });
            foreach (var r in rows)
                block.Children.Add(new ImportBlock(BlockTypes.TableRow, null, new JsonObject
                {
                    ["cells"] = new JsonArray(Enumerable.Range(0, columns).Select(c => (JsonNode)JsonValue.Create(c < r.Count ? r[c] : "")).ToArray()),
                }));
            return block;
        }

        /// <summary>A Notion database table: headers, row texts and the row page links (resolved later).</summary>
        public ImportBlock Collection(HtmlNode table)
        {
            var headers = table.Find(c => c.Tag == "thead")?.Descendants().Where(d => d.Tag == "th").Select(th => th.InnerText.Trim()).ToList() ?? [];
            var body = table.Find(c => c.Tag == "tbody") ?? table;
            var rows = new JsonArray();
            var rowLinks = new JsonArray();
            foreach (var tr in body.Elements.Where(e => e.Tag == "tr"))
            {
                var cells = tr.Elements.Where(c => c.Tag is "td" or "th").ToList();
                rows.Add(new JsonArray(cells.Select(c => (JsonNode)JsonValue.Create(c.InnerText.Trim())).ToArray()));
                var href = cells.FirstOrDefault()?.Find(c => c.Tag == "a")?["href"];
                rowLinks.Add(href is null ? null : (JsonNode?)JsonValue.Create(links.PageId(href)));
            }
            var title = table.Parent?.Find(c => c.HasClass("collection-title"))?.InnerText.Trim() ?? "";
            return new ImportBlock(CollectionType, RichText.Plain(title), new JsonObject
            {
                ["headers"] = new JsonArray(headers.Select(h => (JsonNode)JsonValue.Create(h)).ToArray()),
                ["rows"] = rows,
                ["rowIds"] = rowLinks,
            });
        }

        /// <summary>Inline content: text with bold/italic/underline/strike/code/links/mentions/equations/colors.</summary>
        private RichText Inline(HtmlNode n, bool skipBlocks = false)
        {
            var spans = new List<TextSpan>();
            Walk(n, Marks.None, spans, skipBlocks, top: true);
            // trim the outer whitespace HTML formatting adds
            if (spans.Count > 0 && spans[0].IsPlainRun) spans[0] = spans[0] with { Text = spans[0].Text.TrimStart() };
            if (spans.Count > 0 && spans[^1].IsPlainRun) spans[^1] = spans[^1] with { Text = spans[^1].Text.TrimEnd() };
            return RichText.From(spans);
        }

        private void Walk(HtmlNode n, Marks marks, List<TextSpan> spans, bool skipBlocks, bool top = false)
        {
            if (n.IsText) { spans.Add(new TextSpan(n.Text, marks)); return; }
            if (!top && skipBlocks && (n.Tag is "ul" or "ol" or "details" or "figure" or "pre" or "table" or "blockquote" || n.HasClass("indented") || n.HasClass("checkbox"))) return;
            if (n.Tag is "style" or "script") return;
            if (n.Tag == "br") { spans.Add(new TextSpan("\n", marks)); return; }
            if (n.HasClass("notion-text-equation-token") || n.Tag == "math")
            {
                var tex = n.Find(c => c.Tag == "annotation")?.InnerText.Trim() ?? n.InnerText.Trim();
                spans.Add(new TextSpan(tex, Equation: tex));
                return;
            }
            var m = marks;
            switch (n.Tag)
            {
                case "strong" or "b": m = m with { Bold = true }; break;
                case "em" or "i": m = m with { Italic = true }; break;
                case "u": m = m with { Underline = true }; break;
                case "del" or "s" or "strike": m = m with { Strike = true }; break;
                case "code": m = m with { Code = true }; break;
                case "mark":
                    var cls = (n["class"] ?? "").Split(' ').FirstOrDefault(c => c.StartsWith("highlight-", StringComparison.Ordinal))?[10..];
                    if (cls is not null) m = cls.EndsWith("_background", StringComparison.Ordinal) ? m with { Bg = cls[..^11] } : m with { Color = cls };
                    break;
                case "a" when n["href"] is { } href:
                    if (!NotionMarkdown.IsWebLink(href) && links.PageId(href) is { } pageId)
                    {
                        spans.Add(new TextSpan(n.InnerText.Trim(), Mention: pageId));
                        return;
                    }
                    m = m with { Link = href };
                    break;
            }
            foreach (var c in n.Children) Walk(c, m, spans, skipBlocks);
        }
    }
}

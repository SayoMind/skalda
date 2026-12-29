using System.Text;
using System.Text.Json.Nodes;
using Skalda.Core.Databases;
using Skalda.Core.Model;
using Skalda.Core.NotionCompat;

namespace Skalda.Core.Markdown;

internal sealed record MarkdownDatabase(MarkdownColumn[] Columns, MarkdownView[] Views);
internal sealed record MarkdownColumn(string Id, string Name, string Type, string Config, string Key);
internal sealed record MarkdownView(string Name, string Type, string Config, string Key);

public sealed record MarkdownExportResult(string Path, int Pages, int Databases, int Files, bool IsSingleFile);

/// <summary>
/// Exports pages as clean, standard Markdown that any editor (Obsidian, VS Code, GitHub) reads and that
/// <see cref="MarkdownImportService"/> imports back: <c>Title.md</c> per page (front matter with title, icon, cover and tags, then
/// the blocks), its subpages in a folder of the same name next to it, every picture or file once in <c>assets/</c> at the top with
/// relative links, internal page links rewritten as relative links between the files, file names cleaned of the characters Windows
/// forbids. Callouts are GitHub callouts (<c>&gt; [!TIP]</c>), toggles <c>&lt;details&gt;</c>, tables GFM tables; a database is a
/// GFM table of its rows (titles linked to one file per row card, its properties in the card's front matter).
/// </summary>
public sealed class MarkdownExportService(Workspace ws)
{
    private sealed record Entry(string PageId, string RelPath, string RelDir, bool IsDatabase);

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly List<Entry> _order = [];
    private readonly Dictionary<string, string> _assetPaths = new(StringComparer.OrdinalIgnoreCase); // hash → "assets/name.ext"
    private readonly HashSet<string> _usedPaths = new(StringComparer.OrdinalIgnoreCase);
    private string _root = "";
    private bool _textOnly;

    public const string AssetsFolder = "assets";

    /// <summary>True when the page (and, with <paramref name="includeSubpages"/>, its subpages) uses pictures or files.</summary>
    public bool UsesAssets(string pageId, bool includeSubpages)
    {
        var plan = new MarkdownExportService(ws);
        plan.Plan([pageId], includeSubpages);
        return plan._order.Any(e => plan.AssetsOf(e.PageId).Any());
    }

    /// <summary>
    /// Exports one page. <paramref name="output"/> ending in <c>.md</c> writes a single file (only possible without pictures,
    /// files and subpages); a <c>.zip</c> or a folder gets <c>Title.md</c>, its subpage folder and <c>assets/</c>.
    /// </summary>
    /// <param name="textOnly">Leave pictures, files and an image cover out (a single <c>.md</c> of a page that has some).</param>
    public MarkdownExportResult ExportPage(string pageId, string output, bool includeSubpages, bool textOnly = false)
    {
        if (ws.Blocks.Get(pageId) is not { IsPageLike: true }) throw new ArgumentException("Not a page.", nameof(pageId));
        _textOnly = textOnly;
        Plan([pageId], includeSubpages);
        if (output.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            if (_order.Count > 1 || !textOnly && _order.Any(e => AssetsOf(e.PageId).Any()))
                throw new InvalidOperationException("This page has pictures, files or subpages: export it as a folder or a .zip.");
            output = Path.GetFullPath(output);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            _root = Path.GetDirectoryName(output)!;
            var single = _order[0] with { RelPath = Path.GetFileName(output) };
            _entries[pageId] = single;
            File.WriteAllText(output, Render(single), new UTF8Encoding(false));
            return new MarkdownExportResult(output, single.IsDatabase ? 0 : 1, single.IsDatabase ? 1 : 0, 0, true);
        }
        return Write(output);
    }

    /// <summary>Exports several pages with all their subpages (a section of the tree) into a folder or a <c>.zip</c>.</summary>
    public MarkdownExportResult ExportPages(IEnumerable<string> rootIds, string output)
    {
        Plan(rootIds, includeSubpages: true);
        if (_order.Count == 0) throw new ArgumentException("Nothing to export.", nameof(rootIds));
        return Write(output);
    }

    /// <summary>Exports every page of the workspace (the trash excluded).</summary>
    public MarkdownExportResult ExportWorkspace(string output) =>
        ExportPages(ws.Blocks.GetChildren(null).Where(b => b.IsPageLike).Select(b => b.Id), output);

    private MarkdownExportResult Write(string output)
    {
        var path = ExportPlanWriter.Write(output, root =>
        {
            _root = root;
            foreach (var e in _order) Save(e.RelPath, Render(e));
        });
        return new MarkdownExportResult(path, _order.Count(e => !e.IsDatabase), _order.Count(e => e.IsDatabase), _assetPaths.Count, false);
    }

    private void Save(string relPath, string text)
    {
        var path = Path.Combine(_root, relPath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    // ================================================================== plan

    private void Plan(IEnumerable<string> rootIds, bool includeSubpages)
    {
        foreach (var id in rootIds) Add(id, "", includeSubpages, depth: 0);
    }

    private void Add(string pageId, string dir, bool includeSubpages, int depth)
    {
        var b = ws.Blocks.Get(pageId);
        if (b is null || !b.IsPageLike || _entries.ContainsKey(pageId)) return;
        var stem = UniqueStem(dir, SafeFileName(ws.Blocks.GetTitle(pageId)));
        var isDb = b.Type == BlockTypes.Database;
        var entry = new Entry(pageId, Join(dir, stem + ".md"), Join(dir, stem), isDb);
        _entries[pageId] = entry;
        _order.Add(entry);
        if (!includeSubpages && depth == 0 && !isDb) return;
        if (isDb)
        {
            if (!includeSubpages) return;
            foreach (var row in ws.Databases.GetRows(pageId)) Add(row.PageId, entry.RelDir, true, depth + 1);
            return;
        }
        foreach (var child in ws.Blocks.GetPageContent(pageId).Where(x => x.IsPageLike).OrderBy(x => x.SortKey, StringComparer.Ordinal))
            Add(child.Id, entry.RelDir, includeSubpages, depth + 1);
    }

    private string UniqueStem(string dir, string stem)
    {
        var candidate = stem;
        for (var n = 2; _usedPaths.Contains(Join(dir, candidate)) || (dir.Length == 0 && string.Equals(candidate, AssetsFolder, StringComparison.OrdinalIgnoreCase)); n++)
            candidate = $"{stem} ({n})";
        _usedPaths.Add(Join(dir, candidate));
        return candidate;
    }

    private static string Join(string dir, string name) => dir.Length == 0 ? name : dir + "/" + name;

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// A file name Windows accepts for any title: no <c>&lt;&gt;:"/\|?*</c> or control characters, no trailing dots or spaces, no
    /// reserved device names (CON, NUL, COM1…), at most 80 characters; "Untitled" when nothing is left.
    /// </summary>
    public static string SafeFileName(string title)
    {
        var sb = new StringBuilder(title.Length);
        foreach (var ch in title)
        {
            if (ch < 32 || ch is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*') sb.Append(' ');
            else sb.Append(ch);
        }
        var name = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > 80) name = name[..80];
        name = name.TrimEnd('.', ' ').TrimStart(' ');
        if (name.Length == 0) name = "Untitled";
        var stem = name.Split('.')[0];
        if (ReservedNames.Contains(stem)) name = "_" + name;
        return name;
    }

    // ================================================================== assets

    private IEnumerable<string> AssetsOf(string pageId)
    {
        if (ws.Blocks.GetPageMeta(pageId)?.Cover is { } cover && cover.StartsWith("asset:", StringComparison.Ordinal)) yield return cover;
        foreach (var b in ws.Blocks.GetPageContent(pageId))
            if (b.Type is BlockTypes.Image or BlockTypes.File && b.Props["src"]?.GetValue<string>() is { } src && src.StartsWith("asset:", StringComparison.Ordinal))
                yield return src;
            else if (b.Type == BlockTypes.Ink && b.Props["hash"]?.GetValue<string>() is { } hash)
                yield return "asset:" + hash;
    }

    /// <summary>Copies an asset to <c>assets/</c> once (by hash) and returns the link relative to <paramref name="fromRelPath"/>.</summary>
    private string? AssetLink(string fromRelPath, string? reference)
    {
        if (_textOnly) return null;
        var asset = ws.Assets.Resolve(reference);
        if (asset is null) return null;
        if (!_assetPaths.TryGetValue(asset.Hash, out var rel))
        {
            var original = asset.OriginalName.Length > 0 ? asset.OriginalName : asset.Hash[..12] + "." + asset.Ext;
            var ext = Path.GetExtension(original);
            var stem = SafeFileName(Path.GetFileNameWithoutExtension(original));
            var name = stem + ext;
            for (var n = 2; _assetPaths.ContainsValue(AssetsFolder + "/" + name); n++) name = $"{stem} ({n}){ext}";
            rel = AssetsFolder + "/" + name;
            var src = ws.Assets.GetPath(asset);
            if (!File.Exists(src)) return null;
            var target = Path.Combine(_root, AssetsFolder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(src, target, overwrite: true);
            _assetPaths[asset.Hash] = rel;
        }
        return Relative(fromRelPath, rel);
    }

    /// <summary>Relative link from the folder of <paramref name="fromRelPath"/> to <paramref name="toRelPath"/> (spaces as %20).</summary>
    public static string Relative(string fromRelPath, string toRelPath)
    {
        var from = fromRelPath.Split('/')[..^1];
        var to = toRelPath.Split('/');
        var common = 0;
        while (common < from.Length && common < to.Length - 1 && from[common] == to[common]) common++;
        var parts = Enumerable.Repeat("..", from.Length - common).Concat(to[common..]);
        return NotionNames.LinkPath(string.Join("/", parts));
    }

    /// <summary>A relative path without URL escaping (wiki links take plain paths).</summary>
    private static string RelativePlain(string fromRelPath, string toRelPath) => Uri.UnescapeDataString(Relative(fromRelPath, toRelPath));

    private string? PageLink(Entry from, string pageId) =>
        _entries.TryGetValue(pageId, out var target) ? Relative(from.RelPath, target.RelPath) : null;

    // ================================================================== rendering

    private string Render(Entry e)
    {
        var sb = new StringBuilder();
        var meta = ws.Blocks.GetPageMeta(e.PageId) ?? PageMeta.Default;
        var title = meta.Title.Length == 0 ? "Untitled" : meta.Title;
        sb.Append("---\n");
        sb.Append("title: ").Append(Frontmatter.Quote(title)).Append('\n');
        void Field(string key, string? value)
        {
            if (value != null) sb.Append(key).Append(": ").Append(Frontmatter.Quote(value)).Append('\n');
        }
        if (e.IsDatabase || ws.Databases.GetDatabaseOfRow(e.PageId) != null) Field("skalda_id", e.PageId);
        if (meta.Font != PageMeta.Default.Font) Field("font", meta.Font);
        Field("background", meta.Background);
        if (meta.HeadingSpacing != PageMeta.Default.HeadingSpacing) Field("heading_spacing", meta.HeadingSpacing);
        if (meta.SmallText) Field("small_text", "true");
        if (meta.FullWidth) Field("full_width", "true");
        if (e.IsDatabase)
        {
            var schema = new MarkdownDatabase(
                ws.Databases.GetProperties(e.PageId).Select(p => new MarkdownColumn(p.Id, p.Name, p.Type, p.ConfigJson, p.SortKey)).ToArray(),
                ws.Databases.GetViews(e.PageId).Select(v => new MarkdownView(v.Name, v.Type, v.ConfigJson, v.SortKey)).ToArray());
            Field("skalda_database", System.Text.Json.JsonSerializer.Serialize(schema));
        }
        if (meta.Icon is { Length: > 0 } icon && !icon.StartsWith("asset:", StringComparison.Ordinal)) sb.Append("icon: ").Append(Frontmatter.Quote(icon)).Append('\n');
        if (meta.Cover is { Length: > 0 } cover)
        {
            var value = cover.StartsWith("asset:", StringComparison.Ordinal) ? AssetLink(e.RelPath, cover) : cover;
            if (value is not null) sb.Append("cover: ").Append(Frontmatter.Quote(cover.StartsWith("asset:", StringComparison.Ordinal) ? Uri.UnescapeDataString(value) : value)).Append('\n');
        }
        if (ws.Blocks.Get(e.PageId)?.Props["tags"] is JsonArray tags && tags.Count > 0)
            sb.Append("tags: [").Append(string.Join(", ", tags.Select(t => Frontmatter.Quote(t?.GetValue<string>() ?? "")))).Append("]\n");
        if (ws.Databases.GetDatabaseOfRow(e.PageId) is { } db)
        {
            var fields = ws.Databases.GetProperties(db).Where(p => p.Type != PropertyTypes.Title).ToList();
            Field("skalda_values", System.Text.Json.JsonSerializer.Serialize(fields.ToDictionary(p => p.Id, p => ws.Databases.GetValueJson(e.PageId, p.Id))));
            foreach (var p in fields)
            {
                var text = CsvSchema.Text(ws.Databases.GetValue(e.PageId, p.Id), p);
                if (text.Length > 0) sb.Append(Frontmatter.Quote(p.Name)).Append(": ").Append(Frontmatter.Quote(text.Replace('\n', ' '))).Append('\n');
            }
        }
        sb.Append("---\n\n");
        sb.Append("# ").Append(Escape(title)).Append("\n\n");
        if (e.IsDatabase) RenderDatabase(e, sb);
        else RenderChildren(e, e.PageId, 0, sb);
        return sb.ToString().TrimEnd() + "\n";
    }

    private void RenderDatabase(Entry e, StringBuilder sb)
    {
        var props = ws.Databases.GetProperties(e.PageId);
        var rows = ws.Databases.GetRows(e.PageId);
        if (props.Count == 0) return;
        string Cell(string s) => Escape(s).Replace("|", "\\|").Replace("\n", " ");
        sb.Append("| ").Append(string.Join(" | ", props.Select(p => Cell(p.Name)))).Append(" |\n");
        sb.Append("| ").Append(string.Join(" | ", props.Select(_ => "---"))).Append(" |\n");
        foreach (var r in rows)
        {
            sb.Append("| ").Append(string.Join(" | ", props.Select(p =>
            {
                if (p.Type != PropertyTypes.Title) return Cell(CsvSchema.Text(ws.Databases.GetValue(r.PageId, p.Id), p));
                var name = Cell(r.Title.Length == 0 ? "Untitled" : r.Title);
                return PageLink(e, r.PageId) is { } link ? $"[{name}]({link})" : name;
            }))).Append(" |\n");
        }
        sb.Append('\n');
    }

    private void RenderChildren(Entry page, string parentId, int depth, StringBuilder sb)
    {
        var number = 0;
        foreach (var b in ws.Blocks.GetChildren(parentId))
        {
            number = b.Type == BlockTypes.Numbered ? number + 1 : 0;
            Render(page, b, depth, number, sb);
        }
    }

    private void Render(Entry page, Block b, int depth, int number, StringBuilder sb)
    {
        var pad = new string(' ', depth * 4);
        var props = b.Props;
        string Inl() => Inline(page, b.Content);
        void Line(string text) => sb.Append(pad).Append(text.Replace("\n", "\n" + pad)).Append("\n\n");

        switch (b.Type)
        {
            case BlockTypes.Heading1: Line("# " + Inl()); break;
            case BlockTypes.Heading2: Line("## " + Inl()); break;
            case BlockTypes.Heading3: Line("### " + Inl()); break;
            case BlockTypes.Bulleted: Line("- " + Inl()); break;
            case BlockTypes.Numbered: Line($"{Math.Max(1, number)}. " + Inl()); break;
            case BlockTypes.Todo: Line((props["checked"]?.GetValue<bool>() == true ? "- [x] " : "- [ ] ") + Inl()); break;
            case BlockTypes.Quote: Line("> " + Inl().Replace("\n", "\n> ")); break;
            case BlockTypes.Toggle or BlockTypes.ToggleHeading1 or BlockTypes.ToggleHeading2 or BlockTypes.ToggleHeading3:
            {
                var level = b.Type switch { BlockTypes.ToggleHeading1 => "# ", BlockTypes.ToggleHeading2 => "## ", BlockTypes.ToggleHeading3 => "### ", _ => "" };
                sb.Append(pad).Append("<details>\n").Append(pad).Append("<summary>").Append(level).Append(Inl().Replace("\n", " ")).Append("</summary>\n\n");
                RenderChildren(page, b.Id, depth, sb);
                sb.Append(pad).Append("</details>\n\n");
                return;
            }
            case BlockTypes.Callout:
            {
                var icon = props["icon"]?.GetValue<string>() ?? "💡";
                var kind = NotionMarkdown.CalloutKindFor(icon);
                var inner = new StringBuilder();
                inner.Append(Inl()).Append("\n\n");
                RenderChildren(page, b.Id, 0, inner);
                sb.Append(pad).Append("> [!").Append(kind.Length == 0 ? "NOTE" : kind).Append(']').Append(kind.Length == 0 ? " " + icon : "").Append('\n');
                foreach (var l in inner.ToString().TrimEnd().Split('\n'))
                    sb.Append(pad).Append(l.Length == 0 ? ">" : "> " + l).Append('\n');
                sb.Append('\n');
                return;
            }
            case BlockTypes.Divider: Line("---"); break;
            case BlockTypes.Code:
            {
                var fence = b.Content.PlainText.Contains("```") ? "````" : "```";
                sb.Append(pad).Append(fence).Append(Lang(props["language"]?.GetValue<string>())).Append('\n');
                foreach (var l in b.Content.PlainText.Split('\n')) sb.Append(pad).Append(l).Append('\n');
                sb.Append(pad).Append(fence).Append("\n\n");
                break;
            }
            case BlockTypes.Equation:
                sb.Append(pad).Append("$$\n").Append(pad).Append(props["expression"]?.GetValue<string>() ?? b.Content.PlainText).Append('\n').Append(pad).Append("$$\n\n");
                break;
            case BlockTypes.Toc: break;
            case BlockTypes.Table: RenderTable(b, pad, sb); return;
            case BlockTypes.Ink:
            {
                var hash = props["hash"]?.GetValue<string>();
                var link = AssetLink(page.RelPath, "asset:" + hash);
                if (link != null) Line($"![skalda-ink]({link})");
                break;
            }
            case BlockTypes.Image:
            case BlockTypes.File:
            {
                var link = AssetLink(page.RelPath, props["src"]?.GetValue<string>());
                if (link is null) break;
                var name = props["name"]?.GetValue<string>() ?? "file";
                var caption = props["caption"]?.GetValue<string>() is { Length: > 0 } cap ? cap : name;
                Line((b.Type == BlockTypes.Image ? "!" : "") + $"[{Escape(caption)}]({link})");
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
                if (PageLink(page, b.Id) is { } sub) Line($"[{Escape(TitleOf(b.Id))}]({sub})");
                return; // its content is in its own file
            case BlockTypes.LinkToPage:
            {
                var linked = PageLinks.TargetOf(b);
                if (linked is null) break;
                // an embed (Obsidian's ![[note]]) tells a link-to-page block apart from the line that places a subpage
                Line(_entries.TryGetValue(linked, out var target)
                    ? $"![[{RelativePlain(page.RelPath, target.RelPath)}|{TitleOf(linked)}]]"
                    : $"[[{TitleOf(linked)}]]");
                break;
            }
            case BlockTypes.LinkedView:
            {
                var dbId = props["database"]?.GetValue<string>();
                if (dbId is not null) Line(PageLink(page, dbId) is { } l ? $"[{Escape(TitleOf(dbId))}]({l})" : Escape(TitleOf(dbId)));
                return;
            }
            case BlockTypes.ColumnList or BlockTypes.Column or BlockTypes.SyncedSource:
                RenderChildren(page, b.Id, depth, sb);
                return;
            case BlockTypes.SyncedRef:
                if (props["source"]?.GetValue<string>() is { } src) RenderChildren(page, src, depth, sb);
                return;
            default:
                Line(b.Content.IsEmpty ? "&nbsp;" : Inl());
                break;
        }
        RenderChildren(page, b.Id, depth + 1, sb);
    }

    private string TitleOf(string pageId) => ws.Blocks.GetTitle(pageId) is { Length: > 0 } t ? t : "Untitled";

    private void RenderTable(Block table, string pad, StringBuilder sb)
    {
        var rows = ws.Blocks.GetChildren(table.Id).Select(r => (r.Props["cells"] as JsonArray)?.Select(c => c?.GetValue<string>() ?? "").ToList() ?? []).ToList();
        if (rows.Count == 0) return;
        var cols = Math.Max(1, rows.Max(r => r.Count));
        string Row(List<string> r) => "| " + string.Join(" | ", Enumerable.Range(0, cols).Select(c => c < r.Count ? Escape(r[c]).Replace("|", "\\|").Replace("\n", " ") : "")) + " |";
        sb.Append(pad).Append(Row(rows[0])).Append('\n');
        sb.Append(pad).Append("| ").Append(string.Join(" | ", Enumerable.Repeat("---", cols))).Append(" |\n");
        foreach (var r in rows.Skip(1)) sb.Append(pad).Append(Row(r)).Append('\n');
        sb.Append('\n');
    }

    private string Inline(Entry page, RichText rt)
    {
        var sb = new StringBuilder();
        foreach (var s in rt.Spans)
        {
            if (s.Equation is not null) { sb.Append('$').Append(s.Equation).Append('$'); continue; }
            if (s.Mention is not null)
            {
                sb.Append(PageLink(page, s.Mention) is { } link ? $"[{Escape(s.Text)}]({link})" : $"[[{TitleOf(s.Mention)}]]");
                continue;
            }
            var m = s.EffectiveMarks;
            var t = m.Code ? s.Text.Replace("`", "'") : Escape(s.Text);
            var lead = t.Length - t.TrimStart().Length;
            var trail = t.Length - t.TrimEnd().Length;
            var core = t.Trim();
            if (core.Length > 0)
            {
                if (m.Code) core = $"`{core}`";
                if (m.Strike) core = $"~~{core}~~";
                if (m.Italic) core = $"*{core}*";
                if (m.Bold) core = $"**{core}**";
                if (m.Link is not null)
                    core = PageLinks.TryParse(m.Link, out var target) && PageLink(page, target) is { } rel ? $"[{core}]({rel})" : $"[{core}]({m.Link})";
                if (m.Underline) core = $"<u>{core}</u>";
            }
            if (core.Length == 0) sb.Append(t);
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

/// <summary>Writes an export to a folder, or to a temp folder that is zipped when the output ends with <c>.zip</c>.</summary>
internal static class ExportPlanWriter
{
    public static string Write(string output, Action<string> writeTo)
    {
        output = Path.GetFullPath(output);
        if (!output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(output);
            writeTo(output);
            return output;
        }
        var temp = Path.Combine(Path.GetTempPath(), "skalda-md-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            writeTo(temp);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            var tmpZip = output + $".{Guid.NewGuid():N}.tmp";
            try
            {
                System.IO.Compression.ZipFile.CreateFromDirectory(temp, tmpZip, System.IO.Compression.CompressionLevel.Optimal, includeBaseDirectory: false);
                File.Move(tmpZip, output, overwrite: true);
            }
            finally
            {
                if (File.Exists(tmpZip)) try { File.Delete(tmpZip); } catch (IOException) { }
            }
            return output;
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }
}

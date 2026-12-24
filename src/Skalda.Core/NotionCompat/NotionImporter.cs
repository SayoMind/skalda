using System.IO.Compression;
using System.Text.Json.Nodes;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Ordering;

namespace Skalda.Core.NotionCompat;

public sealed record ImportResult(IReadOnlyList<string> RootIds, int Pages, int Databases, int Rows, int Blocks, int Files, IReadOnlyList<string> Warnings);

/// <summary>
/// Imports a Notion export: a .zip (also zips nested in the zip), a folder, or a single .md/.csv/.html file.
/// Pages and subpages come from "Title id" names and their sibling folders, databases from CSV (types are
/// inferred) or HTML collection tables, row page content from the row .md/.html files, and attachments go into
/// the vault's asset store. Links between exported pages become page mentions. The whole import is one undo
/// step and is rolled back if anything fails.
/// </summary>
public sealed class NotionImporter(Workspace workspace, Editor editor)
{
    private sealed class Node
    {
        public required string File { get; init; }
        public required bool IsDatabase { get; init; }
        public string Id { get; } = Ids.New();
        public required string Title { get; init; }
        public string? ChildDir { get; init; }
        public List<Node> Children { get; } = [];
        public bool Created { get; set; }
        public bool IsHtml => File.EndsWith(".html", StringComparison.OrdinalIgnoreCase);
    }

    private readonly Workspace _ws = workspace;
    private readonly Dictionary<string, Node> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _assets = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _warnings = [];
    private string? _importRootDir;
    private int _pages, _dbs, _rows, _blocks, _files;

    private DatabaseService Db => _ws.Databases;

    public ImportResult Import(string path, string? parentId = null)
    {
        path = Path.GetFullPath(path);
        string? temp = null;
        try
        {
            string dir;
            IReadOnlyList<Node> roots;
            if (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                temp = Path.Combine(Path.GetTempPath(), "skalda-import-" + Guid.NewGuid().ToString("N"));
                Extract(path, temp, depth: 0);
                dir = temp;
                _importRootDir = Path.GetFullPath(dir);
                roots = Plan(UnwrapSingleFolder(dir));
            }
            else if (Directory.Exists(path))
            {
                _importRootDir = Path.GetFullPath(path);
                roots = Plan(path);
            }
            else if (File.Exists(path))
            {
                dir = Path.GetDirectoryName(path)!;
                _importRootDir = Path.GetFullPath(dir);
                var node = MakeNode(path);
                roots = node is null ? [] : [node];
            }
            else throw new FileNotFoundException("Nothing to import at this path.", path);

            if (roots.Count == 0) throw new InvalidDataException("No Notion pages (.md, .csv or .html) were found.");
            var ids = editor.Group("Import", () =>
            {
                var created = new List<string>();
                var keys = FractionalIndex.Sequence(LastKey(parentId), null, roots.Count);
                for (var i = 0; i < roots.Count; i++)
                {
                    CreateNode(roots[i], parentId, keys[i], inline: false);
                    created.Add(roots[i].Id);
                }
                return created;
            });
            return new ImportResult(ids, _pages, _dbs, _rows, _blocks, _files, _warnings);
        }
        finally
        {
            if (temp is not null) try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    private string? LastKey(string? parentId) => _ws.Blocks.GetChildren(parentId).LastOrDefault()?.SortKey;

    // ================================================================== zip

    /// <summary>Most data one import may unpack in total (all nested zips together).</summary>
    public long MaxUnpackedBytes { get; init; } = ZipLimits.DefaultMaxUnpackedBytes;

    private long _unpacked;

    private void Extract(string zipPath, string target, int depth)
    {
        Directory.CreateDirectory(target);
        var root = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(zipPath);
        ZipLimits.Check(zip, MaxUnpackedBytes - _unpacked);
        foreach (var e in zip.Entries)
        {
            var dest = Path.GetFullPath(Path.Combine(target, e.FullName));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { _warnings.Add($"Skipped unsafe path {e.FullName}"); continue; }
            if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) { Directory.CreateDirectory(dest); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            _unpacked += ZipLimits.ExtractTo(e, dest, MaxUnpackedBytes - _unpacked);
        }
        // Notion splits big exports into "Export-…-Part-1.zip" inside the downloaded zip
        if (depth < 2)
        {
            foreach (var inner in Directory.GetFiles(target, "*.zip", SearchOption.TopDirectoryOnly))
            {
                Extract(inner, Path.Combine(target, Path.GetFileNameWithoutExtension(inner)), depth + 1);
                File.Delete(inner);
            }
        }
    }

    /// <summary>Exports often wrap everything in one folder; descend through single-folder levels.</summary>
    private static string UnwrapSingleFolder(string dir)
    {
        while (Directory.GetFiles(dir).Length == 0 && Directory.GetDirectories(dir) is [var only]) dir = only;
        return dir;
    }

    // ================================================================== planning

    private static bool IsPageFile(string f) =>
        Path.GetExtension(f).ToLowerInvariant() is ".md" or ".csv" or ".html";

    private List<Node> Plan(string dir)
    {
        var files = Directory.GetFiles(dir).Where(IsPageFile).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        var stems = files.GroupBy(f => StemOf(f), StringComparer.OrdinalIgnoreCase);
        var nodes = new List<Node>();
        foreach (var g in stems)
        {
            // a database: prefer "_all.csv" (all rows) over the view-filtered csv; an .md with the same stem is ignored
            var csv = g.FirstOrDefault(f => f.EndsWith("_all.csv", StringComparison.OrdinalIgnoreCase)) ?? g.FirstOrDefault(f => f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase));
            var file = csv ?? g.FirstOrDefault(f => f.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) ?? g.First();
            if (MakeNode(file) is { } node)
            {
                nodes.Add(node);
                foreach (var alias in g) _byPath[alias] = node; // links to either csv point to the database
            }
        }
        return nodes;
    }

    private static string StemOf(string file)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        return stem.EndsWith("_all", StringComparison.Ordinal) ? stem[..^4] : stem;
    }

    private Node? MakeNode(string file)
    {
        var dir = Path.GetDirectoryName(file)!;
        var stem = StemOf(file);
        var childDir = Path.Combine(dir, stem);
        var node = new Node
        {
            File = file,
            IsDatabase = file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase),
            Title = NotionNames.TitleOf(file),
            ChildDir = Directory.Exists(childDir) ? childDir : null,
        };
        _byPath[file] = node;
        if (node.ChildDir is not null) node.Children.AddRange(Plan(node.ChildDir));
        return node;
    }

    // ================================================================== links

    private sealed class Links(NotionImporter imp, string baseDir) : IImportLinks
    {
        private string? Resolve(string link)
        {
            if (NotionMarkdown.IsWebLink(link) || link.StartsWith('#')) return null;
            var clean = link.Split('#', '?')[0];
            if (string.IsNullOrWhiteSpace(clean)) return null;
            try
            {
                clean = Uri.UnescapeDataString(clean).Replace('/', Path.DirectorySeparatorChar);
                if (Path.IsPathRooted(clean) || clean.StartsWith('\\') || clean.StartsWith('/'))
                {
                    imp._warnings.Add($"Blocked unsafe external path: {link}");
                    return null;
                }
                var full = Path.GetFullPath(Path.Combine(baseDir, clean));
                var boundary = Path.GetFullPath(imp._importRootDir ?? baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!full.StartsWith(boundary, StringComparison.OrdinalIgnoreCase))
                {
                    imp._warnings.Add($"Blocked path traversal outside import root: {link}");
                    return null;
                }
                return full;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UriFormatException) { return null; }
        }

        public string? PageId(string link) => Resolve(link) is { } p && imp._byPath.TryGetValue(p, out var n) ? n.Id : null;

        public string? Asset(string link)
        {
            var p = Resolve(link);
            if (p is null) return null;
            if (imp._assets.TryGetValue(p, out var cached)) return cached;
            string? reference = null;
            if (File.Exists(p))
            {
                reference = imp._ws.Assets.Import(p).Reference;
                imp._files++;
            }
            else imp._warnings.Add($"Missing file: {link}");
            imp._assets[p] = reference;
            return reference;
        }
    }

    // ================================================================== creation

    private void CreateNode(Node node, string? parentId, string key, bool inline)
    {
        if (node.Created) return;
        node.Created = true;
        if (node.IsDatabase) { CreateDatabase(node, parentId, key, inline); return; }

        string text;
        try { text = File.ReadAllText(node.File); }
        catch (IOException ex) { _warnings.Add($"Could not read {Path.GetFileName(node.File)}: {ex.Message}"); text = ""; }

        var links = new Links(this, Path.GetDirectoryName(node.File)!);
        string title;
        string? icon = null;
        List<ImportBlock> blocks;
        if (node.IsHtml)
        {
            var page = NotionHtml.Parse(text, links);
            title = page.Title ?? node.Title;
            icon = page.Icon;
            blocks = page.Blocks;
            if (blocks.Count > 0 && blocks[0].Type == BlockTypes.Heading1 && blocks[0].Content.PlainText == title) blocks.RemoveAt(0);
            if (blocks is [{ Type: NotionHtml.CollectionType } only])
            {
                // a database exported as its own HTML file: the page is the database
                CreateHtmlCollection(only, parentId, key, node.Id, title, inline);
                return;
            }
        }
        else
        {
            var page = NotionMarkdown.Parse(text, links);
            title = page.Title ?? node.Title;
            blocks = page.Blocks;
        }

        editor.Commit([Ops.CreatePage(parentId, key, title, icon, node.Id)], "Import page");
        _pages++;
        WriteBlocks(node, blocks, node.Id);
    }

    /// <summary>Writes blocks under <paramref name="parentId"/>; child-page markers create those pages in place.</summary>
    private void WriteBlocks(Node owner, List<ImportBlock> blocks, string parentId)
    {
        var pending = new List<Operation>();
        void Flush()
        {
            if (pending.Count == 0) return;
            editor.Commit(pending, "Import blocks");
            pending = [];
        }

        var keys = FractionalIndex.Sequence(LastKey(parentId), null, blocks.Count);
        for (var i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (b.ChildPageId is { } childId)
            {
                var child = FindNode(owner, childId) ?? _byPath.Values.FirstOrDefault(n => n.Id == childId);
                if (child is null || child.Created) continue; // a second link to the same page stays a mention-free link
                Flush();
                CreateNode(child, parentId, keys[i], inline: child.IsDatabase);
                continue;
            }
            if (b.Type == NotionHtml.CollectionType)
            {
                Flush();
                CreateHtmlCollection(b, parentId, keys[i]);
                continue;
            }
            AddBlockOps(b, parentId, keys[i], pending);
        }
        Flush();

        // subpages that no block linked to go at the end, in name order
        if (parentId == owner.Id)
        {
            var rest = owner.Children.Where(c => !c.Created).ToList();
            var restKeys = FractionalIndex.Sequence(LastKey(owner.Id), null, rest.Count);
            for (var i = 0; i < rest.Count; i++) CreateNode(rest[i], owner.Id, restKeys[i], inline: false);
        }
    }

    private static Node? FindNode(Node owner, string id) => owner.Children.FirstOrDefault(c => c.Id == id);

    private void AddBlockOps(ImportBlock b, string parentId, string key, List<Operation> ops)
    {
        var type = BlockTypes.IsValid(b.Type) && !BlockTypes.IsPageLike(b.Type) ? b.Type : BlockTypes.Paragraph;
        var id = Ids.New();
        ops.Add(Ops.CreateBlock(type, parentId, key, b.Content, b.Props, id));
        _blocks++;
        if (b.Children.Count == 0) return;
        var keys = FractionalIndex.Sequence(null, null, b.Children.Count);
        for (var i = 0; i < b.Children.Count; i++)
        {
            if (b.Children[i].ChildPageId is not null || b.Children[i].Type == NotionHtml.CollectionType) continue; // nested pages are created at the end
            AddBlockOps(b.Children[i], id, keys[i], ops);
        }
    }

    // ================================================================== databases

    private void CreateDatabase(Node node, string? parentId, string key, bool inline)
    {
        List<List<string>> table;
        try { table = Csv.Parse(File.ReadAllText(node.File)); }
        catch (IOException ex) { _warnings.Add($"Could not read {Path.GetFileName(node.File)}: {ex.Message}"); table = []; }
        var headers = table.Count > 0 ? table[0] : ["Name"];
        var rows = table.Skip(1).Select(r => (IReadOnlyList<string>)r).ToList();
        var rowNodes = node.Children.Where(c => !c.IsDatabase).ToList();
        BuildDatabase(node.Id, node.Title, parentId, key, inline, headers, rows, rowNodes, rowIds: null);
        // nested databases inside a database folder are unusual; import them as pages of the database parent
        foreach (var other in node.Children.Where(c => c.IsDatabase && !c.Created))
            CreateNode(other, parentId, FractionalIndex.Between(key, null), inline: false);
    }

    private void CreateHtmlCollection(ImportBlock b, string? parentId, string key, string? dbId = null, string? title = null, bool inline = true)
    {
        var headers = (b.Props["headers"] as JsonArray)?.Select(h => h?.GetValue<string>() ?? "").ToList() ?? [];
        if (headers.Count == 0) headers = ["Name"];
        var rows = (b.Props["rows"] as JsonArray)?.Select(r => (IReadOnlyList<string>)((r as JsonArray)?.Select(c => c?.GetValue<string>() ?? "").ToList() ?? [])).ToList() ?? [];
        var rowIds = (b.Props["rowIds"] as JsonArray)?.Select(x => x?.GetValue<string>()).ToList();
        var rowNodes = rowIds?.Where(id => id is not null).Select(id => _byPath.Values.FirstOrDefault(n => n.Id == id)).OfType<Node>().ToList() ?? [];
        BuildDatabase(dbId ?? Ids.New(), title ?? b.Content.PlainText, parentId, key, inline, headers, rows, rowNodes, rowIds);
    }

    private void BuildDatabase(string dbId, string title, string? parentId, string key, bool inline, List<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows, List<Node> rowNodes, List<string?>? rowIds)
    {
        var info = Db.CreateDatabase(editor, parentId, key, title, inline, dbId);
        _dbs++;
        var columns = CsvSchema.Infer(headers, rows);
        if (headers[0].Length > 0 && headers[0] != "Name") Db.RenameProperty(editor, info.TitlePropertyId, headers[0]);
        var propIds = new List<string> { info.TitlePropertyId };
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { headers[0] };
        for (var c = 1; c < columns.Count; c++)
        {
            var name = columns[c].Name.Length == 0 ? $"Column {c + 1}" : columns[c].Name;
            while (!used.Add(name)) name += " ";
            propIds.Add(Db.AddProperty(editor, info.DatabaseId, name.Trim(), columns[c].Type, CsvSchema.ConfigFor(columns[c])));
        }
        var props = Db.GetProperties(info.DatabaseId).ToDictionary(p => p.Id);

        var unmatched = new List<Node>(rowNodes);
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var rowTitle = row.Count > 0 ? row[0] : "";
            var node = rowIds is not null && r < rowIds.Count && rowIds[r] is { } rid
                ? unmatched.FirstOrDefault(n => n.Id == rid)
                : unmatched.FirstOrDefault(n => string.Equals(n.Title, rowTitle, StringComparison.Ordinal))
                  ?? unmatched.FirstOrDefault(n => string.Equals(n.Title, NotionNames.Split(rowTitle).Title, StringComparison.OrdinalIgnoreCase));
            if (node is not null) unmatched.Remove(node);
            var values = new Dictionary<string, JsonNode?>();
            for (var c = 1; c < propIds.Count && c < row.Count; c++)
                if (CsvSchema.Value(props[propIds[c]], row[c]) is { } v) values[propIds[c]] = v;
            CreateRow(info.DatabaseId, rowTitle, values, node);
        }
        foreach (var node in unmatched) CreateRow(info.DatabaseId, node.Title, [], node); // pages in the folder without a CSV line
    }

    private void CreateRow(string dbId, string title, Dictionary<string, JsonNode?> values, Node? node)
    {
        var id = node?.Id ?? Ids.New();
        Db.CreateRow(editor, dbId, title, values, useDefaultTemplate: false, id: id);
        _rows++;
        if (node is null) return;
        node.Created = true;
        string text;
        try { text = File.ReadAllText(node.File); }
        catch (IOException ex) { _warnings.Add($"Could not read {Path.GetFileName(node.File)}: {ex.Message}"); return; }
        var links = new Links(this, Path.GetDirectoryName(node.File)!);
        List<ImportBlock> blocks;
        if (node.IsHtml)
        {
            var page = NotionHtml.Parse(text, links);
            blocks = page.Blocks;
            if (page.Icon is { } icon && _ws.Blocks.GetPageMeta(id) is { } meta)
                editor.Commit([new SetPageMeta(id, meta with { Icon = icon })], "Import icon");
        }
        else blocks = NotionMarkdown.Parse(text, links, isRow: true).Blocks;
        WriteBlocks(node, blocks, id); // the row node's Id is the row id, so its subpages are appended too
    }
}

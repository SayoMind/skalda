using System.Text.Json.Nodes;
using System.Text.Json;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.NotionCompat;
using Skalda.Core.Ordering;

namespace Skalda.Core.Markdown;

/// <summary>
/// Imports plain Markdown (GitHub-flavoured, Obsidian and Notion style) into the vault: one or more <c>.md</c> files, or a folder
/// walked recursively (each sub-folder becomes a page holding its notes, so the hierarchy is kept; a note named like its folder —
/// <c>Topic.md</c> next to <c>Topic/</c>, or <c>Topic/Topic.md</c>, <c>Topic/index.md</c>, <c>Topic/README.md</c> — is that
/// folder's page). Every file is parsed by <see cref="NotionMarkdown"/> (front matter, headings, lists, to-dos, quotes, callouts,
/// code, tables, toggles, equations, images…); local images and files go into the content-addressed asset store (SHA-256, so the
/// same picture is stored once); links between the imported notes — relative <c>[text](other.md)</c> and wiki links
/// <c>[[Title]]</c> — become live page links. The whole import is one undo step and is rolled back if anything fails.
/// </summary>
public sealed class MarkdownImportService(Workspace workspace, Editor editor)
{
    private sealed class Node
    {
        public string Id { get; } = Ids.New();
        public string? File { get; set; }
        public string? Folder { get; init; }
        public required string Title { get; set; }
        public List<Node> Children { get; } = [];
        public bool Created { get; set; }
        public Frontmatter Meta { get; set; } = new();
        public MarkdownDatabase? Schema { get; set; }
        public string Body { get; set; } = "";
    }

    private readonly Workspace _ws = workspace;
    private readonly Dictionary<string, Node> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Node> _byTitle = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _assets = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _warnings = [];
    private readonly List<string> _roots = [];
    private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);
    private int _databases, _rows;
    private int _pages, _blocks, _files, _count;

    /// <summary>The most files one import reads (a guard against pointing it at a whole drive).</summary>
    public int MaxFiles { get; init; } = 20_000;

    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    { ".git", ".obsidian", ".trash", ".github", "node_modules", ".vscode", ".idea" };

    public static bool IsMarkdownFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown" or ".mdown" or ".mkd";

    /// <summary>Imports the given <c>.md</c> files (not their folders) as pages under <paramref name="parentId"/>.</summary>
    public ImportResult ImportFiles(IReadOnlyList<string> files, string? parentId = null) => ImportPaths(files, parentId);

    /// <summary>Imports a folder recursively: it becomes one page with its notes and sub-folders below it.</summary>
    public ImportResult ImportFolder(string folder, string? parentId = null) => ImportPaths([folder], parentId);

    /// <summary>Files and folders in any mix (drag and drop from Explorer). Files that are not Markdown are ignored.</summary>
    public ImportResult ImportPaths(IEnumerable<string> paths, string? parentId = null)
    {
        var roots = new List<Node>();
        foreach (var raw in paths)
        {
            var p = Path.GetFullPath(raw);
            if (Directory.Exists(p))
            {
                if (PlanFolder(p) is { } folderNode) roots.Add(folderNode);
            }
            else if (File.Exists(p) && IsMarkdownFile(p))
            {
                if (_byPath.ContainsKey(p)) continue;
                var node = PlanFile(p);
                // Topic.md next to a Topic/ folder: the folder holds the note's subpages (how the Skalda export writes them)
                var sibling = Path.ChangeExtension(p, null);
                if (Directory.Exists(sibling) && (!_byPath.TryGetValue(sibling, out var owner) || owner == node) && PlanFolder(sibling) is { } sub)
                {
                    if (sub.File is not null) node.Children.Add(sub); // the folder has a note of its own: it stays a page
                    else
                    {
                        node.Children.AddRange(sub.Children);
                        _byPath[sibling] = node;
                        if (_byTitle.TryGetValue(sub.Title, out var t) && t == sub) _byTitle.Remove(sub.Title);
                    }
                }
                roots.Add(node);
            }
            else if (File.Exists(p)) _warnings.Add($"Not a Markdown file: {Path.GetFileName(p)}");
        }
        if (roots.Count == 0) throw new InvalidDataException("No Markdown (.md) files were found.");
        foreach (var n in All(roots))
        {
            Load(n);
            if (n.Meta.Text("skalda_id") is { } id) _ids.TryAdd(id, n.Id);
            if (n.Meta.Text("skalda_database") is not { } schema) continue;
            n.Schema = JsonSerializer.Deserialize<MarkdownDatabase>(schema) ?? throw new InvalidDataException("Invalid database metadata.");
            foreach (var column in n.Schema.Columns) _ids.TryAdd(column.Id, Ids.New());
        }

        editor.Group("Import Markdown", () =>
        {
            var keys = FractionalIndex.Sequence(LastKey(parentId), null, roots.Count);
            for (var i = 0; i < roots.Count; i++)
            {
                Create(roots[i], parentId, keys[i]);
                _roots.Add(roots[i].Id);
            }
            return 0;
        });
        return new ImportResult(_roots, _pages, _databases, _rows, _blocks, _files, _warnings);
    }

    private string? LastKey(string? parentId) => _ws.Blocks.GetChildren(parentId).LastOrDefault()?.SortKey;

    private static IEnumerable<Node> All(IEnumerable<Node> nodes)
    {
        foreach (var n in nodes)
        {
            yield return n;
            foreach (var c in All(n.Children)) yield return c;
        }
    }

    // ================================================================== planning

    private Node PlanFile(string file)
    {
        if (++_count > MaxFiles) throw new InvalidDataException($"More than {MaxFiles} Markdown files: import a smaller folder.");
        var node = new Node { File = file, Title = Path.GetFileNameWithoutExtension(file) };
        Register(node, file);
        return node;
    }

    private void Register(Node node, string path)
    {
        _byPath[path] = node;
        // links may leave out the extension (Obsidian, wikis)
        if (IsMarkdownFile(path)) _byPath[Path.ChangeExtension(path, null)] = node;
        _byTitle.TryAdd(node.Title, node);
    }

    /// <summary>A folder with Markdown somewhere inside becomes a page; a folder without any (images, attachments) is skipped.</summary>
    private Node? PlanFolder(string dir)
    {
        var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (name.Length == 0) name = dir;
        var node = new Node { Folder = dir, Title = name };
        string[] files, dirs;
        try
        {
            files = Directory.GetFiles(dir).Where(IsMarkdownFile).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
            dirs = Directory.GetDirectories(dir).Where(d => !SkippedFolders.Contains(Path.GetFileName(d)) && !Path.GetFileName(d).StartsWith('.'))
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _warnings.Add($"Could not read {dir}: {ex.Message}");
            return null;
        }

        // the folder's own note: Topic/Topic.md, Topic/index.md or Topic/README.md
        var own = files.FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase))
                  ?? files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).ToLowerInvariant() is "index" or "readme" or "_index");
        if (own is not null)
        {
            if (++_count > MaxFiles) throw new InvalidDataException($"More than {MaxFiles} Markdown files: import a smaller folder.");
            node.File = own;
            _byPath[own] = node;
            _byPath[Path.ChangeExtension(own, null)] = node;
        }
        Register(node, dir);

        var subFolders = dirs.Select(d => (Dir: d, Node: PlanFolder(d))).Where(x => x.Node is not null).ToList();
        foreach (var f in files.Where(f => f != own))
        {
            var stem = Path.GetFileNameWithoutExtension(f);
            // Topic.md next to Topic/: the note is the folder's page
            var folder = subFolders.FirstOrDefault(x => string.Equals(Path.GetFileName(x.Dir), stem, StringComparison.OrdinalIgnoreCase)).Node;
            if (folder is not null && folder.File is null)
            {
                if (++_count > MaxFiles) throw new InvalidDataException($"More than {MaxFiles} Markdown files: import a smaller folder.");
                folder.File = f;
                _byPath[f] = folder;
                _byPath[Path.ChangeExtension(f, null)] = folder;
                continue;
            }
            node.Children.Add(PlanFile(f));
        }
        // notes first, then sub-folders, each in name order (how file managers list them)
        node.Children.AddRange(subFolders.Select(x => x.Node!));
        if (node.File is null && node.Children.Count == 0) { _byPath.Remove(dir); return null; }
        return node;
    }

    private void Load(Node node)
    {
        if (node.File is null) return;
        string text;
        try { text = File.ReadAllText(node.File); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _warnings.Add($"Could not read {Path.GetFileName(node.File)}: {ex.Message}");
            return;
        }
        var (meta, body) = Frontmatter.Split(text);
        node.Meta = meta;
        node.Body = body;
        if (meta.Text("title") is { } t)
        {
            _byTitle.Remove(node.Title);
            node.Title = t;
            _byTitle.TryAdd(t, node);
        }
        // aliases (Obsidian) are other names for wiki links
        foreach (var alias in meta.List("aliases")) _byTitle.TryAdd(alias, node);
        // the file name stays a valid wiki-link target as well
        if (Path.GetFileNameWithoutExtension(node.File) is { } stem) _byTitle.TryAdd(stem, node);
    }

    // ================================================================== links

    private sealed class Links(MarkdownImportService imp, string baseDir, string? rootDir) : IImportLinks
    {
        private string? Resolve(string link)
        {
            if (NotionMarkdown.IsWebLink(link) || link.StartsWith('#') || PageLinks.TryParse(link, out _)) return null;
            var clean = link.Split('#', '?')[0];
            if (clean.Length == 0) return null;
            try
            {
                clean = Uri.UnescapeDataString(clean).Replace('/', Path.DirectorySeparatorChar);
                if (Path.IsPathRooted(clean) || clean.StartsWith('\\') || clean.StartsWith('/'))
                {
                    imp._warnings.Add($"Blocked unsafe external path: {link}");
                    return null;
                }
                var full = Path.GetFullPath(Path.Combine(baseDir, clean));
                var boundary = Path.GetFullPath(rootDir ?? baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!full.StartsWith(boundary, StringComparison.OrdinalIgnoreCase))
                {
                    imp._warnings.Add($"Blocked path traversal outside import root: {link}");
                    return null;
                }
                return full;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UriFormatException) { return null; }
        }

        public string? PageId(string link)
        {
            if (PageLinks.TryParse(link, out var id) && imp._ws.Blocks.Get(id) is not null) return id;
            return Resolve(link) is { } p && (imp._byPath.TryGetValue(p, out var n) || imp._byPath.TryGetValue(p.TrimEnd(Path.DirectorySeparatorChar), out n)) ? n.Id : null;
        }

        public string? PageByTitle(string title)
        {
            if (imp._byTitle.TryGetValue(title.Trim(), out var n)) return n.Id;
            // a page that already exists in the workspace
            return imp._ws.Blocks.GetPageTree().FirstOrDefault(e => string.Equals(e.Title, title.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;
        }

        public string? Asset(string link)
        {
            var p = Resolve(link);
            if (p is null) return null;
            if (!File.Exists(p) && rootDir is not null)
            {
                // Obsidian keeps attachments in one folder and links them by name only
                var name = Path.GetFileName(p);
                try
                {
                    p = Directory.EnumerateFiles(rootDir, name, SearchOption.AllDirectories).FirstOrDefault() ?? p;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (imp._assets.TryGetValue(p, out var cached)) return cached;
            string? reference = null;
            if (File.Exists(p))
            {
                try
                {
                    reference = imp._ws.Assets.Import(p).Reference;
                    imp._files++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    imp._warnings.Add($"Could not copy {Path.GetFileName(p)}: {ex.Message}");
                }
            }
            else imp._warnings.Add($"Missing file: {link}");
            imp._assets[p] = reference;
            return reference;
        }
    }

    // ================================================================== creation

    private string? _rootDir;

    private void Create(Node node, string? parentId, string key)
    {
        if (node.Created) return;
        node.Created = true;
        _rootDir ??= node.Folder ?? (node.File is null ? null : Path.GetDirectoryName(node.File));
        var baseDir = node.File is not null ? Path.GetDirectoryName(node.File)! : node.Folder!;
        var links = new Links(this, baseDir, _rootDir);

        List<ImportBlock> blocks = [];
        string title = node.Title;
        if (node.File is not null && node.Schema == null)
        {
            var parsed = NotionMarkdown.Parse(node.Body, links);
            blocks = parsed.Blocks;
            // a "# Title" first line is the title unless the front matter named the page already
            if (parsed.Title is { Length: > 0 } h1)
            {
                if (node.Meta.Text("title") is null) title = h1;
                else if (!string.Equals(h1, title, StringComparison.Ordinal))
                    blocks.Insert(0, new ImportBlock(BlockTypes.Heading1, RichText.Plain(h1)));
            }
        }

        var icon = node.Meta.Text("icon") ?? node.Meta.Text("emoji");
        if (icon is not null && (icon.Length > 16 || icon.Any(char.IsAsciiLetterOrDigit))) icon = null; // only emoji, never a name or URL
        var meta = PageMeta.Default with { Title = title, Icon = icon, Cover = Cover(node.Meta.Text("cover") ?? node.Meta.Text("banner"), links) };
        meta = meta with
        {
            Font = node.Meta.Text("font") ?? meta.Font,
            Background = node.Meta.Text("background"),
            HeadingSpacing = node.Meta.Text("heading_spacing") ?? meta.HeadingSpacing,
            SmallText = node.Meta.Text("small_text") == "true",
            FullWidth = node.Meta.Text("full_width") == "true"
        };
        var tags = node.Meta.List("tags");
        var props = new JsonObject();
        if (tags.Count > 0) props["tags"] = new JsonArray([.. tags.Select(t => (JsonNode)JsonValue.Create(t.TrimStart('#'))!)]);
        editor.Commit([new InsertBlock(new Block
        {
            Id = node.Id, Type = node.Schema == null ? BlockTypes.Page : BlockTypes.Database, ParentId = parentId, SortKey = key, PropsJson = props.ToJsonString(),
        }, meta)], "Import page");
        if (node.Schema is { } schema)
        {
            _databases++;
            foreach (var p in schema.Columns)
                editor.Commit(new AddProperty(new DbProperty(_ids[p.Id], node.Id, p.Name, p.Type, Remap(p.Config), p.Key)));
            foreach (var v in schema.Views)
                editor.Commit(new AddView(new DbView(Ids.New(), node.Id, null, v.Name, v.Type, Remap(v.Config), v.Key)));
        }
        else _pages++;
        WriteBlocks(node, blocks, node.Id);

        // notes and sub-folders that the page did not link in place go at the end, in name order
        var rest = node.Children.Where(c => !c.Created).ToList();
        var keys = FractionalIndex.Sequence(LastKey(node.Id), null, rest.Count);
        for (var i = 0; i < rest.Count; i++)
        {
            var child = rest[i];
            Create(child, node.Id, keys[i]);
            if (node.Schema == null) continue;
            _rows++;
            if (child.Meta.Text("skalda_values") is not { } json) continue;
            var values = JsonSerializer.Deserialize<Dictionary<string, string?>>(json);
            foreach (var prop in node.Schema.Columns)
                if (values?.GetValueOrDefault(prop.Id) is { } value)
                    editor.Commit(new SetValue(child.Id, _ids[prop.Id], Remap(value)));
        }
    }

    private string Remap(string json)
    {
        return SkaldaJson.IdToken().Replace(json, m => _ids.GetValueOrDefault(m.Value, m.Value));
    }

    private static string? Cover(string? value, IImportLinks links)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        if (value.StartsWith("gradient:", StringComparison.Ordinal) || value.StartsWith("color:#", StringComparison.Ordinal)
            || value.StartsWith("pattern:", StringComparison.Ordinal)
            || value.StartsWith(Skalda.Core.Theming.ConceptACovers.Prefix, StringComparison.Ordinal)) return value;
        if (value.StartsWith("[[") && value.EndsWith("]]")) value = value[2..^2];
        if (value.StartsWith('!') && value.Contains("](")) value = value[(value.IndexOf("](") + 2)..].TrimEnd(')');
        if (NotionMarkdown.IsWebLink(value)) return null; // Skalda is offline: remote pictures are not downloaded
        return NotionMarkdown.IsImagePath(value) ? links.Asset(value) : null;
    }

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
                // a lone link to one of this page's own notes puts that note here; a link to any other page stays a link
                var child = owner.Children.FirstOrDefault(c => c.Id == childId);
                if (child is not null && !child.Created && parentId == owner.Id)
                {
                    Flush();
                    Create(child, parentId, keys[i]);
                    continue;
                }
                AddBlockOps(new ImportBlock(BlockTypes.LinkToPage, null, new JsonObject { ["page"] = childId }), parentId, keys[i], pending);
                continue;
            }
            AddBlockOps(b, parentId, keys[i], pending);
        }
        Flush();
    }

    private void AddBlockOps(ImportBlock b, string parentId, string key, List<Operation> ops)
    {
        var type = BlockTypes.IsValid(b.Type) && !BlockTypes.IsPageLike(b.Type) ? b.Type : BlockTypes.Paragraph;
        if (b.ChildPageId is { } linked)
        {
            type = BlockTypes.LinkToPage;
            b.Props["page"] = linked;
        }
        var id = Ids.New();
        ops.Add(Ops.CreateBlock(type, parentId, key, b.Content, b.Props, id));
        _blocks++;
        if (b.Children.Count == 0) return;
        var keys = FractionalIndex.Sequence(null, null, b.Children.Count);
        for (var i = 0; i < b.Children.Count; i++) AddBlockOps(b.Children[i], id, keys[i], ops);
    }
}

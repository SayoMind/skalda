using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Storage;

namespace Skalda.Core.NotionCompat;

/// <summary>
/// Lossless Skalda exchange format: a .zip with <c>skalda.json</c> (every row of the exported page subtrees:
/// blocks, page metadata, database schema, values, views and templates) and <c>assets/</c>. Import gives every
/// imported object a new id (so the same export can be imported twice) and is one undoable step.
/// </summary>
public static partial class SkaldaJson
{
    public const int FormatVersion = 1;
    private const string JsonName = "skalda.json";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static ExportResult Export(Workspace ws, IEnumerable<string> pageIds, string outputZip)
    {
        var doc = Capture(ws, pageIds, true, out var assets, out var pages, out var dbs);
        var copied = 0;
        var path = ExportPlan.Write(outputZip, dir =>
        {
            File.WriteAllText(Path.Combine(dir, JsonName), doc.ToJsonString(Options), new UTF8Encoding(false));
            foreach (var hash in assets)
            {
                if (ws.Assets.Get(hash) is not { } a || !File.Exists(ws.Assets.GetPath(a))) continue;
                var target = Path.Combine(dir, "assets", a.Ext.Length > 0 ? $"{a.Hash}.{a.Ext}" : a.Hash);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(ws.Assets.GetPath(a), target, overwrite: true);
                var nameFile = target + ".name";
                File.WriteAllText(nameFile, a.OriginalName);
                copied++;
            }
        });
        return new ExportResult(path, pages, dbs, copied);
    }

    private static bool BelongsToAlive(string table, Dictionary<string, object?> row, HashSet<string> alive) => table switch
    {
        "pages" => alive.Contains(row["id"] as string ?? ""),
        "comments" => alive.Contains(row["thread_id"] as string ?? ""),
        "comment_reactions" => alive.Contains(row["comment_id"] as string ?? ""),
        "snapshots" or "comment_threads" or "revisions" or "db_values" => alive.Contains(row["page_id"] as string ?? ""),
        "db_views" => alive.Contains(row["database_id"] as string ?? "") && (row["owner_block"] is not string o || alive.Contains(o)),
        _ => alive.Contains(row["database_id"] as string ?? ""),
    };

    /// <summary>Imports a Skalda export (.zip or a folder with skalda.json) under <paramref name="parentId"/>.</summary>
    public static ImportResult Import(Workspace ws, Editor editor, string path, string? parentId = null)
    {
        string? temp = null;
        try
        {
            var dir = path;
            if (File.Exists(path))
            {
                temp = Path.Combine(Path.GetTempPath(), "skalda-import-" + Guid.NewGuid().ToString("N"));
                using (var zip = ZipFile.OpenRead(path))
                {
                    ZipLimits.Check(zip, ZipLimits.DefaultMaxUnpackedBytes);
                    Directory.CreateDirectory(temp);
                    var root = Path.GetFullPath(temp) + Path.DirectorySeparatorChar;
                    long used = 0;
                    foreach (var e in zip.Entries)
                    {
                        var dest = Path.GetFullPath(Path.Combine(temp, e.FullName));
                        if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"Unsafe path in the archive: {e.FullName}");
                        if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) { Directory.CreateDirectory(dest); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        used += ZipLimits.ExtractTo(e, dest, ZipLimits.DefaultMaxUnpackedBytes - used);
                    }
                }
                dir = temp;
            }
            var jsonPath = Path.Combine(dir, JsonName);
            if (!File.Exists(jsonPath)) throw new InvalidDataException("This is not a Skalda export (skalda.json is missing).");
            var doc = JsonNode.Parse(File.ReadAllText(jsonPath)) as JsonObject ?? throw new InvalidDataException("skalda.json is not valid.");
            if (doc["format"]?.GetValue<string>() != "skalda-export") throw new InvalidDataException("skalda.json is not a Skalda export.");
            if ((doc["version"]?.GetValue<int>() ?? 0) > FormatVersion) throw new InvalidDataException("This export was made by a newer version of Skalda.");

            // assets first (content-addressed: the hash stays the same)
            var files = 0;
            var assetDir = Path.Combine(dir, "assets");
            if (Directory.Exists(assetDir))
            {
                foreach (var file in Directory.GetFiles(assetDir).Where(f => !f.EndsWith(".name", StringComparison.Ordinal)))
                {
                    var name = File.Exists(file + ".name") ? File.ReadAllText(file + ".name") : Path.GetFileName(file);
                    using var fs = File.OpenRead(file);
                    ws.Assets.Import(fs, name);
                    files++;
                }
            }

            return Restore(ws, editor, doc, parentId, files);
        }
        finally
        {
            if (temp is not null) try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    public static string Duplicate(Workspace ws, Editor editor, string id) =>
        editor.Group("Duplicate page", () =>
        {
            var parent = ws.Blocks.Get(id)?.ParentId;
            var doc = Capture(ws, [id], false, out _, out _, out _);
            return Restore(ws, editor, doc, parent, 0).RootIds.Single();
        });

    private static JsonObject Capture(Workspace ws, IEnumerable<string> pageIds, bool includeHistory,
        out HashSet<string> assets, out int pages, out int dbs)
    {
        var roots = new JsonArray();
        assets = new HashSet<string>(StringComparer.Ordinal);
        pages = 0;
        dbs = 0;
        foreach (var id in pageIds.Distinct())
        {
            if (ws.Blocks.Get(id) is not { IsPageLike: true }) continue;
            var cap = SubtreeCapture.Take(ws, id, includeHistory);
            var blocks = new JsonArray();
            foreach (var b in cap.Blocks.Where(b => !b.IsDeleted))
            {
                blocks.Add(new JsonObject
                {
                    ["id"] = b.Id, ["type"] = b.Type, ["parent"] = b.ParentId, ["page"] = b.PageId, ["sort"] = b.SortKey,
                    ["content"] = b.Content.ToJson(), ["props"] = b.PropsJson, ["created"] = b.CreatedAt, ["updated"] = b.UpdatedAt,
                });
                if (b.Type == BlockTypes.Page) pages++;
                if (b.Type == BlockTypes.Database) dbs++;
            }
            var alive = cap.Blocks.Where(b => !b.IsDeleted).Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
            var tables = new JsonObject();
            foreach (var (table, rows) in cap.Tables(includeSnapshots: includeHistory))
            {
                var arr = new JsonArray();
                foreach (var row in rows.Where(r => BelongsToAlive(table, r, alive)))
                {
                    var o = new JsonObject();
                    foreach (var (k, v) in row)
                        o[k] = v switch
                        {
                            null => null, long l => l, double d => d, string s => s,
                            byte[] blob => History.SnapshotService.DecompressToJson(blob),
                            _ => v.ToString()
                        };
                    if (table is "comment_threads" or "comments" && row["id"] is string childId)
                        alive.Add(childId);
                    arr.Add(o);
                }
                tables[table] = arr;
            }
            Assets.AssetStore.CollectReferences(blocks.ToJsonString() + tables.ToJsonString(), assets);
            roots.Add(new JsonObject { ["root"] = id, ["blocks"] = blocks, ["tables"] = tables });
        }

        return new JsonObject
        {
            ["format"] = "skalda-export",
            ["version"] = FormatVersion,
            ["exportedAt"] = DateTimeOffset.FromUnixTimeMilliseconds(ws.Vault.Clock.NowMs).ToString("O"),
            ["roots"] = roots,
        };
    }

    private static ImportResult Restore(Workspace ws, Editor editor, JsonObject doc, string? parentId, int files)
    {
        var columns = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        HashSet<string> Columns(string table)
        {
            if (!columns.TryGetValue(table, out var set))
                columns[table] = set = ws.Vault.Connection.Query($"PRAGMA table_info({table})", r => r.GetString(1)).ToHashSet(StringComparer.Ordinal);
            return set;
        }

        var created = new List<string>();
        int pages = 0, dbs = 0, blocksCount = 0, rows = 0;
        editor.Group("Import", () =>
        {
            var roots = (doc["roots"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var root in roots)
            {
                foreach (var block in (root["blocks"] as JsonArray ?? []).OfType<JsonObject>())
                    map.TryAdd(Str(block, "id"), Ids.New());
                foreach (var table in new[] { "db_properties", "db_views", "db_templates", "comment_threads", "comments", "revisions", "snapshots" })
                    foreach (var row in (root["tables"]?[table] as JsonArray ?? []).OfType<JsonObject>())
                        map.TryAdd(Str(row, "id"), Ids.New());
            }

            foreach (var rootNode in roots)
            {
                var blockArr = (rootNode["blocks"] as JsonArray ?? []).OfType<JsonObject>().ToList();
                if (blockArr.Count == 0) continue;
                var tables = rootNode["tables"] as JsonObject ?? [];

                string Remap(string? s) => s is null ? null! : IdToken().Replace(s, m => map.TryGetValue(m.Value, out var n) ? n : m.Value);

                var rootOld = Str(rootNode, "root");
                var key = FractionalIndex(ws, parentId);
                var blocks = new List<Block>();
                foreach (var b in blockArr)
                {
                    var type = Str(b, "type");
                    if (!BlockTypes.IsValid(type)) throw new InvalidDataException($"Unknown block type '{type}'.");
                    var isRoot = Str(b, "id") == rootOld;
                    blocks.Add(new Block
                    {
                        Id = map[Str(b, "id")],
                        Type = type,
                        ParentId = isRoot ? parentId : Remap(b["parent"]?.GetValue<string>()),
                        PageId = isRoot ? ws.Blocks.ComputePageId(parentId) : Remap(b["page"]?.GetValue<string>()),
                        SortKey = isRoot ? key : Str(b, "sort"),
                        Content = RichText.FromJson(Remap(b["content"]?.GetValue<string>() ?? "[]")),
                        PropsJson = Remap(b["props"]?.GetValue<string>() ?? "{}"),
                        CreatedAt = b["created"]?.GetValue<long>() ?? ws.Vault.Clock.NowMs,
                        UpdatedAt = b["updated"]?.GetValue<long>() ?? ws.Vault.Clock.NowMs,
                    });
                    if (type == BlockTypes.Page) pages++;
                    else if (type == BlockTypes.Database) dbs++;
                    else blocksCount++;
                }
                if (blocks[0].Id != map[rootOld]) throw new InvalidDataException("The export's first block must be its root.");

                var tableRows = new List<(string, List<Dictionary<string, object?>>)>();
                foreach (var (table, node) in tables)
                {
                    if (table is not ("pages" or "db_properties" or "db_views" or "db_templates" or "db_values" or "comment_threads" or "comments" or "comment_reactions" or "revisions" or "snapshots")) continue;
                    var allowed = Columns(table);
                    var list = new List<Dictionary<string, object?>>();
                    foreach (var r in (node as JsonArray ?? []).OfType<JsonObject>())
                    {
                        var d = new Dictionary<string, object?>(StringComparer.Ordinal);
                        foreach (var (col, v) in r)
                        {
                            if (!allowed.Contains(col)) continue; // only real columns ever reach the SQL
                            d[col] = v switch
                            {
                                null => null,
                                JsonValue jv when jv.TryGetValue<long>(out var l) => l,
                                JsonValue jv when jv.TryGetValue<double>(out var dbl) => dbl,
                                JsonValue jv when jv.TryGetValue<string>(out var s) => col switch
                                {
                                    "id" or "page_id" or "block_id" or "parent_id" or "thread_id" or "comment_id"
                                        or "database_id" or "property_id" or "owner_block" => map.GetValueOrDefault(s, s),
                                    "config" or "value" or "payload" or "previous_json" or "new_json" => Remap(s),
                                    _ => s
                                },
                                _ => Remap(v.ToJsonString()),
                            };
                        }
                        if (table == "snapshots" && d["payload"] is string payload)
                        {
                            using var data = new MemoryStream();
                            using (var gzip = new GZipStream(data, CompressionLevel.Optimal, leaveOpen: true))
                                gzip.Write(Encoding.UTF8.GetBytes(payload));
                            d["payload"] = data.ToArray();
                        }
                        // The original signature authenticates the old IDs, not this imported revision.
                        if (table == "revisions") d["signature"] = null;
                        if (table == "db_values") rows++;
                        list.Add(d);
                    }
                    tableRows.Add((table, list));
                }
                editor.Commit([new InsertSubtree(SubtreeCapture.Create(blocks, tableRows))], "Import");
                created.Add(blocks[0].Id);
            }
        });
        return new ImportResult(created, pages, dbs, rows, blocksCount, files, []);
    }

    private static string Str(JsonObject o, string key) => o[key]?.GetValue<string>() ?? throw new InvalidDataException($"Missing '{key}' in skalda.json.");

    private static string FractionalIndex(Workspace ws, string? parentId) =>
        Ordering.FractionalIndex.Between(ws.Blocks.GetChildren(parentId).LastOrDefault()?.SortKey, null);

    [GeneratedRegex("(?<![0-9a-f])[0-9a-f]{32}(?![0-9a-f])")] internal static partial Regex IdToken();
}

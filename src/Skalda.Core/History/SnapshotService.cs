using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Storage;

namespace Skalda.Core.History;

public sealed record SnapshotInfo(string Id, string PageId, long CreatedAt, string Reason);

/// <summary>Version history of a page: its metadata and own content blocks (not the content of child pages).</summary>
public sealed class SnapshotService
{
    public static readonly TimeSpan AutoInterval = TimeSpan.FromMinutes(10);

    private readonly Workspace _ws;
    private readonly Dictionary<string, long> _lastAuto = new(StringComparer.Ordinal);
    private bool _suspendAuto;

    internal SnapshotService(Workspace ws) => _ws = ws;

    public IReadOnlyList<SnapshotInfo> List(string pageId) => _ws.Vault.Connection.Query(
        "SELECT id, page_id, created_at, reason FROM snapshots WHERE page_id=@p ORDER BY created_at DESC, rowid DESC",
        r => new SnapshotInfo(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetString(3)), ("@p", pageId));

    /// <summary>Stores a snapshot of the page's current state.</summary>
    public SnapshotInfo Take(string pageId, string reason)
    {
        var page = _ws.Blocks.Get(pageId, includeDeleted: true);
        if (page is null || !page.IsPageLike) throw new InvalidOperationException($"Page {pageId} not found.");
        var payload = new Payload
        {
            Meta = _ws.Blocks.GetPageMeta(pageId) ?? PageMeta.Default,
            Blocks = _ws.Blocks.GetPageContent(pageId).Select(PayloadBlock.From).ToList(),
        };
        var info = new SnapshotInfo(Ids.New(), pageId, _ws.Vault.Clock.NowMs, reason);
        _ws.Vault.Connection.Exec("INSERT INTO snapshots(id, page_id, created_at, reason, payload) VALUES (@id,@p,@t,@r,@d)",
            ("@id", info.Id), ("@p", pageId), ("@t", info.CreatedAt), ("@r", reason), ("@d", Compress(payload)));
        return info;
    }

    /// <summary>Snapshot on the first edit of a page in this session, then at most every <see cref="AutoInterval"/>.</summary>
    internal void MaybeAutoSnapshot(string pageId)
    {
        if (_suspendAuto) return;
        var now = _ws.Vault.Clock.NowMs;
        if (_lastAuto.TryGetValue(pageId, out var last) && now - last < (long)AutoInterval.TotalMilliseconds) return;
        var page = _ws.Blocks.Get(pageId, includeDeleted: true);
        if (page is null || !page.IsPageLike) return;
        _lastAuto[pageId] = now;
        Take(pageId, "auto");
    }

    /// <summary>Text content of a snapshot, for previews in the history panel.</summary>
    public (PageMeta Meta, IReadOnlyList<Block> Blocks) Read(string snapshotId)
    {
        var p = Load(snapshotId).Payload;
        return (p.Meta, p.Blocks.Select(b => b.ToBlock()).ToList());
    }

    /// <summary>
    /// Restores the page to the snapshot as one undoable edit. A "before-restore" snapshot is stored first.
    /// Child pages are never deleted: those living inside replaced blocks are moved to the end of the page.
    /// </summary>
    public void Restore(Editor editor, string snapshotId)
    {
        var (pageId, payload) = Load(snapshotId);
        var page = _ws.Blocks.Get(pageId) ?? throw new InvalidOperationException("The page is in the trash or was purged.");
        Take(page.Id, "before-restore");

        var store = _ws.Blocks;
        var ops = new List<Operation> { new SetPageMeta(pageId, payload.Meta) };
        var current = store.GetChildren(pageId).Where(b => !b.IsPageLike).ToList();
        var removed = new HashSet<string>(StringComparer.Ordinal);

        var endKey = store.KeyAtEnd(pageId);
        foreach (var top in current)
        {
            var subtree = store.GetSubtree(top.Id);
            var byId = subtree.ToDictionary(b => b.Id);
            foreach (var nested in subtree.Skip(1).Where(b => b.IsPageLike && !b.IsDeleted))
            {
                // only the outermost nested pages; deeper ones travel with them
                var insideOtherPage = false;
                for (var p = nested.ParentId; p is not null && p != top.Id; p = byId[p].ParentId)
                    if (byId[p].IsPageLike) { insideOtherPage = true; break; }
                if (insideOtherPage) continue;
                ops.Add(new MoveBlock(nested.Id, pageId, endKey));
                endKey = Ordering.FractionalIndex.Between(endKey, null);
            }
            foreach (var b in subtree) removed.Add(b.Id);
        }
        // remove after moving nested pages out (moves happen first in the batch)
        ops.AddRange(current.Select(b => new RemoveBlock(b.Id)));
        foreach (var moved in ops.OfType<MoveBlock>()) removed.Remove(moved.Id);

        // Re-insert snapshot content. Ids still used elsewhere (e.g. a trashed copy) get fresh ids.
        var restore = payload.Blocks.Where(b => !BlockTypes.IsPageLike(b.Type)).ToList();
        var idMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var b in restore)
            idMap[b.Id] = store.Exists(b.Id) && !removed.Contains(b.Id) ? Ids.New() : b.Id;
        var restoreIds = restore.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var b in OrderParentsFirst(restore, pageId))
        {
            var parent = b.ParentId is not null && idMap.TryGetValue(b.ParentId, out var np) ? np : b.ParentId;
            if (parent != pageId && (parent is null || !restoreIds.Contains(b.ParentId!))) continue; // orphan in payload
            ops.Add(new InsertBlock(b.ToBlock() with { Id = idMap[b.Id], ParentId = parent, PageId = null, DeletedAt = null, DeletedRoot = false }));
        }

        _suspendAuto = true;
        try { editor.Commit(ops, "Restore version"); }
        finally { _suspendAuto = false; }
    }

    private static IEnumerable<PayloadBlock> OrderParentsFirst(List<PayloadBlock> blocks, string pageId)
    {
        var byParent = blocks.ToLookup(b => b.ParentId ?? "");
        var queue = new Queue<string>([pageId]);
        while (queue.Count > 0)
        {
            foreach (var child in byParent[queue.Dequeue()].OrderBy(b => b.SortKey, StringComparer.Ordinal))
            {
                yield return child;
                queue.Enqueue(child.Id);
            }
        }
    }

    private (string PageId, Payload Payload) Load(string snapshotId)
    {
        var rows = _ws.Vault.Connection.Query("SELECT page_id, payload FROM snapshots WHERE id=@id",
            r => (r.GetString(0), (byte[])r.GetValue(1)), ("@id", snapshotId));
        if (rows.Count == 0) throw new KeyNotFoundException($"Snapshot {snapshotId} not found.");
        return (rows[0].Item1, Decompress(rows[0].Item2));
    }

    internal static string DecompressToJson(byte[] data)
    {
        using var gz = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        using var reader = new StreamReader(gz);
        return reader.ReadToEnd();
    }

    private static byte[] Compress(Payload p)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal))
            JsonSerializer.Serialize(gz, p);
        return ms.ToArray();
    }

    private static Payload Decompress(byte[] data) =>
        JsonSerializer.Deserialize<Payload>(DecompressToJson(data)) ?? throw new FormatException("Snapshot payload is corrupt.");

    private sealed class Payload
    {
        [JsonPropertyName("v")] public int Version { get; set; } = 1;
        [JsonPropertyName("meta")] public PageMeta Meta { get; set; } = PageMeta.Default;
        [JsonPropertyName("blocks")] public List<PayloadBlock> Blocks { get; set; } = [];
    }

    private sealed class PayloadBlock
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("type")] public string Type { get; set; } = "";
        [JsonPropertyName("parent")] public string? ParentId { get; set; }
        [JsonPropertyName("sort")] public string SortKey { get; set; } = "";
        [JsonPropertyName("content")] public string Content { get; set; } = "[]";
        [JsonPropertyName("props")] public string Props { get; set; } = "{}";
        [JsonPropertyName("created")] public long CreatedAt { get; set; }

        public static PayloadBlock From(Block b) => new()
        {
            Id = b.Id, Type = b.Type, ParentId = b.ParentId, SortKey = b.SortKey,
            Content = b.Content.ToJson(), Props = b.PropsJson, CreatedAt = b.CreatedAt,
        };

        public Block ToBlock() => new()
        {
            Id = Id, Type = Type, ParentId = ParentId, SortKey = SortKey,
            Content = RichText.FromJson(Content), PropsJson = Props, CreatedAt = CreatedAt,
        };
    }
}

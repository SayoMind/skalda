using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Skalda.Core.Revisions;

public enum RevisionAction { Created, Updated, Moved, Deleted, PropertyChanged, Commented }

public enum SignatureStatus { Unsigned, Valid, Invalid }

/// <summary>One line of the audit trail. Previous/New hold the state of the block as JSON (see <see cref="BlockState"/>).</summary>
public sealed record RevisionEntry(
    string RevisionId,
    string? PageId,
    string? BlockId,
    RevisionAction ActionType,
    string AuthorId,
    string AuthorName,
    string? AuthorDomainAccount,
    DateTimeOffset TimestampUtc,
    DateTimeOffset GroupStartUtc,
    string? PreviousContentJson,
    string? NewContentJson,
    string? AuthorPublicKey = null,
    string? Signature = null)
{
    /// <summary>Row order inside the log, used to break timestamp ties.</summary>
    public long Sequence { get; init; }
    public string PreviousText => BlockState.PlainText(PreviousContentJson);
    public string NewText => BlockState.PlainText(NewContentJson);
}

public sealed record RevisionFilter(string? AuthorId = null, DateTimeOffset? FromUtc = null, DateTimeOffset? ToUtc = null, int Limit = 500);

/// <summary>A block as stored in the log: <c>{"type","parent","sort","content":[…],"props":{…},"deleted"}</c>.</summary>
public sealed record BlockState(string Type, string? ParentId, string SortKey, RichText Content, string PropsJson, bool Deleted)
{
    public static string Serialize(Block b) => new JsonObject
    {
        ["type"] = b.Type,
        ["parent"] = b.ParentId,
        ["sort"] = b.SortKey,
        ["content"] = JsonNode.Parse(b.Content.ToJson()),
        ["props"] = JsonNode.Parse(b.PropsJson),
        ["deleted"] = b.IsDeleted,
    }.ToJsonString();

    public static BlockState? Parse(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o || o["type"] is null) return null;
            return new BlockState(
                o["type"]!.GetValue<string>(),
                o["parent"]?.GetValue<string>(),
                o["sort"]?.GetValue<string>() ?? "",
                RichText.FromJson(o["content"]?.ToJsonString()),
                o["props"]?.ToJsonString() ?? "{}",
                o["deleted"]?.GetValue<bool>() ?? false);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    public static string PlainText(string? json) => Parse(json)?.Content.PlainText ?? "";
}

/// <summary>
/// The audit trail. Every committed operation on pages, blocks, page properties, database properties and values
/// writes a signed entry. Typing by one author in one block is merged into one entry while pauses are shorter than
/// <see cref="GroupingWindow"/>; another block or another author always starts a new entry.
/// </summary>
public sealed class RevisionService
{
    private readonly Workspace _ws;
    private SqliteConnection C => _ws.Vault.Connection;

    internal RevisionService(Workspace ws) => _ws = ws;

    /// <summary>Longest pause that still counts as the same typing session.</summary>
    public TimeSpan GroupingWindow { get; set; } = TimeSpan.FromSeconds(30);

    // ------------------------------------------------------------------ reading

    private const string Cols = "id, page_id, block_id, action, author_id, author_name, author_domain, author_key, timestamp, group_start, previous_json, new_json, signature, rowid";

    public IReadOnlyList<RevisionEntry> List(string pageId, RevisionFilter? filter = null)
    {
        filter ??= new RevisionFilter();
        var sql = new StringBuilder($"SELECT {Cols} FROM revisions WHERE page_id=@p");
        var args = new List<(string, object?)> { ("@p", pageId) };
        if (filter.AuthorId is not null) { sql.Append(" AND author_id=@a"); args.Add(("@a", filter.AuthorId)); }
        if (filter.FromUtc is { } f) { sql.Append(" AND timestamp>=@f"); args.Add(("@f", f.ToUnixTimeMilliseconds())); }
        if (filter.ToUtc is { } t) { sql.Append(" AND timestamp<=@t"); args.Add(("@t", t.ToUnixTimeMilliseconds())); }
        sql.Append(" ORDER BY timestamp DESC, rowid DESC LIMIT @n");
        args.Add(("@n", Math.Max(1, filter.Limit)));
        return C.Query(sql.ToString(), Map, args.ToArray());
    }

    public IReadOnlyList<RevisionEntry> ListForBlock(string blockId, int limit = 200) => C.Query(
        $"SELECT {Cols} FROM revisions WHERE block_id=@b ORDER BY timestamp DESC, rowid DESC LIMIT @n", Map, ("@b", blockId), ("@n", limit));

    public RevisionEntry? Get(string revisionId)
    {
        var rows = C.Query($"SELECT {Cols} FROM revisions WHERE id=@id", Map, ("@id", revisionId));
        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>The authors that appear in a page's history (for the filter drop-down).</summary>
    public IReadOnlyList<(string Id, string Name, string? Domain)> Authors(string pageId) => C.Query(
        "SELECT author_id, MAX(author_name), MAX(author_domain) FROM revisions WHERE page_id=@p GROUP BY author_id ORDER BY MAX(timestamp) DESC",
        r => (r.GetString(0), r.GetString(1), r.StringOrNull(2)), ("@p", pageId));

    private static RevisionEntry Map(SqliteDataReader r) => new(
        r.GetString(0), r.StringOrNull(1), r.StringOrNull(2), Enum.Parse<RevisionAction>(r.GetString(3)),
        r.GetString(4), r.GetString(5), r.StringOrNull(6),
        DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(8)), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(9)),
        r.StringOrNull(10), r.StringOrNull(11), r.StringOrNull(7), r.StringOrNull(12))
    { Sequence = r.GetInt64(13) };

    // ------------------------------------------------------------------ signatures

    internal static byte[] SigningPayload(string id, string? pageId, string? blockId, RevisionAction action, string authorId, long ts, string? prev, string? next) =>
        Encoding.UTF8.GetBytes(string.Join('\n', "skalda-revision-v1", id, pageId ?? "", blockId ?? "", action, authorId, ts,
            Sha(prev), Sha(next)));

    private static string Sha(string? s) => s is null ? "-" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    public static SignatureStatus Verify(RevisionEntry e)
    {
        if (string.IsNullOrEmpty(e.Signature) || string.IsNullOrEmpty(e.AuthorPublicKey)) return SignatureStatus.Unsigned;
        try
        {
            var payload = SigningPayload(e.RevisionId, e.PageId, e.BlockId, e.ActionType, e.AuthorId,
                e.TimestampUtc.ToUnixTimeMilliseconds(), e.PreviousContentJson, e.NewContentJson);
            return Ed25519.Verify(Convert.FromBase64String(e.AuthorPublicKey), payload, Convert.FromBase64String(e.Signature))
                ? SignatureStatus.Valid : SignatureStatus.Invalid;
        }
        catch (FormatException) { return SignatureStatus.Invalid; }
    }

    // ------------------------------------------------------------------ recording

    internal sealed class Draft
    {
        public RevisionAction Action;
        public string? PageId, BlockId, Previous, Next;
        public string? OldText, NewText;
        public bool TextChanged;
    }

    /// <summary>Captures the state an operation is about to change. Returns null for operations that are not logged.</summary>
    internal Draft? Before(Operation op, OpContext ctx)
    {
        var s = ctx.Store;
        switch (op)
        {
            case InsertBlock ib:
            {
                string? page;
                try { page = ib.Block.IsPageLike ? ctx.Store.ComputePageId(ib.Block.ParentId) ?? ib.Block.Id : ctx.Store.ComputePageId(ib.Block.ParentId); }
                catch (KeyNotFoundException) { return null; } // the operation itself reports the missing parent
                return new Draft { Action = RevisionAction.Created, PageId = page, BlockId = ib.Block.Id };
            }
            case UpdateBlock ub:
            {
                var old = s.Get(ub.Id);
                if (old is null) return null;
                return new Draft
                {
                    Action = RevisionAction.Updated, PageId = old.PageId ?? old.Id, BlockId = ub.Id, Previous = BlockState.Serialize(old),
                    OldText = old.Content.PlainText, TextChanged = ub.Content is not null,
                };
            }
            case MoveBlock mb:
            {
                var old = s.Get(mb.Id);
                return old is null ? null : new Draft { Action = RevisionAction.Moved, PageId = old.PageId ?? old.Id, BlockId = mb.Id, Previous = BlockState.Serialize(old) };
            }
            case DeleteBlock db:
            {
                var old = s.Get(db.Id);
                return old is null ? null : new Draft { Action = RevisionAction.Deleted, PageId = old.PageId ?? old.Id, BlockId = db.Id, Previous = BlockState.Serialize(old) };
            }
            case RemoveBlock rb:
            {
                var old = s.Get(rb.Id, includeDeleted: true);
                return old is null ? null : new Draft { Action = RevisionAction.Deleted, PageId = old.PageId ?? old.Id, BlockId = rb.Id, Previous = BlockState.Serialize(old) };
            }
            case RestoreBlock rs:
            {
                var old = s.Get(rs.Id, includeDeleted: true);
                return old is null ? null : new Draft { Action = RevisionAction.Updated, PageId = old.PageId ?? old.Id, BlockId = rs.Id, Previous = BlockState.Serialize(old) };
            }
            case InsertSubtree ist:
            {
                var root = ist.Capture.Blocks[0];
                return new Draft { Action = RevisionAction.Created, PageId = root.PageId ?? root.Id, BlockId = root.Id };
            }
            case SetPageMeta sm:
            {
                var old = s.GetPageMeta(sm.Id);
                return new Draft { Action = RevisionAction.PropertyChanged, PageId = sm.Id, BlockId = sm.Id, Previous = MetaJson(old) };
            }
            case SetValue sv:
            {
                var old = C.Scalar("SELECT value FROM db_values WHERE page_id=@p AND property_id=@q", ("@p", sv.PageId), ("@q", sv.PropertyId)) as string;
                return new Draft { Action = RevisionAction.PropertyChanged, PageId = sv.PageId, BlockId = sv.PageId, Previous = ValueJson(sv.PropertyId, old) };
            }
            case AddProperty ap:
                return new Draft { Action = RevisionAction.PropertyChanged, PageId = ap.Property.DatabaseId, BlockId = ap.Property.DatabaseId, Previous = SchemaJson(null) };
            case RemoveProperty rp:
                return PropertyDraft(rp.Id);
            case UpdateProperty up:
                return PropertyDraft(up.Id);
            default:
                return null;
        }
    }

    private Draft? PropertyDraft(string propertyId)
    {
        var rows = C.Query("SELECT database_id, name, type FROM db_properties WHERE id=@id",
            r => (r.GetString(0), r.GetString(1), r.GetString(2)), ("@id", propertyId));
        if (rows.Count == 0) return null;
        return new Draft
        {
            Action = RevisionAction.PropertyChanged, PageId = rows[0].Item1, BlockId = rows[0].Item1,
            Previous = SchemaJson((propertyId, rows[0].Item2, rows[0].Item3)),
        };
    }

    internal void After(Draft d, Operation op, OpContext ctx)
    {
        var s = ctx.Store;
        switch (op)
        {
            case InsertBlock or UpdateBlock or MoveBlock or RestoreBlock:
            {
                var b = s.Get(d.BlockId!, includeDeleted: true);
                d.Next = b is null ? null : BlockState.Serialize(b);
                d.NewText = b?.Content.PlainText;
                break;
            }
            case InsertSubtree:
            {
                var b = s.Get(d.BlockId!, includeDeleted: true);
                d.Next = b is null ? null : BlockState.Serialize(b);
                break;
            }
            case SetPageMeta sm:
                d.Next = MetaJson(sm.Meta);
                break;
            case SetValue sv:
            {
                var now = C.Scalar("SELECT value FROM db_values WHERE page_id=@p AND property_id=@q", ("@p", sv.PageId), ("@q", sv.PropertyId)) as string;
                d.Next = ValueJson(sv.PropertyId, now);
                break;
            }
            case AddProperty ap:
                d.Next = SchemaJson((ap.Property.Id, ap.Property.Name, ap.Property.Type));
                break;
            case UpdateProperty up:
            {
                var rows = C.Query("SELECT name, type FROM db_properties WHERE id=@id", r => (r.GetString(0), r.GetString(1)), ("@id", up.Id));
                d.Next = rows.Count == 0 ? null : SchemaJson((up.Id, rows[0].Item1, rows[0].Item2));
                break;
            }
            // Deleted, RemoveBlock, RemoveProperty: no "after" state
        }
        if (d.Action == RevisionAction.Updated && d.Previous == d.Next) return; // nothing changed
        Write(d.Action, d.PageId, d.BlockId, d.Previous, d.Next);
    }

    private static string MetaJson(PageMeta? m) => m is null ? "{}" : new JsonObject { ["meta"] = JsonSerializer.SerializeToNode(m) }.ToJsonString();

    private static string ValueJson(string propertyId, string? value) =>
        new JsonObject { ["property"] = propertyId, ["value"] = value is null ? null : JsonNode.Parse(value) }.ToJsonString();

    private static string SchemaJson((string Id, string Name, string Type)? p) =>
        p is null ? "{}" : new JsonObject { ["schema"] = new JsonObject { ["id"] = p.Value.Id, ["name"] = p.Value.Name, ["type"] = p.Value.Type } }.ToJsonString();

    /// <summary>Logs something that is not a vault operation (a comment). The state strings are free-form JSON.</summary>
    internal void RecordExternal(RevisionAction action, string? pageId, string? blockId, string? previous, string? next) =>
        Write(action, pageId, blockId, previous, next);

    private void Write(RevisionAction action, string? pageId, string? blockId, string? previous, string? next)
    {
        var author = _ws.Author;
        var now = _ws.Vault.Clock.NowMs;

        if (action == RevisionAction.Updated && blockId is not null)
        {
            var last = C.Query("SELECT id, block_id, action, author_id, timestamp, previous_json FROM revisions WHERE page_id IS @p ORDER BY timestamp DESC, rowid DESC LIMIT 1",
                r => (Id: r.GetString(0), Block: r.StringOrNull(1), Action: r.GetString(2), Author: r.GetString(3), Ts: r.GetInt64(4), Prev: r.StringOrNull(5)),
                ("@p", pageId));
            if (last.Count == 1 && last[0].Block == blockId && last[0].Action == nameof(RevisionAction.Updated) && last[0].Author == author.Id
                && now - last[0].Ts <= (long)GroupingWindow.TotalMilliseconds)
            {
                var sig = Sign(author, last[0].Id, pageId, blockId, action, now, last[0].Prev, next);
                C.Exec("UPDATE revisions SET new_json=@n, timestamp=@t, signature=@s, author_name=@an, author_domain=@ad, author_key=@ak WHERE id=@id",
                    ("@n", next), ("@t", now), ("@s", sig), ("@an", author.Name), ("@ad", author.DomainAccount), ("@ak", author.PublicKey), ("@id", last[0].Id));
                return;
            }
        }

        var id = Ids.New();
        C.Exec("INSERT INTO revisions(id, page_id, block_id, action, author_id, author_name, author_domain, author_key, timestamp, group_start, previous_json, new_json, signature) " +
               "VALUES (@id,@p,@b,@a,@ai,@an,@ad,@ak,@t,@t,@pj,@nj,@s)",
            ("@id", id), ("@p", pageId), ("@b", blockId), ("@a", action.ToString()), ("@ai", author.Id), ("@an", author.Name),
            ("@ad", author.DomainAccount), ("@ak", author.PublicKey), ("@t", now), ("@pj", previous), ("@nj", next),
            ("@s", Sign(author, id, pageId, blockId, action, now, previous, next)));
    }

    private static string? Sign(AuthorInfo author, string id, string? pageId, string? blockId, RevisionAction action, long ts, string? prev, string? next)
    {
        if (author.Sign is null || author.PublicKey is null) return null;
        try { return Convert.ToBase64String(author.Sign(SigningPayload(id, pageId, blockId, action, author.Id, ts, prev, next))); }
        catch (Exception e) when (e is CryptographicException or IdentityException) { return null; } // an unsigned edit beats a lost edit
    }

    // ------------------------------------------------------------------ restoring

    /// <summary>
    /// Brings one block back to how it was right after <paramref name="revisionId"/> (for a deletion: how it was before).
    /// One undoable edit. Returns false when there is nothing to restore (already in that state, or the parent is gone).
    /// </summary>
    public bool RestoreBlockVersion(Editor editor, string revisionId)
    {
        var rev = Get(revisionId) ?? throw new KeyNotFoundException($"Revision {revisionId} not found.");
        if (rev.BlockId is null) return false;
        var target = BlockState.Parse(rev.NewContentJson) ?? BlockState.Parse(rev.PreviousContentJson);
        if (target is null)
        {
            // property-change entries: restore page metadata when that is what changed
            if (rev.ActionType == RevisionAction.PropertyChanged && MetaFrom(rev.NewContentJson ?? rev.PreviousContentJson) is { } meta && rev.BlockId is not null)
            {
                editor.Commit([new SetPageMeta(rev.BlockId, meta)], "Restore version");
                return true;
            }
            return false;
        }
        var ops = new List<Operation>();
        AddBlockOps(ops, rev.BlockId, target);
        if (ops.Count == 0) return false;
        editor.Commit(ops, "Restore version");
        return true;
    }

    /// <summary>
    /// Rolls a whole page back to its state right after <paramref name="revisionId"/>: blocks changed since are
    /// reverted, blocks created since are deleted (into the trash), blocks deleted since come back.
    /// A snapshot is taken first. One undoable edit.
    /// </summary>
    public int RestorePageVersion(Editor editor, string pageId, string revisionId)
    {
        var point = Get(revisionId) ?? throw new KeyNotFoundException($"Revision {revisionId} not found.");
        var ts = point.TimestampUtc.ToUnixTimeMilliseconds();
        var later = C.Query(
            $"SELECT {Cols} FROM revisions WHERE page_id=@p AND (timestamp>@t OR (timestamp=@t AND rowid>@r)) ORDER BY timestamp, rowid",
            Map, ("@p", pageId), ("@t", ts), ("@r", point.Sequence));

        // state at the chosen point = "previous" state of the first later change of each block
        var first = new Dictionary<string, RevisionEntry>(StringComparer.Ordinal);
        RevisionEntry? firstMeta = null;
        foreach (var r in later)
        {
            if (r.BlockId is null || r.ActionType == RevisionAction.Commented) continue;
            if (r.ActionType == RevisionAction.PropertyChanged)
            {
                if (r.BlockId == pageId && MetaFrom(r.PreviousContentJson) is not null) firstMeta ??= r;
                continue;
            }
            first.TryAdd(r.BlockId, r);
        }
        if (first.Count == 0 && firstMeta is null) return 0;

        var store = _ws.Blocks;
        var ops = new List<Operation>();
        if (firstMeta is not null) ops.Add(new SetPageMeta(pageId, MetaFrom(firstMeta.PreviousContentJson)!));

        var restores = new List<(string Id, BlockState State)>();
        var deletes = new List<string>();
        foreach (var (id, r) in first)
        {
            var state = BlockState.Parse(r.PreviousContentJson);
            if (state is null) { if (store.Get(id) is not null) deletes.Add(id); }
            else restores.Add((id, state));
        }

        // un-delete and re-insert first, parents before children
        var pending = restores.ToList();
        for (var guard = 0; pending.Count > 0 && guard < restores.Count + 1; guard++)
        {
            var next = new List<(string, BlockState)>();
            foreach (var (id, st) in pending)
            {
                var parentOk = st.ParentId is null || store.Get(st.ParentId) is not null || ops.OfType<InsertBlock>().Any(i => i.Block.Id == st.ParentId)
                               || ops.OfType<RestoreBlock>().Any(rb => store.GetSubtreeIds(rb.Id).Contains(st.ParentId));
                if (!parentOk) { next.Add((id, st)); continue; }
                AddBlockOps(ops, id, st);
            }
            if (next.Count == pending.Count) break; // nothing moved: the rest has no live parent
            pending = next;
        }

        // delete what was created later; skip blocks inside another deleted block
        var deleteSet = deletes.ToHashSet(StringComparer.Ordinal);
        foreach (var id in deletes)
        {
            var hidden = false;
            for (var p = store.Get(id)?.ParentId; p is not null; p = store.Get(p, true)?.ParentId)
                if (deleteSet.Contains(p)) { hidden = true; break; }
            if (!hidden) ops.Add(new DeleteBlock(id));
        }

        if (ops.Count == 0) return 0;
        _ws.Snapshots.Take(pageId, "before-restore");
        editor.Commit(ops, "Restore version");
        return ops.Count;
    }

    private void AddBlockOps(List<Operation> ops, string id, BlockState target)
    {
        var store = _ws.Blocks;
        var cur = store.Get(id, includeDeleted: true);
        if (cur is null)
        {
            if (target.ParentId is null || store.Get(target.ParentId) is not null || ops.OfType<InsertBlock>().Any(i => i.Block.Id == target.ParentId))
                ops.Add(new InsertBlock(new Block { Id = id, Type = target.Type, ParentId = target.ParentId, SortKey = target.SortKey, Content = target.Content, PropsJson = target.PropsJson }));
            return;
        }
        if (cur.IsDeleted)
        {
            if (cur.DeletedRoot && (cur.ParentId is null || store.Get(cur.ParentId) is not null)) ops.Add(new RestoreBlock(id));
            return;
        }
        var typeOk = BlockTypes.IsValid(target.Type) && BlockTypes.IsPageLike(target.Type) == cur.IsPageLike;
        if (!cur.Content.Equals(target.Content) || cur.PropsJson != target.PropsJson || (typeOk && cur.Type != target.Type))
            ops.Add(new UpdateBlock(id, target.Content, target.PropsJson, typeOk ? target.Type : null));
        if ((cur.ParentId != target.ParentId || cur.SortKey != target.SortKey) && Ordering.FractionalIndex.IsValid(target.SortKey)
            && (target.ParentId is null ? cur.IsPageLike : store.Get(target.ParentId) is not null && !store.GetSubtreeIds(id).Contains(target.ParentId)))
            ops.Add(new MoveBlock(id, target.ParentId, target.SortKey));
    }

    private static PageMeta? MetaFrom(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            return JsonNode.Parse(json) is JsonObject o && o["meta"] is { } m ? m.Deserialize<PageMeta>() : null;
        }
        catch (JsonException) { return null; }
    }
}

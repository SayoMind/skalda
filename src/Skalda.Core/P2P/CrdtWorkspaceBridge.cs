using System.Collections.Concurrent;
using System.Text.Json;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.P2P.Crdt;
using Skalda.Core.Revisions;

namespace Skalda.Core.P2P;

/// <summary>
/// Bidirectional, echo-loop-free bridge between a local <see cref="Workspace"/> (SQLite)
/// and <see cref="P2PCoordinator"/> (CRDT over TLS/WebSocket).
/// </summary>
public sealed class CrdtWorkspaceBridge : IDisposable
{
    private readonly Workspace _ws;
    private readonly P2PCoordinator _coordinator;
    private readonly Action<Action>? _dispatchWorkspace;
    private readonly ConcurrentDictionary<string, string> _knownText = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _knownType = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string Title, string? Icon, string? Cover)> _knownMeta = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private int _applyingRemote;
    private volatile bool _disposed;

    public CrdtWorkspaceBridge(Workspace ws, P2PCoordinator coordinator, Action<Action>? dispatchWorkspace = null)
    {
        _ws = ws;
        _coordinator = coordinator;
        _dispatchWorkspace = dispatchWorkspace;
        _ws.Changed += OnWorkspaceChanged;
        _coordinator.RemoteOperationsBatchApplied += OnRemoteOperationsBatchApplied;
        _coordinator.SectionTreeReceived += OnSectionTreeReceived;
        _coordinator.SectionDisconnected += OnSectionDisconnected;
    }

    private void RunOnWorkspace(Action action)
    {
        if (_disposed) return;
        if (_dispatchWorkspace is not null)
        {
            _dispatchWorkspace(() =>
            {
                if (_disposed) return;
                lock (_gate) action();
            });
        }
        else
        {
            lock (_gate)
            {
                if (!_disposed) action();
            }
        }
    }

    public void SeedSectionSnapshot(string sectionPageId, bool emitInitialOps = false)
    {
        var existingInserts = emitInitialOps
            ? _coordinator.Crdt.OperationLog
                .Where(o => o.SectionPageId == sectionPageId && o.Kind == CrdtOpKind.BlockInsert)
                .Select(o => o.BlockId)
                .ToHashSet(StringComparer.Ordinal)
            : null;
        var author = _ws.Author;
        var canEmit = emitInitialOps && !P2PCoordinator.IsAnonymousAuthor(author);

        foreach (var b in _ws.Blocks.GetSubtree(sectionPageId))
        {
            if (b.IsDeleted) continue;
            _knownType[b.Id] = b.Type;
            if (b.IsPageLike)
            {
                var meta = _ws.Blocks.GetPageMeta(b.Id);
                _knownMeta[b.Id] = (meta?.Title ?? "", meta?.Icon, meta?.Cover);
                _knownText[b.Id] = "";
                if (canEmit && b.Id != sectionPageId && existingInserts!.Add(b.Id))
                {
                    _coordinator.Crdt.CreateBlockInsert(
                        sectionPageId, b.PageId ?? sectionPageId, b.Id, b.ParentId, b.SortKey, b.Type,
                        author.Id, author.Name, author.DomainAccount, author.PublicKey, b.PropsJson);
                    if (!string.IsNullOrEmpty(meta?.Title))
                        _coordinator.Crdt.CreatePageMetaUpdate(sectionPageId, b.Id, "title", meta.Title, author.Id, author.Name, author.DomainAccount, author.PublicKey);
                }
            }
            else
            {
                var plain = b.Content.PlainText;
                _knownText[b.Id] = plain;
                var ownerPage = b.PageId ?? sectionPageId;
                if (canEmit && existingInserts!.Add(b.Id))
                {
                    _coordinator.Crdt.CreateBlockInsert(
                        sectionPageId, ownerPage, b.Id, b.ParentId, b.SortKey, b.Type,
                        author.Id, author.Name, author.DomainAccount, author.PublicKey, b.PropsJson);
                    if (!string.IsNullOrEmpty(plain))
                        _coordinator.Crdt.CreateTextInsert(
                            sectionPageId, ownerPage, b.Id, 0, plain,
                            author.Id, author.Name, author.DomainAccount, author.PublicKey);
                }
            }
        }
    }

    private void OnWorkspaceChanged(object? sender, ChangeSet change)
    {
        if (Volatile.Read(ref _applyingRemote) > 0) return;
        if (!_coordinator.IsAuthenticatedProfile) return;

        var author = _ws.Author;
        foreach (var blockId in change.Blocks)
        {
            var b = _ws.Blocks.Get(blockId);
            if (b is null) continue;
            var pageId = b.IsPageLike ? b.Id : (b.PageId ?? b.ParentId ?? "");
            if (string.IsNullOrEmpty(pageId) || !_coordinator.IsSectionSharedOrRemote(pageId, out var sectionId)) continue;

            if (b.IsDeleted)
            {
                if (_knownType.TryRemove(b.Id, out _))
                {
                    _knownText.TryRemove(b.Id, out _);
                    _coordinator.Crdt.CreateBlockDelete(sectionId, pageId, b.Id, author.Id, author.Name, author.DomainAccount, author.PublicKey);
                }
                continue;
            }

            if (!_knownType.TryGetValue(b.Id, out var prevType))
            {
                _knownType[b.Id] = b.Type;
                _coordinator.Crdt.CreateBlockInsert(
                    sectionId, pageId, b.Id, b.ParentId, b.SortKey, b.Type,
                    author.Id, author.Name, author.DomainAccount, author.PublicKey, b.PropsJson);
                var initialText = b.Content.PlainText;
                _knownText[b.Id] = initialText;
                if (!string.IsNullOrEmpty(initialText))
                    _coordinator.Crdt.CreateTextInsert(sectionId, pageId, b.Id, 0, initialText, author.Id, author.Name, author.DomainAccount, author.PublicKey);
            }
            else
            {
                if (!string.Equals(prevType, b.Type, StringComparison.Ordinal))
                {
                    _knownType[b.Id] = b.Type;
                    _coordinator.Crdt.CreateBlockTypeChange(sectionId, pageId, b.Id, b.Type, author.Id, author.Name, author.DomainAccount, author.PublicKey);
                }
                var newText = b.Content.PlainText;
                var oldText = _knownText.GetValueOrDefault(b.Id, "");
                if (!string.Equals(oldText, newText, StringComparison.Ordinal))
                {
                    _knownText[b.Id] = newText;
                    _coordinator.SyncTextDelta(sectionId, pageId, b.Id, oldText, newText);
                }
            }

            if (b.IsPageLike && _ws.Blocks.GetPageMeta(b.Id) is { } meta)
            {
                var prev = _knownMeta.GetValueOrDefault(b.Id);
                if (!string.Equals(prev.Title, meta.Title, StringComparison.Ordinal))
                    _coordinator.Crdt.CreatePageMetaUpdate(sectionId, b.Id, "title", meta.Title, author.Id, author.Name, author.DomainAccount, author.PublicKey);
                if (!string.Equals(prev.Icon, meta.Icon, StringComparison.Ordinal))
                    _coordinator.Crdt.CreatePageMetaUpdate(sectionId, b.Id, "icon", meta.Icon, author.Id, author.Name, author.DomainAccount, author.PublicKey);
                if (!string.Equals(prev.Cover, meta.Cover, StringComparison.Ordinal))
                    _coordinator.Crdt.CreatePageMetaUpdate(sectionId, b.Id, "cover", meta.Cover, author.Id, author.Name, author.DomainAccount, author.PublicKey);
                _knownMeta[b.Id] = (meta.Title, meta.Icon, meta.Cover);
            }
        }
    }

    private void OnSectionTreeReceived(SectionTreeSyncPayload tree)
    {
        if (tree.Pages.Count == 0) return;
        RunOnWorkspace(() =>
        {
            Interlocked.Increment(ref _applyingRemote);
            try
            {
                var conn = _ws.Vault.Connection;
                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var touchedBlocks = new HashSet<string>(StringComparer.Ordinal);
                var touchedPages = new HashSet<string>(StringComparer.Ordinal);

                using (var tx = conn.BeginTransaction())
                {
                    foreach (var p in tree.Pages)
                    {
                        var existing = _ws.Blocks.Get(p.PageId, includeDeleted: true);
                        var blockType = p.IsDatabase ? BlockTypes.Database : BlockTypes.Page;
                        if (existing is null)
                        {
                            using var cmd = conn.CreateCommand();
                            cmd.Transaction = tx;
                            cmd.CommandText = """
                                INSERT OR IGNORE INTO blocks(id, type, parent_id, page_id, sort_key, content, props, created_at, updated_at, deleted_at, deleted_root)
                                VALUES(@id, @t, @par, @pg, @sk, '[]', @pr, @now, @now, NULL, 0)
                                """;
                            cmd.Parameters.AddWithValue("@id", p.PageId);
                            cmd.Parameters.AddWithValue("@t", blockType);
                            cmd.Parameters.AddWithValue("@par", (object?)p.ParentPageId ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@pg", (object?)p.ParentPageId ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@sk", string.IsNullOrEmpty(p.SortKey) ? "a0" : p.SortKey);
                            cmd.Parameters.AddWithValue("@pr", $"{{\"p2p_remote\":\"{tree.SectionPageId}\"}}");
                            cmd.Parameters.AddWithValue("@now", now);
                            cmd.ExecuteNonQuery();
                        }
                        using (var pcmd = conn.CreateCommand())
                        {
                            pcmd.Transaction = tx;
                            pcmd.CommandText = """
                                INSERT INTO pages(id, title, icon, cover)
                                VALUES(@id, @ti, @ic, @co)
                                ON CONFLICT(id) DO UPDATE SET title=excluded.title, icon=excluded.icon, cover=excluded.cover
                                """;
                            pcmd.Parameters.AddWithValue("@id", p.PageId);
                            pcmd.Parameters.AddWithValue("@ti", p.Title ?? "");
                            pcmd.Parameters.AddWithValue("@ic", (object?)p.Icon ?? DBNull.Value);
                            pcmd.Parameters.AddWithValue("@co", (object?)p.Cover ?? DBNull.Value);
                            pcmd.ExecuteNonQuery();
                        }
                        _knownType[p.PageId] = blockType;
                        _knownMeta[p.PageId] = (p.Title ?? "", p.Icon, p.Cover);
                        touchedBlocks.Add(p.PageId);
                        touchedPages.Add(p.PageId);
                    }
                    tx.Commit();
                }

                if (touchedBlocks.Count > 0)
                    _ws.NotifyExternalChange(touchedBlocks, touchedPages);
            }
            finally
            {
                Interlocked.Decrement(ref _applyingRemote);
            }
        });
    }

    private void OnSectionDisconnected(string sectionPageId)
    {
        if (string.IsNullOrEmpty(sectionPageId)) return;
        // Only remove temporary guest-projected shells marked with p2p_remote == sectionPageId
        if (_dispatchWorkspace is null) return;
        RunOnWorkspace(() =>
        {
            Interlocked.Increment(ref _applyingRemote);
            try
            {
                var conn = _ws.Vault.Connection;
                var marker = $"\"p2p_remote\":\"{sectionPageId}\"";
                var remoteRoots = new List<string>();
                using (var q = conn.CreateCommand())
                {
                    q.CommandText = "SELECT id FROM blocks WHERE props LIKE @m";
                    q.Parameters.AddWithValue("@m", $"%{marker}%");
                    using var r = q.ExecuteReader();
                    while (r.Read()) remoteRoots.Add(r.GetString(0));
                }
                if (remoteRoots.Count == 0) return;

                var allToRemove = new HashSet<string>(StringComparer.Ordinal);
                foreach (var rootId in remoteRoots)
                    foreach (var subId in _ws.Blocks.GetSubtreeIds(rootId))
                        allToRemove.Add(subId);

                using (var tx = conn.BeginTransaction())
                {
                    foreach (var id in allToRemove)
                    {
                        using var sdel = conn.CreateCommand();
                        sdel.Transaction = tx;
                        sdel.CommandText = "DELETE FROM search WHERE rowid=(SELECT rowid FROM blocks WHERE id=@id)";
                        sdel.Parameters.AddWithValue("@id", id);
                        sdel.ExecuteNonQuery();

                        using var bdel = conn.CreateCommand();
                        bdel.Transaction = tx;
                        bdel.CommandText = "DELETE FROM blocks WHERE id=@id";
                        bdel.Parameters.AddWithValue("@id", id);
                        bdel.ExecuteNonQuery();

                        _knownType.TryRemove(id, out _);
                        _knownText.TryRemove(id, out _);
                        _knownMeta.TryRemove(id, out _);
                    }
                    tx.Commit();
                }

                _ws.NotifyExternalChange(new HashSet<string>(), allToRemove);
            }
            finally
            {
                Interlocked.Decrement(ref _applyingRemote);
            }
        });
    }

    private void OnRemoteOperationsBatchApplied(IReadOnlyList<CrdtOperation> ops)
    {
        if (ops.Count == 0) return;
        RunOnWorkspace(() =>
        {
            Interlocked.Increment(ref _applyingRemote);
            try
            {
                ApplyRemoteBatchToWorkspace(ops);
            }
            finally
            {
                Interlocked.Decrement(ref _applyingRemote);
            }
        });
    }

    private void ApplyRemoteBatchToWorkspace(IReadOnlyList<CrdtOperation> ops)
    {
        var conn = _ws.Vault.Connection;
        var touchedBlocks = new HashSet<string>(StringComparer.Ordinal);
        var touchedPages = new HashSet<string>(StringComparer.Ordinal);

        using (var tx = conn.BeginTransaction())
        {
            foreach (var op in ops)
            {
                ApplyRemoteOpInTransaction(conn, tx, op);
                var effectiveBlockId = string.IsNullOrEmpty(op.BlockId) ? op.PageId : op.BlockId;
                if (!string.IsNullOrEmpty(effectiveBlockId)) touchedBlocks.Add(effectiveBlockId);
                if (!string.IsNullOrEmpty(op.PageId)) touchedPages.Add(op.PageId);
            }
            tx.Commit();
        }

        if (touchedBlocks.Count > 0 || touchedPages.Count > 0)
            _ws.NotifyExternalChange(touchedBlocks, touchedPages);
    }

    private void ApplyRemoteOpInTransaction(Microsoft.Data.Sqlite.SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx, CrdtOperation op)
    {
        var now = op.TimestampUtcMs > 0 ? op.TimestampUtcMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        switch (op.Kind)
        {
            case CrdtOpKind.BlockInsert:
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = """
                        INSERT OR IGNORE INTO blocks(id, type, parent_id, page_id, sort_key, content, props, created_at, updated_at, deleted_at, deleted_root)
                        VALUES(@id, @t, @par, @pg, @sk, '[]', @pr, @now, @now, NULL, 0)
                        """;
                    cmd.Parameters.AddWithValue("@id", op.BlockId);
                    cmd.Parameters.AddWithValue("@t", op.BlockType ?? BlockTypes.Paragraph);
                    cmd.Parameters.AddWithValue("@par", (object?)op.ParentId ?? op.PageId);
                    cmd.Parameters.AddWithValue("@pg", op.PageId);
                    cmd.Parameters.AddWithValue("@sk", op.SortKey ?? "a0");
                    cmd.Parameters.AddWithValue("@pr", op.PropsJson ?? "{}");
                    cmd.Parameters.AddWithValue("@now", now);
                    cmd.ExecuteNonQuery();
                }
                if (op.BlockType is BlockTypes.Page or BlockTypes.Database)
                {
                    using var pcmd = conn.CreateCommand();
                    pcmd.Transaction = tx;
                    pcmd.CommandText = "INSERT OR IGNORE INTO pages(id, title) VALUES(@id, '')";
                    pcmd.Parameters.AddWithValue("@id", op.BlockId);
                    pcmd.ExecuteNonQuery();
                }
                _knownType[op.BlockId] = op.BlockType ?? BlockTypes.Paragraph;
                _knownText.TryAdd(op.BlockId, "");
                break;
            }
            case CrdtOpKind.BlockDelete:
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE blocks SET deleted_at=@now, deleted_root=1, updated_at=@now WHERE id=@id";
                cmd.Parameters.AddWithValue("@id", op.BlockId);
                cmd.Parameters.AddWithValue("@now", now);
                cmd.ExecuteNonQuery();
                _knownType.TryRemove(op.BlockId, out _);
                _knownText.TryRemove(op.BlockId, out _);
                break;
            }
            case CrdtOpKind.BlockMove:
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE blocks SET parent_id=@par, sort_key=@sk, updated_at=@now WHERE id=@id";
                cmd.Parameters.AddWithValue("@id", op.BlockId);
                cmd.Parameters.AddWithValue("@par", (object?)op.ParentId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@sk", op.SortKey ?? "a0");
                cmd.Parameters.AddWithValue("@now", now);
                cmd.ExecuteNonQuery();
                break;
            }
            case CrdtOpKind.BlockTypeChange:
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE blocks SET type=@t, updated_at=@now WHERE id=@id";
                cmd.Parameters.AddWithValue("@id", op.BlockId);
                cmd.Parameters.AddWithValue("@t", op.BlockType ?? BlockTypes.Paragraph);
                cmd.Parameters.AddWithValue("@now", now);
                cmd.ExecuteNonQuery();
                _knownType[op.BlockId] = op.BlockType ?? BlockTypes.Paragraph;
                break;
            }
            case CrdtOpKind.TextInsert:
            case CrdtOpKind.TextDelete:
            {
                var crdtText = _coordinator.Crdt.GetBlockText(op.BlockId);
                var richJson = RichText.Plain(crdtText).ToJson();
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE blocks SET content=@c, updated_at=@now WHERE id=@id";
                cmd.Parameters.AddWithValue("@id", op.BlockId);
                cmd.Parameters.AddWithValue("@c", richJson);
                cmd.Parameters.AddWithValue("@now", now);
                cmd.ExecuteNonQuery();
                _knownText[op.BlockId] = crdtText;
                break;
            }
            case CrdtOpKind.PageMetaUpdate:
            {
                var col = op.MetaKey switch
                {
                    "title" => "title",
                    "icon" => "icon",
                    "cover" => "cover",
                    _ => null
                };
                if (col is not null)
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = $"UPDATE pages SET {col}=@v WHERE id=@id";
                    cmd.Parameters.AddWithValue("@id", op.PageId);
                    cmd.Parameters.AddWithValue("@v", (object?)op.MetaValue ?? DBNull.Value);
                    cmd.ExecuteNonQuery();
                    var prev = _knownMeta.GetValueOrDefault(op.PageId);
                    _knownMeta[op.PageId] = col switch
                    {
                        "title" => (op.MetaValue ?? "", prev.Icon, prev.Cover),
                        "icon" => (prev.Title, op.MetaValue, prev.Cover),
                        "cover" => (prev.Title, prev.Icon, op.MetaValue),
                        _ => prev
                    };
                }
                break;
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _ws.Changed -= OnWorkspaceChanged;
        _coordinator.RemoteOperationsBatchApplied -= OnRemoteOperationsBatchApplied;
        _coordinator.SectionTreeReceived -= OnSectionTreeReceived;
        _coordinator.SectionDisconnected -= OnSectionDisconnected;
    }
}

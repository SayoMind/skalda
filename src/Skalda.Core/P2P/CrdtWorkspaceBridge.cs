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
    private readonly ConcurrentDictionary<string, string> _knownText = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _knownType = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string Title, string? Icon, string? Cover)> _knownMeta = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private int _applyingRemote;

    public CrdtWorkspaceBridge(Workspace ws, P2PCoordinator coordinator)
    {
        _ws = ws;
        _coordinator = coordinator;
        _ws.Changed += OnWorkspaceChanged;
        _coordinator.RemoteOperationApplied += OnRemoteOperationApplied;
    }

    public void SeedSectionSnapshot(string sectionPageId)
    {
        var queue = new Queue<string>();
        queue.Enqueue(sectionPageId);
        while (queue.Count > 0)
        {
            var pid = queue.Dequeue();
            var pageBlock = _ws.Blocks.Get(pid);
            if (pageBlock is null || pageBlock.IsDeleted) continue;
            var meta = _ws.Blocks.GetPageMeta(pid);
            _knownMeta[pid] = (meta?.Title ?? "", meta?.Icon, meta?.Cover);
            _knownType[pid] = pageBlock.Type;
            _knownText[pid] = "";

            foreach (var b in _ws.Blocks.GetChildren(pid))
            {
                if (b.IsDeleted) continue;
                _knownType[b.Id] = b.Type;
                _knownText[b.Id] = b.Content.PlainText;
                if (b.IsPageLike) queue.Enqueue(b.Id);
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

    private void OnRemoteOperationApplied(CrdtOperation op)
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _applyingRemote);
            try
            {
                ApplyRemoteToWorkspace(op);
            }
            finally
            {
                Interlocked.Decrement(ref _applyingRemote);
            }
        }
    }

    private void ApplyRemoteToWorkspace(CrdtOperation op)
    {
        var conn = _ws.Vault.Connection;
        var now = op.TimestampUtcMs > 0 ? op.TimestampUtcMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        switch (op.Kind)
        {
            case CrdtOpKind.BlockInsert:
            {
                var existing = _ws.Blocks.Get(op.BlockId);
                if (existing is null)
                {
                    using var tx = conn.BeginTransaction();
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
                    tx.Commit();
                }
                _knownType[op.BlockId] = op.BlockType ?? BlockTypes.Paragraph;
                _knownText.TryAdd(op.BlockId, "");
                break;
            }
            case CrdtOpKind.BlockDelete:
            {
                using var cmd = conn.CreateCommand();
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
                    cmd.CommandText = $"UPDATE pages SET {col}=@v WHERE id=@id";
                    cmd.Parameters.AddWithValue("@id", op.PageId);
                    cmd.Parameters.AddWithValue("@v", (object?)op.MetaValue ?? DBNull.Value);
                    cmd.ExecuteNonQuery();
                    if (_ws.Blocks.GetPageMeta(op.PageId) is { } meta)
                        _knownMeta[op.PageId] = (meta.Title, meta.Icon, meta.Cover);
                }
                break;
            }
        }

        _ws.NotifyExternalChange(new HashSet<string> { op.BlockId }, new HashSet<string> { op.PageId });
    }

    public void Dispose()
    {
        _ws.Changed -= OnWorkspaceChanged;
        _coordinator.RemoteOperationApplied -= OnRemoteOperationApplied;
    }
}

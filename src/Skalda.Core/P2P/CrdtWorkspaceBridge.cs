using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Skalda.Core.Assets;
using Skalda.Core.Model;
using Skalda.Core.P2P.Crdt;

namespace Skalda.Core.P2P;

/// <summary>
/// Bidirectional, echo-loop-free bridge between a local <see cref="Workspace"/> (SQLite)
/// and <see cref="P2PCoordinator"/> (CRDT over TLS/WebSocket), including automatic real-time
/// SHA-256 photo-cover and media-asset fetching with live reactive UI invalidation.
/// </summary>
public sealed partial class CrdtWorkspaceBridge : IDisposable
{
    [GeneratedRegex(@"asset:([0-9a-fA-F]{64})")]
    private static partial Regex AssetPrefixRegex();

    [GeneratedRegex(@"""hash""\s*:\s*""([0-9a-fA-F]{64})""")]
    private static partial Regex AssetHashPropRegex();

    [ThreadStatic]
    private static CrdtWorkspaceBridge? t_applyingBridge;

    [ThreadStatic]
    private static int t_applyingDepth;

    private readonly Workspace _ws;
    private readonly P2PCoordinator _coordinator;
    private readonly Action<Action>? _dispatchWorkspace;
    private readonly ConcurrentDictionary<string, string> _knownText = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _knownType = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _knownProps = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string? ParentId, string SortKey)> _knownPosition = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string Title, string? Icon, string? Cover)> _knownMeta = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _pagesWaitingForAsset = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _blocksWaitingForAsset = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _disposed;

    private bool IsApplyingRemoteOnCurrentThread => ReferenceEquals(t_applyingBridge, this) && t_applyingDepth > 0;

    private void ExecuteApplyingRemote(Action work)
    {
        var prevBridge = t_applyingBridge;
        var prevDepth = t_applyingDepth;
        t_applyingBridge = this;
        t_applyingDepth = ReferenceEquals(prevBridge, this) ? prevDepth + 1 : 1;
        try
        {
            work();
        }
        finally
        {
            t_applyingBridge = prevBridge;
            t_applyingDepth = prevDepth;
        }
    }

    public CrdtWorkspaceBridge(Workspace ws, P2PCoordinator coordinator, Action<Action>? dispatchWorkspace = null)
    {
        _ws = ws;
        _coordinator = coordinator;
        _dispatchWorkspace = dispatchWorkspace;
        _ws.Changed += OnWorkspaceChanged;
        _coordinator.SectionSeedProvider = secId => RunOnWorkspace(() => SeedSectionSnapshot(secId, emitInitialOps: true));
        _coordinator.RemoteOperationsBatchApplied += OnRemoteOperationsBatchApplied;
        _coordinator.SectionTreeReceived += OnSectionTreeReceived;
        _coordinator.SectionDisconnected += OnSectionDisconnected;
        _coordinator.AssetDownloaded += OnAssetDownloaded;
    }

    private void RunOnWorkspace(Action action)
    {
        if (_disposed) return;
        if (_dispatchWorkspace is not null)
        {
            _dispatchWorkspace(() =>
            {
                if (_disposed || !_ws.IsOpen) return;
                lock (_ws.Vault.SyncRoot)
                {
                    if (!_disposed && _ws.IsOpen) action();
                }
            });
        }
        else
        {
            lock (_ws.Vault.SyncRoot)
            {
                if (!_disposed && _ws.IsOpen) action();
            }
        }
    }

    public void SeedSectionSnapshot(string sectionPageId, bool emitInitialOps = false)
    {
        if (_disposed || !_ws.IsOpen) return;
        var existingOps = emitInitialOps
            ? _coordinator.Crdt.OperationLog.Where(o => o.SectionPageId == sectionPageId).ToList()
            : [];
        var existingInserts = emitInitialOps
            ? existingOps
                .Where(o => o.Kind == CrdtOpKind.BlockInsert)
                .Select(o => o.BlockId)
                .ToHashSet(StringComparer.Ordinal)
            : null;
        var latestMetaByPageAndKey = new Dictionary<(string PageId, string Key), string?>(existingOps.Count);
        if (emitInitialOps)
        {
            foreach (var op in existingOps.Where(o => o.Kind == CrdtOpKind.PageMetaUpdate && o.MetaKey is not null))
                latestMetaByPageAndKey[(op.PageId, op.MetaKey!)] = op.MetaValue;
        }

        var author = _ws.Author;
        var canEmit = emitInitialOps && !P2PCoordinator.IsAnonymousAuthor(author);
        var includeSubpages = _coordinator.GetSharedSections()
            .FirstOrDefault(s => s.SectionPageId == sectionPageId)?.IncludeSubpages ?? true;

        var skippedPageIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in _ws.Blocks.GetSubtree(sectionPageId))
        {
            if (b.IsDeleted) continue;
            if (!includeSubpages && b.Id != sectionPageId)
            {
                if (b.IsPageLike || (b.PageId is not null && skippedPageIds.Contains(b.PageId)) || (b.ParentId is not null && skippedPageIds.Contains(b.ParentId)))
                {
                    if (b.IsPageLike) skippedPageIds.Add(b.Id);
                    continue;
                }
            }
            _knownType[b.Id] = b.Type;
            _knownProps[b.Id] = b.PropsJson;
            _knownPosition[b.Id] = (b.ParentId, b.SortKey);
            if (b.IsPageLike)
            {
                var meta = _ws.Blocks.GetPageMeta(b.Id);
                _knownMeta[b.Id] = (meta?.Title ?? "", meta?.Icon, meta?.Cover);
                _knownText[b.Id] = "";
                if (canEmit)
                {
                    if (b.Id != sectionPageId && existingInserts!.Add(b.Id))
                    {
                        _coordinator.Crdt.CreateBlockInsert(
                            sectionPageId, b.PageId ?? sectionPageId, b.Id, b.ParentId, b.SortKey, b.Type,
                            author.Id, author.Name, author.DomainAccount, author.PublicKey, b.PropsJson);
                    }
                    EmitMetaIfChanged(b.Id, "title", meta?.Title);
                    EmitMetaIfChanged(b.Id, "icon", meta?.Icon);
                    EmitMetaIfChanged(b.Id, "cover", meta?.Cover);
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

        void EmitMetaIfChanged(string pageId, string key, string? value)
        {
            if (latestMetaByPageAndKey.TryGetValue((pageId, key), out var prevVal))
            {
                if (!string.Equals(prevVal, value, StringComparison.Ordinal))
                    _coordinator.Crdt.CreatePageMetaUpdate(sectionPageId, pageId, key, value, author.Id, author.Name, author.DomainAccount, author.PublicKey);
            }
            else if (!string.IsNullOrEmpty(value))
            {
                _coordinator.Crdt.CreatePageMetaUpdate(sectionPageId, pageId, key, value, author.Id, author.Name, author.DomainAccount, author.PublicKey);
            }
        }
    }

    private void OnWorkspaceChanged(object? sender, ChangeSet change)
    {
        if (IsApplyingRemoteOnCurrentThread) return;
        if (_disposed || !_coordinator.IsAuthenticatedProfile || !_ws.IsOpen) return;

        lock (_ws.Vault.SyncRoot)
        {
            if (_disposed || !_ws.IsOpen) return;

            var author = _ws.Author;
            var touchedIds = change.Pages.Count == 0
                ? change.Blocks
                : change.Blocks.Union(change.Pages);
            foreach (var blockId in touchedIds)
            {
                var b = _ws.Blocks.Get(blockId, includeDeleted: true);
                if (b is null) continue;
                var pageId = b.IsPageLike ? b.Id : (b.PageId ?? b.ParentId ?? "");
                if (string.IsNullOrEmpty(pageId) || !_coordinator.IsSectionSharedOrRemote(pageId, out var sectionId)) continue;

                if (b.IsDeleted)
                {
                    if (_knownType.TryRemove(b.Id, out _))
                    {
                        _knownText.TryRemove(b.Id, out _);
                        _knownProps.TryRemove(b.Id, out _);
                        _knownPosition.TryRemove(b.Id, out _);
                        _coordinator.Crdt.CreateBlockDelete(sectionId, pageId, b.Id, author.Id, author.Name, author.DomainAccount, author.PublicKey);
                    }
                    continue;
                }

                var curPos = (b.ParentId, b.SortKey);
                if (!_knownType.TryGetValue(b.Id, out var prevType))
                {
                    _knownType[b.Id] = b.Type;
                    _knownProps[b.Id] = b.PropsJson;
                    _knownPosition[b.Id] = curPos;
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
                    if (_knownPosition.TryGetValue(b.Id, out var prevPos) && prevPos != curPos)
                    {
                        _knownPosition[b.Id] = curPos;
                        _coordinator.Crdt.CreateBlockMove(
                            sectionId, pageId, b.Id, b.ParentId, b.SortKey,
                            author.Id, author.Name, author.DomainAccount, author.PublicKey);
                    }
                    else
                    {
                        _knownPosition[b.Id] = curPos;
                    }
                    if (!string.Equals(prevType, b.Type, StringComparison.Ordinal))
                    {
                        _knownType[b.Id] = b.Type;
                        _coordinator.Crdt.CreateBlockTypeChange(sectionId, pageId, b.Id, b.Type, author.Id, author.Name, author.DomainAccount, author.PublicKey);
                    }
                    var prevProps = _knownProps.GetValueOrDefault(b.Id, "{}");
                    if (!string.Equals(prevProps, b.PropsJson, StringComparison.Ordinal) && !b.IsPageLike)
                    {
                        _knownProps[b.Id] = b.PropsJson;
                        // Re-emit BlockInsert with higher Lamport clock carrying updated PropsJson (e.g. image/file asset hash, todo checked)
                        _coordinator.Crdt.CreateBlockInsert(
                            sectionId, pageId, b.Id, b.ParentId, b.SortKey, b.Type,
                            author.Id, author.Name, author.DomainAccount, author.PublicKey, b.PropsJson);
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
    }

    private void OnSectionTreeReceived(SectionTreeSyncPayload tree)
    {
        if (tree.Pages.Count == 0) return;

        RunOnWorkspace(() =>
        {
            var missingAssets = new List<(string Hash, string PageId)>();
            ExecuteApplyingRemote(() =>
            {
                var conn = _ws.Vault.Connection;
                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var touchedBlocks = new HashSet<string>(StringComparer.Ordinal);
                var touchedPages = new HashSet<string>(StringComparer.Ordinal);
                var remoteProps = $"{{\"p2p_remote\":\"{tree.SectionPageId}\"}}";

                _ws.Vault.InTransaction(() =>
                {
                    foreach (var p in tree.Pages)
                    {
                        var blockType = p.IsDatabase ? BlockTypes.Database : BlockTypes.Page;
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.CommandText = """
                                INSERT INTO blocks(id, type, parent_id, page_id, sort_key, content, props, created_at, updated_at, deleted_at, deleted_root)
                                VALUES(@id, @t, @par, @pg, @sk, '[]', @pr, @now, @now, NULL, 0)
                                ON CONFLICT(id) DO UPDATE SET
                                    type=excluded.type,
                                    parent_id=excluded.parent_id,
                                    page_id=excluded.page_id,
                                    sort_key=excluded.sort_key,
                                    props=CASE WHEN blocks.props='{}' THEN excluded.props ELSE blocks.props END
                                """;
                            cmd.Parameters.AddWithValue("@id", p.PageId);
                            cmd.Parameters.AddWithValue("@t", blockType);
                            cmd.Parameters.AddWithValue("@par", (object?)p.ParentPageId ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@pg", (object?)p.ParentPageId ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@sk", string.IsNullOrEmpty(p.SortKey) ? "a0" : p.SortKey);
                            cmd.Parameters.AddWithValue("@pr", remoteProps);
                            cmd.Parameters.AddWithValue("@now", now);
                            cmd.ExecuteNonQuery();
                        }
                        using (var pcmd = conn.CreateCommand())
                        {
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

                        foreach (var hash in ExtractAssetHashes(p.Cover, p.Icon))
                        {
                            if (!HasLocalAssetInWorkspace(hash))
                                missingAssets.Add((hash, p.PageId));
                        }
                    }
                });

                if (touchedBlocks.Count > 0)
                    _ws.NotifyExternalChange(touchedBlocks, touchedPages);
            });

            foreach (var (hash, pageId) in missingAssets)
                QueueAssetDownload(tree.SectionPageId, hash, pageId, blockId: null);
        });
    }

    private void OnSectionDisconnected(string sectionPageId)
    {
        if (string.IsNullOrEmpty(sectionPageId)) return;
        if (_dispatchWorkspace is null) return;
        RunOnWorkspace(() => ExecuteApplyingRemote(() =>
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

            var allToRemove = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rootId in remoteRoots)
            {
                foreach (var subId in _ws.Blocks.GetSubtreeIds(rootId))
                {
                    if (seen.Add(subId)) allToRemove.Add(subId);
                }
            }
            // Delete leaf-first so self-referencing blocks.parent_id FK never fails
            allToRemove.Reverse();

            _ws.Vault.InTransaction(() =>
            {
                foreach (var id in allToRemove)
                {
                    using var sdel = conn.CreateCommand();
                    sdel.CommandText = "DELETE FROM search WHERE rowid=(SELECT rowid FROM blocks WHERE id=@id)";
                    sdel.Parameters.AddWithValue("@id", id);
                    sdel.ExecuteNonQuery();

                    using var bdel = conn.CreateCommand();
                    bdel.CommandText = "DELETE FROM blocks WHERE id=@id";
                    bdel.Parameters.AddWithValue("@id", id);
                    bdel.ExecuteNonQuery();

                    _knownType.TryRemove(id, out _);
                    _knownText.TryRemove(id, out _);
                    _knownProps.TryRemove(id, out _);
                    _knownPosition.TryRemove(id, out _);
                    _knownMeta.TryRemove(id, out _);
                }
            });

            _ws.NotifyExternalChange(new HashSet<string>(), seen);
        }));
    }

    private void OnRemoteOperationsBatchApplied(IReadOnlyList<CrdtOperation> ops)
    {
        if (ops.Count == 0) return;

        RunOnWorkspace(() =>
        {
            var missingAssets = new List<(string SectionId, string Hash, string PageId, string? BlockId)>();
            ExecuteApplyingRemote(() => ApplyRemoteBatchToWorkspace(ops, missingAssets));
            foreach (var (sectionId, hash, pageId, blockId) in missingAssets)
                QueueAssetDownload(sectionId, hash, pageId, blockId);
        });
    }

    private void ApplyRemoteBatchToWorkspace(
        IReadOnlyList<CrdtOperation> ops,
        List<(string SectionId, string Hash, string PageId, string? BlockId)> missingAssets)
    {
        var conn = _ws.Vault.Connection;
        var touchedBlocks = new HashSet<string>(StringComparer.Ordinal);
        var touchedPages = new HashSet<string>(StringComparer.Ordinal);

        _ws.Vault.InTransaction(() =>
        {
            foreach (var op in ops)
            {
                ApplyRemoteOpInTransaction(conn, op, missingAssets);
                var effectiveBlockId = string.IsNullOrEmpty(op.BlockId) ? op.PageId : op.BlockId;
                if (!string.IsNullOrEmpty(effectiveBlockId)) touchedBlocks.Add(effectiveBlockId);
                if (!string.IsNullOrEmpty(op.PageId)) touchedPages.Add(op.PageId);
            }
        });

        if (touchedBlocks.Count > 0 || touchedPages.Count > 0)
            _ws.NotifyExternalChange(touchedBlocks, touchedPages);
    }

    private void ApplyRemoteOpInTransaction(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        CrdtOperation op,
        List<(string SectionId, string Hash, string PageId, string? BlockId)> missingAssets)
    {
        var now = op.TimestampUtcMs > 0 ? op.TimestampUtcMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        switch (op.Kind)
        {
            case CrdtOpKind.BlockInsert:
            {
                var converged = _coordinator.Crdt.GetBlock(op.BlockId);
                if (converged is null) break;
                EnsureRemotePagePlaceholder(conn, op.SectionPageId, op.PageId, now);
                var effectiveParent = converged.ParentId ?? op.PageId;
                if (!string.IsNullOrEmpty(effectiveParent) && !string.Equals(effectiveParent, op.PageId, StringComparison.Ordinal))
                    EnsureRemoteBlockPlaceholder(conn, effectiveParent, op.PageId, now);

                var bType = converged.BlockType;
                var propsJson = converged.PropsJson;
                var sortKey = converged.SortKey;
                object deletedAtVal = converged.IsDeleted ? now : DBNull.Value;
                var deletedRootVal = converged.IsDeleted ? 1 : 0;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = """
                        INSERT INTO blocks(id, type, parent_id, page_id, sort_key, content, props, created_at, updated_at, deleted_at, deleted_root)
                        VALUES(@id, @t, @par, @pg, @sk, '[]', @pr, @now, @now, @da, @dr)
                        ON CONFLICT(id) DO UPDATE SET
                            type=excluded.type,
                            parent_id=excluded.parent_id,
                            sort_key=excluded.sort_key,
                            props=excluded.props,
                            deleted_at=excluded.deleted_at,
                            deleted_root=excluded.deleted_root,
                            updated_at=excluded.updated_at
                        """;
                    cmd.Parameters.AddWithValue("@id", op.BlockId);
                    cmd.Parameters.AddWithValue("@t", bType);
                    cmd.Parameters.AddWithValue("@par", string.IsNullOrEmpty(effectiveParent) ? DBNull.Value : effectiveParent);
                    cmd.Parameters.AddWithValue("@pg", string.IsNullOrEmpty(op.PageId) ? DBNull.Value : op.PageId);
                    cmd.Parameters.AddWithValue("@sk", sortKey);
                    cmd.Parameters.AddWithValue("@pr", propsJson);
                    cmd.Parameters.AddWithValue("@now", now);
                    cmd.Parameters.AddWithValue("@da", deletedAtVal);
                    cmd.Parameters.AddWithValue("@dr", deletedRootVal);
                    cmd.ExecuteNonQuery();
                }
                if (bType is BlockTypes.Page or BlockTypes.Database)
                {
                    using var pcmd = conn.CreateCommand();
                    pcmd.CommandText = "INSERT OR IGNORE INTO pages(id, title) VALUES(@id, '')";
                    pcmd.Parameters.AddWithValue("@id", op.BlockId);
                    pcmd.ExecuteNonQuery();
                }
                if (converged.IsDeleted)
                {
                    _knownType.TryRemove(op.BlockId, out _);
                    _knownProps.TryRemove(op.BlockId, out _);
                    _knownPosition.TryRemove(op.BlockId, out _);
                }
                else
                {
                    _knownType[op.BlockId] = bType;
                    _knownProps[op.BlockId] = propsJson;
                    _knownPosition[op.BlockId] = (string.IsNullOrEmpty(effectiveParent) ? null : effectiveParent, sortKey);
                    _knownText.TryAdd(op.BlockId, "");
                }

                foreach (var hash in ExtractAssetHashes(propsJson))
                {
                    if (!HasLocalAssetInWorkspace(hash))
                        missingAssets.Add((op.SectionPageId, hash, op.PageId ?? "", op.BlockId));
                }
                break;
            }
            case CrdtOpKind.BlockDelete:
            {
                var converged = _coordinator.Crdt.GetBlock(op.BlockId);
                if (converged is { IsDeleted: false }) break;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "UPDATE blocks SET deleted_at=@now, deleted_root=1, updated_at=@now WHERE id=@id";
                cmd.Parameters.AddWithValue("@id", op.BlockId);
                cmd.Parameters.AddWithValue("@now", now);
                cmd.ExecuteNonQuery();
                _knownType.TryRemove(op.BlockId, out _);
                _knownText.TryRemove(op.BlockId, out _);
                _knownProps.TryRemove(op.BlockId, out _);
                _knownPosition.TryRemove(op.BlockId, out _);
                break;
            }
            case CrdtOpKind.BlockMove:
            {
                var converged = _coordinator.Crdt.GetBlock(op.BlockId);
                if (converged is null) break;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "UPDATE blocks SET parent_id=@par, sort_key=@sk, updated_at=@now WHERE id=@id";
                cmd.Parameters.AddWithValue("@id", op.BlockId);
                cmd.Parameters.AddWithValue("@par", (object?)converged.ParentId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@sk", converged.SortKey);
                cmd.Parameters.AddWithValue("@now", now);
                cmd.ExecuteNonQuery();
                _knownPosition[op.BlockId] = (converged.ParentId, converged.SortKey);
                break;
            }
            case CrdtOpKind.BlockTypeChange:
            {
                var converged = _coordinator.Crdt.GetBlock(op.BlockId);
                if (converged is null) break;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "UPDATE blocks SET type=@t, updated_at=@now WHERE id=@id";
                cmd.Parameters.AddWithValue("@id", op.BlockId);
                cmd.Parameters.AddWithValue("@t", converged.BlockType);
                cmd.Parameters.AddWithValue("@now", now);
                cmd.ExecuteNonQuery();
                _knownType[op.BlockId] = converged.BlockType;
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
                    var convergedMeta = _coordinator.Crdt.GetPageMeta(op.PageId, col);
                    var effectiveVal = convergedMeta.HasValue ? convergedMeta.Value.Value : op.MetaValue;
                    EnsureRemotePagePlaceholder(conn, op.SectionPageId, op.PageId, now);

                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"UPDATE pages SET {col}=@v WHERE id=@id";
                    cmd.Parameters.AddWithValue("@id", op.PageId);
                    cmd.Parameters.AddWithValue("@v", (object?)effectiveVal ?? DBNull.Value);
                    cmd.ExecuteNonQuery();
                    var prev = _knownMeta.GetValueOrDefault(op.PageId);
                    _knownMeta[op.PageId] = col switch
                    {
                        "title" => (effectiveVal ?? "", prev.Icon, prev.Cover),
                        "icon" => (prev.Title, effectiveVal, prev.Cover),
                        "cover" => (prev.Title, prev.Icon, effectiveVal),
                        _ => prev
                    };

                    foreach (var hash in ExtractAssetHashes(effectiveVal))
                    {
                        if (!HasLocalAssetInWorkspace(hash))
                            missingAssets.Add((op.SectionPageId, hash, op.PageId, null));
                    }
                }
                break;
            }
            case CrdtOpKind.DatabaseCellSet:
            {
                if (string.IsNullOrEmpty(op.PropertyId)) break;
                var convergedCell = _coordinator.Crdt.GetDatabaseCell(op.PageId, op.PropertyId);
                var effectiveVal = convergedCell?.ValueJson ?? op.CellValueJson ?? "";
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT OR REPLACE INTO db_values(page_id, property_id, value) VALUES(@pg, @pr, @v)";
                cmd.Parameters.AddWithValue("@pg", op.PageId);
                cmd.Parameters.AddWithValue("@pr", op.PropertyId);
                cmd.Parameters.AddWithValue("@v", effectiveVal);
                cmd.ExecuteNonQuery();
                break;
            }
        }
    }

    private static void EnsureRemotePagePlaceholder(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        string sectionPageId,
        string pageId,
        long now)
    {
        if (string.IsNullOrEmpty(pageId)) return;
        var remoteProps = string.IsNullOrEmpty(sectionPageId) ? "{}" : $"{{\"p2p_remote\":\"{sectionPageId}\"}}";
        using (var bcmd = conn.CreateCommand())
        {
            bcmd.CommandText = """
                INSERT OR IGNORE INTO blocks(id, type, parent_id, page_id, sort_key, content, props, created_at, updated_at, deleted_at, deleted_root)
                VALUES(@id, 'page', NULL, NULL, 'a0', '[]', @pr, @now, @now, NULL, 0)
                """;
            bcmd.Parameters.AddWithValue("@id", pageId);
            bcmd.Parameters.AddWithValue("@pr", remoteProps);
            bcmd.Parameters.AddWithValue("@now", now);
            bcmd.ExecuteNonQuery();
        }
        using (var pcmd = conn.CreateCommand())
        {
            pcmd.CommandText = "INSERT OR IGNORE INTO pages(id, title) VALUES(@id, '')";
            pcmd.Parameters.AddWithValue("@id", pageId);
            pcmd.ExecuteNonQuery();
        }
    }

    private static void EnsureRemoteBlockPlaceholder(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        string blockId,
        string pageId,
        long now)
    {
        using var bcmd = conn.CreateCommand();
        bcmd.CommandText = """
            INSERT OR IGNORE INTO blocks(id, type, parent_id, page_id, sort_key, content, props, created_at, updated_at, deleted_at, deleted_root)
            VALUES(@id, 'paragraph', @pg, @pg, 'a0', '[]', '{}', @now, @now, NULL, 0)
            """;
        bcmd.Parameters.AddWithValue("@id", blockId);
        bcmd.Parameters.AddWithValue("@pg", (object?)pageId ?? DBNull.Value);
        bcmd.Parameters.AddWithValue("@now", now);
        bcmd.ExecuteNonQuery();
    }

    private bool HasLocalAssetInWorkspace(string hash)
    {
        var asset = _ws.Assets.Get(hash);
        return asset is not null && File.Exists(_ws.Assets.GetPath(asset));
    }

    private static IEnumerable<string> ExtractAssetHashes(params string?[] values)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in values)
        {
            if (string.IsNullOrEmpty(v)) continue;
            foreach (Match m in AssetPrefixRegex().Matches(v))
                found.Add(m.Groups[1].Value.ToLowerInvariant());
            foreach (Match m in AssetHashPropRegex().Matches(v))
                found.Add(m.Groups[1].Value.ToLowerInvariant());
        }
        return found;
    }

    private void QueueAssetDownload(string sectionPageId, string assetHash, string pageId, string? blockId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(sectionPageId) || !P2PChunkSyncService.IsValidSha256Hex(assetHash))
            return;

        var normalized = assetHash.ToLowerInvariant();
        if (!string.IsNullOrEmpty(pageId))
            _pagesWaitingForAsset.GetOrAdd(normalized, _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))[pageId] = 1;
        if (!string.IsNullOrEmpty(blockId))
            _blocksWaitingForAsset.GetOrAdd(normalized, _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))[blockId] = 1;

        _ = Task.Run(async () =>
        {
            try
            {
                await _coordinator.DownloadAssetFromSectionAsync(sectionPageId, normalized).ConfigureAwait(false);
            }
            catch
            {
                // Keep background asset fetch non-fatal
            }
        });
    }

    private void OnAssetDownloaded(string sectionPageId, string assetHash)
    {
        if (_disposed) return;
        var normalized = assetHash.ToLowerInvariant();

        RunOnWorkspace(() =>
        {
            var pagesToRefresh = new HashSet<string>(StringComparer.Ordinal);
            var blocksToRefresh = new HashSet<string>(StringComparer.Ordinal);

            if (_pagesWaitingForAsset.TryRemove(normalized, out var waitingPages))
            {
                foreach (var pid in waitingPages.Keys)
                {
                    pagesToRefresh.Add(pid);
                    blocksToRefresh.Add(pid);
                }
            }
            if (_blocksWaitingForAsset.TryRemove(normalized, out var waitingBlocks))
            {
                foreach (var bid in waitingBlocks.Keys)
                    blocksToRefresh.Add(bid);
            }

            // Also scan any known pages/blocks referencing asset:<hash> (e.g. downloaded via CrdtSnapshotResponse)
            var refToken = AssetStore.ReferencePrefix + normalized;
            foreach (var (pid, meta) in _knownMeta)
            {
                if (string.Equals(meta.Cover, refToken, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(meta.Icon, refToken, StringComparison.OrdinalIgnoreCase))
                {
                    pagesToRefresh.Add(pid);
                    blocksToRefresh.Add(pid);
                }
            }
            foreach (var (bid, props) in _knownProps)
            {
                if (props.Contains(normalized, StringComparison.OrdinalIgnoreCase))
                {
                    blocksToRefresh.Add(bid);
                    if (_ws.Blocks.Get(bid) is { PageId: { Length: > 0 } ownerPage })
                        pagesToRefresh.Add(ownerPage);
                }
            }

            if (pagesToRefresh.Count > 0 || blocksToRefresh.Count > 0)
                ExecuteApplyingRemote(() => _ws.NotifyExternalChange(blocksToRefresh, pagesToRefresh));
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _ws.Changed -= OnWorkspaceChanged;
        if (_coordinator.SectionSeedProvider is not null) _coordinator.SectionSeedProvider = null;
        _coordinator.RemoteOperationsBatchApplied -= OnRemoteOperationsBatchApplied;
        _coordinator.SectionTreeReceived -= OnSectionTreeReceived;
        _coordinator.SectionDisconnected -= OnSectionDisconnected;
        _coordinator.AssetDownloaded -= OnAssetDownloaded;
    }
}

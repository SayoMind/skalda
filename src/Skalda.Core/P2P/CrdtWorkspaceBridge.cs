using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Skalda.Core.Assets;
using Skalda.Core.Storage;
using Skalda.Core.Diagnostics;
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
    private readonly ConcurrentDictionary<string, RichText> _knownText = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _knownType = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _knownProps = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string? ParentId, string SortKey)> _knownPosition = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string Title, string? Icon, string? Cover)> _knownMeta = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _knownComments = new(StringComparer.Ordinal);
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
        _ws.Comments.Changed += OnWorkspaceCommentsChanged;
        // Synchronous seeding under Vault.SyncRoot guarantees OperationLog is populated before snapshots are sent
        _coordinator.SectionSeedProvider = secId =>
        {
            if (_disposed || !_ws.IsOpen) return;
            lock (_ws.Vault.SyncRoot)
            {
                if (!_disposed && _ws.IsOpen) SeedSectionSnapshot(secId, emitInitialOps: true);
            }
        };
        _coordinator.LocalBlockPageResolver = ResolveLocalBlockOwnerPage;
        _coordinator.LocalIsPrivatePageOrBlock = IsLocalPrivatePageOrBlock;
        _coordinator.LocalSectionAssetHashesProvider = GetLocalSectionAssetHashes;
        _coordinator.RemoteOperationsBatchApplied += OnRemoteOperationsBatchApplied;
        _coordinator.SectionTreeReceived += OnSectionTreeReceived;
        _coordinator.SectionDisconnected += OnSectionDisconnected;
        _coordinator.AssetDownloaded += OnAssetDownloaded;
    }

    private string? ResolveLocalBlockOwnerPage(string blockId)
    {
        if (_disposed || !_ws.IsOpen || string.IsNullOrEmpty(blockId)) return null;
        lock (_ws.Vault.SyncRoot)
        {
            if (_disposed || !_ws.IsOpen) return null;
            var b = _ws.Blocks.Get(blockId, includeDeleted: true);
            if (b is null) return null;
            return b.IsPageLike ? b.Id : b.PageId;
        }
    }

    private bool IsLocalPrivatePageOrBlock(string remoteSectionPageId, string? pageId, string? blockId)
    {
        if (_disposed || !_ws.IsOpen) return false;
        lock (_ws.Vault.SyncRoot)
        {
            if (_disposed || !_ws.IsOpen) return false;
            bool IsPrivateExistingBlock(string? id)
            {
                if (string.IsNullOrEmpty(id)) return false;
                var b = _ws.Blocks.Get(id, includeDeleted: true);
                if (b is null) return false;
                if (IsMirror(b, remoteSectionPageId)) return false;
                if (!b.IsPageLike && b.PageId is { } ownerId && _ws.Blocks.Get(ownerId, includeDeleted: true) is { } owner)
                    return !IsMirror(owner, remoteSectionPageId);
                return true;
            }

            return IsPrivateExistingBlock(pageId) || IsPrivateExistingBlock(blockId);
        }
    }

    private IReadOnlySet<string> GetLocalSectionAssetHashes(string sectionPageId)
    {
        if (_disposed || !_ws.IsOpen || string.IsNullOrEmpty(sectionPageId))
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (_ws.Vault.SyncRoot)
        {
            if (_disposed || !_ws.IsOpen)
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var includeSub = _coordinator.GetSharedSections()
                .FirstOrDefault(s => s.SectionPageId == sectionPageId)?.IncludeSubpages ?? true;
            return P2PForkService.CollectSectionAssetHashes(_ws, sectionPageId, includeSub);
        }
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

        var databases = new List<string>();
        var rows = new List<string>();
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
                _knownText[b.Id] = RichText.Empty;
                if (canEmit)
                {
                    if (b.Id != sectionPageId && existingInserts!.Add(b.Id))
                    {
                        _coordinator.Crdt.CreateBlockInsert(
                            sectionPageId, b.PageId ?? sectionPageId, b.Id, b.ParentId, b.SortKey, b.Type,
                            author.Id, author.Name, author.DomainAccount, author.PublicKey, b.PropsJson);
                    }
                    if (b.Type == BlockTypes.Database) databases.Add(b.Id);
                    else if (b.ParentId is { } parent && _knownType.GetValueOrDefault(parent) == BlockTypes.Database)
                        rows.Add(b.Id);
                    EmitMetaIfChanged(b.Id, "title", meta?.Title);
                    EmitMetaIfChanged(b.Id, "icon", meta?.Icon);
                    EmitMetaIfChanged(b.Id, "cover", meta?.Cover);
                }
            }
            else
            {
                var plain = b.Content.PlainText;
                _knownText[b.Id] = b.Content;
                var ownerPage = b.PageId ?? sectionPageId;
                if (canEmit && existingInserts!.Add(b.Id))
                {
                    _coordinator.Crdt.CreateBlockInsert(
                        sectionPageId, ownerPage, b.Id, b.ParentId, b.SortKey, b.Type,
                        author.Id, author.Name, author.DomainAccount, author.PublicKey, b.PropsJson);
                    if (!string.IsNullOrEmpty(plain))
                        _coordinator.Crdt.CreateTextInsert(
                            sectionPageId, ownerPage, b.Id, 0, plain,
                            author.Id, author.Name, author.DomainAccount, author.PublicKey, Crdt.RgaTextBuffer.Styles(b.Content));
                }
            }
        }

        // Owners and row blocks must exist before views and cells with foreign keys.
        foreach (var db in databases) SyncDatabasePropertiesToCrdt(sectionPageId, db, author);
        foreach (var row in rows) SyncDatabaseRowCellsToCrdt(sectionPageId, row, author);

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
                    _knownText[b.Id] = b.Content;
                    if (!string.IsNullOrEmpty(initialText))
                        _coordinator.Crdt.CreateTextInsert(sectionId, pageId, b.Id, 0, initialText, author.Id, author.Name, author.DomainAccount, author.PublicKey, Crdt.RgaTextBuffer.Styles(b.Content));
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
                    var newText = b.Content;
                    var oldText = _knownText.GetValueOrDefault(b.Id, RichText.Empty);
                    if (!oldText.Equals(newText))
                    {
                        _knownText[b.Id] = newText;
                        _coordinator.SyncTextDelta(sectionId, pageId, b.Id, oldText, newText);
                    }
                }

                if (b.IsPageLike && _ws.Blocks.GetPageMeta(b.Id) is { } meta)
                {
                    var prev = _knownMeta.GetValueOrDefault(b.Id);
                    if (!string.Equals(prev.Title, meta.Title, StringComparison.Ordinal))
                    {
                        var op = _coordinator.Crdt.CreatePageMetaUpdate(sectionId, b.Id, "title", meta.Title, author.Id, author.Name, author.DomainAccount, author.PublicKey);
                        Log.Info($"[P2P] Outbound SetPageMeta(title) page={b.Id} lamport={op.Id.Lamport} len={meta.Title?.Length ?? 0}");
                        _coordinator.UpdateSectionOrPageTitle(b.Id, meta.Title);
                    }
                    if (!string.Equals(prev.Icon, meta.Icon, StringComparison.Ordinal))
                        _coordinator.Crdt.CreatePageMetaUpdate(sectionId, b.Id, "icon", meta.Icon, author.Id, author.Name, author.DomainAccount, author.PublicKey);
                    if (!string.Equals(prev.Cover, meta.Cover, StringComparison.Ordinal))
                        _coordinator.Crdt.CreatePageMetaUpdate(sectionId, b.Id, "cover", meta.Cover, author.Id, author.Name, author.DomainAccount, author.PublicKey);
                    _knownMeta[b.Id] = (meta.Title ?? "", meta.Icon, meta.Cover);
                }

                // Emit DatabasePropertyUpsert / DatabaseCellSet for shared databases and rows
                if (b.Type == BlockTypes.Database)
                    SyncDatabasePropertiesToCrdt(sectionId, b.Id, author);
                else if (b.Type == BlockTypes.Page && !string.IsNullOrEmpty(b.ParentId))
                {
                    var parentBlock = _ws.Blocks.Get(b.ParentId);
                    if (parentBlock?.Type == BlockTypes.Database)
                        SyncDatabaseRowCellsToCrdt(sectionId, b.Id, author);
                }
            }
        }
    }

    private void SyncDatabasePropertiesToCrdt(string sectionId, string databaseId, Identity.AuthorInfo author)
    {
        var conn = _ws.Vault.Connection;
        using var cmd = conn.CreateCommand();
        var present = new HashSet<string>();
        cmd.CommandText = "SELECT id, name, type, config, sort_key FROM db_properties WHERE database_id=@db";
        cmd.Parameters.AddWithValue("@db", databaseId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var pid = r.GetString(0);
            var name = r.GetString(1);
            var type = r.GetString(2);
            var config = r.GetString(3);
            var sortKey = r.GetString(4);
            present.Add(pid);
            var current = _coordinator.Crdt.GetDatabaseProperty(pid);
            if (current is null || current.IsDeleted || current.Name != name || current.Type != type ||
                current.ConfigJson != config || current.SortKey != sortKey)
            {
                _coordinator.Crdt.CreateDatabasePropertyUpsert(
                    sectionId, databaseId, pid, name, type, config,
                    author.Id, author.Name, author.DomainAccount, author.PublicKey, sortKey);
            }
        }

        foreach (var missing in _coordinator.Crdt.LiveProperties(databaseId).Where(x => !present.Contains(x.PropertyId)))
            _coordinator.Crdt.CreateDatabasePropertyUpsert(sectionId, databaseId, missing.PropertyId,
                missing.Name, missing.Type, missing.ConfigJson, author.Id, author.Name, author.DomainAccount,
                author.PublicKey, missing.SortKey, deleted: true);

        foreach (var view in conn.Query("SELECT id, owner_block, name, type, config, sort_key FROM db_views WHERE database_id=@db",
            row => new DatabaseViewPayload(row.GetString(0), row.StringOrNull(1), row.GetString(2), row.GetString(3),
                row.GetString(4), row.GetString(5)), ("@db", databaseId)))
        {
            if (view.OwnerBlock is { } owner && !_knownType.ContainsKey(owner)) continue;
            if (_coordinator.Crdt.GetDatabaseView(view.Id) != view)
                _coordinator.Crdt.CreateDatabaseViewUpsert(sectionId, databaseId, view,
                    author.Id, author.Name, author.DomainAccount, author.PublicKey);
        }
    }

    private void SyncDatabaseRowCellsToCrdt(string sectionId, string rowPageId, Identity.AuthorInfo author)
    {
        var conn = _ws.Vault.Connection;
        using var cmd = conn.CreateCommand();
        var present = new HashSet<string>();
        cmd.CommandText = "SELECT property_id, value FROM db_values WHERE page_id=@pg";
        cmd.Parameters.AddWithValue("@pg", rowPageId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var propId = r.GetString(0);
            present.Add(propId);
            var valJson = r.GetString(1);
            if (_coordinator.Crdt.GetDatabaseCell(rowPageId, propId)?.ValueJson != valJson)
            {
                _coordinator.Crdt.CreateDatabaseCellSet(
                    sectionId, rowPageId, propId, valJson,
                    author.Id, author.Name, author.DomainAccount, author.PublicKey);
            }
        }
        foreach (var missing in _coordinator.Crdt.LiveCells(rowPageId).Where(x => !present.Contains(x.PropertyId)))
            _coordinator.Crdt.CreateDatabaseCellSet(sectionId, rowPageId, missing.PropertyId, "null",
                author.Id, author.Name, author.DomainAccount, author.PublicKey);
    }

    private void OnWorkspaceCommentsChanged(object? sender, string pageId)
    {
        if (IsApplyingRemoteOnCurrentThread) return;
        if (_disposed || !_coordinator.IsAuthenticatedProfile || !_ws.IsOpen) return;
        if (!_coordinator.IsSectionSharedOrRemote(pageId, out var sectionId)) return;

        lock (_ws.Vault.SyncRoot)
        {
            if (_disposed || !_ws.IsOpen) return;
            var author = _ws.Author;
            foreach (var thread in _ws.Comments.GetThreads(pageId, includeResolved: true))
            {
                foreach (var c in thread.Comments)
                {
                    if (c.IsDeleted || !_knownComments.TryAdd(c.Id, 1)) continue;
                    _coordinator.Crdt.CreateCommentAdd(
                        sectionId, pageId, thread.BlockId, c.Id, c.Body,
                        author.Id, author.Name, author.DomainAccount, author.PublicKey);
                }
            }
        }
    }

    private static bool IsMirror(Block block, string sectionId) =>
        block.Props["p2p_remote"] is System.Text.Json.Nodes.JsonValue marker &&
        marker.TryGetValue<string>(out var owner) && owner == sectionId;

    internal void OnSectionTreeReceived(SectionTreeSyncPayload tree)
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
                var remoteProps = JsonSerializer.Serialize(new Dictionary<string, string> { ["p2p_remote"] = tree.SectionPageId });

                // Topologically order pages (parents before children) so self-referencing parent_id FK never fails
                var byId = tree.Pages.ToDictionary(p => p.PageId, StringComparer.Ordinal);
                var orderedPages = new List<RemotePageNode>(tree.Pages.Count);
                var visited = new HashSet<string>(StringComparer.Ordinal);
                void VisitPage(RemotePageNode node)
                {
                    if (!visited.Add(node.PageId)) return;
                    if (!string.IsNullOrEmpty(node.ParentPageId) && byId.TryGetValue(node.ParentPageId, out var parentNode))
                        VisitPage(parentNode);
                    orderedPages.Add(node);
                }
                foreach (var node in tree.Pages) VisitPage(node);

                _ws.Vault.InTransaction(() =>
                {
                    // Validate the entire tree inside the write transaction, including trashed IDs.
                    if (orderedPages.Any(p => _ws.Blocks.Get(p.PageId, includeDeleted: true) is { } existing &&
                        !IsMirror(existing, tree.SectionPageId))) return;
                    foreach (var p in orderedPages)
                    {
                        var blockType = p.IsDatabase ? BlockTypes.Database : BlockTypes.Page;
                        var validParent = !string.IsNullOrEmpty(p.ParentPageId) && byId.ContainsKey(p.ParentPageId)
                            ? p.ParentPageId
                            : null;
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
                            cmd.Parameters.AddWithValue("@par", (object?)validParent ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@pg", (object?)validParent ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@sk", SafeSortKey(p.SortKey));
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
                {
                    _ws.InvalidateRemoteEdits(touchedBlocks);
                    _ws.NotifyExternalChange(touchedBlocks, touchedPages);
                }
            });

            foreach (var (hash, pageId) in missingAssets)
                QueueAssetDownload(tree.SectionPageId, hash, pageId, blockId: null);
        });
    }

    private void OnSectionDisconnected(string sectionPageId)
    {
        if (string.IsNullOrEmpty(sectionPageId)) return;
        if (!_coordinator.IsSectionShared(sectionPageId) && !_coordinator.HasActiveRemoteSectionOrSession(sectionPageId))
            _coordinator.Crdt.ForgetSection(sectionPageId);

        RunOnWorkspace(() => ExecuteApplyingRemote(() =>
        {
            // Guard against a fast reconnect race before this dispatched cleanup ran
            if (_coordinator.IsSectionShared(sectionPageId) || _coordinator.HasActiveRemoteSectionOrSession(sectionPageId))
                return;

            var conn = _ws.Vault.Connection;
            var remoteRoots = new List<string>();
            using (var q = conn.CreateCommand())
            {
                q.CommandText = "SELECT id FROM blocks WHERE CASE WHEN json_valid(props) THEN json_extract(props, '$.p2p_remote') END = @m";
                q.Parameters.AddWithValue("@m", sectionPageId);
                using var r = q.ExecuteReader();
                while (r.Read()) remoteRoots.Add(r.GetString(0));
            }
            if (remoteRoots.Count == 0)
            {
                _coordinator.Crdt.ForgetSection(sectionPageId);
                return;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rootId in remoteRoots)
            {
                foreach (var subId in _ws.Blocks.GetSubtreeIds(rootId))
                    seen.Add(subId);
            }

            // Build strict topological bottom-up (leaves before parents) delete order so self-referencing
            // blocks.parent_id FK never fails regardless of SQLite rowid or UUID scan order.
            var parentOf = new Dictionary<string, string?>(seen.Count, StringComparer.Ordinal);
            var childCount = new Dictionary<string, int>(seen.Count, StringComparer.Ordinal);
            foreach (var id in seen) childCount[id] = 0;

            using (var pq = conn.CreateCommand())
            {
                pq.CommandText = "SELECT id, parent_id FROM blocks WHERE id IN (SELECT value FROM json_each(@ids))";
                pq.Parameters.AddWithValue("@ids", JsonSerializer.Serialize(seen));
                using var pr = pq.ExecuteReader();
                while (pr.Read())
                {
                    var id = pr.GetString(0);
                    var par = pr.IsDBNull(1) ? null : pr.GetString(1);
                    parentOf[id] = par;
                    if (par is not null && childCount.ContainsKey(par))
                        childCount[par]++;
                }
            }

            var orderedLeavesFirst = new List<string>(seen.Count);
            var ready = new Queue<string>(childCount.Where(kv => kv.Value == 0).Select(kv => kv.Key));
            while (ready.Count > 0)
            {
                var leaf = ready.Dequeue();
                orderedLeavesFirst.Add(leaf);
                if (parentOf.TryGetValue(leaf, out var par) && par is not null && childCount.TryGetValue(par, out var rem))
                {
                    rem--;
                    childCount[par] = rem;
                    if (rem == 0) ready.Enqueue(par);
                }
            }
            var hasCycleRemainder = orderedLeavesFirst.Count < seen.Count;
            if (hasCycleRemainder)
            {
                foreach (var id in seen)
                    if (!orderedLeavesFirst.Contains(id)) orderedLeavesFirst.Add(id);
            }

            _ws.Vault.InTransaction(() =>
            {
                if (hasCycleRemainder)
                {
                    using var breakCycle = conn.CreateCommand();
                    breakCycle.CommandText = "UPDATE blocks SET parent_id=NULL WHERE id IN (SELECT value FROM json_each(@ids))";
                    breakCycle.Parameters.AddWithValue("@ids", JsonSerializer.Serialize(orderedLeavesFirst));
                    breakCycle.ExecuteNonQuery();
                }

                foreach (var id in orderedLeavesFirst)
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

            foreach (var (_, waitingPages) in _pagesWaitingForAsset)
            {
                foreach (var id in seen) waitingPages.TryRemove(id, out _);
            }
            foreach (var (_, waitingBlocks) in _blocksWaitingForAsset)
            {
                foreach (var id in seen) waitingBlocks.TryRemove(id, out _);
            }

            _coordinator.Crdt.ForgetSection(sectionPageId);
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
        var touchedCommentPages = new HashSet<string>(StringComparer.Ordinal);

        _ws.Vault.InTransaction(() =>
        {
            foreach (var op in ops)
            {
                ApplyRemoteOpInTransaction(conn, op, missingAssets, touchedCommentPages);
                var effectiveBlockId = string.IsNullOrEmpty(op.BlockId) ? op.PageId : op.BlockId;
                if (!string.IsNullOrEmpty(effectiveBlockId)) touchedBlocks.Add(effectiveBlockId);
                if (!string.IsNullOrEmpty(op.PageId)) touchedPages.Add(op.PageId);
            }
        });

        _ws.InvalidateRemoteEdits(touchedBlocks);
        if (touchedBlocks.Count > 0 || touchedPages.Count > 0)
            _ws.NotifyExternalChange(touchedBlocks, touchedPages);
        foreach (var cp in touchedCommentPages)
            _ws.Comments.NotifyExternalChange(cp);
    }

    private void ApplyRemoteOpInTransaction(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        CrdtOperation op,
        List<(string SectionId, string Hash, string PageId, string? BlockId)> missingAssets,
        HashSet<string> touchedCommentPages)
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
                var propsJson = SanitizePropsJson(converged.PropsJson, $"CRDT BlockInsert block={op.BlockId}");
                if (!_coordinator.IsSectionShared(op.SectionPageId) && bType is BlockTypes.Page or BlockTypes.Database)
                {
                    var props = System.Text.Json.Nodes.JsonNode.Parse(propsJson)!.AsObject();
                    props["p2p_remote"] = op.SectionPageId;
                    propsJson = props.ToJsonString();
                }
                var sortKey = converged.SortKey;
                var crdtText = _coordinator.Crdt.GetBlockRichText(op.BlockId);
                var contentJson = crdtText.ToJson();
                object deletedAtVal = converged.IsDeleted ? now : DBNull.Value;
                var deletedRootVal = converged.IsDeleted ? 1 : 0;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = """
                        INSERT INTO blocks(id, type, parent_id, page_id, sort_key, content, props, created_at, updated_at, deleted_at, deleted_root)
                        VALUES(@id, @t, @par, @pg, @sk, @c, @pr, @now, @now, @da, @dr)
                        ON CONFLICT(id) DO UPDATE SET
                            type=excluded.type,
                            parent_id=excluded.parent_id,
                            sort_key=excluded.sort_key,
                            content=excluded.content,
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
                    cmd.Parameters.AddWithValue("@c", contentJson);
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
                    _knownText[op.BlockId] = crdtText;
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
                if (!string.IsNullOrEmpty(converged.ParentId))
                {
                    if (string.Equals(converged.ParentId, op.PageId, StringComparison.Ordinal))
                        EnsureRemotePagePlaceholder(conn, op.SectionPageId, op.PageId, now);
                    else
                        EnsureRemoteBlockPlaceholder(conn, converged.ParentId, op.PageId, now);
                }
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
                var crdtText = _coordinator.Crdt.GetBlockRichText(op.BlockId);
                var richJson = crdtText.ToJson();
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
                    if (col == "title") effectiveVal ??= "";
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
                    if (col == "title")
                    {
                        Log.Info($"[P2P] Inbound SetPageMeta(title) page={op.PageId} from={op.AuthorName} lamport={op.Id.Lamport} len={effectiveVal?.Length ?? 0}");
                        _coordinator.UpdateSectionOrPageTitle(op.PageId, effectiveVal ?? "");
                    }

                    foreach (var hash in ExtractAssetHashes(effectiveVal))
                    {
                        if (!HasLocalAssetInWorkspace(hash))
                            missingAssets.Add((op.SectionPageId, hash, op.PageId, null));
                    }
                }
                break;
            }
            case CrdtOpKind.DatabaseViewUpsert:
            {
                if (op.View is null || _coordinator.Crdt.GetDatabaseView(op.View.Id) is not { } view) break;
                EnsureRemotePagePlaceholder(conn, op.SectionPageId, op.PageId, now);
                if (view.OwnerBlock is { } owner && _ws.Blocks.Get(owner) is null) break;
                conn.Exec("""
                    INSERT INTO db_views(id, database_id, owner_block, name, type, config, sort_key)
                    VALUES(@id, @db, @owner, @name, @type, @config, @sort)
                    ON CONFLICT(id) DO UPDATE SET owner_block=excluded.owner_block, name=excluded.name,
                        type=excluded.type, config=excluded.config, sort_key=excluded.sort_key
                    WHERE db_views.database_id=excluded.database_id
                    """, ("@id", view.Id), ("@db", op.PageId), ("@owner", view.OwnerBlock), ("@name", view.Name),
                    ("@type", view.Type), ("@config", SanitizePropsJson(view.Config, "view")), ("@sort", SafeSortKey(view.SortKey)));
                break;
            }
            case CrdtOpKind.DatabasePropertyDelete:
            case CrdtOpKind.DatabasePropertyUpsert:
            {
                if (string.IsNullOrEmpty(op.PropertyId) || string.IsNullOrEmpty(op.PageId)) break;
                var convergedProp = _coordinator.Crdt.GetDatabaseProperty(op.PropertyId);
                if (convergedProp?.IsDeleted == true)
                {
                    conn.Exec("DELETE FROM db_properties WHERE database_id=@db AND id=@id AND type <> 'title'",
                        ("@db", op.PageId), ("@id", op.PropertyId));
                    break;
                }
                var propName = convergedProp?.Name ?? op.PropertyName ?? "";
                var propType = convergedProp?.Type ?? op.PropertyType ?? "text";
                var propConfig = SanitizePropsJson(convergedProp?.ConfigJson ?? op.PropertyConfigJson, "property");
                EnsureRemotePagePlaceholder(conn, op.SectionPageId, op.PageId, now);
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO db_properties(id, database_id, name, type, config, sort_key)
                    VALUES(@id, @db, @nm, @tp, @cf, @sort)
                    ON CONFLICT(id) DO UPDATE SET name=excluded.name, type=excluded.type, config=excluded.config, sort_key=excluded.sort_key
                    WHERE db_properties.database_id=excluded.database_id
                    """;
                cmd.Parameters.AddWithValue("@id", op.PropertyId);
                cmd.Parameters.AddWithValue("@db", op.PageId);
                cmd.Parameters.AddWithValue("@nm", propName);
                cmd.Parameters.AddWithValue("@tp", propType);
                var sort = SafeSortKey(convergedProp?.SortKey);
                cmd.Parameters.AddWithValue("@sort", sort);
                cmd.Parameters.AddWithValue("@cf", propConfig);
                cmd.ExecuteNonQuery();
                break;
            }
            case CrdtOpKind.DatabaseCellSet:
            {
                if (string.IsNullOrEmpty(op.PropertyId) || string.IsNullOrEmpty(op.PageId)) break;
                // Guard FK constraints so out-of-order DatabaseCellSet never aborts the whole batch transaction
                using (var checkProp = conn.CreateCommand())
                {
                    checkProp.CommandText = "SELECT 1 FROM db_properties WHERE id=@pr LIMIT 1";
                    checkProp.Parameters.AddWithValue("@pr", op.PropertyId);
                    if (checkProp.ExecuteScalar() is null) break;
                }
                EnsureRemotePagePlaceholder(conn, op.SectionPageId, op.PageId, now);
                var convergedCell = _coordinator.Crdt.GetDatabaseCell(op.PageId, op.PropertyId);
                if (convergedCell?.ValueJson == "null")
                {
                    conn.Exec("DELETE FROM db_values WHERE page_id=@pg AND property_id=@pr",
                        ("@pg", op.PageId), ("@pr", op.PropertyId));
                    break;
                }
                var effectiveVal = SafeValue(convergedCell?.ValueJson ?? op.CellValueJson);
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT OR REPLACE INTO db_values(page_id, property_id, value) VALUES(@pg, @pr, @v)";
                cmd.Parameters.AddWithValue("@pg", op.PageId);
                cmd.Parameters.AddWithValue("@pr", op.PropertyId);
                cmd.Parameters.AddWithValue("@v", effectiveVal);
                cmd.ExecuteNonQuery();
                break;
            }
            case CrdtOpKind.CommentAdd:
            {
                if (string.IsNullOrEmpty(op.CommentId) || string.IsNullOrEmpty(op.PageId)) break;
                var targetBlockId = string.IsNullOrEmpty(op.BlockId) ? op.PageId : op.BlockId;
                var threadId = $"p2p_thread_{op.CommentId}";
                using (var tcmd = conn.CreateCommand())
                {
                    tcmd.CommandText = """
                        INSERT OR IGNORE INTO comment_threads(id, page_id, block_id, status, detached, created_at)
                        VALUES(@tid, @pg, @blk, 'open', 0, @now)
                        """;
                    tcmd.Parameters.AddWithValue("@tid", threadId);
                    tcmd.Parameters.AddWithValue("@pg", op.PageId);
                    tcmd.Parameters.AddWithValue("@blk", targetBlockId);
                    tcmd.Parameters.AddWithValue("@now", now);
                    tcmd.ExecuteNonQuery();
                }
                using (var ccmd = conn.CreateCommand())
                {
                    ccmd.CommandText = """
                        INSERT OR IGNORE INTO comments(id, thread_id, parent_id, author_id, author_name, author_domain, body, created_at, deleted)
                        VALUES(@cid, @tid, NULL, @aid, @anm, @adom, @body, @now, 0)
                        """;
                    ccmd.Parameters.AddWithValue("@cid", op.CommentId);
                    ccmd.Parameters.AddWithValue("@tid", threadId);
                    ccmd.Parameters.AddWithValue("@aid", op.AuthorId);
                    ccmd.Parameters.AddWithValue("@anm", op.AuthorName);
                    ccmd.Parameters.AddWithValue("@adom", (object?)op.AuthorDomainAccount ?? DBNull.Value);
                    ccmd.Parameters.AddWithValue("@body", op.CommentBody ?? "");
                    ccmd.Parameters.AddWithValue("@now", now);
                    ccmd.ExecuteNonQuery();
                }
                _knownComments[op.CommentId] = 1;
                touchedCommentPages.Add(op.PageId);
                break;
            }
        }
    }

    private void EnsureRemotePagePlaceholder(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        string sectionPageId,
        string pageId,
        long now)
    {
        if (string.IsNullOrEmpty(pageId)) return;
        // On the host (IsSectionShared == true), guest-created pages are local owned pages, not p2p_remote
        var remoteProps = string.IsNullOrEmpty(sectionPageId) || _coordinator.IsSectionShared(sectionPageId)
            ? "{}"
            : JsonSerializer.Serialize(new Dictionary<string, string> { ["p2p_remote"] = sectionPageId });
        using (var bcmd = conn.CreateCommand())
        {
            bcmd.CommandText = """
                INSERT OR IGNORE INTO blocks(id, type, parent_id, page_id, sort_key, content, props, created_at, updated_at, deleted_at, deleted_root)
                VALUES(@id, 'page', NULL, NULL, @sk, '[]', @pr, @now, @now, NULL, 0)
                """;
            bcmd.Parameters.AddWithValue("@sk", SafeSortKey(null));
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
            VALUES(@id, 'paragraph', @pg, @pg, @sk, '[]', '{}', @now, @now, NULL, 0)
            """;
        bcmd.Parameters.AddWithValue("@sk", SafeSortKey(null));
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

    /// <summary>Validates that peer-supplied block props JSON parses as a JSON object; falls back to "{}" with a warning log.</summary>
    internal static string SanitizePropsJson(string? raw, string context)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "{}";
        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(raw) is System.Text.Json.Nodes.JsonObject)
                return raw;
        }
        catch (JsonException) { }
        Log.Info($"[P2P] WARN: Sanitized malformed PropsJson ({context}) to '{{}}'");
        return "{}";
    }

    internal static string SafeSortKey(string? key) =>
        key is { Length: > 0 } && Ordering.FractionalIndex.IsValid(key) ? key : Ordering.FractionalIndex.Between(null, null);

    internal static string SafeValue(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "null";
        try { using var parsed = JsonDocument.Parse(raw); return raw; }
        catch (JsonException) { return "null"; }
    }

    /// <summary>Validates that peer-supplied block rich-text content JSON parses cleanly; falls back to "[]" with a warning log.</summary>
    internal static string SanitizeContentJson(string? raw, string context)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "[]";
        try
        {
            _ = RichText.FromJson(raw);
            return raw;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            Log.Info($"[P2P] WARN: Sanitized malformed ContentJson ({context}) to '[]': {ex.Message}");
            return "[]";
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _ws.Changed -= OnWorkspaceChanged;
        _ws.Comments.Changed -= OnWorkspaceCommentsChanged;
        if (_coordinator.SectionSeedProvider is not null) _coordinator.SectionSeedProvider = null;
        _coordinator.LocalBlockPageResolver = null;
        _coordinator.LocalIsPrivatePageOrBlock = null;
        _coordinator.LocalSectionAssetHashesProvider = null;
        _coordinator.RemoteOperationsBatchApplied -= OnRemoteOperationsBatchApplied;
        _coordinator.SectionTreeReceived -= OnSectionTreeReceived;
        _coordinator.SectionDisconnected -= OnSectionDisconnected;
        _coordinator.AssetDownloaded -= OnAssetDownloaded;
    }
}

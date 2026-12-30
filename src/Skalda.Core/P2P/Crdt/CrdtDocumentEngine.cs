using System.Text;
using Skalda.Core.Model;
using Skalda.Core.Revisions;

namespace Skalda.Core.P2P.Crdt;

/// <summary>
/// Replicated Growable Array (RGA) character buffer for convergent concurrent text editing
/// with local caret preservation.
/// </summary>
public sealed class RgaTextBuffer
{
    private sealed class Node
    {
        public required CrdtOpId Id { get; init; }
        public required char Ch { get; init; }
        public TextSpan? Style { get; init; }
        public bool Deleted { get; set; }
    }

    private readonly List<Node> _nodes = [];
    private readonly Dictionary<CrdtOpId, int> _indexById = [];
    private readonly Dictionary<CrdtOpId, List<CrdtOperation>> _pendingOrphans = [];
    internal int PendingCount { get; private set; }

    public RichText GetRichText()
    {
        List<TextSpan> spans = [];
        var run = new StringBuilder();
        TextSpan? style = null;
        void Finish()
        {
            if (run.Length == 0) return;
            var text = run.ToString();
            spans.Add(style is null ? new TextSpan(text) : style.Equation is null
                ? style with { Text = text } : style with { Equation = text });
            run.Clear();
        }
        foreach (var node in _nodes)
        {
            if (node.Deleted) continue;
            if (node.Style != style) Finish();
            style = node.Style;
            run.Append(node.Ch);
        }
        Finish();
        return RichText.From(spans);
    }

    internal static TextSpan?[] Styles(RichText text)
    {
        var styles = new TextSpan?[text.PlainText.Length];
        int start = 0;
        foreach (var span in text.Spans)
        {
            int length = (span.Equation ?? span.Text).Length;
            if (!span.IsPlainRun || span.Marks != null)
                Array.Fill(styles, span.Equation == null ? span with { Text = "" } : span with { Equation = "" }, start, length);
            start += length;
        }
        return styles;
    }

    public string GetText()
    {
        var sb = new StringBuilder(_nodes.Count);
        foreach (var n in _nodes)
        {
            if (!n.Deleted) sb.Append(n.Ch);
        }
        return sb.ToString();
    }

    public int VisibleLength { get; private set; }

    public CrdtOpId? GetOpIdAtVisibleIndex(int visibleIndex)
    {
        if (visibleIndex < 0) return null;
        var seen = 0;
        foreach (var n in _nodes)
        {
            if (n.Deleted) continue;
            if (seen == visibleIndex) return n.Id;
            seen++;
        }
        return null;
    }

    public bool ApplyInsert(CrdtOpId id, CrdtOpId? anchorOpId, char ch, ref int localCaret, TextSpan? style = null)
    {
        if (_indexById.ContainsKey(id)) return false;

        int insertAt;
        if (anchorOpId is null)
        {
            insertAt = 0;
        }
        else if (_indexById.TryGetValue(anchorOpId.Value, out var anchorIdx))
        {
            insertAt = anchorIdx + 1;
        }
        else
        {
            // Anchor hasn't arrived yet (out-of-order delivery)
            return false;
        }

        // Standard RGA tie-breaking: scan past nodes with higher OpId inserted at the same anchor
        while (insertAt < _nodes.Count && _nodes[insertAt].Id > id)
            insertAt++;

        var visibleBeforeInsert = insertAt == _nodes.Count ? VisibleLength : 0;
        if (insertAt != _nodes.Count)
            for (var i = 0; i < insertAt; i++)
                if (!_nodes[i].Deleted) visibleBeforeInsert++;
        VisibleLength++;

        _nodes.Insert(insertAt, new Node { Id = id, Ch = ch, Style = style });
        if (insertAt == _nodes.Count - 1) _indexById[id] = insertAt;
        else RebuildIndex();

        if (visibleBeforeInsert <= localCaret)
            localCaret++;

        return true;
    }

    public bool ApplyDelete(CrdtOpId targetOpId, ref int localCaret)
    {
        if (!_indexById.TryGetValue(targetOpId, out var idx)) return false;
        var node = _nodes[idx];
        if (node.Deleted) return true;

        var visibleBeforeDelete = 0;
        for (var i = 0; i < idx; i++)
        {
            if (!_nodes[i].Deleted) visibleBeforeDelete++;
        }

        node.Deleted = true;
        VisibleLength--;
        if (visibleBeforeDelete < localCaret && localCaret > 0)
            localCaret--;

        return true;
    }

    private void RebuildIndex()
    {
        _indexById.Clear();
        for (var i = 0; i < _nodes.Count; i++)
            _indexById[_nodes[i].Id] = i;
    }

    internal void QueuePending(CrdtOperation op)
    {
        var dependency = op.Kind == CrdtOpKind.TextInsert ? op.AnchorOpId : op.TargetOpId;
        if (dependency is not { } id || PendingCount >= 4096 || _indexById.ContainsKey(id)) return;
        if (!_pendingOrphans.TryGetValue(id, out var list)) _pendingOrphans[id] = list = [];
        list.Add(op);
        PendingCount++;
    }

    internal void DrainPending(CrdtOpId anchor, ref int localCaret)
    {
        if (!_pendingOrphans.ContainsKey(anchor)) return;
        Queue<CrdtOpId> ready = new();
        ready.Enqueue(anchor);
        while (ready.TryDequeue(out var id))
        {
            if (!_pendingOrphans.Remove(id, out var list)) continue;
            PendingCount -= list.Count;
            foreach (var op in list)
            {
                if (op.Kind == CrdtOpKind.TextDelete) ApplyDelete(id, ref localCaret);
                else if (ApplyInsert(op.Id, id, op.Character, ref localCaret, op.Style)) ready.Enqueue(op.Id);
            }
        }
    }
}

public sealed class CrdtBlockState
{
    public string BlockId { get; init; } = "";
    public string SectionPageId { get; set; } = "";
    public string PageId { get; set; } = "";
    public string? ParentId { get; set; }
    public string SortKey { get; set; } = Ordering.FractionalIndex.Between(null, null);
    public string BlockType { get; set; } = "paragraph";
    public string PropsJson { get; set; } = "{}";
    public bool IsDeleted { get; set; }
    public RgaTextBuffer Text { get; } = new();

    internal CrdtOpId InsertClock { get; set; }
    internal CrdtOpId MoveClock { get; set; }
    internal CrdtOpId TypeClock { get; set; }
    internal CrdtOpId DeleteClock { get; set; }
}

public sealed record CrdtDbPropertyState(
    string PropertyId,
    string DatabaseId,
    string Name,
    string Type,
    string ConfigJson,
    CrdtOpId Clock,
    string? SortKey = null,
    bool IsDeleted = false);

public sealed record CrdtDbCellState(
    string PageId,
    string PropertyId,
    string ValueJson,
    CrdtOpId Clock);

public sealed record CrdtCommentState(
    string CommentId,
    string PageId,
    string? BlockId,
    string AuthorId,
    string AuthorName,
    string? AuthorDomainAccount,
    string Body,
    long TimestampUtcMs);

/// <summary>
/// Operational CRDT engine (VectorClock + Lamport + deterministic PeerId tie-breaker)
/// supporting blocks, RGA rich text, database properties/cells, comments, deduplication,
/// caret preservation, and RevisionEntry author attribution.
/// </summary>
public sealed class CrdtDocumentEngine
{
    private readonly string _localPeerId;
    private readonly VectorClock _vectorClock = new();
    private readonly HashSet<CrdtOpId> _seenOps = [];
    private readonly List<CrdtOperation> _opLog = [];
    private readonly Dictionary<string, CrdtBlockState> _blocks = new(StringComparer.Ordinal);
    private readonly Dictionary<(string PageId, string MetaKey), (string? Value, CrdtOpId Clock)> _pageMeta = [];
    private readonly Dictionary<string, CrdtOperation> _dbViews = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CrdtDbPropertyState> _dbProperties = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, CrdtDbCellState>> _dbCells = [];
    private readonly Dictionary<string, CrdtCommentState> _comments = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    private long _lamport;
    private long _seq;

    public CrdtDocumentEngine(string localPeerId)
    {
        if (string.IsNullOrWhiteSpace(localPeerId))
            throw new ArgumentException("Local peer ID is required.", nameof(localPeerId));
        _localPeerId = localPeerId;
    }

    public event Action<RevisionEntry>? RevisionRecorded;
    public event Action<IReadOnlyList<CrdtOperation>>? LocalOperationsGenerated;

    public long LamportClock { get { lock (_gate) return _lamport; } }
    public IReadOnlyList<CrdtOperation> OperationLog { get { lock (_gate) return _opLog.ToList(); } }

    public RichText GetBlockRichText(string blockId)
    {
        lock (_gate)
            return _blocks.TryGetValue(blockId, out var b) ? b.Text.GetRichText() : RichText.Empty;
    }

    public string GetBlockText(string blockId)
    {
        lock (_gate)
            return _blocks.TryGetValue(blockId, out var b) ? b.Text.GetText() : "";
    }

    public CrdtOperation CreatePageMetaUpdate(
        string sectionPageId,
        string pageId,
        string metaKey,
        string? metaValue,
        string authorId,
        string authorName,
        string? authorDomainAccount,
        string? authorPublicKey = null)
    {
        CrdtOperation op;
        lock (_gate)
        {
            var id = NextOpId();
            op = new CrdtOperation(id, CrdtOpKind.PageMetaUpdate, sectionPageId, pageId, pageId, authorId, authorName, authorDomainAccount, authorPublicKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                MetaKey = metaKey,
                MetaValue = metaValue,
                VectorClock = _vectorClock.Snapshot()
            };
            var dummy = 0;
            ApplyOperation(op, isRemote: false, ref dummy);
        }
        LocalOperationsGenerated?.Invoke([op]);
        return op;
    }

    public CrdtOpId NextOpId()
    {
        lock (_gate)
        {
            _lamport++;
            _seq++;
            _vectorClock.Increment(_localPeerId);
            return new CrdtOpId(_lamport, _localPeerId, _seq);
        }
    }

    public CrdtOperation CreateBlockInsert(
        string sectionPageId,
        string pageId,
        string blockId,
        string? parentId,
        string sortKey,
        string blockType,
        string authorId,
        string authorName,
        string? authorDomainAccount,
        string? authorPublicKey = null,
        string? propsJson = null)
    {
        CrdtOperation op;
        lock (_gate)
        {
            var id = NextOpId();
            op = new CrdtOperation(id, CrdtOpKind.BlockInsert, sectionPageId, pageId, blockId, authorId, authorName, authorDomainAccount, authorPublicKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                ParentId = parentId,
                SortKey = sortKey,
                BlockType = blockType,
                PropsJson = propsJson ?? "{}",
                VectorClock = _vectorClock.Snapshot()
            };
            var dummy = 0;
            ApplyOperation(op, isRemote: false, ref dummy);
        }
        LocalOperationsGenerated?.Invoke([op]);
        return op;
    }

    public CrdtOperation CreateBlockMove(
        string sectionPageId,
        string pageId,
        string blockId,
        string? parentId,
        string sortKey,
        string authorId,
        string authorName,
        string? authorDomainAccount,
        string? authorPublicKey = null)
    {
        CrdtOperation op;
        lock (_gate)
        {
            var id = NextOpId();
            op = new CrdtOperation(id, CrdtOpKind.BlockMove, sectionPageId, pageId, blockId, authorId, authorName, authorDomainAccount, authorPublicKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                ParentId = parentId,
                SortKey = sortKey,
                VectorClock = _vectorClock.Snapshot()
            };
            var dummy = 0;
            ApplyOperation(op, isRemote: false, ref dummy);
        }
        LocalOperationsGenerated?.Invoke([op]);
        return op;
    }

    public CrdtOperation CreateBlockDelete(
        string sectionPageId,
        string pageId,
        string blockId,
        string authorId,
        string authorName,
        string? authorDomainAccount,
        string? authorPublicKey = null)
    {
        CrdtOperation op;
        lock (_gate)
        {
            var id = NextOpId();
            op = new CrdtOperation(id, CrdtOpKind.BlockDelete, sectionPageId, pageId, blockId, authorId, authorName, authorDomainAccount, authorPublicKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                VectorClock = _vectorClock.Snapshot()
            };
            var dummy = 0;
            ApplyOperation(op, isRemote: false, ref dummy);
        }
        LocalOperationsGenerated?.Invoke([op]);
        return op;
    }

    public CrdtOperation CreateBlockTypeChange(
        string sectionPageId,
        string pageId,
        string blockId,
        string blockType,
        string authorId,
        string authorName,
        string? authorDomainAccount,
        string? authorPublicKey = null)
    {
        CrdtOperation op;
        lock (_gate)
        {
            var id = NextOpId();
            op = new CrdtOperation(id, CrdtOpKind.BlockTypeChange, sectionPageId, pageId, blockId, authorId, authorName, authorDomainAccount, authorPublicKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                BlockType = blockType,
                VectorClock = _vectorClock.Snapshot()
            };
            var dummy = 0;
            ApplyOperation(op, isRemote: false, ref dummy);
        }
        LocalOperationsGenerated?.Invoke([op]);
        return op;
    }

    public IReadOnlyList<CrdtOperation> CreateTextInsert(
        string sectionPageId,
        string pageId,
        string blockId,
        int visibleIndex,
        string text,
        string authorId,
        string authorName,
        string? authorDomainAccount,
        string? authorPublicKey = null, TextSpan?[]? styles = null)
    {
        if (string.IsNullOrEmpty(text)) return [];
        var generated = new List<CrdtOperation>(text.Length);
        lock (_gate)
        {
            var block = GetOrCreateBlock(sectionPageId, pageId, blockId);
            var anchor = visibleIndex <= 0 ? null : block.Text.GetOpIdAtVisibleIndex(visibleIndex - 1);
            var dummyCaret = visibleIndex;
            foreach (var ch in text)
            {
                var id = NextOpId();
                var op = new CrdtOperation(id, CrdtOpKind.TextInsert, sectionPageId, pageId, blockId, authorId, authorName, authorDomainAccount, authorPublicKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                {
                    AnchorOpId = anchor,
                    TextValue = char.IsSurrogate(ch) ? "\uFFFD" : ch.ToString(),
                    Utf16Unit = char.IsSurrogate(ch) ? ch : null,
                    Style = styles?[generated.Count],
                    VectorClock = _vectorClock.Snapshot()
                };
                ApplyOperation(op, isRemote: false, ref dummyCaret);
                generated.Add(op);
                anchor = id;
            }
        }
        LocalOperationsGenerated?.Invoke(generated);
        return generated;
    }

    public IReadOnlyList<CrdtOperation> CreateTextDelete(
        string sectionPageId,
        string pageId,
        string blockId,
        int visibleIndex,
        int length,
        string authorId,
        string authorName,
        string? authorDomainAccount,
        string? authorPublicKey = null)
    {
        if (length <= 0) return [];
        var generated = new List<CrdtOperation>(length);
        lock (_gate)
        {
            var block = GetOrCreateBlock(sectionPageId, pageId, blockId);
            var dummyCaret = visibleIndex;
            for (var i = 0; i < length; i++)
            {
                var target = block.Text.GetOpIdAtVisibleIndex(visibleIndex);
                if (target is null) break;
                var id = NextOpId();
                var op = new CrdtOperation(id, CrdtOpKind.TextDelete, sectionPageId, pageId, blockId, authorId, authorName, authorDomainAccount, authorPublicKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                {
                    TargetOpId = target,
                    VectorClock = _vectorClock.Snapshot()
                };
                ApplyOperation(op, isRemote: false, ref dummyCaret);
                generated.Add(op);
            }
        }
        if (generated.Count > 0)
            LocalOperationsGenerated?.Invoke(generated);
        return generated;
    }

    public CrdtOperation CreateDatabasePropertyUpsert(
        string sectionPageId,
        string databaseId,
        string propertyId,
        string propertyName,
        string propertyType,
        string configJson,
        string authorId,
        string authorName,
        string? authorDomainAccount,
        string? authorPublicKey = null,
        string? sortKey = null, bool deleted = false)
    {
        CrdtOperation op;
        lock (_gate)
        {
            var id = NextOpId();
            op = new CrdtOperation(id, deleted ? CrdtOpKind.DatabasePropertyDelete : CrdtOpKind.DatabasePropertyUpsert, sectionPageId, databaseId, databaseId, authorId, authorName, authorDomainAccount, authorPublicKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                SortKey = sortKey,
                PropertyId = propertyId,
                PropertyName = propertyName,
                PropertyType = propertyType,
                PropertyConfigJson = configJson,
                VectorClock = _vectorClock.Snapshot()
            };
            var dummy = 0;
            ApplyOperation(op, isRemote: false, ref dummy);
        }
        LocalOperationsGenerated?.Invoke([op]);
        return op;
    }

    public CrdtOperation CreateDatabaseViewUpsert(
        string sectionPageId,
        string databaseId,
        DatabaseViewPayload view,
        string authorId,
        string authorName,
        string? authorDomainAccount,
        string? authorPublicKey = null)
    {
        CrdtOperation op;
        lock (_gate)
        {
            var id = NextOpId();
            op = new CrdtOperation(id, CrdtOpKind.DatabaseViewUpsert, sectionPageId, databaseId, databaseId, authorId, authorName, authorDomainAccount, authorPublicKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                View = view,
                VectorClock = _vectorClock.Snapshot()
            };
            var dummy = 0;
            ApplyOperation(op, isRemote: false, ref dummy);
        }
        LocalOperationsGenerated?.Invoke([op]);
        return op;
    }

    public CrdtOperation CreateDatabaseCellSet(
        string sectionPageId,
        string rowPageId,
        string propertyId,
        string valueJson,
        string authorId,
        string authorName,
        string? authorDomainAccount,
        string? authorPublicKey = null)
    {
        CrdtOperation op;
        lock (_gate)
        {
            var id = NextOpId();
            op = new CrdtOperation(id, CrdtOpKind.DatabaseCellSet, sectionPageId, rowPageId, rowPageId, authorId, authorName, authorDomainAccount, authorPublicKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                PropertyId = propertyId,
                CellValueJson = valueJson,
                VectorClock = _vectorClock.Snapshot()
            };
            var dummy = 0;
            ApplyOperation(op, isRemote: false, ref dummy);
        }
        LocalOperationsGenerated?.Invoke([op]);
        return op;
    }

    public CrdtOperation CreateCommentAdd(
        string sectionPageId,
        string pageId,
        string? blockId,
        string commentId,
        string body,
        string authorId,
        string authorName,
        string? authorDomainAccount,
        string? authorPublicKey = null)
    {
        CrdtOperation op;
        lock (_gate)
        {
            var id = NextOpId();
            op = new CrdtOperation(id, CrdtOpKind.CommentAdd, sectionPageId, pageId, blockId ?? pageId, authorId, authorName, authorDomainAccount, authorPublicKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                CommentId = commentId,
                CommentBody = body,
                VectorClock = _vectorClock.Snapshot()
            };
            var dummy = 0;
            ApplyOperation(op, isRemote: false, ref dummy);
        }
        LocalOperationsGenerated?.Invoke([op]);
        return op;
    }

    /// <summary>
    /// Applies an incoming or local CRDT operation idempotently (no echo loops).
    /// Returns true if the operation was newly applied, false if already seen.
    /// </summary>
    public bool ApplyOperation(CrdtOperation op, bool isRemote, ref int localCaretForBlock)
    {
        RevisionEntry? revision = null;
        lock (_gate)
        {
            if (!_seenOps.Add(op.Id))
                return false;

            _lamport = Math.Max(_lamport, op.Id.Lamport) + 1;
            _vectorClock.Merge(op.VectorClock);
            _opLog.Add(op);

            switch (op.Kind)
            {
                case CrdtOpKind.BlockInsert:
                {
                    var b = GetOrCreateBlock(op.SectionPageId, op.PageId, op.BlockId);
                    if (op.Id >= b.InsertClock)
                    {
                        b.PageId = op.PageId;
                        b.PropsJson = op.PropsJson ?? b.PropsJson;
                        b.InsertClock = op.Id;
                        if (op.Id > b.DeleteClock) b.IsDeleted = false;
                    }
                    // Independent LWW registers for position and block type so concurrent
                    // BlockInsert (e.g. props/checkbox update) never clobbers newer BlockMove/BlockTypeChange
                    if (op.Id >= b.MoveClock)
                    {
                        b.ParentId = op.ParentId;
                        b.SortKey = CrdtWorkspaceBridge.SafeSortKey(op.SortKey ?? b.SortKey);
                        b.MoveClock = op.Id;
                    }
                    if (op.Id >= b.TypeClock && op.BlockType is not null)
                    {
                        b.BlockType = op.BlockType;
                        b.TypeClock = op.Id;
                    }
                    revision = MakeRevision(op, RevisionAction.Created, null, b.BlockType);
                    break;
                }
                case CrdtOpKind.BlockMove:
                {
                    var b = GetOrCreateBlock(op.SectionPageId, op.PageId, op.BlockId);
                    if (op.Id >= b.MoveClock)
                    {
                        b.ParentId = op.ParentId;
                        b.SortKey = CrdtWorkspaceBridge.SafeSortKey(op.SortKey ?? b.SortKey);
                        b.MoveClock = op.Id;
                    }
                    revision = MakeRevision(op, RevisionAction.Moved, null, b.SortKey);
                    break;
                }
                case CrdtOpKind.BlockDelete:
                {
                    var b = GetOrCreateBlock(op.SectionPageId, op.PageId, op.BlockId);
                    if (op.Id >= b.DeleteClock)
                    {
                        b.IsDeleted = true;
                        b.DeleteClock = op.Id;
                    }
                    revision = MakeRevision(op, RevisionAction.Deleted, null, null);
                    break;
                }
                case CrdtOpKind.BlockTypeChange:
                {
                    var b = GetOrCreateBlock(op.SectionPageId, op.PageId, op.BlockId);
                    var prev = b.BlockType;
                    if (op.Id >= b.TypeClock && op.BlockType is not null)
                    {
                        b.BlockType = op.BlockType;
                        b.TypeClock = op.Id;
                    }
                    revision = MakeRevision(op, RevisionAction.Updated, prev, b.BlockType);
                    break;
                }
                case CrdtOpKind.TextInsert:
                {
                    var b = GetOrCreateBlock(op.SectionPageId, op.PageId, op.BlockId);
                    var prevText = b.Text.GetText();
                    if (op.TextValue is { Length: > 0 })
                    {
                        var ch = op.Character;
                        if (!b.Text.ApplyInsert(op.Id, op.AnchorOpId, ch, ref localCaretForBlock, op.Style))
                            b.Text.QueuePending(op);
                        else
                            b.Text.DrainPending(op.Id, ref localCaretForBlock);
                    }
                    revision = MakeRevision(op, RevisionAction.Updated, prevText, b.Text.GetText());
                    break;
                }
                case CrdtOpKind.TextDelete:
                {
                    var b = GetOrCreateBlock(op.SectionPageId, op.PageId, op.BlockId);
                    var prevText = b.Text.GetText();
                    if (op.TargetOpId is not null)
                    {
                        if (!b.Text.ApplyDelete(op.TargetOpId.Value, ref localCaretForBlock))
                            b.Text.QueuePending(op);
                        else
                            b.Text.DrainPending(op.Id, ref localCaretForBlock);
                    }
                    revision = MakeRevision(op, RevisionAction.Updated, prevText, b.Text.GetText());
                    break;
                }
                case CrdtOpKind.PageMetaUpdate:
                {
                    if (op.MetaKey is not null)
                    {
                        var key = (op.PageId, op.MetaKey);
                        if (!_pageMeta.TryGetValue(key, out var existing) || op.Id >= existing.Clock)
                        {
                            _pageMeta[key] = (op.MetaValue, op.Id);
                        }
                    }
                    revision = MakeRevision(op, RevisionAction.PropertyChanged, op.MetaKey, op.MetaValue);
                    break;
                }
                case CrdtOpKind.DatabaseViewUpsert:
                {
                    if (op.View is { } view && (!_dbViews.TryGetValue(view.Id, out var previous) || op.Id >= previous.Id))
                        _dbViews[view.Id] = op;
                    break;
                }
                case CrdtOpKind.DatabasePropertyDelete:
                case CrdtOpKind.DatabasePropertyUpsert:
                {
                    if (op.PropertyId is not null)
                    {
                        if (!_dbProperties.TryGetValue(op.PropertyId, out var existing) || op.Id >= existing.Clock)
                        {
                            _dbProperties[op.PropertyId] = new CrdtDbPropertyState(
                                op.PropertyId,
                                op.PageId,
                                op.PropertyName ?? "",
                                op.PropertyType ?? "text",
                                op.PropertyConfigJson ?? "{}",
                                op.Id, op.SortKey, op.Kind == CrdtOpKind.DatabasePropertyDelete);
                        }
                        revision = MakeRevision(op, RevisionAction.PropertyChanged, existing?.Name, op.PropertyName);
                    }
                    break;
                }
                case CrdtOpKind.DatabaseCellSet:
                {
                    if (op.PropertyId is not null)
                    {
                        if (!_dbCells.TryGetValue(op.PageId, out var row)) _dbCells[op.PageId] = row = [];
                        var key = op.PropertyId;
                        if (!row.TryGetValue(key, out var existing) || op.Id >= existing.Clock)
                        {
                            row[key] = new CrdtDbCellState(op.PageId, op.PropertyId, op.CellValueJson ?? "null", op.Id);
                        }
                        revision = MakeRevision(op, RevisionAction.PropertyChanged, existing?.ValueJson, op.CellValueJson);
                    }
                    break;
                }
                case CrdtOpKind.CommentAdd:
                {
                    if (op.CommentId is not null && !_comments.ContainsKey(op.CommentId))
                    {
                        _comments[op.CommentId] = new CrdtCommentState(
                            op.CommentId,
                            op.PageId,
                            op.BlockId == op.PageId ? null : op.BlockId,
                            op.AuthorId,
                            op.AuthorName,
                            op.AuthorDomainAccount,
                            op.CommentBody ?? "",
                            op.TimestampUtcMs);
                        revision = MakeRevision(op, RevisionAction.Commented, null, op.CommentBody);
                    }
                    break;
                }
            }
        }

        if (isRemote && revision is not null)
            RevisionRecorded?.Invoke(revision);

        return true;
    }

    public CrdtBlockState? GetBlock(string blockId)
    {
        lock (_gate) return _blocks.TryGetValue(blockId, out var b) ? b : null;
    }

    public (string? Value, CrdtOpId Clock)? GetPageMeta(string pageId, string metaKey)
    {
        lock (_gate) return _pageMeta.TryGetValue((pageId, metaKey), out var entry) ? entry : null;
    }

    public IReadOnlyList<CrdtBlockState> GetOrderedBlocks(string pageId)
    {
        lock (_gate)
        {
            return _blocks.Values
                .Where(b => b.PageId == pageId && !b.IsDeleted)
                .OrderBy(b => b.SortKey, StringComparer.Ordinal)
                .ThenBy(b => b.BlockId, StringComparer.Ordinal)
                .ToList();
        }
    }

    public DatabaseViewPayload? GetDatabaseView(string id)
    {
        lock (_gate) return _dbViews.GetValueOrDefault(id)?.View;
    }

    public CrdtDbPropertyState? GetDatabaseProperty(string propertyId)
    {
        lock (_gate) return _dbProperties.TryGetValue(propertyId, out var p) ? p : null;
    }

    internal CrdtDbPropertyState[] LiveProperties(string databaseId)
    {
        lock (_gate) return _dbProperties.Values.Where(p => p.DatabaseId == databaseId && !p.IsDeleted).ToArray();
    }

    internal CrdtDbCellState[] LiveCells(string pageId)
    {
        lock (_gate) return _dbCells.GetValueOrDefault(pageId)?.Values.Where(c => c.ValueJson != "null").ToArray() ?? [];
    }

    public CrdtDbCellState? GetDatabaseCell(string pageId, string propertyId)
    {
        lock (_gate) return _dbCells.GetValueOrDefault(pageId)?.GetValueOrDefault(propertyId);
    }

    public IReadOnlyList<CrdtCommentState> GetComments(string pageId)
    {
        lock (_gate)
        {
            return _comments.Values
                .Where(c => c.PageId == pageId)
                .OrderBy(c => c.TimestampUtcMs)
                .ThenBy(c => c.CommentId, StringComparer.Ordinal)
                .ToList();
        }
    }

    /// <summary>
    /// Clears all CRDT operations, deduplication history (<c>_seenOps</c>), and in-memory state
    /// belonging to <paramref name="sectionPageId"/> so a subsequent reconnect and
    /// <c>CrdtSnapshotResponse</c> fully restores all blocks and metadata instead of dropping them as duplicates.
    /// </summary>
    public void ForgetSection(string sectionPageId)
    {
        if (string.IsNullOrEmpty(sectionPageId)) return;
        lock (_gate)
        {
            var pageIds = new HashSet<string>(StringComparer.Ordinal) { sectionPageId };
            var blockIds = new HashSet<string>(StringComparer.Ordinal);
            var propIds = new HashSet<string>(StringComparer.Ordinal);
            var commentIds = new HashSet<string>(StringComparer.Ordinal);

            for (var i = _opLog.Count - 1; i >= 0; i--)
            {
                var op = _opLog[i];
                if (!string.Equals(op.SectionPageId, sectionPageId, StringComparison.Ordinal))
                    continue;

                _seenOps.Remove(op.Id);
                if (!string.IsNullOrEmpty(op.PageId)) pageIds.Add(op.PageId);
                if (!string.IsNullOrEmpty(op.BlockId)) blockIds.Add(op.BlockId);
                if (!string.IsNullOrEmpty(op.PropertyId)) propIds.Add(op.PropertyId);
                if (!string.IsNullOrEmpty(op.CommentId)) commentIds.Add(op.CommentId);
                _opLog.RemoveAt(i);
            }

            foreach (var key in _blocks.Keys.ToList())
            {
                var b = _blocks[key];
                if (string.Equals(b.SectionPageId, sectionPageId, StringComparison.Ordinal) ||
                    blockIds.Contains(key) ||
                    pageIds.Contains(b.PageId))
                {
                    _blocks.Remove(key);
                }
            }

            foreach (var key in _pageMeta.Keys.ToList())
            {
                if (pageIds.Contains(key.PageId))
                    _pageMeta.Remove(key);
            }

            foreach (var key in _dbViews.Where(pair => pageIds.Contains(pair.Value.PageId)).Select(pair => pair.Key).ToList())
                _dbViews.Remove(key);
            foreach (var key in _dbProperties.Keys.ToList())
            {
                var p = _dbProperties[key];
                if (propIds.Contains(key) || pageIds.Contains(p.DatabaseId))
                    _dbProperties.Remove(key);
            }

            foreach (var pageId in pageIds) _dbCells.Remove(pageId);
            foreach (var row in _dbCells.Values)
                foreach (var key in row.Keys.Where(propIds.Contains).ToList()) row.Remove(key);

            foreach (var key in _comments.Keys.ToList())
            {
                var c = _comments[key];
                if (commentIds.Contains(key) || pageIds.Contains(c.PageId))
                    _comments.Remove(key);
            }
        }
    }

    private CrdtBlockState GetOrCreateBlock(string sectionPageId, string pageId, string blockId)
    {
        if (!_blocks.TryGetValue(blockId, out var b))
        {
            b = new CrdtBlockState { BlockId = blockId, SectionPageId = sectionPageId, PageId = pageId };
            _blocks[blockId] = b;
        }
        else if (string.IsNullOrEmpty(b.SectionPageId) && !string.IsNullOrEmpty(sectionPageId))
        {
            b.SectionPageId = sectionPageId;
        }
        return b;
    }

    private static RevisionEntry MakeRevision(CrdtOperation op, RevisionAction action, string? prev, string? next)
    {
        var ts = DateTimeOffset.FromUnixTimeMilliseconds(op.TimestampUtcMs);
        return new RevisionEntry(
            RevisionId: $"{op.Id.Lamport}-{op.Id.PeerId}-{op.Id.Seq}",
            PageId: op.PageId,
            BlockId: op.BlockId,
            ActionType: action,
            AuthorId: op.AuthorId,
            AuthorName: op.AuthorName,
            AuthorDomainAccount: op.AuthorDomainAccount,
            TimestampUtc: ts,
            GroupStartUtc: ts,
            PreviousContentJson: prev,
            NewContentJson: next,
            AuthorPublicKey: op.AuthorPublicKey);
    }
}

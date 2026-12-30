using System.Text.Json.Serialization;

namespace Skalda.Core.P2P.Crdt;

/// <summary>Deterministic total-order operation identifier: (Lamport, PeerId, Seq).</summary>
public readonly record struct CrdtOpId(
    [property: JsonPropertyName("l")] long Lamport,
    [property: JsonPropertyName("p")] string PeerId,
    [property: JsonPropertyName("s")] long Seq) : IComparable<CrdtOpId>
{
    public int CompareTo(CrdtOpId other)
    {
        var cmp = Lamport.CompareTo(other.Lamport);
        if (cmp != 0) return cmp;
        cmp = StringComparer.Ordinal.Compare(PeerId, other.PeerId);
        if (cmp != 0) return cmp;
        return Seq.CompareTo(other.Seq);
    }

    public static bool operator <(CrdtOpId left, CrdtOpId right) => left.CompareTo(right) < 0;
    public static bool operator >(CrdtOpId left, CrdtOpId right) => left.CompareTo(right) > 0;
    public static bool operator <=(CrdtOpId left, CrdtOpId right) => left.CompareTo(right) <= 0;
    public static bool operator >=(CrdtOpId left, CrdtOpId right) => left.CompareTo(right) >= 0;
}

/// <summary>Vector clock tracking causal progress across peers.</summary>
public sealed class VectorClock
{
    private readonly Dictionary<string, long> _clock = new(StringComparer.Ordinal);

    public long Get(string peerId) => _clock.TryGetValue(peerId, out var v) ? v : 0;

    public long Increment(string peerId)
    {
        var next = Get(peerId) + 1;
        _clock[peerId] = next;
        return next;
    }

    public void Merge(IReadOnlyDictionary<string, long>? remote)
    {
        if (remote is null) return;
        foreach (var (peerId, val) in remote)
        {
            if (!_clock.TryGetValue(peerId, out var cur) || val > cur)
                _clock[peerId] = val;
        }
    }

    public Dictionary<string, long> Snapshot() => new(_clock, StringComparer.Ordinal);
}

public enum CrdtOpKind
{
    BlockInsert = 1,
    BlockMove = 2,
    BlockDelete = 3,
    BlockTypeChange = 4,
    TextInsert = 5,
    TextDelete = 6,
    DatabasePropertyUpsert = 7,
    DatabaseCellSet = 8,
    CommentAdd = 9,
    PageMetaUpdate = 10,
    DatabaseViewUpsert = 11,
    DatabasePropertyDelete = 12
}

public sealed record DatabaseViewPayload(string Id, string? OwnerBlock, string Name, string Type, string Config, string SortKey);

public sealed record CrdtOperation(
    CrdtOpId Id,
    CrdtOpKind Kind,
    string SectionPageId,
    string PageId,
    string BlockId,
    string AuthorId,
    string AuthorName,
    string? AuthorDomainAccount,
    string? AuthorPublicKey,
    long TimestampUtcMs)
{
    public string? ParentId { get; init; }
    public string? SortKey { get; init; }
    public string? BlockType { get; init; }
    public string? PropsJson { get; init; }
    public CrdtOpId? AnchorOpId { get; init; }
    public CrdtOpId? TargetOpId { get; init; }
    public Model.TextSpan? Style { get; init; }
    public int? Utf16Unit { get; init; }
    internal char Character => Utf16Unit is >= 0 and <= 65535 ? (char)Utf16Unit.Value : TextValue![0];
    public string? TextValue { get; init; }
    public DatabaseViewPayload? View { get; init; }
    public string? PropertyId { get; init; }
    public string? PropertyName { get; init; }
    public string? PropertyType { get; init; }
    public string? PropertyConfigJson { get; init; }
    public string? CellValueJson { get; init; }
    public string? CommentId { get; init; }
    public string? CommentBody { get; init; }
    public string? MetaKey { get; init; }
    public string? MetaValue { get; init; }
    public Dictionary<string, long>? VectorClock { get; init; }
}

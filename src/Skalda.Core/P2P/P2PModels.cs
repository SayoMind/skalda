using System.Text.Json.Serialization;

namespace Skalda.Core.P2P;

public static class P2PConstants
{
    /// <summary>Special Presence BlockId emitted while a peer is focusing or editing a page's title.</summary>
    public const string TitlePresenceBlockId = "__title__";
}

public enum ShareAccessLevel
{
    ReadOnly = 0,
    Edit = 1
}

public enum ShareAdmissionMode
{
    ManualApproval = 0,
    AdDomainOrGroup = 1
}

public enum RemoteSectionStatus
{
    Online = 0,
    Reconnecting = 1,
    Offline = 2
}

public sealed record RemotePageNode(
    string PageId,
    string? ParentPageId,
    string Title,
    string? Icon,
    string? Cover,
    string SortKey,
    bool IsDatabase);

/// <summary>Cryptographically authenticated identity of a Skalda peer.</summary>
public sealed record PeerIdentity(
    string PeerId,
    string DisplayName,
    string? DomainAccount,
    IReadOnlyList<string> Groups,
    string PublicKeyBase64,
    string KeyFingerprint,
    string Host = "",
    int Port = 0);

/// <summary>Sharing policy for a workspace section (page subtree + embedded databases).</summary>
public sealed class SharePolicy
{
    public string SectionPageId { get; set; } = "";
    public string SectionTitle { get; set; } = "";
    public ShareAdmissionMode AdmissionMode { get; set; } = ShareAdmissionMode.ManualApproval;
    public ShareAccessLevel DefaultAccess { get; set; } = ShareAccessLevel.ReadOnly;
    public string? AllowedDomain { get; set; }
    public string? AllowedGroup { get; set; }
    /// <summary>Explicitly approved peers mapped by KeyFingerprint -> AccessLevel.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, ShareAccessLevel> ApprovedPeers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>When false, only the shared page itself (no child subpages) is exported/replicated.</summary>
    public bool IncludeSubpages { get; set; } = true;
}

public sealed record DiscoveredPeer(
    string PeerId,
    string DisplayName,
    string? DomainAccount,
    string Host,
    int Port,
    string KeyFingerprint,
    IReadOnlyList<string> SharedSectionIds,
    DateTimeOffset LastSeenUtc,
    string DeviceName = "",
    IReadOnlyList<string>? SharedSectionTitles = null,
    IReadOnlyList<string>? CandidateHosts = null);

public sealed record IncomingShareInvite(
    string InviteId,
    PeerIdentity FromPeer,
    string SectionPageId,
    string SectionTitle,
    string HostIp,
    int HostPort,
    string HostDeviceName,
    ShareAccessLevel AccessLevel,
    DateTimeOffset ReceivedAtUtc,
    IReadOnlyList<string>? CandidateHosts = null);

public sealed record ShareInviteDeclinedEvent(
    string InviteId,
    string SectionPageId,
    PeerIdentity Peer);

public sealed record ActivePeerSession(
    string SessionId,
    PeerIdentity Peer,
    string SectionPageId,
    ShareAccessLevel AccessLevel,
    bool IsIncoming,
    DateTimeOffset ConnectedAtUtc);

public sealed record PendingAccessRequest(
    string RequestId,
    PeerIdentity Peer,
    string SectionPageId,
    string SectionTitle,
    DateTimeOffset RequestedAtUtc);

public sealed record PeerPresenceState(
    string PeerId,
    string DisplayName,
    string? DomainAccount,
    string PageId,
    string? BlockId,
    int CaretOffset,
    ShareAccessLevel AccessLevel,
    string BaseColorHex,
    DateTimeOffset UpdatedAtUtc,
    string DeviceName = "");

public sealed record AssetTransferProgress(
    string AssetHash,
    string FileName,
    int CompletedChunks,
    int TotalChunks,
    long TotalBytes,
    bool IsCompleted,
    string? Error = null)
{
    public double Ratio => TotalChunks <= 0 ? (IsCompleted ? 1.0 : 0.0) : Math.Clamp((double)CompletedChunks / TotalChunks, 0.0, 1.0);
}

public sealed record RecentPeerEndpoint(
    [property: JsonPropertyName("host")] string Host,
    [property: JsonPropertyName("port")] int Port,
    [property: JsonPropertyName("label")] string? Label = null,
    [property: JsonPropertyName("lastConnectedUtc")] DateTimeOffset? LastConnectedUtc = null);

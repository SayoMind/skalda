using System.Text.Json;
using System.Text.Json.Serialization;
using Skalda.Core.Assets;
using Skalda.Core.P2P.Crdt;

namespace Skalda.Core.P2P;

public enum P2PMessageType
{
    HandshakeHello = 1,
    HandshakeChallenge = 2,
    HandshakeProof = 3,
    HandshakeComplete = 4,
    AccessRequest = 10,
    AccessDecision = 11,
    CrdtOperations = 20,
    CrdtSnapshotRequest = 21,
    CrdtSnapshotResponse = 22,
    SectionTreeSync = 23,
    SectionForkRequest = 24,
    SectionForkResponse = 25,
    PresenceUpdate = 30,
    ChunkManifestRequest = 40,
    ChunkManifestResponse = 41,
    ChunkDataRequest = 42,
    ChunkDataResponse = 43,
    KickRevoke = 50,
    ShareInvite = 60,
    ShareInviteAck = 61,
    Error = 99
}

public sealed record P2PMessage(
    [property: JsonPropertyName("type")] P2PMessageType Type,
    [property: JsonPropertyName("corr")] string? CorrelationId,
    [property: JsonPropertyName("payload")] string PayloadJson)
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static P2PMessage Create<T>(P2PMessageType type, T payload, string? correlationId = null) =>
        new(type, correlationId, JsonSerializer.Serialize(payload, JsonOptions));

    public T? Deserialize<T>() => JsonSerializer.Deserialize<T>(PayloadJson, JsonOptions);
}

public sealed record HandshakeHelloPayload(
    PeerIdentity Identity,
    string ClientNonceBase64);

public sealed record HandshakeChallengePayload(
    PeerIdentity HostIdentity,
    string ServerNonceBase64,
    string TlsThumbprint,
    string? HostProofSignatureBase64);

public sealed record HandshakeProofPayload(
    string ClientProofSignatureBase64);

public sealed record HandshakeCompletePayload(
    bool Accepted,
    string? Reason);

public sealed record AccessRequestPayload(
    string SectionPageId);

public sealed record AccessDecisionPayload(
    string SectionPageId,
    bool Granted,
    ShareAccessLevel AccessLevel,
    string? Reason);

public sealed record CrdtOperationsPayload(
    string SectionPageId,
    IReadOnlyList<CrdtOperation> Operations);

public sealed record CrdtSnapshotRequestPayload(
    string SectionPageId);

public sealed record CrdtSnapshotResponsePayload(
    string SectionPageId,
    IReadOnlyList<CrdtOperation> Operations,
    IReadOnlyList<string> ReferencedAssetHashes);

public sealed record PresenceUpdatePayload(
    PeerPresenceState State);

public sealed record ChunkManifestRequestPayload(
    string AssetHash);

public sealed record ChunkManifestResponsePayload(
    string AssetHash,
    bool Found,
    AssetChunkManifest? Manifest,
    string? Ext,
    string? Mime,
    string? OriginalName);

public sealed record ChunkDataRequestPayload(
    string AssetHash,
    int ChunkIndex);

public sealed record ChunkDataResponsePayload(
    string AssetHash,
    int ChunkIndex,
    bool Found,
    string? DataBase64,
    string? Sha256);

public sealed record KickRevokePayload(
    string Reason);

public sealed record ShareInvitePayload(
    string InviteId,
    string SectionPageId,
    string SectionTitle,
    string HostIp,
    int HostPort,
    string HostDisplayName,
    string HostDeviceName = "",
    ShareAccessLevel AccessLevel = ShareAccessLevel.Edit,
    IReadOnlyList<string>? CandidateHosts = null);

public sealed record ShareInviteAckPayload(
    string InviteId,
    bool Received = true,
    bool? Accepted = null,
    string? Status = null,
    string? SectionPageId = null);

public sealed record P2PErrorPayload(
    string Code,
    string Message);

public sealed record SectionTreeSyncPayload(
    string SectionPageId,
    string SectionTitle,
    string HostPeerId,
    string HostDisplayName,
    string HostMachineName,
    ShareAccessLevel AccessLevel,
    IReadOnlyList<RemotePageNode> Pages);

public sealed record SectionForkRequestPayload(
    string PageId,
    bool IncludeSubpages);

public sealed record SectionForkPageDto(
    string Id,
    string Title,
    string? Icon,
    string? Cover,
    double CoverOffset,
    string Font,
    bool SmallText,
    bool FullWidth,
    string? Background,
    string HeadingSpacing);

public sealed record SectionForkBlockDto(
    string Id,
    string Type,
    string? ParentId,
    string? PageId,
    string SortKey,
    string ContentJson,
    string PropsJson,
    long CreatedAt,
    long UpdatedAt);

public sealed record SectionForkDbPropDto(
    string Id,
    string DatabaseId,
    string Name,
    string Type,
    string ConfigJson,
    string SortKey);

public sealed record SectionForkDbViewDto(
    string Id,
    string DatabaseId,
    string? OwnerBlock,
    string Name,
    string Type,
    string ConfigJson,
    string SortKey);

public sealed record SectionForkDbValDto(
    string PageId,
    string PropertyId,
    string ValueJson);

public sealed record SectionForkResponsePayload(
    string RootPageId,
    bool Found,
    IReadOnlyList<SectionForkPageDto> Pages,
    IReadOnlyList<SectionForkBlockDto> Blocks,
    IReadOnlyList<SectionForkDbPropDto> DbProperties,
    IReadOnlyList<SectionForkDbViewDto> DbViews,
    IReadOnlyList<SectionForkDbValDto> DbValues,
    IReadOnlyList<string> AssetHashes,
    string? Error = null);

using System.Collections.Concurrent;
using Skalda.Core.Identity;
using Skalda.Core.P2P.Crdt;

namespace Skalda.Core.P2P;

/// <summary>
/// Central P2P session coordinator: enforces non-anonymous authentication, manages LAN discovery,
/// section share policies, AD group / manual admission, protocol-level ReadOnly enforcement,
/// Kick/Revoke, CRDT routing, Presence, and SHA-256 chunk sync.
/// </summary>
public sealed class P2PCoordinator : IAsyncDisposable
{
    private static readonly string[] PresencePalette =
    [
        "#2563EB", "#059669", "#D97706", "#DC2626", "#7C3AED", "#0891B2", "#DB2777", "#4F46E5"
    ];

    private readonly ConcurrentDictionary<string, SharePolicy> _sharedSections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SectionTreeSyncPayload> _remoteSections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ActiveSessionEntry> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _pendingOutgoingSessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingRequestEntry> _pendingRequests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IncomingShareInvite> _incomingInvites = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PeerPresenceState> _presenceByPeer = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _cts = new();

    private volatile string? _lastSharedSectionId;
    private P2PTransportHost? _host;
    private MdnsPeerDiscovery? _discovery;
    private AuthorInfo _author = AuthorInfo.Anonymous;
    private IReadOnlyList<string> _authorGroups = [];
    public string DeviceName { get; set; } = Environment.MachineName;

    private sealed class ActiveSessionEntry
    {
        public required ActivePeerSession Info { get; init; }
        public required P2PConnection Connection { get; init; }
        public ShareAccessLevel AccessLevel { get; set; }
        public string SectionPageId { get; set; } = "";
    }

    private sealed class PendingRequestEntry
    {
        public required PendingAccessRequest Request { get; init; }
        public required P2PConnection Connection { get; init; }
        public required string CorrelationId { get; init; }
    }

    public CrdtDocumentEngine Crdt { get; }
    public P2PChunkSyncService? ChunkSync { get; set; }
    public Func<string, IReadOnlyList<RemotePageNode>>? LocalSectionTreeProvider { get; set; }
    public Func<string, bool, SectionForkResponsePayload>? LocalSectionForkProvider { get; set; }

    public bool IsRunning => _host is not null;
    public int BoundPort => _host?.BoundPort ?? 0;
    public bool IsAuthenticatedProfile => !IsAnonymousAuthor(_author);

    public event Action? StateChanged;
    public event Action? NetworkChanged;
    public event Action<PendingAccessRequest>? AccessRequested;
    public event Action<IncomingShareInvite>? ShareInviteReceived;
    public event Action<IReadOnlyList<DiscoveredPeer>>? DiscoveredPeersChanged;
    public event Action<IReadOnlyList<PeerPresenceState>>? PresenceChanged;
    public event Action<CrdtOperation>? RemoteOperationApplied;
    public event Action<IReadOnlyList<CrdtOperation>>? RemoteOperationsBatchApplied;
    public event Action<SectionTreeSyncPayload>? SectionTreeReceived;
    public event Action<string>? SectionDisconnected;
    public event Action<string, string>? KickedFromHost;

    public P2PCoordinator(string localPeerId)
    {
        Crdt = new CrdtDocumentEngine(localPeerId);
        Crdt.LocalOperationsGenerated += OnLocalCrdtGenerated;
    }

    public static bool IsAnonymousAuthor(AuthorInfo? author) =>
        author is null ||
        string.Equals(author.Id, AuthorInfo.Anonymous.Id, StringComparison.Ordinal) ||
        string.IsNullOrWhiteSpace(author.PublicKey) ||
        author.Sign is null;

    public void SetAuthor(AuthorInfo author, IReadOnlyList<string>? groups = null)
    {
        _author = author;
        _authorGroups = groups ?? [];
        if (IsAnonymousAuthor(_author) && _host is not null)
        {
            _ = StopHostAsync();
        }
        StateChanged?.Invoke();
    }

    public PeerIdentity? GetLocalIdentity()
    {
        if (IsAnonymousAuthor(_author)) return null;
        var pubBytes = Convert.FromBase64String(_author.PublicKey!);
        var fp = P2PTransportHost.ComputeKeyFingerprint(pubBytes);
        return new PeerIdentity(
            _author.Id,
            _author.Name,
            _author.DomainAccount,
            _authorGroups,
            _author.PublicKey!,
            fp,
            "",
            BoundPort);
    }

    public void StartHost(int port, bool enableDiscovery = true)
    {
        if (IsAnonymousAuthor(_author))
            throw new InvalidOperationException("Anonymous P2P is prohibited. Sign in with a local or domain profile.");

        if (_host is not null) return;

        _host = new P2PTransportHost(() => GetLocalIdentity()!, _author.Sign!);
        _host.ClientConnected += OnIncomingClientConnected;
        _host.Start(port);

        if (enableDiscovery)
        {
            _discovery = new MdnsPeerDiscovery();
            _discovery.PeersChanged += peers => DiscoveredPeersChanged?.Invoke(peers);
            _discovery.NetworkChanged += () => NetworkChanged?.Invoke();
            _discovery.Start(
                GetLocalIdentity,
                () => BoundPort,
                () => _sharedSections.Keys.ToList(),
                () => _sharedSections.Values.Select(p => p.SectionTitle).ToList(),
                () => DeviceName);
        }

        StateChanged?.Invoke();
    }

    public async Task StopHostAsync()
    {
        if (_discovery is not null)
        {
            await _discovery.DisposeAsync().ConfigureAwait(false);
            _discovery = null;
        }
        if (_host is not null)
        {
            await _host.DisposeAsync().ConfigureAwait(false);
            _host = null;
        }
        foreach (var (_, entry) in _sessions)
            await entry.Connection.DisposeAsync().ConfigureAwait(false);
        _sessions.Clear();
        _pendingRequests.Clear();
        _incomingInvites.Clear();
        _presenceByPeer.Clear();
        PresenceChanged?.Invoke([]);
        StateChanged?.Invoke();
    }

    public void ShareSection(SharePolicy policy)
    {
        if (IsAnonymousAuthor(_author))
            throw new InvalidOperationException("Anonymous P2P is prohibited.");
        _sharedSections[policy.SectionPageId] = policy;
        _lastSharedSectionId = policy.SectionPageId;
        if (_discovery is not null) _ = _discovery.AnnounceOnceAsync(_cts.Token);
        StateChanged?.Invoke();
    }

    public async Task UnshareSectionAsync(string sectionPageId)
    {
        _sharedSections.TryRemove(sectionPageId, out _);
        if (_lastSharedSectionId == sectionPageId)
            _lastSharedSectionId = _sharedSections.Keys.FirstOrDefault();
        foreach (var (sid, entry) in _sessions)
        {
            if (entry.Info.IsIncoming && entry.SectionPageId == sectionPageId)
                await KickPeerAsync(sid, "Section unshared").ConfigureAwait(false);
        }
        if (_discovery is not null) _ = _discovery.AnnounceOnceAsync(_cts.Token);
        StateChanged?.Invoke();
    }

    public IReadOnlyList<SharePolicy> GetSharedSections() => _sharedSections.Values.ToList();
    public bool IsSectionShared(string sectionPageId) => !string.IsNullOrEmpty(sectionPageId) && _sharedSections.ContainsKey(sectionPageId);
    public IReadOnlyList<ActivePeerSession> GetActiveSessions() => _sessions.Values.Select(s => s.Info with { AccessLevel = s.AccessLevel }).ToList();
    public IReadOnlyList<PendingAccessRequest> GetPendingRequests() => _pendingRequests.Values.Select(p => p.Request).ToList();
    public IReadOnlyList<IncomingShareInvite> GetIncomingInvites() => _incomingInvites.Values.OrderByDescending(i => i.ReceivedAtUtc).ToList();
    public IReadOnlyList<DiscoveredPeer> GetDiscoveredPeers() => _discovery?.Peers ?? [];
    public Task RefreshDiscoveryAsync(CancellationToken ct = default) => _discovery?.SendQueryAsync(ct) ?? Task.CompletedTask;
    public IReadOnlyList<PeerPresenceState> GetPresenceForPage(string pageId) =>
        _presenceByPeer.Values.Where(p => p.PageId == pageId).OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();

    public async Task<ActivePeerSession> ConnectToPeerAsync(
        string host,
        int port,
        string sectionPageId,
        CancellationToken ct = default)
    {
        var localId = GetLocalIdentity()
            ?? throw new InvalidOperationException("Anonymous P2P is prohibited. Sign in first.");

        var conn = await P2PPeerClient.ConnectAsync(host, port, localId, _author.Sign!, ct).ConfigureAwait(false);
        var sessionReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingOutgoingSessions[conn.ConnectionId] = sessionReady;
        conn.MessageReceived += OnMessageReceived;
        conn.Disconnected += OnConnectionDisconnected;

        try
        {
            var respMsg = await conn.RequestAsync(
                P2PMessage.Create(P2PMessageType.AccessRequest, new AccessRequestPayload(sectionPageId)),
                TimeSpan.FromSeconds(30),
                ct).ConfigureAwait(false);

            var decision = respMsg.Deserialize<AccessDecisionPayload>();
            if (decision is null || !decision.Granted)
            {
                await conn.DisposeAsync().ConfigureAwait(false);
                throw new UnauthorizedAccessException(decision?.Reason ?? "Access denied by host.");
            }

            var resolvedSectionId = !string.IsNullOrWhiteSpace(decision.SectionPageId) ? decision.SectionPageId : sectionPageId;
            var session = new ActivePeerSession(
                conn.ConnectionId,
                conn.RemotePeer,
                resolvedSectionId,
                decision.AccessLevel,
                IsIncoming: false,
                DateTimeOffset.UtcNow);

            _sessions[conn.ConnectionId] = new ActiveSessionEntry
            {
                Info = session,
                Connection = conn,
                AccessLevel = decision.AccessLevel,
                SectionPageId = resolvedSectionId
            };

            sessionReady.TrySetResult();
            _pendingOutgoingSessions.TryRemove(conn.ConnectionId, out _);

            StateChanged?.Invoke();
            return session;
        }
        finally
        {
            sessionReady.TrySetResult();
            _pendingOutgoingSessions.TryRemove(conn.ConnectionId, out _);
        }
    }

    /// <summary>
    /// 1-click human P2P share: ensures local host is running, shares <paramref name="sectionPageId"/>,
    /// verifies the target peer over TLS+Ed25519, pre-approves its fingerprint, and pushes a <c>ShareInvite</c>.
    /// </summary>
    public async Task<PeerIdentity> SendShareInviteToPeerAsync(
        string targetHost,
        int targetPort,
        string sectionPageId,
        string sectionTitle,
        ShareAccessLevel accessLevel,
        string? localHostIpOverride = null,
        CancellationToken ct = default)
    {
        var localId = GetLocalIdentity()
            ?? throw new InvalidOperationException("Anonymous P2P is prohibited. Sign in first.");

        if (_host is null)
        {
            try { StartHost(47820, enableDiscovery: true); }
            catch { StartHost(0, enableDiscovery: true); }
        }

        if (!_sharedSections.TryGetValue(sectionPageId, out var policy))
        {
            policy = new SharePolicy
            {
                SectionPageId = sectionPageId,
                SectionTitle = sectionTitle,
                DefaultAccess = accessLevel,
                AdmissionMode = ShareAdmissionMode.ManualApproval
            };
        }
        else
        {
            policy.SectionTitle = sectionTitle;
            policy.DefaultAccess = accessLevel;
        }
        ShareSection(policy);

        await using var conn = await P2PPeerClient.ConnectAsync(targetHost, targetPort, localId, _author.Sign!, ct).ConfigureAwait(false);
        policy.ApprovedPeers[conn.RemotePeer.KeyFingerprint] = accessLevel;

        var advertiseIp = !string.IsNullOrWhiteSpace(localHostIpOverride) && localHostIpOverride != "127.0.0.1"
            ? localHostIpOverride
            : P2PNetworkInterfaceHelper.GetPrimaryLanIp();

        var payload = new ShareInvitePayload(
            Guid.NewGuid().ToString("N"),
            sectionPageId,
            sectionTitle,
            advertiseIp,
            BoundPort,
            localId.DisplayName,
            DeviceName,
            accessLevel);

        try
        {
            await conn.RequestAsync(P2PMessage.Create(P2PMessageType.ShareInvite, payload), TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        }
        catch
        {
            // Target peer might be an older build without ShareInviteAck; pre-approval still stands
        }

        return conn.RemotePeer;
    }

    public async Task<ActivePeerSession> AcceptShareInviteAsync(string inviteId, CancellationToken ct = default)
    {
        if (!_incomingInvites.TryRemove(inviteId, out var invite))
            throw new InvalidOperationException("Invitation expired or not found.");
        StateChanged?.Invoke();
        var hostIp = !string.IsNullOrWhiteSpace(invite.HostIp) && invite.HostIp != "0.0.0.0"
            ? invite.HostIp
            : invite.FromPeer.Host;
        return await ConnectToPeerAsync(hostIp, invite.HostPort, invite.SectionPageId, ct).ConfigureAwait(false);
    }

    public void DeclineShareInvite(string inviteId)
    {
        if (_incomingInvites.TryRemove(inviteId, out _))
            StateChanged?.Invoke();
    }

    public async Task ResolvePendingRequestAsync(string requestId, bool grant, ShareAccessLevel accessLevel = ShareAccessLevel.ReadOnly)
    {
        if (!_pendingRequests.TryRemove(requestId, out var pending)) return;

        if (!grant)
        {
            await pending.Connection.SendAsync(P2PMessage.Create(
                P2PMessageType.AccessDecision,
                new AccessDecisionPayload(pending.Request.SectionPageId, false, ShareAccessLevel.ReadOnly, "Declined by owner"),
                pending.CorrelationId)).ConfigureAwait(false);
            await pending.Connection.DisposeAsync().ConfigureAwait(false);
            StateChanged?.Invoke();
            return;
        }

        if (_sharedSections.TryGetValue(pending.Request.SectionPageId, out var policy))
            policy.ApprovedPeers[pending.Request.Peer.KeyFingerprint] = accessLevel;

        await AdmitIncomingPeerAsync(pending.Connection, pending.Request.SectionPageId, accessLevel, pending.CorrelationId).ConfigureAwait(false);
    }

    public async Task UpdatePeerAccessAsync(string sessionId, ShareAccessLevel newAccess)
    {
        if (_sessions.TryGetValue(sessionId, out var entry))
        {
            entry.AccessLevel = newAccess;
            if (_sharedSections.TryGetValue(entry.SectionPageId, out var policy))
                policy.ApprovedPeers[entry.Info.Peer.KeyFingerprint] = newAccess;
            await entry.Connection.SendAsync(P2PMessage.Create(
                P2PMessageType.AccessDecision,
                new AccessDecisionPayload(entry.SectionPageId, true, newAccess, null))).ConfigureAwait(false);
            StateChanged?.Invoke();
        }
    }

    public async Task KickPeerAsync(string sessionId, string reason = "Access revoked by owner")
    {
        if (!_sessions.TryRemove(sessionId, out var entry)) return;

        if (_sharedSections.TryGetValue(entry.SectionPageId, out var policy))
            policy.ApprovedPeers.Remove(entry.Info.Peer.KeyFingerprint);

        _presenceByPeer.TryRemove(entry.Info.Peer.PeerId, out _);
        PresenceChanged?.Invoke(_presenceByPeer.Values.ToList());

        try
        {
            await entry.Connection.SendAsync(P2PMessage.Create(P2PMessageType.KickRevoke, new KickRevokePayload(reason))).ConfigureAwait(false);
        }
        catch { /* ignore */ }

        await entry.Connection.DisposeAsync().ConfigureAwait(false);
        StateChanged?.Invoke();
    }

    public async Task BroadcastPresenceAsync(string pageId, string? blockId, int caretOffset)
    {
        var localId = GetLocalIdentity();
        if (localId is null) return;

        var color = PresencePalette[Math.Abs(localId.PeerId.GetHashCode(StringComparison.Ordinal)) % PresencePalette.Length];
        var state = new PeerPresenceState(
            localId.PeerId,
            localId.DisplayName,
            localId.DomainAccount,
            pageId,
            blockId,
            caretOffset,
            ShareAccessLevel.Edit,
            color,
            DateTimeOffset.UtcNow);

        var msg = P2PMessage.Create(P2PMessageType.PresenceUpdate, new PresenceUpdatePayload(state));
        foreach (var (_, entry) in _sessions)
        {
            if (entry.Connection.IsOpen)
                await entry.Connection.SendAsync(msg).ConfigureAwait(false);
        }
    }

    private void OnIncomingClientConnected(P2PConnection conn)
    {
        conn.MessageReceived += OnMessageReceived;
        conn.Disconnected += OnConnectionDisconnected;
    }

    private async void OnMessageReceived(P2PConnection conn, P2PMessage msg)
    {
        try
        {
            switch (msg.Type)
            {
                case P2PMessageType.AccessRequest:
                {
                    var req = msg.Deserialize<AccessRequestPayload>();
                    if (req is null) return;
                    await HandleAccessRequestAsync(conn, req, msg.CorrelationId).ConfigureAwait(false);
                    break;
                }
                case P2PMessageType.AccessDecision:
                {
                    var dec = msg.Deserialize<AccessDecisionPayload>();
                    if (dec is null) return;
                    if (_sessions.TryGetValue(conn.ConnectionId, out var sess))
                    {
                        sess.AccessLevel = dec.AccessLevel;
                        if (_remoteSections.TryGetValue(dec.SectionPageId, out var curTree))
                            _remoteSections[dec.SectionPageId] = curTree with { AccessLevel = dec.AccessLevel };
                        StateChanged?.Invoke();
                    }
                    break;
                }
                case P2PMessageType.ShareInvite:
                {
                    var inv = msg.Deserialize<ShareInvitePayload>();
                    if (inv is null) return;
                    var resolvedIp = !string.IsNullOrWhiteSpace(inv.HostIp) && inv.HostIp != "0.0.0.0"
                        ? inv.HostIp
                        : conn.RemotePeer.Host;
                    var incoming = new IncomingShareInvite(
                        inv.InviteId,
                        conn.RemotePeer,
                        inv.SectionPageId,
                        inv.SectionTitle,
                        resolvedIp,
                        inv.HostPort,
                        inv.HostDeviceName,
                        inv.AccessLevel,
                        DateTimeOffset.UtcNow);
                    _incomingInvites[inv.InviteId] = incoming;
                    await conn.SendAsync(P2PMessage.Create(
                        P2PMessageType.ShareInviteAck,
                        new ShareInviteAckPayload(inv.InviteId, true),
                        msg.CorrelationId)).ConfigureAwait(false);
                    ShareInviteReceived?.Invoke(incoming);
                    StateChanged?.Invoke();
                    break;
                }
                case P2PMessageType.CrdtOperations:
                {
                    if (_pendingOutgoingSessions.TryGetValue(conn.ConnectionId, out var pendingReady))
                        await pendingReady.Task.ConfigureAwait(false);
                    if (!_sessions.TryGetValue(conn.ConnectionId, out var session)) return;
                    // Protocol-level ReadOnly enforcement on host!
                    if (session.Info.IsIncoming && session.AccessLevel == ShareAccessLevel.ReadOnly)
                    {
                        await conn.SendAsync(P2PMessage.Create(
                            P2PMessageType.Error,
                            new P2PErrorPayload("READ_ONLY", "Read-only peers cannot mutate shared sections."))).ConfigureAwait(false);
                        return;
                    }
                    var payload = msg.Deserialize<CrdtOperationsPayload>();
                    if (payload is null) return;
                    var appliedBatch = new List<CrdtOperation>(payload.Operations.Count);
                    foreach (var op in payload.Operations)
                    {
                        var dummyCaret = 0;
                        if (Crdt.ApplyOperation(op, isRemote: true, ref dummyCaret))
                        {
                            appliedBatch.Add(op);
                            RemoteOperationApplied?.Invoke(op);
                        }
                    }
                    if (appliedBatch.Count > 0)
                        RemoteOperationsBatchApplied?.Invoke(appliedBatch);
                    // Relay to other connected peers (excluding sender)
                    if (session.Info.IsIncoming)
                    {
                        foreach (var (otherId, other) in _sessions)
                        {
                            if (otherId != conn.ConnectionId && other.SectionPageId == payload.SectionPageId && other.Connection.IsOpen)
                                await other.Connection.SendAsync(msg).ConfigureAwait(false);
                        }
                    }
                    break;
                }
                case P2PMessageType.PresenceUpdate:
                {
                    if (_pendingOutgoingSessions.TryGetValue(conn.ConnectionId, out var pendingReady))
                        await pendingReady.Task.ConfigureAwait(false);
                    if (!_sessions.TryGetValue(conn.ConnectionId, out var session)) return;
                    var p = msg.Deserialize<PresenceUpdatePayload>();
                    if (p is null) return;
                    var color = PresencePalette[Math.Abs(conn.RemotePeer.PeerId.GetHashCode(StringComparison.Ordinal)) % PresencePalette.Length];
                    var verifiedState = p.State with
                    {
                        PeerId = conn.RemotePeer.PeerId,
                        DisplayName = conn.RemotePeer.DisplayName,
                        DomainAccount = conn.RemotePeer.DomainAccount,
                        AccessLevel = session.AccessLevel,
                        BaseColorHex = color
                    };
                    _presenceByPeer[conn.RemotePeer.PeerId] = verifiedState;
                    PresenceChanged?.Invoke(_presenceByPeer.Values.ToList());
                    break;
                }
                case P2PMessageType.SectionTreeSync:
                {
                    if (_pendingOutgoingSessions.TryGetValue(conn.ConnectionId, out var pendingReady))
                        await pendingReady.Task.ConfigureAwait(false);
                    var tree = msg.Deserialize<SectionTreeSyncPayload>();
                    if (tree is null) return;
                    _remoteSections[tree.SectionPageId] = tree;
                    SectionTreeReceived?.Invoke(tree);
                    StateChanged?.Invoke();
                    break;
                }
                case P2PMessageType.SectionForkRequest when LocalSectionForkProvider is not null:
                {
                    if (!_sessions.TryGetValue(conn.ConnectionId, out var session)) return;
                    var req = msg.Deserialize<SectionForkRequestPayload>();
                    if (req is null) return;
                    var resp = LocalSectionForkProvider(req.PageId, req.IncludeSubpages);
                    await conn.SendAsync(P2PMessage.Create(P2PMessageType.SectionForkResponse, resp, msg.CorrelationId)).ConfigureAwait(false);
                    break;
                }
                case P2PMessageType.ChunkManifestRequest when ChunkSync is not null:
                {
                    var req = msg.Deserialize<ChunkManifestRequestPayload>();
                    if (req is null) return;
                    var resp = ChunkSync.HandleManifestRequest(req);
                    await conn.SendAsync(P2PMessage.Create(P2PMessageType.ChunkManifestResponse, resp, msg.CorrelationId)).ConfigureAwait(false);
                    break;
                }
                case P2PMessageType.ChunkDataRequest when ChunkSync is not null:
                {
                    var req = msg.Deserialize<ChunkDataRequestPayload>();
                    if (req is null) return;
                    var resp = ChunkSync.HandleChunkDataRequest(req);
                    await conn.SendAsync(P2PMessage.Create(P2PMessageType.ChunkDataResponse, resp, msg.CorrelationId)).ConfigureAwait(false);
                    break;
                }
                case P2PMessageType.KickRevoke:
                {
                    var kick = msg.Deserialize<KickRevokePayload>();
                    string? kickedSection = null;
                    if (_sessions.TryRemove(conn.ConnectionId, out var kickedEntry) && !kickedEntry.Info.IsIncoming)
                    {
                        kickedSection = kickedEntry.SectionPageId;
                        _remoteSections.TryRemove(kickedSection, out _);
                    }
                    if (!string.IsNullOrEmpty(kickedSection))
                        SectionDisconnected?.Invoke(kickedSection);
                    KickedFromHost?.Invoke(conn.ConnectionId, kick?.Reason ?? "Revoked");
                    StateChanged?.Invoke();
                    break;
                }
            }
        }
        catch
        {
            // Keep receive loop resilient
        }
    }

    private async Task HandleAccessRequestAsync(P2PConnection conn, AccessRequestPayload req, string? correlationId)
    {
        var targetSectionId = req.SectionPageId;
        if (string.IsNullOrWhiteSpace(targetSectionId))
            targetSectionId = _lastSharedSectionId ?? _sharedSections.Keys.FirstOrDefault() ?? "";

        if (string.IsNullOrWhiteSpace(targetSectionId) || !_sharedSections.TryGetValue(targetSectionId, out var policy))
        {
            await conn.SendAsync(P2PMessage.Create(
                P2PMessageType.AccessDecision,
                new AccessDecisionPayload(targetSectionId, false, ShareAccessLevel.ReadOnly, "Section is not shared"),
                correlationId)).ConfigureAwait(false);
            return;
        }

        // 1. Check explicitly approved list
        if (policy.ApprovedPeers.TryGetValue(conn.RemotePeer.KeyFingerprint, out var explicitAccess))
        {
            await AdmitIncomingPeerAsync(conn, targetSectionId, explicitAccess, correlationId).ConfigureAwait(false);
            return;
        }

        // 2. Check AD Domain / Security Group auto-admission
        if (policy.AdmissionMode == ShareAdmissionMode.AdDomainOrGroup && MatchesAdPolicy(conn.RemotePeer, policy))
        {
            await AdmitIncomingPeerAsync(conn, targetSectionId, policy.DefaultAccess, correlationId).ConfigureAwait(false);
            return;
        }

        // 3. Queue manual approval request
        var pending = new PendingAccessRequest(
            Guid.NewGuid().ToString("N"),
            conn.RemotePeer,
            targetSectionId,
            policy.SectionTitle,
            DateTimeOffset.UtcNow);

        _pendingRequests[pending.RequestId] = new PendingRequestEntry
        {
            Request = pending,
            Connection = conn,
            CorrelationId = correlationId ?? ""
        };
        AccessRequested?.Invoke(pending);
        StateChanged?.Invoke();
    }

    public static bool MatchesAdPolicy(PeerIdentity peer, SharePolicy policy)
    {
        if (string.IsNullOrWhiteSpace(peer.DomainAccount)) return false;

        if (!string.IsNullOrWhiteSpace(policy.AllowedDomain))
        {
            var slash = peer.DomainAccount.IndexOf('\\');
            var peerDomain = slash > 0 ? peer.DomainAccount[..slash] : "";
            if (!string.Equals(peerDomain, policy.AllowedDomain.Trim(), StringComparison.OrdinalIgnoreCase))
                return false;
        }

        if (!string.IsNullOrWhiteSpace(policy.AllowedGroup))
        {
            var target = policy.AllowedGroup.Trim();
            if (!peer.Groups.Any(g => string.Equals(g, target, StringComparison.OrdinalIgnoreCase)))
                return false;
        }

        return !string.IsNullOrWhiteSpace(policy.AllowedDomain) || !string.IsNullOrWhiteSpace(policy.AllowedGroup);
    }

    private async Task AdmitIncomingPeerAsync(P2PConnection conn, string sectionPageId, ShareAccessLevel access, string? correlationId)
    {
        var session = new ActivePeerSession(
            conn.ConnectionId,
            conn.RemotePeer,
            sectionPageId,
            access,
            IsIncoming: true,
            DateTimeOffset.UtcNow);

        _sessions[conn.ConnectionId] = new ActiveSessionEntry
        {
            Info = session,
            Connection = conn,
            AccessLevel = access,
            SectionPageId = sectionPageId
        };

        await conn.SendAsync(P2PMessage.Create(
            P2PMessageType.AccessDecision,
            new AccessDecisionPayload(sectionPageId, true, access, null),
            correlationId)).ConfigureAwait(false);

        // Send section tree metadata for guest sidebar ("Shared over network")
        if (LocalSectionTreeProvider is not null && _sharedSections.TryGetValue(sectionPageId, out var policy))
        {
            var nodes = LocalSectionTreeProvider(sectionPageId);
            await conn.SendAsync(P2PMessage.Create(
                P2PMessageType.SectionTreeSync,
                new SectionTreeSyncPayload(
                    sectionPageId,
                    policy.SectionTitle,
                    _author.Id,
                    _author.Name,
                    Environment.MachineName,
                    access,
                    nodes))).ConfigureAwait(false);
        }

        // Send initial CRDT log snapshot for this section
        var ops = Crdt.OperationLog.Where(o => o.SectionPageId == sectionPageId).ToList();
        if (ops.Count > 0)
        {
            await conn.SendAsync(P2PMessage.Create(
                P2PMessageType.CrdtOperations,
                new CrdtOperationsPayload(sectionPageId, ops))).ConfigureAwait(false);
        }

        StateChanged?.Invoke();
    }

    public bool IsSectionSharedOrRemote(string pageId, out string sectionPageId)
    {
        if (_sharedSections.ContainsKey(pageId))
        {
            sectionPageId = pageId;
            return true;
        }
        foreach (var (secId, tree) in _remoteSections)
        {
            if (secId == pageId || tree.Pages.Any(p => p.PageId == pageId))
            {
                sectionPageId = secId;
                return true;
            }
        }
        foreach (var (secId, _) in _sharedSections)
        {
            if (LocalSectionTreeProvider?.Invoke(secId).Any(p => p.PageId == pageId) == true)
            {
                sectionPageId = secId;
                return true;
            }
        }
        sectionPageId = "";
        return false;
    }

    public IReadOnlyList<SectionTreeSyncPayload> GetRemoteSections() => _remoteSections.Values.ToList();

    public void SyncTextDelta(string sectionPageId, string pageId, string blockId, string oldText, string newText)
    {
        if (IsAnonymousAuthor(_author) || string.Equals(oldText, newText, StringComparison.Ordinal)) return;

        var prefix = 0;
        var minLen = Math.Min(oldText.Length, newText.Length);
        while (prefix < minLen && oldText[prefix] == newText[prefix]) prefix++;

        var oldEnd = oldText.Length;
        var newEnd = newText.Length;
        while (oldEnd > prefix && newEnd > prefix && oldText[oldEnd - 1] == newText[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }

        var delCount = oldEnd - prefix;
        if (delCount > 0)
            Crdt.CreateTextDelete(sectionPageId, pageId, blockId, prefix, delCount, _author.Id, _author.Name, _author.DomainAccount, _author.PublicKey);

        var insText = newText[prefix..newEnd];
        if (!string.IsNullOrEmpty(insText))
            Crdt.CreateTextInsert(sectionPageId, pageId, blockId, prefix, insText, _author.Id, _author.Name, _author.DomainAccount, _author.PublicKey);
    }

    public async Task<SectionForkResponsePayload?> RequestSectionForkAsync(string sectionPageId, string pageId, bool includeSubpages, CancellationToken ct = default)
    {
        var entry = _sessions.Values.FirstOrDefault(s => !s.Info.IsIncoming && s.SectionPageId == sectionPageId && s.Connection.IsOpen);
        if (entry is null) return null;
        var resp = await entry.Connection.RequestAsync(
            P2PMessage.Create(P2PMessageType.SectionForkRequest, new SectionForkRequestPayload(pageId, includeSubpages)),
            TimeSpan.FromSeconds(30),
            ct).ConfigureAwait(false);
        return resp.Deserialize<SectionForkResponsePayload>();
    }

    public async Task<bool> DownloadAssetFromSectionAsync(string sectionPageId, string assetHash, CancellationToken ct = default)
    {
        if (ChunkSync is null) return false;
        var entry = _sessions.Values.FirstOrDefault(s => !s.Info.IsIncoming && s.SectionPageId == sectionPageId && s.Connection.IsOpen);
        if (entry is null) return false;
        var asset = await ChunkSync.SyncAssetAsync(
            assetHash,
            async (req, token) =>
            {
                var resp = await entry.Connection.RequestAsync(P2PMessage.Create(P2PMessageType.ChunkManifestRequest, req), TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
                return resp.Deserialize<ChunkManifestResponsePayload>() ?? new ChunkManifestResponsePayload(req.AssetHash, false, null, null, null, null);
            },
            async (req, token) =>
            {
                var resp = await entry.Connection.RequestAsync(P2PMessage.Create(P2PMessageType.ChunkDataRequest, req), TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
                return resp.Deserialize<ChunkDataResponsePayload>() ?? new ChunkDataResponsePayload(req.AssetHash, req.ChunkIndex, false, null, null);
            },
            ct).ConfigureAwait(false);
        return asset is not null;
    }

    public async Task DisconnectFromSectionAsync(string sectionPageId)
    {
        _remoteSections.TryRemove(sectionPageId, out _);
        foreach (var (sid, entry) in _sessions.ToList())
        {
            if (!entry.Info.IsIncoming && entry.SectionPageId == sectionPageId)
            {
                _sessions.TryRemove(sid, out _);
                await entry.Connection.DisposeAsync().ConfigureAwait(false);
            }
        }
        SectionDisconnected?.Invoke(sectionPageId);
        StateChanged?.Invoke();
    }

    private async void OnLocalCrdtGenerated(IReadOnlyList<CrdtOperation> ops)
    {
        if (ops.Count == 0 || _sessions.IsEmpty) return;
        var sectionId = ops[0].SectionPageId;
        var msg = P2PMessage.Create(P2PMessageType.CrdtOperations, new CrdtOperationsPayload(sectionId, ops));
        foreach (var (_, entry) in _sessions)
        {
            if (entry.SectionPageId == sectionId && entry.Connection.IsOpen)
            {
                try { await entry.Connection.SendAsync(msg).ConfigureAwait(false); } catch { /* ignore */ }
            }
        }
    }

    private void OnConnectionDisconnected(P2PConnection conn, string? reason)
    {
        _sessions.TryRemove(conn.ConnectionId, out _);
        _presenceByPeer.TryRemove(conn.RemotePeer.PeerId, out _);
        PresenceChanged?.Invoke(_presenceByPeer.Values.ToList());
        StateChanged?.Invoke();
    }

    private int _disposed;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _cts.Cancel();
        Crdt.LocalOperationsGenerated -= OnLocalCrdtGenerated;
        await StopHostAsync().ConfigureAwait(false);
        _cts.Dispose();
    }
}

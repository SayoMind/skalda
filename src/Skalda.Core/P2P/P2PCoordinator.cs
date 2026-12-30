using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Skalda.Core.Diagnostics;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.P2P.Crdt;

namespace Skalda.Core.P2P;

/// <summary>
/// Central P2P session coordinator: enforces non-anonymous authentication, manages LAN discovery,
/// bilateral Windows ↔ Android ShareInvite/ShareInviteAck, section share policies, AD group / manual admission,
/// protocol-level ReadOnly enforcement, Kick/Revoke, WebSocket Ping/Pong heartbeat with exponential auto-reconnect
/// and mDNS fingerprint wakeup, CRDT delta/snapshot resync, live Presence with 15s inactivity cleanup, and SHA-256 chunk sync.
/// </summary>
public sealed partial class P2PCoordinator : IAsyncDisposable
{
    private static readonly string[] PresencePalette = [.. Theming.ConceptATokens.PresencePaletteHex];

    [GeneratedRegex(@"asset:([0-9a-fA-F]{64})")]
    private static partial Regex AssetPrefixRegex();

    [GeneratedRegex(@"""hash""\s*:\s*""([0-9a-fA-F]{64})""")]
    private static partial Regex AssetHashPropRegex();

    private readonly ConcurrentDictionary<string, SharePolicy> _sharedSections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SectionTreeSyncPayload> _remoteSections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RemoteSectionStatus> _remoteSectionStatuses = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ReconnectTarget> _reconnectTargets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ActiveSessionEntry> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Channel<P2PMessage>> _inboundQueues = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Channel<P2PMessage>> _outboundQueues = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _pendingOutgoingSessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingRequestEntry> _pendingRequests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IncomingShareInvite> _incomingInvites = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string SectionPageId, string TargetFingerprint)> _sentInvites = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string PeerId, string SectionPageId), PeerPresenceState> _presenceByPeer = new();
    private readonly ConcurrentDictionary<string, string> _knownDeviceNamesByFingerprint = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task<bool>> _inFlightAssetDownloads = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _intentionalDisconnectConnectionIds = new(StringComparer.Ordinal);
    private readonly object _intentionalGate = new();
    private readonly object _hostLock = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _presenceSweepTask;

    private volatile string? _lastSharedSectionId;
    private P2PTransportHost? _host;
    private MdnsPeerDiscovery? _discovery;
    private AuthorInfo _author = AuthorInfo.Anonymous;
    private IReadOnlyList<string> _authorGroups = [];

    public string DeviceName { get; set; } = Environment.MachineName;
    public TimeSpan HeartbeatPingInterval { get; set; } = P2PConnection.DefaultPingInterval;
    public TimeSpan HeartbeatPongTimeout { get; set; } = P2PConnection.DefaultPongTimeout;
    public TimeSpan ConnectTimeout { get; set; } = P2PPeerClient.DefaultConnectTimeout;
    public IReadOnlyList<TimeSpan> ReconnectBackoffDelays { get; set; } =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8)
    ];
    public TimeSpan PresenceInactivityTimeout { get; set; } = TimeSpan.FromSeconds(15);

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

    private sealed class ReconnectTarget
    {
        private readonly object _sync = new();
        private TaskCompletionSource _wakeTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _wakePending;

        public required string SectionPageId { get; init; }
        public required string HostKeyFingerprint { get; set; }
        public required string HostIp { get; set; }
        public List<string> CandidateHosts { get; set; } = [];
        public required int HostPort { get; set; }
        public CancellationTokenSource? LoopCts { get; set; }
        public Task? LoopTask { get; set; }
        public bool ExhaustedToOffline { get; set; }

        public Task WaitForWakeAsync(CancellationToken ct)
        {
            Task task;
            lock (_sync)
            {
                if (_wakePending)
                {
                    _wakePending = false;
                    return Task.CompletedTask;
                }
                task = _wakeTcs.Task;
            }
            return task.WaitAsync(ct);
        }

        public void SignalWake()
        {
            TaskCompletionSource prev;
            lock (_sync)
            {
                _wakePending = true;
                prev = _wakeTcs;
                _wakeTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            prev.TrySetResult();
        }
    }

    public CrdtDocumentEngine Crdt { get; }
    public P2PChunkSyncService? ChunkSync { get; set; }
    public Action<string>? SectionSeedProvider { get; set; }
    public Func<string, IReadOnlyList<RemotePageNode>>? LocalSectionTreeProvider { get; set; }
    public Func<string, bool, SectionForkResponsePayload>? LocalSectionForkProvider { get; set; }
    /// <summary>Optional cryptographic domain attestation verifier required before auto-admitting <see cref="ShareAdmissionMode.AdDomainOrGroup"/> peers.</summary>
    public Func<PeerIdentity, bool>? DomainAttestationVerifier { get; set; }
    /// <summary>Resolves the owning pageId of an existing local blockId for strict cross-page CRDT isolation.</summary>
    public Func<string, string?>? LocalBlockPageResolver { get; set; }
    /// <summary>Returns true if (pageId, blockId) targets an existing local private page/block outside the remote section.</summary>
    public Func<string, string?, string?, bool>? LocalIsPrivatePageOrBlock { get; set; }
    /// <summary>Returns the set of SHA-256 asset hashes referenced by a shared section subtree (respecting IncludeSubpages).</summary>
    public Func<string, IReadOnlySet<string>>? LocalSectionAssetHashesProvider { get; set; }

    public bool IsRunning => _host is not null;
    public int BoundPort => _host?.BoundPort ?? 0;
    public bool IsAuthenticatedProfile => !IsAnonymousAuthor(_author);

    public event Action? StateChanged;
    public event Action? NetworkChanged;
    public event Action<PendingAccessRequest>? AccessRequested;
    public event Action<IncomingShareInvite>? ShareInviteReceived;
    public event Action<ShareInviteDeclinedEvent>? ShareInviteDeclined;
    public event Action<IReadOnlyList<DiscoveredPeer>>? DiscoveredPeersChanged;
    public event Action<IReadOnlyList<PeerPresenceState>>? PresenceChanged;
    public event Action<CrdtOperation>? RemoteOperationApplied;
    public event Action<IReadOnlyList<CrdtOperation>>? RemoteOperationsBatchApplied;
    public event Action<SectionTreeSyncPayload>? SectionTreeReceived;
    public event Action<string>? SectionDisconnected;
    public event Action<string, string>? KickedFromHost;
    public event Action<string, string>? AssetDownloaded;

    public P2PCoordinator(string localPeerId)
    {
        Crdt = new CrdtDocumentEngine(localPeerId);
        Crdt.LocalOperationsGenerated += OnLocalCrdtGenerated;
        _presenceSweepTask = Task.Run(() => PresenceExpiryLoopAsync(_cts.Token));
    }

    public static string ColorForPeer(string peerId) =>
        PresencePalette[Math.Abs(peerId.GetHashCode(StringComparison.Ordinal)) % PresencePalette.Length];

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
            P2PNetworkInterfaceHelper.GetPrimaryLanIp(),
            BoundPort);
    }

    public void StartHost(int port, bool enableDiscovery = true)
    {
        if (IsAnonymousAuthor(_author))
            throw new InvalidOperationException("Anonymous P2P is prohibited. Sign in with a local or domain profile.");

        lock (_hostLock)
        {
            if (_host is not null) return;

            var h = new P2PTransportHost(() => GetLocalIdentity()!, _author.Sign!)
            {
                PingInterval = HeartbeatPingInterval,
                PongTimeout = HeartbeatPongTimeout
            };
            h.ClientConnected += OnIncomingClientConnected;
            h.Start(port);
            _host = h;

            if (enableDiscovery)
            {
                _discovery = new MdnsPeerDiscovery();
                _discovery.PeerAnnounced += NotifyPeerAnnounced;
                _discovery.PeersChanged += peers => DiscoveredPeersChanged?.Invoke(peers);
                _discovery.NetworkChanged += () => NetworkChanged?.Invoke();
                _discovery.Start(
                    GetLocalIdentity,
                    () => BoundPort,
                    () => _sharedSections.Keys.ToList(),
                    () => _sharedSections.Values.Select(p => p.SectionTitle).ToList(),
                    () => DeviceName);
            }
        }

        StateChanged?.Invoke();
    }

    public async Task StopHostAsync()
    {
        foreach (var (_, target) in _reconnectTargets)
        {
            var cts = target.LoopCts;
            target.LoopCts = null;
            if (cts is not null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }
        }
        _reconnectTargets.Clear();

        MdnsPeerDiscovery? disc;
        P2PTransportHost? host;
        lock (_hostLock)
        {
            disc = _discovery;
            _discovery = null;
            host = _host;
            _host = null;
        }

        if (disc is not null)
            await disc.DisposeAsync().ConfigureAwait(false);
        if (host is not null)
            await host.DisposeAsync().ConfigureAwait(false);

        var snapshot = _sessions.Values.ToList();
        _sessions.Clear();
        foreach (var entry in snapshot)
        {
            MarkIntentionalDisconnect(entry.Connection.ConnectionId);
            CompleteConnectionQueues(entry.Connection.ConnectionId);
            await entry.Connection.DisposeAsync().ConfigureAwait(false);
        }

        var pendingSnapshot = _pendingRequests.Values.ToList();
        _pendingRequests.Clear();
        foreach (var pending in pendingSnapshot)
        {
            MarkIntentionalDisconnect(pending.Connection.ConnectionId);
            CompleteConnectionQueues(pending.Connection.ConnectionId);
            try { await pending.Connection.DisposeAsync().ConfigureAwait(false); } catch { }
        }

        foreach (var connId in _inboundQueues.Keys.ToList())
            CompleteConnectionQueues(connId);

        lock (_intentionalGate)
            _intentionalDisconnectConnectionIds.Clear();

        _incomingInvites.Clear();
        _sentInvites.Clear();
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
        try { SectionSeedProvider?.Invoke(policy.SectionPageId); } catch { /* ignore seed errors */ }
        if (_discovery is not null) _ = _discovery.AnnounceOnceAsync(_cts.Token);
        StateChanged?.Invoke();
    }

    public async Task UnshareSectionAsync(string sectionPageId)
    {
        _sharedSections.TryRemove(sectionPageId, out _);
        if (_lastSharedSectionId == sectionPageId)
            _lastSharedSectionId = _sharedSections.Keys.FirstOrDefault();
        foreach (var (sid, entry) in _sessions.ToList())
        {
            if (entry.Info.IsIncoming && entry.SectionPageId == sectionPageId)
                await KickPeerAsync(sid, "Section unshared").ConfigureAwait(false);
        }
        if (_discovery is not null) _ = _discovery.AnnounceOnceAsync(_cts.Token);
        StateChanged?.Invoke();
    }

    public IReadOnlyList<SharePolicy> GetSharedSections() => _sharedSections.Values.ToList();
    public bool IsSectionShared(string sectionPageId) => !string.IsNullOrEmpty(sectionPageId) && _sharedSections.ContainsKey(sectionPageId);
    internal static bool CanAcceptSectionTree(ActivePeerSession? session, string sectionId) =>
        session is { IsIncoming: false } && string.Equals(sectionId, session.SectionPageId, StringComparison.Ordinal);

    public IReadOnlyList<ActivePeerSession> GetActiveSessions() => _sessions.Values.Select(s => s.Info with { AccessLevel = s.AccessLevel }).ToList();
    internal static string TitleDiagnostic(string? title) => $"titleLen={title?.Length ?? 0}";

    private readonly object _pendingGate = new();
    private bool PurgeExpired()
    {
        var changed = false;
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-5);
        foreach (var (id, invite) in _incomingInvites)
            if (invite.ReceivedAtUtc < cutoff) changed |= _incomingInvites.TryRemove(new(id, invite));
        foreach (var (id, pending) in _pendingRequests)
            if (pending.Request.RequestedAtUtc < cutoff && _pendingRequests.TryRemove(id, out var stale))
            {
                changed = true;
                _ = stale.Connection.DisposeAsync();
            }
        return changed;
    }

    public IReadOnlyList<PendingAccessRequest> GetPendingRequests()
    {
        lock (_pendingGate) { PurgeExpired(); return _pendingRequests.Values.Select(p => p.Request).ToList(); }
    }
    public bool IsPendingRequestActive(string requestId) => !string.IsNullOrEmpty(requestId) && _pendingRequests.ContainsKey(requestId);
    internal bool HasActiveRemoteSectionOrSession(string sectionPageId) =>
        !string.IsNullOrEmpty(sectionPageId) &&
        (_remoteSections.ContainsKey(sectionPageId) ||
         _sessions.Values.Any(s => !s.Info.IsIncoming && s.SectionPageId == sectionPageId && s.Connection.IsOpen));
    public IReadOnlyList<IncomingShareInvite> GetIncomingInvites()
    {
        lock (_pendingGate) { PurgeExpired(); return _incomingInvites.Values.OrderByDescending(i => i.ReceivedAtUtc).ToList(); }
    }
    public IReadOnlyList<DiscoveredPeer> GetDiscoveredPeers() => _discovery?.Peers ?? [];
    public Task RefreshDiscoveryAsync(CancellationToken ct = default) => _discovery?.SendQueryAsync(ct) ?? Task.CompletedTask;
    public RemoteSectionStatus GetRemoteSectionStatus(string sectionPageId) =>
        _remoteSectionStatuses.TryGetValue(sectionPageId, out var st) ? st : RemoteSectionStatus.Offline;

    public IReadOnlyList<PeerPresenceState> GetPresenceForPage(string pageId) =>
        _presenceByPeer.Values
            .Where(p => p.PageId == pageId)
            .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public IReadOnlyList<PeerPresenceState> GetActiveBlockPresenceForPage(string pageId) =>
        _presenceByPeer.Values
            .Where(p => p.PageId == pageId && !string.IsNullOrEmpty(p.BlockId))
            .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public string ResolveDeviceNameForPeer(PeerIdentity peer)
    {
        if (!string.IsNullOrWhiteSpace(peer.KeyFingerprint) &&
            _knownDeviceNamesByFingerprint.TryGetValue(peer.KeyFingerprint, out var known) &&
            !string.IsNullOrWhiteSpace(known))
            return known;
        return "";
    }

    /// <summary>
    /// Processes a newly announced mDNS peer: caches its device name by Ed25519 fingerprint and immediately
    /// wakes any pending or offline auto-reconnect loop matching that verified fingerprint (updating IP:Port if roamed).
    /// </summary>
    public void NotifyPeerAnnounced(DiscoveredPeer peer)
    {
        if (!string.IsNullOrWhiteSpace(peer.KeyFingerprint) && !string.IsNullOrWhiteSpace(peer.DeviceName))
            _knownDeviceNamesByFingerprint[peer.KeyFingerprint] = peer.DeviceName;

        if (string.IsNullOrWhiteSpace(peer.KeyFingerprint)) return;

        foreach (var (_, target) in _reconnectTargets)
        {
            if (!string.Equals(target.HostKeyFingerprint, peer.KeyFingerprint, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrWhiteSpace(peer.Host) && peer.Host != "0.0.0.0")
            {
                target.HostIp = peer.Host;
                MergeCandidateHosts(target.CandidateHosts, peer.Host, peer.CandidateHosts);
            }
            else if (peer.CandidateHosts is { Count: > 0 })
            {
                MergeCandidateHosts(target.CandidateHosts, null, peer.CandidateHosts);
            }
            if (peer.Port > 0)
                target.HostPort = peer.Port;

            var currentStatus = GetRemoteSectionStatus(target.SectionPageId);
            if (currentStatus == RemoteSectionStatus.Online &&
                _sessions.Values.Any(s => !s.Info.IsIncoming && s.SectionPageId == target.SectionPageId && s.Connection.IsOpen))
            {
                continue;
            }

            if (target.ExhaustedToOffline || target.LoopTask is null || target.LoopTask.IsCompleted)
            {
                target.ExhaustedToOffline = false;
                StartReconnectLoop(target, immediateFirstAttempt: true);
            }
            else
            {
                target.SignalWake();
            }
        }
    }

    /// <summary>
    /// Test &amp; diagnostic helper: aborts active outgoing or incoming sockets on <paramref name="sectionPageId"/>
    /// without sending a WebSocket Close frame (simulating a silent VPN / NAT blackhole timeout).
    /// </summary>
    public void SimulateSilentConnectionDrop(string sectionPageId)
    {
        foreach (var (_, entry) in _sessions.ToList())
        {
            if (entry.SectionPageId == sectionPageId)
                entry.Connection.ForceAbort("Simulated silent VPN drop");
        }
    }

    public Task<ActivePeerSession> ConnectToPeerAsync(
        string host,
        int port,
        string sectionPageId,
        CancellationToken ct = default, string? expectedPeerFingerprint = null) =>
        ConnectToPeerCoreAsync([host], port, sectionPageId, isReconnect: false, ct, expectedPeerFingerprint);

    public Task<ActivePeerSession> ConnectToPeerAsync(
        IReadOnlyList<string> candidateHosts,
        int port,
        string sectionPageId,
        CancellationToken ct = default, string? expectedPeerFingerprint = null) =>
        ConnectToPeerCoreAsync(candidateHosts, port, sectionPageId, isReconnect: false, ct, expectedPeerFingerprint);

    private async Task<ActivePeerSession> ConnectToPeerCoreAsync(
        IReadOnlyList<string> candidateHosts,
        int port,
        string sectionPageId,
        bool isReconnect,
        CancellationToken ct, string? expectedPeerFingerprint)
    {
        var localId = GetLocalIdentity()
            ?? throw new InvalidOperationException("Anonymous P2P is prohibited. Sign in first.");

        var conn = await P2PPeerClient.ConnectToAnyHostAsync(
            candidateHosts,
            port,
            localId,
            _author.Sign!,
            ct,
            HeartbeatPingInterval,
            HeartbeatPongTimeout,
            ConnectTimeout,
            autoStartReceiveLoop: false, expectedPeerFingerprint: expectedPeerFingerprint).ConfigureAwait(false);
        var host = conn.RemotePeer.Host;

        var sessionReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingOutgoingSessions[conn.ConnectionId] = sessionReady;
        AttachConnection(conn);
        conn.StartReceiveLoop();

        try
        {
            var respMsg = await conn.RequestAsync(
                P2PMessage.Create(P2PMessageType.AccessRequest, new AccessRequestPayload(sectionPageId)),
                TimeSpan.FromSeconds(30),
                ct).ConfigureAwait(false);

            var decision = respMsg.Deserialize<AccessDecisionPayload>();
            if (decision is null || !decision.Granted)
            {
                MarkIntentionalDisconnect(conn.ConnectionId);
                await conn.DisposeAsync().ConfigureAwait(false);
                throw new UnauthorizedAccessException(decision?.Reason ?? "Access denied by host.");
            }

            var resolvedSectionId = !string.IsNullOrWhiteSpace(decision.SectionPageId) ? decision.SectionPageId : sectionPageId;

            // Replace any stale outgoing session for this section before registering the new one
            foreach (var (oldSid, oldEntry) in _sessions.ToList())
            {
                if (!oldEntry.Info.IsIncoming && oldEntry.SectionPageId == resolvedSectionId && oldSid != conn.ConnectionId)
                {
                    _sessions.TryRemove(oldSid, out _);
                    MarkIntentionalDisconnect(oldSid);
                    _ = Task.Run(async () => { try { await oldEntry.Connection.DisposeAsync().ConfigureAwait(false); } catch { } });
                }
            }

            var session = new ActivePeerSession(
                conn.ConnectionId,
                conn.RemotePeer,
                resolvedSectionId,
                decision.AccessLevel,
                IsIncoming: false,
                DateTimeOffset.UtcNow);

            // Queue the initial avatar before publishing the session. A background snapshot request
            // must never enqueue an empty cursor after the user's first focused block.
            EnqueueOutbound(conn.ConnectionId, PresenceMessage(localId, resolvedSectionId, null, 0));
            _sessions[conn.ConnectionId] = new ActiveSessionEntry
            {
                Info = session,
                Connection = conn,
                AccessLevel = decision.AccessLevel,
                SectionPageId = resolvedSectionId
            };

            _remoteSectionStatuses[resolvedSectionId] = RemoteSectionStatus.Online;

            // Register/update auto-reconnect target keyed by sectionPageId + verified host Ed25519 fingerprint
            if (_reconnectTargets.TryGetValue(resolvedSectionId, out var existingTarget))
            {
                existingTarget.HostIp = host;
                MergeCandidateHosts(existingTarget.CandidateHosts, host, candidateHosts);
                existingTarget.HostPort = port;
                existingTarget.HostKeyFingerprint = conn.RemotePeer.KeyFingerprint;
                existingTarget.ExhaustedToOffline = false;
                if (!isReconnect)
                {
                    var oldCts = existingTarget.LoopCts;
                    existingTarget.LoopCts = null;
                    if (oldCts is not null)
                    {
                        try { oldCts.Cancel(); } catch { }
                        try { oldCts.Dispose(); } catch { }
                    }
                }
            }
            else
            {
                var merged = new List<string>();
                MergeCandidateHosts(merged, host, candidateHosts);
                _reconnectTargets[resolvedSectionId] = new ReconnectTarget
                {
                    SectionPageId = resolvedSectionId,
                    HostKeyFingerprint = conn.RemotePeer.KeyFingerprint,
                    HostIp = host,
                    CandidateHosts = merged,
                    HostPort = port
                };
            }

            // Seed connected host avatar in page header immediately
            SeedConnectedPeerPresence(conn.RemotePeer, resolvedSectionId, ShareAccessLevel.Edit);

            sessionReady.TrySetResult();
            _pendingOutgoingSessions.TryRemove(conn.ConnectionId, out _);

            // Request latest CRDT snapshot/delta (fire-and-forget: Windows hosts respond with CrdtSnapshotResponse +
            // referencedAssetHashes; Android hosts already stream SectionTreeSync + CrdtOperations on admitIncomingPeer)
            _ = Task.Run(async () =>
            {
                try
                {
                    await conn.SendAsync(
                        P2PMessage.Create(P2PMessageType.CrdtSnapshotRequest, new CrdtSnapshotRequestPayload(resolvedSectionId)),
                        _cts.Token).ConfigureAwait(false);

                    // If we have local edits made while reconnecting (with Edit permission), push our delta log too
                    if (decision.AccessLevel == ShareAccessLevel.Edit)
                    {
                        var localOps = Crdt.OperationLog
                            .Where(o => o.SectionPageId == resolvedSectionId && string.Equals(o.AuthorId, localId.PeerId, StringComparison.Ordinal))
                            .ToList();
                        if (localOps.Count > 0)
                        {
                            await conn.SendAsync(
                                P2PMessage.Create(P2PMessageType.CrdtOperations, new CrdtOperationsPayload(resolvedSectionId, localOps)),
                                _cts.Token).ConfigureAwait(false);
                        }
                    }
                }
                catch
                {
                    // Ignore transient post-connect sync errors
                }
            });

            StateChanged?.Invoke();
            return session;
        }
        catch
        {
            MarkIntentionalDisconnect(conn.ConnectionId);
            try { await conn.DisposeAsync().ConfigureAwait(false); } catch { }
            throw;
        }
        finally
        {
            sessionReady.TrySetResult();
            _pendingOutgoingSessions.TryRemove(conn.ConnectionId, out _);
        }
    }

    /// <summary>
    /// 1-click human P2P share: ensures local host is running on 47820 (fallback 0), seeds and shares
    /// <paramref name="sectionPageId"/>, verifies the target peer over TLS+Ed25519, pre-approves its fingerprint,
    /// and pushes a <c>ShareInvite</c> waiting for <c>ShareInviteAck</c>.
    /// </summary>
    public async Task<PeerIdentity> SendShareInviteToPeerAsync(
        string targetHost,
        int targetPort,
        string sectionPageId,
        string sectionTitle,
        ShareAccessLevel accessLevel,
        string? localHostIpOverride = null,
        CancellationToken ct = default,
        bool includeSubpages = true,
        string? expectedPeerFingerprint = null,
        IReadOnlyList<string>? targetCandidateHosts = null)
    {
        var localId = GetLocalIdentity()
            ?? throw new InvalidOperationException("Anonymous P2P is prohibited. Sign in first.");

        if (!string.IsNullOrWhiteSpace(expectedPeerFingerprint) &&
            string.Equals(expectedPeerFingerprint.Trim(), localId.KeyFingerprint, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Cannot invite your own Skalda device.");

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
                AdmissionMode = ShareAdmissionMode.ManualApproval,
                IncludeSubpages = includeSubpages
            };
        }
        else
        {
            policy.SectionTitle = sectionTitle;
            policy.DefaultAccess = accessLevel;
            policy.IncludeSubpages = includeSubpages;
        }
        ShareSection(policy);

        // Refresh localId after host binding so BoundPort is accurate
        localId = GetLocalIdentity()!;

        var targets = new List<string>();
        if (!string.IsNullOrWhiteSpace(targetHost)) targets.Add(targetHost);
        if (targetCandidateHosts is not null) targets.AddRange(targetCandidateHosts);

        Log.Info($"[P2P] Sending ShareInvite section={sectionPageId} {TitleDiagnostic(sectionTitle)} access={accessLevel} to [{string.Join(", ", targets.Distinct())}]:{targetPort}");

        await using var conn = await P2PPeerClient.ConnectToAnyHostAsync(
            targets,
            targetPort,
            localId,
            _author.Sign!,
            ct,
            HeartbeatPingInterval,
            HeartbeatPongTimeout,
            ConnectTimeout,
            expectedPeerFingerprint: expectedPeerFingerprint).ConfigureAwait(false);

        MarkIntentionalDisconnect(conn.ConnectionId);
        policy.ApprovedPeers[conn.RemotePeer.KeyFingerprint] = accessLevel;

        var connectedTargetHost = conn.RemotePeer.Host;
        var advertiseIp = !string.IsNullOrWhiteSpace(localHostIpOverride) && localHostIpOverride != "127.0.0.1"
            ? localHostIpOverride
            : P2PNetworkInterfaceHelper.PickBestLocalIpForTarget(connectedTargetHost);

        // If connecting over loopback in local tests, advertise 127.0.0.1 so local test nodes connect right back
        IReadOnlyList<string> localCandidates;
        if (connectedTargetHost is "127.0.0.1" or "localhost" || targetHost is "127.0.0.1" or "localhost")
        {
            advertiseIp = "127.0.0.1";
            localCandidates = ["127.0.0.1"];
        }
        else
        {
            localCandidates = new[] { advertiseIp }
                .Concat(P2PNetworkInterfaceHelper.GetAllActiveLanIps())
                .Where(ip => !string.IsNullOrWhiteSpace(ip) && ip != "0.0.0.0")
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        var inviteId = Guid.NewGuid().ToString("N");
        var payload = new ShareInvitePayload(
            inviteId,
            sectionPageId,
            sectionTitle,
            advertiseIp,
            BoundPort,
            localId.DisplayName,
            DeviceName,
            accessLevel,
            localCandidates);

        _sentInvites[inviteId] = (sectionPageId, conn.RemotePeer.KeyFingerprint);

        var ackMsg = await conn.RequestAsync(
            P2PMessage.Create(P2PMessageType.ShareInvite, payload),
            TimeSpan.FromSeconds(6),
            ct).ConfigureAwait(false);

        if (ackMsg.Type != P2PMessageType.Error &&
            (ackMsg.Type != P2PMessageType.ShareInviteAck ||
             ackMsg.Deserialize<ShareInviteAckPayload>() is not { Received: true } receipt || receipt.InviteId != inviteId))
        {
            _sentInvites.TryRemove(inviteId, out _);
            policy.ApprovedPeers.TryRemove(conn.RemotePeer.KeyFingerprint, out _);
            throw new InvalidDataException("Mismatched invitation receipt.");
        }
        if (ackMsg.Type == P2PMessageType.Error)
        {
            _sentInvites.TryRemove(inviteId, out _);
            policy.ApprovedPeers.TryRemove(conn.RemotePeer.KeyFingerprint, out _);
            var err = ackMsg.Deserialize<P2PErrorPayload>();
            Log.Info($"[P2P] ShareInvite rejected by {conn.RemotePeer.DisplayName}: {err?.Message}");
            throw new InvalidOperationException(err?.Message ?? "Target device rejected the invitation.");
        }

        Log.Info($"[P2P] ShareInvite delivered to {conn.RemotePeer.DisplayName} ({connectedTargetHost}:{targetPort}) advertise=[{string.Join(", ", localCandidates)}]:{BoundPort}");
        return conn.RemotePeer;
    }

    public async Task<ActivePeerSession> AcceptShareInviteAsync(string inviteId, CancellationToken ct = default)
    {
        PurgeExpired();
        if (!_incomingInvites.TryGetValue(inviteId, out var invite))
            throw new InvalidOperationException("Invitation expired or not found.");

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(invite.HostIp) && invite.HostIp != "0.0.0.0")
            candidates.Add(invite.HostIp);
        if (!string.IsNullOrWhiteSpace(invite.FromPeer.Host) && invite.FromPeer.Host != "0.0.0.0")
            candidates.Add(invite.FromPeer.Host);
        if (invite.CandidateHosts is not null)
            candidates.AddRange(invite.CandidateHosts);

        Log.Info($"[P2P] Accepting ShareInvite id={inviteId} section={invite.SectionPageId} candidates=[{string.Join(", ", candidates.Distinct())}]:{invite.HostPort}");
        var session = await ConnectToPeerAsync(candidates, invite.HostPort, invite.SectionPageId, ct, invite.FromPeer.KeyFingerprint).ConfigureAwait(false);
        _incomingInvites.TryRemove(inviteId, out _);
        StateChanged?.Invoke();
        return session;
    }

    public void DeclineShareInvite(string inviteId) => _ = DeclineShareInviteAsync(inviteId);

    /// <summary>
    /// Removes the incoming invitation locally and sends an explicit declined <c>ShareInviteAck</c>
    /// back to the host so the host immediately updates its UI and revokes <c>ApprovedPeers</c>.
    /// </summary>
    public async Task DeclineShareInviteAsync(string inviteId, CancellationToken ct = default)
    {
        if (!_incomingInvites.TryRemove(inviteId, out var invite))
            return;

        StateChanged?.Invoke();

        var localId = GetLocalIdentity();
        if (localId is null) return;

        var candidates = new List<string>();
        MergeCandidateHosts(candidates, invite.HostIp, invite.CandidateHosts);
        if (!string.IsNullOrWhiteSpace(invite.FromPeer.Host) && invite.FromPeer.Host != "0.0.0.0")
            MergeCandidateHosts(candidates, invite.FromPeer.Host, null);
        if (candidates.Count == 0 || invite.HostPort <= 0)
            return;

        try
        {
            using var declineCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
            declineCts.CancelAfter(TimeSpan.FromSeconds(5));
            await using var conn = await P2PPeerClient.ConnectToAnyHostAsync(
                candidates,
                invite.HostPort,
                localId,
                _author.Sign!,
                declineCts.Token,
                HeartbeatPingInterval,
                HeartbeatPongTimeout,
                TimeSpan.FromSeconds(4),
                expectedPeerFingerprint: invite.FromPeer.KeyFingerprint).ConfigureAwait(false);

            MarkIntentionalDisconnect(conn.ConnectionId);
            var declineMsg = P2PMessage.Create(
                P2PMessageType.ShareInviteAck,
                new ShareInviteAckPayload(
                    invite.InviteId,
                    Received: true,
                    Accepted: false,
                    Status: "declined",
                    SectionPageId: invite.SectionPageId));

            try
            {
                await conn.RequestAsync(declineMsg, TimeSpan.FromSeconds(3), declineCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Older peers that do not echo an ack still received the decline frame
            }
        }
        catch
        {
            // Host may be offline; local invite is already dismissed
        }
    }

    public async Task ResolvePendingRequestAsync(string requestId, bool grant, ShareAccessLevel accessLevel = ShareAccessLevel.ReadOnly)
    {
        PurgeExpired();
        if (!_pendingRequests.TryRemove(requestId, out var pending)) return;

        if (!grant)
        {
            MarkIntentionalDisconnect(pending.Connection.ConnectionId);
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
        MarkIntentionalDisconnect(entry.Connection.ConnectionId);

        if (_sharedSections.TryGetValue(entry.SectionPageId, out var policy))
            policy.ApprovedPeers.TryRemove(entry.Info.Peer.KeyFingerprint, out _);

        RemovePeerPresenceIfNoLiveSession(entry.Info.Peer.PeerId, entry.SectionPageId);
        BroadcastPeerLeftRelay(entry.Info.Peer, entry.SectionPageId, excludeConnectionId: sessionId);

        try
        {
            await entry.Connection.SendAsync(P2PMessage.Create(P2PMessageType.KickRevoke, new KickRevokePayload(reason))).ConfigureAwait(false);
        }
        catch { /* ignore */ }

        await entry.Connection.DisposeAsync().ConfigureAwait(false);
        StateChanged?.Invoke();
    }

    public Task BroadcastPresenceAsync(string pageId, string? blockId, int caretOffset)
    {
        var localId = GetLocalIdentity();
        if (localId is null || string.IsNullOrWhiteSpace(pageId)) return Task.CompletedTask;

        // Strictly scope presence broadcasts to pages belonging to a shared or remote section
        // so private local page/block IDs are never leaked to connected peers.
        if (!IsSectionSharedOrRemote(pageId, out var targetSectionId)) return Task.CompletedTask;

        var msg = PresenceMessage(localId, pageId, blockId, caretOffset);
        foreach (var (connId, entry) in _sessions)
        {
            if (entry.SectionPageId == targetSectionId && entry.Connection.IsOpen)
                EnqueueOutbound(connId, msg);
        }
        return Task.CompletedTask;
    }

    private P2PMessage PresenceMessage(PeerIdentity localId, string pageId, string? blockId, int caretOffset)
    {
        var color = ColorForPeer(localId.PeerId);
        var state = new PeerPresenceState(
            localId.PeerId,
            localId.DisplayName,
            localId.DomainAccount,
            pageId,
            blockId,
            caretOffset,
            ShareAccessLevel.Edit,
            color,
            DateTimeOffset.UtcNow,
            DeviceName);

        return P2PMessage.Create(P2PMessageType.PresenceUpdate, new PresenceUpdatePayload(state));
    }

    private void SeedConnectedPeerPresence(PeerIdentity peer, string sectionPageId, ShareAccessLevel access)
    {
        if (string.IsNullOrWhiteSpace(peer.PeerId) || string.IsNullOrWhiteSpace(sectionPageId)) return;
        var devName = ResolveDeviceNameForPeer(peer);
        _presenceByPeer.AddOrUpdate(
            (peer.PeerId, sectionPageId),
            _ => new PeerPresenceState(
                peer.PeerId,
                peer.DisplayName,
                peer.DomainAccount,
                sectionPageId,
                null,
                0,
                access,
                ColorForPeer(peer.PeerId),
                DateTimeOffset.UtcNow,
                devName),
            (_, existing) => existing with
            {
                DisplayName = peer.DisplayName,
                AccessLevel = access,
                DeviceName = string.IsNullOrWhiteSpace(existing.DeviceName) ? devName : existing.DeviceName,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            });
        PresenceChanged?.Invoke(_presenceByPeer.Values.ToList());
    }

    private async Task PresenceExpiryLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var pollMs = (int)Math.Clamp(PresenceInactivityTimeout.TotalMilliseconds / 4.0, 80, 400);
                await Task.Delay(pollMs, ct).ConfigureAwait(false);
                if ((!_pendingRequests.IsEmpty || !_incomingInvites.IsEmpty) && PurgeExpired())
                    StateChanged?.Invoke();
                if (_presenceByPeer.IsEmpty) continue;

                var now = DateTimeOffset.UtcNow;
                var timeout = PresenceInactivityTimeout;
                var changed = false;

                foreach (var (key, state) in _presenceByPeer.ToList())
                {
                    if (now - state.UpdatedAtUtc < timeout) continue;

                    var (peerId, sectionPageId) = key;
                    // Only directly connected peers keep a persistent header avatar when idle;
                    // host-relayed 3rd-party guests must expire after TTL if they stop sending heartbeats/presence
                    // so departed guests never leave permanent ghost avatars behind.
                    var isDirectlyConnected = _sessions.Values.Any(s =>
                        s.Connection.IsOpen &&
                        string.Equals(s.SectionPageId, sectionPageId, StringComparison.Ordinal) &&
                        string.Equals(s.Info.Peer.PeerId, peerId, StringComparison.Ordinal));

                    if (!isDirectlyConnected)
                    {
                        if (_presenceByPeer.TryRemove(key, out _))
                            changed = true;
                    }
                    else if (!string.IsNullOrEmpty(state.BlockId))
                    {
                        // Clear active block editing highlight/badge after 15s inactivity while keeping header avatar alive
                        var cleared = state with { BlockId = null, CaretOffset = 0, UpdatedAtUtc = now };
                        if (_presenceByPeer.TryUpdate(key, cleared, state))
                            changed = true;
                    }
                }

                if (changed)
                    PresenceChanged?.Invoke(_presenceByPeer.Values.ToList());
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
    }

    private void AttachConnection(P2PConnection conn)
    {
        var inbound = Channel.CreateBounded<P2PMessage>(new BoundedChannelOptions(1024) { SingleReader = true, SingleWriter = false });
        var outbound = Channel.CreateBounded<P2PMessage>(new BoundedChannelOptions(1024) { SingleReader = true, SingleWriter = false });
        _inboundQueues[conn.ConnectionId] = inbound;
        _outboundQueues[conn.ConnectionId] = outbound;

        _ = Task.Run(async () =>
        {
            try
            {
                await foreach (var m in inbound.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
                    await ProcessMessageAsync(conn, m).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch { }
        });

        _ = Task.Run(async () =>
        {
            try
            {
                await foreach (var m in outbound.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
                {
                    if (!conn.IsOpen) break;
                    try { await conn.SendAsync(m, _cts.Token).ConfigureAwait(false); } catch { }
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        });

        conn.MessageReceived += OnMessageReceived;
        conn.Disconnected += OnConnectionDisconnected;
    }

    private void CompleteConnectionQueues(string connectionId)
    {
        if (_inboundQueues.TryRemove(connectionId, out var inCh))
            inCh.Writer.TryComplete();
        if (_outboundQueues.TryRemove(connectionId, out var outCh))
            outCh.Writer.TryComplete();
    }

    private void EnqueueOutbound(string connectionId, P2PMessage msg)
    {
        if (_outboundQueues.TryGetValue(connectionId, out var ch) && !ch.Writer.TryWrite(msg)
            && msg.Type != P2PMessageType.PresenceUpdate && _sessions.TryGetValue(connectionId, out var session))
            _ = session.Connection.DisposeAsync(); // Force resync instead of losing durable edits.
    }

    private void OnIncomingClientConnected(P2PConnection conn) => AttachConnection(conn);

    private void OnMessageReceived(P2PConnection conn, P2PMessage msg)
    {
        if (_inboundQueues.TryGetValue(conn.ConnectionId, out var ch) && !ch.Writer.TryWrite(msg)
            && msg.Type != P2PMessageType.PresenceUpdate)
            _ = conn.DisposeAsync();
    }

    private async Task ProcessMessageAsync(P2PConnection conn, P2PMessage msg)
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
                    if (_sessions.TryGetValue(conn.ConnectionId, out var sess) && ReferenceEquals(sess.Connection, conn)
                        && CanAcceptSectionTree(sess.Info, dec.SectionPageId))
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
                    var localId = GetLocalIdentity();
                    if (localId is not null &&
                        string.Equals(conn.RemotePeer.KeyFingerprint, localId.KeyFingerprint, StringComparison.OrdinalIgnoreCase))
                    {
                        await conn.SendAsync(P2PMessage.Create(
                            P2PMessageType.Error,
                            new P2PErrorPayload("SELF_INVITE", "Self-invitation is not allowed."),
                            msg.CorrelationId)).ConfigureAwait(false);
                        return;
                    }
                    var remoteHost = conn.RemotePeer.Host;
                    var resolvedIp = !string.IsNullOrWhiteSpace(remoteHost)
                                     && remoteHost != "0.0.0.0"
                                     && (string.IsNullOrWhiteSpace(inv.HostIp)
                                         || inv.HostIp == "0.0.0.0"
                                         || (inv.HostIp == "127.0.0.1" && remoteHost != "127.0.0.1"))
                        ? remoteHost
                        : (string.IsNullOrWhiteSpace(inv.HostIp) ? remoteHost : inv.HostIp);

                    if (!string.IsNullOrWhiteSpace(conn.RemotePeer.KeyFingerprint) && !string.IsNullOrWhiteSpace(inv.HostDeviceName))
                        _knownDeviceNamesByFingerprint[conn.RemotePeer.KeyFingerprint] = inv.HostDeviceName;

                    var inviteCandidates = P2PNetworkInterfaceHelper.OrderCandidateHostsForLan(
                        new[] { resolvedIp, remoteHost, inv.HostIp }.Concat(inv.CandidateHosts ?? []));
                    var bestInviteIp = inviteCandidates.Count > 0 ? inviteCandidates[0] : resolvedIp;

                    var incoming = new IncomingShareInvite(
                        inv.InviteId,
                        conn.RemotePeer,
                        inv.SectionPageId,
                        inv.SectionTitle,
                        bestInviteIp,
                        inv.HostPort,
                        inv.HostDeviceName,
                        inv.AccessLevel,
                        DateTimeOffset.UtcNow,
                        inviteCandidates);
                    lock (_pendingGate)
                    {
                        PurgeExpired();
                        if (_incomingInvites.Count >= 64 || !_incomingInvites.TryAdd(inv.InviteId, incoming)) return;
                    }
                    Log.Info($"[P2P] Received ShareInvite from {conn.RemotePeer.DisplayName} ({inv.HostDeviceName}) section={inv.SectionPageId} {TitleDiagnostic(inv.SectionTitle)} candidates=[{string.Join(", ", inviteCandidates)}]:{inv.HostPort}");
                    await conn.SendAsync(P2PMessage.Create(
                        P2PMessageType.ShareInviteAck,
                        new ShareInviteAckPayload(inv.InviteId, true),
                        msg.CorrelationId)).ConfigureAwait(false);
                    ShareInviteReceived?.Invoke(incoming);
                    StateChanged?.Invoke();
                    break;
                }
                case P2PMessageType.ShareInviteAck:
                {
                    var ack = msg.Deserialize<ShareInviteAckPayload>();
                    if (ack is null) return;
                    var isDeclined = ack.Accepted == false ||
                        string.Equals(ack.Status, "declined", StringComparison.OrdinalIgnoreCase);
                    if (!isDeclined) return;

                    var peerFp = conn.RemotePeer.KeyFingerprint;
                    // The decline is a separate RPC. Bind its invitation to the original recipient and section.
                    if (string.IsNullOrEmpty(ack.InviteId) || !_sentInvites.TryGetValue(ack.InviteId, out var sent) ||
                        !string.Equals(sent.TargetFingerprint, peerFp, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(ack.SectionPageId) && ack.SectionPageId != sent.SectionPageId) ||
                        !_sentInvites.TryRemove(new KeyValuePair<string, (string, string)>(ack.InviteId, sent))) return;

                    var resolvedSectionId = sent.SectionPageId;
                    if (_sharedSections.TryGetValue(resolvedSectionId, out var targetPolicy))
                        targetPolicy.ApprovedPeers.TryRemove(peerFp, out _);

                    if (!string.IsNullOrEmpty(msg.CorrelationId))
                    {
                        await conn.SendAsync(P2PMessage.Create(
                            P2PMessageType.ShareInviteAck,
                            new ShareInviteAckPayload(ack.InviteId, Received: true),
                            msg.CorrelationId)).ConfigureAwait(false);
                    }

                    ShareInviteDeclined?.Invoke(new ShareInviteDeclinedEvent(ack.InviteId, resolvedSectionId, conn.RemotePeer));
                    StateChanged?.Invoke();
                    break;
                }
                case P2PMessageType.CrdtOperations:
                {
                    if (_pendingOutgoingSessions.TryGetValue(conn.ConnectionId, out var pendingReady))
                        await pendingReady.Task.ConfigureAwait(false);
                    if (!_sessions.TryGetValue(conn.ConnectionId, out var session)) return;
                    if (session.Info.IsIncoming && session.AccessLevel == ShareAccessLevel.ReadOnly)
                    {
                        await conn.SendAsync(P2PMessage.Create(
                            P2PMessageType.Error,
                            new P2PErrorPayload("READ_ONLY", "Read-only peers cannot mutate shared sections."))).ConfigureAwait(false);
                        return;
                    }
                    var payload = msg.Deserialize<CrdtOperationsPayload>();
                    if (payload is null) return;
                    // Enforce strict section-subtree, IncludeSubpages, private-page isolation, and authenticated author attribution
                    var scopedOps = FilterAndVerifyIncomingOps(session, payload.Operations);
                    if (scopedOps.Count == 0) return;
                    ApplyIncomingCrdtBatch(scopedOps);

                    // Relay verified operations to other connected peers (excluding sender)
                    if (session.Info.IsIncoming)
                    {
                        var relayMsg = P2PMessage.Create(P2PMessageType.CrdtOperations, new CrdtOperationsPayload(session.SectionPageId, scopedOps));
                        foreach (var (otherId, other) in _sessions)
                        {
                            if (otherId != conn.ConnectionId && other.SectionPageId == session.SectionPageId && other.Connection.IsOpen)
                                EnqueueOutbound(otherId, relayMsg);
                        }
                    }
                    break;
                }
                case P2PMessageType.CrdtSnapshotRequest:
                {
                    if (!_sessions.TryGetValue(conn.ConnectionId, out var session)) return;
                    // Strictly bind snapshot reads to the authenticated session's sectionPageId
                    var targetSec = session.SectionPageId;
                    try { SectionSeedProvider?.Invoke(targetSec); } catch { }

                    var allowedPages = GetAllowedHostPages(targetSec);
                    var ops = Crdt.OperationLog
                        .Where(o => o.SectionPageId == targetSec && allowedPages.Contains(o.PageId))
                        .ToList();
                    var hashes = CollectReferencedAssetHashes(ops, targetSec);
                    await conn.SendAsync(P2PMessage.Create(
                        P2PMessageType.CrdtSnapshotResponse,
                        new CrdtSnapshotResponsePayload(targetSec, ops, hashes),
                        msg.CorrelationId)).ConfigureAwait(false);
                    break;
                }
                case P2PMessageType.CrdtSnapshotResponse:
                {
                    if (_pendingOutgoingSessions.TryGetValue(conn.ConnectionId, out var pendingReady))
                        await pendingReady.Task.ConfigureAwait(false);
                    if (!_sessions.TryGetValue(conn.ConnectionId, out var session)) return;
                    var snap = msg.Deserialize<CrdtSnapshotResponsePayload>();
                    if (snap is null) return;
                    var scopedOps = FilterAndVerifyIncomingOps(session, snap.Operations);
                    ApplyIncomingCrdtBatch(scopedOps);
                    foreach (var hash in snap.ReferencedAssetHashes)
                    {
                        _ = DownloadAssetFromSectionAsync(session.SectionPageId, hash, _cts.Token);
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

                    PeerPresenceState verifiedState;
                    if (session.Info.IsIncoming)
                    {
                        if (!AllowsGuestPresence(session.SectionPageId, p.State.PageId)) return;
                        // Host receiving directly from a guest: enforce authenticated guest identity and access level
                        if (!string.IsNullOrWhiteSpace(conn.RemotePeer.KeyFingerprint) && !string.IsNullOrWhiteSpace(p.State.DeviceName))
                            _knownDeviceNamesByFingerprint[conn.RemotePeer.KeyFingerprint] = p.State.DeviceName;

                        var devName = !string.IsNullOrWhiteSpace(p.State.DeviceName)
                            ? p.State.DeviceName
                            : ResolveDeviceNameForPeer(conn.RemotePeer);

                        verifiedState = p.State with
                        {
                            PeerId = conn.RemotePeer.PeerId,
                            DisplayName = conn.RemotePeer.DisplayName,
                            DomainAccount = conn.RemotePeer.DomainAccount,
                            AccessLevel = session.AccessLevel,
                            BaseColorHex = ColorForPeer(conn.RemotePeer.PeerId),
                            UpdatedAtUtc = DateTimeOffset.UtcNow,
                            DeviceName = devName
                        };
                        _presenceByPeer[(conn.RemotePeer.PeerId, session.SectionPageId)] = verifiedState;
                    }
                    else
                    {
                        // Guest receiving from host: may be host's own presence OR host-relayed presence of another guest
                        var localId = GetLocalIdentity();
                        if (localId is not null && string.Equals(p.State.PeerId, localId.PeerId, StringComparison.Ordinal))
                            return;

                        var isFromHostItself = string.Equals(p.State.PeerId, conn.RemotePeer.PeerId, StringComparison.Ordinal);
                        if (isFromHostItself)
                        {
                            if (!string.IsNullOrWhiteSpace(conn.RemotePeer.KeyFingerprint) && !string.IsNullOrWhiteSpace(p.State.DeviceName))
                                _knownDeviceNamesByFingerprint[conn.RemotePeer.KeyFingerprint] = p.State.DeviceName;
                            var devName = !string.IsNullOrWhiteSpace(p.State.DeviceName)
                                ? p.State.DeviceName
                                : ResolveDeviceNameForPeer(conn.RemotePeer);

                            verifiedState = p.State with
                            {
                                PeerId = conn.RemotePeer.PeerId,
                                DisplayName = conn.RemotePeer.DisplayName,
                                DomainAccount = conn.RemotePeer.DomainAccount,
                                AccessLevel = ShareAccessLevel.Edit,
                                BaseColorHex = ColorForPeer(conn.RemotePeer.PeerId),
                                UpdatedAtUtc = DateTimeOffset.UtcNow,
                                DeviceName = devName
                            };
                        }
                        else
                        {
                            if (string.IsNullOrWhiteSpace(p.State.PeerId)) return;
                            // Explicit peer-left relay signal (CaretOffset < 0): immediately drop departed guest's avatar
                            if (p.State.CaretOffset < 0)
                            {
                                if (_presenceByPeer.TryRemove((p.State.PeerId, session.SectionPageId), out _))
                                    PresenceChanged?.Invoke(_presenceByPeer.Values.ToList());
                                return;
                            }
                            verifiedState = p.State with
                            {
                                BaseColorHex = ColorForPeer(p.State.PeerId),
                                UpdatedAtUtc = DateTimeOffset.UtcNow
                            };
                        }
                        _presenceByPeer[(verifiedState.PeerId, session.SectionPageId)] = verifiedState;
                    }

                    PresenceChanged?.Invoke(_presenceByPeer.Values.ToList());

                    // Relay presence to other guests on the same section when acting as host
                    if (session.Info.IsIncoming)
                    {
                        var relayMsg = P2PMessage.Create(P2PMessageType.PresenceUpdate, new PresenceUpdatePayload(verifiedState));
                        foreach (var (otherId, other) in _sessions)
                        {
                            if (otherId != conn.ConnectionId && other.SectionPageId == session.SectionPageId && other.Connection.IsOpen)
                                EnqueueOutbound(otherId, relayMsg);
                        }
                    }
                    break;
                }
                case P2PMessageType.SectionTreeSync:
                {
                    if (_pendingOutgoingSessions.TryGetValue(conn.ConnectionId, out var pendingReady))
                        await pendingReady.Task.ConfigureAwait(false);
                    if (!_sessions.TryGetValue(conn.ConnectionId, out var session) ||
                        !ReferenceEquals(session.Connection, conn) || !conn.IsOpen) return;
                    var tree = msg.Deserialize<SectionTreeSyncPayload>();
                    if (tree is null || !CanAcceptSectionTree(session.Info, tree.SectionPageId)) return;
                    if (tree.Pages.Any(p => LocalIsPrivatePageOrBlock?.Invoke(tree.SectionPageId, p.PageId, null) == true)) return;
                    if (!string.IsNullOrWhiteSpace(conn.RemotePeer.KeyFingerprint) && !string.IsNullOrWhiteSpace(tree.HostMachineName))
                        _knownDeviceNamesByFingerprint[conn.RemotePeer.KeyFingerprint] = tree.HostMachineName;

                    tree = tree with { AccessLevel = session.AccessLevel };
                    _remoteSections[tree.SectionPageId] = tree;
                    _remoteSectionStatuses[tree.SectionPageId] = RemoteSectionStatus.Online;
                    SeedConnectedPeerPresence(conn.RemotePeer, tree.SectionPageId, ShareAccessLevel.Edit);
                    SectionTreeReceived?.Invoke(tree);
                    StateChanged?.Invoke();
                    break;
                }
                case P2PMessageType.SectionForkRequest when LocalSectionForkProvider is not null:
                {
                    if (!_sessions.TryGetValue(conn.ConnectionId, out var session)) return;
                    var req = msg.Deserialize<SectionForkRequestPayload>();
                    if (req is null) return;
                    var allowedIds = LocalSectionTreeProvider?.Invoke(session.SectionPageId)
                        .Select(n => n.PageId)
                        .ToHashSet(StringComparer.Ordinal)
                        ?? new HashSet<string>(StringComparer.Ordinal) { session.SectionPageId };
                    SectionForkResponsePayload resp;
                    if (allowedIds.Contains(req.PageId))
                    {
                        var policyIncludeSub = !_sharedSections.TryGetValue(session.SectionPageId, out var pol) || pol.IncludeSubpages;
                        resp = LocalSectionForkProvider(req.PageId, req.IncludeSubpages && policyIncludeSub);
                    }
                    else
                    {
                        resp = new SectionForkResponsePayload(req.PageId, false, [], [], [], [], [], [], "Access denied: page outside shared section");
                    }
                    await conn.SendAsync(P2PMessage.Create(P2PMessageType.SectionForkResponse, resp, msg.CorrelationId)).ConfigureAwait(false);
                    break;
                }
                case P2PMessageType.ChunkManifestRequest when ChunkSync is not null:
                {
                    if (!_sessions.TryGetValue(conn.ConnectionId, out var session)) return;
                    var req = msg.Deserialize<ChunkManifestRequestPayload>();
                    if (req is null) return;
                    var resp = IsAssetAuthorizedForSession(session.SectionPageId, req.AssetHash)
                        ? ChunkSync.HandleManifestRequest(req)
                        : new ChunkManifestResponsePayload(req.AssetHash, false, null, null, null, null);
                    await conn.SendAsync(P2PMessage.Create(P2PMessageType.ChunkManifestResponse, resp, msg.CorrelationId)).ConfigureAwait(false);
                    break;
                }
                case P2PMessageType.ChunkDataRequest when ChunkSync is not null:
                {
                    if (!_sessions.TryGetValue(conn.ConnectionId, out var session)) return;
                    var req = msg.Deserialize<ChunkDataRequestPayload>();
                    if (req is null) return;
                    var resp = IsAssetAuthorizedForSession(session.SectionPageId, req.AssetHash)
                        ? ChunkSync.HandleChunkDataRequest(req)
                        : new ChunkDataResponsePayload(req.AssetHash, req.ChunkIndex, false, null, null);
                    await conn.SendAsync(P2PMessage.Create(P2PMessageType.ChunkDataResponse, resp, msg.CorrelationId)).ConfigureAwait(false);
                    break;
                }
                case P2PMessageType.KickRevoke:
                {
                    var kick = msg.Deserialize<KickRevokePayload>();
                    MarkIntentionalDisconnect(conn.ConnectionId);
                    string? kickedSection = null;
                    if (_sessions.TryRemove(conn.ConnectionId, out var kickedEntry) && !kickedEntry.Info.IsIncoming)
                    {
                        kickedSection = kickedEntry.SectionPageId;
                        if (_reconnectTargets.TryRemove(kickedSection, out var rt))
                        {
                            var cts = rt.LoopCts;
                            rt.LoopCts = null;
                            if (cts is not null)
                            {
                                try { cts.Cancel(); } catch { }
                                try { cts.Dispose(); } catch { }
                            }
                        }
                        _remoteSections.TryRemove(kickedSection, out _);
                        _remoteSectionStatuses[kickedSection] = RemoteSectionStatus.Offline;
                        if (!_sharedSections.ContainsKey(kickedSection))
                            Crdt.ForgetSection(kickedSection);
                    }
                    if (!string.IsNullOrEmpty(kickedSection))
                    {
                        RemovePeerPresenceIfNoLiveSession(conn.RemotePeer.PeerId, kickedSection);
                        RemoveAllSectionPresenceIfNoLiveSession(kickedSection);
                        SectionDisconnected?.Invoke(kickedSection);
                    }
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

    internal bool AllowsGuestPresence(string sectionId, string pageId) =>
        _sharedSections.ContainsKey(sectionId) && GetAllowedHostPages(sectionId).Contains(pageId);

    private HashSet<string> GetAllowedHostPages(string sectionPageId)
    {
        var includeSub = !_sharedSections.TryGetValue(sectionPageId, out var pol) || pol.IncludeSubpages;
        if (!includeSub)
            return new HashSet<string>(StringComparer.Ordinal) { sectionPageId };

        var allowed = new HashSet<string>(StringComparer.Ordinal) { sectionPageId };
        if (LocalSectionTreeProvider is not null)
        {
            try
            {
                foreach (var n in LocalSectionTreeProvider(sectionPageId))
                    allowed.Add(n.PageId);
            }
            catch { }
        }
        return allowed;
    }

    private List<CrdtOperation> FilterAndVerifyIncomingOps(ActiveSessionEntry session, IReadOnlyList<CrdtOperation> incoming)
    {
        var result = new List<CrdtOperation>(incoming.Count);
        var sectionId = session.SectionPageId;

        if (session.Info.IsIncoming)
        {
            var includeSub = !_sharedSections.TryGetValue(sectionId, out var pol) || pol.IncludeSubpages;
            var allowedPages = GetAllowedHostPages(sectionId);
            var peer = session.Connection.RemotePeer;

            foreach (var raw in incoming)
            {
                if (!string.Equals(raw.SectionPageId, sectionId, StringComparison.Ordinal))
                    continue;

                // When IncludeSubpages=false, block creating/converting subpages or databases and restrict to root page
                if (!includeSub)
                {
                    if (!string.Equals(raw.PageId, sectionId, StringComparison.Ordinal))
                        continue;
                    if ((raw.Kind == CrdtOpKind.BlockInsert || raw.Kind == CrdtOpKind.BlockTypeChange) &&
                        raw.BlockType is BlockTypes.Page or BlockTypes.Database)
                        continue;
                }
                else
                {
                    // Allow creating a new subpage under an already-allowed page
                    if (raw.Kind == CrdtOpKind.BlockInsert &&
                        raw.BlockType is BlockTypes.Page or BlockTypes.Database &&
                        allowedPages.Contains(raw.PageId) &&
                        (raw.ParentId is null || allowedPages.Contains(raw.ParentId)))
                    {
                        allowedPages.Add(raw.BlockId);
                    }

                    if (!allowedPages.Contains(raw.PageId))
                        continue;
                }

                // Prevent mutating/deleting any existing block that belongs to a private page outside allowedPages
                if (!string.IsNullOrEmpty(raw.BlockId) && !allowedPages.Contains(raw.BlockId))
                {
                    var localOwnerPage = LocalBlockPageResolver?.Invoke(raw.BlockId);
                    if (!string.IsNullOrEmpty(localOwnerPage) && !allowedPages.Contains(localOwnerPage))
                        continue;

                    var crdtBlock = Crdt.GetBlock(raw.BlockId);
                    if (crdtBlock is not null && !string.IsNullOrEmpty(crdtBlock.PageId) && !allowedPages.Contains(crdtBlock.PageId))
                        continue;
                }

                // Enforce authenticated remote peer identity on guest operations (prevents revision author spoofing)
                var verified = raw with
                {
                    AuthorId = peer.PeerId,
                    AuthorName = peer.DisplayName,
                    AuthorDomainAccount = peer.DomainAccount,
                    AuthorPublicKey = peer.PublicKeyBase64
                };
                result.Add(verified);
            }
        }
        else
        {
            // Guest receiving from host: enforce section scope and protect guest's private local pages/blocks
            foreach (var raw in incoming)
            {
                if (!string.Equals(raw.SectionPageId, sectionId, StringComparison.Ordinal))
                    continue;
                if (LocalIsPrivatePageOrBlock is not null && LocalIsPrivatePageOrBlock(sectionId, raw.PageId, raw.BlockId))
                    continue;
                result.Add(raw);
            }
        }

        return result;
    }

    private readonly ConcurrentDictionary<string, (HashSet<string> Hashes, long LoadedUtcMs)> _authorizedAssetCache = new(StringComparer.Ordinal);
    private const long AssetAuthCacheTtlMs = 5_000;

    /// <summary>Invalidates cached authorized asset hashes for a section (or all sections when null).</summary>
    public void InvalidateAuthorizedAssetCache(string? sectionPageId = null)
    {
        if (string.IsNullOrEmpty(sectionPageId)) _authorizedAssetCache.Clear();
        else _authorizedAssetCache.TryRemove(sectionPageId, out _);
    }

    private bool IsAssetAuthorizedForSession(string sectionPageId, string assetHash)
    {
        if (!P2PChunkSyncService.IsValidSha256Hex(assetHash)) return false;
        var normalized = assetHash.ToLowerInvariant();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        if (_authorizedAssetCache.TryGetValue(sectionPageId, out var cached) &&
            now - cached.LoadedUtcMs <= AssetAuthCacheTtlMs &&
            cached.Hashes.Contains(normalized))
        {
            return true;
        }

        var refreshed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (LocalSectionAssetHashesProvider is not null)
        {
            try
            {
                foreach (var h in LocalSectionAssetHashesProvider(sectionPageId))
                    refreshed.Add(h);
            }
            catch { }
        }
        else if (LocalSectionForkProvider is not null)
        {
            try
            {
                var includeSub = !_sharedSections.TryGetValue(sectionPageId, out var pol) || pol.IncludeSubpages;
                var fork = LocalSectionForkProvider(sectionPageId, includeSub);
                if (fork.Found)
                {
                    foreach (var h in fork.AssetHashes)
                        refreshed.Add(h);
                }
            }
            catch { }
        }
        var ops = Crdt.OperationLog.Where(o => o.SectionPageId == sectionPageId).ToList();
        foreach (var h in CollectReferencedAssetHashes(ops, sectionPageId))
            refreshed.Add(h);

        _authorizedAssetCache[sectionPageId] = (refreshed, now);
        return refreshed.Contains(normalized);
    }

    private void ApplyIncomingCrdtBatch(IReadOnlyList<CrdtOperation> operations)
    {
        if (operations.Count == 0) return;
        var appliedBatch = new List<CrdtOperation>(operations.Count);
        foreach (var op in operations)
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
    }

    private IReadOnlyList<string> CollectReferencedAssetHashes(IReadOnlyList<CrdtOperation> ops, string sectionPageId)
    {
        var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Scan(string? s)
        {
            if (string.IsNullOrEmpty(s)) return;
            foreach (Match m in AssetPrefixRegex().Matches(s)) hashes.Add(m.Groups[1].Value.ToLowerInvariant());
            foreach (Match m in AssetHashPropRegex().Matches(s)) hashes.Add(m.Groups[1].Value.ToLowerInvariant());
        }

        foreach (var op in ops)
        {
            Scan(op.MetaValue);
            Scan(op.PropsJson);
        }
        if (LocalSectionTreeProvider is not null)
        {
            try
            {
                foreach (var n in LocalSectionTreeProvider(sectionPageId))
                {
                    Scan(n.Cover);
                    Scan(n.Icon);
                }
            }
            catch { }
        }
        return [.. hashes];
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

        if (policy.ApprovedPeers.TryGetValue(conn.RemotePeer.KeyFingerprint, out var explicitAccess))
        {
            await AdmitIncomingPeerAsync(conn, targetSectionId, explicitAccess, correlationId).ConfigureAwait(false);
            return;
        }

        if (policy.AdmissionMode == ShareAdmissionMode.AdDomainOrGroup &&
            DomainAttestationVerifier is not null &&
            DomainAttestationVerifier(conn.RemotePeer) &&
            MatchesAdPolicy(conn.RemotePeer, policy))
        {
            await AdmitIncomingPeerAsync(conn, targetSectionId, policy.DefaultAccess, correlationId).ConfigureAwait(false);
            return;
        }

        var pending = new PendingAccessRequest(
            Guid.NewGuid().ToString("N"),
            conn.RemotePeer,
            targetSectionId,
            policy.SectionTitle,
            DateTimeOffset.UtcNow);

        lock (_pendingGate)
        {
            PurgeExpired();
            if (_pendingRequests.Count >= 64)
            {
                _ = conn.DisposeAsync();
                return;
            }
            _pendingRequests[pending.RequestId] = new PendingRequestEntry
            {
                Request = pending, Connection = conn, CorrelationId = correlationId ?? ""
            };
        }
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
        // Drop any stale previous incoming session from the same peer on the same section (e.g. phone reconnecting after VPN toggle)
        foreach (var (oldSid, oldEntry) in _sessions.ToList())
        {
            if (oldEntry.Info.IsIncoming &&
                oldEntry.SectionPageId == sectionPageId &&
                string.Equals(oldEntry.Info.Peer.KeyFingerprint, conn.RemotePeer.KeyFingerprint, StringComparison.OrdinalIgnoreCase) &&
                oldSid != conn.ConnectionId)
            {
                _sessions.TryRemove(oldSid, out _);
                MarkIntentionalDisconnect(oldSid);
                _ = Task.Run(async () => { try { await oldEntry.Connection.DisposeAsync().ConfigureAwait(false); } catch { } });
            }
        }

        try { SectionSeedProvider?.Invoke(sectionPageId); } catch { }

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
                    DeviceName,
                    access,
                    nodes))).ConfigureAwait(false);
        }

        var allowedPages = GetAllowedHostPages(sectionPageId);
        var ops = Crdt.OperationLog
            .Where(o => o.SectionPageId == sectionPageId && allowedPages.Contains(o.PageId))
            .ToList();
        if (ops.Count > 0)
        {
            await conn.SendAsync(P2PMessage.Create(
                P2PMessageType.CrdtOperations,
                new CrdtOperationsPayload(sectionPageId, ops))).ConfigureAwait(false);
        }

        SeedConnectedPeerPresence(conn.RemotePeer, sectionPageId, access);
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
        foreach (var (_, entry) in _sessions)
        {
            if (entry.SectionPageId == pageId && entry.Connection.IsOpen)
            {
                sectionPageId = entry.SectionPageId;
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

    public void SyncTextDelta(string sectionPageId, string pageId, string blockId, string oldText, string newText) =>
        SyncTextDelta(sectionPageId, pageId, blockId, Model.RichText.Plain(oldText), Model.RichText.Plain(newText));

    public void SyncTextDelta(string sectionPageId, string pageId, string blockId, Model.RichText before, Model.RichText after)
    {
        if (IsAnonymousAuthor(_author) || before.Equals(after)) return;
        var oldText = before.PlainText;
        var newText = after.PlainText;
        var oldStyles = RgaTextBuffer.Styles(before);
        var styles = RgaTextBuffer.Styles(after);

        var prefix = 0;
        var minLen = Math.Min(oldText.Length, newText.Length);
        while (prefix < minLen && oldText[prefix] == newText[prefix] && oldStyles[prefix] == styles[prefix]) prefix++;

        var oldEnd = oldText.Length;
        var newEnd = newText.Length;
        while (oldEnd > prefix && newEnd > prefix && oldText[oldEnd - 1] == newText[newEnd - 1] && oldStyles[oldEnd - 1] == styles[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }

        var delCount = oldEnd - prefix;
        if (delCount > 0)
            Crdt.CreateTextDelete(sectionPageId, pageId, blockId, prefix, delCount, _author.Id, _author.Name, _author.DomainAccount, _author.PublicKey);

        var insText = newText[prefix..newEnd];
        if (!string.IsNullOrEmpty(insText))
            Crdt.CreateTextInsert(sectionPageId, pageId, blockId, prefix, insText, _author.Id, _author.Name, _author.DomainAccount, _author.PublicKey, styles[prefix..newEnd]);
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

    /// <summary>
    /// Downloads a content-addressed SHA-256 asset (cover photo, icon, image block, file attachment) from any active
    /// peer session on <paramref name="sectionPageId"/> (works both Guest ← Host and Host ← Guest), deduplicating
    /// concurrent requests and raising <see cref="AssetDownloaded"/> once verified and stored locally.
    /// </summary>
    public Task<bool> DownloadAssetFromSectionAsync(string sectionPageId, string assetHash, CancellationToken ct = default)
    {
        if (ChunkSync is null || !P2PChunkSyncService.IsValidSha256Hex(assetHash))
            return Task.FromResult(false);

        var normalizedHash = assetHash.ToLowerInvariant();
        if (ChunkSync.HasLocalAsset(normalizedHash))
            return Task.FromResult(true);

        var inflightKey = $"{sectionPageId}:{normalizedHash}";
        return _inFlightAssetDownloads.GetOrAdd(inflightKey, _ => DownloadAssetCoreAsync(sectionPageId, normalizedHash, inflightKey, ct));
    }

    private async Task<bool> DownloadAssetCoreAsync(string sectionPageId, string normalizedHash, string inflightKey, CancellationToken ct)
    {
        try
        {
            if (ChunkSync is null) return false;
            var candidateSessions = _sessions.Values
                .Where(s => s.SectionPageId == sectionPageId && s.Connection.IsOpen)
                .OrderBy(s => s.Info.IsIncoming ? 1 : 0) // prefer host session first, then connected guests
                .ToList();

            foreach (var entry in candidateSessions)
            {
                try
                {
                    var asset = await ChunkSync.SyncAssetAsync(
                        normalizedHash,
                        async (req, token) =>
                        {
                            var resp = await entry.Connection.RequestAsync(
                                P2PMessage.Create(P2PMessageType.ChunkManifestRequest, req),
                                TimeSpan.FromSeconds(15),
                                token).ConfigureAwait(false);
                            return resp.Deserialize<ChunkManifestResponsePayload>()
                                   ?? new ChunkManifestResponsePayload(req.AssetHash, false, null, null, null, null);
                        },
                        async (req, token) =>
                        {
                            var resp = await entry.Connection.RequestAsync(
                                P2PMessage.Create(P2PMessageType.ChunkDataRequest, req),
                                TimeSpan.FromSeconds(15),
                                token).ConfigureAwait(false);
                            return resp.Deserialize<ChunkDataResponsePayload>()
                                   ?? new ChunkDataResponsePayload(req.AssetHash, req.ChunkIndex, false, null, null);
                        },
                        ct).ConfigureAwait(false);

                    if (asset is not null)
                    {
                        AssetDownloaded?.Invoke(sectionPageId, normalizedHash);
                        return true;
                    }
                }
                catch
                {
                    // Try next open peer session if this peer did not have the asset or dropped mid-transfer
                }
            }
            return false;
        }
        finally
        {
            _inFlightAssetDownloads.TryRemove(inflightKey, out _);
        }
    }

    public async Task DisconnectFromSectionAsync(string sectionPageId)
    {
        if (_reconnectTargets.TryRemove(sectionPageId, out var target))
        {
            var cts = target.LoopCts;
            target.LoopCts = null;
            if (cts is not null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }
        }
        _remoteSections.TryRemove(sectionPageId, out _);
        _remoteSectionStatuses[sectionPageId] = RemoteSectionStatus.Offline;
        var disconnectedPeers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (sid, entry) in _sessions.ToList())
        {
            if (!entry.Info.IsIncoming && entry.SectionPageId == sectionPageId)
            {
                _sessions.TryRemove(sid, out _);
                MarkIntentionalDisconnect(sid);
                disconnectedPeers.Add(entry.Info.Peer.PeerId);
                await entry.Connection.DisposeAsync().ConfigureAwait(false);
            }
        }
        foreach (var peerId in disconnectedPeers)
            RemovePeerPresenceIfNoLiveSession(peerId, sectionPageId);
        // Remove any relayed guest presence entries belonging strictly to the disconnected section
        RemoveAllSectionPresenceIfNoLiveSession(sectionPageId);
        if (!_sharedSections.ContainsKey(sectionPageId))
            Crdt.ForgetSection(sectionPageId);
        PresenceChanged?.Invoke(_presenceByPeer.Values.ToList());
        SectionDisconnected?.Invoke(sectionPageId);
        StateChanged?.Invoke();
    }

    private void OnLocalCrdtGenerated(IReadOnlyList<CrdtOperation> ops)
    {
        if (ops.Count == 0 || _sessions.IsEmpty) return;
        var sectionId = ops[0].SectionPageId;
        var msg = P2PMessage.Create(P2PMessageType.CrdtOperations, new CrdtOperationsPayload(sectionId, ops));
        foreach (var (connId, entry) in _sessions)
        {
            if (entry.SectionPageId == sectionId && entry.Connection.IsOpen)
                EnqueueOutbound(connId, msg);
        }
    }

    private void MarkIntentionalDisconnect(string connectionId)
    {
        lock (_intentionalGate) _intentionalDisconnectConnectionIds.Add(connectionId);
    }

    private bool ConsumeIntentionalDisconnect(string connectionId)
    {
        lock (_intentionalGate) return _intentionalDisconnectConnectionIds.Remove(connectionId);
    }

    private void RemovePeerPresenceIfNoLiveSession(string peerId, string sectionPageId)
    {
        if (string.IsNullOrEmpty(peerId) || string.IsNullOrEmpty(sectionPageId)) return;
        var stillConnected = _sessions.Values.Any(s =>
            string.Equals(s.Info.Peer.PeerId, peerId, StringComparison.Ordinal) &&
            string.Equals(s.SectionPageId, sectionPageId, StringComparison.Ordinal) &&
            s.Connection.IsOpen);
        if (!stillConnected && _presenceByPeer.TryRemove((peerId, sectionPageId), out _))
            PresenceChanged?.Invoke(_presenceByPeer.Values.ToList());
    }

    private void RemoveAllSectionPresenceIfNoLiveSession(string sectionPageId)
    {
        if (string.IsNullOrEmpty(sectionPageId)) return;
        var removed = false;
        foreach (var (key, _) in _presenceByPeer.ToList())
        {
            if (!string.Equals(key.SectionPageId, sectionPageId, StringComparison.Ordinal))
                continue;
            var stillConnected = _sessions.Values.Any(s =>
                string.Equals(s.SectionPageId, sectionPageId, StringComparison.Ordinal) &&
                s.Connection.IsOpen &&
                (string.Equals(s.Info.Peer.PeerId, key.PeerId, StringComparison.Ordinal) || !s.Info.IsIncoming));
            if (!stillConnected && _presenceByPeer.TryRemove(key, out _))
                removed = true;
        }
        if (removed)
            PresenceChanged?.Invoke(_presenceByPeer.Values.ToList());
    }

    private void OnConnectionDisconnected(P2PConnection conn, string? reason)
    {
        var wasIntentional = ConsumeIntentionalDisconnect(conn.ConnectionId);
        CompleteConnectionQueues(conn.ConnectionId);
        _sessions.TryRemove(conn.ConnectionId, out var removedSession);
        foreach (var (reqId, pending) in _pendingRequests.ToList())
        {
            if (pending.Connection.ConnectionId == conn.ConnectionId)
                _pendingRequests.TryRemove(reqId, out _);
        }
        if (removedSession is not null)
        {
            RemovePeerPresenceIfNoLiveSession(conn.RemotePeer.PeerId, removedSession.SectionPageId);
            if (removedSession.Info.IsIncoming)
                BroadcastPeerLeftRelay(conn.RemotePeer, removedSession.SectionPageId, excludeConnectionId: conn.ConnectionId);
            else
                RemoveAllSectionPresenceIfNoLiveSession(removedSession.SectionPageId);
        }

        // Ensure socket/stream resources are always cleaned up on unexpected drops
        _ = Task.Run(async () => { try { await conn.DisposeAsync().ConfigureAwait(false); } catch { } });

        if (!wasIntentional &&
            Volatile.Read(ref _disposed) == 0 &&
            removedSession is { Info.IsIncoming: false } outgoing &&
            _remoteSections.ContainsKey(outgoing.SectionPageId) &&
            _reconnectTargets.TryGetValue(outgoing.SectionPageId, out var target))
        {
            StartReconnectLoop(target, immediateFirstAttempt: false);
        }

        StateChanged?.Invoke();
    }

    private void StartReconnectLoop(ReconnectTarget target, bool immediateFirstAttempt)
    {
        var prevCts = target.LoopCts;
        var loopCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        target.LoopCts = loopCts;
        if (prevCts is not null)
        {
            try { prevCts.Cancel(); } catch { }
            try { prevCts.Dispose(); } catch { }
        }
        target.ExhaustedToOffline = false;
        _remoteSectionStatuses[target.SectionPageId] = RemoteSectionStatus.Reconnecting;
        StateChanged?.Invoke();

        target.LoopTask = Task.Run(() => RunReconnectLoopAsync(target, immediateFirstAttempt, loopCts));
    }

    private async Task RunReconnectLoopAsync(ReconnectTarget target, bool immediateFirstAttempt, CancellationTokenSource loopCts)
    {
        var ct = loopCts.Token;
        try
        {
            // Ask LAN peers to re-announce via mDNS in case the host's IP changed after VPN/Wi-Fi transition
            _ = RefreshDiscoveryAsync(ct);

            var delays = ReconnectBackoffDelays.Count > 0
                ? ReconnectBackoffDelays
                : [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

            if (immediateFirstAttempt)
            {
                if (await TryReconnectOnceAsync(target, ct).ConfigureAwait(false))
                    return;
            }

            foreach (var delay in delays)
            {
                if (ct.IsCancellationRequested || !_remoteSections.ContainsKey(target.SectionPageId))
                    return;

                _remoteSectionStatuses[target.SectionPageId] = RemoteSectionStatus.Reconnecting;
                StateChanged?.Invoke();

                // Wait for backoff delay OR immediate wakeup when mDNS sees the same Ed25519 fingerprint!
                var delayTask = Task.Delay(delay, ct);
                var wakeTask = target.WaitForWakeAsync(ct);
                var completed = await Task.WhenAny(delayTask, wakeTask).ConfigureAwait(false);
                if (ct.IsCancellationRequested || !_remoteSections.ContainsKey(target.SectionPageId))
                    return;

                if (await TryReconnectOnceAsync(target, ct).ConfigureAwait(false))
                    return;

                // If woken early by mDNS while host listener was still starting up, allow remaining backoff steps
                _ = completed;
            }

            // All exponential backoff attempts exhausted -> mark Offline (a future mDNS announce for the same fingerprint will revive it)
            if (!ct.IsCancellationRequested && _remoteSections.ContainsKey(target.SectionPageId))
            {
                target.ExhaustedToOffline = true;
                _remoteSectionStatuses[target.SectionPageId] = RemoteSectionStatus.Offline;
                StateChanged?.Invoke();
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled due to manual disconnect, kick, or coordinator shutdown
        }
        catch
        {
            if (!ct.IsCancellationRequested && _remoteSections.ContainsKey(target.SectionPageId))
            {
                target.ExhaustedToOffline = true;
                _remoteSectionStatuses[target.SectionPageId] = RemoteSectionStatus.Offline;
                StateChanged?.Invoke();
            }
        }
        finally
        {
            if (ReferenceEquals(target.LoopCts, loopCts))
                target.LoopCts = null;
            try { loopCts.Dispose(); } catch { }
        }
    }

    private async Task<bool> TryReconnectOnceAsync(ReconnectTarget target, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || !_remoteSections.ContainsKey(target.SectionPageId))
            return false;

        var candidates = new List<string>();
        MergeCandidateHosts(candidates, target.HostIp, target.CandidateHosts);
        if (candidates.Count == 0) return false;

        try
        {
            await ConnectToPeerCoreAsync(candidates, target.HostPort, target.SectionPageId, isReconnect: true, ct, target.HostKeyFingerprint).ConfigureAwait(false);
            Log.Info($"[P2P] Auto-reconnected section={target.SectionPageId} to [{string.Join(", ", candidates)}]:{target.HostPort}");
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // Host unshared the section or revoked our fingerprint — stop reconnecting and mark Offline
            target.ExhaustedToOffline = true;
            _remoteSectionStatuses[target.SectionPageId] = RemoteSectionStatus.Offline;
            StateChanged?.Invoke();
            try { target.LoopCts?.Cancel(); } catch { }
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Synchronizes live page/section title edits into both the host's <see cref="SharePolicy.SectionTitle"/>
    /// (and mDNS announcement) and the guest's <see cref="_remoteSections"/> sidebar tree so titles never stay frozen.
    /// </summary>
    public void UpdateSectionOrPageTitle(string pageId, string? newTitle)
    {
        if (string.IsNullOrWhiteSpace(pageId)) return;
        var title = newTitle ?? "";
        var changed = false;

        if (_sharedSections.TryGetValue(pageId, out var policy) &&
            !string.Equals(policy.SectionTitle, title, StringComparison.Ordinal))
        {
            policy.SectionTitle = title;
            changed = true;
            if (_discovery is not null) _ = _discovery.AnnounceOnceAsync(_cts.Token);
        }

        foreach (var (secId, tree) in _remoteSections.ToList())
        {
            var treeChanged = false;
            var updatedSectionTitle = tree.SectionTitle;
            if (string.Equals(secId, pageId, StringComparison.Ordinal) &&
                !string.Equals(tree.SectionTitle, title, StringComparison.Ordinal))
            {
                updatedSectionTitle = title;
                treeChanged = true;
            }

            List<RemotePageNode>? updatedPages = null;
            for (var i = 0; i < tree.Pages.Count; i++)
            {
                if (string.Equals(tree.Pages[i].PageId, pageId, StringComparison.Ordinal) &&
                    !string.Equals(tree.Pages[i].Title, title, StringComparison.Ordinal))
                {
                    updatedPages ??= [.. tree.Pages];
                    updatedPages[i] = tree.Pages[i] with { Title = title };
                    treeChanged = true;
                }
            }

            if (treeChanged)
            {
                _remoteSections[secId] = tree with
                {
                    SectionTitle = updatedSectionTitle,
                    Pages = updatedPages ?? tree.Pages
                };
                changed = true;
            }
        }

        if (changed)
            StateChanged?.Invoke();
    }

    private void BroadcastPeerLeftRelay(PeerIdentity departedPeer, string sectionPageId, string excludeConnectionId)
    {
        if (string.IsNullOrWhiteSpace(departedPeer.PeerId) || string.IsNullOrWhiteSpace(sectionPageId)) return;
        var hasOtherSession = _sessions.Values.Any(s =>
            s.Connection.IsOpen &&
            s.Connection.ConnectionId != excludeConnectionId &&
            string.Equals(s.SectionPageId, sectionPageId, StringComparison.Ordinal) &&
            string.Equals(s.Info.Peer.PeerId, departedPeer.PeerId, StringComparison.Ordinal));
        if (hasOtherSession) return;

        var leaveState = new PeerPresenceState(
            departedPeer.PeerId,
            departedPeer.DisplayName,
            departedPeer.DomainAccount,
            sectionPageId,
            BlockId: null,
            CaretOffset: -1,
            ShareAccessLevel.ReadOnly,
            ColorForPeer(departedPeer.PeerId),
            DateTimeOffset.UtcNow,
            ResolveDeviceNameForPeer(departedPeer));
        var msg = P2PMessage.Create(P2PMessageType.PresenceUpdate, new PresenceUpdatePayload(leaveState));
        foreach (var (otherId, other) in _sessions)
        {
            if (otherId != excludeConnectionId && other.SectionPageId == sectionPageId && other.Connection.IsOpen)
                EnqueueOutbound(otherId, msg);
        }
    }

    private static void MergeCandidateHosts(List<string> dest, string? primary, IReadOnlyList<string>? extra)
    {
        void Add(string? ip)
        {
            if (string.IsNullOrWhiteSpace(ip)) return;
            var trimmed = ip.Trim();
            if (trimmed == "0.0.0.0") return;
            if (!dest.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                dest.Add(trimmed);
        }
        Add(primary);
        if (extra is not null)
        {
            foreach (var ip in extra) Add(ip);
        }
    }

    private int _disposed;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _cts.Cancel();
        Crdt.LocalOperationsGenerated -= OnLocalCrdtGenerated;
        await StopHostAsync().ConfigureAwait(false);
        try { await _presenceSweepTask.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); } catch { }
        _cts.Dispose();
    }
}

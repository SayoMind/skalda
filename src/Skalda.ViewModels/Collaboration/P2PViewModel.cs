using System.Collections.ObjectModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core.Identity;
using Skalda.Core.Localization;
using Skalda.Core.P2P;
using Skalda.Core.P2P.Firewall;
using Skalda.Core.Theming;

namespace Skalda.ViewModels.Collaboration;

public sealed record PresenceBadgeItem(
    string PeerId,
    string DisplayName,
    string Initials,
    string? DomainAccount,
    string PageId,
    string? BlockId,
    int CaretOffset,
    ShareAccessLevel AccessLevel,
    string AccessLabel,
    string BackgroundHex,
    string ForegroundHex,
    string DeviceName = "",
    string BadgeLabel = "");

public sealed partial class SharedSectionItem(
    string sectionPageId,
    string title,
    ShareAdmissionMode admissionMode,
    ShareAccessLevel defaultAccess,
    string? allowedDomain,
    string? allowedGroup,
    Action<string, ShareAccessLevel> onSetAccess,
    Func<string, Task> onUnshare) : ObservableObject
{
    public string SectionPageId { get; } = sectionPageId;
    public string Title { get; } = title;
    public ShareAdmissionMode AdmissionMode { get; } = admissionMode;
    public ShareAccessLevel DefaultAccess { get; } = defaultAccess;
    public string? AllowedDomain { get; } = allowedDomain;
    public string? AllowedGroup { get; } = allowedGroup;

    public string AccessSummary => DefaultAccess == ShareAccessLevel.Edit
        ? L.T("p2p.access.edit")
        : L.T("p2p.access.readOnly");

    [RelayCommand] private void ToggleAccess() =>
        onSetAccess(SectionPageId, DefaultAccess == ShareAccessLevel.Edit ? ShareAccessLevel.ReadOnly : ShareAccessLevel.Edit);

    [RelayCommand] private Task Unshare() => onUnshare(SectionPageId);
}

public sealed partial class ActiveSessionItem(
    string sessionId,
    PeerIdentity peer,
    string sectionPageId,
    ShareAccessLevel accessLevel,
    bool isIncoming,
    Func<string, ShareAccessLevel, Task> onChangeAccess,
    Func<string, Task> onKick) : ObservableObject
{
    public string SessionId { get; } = sessionId;
    public string DisplayName { get; } = peer.DisplayName;
    public string? DomainAccount { get; } = peer.DomainAccount;
    public string SectionPageId { get; } = sectionPageId;
    public ShareAccessLevel AccessLevel { get; } = accessLevel;
    public bool IsIncoming { get; } = isIncoming;

    public string AccessLabel => AccessLevel == ShareAccessLevel.Edit
        ? L.T("p2p.access.edit")
        : L.T("p2p.access.readOnly");

    [RelayCommand] private Task ToggleAccess() =>
        onChangeAccess(SessionId, AccessLevel == ShareAccessLevel.Edit ? ShareAccessLevel.ReadOnly : ShareAccessLevel.Edit);

    [RelayCommand] private Task Kick() => onKick(SessionId);
}

public sealed partial class RemotePageItem(
    string pageId,
    string sectionPageId,
    string title,
    string? icon,
    bool isDatabase,
    Action<string, string> onOpen,
    Action<string, string> onSaveCopy) : ObservableObject
{
    public string PageId { get; } = pageId;
    public string SectionPageId { get; } = sectionPageId;
    public string Title { get; } = string.IsNullOrWhiteSpace(title) ? L.T("common.untitled") : title;
    public string DisplayIcon { get; } = !string.IsNullOrWhiteSpace(icon) && !icon.StartsWith("asset:", StringComparison.Ordinal) ? icon : (isDatabase ? "🗃️" : "📄");

    [RelayCommand] private void Open() => onOpen(SectionPageId, PageId);
    [RelayCommand] private void SaveCopy() => onSaveCopy(SectionPageId, PageId);
}

public sealed partial class RemoteSectionViewModel(
    SectionTreeSyncPayload tree,
    Action<string, string> onOpenPage,
    Action<string, string> onSaveCopy,
    Func<string, Task> onDisconnect) : ObservableObject
{
    public string SectionPageId { get; } = tree.SectionPageId;
    public string SectionTitle { get; } = string.IsNullOrWhiteSpace(tree.SectionTitle) ? L.T("common.untitled") : tree.SectionTitle;
    public string HostPeerId { get; } = tree.HostPeerId;
    public string HostDisplayName { get; } = tree.HostDisplayName;
    public string HostMachineName { get; } = tree.HostMachineName;
    public ShareAccessLevel AccessLevel { get; } = tree.AccessLevel;
    public string HostSummary => string.IsNullOrWhiteSpace(HostMachineName) ? HostDisplayName : $"{HostDisplayName} ({HostMachineName})";
    public string AccessLabel => AccessLevel == ShareAccessLevel.Edit ? L.T("p2p.access.edit") : L.T("p2p.access.readOnly");
    public string StatusLabel => Status switch
    {
        RemoteSectionStatus.Online => L.T("p2p.status.online"),
        RemoteSectionStatus.Reconnecting => L.T("p2p.status.reconnecting"),
        _ => L.T("p2p.status.offline")
    };
    public bool IsOnline => Status == RemoteSectionStatus.Online;
    public bool IsReconnecting => Status == RemoteSectionStatus.Reconnecting;
    public bool IsOffline => Status == RemoteSectionStatus.Offline;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusLabel), nameof(IsOnline), nameof(IsReconnecting), nameof(IsOffline))]
    public partial RemoteSectionStatus Status { get; set; } = RemoteSectionStatus.Online;

    public ObservableCollection<RemotePageItem> Pages { get; } = new(
        tree.Pages.Select(p => new RemotePageItem(p.PageId, tree.SectionPageId, p.Title, p.Icon, p.IsDatabase, onOpenPage, onSaveCopy)));

    [RelayCommand] private Task Disconnect() => onDisconnect(SectionPageId);
    [RelayCommand] private void SaveSectionCopy() => onSaveCopy(SectionPageId, SectionPageId);
}

public sealed partial class PendingAccessRequestItem(
    PendingAccessRequest request,
    Func<string, bool, ShareAccessLevel, Task> onResolve) : ObservableObject
{
    public string RequestId { get; } = request.RequestId;
    public string DisplayName { get; } = request.Peer.DisplayName;
    public string? DomainAccount { get; } = request.Peer.DomainAccount;
    public string GroupsSummary { get; } = request.Peer.Groups.Count > 0 ? string.Join(", ", request.Peer.Groups.Take(4)) : "";
    public string SectionTitle { get; } = request.SectionTitle;
    public string Initials { get; } = string.IsNullOrWhiteSpace(request.Peer.DisplayName)
        ? "?"
        : request.Peer.DisplayName.Trim()[..1].ToUpperInvariant();

    [RelayCommand] private Task AllowEdit() => onResolve(RequestId, true, ShareAccessLevel.Edit);
    [RelayCommand] private Task AllowReadOnly() => onResolve(RequestId, true, ShareAccessLevel.ReadOnly);
    [RelayCommand] private Task Decline() => onResolve(RequestId, false, ShareAccessLevel.ReadOnly);
}

public sealed partial class IncomingShareInviteItem(
    IncomingShareInvite invite,
    Func<string, Task> onAccept,
    Action<string> onDecline) : ObservableObject
{
    public string InviteId { get; } = invite.InviteId;
    public string DisplayName { get; } = invite.FromPeer.DisplayName;
    public string DeviceName { get; } = invite.HostDeviceName;
    public string SectionPageId { get; } = invite.SectionPageId;
    public string SectionTitle { get; } = string.IsNullOrWhiteSpace(invite.SectionTitle) ? L.T("common.untitled") : invite.SectionTitle;
    public ShareAccessLevel AccessLevel { get; } = invite.AccessLevel;
    public string AccessLabel => AccessLevel == ShareAccessLevel.Edit ? L.T("p2p.access.edit") : L.T("p2p.access.readOnly");
    public string CardHeadline => string.IsNullOrWhiteSpace(DeviceName)
        ? L.T("p2p.inviteCardTitle", DisplayName, SectionTitle)
        : L.T("p2p.inviteCardWithDevice", DisplayName, DeviceName, SectionTitle);

    [RelayCommand] private Task Accept() => onAccept(InviteId);
    [RelayCommand] private void Decline() => onDecline(InviteId);
}

public sealed partial class P2PViewModel : ObservableObject, IAsyncDisposable
{
    private readonly P2PCoordinator _coordinator;
    private readonly IWindowsFirewallCoordinator? _firewall;
    private readonly Func<string, int, Task<bool>>? _elevateFirewallAsync;
    private readonly Func<string, int, Task<FirewallElevationResult>>? _elevateFirewallDetailedAsync;
    private readonly Action<bool>? _onFirewallPromptDismissedChanged;
    private readonly string _exePath;
    private readonly Action<Action>? _dispatchUi;

    [ObservableProperty] private bool _isAuthenticated;
    [ObservableProperty] private bool _hostRunning;
    [ObservableProperty] private int _port = 47820;
    [ObservableProperty] private string _localEndpointDisplay = "";
    [ObservableProperty] private string _localEndpointsSummary = "";
    [ObservableProperty] private string _localQrPayload = "";
    [ObservableProperty] private string _directAddressInput = "";
    [ObservableProperty] private string _directSectionInput = "";
    [ObservableProperty] private string _directConnectError = "";
    [ObservableProperty] private FirewallStatus _firewallStatus = FirewallStatus.NotConfigured;
    [ObservableProperty] private string _firewallStatusText = "";
    [ObservableProperty] private string _firewallAdminSummary = "";
    [ObservableProperty] private bool _firewallActionNeeded;
    [ObservableProperty] private bool _firewallRestricted;
    [ObservableProperty] private bool _firewallPromptDismissed;
    [ObservableProperty] private bool _isVpnActive;
    [ObservableProperty] private AssetTransferProgress? _activeTransfer;

    public ObservableCollection<DiscoveredPeer> DiscoveredPeers { get; } = [];
    public ObservableCollection<SharedSectionItem> SharedSections { get; } = [];
    public ObservableCollection<RemoteSectionViewModel> RemoteSections { get; } = [];
    public ObservableCollection<ActiveSessionItem> ActiveSessions { get; } = [];
    public ObservableCollection<PendingAccessRequestItem> PendingRequests { get; } = [];
    public ObservableCollection<IncomingShareInviteItem> IncomingInvites { get; } = [];

    public bool IsAnonymousBlocked => !IsAuthenticated;
    public bool HasPendingRequests => PendingRequests.Count > 0;
    public bool HasIncomingInvites => IncomingInvites.Count > 0;
    public bool HasActiveSessions => ActiveSessions.Count > 0;
    public bool HasRemoteSections => RemoteSections.Count > 0;
    public bool HasActiveTransfer => ActiveTransfer is { IsCompleted: false };
    public bool HasActiveCollaboration => (HostRunning && (ActiveSessions.Count > 0 || SharedSections.Count > 0)) || RemoteSections.Count > 0 || HostRunning || IncomingInvites.Count > 0 || PendingRequests.Count > 0;
    public string NodeStatusSummary => HostRunning ? L.T("shell.p2pHostActive") : L.T("shell.p2pHostIdle");

    public event Action? OpenAccountSwitcherRequested;
    public event Action<string>? CopyTextRequested;
    public event Action<string, string?>? NavigateToBlockRequested;
    public event Action<string, string>? ShareNearbyRequested;
    public event Action<string, string>? OpenRemotePageRequested;
    public event Action<string>? AutoOpenReadyRequested;
    public event Action<string, string>? SaveRemoteCopyRequested;
    public event Action<string>? SectionPublished;
    public event Action<string>? InviteActionFailed;
    public event Action<ShareInviteDeclinedEvent>? ShareInviteDeclined;
    public event Action<string, bool>? FirewallFeedbackRequested;
    public event Action? FirewallConfiguredSucceeded;
    public event Action? FirewallPromptNeeded;

    private readonly HashSet<string> _pendingAutoOpenSections = new(StringComparer.Ordinal);
    private readonly object _autoOpenGate = new();
    private readonly object _uiGate = new();

    public bool ConsumePendingAutoOpenSection(string sectionPageId)
    {
        lock (_autoOpenGate)
            return _pendingAutoOpenSections.Remove(sectionPageId);
    }

    public bool IsSectionShared(string sectionPageId) => _coordinator.IsSectionShared(sectionPageId);

    public bool IsRemotePage(string pageId)
    {
        foreach (var rt in _coordinator.GetRemoteSections())
        {
            if (rt.SectionPageId == pageId || rt.Pages.Any(p => p.PageId == pageId))
                return true;
        }
        return false;
    }

    public void RequestShareNearby(string sectionPageId, string sectionTitle) =>
        ShareNearbyRequested?.Invoke(sectionPageId, sectionTitle);

    public void CopyQrLink(string payload) => CopyTextRequested?.Invoke(payload);

    public string BuildQrPayload(string sectionPageId, string? sectionTitle = null)
    {
        var ip = P2PNetworkInterfaceHelper.GetPrimaryLanIp();
        var fp = _coordinator.GetLocalIdentity()?.KeyFingerprint ?? "";
        var activePort = _coordinator.BoundPort > 0 ? _coordinator.BoundPort : Port;
        return P2PQrPayload.BuildUri(ip, activePort, fp, sectionPageId, sectionTitle);
    }

    public P2PViewModel(
        P2PCoordinator coordinator,
        IWindowsFirewallCoordinator? firewall = null,
        Func<string, int, Task<bool>>? elevateFirewallAsync = null,
        string? exePath = null,
        Action<Action>? dispatchUi = null,
        Func<string, int, Task<FirewallElevationResult>>? elevateFirewallDetailedAsync = null,
        bool initialFirewallPromptDismissed = false,
        Action<bool>? onFirewallPromptDismissedChanged = null)
    {
        _coordinator = coordinator;
        _firewall = firewall;
        _elevateFirewallAsync = elevateFirewallAsync;
        _elevateFirewallDetailedAsync = elevateFirewallDetailedAsync;
        _onFirewallPromptDismissedChanged = onFirewallPromptDismissedChanged;
        _firewallPromptDismissed = initialFirewallPromptDismissed;
        _exePath = exePath ?? Environment.ProcessPath ?? "Skalda.exe";
        _dispatchUi = dispatchUi;

        _coordinator.StateChanged += () => RunUi(RefreshFromCoordinator);
        _coordinator.NetworkChanged += () => RunUi(RefreshFromCoordinator);
        _coordinator.DiscoveredPeersChanged += peers => RunUi(() =>
        {
            DiscoveredPeers.Clear();
            foreach (var p in peers) DiscoveredPeers.Add(p);
        });
        _coordinator.AccessRequested += _ => RunUi(RefreshFromCoordinator);
        _coordinator.ShareInviteReceived += _ => RunUi(RefreshFromCoordinator);
        _coordinator.ShareInviteDeclined += evt => RunUi(() =>
        {
            RefreshFromCoordinator();
            ShareInviteDeclined?.Invoke(evt);
        });
        _coordinator.SectionTreeReceived += _ => RunUi(RefreshFromCoordinator);
        _coordinator.SectionDisconnected += _ => RunUi(RefreshFromCoordinator);

        if (_coordinator.ChunkSync is { } cs)
            cs.ProgressChanged += prog => RunUi(() =>
            {
                ActiveTransfer = prog;
                OnPropertyChanged(nameof(HasActiveTransfer));
            });

        FirewallAdminSummary = $"Skalda TCP {Port} ({_exePath})";
        FirewallActionNeeded = true;
        FirewallStatusText = L.T("p2p.fw.notConfigured");
        RefreshFromCoordinator();
    }

    public P2PCoordinator Coordinator => _coordinator;

    partial void OnIsAuthenticatedChanged(bool value) => OnPropertyChanged(nameof(IsAnonymousBlocked));

    public void SetAuthor(AuthorInfo author, IReadOnlyList<string>? groups = null)
    {
        _coordinator.SetAuthor(author, groups);
        RefreshFromCoordinator();
    }

    public void StartHost(int port, bool discoverable = true)
    {
        Port = port;
        _coordinator.StartHost(port, discoverable);
        RefreshFirewallStatus();
        RefreshFromCoordinator();
        if (FirewallActionNeeded && !FirewallPromptDismissed)
            FirewallPromptNeeded?.Invoke();
    }

    /// <summary>
    /// Auto-Ready: whenever an authenticated user opens Share or Nearby P2P, automatically ensures the local
    /// P2P host and mDNS discovery are running and triggers an immediate LAN peer scan.
    /// </summary>
    public void EnsureAutoReady()
    {
        if (!IsAuthenticated) return;
        if (!_coordinator.IsRunning)
        {
            try { StartHost(Port > 0 ? Port : 47820, discoverable: true); }
            catch
            {
                try { StartHost(0, discoverable: true); }
                catch { /* Keep UI responsive if network stack is unavailable */ }
            }
        }
        else
        {
            RefreshFirewallStatus();
            RefreshFromCoordinator();
        }
        _ = _coordinator.RefreshDiscoveryAsync();
    }

    /// <summary>1-click invite to a discovered nearby peer (PC or Android phone) without IP/port/Section ID.</summary>
    public async Task<(bool Success, string? Error)> SendShareInviteToPeerAsync(
        DiscoveredPeer peer,
        string sectionPageId,
        string sectionTitle,
        ShareAccessLevel accessLevel,
        bool includeSubpages = true)
    {
        if (IsAnonymousBlocked)
            return (false, L.T("p2p.err.signInRequired"));
        try
        {
            EnsureAutoReady();
            SectionPublished?.Invoke(sectionPageId);
            await _coordinator.SendShareInviteToPeerAsync(
                peer.Host,
                peer.Port,
                sectionPageId,
                sectionTitle,
                accessLevel,
                includeSubpages: includeSubpages,
                expectedPeerFingerprint: peer.KeyFingerprint,
                targetCandidateHosts: peer.CandidateHosts).ConfigureAwait(false);
            RunUi(RefreshFromCoordinator);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, FormatHumanConnectError(ex, peer.Host, peer.Port));
        }
    }

    /// <summary>1-click connect to a nearby peer's shared page (or active shared section when sectionPageId is empty).</summary>
    public Task<(bool Success, string? Error)> ConnectToPeerSectionAsync(string host, int port, string sectionPageId = "") =>
        ConnectToPeerSectionAsync([host], port, sectionPageId);

    public async Task<(bool Success, string? Error)> ConnectToPeerSectionAsync(IReadOnlyList<string> candidateHosts, int port, string sectionPageId = "")
    {
        if (IsAnonymousBlocked)
            return (false, L.T("p2p.err.signInRequired"));
        var primaryHost = candidateHosts.FirstOrDefault(h => !string.IsNullOrWhiteSpace(h)) ?? "";
        if (!string.IsNullOrWhiteSpace(sectionPageId))
        {
            lock (_autoOpenGate) _pendingAutoOpenSections.Add(sectionPageId);
        }
        try
        {
            var session = await _coordinator.ConnectToPeerAsync(candidateHosts, port, sectionPageId).ConfigureAwait(false);
            lock (_autoOpenGate) _pendingAutoOpenSections.Add(session.SectionPageId);
            RunUi(() =>
            {
                RefreshFromCoordinator();
                AutoOpenReadyRequested?.Invoke(session.SectionPageId);
            });
            return (true, null);
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrWhiteSpace(sectionPageId))
            {
                lock (_autoOpenGate) _pendingAutoOpenSections.Remove(sectionPageId);
            }
            var err = FormatHumanConnectError(ex, primaryHost, port);
            RunUi(() => DirectConnectError = err);
            return (false, err);
        }
    }

    public async Task AcceptShareInviteAsync(string inviteId)
    {
        var invSnapshot = _coordinator.GetIncomingInvites().FirstOrDefault(i => i.InviteId == inviteId);
        if (!string.IsNullOrWhiteSpace(invSnapshot?.SectionPageId))
        {
            lock (_autoOpenGate) _pendingAutoOpenSections.Add(invSnapshot.SectionPageId);
        }
        try
        {
            EnsureAutoReady();
            var session = await _coordinator.AcceptShareInviteAsync(inviteId).ConfigureAwait(false);
            lock (_autoOpenGate) _pendingAutoOpenSections.Add(session.SectionPageId);
            RunUi(() =>
            {
                DirectConnectError = "";
                RefreshFromCoordinator();
                AutoOpenReadyRequested?.Invoke(session.SectionPageId);
            });
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrWhiteSpace(invSnapshot?.SectionPageId))
            {
                lock (_autoOpenGate) _pendingAutoOpenSections.Remove(invSnapshot.SectionPageId);
            }
            var err = FormatHumanConnectError(ex, invSnapshot?.HostIp ?? "", invSnapshot?.HostPort ?? Port);
            RunUi(() =>
            {
                DirectConnectError = err;
                InviteActionFailed?.Invoke(err);
            });
        }
    }

    public string FormatHumanConnectError(Exception ex, string host, int port)
    {
        var vpn = P2PNetworkInterfaceHelper.IsVpnActive();
        var fwHint = FirewallStatus is FirewallStatus.Blocked or FirewallStatus.NotConfigured
            ? $" ({L.T("p2p.fw.title")}: TCP {port})"
            : "";

        if (ex is System.Security.Authentication.AuthenticationException authEx)
            return L.T("p2p.err.handshakeFailed", string.IsNullOrWhiteSpace(host) ? "peer" : $"{host}:{port}", authEx.Message);

        if (ex is TimeoutException or OperationCanceledException)
            return (vpn
                ? L.T("p2p.err.unreachableVpn", host, port)
                : L.T("p2p.err.unreachableLan", host, port)) + fwHint;

        var sockEx = ex as SocketException ?? ex.InnerException as SocketException;
        if (sockEx is not null)
        {
            if (sockEx.SocketErrorCode == SocketError.ConnectionRefused)
                return L.T("p2p.err.connectionRefused", host, port) + fwHint;

            if (sockEx.SocketErrorCode is SocketError.TimedOut
                or SocketError.HostUnreachable
                or SocketError.NetworkUnreachable
                or SocketError.HostNotFound
                or SocketError.ConnectionAborted
                or SocketError.ConnectionReset)
            {
                return (vpn
                    ? L.T("p2p.err.unreachableVpn", host, port)
                    : L.T("p2p.err.unreachableLan", host, port)) + fwHint;
            }
        }

        return L.T("p2p.err.connectFailed", ex.Message);
    }

    public void DeclineShareInvite(string inviteId) => _coordinator.DeclineShareInvite(inviteId);
    public Task DeclineShareInviteAsync(string inviteId) => _coordinator.DeclineShareInviteAsync(inviteId);
    public bool IsPendingRequestActive(string requestId) => _coordinator.IsPendingRequestActive(requestId);

    public async Task StopHostAsync()
    {
        await _coordinator.StopHostAsync().ConfigureAwait(false);
        RunUi(RefreshFromCoordinator);
    }

    public void RefreshFirewallStatus()
    {
        if (_firewall is null)
        {
            FirewallStatus = FirewallStatus.NotConfigured;
            FirewallAdminSummary = $"Skalda TCP {Port} ({_exePath})";
            FirewallActionNeeded = true;
            FirewallRestricted = false;
            FirewallStatusText = L.T("p2p.fw.notConfigured");
            return;
        }
        var res = _firewall.CheckStatus(_exePath, Port);
        FirewallStatus = res.Status;
        FirewallAdminSummary = res.AdminParametersSummary;
        FirewallActionNeeded = FirewallPolicy.NeedsConfiguration(res.Status);
        FirewallRestricted = res.Status == FirewallStatus.RestrictedByPolicy;
        FirewallStatusText = FormatFirewallStatus(res.Status);
    }

    public void RelocalizeFirewallStatus() => FirewallStatusText = FormatFirewallStatus(FirewallStatus);

    private static string FormatFirewallStatus(FirewallStatus status) => status switch
    {
        FirewallStatus.Allowed => L.T("p2p.fw.allowed"),
        FirewallStatus.NotConfigured => L.T("p2p.fw.notConfigured"),
        FirewallStatus.Blocked => L.T("p2p.fw.blocked"),
        FirewallStatus.PublicNetworkWarning => L.T("p2p.fw.publicWarning"),
        FirewallStatus.RestrictedByPolicy => L.T("p2p.fw.restricted"),
        _ => L.T("p2p.fw.notConfigured")
    };

    [RelayCommand]
    private async Task AllowFirewallAccessAsync()
    {
        if (_firewall is null) return;
        var direct = await Task.Run(() => _firewall.TryConfigureRules(_exePath, Port)).ConfigureAwait(false);
        if (!direct.Success)
        {
            FirewallElevationResult elev;
            if (_elevateFirewallDetailedAsync is not null)
            {
                elev = await _elevateFirewallDetailedAsync(_exePath, Port).ConfigureAwait(false);
            }
            else if (_elevateFirewallAsync is not null)
            {
                var ok = await _elevateFirewallAsync(_exePath, Port).ConfigureAwait(false);
                elev = new FirewallElevationResult(ok);
            }
            else
            {
                elev = new FirewallElevationResult(false, ErrorMessage: direct.ErrorMessage);
            }

            if (elev.UserCancelled)
            {
                RunUi(() =>
                {
                    RefreshFirewallStatus();
                    FirewallFeedbackRequested?.Invoke(L.T("p2p.fw.uacCancelled"), true);
                });
                return;
            }
            if (!elev.Success)
            {
                RunUi(() =>
                {
                    RefreshFirewallStatus();
                    FirewallFeedbackRequested?.Invoke(L.T("p2p.fw.allowFailed"), false);
                });
                return;
            }
        }

        RunUi(() =>
        {
            RefreshFirewallStatus();
            if (!FirewallActionNeeded || FirewallStatus is FirewallStatus.Allowed or FirewallStatus.PublicNetworkWarning)
            {
                FirewallConfiguredSucceeded?.Invoke();
                FirewallFeedbackRequested?.Invoke(L.T("p2p.fw.allowSuccess"), true);
            }
            else
            {
                FirewallFeedbackRequested?.Invoke(L.T("p2p.fw.allowFailed"), false);
            }
        });
    }

    [RelayCommand]
    private void CopyAdminParameters()
    {
        if (string.IsNullOrEmpty(FirewallAdminSummary)) RefreshFirewallStatus();
        CopyTextRequested?.Invoke(FirewallAdminSummary);
    }

    [RelayCommand]
    private void DismissFirewallPrompt()
    {
        FirewallPromptDismissed = true;
        _onFirewallPromptDismissedChanged?.Invoke(true);
    }

    [RelayCommand]
    private void OpenAccountSwitcher() => OpenAccountSwitcherRequested?.Invoke();

    [RelayCommand]
    private void CopyLocalEndpoint()
    {
        if (!string.IsNullOrWhiteSpace(LocalEndpointDisplay))
            CopyTextRequested?.Invoke(LocalEndpointDisplay);
    }

    [RelayCommand]
    private async Task ConnectDirectAsync()
    {
        DirectConnectError = "";
        if (IsAnonymousBlocked)
        {
            DirectConnectError = L.T("p2p.err.signInRequired");
            return;
        }
        string host;
        int targetPort;
        string section;
        if (P2PQrPayload.TryParseUri(DirectAddressInput, out var qr) && qr is not null)
        {
            host = qr.Host;
            targetPort = qr.Port;
            section = !string.IsNullOrWhiteSpace(qr.SectionPageId)
                ? qr.SectionPageId!
                : DirectSectionInput.Trim();
        }
        else if (!TryParseHostPort(DirectAddressInput, out host, out targetPort))
        {
            DirectConnectError = L.T("p2p.err.invalidAddress");
            return;
        }
        else
        {
            section = DirectSectionInput.Trim();
        }
        try
        {
            var session = await _coordinator.ConnectToPeerAsync(host, targetPort, section, expectedPeerFingerprint: qr?.Fingerprint).ConfigureAwait(false);
            lock (_autoOpenGate) _pendingAutoOpenSections.Add(session.SectionPageId);
            RunUi(() =>
            {
                DirectConnectError = "";
                RefreshFromCoordinator();
                if (RemoteSections.Any(r => r.SectionPageId == session.SectionPageId) && ConsumePendingAutoOpenSection(session.SectionPageId))
                    OpenRemotePageRequested?.Invoke(session.SectionPageId, session.SectionPageId);
            });
        }
        catch (Exception ex)
        {
            RunUi(() => DirectConnectError = FormatHumanConnectError(ex, host, targetPort));
        }
    }

    public static bool TryParseHostPort(string input, out string host, out int port)
    {
        host = "";
        port = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var trimmed = input.Trim();
        var colon = trimmed.LastIndexOf(':');
        if (colon <= 0 || colon == trimmed.Length - 1) return false;
        var address = trimmed[..colon];
        if (address.Any(char.IsWhiteSpace)) return false;
        if (address.StartsWith('[') && address.EndsWith(']'))
        {
            address = address[1..^1];
            if (!System.Net.IPAddress.TryParse(address, out var ip) ||
                ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6) return false;
        }
        else if (Uri.CheckHostName(address) is not (UriHostNameType.Dns or UriHostNameType.IPv4)
            || (address.All(ch => char.IsAsciiDigit(ch) || ch == '.') &&
                (address.Split('.').Length != 4 || address.Split('.').Any(part => !byte.TryParse(part, out _))))) return false;

        if (!int.TryParse(trimmed.AsSpan(colon + 1), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed is < 1 or > 65535) return false;
        host = address;
        port = parsed;
        return true;
    }

    public void ShareSection(
        string sectionPageId,
        string sectionTitle,
        ShareAdmissionMode mode,
        ShareAccessLevel defaultAccess,
        string? allowedDomain,
        string? allowedGroup,
        bool includeSubpages = true)
    {
        var existing = _coordinator.GetSharedSections().FirstOrDefault(s => s.SectionPageId == sectionPageId);
        var approved = existing is not null
            ? new Dictionary<string, ShareAccessLevel>(existing.ApprovedPeers, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, ShareAccessLevel>(StringComparer.OrdinalIgnoreCase);
        _coordinator.ShareSection(new SharePolicy
        {
            SectionPageId = sectionPageId,
            SectionTitle = sectionTitle,
            AdmissionMode = mode,
            DefaultAccess = defaultAccess,
            AllowedDomain = allowedDomain,
            AllowedGroup = allowedGroup,
            ApprovedPeers = new(approved, StringComparer.OrdinalIgnoreCase),
            IncludeSubpages = includeSubpages
        });
        SectionPublished?.Invoke(sectionPageId);
        if (!_coordinator.IsRunning)
            StartHost(Port);
        RefreshFirewallStatus();
        RefreshFromCoordinator();
    }

    /// <summary>
    /// Builds WCAG AA (>= 4.5:1) contrast-safe Presence badges for a page using <see cref="AdaptiveContrastEngine"/>.
    /// Guarantees rich, legible pill colors (never washed-out pale lilac) with >= 3.0:1 pill-vs-sheet and >= 4.8:1 text-vs-pill.
    /// </summary>
    public IReadOnlyList<PresenceBadgeItem> GetPresenceBadges(string pageId, Rgb surfaceBackground)
    {
        var list = _coordinator.GetPresenceForPage(pageId);
        var result = new List<PresenceBadgeItem>(list.Count);
        foreach (var p in list)
        {
            var rawAccent = Rgb.TryParse(p.BaseColorHex, out var rgb) ? rgb : new Rgb(179, 67, 78);
            var (adaptedBg, fg) = ComputeReadableBadgeColors(rawAccent, surfaceBackground);
            var initials = string.IsNullOrWhiteSpace(p.DisplayName) ? "?" : p.DisplayName.Trim()[..1].ToUpperInvariant();
            var accessLabel = p.AccessLevel == ShareAccessLevel.Edit ? L.T("p2p.access.edit") : L.T("p2p.access.readOnly");
            var devName = p.DeviceName ?? "";
            var badgeLabel = string.IsNullOrWhiteSpace(devName) ? p.DisplayName : $"{p.DisplayName} · {devName}";
            result.Add(new PresenceBadgeItem(
                p.PeerId,
                p.DisplayName,
                initials,
                p.DomainAccount,
                p.PageId,
                p.BlockId,
                p.CaretOffset,
                p.AccessLevel,
                accessLabel,
                adaptedBg.Hex,
                fg.Hex,
                devName,
                badgeLabel));
        }
        return result;
    }

    public static (Rgb Background, Rgb Foreground) ComputeReadableBadgeColors(Rgb seed, Rgb surfaceBackground)
    {
        var lch = ColorSpace.ToOklch(seed);
        var sheetDark = Wcag.RelativeLuminance(surfaceBackground) < 0.25;
        // Pick a rich, readable pill lightness: deep saturated pill with crisp warm-white ink on Light sheets,
        // or vivid medium-deep pill with high-contrast ink on Dark sheets (strictly >= 4.8:1 text & >= 3.0:1 pill vs sheet).
        var lightInk = new Rgb(0xFA, 0xF7, 0xF1);
        var darkInk = new Rgb(0x1A, 0x14, 0x12);
        var startL = sheetDark ? Math.Clamp(lch.L, 0.56, 0.68) : Math.Clamp(lch.L, 0.42, 0.52);
        var chroma = Math.Clamp(lch.C, 0.085, 0.145);

        Rgb bestBg = AdaptiveContrastEngine.AdaptAccentForContrast(seed, surfaceBackground, AdaptiveContrastEngine.UiRatio);
        Rgb bestFg = AdaptiveContrastEngine.SelectBestInk([bestBg], 4.8);
        double bestScore = Math.Min(Wcag.Contrast(bestFg, bestBg), Wcag.Contrast(bestBg, surfaceBackground) * 1.5);

        for (var step = 0; step <= 24; step++)
        {
            foreach (var dir in new[] { -1.0, 1.0 })
            {
                var candL = Math.Clamp(startL + dir * step * 0.02, 0.22, 0.82);
                var candBg = ColorSpace.ToRgb(new Oklch(candL, chroma, lch.H));
                var vsSheet = Wcag.Contrast(candBg, surfaceBackground);
                if (vsSheet < 3.0) continue;
                var cLight = Wcag.Contrast(lightInk, candBg);
                var cDark = Wcag.Contrast(darkInk, candBg);
                var candFg = cLight >= cDark ? lightInk : darkInk;
                var vsInk = Math.Max(cLight, cDark);
                if (vsInk >= 4.8)
                    return (candBg, candFg);
                var score = Math.Min(vsInk, vsSheet * 1.5);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestBg = candBg;
                    bestFg = candFg;
                }
            }
        }
        return (bestBg, bestFg);
    }

    public void JumpToPeerBlock(PresenceBadgeItem badge) =>
        NavigateToBlockRequested?.Invoke(badge.PageId, badge.BlockId);

    private void RefreshFromCoordinator()
    {
        lock (_uiGate)
        {
            RefreshFromCoordinatorCore();
        }
    }

    private void RefreshFromCoordinatorCore()
    {
        IsAuthenticated = _coordinator.IsAuthenticatedProfile;
        HostRunning = _coordinator.IsRunning;
        if (_coordinator.BoundPort > 0) Port = _coordinator.BoundPort;
        var snapshot = P2PNetworkInterfaceHelper.GetNetworkSnapshot();
        var endpoints = snapshot.Endpoints;
        IsVpnActive = snapshot.IsVpnActive;
        LocalEndpointDisplay = HostRunning ? $"{snapshot.PrimaryIp}:{Port}" : "";
        LocalEndpointsSummary = HostRunning
            ? string.Join(" • ", endpoints.Select(e => $"{e.Kind}: {e.Ip}:{Port}"))
            : "";
        LocalQrPayload = HostRunning && _coordinator.GetLocalIdentity() is { } id
            ? P2PQrPayload.BuildUri(snapshot.PrimaryIp, Port, id.KeyFingerprint, SharedSections.FirstOrDefault()?.SectionPageId)
            : "";

        SharedSections.Clear();
        foreach (var s in _coordinator.GetSharedSections())
        {
            SharedSections.Add(new SharedSectionItem(
                s.SectionPageId,
                s.SectionTitle,
                s.AdmissionMode,
                s.DefaultAccess,
                s.AllowedDomain,
                s.AllowedGroup,
                (id, access) =>
                {
                    s.DefaultAccess = access;
                    _coordinator.ShareSection(s);
                },
                id => _coordinator.UnshareSectionAsync(id)));
        }

        ActiveSessions.Clear();
        foreach (var sess in _coordinator.GetActiveSessions())
        {
            ActiveSessions.Add(new ActiveSessionItem(
                sess.SessionId,
                sess.Peer,
                sess.SectionPageId,
                sess.AccessLevel,
                sess.IsIncoming,
                (id, access) => _coordinator.UpdatePeerAccessAsync(id, access),
                id => _coordinator.KickPeerAsync(id)));
        }

        PendingRequests.Clear();
        foreach (var req in _coordinator.GetPendingRequests())
        {
            PendingRequests.Add(new PendingAccessRequestItem(
                req,
                (id, grant, access) => _coordinator.ResolvePendingRequestAsync(id, grant, access)));
        }
        IncomingInvites.Clear();
        foreach (var inv in _coordinator.GetIncomingInvites())
        {
            IncomingInvites.Add(new IncomingShareInviteItem(
                inv,
                AcceptShareInviteAsync,
                DeclineShareInvite));
        }
        OnPropertyChanged(nameof(HasPendingRequests));
        OnPropertyChanged(nameof(HasIncomingInvites));
        OnPropertyChanged(nameof(HasActiveSessions));

        RemoteSections.Clear();
        foreach (var rt in _coordinator.GetRemoteSections())
        {
            var vm = new RemoteSectionViewModel(
                rt,
                (secId, pageId) => OpenRemotePageRequested?.Invoke(secId, pageId),
                (secId, pageId) => SaveRemoteCopyRequested?.Invoke(secId, pageId),
                secId => _coordinator.DisconnectFromSectionAsync(secId))
            {
                Status = _coordinator.GetRemoteSectionStatus(rt.SectionPageId)
            };
            RemoteSections.Add(vm);
        }
        OnPropertyChanged(nameof(HasRemoteSections));
        OnPropertyChanged(nameof(HasActiveCollaboration));
        OnPropertyChanged(nameof(NodeStatusSummary));
    }

    public (bool IsRemote, string SectionId, string HostDisplay, ShareAccessLevel AccessLevel, RemoteSectionStatus Status)? GetRemoteInfoForPage(string pageId)
    {
        lock (_uiGate)
        {
            foreach (var sec in RemoteSections)
            {
                if (sec.SectionPageId == pageId || sec.Pages.Any(p => p.PageId == pageId))
                    return (true, sec.SectionPageId, sec.HostSummary, sec.AccessLevel, sec.Status);
            }
            return null;
        }
    }

    public void RequestSaveRemoteCopy(string sectionId, string pageId) =>
        SaveRemoteCopyRequested?.Invoke(sectionId, pageId);

    private static string GetLocalLanIp() => P2PNetworkInterfaceHelper.GetPrimaryLanIp();

    private void RunUi(Action action)
    {
        if (_dispatchUi is not null) _dispatchUi(() => { lock (_uiGate) action(); });
        else { lock (_uiGate) action(); }
    }

    public ValueTask DisposeAsync() => _coordinator.DisposeAsync();
}

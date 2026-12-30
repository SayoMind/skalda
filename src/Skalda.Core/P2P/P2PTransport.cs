using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Skalda.Core.Diagnostics;
using Skalda.Core.Identity;

namespace Skalda.Core.P2P;

public sealed class P2PConnection : IAsyncDisposable
{
    public const int MaxMessageBytes = 8 * 1024 * 1024;
    public static readonly TimeSpan DefaultPingInterval = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan DefaultPongTimeout = TimeSpan.FromSeconds(11);

    private readonly WebSocket _socket;
    private readonly Stream _underlyingStream;
    private readonly TcpClient? _tcpClient;
    private readonly TimeSpan _pingInterval;
    private readonly TimeSpan _pongTimeout;
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly ConcurrentDictionary<string, (TaskCompletionSource<P2PMessage> Tcs, long StartedUtcMs)> _pendingRpc = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _cts = new();
    private Task? _receiveLoop;
    private Task? _watchdogLoop;
    private long _lastInboundUtcMs;
    private int _disposed;
    private int _disconnectedRaised;

    public string ConnectionId { get; } = Guid.NewGuid().ToString("N");
    public PeerIdentity RemotePeer { get; }
    public bool IsIncoming { get; }
    public string? NegotiatedSni { get; }
    public bool IsOpen => Volatile.Read(ref _disposed) == 0 && _socket.State == WebSocketState.Open && !_cts.IsCancellationRequested;

    public event Action<P2PConnection, P2PMessage>? MessageReceived;
    public event Action<P2PConnection, string?>? Disconnected;

    internal P2PConnection(
        WebSocket socket,
        Stream underlyingStream,
        PeerIdentity remotePeer,
        bool isIncoming,
        TcpClient? tcpClient = null,
        TimeSpan? pingInterval = null,
        TimeSpan? pongTimeout = null,
        string? negotiatedSni = null)
    {
        _socket = socket;
        _underlyingStream = underlyingStream;
        _tcpClient = tcpClient;
        _pingInterval = pingInterval ?? DefaultPingInterval;
        _pongTimeout = pongTimeout ?? DefaultPongTimeout;
        _lastInboundUtcMs = Environment.TickCount64;
        RemotePeer = remotePeer;
        IsIncoming = isIncoming;
        NegotiatedSni = negotiatedSni;
    }

    internal void TouchInboundActivity() =>
        Volatile.Write(ref _lastInboundUtcMs, Environment.TickCount64);

    internal void StartReceiveLoop()
    {
        TouchInboundActivity();
        _receiveLoop = Task.Run(() => ReceiveLoopAsync(_cts.Token));
        _watchdogLoop = Task.Run(() => HeartbeatWatchdogLoopAsync(_cts.Token));
    }

    /// <summary>
    /// Force-aborts the underlying socket immediately without sending a WebSocket Close frame
    /// (used both when heartbeat Pong timeout expires and in tests simulating a silent VPN/NAT drop).
    /// </summary>
    public void ForceAbort(string reason = "Heartbeat timeout")
    {
        try { _cts.Cancel(); } catch { /* ignore */ }
        try { _socket.Abort(); } catch { /* ignore */ }
        try { _tcpClient?.Client?.Close(0); } catch { /* ignore */ }
        try { _tcpClient?.Dispose(); } catch { /* ignore */ }
        RaiseDisconnectedOnce(reason);
    }

    private void RaiseDisconnectedOnce(string? reason)
    {
        if (Interlocked.Exchange(ref _disconnectedRaised, 1) != 0) return;
        Log.Info($"[P2P] Disconnected peer={RemotePeer.DisplayName} ({RemotePeer.Host}:{RemotePeer.Port}) fp={RemotePeer.KeyFingerprint} reason={reason ?? "closed"}");
        foreach (var (_, pending) in _pendingRpc)
            pending.Tcs.TrySetCanceled();
        _pendingRpc.Clear();
        Disconnected?.Invoke(this, reason);
    }

    private async Task HeartbeatWatchdogLoopAsync(CancellationToken ct)
    {
        // ManagedWebSocket sends RFC 6455 Ping every _pingInterval and aborts after _pongTimeout without Pong.
        // Note: ManagedWebSocket consumes Ping/Pong frames internally without waking ReceiveAsync, so _lastInboundUtcMs
        // does not advance while an idle connection is healthy. We therefore check:
        // (1) _socket.State transitioning to Aborted/Closed on RFC 6455 Pong timeout, and
        // (2) whether the OLDEST in-flight RPC has stalled past 2x (_pongTimeout + _pingInterval) with no inbound traffic.
        var checkPeriod = TimeSpan.FromMilliseconds(Math.Clamp(_pingInterval.TotalMilliseconds / 2.0, 100, 1500));
        var hardTimeoutMs = (long)Math.Max(600, (_pongTimeout + _pingInterval).TotalMilliseconds);
        try
        {
            while (!ct.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                await Task.Delay(checkPeriod, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || _socket.State != WebSocketState.Open) break;

                // KeepAliveTimeout inside ManagedWebSocket handles Pong frames directly; if _socket transitioned
                // to Aborted/Closed on Pong timeout, break and notify immediately.
                if (_socket.State is WebSocketState.Aborted or WebSocketState.Closed)
                {
                    ForceAbort("Heartbeat Pong timeout");
                    break;
                }

                // Only abort on stalled RPC when an actual in-flight RPC has been waiting longer than hardTimeoutMs * 2
                // without any inbound traffic (never kill an idle healthy connection on its first fresh RPC!).
                if (!_pendingRpc.IsEmpty)
                {
                    var now = Environment.TickCount64;
                    var oldestRpcStart = long.MaxValue;
                    foreach (var (_, pending) in _pendingRpc)
                    {
                        if (pending.StartedUtcMs < oldestRpcStart)
                            oldestRpcStart = pending.StartedUtcMs;
                    }
                    var oldestRpcAgeMs = oldestRpcStart < long.MaxValue ? now - oldestRpcStart : 0;
                    var idleMs = now - Volatile.Read(ref _lastInboundUtcMs);
                    if (oldestRpcAgeMs > hardTimeoutMs * 2 && idleMs > hardTimeoutMs * 2)
                    {
                        ForceAbort("RPC / Heartbeat timeout");
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
        catch
        {
            // Ignore watchdog exit errors
        }
    }

    public async Task SendAsync(P2PMessage message, CancellationToken ct = default)
    {
        if (!IsOpen) return;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, P2PMessage.JsonOptions);
        if (bytes.Length > MaxMessageBytes)
            throw new InvalidOperationException($"P2P message exceeds maximum size ({bytes.Length} bytes).");

        using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
        sendCts.CancelAfter(_pongTimeout);

        await _sendGate.WaitAsync(sendCts.Token).ConfigureAwait(false);
        try
        {
            if (_socket.State == WebSocketState.Open)
                await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, sendCts.Token).ConfigureAwait(false);
        }
        catch (Exception) when (!ct.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
        {
            ForceAbort("Send failed on broken connection");
            throw;
        }
        finally
        {
            _sendGate.Release();
        }
    }

    public async Task<P2PMessage> RequestAsync(P2PMessage request, TimeSpan timeout, CancellationToken ct = default)
    {
        if (!IsOpen)
            throw new IOException("P2P connection is closed.");

        var corr = string.IsNullOrEmpty(request.CorrelationId) ? Guid.NewGuid().ToString("N") : request.CorrelationId;
        var envelope = request with { CorrelationId = corr };
        var tcs = new TaskCompletionSource<P2PMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRpc[corr] = (tcs, Environment.TickCount64);
        try
        {
            if (!IsOpen)
                throw new IOException("P2P connection is closed.");
            await SendAsync(envelope, ct).ConfigureAwait(false);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
            linked.CancelAfter(timeout);
            using var reg = linked.Token.Register(() => tcs.TrySetCanceled(linked.Token));
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _pendingRpc.TryRemove(corr, out _);
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        string? closeReason = "Normal closure";
        try
        {
            while (!ct.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                var msg = await ReadFrameAsync(_socket, ct, TouchInboundActivity).ConfigureAwait(false);
                if (msg is null) break;
                TouchInboundActivity();

                if (!string.IsNullOrEmpty(msg.CorrelationId) && _pendingRpc.TryRemove(msg.CorrelationId, out var pending))
                {
                    pending.Tcs.TrySetResult(msg);
                    continue;
                }

                if (msg.Type == P2PMessageType.KickRevoke)
                {
                    var kick = msg.Deserialize<KickRevokePayload>();
                    closeReason = kick?.Reason ?? "Revoked";
                    MessageReceived?.Invoke(this, msg);
                    break;
                }

                MessageReceived?.Invoke(this, msg);
            }
        }
        catch (OperationCanceledException)
        {
            closeReason = "Cancelled";
        }
        catch (Exception ex)
        {
            closeReason = ex.Message;
        }
        finally
        {
            RaiseDisconnectedOnce(Volatile.Read(ref _disposed) != 0 ? "Normal closure" : closeReason);
        }
    }

    internal static async Task<P2PMessage?> ReadFrameAsync(WebSocket ws, CancellationToken ct, Action? onChunkRead = null)
    {
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var res = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            onChunkRead?.Invoke();
            if (res.MessageType == WebSocketMessageType.Close) return null;
            if (ms.Length + res.Count > MaxMessageBytes)
                throw new InvalidDataException("P2P WebSocket frame exceeds 8 MiB limit.");
            ms.Write(buffer, 0, res.Count);
            if (res.EndOfMessage) break;
        }
        return JsonSerializer.Deserialize<P2PMessage>(ms.GetBuffer().AsSpan(0, (int)ms.Length), P2PMessage.JsonOptions);
    }

    internal static async Task WriteFrameAsync(WebSocket ws, P2PMessage msg, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(msg, P2PMessage.JsonOptions);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
    }

    public async Task CloseAsync(string reason = "Closed")
    {
        var gateAcquired = false;
        try
        {
            gateAcquired = await _sendGate.WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                // Use CloseOutputAsync with a short bounded timeout: Android RawWebSocketFraming closes its SSLSocket
                // immediately on receiving OPCODE_CLOSE without echoing a Close frame back, so CloseAsync(None) would hang.
                using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(750));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, reason, closeCts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore close errors on already-broken or peer-closed sockets
        }
        finally
        {
            if (gateAcquired)
            {
                try { _sendGate.Release(); } catch { /* ignore if already disposed */ }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await CloseAsync().ConfigureAwait(false);
        try { _cts.Cancel(); } catch { /* ignore */ }
        try { _socket.Dispose(); } catch { /* ignore */ }
        try { await _underlyingStream.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
        try { _tcpClient?.Dispose(); } catch { /* ignore */ }
        if (_receiveLoop is not null)
        {
            try { await _receiveLoop.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); } catch { /* ignore */ }
        }
        if (_watchdogLoop is not null)
        {
            try { await _watchdogLoop.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); } catch { /* ignore */ }
        }
        RaiseDisconnectedOnce("Normal closure");
        // Drain any in-flight SendAsync before disposing _sendGate / _cts
        var acquired = false;
        try { acquired = await _sendGate.WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false); } catch { /* ignore */ }
        if (acquired)
        {
            try { _sendGate.Release(); } catch { /* ignore */ }
        }
        try { _sendGate.Dispose(); } catch { /* ignore */ }
        try { _cts.Dispose(); } catch { /* ignore */ }
    }
}

/// <summary>
/// TLS + WebSocket + Ed25519 mutual-authentication P2P host listener.
/// Uses an ephemeral per-session TLS certificate bound cryptographically to the host's Ed25519 key.
/// </summary>
public sealed class P2PTransportHost : IAsyncDisposable
{
    /// <summary>
    /// RFC 6066-compliant multi-label FQDN used for TLS SNI and the ephemeral X.509 certificate CN/SAN.
    /// Synchronized 1:1 with Skalda Android so Android Conscrypt/BoringSSL always emits the SNI extension.
    /// </summary>
    public const string TlsSniHost = "skalda.p2p.local";

    /// <summary>
    /// Legacy single-label SNI sent by older Skalda Android builds; accepted on the server only during
    /// migration with an explicit warning log and mandatory Ed25519 mutual authentication.
    /// Outbound Windows connections always send <see cref="TlsSniHost"/>.
    /// </summary>
    public const string LegacyTlsSniHost = "Skalda-P2P";

    private readonly Func<PeerIdentity> _identityProvider;
    private readonly Func<byte[], byte[]> _signFunc;
    private readonly X509Certificate2 _ephemeralCert;
    private readonly string _certThumbprint;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private Task? _acceptTask;

    public TimeSpan PingInterval { get; set; } = P2PConnection.DefaultPingInterval;
    public TimeSpan PongTimeout { get; set; } = P2PConnection.DefaultPongTimeout;
    public int BoundPort { get; private set; }
    internal X509Certificate2 EphemeralCertificate => _ephemeralCert;
    public event Action<P2PConnection>? ClientConnected;

    public P2PTransportHost(Func<PeerIdentity> identityProvider, Func<byte[], byte[]> signFunc)
    {
        _identityProvider = identityProvider;
        _signFunc = signFunc;
        _ephemeralCert = CreateEphemeralTlsCert();
        _certThumbprint = ComputeCertSha1Thumbprint(_ephemeralCert);
    }

    public void Start(int port)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();
        BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        var snap = P2PNetworkInterfaceHelper.GetNetworkSnapshot();
        var eps = string.Join(", ", snap.Endpoints.Select(e => $"{e.Kind}:{e.Ip}"));
        Log.Info($"[P2P] Host listening on 0.0.0.0:{BoundPort} (LAN=[{eps}], vpnActive={snap.IsVpnActive})");
        _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null)
        {
            try
            {
                var tcp = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                // Do not pass ct as Task.Run's 2nd argument: if cancelled before start, HandleIncomingClientAsync's finally { tcp.Dispose(); } would be skipped.
                _ = Task.Run(() => HandleIncomingClientAsync(tcp, ct));
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    private async Task HandleIncomingClientAsync(TcpClient tcp, CancellationToken ct)
    {
        SslStream? ssl = null;
        WebSocket? ws = null;
        var handedOff = false;
        using var hsCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        hsCts.CancelAfter(TimeSpan.FromSeconds(15));
        var hsToken = hsCts.Token;

        try
        {
            tcp.NoDelay = true;
            ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _ephemeralCert,
                ClientCertificateRequired = false,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }, hsToken).ConfigureAwait(false);

            var receivedSni = ssl.TargetHostName;
            var remoteIpForLog = (tcp.Client?.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown";
            if (!string.IsNullOrEmpty(receivedSni))
            {
                if (string.Equals(receivedSni, LegacyTlsSniHost, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Info($"[P2P] WARN: Incoming TLS connection from {remoteIpForLog} used legacy SNI '{receivedSni}' (expected '{TlsSniHost}'); continuing with strict Ed25519 mutual authentication.");
                }
                else if (!string.Equals(receivedSni, TlsSniHost, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Info($"[P2P] Rejected incoming TLS connection from {remoteIpForLog}: SNI mismatch (received='{receivedSni}', expected='{TlsSniHost}').");
                    return;
                }
            }

            ws = WebSocket.CreateFromStream(ssl, new WebSocketCreationOptions
            {
                IsServer = true,
                SubProtocol = "skalda-p2p",
                KeepAliveInterval = PingInterval,
                KeepAliveTimeout = PongTimeout
            });

            // 1. Expect HandshakeHello
            var helloMsg = await P2PConnection.ReadFrameAsync(ws, hsToken).ConfigureAwait(false);
            if (helloMsg?.Type != P2PMessageType.HandshakeHello)
            {
                await RejectAsync(ws, "Expected HandshakeHello", hsToken).ConfigureAwait(false);
                return;
            }
            var hello = helloMsg.Deserialize<HandshakeHelloPayload>();
            if (hello?.Identity is null || string.IsNullOrWhiteSpace(hello.Identity.PublicKeyBase64))
            {
                await RejectAsync(ws, "Anonymous peers are prohibited", hsToken).ConfigureAwait(false);
                return;
            }

            // Verify client fingerprint matches public key (accept both 16-char wire and 64-char full SHA-256)
            var clientPubBytes = Convert.FromBase64String(hello.Identity.PublicKeyBase64);
            if (!FingerprintMatches(clientPubBytes, hello.Identity.KeyFingerprint, out var canonicalClientFp))
            {
                await RejectAsync(ws, "Public key fingerprint mismatch", hsToken).ConfigureAwait(false);
                return;
            }

            // 2. Reject self-connection (identical Ed25519 fingerprint) before issuing challenge
            var hostId = _identityProvider();
            var hostPubBytes = Convert.FromBase64String(hostId.PublicKeyBase64);
            var canonicalHostFp = ComputeKeyFingerprint(hostPubBytes);
            if (string.Equals(canonicalClientFp, canonicalHostFp, StringComparison.OrdinalIgnoreCase))
            {
                await RejectAsync(ws, "Self-connection is not allowed", hsToken).ConfigureAwait(false);
                return;
            }

            // 3. Send HandshakeChallenge signed with host Ed25519 key
            var serverNonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var hostTranscript = Encoding.UTF8.GetBytes($"{hello.ClientNonceBase64}|{serverNonce}|{_certThumbprint}|{hostId.PeerId}");
            var hostProof = Convert.ToBase64String(_signFunc(hostTranscript));

            await P2PConnection.WriteFrameAsync(ws, P2PMessage.Create(
                P2PMessageType.HandshakeChallenge,
                new HandshakeChallengePayload(hostId, serverNonce, _certThumbprint, hostProof)), hsToken).ConfigureAwait(false);

            // 3. Verify client's Ed25519 signature over challenge
            var proofMsg = await P2PConnection.ReadFrameAsync(ws, hsToken).ConfigureAwait(false);
            if (proofMsg?.Type != P2PMessageType.HandshakeProof)
            {
                await RejectAsync(ws, "Expected HandshakeProof", hsToken).ConfigureAwait(false);
                return;
            }
            var proof = proofMsg.Deserialize<HandshakeProofPayload>();
            if (proof is null)
            {
                await RejectAsync(ws, "Invalid proof payload", hsToken).ConfigureAwait(false);
                return;
            }

            var clientTranscript = Encoding.UTF8.GetBytes($"{serverNonce}|{hello.ClientNonceBase64}|{_certThumbprint}|{hello.Identity.PeerId}");
            var clientSig = Convert.FromBase64String(proof.ClientProofSignatureBase64);
            if (!Ed25519.Verify(clientPubBytes, clientTranscript, clientSig))
            {
                await RejectAsync(ws, "Ed25519 signature verification failed", hsToken).ConfigureAwait(false);
                return;
            }

            await P2PConnection.WriteFrameAsync(ws, P2PMessage.Create(
                P2PMessageType.HandshakeComplete,
                new HandshakeCompletePayload(true, null)), hsToken).ConfigureAwait(false);

            var remoteEp = tcp.Client?.RemoteEndPoint as IPEndPoint;
            var remoteIp = remoteEp?.Address is { } addr
                ? (addr.IsIPv4MappedToIPv6 ? addr.MapToIPv4().ToString() : addr.ToString())
                : "";
            var verifiedPeer = hello.Identity with
            {
                KeyFingerprint = canonicalClientFp,
                Host = remoteIp,
                Port = remoteEp?.Port ?? 0
            };

            var conn = new P2PConnection(ws, ssl, verifiedPeer, isIncoming: true, tcp, PingInterval, PongTimeout, receivedSni);
            Log.Info($"[P2P] Accepted incoming peer={verifiedPeer.DisplayName} ip={remoteIp} fp={canonicalClientFp}");
            handedOff = true;
            ClientConnected?.Invoke(conn);
            conn.StartReceiveLoop();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var ep = tcp.Client?.RemoteEndPoint?.ToString() ?? "unknown";
            var sock = ex as SocketException ?? ex.InnerException as SocketException;
            Log.Info($"[P2P] Incoming handshake failed from {ep}: {ex.GetType().Name}{(sock is not null ? $" ({sock.SocketErrorCode})" : "")}: {ex.Message}");
        }
        finally
        {
            if (!handedOff)
            {
                try { ws?.Dispose(); } catch { }
                if (ssl is not null) { try { await ssl.DisposeAsync().ConfigureAwait(false); } catch { } }
                try { tcp.Dispose(); } catch { }
            }
        }
    }

    private static async Task RejectAsync(WebSocket ws, string reason, CancellationToken ct)
    {
        try
        {
            await P2PConnection.WriteFrameAsync(ws, P2PMessage.Create(
                P2PMessageType.HandshakeComplete,
                new HandshakeCompletePayload(false, reason)), ct).ConfigureAwait(false);
            await ws.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, reason, ct).ConfigureAwait(false);
        }
        catch { /* ignore */ }
        ws.Dispose();
    }

    public static string ComputeKeyFingerprint(byte[] publicKey) =>
        Convert.ToHexStringLower(SHA256.HashData(publicKey))[..16];

    public static bool FingerprintMatches(byte[] publicKey, string? claimedFingerprint, out string canonicalWireFingerprint)
    {
        var fullHex = Convert.ToHexStringLower(SHA256.HashData(publicKey));
        canonicalWireFingerprint = fullHex[..16];
        if (string.IsNullOrWhiteSpace(claimedFingerprint)) return false;
        var trimmed = claimedFingerprint.Trim();
        return string.Equals(trimmed, canonicalWireFingerprint, StringComparison.OrdinalIgnoreCase)
               || string.Equals(trimmed, fullHex, StringComparison.OrdinalIgnoreCase);
    }

    internal static string ComputeCertSha1Thumbprint(X509Certificate cert) =>
        Convert.ToHexString(SHA1.HashData(cert.GetRawCertData()));

    private static X509Certificate2 CreateEphemeralTlsCert()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN={TlsSniHost}", ecdsa, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(TlsSniHost);
        req.CertificateExtensions.Add(san.Build());
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(7));
        return X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx), null);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener?.Stop();
        if (_acceptTask is not null)
        {
            try { await _acceptTask.ConfigureAwait(false); } catch { /* ignore */ }
        }
        _ephemeralCert.Dispose();
        _cts.Dispose();
    }
}

/// <summary>
/// TLS + WebSocket + Ed25519 mutual-authentication client connector.
/// </summary>
public static class P2PPeerClient
{
    public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(8);

    public static async Task<P2PConnection> ConnectAsync(
        string host,
        int port,
        PeerIdentity localIdentity,
        Func<byte[], byte[]> signFunc,
        CancellationToken ct = default,
        TimeSpan? pingInterval = null,
        TimeSpan? pongTimeout = null,
        TimeSpan? connectTimeout = null,
        bool autoStartReceiveLoop = true,
        string? expectedPeerFingerprint = null)
    {
        if (string.IsNullOrWhiteSpace(localIdentity.PublicKeyBase64))
            throw new InvalidOperationException("Cannot connect anonymously: local Ed25519 identity is required.");

        var localPubBytes = Convert.FromBase64String(localIdentity.PublicKeyBase64);
        var wireLocalIdentity = localIdentity with
        {
            KeyFingerprint = P2PTransportHost.ComputeKeyFingerprint(localPubBytes)
        };

        var tcp = new TcpClient();
        SslStream? ssl = null;
        WebSocket? ws = null;

        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        connectCts.CancelAfter(connectTimeout ?? DefaultConnectTimeout);
        var hsToken = connectCts.Token;

        try
        {
            await tcp.ConnectAsync(host, port, hsToken).ConfigureAwait(false);
            tcp.NoDelay = true;

            string? serverCertThumbprint = null;
            ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false, (_, cert, _, _) =>
            {
                serverCertThumbprint = cert is not null ? P2PTransportHost.ComputeCertSha1Thumbprint(cert) : null;
                return !string.IsNullOrEmpty(serverCertThumbprint);
            });

            // Always use RFC 6066 multi-label FQDN "skalda.p2p.local" for TLS SNI (RFC 6066 §3 forbids raw IPv4
            // literals and Android Conscrypt strips single-label names lacking a dot).
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = P2PTransportHost.TlsSniHost,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, hsToken).ConfigureAwait(false);

            var effPing = pingInterval ?? P2PConnection.DefaultPingInterval;
            var effPong = pongTimeout ?? P2PConnection.DefaultPongTimeout;
            ws = WebSocket.CreateFromStream(ssl, new WebSocketCreationOptions
            {
                IsServer = false,
                SubProtocol = "skalda-p2p",
                KeepAliveInterval = effPing,
                KeepAliveTimeout = effPong
            });

            var clientNonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            await P2PConnection.WriteFrameAsync(ws, P2PMessage.Create(
                P2PMessageType.HandshakeHello,
                new HandshakeHelloPayload(wireLocalIdentity, clientNonce)), hsToken).ConfigureAwait(false);

            var chalMsg = await P2PConnection.ReadFrameAsync(ws, hsToken).ConfigureAwait(false);
            if (chalMsg?.Type != P2PMessageType.HandshakeChallenge)
                throw new AuthenticationException("Host did not send HandshakeChallenge.");

            var chal = chalMsg.Deserialize<HandshakeChallengePayload>()
                ?? throw new AuthenticationException("Invalid HandshakeChallenge payload.");

            if (string.IsNullOrWhiteSpace(serverCertThumbprint) ||
                string.IsNullOrWhiteSpace(chal.TlsThumbprint) ||
                !string.Equals(chal.TlsThumbprint, serverCertThumbprint, StringComparison.OrdinalIgnoreCase))
                throw new AuthenticationException("TLS certificate binding mismatch.");

            var hostPubBytes = Convert.FromBase64String(chal.HostIdentity.PublicKeyBase64);
            if (!P2PTransportHost.FingerprintMatches(hostPubBytes, chal.HostIdentity.KeyFingerprint, out var canonicalHostFp))
                throw new AuthenticationException("Host Ed25519 fingerprint mismatch.");

            if (string.Equals(canonicalHostFp, wireLocalIdentity.KeyFingerprint, StringComparison.OrdinalIgnoreCase))
                throw new AuthenticationException("Self-connection is not allowed (matching Ed25519 fingerprint).");

            if (!string.IsNullOrWhiteSpace(expectedPeerFingerprint) &&
                !P2PTransportHost.FingerprintMatches(hostPubBytes, expectedPeerFingerprint, out _))
                throw new AuthenticationException("Connected peer Ed25519 fingerprint does not match expected peer.");

            var hostTranscript = Encoding.UTF8.GetBytes($"{clientNonce}|{chal.ServerNonceBase64}|{chal.TlsThumbprint}|{chal.HostIdentity.PeerId}");
            var hostSig = Convert.FromBase64String(chal.HostProofSignatureBase64 ?? "");
            if (!Ed25519.Verify(hostPubBytes, hostTranscript, hostSig))
                throw new AuthenticationException("Host Ed25519 signature verification failed.");

            var clientTranscript = Encoding.UTF8.GetBytes($"{chal.ServerNonceBase64}|{clientNonce}|{chal.TlsThumbprint}|{wireLocalIdentity.PeerId}");
            var clientSig = Convert.ToBase64String(signFunc(clientTranscript));
            await P2PConnection.WriteFrameAsync(ws, P2PMessage.Create(
                P2PMessageType.HandshakeProof,
                new HandshakeProofPayload(clientSig)), hsToken).ConfigureAwait(false);

            var doneMsg = await P2PConnection.ReadFrameAsync(ws, hsToken).ConfigureAwait(false);
            var done = doneMsg?.Deserialize<HandshakeCompletePayload>();
            if (done is null || !done.Accepted)
                throw new AuthenticationException(done?.Reason ?? "Handshake rejected by host.");

            var verifiedHost = chal.HostIdentity with
            {
                KeyFingerprint = canonicalHostFp,
                Host = host,
                Port = port
            };
            var conn = new P2PConnection(ws, ssl, verifiedHost, isIncoming: false, tcp, effPing, effPong, P2PTransportHost.TlsSniHost);
            Log.Info($"[P2P] Connected to {host}:{port} peer={verifiedHost.DisplayName} fp={canonicalHostFp}");
            if (autoStartReceiveLoop)
                conn.StartReceiveLoop();
            return conn;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.Info($"[P2P] Connect timed out to {host}:{port}");
            ws?.Dispose();
            if (ssl is not null) { try { await ssl.DisposeAsync().ConfigureAwait(false); } catch { } }
            tcp.Dispose();
            throw new TimeoutException($"Connection to {host}:{port} timed out.");
        }
        catch (Exception ex)
        {
            var sock = ex as SocketException ?? ex.InnerException as SocketException;
            Log.Info($"[P2P] Connect failed to {host}:{port}: {ex.GetType().Name}{(sock is not null ? $" ({sock.SocketErrorCode})" : "")}: {ex.Message}");
            ws?.Dispose();
            if (ssl is not null) { try { await ssl.DisposeAsync().ConfigureAwait(false); } catch { } }
            tcp.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Attempts to connect across all candidate IPv4 hosts (ordered by physical LAN subnet affinity) using a
    /// staggered parallel race (300 ms head-start for the top LAN candidate) so an unreachable VPN IP never blocks
    /// a healthy physical LAN/Wi-Fi address.
    /// </summary>
    public static async Task<P2PConnection> ConnectToAnyHostAsync(
        IReadOnlyList<string> candidateHosts,
        int port,
        PeerIdentity localIdentity,
        Func<byte[], byte[]> signFunc,
        CancellationToken ct = default,
        TimeSpan? pingInterval = null,
        TimeSpan? pongTimeout = null,
        TimeSpan? connectTimeout = null,
        bool autoStartReceiveLoop = true,
        string? expectedPeerFingerprint = null)
    {
        var ordered = P2PNetworkInterfaceHelper.OrderCandidateHostsForLan(candidateHosts);
        if (ordered.Count == 0)
            throw new ArgumentException("At least one candidate host is required.", nameof(candidateHosts));
        if (ordered.Count == 1)
        {
            return await ConnectAsync(
                ordered[0], port, localIdentity, signFunc, ct,
                pingInterval, pongTimeout, connectTimeout, autoStartReceiveLoop, expectedPeerFingerprint).ConfigureAwait(false);
        }

        var raceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var tasks = new List<Task<P2PConnection>>(ordered.Count);
        var failures = new List<(string Host, Exception Error)>();
        P2PConnection? winner = null;

        async Task<P2PConnection> TryOneAsync(string h, int staggerMs)
        {
            if (staggerMs > 0)
                await Task.Delay(staggerMs, raceCts.Token).ConfigureAwait(false);
            return await ConnectAsync(
                h, port, localIdentity, signFunc, raceCts.Token,
                pingInterval, pongTimeout, connectTimeout, autoStartReceiveLoop: false, expectedPeerFingerprint).ConfigureAwait(false);
        }

        for (var i = 0; i < Math.Min(ordered.Count, 6); i++)
            tasks.Add(TryOneAsync(ordered[i], i == 0 ? 0 : 280 + (i - 1) * 120));

        var remaining = new List<Task<P2PConnection>>(tasks);
        while (remaining.Count > 0)
        {
            var finished = await Task.WhenAny(remaining).ConfigureAwait(false);
            var idx = remaining.IndexOf(finished);
            remaining.RemoveAt(idx);
            if (finished.IsCompletedSuccessfully)
            {
                winner = finished.Result;
                raceCts.Cancel();
                break;
            }
            if (finished.Exception?.InnerException is { } err && err is not OperationCanceledException)
            {
                var failedHost = ordered[Math.Min(tasks.IndexOf(finished), ordered.Count - 1)];
                failures.Add((failedHost, err));
            }
        }

        // Clean up any losing tasks/sockets in the background so nothing leaks
        if (remaining.Count > 0)
        {
            _ = Task.Run(async () =>
            {
                using var lifetime = raceCts;
                foreach (var t in remaining)
                {
                    try
                    {
                        var extra = await t.ConfigureAwait(false);
                        await extra.DisposeAsync().ConfigureAwait(false);
                    }
                    catch { }
                }
            });
        }

        else raceCts.Dispose();

        if (winner is not null)
        {
            if (autoStartReceiveLoop)
                winner.StartReceiveLoop();
            return winner;
        }

        var preferred = failures.Select(f => f.Error).FirstOrDefault(e => e is AuthenticationException)
            ?? failures.Select(f => f.Error).FirstOrDefault(e => e is SocketException || e.InnerException is SocketException)
            ?? failures.Select(f => f.Error).FirstOrDefault()
            ?? new TimeoutException($"Connection to {string.Join(", ", ordered.Select(h => $"{h}:{port}"))} timed out.");
        throw preferred;
    }
}

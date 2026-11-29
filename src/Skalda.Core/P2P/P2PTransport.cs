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
using Skalda.Core.Identity;

namespace Skalda.Core.P2P;

public sealed class P2PConnection : IAsyncDisposable
{
    public const int MaxMessageBytes = 8 * 1024 * 1024;

    private readonly WebSocket _socket;
    private readonly Stream _underlyingStream;
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<P2PMessage>> _pendingRpc = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _cts = new();
    private Task? _receiveLoop;

    public string ConnectionId { get; } = Guid.NewGuid().ToString("N");
    public PeerIdentity RemotePeer { get; }
    public bool IsIncoming { get; }
    public bool IsOpen => _socket.State == WebSocketState.Open && !_cts.IsCancellationRequested;

    public event Action<P2PConnection, P2PMessage>? MessageReceived;
    public event Action<P2PConnection, string?>? Disconnected;

    internal P2PConnection(WebSocket socket, Stream underlyingStream, PeerIdentity remotePeer, bool isIncoming)
    {
        _socket = socket;
        _underlyingStream = underlyingStream;
        RemotePeer = remotePeer;
        IsIncoming = isIncoming;
    }

    internal void StartReceiveLoop()
    {
        _receiveLoop = Task.Run(() => ReceiveLoopAsync(_cts.Token));
    }

    public async Task SendAsync(P2PMessage message, CancellationToken ct = default)
    {
        if (_socket.State != WebSocketState.Open) return;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, P2PMessage.JsonOptions);
        if (bytes.Length > MaxMessageBytes)
            throw new InvalidOperationException($"P2P message exceeds maximum size ({bytes.Length} bytes).");

        await _sendGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_socket.State == WebSocketState.Open)
                await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    public async Task<P2PMessage> RequestAsync(P2PMessage request, TimeSpan timeout, CancellationToken ct = default)
    {
        var corr = string.IsNullOrEmpty(request.CorrelationId) ? Guid.NewGuid().ToString("N") : request.CorrelationId;
        var envelope = request with { CorrelationId = corr };
        var tcs = new TaskCompletionSource<P2PMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRpc[corr] = tcs;
        try
        {
            await SendAsync(envelope, ct).ConfigureAwait(false);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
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
        string? closeReason = null;
        try
        {
            while (!ct.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                var msg = await ReadFrameAsync(_socket, ct).ConfigureAwait(false);
                if (msg is null) break;

                if (!string.IsNullOrEmpty(msg.CorrelationId) && _pendingRpc.TryRemove(msg.CorrelationId, out var tcs))
                {
                    tcs.TrySetResult(msg);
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
            foreach (var (_, tcs) in _pendingRpc)
                tcs.TrySetCanceled();
            _pendingRpc.Clear();
            Disconnected?.Invoke(this, closeReason);
        }
    }

    internal static async Task<P2PMessage?> ReadFrameAsync(WebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var res = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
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
        try
        {
            if (_socket.State == WebSocketState.Open)
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, reason, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Ignore close errors on already-broken sockets
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        await CloseAsync().ConfigureAwait(false);
        _socket.Dispose();
        await _underlyingStream.DisposeAsync().ConfigureAwait(false);
        if (_receiveLoop is not null)
        {
            try { await _receiveLoop.ConfigureAwait(false); } catch { /* ignore */ }
        }
        _sendGate.Dispose();
        _cts.Dispose();
    }
}

/// <summary>
/// TLS + WebSocket + Ed25519 mutual-authentication P2P host listener.
/// Uses an ephemeral per-session TLS certificate bound cryptographically to the host's Ed25519 key.
/// </summary>
public sealed class P2PTransportHost : IAsyncDisposable
{
    private readonly Func<PeerIdentity> _identityProvider;
    private readonly Func<byte[], byte[]> _signFunc;
    private readonly X509Certificate2 _ephemeralCert;
    private readonly string _certThumbprint;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private Task? _acceptTask;

    public int BoundPort { get; private set; }
    public event Action<P2PConnection>? ClientConnected;

    public P2PTransportHost(Func<PeerIdentity> identityProvider, Func<byte[], byte[]> signFunc)
    {
        _identityProvider = identityProvider;
        _signFunc = signFunc;
        _ephemeralCert = CreateEphemeralTlsCert();
        _certThumbprint = _ephemeralCert.Thumbprint;
    }

    public void Start(int port)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();
        BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null)
        {
            try
            {
                var tcp = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = Task.Run(() => HandleIncomingClientAsync(tcp, ct), ct);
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
        try
        {
            tcp.NoDelay = true;
            ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _ephemeralCert,
                ClientCertificateRequired = false,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }, ct).ConfigureAwait(false);

            ws = WebSocket.CreateFromStream(ssl, isServer: true, subProtocol: "skalda-p2p", keepAliveInterval: TimeSpan.FromSeconds(15));

            // 1. Expect HandshakeHello
            var helloMsg = await P2PConnection.ReadFrameAsync(ws, ct).ConfigureAwait(false);
            if (helloMsg?.Type != P2PMessageType.HandshakeHello)
            {
                await RejectAsync(ws, "Expected HandshakeHello", ct).ConfigureAwait(false);
                return;
            }
            var hello = helloMsg.Deserialize<HandshakeHelloPayload>();
            if (hello?.Identity is null || string.IsNullOrWhiteSpace(hello.Identity.PublicKeyBase64))
            {
                await RejectAsync(ws, "Anonymous peers are prohibited", ct).ConfigureAwait(false);
                return;
            }

            // Verify client fingerprint matches public key
            var clientPubBytes = Convert.FromBase64String(hello.Identity.PublicKeyBase64);
            var expectedFp = ComputeKeyFingerprint(clientPubBytes);
            if (!string.Equals(expectedFp, hello.Identity.KeyFingerprint, StringComparison.Ordinal))
            {
                await RejectAsync(ws, "Public key fingerprint mismatch", ct).ConfigureAwait(false);
                return;
            }

            // 2. Send HandshakeChallenge signed with host Ed25519 key
            var hostId = _identityProvider();
            var serverNonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var hostTranscript = Encoding.UTF8.GetBytes($"{hello.ClientNonceBase64}|{serverNonce}|{_certThumbprint}|{hostId.PeerId}");
            var hostProof = Convert.ToBase64String(_signFunc(hostTranscript));

            await P2PConnection.WriteFrameAsync(ws, P2PMessage.Create(
                P2PMessageType.HandshakeChallenge,
                new HandshakeChallengePayload(hostId, serverNonce, _certThumbprint, hostProof)), ct).ConfigureAwait(false);

            // 3. Verify client's Ed25519 signature over challenge
            var proofMsg = await P2PConnection.ReadFrameAsync(ws, ct).ConfigureAwait(false);
            if (proofMsg?.Type != P2PMessageType.HandshakeProof)
            {
                await RejectAsync(ws, "Expected HandshakeProof", ct).ConfigureAwait(false);
                return;
            }
            var proof = proofMsg.Deserialize<HandshakeProofPayload>();
            if (proof is null)
            {
                await RejectAsync(ws, "Invalid proof payload", ct).ConfigureAwait(false);
                return;
            }

            var clientTranscript = Encoding.UTF8.GetBytes($"{serverNonce}|{hello.ClientNonceBase64}|{_certThumbprint}|{hello.Identity.PeerId}");
            var clientSig = Convert.FromBase64String(proof.ClientProofSignatureBase64);
            if (!Ed25519.Verify(clientPubBytes, clientTranscript, clientSig))
            {
                await RejectAsync(ws, "Ed25519 signature verification failed", ct).ConfigureAwait(false);
                return;
            }

            await P2PConnection.WriteFrameAsync(ws, P2PMessage.Create(
                P2PMessageType.HandshakeComplete,
                new HandshakeCompletePayload(true, null)), ct).ConfigureAwait(false);

            var remoteEp = tcp.Client.RemoteEndPoint as IPEndPoint;
            var verifiedPeer = hello.Identity with
            {
                Host = remoteEp?.Address.ToString() ?? "",
                Port = remoteEp?.Port ?? 0
            };

            var conn = new P2PConnection(ws, ssl, verifiedPeer, isIncoming: true);
            conn.StartReceiveLoop();
            ClientConnected?.Invoke(conn);
        }
        catch
        {
            ws?.Dispose();
            if (ssl is not null) await ssl.DisposeAsync().ConfigureAwait(false);
            tcp.Dispose();
        }
    }

    private static async Task RejectAsync(WebSocket ws, string reason, CancellationToken ct)
    {
        try
        {
            await P2PConnection.WriteFrameAsync(ws, P2PMessage.Create(
                P2PMessageType.HandshakeComplete,
                new HandshakeCompletePayload(false, reason)), ct).ConfigureAwait(false);
            await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, reason, ct).ConfigureAwait(false);
        }
        catch { /* ignore */ }
        ws.Dispose();
    }

    public static string ComputeKeyFingerprint(byte[] publicKey) =>
        Convert.ToHexStringLower(SHA256.HashData(publicKey))[..16];

    private static X509Certificate2 CreateEphemeralTlsCert()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest("CN=Skalda-P2P", ecdsa, HashAlgorithmName.SHA256);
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
    public static async Task<P2PConnection> ConnectAsync(
        string host,
        int port,
        PeerIdentity localIdentity,
        Func<byte[], byte[]> signFunc,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(localIdentity.PublicKeyBase64))
            throw new InvalidOperationException("Cannot connect anonymously: local Ed25519 identity is required.");

        var tcp = new TcpClient();
        SslStream? ssl = null;
        WebSocket? ws = null;
        try
        {
            await tcp.ConnectAsync(host, port, ct).ConfigureAwait(false);
            tcp.NoDelay = true;

            string? serverCertThumbprint = null;
            ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false, (_, cert, _, _) =>
            {
                serverCertThumbprint = cert is X509Certificate2 c2 ? c2.Thumbprint : cert?.GetCertHashString();
                return !string.IsNullOrEmpty(serverCertThumbprint);
            });

            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }, ct).ConfigureAwait(false);

            ws = WebSocket.CreateFromStream(ssl, isServer: false, subProtocol: "skalda-p2p", keepAliveInterval: TimeSpan.FromSeconds(15));

            var clientNonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            await P2PConnection.WriteFrameAsync(ws, P2PMessage.Create(
                P2PMessageType.HandshakeHello,
                new HandshakeHelloPayload(localIdentity, clientNonce)), ct).ConfigureAwait(false);

            var chalMsg = await P2PConnection.ReadFrameAsync(ws, ct).ConfigureAwait(false);
            if (chalMsg?.Type != P2PMessageType.HandshakeChallenge)
                throw new AuthenticationException("Host did not send HandshakeChallenge.");

            var chal = chalMsg.Deserialize<HandshakeChallengePayload>()
                ?? throw new AuthenticationException("Invalid HandshakeChallenge payload.");

            if (!string.Equals(chal.TlsThumbprint, serverCertThumbprint, StringComparison.OrdinalIgnoreCase))
                throw new AuthenticationException("TLS certificate binding mismatch.");

            var hostPubBytes = Convert.FromBase64String(chal.HostIdentity.PublicKeyBase64);
            var expectedFp = P2PTransportHost.ComputeKeyFingerprint(hostPubBytes);
            if (!string.Equals(expectedFp, chal.HostIdentity.KeyFingerprint, StringComparison.Ordinal))
                throw new AuthenticationException("Host Ed25519 fingerprint mismatch.");

            var hostTranscript = Encoding.UTF8.GetBytes($"{clientNonce}|{chal.ServerNonceBase64}|{chal.TlsThumbprint}|{chal.HostIdentity.PeerId}");
            var hostSig = Convert.FromBase64String(chal.HostProofSignatureBase64 ?? "");
            if (!Ed25519.Verify(hostPubBytes, hostTranscript, hostSig))
                throw new AuthenticationException("Host Ed25519 signature verification failed.");

            var clientTranscript = Encoding.UTF8.GetBytes($"{chal.ServerNonceBase64}|{clientNonce}|{chal.TlsThumbprint}|{localIdentity.PeerId}");
            var clientSig = Convert.ToBase64String(signFunc(clientTranscript));
            await P2PConnection.WriteFrameAsync(ws, P2PMessage.Create(
                P2PMessageType.HandshakeProof,
                new HandshakeProofPayload(clientSig)), ct).ConfigureAwait(false);

            var doneMsg = await P2PConnection.ReadFrameAsync(ws, ct).ConfigureAwait(false);
            var done = doneMsg?.Deserialize<HandshakeCompletePayload>();
            if (done is null || !done.Accepted)
                throw new AuthenticationException(done?.Reason ?? "Handshake rejected by host.");

            var verifiedHost = chal.HostIdentity with { Host = host, Port = port };
            var conn = new P2PConnection(ws, ssl, verifiedHost, isIncoming: false);
            conn.StartReceiveLoop();
            return conn;
        }
        catch
        {
            ws?.Dispose();
            if (ssl is not null) await ssl.DisposeAsync().ConfigureAwait(false);
            tcp.Dispose();
            throw;
        }
    }
}

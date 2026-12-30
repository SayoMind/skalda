using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Skalda.Core.Diagnostics;

namespace Skalda.Core.P2P;

/// <summary>
/// Zero-dependency mDNS / DNS-SD announcer and browser for <c>_skalda-p2p._tcp.local</c>
/// over multicast UDP <c>224.0.0.251:5353</c>.
/// </summary>
public sealed class MdnsPeerDiscovery : IAsyncDisposable
{
    public const string ServiceType = "_skalda-p2p._tcp.local";
    public static readonly IPAddress MulticastAddress = IPAddress.Parse("224.0.0.251");
    public const int MdnsPort = 5353;

    private readonly ConcurrentDictionary<string, DiscoveredPeer> _peers = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _cts = new();
    private int _disposed;
    private UdpClient? _udp;
    private Task? _listenTask;
    private Task? _announceTask;
    private Func<PeerIdentity?>? _identityProvider;
    private Func<int>? _portProvider;
    private Func<IReadOnlyList<string>>? _sectionsProvider;
    private Func<IReadOnlyList<string>>? _sectionTitlesProvider;
    private Func<string>? _deviceNameProvider;
    private bool _networkHooksAttached;

    public event Action<IReadOnlyList<DiscoveredPeer>>? PeersChanged;
    public event Action<DiscoveredPeer>? PeerAnnounced;
    public event Action? NetworkChanged;

    public IReadOnlyList<DiscoveredPeer> Peers => _peers.Values.OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();

    private readonly object _lifecycle = new();

    public void Start(
        Func<PeerIdentity?> identityProvider,
        Func<int> portProvider,
        Func<IReadOnlyList<string>> sectionsProvider,
        Func<IReadOnlyList<string>>? sectionTitlesProvider = null,
        Func<string>? deviceNameProvider = null)
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            if (_udp is not null) return;
            _identityProvider = identityProvider;
            _portProvider = portProvider;
            _sectionsProvider = sectionsProvider;
            _sectionTitlesProvider = sectionTitlesProvider;
            _deviceNameProvider = deviceNameProvider;

            try
            {
                _udp = new UdpClient(AddressFamily.InterNetwork);
                _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _udp.ExclusiveAddressUse = false;
                _udp.Client.Bind(new IPEndPoint(IPAddress.Any, MdnsPort));
                JoinAllLanInterfaces(_udp);
            }
            catch
            {
                // Fallback to ephemeral port if 5353 is bound exclusively by OS mDNS responder
                try
                {
                    _udp?.Dispose();
                    _udp = new UdpClient(AddressFamily.InterNetwork);
                    _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    _udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
                    JoinAllLanInterfaces(_udp);
                }
                catch
                {
                    _udp?.Dispose();
                    _udp = null;
                    return;
                }
            }

            _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token));
            _announceTask = Task.Run(() => AnnounceLoopAsync(_cts.Token));
            if (!_networkHooksAttached)
            {
                _networkHooksAttached = true;
                NetworkChange.NetworkAddressChanged += OnNetworkChanged;
                NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            }
        }
    }

    private static void JoinAllLanInterfaces(UdpClient udp)
    {
        var joinedAny = false;
        foreach (var ep in P2PNetworkInterfaceHelper.GetActiveLanEndpoints())
        {
            if (ep.Ip == "127.0.0.1" || !IPAddress.TryParse(ep.Ip, out var localIp)) continue;
            try
            {
                udp.JoinMulticastGroup(MulticastAddress, localIp);
                joinedAny = true;
            }
            catch
            {
                // Ignore per-adapter multicast errors
            }
        }
        if (!joinedAny)
            udp.JoinMulticastGroup(MulticastAddress);
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var udp = _udp;
        if (udp is not null) { try { JoinAllLanInterfaces(udp); } catch { } }
        NetworkChanged?.Invoke();
        try { _ = AnnounceOnceAsync(_cts.Token); } catch (ObjectDisposedException) { }
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        NetworkChanged?.Invoke();
        if (e.IsAvailable)
        {
            try { _ = AnnounceOnceAsync(_cts.Token); } catch (ObjectDisposedException) { }
        }
    }

    private readonly SemaphoreSlim _sendGate = new(1, 1);

    private async Task SendMulticastAcrossLanInterfacesAsync(UdpClient udp, Func<IPAddress, byte[]> packetFactory, CancellationToken ct)
    {
        await _sendGate.WaitAsync(ct).ConfigureAwait(false);
        try { await SendOnInterfacesAsync(udp, packetFactory, ct).ConfigureAwait(false); }
        finally { _sendGate.Release(); }
    }

    private static async Task SendOnInterfacesAsync(UdpClient udp, Func<IPAddress, byte[]> packetFactory, CancellationToken ct)
    {
        var target = new IPEndPoint(MulticastAddress, MdnsPort);
        var sentAny = false;
        foreach (var ep in P2PNetworkInterfaceHelper.GetActiveLanEndpoints())
        {
            if (ep.Ip == "127.0.0.1" || !IPAddress.TryParse(ep.Ip, out var localIp)) continue;
            try
            {
                udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, localIp.GetAddressBytes());
                var pkt = packetFactory(localIp);
                await udp.SendAsync(pkt, pkt.Length, target).WaitAsync(ct).ConfigureAwait(false);
                sentAny = true;
            }
            catch
            {
                // Ignore per-adapter send errors
            }
        }
        if (!sentAny)
        {
            var fallbackIp = GetPrimaryLanIPv4() ?? IPAddress.Loopback;
            var pkt = packetFactory(fallbackIp);
            await udp.SendAsync(pkt, pkt.Length, target).WaitAsync(ct).ConfigureAwait(false);
        }
    }

    public async Task AnnounceOnceAsync(CancellationToken ct = default)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        try
        {
            var id = _identityProvider?.Invoke();
            var port = _portProvider?.Invoke() ?? 0;
            var udp = _udp;
            if (id is null || port <= 0 || udp is null) return;
            var sections = _sectionsProvider?.Invoke() ?? [];
            var titles = _sectionTitlesProvider?.Invoke() ?? [];
            var deviceName = _deviceNameProvider?.Invoke() ?? Environment.MachineName;
            var allLanIps = P2PNetworkInterfaceHelper.GetAllActiveLanIps();
            await SendMulticastAcrossLanInterfacesAsync(
                udp,
                ip => BuildAnnouncementPacket(id, ip, port, sections, titles, deviceName, allLanIps),
                ct).ConfigureAwait(false);
        }
        catch
        {
            // Ignore transient multicast errors
        }
    }

    public async Task SendQueryAsync(CancellationToken ct = default)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var udp = _udp;
        if (udp is null) return;
        var packet = BuildPtrQueryPacket(ServiceType);
        try
        {
            await SendMulticastAcrossLanInterfacesAsync(udp, _ => packet, ct).ConfigureAwait(false);
        }
        catch
        {
            // Ignore transient multicast errors
        }
    }

    private async Task AnnounceLoopAsync(CancellationToken ct)
    {
        await SendQueryAsync(ct).ConfigureAwait(false);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await AnnounceOnceAsync(ct).ConfigureAwait(false);
                PruneStalePeers();
                await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            }
        }
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udp is not null)
        {
            try
            {
                var result = await _udp.ReceiveAsync(ct).ConfigureAwait(false);
                if (IsPtrQueryForSkalda(result.Buffer))
                {
                    await AnnounceOnceAsync(ct).ConfigureAwait(false);
                    continue;
                }
                var parsed = TryParseAnnouncement(result.Buffer, result.RemoteEndPoint.Address);
                if (parsed is not null)
                {
                    var localId = _identityProvider?.Invoke();
                    if (localId is not null && string.Equals(parsed.KeyFingerprint, localId.KeyFingerprint, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var hadPrev = _peers.TryGetValue(parsed.KeyFingerprint, out var prev);
                    var mergedHosts = P2PNetworkInterfaceHelper.OrderCandidateHostsForLan(
                        parsed.CandidateHosts ?? [parsed.Host]);
                    var bestHost = mergedHosts.Count > 0 ? mergedHosts[0] : parsed.Host;
                    var merged = parsed with { Host = bestHost, CandidateHosts = mergedHosts };

                    _peers[parsed.KeyFingerprint] = merged;
                    if (!hadPrev || !string.Equals(prev!.Host, merged.Host, StringComparison.Ordinal) || prev.Port != merged.Port)
                    {
                        Log.Info($"[P2P] mDNS peer {(hadPrev ? "updated" : "discovered")}: {merged.DisplayName} ({merged.DeviceName}) host={merged.Host}:{merged.Port} candidates=[{string.Join(", ", mergedHosts)}] fp={merged.KeyFingerprint}");
                    }
                    PeerAnnounced?.Invoke(merged);
                    PeersChanged?.Invoke(Peers);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Ignore malformed mDNS packets
            }
        }
    }

    private void PruneStalePeers()
    {
        var cutoff = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(25);
        var removed = false;
        foreach (var (fp, peer) in _peers)
        {
            if (peer.LastSeenUtc < cutoff && _peers.TryRemove(fp, out _))
                removed = true;
        }
        if (removed) PeersChanged?.Invoke(Peers);
    }

    public static byte[] BuildPtrQueryPacket(string serviceName)
    {
        using var ms = new MemoryStream();
        Span<byte> hdr = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(hdr[4..6], 1); // QDCOUNT = 1
        ms.Write(hdr);
        WriteDnsName(ms, serviceName);
        Span<byte> qtail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(qtail[..2], 12); // TYPE PTR
        BinaryPrimitives.WriteUInt16BigEndian(qtail[2..4], 1);  // CLASS IN
        ms.Write(qtail);
        return ms.ToArray();
    }

    public static bool IsPtrQueryForSkalda(byte[] buffer)
    {
        if (buffer.Length < 12) return false;
        var flags = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(2, 2));
        if ((flags & 0x8000) != 0) return false; // Response, not query
        var qdCount = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(4, 2));
        var offset = 12;
        for (var i = 0; i < qdCount; i++)
        {
            var qName = ReadDnsName(buffer, ref offset);
            if (qName is null || offset + 4 > buffer.Length) return false;
            var qType = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(offset, 2));
            offset += 4;
            if ((qType == 12 || qType == 255) && qName.Equals(ServiceType, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static byte[] BuildAnnouncementPacket(
        PeerIdentity identity,
        IPAddress ip,
        int port,
        IReadOnlyList<string> sectionIds,
        IReadOnlyList<string>? sectionTitles = null,
        string? deviceName = null,
        IReadOnlyList<string>? allLanIps = null)
    {
        var dev = string.IsNullOrWhiteSpace(deviceName) ? Environment.MachineName : deviceName.Trim();
        var instanceName = $"{SanitizeLabel(identity.PeerId)}.{ServiceType}";
        var hostTarget = $"{SanitizeLabel(dev)}.local";
        var txtEntries = new List<string>
        {
            $"pid={identity.PeerId}",
            $"name={identity.DisplayName}",
            $"fp={identity.KeyFingerprint}",
            $"dev={dev}",
            $"sec={string.Join(',', sectionIds.Take(16))}"
        };
        var advertisedIps = new List<string>();
        var ipStr = ip.ToString();
        if (!string.IsNullOrWhiteSpace(ipStr) && ipStr != "0.0.0.0" && ipStr != "127.0.0.1")
            advertisedIps.Add(ipStr);
        if (allLanIps is not null)
        {
            foreach (var extra in allLanIps)
            {
                if (!string.IsNullOrWhiteSpace(extra) && extra != "0.0.0.0" && extra != "127.0.0.1" && !advertisedIps.Contains(extra, StringComparer.Ordinal))
                    advertisedIps.Add(extra);
            }
        }
        if (advertisedIps.Count > 0)
            txtEntries.Add($"ips={string.Join(',', advertisedIps.Take(6))}");
        if (sectionTitles is { Count: > 0 })
            txtEntries.Add($"titles={string.Join('|', sectionTitles.Take(4).Select(t => string.Concat(t.EnumerateRunes().Take(36))))}");

        using var ms = new MemoryStream();
        Span<byte> hdr = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(hdr[2..4], 0x8400); // Standard query response, authoritative
        BinaryPrimitives.WriteUInt16BigEndian(hdr[6..8], 4);      // ANCOUNT = 4 (PTR, SRV, TXT, A)
        ms.Write(hdr);

        // 1. PTR: _skalda-p2p._tcp.local -> <instance>._skalda-p2p._tcp.local
        WriteRecordHeader(ms, ServiceType, 12, 0x0001, 120);
        var ptrData = EncodeDnsName(instanceName);
        WriteUInt16(ms, (ushort)ptrData.Length);
        ms.Write(ptrData);

        // 2. SRV
        WriteRecordHeader(ms, instanceName, 33, 0x8001, 120);
        var targetBytes = EncodeDnsName(hostTarget);
        WriteUInt16(ms, (ushort)(6 + targetBytes.Length));
        WriteUInt16(ms, 0); // priority
        WriteUInt16(ms, 0); // weight
        WriteUInt16(ms, (ushort)port);
        ms.Write(targetBytes);

        // 3. TXT
        WriteRecordHeader(ms, instanceName, 16, 0x8001, 120);
        using var txtMs = new MemoryStream();
        foreach (var entry in txtEntries)
        {
            var bytes = Encoding.UTF8.GetBytes(entry);
            var len = Utf8PrefixLength(bytes, 255);
            txtMs.WriteByte((byte)len);
            txtMs.Write(bytes, 0, len);
        }
        var txtBytes = txtMs.ToArray();
        WriteUInt16(ms, (ushort)txtBytes.Length);
        ms.Write(txtBytes);

        // 4. A
        WriteRecordHeader(ms, hostTarget, 1, 0x8001, 120);
        var addrBytes = ip.GetAddressBytes();
        WriteUInt16(ms, (ushort)addrBytes.Length);
        ms.Write(addrBytes);

        return ms.ToArray();
    }

    public static DiscoveredPeer? TryParseAnnouncement(byte[] buffer, IPAddress remoteIp)
    {
        if (buffer.Length < 12) return null;
        var flags = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(2, 2));
        if ((flags & 0x8000) == 0) return null; // Not a response

        var qdCount = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(4, 2));
        var recordCount = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(6, 2))
            + BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(8, 2))
            + BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(10, 2));
        if (qdCount * 5 + recordCount * 11 > buffer.Length - 12) return null;
        var offset = 12;

        for (var i = 0; i < qdCount; i++)
        {
            if (!SkipDnsName(buffer, ref offset) || offset + 4 > buffer.Length) return null;
            offset += 4;
        }

        var isSkaldaService = false;
        int port = 0;
        var srvTargetHost = "";
        var txt = new Dictionary<string, string>(StringComparer.Ordinal);
        IPAddress? aRecordIp = null;

        for (var i = 0; i < recordCount; i++)
        {
            var name = ReadDnsName(buffer, ref offset);
            if (name is null || offset + 10 > buffer.Length) return null;
            var type = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(offset, 2));
            offset += 4; // type + class
            offset += 4; // ttl
            var rdLen = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(offset, 2));
            offset += 2;
            if (offset + rdLen > buffer.Length) return null;

            var rdataStart = offset;
            if (type == 12 && name.Equals(ServiceType, StringComparison.OrdinalIgnoreCase))
            {
                isSkaldaService = true;
            }
            else if (type == 33 && rdLen >= 6)
            {
                port = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(rdataStart + 4, 2));
                var targetOffset = rdataStart + 6;
                var target = ReadDnsName(buffer, ref targetOffset);
                if (!string.IsNullOrWhiteSpace(target))
                {
                    srvTargetHost = target.TrimEnd('.');
                    if (srvTargetHost.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
                        srvTargetHost = srvTargetHost[..^6];
                }
            }
            else if (type == 16)
            {
                var p = rdataStart;
                var end = rdataStart + rdLen;
                while (p < end)
                {
                    var slen = buffer[p++];
                    if (p + slen > end) break;
                    var str = Encoding.UTF8.GetString(buffer, p, slen);
                    p += slen;
                    var eq = str.IndexOf('=');
                    if (eq > 0) txt[str[..eq]] = str[(eq + 1)..];
                }
            }
            else if (type == 1 && rdLen == 4)
            {
                aRecordIp = new IPAddress(buffer.AsSpan(rdataStart, 4));
            }
            offset = rdataStart + rdLen;
        }

        if (!isSkaldaService || port <= 0) return null;
        if (!txt.TryGetValue("pid", out var pid) || !txt.TryGetValue("fp", out var fp) || string.IsNullOrWhiteSpace(fp))
            return null;

        txt.TryGetValue("name", out var displayName);
        txt.TryGetValue("dom", out var domain);
        txt.TryGetValue("dev", out var devName);
        var sections = txt.TryGetValue("sec", out var secStr) && !string.IsNullOrWhiteSpace(secStr)
            ? secStr.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        var titles = txt.TryGetValue("titles", out var titlesStr) && !string.IsNullOrWhiteSpace(titlesStr)
            ? titlesStr.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        var candidateList = new List<string>();
        if (aRecordIp is not null && !IPAddress.IsLoopback(aRecordIp) && !aRecordIp.Equals(IPAddress.Any))
            candidateList.Add(aRecordIp.ToString());
        if (!IPAddress.IsLoopback(remoteIp) && !remoteIp.Equals(IPAddress.Any))
            candidateList.Add(remoteIp.ToString());
        if (txt.TryGetValue("ips", out var ipsStr) && !string.IsNullOrWhiteSpace(ipsStr))
        {
            foreach (var entryIp in ipsStr.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                candidateList.Add(entryIp);
        }
        var orderedCandidates = P2PNetworkInterfaceHelper.OrderCandidateHostsForLan(candidateList);
        var resolvedIp = orderedCandidates.Count > 0
            ? orderedCandidates[0]
            : (aRecordIp is not null && !IPAddress.IsLoopback(aRecordIp) && !aRecordIp.Equals(IPAddress.Any)
                ? aRecordIp.ToString()
                : remoteIp.ToString());

        return new DiscoveredPeer(
            pid,
            string.IsNullOrWhiteSpace(displayName) ? pid : displayName,
            string.IsNullOrWhiteSpace(domain) ? null : domain,
            resolvedIp,
            port,
            fp,
            sections,
            DateTimeOffset.UtcNow,
            string.IsNullOrWhiteSpace(devName) ? srvTargetHost : devName,
            titles,
            orderedCandidates.Count > 0 ? orderedCandidates : [resolvedIp]);
    }

    private static IPAddress? GetPrimaryLanIPv4()
    {
        var ip = P2PNetworkInterfaceHelper.GetPrimaryLanIp();
        return IPAddress.TryParse(ip, out var parsed) ? parsed : null;
    }

    private static string SanitizeLabel(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_') sb.Append(ch);
        }
        return sb.Length == 0 ? "skalda" : sb.ToString();
    }

    private static void WriteRecordHeader(Stream s, string name, ushort type, ushort @class, uint ttl)
    {
        WriteDnsName(s, name);
        WriteUInt16(s, type);
        WriteUInt16(s, @class);
        Span<byte> t = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(t, ttl);
        s.Write(t);
    }

    private static void WriteUInt16(Stream s, ushort value)
    {
        Span<byte> b = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(b, value);
        s.Write(b);
    }

    private static byte[] EncodeDnsName(string name)
    {
        using var ms = new MemoryStream();
        WriteDnsName(ms, name);
        return ms.ToArray();
    }

    private static void WriteDnsName(Stream s, string name)
    {
        foreach (var label in name.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            var len = Utf8PrefixLength(bytes, 63);
            s.WriteByte((byte)len);
            s.Write(bytes, 0, len);
        }
        s.WriteByte(0);
    }

    private static bool SkipDnsName(byte[] buf, ref int offset)
    {
        while (offset < buf.Length)
        {
            var len = buf[offset];
            if (len == 0) { offset++; return true; }
            if ((len & 0xC0) == 0xC0) { offset += 2; return offset <= buf.Length; }
            offset += 1 + len;
        }
        return false;
    }

    private static int Utf8PrefixLength(byte[] bytes, int limit)
    {
        if (bytes.Length <= limit) return bytes.Length;
        while (limit > 0 && (bytes[limit] & 0xC0) == 0x80) limit--;
        return limit;
    }

    private static string? ReadDnsName(byte[] buf, ref int offset)
    {
        var sb = new StringBuilder();
        var jumped = false;
        var origOffset = offset;
        var steps = 0;
        while (offset < buf.Length && steps++ < 64)
        {
            var len = buf[offset];
            if (len == 0)
            {
                if (!jumped) origOffset = offset + 1;
                offset = origOffset;
                return sb.ToString();
            }
            if ((len & 0xC0) == 0xC0)
            {
                if (offset + 1 >= buf.Length) return null;
                if (!jumped) origOffset = offset + 2;
                var pointer = ((len & 0x3F) << 8) | buf[offset + 1];
                if (pointer >= offset) return null;
                offset = pointer;
                jumped = true;
                continue;
            }
            offset++;
            if (len > 63 || offset + len > buf.Length) return null;
            if (sb.Length > 0) sb.Append('.');
            sb.Append(Encoding.UTF8.GetString(buf, offset, len));
            offset += len;
        }
        return null;
    }

    public async ValueTask DisposeAsync()
    {
        lock (_lifecycle)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            if (_networkHooksAttached)
            {
                _networkHooksAttached = false;
                NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
                NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
            }
            _cts.Cancel();
            _udp?.Dispose();
            _udp = null;
        }
        if (_listenTask is not null) { try { await _listenTask.ConfigureAwait(false); } catch { } }
        if (_announceTask is not null) { try { await _announceTask.ConfigureAwait(false); } catch { } }
        _cts.Dispose();
    }
}

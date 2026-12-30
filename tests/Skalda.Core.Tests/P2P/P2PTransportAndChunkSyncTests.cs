using System.Net;
using System.Text;
using Skalda.Core.Assets;
using Skalda.Core.P2P;

namespace Skalda.Core.Tests.P2P;

public sealed class P2PTransportAndChunkSyncTests
{
    [Fact]
    public void MdnsPacket_RoundTripsPeerMetadata()
    {
        var id = new PeerIdentity("peer-1", "Alice", @"CORP\alice", [], "pk", "0123456789abcdef");
        var packet = MdnsPeerDiscovery.BuildAnnouncementPacket(id, IPAddress.Parse("192.168.1.42"), 47820, ["sec-a", "sec-b"]);
        // WinNet17: DNS-SD responders may put SRV/TXT/A after the PTR answer.
        var additional = packet.ToArray();
        additional[11] = (byte)(packet[7] - 1);
        additional[7] = 1;
        var peer = MdnsPeerDiscovery.TryParseAnnouncement(additional, IPAddress.Parse("192.168.1.42"));
        Assert.Equal(id.KeyFingerprint, peer!.KeyFingerprint);
        var parsed = MdnsPeerDiscovery.TryParseAnnouncement(packet, IPAddress.Parse("192.168.1.42"));

        Assert.NotNull(parsed);
        var longName = string.Concat(Enumerable.Repeat("😀я", 80));
        var longPacket = MdnsPeerDiscovery.BuildAnnouncementPacket(id with { DisplayName = longName }, IPAddress.Loopback, 47820, []);
        var truncated = MdnsPeerDiscovery.TryParseAnnouncement(longPacket, IPAddress.Loopback);
        Assert.NotNull(truncated);
        Assert.StartsWith(truncated.DisplayName, longName);
        longPacket[10] = longPacket[11] = 255;
        Assert.Null(MdnsPeerDiscovery.TryParseAnnouncement(longPacket, IPAddress.Loopback));
        packet[12] = 0xc0;
        packet[13] = 12;
        Assert.Null(MdnsPeerDiscovery.TryParseAnnouncement(packet, IPAddress.Loopback));
        Assert.Equal("peer-1", parsed!.PeerId);
        Assert.Equal("Alice", parsed.DisplayName);
        // Domain account must never be broadcast in plaintext LAN mDNS TXT records (BUG-02)
        Assert.Null(parsed.DomainAccount);
        Assert.Equal("192.168.1.42", parsed.Host);
        Assert.Equal(47820, parsed.Port);
        Assert.Equal(["sec-a", "sec-b"], parsed.SharedSectionIds);
    }

    [Fact]
    public async Task ChunkSync_TransfersAndVerifiesSha256_AndRejectsCorruptChunk()
    {
        var dirA = Path.Combine(Path.GetTempPath(), "skalda-p2p-a-" + Guid.NewGuid().ToString("N"));
        var dirB = Path.Combine(Path.GetTempPath(), "skalda-p2p-b-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var wsA = Workspace.Create(dirA, "HostVault");
            using var wsB = Workspace.Create(dirB, "ClientVault");

            var payload = Encoding.UTF8.GetBytes(new string('S', 300_000)); // > 256 KiB => 2 chunks
            using var ms = new MemoryStream(payload);
            var importedA = wsA.Assets.Import(ms, "diagram.txt", "text/plain");

            var hostSync = new P2PChunkSyncService(wsA.Assets, wsA.Vault.AssetsDir);
            var clientSync = new P2PChunkSyncService(wsB.Assets, wsB.Vault.AssetsDir);

            Assert.False(clientSync.HasLocalAsset(importedA.Hash));

            var synced = await clientSync.SyncAssetAsync(
                importedA.Hash,
                (req, _) => Task.FromResult(hostSync.HandleManifestRequest(req)),
                (req, _) => Task.FromResult(hostSync.HandleChunkDataRequest(req)));

            Assert.NotNull(synced);
            Assert.Equal(importedA.Hash, synced!.Hash);
            Assert.True(clientSync.HasLocalAsset(importedA.Hash));

            // Now test corrupt chunk rejection on a fresh client vault
            var dirC = Path.Combine(Path.GetTempPath(), "skalda-p2p-c-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var wsC = Workspace.Create(dirC, "CorruptClient");
                var clientC = new P2PChunkSyncService(wsC.Assets, wsC.Vault.AssetsDir);
                await Assert.ThrowsAsync<InvalidDataException>(() => clientC.SyncAssetAsync(
                    importedA.Hash,
                    (req, _) => Task.FromResult(hostSync.HandleManifestRequest(req)),
                    (req, _) =>
                    {
                        var resp = hostSync.HandleChunkDataRequest(req);
                        var bytes = Convert.FromBase64String(resp.DataBase64!);
                        bytes[0] ^= 0xFF; // corrupt byte
                        return Task.FromResult(resp with { DataBase64 = Convert.ToBase64String(bytes) });
                    }));
            }
            finally
            {
                if (Directory.Exists(dirC)) Directory.Delete(dirC, true);
            }

            // Path traversal / invalid hash rejected
            Assert.False(P2PChunkSyncService.IsValidSha256Hex("../../../etc/passwd"));
        }
        finally
        {
            if (Directory.Exists(dirA)) Directory.Delete(dirA, true);
            if (Directory.Exists(dirB)) Directory.Delete(dirB, true);
        }
    }
}

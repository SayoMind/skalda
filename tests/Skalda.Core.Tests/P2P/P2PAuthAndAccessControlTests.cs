using Skalda.Core.Identity;
using Skalda.Core.P2P;

namespace Skalda.Core.Tests.P2P;

public sealed class P2PAuthAndAccessControlTests
{
    private static AuthorInfo MakeSignedAuthor(string id, string name, string? domainAccount = null)
    {
        var seed = Ed25519.GenerateSeed();
        var pub = Convert.ToBase64String(Ed25519.GetPublicKey(seed));
        return new AuthorInfo(id, name, domainAccount, pub, msg => Ed25519.Sign(seed, msg));
    }

    [Fact]
    public void AnonymousUser_CannotStartHostOrShare()
    {
        var coord = new P2PCoordinator("anon-node");
        coord.SetAuthor(AuthorInfo.Anonymous);

        Assert.False(coord.IsAuthenticatedProfile);
        Assert.Throws<InvalidOperationException>(() => coord.StartHost(0, enableDiscovery: false));
        Assert.Throws<InvalidOperationException>(() => coord.ShareSection(new SharePolicy { SectionPageId = "p1", SectionTitle = "S1" }));
    }

    [Fact]
    public async Task MutualEd25519Auth_ManualApproval_ReadOnlyEnforced_AndKickRevokes()
    {
        await using var host = new P2PCoordinator("host-1");
        await using var client = new P2PCoordinator("client-1");

        var hostAuthor = MakeSignedAuthor("host-1", "Host User", @"CORP\host");
        var clientAuthor = MakeSignedAuthor("client-1", "Client User", @"CORP\client");
        host.SetAuthor(hostAuthor, ["Domain Users"]);
        client.SetAuthor(clientAuthor, ["Domain Users"]);

        host.ShareSection(new SharePolicy
        {
            SectionPageId = "sec-1",
            SectionTitle = "Engineering",
            AdmissionMode = ShareAdmissionMode.ManualApproval,
            DefaultAccess = ShareAccessLevel.ReadOnly
        });
        host.StartHost(0, enableDiscovery: false);

        var requestArrived = new TaskCompletionSource<PendingAccessRequest>();
        host.AccessRequested += req => requestArrived.TrySetResult(req);

        var connectTask = client.ConnectToPeerAsync("127.0.0.1", host.BoundPort, "sec-1");
        var pending = await requestArrived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Client User", pending.Peer.DisplayName);
        Assert.Equal(@"CORP\client", pending.Peer.DomainAccount);

        await host.ResolvePendingRequestAsync(pending.RequestId, grant: true, ShareAccessLevel.ReadOnly);
        var session = await connectTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ShareAccessLevel.ReadOnly, session.AccessLevel);

        // ReadOnly peer tries to mutate host CRDT -> host rejects it
        var rogueOp = client.Crdt.CreateBlockInsert("sec-1", "sec-1", "rogue-blk", null, "a0", "paragraph", "client-1", "Client User", @"CORP\client");
        var activeSessions = host.GetActiveSessions();
        Assert.Single(activeSessions);
        await Task.Delay(150);
        Assert.Null(host.Crdt.GetBlock("rogue-blk"));

        // Kick revokes access immediately
        var kickedTcs = new TaskCompletionSource<string>();
        client.KickedFromHost += (_, reason) => kickedTcs.TrySetResult(reason);
        await host.KickPeerAsync(activeSessions[0].SessionId, "Access revoked");
        var kickReason = await kickedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Access revoked", kickReason);
        Assert.Empty(host.GetActiveSessions());
    }

    [Fact]
    public async Task AdDomainAndGroup_AutoAdmitsMatchingPeer()
    {
        await using var host = new P2PCoordinator("host-ad");
        await using var client = new P2PCoordinator("client-ad");

        host.SetAuthor(MakeSignedAuthor("host-ad", "Owner", @"CORP\owner"), ["CORP\\Admins"]);
        client.SetAuthor(MakeSignedAuthor("client-ad", "Member", @"CORP\member"), ["CORP\\Engineering", "CORP\\Domain Users"]);

        host.ShareSection(new SharePolicy
        {
            SectionPageId = "sec-ad",
            SectionTitle = "AD Shared",
            AdmissionMode = ShareAdmissionMode.AdDomainOrGroup,
            DefaultAccess = ShareAccessLevel.Edit,
            AllowedDomain = "CORP",
            AllowedGroup = "CORP\\Engineering"
        });
        host.StartHost(0, enableDiscovery: false);

        var session = await client.ConnectToPeerAsync("127.0.0.1", host.BoundPort, "sec-ad").WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ShareAccessLevel.Edit, session.AccessLevel);
    }
}

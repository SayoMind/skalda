using System.Text;
using Skalda.Core.Identity;

namespace Skalda.Core.Tests.Identity;

public class Ed25519Tests
{
    private static byte[] Hex(string s) => Convert.FromHexString(s);

    [Fact]
    public void Rfc8032_Vector1_EmptyMessage()
    {
        var seed = Hex("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
        var pub = Hex("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
        var sig = Hex("e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b");
        Assert.Equal(pub, Ed25519.GetPublicKey(seed));
        Assert.Equal(sig, Ed25519.Sign(seed, []));
        Assert.True(Ed25519.Verify(pub, [], sig));
    }

    [Fact]
    public void Rfc8032_Vector2_OneByte()
    {
        var seed = Hex("4ccd089b28ff96da9db6c346ec114e0f5b8a319f35aba624da8cf6ed4fb8a6fb");
        var pub = Hex("3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c");
        var sig = Hex("92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00");
        Assert.Equal(pub, Ed25519.GetPublicKey(seed));
        Assert.Equal(sig, Ed25519.Sign(seed, [0x72]));
        Assert.True(Ed25519.Verify(pub, [0x72], sig));
    }

    [Fact]
    public void SignAndVerify_RoundTrip_AndTamperingIsRejected()
    {
        var seed = Ed25519.GenerateSeed();
        var pub = Ed25519.GetPublicKey(seed);
        var msg = Encoding.UTF8.GetBytes("edit: hello, мир");
        var sig = Ed25519.Sign(seed, msg);

        Assert.True(Ed25519.Verify(pub, msg, sig));
        Assert.False(Ed25519.Verify(pub, Encoding.UTF8.GetBytes("edit: hello, мир!"), sig));

        var badSig = (byte[])sig.Clone();
        badSig[10] ^= 1;
        Assert.False(Ed25519.Verify(pub, msg, badSig));

        var otherPub = Ed25519.GetPublicKey(Ed25519.GenerateSeed());
        Assert.False(Ed25519.Verify(otherPub, msg, sig));
        Assert.False(Ed25519.Verify(pub, msg, sig[..63]));
        Assert.False(Ed25519.Verify(pub[..31], msg, sig));
    }

    [Fact]
    public void SignatureWithOversizedS_IsRejected()
    {
        var seed = Ed25519.GenerateSeed();
        var pub = Ed25519.GetPublicKey(seed);
        var sig = Ed25519.Sign(seed, [1, 2, 3]);
        for (var i = 32; i < 64; i++) sig[i] = 0xff;
        Assert.False(Ed25519.Verify(pub, [1, 2, 3], sig));
    }
}

public class DomainNameTests
{
    [Theory]
    [InlineData(@"CORP\alice", AccountNameForm.DownLevel, "alice", "CORP", @"CORP\alice")]
    [InlineData(@"corp\Bob", AccountNameForm.DownLevel, "Bob", "corp", @"CORP\Bob")]
    [InlineData("alice@corp.example.local", AccountNameForm.UserPrincipalName, "alice", "corp.example.local", @"CORP\alice")]
    [InlineData("  alice@SAMBA.lan ", AccountNameForm.UserPrincipalName, "alice", "SAMBA.lan", @"SAMBA\alice")]
    [InlineData("plainuser", AccountNameForm.Plain, "plainuser", null, "plainuser")]
    public void Parses_ValidNames(string input, AccountNameForm form, string user, string? domain, string canonical)
    {
        Assert.True(DomainAccountName.TryParse(input, out var n));
        Assert.Equal(form, n!.Form);
        Assert.Equal(user, n.UserName);
        Assert.Equal(domain, n.Domain);
        Assert.Equal(canonical, n.Canonical);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"CORP\")]
    [InlineData(@"\alice")]
    [InlineData("@corp.local")]
    [InlineData("alice@")]
    [InlineData(@"A\B\C")]
    [InlineData(@"CORP\al:ice")]
    [InlineData(@"CORP\alice@corp.local")]
    [InlineData("alice@-bad.local")]
    [InlineData("alice@bad..local")]
    [InlineData("a b@corp.local")]
    [InlineData(@"WAYTOOLONGNETBIOSDOMAIN\alice")]
    [InlineData(@"CORP\ThisUserNameIsLongerThanTwenty")]
    public void Rejects_InvalidNames(string input)
    {
        Assert.False(DomainAccountName.TryParse(input, out _));
        Assert.Throws<FormatException>(() => DomainAccountName.Parse(input));
    }

    [Fact]
    public void Upn_IsLowerCasedAndExposed()
    {
        var n = DomainAccountName.Parse("Alice@Corp.Local");
        Assert.Equal("Alice@corp.local", n.UserPrincipalName);
        Assert.Null(DomainAccountName.Parse(@"CORP\alice").UserPrincipalName);
    }
}

public class SecurityIdTests
{
    private const string UserSid = "S-1-5-21-3623811015-3361044348-30300820-1013";

    [Fact]
    public void Parses_DomainUserSid()
    {
        var sid = SecurityId.Parse(UserSid);
        Assert.Equal(5, sid.Authority);
        Assert.True(sid.IsDomainOrMachine);
        Assert.True(sid.IsDomainAccount);
        Assert.Equal(1013u, sid.Rid);
        Assert.Equal("S-1-5-21-3623811015-3361044348-30300820", sid.DomainIdentifier);
        Assert.Equal(UserSid, sid.ToString());
    }

    [Fact]
    public void SameDomain_ComparesTheDomainPartOnly()
    {
        var a = SecurityId.Parse(UserSid);
        var b = SecurityId.Parse("S-1-5-21-3623811015-3361044348-30300820-500");
        var c = SecurityId.Parse("S-1-5-21-1-2-3-500");
        Assert.True(a.IsSameDomain(b));
        Assert.False(a.IsSameDomain(c));
    }

    [Fact]
    public void WellKnownSids_AreNotDomainAccounts()
    {
        var system = SecurityId.Parse("S-1-5-18");
        Assert.False(system.IsDomainOrMachine);
        Assert.Null(system.Rid);
        Assert.Equal("SYSTEM", SecurityId.WellKnownName("S-1-5-18"));
        Assert.Null(SecurityId.WellKnownName(UserSid));
        Assert.Equal(0u, SecurityId.Parse("S-1-1-0").SubAuthorities[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("S-1")]
    [InlineData("S-2-5-21-1")]
    [InlineData("S-1-5-21-abc")]
    [InlineData("S-1-5-21--1")]
    [InlineData("S-1-5-021-1")]
    [InlineData("S-1-5-21-4294967296")]
    [InlineData("X-1-5-21-1")]
    [InlineData("S-1-5-1-2-3-4-5-6-7-8-9-10-11-12-13-14-15-16")]
    public void Rejects_InvalidSids(string s) => Assert.False(SecurityId.TryParse(s, out _));

    [Fact]
    public void Binary_RoundTrip_MatchesObjectSidLayout()
    {
        var sid = SecurityId.Parse(UserSid);
        var bin = sid.ToBinary();
        Assert.Equal(8 + 4 * 5, bin.Length);
        Assert.Equal(1, bin[0]);
        Assert.Equal(5, bin[1]);
        Assert.Equal([0, 0, 0, 0, 0, 5], bin[2..8]);
        Assert.True(SecurityId.TryFromBinary(bin, out var back));
        Assert.Equal(sid.ToString(), back!.ToString());
        Assert.False(SecurityId.TryFromBinary(bin[..10], out _));
    }
}

public class IdentityServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "skalda-tests", Guid.NewGuid().ToString("N"));
    private string ProfilesPath => Path.Combine(_dir, "profiles.json");

    private sealed class FakeDomain : IDomainProvider
    {
        public bool Joined = true;
        public DomainUser? Current = new(@"CORP\alice", "alice@corp.local", "Alice Liddell", "S-1-5-21-1-2-3-1100", ["CORP\\Domain Users", "CORP\\Editors"]);
        public DomainInfo GetDomainInfo() => new(Joined, Joined ? "corp.local" : null);
        public DomainUser? GetCurrentUser() => Current;
        public DomainUser? Authenticate(string login, string password, string? server = null) =>
            password == "right" ? new DomainUser(@"CORP\bob", "bob@corp.local", "Bob", "S-1-5-21-1-2-3-1200", []) : null;
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private IdentityService Make(IDomainProvider? d = null) => new(ProfilesPath, new PlainSecretProtector(), d);

    [Fact]
    public void LocalProfile_GetsKeyPair_AndSignsVerifiably()
    {
        var svc = Make();
        var p = svc.CreateLocalProfile("Ada Lovelace", "ada", "🦊", null);
        Assert.Equal(ProfileKind.Local, p.Kind);
        Assert.Equal("ada", p.DisplayName);
        Assert.Same(p, svc.Current);

        var data = Encoding.UTF8.GetBytes("payload");
        var sig = svc.Sign(data);
        Assert.True(Ed25519.Verify(Convert.FromBase64String(p.PublicKey), data, sig));
        Assert.Equal(p.Id, svc.CurrentAuthor.Id);
    }

    [Fact]
    public void Profiles_SurviveRestart_AndSeedIsProtected()
    {
        var protector = new XorProtector();
        var svc = new IdentityService(ProfilesPath, protector);
        var p = svc.CreateLocalProfile("Ada", null, null, null);
        var seed = svc.UnprotectSeed(p);

        Assert.DoesNotContain(Convert.ToBase64String(seed), File.ReadAllText(ProfilesPath));
        var again = new IdentityService(ProfilesPath, protector);
        Assert.Equal(p.Id, again.Current!.Id);
        Assert.Equal(seed, again.UnprotectSeed(again.Current));
    }

    private sealed class XorProtector : ISecretProtector
    {
        public byte[] Protect(byte[] d) => d.Select(b => (byte)(b ^ 0x5a)).Append((byte)1).ToArray();
        public byte[] Unprotect(byte[] d) => d[..^1].Select(b => (byte)(b ^ 0x5a)).ToArray();
    }

    [Fact]
    public void Pin_IsRequiredToSwitchBack()
    {
        var svc = Make();
        var a = svc.CreateLocalProfile("A", null, null, "1234");
        var b = svc.CreateLocalProfile("B", null, null, null);
        Assert.Equal(b.Id, svc.Current!.Id);

        Assert.Throws<IdentityException>(() => svc.SwitchTo(a.Id));
        Assert.Throws<IdentityException>(() => svc.SwitchTo(a.Id, "0000"));
        svc.SwitchTo(a.Id, "1234");
        Assert.Equal(a.Id, svc.Current!.Id);
        Assert.DoesNotContain("1234", File.ReadAllText(ProfilesPath));
    }

    [Fact]
    public void DomainUser_Current_IsAdoptedOnce_WithSidAndGroups()
    {
        var svc = Make(new FakeDomain());
        var p1 = svc.SignInWithCurrentDomainUser();
        var p2 = svc.SignInWithCurrentDomainUser();
        Assert.Same(p1, p2);
        Assert.Single(svc.Profiles);
        Assert.Equal(ProfileKind.Domain, p1.Kind);
        Assert.Equal(@"CORP\alice", p1.DomainAccount);
        Assert.Equal("S-1-5-21-1-2-3-1100", p1.Sid);
        Assert.Contains(@"CORP\Editors", p1.Groups);
        Assert.Equal("S-1-5-21-1-2-3-1100", svc.CurrentAuthor.Id); // identified by SID
        Assert.Equal(@"CORP\alice", svc.CurrentAuthor.DomainAccount);
    }

    [Fact]
    public void DomainCredentials_AreChecked_AndPasswordIsNeverStored()
    {
        var svc = Make(new FakeDomain());
        Assert.Throws<IdentityException>(() => svc.SignInWithDomainCredentials(@"CORP\bob", "wrong"));
        Assert.Throws<IdentityException>(() => svc.SignInWithDomainCredentials("bob", "right")); // no domain part
        Assert.Throws<IdentityException>(() => svc.SignInWithDomainCredentials(@"CORP\bob", ""));
        Assert.Empty(svc.Profiles);

        var p = svc.SignInWithDomainCredentials(@"CORP\bob", "right");
        Assert.Equal(@"CORP\bob", p.DomainAccount);
        Assert.DoesNotContain("right", File.ReadAllText(ProfilesPath));
    }

    [Fact]
    public void NotJoined_RefusesIntegratedSignIn()
    {
        var svc = Make(new FakeDomain { Joined = false });
        Assert.False(svc.GetDomainInfo().IsJoined);
        Assert.Throws<IdentityException>(() => svc.SignInWithCurrentDomainUser());
        Assert.False(Make().GetDomainInfo().IsJoined);
    }

    [Fact]
    public void Delete_SignOut_AndCorruptFileRecovery()
    {
        var svc = Make();
        var p = svc.CreateLocalProfile("A", null, null, null);
        svc.SignOut();
        Assert.Null(svc.Current);
        Assert.Equal(AuthorInfo.Anonymous, svc.CurrentAuthor);
        svc.DeleteProfile(p.Id);
        Assert.Empty(svc.Profiles);

        File.WriteAllText(ProfilesPath, "{ not json");
        Assert.Empty(Make().Profiles);
        Assert.True(File.Exists(ProfilesPath + ".bad"));
    }

    [Fact]
    public void ChangedEvent_FiresOnSwitch()
    {
        var svc = Make();
        var n = 0;
        svc.Changed += (_, _) => n++;
        var a = svc.CreateLocalProfile("A", null, null, null);
        svc.SwitchTo(a.Id);
        Assert.Equal(2, n);
    }
}

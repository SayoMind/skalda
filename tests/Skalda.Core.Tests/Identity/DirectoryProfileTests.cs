using System.Text.Json;
using Skalda.Core.Identity;

namespace Skalda.Core.Tests.Identity;

/// <summary>Group filtering, directory attributes and photo, the contact card, uploaded photos and offline refreshes.</summary>
public class DirectoryProfileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "skalda-tests", Guid.NewGuid().ToString("N"));
    private string ProfilesPath => Path.Combine(_dir, "profiles.json");
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static readonly string[] TokenGroups =
    [
        @"CORP\Domain Users", @"CORP\IT Department", "Everyone", "Все", @"NT AUTHORITY\INTERACTIVE", @"NT AUTHORITY\ИНТЕРАКТИВНЫЕ",
        "CONSOLE LOGON", "КОНСОЛЬНЫЙ ВХОД", "LOCAL", "ЛОКАЛЬНЫЕ", @"BUILTIN\Users", @"BUILTIN\Пользователи",
        @"Mandatory Label\Medium Mandatory Level", "Authentication authority asserted identity", @"NT AUTHORITY\Authenticated Users",
        @"NT AUTHORITY\This Organization", Environment.MachineName + @"\docker-users", "S-1-18-1", "S-1-5-21-111-222-333-513",
    ];

    private sealed class Directory_ : IDomainProvider
    {
        public bool Offline;
        public int Lookups;
        public DomainInfo GetDomainInfo() => new(true, "example.local");
        public DomainUser? GetCurrentUser() => new(@"CORP\alice", "alice@example.local", "alice", "S-1-5-21-111-222-333-1105", TokenGroups);
        public DomainUser? Authenticate(string login, string password, string? server = null) => null;
        public DomainUser? Lookup(string account)
        {
            Lookups++;
            if (Offline) throw new IdentityException(IdentityException.Unreachable, "The server is not operational.");
            return new DomainUser(@"CORP\alice", "alice@example.local", "Alice Ivanova", "S-1-5-21-111-222-333-1105", [@"CORP\Domain Users", @"CORP\Developers"])
            {
                Details = new DirectoryDetails("Alice Ivanova", "alice@example.local", "Lead developer", "IT", "Example Org", "+7 495 000-00-00", "+7 900 000-00-00", "Room 214"),
                Photo = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3],
            };
        }
    }

    [Fact]
    public void GroupClassifier_KeepsRealDomainGroups_AndHidesWindowsTokens()
    {
        var (groups, system) = GroupClassifier.Split(TokenGroups, Environment.MachineName);
        Assert.Equal([@"CORP\Domain Users", @"CORP\IT Department", "S-1-5-21-111-222-333-513"], groups);
        Assert.Contains("КОНСОЛЬНЫЙ ВХОД", system);
        Assert.Contains("Все", system);
        Assert.Contains(@"NT AUTHORITY\ИНТЕРАКТИВНЫЕ", system);
        Assert.Contains(Environment.MachineName + @"\docker-users", system);
        Assert.Contains("S-1-18-1", system);
        Assert.Equal(TokenGroups.Length, groups.Count + system.Count);
        // the SID decides when it is known
        Assert.True(GroupClassifier.IsSystemToken(@"CORP\Whatever", "S-1-5-32-545"));
        Assert.False(GroupClassifier.IsSystemToken(@"CORP\Whatever", "S-1-5-21-1-2-3-4000"));
    }

    [Fact]
    public void CancelledRefreshDoesNotCallDirectoryOrWriteCache()
    {
        var dir = new Directory_();
        var svc = new IdentityService(ProfilesPath, new PlainSecretProtector(), dir);
        var profile = svc.SignInWithCurrentDomainUser();
        var before = File.ReadAllBytes(ProfilesPath);
        Assert.Throws<OperationCanceledException>(() => svc.RefreshFromDirectory(profile.Id, new CancellationToken(true)));
        Assert.Equal(0, dir.Lookups);
        Assert.Equal(before, File.ReadAllBytes(ProfilesPath));
    }

    [Fact]
    public void WindowsSignIn_SplitsGroups_ThenRefreshCachesAttributesAndPhoto()
    {
        var dir = new Directory_();
        var svc = new IdentityService(ProfilesPath, new PlainSecretProtector(), dir);
        var p = svc.SignInWithCurrentDomainUser();
        Assert.Equal([@"CORP\Domain Users", @"CORP\IT Department", "S-1-5-21-111-222-333-513"], p.Groups);
        Assert.Contains("КОНСОЛЬНЫЙ ВХОД", p.SystemGroups);
        Assert.DoesNotContain(p.Groups, g => g.StartsWith("NT AUTHORITY", StringComparison.Ordinal));

        p = svc.RefreshFromDirectory(p.Id);
        Assert.Equal("Alice Ivanova", p.Name);
        Assert.Equal("Lead developer", p.EffectiveTitle);
        Assert.Equal("IT", p.EffectiveDepartment);
        Assert.Equal("Example Org", p.EffectiveCompany);
        Assert.Equal("alice@example.local", p.EffectiveEmail);
        Assert.Equal("Room 214", p.Directory!.Office);
        Assert.True(p.HasDirectoryPhoto);
        Assert.Equal(AvatarKinds.Directory, p.AvatarKind); // the directory photo becomes the default avatar
        Assert.True(File.Exists(svc.AvatarImagePath(p)!));
    }

    [Fact]
    public void AnUnreachableDomainController_KeepsTheCachedCard_AndSaysWhy()
    {
        var dir = new Directory_();
        var svc = new IdentityService(ProfilesPath, new PlainSecretProtector(), dir);
        var p = svc.SignInWithCurrentDomainUser();
        svc.RefreshFromDirectory(p.Id);
        dir.Offline = true;
        var ex = Assert.Throws<IdentityException>(() => svc.RefreshFromDirectory(p.Id));
        Assert.Equal(IdentityException.Unreachable, ex.Code);

        // a restart without the domain controller: the card opens from the cache
        var again = new IdentityService(ProfilesPath, new PlainSecretProtector(), dir);
        Assert.Equal("Lead developer", again.Current!.EffectiveTitle);
        Assert.Equal("Alice Ivanova", again.Current.DisplayName);
    }

    [Fact]
    public void LocalValues_OverrideTheDirectory_AndARejectedEditChangesNothing()
    {
        var svc = new IdentityService(ProfilesPath, new PlainSecretProtector(), new Directory_());
        var p = svc.SignInWithCurrentDomainUser();
        svc.RefreshFromDirectory(p.Id);
        svc.UpdateProfile(p.Id, x => { x.Title = "Head of IT"; x.Messenger = "@alice"; x.About = "Back on Monday"; });
        Assert.Equal("Head of IT", svc.Current!.EffectiveTitle);
        Assert.Equal("@alice", svc.Current.Messenger);

        var ex = Assert.Throws<IdentityException>(() => svc.UpdateProfile(p.Id, x => { x.Name = " "; x.Messenger = "lost"; }));
        Assert.Equal(IdentityException.NameRequired, ex.Code);
        Assert.Equal("@alice", svc.Current!.Messenger);
        Assert.Equal("Alice Ivanova", svc.Current.Name);
    }

    [Fact]
    public void UploadedPhoto_IsStoredWithItsHash_AndCanBeResetToEmojiOrDirectory()
    {
        var svc = new IdentityService(ProfilesPath, new PlainSecretProtector(), new Directory_());
        var p = svc.SignInWithCurrentDomainUser();
        svc.RefreshFromDirectory(p.Id);
        var big = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 };
        svc.SetPhoto(p.Id, big, [0x89, 0x50, 0x4E, 0x47, 9]);
        var cur = svc.Current!;
        Assert.Equal(AvatarKinds.Photo, cur.AvatarKind);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(big)).ToLowerInvariant(), cur.PhotoHash);
        Assert.EndsWith("photo-64.png", svc.AvatarImagePath(cur, small: true));
        Assert.Equal(big, File.ReadAllBytes(svc.AvatarImagePath(cur)!));

        // a later directory refresh does not replace a photo the user chose
        svc.RefreshFromDirectory(p.Id);
        Assert.Equal(AvatarKinds.Photo, svc.Current!.AvatarKind);

        svc.ResetPhoto(p.Id, useDirectoryPhoto: true);
        Assert.Equal(AvatarKinds.Directory, svc.Current!.AvatarKind);
        Assert.Null(svc.Current.PhotoHash);
        svc.ResetPhoto(p.Id, useDirectoryPhoto: false);
        Assert.Equal(AvatarKinds.Emoji, svc.Current!.AvatarKind);
        Assert.Null(svc.AvatarImagePath(svc.Current));
    }

    [Fact]
    public void ProfilesSavedByOlderVersions_GetTheirGroupsCleanedOnLoad()
    {
        Directory.CreateDirectory(_dir);
        var legacy = new { CurrentId = "x", Profiles = new[] { new { Id = "x", Kind = 1, Name = "Old", DomainAccount = @"CORP\old", Groups = TokenGroups } } };
        File.WriteAllText(ProfilesPath, JsonSerializer.Serialize(legacy));
        var svc = new IdentityService(ProfilesPath, new PlainSecretProtector());
        Assert.DoesNotContain("КОНСОЛЬНЫЙ ВХОД", svc.Current!.Groups);
        Assert.Contains("КОНСОЛЬНЫЙ ВХОД", svc.Current.SystemGroups);
    }
}

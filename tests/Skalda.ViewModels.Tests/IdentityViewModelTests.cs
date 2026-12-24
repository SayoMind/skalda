using Skalda.Core.Identity;

namespace Skalda.ViewModels.Tests;

/// <summary>The Accounts page logic: profile creation through the form, PIN switching, and every way a domain can fail.</summary>
public class IdentityViewModelTests
{
    /// <summary>A domain provider whose every call does what the test says (throw, hang, refuse…).</summary>
    private sealed class ScriptedDomain : IDomainProvider
    {
        public Func<DomainInfo> Info { get; set; } = () => new DomainInfo(false, null);
        public Func<DomainUser?> Current { get; set; } = () => null;
        public Func<string, string, string?, DomainUser?> Auth { get; set; } = (_, _, _) => null;
        public string? LastServer { get; private set; }
        public DomainInfo GetDomainInfo() => Info();
        public DomainUser? GetCurrentUser() => Current();
        public DomainUser? Authenticate(string login, string password, string? server = null) { LastServer = server; return Auth(login, password, server); }
    }

    [Fact]
    public async Task CreateProfile_OpensTheForm_CreatesSignsInAndUpdatesTheStatus()
    {
        using var h = new Harness();
        var id = h.Main.Identity;
        Assert.Equal("Not signed in", id.StatusText);
        Assert.Equal("👤", id.Avatar);

        h.Dialogs.ProfileFormResult = new ProfileForm("Ada Lovelace", "ada", "🦊", null);
        await id.CreateLocalCommand.ExecuteAsync(null);

        Assert.Equal(1, h.Dialogs.ProfileFormShown);
        Assert.Equal("Local profile: ada", id.StatusText);
        Assert.Equal("🦊", id.Avatar);
        Assert.Equal("Signed in as ada.", id.Message);
        Assert.False(id.IsError);
        Assert.Equal("ada", h.Main.Workspace.Author.Name);
        Assert.NotNull(h.Main.Workspace.Author.Sign);
        Assert.True(File.Exists(Path.Combine(h.SettingsDir, "profiles.json")));
    }

    [Fact]
    public async Task SidebarCard_ShowsNameAndShortId_ForEachKindOfAccount()
    {
        using var h = new Harness(new ScriptedDomain
        {
            Info = () => new DomainInfo(true, "example.local"),
            Current = () => new DomainUser(@"CORP\alice", "alice@example.local", "Alice Ivanova", "S-1-5-21-1-2-3-1105", [@"CORP\Domain Users"]),
        });
        var id = h.Main.Identity;
        Assert.Equal("Not signed in", id.CardTitle);
        Assert.Equal("Click to sign in", id.CardSubtitle);
        Assert.Equal("", id.AccountBadge);

        h.Dialogs.ProfileFormResult = new ProfileForm("Ada Lovelace", "", "🦊", null);
        await id.CreateLocalCommand.ExecuteAsync(null);
        Assert.Equal("Ada Lovelace", id.CardTitle);
        Assert.Equal("Local profile", id.CardSubtitle);
        Assert.Equal("", id.AccountBadge);

        await id.DomainInfoLoaded;
        await id.UseWindowsAccountCommand.ExecuteAsync(null);
        Assert.Equal("Alice Ivanova", id.CardTitle);   // the display name, not "Domain user CORP\alice"
        Assert.Equal(@"CORP\alice", id.CardSubtitle);   // the short id on its own line
        Assert.Equal("", id.AccountBadge);
        Assert.Contains(@"CORP\alice", id.StatusText); // the full status stays for screen readers
    }

    [Fact]
    public async Task CreateProfile_Cancelled_ChangesNothing()
    {
        using var h = new Harness();
        h.Dialogs.ProfileFormResult = null;
        await h.Main.Identity.CreateLocalCommand.ExecuteAsync(null);
        Assert.Empty(h.Main.Identity.Profiles);
        Assert.Null(h.Main.Identity.Message);
    }

    [Fact]
    public async Task CreateProfile_ShortPin_IsATranslatedError()
    {
        using var h = new Harness();
        h.Dialogs.ProfileFormResult = new ProfileForm("A", "", "🙂", "12");
        await h.Main.Identity.CreateLocalCommand.ExecuteAsync(null);
        Assert.True(h.Main.Identity.IsError);
        Assert.Equal("A PIN has at least 4 characters.", h.Main.Identity.Message);
        Assert.Empty(h.Main.Identity.Profiles);
    }

    [Fact]
    public async Task SwitchProfile_AsksForThePin()
    {
        using var h = new Harness();
        var id = h.Main.Identity;
        h.Dialogs.ProfileFormResult = new ProfileForm("Locked", "", "🙂", "1234");
        await id.CreateLocalCommand.ExecuteAsync(null);
        h.Dialogs.ProfileFormResult = new ProfileForm("Open", "", "🙂", null);
        await id.CreateLocalCommand.ExecuteAsync(null);
        var locked = id.Profiles.Single(p => p.Title == "Locked");

        h.Dialogs.PinResult = "0000";
        await id.SwitchCommand.ExecuteAsync(locked);
        Assert.Equal("Local profile: Open", id.StatusText);
        Assert.Equal("Wrong PIN.", id.Message);

        h.Dialogs.PinResult = "1234";
        await id.SwitchCommand.ExecuteAsync(locked);
        Assert.Equal("Local profile: Locked", id.StatusText);
    }

    [Fact]
    public async Task NotJoined_WindowsSignIn_ExplainsInsteadOfFailing()
    {
        using var h = new Harness(new ScriptedDomain());
        var id = h.Main.Identity;
        await id.DomainInfoLoaded;
        Assert.False(id.DomainInfo.IsJoined);
        Assert.StartsWith("This PC is not joined to a domain", id.DomainText);

        await id.UseWindowsAccountCommand.ExecuteAsync(null);
        Assert.True(id.IsError);
        Assert.StartsWith("This PC is not joined to a domain.", id.Message);
        Assert.False(id.IsBusy);
    }

    [Fact]
    public async Task DomainInfo_ThatThrows_IsTreatedAsNotJoined()
    {
        using var h = new Harness(new ScriptedDomain { Info = () => throw new System.Runtime.InteropServices.COMException("RPC server unavailable") });
        await h.Main.Identity.DomainInfoLoaded;
        Assert.False(h.Main.Identity.DomainInfo.IsJoined);
    }

    [Fact]
    public async Task UnreachableController_IsReported_WithTheServerTheUserTyped()
    {
        var domain = new ScriptedDomain { Auth = (_, _, _) => throw new IdentityException(IdentityException.Unreachable, "The server is not operational.") };
        using var h = new Harness(domain);
        var id = h.Main.Identity;
        id.DomainLogin = @"CORP\bob";
        id.DomainPassword = "secret";
        id.DomainServer = " dc1.corp.local ";
        await id.SignInDomainCommand.ExecuteAsync(null);

        Assert.Equal("dc1.corp.local", domain.LastServer);
        Assert.True(id.IsError);
        Assert.Equal("The domain controller cannot be reached (The server is not operational.). Check the network, or enter the server name.", id.Message);
        Assert.Equal("", id.DomainPassword);
        Assert.False(id.HasUser);
    }

    [Fact]
    public async Task UnexpectedProviderException_NeverEscapes()
    {
        var domain = new ScriptedDomain
        {
            Info = () => new DomainInfo(true, "corp.local"),
            Current = () => throw new PlatformNotSupportedException("no directory services"),
            Auth = (_, _, _) => throw new InvalidCastException("bad COM object"),
        };
        using var h = new Harness(domain);
        var id = h.Main.Identity;

        await id.UseWindowsAccountCommand.ExecuteAsync(null);
        Assert.True(id.IsError);
        Assert.Contains("no directory services", id.Message);

        id.DomainLogin = "bob@corp.local";
        id.DomainPassword = "x";
        await id.SignInDomainCommand.ExecuteAsync(null);
        Assert.Contains("bad COM object", id.Message);
        Assert.False(id.IsBusy);
    }

    [Fact]
    public async Task HangingController_TimesOut()
    {
        var release = new ManualResetEventSlim();
        var domain = new ScriptedDomain { Auth = (_, _, _) => { release.Wait(TimeSpan.FromSeconds(10)); return null; } };
        using var h = new Harness(domain);
        var id = h.Main.Identity;
        id.DomainTimeout = TimeSpan.FromMilliseconds(200);
        id.DomainLogin = @"CORP\bob";
        id.DomainPassword = "x";
        await id.SignInDomainCommand.ExecuteAsync(null);
        release.Set();

        Assert.True(id.IsError);
        Assert.Equal("The domain did not answer within 1 seconds. Check the network, or enter the server name.", id.Message);
        Assert.False(id.IsBusy);
    }

    [Fact]
    public async Task BadLoginFormat_AndRejectedPassword_AreTranslated()
    {
        using var h = new Harness(new ScriptedDomain());
        var id = h.Main.Identity;
        id.DomainLogin = "bob";
        id.DomainPassword = "x";
        await id.SignInDomainCommand.ExecuteAsync(null);
        Assert.Equal(@"Enter the login as user@domain.local or DOMAIN\user.", id.Message);

        id.DomainLogin = @"CORP\bob";
        id.DomainPassword = "wrong";
        await id.SignInDomainCommand.ExecuteAsync(null);
        Assert.Equal("The domain rejected the user name or password.", id.Message);
    }
}

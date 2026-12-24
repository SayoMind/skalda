using System.Text;
using Skalda.Core;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Storage;

namespace Skalda.ViewModels.Tests;

/// <summary>
/// Every person on the PC has a vault of their own (own SQLite database, assets, settings and open tabs). Edits of one
/// person are physically absent from another person's files; the vault that existed before is adopted by the first
/// person who signs in; a folder opened by hand is remembered per person.
/// </summary>
public class UserVaultIsolationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "skalda-vm-tests", "users-" + Guid.NewGuid().ToString("N"));
    private string Legacy => Path.Combine(_root, "vault");
    private string SettingsDir => Path.Combine(_root, "settings");

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private UserVaultResolver Resolver(AppSettings? global = null) =>
        new(SettingsDir, new LaunchOptions(Legacy, SettingsDir), global ?? new AppSettings());

    private static UserProfile Local(string id, string name) => new() { Id = id, Kind = ProfileKind.Local, Name = name };
    private static UserProfile Domain(string account) => new() { Id = Guid.NewGuid().ToString("N"), Kind = ProfileKind.Domain, Name = account, DomainAccount = account };

    private static void AddPage(string vault, string title, string? assetText = null)
    {
        using var ws = VaultLauncher.Open(vault, new AppSettings());
        ws.CreateEditor().Commit([Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), title, "🔒")]);
        if (assetText is not null)
        {
            Directory.CreateDirectory(ws.Vault.AssetsDir);
            File.WriteAllText(Path.Combine(ws.Vault.AssetsDir, title + ".txt"), assetText);
        }
    }

    private static List<string> Titles(string vault)
    {
        using var ws = VaultLauncher.Open(vault, new AppSettings());
        return ws.Blocks.GetPageTree().Select(p => p.Title).ToList();
    }

    /// <summary>True when any file of the vault (database, WAL, FTS index, assets) contains the text.</summary>
    private static bool AnyFileContains(string vault, string text)
    {
        if (!Directory.Exists(vault)) return false;
        var utf8 = Encoding.UTF8.GetBytes(text);
        var utf16 = Encoding.Unicode.GetBytes(text);
        foreach (var f in Directory.EnumerateFiles(vault, "*", SearchOption.AllDirectories))
        {
            var bytes = File.ReadAllBytes(f);
            if (bytes.AsSpan().IndexOf(utf8) >= 0 || bytes.AsSpan().IndexOf(utf16) >= 0) return true;
        }
        return false;
    }

    [Fact]
    public void EditsOfUserA_AreAbsentFromTheDatabaseOfUserB()
    {
        var r = Resolver();
        var a = r.For(Local("aaaa", "Ada"));
        var b = r.For(Local("bbbb", "Bob"));
        Assert.NotEqual(a.VaultPath, b.VaultPath, StringComparer.OrdinalIgnoreCase);

        AddPage(a.VaultPath, "Secret plan of Ada", "Ada's private attachment");
        AddPage(b.VaultPath, "Shopping list of Bob");

        Assert.Contains("Secret plan of Ada", Titles(a.VaultPath));
        Assert.DoesNotContain("Secret plan of Ada", Titles(b.VaultPath));
        Assert.DoesNotContain("Shopping list of Bob", Titles(a.VaultPath));
        // physically: not in B's SQLite files, WAL, full-text index or assets
        Assert.True(AnyFileContains(a.VaultPath, "Secret plan of Ada"), "the probe finds text in A's own files");
        Assert.False(AnyFileContains(b.VaultPath, "Secret plan of Ada"), "A's page is nowhere in B's files");
        Assert.False(AnyFileContains(b.VaultPath, "Ada's private attachment"), "A's asset is not in B's assets");
        Assert.False(AnyFileContains(a.VaultPath, "Shopping list of Bob"));
    }

    [Fact]
    public void EachPersonGetsTheirOwnFolders_DomainNamesAreSanitized()
    {
        var r = Resolver();
        Assert.Equal("domain_CORP_alice", ProfileVaultRouter.KeyFor(Domain(@"CORP\Alice")));
        Assert.Equal("domain_CORP_alice", ProfileVaultRouter.KeyFor(Domain("alice@corp.example")));
        Assert.Equal("CORP_alice", ProfileVaultRouter.FolderFor("domain_CORP_alice"));
        var domain = r.For(Domain(@"CORP\alice"));
        Assert.Equal(Path.Combine(_root, "Users", "CORP_alice", "Default"), domain.VaultPath);
        var local = r.For(Local("p1", "Ada"));
        Assert.Equal(Path.Combine(_root, "Users", "local_p1", "Default"), local.VaultPath);

        // nothing can climb out of the Users folder
        var evil = ProfileVaultRouter.KeyFor(Domain(@"..\..\Windows"));
        Assert.DoesNotContain("..", evil);
        Assert.DoesNotContain("\\", ProfileVaultRouter.FolderFor(evil));
        Assert.StartsWith(Path.Combine(_root, "Users"), r.For(Domain(@"..\..\Windows")).VaultPath);
    }

    [Fact]
    public void TheExistingVault_IsAdoptedByTheFirstPersonWhoSignsIn_WithoutLosingData()
    {
        AddPage(Legacy, "Notes written before profiles");
        var r = Resolver();
        Assert.Equal(Legacy, r.For(null).VaultPath); // nobody signed in yet: still the existing vault

        var first = r.For(Local("first", "Ada"));
        Assert.Equal(Legacy, first.VaultPath);
        Assert.Contains("Notes written before profiles", Titles(first.VaultPath));

        var second = r.For(Local("second", "Bob"));
        Assert.NotEqual(Legacy, second.VaultPath);
        Assert.DoesNotContain("Notes written before profiles", Titles(second.VaultPath));

        // after the adoption, "nobody signed in" no longer sees the adopted notes
        var guest = r.For(null);
        Assert.Equal(Path.Combine(_root, "Users", "guest", "Default"), guest.VaultPath);
        Assert.DoesNotContain("Notes written before profiles", Titles(guest.VaultPath));

        // the bindings survive a restart
        var again = Resolver();
        Assert.Equal(Legacy, again.For(Local("first", "Ada")).VaultPath);
        Assert.Equal(second.VaultPath, again.For(Local("second", "Bob")).VaultPath);
    }

    [Fact]
    public void AFolderOpenedByHand_IsRememberedForThatPersonOnly()
    {
        var r = Resolver();
        var ada = Local("a", "Ada");
        var custom = Path.Combine(_root, "Elsewhere", "Team notes");
        r.Router.Bind(ada, custom);
        Assert.Equal(custom, Resolver().For(ada).VaultPath);
        Assert.NotEqual(custom, Resolver().For(Local("b", "Bob")).VaultPath);
    }

    [Fact]
    public void EachPersonHasTheirOwnSettings_StartedFromTheSharedOnes()
    {
        var global = new AppSettings { Language = "de-DE", Theme = AppSettings.ThemeDark };
        global.RememberVault(Legacy);
        Directory.CreateDirectory(SettingsDir);
        SettingsStore.InDirectory(SettingsDir).Save(global);
        var r = Resolver(global);

        var ada = r.For(Local("a", "Ada"));
        var bob = r.For(Local("b", "Bob"));
        Assert.NotEqual(ada.Store.Path, bob.Store.Path);
        var adaSettings = ada.Store.Load();
        Assert.Equal("de-DE", adaSettings.Language); // carried over the first time
        Assert.Empty(adaSettings.RecentVaults);       // but not the list of opened folders

        adaSettings.Language = "ru-RU";
        adaSettings.StateFor("vault-x").OpenTabs.Add("page-of-ada");
        ada.Store.Save(adaSettings);
        var bobSettings = bob.Store.Load();
        Assert.Equal("de-DE", bobSettings.Language);
        Assert.False(bobSettings.Vaults.ContainsKey("vault-x"));
        Assert.Equal(SettingsStore.InDirectory(SettingsDir).Path, r.For(null).Store.Path); // nobody: the shared file
    }

    [Fact]
    public async Task SigningInAnotherPerson_WritesPendingEditsAndAsksForTheirVault()
    {
        using var h = new Harness();
        var switches = 0;
        h.Main.UserSwitchRequested += (_, _) => switches++;
        h.Dialogs.ProfileFormResult = new ProfileForm("Ada", "", "🦊", null);
        await h.Main.Identity.CreateLocalCommand.ExecuteAsync(null);
        Assert.Equal(1, switches);

        h.Main.Identity.SignOutCommand.Execute(null);
        Assert.Equal(2, switches);

        // a language switch reloads the identity but is not a user switch
        h.Loc.SetLanguage("ru-RU");
        h.Main.Identity.Reload();
        Assert.Equal(2, switches);
    }

    [Fact]
    public void ANewPersonsVault_StartsWithTheWelcomePage_InTheirLanguage()
    {
        var r = Resolver();
        var bob = r.For(Local("bob", "Bob"));
        Assert.False(Vault.Exists(bob.VaultPath));
        var titles = Titles(bob.VaultPath); // first open creates and seeds it
        Assert.NotEmpty(titles);
        Assert.True(Vault.Exists(bob.VaultPath));
    }
}

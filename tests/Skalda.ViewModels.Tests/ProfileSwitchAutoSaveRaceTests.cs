using Skalda.Core;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.Saving;

namespace Skalda.ViewModels.Tests;

/// <summary>
/// Regression tests for Block 1.1:
/// Editing a block / page title → immediate profile switch &amp; vault teardown → delayed UI LostFocus / Unloaded /
/// AutoSaveCoordinator timer callbacks on the old editor MUST produce 0 exceptions, persist 100% of the old profile's edits
/// into the old SQLite vault, and open the new profile's vault cleanly.
/// </summary>
public sealed class ProfileSwitchAutoSaveRaceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "skalda-vm-tests", "switch-race-" + Guid.NewGuid().ToString("N"));
    private string LegacyVault => Path.Combine(_root, "vault");
    private string SettingsDir => Path.Combine(_root, "settings");

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Fact]
    public async Task BlockEdit_ImmediateProfileSwitch_AndDelayedLostFocusAfterVaultClosed_PersistsOldEdits_WithZeroExceptions()
    {
        var now = DateTimeOffset.UtcNow;
        var scheduler = new ManualSaveScheduler(() => now);
        var loc = new Skalda.Core.Localization.LocalizationService("en-US");
        var dialogs = new FakeDialogs();
        var identity = new IdentityService(Path.Combine(SettingsDir, "profiles.json"), new PlainSecretProtector());
        var ada = identity.CreateLocalProfile("Ada", "ada", "🦊", null);
        var bob = identity.CreateLocalProfile("Bob", "bob", "🐻", null);
        identity.SwitchTo(ada.Id);

        var globalSettings = SettingsStore.InDirectory(SettingsDir).Load();
        var resolver = new UserVaultResolver(SettingsDir, new LaunchOptions(LegacyVault, SettingsDir), globalSettings);

        // 1. Open Ada's profile window
        var adaTarget = resolver.For(identity.Current);
        var adaSettings = adaTarget.Store.Load();
        var adaWs = VaultLauncher.Open(adaTarget.VaultPath, adaSettings);
        var adaVm = new MainViewModel(adaWs, adaSettings, adaTarget.Store, dialogs, loc, identity, scheduler);

        var adaTab = Assert.Single(adaVm.Tabs);
        var adaPageId = adaTab.PageId;
        var adaEditor = adaTab.Editor;
        if (adaEditor.Blocks.Count == 0)
            adaEditor.FocusStart();
        var editedBlock = adaEditor.Blocks[0];
        var editedBlockId = editedBlock.Id;

        // 2. Buffer unsaved typing in BOTH the block editor AND the page title (with a pending AutoSaveCoordinator timer)
        adaTab.IsEditingTitle = true;
        adaTab.Title = "Ada Unsaved Title Before Switch";
        var expectedRichText = RichText.Plain("Ada unsaved block edit right before profile switch");
        adaEditor.TextChanged(editedBlock, expectedRichText, expectedRichText.PlainText.Length);
        Assert.True(adaEditor.HasPending);
        Assert.True(adaVm.AutoSave.HasPending);
        Assert.True(scheduler.Pending > 0);

        MainViewModel? bobVm = null;
        Workspace? bobWs = null;
        adaVm.UserSwitchRequested += (_, _) =>
        {
            // Simulate exact App.Reopen sequence: PrepareForCloseOrSwitch("profile-switch") -> open Bob's vault -> Dispose old Ada VM & Vault
            adaVm.PrepareForCloseOrSwitch("profile-switch");
            var bobTarget = resolver.For(identity.Current);
            var bobSettings = bobTarget.Store.Load();
            bobWs = VaultLauncher.Open(bobTarget.VaultPath, bobSettings);
            bobVm = new MainViewModel(bobWs, bobSettings, bobTarget.Store, dialogs, loc, identity, scheduler);
            adaVm.Dispose();
        };

        try
        {
            // 3. Immediately switch to Bob while Ada's edits are still buffered
            var bobItem = adaVm.Identity.Profiles.Single(p => p.Id == bob.Id);
            await adaVm.Identity.SwitchCommand.ExecuteAsync(bobItem);

            Assert.NotNull(bobVm);
            Assert.NotNull(bobWs);
            Assert.True(adaVm.IsDisposed);
            Assert.True(adaWs.IsDisposed);
            Assert.False(adaWs.IsOpen);

            // 4. Simulate delayed WinUI teardown events (BlockView.TextBox_LostFocus, PageEditorView.Unloaded, TitleBox_LostFocus, late timer tick)
            // firing AFTER Ada's Vault & SqliteConnection are completely disposed!
            now = now.AddSeconds(5);
            var ex1 = Record.Exception(() => adaEditor.FlushPending());
            var ex2 = Record.Exception(() => adaTab.CommitTitle());
            var ex3 = Record.Exception(() => adaVm.AutoSave.FlushNow("auto"));
            var ex4 = Record.Exception(() => scheduler.RunDue());
            var ex5 = Record.Exception(() => adaEditor.TextChanged(editedBlock, RichText.Plain("stale keystroke after close"), 5));
            var ex6 = Record.Exception(() => adaEditor.FlushPending());

            Assert.Null(ex1);
            Assert.Null(ex2);
            Assert.Null(ex3);
            Assert.Null(ex4);
            Assert.Null(ex5);
            Assert.Null(ex6);
            Assert.NotEqual(SaveState.Failed, adaVm.AutoSave.State);

            // 5. Reopen Ada's vault from disk and verify 100% of her buffered edits were saved before the connection closed
            using (var verifyAdaWs = VaultLauncher.Open(adaTarget.VaultPath, adaSettings))
            {
                var savedBlock = verifyAdaWs.Blocks.Get(editedBlockId);
                Assert.NotNull(savedBlock);
                Assert.Equal("Ada unsaved block edit right before profile switch", savedBlock!.Content.PlainText);
                Assert.Equal("Ada Unsaved Title Before Switch", verifyAdaWs.Blocks.GetPageMeta(adaPageId)?.Title);
            }

            // 6. Verify Bob's vault opened cleanly and does not contain Ada's page
            Assert.True(bobWs!.IsOpen);
            Assert.DoesNotContain(bobWs.Blocks.GetPageTree(), p => p.Title == "Ada Unsaved Title Before Switch");
        }
        finally
        {
            bobVm?.Dispose();
            bobWs?.Dispose();
        }
    }
}

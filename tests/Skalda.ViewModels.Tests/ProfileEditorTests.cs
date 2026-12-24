using Skalda.Core.Identity;
using Skalda.ViewModels.Identity;

namespace Skalda.ViewModels.Tests;

/// <summary>The profile editor (autosaved card, emoji, photo, directory block), the switcher lines, crop math, recent emoji, animation settings.</summary>
public class ProfileEditorTests
{
    private sealed class OfficeDirectory : IDomainProvider
    {
        public bool Offline;
        public DomainInfo GetDomainInfo() => new(true, "example.local");
        public DomainUser? GetCurrentUser() => new(@"CORP\alice", "alice@example.local", "alice", "S-1-5-21-1-2-3-1105", [@"CORP\Domain Users", "КОНСОЛЬНЫЙ ВХОД", @"NT AUTHORITY\INTERACTIVE"]);
        public DomainUser? Authenticate(string login, string password, string? server = null) => null;
        public DomainUser? Lookup(string account) => Offline
            ? throw new IdentityException(IdentityException.Unreachable, "The server is not operational.")
            : new DomainUser(@"CORP\alice", "alice@example.local", "Alice Ivanova", "S-1-5-21-1-2-3-1105", [@"CORP\Domain Users", @"CORP\IT"])
            {
                Details = new DirectoryDetails("Alice Ivanova", "alice@example.local", "Lead developer", "IT", "Example Org", "+7 495 000", null, "214"),
            };
    }

    [Fact]
    public async Task EditProfile_OpensTheEditor_AndTypedFieldsAreAutosaved()
    {
        using var h = new Harness();
        h.Dialogs.ProfileFormResult = new ProfileForm("Ada Lovelace", "", "🦊", null);
        await h.Main.Identity.CreateLocalCommand.ExecuteAsync(null);
        await h.Main.Identity.EditProfileCommand.ExecuteAsync(null);
        Assert.Equal(1, h.Dialogs.ProfileEditorShown);

        // the dialog returned, so the editor was disposed: a new one types and autosaves
        var editor = new ProfileEditorViewModel(h.Main.Identity, h.Main.Identity.Service, h.Main.Identity.Service.Current!);
        editor.Title = "Mathematician";
        editor.Messenger = "@ada";
        Assert.True(h.Main.AutoSave.HasPending);
        h.Main.AutoSave.FlushNow("timer");
        Assert.Equal("Mathematician", h.Main.Identity.Service.Current!.Title);
        Assert.Equal("@ada", h.Main.Identity.Service.Current.Messenger);
        Assert.Equal("Mathematician", h.Main.Identity.RoleLine);

        editor.About = "Writing notes";
        editor.Dispose(); // closing writes what is left
        Assert.Equal("Writing notes", h.Main.Identity.Service.Current!.About);
    }

    [Fact]
    public async Task AnEmptyName_IsRefused_WithATranslatedMessage()
    {
        using var h = new Harness();
        h.Dialogs.ProfileFormResult = new ProfileForm("Ada", "", "🦊", null);
        await h.Main.Identity.CreateLocalCommand.ExecuteAsync(null);
        using var editor = new ProfileEditorViewModel(h.Main.Identity, h.Main.Identity.Service, h.Main.Identity.Service.Current!);
        editor.FullName = "  ";
        h.Main.AutoSave.FlushNow("timer");
        Assert.True(editor.IsError);
        Assert.Equal("Ada", h.Main.Identity.Service.Current!.Name);
    }

    [Fact]
    public async Task ChoosingAnEmoji_ChangesTheAvatar_AndRemembersIt()
    {
        using var h = new Harness();
        h.Dialogs.ProfileFormResult = new ProfileForm("Ada", "", "🦊", null);
        await h.Main.Identity.CreateLocalCommand.ExecuteAsync(null);
        using var editor = new ProfileEditorViewModel(h.Main.Identity, h.Main.Identity.Service, h.Main.Identity.Service.Current!);
        editor.SetEmojiCommand.Execute("🧑🏽‍💻");
        Assert.Equal("🧑🏽‍💻", h.Main.Identity.Avatar);
        Assert.Equal("🧑🏽‍💻", h.Main.RecentEmoji[0]);
        Assert.Null(h.Main.Identity.AvatarImage);

        editor.SetPhoto([0x89, 0x50, 0x4E, 0x47, 1], [0x89, 0x50, 0x4E, 0x47, 2]);
        Assert.NotNull(editor.AvatarImage);
        Assert.NotNull(h.Main.Identity.AvatarImage);
        editor.UseEmojiAvatarCommand.Execute(null);
        Assert.Null(h.Main.Identity.AvatarImage);
    }

    [Fact]
    public async Task DomainProfile_ShowsDirectoryData_CleanGroups_AndSurvivesAnOfflineRefresh()
    {
        var directory = new OfficeDirectory();
        using var h = new Harness(directory);
        var id = h.Main.Identity;
        await id.DomainInfoLoaded;
        await id.UseWindowsAccountCommand.ExecuteAsync(null);
        Assert.True(await id.RefreshFromDirectoryAsync(id.Service.Current!.Id, quiet: false));
        Assert.Equal(@"CORP\alice · alice@example.local", id.AccountLine);
        Assert.Equal("Lead developer · IT", id.RoleLine);

        using var editor = new ProfileEditorViewModel(id, id.Service, id.Service.Current!);
        Assert.True(editor.IsDomain);
        Assert.Contains(editor.DirectoryFields, f => f.Value == "214");
        Assert.Contains(@"CORP\IT", editor.Groups);
        Assert.DoesNotContain(editor.Groups, g => g.Contains("КОНСОЛЬНЫЙ", StringComparison.Ordinal));
        Assert.Equal("Lead developer", editor.DirectoryTitle); // shown as the placeholder of the Job title field

        directory.Offline = true;
        await editor.RefreshFromDirectoryCommand.ExecuteAsync(null);
        Assert.True(editor.IsError);
        Assert.Contains(editor.DirectoryFields, f => f.Value == "Lead developer"); // the cached card stays
    }

    [Fact]
    public void CropMath_KeepsTheCircleCovered_AndMapsTheViewportToSourcePixels()
    {
        // a 2000×1000 landscape photo in a 280 DIP viewport
        Assert.Equal(0.28, PhotoCropMath.BaseScale(2000, 1000, 280), 6);
        var full = PhotoCropMath.Source(2000, 1000, 280, 1, 0, 0);
        Assert.Equal(500, full.X, 6);                             // centred square
        Assert.Equal(0, full.Y, 6);
        Assert.Equal(1000, full.Size, 6);
        var right = PhotoCropMath.Source(2000, 1000, 280, 1, -10_000, 0);
        Assert.Equal(1000, right.X, 6);                           // dragged to the right edge, clamped
        var zoomed = PhotoCropMath.Source(2000, 1000, 280, 2, 0, 0);
        Assert.Equal(500, zoomed.Size, 6);                        // 2× zoom: half the side
        Assert.Equal(750, zoomed.X, 6);
        Assert.Equal(250, zoomed.Y, 6);
        Assert.Equal((0, 0), PhotoCropMath.ClampOffset(1000, 1000, 280, 1, 50, -50)); // a square at zoom 1 cannot move
    }

    [Fact]
    public void RecentEmoji_AreKeptPerPerson_NewestFirst_AndBounded()
    {
        using var h = new Harness();
        for (var i = 0; i < 50; i++) h.Main.RememberEmoji(char.ConvertFromUtf32(0x1F600 + i));
        h.Main.RememberEmoji("😀");
        Assert.Equal("😀", h.Main.RecentEmoji[0]);
        Assert.Equal(MainViewModel.MaxRecentEmoji, h.Main.RecentEmoji.Count);
        h.Main.EmojiSkinTone = 9;
        Assert.Equal(5, h.Main.EmojiSkinTone);
        h.Restart();
        Assert.Equal("😀", h.Main.RecentEmoji[0]);
        Assert.Equal(5, h.Main.EmojiSkinTone);
    }

    [Fact]
    public void AnimationSettings_FiveSpeeds_AreSaved_AndResetWithAppearance()
    {
        using var h = new Harness();
        var s = h.Main.Settings;
        var changes = 0;
        s.AnimationChanged += (_, _) => changes++;
        Assert.True(s.AnimationsEnabled);
        Assert.Equal(2, s.AnimationSpeedIndex);
        Assert.Equal("Standard (1.0×)", s.AnimationSpeedLabel);
        s.AnimationSpeedIndex = 4;
        Assert.Equal(2.0, s.AnimationSpeed);
        Assert.Equal("Slow (2.0×)", s.AnimationSpeedLabel);
        s.AnimationsEnabled = false;
        Assert.Equal(2, changes);
        h.Restart();
        Assert.False(h.Main.Settings.AnimationsEnabled);
        Assert.Equal(2.0, h.Main.Settings.AnimationSpeed);
        h.Main.Settings.ResetAppearanceCommand.Execute(null);
        Assert.True(h.Main.Settings.AnimationsEnabled);
        Assert.Equal(1.0, h.Main.Settings.AnimationSpeed);
    }
}

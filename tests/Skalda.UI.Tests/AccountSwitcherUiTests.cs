using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

/// <summary>
/// The account switcher of the sidebar card: create profiles, switch between them without Settings, each person sees
/// only their own vault; the profile editor (autosaved fields) and the full emoji picker.
/// </summary>
[Collection("UI")]
public class AccountSwitcherUiTests
{
    private static void OpenSwitcher(AppSession s)
    {
        s.ById("ProfileButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("AccountSwitcher") is not null || s.Find("SwitcherCreateProfile") is not null), "the account switcher opens");
    }

    [Fact]
    public void AnonymousSwitcher_HasOneCreateActionAndExplicitDismissal()
    {
        using var s = new AppSession();
        OpenSwitcher(s);
        var create = s.ById("SwitcherCreateProfile");
        Assert.Single(s.MainWindow.FindAllDescendants(cf => cf.ByName(create.Name)
            .And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button))));
        s.ById("SwitcherClose").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("SwitcherStatus") is null));
        s.ById("SidebarSearchButton").AsButton().Invoke();
        s.ById("CloseSearchButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("SearchBox") is null));
    }

    private static void CreateProfile(AppSession s, string name)
    {
        OpenSwitcher(s);
        s.ById("SwitcherCreateProfile").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("ProfileNameBox") is not null), "the profile form opens");
        s.ById("ProfileNameBox").AsTextBox().Enter(name);
        Assert.True(AppSession.WaitUntil(() => s.ById("PrimaryButton").IsEnabled));
        s.ById("PrimaryButton").AsButton().Invoke();
    }

    private static void NewPage(AppSession s, string title)
    {
        s.ById("NewPageButton").AsButton().Invoke();
        var box = s.ById("PageTitleBox");
        box.Focus();
        Kbd.Type(title);
        Kbd.Type(VirtualKeyShort.RETURN);
        Assert.True(AppSession.WaitUntil(() => s.TreeHas(title)), $"{title} is in the sidebar");
    }

    private static JsonElement Profiles(AppSession s) => JsonDocument.Parse(File.ReadAllText(Path.Combine(s.SettingsDir, "profiles.json"))).RootElement;

    [Fact]
    public void SwitchingPeople_OpensTheirOwnVault_WithoutGoingThroughSettings()
    {
        using var s = new AppSession();
        // the first person adopts the vault that was already there: the window stays
        CreateProfile(s, "Ada");
        Assert.True(AppSession.WaitUntil(() => s.ById("ProfileButton").Name.Contains("Ada")), "Ada is signed in");
        NewPage(s, "Ada private plan");

        // a second person gets a vault of their own: the window reopens on it
        CreateProfile(s, "Bob");
        s.ReattachMainWindow();
        Assert.True(AppSession.WaitUntil(() => s.Find("ProfileButton")?.Name.Contains("Bob") == true, 20), "Bob is signed in");
        Assert.True(AppSession.WaitUntil(() => s.Tree() is not null));
        Assert.False(s.TreeHas("Ada private plan"), "Bob does not see Ada's page");
        var bobId = Profiles(s).GetProperty("CurrentId").GetString()!;
        Assert.True(Directory.Exists(Path.Combine(s.Root, "Users", "local_" + bobId, "Default")), "Bob's vault is in Users\\local_<id>\\Default");

        // back to Ada from the switcher's list
        OpenSwitcher(s);
        Assert.True(AppSession.WaitUntil(() => s.Find("SwitcherProfile") is not null), "the other profiles are listed");
        s.ById("SwitcherProfile").AsButton().Invoke();
        s.ReattachMainWindow();
        Assert.True(AppSession.WaitUntil(() => s.Find("ProfileButton")?.Name.Contains("Ada") == true, 20), "Ada is back");
        Assert.True(AppSession.WaitUntil(() => s.TreeHas("Ada private plan")), "Ada's page is still there");
    }

    [Fact]
    public void ProfileEditor_SavesFieldsByItself_AndTheEmojiPickerSearches()
    {
        using var s = new AppSession();
        CreateProfile(s, "Ada");
        Assert.True(AppSession.WaitUntil(() => s.ById("ProfileButton").Name.Contains("Ada")));
        OpenSwitcher(s);
        s.ById("SwitcherEditProfile").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("ProfileTitle") is not null), "the profile editor opens");

        s.ById("ProfileTitle").AsTextBox().Enter("Mathematician");
        Assert.True(AppSession.WaitUntil(() => Profiles(s).GetProperty("Profiles")[0].GetProperty("Title").GetString() == "Mathematician", 5),
            "the field is written without a Save button");

        s.ById("ProfileChooseEmoji").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("EmojiSearch") is not null), "the emoji picker opens");
        s.ById("EmojiSearch").AsTextBox().Enter("rocket");
        Assert.True(AppSession.WaitUntil(() => s.Find("EmojiHeading")?.Name.StartsWith("Found", StringComparison.Ordinal) == true), "search results");
        var grid = s.ById("EmojiGrid");
        var first = grid.FindFirstChild(cf => cf.ByName("rocket"));
        Assert.NotNull(first);
        first!.Click();
        Assert.True(AppSession.WaitUntil(() => Profiles(s).GetProperty("Profiles")[0].GetProperty("Avatar").GetString() == "🚀"), "the emoji is the avatar");

        s.ById("CloseButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("ProfileTitle") is null), "Done closes the editor");
    }

    [Fact]
    public void ProtectedProfile_WrongPassword_ShowsInlineError_StaysOpen_AndAllowsRetry()
    {
        using var s = new AppSession();
        // Create a PIN-protected profile ("Bob") via UIA ValuePattern (no SendInput required)
        OpenSwitcher(s);
        s.ById("SwitcherCreateProfile").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("ProfileNameBox") is not null));
        s.ById("ProfileNameBox").Patterns.Value.Pattern.SetValue("Bob");
        s.ById("ProfilePinBox").Patterns.Value.Pattern.SetValue("7391");
        Assert.True(AppSession.WaitUntil(() => s.ById("PrimaryButton").IsEnabled));
        s.ById("PrimaryButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("ProfileButton").Name.Contains("Bob"), 8), "Bob created and active");

        // Create an unlocked second profile ("Ada") so we can switch back to Bob
        OpenSwitcher(s);
        s.ById("SwitcherCreateProfile").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("ProfileNameBox") is not null));
        s.ById("ProfileNameBox").Patterns.Value.Pattern.SetValue("Ada");
        Assert.True(AppSession.WaitUntil(() => s.ById("PrimaryButton").IsEnabled));
        s.ById("PrimaryButton").AsButton().Invoke();
        s.ReattachMainWindow();
        Assert.True(AppSession.WaitUntil(() => s.Find("ProfileButton")?.Name.Contains("Ada") == true, 20), "Ada is active");

        // Switch to Bob: PIN/password dialog opens
        OpenSwitcher(s);
        Assert.True(AppSession.WaitUntil(() => s.Find("SwitcherProfile") is not null));
        s.ById("SwitcherProfile").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("PinBox") is not null, 8), "PinBox opens for protected profile");

        // Submit wrong PIN: dialog stays open, shows inline critical error, and profile does not switch
        s.ById("PinBox").Patterns.Value.Pattern.SetValue("0000");
        s.ById("PrimaryButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() =>
        {
            var err = s.Find("PinErrorText");
            return err is not null && !err.IsOffscreen && !string.IsNullOrWhiteSpace(err.Name);
        }, 4), "wrong password shows inline error message");
        Assert.NotNull(s.Find("PinBox"));

        // Starting to type a new candidate clears the error, then valid PIN switches successfully
        s.ById("PinBox").Patterns.Value.Pattern.SetValue("7391");
        Assert.True(AppSession.WaitUntil(() => s.Find("PinErrorText") is null || s.Find("PinErrorText")!.IsOffscreen, 4),
            "error clears once typing resumes");
        s.ById("PrimaryButton").AsButton().Invoke();
        s.ReattachMainWindow();
        Assert.True(AppSession.WaitUntil(() => s.Find("ProfileButton")?.Name.Contains("Bob") == true, 20), "correct password switches back to Bob");
    }
}

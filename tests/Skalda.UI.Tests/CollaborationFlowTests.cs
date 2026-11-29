using System.Text.Json;
using FlaUI.Core.AutomationElements;

namespace Skalda.UI.Tests;

/// <summary>Profiles, the sidebar status, and the comments / history panels through the real window.</summary>
[Collection("UI")]
public class CollaborationFlowTests
{
    [Fact]
    public void CreatingALocalProfile_ShowsItInTheSidebar_AndIsSavedWithAKey()
    {
        using var s = new AppSession();
        Assert.Contains("Not signed in", s.ById("ProfileButton").Name);

        s.ById("ProfileButton").AsButton().Invoke(); // the avatar opens the account switcher
        Assert.True(AppSession.WaitUntil(() => s.Find("SwitcherManageAccounts") is not null), "the account switcher opens");
        // the sign-in status moved from the sidebar into the switcher
        Assert.Contains("choose a profile or sign in to the domain", s.ById("SwitcherStatus").Name);
        s.ById("SwitcherManageAccounts").AsButton().Invoke(); // "Manage accounts": Settings on the Accounts page
        Assert.True(AppSession.WaitUntil(() => s.Find("CreateProfileButton") is not null), "the Accounts page opens");
        s.ById("CreateProfileButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("ProfileNameBox") is not null), "the profile form opens");
        s.ById("ProfileNameBox").AsTextBox().Enter("Ada Lovelace");
        Assert.True(AppSession.WaitUntil(() => s.ById("PrimaryButton").IsEnabled), "Create is enabled once a name is typed");
        s.ById("PrimaryButton").AsButton().Invoke();

        Assert.True(AppSession.WaitUntil(() => s.ById("IdentityStatusText").Name.Contains("Local profile: Ada Lovelace")), "the page shows the new user");
        Assert.True(AppSession.WaitUntil(() => s.ById("ProfileButton").Name.Contains("Local profile: Ada Lovelace")), "the avatar names the new user");

        var file = Path.Combine(s.SettingsDir, "profiles.json");
        Assert.True(AppSession.WaitUntil(() => File.Exists(file)));
        var p = JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("Profiles")[0];
        Assert.Equal("Ada Lovelace", p.GetProperty("Name").GetString());
        Assert.Equal(44, p.GetProperty("PublicKey").GetString()!.Length); // 32 bytes in base64
        Assert.False(string.IsNullOrEmpty(p.GetProperty("ProtectedSeed").GetString()));
    }

    [Fact]
    public void CommentsAndHistoryButtons_OpenTheirPanels_AndOnlyOneAtATime()
    {
        using var s = new AppSession();
        Assert.Null(s.Find("ShowResolvedSwitch"));

        s.ById("PageCommentsButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("ShowResolvedSwitch") is not null), "comments panel opens");

        s.ById("PageHistoryButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("HistoryAuthorFilter") is not null), "history panel opens");
        Assert.True(AppSession.WaitUntil(() => s.Find("ShowResolvedSwitch") is null), "and replaces the comments panel");

        s.ById("CloseSidePanelButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("HistoryAuthorFilter") is null), "the close button hides it");
    }
}

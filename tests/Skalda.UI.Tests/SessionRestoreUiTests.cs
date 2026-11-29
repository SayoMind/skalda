using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

/// <summary>"Continue where you left off" through the real app: tabs and the active tab come back after a restart; switched off in
/// Settings → General, the next start shows only the first page.</summary>
[Collection("UI")]
public class SessionRestoreUiTests
{
    private static AutomationElement[] Tabs(AppSession s) => s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));

    [Fact]
    public void TabsComeBack_AndTheSwitchTurnsItOff()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using (var s = new AppSession(root))
            {
                s.ById("NewPageButton").AsButton().Invoke();
                s.ById("NewPageButton").AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 3), "three tabs");
                Tabs(s)[1].Patterns.SelectionItem.Pattern.Select();
                Assert.True(AppSession.WaitUntil(() => Tabs(s)[1].AsTabItem().IsSelected), "the middle tab is active");
                var session = Path.Combine(s.SettingsDir, "session.json");
                // written continuously, not only on close
                Assert.True(AppSession.WaitUntil(() => File.Exists(session) && JsonDocument.Parse(File.ReadAllText(session)).RootElement
                    .GetProperty("vaults").EnumerateObject().First().Value.GetProperty("tabs").GetArrayLength() == 3), "the session is saved while working");
            }
            using (var s = new AppSession(root))
            {
                Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 3), "the three tabs come back");
                Assert.True(Tabs(s)[1].AsTabItem().IsSelected, "with the same active tab");
                SettingsHub.Open(s);
                var toggle = SettingsHub.Settled(s, "RestoreSessionSwitch");
                Assert.Equal(ToggleState.On, toggle.Patterns.Toggle.Pattern.ToggleState.Value);
                toggle.Patterns.Toggle.Pattern.Toggle();
                var settings = Path.Combine(s.SettingsDir, "settings.json");
                Assert.True(AppSession.WaitUntil(() => File.Exists(settings) && !JsonDocument.Parse(File.ReadAllText(settings)).RootElement.GetProperty("restoreSession").GetBoolean()),
                    "the switch is saved");
            }
            using (var s = new AppSession(root))
            {
                Assert.True(AppSession.WaitUntil(() => Tabs(s).Length >= 1));
                Assert.True(AppSession.WaitUntilStable(() => Tabs(s).Length.ToString()), "the strip has settled");
                Assert.Single(Tabs(s)); // only the start page
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

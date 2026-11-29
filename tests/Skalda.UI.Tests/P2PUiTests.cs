using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

[Collection("UI")]
public sealed class P2PUiTests
{
    [Fact]
    public void SettingsCollaborationTab_HasNoDuplicate_AndBlocksAnonymousUser()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), """{ "language": "en-US", "appearance": { "animations": false } }""");
        try
        {
            using var s = new AppSession(root);
            s.MainWindow.SetForeground();
            s.ById("SettingsButton").AsButton().Invoke();

            var navList = s.ById("SettingsNav");
            var items = navList.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
            var collabItems = items.Where(i =>
                (i.Name ?? "").Contains("Collaboration", StringComparison.OrdinalIgnoreCase)).ToList();

            Assert.Single(collabItems);
            collabItems[0].Patterns.SelectionItem.Pattern.Select();

            Assert.True(AppSession.WaitUntil(() =>
            {
                var card = s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("P2PAnonGateCard"));
                return card is not null && !card.IsOffscreen;
            }, 5));

            var presence = s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PresenceStackHost"));
            Assert.True(presence is null || presence.Properties.IsOffscreen.ValueOrDefault);
        }
        finally
        {
            if (Directory.Exists(root)) try { Directory.Delete(root, true); } catch { }
        }
    }
}

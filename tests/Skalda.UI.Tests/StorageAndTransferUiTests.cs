using FlaUI.Core.AutomationElements;

namespace Skalda.UI.Tests;

[Collection("UI")]
public class StorageAndTransferUiTests
{
    private static void CloseContentDialog(AppSession s)
    {
        var close = s.Find("CloseButton") ?? s.TryByName("Cancel");
        Assert.NotNull(close);
        close!.AsButton().Invoke();
    }

    [Fact]
    public void Settings_StorageCategory_ShowsChunkIndexAndOpensStorageWizard()
    {
        using var s = new AppSession();
        SettingsHub.Category(s, "Storage & Backups", "StorageWizardButton");

        var kind = s.ById("StorageKindText");
        Assert.False(string.IsNullOrWhiteSpace(kind.Name));
        var chunkSummary = s.ById("StorageChunkSummary");
        Assert.Contains("SHA-256", chunkSummary.Name, StringComparison.OrdinalIgnoreCase);

        Assert.NotNull(s.ById("SettingsImportDatabaseButton"));
        Assert.NotNull(s.ById("SettingsExportDatabaseButton"));

        s.ById("StorageWizardButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("StorageWizardMode") is not null), "Storage Wizard dialog opens");
        Assert.NotNull(s.ById("StorageWizardPath"));
        Assert.NotNull(s.ById("StorageWizardBrowse"));
        Assert.NotNull(s.ById("StorageWizardTestAccess"));

        var testBtn = s.ById("StorageWizardTestAccess");
        Assert.True(testBtn.BoundingRectangle.Height >= 30);

        CloseContentDialog(s);
        Assert.True(AppSession.WaitUntil(() => s.Find("StorageWizardMode") is null), "Storage Wizard dialog closes");
    }

    [Fact]
    public void DatabaseHeader_MoreMenu_OpensExportDialogWithAttachmentCheckbox()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            DatabaseProbe.SeedTasks(root);
            using var s = new AppSession(root);
            var tasks = s.Tree().FindFirstDescendant(cf => cf.ByName("Tasks"));
            Assert.NotNull(tasks);
            if (tasks!.Patterns.SelectionItem.IsSupported) tasks.Patterns.SelectionItem.Pattern.Select();
            else tasks.Patterns.Invoke.Pattern.Invoke();

            Assert.True(AppSession.WaitUntil(() => s.Find("DatabaseHeaderMenuButton") is not null), "Database header menu button appears");

            s.ById("DatabaseHeaderMenuButton").AsButton().Invoke();
            var exportItem = FlaUI.Core.Tools.Retry.WhileNull(
                () => s.Find("DbHeaderExportItem") ?? s.Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId("DbHeaderExportItem")),
                TimeSpan.FromSeconds(5)).Result;
            Assert.NotNull(exportItem);
            exportItem!.AsMenuItem().Invoke();

            Assert.True(AppSession.WaitUntil(() => s.Find("DbExportFormatCombo") is not null), "Database Export dialog opens");
            var check = s.ById("DbExportIncludeFilesCheck");
            Assert.True(check.IsEnabled, "Local storage allows including attached table files");

            CloseContentDialog(s);
            Assert.True(AppSession.WaitUntil(() => s.Find("DbExportFormatCombo") is null), "Database Export dialog closes");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}

using Skalda.Core.Diagnostics;

namespace Skalda.ViewModels.Tests;

public class DiagnosticsSettingsTests
{
    [Fact]
    public void AboutPage_OpensTheLogFolder_AndCopiesTheLastError()
    {
        using var h = new Harness();
        var s = h.Main.Settings;
        Assert.Equal(Log.Directory, s.LogsFolder);

        s.OpenLogsFolderCommand.Execute(null);
        Assert.Equal([Log.Directory], h.Dialogs.OpenedFolders);

        Log.Error("Test error for the clipboard", new InvalidOperationException("copied"));
        s.CopyLastErrorCommand.Execute(null);
        Assert.NotNull(h.Dialogs.Clipboard);
        Assert.Contains("ERROR", h.Dialogs.Clipboard);
        Assert.Equal("The last error was copied to the clipboard.", s.LogNotice);
    }
}

public class ResetAppearanceTests
{
    [Fact]
    public void Reset_RestoresFactoryLook_KeepsSavedThemes_AndAppliesAtOnce()
    {
        using var h = new Harness();
        var s = h.Main.Settings;
        var applied = 0;
        h.Main.AppearanceChanged += (_, _) => applied++;
        s.ThemeIndex = 2;
        s.BackdropIndex = 2;
        s.TintPercent = 10;
        s.GradientEnabled = true;
        s.GradientGrain = 12;
        s.GradientIntensity = 100;
        s.DensityCompact = true;
        s.SaveThemeCommand.Execute(null);
        var saved = s.MyThemes.Count;

        applied = 0;
        s.ResetAppearanceCommand.Execute(null);

        Assert.Equal(0, s.ThemeIndex);
        Assert.Equal(0, s.BackdropIndex);
        Assert.Equal(50, s.TintPercent);
        Assert.False(s.GradientEnabled);
        Assert.Equal(4, s.GradientGrain);
        Assert.Equal(60, s.GradientIntensity);
        Assert.False(s.DensityCompact);
        Assert.Equal(saved, s.MyThemes.Count);
        Assert.True(applied > 0, "the window redraws at once");
        Assert.NotNull(s.ResetNotice);

        h.Restart();
        Assert.Equal(0, h.Main.Settings.BackdropIndex);
        Assert.False(h.Main.Settings.GradientEnabled);
    }
}

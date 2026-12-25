using System.IO.Compression;
using Xunit;

namespace Skalda.Setup.Tests;

public sealed class Wave2SetupRegressionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "skalda-setup-w2-" + Guid.NewGuid().ToString("N"));

    public Wave2SetupRegressionTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void WinBug19A_MatchesExecutablePath_HandlesMsAppxAndInvalidPathsSafely()
    {
        var target = Path.GetFullPath(Path.Combine(_root, "Skalda", "Skalda.exe"));
        Assert.False(SetupFirewallHelper.MatchesExecutablePath("ms-appx://Microsoft.Windows.ShellExperienceHost/App.exe", target));
        Assert.False(SetupFirewallHelper.MatchesExecutablePath("invalid<>|path", target));
        Assert.False(SetupFirewallHelper.MatchesExecutablePath("", target));
        Assert.True(SetupFirewallHelper.MatchesExecutablePath(target, target));
    }

    [Fact]
    public void WinBug19B_DeferredSelfDelete_UsesEnvVarPowerShell_NotCmdTimeout()
    {
        var dir = Path.Combine(_root, "Install%TEMP%Dir");
        var psi = InstallerEngine.BuildDeferredSelfDeleteStartInfo(dir);
        Assert.Equal("powershell.exe", psi.FileName);
        Assert.Equal(dir, psi.Environment["SKALDA_DELETE_DIR"]);
        Assert.DoesNotContain(psi.ArgumentList, a => a.Contains("timeout", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(psi.ArgumentList, a => a.Contains("%TEMP%", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task WinBug19C_InstallAsync_TracksFirewallOutcome_RejectsUncRoot_AndAllowsDotZipEntry()
    {
        Assert.True(InstallerEngine.IsDangerous(@"\\server\share"));
        Assert.True(InstallerEngine.IsDangerous(@"\\server\share\"));
        Assert.True(InstallerEngine.IsDangerous(""));
        Assert.True(InstallerEngine.IsDangerous("   "));

        var zipPath = Path.Combine(_root, "payload.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            zip.CreateEntry("./");
            var exe = zip.CreateEntry("Skalda.exe");
            using var w = new StreamWriter(exe.Open());
            w.Write("stub");
        }

        var installDir = Path.Combine(_root, "AppInstall");
        var engine = new InstallerEngine(configureFirewall: (_, _) => false, removeFirewall: _ => true);
        await engine.InstallAsync(new InstallOptions
        {
            InstallDir = installDir,
            PayloadSource = zipPath,
            DesktopShortcut = false,
            StartMenuShortcut = false,
            Launch = false,
            AddFirewallException = true,
            UninstallKey = @"Software\SkaldaTest\" + Guid.NewGuid().ToString("N"),
            SetupExePath = null,
        });

        Assert.False(engine.LastFirewallConfigured);
        Assert.True(File.Exists(Path.Combine(installDir, "Skalda.exe")));
    }
}

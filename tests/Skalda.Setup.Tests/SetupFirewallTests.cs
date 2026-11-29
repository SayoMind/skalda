using System.IO.Compression;
using Skalda.Setup;

namespace Skalda.Setup.Tests;

public sealed class SetupFirewallTests
{
    [Fact]
    public async Task Install_WithFirewallChecked_ConfiguresRules_AndUninstallRemovesThem()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-setup-fw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var payloadZip = Path.Combine(root, "payload.zip");
            using (var zip = ZipFile.Open(payloadZip, ZipArchiveMode.Create))
            {
                var e = zip.CreateEntry("Skalda.exe");
                using var s = e.Open();
                s.Write([0x4D, 0x5A]);
            }

            var configuredPaths = new List<(string Exe, int Port)>();
            var removedPaths = new List<string>();
            var engine = new InstallerEngine(
                configureFirewall: (exe, port) => { configuredPaths.Add((exe, port)); return true; },
                removeFirewall: exe => { removedPaths.Add(exe); return true; });

            var installDir = Path.Combine(root, "App");
            var opts = new InstallOptions
            {
                InstallDir = installDir,
                PayloadSource = payloadZip,
                DesktopShortcut = false,
                StartMenuShortcut = false,
                Launch = false,
                AddFirewallException = true,
                UninstallKey = @"Software\SkaldaTest\" + Guid.NewGuid().ToString("N"),
                SetupExePath = null
            };

            await engine.InstallAsync(opts);
            Assert.Single(configuredPaths);
            Assert.Equal(Path.Combine(installDir, "Skalda.exe"), configuredPaths[0].Exe);
            Assert.Equal(SetupFirewallHelper.DefaultP2PTcpPort, configuredPaths[0].Port);

            engine.Uninstall(opts);
            Assert.Single(removedPaths);
            Assert.Equal(Path.Combine(installDir, "Skalda.exe"), removedPaths[0]);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}

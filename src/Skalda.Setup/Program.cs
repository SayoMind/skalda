using System.Windows.Forms;

namespace Skalda.Setup;

internal static class Program
{
    /// <summary>
    /// <c>Skalda.Setup.exe</c> installs (window). Options for scripts and tests:
    /// <c>--silent</c> (no window), <c>--dir &lt;folder&gt;</c>, <c>--payload &lt;url or zip&gt;</c>, <c>--sha256 &lt;hex&gt;</c>,
    /// <c>--no-desktop-shortcut</c>, <c>--no-start-menu</c>, <c>--no-launch</c>, <c>--uninstall</c>, <c>--lang en|ru</c>, <c>--log &lt;file&gt;</c>,
    /// and for tests <c>--uninstall-key</c>, <c>--desktop-dir</c>, <c>--start-menu-dir</c>.
    /// Exit code 0 = success, 1 = failed, 2 = bad arguments.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--remove-firewall"])
            return SetupFirewallHelper.IsProcessElevated() &&
                SetupFirewallHelper.TryRemoveRules(Path.Combine(AppContext.BaseDirectory, InstallerEngine.AppExe)) ? 0 : 1;
        string? log = null;
        bool parsing = true;
        try
        {
            var (url, hash, version) = InstallerEngine.Baked();
            var o = new InstallOptions { PayloadSource = url, Sha256 = hash, Version = version };
            var silent = false;
            var uninstall = false;
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("missing value after " + args[i]);
                switch (args[i])
                {
                    case "--silent": silent = true; break;
                    case "--uninstall": uninstall = true; break;
                    case "--dir": o = o with { InstallDir = Next() }; break;
                    case "--payload": o = o with { PayloadSource = Next() }; break;
                    case "--sha256": o = o with { Sha256 = Next() }; break;
                    case "--no-desktop-shortcut": o = o with { DesktopShortcut = false }; break;
                    case "--no-start-menu": o = o with { StartMenuShortcut = false }; break;
                    case "--no-launch": o = o with { Launch = false }; break;
                    case "--no-firewall": o = o with { AddFirewallException = false }; break;
                    case "--lang": Strings.Russian = Next().StartsWith("ru", StringComparison.OrdinalIgnoreCase); break;
                    case "--log": log = Next(); break;
                    // redirect the places the installer writes to (tests; also handy for a portable install)
                    case "--uninstall-key": o = o with { UninstallKey = Next() }; break;
                    case "--desktop-dir": o = o with { DesktopDir = Next() }; break;
                    case "--start-menu-dir": o = o with { StartMenuDir = Next() }; break;
                    default: throw new ArgumentException("unknown option " + args[i]);
                }
            }

            using var engine = new InstallerEngine();
            parsing = false;
            if (uninstall)
            {
                if (!silent && MessageBox.Show(Strings.T("uninstallAsk"), "Skalda", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 0;
                engine.Uninstall(o);
                if (!silent) MessageBox.Show(Strings.T("uninstalled"), "Skalda", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            if (silent)
            {
                engine.InstallAsync(o).GetAwaiter().GetResult();
                return 0;
            }

            ApplicationConfiguration.Initialize();
            Application.Run(new SetupForm(engine, o));
            return 0;
        }
        catch (ArgumentException ex) when (parsing)
        {
            Write(log, "bad arguments: " + ex.Message);
            return 2;
        }
        catch (InstallException ex)
        {
            Write(log, Strings.Describe(ex));
            return 1;
        }
        catch (Exception ex)
        {
            Write(log, ex.ToString());
            return 1;
        }
    }

    private static void Write(string? log, string message)
    {
        if (log is null) return;
        try { File.WriteAllText(log, message); }
        catch (IOException) { }
    }
}

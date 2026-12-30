using System.Diagnostics;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.UIA3;

namespace Skalda.UI.Tests;

/// <summary>
/// Launches the real Skalda.exe on a private temp vault and settings folder (never the user's own vault)
/// and exposes its main window through UI Automation.
/// </summary>
public sealed class AppSession : IDisposable
{
    private readonly bool _ownsRoot;
    private Process? _process;
    private bool _disposed;

    public Application App { get; }
    public UIA3Automation Automation { get; } = new() { ConnectionTimeout = TimeSpan.FromSeconds(60), TransactionTimeout = TimeSpan.FromSeconds(60) };
    public Window MainWindow { get; private set; }
    /// <summary>Native handle of the main window (read once: a UIA property read is a cross-process call).</summary>
    public IntPtr Hwnd { get; private set; }

    /// <summary>
    /// Signing in another person reopens the window on their own vault: waits for the new window (another handle) and
    /// uses it from now on.
    /// </summary>
    public void ReattachMainWindow(TimeSpan? timeout = null)
    {
        var old = Hwnd;
        Window? next = null;
        WaitUntil(() =>
        {
            next = App.GetAllTopLevelWindows(Automation).FirstOrDefault(w =>
            {
                try { return w.Properties.NativeWindowHandle.Value != old && w.Title == "Skalda"; }
                catch (Exception) { return false; }
            });
            return next is not null && (old == IntPtr.Zero || !IsWindow(old));
        }, (timeout ?? TimeSpan.FromSeconds(30)).TotalSeconds);
        MainWindow = next ?? throw new InvalidOperationException("The new Skalda window did not appear");
        Hwnd = MainWindow.Properties.NativeWindowHandle.Value;
        MainWindow.SetForeground();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    /// <summary>Folder holding <c>vault/</c> and <c>settings/</c> for this session.</summary>
    public string Root { get; }
    public string VaultDir => Path.Combine(Root, "vault");
    public string SettingsDir => Path.Combine(Root, "settings");

    /// <param name="root">Reuse an existing session folder (to test persistence across restarts).</param>
    /// <summary>The most recently started session (UI tests run one at a time).</summary>
    public static AppSession? Current { get; private set; }

    public AppSession(string? root = null, string? exePath = null, IReadOnlyList<string>? extraArgs = null, string? initialSettings = null)
    {
        _ownsRoot = root is null;
        Root = root ?? Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        if (initialSettings != null)
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(Path.Combine(SettingsDir, "settings.json"), initialSettings);
        }

        var path = exePath ?? LocateExe();
        var psi = new ProcessStartInfo(path) { WorkingDirectory = Path.GetDirectoryName(path)! };
        psi.ArgumentList.Add("--vault");
        psi.ArgumentList.Add(VaultDir);
        psi.ArgumentList.Add("--settings-dir");
        psi.ArgumentList.Add(SettingsDir);
        // The tests read English labels; never depend on the language of the PC that runs them.
        if (!(extraArgs ?? []).Contains("--language")) { psi.ArgumentList.Add("--language"); psi.ArgumentList.Add("en-US"); }
        // A small, predictable vault: the example pages are only created when a test asks for them with "--demo".
        if (!(extraArgs ?? []).Contains("--demo")) psi.ArgumentList.Add("--no-demo");
        foreach (var a in (extraArgs ?? []).Where(a => a != "--demo")) psi.ArgumentList.Add(a);
        // Keep the original process handle through exit. A PID lookup can observe a
        // running window but loses the ability to read its exit code after teardown.
        try
        {
            var process = Process.Start(psi) ?? throw new InvalidOperationException("Skalda did not start");
            _process = process;
            App = Application.Attach(process);
            Window? main = null;
            WaitUntil(() =>
            {
                if (process.HasExited) return true;
                process.Refresh();
                var hwnd = process.MainWindowHandle;
                if (hwnd == IntPtr.Zero || process.MainWindowTitle != "Skalda") return false;
                main = Automation.FromHandle(hwnd).AsWindow();
                return main != null;
            }, 30);
            if (process.HasExited)
                throw new InvalidOperationException($"Skalda exited during startup with code {process.ExitCode}");
            MainWindow = main ?? throw new InvalidOperationException("Skalda main window did not appear within 30s");
            Hwnd = MainWindow.Properties.NativeWindowHandle.Value;
            MainWindow.SetForeground();
            Current = this;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Waits for an element by automation id.</summary>
    public AutomationElement ById(string id, TimeSpan? timeout = null) =>
        Retry.WhileNull(() => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(id)), timeout ?? TimeSpan.FromSeconds(10)).Result
        ?? throw new InvalidOperationException($"Element '{id}' not found");

    /// <summary>Waits for an element by accessible name (optionally inside <paramref name="scope"/>).</summary>
    public AutomationElement ByName(string name, AutomationElement? scope = null, TimeSpan? timeout = null) =>
        TryByName(name, scope, timeout ?? TimeSpan.FromSeconds(10)) ?? throw new InvalidOperationException($"Element named '{name}' not found");

    public AutomationElement? TryByName(string name, AutomationElement? scope = null, TimeSpan? timeout = null) =>
        Retry.WhileNull(() => (scope ?? MainWindow).FindFirstDescendant(cf => cf.ByName(name)), timeout ?? TimeSpan.FromSeconds(2)).Result;

    /// <summary>
    /// Waits until a UI state stops changing: <paramref name="snapshot"/> (bounds, texts…) returns the same value on
    /// <paramref name="reads"/> reads in a row, 100 ms apart. A deterministic "animations and layout have settled" check instead of a
    /// fixed sleep: it returns as soon as the state is still, and fails only when it never settles.
    /// </summary>
    public static bool WaitUntilStable(Func<string> snapshot, double seconds = 10, int reads = 3)
    {
        string? last = null;
        var same = 0;
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            string now;
            try { now = snapshot(); }
            catch (Exception) { now = "<error>"; }
            same = now == last && now != "<error>" ? same + 1 : 0;
            if (same >= reads - 1) return true;
            last = now;
            Thread.Sleep(100);
        }
        return false;
    }

    /// <summary>Waits until <paramref name="condition"/> holds.</summary>
    public static bool WaitUntil(Func<bool> condition, double seconds = 10) =>
        Retry.WhileFalse(condition, TimeSpan.FromSeconds(seconds), TimeSpan.FromMilliseconds(100), throwOnTimeout: false, ignoreException: true).Result;

    /// <summary>The element if it is currently in the UIA tree (collapsed elements are not), else null.</summary>
    public AutomationElement? Find(string automationId) => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId));

    /// <summary>The sidebar page tree (TreeView replaces its own AutomationId with an internal one).</summary>
    public AutomationElement Tree() =>
        Retry.WhileNull(() => MainWindow.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Tree)), TimeSpan.FromSeconds(10)).Result
        ?? throw new InvalidOperationException("Page tree not found");

    /// <summary>True when a page with this title is visible in the sidebar tree.</summary>
    public bool TreeHas(string title) => MainWindow.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Tree))
        ?.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TreeItem).And(cf.ByName(title))) is not null;

    public void Shortcut(params FlaUI.Core.WindowsAPI.VirtualKeyShort[] keys)
    {
        MainWindow.SetForeground();
        Kbd.TypeSimultaneously(keys);
        Wait.UntilInputIsProcessed();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    /// <summary>
    /// Saves a screenshot of the window (for debugging and visual review). Uses PrintWindow with
    /// PW_RENDERFULLCONTENT so it works even when other windows cover Skalda.
    /// </summary>
    public string Screenshot(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "skalda-ui-screenshots");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name + ".png");
        using var bmp = CaptureWindow();
        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        return file;
    }

    internal System.Drawing.Bitmap CaptureWindow()
    {
        var r = MainWindow.BoundingRectangle;
        var bmp = new System.Drawing.Bitmap(Math.Max(1, r.Width), Math.Max(1, r.Height));
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            try { PrintWindow(MainWindow.Properties.NativeWindowHandle.Value, hdc, 2); }
            finally { g.ReleaseHdc(hdc); }
        }
        // PrintWindow can return an empty (black) frame for composition content: then take the screen pixels of the window instead
        if (IsBlank(bmp))
        {
            try { MainWindow.SetForeground(); Thread.Sleep(150); } catch (Exception) { }
            using var g = System.Drawing.Graphics.FromImage(bmp);
            g.CopyFromScreen(r.Left, r.Top, 0, 0, new System.Drawing.Size(bmp.Width, bmp.Height));
        }
        return bmp;
    }

    /// <summary>
    /// Grabs a rectangle in screen coordinates. Prefers CopyFromScreen on an unlocked desktop, falling back to cropping a
    /// PrintWindow(PW_RENDERFULLCONTENT) capture when CopyFromScreen is unavailable (for example in restricted or headless sessions).
    /// </summary>
    public System.Drawing.Bitmap GrabRect(System.Drawing.Rectangle screenRect)
    {
        var bmp = new System.Drawing.Bitmap(Math.Max(1, screenRect.Width), Math.Max(1, screenRect.Height));
        try
        {
            using var g = System.Drawing.Graphics.FromImage(bmp);
            g.CopyFromScreen(screenRect.Left, screenRect.Top, 0, 0, bmp.Size);
            return bmp;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            var win = MainWindow.BoundingRectangle;
            using var full = new System.Drawing.Bitmap(Math.Max(1, win.Width), Math.Max(1, win.Height));
            using (var g = System.Drawing.Graphics.FromImage(full))
            {
                var hdc = g.GetHdc();
                try { PrintWindow(Hwnd, hdc, 2); }
                finally { g.ReleaseHdc(hdc); }
            }
            var src = new System.Drawing.Rectangle(
                Math.Clamp(screenRect.Left - win.Left, 0, full.Width - 1),
                Math.Clamp(screenRect.Top - win.Top, 0, full.Height - 1),
                Math.Max(1, Math.Min(screenRect.Width, full.Width - Math.Max(0, screenRect.Left - win.Left))),
                Math.Max(1, Math.Min(screenRect.Height, full.Height - Math.Max(0, screenRect.Top - win.Top))));
            using var cg = System.Drawing.Graphics.FromImage(bmp);
            cg.DrawImage(full, new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), src, System.Drawing.GraphicsUnit.Pixel);
            return bmp;
        }
    }

    /// <summary>Mean RGB colour of a screen rectangle (for pixel-level continuity and contrast checks).</summary>
    public System.Drawing.Color SampleRect(System.Drawing.Rectangle screenRect)
    {
        using var bmp = GrabRect(screenRect);
        return AverageColor(bmp, new System.Drawing.Rectangle(System.Drawing.Point.Empty, bmp.Size));
    }

    internal static System.Drawing.Color AverageColor(System.Drawing.Bitmap bmp, System.Drawing.Rectangle area)
    {
        int r = 0, g = 0, b = 0, n = 0;
        for (var y = area.Top; y < area.Bottom; y++)
            for (var x = area.Left; x < area.Right; x++)
            {
                var c = bmp.GetPixel(x, y);
                r += c.R; g += c.G; b += c.B; n++;
            }
        return System.Drawing.Color.FromArgb(r / n, g / n, b / n);
    }

    private static bool IsBlank(System.Drawing.Bitmap bmp)
    {
        for (var y = bmp.Height / 8; y < bmp.Height; y += Math.Max(1, bmp.Height / 8))
            for (var x = bmp.Width / 8; x < bmp.Width; x += Math.Max(1, bmp.Width / 8))
            {
                var c = bmp.GetPixel(x, y);
                if (c.R + c.G + c.B > 12) return false;
            }
        return true;
    }

    /// <summary>
    /// Finds Skalda.exe: SKALDA_EXE env var, else ./dist, else the newest build output of the WinUI project.
    /// </summary>
    public static string LocateExe()
    {
        var env = Environment.GetEnvironmentVariable("SKALDA_EXE");
        if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;

        var root = RepoRoot();
        var dist = Path.Combine(root, "dist", "Skalda", "Skalda.exe");
        var buildDir = Path.Combine(root, "src", "Skalda.UI.WinUI", "bin");
        var built = Directory.Exists(buildDir)
            ? Directory.GetFiles(buildDir, "Skalda.exe", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;

        if (Environment.GetEnvironmentVariable("SKALDA_UI_TEST_DIST") == "1" && File.Exists(dist)) return dist;
        return built ?? (File.Exists(dist) ? dist : throw new FileNotFoundException("Skalda.exe not found; build src/Skalda.UI.WinUI first."));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Skalda.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Skalda.sln not found above test output");
    }

    /// <summary>Observe a normal exit without allowing cleanup to mask a timeout or crash.</summary>
    internal int? WaitForExitCode(int timeoutMs)
    {
        if (_process is not { } process || !process.WaitForExit(timeoutMs)) return null;
        return process.ExitCode;
    }

    /// <summary>Closes the app (like the user would) but keeps the session folder.</summary>
    public void Close()
    {
        if (_process is not { } process || process.HasExited) return;
        if (Hwnd != IntPtr.Zero)
        {
            try { MainWindow.Close(); }
            catch (Exception) when (process.HasExited) { return; }
            catch (Exception) { process.CloseMainWindow(); }
            if (process.WaitForExit(10000)) return;
        }
        if (!process.HasExited)
        {
            process.Kill();
            process.WaitForExit(5000);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (ReferenceEquals(Current, this)) Current = null;
        try { Close(); }
        finally
        {
            var process = _process;
            _process = null;
            App?.Dispose();
            process?.Dispose();
            Automation.Dispose();
            if (_ownsRoot)
            {
                try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}

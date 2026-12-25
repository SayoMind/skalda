using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Windowing;
using Skalda.Core.Diagnostics;
using Skalda.Core.Theming;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// Resolves and applies the selected Skalda K2B application icon (.ico) to the running WinUI 3 window
/// (taskbar + Alt+Tab) and performs best-effort updates to user Desktop / Start Menu shortcuts installed by Skalda.Setup.
/// </summary>
internal static class AppIconService
{
    private const uint StgmReadWrite = 0x00000002;
    private const int ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;

    /// <summary>Returns the full path to the chosen skin's multi-layer .ico, falling back to Assets\Skalda.ico.</summary>
    public static string ResolveIcoPath(string? themeId)
    {
        var assetsDir = Path.Combine(AppContext.BaseDirectory, "Assets");
        var candidate = Path.Combine(assetsDir, AppIconThemes.IconFileName(themeId));
        if (File.Exists(candidate)) return candidate;
        return Path.Combine(assetsDir, "Skalda.ico");
    }

    /// <summary>Immediately applies the icon to the window (titlebar, taskbar button, Alt+Tab switcher).</summary>
    public static void ApplyToWindow(AppWindow appWindow, string? themeId)
    {
        try
        {
            var icoPath = ResolveIcoPath(themeId);
            if (File.Exists(icoPath))
                appWindow.SetIcon(icoPath);
        }
        catch (Exception ex)
        {
            Log.Warning("Failed to apply application window icon", ex);
        }
    }

    /// <summary>
    /// Best-effort updates Desktop and Start Menu <c>Skalda.lnk</c> shortcuts pointing to Skalda.exe
    /// so their icon matches the chosen skin, then notifies Explorer via <c>SHChangeNotify(SHCNE_ASSOCCHANGED)</c>.
    /// Never throws.
    /// </summary>
    public static void TryUpdateShortcutsInBackground(string? themeId)
    {
        var icoPath = ResolveIcoPath(themeId);
        if (!File.Exists(icoPath)) return;

        _ = Task.Run(() =>
        {
            try
            {
                var updated = false;
                var shortcutPaths = new[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Skalda.lnk"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Skalda.lnk"),
                };

                foreach (var lnkPath in shortcutPaths)
                {
                    if (TryUpdateShortcutIcon(lnkPath, icoPath))
                        updated = true;
                }

                if (updated)
                    SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                Log.Warning("Best-effort shortcut icon update skipped", ex);
            }
        });
    }

    private static bool TryUpdateShortcutIcon(string lnkPath, string icoPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath)) return false;
        IShellLinkW? link = null;
        try
        {
            link = (IShellLinkW)new CShellLink();
            var persist = (IPersistFile)link;
            persist.Load(lnkPath, StgmReadWrite);

            var targetBuf = new StringBuilder(1024);
            link.GetPath(targetBuf, targetBuf.Capacity, IntPtr.Zero, 0);
            var target = targetBuf.ToString();
            if (string.IsNullOrWhiteSpace(target)
                || !string.Equals(Path.GetFileName(target), "Skalda.exe", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Prefer the .ico inside the shortcut's own installation directory if present; otherwise use ours.
            var targetDir = Path.GetDirectoryName(target);
            var desiredIco = icoPath;
            if (!string.IsNullOrEmpty(targetDir))
            {
                var targetIco = Path.Combine(targetDir, "Assets", Path.GetFileName(icoPath));
                if (File.Exists(targetIco))
                    desiredIco = targetIco;
            }

            link.SetIconLocation(desiredIco, 0);
            persist.Save(lnkPath, true);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning($"Could not update shortcut icon at {lnkPath}", ex);
            return false;
        }
        finally
        {
            if (link is not null)
                Marshal.FinalReleaseComObject(link);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class CShellLink;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, nint data, uint flags);
        void GetIDList(out nint pidl);
        void SetIDList(nint pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid classId);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string file, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string file);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string file);
    }
}

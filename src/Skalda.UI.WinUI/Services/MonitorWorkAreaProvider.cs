using System.Runtime.InteropServices;
using Skalda.Core.Session;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// Pure Win32 monitor work-area enumerator (<c>EnumDisplayMonitors</c> + <c>GetMonitorInfoW</c>) that never invokes
/// WinRT <c>DisplayArea.FindAll()</c> (which fails with <c>0x80040111 CLASS_E_CLASSNOTAVAILABLE</c> / ClassFactory error
/// in unpackaged self-contained WinUI 3 deployments on certain Windows configurations).
/// </summary>
internal static class MonitorWorkAreaProvider
{
    private const uint MONITORINFOF_PRIMARY = 0x00000001;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    /// <summary>
    /// Returns the work areas of all currently connected monitors in physical pixels, ordered with the primary monitor first.
    /// </summary>
    public static IReadOnlyList<WindowGeometry.Area> GetConnectedWorkAreas()
    {
        var list = new List<(WindowGeometry.Area Area, bool Primary)>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfoW(hMonitor, ref info))
                {
                    var w = info.rcWork.Right - info.rcWork.Left;
                    var h = info.rcWork.Bottom - info.rcWork.Top;
                    if (w > 0 && h > 0)
                    {
                        var primary = (info.dwFlags & MONITORINFOF_PRIMARY) != 0 || (info.rcWork.Left == 0 && info.rcWork.Top == 0);
                        list.Add((new WindowGeometry.Area(info.rcWork.Left, info.rcWork.Top, w, h), primary));
                    }
                }
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception) { }

        if (list.Count > 0)
            return [.. list.OrderByDescending(x => x.Primary).Select(x => x.Area)];

        var vw = Math.Max(800, GetSystemMetrics(SM_CXVIRTUALSCREEN));
        var vh = Math.Max(600, GetSystemMetrics(SM_CYVIRTUALSCREEN));
        var vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        var vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        return [new WindowGeometry.Area(vx, vy, vw, vh)];
    }

    /// <summary>Returns the work area of the monitor nearest to <paramref name="hwnd"/> (or the primary monitor).</summary>
    public static WindowGeometry.Area GetPrimaryOrNearestWorkArea(IntPtr hwnd)
    {
        try
        {
            if (hwnd != IntPtr.Zero)
            {
                var hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                if (hMon != IntPtr.Zero)
                {
                    var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfoW(hMon, ref info))
                    {
                        var w = info.rcWork.Right - info.rcWork.Left;
                        var h = info.rcWork.Bottom - info.rcWork.Top;
                        if (w > 0 && h > 0)
                            return new WindowGeometry.Area(info.rcWork.Left, info.rcWork.Top, w, h);
                    }
                }
            }
        }
        catch (Exception) { }

        return GetConnectedWorkAreas()[0];
    }
}

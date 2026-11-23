using System.Runtime.InteropServices;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Kerno.UI.Tests;

/// <summary>
/// Synthetic keyboard input goes to whatever window is in the foreground. If anything else on the desktop takes
/// the foreground during a run (another app, the person using the machine), keys would be lost and tests would
/// fail at random. Every call first brings the window of the current <see cref="AppSession"/> back to the front.
/// </summary>
public static class Kbd
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    private static void EnsureForeground()
    {
        var s = AppSession.Current;
        if (s is null || s.App.HasExited) return;
        var hwnd = s.MainWindow.Properties.NativeWindowHandle.ValueOrDefault;
        if (GetForegroundWindow() == hwnd) return;
        s.MainWindow.SetForeground();
        Wait.UntilInputIsProcessed();
    }

    /// <summary>Types one character at a time so a foreground change mid-string loses nothing.</summary>
    public static void Type(string text)
    {
        foreach (var c in text) { EnsureForeground(); Keyboard.Type(c); }
    }
    public static void Type(params VirtualKeyShort[] keys) { EnsureForeground(); Keyboard.Type(keys); }
    public static void TypeSimultaneously(params VirtualKeyShort[] keys) { EnsureForeground(); Keyboard.TypeSimultaneously(keys); }
}

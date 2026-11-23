using Windows.System;

namespace Kerno.UI.WinUI.Helpers;

/// <summary>
/// Opens an attached file with its default app. A vault can come from someone else (a Notion export, a Kerno
/// backup), so a file that Windows would run as a program or script is never launched from here: Explorer shows
/// it selected instead, and the person decides.
/// </summary>
internal static class SafeOpen
{
    private static readonly HashSet<string> Executable = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "com", "scr", "bat", "cmd", "ps1", "psm1", "vbs", "vbe", "js", "jse", "wsf", "wsh", "msi", "msp", "msc",
        "lnk", "url", "pif", "cpl", "hta", "reg", "jar", "dll", "appx", "msix", "appinstaller", "application", "gadget",
        "inf", "scf", "settingcontent-ms", "library-ms", "iso", "img", "vhd", "vhdx", "docm", "xlsm", "pptm",
    };

    public static bool IsRisky(string path) => Executable.Contains(Path.GetExtension(path).TrimStart('.'));

    public static async Task OpenAsync(string path)
    {
        if (!File.Exists(path)) return;
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        if (!IsRisky(path))
        {
            await Launcher.LaunchFileAsync(file);
            return;
        }
        var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)!);
        await Launcher.LaunchFolderAsync(folder, new FolderLauncherOptions { ItemsToSelect = { file } });
    }
}

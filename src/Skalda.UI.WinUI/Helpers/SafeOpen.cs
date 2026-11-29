using Skalda.Core.Assets;
using Windows.System;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// Opens an attached file with its default app. A vault can come from someone else (a Notion export, a Skalda
/// backup, a database import), so a file that Windows would run as a program or script is never launched from here:
/// Explorer shows it selected instead, and the person decides.
/// </summary>
internal static class SafeOpen
{
    public static bool IsRisky(string path) => AttachmentSafety.IsRisky(path);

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

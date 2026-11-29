namespace Skalda.Core.Assets;

/// <summary>
/// Central security policy for attachments imported into or opened from a vault.
/// Files that an OS would execute as programs, scripts, installers, or macro-enabled documents
/// are flagged on import and must never be launched directly (reveal in Explorer instead).
/// </summary>
public static class AttachmentSafety
{
    private static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "com", "scr", "bat", "cmd", "ps1", "psm1", "psd1", "vbs", "vbe", "js", "jse",
        "wsf", "wsh", "msi", "msp", "msc", "lnk", "url", "pif", "cpl", "hta", "reg", "jar",
        "dll", "appx", "msix", "appinstaller", "application", "gadget", "inf", "scf",
        "settingcontent-ms", "library-ms", "iso", "img", "vhd", "vhdx", "docm", "xlsm", "pptm",
        "sh", "bash", "zsh", "py", "pyw", "rb", "pl", "php",
    };

    /// <summary>True when <paramref name="fileNameOrPath"/> has an extension that Windows or a shell could execute.</summary>
    public static bool IsRisky(string? fileNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrPath)) return false;
        var ext = Path.GetExtension(fileNameOrPath).TrimStart('.');
        return ext.Length > 0 && ExecutableExtensions.Contains(ext);
    }
}

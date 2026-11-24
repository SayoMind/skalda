using Kerno.Core;
using Kerno.Core.Model;

namespace Kerno.ViewModels;

/// <summary>Backups are lossless Kerno archives (.zip) of every page and database, written to a folder with simple retention.</summary>
public static class BackupService
{
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Kerno", "Backups");

    public static string ResolveFolder(BackupSettings s) => string.IsNullOrWhiteSpace(s.Folder) ? DefaultFolder : s.Folder;

    /// <summary>Automatic backup is on and the last one is older than the interval (or there was none).</summary>
    public static bool IsDue(BackupSettings s, DateTime utcNow) =>
        s.Auto && (s.LastBackupUtc is null || utcNow - s.LastBackupUtc.Value >= TimeSpan.FromDays(Math.Max(1, s.IntervalDays)));

    /// <summary>Writes a backup of the whole workspace and prunes old ones. Returns the archive path, or null if the vault has no pages.</summary>
    public static string? Run(Workspace ws, BackupSettings s, DateTime utcNow)
    {
        var roots = ws.Blocks.GetChildren(null).Where(b => b.IsPageLike).Select(b => b.Id).ToList();
        if (roots.Count == 0) return null;

        var folder = ResolveFolder(s);
        Directory.CreateDirectory(folder);
        var prefix = "kerno-" + Safe(ws.Vault.Info.Name) + "-";
        var path = Path.Combine(folder, $"{prefix}{utcNow.ToLocalTime():yyyyMMdd-HHmmss}.zip");
        var written = Kerno.Core.NotionCompat.KernoJson.Export(ws, roots, path).Path;

        s.LastBackupUtc = utcNow;
        Prune(folder, prefix, Math.Max(1, s.Keep));
        return written;
    }

    private static void Prune(string folder, string prefix, int keep)
    {
        var old = Directory.EnumerateFiles(folder, prefix + "*.zip")
            .OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal)
            .Skip(keep);
        foreach (var f in old)
        {
            try { File.Delete(f); }
            catch (IOException) { /* in use: keep it, try again next time */ }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string Safe(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || char.IsWhiteSpace(c) ? '_' : c));
}

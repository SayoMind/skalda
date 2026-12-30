using Skalda.Core;
using Skalda.Core.Model;

namespace Skalda.ViewModels;

/// <summary>Backups are lossless Skalda archives (.zip) of every page and database, written to a folder with simple retention.</summary>
public static class BackupService
{
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Skalda", "Backups");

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
        var prefix = "skalda-" + Safe(ws.Vault.Info.Name) + "-";
        var stem = Path.Combine(folder, $"{prefix}{utcNow.ToLocalTime():yyyyMMdd-HHmmss}");
        var temp = Path.Combine(folder, $"{Guid.NewGuid():N}.zip");
        var written = stem + ".zip";
        try
        {
            Skalda.Core.NotionCompat.SkaldaJson.Export(ws, roots, temp);
            for (var suffix = 2; ; suffix++)
            {
                try { File.Move(temp, written); break; }
                catch (IOException) when (File.Exists(written)) { written = $"{stem}-{suffix}.zip"; }
            }
        }
        finally { File.Delete(temp); }

        s.LastBackupUtc = utcNow;
        Prune(folder, prefix, Math.Max(1, s.Keep), written);
        return written;
    }

    private static void Prune(string folder, string prefix, int keep, string written)
    {
        var old = Directory.EnumerateFiles(folder, prefix + "*.zip")
            .OrderByDescending(f => f == written)
            .ThenByDescending(File.GetLastWriteTimeUtc)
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

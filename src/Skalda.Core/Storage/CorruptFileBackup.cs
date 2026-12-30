namespace Skalda.Core.Storage;

public static class CorruptFileBackup
{
    public static void Preserve(string path)
    {
        var latest = path + ".bad";
        var archive = $"{latest}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Guid.NewGuid():N}";
        if (File.Exists(latest)) File.Move(latest, archive);
        File.Copy(path, latest);

        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        foreach (var old in Directory.EnumerateFiles(folder, Path.GetFileName(latest) + "-*")
            .OrderDescending(StringComparer.Ordinal).Skip(2))
            File.Delete(old);
    }
}

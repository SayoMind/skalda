using System.IO.Compression;

namespace Skalda.Core.NotionCompat;

/// <summary>
/// Guards against zip bombs: an archive from outside is checked before anything is written to disk.
/// Sizes come from the archive's own directory, so a lying archive is also stopped while extracting
/// (<see cref="ExtractTo"/> counts the bytes it really writes).
/// </summary>
internal static class ZipLimits
{
    /// <summary>Real Notion exports of large workspaces reach a few GB; beyond this it is almost certainly not one.</summary>
    public const long DefaultMaxUnpackedBytes = 16L * 1024 * 1024 * 1024;
    public const int MaxEntries = 500_000;

    public static void Check(ZipArchive zip, long maxUnpackedBytes)
    {
        if (zip.Entries.Count > MaxEntries) throw new InvalidDataException($"The archive has too many files ({zip.Entries.Count:N0}).");
        long total = 0;
        foreach (var e in zip.Entries)
        {
            if (e.Length < 0) throw new InvalidDataException("The archive contains a corrupt negative entry length.");
            try { total = checked(total + e.Length); }
            catch (OverflowException) { throw new InvalidDataException("The archive unpacks to more data than is allowed; it was not imported."); }
            if (total > maxUnpackedBytes) throw new InvalidDataException("The archive unpacks to more data than is allowed; it was not imported.");
        }
    }

    /// <summary>Extracts one entry, stopping if it writes more than the budget left; returns the bytes written.</summary>
    public static long ExtractTo(ZipArchiveEntry entry, string dest, long budgetLeft)
    {
        using var input = entry.Open();
        using var output = File.Create(dest);
        var buffer = new byte[81920];
        long written = 0;
        int n;
        while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            written += n;
            if (written > budgetLeft) throw new InvalidDataException("The archive unpacks to more data than is allowed; it was not imported.");
            output.Write(buffer, 0, n);
        }
        return written;
    }
}

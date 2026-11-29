using Skalda.Core.Diagnostics;

namespace Skalda.Core.Storage.Smb;

public sealed record RemoteFileEntry(string RelativePath, long Length, DateTime LastWriteUtc);

/// <summary>
/// Abstraction over remote share I/O so <see cref="SmbNetworkStorageProvider"/> and <see cref="DistributedVaultLock"/>
/// can run directly against Windows SMB/Samba/DFS shares and be deterministically tested under simulated network faults.
/// </summary>
public interface IRemoteVaultChannel
{
    string RemoteRoot { get; }

    bool DirectoryExists(string relativeDir = "");
    void CreateDirectory(string relativeDir = "");
    bool FileExists(string relativePath);
    long? FileLength(string relativePath);
    byte[] ReadAllBytes(string relativePath);
    string ReadAllText(string relativePath);
    bool TryCreateNewFile(string relativePath, byte[] data);
    void WriteTempAndReplace(string relativePath, byte[] data);
    void CopyFromLocalAtomic(string localSourcePath, string remoteRelativePath);
    void CopyToLocalAtomic(string remoteRelativePath, string localDestinationPath);
    void DeleteFile(string relativePath);
    IReadOnlyList<RemoteFileEntry> ListFiles(string relativeDir, bool recursive = true);
    SmbAccessProbeResult ProbeReadWrite();
}

/// <summary>Standard <see cref="System.IO"/> channel over a mounted UNC, DFS, or mapped network folder.</summary>
public sealed class FileSystemRemoteVaultChannel : IRemoteVaultChannel
{
    public FileSystemRemoteVaultChannel(string remoteRoot)
    {
        if (string.IsNullOrWhiteSpace(remoteRoot)) throw new ArgumentException("Remote root cannot be empty.", nameof(remoteRoot));
        RemoteRoot = StoragePathHelper.Normalize(remoteRoot);
    }

    public string RemoteRoot { get; }

    private string FullPath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return RemoteRoot;
        var rel = relativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(RemoteRoot, rel));
        var rootPrefix = RemoteRoot + Path.DirectorySeparatorChar;
        if (!full.Equals(RemoteRoot, StringComparison.OrdinalIgnoreCase) && !full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException($"Path '{relativePath}' escapes remote root.");
        return full;
    }

    public bool DirectoryExists(string relativeDir = "") => Directory.Exists(FullPath(relativeDir));

    public void CreateDirectory(string relativeDir = "") => Directory.CreateDirectory(FullPath(relativeDir));

    public bool FileExists(string relativePath) => File.Exists(FullPath(relativePath));

    public long? FileLength(string relativePath)
    {
        var p = FullPath(relativePath);
        return File.Exists(p) ? new FileInfo(p).Length : null;
    }

    public byte[] ReadAllBytes(string relativePath) => File.ReadAllBytes(FullPath(relativePath));

    public string ReadAllText(string relativePath) => File.ReadAllText(FullPath(relativePath));

    public bool TryCreateNewFile(string relativePath, byte[] data)
    {
        var full = FullPath(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        try
        {
            using var fs = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
            fs.Write(data, 0, data.Length);
            fs.Flush(flushToDisk: true);
            return true;
        }
        catch (IOException) when (File.Exists(full))
        {
            return false;
        }
    }

    public void WriteTempAndReplace(string relativePath, byte[] data)
    {
        var full = FullPath(relativePath);
        var dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    public void CopyFromLocalAtomic(string localSourcePath, string remoteRelativePath)
    {
        var dest = FullPath(remoteRelativePath);
        var dir = Path.GetDirectoryName(dest)!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $".{Path.GetFileName(dest)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var src = new FileStream(localSourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough))
            {
                src.CopyTo(dst);
                dst.Flush(flushToDisk: true);
            }
            File.Move(tmp, dest, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    public void CopyToLocalAtomic(string remoteRelativePath, string localDestinationPath)
    {
        var srcPath = FullPath(remoteRelativePath);
        var dir = Path.GetDirectoryName(Path.GetFullPath(localDestinationPath))!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $".{Path.GetFileName(localDestinationPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var src = new FileStream(srcPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough))
            {
                src.CopyTo(dst);
                dst.Flush(flushToDisk: true);
            }
            File.Move(tmp, localDestinationPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    public void DeleteFile(string relativePath)
    {
        var full = FullPath(relativePath);
        if (File.Exists(full)) File.Delete(full);
    }

    public IReadOnlyList<RemoteFileEntry> ListFiles(string relativeDir, bool recursive = true)
    {
        var dir = FullPath(relativeDir);
        if (!Directory.Exists(dir)) return [];
        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var list = new List<RemoteFileEntry>();
        foreach (var f in Directory.EnumerateFiles(dir, "*", option))
        {
            var rel = Path.GetRelativePath(RemoteRoot, f).Replace(Path.DirectorySeparatorChar, '/');
            var fi = new FileInfo(f);
            list.Add(new RemoteFileEntry(rel, fi.Length, fi.LastWriteTimeUtc));
        }
        return list;
    }

    public SmbAccessProbeResult ProbeReadWrite()
    {
        try
        {
            var createdRoot = false;
            if (!Directory.Exists(RemoteRoot))
            {
                // Verify parent exists or directory can be created
                Directory.CreateDirectory(RemoteRoot);
                createdRoot = true;
            }
            // Read probe
            _ = Directory.EnumerateFileSystemEntries(RemoteRoot).Take(1).ToList();
            var canRead = true;

            // Write/delete probe
            var probe = Path.Combine(RemoteRoot, $".skalda-rw-probe-{Guid.NewGuid():N}.tmp");
            var canWrite = false;
            try
            {
                File.WriteAllText(probe, "skalda-probe");
                _ = File.ReadAllText(probe);
                File.Delete(probe);
                canWrite = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Info($"SMB write probe failed for '{RemoteRoot}': {ex.Message}");
            }
            finally
            {
                if (File.Exists(probe)) try { File.Delete(probe); } catch (IOException) { }
                if (createdRoot && canWrite && !Directory.EnumerateFileSystemEntries(RemoteRoot).Any())
                {
                    try { Directory.Delete(RemoteRoot, false); } catch (IOException) { }
                }
            }

            var vaultExists = File.Exists(Path.Combine(RemoteRoot, Vault.InfoFileName));
            SmbLockInfo? lockInfo = null;
            var lockPath = Path.Combine(RemoteRoot, DistributedVaultLock.LockFileName);
            if (File.Exists(lockPath))
            {
                try
                {
                    lockInfo = System.Text.Json.JsonSerializer.Deserialize<SmbLockInfo>(File.ReadAllText(lockPath));
                }
                catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) { }
            }
            var hasActiveLock = lockInfo is not null &&
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - lockInfo.HeartbeatUtcMs <= lockInfo.TtlMs;

            return new SmbAccessProbeResult(true, canRead, canWrite, vaultExists, hasActiveLock, lockInfo,
                canWrite ? null : "Read-only permissions on target folder.", null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return new SmbAccessProbeResult(false, false, false, false, false, null, ex.Message, null);
        }
    }
}

using Skalda.Core.Assets;
using Skalda.Core.Storage.Smb;
using Microsoft.Data.Sqlite;

namespace Skalda.Core.Storage;

public sealed record StorageMigrationResult(
    string TargetRoot,
    StorageLocationKind TargetKind,
    int CopiedAssets,
    long CopiedBytes);

/// <summary>
/// Probes target permissions (local or SMB) and safely migrates an existing vault
/// (SQLite database after WAL checkpoint + assets + vault.json) between local disk and SMB shares.
/// </summary>
public static class StorageMigrationService
{
    public static Task<SmbAccessProbeResult> ProbeTargetAsync(
        string targetPath,
        ISmbSessionConnector? connector = null,
        SmbCredentialMode credentialMode = SmbCredentialMode.CurrentSession,
        string? username = null,
        string? password = null,
        bool saveCredentials = false,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(targetPath))
                return new SmbAccessProbeResult(false, false, false, false, false, null, "Path is empty.", null);

            connector ??= NullSmbSessionConnector.Instance;
            var isNet = connector.IsNetworkPath(targetPath);
            string? resolvedUnc = null;
            if (isNet)
            {
                var conn = connector.Connect(targetPath, credentialMode, username, password, saveCredentials);
                if (!conn.Success)
                    return new SmbAccessProbeResult(false, false, false, false, false, null, conn.ErrorMessage, conn.ResolvedUncPath);
                resolvedUnc = conn.ResolvedUncPath;
            }

            var channel = new FileSystemRemoteVaultChannel(targetPath);
            var probe = channel.ProbeReadWrite();
            return probe with { ResolvedUncPath = resolvedUnc ?? connector.ResolveUncPath(targetPath) };
        }, ct);
    }

    /// <summary>
    /// Migrates <paramref name="sourceWorkspace"/> into <paramref name="targetRoot"/> (either local disk or SMB share).
    /// Checkpoints SQLite WAL via online backup, copies <c>vault.json</c> and <c>assets/</c> with progress reporting,
    /// and verifies the migrated SQLite file before finishing.
    /// </summary>
    public static async Task<StorageMigrationResult> MigrateWorkspaceAsync(
        Workspace sourceWorkspace,
        string targetRoot,
        StorageLocationKind targetKind,
        ISmbSessionConnector? connector = null,
        SmbCredentialMode credentialMode = SmbCredentialMode.CurrentSession,
        string? username = null,
        string? password = null,
        bool saveCredentials = false,
        string? smbBaseCacheRoot = null,
        IProgress<StorageTransferProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(targetRoot)) throw new ArgumentException("Target path cannot be empty.", nameof(targetRoot));
        targetRoot = StoragePathHelper.Normalize(targetRoot);
        var sourceWorkingRoot = sourceWorkspace.Vault.Root;

        if (string.Equals(StoragePathHelper.Normalize(sourceWorkspace.Vault.Location), targetRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Target folder is the same as the current vault location.");

        connector ??= NullSmbSessionConnector.Instance;
        if (targetKind == StorageLocationKind.SmbNetwork)
        {
            var conn = connector.Connect(targetRoot, credentialMode, username, password, saveCredentials);
            if (!conn.Success) throw new IOException(conn.ErrorMessage ?? $"Cannot connect to '{targetRoot}'.");
        }

        // Capture a clean SQLite snapshot on the owning thread before async I/O.
        progress?.Report(new StorageTransferProgress("sto.mig.phaseCheckpoint", 0, 1, 0, 0));
        var stageDir = Path.Combine(Path.GetTempPath(), "skalda-migrate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stageDir);
        var stagedDb = Path.Combine(stageDir, Vault.DbFileName);
        if (!SmbNetworkStorageProvider.CaptureDatabaseSnapshot(sourceWorkspace.Vault.Connection, stagedDb))
            throw new IOException("Could not create a consistent SQLite snapshot for migration.");

        try
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var targetChannel = new FileSystemRemoteVaultChannel(targetRoot);
                var probe = targetChannel.ProbeReadWrite();
                if (!probe.Reachable || !probe.CanWrite)
                    throw new IOException(probe.ErrorMessage ?? $"Target '{targetRoot}' is not writable.");
                if (targetChannel.FileExists(Vault.InfoFileName))
                    throw new IOException($"A vault already exists at '{targetRoot}'.");

                var assetsDir = Path.Combine(sourceWorkingRoot, Vault.AssetsDirName);
                var assetFiles = Directory.Exists(assetsDir)
                    ? Directory.EnumerateFiles(assetsDir, "*", SearchOption.AllDirectories)
                        .Where(f => !f.EndsWith(".chunks.json", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                        .ToList()
                    : [];

                long dbSize = new FileInfo(stagedDb).Length;
                long infoSize = new FileInfo(Path.Combine(sourceWorkingRoot, Vault.InfoFileName)).Length;
                long totalBytes = dbSize + infoSize + assetFiles.Sum(f => new FileInfo(f).Length);
                var totalItems = assetFiles.Count + 2;
                long copiedBytes = 0;
                var completed = 0;

                // Acquire distributed lock on SMB target while populating it.
                DistributedVaultLock? targetLock = null;
                if (targetKind == StorageLocationKind.SmbNetwork)
                {
                    targetChannel.CreateDirectory();
                    targetLock = new DistributedVaultLock(targetChannel, user: username ?? Environment.UserName);
                    targetLock.Acquire();
                }

                try
                {
                    targetChannel.CreateDirectory();
                    targetChannel.CreateDirectory(Vault.AssetsDirName);

                    ct.ThrowIfCancellationRequested();
                    progress?.Report(new StorageTransferProgress("sto.mig.phaseDatabase", completed, totalItems, copiedBytes, totalBytes));
                    targetChannel.CopyFromLocalAtomic(stagedDb, Vault.DbFileName);
                    copiedBytes += dbSize;
                    completed++;
                    progress?.Report(new StorageTransferProgress("sto.mig.phaseDatabase", completed, totalItems, copiedBytes, totalBytes));

                    var copiedAssets = 0;
                    foreach (var file in assetFiles)
                    {
                        ct.ThrowIfCancellationRequested();
                        var rel = Path.GetRelativePath(sourceWorkingRoot, file).Replace(Path.DirectorySeparatorChar, '/');
                        targetChannel.CopyFromLocalAtomic(file, rel);
                        var len = new FileInfo(file).Length;
                        copiedBytes += len;
                        completed++;
                        copiedAssets++;
                        progress?.Report(new StorageTransferProgress("sto.mig.phaseAssets", completed, totalItems, copiedBytes, totalBytes));
                    }

                    // Write vault.json last so partial copies are never seen as complete vaults.
                    ct.ThrowIfCancellationRequested();
                    targetChannel.CopyFromLocalAtomic(Path.Combine(sourceWorkingRoot, Vault.InfoFileName), Vault.InfoFileName);
                    copiedBytes += infoSize;
                    completed++;
                    progress?.Report(new StorageTransferProgress("sto.mig.phaseVerify", completed, totalItems, copiedBytes, totalBytes));

                    // Verify integrity on target or via local disk provider
                    if (targetKind == StorageLocationKind.LocalDisk)
                    {
                        using var verifyConn = new SqliteConnection(new SqliteConnectionStringBuilder
                        {
                            DataSource = Path.Combine(targetRoot, Vault.DbFileName),
                            Mode = SqliteOpenMode.ReadOnly,
                            Pooling = false,
                        }.ToString());
                        verifyConn.Open();
                        var ok = verifyConn.Scalar("PRAGMA integrity_check") as string;
                        if (!string.Equals(ok, "ok", StringComparison.OrdinalIgnoreCase))
                            throw new IOException($"Target database integrity check failed: {ok}");

                        // Build local chunk manifests on local target.
                        using var localProvider = new LocalDiskStorageProvider(targetRoot);
                        foreach (var a in sourceWorkspace.Assets.List())
                        {
                            var destAsset = Path.Combine(targetRoot, Vault.AssetsDirName, a.Hash[..2], a.Ext.Length > 0 ? $"{a.Hash}.{a.Ext}" : a.Hash);
                            localProvider.OnAssetWritten(a, destAsset);
                        }
                    }
                    else
                    {
                        // Pre-seed local SMB cache so switching immediately hits warm cache without re-downloading.
                        var cacheDir = SmbCacheLayout.GetCacheDirectory(targetRoot, smbBaseCacheRoot);
                        Directory.CreateDirectory(cacheDir);
                        Directory.CreateDirectory(Path.Combine(cacheDir, Vault.AssetsDirName));
                        File.Copy(Path.Combine(sourceWorkingRoot, Vault.InfoFileName), Path.Combine(cacheDir, Vault.InfoFileName), overwrite: true);
                        File.Copy(stagedDb, Path.Combine(cacheDir, Vault.DbFileName), overwrite: true);
                        var dbSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(stagedDb)));
                        foreach (var file in assetFiles)
                        {
                            var rel = Path.GetRelativePath(sourceWorkingRoot, file);
                            var dest = Path.Combine(cacheDir, rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                            File.Copy(file, dest, overwrite: true);
                        }
                        var state = SmbCacheLayout.LoadState(cacheDir, targetRoot);
                        state.LastSyncedRemoteDbSha256 = dbSha;
                        state.HasPendingDbSync = false;
                        state.PendingAssets.Clear();
                        state.LastSyncedUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        SmbCacheLayout.SaveState(cacheDir, state);
                    }

                    return new StorageMigrationResult(targetRoot, targetKind, copiedAssets, copiedBytes);
                }
                finally
                {
                    targetLock?.Release();
                }
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(stageDir)) try { Directory.Delete(stageDir, recursive: true); } catch (IOException) { }
        }
    }
}

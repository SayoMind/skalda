using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Skalda.Core.Assets;
using Skalda.Core.Diagnostics;
using Microsoft.Data.Sqlite;

namespace Skalda.Core.Storage.Smb;

/// <summary>
/// Network SMB / Samba / NAS / DFS workspace provider.
/// <para>
/// Runs SQLite WAL exclusively inside the local cache (<c>%LOCALAPPDATA%\Skalda\SmbCache\&lt;vault_hash&gt;</c>),
/// coordinates remote access through <see cref="DistributedVaultLock"/> (<c>.skalda.lock</c> with TTL + heartbeat),
/// copies <c>skalda.db</c> atomically after <c>PRAGMA wal_checkpoint(TRUNCATE)</c> + SQLite online backup,
/// syncs <c>/assets</c> incrementally by SHA-256, and falls back gracefully to offline cache mode on network drops.
/// </para>
/// </summary>
public sealed class SmbNetworkStorageProvider : IWorkspaceStorageProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly byte[] SqliteMagic = Encoding.ASCII.GetBytes("SQLite format 3\0");

    private readonly IRemoteVaultChannel _channel;
    private readonly ISmbSessionConnector _connector;
    private readonly IClock _clock;
    private readonly DistributedVaultLock _lock;
    private readonly SmbCredentialMode _credentialMode;
    private readonly string? _username;
    private readonly string? _password;
    private readonly int _chunkSize;
    private readonly SemaphoreSlim _asyncSyncGate = new(1, 1);
    private readonly object _stateGate = new();

    private SmbSyncStateFile _state;
    private StorageStatusSnapshot _status;
    private bool _disposed;

    public SmbNetworkStorageProvider(
        string remoteRoot,
        ISmbSessionConnector? connector = null,
        SmbCredentialMode credentialMode = SmbCredentialMode.CurrentSession,
        string? username = null,
        string? password = null,
        string? baseCacheRoot = null,
        IRemoteVaultChannel? channel = null,
        IClock? clock = null,
        TimeSpan? lockTtl = null,
        string? lockOwnerId = null,
        int chunkSize = AssetChunker.DefaultChunkSize)
    {
        if (string.IsNullOrWhiteSpace(remoteRoot)) throw new ArgumentException("Remote SMB path cannot be empty.", nameof(remoteRoot));
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));

        VaultRoot = StoragePathHelper.Normalize(remoteRoot);
        LocalWorkingRoot = SmbCacheLayout.GetCacheDirectory(VaultRoot, baseCacheRoot);
        _connector = connector ?? NullSmbSessionConnector.Instance;
        _channel = channel ?? new FileSystemRemoteVaultChannel(VaultRoot);
        _clock = clock ?? SystemClock.Instance;
        _credentialMode = credentialMode;
        _username = username;
        _password = password;
        _chunkSize = chunkSize;
        _lock = new DistributedVaultLock(_channel, _clock, ownerId: lockOwnerId, user: username ?? Environment.UserName, ttl: lockTtl);

        Directory.CreateDirectory(LocalWorkingRoot);
        _state = SmbCacheLayout.LoadState(LocalWorkingRoot, VaultRoot);
        _status = new StorageStatusSnapshot(
            StorageLocationKind.SmbNetwork,
            StorageSyncState.Syncing,
            VaultRoot,
            LocalWorkingRoot,
            _state.LastSyncedUtcMs is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null,
            null,
            _state.PendingAssets.Count,
            SupportsTableAttachmentTransfer: false);
    }

    public string ProviderId => "smb";
    public StorageLocationKind Kind => StorageLocationKind.SmbNetwork;
    public string VaultRoot { get; }
    public string LocalWorkingRoot { get; }
    public bool SupportsTableAttachmentTransfer => false;
    public DistributedVaultLock Lock => _lock;
    public IRemoteVaultChannel Channel => _channel;
    public StorageStatusSnapshot Status => _status;

    public event EventHandler<StorageStatusSnapshot>? StatusChanged;

    private string LocalInfoPath => Path.Combine(LocalWorkingRoot, Vault.InfoFileName);
    private string LocalDbPath => Path.Combine(LocalWorkingRoot, Vault.DbFileName);
    private string LocalAssetsDir => Path.Combine(LocalWorkingRoot, Vault.AssetsDirName);
    private string StagedDbPath => Path.Combine(LocalWorkingRoot, SmbCacheLayout.StageDirName, Vault.DbFileName);

    public bool VaultExists()
    {
        try
        {
            EnsureConnected();
            if (_channel.FileExists(Vault.InfoFileName)) return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            Log.Info($"SMB VaultExists fell back to cache check for '{VaultRoot}': {ex.Message}");
        }
        return File.Exists(LocalInfoPath) && File.Exists(LocalDbPath);
    }

    public VaultInfo PrepareOpen(bool createIfMissing, string? newVaultName = null)
    {
        Directory.CreateDirectory(LocalWorkingRoot);
        Directory.CreateDirectory(LocalAssetsDir);

        if (createIfMissing)
        {
            EnsureConnectedOrThrow();
            if (_channel.FileExists(Vault.InfoFileName))
                throw new IOException($"A vault already exists at '{VaultRoot}'.");
            var probe = _channel.ProbeReadWrite();
            if (!probe.Reachable || !probe.CanWrite)
                throw new IOException(probe.ErrorMessage ?? $"Cannot write to SMB share '{VaultRoot}'.");

            _channel.CreateDirectory();
            _channel.CreateDirectory(Vault.AssetsDirName);
            _lock.Acquire();
            var info = new VaultInfo(Vault.CurrentFormatVersion, newVaultName ?? DefaultName(VaultRoot), Ids.New());
            var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(info, JsonOptions));
            _channel.WriteTempAndReplace(Vault.InfoFileName, jsonBytes);
            WriteLocalFileAtomic(LocalInfoPath, jsonBytes);
            lock (_stateGate)
            {
                _state.HasPendingDbSync = true;
                _state.PendingAssets.Clear();
                SmbCacheLayout.SaveState(LocalWorkingRoot, _state);
            }
            SetStatus(StorageSyncState.Synced, detail: null);
            return info;
        }

        try
        {
            EnsureConnectedOrThrow();
            if (!_channel.DirectoryExists() || !_channel.FileExists(Vault.InfoFileName))
            {
                // Network share is reachable but does not contain a Skalda vault.
                throw new VaultFormatException($"'{VaultRoot}' is not a Skalda vault (no {Vault.InfoFileName}).");
            }

            var remoteInfoBytes = _channel.ReadAllBytes(Vault.InfoFileName);
            var info = ParseVaultInfo(remoteInfoBytes);

            _lock.Acquire();
            WriteLocalFileAtomic(LocalInfoPath, remoteInfoBytes);

            var conflict = PullDatabaseIntoCacheIfClean();
            PullMissingAssetsIncremental();

            lock (_stateGate)
            {
                _state.LastSyncedUtcMs = _clock.NowMs;
                SmbCacheLayout.SaveState(LocalWorkingRoot, _state);
            }
            SetStatus(conflict ? StorageSyncState.Conflict : StorageSyncState.Synced,
                conflict ? "Local offline edits and newer SMB database both preserved." : null);
            return info;
        }
        catch (SmbLockException)
        {
            throw;
        }
        catch (VaultFormatException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            if (File.Exists(LocalInfoPath) && File.Exists(LocalDbPath))
            {
                Log.Warning($"SMB share '{VaultRoot}' unreachable; opening offline cache at '{LocalWorkingRoot}'", ex);
                var cached = ParseVaultInfo(File.ReadAllBytes(LocalInfoPath));
                SetStatus(StorageSyncState.OfflineCache, ex.Message);
                return cached;
            }
            throw new IOException($"SMB share '{VaultRoot}' is unreachable and no offline cache exists: {ex.Message}", ex);
        }
    }

    public void OnAssetWritten(Asset asset, string localAssetPath)
    {
        if (!File.Exists(localAssetPath)) return;
        var manifestPath = AssetChunker.GetManifestPath(LocalAssetsDir, asset.Hash);
        if (AssetChunker.ReadManifest(manifestPath) is not { ChunkSize: var cs, TotalSize: var ts } || cs != _chunkSize || ts != asset.Size)
        {
            var manifest = AssetChunker.BuildManifest(localAssetPath, asset.Hash, _clock.NowMs, _chunkSize);
            AssetChunker.WriteManifestAtomic(manifestPath, manifest);
        }

        var rel = AssetRelPath(asset);
        lock (_stateGate)
        {
            if (!_state.PendingAssets.Contains(rel, StringComparer.OrdinalIgnoreCase))
                _state.PendingAssets.Add(rel);
            SmbCacheLayout.SaveState(LocalWorkingRoot, _state);
        }
        SetStatus(_status.SyncState, _status.Detail);
    }

    public string? EnsureAssetAvailable(Asset asset, string localAssetPath)
    {
        if (File.Exists(localAssetPath)) return localAssetPath;
        var rel = AssetRelPath(asset);
        try
        {
            EnsureConnectedOrThrow();
            if (!_channel.FileExists(rel)) return null;
            _channel.CopyToLocalAtomic(rel, localAssetPath);
            var manifest = AssetChunker.BuildManifest(localAssetPath, asset.Hash, _clock.NowMs, _chunkSize);
            AssetChunker.WriteManifestAtomic(AssetChunker.GetManifestPath(LocalAssetsDir, asset.Hash), manifest);
            return File.Exists(localAssetPath) ? localAssetPath : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            Log.Info($"Could not fetch SMB asset '{rel}' while offline: {ex.Message}");
            SetStatus(StorageSyncState.OfflineCache, ex.Message);
            return null;
        }
    }

    public void OnAssetDeleted(Asset asset, string localAssetPath)
    {
        var manifestPath = AssetChunker.GetManifestPath(LocalAssetsDir, asset.Hash);
        if (File.Exists(manifestPath)) try { File.Delete(manifestPath); } catch (IOException) { }

        var rel = AssetRelPath(asset);
        lock (_stateGate)
        {
            _state.PendingAssets.RemoveAll(p => string.Equals(p, rel, StringComparison.OrdinalIgnoreCase));
            SmbCacheLayout.SaveState(LocalWorkingRoot, _state);
        }
        try
        {
            if (_status.SyncState == StorageSyncState.Synced && _lock.IsHeld)
                _channel.DeleteFile(rel);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Checkpoints SQLite WAL to main DB, takes an atomic local backup snapshot, and syncs DB + assets to the SMB share.
    /// Never throws on transient network disconnects: transitions to <see cref="StorageSyncState.OfflineCache"/> instead.
    /// </summary>
    private long _dbSyncGeneration;

    public StorageSyncState FlushAndSync(SqliteConnection? activeConnection, bool releaseLock = false)
    {
        if (_disposed) return _status.SyncState;

        _asyncSyncGate.Wait();
        try
        {
            if (activeConnection is not null)
            {
                if (!CaptureDatabaseSnapshot(activeConnection, StagedDbPath))
                    return _status.SyncState;
            }
            else if (File.Exists(LocalDbPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StagedDbPath)!);
                File.Copy(LocalDbPath, StagedDbPath, overwrite: true);
            }

            lock (_stateGate)
            {
                _dbSyncGeneration++;
                _state.HasPendingDbSync = true;
                SmbCacheLayout.SaveState(LocalWorkingRoot, _state);
            }

            return SyncStagedInternal(releaseLock);
        }
        finally
        {
            _asyncSyncGate.Release();
        }
    }

    /// <summary>
    /// Non-blocking asynchronous sync: takes the fast local SQLite snapshot via <paramref name="snapshotDb"/> under
    /// the sync gate and runs all SMB share network I/O on a background thread.
    /// </summary>
    public async Task<StorageSyncState> SyncAsync(Func<string, bool>? snapshotDb = null, CancellationToken ct = default)
    {
        if (_disposed) return _status.SyncState;

        await _asyncSyncGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (snapshotDb is not null)
            {
                if (!snapshotDb(StagedDbPath))
                    return _status.SyncState;
                lock (_stateGate)
                {
                    _dbSyncGeneration++;
                    _state.HasPendingDbSync = true;
                    SmbCacheLayout.SaveState(LocalWorkingRoot, _state);
                }
            }

            SetStatus(StorageSyncState.Syncing, null);
            return await Task.Run(() => SyncStagedInternal(releaseLock: false), ct).ConfigureAwait(false);
        }
        finally
        {
            _asyncSyncGate.Release();
        }
    }

    public void Heartbeat()
    {
        if (_disposed) return;
        try
        {
            if (_status.SyncState == StorageSyncState.OfflineCache)
            {
                TryReconnectAndSync();
                return;
            }
            EnsureConnectedOrThrow();
            var hb = _lock.RenewHeartbeat();
            if (hb.Status == LockHeartbeatStatus.LostToOther)
            {
                SetStatus(StorageSyncState.Conflict,
                    $"Lock lost to {hb.CurrentHolder?.User} on {hb.CurrentHolder?.Machine}.");
                return;
            }
            if (_state.HasPendingDbSync || _state.PendingAssets.Count > 0)
                SyncStagedInternal(releaseLock: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            SetStatus(StorageSyncState.OfflineCache, ex.Message);
        }
    }

    public StorageSyncState TryReconnectAndSync(SqliteConnection? activeConnection = null)
    {
        if (_disposed) return _status.SyncState;
        if (activeConnection is not null)
            return FlushAndSync(activeConnection, releaseLock: false);
        return SyncStagedInternal(releaseLock: false);
    }

    /// <summary>Takes a consistent local snapshot of <paramref name="source"/> into <paramref name="stageFile"/> after WAL truncate.</summary>
    public static bool CaptureDatabaseSnapshot(SqliteConnection source, string stageFile)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(stageFile))!;
            Directory.CreateDirectory(dir);
            var tmp = stageFile + $".{Guid.NewGuid():N}.tmp";
            try
            {
                lock (source)
                {
                    try { source.Exec("PRAGMA wal_checkpoint(TRUNCATE)"); }
                    catch (SqliteException ex) { Log.Info($"Checkpoint skipped before backup: {ex.Message}"); }

                    using var dest = new SqliteConnection(new SqliteConnectionStringBuilder
                    {
                        DataSource = tmp,
                        Pooling = false,
                        Mode = SqliteOpenMode.ReadWriteCreate,
                    }.ToString());
                    dest.Open();
                    source.BackupDatabase(dest);
                }
                if (!HasValidSqliteHeader(tmp))
                    return false;
                File.Move(tmp, stageFile, overwrite: true);
                return true;
            }
            finally
            {
                if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or SqliteException or InvalidOperationException)
        {
            Log.Warning("Local SMB staging snapshot failed", ex);
            return false;
        }
    }

    private StorageSyncState SyncStagedInternal(bool releaseLock)
    {
        try
        {
            EnsureConnectedOrThrow();
            if (!_channel.DirectoryExists())
                throw new IOException($"SMB directory '{VaultRoot}' is unreachable.");

            if (!_lock.IsHeld)
            {
                _lock.Acquire();
            }
            else
            {
                var hb = _lock.RenewHeartbeat();
                if (hb.Status == LockHeartbeatStatus.LostToOther)
                {
                    SetStatus(StorageSyncState.Conflict,
                        $"Lock taken over by {hb.CurrentHolder?.User} on {hb.CurrentHolder?.Machine}.");
                    return StorageSyncState.Conflict;
                }
            }

            // Before pushing local pending DB after an offline gap, check if someone else updated remote DB.
            string? pendingDbSource = null;
            bool shouldPushDb;
            long capturedGeneration;
            List<string> pendingAssets;
            lock (_stateGate)
            {
                shouldPushDb = _state.HasPendingDbSync;
                capturedGeneration = _dbSyncGeneration;
                pendingAssets = [.. _state.PendingAssets];
            }

            if (shouldPushDb)
            {
                var remoteDbSha = _channel.FileExists(Vault.DbFileName) ? ComputeSha256(_channel.ReadAllBytes(Vault.DbFileName)) : null;
                if (remoteDbSha is not null && _state.LastSyncedRemoteDbSha256 is not null &&
                    !string.Equals(remoteDbSha, _state.LastSyncedRemoteDbSha256, StringComparison.Ordinal))
                {
                    // Another client modified the remote DB while we were offline: keep safety copies and report Conflict.
                    var conflictCopy = Path.Combine(LocalWorkingRoot, $"skalda.remote-conflict-{_clock.NowMs}.db");
                    _channel.CopyToLocalAtomic(Vault.DbFileName, conflictCopy);
                    SetStatus(StorageSyncState.Conflict, $"Conflict detected; remote snapshot saved to {Path.GetFileName(conflictCopy)}.");
                    return StorageSyncState.Conflict;
                }
                pendingDbSource = File.Exists(StagedDbPath) ? StagedDbPath : (File.Exists(LocalDbPath) ? LocalDbPath : null);
            }

            // 1. Incremental asset upload (skip any hash already present on remote)
            var remainingAssets = new List<string>();
            foreach (var rel in pendingAssets)
            {
                var localFile = Path.Combine(LocalWorkingRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(localFile)) continue;
                if (!_channel.FileExists(rel))
                    _channel.CopyFromLocalAtomic(localFile, rel);
            }
            // Also scan local assets dir in case any file was missed
            if (Directory.Exists(LocalAssetsDir))
            {
                foreach (var file in Directory.EnumerateFiles(LocalAssetsDir, "*", SearchOption.AllDirectories))
                {
                    if (file.EndsWith(".chunks.json", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var rel = Path.GetRelativePath(LocalWorkingRoot, file).Replace(Path.DirectorySeparatorChar, '/');
                    if (!_channel.FileExists(rel))
                        _channel.CopyFromLocalAtomic(file, rel);
                }
            }

            // 2. Atomic DB replacement on SMB share
            string? newRemoteHash = _state.LastSyncedRemoteDbSha256;
            if (pendingDbSource is not null && HasValidSqliteHeader(pendingDbSource))
            {
                _channel.CopyFromLocalAtomic(pendingDbSource, Vault.DbFileName);
                newRemoteHash = ComputeFileSha256(pendingDbSource);
            }

            lock (_stateGate)
            {
                _state.PendingAssets = remainingAssets;
                if (_dbSyncGeneration == capturedGeneration)
                    _state.HasPendingDbSync = false;
                _state.LastSyncedRemoteDbSha256 = newRemoteHash;
                _state.LastSyncedUtcMs = _clock.NowMs;
                SmbCacheLayout.SaveState(LocalWorkingRoot, _state);
            }

            if (releaseLock) _lock.Release();
            return SetStatus(StorageSyncState.Synced, null);
        }
        catch (SmbLockException ex)
        {
            Log.Warning("SMB sync paused due to lock conflict", ex);
            return SetStatus(StorageSyncState.Conflict, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            Log.Warning($"SMB share '{VaultRoot}' unavailable; operating in offline cache", ex);
            return SetStatus(StorageSyncState.OfflineCache, ex.Message);
        }
    }

    private bool PullDatabaseIntoCacheIfClean()
    {
        if (!_channel.FileExists(Vault.DbFileName)) return false;

        var remoteBytes = _channel.ReadAllBytes(Vault.DbFileName);
        var remoteHash = ComputeSha256(remoteBytes);

        if (_state.HasPendingDbSync && File.Exists(LocalDbPath))
        {
            if (_state.LastSyncedRemoteDbSha256 is null || string.Equals(remoteHash, _state.LastSyncedRemoteDbSha256, StringComparison.Ordinal))
            {
                // Remote untouched since our last sync; push our cached offline edits right after opening.
                return false;
            }
            var conflictCopy = Path.Combine(LocalWorkingRoot, $"skalda.remote-conflict-{_clock.NowMs}.db");
            WriteLocalFileAtomic(conflictCopy, remoteBytes);
            return true;
        }

        // Clean cache: pull remote DB atomically and remove any stale local WAL/SHM.
        var tmp = Path.Combine(LocalWorkingRoot, $".pull-{Guid.NewGuid():N}.db");
        try
        {
            File.WriteAllBytes(tmp, remoteBytes);
            if (!HasValidSqliteHeader(tmp))
                throw new VaultFormatException("Remote skalda.db is not a valid SQLite database.");
            File.Move(tmp, LocalDbPath, overwrite: true);
            foreach (var sidecar in new[] { LocalDbPath + "-wal", LocalDbPath + "-shm" })
                if (File.Exists(sidecar)) File.Delete(sidecar);
            lock (_stateGate)
            {
                _state.LastSyncedRemoteDbSha256 = remoteHash;
                _state.HasPendingDbSync = false;
                SmbCacheLayout.SaveState(LocalWorkingRoot, _state);
            }
            return false;
        }
        finally
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    private static string ComputeFileSha256(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        return Convert.ToHexStringLower(SHA256.HashData(fs));
    }

    private void PullMissingAssetsIncremental()
    {
        if (!_channel.DirectoryExists(Vault.AssetsDirName)) return;
        var rootBoundary = Path.GetFullPath(LocalWorkingRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var remote in _channel.ListFiles(Vault.AssetsDirName, recursive: true))
        {
            if (remote.RelativePath.EndsWith(".chunks.json", StringComparison.OrdinalIgnoreCase) ||
                remote.RelativePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                continue;
            var relSanitized = remote.RelativePath.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(relSanitized)) continue;
            var localPath = Path.GetFullPath(Path.Combine(LocalWorkingRoot, relSanitized));
            if (!localPath.StartsWith(rootBoundary, StringComparison.OrdinalIgnoreCase)) continue;
            if (File.Exists(localPath) && new FileInfo(localPath).Length == remote.Length) continue;
            _channel.CopyToLocalAtomic(remote.RelativePath, localPath);
        }
    }

    private void EnsureConnected()
    {
        _connector.Connect(VaultRoot, _credentialMode, _username, _password, saveCredentials: false);
    }

    private void EnsureConnectedOrThrow()
    {
        var r = _connector.Connect(VaultRoot, _credentialMode, _username, _password, saveCredentials: false);
        if (!r.Success)
            throw new IOException(r.ErrorMessage ?? $"Could not connect to SMB share '{VaultRoot}'.");
    }

    private StorageSyncState SetStatus(StorageSyncState state, string? detail)
    {
        int pending;
        long? lastMs;
        lock (_stateGate)
        {
            pending = _state.PendingAssets.Count + (_state.HasPendingDbSync ? 1 : 0);
            lastMs = _state.LastSyncedUtcMs;
        }
        var snap = new StorageStatusSnapshot(
            StorageLocationKind.SmbNetwork,
            state,
            VaultRoot,
            LocalWorkingRoot,
            lastMs is { } m ? DateTimeOffset.FromUnixTimeMilliseconds(m) : null,
            detail,
            pending,
            SupportsTableAttachmentTransfer: false);
        _status = snap;
        StatusChanged?.Invoke(this, snap);
        return state;
    }

    private static VaultInfo ParseVaultInfo(byte[] data)
    {
        VaultInfo? info;
        try { info = JsonSerializer.Deserialize<VaultInfo>(data); }
        catch (JsonException ex) { throw new VaultFormatException($"{Vault.InfoFileName} is corrupt.", ex); }
        if (info is null || string.IsNullOrEmpty(info.Id))
            throw new VaultFormatException($"{Vault.InfoFileName} is corrupt.");
        if (info.FormatVersion > Vault.CurrentFormatVersion)
            throw new VaultFormatException($"Vault format {info.FormatVersion} is newer than this version of Skalda supports.");
        return info;
    }

    private static void WriteLocalFileAtomic(string path, byte[] data)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    private static bool HasValidSqliteHeader(string path)
    {
        if (!File.Exists(path)) return false;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length < SqliteMagic.Length) return false;
        Span<byte> buf = stackalloc byte[SqliteMagic.Length];
        var n = fs.Read(buf);
        return n == SqliteMagic.Length && buf.SequenceEqual(SqliteMagic);
    }

    private static string ComputeSha256(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static string AssetRelPath(Asset asset) =>
        $"{Vault.AssetsDirName}/{asset.Hash[..2]}/{(asset.Ext.Length > 0 ? $"{asset.Hash}.{asset.Ext}" : asset.Hash)}";

    private static string DefaultName(string path) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(StoragePathHelper.Normalize(path))) is { Length: > 0 } n ? n : "Skalda";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lock.Release();
        _asyncSyncGate.Dispose();
    }
}

using System.Text.Json;
using Skalda.Core.Assets;
using Microsoft.Data.Sqlite;

namespace Skalda.Core.Storage;

/// <summary>
/// Local-disk workspace storage: keeps full compatibility with SQLite WAL + schema v4+,
/// profile vault isolation (<c>Users\&lt;profile&gt;\...</c>), and builds fixed-size SHA-256 chunk
/// manifests (<c>assets/ab/&lt;hash&gt;.chunks.json</c>) for every asset.
/// </summary>
public sealed class LocalDiskStorageProvider : IWorkspaceStorageProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly IClock _clock;
    private readonly int _chunkSize;
    private StorageStatusSnapshot _status;

    public LocalDiskStorageProvider(string root, IClock? clock = null, int chunkSize = AssetChunker.DefaultChunkSize)
    {
        if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("Vault path cannot be empty.", nameof(root));
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        VaultRoot = Path.GetFullPath(root);
        _clock = clock ?? SystemClock.Instance;
        _chunkSize = chunkSize;
        _status = new StorageStatusSnapshot(
            StorageLocationKind.LocalDisk,
            StorageSyncState.LocalOnly,
            VaultRoot,
            VaultRoot,
            null,
            null,
            0,
            SupportsTableAttachmentTransfer: true);
    }

    public string ProviderId => "local";
    public StorageLocationKind Kind => StorageLocationKind.LocalDisk;
    public string VaultRoot { get; }
    public string LocalWorkingRoot => VaultRoot;
    public bool SupportsTableAttachmentTransfer => true;
    public int ChunkSize => _chunkSize;

    public StorageStatusSnapshot Status => _status;
    public event EventHandler<StorageStatusSnapshot>? StatusChanged;

    private string InfoPath => Path.Combine(VaultRoot, Vault.InfoFileName);
    private string AssetsDir => Path.Combine(VaultRoot, Vault.AssetsDirName);

    private string DatabasePath => Path.Combine(VaultRoot, Vault.DbFileName);
    public bool RecoveredMetadata { get; private set; }
    public bool VaultExists() => File.Exists(InfoPath) || File.Exists(DatabasePath);

    public VaultInfo PrepareOpen(bool createIfMissing, string? newVaultName = null)
    {
        if (createIfMissing)
        {
            if (VaultExists()) throw new IOException($"A vault already exists at '{VaultRoot}'.");
            if (Directory.Exists(VaultRoot) && Directory.EnumerateFileSystemEntries(VaultRoot).Any())
                throw new IOException($"The folder '{VaultRoot}' is not empty.");
            Directory.CreateDirectory(VaultRoot);
            Directory.CreateDirectory(AssetsDir);
            var info = new VaultInfo(Vault.CurrentFormatVersion, newVaultName ?? "Skalda", Ids.New());
            var tmp = Path.Combine(VaultRoot, $".vault-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(tmp, JsonSerializer.Serialize(info, JsonOptions));
            File.Move(tmp, InfoPath, overwrite: true);
            return info;
        }

        VaultInfo? existing = null;
        try { existing = JsonSerializer.Deserialize<VaultInfo>(File.ReadAllText(InfoPath)); }
        catch (Exception ex) when (ex is JsonException or FileNotFoundException or DirectoryNotFoundException)
        {
            if (!File.Exists(DatabasePath)) throw new VaultFormatException("Missing or damaged vault metadata.", ex);
        }
        if (existing is null || string.IsNullOrEmpty(existing.Id))
        {
            if (existing?.FormatVersion > Vault.CurrentFormatVersion || !File.Exists(DatabasePath))
                throw new VaultFormatException("Invalid vault metadata.");
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false
            }.ToString());
            db.Open();
            if (db.Scalar("PRAGMA quick_check") as string != "ok" ||
                db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('blocks','pages')") is not 2L)
                throw new VaultFormatException("Cannot reconstruct vault metadata.");
            existing = new VaultInfo(Vault.CurrentFormatVersion, new DirectoryInfo(VaultRoot).Name, Ids.New());
            var temp = InfoPath + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(existing, JsonOptions));
                if (File.Exists(InfoPath))
                    File.Replace(temp, InfoPath, File.Exists(InfoPath + ".bad") ? temp + ".bad" : InfoPath + ".bad");
                else File.Move(temp, InfoPath);
                RecoveredMetadata = true;
            }
            finally { File.Delete(temp); }
        }
        if (existing.FormatVersion > Vault.CurrentFormatVersion)
            throw new VaultFormatException($"Vault format {existing.FormatVersion} is newer than this version of Skalda supports.");
        Directory.CreateDirectory(AssetsDir);
        return existing;
    }

    public void OnAssetWritten(Asset asset, string localAssetPath)
    {
        if (!File.Exists(localAssetPath)) return;
        var manifestPath = AssetChunker.GetManifestPath(AssetsDir, asset.Hash);
        if (File.Exists(manifestPath))
        {
            var existing = AssetChunker.ReadManifest(manifestPath);
            if (existing is not null && existing.ChunkSize == _chunkSize && existing.TotalSize == asset.Size)
                return;
        }
        var manifest = AssetChunker.BuildManifest(localAssetPath, asset.Hash, _clock.NowMs, _chunkSize);
        AssetChunker.WriteManifestAtomic(manifestPath, manifest);
    }

    public string? EnsureAssetAvailable(Asset asset, string localAssetPath) =>
        File.Exists(localAssetPath) ? localAssetPath : null;

    public void OnAssetDeleted(Asset asset, string localAssetPath)
    {
        var manifestPath = AssetChunker.GetManifestPath(AssetsDir, asset.Hash);
        if (File.Exists(manifestPath))
        {
            try { File.Delete(manifestPath); } catch (IOException) { }
        }
    }

    /// <summary>Returns the chunk manifest for <paramref name="assetHash"/> if indexed on disk.</summary>
    public AssetChunkManifest? GetChunkManifest(string assetHash) =>
        AssetChunker.ReadManifest(AssetChunker.GetManifestPath(AssetsDir, assetHash));

    /// <summary>Builds chunk manifests for any existing asset files that have not yet been indexed.</summary>
    public int EnsureAllAssetsIndexed(IEnumerable<(Asset Asset, string Path)> assets)
    {
        var indexed = 0;
        foreach (var (asset, path) in assets)
        {
            if (!File.Exists(path)) continue;
            var manifestPath = AssetChunker.GetManifestPath(AssetsDir, asset.Hash);
            if (AssetChunker.ReadManifest(manifestPath) is { ChunkSize: var cs, TotalSize: var ts }
                && cs == _chunkSize && ts == asset.Size)
                continue;
            var manifest = AssetChunker.BuildManifest(path, asset.Hash, _clock.NowMs, _chunkSize);
            AssetChunker.WriteManifestAtomic(manifestPath, manifest);
            indexed++;
        }
        UpdateStatus(_status with { Detail = $"chunks:{_chunkSize}" });
        return indexed;
    }

    public StorageSyncState FlushAndSync(SqliteConnection? activeConnection, bool releaseLock = false)
    {
        if (activeConnection is not null)
        {
            try { activeConnection.Exec("PRAGMA wal_checkpoint(TRUNCATE)"); } catch (SqliteException) { }
        }
        return StorageSyncState.LocalOnly;
    }

    public Task<StorageSyncState> SyncAsync(Func<string, bool>? snapshotDb = null, CancellationToken ct = default) =>
        Task.FromResult(StorageSyncState.LocalOnly);

    public void Heartbeat() { }

    public StorageSyncState TryReconnectAndSync(SqliteConnection? activeConnection = null) =>
        StorageSyncState.LocalOnly;

    private void UpdateStatus(StorageStatusSnapshot next)
    {
        _status = next;
        StatusChanged?.Invoke(this, next);
    }

    public void Dispose() { }
}

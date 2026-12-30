using System.Text.Json;
using System.Text.Json.Serialization;
using Skalda.Core.Storage.Smb;
using Microsoft.Data.Sqlite;

namespace Skalda.Core.Storage;

/// <summary>Contents of <c>vault.json</c>.</summary>
public sealed record VaultInfo(
    [property: JsonPropertyName("formatVersion")] int FormatVersion,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("id")] string Id);

/// <summary>
/// An open vault folder: <c>skalda.db</c> (WAL, foreign keys on), <c>vault.json</c> and <c>assets/</c>.
/// Holds one SQLite connection over <see cref="IWorkspaceStorageProvider.LocalWorkingRoot"/>.
/// Not thread-safe: use it from one thread (the UI thread).
/// </summary>
public sealed class Vault : IDisposable
{
    public const string DbFileName = "skalda.db";
    public const string InfoFileName = "vault.json";
    public const string AssetsDirName = "assets";
    public const int CurrentFormatVersion = 1;

    private int _txDepth;
    private bool _txFailed;

    public IWorkspaceStorageProvider StorageProvider { get; }
    /// <summary>Local directory where SQLite <c>skalda.db</c> and working assets live.</summary>
    public string Root => StorageProvider.LocalWorkingRoot;
    /// <summary>Logical vault location (local folder or SMB network share path).</summary>
    public string Location => StorageProvider.VaultRoot;
    public VaultInfo Info { get; }
    public string DbPath => Path.Combine(Root, DbFileName);
    public string AssetsDir => Path.Combine(Root, AssetsDirName);
    public IClock Clock { get; }
    internal SqliteConnection Connection { get; }
    public bool IsDisposed { get; private set; }
    public bool IsOpen => !IsDisposed && Connection.State == System.Data.ConnectionState.Open;

    private Vault(IWorkspaceStorageProvider storageProvider, VaultInfo info, IClock clock)
    {
        StorageProvider = storageProvider;
        Info = info;
        Clock = clock;
        Directory.CreateDirectory(AssetsDir);
        Connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Pooling = false, // release the file on Dispose so vault folders can be moved/deleted
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString());
        Connection.Open();
        try
        {
            var mode = Connection.Scalar("PRAGMA journal_mode=WAL") as string;
            if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
                throw new VaultFormatException($"Could not enable WAL journaling (got '{mode}').");
            Connection.Exec("PRAGMA foreign_keys=ON");
            Connection.Exec("PRAGMA synchronous=NORMAL");
            Connection.Exec("PRAGMA busy_timeout=5000");
            Migrations.Apply(Connection);
        }
        catch
        {
            Connection.Dispose();
            throw;
        }
    }

    /// <summary>Default vault location: %USERPROFILE%\Documents\Skalda\Default.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Skalda", "Default");

    public static bool Exists(string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return false;
        if (File.Exists(Path.Combine(root, InfoFileName)) || File.Exists(Path.Combine(root, DbFileName))) return true;
        if (StoragePathHelper.IsNetworkOrUncPath(root))
        {
            var cache = SmbCacheLayout.GetCacheDirectory(root);
            return File.Exists(Path.Combine(cache, InfoFileName)) && File.Exists(Path.Combine(cache, DbFileName));
        }
        return false;
    }

    /// <summary>Creates a new local vault in an empty (or missing) folder.</summary>
    public static Vault Create(string root, string name, IClock? clock = null) =>
        Create(new LocalDiskStorageProvider(root, clock), name, clock);

    /// <summary>Creates a new vault using the supplied <see cref="IWorkspaceStorageProvider"/>.</summary>
    public static Vault Create(IWorkspaceStorageProvider provider, string name, IClock? clock = null)
    {
        var info = provider.PrepareOpen(createIfMissing: true, newVaultName: name);
        try
        {
            var vault = new Vault(provider, info, clock ?? SystemClock.Instance);
            // Push initial migrated schema to remote providers (e.g. SMB) on creation.
            if (provider.Kind == StorageLocationKind.SmbNetwork)
                provider.FlushAndSync(vault.Connection, releaseLock: false);
            return vault;
        }
        catch
        {
            provider.Dispose();
            throw;
        }
    }

    public static Vault Open(string root, IClock? clock = null) =>
        Open(new LocalDiskStorageProvider(root, clock), clock);

    public static Vault Open(IWorkspaceStorageProvider provider, IClock? clock = null)
    {
        var info = provider.PrepareOpen(createIfMissing: false);
        try
        {
            return new Vault(provider, info, clock ?? SystemClock.Instance);
        }
        catch
        {
            provider.Dispose();
            throw;
        }
    }

    public static Vault OpenOrCreate(string root, string name, IClock? clock = null) =>
        OpenOrCreate(new LocalDiskStorageProvider(root, clock), name, clock);

    public static Vault OpenOrCreate(IWorkspaceStorageProvider provider, string name, IClock? clock = null) =>
        provider.VaultExists() ? Open(provider, clock) : Create(provider, name, clock);

    public static bool IsDatabaseCorruption(Exception error) =>
        error is SqliteException { SqliteErrorCode: 11 or 26 };

    private System.Threading.Timer? _idleCheckpoint;

    public void Checkpoint()
    {
        lock (SyncRoot)
        {
            if (!IsOpen) return;
            try { Connection.Exec("PRAGMA wal_checkpoint(PASSIVE)"); }
            catch (SqliteException error)
            {
                Diagnostics.Log.Warning("Could not checkpoint the committed write-ahead log", error);
            }
        }
    }

    public int SchemaVersion => Convert.ToInt32(Connection.Scalar("PRAGMA user_version"));

    public object SyncRoot => Connection;

    /// <summary>
    /// Runs <paramref name="work"/> in a write transaction. Nested calls join the outer transaction;
    /// an exception anywhere rolls the whole outer transaction back.
    /// </summary>
    public T InTransaction<T>(Func<T> work)
    {
        lock (SyncRoot)
        {
            if (_txDepth == 0)
            {
                Connection.Exec("BEGIN IMMEDIATE");
                _txFailed = false;
            }
            _txDepth++;
            try
            {
                var result = work();
                if (_txFailed) throw new InvalidOperationException("An inner transaction failed.");
                return result;
            }
            catch
            {
                _txFailed = true;
                throw;
            }
            finally
            {
                _txDepth--;
                if (_txDepth == 0)
                {
                    if (_txFailed)
                    {
                        // Never mask the original exception if ROLLBACK fails (e.g. SQLite already rolled back)
                        try { Connection.Exec("ROLLBACK"); } catch (SqliteException) { }
                    }
                    else
                    {
                        try
                        {
                            Connection.Exec("COMMIT");
                        }
                        catch
                        {
                            try { Connection.Exec("ROLLBACK"); } catch (SqliteException) { }
                            throw;
                        }
                        _idleCheckpoint ??= new System.Threading.Timer(_ => Checkpoint());
                        _idleCheckpoint.Change(TimeSpan.FromSeconds(30), Timeout.InfiniteTimeSpan);
                    }
                }
            }
        }
    }

    public void InTransaction(Action work) => InTransaction(() => { work(); return 0; });

    /// <summary>Takes a fast local snapshot on the owning thread and syncs off-thread with the active storage provider.</summary>
    public Task<StorageSyncState> SyncAsync(CancellationToken ct = default) =>
        StorageProvider.SyncAsync(stage => SmbNetworkStorageProvider.CaptureDatabaseSnapshot(Connection, stage), ct);

    public void Dispose()
    {
        lock (SyncRoot)
        {
            if (IsDisposed) return;
            IsDisposed = true;
            _idleCheckpoint?.Dispose();
            try { StorageProvider.FlushAndSync(Connection, releaseLock: true); }
            catch (SqliteException) { }
            catch (IOException) { }
            Connection.Dispose();
            StorageProvider.Dispose();
        }
    }
}

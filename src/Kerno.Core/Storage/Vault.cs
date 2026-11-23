using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace Kerno.Core.Storage;

/// <summary>Contents of <c>vault.json</c>.</summary>
public sealed record VaultInfo(
    [property: JsonPropertyName("formatVersion")] int FormatVersion,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("id")] string Id);

/// <summary>
/// An open vault folder: <c>kerno.db</c> (WAL, foreign keys on), <c>vault.json</c> and <c>assets/</c>.
/// Holds one SQLite connection. Not thread-safe: use it from one thread (the UI thread).
/// </summary>
public sealed class Vault : IDisposable
{
    public const string DbFileName = "kerno.db";
    public const string InfoFileName = "vault.json";
    public const string AssetsDirName = "assets";
    public const int CurrentFormatVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private int _txDepth;
    private bool _txFailed;

    public string Root { get; }
    public VaultInfo Info { get; }
    public string DbPath => Path.Combine(Root, DbFileName);
    public string AssetsDir => Path.Combine(Root, AssetsDirName);
    public IClock Clock { get; }
    internal SqliteConnection Connection { get; }

    private Vault(string root, VaultInfo info, IClock clock)
    {
        Root = root;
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

    /// <summary>Default vault location: %USERPROFILE%\Documents\Kerno\Default.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Kerno", "Default");

    public static bool Exists(string root) => File.Exists(Path.Combine(root, InfoFileName));

    /// <summary>Creates a new vault in an empty (or missing) folder.</summary>
    public static Vault Create(string root, string name, IClock? clock = null)
    {
        root = Path.GetFullPath(root);
        if (Exists(root)) throw new IOException($"A vault already exists at '{root}'.");
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
            throw new IOException($"The folder '{root}' is not empty.");
        Directory.CreateDirectory(root);
        var info = new VaultInfo(CurrentFormatVersion, name, Ids.New());
        File.WriteAllText(Path.Combine(root, InfoFileName), JsonSerializer.Serialize(info, JsonOptions));
        return new Vault(root, info, clock ?? SystemClock.Instance);
    }

    public static Vault Open(string root, IClock? clock = null)
    {
        root = Path.GetFullPath(root);
        var infoPath = Path.Combine(root, InfoFileName);
        if (!File.Exists(infoPath)) throw new VaultFormatException($"'{root}' is not a Kerno vault (no {InfoFileName}).");
        VaultInfo? info;
        try { info = JsonSerializer.Deserialize<VaultInfo>(File.ReadAllText(infoPath)); }
        catch (JsonException ex) { throw new VaultFormatException($"{InfoFileName} is corrupt.", ex); }
        if (info is null || string.IsNullOrEmpty(info.Id)) throw new VaultFormatException($"{InfoFileName} is corrupt.");
        if (info.FormatVersion > CurrentFormatVersion)
            throw new VaultFormatException($"Vault format {info.FormatVersion} is newer than this version of Kerno supports.");
        return new Vault(root, info, clock ?? SystemClock.Instance);
    }

    public static Vault OpenOrCreate(string root, string name, IClock? clock = null) =>
        Exists(root) ? Open(root, clock) : Create(root, name, clock);

    public int SchemaVersion => Convert.ToInt32(Connection.Scalar("PRAGMA user_version"));

    /// <summary>
    /// Runs <paramref name="work"/> in a write transaction. Nested calls join the outer transaction;
    /// an exception anywhere rolls the whole outer transaction back.
    /// </summary>
    public T InTransaction<T>(Func<T> work)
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
                Connection.Exec(_txFailed ? "ROLLBACK" : "COMMIT");
        }
    }

    public void InTransaction(Action work) => InTransaction(() => { work(); return 0; });

    public void Dispose()
    {
        try { Connection.Exec("PRAGMA wal_checkpoint(TRUNCATE)"); } catch (SqliteException) { }
        Connection.Dispose();
    }
}

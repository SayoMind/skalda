using Microsoft.Data.Sqlite;

namespace Skalda.Core.Storage;

/// <summary>
/// Result of probing the bundled SQLite engine for features Skalda depends on
/// (WAL journaling and the FTS5 full-text extension).
/// </summary>
public sealed record SqliteCapabilities(string SqliteVersion, bool HasFts5, bool HasWal, bool HasJson, string? Error)
{
    public bool IsSupported => Error is null && HasFts5 && HasWal && HasJson;

    /// <summary>Probes an in-memory database (WAL is checked on a temp file because :memory: cannot use WAL).</summary>
    public static SqliteCapabilities Probe()
    {
        try
        {
            using var mem = new SqliteConnection("Data Source=:memory:");
            mem.Open();

            var version = Scalar(mem, "select sqlite_version()") ?? "unknown";
            var hasFts5 = TryExec(mem, "create virtual table probe_fts using fts5(body)");
            var hasJson = TryExec(mem, "select json_extract('{\"a\":1}', '$.a')");

            var tmp = Path.Combine(Path.GetTempPath(), $"skalda-probe-{Guid.NewGuid():N}.db");
            bool hasWal;
            try
            {
                using (var file = new SqliteConnection($"Data Source={tmp};Pooling=False"))
                {
                    file.Open();
                    hasWal = string.Equals(Scalar(file, "pragma journal_mode=WAL"), "wal", StringComparison.OrdinalIgnoreCase);
                }
            }
            finally
            {
                foreach (var f in new[] { tmp, tmp + "-wal", tmp + "-shm" })
                {
                    if (File.Exists(f)) File.Delete(f);
                }
            }

            return new SqliteCapabilities(version, hasFts5, hasWal, hasJson, null);
        }
        catch (SqliteException ex)
        {
            return new SqliteCapabilities("unknown", false, false, false, ex.Message);
        }
    }

    private static string? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar()?.ToString();
    }

    private static bool TryExec(SqliteConnection c, string sql)
    {
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
    }
}

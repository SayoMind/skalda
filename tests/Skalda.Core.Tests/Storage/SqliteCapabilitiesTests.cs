using Skalda.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Skalda.Core.Tests.Storage;

public class SqliteCapabilitiesTests
{
    [Fact]
    public void Probe_ReportsAllRequiredFeatures()
    {
        var caps = SqliteCapabilities.Probe();

        Assert.Null(caps.Error);
        Assert.True(caps.HasFts5, "Bundled SQLite must include FTS5");
        Assert.True(caps.HasWal, "WAL journal mode must be available");
        Assert.True(caps.HasJson, "JSON1 functions must be available");
        Assert.True(caps.IsSupported);
        Assert.Matches(@"^3\.\d+\.\d+", caps.SqliteVersion);
    }

    [Fact]
    public void Fts5_MatchesUnicodeText_WithRemoveDiacriticsTokenizer()
    {
        using var c = new SqliteConnection("Data Source=:memory:");
        c.Open();
        Exec(c, "create virtual table t using fts5(body, tokenize='unicode61 remove_diacritics 2')");
        Exec(c, "insert into t(body) values ('Привет, мир — заметки Skalda'), ('Café résumé'), ('unrelated')");

        Assert.Equal(1L, Count(c, "select count(*) from t where t match 'заметки'"));
        Assert.Equal(1L, Count(c, "select count(*) from t where t match 'cafe'"));
        Assert.Equal(1L, Count(c, "select count(*) from t where t match 'skald*'"));
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static long Count(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return (long)cmd.ExecuteScalar()!;
    }
}

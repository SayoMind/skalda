using System.Text.Json;
using Skalda.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Skalda.Core.Tests.Storage;

public class VaultTests
{
    [Fact]
    public void Create_WritesLayout_AndAppliesSchema()
    {
        using var t = new TestVault();
        var v = t.Ws.Vault;

        Assert.True(File.Exists(Path.Combine(t.Root, "skalda.db")));
        Assert.True(Directory.Exists(Path.Combine(t.Root, "assets")));
        var info = JsonDocument.Parse(File.ReadAllText(Path.Combine(t.Root, "vault.json"))).RootElement;
        Assert.Equal(1, info.GetProperty("formatVersion").GetInt32());
        Assert.Equal("Test", info.GetProperty("name").GetString());
        Assert.Equal(32, info.GetProperty("id").GetString()!.Length);

        Assert.Equal(Migrations.LatestVersion, v.SchemaVersion);
        Assert.Equal("wal", v.Connection.Scalar("PRAGMA journal_mode"));
        Assert.Equal(1L, v.Connection.Scalar("PRAGMA foreign_keys"));
        foreach (var table in new[] { "blocks", "pages", "db_properties", "db_values", "db_views", "db_templates", "links", "assets", "snapshots", "search" })
            Assert.NotNull(v.Connection.Scalar("SELECT name FROM sqlite_master WHERE name=@n", ("@n", table)));
    }

    [Fact]
    public void Reopen_KeepsData_AndReleasesFile()
    {
        using var t = new TestVault();
        var id = t.Page("Persisted");
        var vaultId = t.Ws.Vault.Info.Id;

        t.Reopen();

        Assert.Equal("Persisted", t.Ws.Blocks.GetPageMeta(id)!.Title);
        Assert.Equal(vaultId, t.Ws.Vault.Info.Id);
    }

    [Fact]
    public void Dispose_ReleasesTheDatabaseFile()
    {
        var t = new TestVault();
        t.Ws.Dispose();
        File.Move(Path.Combine(t.Root, "skalda.db"), Path.Combine(t.Root, "moved.db")); // throws if still locked
        Directory.Delete(t.Root, true);
    }

    [Fact]
    public void Create_InNonEmptyFolder_Throws()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "other.txt"), "x");
        try { Assert.Throws<IOException>(() => Vault.Create(root, "x")); }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Open_NonVault_Throws()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { Assert.Throws<VaultFormatException>(() => Vault.Open(root)); }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Open_NewerSchema_Throws()
    {
        var t = new TestVault();
        t.Ws.Vault.Connection.Exec($"PRAGMA user_version = {Migrations.LatestVersion + 1}");
        t.Ws.Dispose();
        try { Assert.Throws<VaultFormatException>(() => Vault.Open(t.Root)); }
        finally { Directory.Delete(t.Root, true); }
    }

    [Fact]
    public void InTransaction_RollsBackOnException_IncludingNested()
    {
        using var t = new TestVault();
        var c = t.Ws.Vault.Connection;
        Assert.Throws<InvalidOperationException>(() => t.Ws.Vault.InTransaction(() =>
        {
            c.Exec("INSERT INTO assets VALUES ('h','e','m',1,'n',1)");
            t.Ws.Vault.InTransaction(() => throw new InvalidOperationException("boom"));
        }));
        Assert.Equal(0L, c.Scalar("SELECT COUNT(*) FROM assets"));

        // connection still usable afterwards
        t.Ws.Vault.InTransaction(() => c.Exec("INSERT INTO assets VALUES ('h','e','m',1,'n',1)"));
        Assert.Equal(1L, c.Scalar("SELECT COUNT(*) FROM assets"));
    }

    [Fact]
    public void ForeignKeys_AreEnforced()
    {
        using var t = new TestVault();
        Assert.Throws<SqliteException>(() =>
            t.Ws.Vault.Connection.Exec("INSERT INTO pages(id, title) VALUES ('missing', 'x')"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WinData07_RecoverMetadataWithoutReplacingDatabase(bool missing)
    {
        using var t = new TestVault();
        var id = t.Page("keep");
        t.Ws.Dispose();
        var path = Path.Combine(t.Root, Vault.InfoFileName);
        if (missing) File.Delete(path); else File.WriteAllText(path, "{");
        Assert.True(Vault.Exists(t.Root));
        t.Reopen();
        Assert.Equal("keep", t.Ws.Blocks.GetPageMeta(id)!.Title);
        if (!missing) Assert.Equal("{", File.ReadAllText(Directory.GetFiles(t.Root, "*.bad").Single()));
    }

    [Fact]
    public void WinData08_OnlyConfirmedCorruptionTriggersQuarantine()
    {
        Assert.False(Vault.IsDatabaseCorruption(new UnauthorizedAccessException()));
        Assert.False(Vault.IsDatabaseCorruption(new SqliteException("readonly", 8)));
        Assert.False(Vault.IsDatabaseCorruption(new IOException()));
        Assert.True(Vault.IsDatabaseCorruption(new SqliteException("corrupt", 11)));
    }
}

using System.IO.Compression;
using Skalda.Core.Markdown;
using Skalda.Core.NotionCompat;

namespace Skalda.Core.Tests.NotionCompat;

public sealed class ImportSecurityRegressionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "skalda-sec-imp-" + Guid.NewGuid().ToString("N"));

    public ImportSecurityRegressionTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void MarkdownImport_BlocksAbsoluteAndParentPathTraversal()
    {
        var secretDir = Path.Combine(_root, "outside");
        var importDir = Path.Combine(_root, "import");
        var vaultDir = Path.Combine(_root, "vault");
        Directory.CreateDirectory(secretDir);
        Directory.CreateDirectory(importDir);

        var secretFile = Path.Combine(secretDir, "secret.txt");
        File.WriteAllText(secretFile, "top-secret-host-file");

        var mdPath = Path.Combine(importDir, "note.md");
        File.WriteAllText(mdPath, $"""
            # Test
            ![abs]({secretFile.Replace('\\', '/')})
            ![rel](../outside/secret.txt)
            """);

        using var ws = Workspace.Create(vaultDir, "SecMd");
        var res = new MarkdownImportService(ws, ws.CreateEditor()).ImportFolder(importDir);

        Assert.Equal(0, res.Files);
        Assert.Empty(ws.Assets.List());
    }

    [Fact]
    public void NotionImport_BlocksAbsoluteAndParentPathTraversal()
    {
        var secretDir = Path.Combine(_root, "outside-n");
        var importDir = Path.Combine(_root, "import-n");
        var vaultDir = Path.Combine(_root, "vault-n");
        Directory.CreateDirectory(secretDir);
        Directory.CreateDirectory(importDir);

        var secretFile = Path.Combine(secretDir, "secret.txt");
        File.WriteAllText(secretFile, "top-secret-notion-file");

        var mdPath = Path.Combine(importDir, "Page 0123456789abcdef0123456789abcdef.md");
        File.WriteAllText(mdPath, $"""
            # Page
            ![abs]({secretFile.Replace('\\', '/')})
            ![rel](../outside-n/secret.txt)
            """);

        using var ws = Workspace.Create(vaultDir, "SecNotion");
        var res = new NotionImporter(ws, ws.CreateEditor()).Import(importDir);

        Assert.Equal(0, res.Files);
        Assert.Empty(ws.Assets.List());
    }

    [Fact]
    public void AssetStore_CollectGarbage_KeepsDbRowWhenFileIsLocked()
    {
        var vaultDir = Path.Combine(_root, "vault-gc");
        using var ws = Workspace.Create(vaultDir, "GcVault");
        using var ms = new MemoryStream("orphan-asset-bytes"u8.ToArray());
        var asset = ws.Assets.Import(ms, "locked.png", "image/png");
        var path = ws.Assets.GetPath(asset);

        // Hold exclusive lock on the file (simulating open BitmapImage handle)
        using (var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var removed = ws.Assets.CollectGarbage();
            Assert.Equal(0, removed);
            Assert.NotNull(ws.Assets.Get(asset.Hash));
        }

        // Once lock is released, CollectGarbage removes both file and DB row cleanly
        Assert.Equal(1, ws.Assets.CollectGarbage());
        Assert.Null(ws.Assets.Get(asset.Hash));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void ExportPlan_AtomicZip_PreservesValidOutput()
    {
        var zipOut = Path.Combine(_root, "out.zip");
        File.WriteAllText(zipOut, "previous-good-backup");

        Assert.Throws<InvalidOperationException>(() =>
            ExportPlan.Write(zipOut, _ => throw new InvalidOperationException("Simulated failure mid-export")));

        // Original archive must remain intact when export fails
        Assert.Equal("previous-good-backup", File.ReadAllText(zipOut));
    }
}

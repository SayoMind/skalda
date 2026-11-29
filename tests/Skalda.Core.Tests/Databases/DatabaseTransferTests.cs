using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Skalda.Core.Assets;
using Skalda.Core.Databases;
using Skalda.Core.Databases.Transfer;
using Skalda.Core.Model;
using Skalda.Core.NotionCompat;
using Skalda.Core.Storage.Smb;

namespace Skalda.Core.Tests.Databases;

public class DatabaseTransferTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skalda-dbx-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
    }

    private static (string DbId, string TargetDbId) SeedSampleDatabase(TestVault v)
    {
        var target = v.Ws.Databases.CreateDatabase(v.Editor, null, v.Ws.Blocks.KeyAtEnd(null), "Teams");
        v.Ws.Databases.CreateRow(v.Editor, target.DatabaseId, "Storage Team");

        var db = v.Ws.Databases.CreateDatabase(v.Editor, null, v.Ws.Blocks.KeyAtEnd(null), "Задачи хранилища");
        var ed = v.Editor;
        var dbs = v.Ws.Databases;

        var priorityProp = dbs.AddProperty(ed, db.DatabaseId, "Приоритет", PropertyTypes.Select);
        var hi = dbs.AddOption(ed, priorityProp, "Высокий", "red");
        _ = dbs.AddOption(ed, priorityProp, "Низкий", "blue");

        var tagsProp = dbs.AddProperty(ed, db.DatabaseId, "Tags", PropertyTypes.MultiSelect);
        var tagSmb = dbs.AddOption(ed, tagsProp, "SMB", "green");
        var tagDb = dbs.AddOption(ed, tagsProp, "Database", "purple");

        var ptsProp = dbs.AddProperty(ed, db.DatabaseId, "Story Points", PropertyTypes.Number);
        var doneProp = dbs.AddProperty(ed, db.DatabaseId, "Done", PropertyTypes.Checkbox);
        var dueProp = dbs.AddProperty(ed, db.DatabaseId, "Due", PropertyTypes.Date);
        var urlProp = dbs.AddProperty(ed, db.DatabaseId, "Spec URL", PropertyTypes.Url);
        var filesProp = dbs.AddProperty(ed, db.DatabaseId, "Attachments", PropertyTypes.Files);

        var row1 = dbs.CreateRow(ed, db.DatabaseId, "Реализация SMB");
        dbs.SetValue(ed, row1, priorityProp, Cells.Option(hi));
        dbs.SetValue(ed, row1, tagsProp, Cells.Options(tagSmb, tagDb));
        dbs.SetValue(ed, row1, ptsProp, Cells.Number(13));
        dbs.SetValue(ed, row1, doneProp, Cells.Checkbox(true));
        dbs.SetValue(ed, row1, dueProp, Cells.Date(new DateTime(2026, 12, 1)));
        dbs.SetValue(ed, row1, urlProp, Cells.String("https://skalda.app/spec"));

        var docAsset = v.Ws.Assets.Import(new MemoryStream("Привет из вложения Skalda"u8.ToArray()), "отчет.txt", "text/plain");
        dbs.SetValue(ed, row1, filesProp, Cells.Files((docAsset.OriginalName, docAsset.Reference), ("External spec", "https://example.org/ext.pdf")));
        v.Para(row1, "Note inside database row body.");

        return (db.DatabaseId, target.DatabaseId);
    }

    [Fact]
    public void SkaldaPackage_RoundTrip_PreservesRowsSchemaBlocksAndDedupedAssets()
    {
        using var src = new TestVault();
        var (dbId, _) = SeedSampleDatabase(src);
        var outDir = TempDir();
        try
        {
            var pkgPath = Path.Combine(outDir, "tasks.skaldadb.zip");
            var exported = DatabaseTransferService.Export(src.Ws, dbId, pkgPath, new DatabaseExportOptions(DatabaseExportFormat.SkaldaPackage, IncludeAttachments: true));
            Assert.True(File.Exists(pkgPath));
            Assert.True(exported.Rows >= 1);
            Assert.Equal(1, exported.Files);

            using (var zip = ZipFile.OpenRead(pkgPath))
            {
                Assert.Contains(zip.Entries, e => e.FullName.Equals("database.json", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(zip.Entries, e => e.FullName.StartsWith("files/", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith("отчет.txt", StringComparison.OrdinalIgnoreCase));
            }

            using var dst = new TestVault();
            // Pre-import same asset bytes to verify SHA-256 deduplication in destination vault.
            var existingAsset = dst.Ws.Assets.Import(new MemoryStream("Привет из вложения Skalda"u8.ToArray()), "existing.txt", "text/plain");

            var preview = DatabaseTransferService.InspectImport(pkgPath);
            Assert.Equal(DatabaseImportFormat.SkaldaPackage, preview.Format);
            Assert.Equal(1, preview.AttachmentsCount);

            var mappings = preview.Columns.Select(c => new DatabaseImportColumnMapping(c.SourceIndex, c.TargetName, c.SuggestedType, Include: true)).ToList();
            var imported = DatabaseTransferService.ExecuteImport(dst.Ws, dst.Editor, preview, new DatabaseImportOptions("Restored Tasks", mappings, IncludeAttachments: true));
            Assert.Equal(exported.Rows, imported.Rows);
            Assert.Equal(1, imported.Files);
            Assert.Single(dst.Ws.Assets.List()); // SHA-256 deduped onto existing asset

            var rows = dst.Ws.Databases.GetRows(imported.DatabaseId);
            var row = rows.Single(r => r.Title == "Реализация SMB");
            var filesProp = dst.Ws.Databases.GetProperties(imported.DatabaseId).Single(p => p.Type == PropertyTypes.Files);
            var rawFiles = dst.Ws.Databases.GetValueJson(row.PageId, filesProp.Id) ?? "";
            Assert.Contains(existingAsset.Hash, rawFiles);
            Assert.Contains("https://example.org/ext.pdf", rawFiles);
            Assert.Contains("Note inside database row body.", dst.Ws.Blocks.GetChildren(row.PageId).Select(b => b.Content.PlainText));
        }
        finally { TryDelete(outDir); }
    }

    [Theory]
    [InlineData(DatabaseExportFormat.NotionZip, ".zip", DatabaseImportFormat.NotionZip)]
    [InlineData(DatabaseExportFormat.Csv, ".csv", DatabaseImportFormat.Csv)]
    [InlineData(DatabaseExportFormat.Json, ".json", DatabaseImportFormat.Json)]
    [InlineData(DatabaseExportFormat.Excel, ".xlsx", DatabaseImportFormat.Excel)]
    public void ExportAndImport_AllTabularFormats_PreserveCyrillicAndMappedColumns(DatabaseExportFormat fmt, string ext, DatabaseImportFormat expectedPreviewFmt)
    {
        using var src = new TestVault();
        var (dbId, targetDbId) = SeedSampleDatabase(src);
        var outDir = TempDir();
        try
        {
            var outFile = Path.Combine(outDir, "export" + ext);
            var includeFiles = fmt is DatabaseExportFormat.NotionZip;
            var res = DatabaseTransferService.Export(src.Ws, dbId, outFile, new DatabaseExportOptions(fmt, IncludeAttachments: includeFiles));
            Assert.True(File.Exists(outFile));

            if (fmt == DatabaseExportFormat.Csv)
            {
                var bytes = File.ReadAllBytes(outFile);
                Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "CSV must start with UTF-8 BOM");
                Assert.Contains("Реализация SMB", Encoding.UTF8.GetString(bytes[3..]));
            }

            if (fmt == DatabaseExportFormat.NotionZip)
            {
                using var zip = ZipFile.OpenRead(outFile);
                Assert.Contains(zip.Entries, e => e.FullName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(zip.Entries, e => e.FullName.EndsWith(".md", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(zip.Entries, e => e.FullName.StartsWith("files/", StringComparison.OrdinalIgnoreCase));
            }

            using var dst = new TestVault();
            var relTarget = dst.Ws.Databases.CreateDatabase(dst.Editor, null, dst.Ws.Blocks.KeyAtEnd(null), "TargetTeams");
            var preview = DatabaseTransferService.InspectImport(outFile);
            Assert.Equal(expectedPreviewFmt, preview.Format);
            Assert.True(preview.RowCount >= 1);

            // Remap "Tags" -> Relation to verify manual column type override in import dialog.
            var mappings = preview.Columns.Select(c =>
            {
                if (c.SourceName == "Tags")
                    return new DatabaseImportColumnMapping(c.SourceIndex, "Linked Team", PropertyTypes.Relation, Include: true, RelationTargetDatabaseId: relTarget.DatabaseId);
                return new DatabaseImportColumnMapping(c.SourceIndex, c.TargetName, c.SuggestedType, Include: true);
            }).ToList();

            var imported = DatabaseTransferService.ExecuteImport(dst.Ws, dst.Editor, preview, new DatabaseImportOptions($"Imported {fmt}", mappings, IncludeAttachments: includeFiles));
            var props = dst.Ws.Databases.GetProperties(imported.DatabaseId);
            Assert.Contains(props, p => p.Name == "Linked Team" && p.Type == PropertyTypes.Relation);

            var row = dst.Ws.Databases.GetRows(imported.DatabaseId).Single(r => r.Title == "Реализация SMB");
            var priProp = props.Single(p => p.Name == "Приоритет");
            var priVal = dst.Ws.Databases.GetValue(row.PageId, priProp.Id);
            Assert.Equal("Высокий", priVal.ToPlainString());
            _ = targetDbId;
        }
        finally { TryDelete(outDir); }
    }

    [Fact]
    public void SmbVault_BlocksTableAttachmentExportAndImport_ButAllowsSchemaExport()
    {
        var share = TempDir();
        var cacheBase = TempDir();
        var outDir = TempDir();
        try
        {
            var provider = new SmbNetworkStorageProvider(share, baseCacheRoot: cacheBase);
            using var ws = Workspace.Create(provider, "SmbDbVault");
            var ed = ws.CreateEditor();
            var db = ws.Databases.CreateDatabase(ed, null, ws.Blocks.KeyAtEnd(null), "NetworkTasks");
            var filesProp = ws.Databases.AddProperty(ed, db.DatabaseId, "Files", PropertyTypes.Files);
            var rowId = ws.Databases.CreateRow(ed, db.DatabaseId, "SMB Row");
            var asset = ws.Assets.Import(new MemoryStream("smb-bytes"u8.ToArray()), "smb.txt", "text/plain");
            ws.Databases.SetValue(ed, rowId, filesProp, Cells.Files((asset.OriginalName, asset.Reference), ("External", "https://example.org/link")));

            // Attachment export on SMB must be strictly blocked.
            var zipPath = Path.Combine(outDir, "smb.skaldadb.zip");
            Assert.Throws<InvalidOperationException>(() =>
                DatabaseTransferService.Export(ws, db.DatabaseId, zipPath, new DatabaseExportOptions(DatabaseExportFormat.SkaldaPackage, IncludeAttachments: true)));

            // Schema & metadata export without attachments succeeds.
            var csvPath = Path.Combine(outDir, "smb-meta.csv");
            var ok = DatabaseTransferService.Export(ws, db.DatabaseId, csvPath, new DatabaseExportOptions(DatabaseExportFormat.Csv, IncludeAttachments: false));
            Assert.True(File.Exists(csvPath));
            Assert.Equal(0, ok.Files);

            // Prepare a package from local vault with attachments, then ensure importing attachments into SMB vault is rejected.
            using var localSrc = new TestVault();
            var (localDbId, _) = SeedSampleDatabase(localSrc);
            var localPkg = Path.Combine(outDir, "local-with-files.skaldadb.zip");
            DatabaseTransferService.Export(localSrc.Ws, localDbId, localPkg, new DatabaseExportOptions(DatabaseExportFormat.SkaldaPackage, IncludeAttachments: true));
            var preview = DatabaseTransferService.InspectImport(localPkg);
            var map = preview.Columns.Select(c => new DatabaseImportColumnMapping(c.SourceIndex, c.TargetName, c.SuggestedType, Include: true)).ToList();

            Assert.Throws<InvalidOperationException>(() =>
                DatabaseTransferService.ExecuteImport(ws, ed, preview, new DatabaseImportOptions("SmbBlocked", map, IncludeAttachments: true)));
        }
        finally
        {
            TryDelete(share);
            TryDelete(cacheBase);
            TryDelete(outDir);
        }
    }

    [Fact]
    public void Import_EnforcesZipBombLimit_AndFlagsRiskyExecutables()
    {
        var outDir = TempDir();
        try
        {
            // 1. Zip bomb protection
            var bombZip = Path.Combine(outDir, "bomb.zip");
            using (var z = ZipFile.Open(bombZip, ZipArchiveMode.Create))
            {
                var csv = z.CreateEntry("Tasks.csv");
                using (var w = new StreamWriter(csv.Open()))
                    w.Write("Name\nRow1\n");

                var big = z.CreateEntry("files/r1_Row1/huge.bin");
                using var s = big.Open();
                s.Write(new byte[64 * 1024]);
            }

            Assert.Throws<InvalidDataException>(() => DatabaseTransferService.InspectImport(bombZip, maxUnpackedBytes: 1024));

            // 2. Risky attachment detection (.exe / .ps1)
            Assert.True(AttachmentSafety.IsRisky("payload.exe"));
            Assert.True(AttachmentSafety.IsRisky("run.ps1"));
            Assert.False(AttachmentSafety.IsRisky("notes.pdf"));

            var riskyZip = Path.Combine(outDir, "risky-notion.zip");
            using (var z = ZipFile.Open(riskyZip, ZipArchiveMode.Create))
            {
                var csv = z.CreateEntry("RiskyDB.csv");
                using (var w = new StreamWriter(csv.Open()))
                    w.Write("Name,Files\nItem,files/item/tool.exe\n");
                var exe = z.CreateEntry("files/item/tool.exe");
                using var s = exe.Open();
                s.Write("MZfake"u8);
            }

            var preview = DatabaseTransferService.InspectImport(riskyZip);
            Assert.Contains("tool.exe", preview.RiskyAttachmentNames);
        }
        finally { TryDelete(outDir); }
    }
}

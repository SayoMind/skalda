using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Skalda.Core.Assets;
using Skalda.Core.Editing;
using Skalda.Core.Markdown;
using Skalda.Core.Model;
using Skalda.Core.NotionCompat;
using Skalda.Core.Ordering;

namespace Skalda.Core.Databases.Transfer;

/// <summary>
/// Specialized import/export service for individual databases (tables/boards) with optional
/// <c>Files &amp; Media</c> attachment packaging (<c>/files/&lt;RecordId&gt;_&lt;Title&gt;/...</c>).
/// <para>
/// Reuses <see cref="ZipLimits"/>, <see cref="AttachmentSafety"/>, <see cref="Csv"/>, <see cref="CsvSchema"/>,
/// and <see cref="NotionMarkdown"/>. Enforces the storage policy: transferring attached files from/to table cells
/// is allowed only for local storage (<see cref="Storage.IWorkspaceStorageProvider.SupportsTableAttachmentTransfer"/>).
/// </para>
/// </summary>
public static class DatabaseTransferService
{
    public const int PackageFormatVersion = 1;
    private const string PackageJsonName = "database.json";
    private const string PackageFormatId = "skalda-db-export";
    private const string JsonExportFormatId = "skalda-db-json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly Encoding Utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    // ================================================================== export

    public static DatabaseExportResult Export(Workspace ws, string databaseId, string outputPath, DatabaseExportOptions options)
    {
        var dbBlock = ws.Blocks.Get(databaseId) ?? throw new KeyNotFoundException($"Database '{databaseId}' not found.");
        if (dbBlock.Type != BlockTypes.Database)
            throw new InvalidOperationException($"Block '{databaseId}' is not a database.");

        if (options.IncludeAttachments && !ws.Vault.StorageProvider.SupportsTableAttachmentTransfer)
            throw new InvalidOperationException("Exporting attached database files is only available for local storage to avoid overloading the network.");

        outputPath = Path.GetFullPath(outputPath);
        var title = ws.Blocks.GetTitle(databaseId);
        var props = ws.Databases.GetProperties(databaseId);
        var rows = ws.Databases.GetRows(databaseId);
        var ev = new Evaluator(ws.Databases);

        return options.Format switch
        {
            DatabaseExportFormat.SkaldaPackage => ExportSkaldaPackage(ws, databaseId, title, props, rows, ev, outputPath, options.IncludeAttachments),
            DatabaseExportFormat.NotionZip => ExportNotionZip(ws, databaseId, title, props, rows, ev, outputPath, options.IncludeAttachments),
            DatabaseExportFormat.Csv => ExportCsv(ws, databaseId, title, props, rows, ev, outputPath, options.IncludeAttachments),
            DatabaseExportFormat.Json => ExportJson(ws, databaseId, title, props, rows, ev, outputPath, options.IncludeAttachments),
            DatabaseExportFormat.Excel => ExportExcel(ws, databaseId, title, props, rows, ev, outputPath, options.IncludeAttachments),
            _ => throw new ArgumentOutOfRangeException(nameof(options)),
        };
    }

    private sealed record ExportedAttachment(string OriginalName, string RelativePath, string? Hash, string? ExternalUrl);

    private static List<ExportedAttachment> ExportRowAttachments(
        Workspace ws,
        string rootDir,
        RowInfo row,
        string? rawFilesJson,
        bool includeAttachments,
        Dictionary<string, HashSet<string>> usedNamesByFolder,
        ref int copiedFiles)
    {
        var list = new List<ExportedAttachment>();
        if (string.IsNullOrWhiteSpace(rawFilesJson)) return list;
        if (JsonNode.Parse(rawFilesJson) is not JsonArray arr) return list;

        var folderSegment = $"{row.PageId}_{MarkdownExportService.SafeFileName(row.Title)}";
        if (!usedNamesByFolder.TryGetValue(folderSegment, out var usedNames))
            usedNamesByFolder[folderSegment] = usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in arr.OfType<JsonObject>())
        {
            var name = item["name"]?.GetValue<string>() ?? "file";
            var refStr = item["ref"]?.GetValue<string>() ?? "";
            if (refStr.StartsWith(AssetStore.ReferencePrefix, StringComparison.Ordinal))
            {
                var asset = ws.Assets.Resolve(refStr);
                if (asset is null) continue;
                var srcPath = ws.Assets.GetPath(asset);
                if (!includeAttachments || !File.Exists(srcPath))
                {
                    list.Add(new ExportedAttachment(name, "", asset.Hash, null));
                    continue;
                }
                var uniqueName = MakeUniqueFileName(name, asset.Ext, usedNames);
                var relPath = $"files/{folderSegment}/{uniqueName}";
                var target = Path.Combine(rootDir, relPath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(srcPath, target, overwrite: true);
                copiedFiles++;
                list.Add(new ExportedAttachment(name, relPath, asset.Hash, null));
            }
            else if (refStr.Length > 0)
            {
                list.Add(new ExportedAttachment(name, refStr, null, refStr));
            }
        }
        return list;
    }

    private static string MakeUniqueFileName(string originalName, string fallbackExt, HashSet<string> usedNames)
    {
        var clean = MarkdownExportService.SafeFileName(Path.GetFileNameWithoutExtension(originalName));
        var ext = Path.GetExtension(originalName);
        if (string.IsNullOrEmpty(ext) && !string.IsNullOrEmpty(fallbackExt)) ext = "." + fallbackExt;
        var candidate = clean + ext;
        for (var n = 2; !usedNames.Add(candidate); n++)
            candidate = $"{clean} ({n}){ext}";
        return candidate;
    }

    private static DatabaseExportResult ExportSkaldaPackage(
        Workspace ws, string dbId, string title, IReadOnlyList<DbProperty> props, IReadOnlyList<RowInfo> rows,
        Evaluator ev, string outputPath, bool includeAttachments)
    {
        var filesCount = 0;
        var path = WriteToZipOrFolder(outputPath, tempDir =>
        {
            var usedNames = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var propArr = new JsonArray();
            foreach (var p in props)
            {
                propArr.Add(new JsonObject
                {
                    ["id"] = p.Id,
                    ["name"] = p.Name,
                    ["type"] = p.Type,
                    ["config"] = JsonNode.Parse(p.ConfigJson),
                    ["sortKey"] = p.SortKey,
                });
            }

            var viewArr = new JsonArray();
            foreach (var v in ws.Databases.GetViews(dbId))
            {
                viewArr.Add(new JsonObject
                {
                    ["id"] = v.Id,
                    ["name"] = v.Name,
                    ["type"] = v.Type,
                    ["config"] = JsonNode.Parse(v.Config.ToJson()),
                    ["sortKey"] = v.SortKey,
                });
            }

            var tplArr = new JsonArray();
            foreach (var t in ws.Databases.GetTemplates(dbId))
            {
                tplArr.Add(new JsonObject
                {
                    ["id"] = t.Id,
                    ["name"] = t.Name,
                    ["payload"] = JsonNode.Parse(JsonSerializer.Serialize(t.Payload)),
                    ["isDefault"] = t.IsDefault,
                });
            }

            var rowArr = new JsonArray();
            foreach (var r in rows)
            {
                var meta = ws.Blocks.GetPageMeta(r.PageId) ?? PageMeta.Default;
                var cellsObj = new JsonObject();
                foreach (var p in props)
                {
                    if (p.Type == PropertyTypes.Title || PropertyTypes.IsComputed(p.Type)) continue;
                    var raw = ws.Databases.GetValueJson(r.PageId, p.Id);
                    if (raw is null) continue;
                    if (p.Type == PropertyTypes.Files)
                    {
                        var exported = ExportRowAttachments(ws, tempDir, r, raw, includeAttachments, usedNames, ref filesCount);
                        if (exported.Count == 0) continue;
                        var fArr = new JsonArray();
                        foreach (var a in exported)
                        {
                            fArr.Add(new JsonObject
                            {
                                ["name"] = a.OriginalName,
                                ["path"] = a.RelativePath,
                                ["sha256"] = a.Hash,
                                ["url"] = a.ExternalUrl,
                            });
                        }
                        cellsObj[p.Id] = fArr;
                    }
                    else
                    {
                        var val = ev.Get(dbId, r.PageId, p);
                        cellsObj[p.Id] = new JsonObject
                        {
                            ["raw"] = JsonNode.Parse(raw),
                            ["display"] = CsvSchema.Text(val, p),
                        };
                    }
                }

                var bodyBlocks = new JsonArray();
                foreach (var b in ws.Blocks.GetPageContent(r.PageId).OrderBy(x => x.SortKey, StringComparer.Ordinal))
                {
                    bodyBlocks.Add(new JsonObject
                    {
                        ["id"] = b.Id,
                        ["type"] = b.Type,
                        ["parentId"] = b.ParentId == r.PageId ? null : b.ParentId,
                        ["sortKey"] = b.SortKey,
                        ["content"] = b.Content.ToJson(),
                        ["props"] = b.PropsJson,
                    });
                }

                rowArr.Add(new JsonObject
                {
                    ["id"] = r.PageId,
                    ["title"] = r.Title,
                    ["icon"] = meta.Icon,
                    ["createdAt"] = r.CreatedAt,
                    ["updatedAt"] = r.UpdatedAt,
                    ["cells"] = cellsObj,
                    ["blocks"] = bodyBlocks,
                });
            }

            var doc = new JsonObject
            {
                ["format"] = PackageFormatId,
                ["version"] = PackageFormatVersion,
                ["exportedAt"] = DateTimeOffset.FromUnixTimeMilliseconds(ws.Vault.Clock.NowMs).ToString("O"),
                ["database"] = new JsonObject
                {
                    ["id"] = dbId,
                    ["title"] = title,
                    ["properties"] = propArr,
                    ["views"] = viewArr,
                    ["templates"] = tplArr,
                    ["rows"] = rowArr,
                },
            };
            File.WriteAllText(Path.Combine(tempDir, PackageJsonName), doc.ToJsonString(JsonOptions), Utf8NoBom);
        });

        return new DatabaseExportResult(path, dbId, title, DatabaseExportFormat.SkaldaPackage, rows.Count, props.Count, filesCount);
    }

    private static DatabaseExportResult ExportNotionZip(
        Workspace ws, string dbId, string title, IReadOnlyList<DbProperty> props, IReadOnlyList<RowInfo> rows,
        Evaluator ev, string outputPath, bool includeAttachments)
    {
        var filesCount = 0;
        var path = WriteToZipOrFolder(outputPath, tempDir =>
        {
            var dbStem = NotionNames.Stem(title, dbId);
            var usedNames = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            var csvRows = new List<IEnumerable<string>> { props.Select(p => p.Name) };
            foreach (var r in rows)
            {
                var rowAttachments = new List<ExportedAttachment>();
                var line = new List<string>(props.Count);
                foreach (var p in props)
                {
                    if (p.Type == PropertyTypes.Title) { line.Add(r.Title); continue; }
                    if (p.Type == PropertyTypes.Files)
                    {
                        var exported = ExportRowAttachments(ws, tempDir, r, ws.Databases.GetValueJson(r.PageId, p.Id), includeAttachments, usedNames, ref filesCount);
                        rowAttachments.AddRange(exported);
                        line.Add(string.Join(", ", exported.Select(a => !string.IsNullOrEmpty(a.RelativePath) ? a.RelativePath : a.OriginalName)));
                    }
                    else
                    {
                        line.Add(CsvSchema.Text(ev.Get(dbId, r.PageId, p), p));
                    }
                }
                csvRows.Add(line);

                // Row Markdown card
                var rowStem = NotionNames.Stem(r.Title, r.PageId);
                var rowMdRel = $"{dbStem}/{rowStem}.md";
                var sb = new StringBuilder();
                sb.Append("# ").Append(r.Title.Length == 0 ? "Untitled" : r.Title).Append("\n\n");
                for (var i = 0; i < props.Count; i++)
                {
                    var p = props[i];
                    if (p.Type == PropertyTypes.Title) continue;
                    var cellText = line[i];
                    if (string.IsNullOrEmpty(cellText)) continue;
                    if (p.Type == PropertyTypes.Files && rowAttachments.Count > 0)
                    {
                        var mdLinks = rowAttachments.Select(a => !string.IsNullOrEmpty(a.RelativePath)
                            ? $"[{a.OriginalName}]({ExportPlan.Relative(rowMdRel, a.RelativePath)})"
                            : a.OriginalName);
                        sb.Append(p.Name).Append(": ").Append(string.Join(", ", mdLinks)).Append('\n');
                    }
                    else
                    {
                        sb.Append(p.Name).Append(": ").Append(cellText.Replace('\n', ' ')).Append('\n');
                    }
                }
                sb.Append('\n');
                foreach (var b in ws.Blocks.GetChildren(r.PageId))
                {
                    var txt = b.Content.PlainText;
                    if (txt.Length > 0) sb.Append(txt).Append("\n\n");
                }
                var mdPath = Path.Combine(tempDir, rowMdRel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(mdPath)!);
                File.WriteAllText(mdPath, sb.ToString().TrimEnd() + "\n", Utf8NoBom);
            }

            var csvPath = Path.Combine(tempDir, dbStem + ".csv");
            File.WriteAllText(csvPath, WriteCsvString(csvRows), Utf8Bom);
        });

        return new DatabaseExportResult(path, dbId, title, DatabaseExportFormat.NotionZip, rows.Count, props.Count, filesCount);
    }

    private static DatabaseExportResult ExportCsv(
        Workspace ws, string dbId, string title, IReadOnlyList<DbProperty> props, IReadOnlyList<RowInfo> rows,
        Evaluator ev, string outputPath, bool includeAttachments)
    {
        var filesCount = 0;
        var parentDir = Path.GetDirectoryName(outputPath)!;
        Directory.CreateDirectory(parentDir);
        var usedNames = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        var csvRows = new List<IEnumerable<string>> { props.Select(p => p.Name) };
        foreach (var r in rows)
        {
            var line = new List<string>(props.Count);
            foreach (var p in props)
            {
                if (p.Type == PropertyTypes.Title) { line.Add(r.Title); continue; }
                if (p.Type == PropertyTypes.Files)
                {
                    var exported = ExportRowAttachments(ws, parentDir, r, ws.Databases.GetValueJson(r.PageId, p.Id), includeAttachments, usedNames, ref filesCount);
                    line.Add(string.Join(", ", exported.Select(a => !string.IsNullOrEmpty(a.RelativePath) ? a.RelativePath : a.OriginalName)));
                }
                else
                {
                    line.Add(CsvSchema.Text(ev.Get(dbId, r.PageId, p), p));
                }
            }
            csvRows.Add(line);
        }

        WriteFileAtomic(outputPath, WriteCsvString(csvRows), Utf8Bom);
        return new DatabaseExportResult(outputPath, dbId, title, DatabaseExportFormat.Csv, rows.Count, props.Count, filesCount);
    }

    private static DatabaseExportResult ExportJson(
        Workspace ws, string dbId, string title, IReadOnlyList<DbProperty> props, IReadOnlyList<RowInfo> rows,
        Evaluator ev, string outputPath, bool includeAttachments)
    {
        var filesCount = 0;
        var parentDir = Path.GetDirectoryName(outputPath)!;
        Directory.CreateDirectory(parentDir);
        var usedNames = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        var propArr = new JsonArray();
        foreach (var p in props)
        {
            propArr.Add(new JsonObject
            {
                ["name"] = p.Name,
                ["type"] = p.Type,
                ["config"] = JsonNode.Parse(p.ConfigJson),
            });
        }

        var rowArr = new JsonArray();
        foreach (var r in rows)
        {
            var obj = new JsonObject { ["id"] = r.PageId };
            foreach (var p in props)
            {
                if (p.Type == PropertyTypes.Title) { obj[p.Name] = r.Title; continue; }
                if (p.Type == PropertyTypes.Files)
                {
                    var exported = ExportRowAttachments(ws, parentDir, r, ws.Databases.GetValueJson(r.PageId, p.Id), includeAttachments, usedNames, ref filesCount);
                    var arr = new JsonArray();
                    foreach (var a in exported)
                        arr.Add(new JsonObject { ["name"] = a.OriginalName, ["path"] = a.RelativePath, ["url"] = a.ExternalUrl });
                    obj[p.Name] = arr;
                    continue;
                }
                var v = ev.Get(dbId, r.PageId, p);
                obj[p.Name] = v switch
                {
                    NullValue => null,
                    BoolValue b => b.Bool,
                    NumberValue n => n.Number,
                    ListValue l => new JsonArray(l.Items.Select(i => (JsonNode)JsonValue.Create(CsvSchema.Text(i, p))!).ToArray()),
                    _ => CsvSchema.Text(v, p),
                };
            }
            rowArr.Add(obj);
        }

        var doc = new JsonObject
        {
            ["format"] = JsonExportFormatId,
            ["version"] = PackageFormatVersion,
            ["databaseId"] = dbId,
            ["title"] = title,
            ["properties"] = propArr,
            ["rows"] = rowArr,
        };
        WriteFileAtomic(outputPath, doc.ToJsonString(JsonOptions), Utf8NoBom);
        return new DatabaseExportResult(outputPath, dbId, title, DatabaseExportFormat.Json, rows.Count, props.Count, filesCount);
    }

    private static DatabaseExportResult ExportExcel(
        Workspace ws, string dbId, string title, IReadOnlyList<DbProperty> props, IReadOnlyList<RowInfo> rows,
        Evaluator ev, string outputPath, bool includeAttachments)
    {
        var filesCount = 0;
        var parentDir = Path.GetDirectoryName(outputPath)!;
        Directory.CreateDirectory(parentDir);
        var usedNames = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        var valuesMatrix = new List<IReadOnlyList<Value>>(rows.Count);
        var textMatrix = new List<IReadOnlyList<string>>(rows.Count);
        foreach (var r in rows)
        {
            var vals = new List<Value>(props.Count);
            var texts = new List<string>(props.Count);
            foreach (var p in props)
            {
                if (p.Type == PropertyTypes.Title)
                {
                    vals.Add(Value.OfText(r.Title));
                    texts.Add(r.Title);
                }
                else if (p.Type == PropertyTypes.Files)
                {
                    var exported = ExportRowAttachments(ws, parentDir, r, ws.Databases.GetValueJson(r.PageId, p.Id), includeAttachments, usedNames, ref filesCount);
                    var combined = string.Join(", ", exported.Select(a => !string.IsNullOrEmpty(a.RelativePath) ? a.RelativePath : a.OriginalName));
                    vals.Add(Value.OfText(combined));
                    texts.Add(combined);
                }
                else
                {
                    var v = ev.Get(dbId, r.PageId, p);
                    vals.Add(v);
                    texts.Add(CsvSchema.Text(v, p));
                }
            }
            valuesMatrix.Add(vals);
            textMatrix.Add(texts);
        }

        DatabaseTransferExcel.Write(outputPath, title, props, valuesMatrix, textMatrix);
        return new DatabaseExportResult(outputPath, dbId, title, DatabaseExportFormat.Excel, rows.Count, props.Count, filesCount);
    }

    // ================================================================== inspect (for mapping UI)

    public static DatabaseImportPreview InspectImport(string sourcePath, long maxUnpackedBytes = ZipLimits.DefaultMaxUnpackedBytes)
    {
        sourcePath = Path.GetFullPath(sourcePath);
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("Import file not found.", sourcePath);

        string? tempDir = null;
        try
        {
            var format = DetectFormat(sourcePath);
            var warnings = new List<string>();
            var riskyNames = new List<string>();

            if (format is DatabaseImportFormat.SkaldaPackage or DatabaseImportFormat.NotionZip)
            {
                tempDir = Path.Combine(Path.GetTempPath(), "skalda-db-inspect-" + Guid.NewGuid().ToString("N"));
                ExtractZipSafely(sourcePath, tempDir, maxUnpackedBytes, warnings);
                return format == DatabaseImportFormat.SkaldaPackage
                    ? InspectSkaldaPackage(sourcePath, tempDir, riskyNames, warnings)
                    : InspectNotionZip(sourcePath, tempDir, riskyNames, warnings);
            }

            return format switch
            {
                DatabaseImportFormat.Csv => InspectCsv(sourcePath, Path.GetDirectoryName(sourcePath)!, riskyNames, warnings),
                DatabaseImportFormat.Json => InspectJson(sourcePath, Path.GetDirectoryName(sourcePath)!, riskyNames, warnings),
                DatabaseImportFormat.Excel => InspectExcel(sourcePath, Path.GetDirectoryName(sourcePath)!, riskyNames, warnings),
                _ => throw new NotSupportedException($"Unsupported database import format: {sourcePath}"),
            };
        }
        finally
        {
            if (tempDir is not null) try { Directory.Delete(tempDir, recursive: true); } catch (IOException) { }
        }
    }

    public static DatabaseImportFormat DetectFormat(string path)
    {
        if (path.EndsWith(".skaldadb.zip", StringComparison.OrdinalIgnoreCase))
            return DatabaseImportFormat.SkaldaPackage;
        if (path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            return DatabaseImportFormat.Excel;
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            return DatabaseImportFormat.Csv;
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return DatabaseImportFormat.Json;
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.GetEntry(PackageJsonName) is not null ? DatabaseImportFormat.SkaldaPackage : DatabaseImportFormat.NotionZip;
        }
        throw new InvalidDataException($"Unsupported file format: {Path.GetExtension(path)}");
    }

    private static DatabaseImportPreview InspectSkaldaPackage(string sourcePath, string extractedDir, List<string> riskyNames, List<string> warnings)
    {
        var doc = ReadPackageJson(extractedDir);
        var db = doc["database"] as JsonObject ?? throw new InvalidDataException("Invalid database.json payload.");
        var title = db["title"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(sourcePath);
        var propArr = (db["properties"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var rowArr = (db["rows"] as JsonArray ?? []).OfType<JsonObject>().ToList();

        var attachmentsCount = 0;
        var filesDir = Path.Combine(extractedDir, "files");
        if (Directory.Exists(filesDir))
        {
            foreach (var f in Directory.EnumerateFiles(filesDir, "*", SearchOption.AllDirectories))
            {
                attachmentsCount++;
                var name = Path.GetFileName(f);
                if (AttachmentSafety.IsRisky(name)) riskyNames.Add(name);
            }
        }
        if (riskyNames.Count > 0)
            warnings.Add($"Executable or script attachments detected ({string.Join(", ", riskyNames.Distinct().Take(5))}); they will never be executed automatically.");

        var cols = new List<DatabaseImportColumn>(propArr.Count);
        for (var i = 0; i < propArr.Count; i++)
        {
            var p = propArr[i];
            var pid = p["id"]?.GetValue<string>() ?? "";
            var name = p["name"]?.GetValue<string>() ?? $"Column {i + 1}";
            var type = p["type"]?.GetValue<string>() ?? PropertyTypes.Text;
            var cfg = p["config"]?.ToJsonString() ?? "{}";
            var samples = new List<string>();
            foreach (var r in rowArr)
            {
                if (samples.Count >= 3) break;
                if (type == PropertyTypes.Title)
                {
                    var t = r["title"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(t)) samples.Add(t);
                }
                else if ((r["cells"] as JsonObject)?[pid] is JsonObject cellObj)
                {
                    var disp = cellObj["display"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(disp)) samples.Add(disp);
                }
                else if ((r["cells"] as JsonObject)?[pid] is JsonArray fileArr)
                {
                    var joined = string.Join(", ", fileArr.OfType<JsonObject>().Select(x => x["name"]?.GetValue<string>() ?? ""));
                    if (!string.IsNullOrWhiteSpace(joined)) samples.Add(joined);
                }
            }
            var opts = p["config"]?["options"] is JsonArray oa
                ? oa.OfType<JsonObject>().Select(o => o["name"]?.GetValue<string>() ?? "").Where(x => x.Length > 0).ToList()
                : [];
            cols.Add(new DatabaseImportColumn(i, name, name, type, samples, opts, cfg));
        }

        return new DatabaseImportPreview(sourcePath, DatabaseImportFormat.SkaldaPackage, title, cols, rowArr.Count, attachmentsCount, riskyNames.Distinct().ToList(), warnings);
    }

    private static DatabaseImportPreview InspectNotionZip(string sourcePath, string extractedDir, List<string> riskyNames, List<string> warnings)
    {
        var root = UnwrapSingleFolder(extractedDir);
        var csvFile = Directory.EnumerateFiles(root, "*_all.csv", SearchOption.AllDirectories).FirstOrDefault()
            ?? Directory.EnumerateFiles(root, "*.csv", SearchOption.AllDirectories).FirstOrDefault()
            ?? throw new InvalidDataException("No CSV database file was found inside the Notion archive.");

        var table = Csv.Parse(File.ReadAllText(csvFile));
        var headers = table.Count > 0 ? table[0] : ["Name"];
        var rows = table.Skip(1).Select(r => (IReadOnlyList<string>)r).ToList();
        var title = NotionNames.TitleOf(csvFile);
        var attachmentCount = CountAttachmentsInColumnsAndFilesDir(rows, root, riskyNames, warnings);
        var cols = BuildColumns(headers, rows, schemaHints: null, root);
        return new DatabaseImportPreview(sourcePath, DatabaseImportFormat.NotionZip, title, cols, rows.Count, attachmentCount, riskyNames.Distinct().ToList(), warnings);
    }

    private static DatabaseImportPreview InspectCsv(string sourcePath, string baseDir, List<string> riskyNames, List<string> warnings)
    {
        var table = Csv.Parse(File.ReadAllText(sourcePath));
        if (table.Count == 0) throw new InvalidDataException("The CSV file is empty.");
        var headers = table[0];
        var rows = table.Skip(1).Select(r => (IReadOnlyList<string>)r).ToList();
        var title = Path.GetFileNameWithoutExtension(sourcePath);
        var attachmentCount = CountAttachmentsInColumnsAndFilesDir(rows, baseDir, riskyNames, warnings);
        var cols = BuildColumns(headers, rows, schemaHints: null, baseDir);
        return new DatabaseImportPreview(sourcePath, DatabaseImportFormat.Csv, title, cols, rows.Count, attachmentCount, riskyNames.Distinct().ToList(), warnings);
    }

    private static DatabaseImportPreview InspectJson(string sourcePath, string baseDir, List<string> riskyNames, List<string> warnings)
    {
        var (title, headers, rows, schemaHints) = ParseJsonTable(File.ReadAllText(sourcePath), Path.GetFileNameWithoutExtension(sourcePath));
        var attachmentCount = CountAttachmentsInColumnsAndFilesDir(rows, baseDir, riskyNames, warnings);
        var cols = BuildColumns(headers, rows, schemaHints, baseDir);
        return new DatabaseImportPreview(sourcePath, DatabaseImportFormat.Json, title, cols, rows.Count, attachmentCount, riskyNames.Distinct().ToList(), warnings);
    }

    private static DatabaseImportPreview InspectExcel(string sourcePath, string baseDir, List<string> riskyNames, List<string> warnings)
    {
        var (title, headers, rows, schemaHints) = DatabaseTransferExcel.Read(sourcePath);
        if (headers.Count == 0) throw new InvalidDataException("The Excel worksheet is empty.");
        var roRows = rows.Select(r => (IReadOnlyList<string>)r).ToList();
        var attachmentCount = CountAttachmentsInColumnsAndFilesDir(roRows, baseDir, riskyNames, warnings);
        var cols = BuildColumns(headers, roRows, schemaHints, baseDir);
        return new DatabaseImportPreview(sourcePath, DatabaseImportFormat.Excel, title, cols, roRows.Count, attachmentCount, riskyNames.Distinct().ToList(), warnings);
    }

    // ================================================================== execute import

    public static DatabaseImportResult ExecuteImport(
        Workspace ws,
        Editor editor,
        DatabaseImportPreview preview,
        DatabaseImportOptions options,
        string? parentId = null,
        long maxUnpackedBytes = ZipLimits.DefaultMaxUnpackedBytes)
    {
        if (options.IncludeAttachments && !ws.Vault.StorageProvider.SupportsTableAttachmentTransfer)
            throw new InvalidOperationException("Importing attached database files is only available for local storage to avoid overloading the network.");

        var activeCols = options.Columns.Where(c => c.Include).ToList();
        if (activeCols.Count == 0)
            throw new InvalidOperationException("At least one column must be selected for import.");

        string? tempDir = null;
        try
        {
            var warnings = new List<string>(preview.Warnings);
            string baseDir;
            if (preview.Format is DatabaseImportFormat.SkaldaPackage or DatabaseImportFormat.NotionZip)
            {
                tempDir = Path.Combine(Path.GetTempPath(), "skalda-db-import-" + Guid.NewGuid().ToString("N"));
                ExtractZipSafely(preview.SourcePath, tempDir, maxUnpackedBytes, warnings);
                baseDir = preview.Format == DatabaseImportFormat.SkaldaPackage ? tempDir : UnwrapSingleFolder(tempDir);
            }
            else
            {
                baseDir = Path.GetDirectoryName(Path.GetFullPath(preview.SourcePath))!;
            }

            if (preview.Format == DatabaseImportFormat.SkaldaPackage)
                return ExecuteSkaldaPackageImport(ws, editor, baseDir, preview, options, activeCols, parentId, warnings);

            return ExecuteTabularImport(ws, editor, baseDir, preview, options, activeCols, parentId, warnings);
        }
        finally
        {
            if (tempDir is not null) try { Directory.Delete(tempDir, recursive: true); } catch (IOException) { }
        }
    }

    private static DatabaseImportResult ExecuteSkaldaPackageImport(
        Workspace ws, Editor editor, string extractedDir, DatabaseImportPreview preview,
        DatabaseImportOptions options, List<DatabaseImportColumnMapping> activeCols, string? parentId, List<string> warnings)
    {
        var doc = ReadPackageJson(extractedDir);
        var db = doc["database"] as JsonObject ?? throw new InvalidDataException("Invalid database.json payload.");
        var propArr = (db["properties"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var rowArr = (db["rows"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var dbTitle = string.IsNullOrWhiteSpace(options.DatabaseTitle) ? (db["title"]?.GetValue<string>() ?? preview.SuggestedTitle) : options.DatabaseTitle.Trim();

        var importedFiles = 0;
        var importedBlocks = 0;
        var assetCache = new Dictionary<string, Asset>(StringComparer.OrdinalIgnoreCase);
        var createdDbId = "";
        var propCount = 0;

        editor.Group("Import database", () =>
        {
            var key = FractionalIndex.Between(ws.Blocks.GetChildren(parentId).LastOrDefault()?.SortKey, null);
            var dbInfo = ws.Databases.CreateDatabase(editor, parentId, key, dbTitle, inline: false);
            createdDbId = dbInfo.DatabaseId;

            // Ensure there is one Title column; prefer mapped Title column if chosen.
            var titleMapping = activeCols.FirstOrDefault(c => c.TargetType == PropertyTypes.Title) ?? activeCols[0];
            var titleOrigName = propArr[titleMapping.SourceIndex]["name"]?.GetValue<string>() ?? "Name";
            ws.Databases.RenameProperty(editor, dbInfo.TitlePropertyId, string.IsNullOrWhiteSpace(titleMapping.TargetName) ? titleOrigName : titleMapping.TargetName);

            var propBySourceIndex = new Dictionary<int, string>();
            var usedPropNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { titleMapping.TargetName };
            propBySourceIndex[titleMapping.SourceIndex] = dbInfo.TitlePropertyId;
            propCount = 1;

            // Precompute all tabular text for inference/option building when type was changed manually
            foreach (var m in activeCols)
            {
                if (m.SourceIndex == titleMapping.SourceIndex) continue;
                var srcProp = propArr[m.SourceIndex];
                var srcType = srcProp["type"]?.GetValue<string>() ?? PropertyTypes.Text;
                var targetType = m.TargetType == PropertyTypes.Title ? PropertyTypes.Text : m.TargetType;
                if (PropertyTypes.IsComputed(targetType) && targetType != PropertyTypes.Formula && targetType != PropertyTypes.CreatedTime && targetType != PropertyTypes.LastEditedTime)
                    targetType = PropertyTypes.Text;

                var colName = MakeUniqueName(string.IsNullOrWhiteSpace(m.TargetName) ? $"Column {m.SourceIndex + 1}" : m.TargetName.Trim(), usedPropNames);
                if (targetType == PropertyTypes.Relation)
                {
                    if (!string.IsNullOrWhiteSpace(m.RelationTargetDatabaseId) && ws.Blocks.Get(m.RelationTargetDatabaseId) is { Type: BlockTypes.Database })
                    {
                        var (relId, _) = ws.Databases.AddRelation(editor, dbInfo.DatabaseId, colName, m.RelationTargetDatabaseId, twoWay: false);
                        propBySourceIndex[m.SourceIndex] = relId;
                        propCount++;
                    }
                    else
                    {
                        warnings.Add($"Relation column '{colName}' has no target database; imported as Text.");
                        propBySourceIndex[m.SourceIndex] = ws.Databases.AddProperty(editor, dbInfo.DatabaseId, colName, PropertyTypes.Text);
                        propCount++;
                    }
                    continue;
                }

                JsonObject? cfg = null;
                if (targetType == srcType && srcProp["config"] is JsonObject srcCfg)
                    cfg = (JsonObject)srcCfg.DeepClone();
                else if (PropertyTypes.HasOptions(targetType))
                    cfg = BuildOptionsConfigFromValues(targetType, preview.Columns[m.SourceIndex].DetectedOptions);

                propBySourceIndex[m.SourceIndex] = ws.Databases.AddProperty(editor, dbInfo.DatabaseId, colName, targetType, cfg);
                propCount++;
            }

            var createdProps = ws.Databases.GetProperties(dbInfo.DatabaseId).ToDictionary(p => p.Id);
            var relationCaches = BuildRelationTargetLookup(ws, createdProps.Values);

            foreach (var r in rowArr)
            {
                var rowTitle = titleMapping.SourceIndex < propArr.Count && (propArr[titleMapping.SourceIndex]["type"]?.GetValue<string>() == PropertyTypes.Title)
                    ? (r["title"]?.GetValue<string>() ?? "")
                    : ExtractPackageCellDisplay(r, propArr[titleMapping.SourceIndex]);

                var cellValues = new Dictionary<string, JsonNode?>();
                var cellsObj = r["cells"] as JsonObject;
                foreach (var m in activeCols)
                {
                    if (m.SourceIndex == titleMapping.SourceIndex) continue;
                    var targetProp = createdProps[propBySourceIndex[m.SourceIndex]];
                    var srcProp = propArr[m.SourceIndex];
                    var srcPropId = srcProp["id"]?.GetValue<string>() ?? "";
                    var srcType = srcProp["type"]?.GetValue<string>() ?? PropertyTypes.Text;

                    if (targetProp.Type == PropertyTypes.Files)
                    {
                        var filesNode = ImportPackageFilesCell(ws, extractedDir, cellsObj?[srcPropId], options.IncludeAttachments, assetCache, ref importedFiles, warnings);
                        if (filesNode is not null) cellValues[targetProp.Id] = filesNode;
                        continue;
                    }

                    if (PropertyTypes.IsComputed(targetProp.Type)) continue;

                    if (targetProp.Type == srcType && targetProp.Type is not (PropertyTypes.Select or PropertyTypes.MultiSelect or PropertyTypes.Status or PropertyTypes.Relation))
                    {
                        var raw = cellsObj?[srcPropId]?["raw"]?.DeepClone();
                        if (raw is not null) { cellValues[targetProp.Id] = raw; continue; }
                    }

                    var disp = srcType == PropertyTypes.Title
                        ? (r["title"]?.GetValue<string>() ?? "")
                        : ExtractPackageCellDisplay(r, srcProp);
                    if (string.IsNullOrWhiteSpace(disp)) continue;

                    var converted = ConvertTextToCell(ws, editor, targetProp, disp, relationCaches, extractedDir, options.IncludeAttachments, assetCache, ref importedFiles, warnings);
                    if (converted is not null) cellValues[targetProp.Id] = converted;
                }

                var rowId = ws.Databases.CreateRow(editor, dbInfo.DatabaseId, rowTitle, cellValues, useDefaultTemplate: false);
                var icon = r["icon"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(icon) && !icon.StartsWith("asset:", StringComparison.Ordinal) && ws.Blocks.GetPageMeta(rowId) is { } meta)
                    editor.Commit([new SetPageMeta(rowId, meta with { Icon = icon })], "Import row icon");

                // Restore row body blocks
                if (r["blocks"] is JsonArray blockArr && blockArr.Count > 0)
                {
                    var idMap = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var b in blockArr.OfType<JsonObject>())
                        if (b["id"]?.GetValue<string>() is { } bid) idMap[bid] = Ids.New();
                    var ops = new List<Operation>();
                    foreach (var b in blockArr.OfType<JsonObject>())
                    {
                        var type = b["type"]?.GetValue<string>() ?? BlockTypes.Paragraph;
                        if (!BlockTypes.IsValid(type) || BlockTypes.IsPageLike(type)) continue;
                        var bid = b["id"]?.GetValue<string>() ?? Ids.New();
                        var newId = idMap.GetValueOrDefault(bid, Ids.New());
                        var pOld = b["parentId"]?.GetValue<string>();
                        var newParent = pOld is not null && idMap.TryGetValue(pOld, out var np) ? np : rowId;
                        var sortKey = b["sortKey"]?.GetValue<string>() ?? ws.Blocks.KeyAtEnd(newParent);
                        var content = RichText.FromJson(b["content"]?.GetValue<string>() ?? "[]");
                        var propsJson = b["props"]?.GetValue<string>() ?? "{}";
                        var propsNode = JsonNode.Parse(propsJson) as JsonObject;
                        ops.Add(Ops.CreateBlock(type, newParent, sortKey, content, propsNode, newId));
                        importedBlocks++;
                    }
                    if (ops.Count > 0) editor.Commit(ops, "Import row blocks");
                }
            }
        });

        return new DatabaseImportResult(createdDbId, dbTitle, propCount, rowArr.Count, importedBlocks, importedFiles, warnings);
    }

    private static DatabaseImportResult ExecuteTabularImport(
        Workspace ws, Editor editor, string baseDir, DatabaseImportPreview preview,
        DatabaseImportOptions options, List<DatabaseImportColumnMapping> activeCols, string? parentId, List<string> warnings)
    {
        var (headers, rows, rowMarkdownFiles) = LoadTabularData(preview, baseDir);
        var dbTitle = string.IsNullOrWhiteSpace(options.DatabaseTitle) ? preview.SuggestedTitle : options.DatabaseTitle.Trim();

        var importedFiles = 0;
        var importedBlocks = 0;
        var assetCache = new Dictionary<string, Asset>(StringComparer.OrdinalIgnoreCase);
        var createdDbId = "";
        var propCount = 0;

        editor.Group("Import database", () =>
        {
            var key = FractionalIndex.Between(ws.Blocks.GetChildren(parentId).LastOrDefault()?.SortKey, null);
            var dbInfo = ws.Databases.CreateDatabase(editor, parentId, key, dbTitle, inline: false);
            createdDbId = dbInfo.DatabaseId;

            var titleMapping = activeCols.FirstOrDefault(c => c.TargetType == PropertyTypes.Title) ?? activeCols[0];
            var titleName = string.IsNullOrWhiteSpace(titleMapping.TargetName) ? "Name" : titleMapping.TargetName.Trim();
            ws.Databases.RenameProperty(editor, dbInfo.TitlePropertyId, titleName);

            var propBySourceIndex = new Dictionary<int, string> { [titleMapping.SourceIndex] = dbInfo.TitlePropertyId };
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { titleName };
            propCount = 1;

            foreach (var m in activeCols)
            {
                if (m.SourceIndex == titleMapping.SourceIndex) continue;
                var targetType = m.TargetType == PropertyTypes.Title ? PropertyTypes.Text : m.TargetType;
                var colName = MakeUniqueName(string.IsNullOrWhiteSpace(m.TargetName) ? $"Column {m.SourceIndex + 1}" : m.TargetName.Trim(), usedNames);

                if (targetType == PropertyTypes.Relation)
                {
                    if (!string.IsNullOrWhiteSpace(m.RelationTargetDatabaseId) && ws.Blocks.Get(m.RelationTargetDatabaseId) is { Type: BlockTypes.Database })
                    {
                        var (relId, _) = ws.Databases.AddRelation(editor, dbInfo.DatabaseId, colName, m.RelationTargetDatabaseId, twoWay: false);
                        propBySourceIndex[m.SourceIndex] = relId;
                        propCount++;
                    }
                    else
                    {
                        warnings.Add($"Relation column '{colName}' has no target database; imported as Text.");
                        propBySourceIndex[m.SourceIndex] = ws.Databases.AddProperty(editor, dbInfo.DatabaseId, colName, PropertyTypes.Text);
                        propCount++;
                    }
                    continue;
                }

                JsonObject? cfg = null;
                var colPreview = m.SourceIndex < preview.Columns.Count ? preview.Columns[m.SourceIndex] : null;
                if (colPreview?.SourceConfigJson is { } srcCfgJson && targetType == colPreview.SuggestedType)
                    cfg = JsonNode.Parse(srcCfgJson) as JsonObject;
                else if (PropertyTypes.HasOptions(targetType))
                {
                    var distinctOpts = rows
                        .Select(r => m.SourceIndex < r.Count ? r[m.SourceIndex] : "")
                        .Where(v => !string.IsNullOrWhiteSpace(v))
                        .SelectMany(v => targetType == PropertyTypes.MultiSelect ? v.Split([", ", "; "], StringSplitOptions.RemoveEmptyEntries) : [v])
                        .Select(v => v.Trim())
                        .Where(v => v.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    cfg = BuildOptionsConfigFromValues(targetType, distinctOpts);
                }

                propBySourceIndex[m.SourceIndex] = ws.Databases.AddProperty(editor, dbInfo.DatabaseId, colName, targetType, cfg);
                propCount++;
            }

            var createdProps = ws.Databases.GetProperties(dbInfo.DatabaseId).ToDictionary(p => p.Id);
            var relationCaches = BuildRelationTargetLookup(ws, createdProps.Values);

            for (var rIdx = 0; rIdx < rows.Count; rIdx++)
            {
                var r = rows[rIdx];
                var rowTitle = titleMapping.SourceIndex < r.Count ? r[titleMapping.SourceIndex] : "";
                var cellValues = new Dictionary<string, JsonNode?>();

                foreach (var m in activeCols)
                {
                    if (m.SourceIndex == titleMapping.SourceIndex) continue;
                    if (m.SourceIndex >= r.Count) continue;
                    var text = r[m.SourceIndex];
                    if (string.IsNullOrWhiteSpace(text)) continue;

                    var targetProp = createdProps[propBySourceIndex[m.SourceIndex]];
                    if (PropertyTypes.IsComputed(targetProp.Type)) continue;
                    var node = ConvertTextToCell(ws, editor, targetProp, text, relationCaches, baseDir, options.IncludeAttachments, assetCache, ref importedFiles, warnings);
                    if (node is not null) cellValues[targetProp.Id] = node;
                }

                var rowId = ws.Databases.CreateRow(editor, dbInfo.DatabaseId, rowTitle, cellValues, useDefaultTemplate: false);

                // Import Notion row card Markdown blocks when present.
                if (rowMarkdownFiles.TryGetValue(rowTitle, out var mdFile) && File.Exists(mdFile))
                {
                    rowMarkdownFiles.Remove(rowTitle);
                    var mdLinks = new TabularImportLinks(ws, Path.GetDirectoryName(mdFile)!, options.IncludeAttachments, assetCache, warnings);
                    var parsed = NotionMarkdown.Parse(File.ReadAllText(mdFile), mdLinks, isRow: true);
                    importedFiles += mdLinks.ImportedFiles;
                    var bKeys = FractionalIndex.Sequence(null, null, parsed.Blocks.Count);
                    var ops = new List<Operation>();
                    for (var i = 0; i < parsed.Blocks.Count; i++)
                    {
                        var b = parsed.Blocks[i];
                        if (!BlockTypes.IsValid(b.Type) || BlockTypes.IsPageLike(b.Type)) continue;
                        ops.Add(Ops.CreateBlock(b.Type, rowId, bKeys[i], b.Content, b.Props));
                        importedBlocks++;
                    }
                    if (ops.Count > 0) editor.Commit(ops, "Import row blocks");
                }
            }
        });

        return new DatabaseImportResult(createdDbId, dbTitle, propCount, rows.Count, importedBlocks, importedFiles, warnings);
    }

    // ================================================================== conversion & attachment helpers

    private static JsonNode? ImportPackageFilesCell(
        Workspace ws, string extractedDir, JsonNode? rawCell, bool includeAttachments,
        Dictionary<string, Asset> assetCache, ref int importedFiles, List<string> warnings)
    {
        if (rawCell is not JsonArray arr || arr.Count == 0) return null;
        var outArr = new JsonArray();
        foreach (var item in arr.OfType<JsonObject>())
        {
            var name = item["name"]?.GetValue<string>() ?? "file";
            var relPath = item["path"]?.GetValue<string>();
            var url = item["url"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(url))
            {
                outArr.Add(new JsonObject { ["name"] = name, ["ref"] = url });
                continue;
            }
            if (!includeAttachments || string.IsNullOrWhiteSpace(relPath)) continue;

            var imported = TryImportRelativeAttachment(ws, extractedDir, relPath, name, assetCache, ref importedFiles, warnings);
            if (imported is not null)
                outArr.Add(new JsonObject { ["name"] = name, ["ref"] = imported.Reference });
        }
        return outArr.Count == 0 ? null : outArr;
    }

    private static JsonNode? ConvertTextToCell(
        Workspace ws, Editor editor, DbProperty targetProp, string text,
        Dictionary<string, Dictionary<string, string>> relationCaches,
        string baseDir, bool includeAttachments, Dictionary<string, Asset> assetCache,
        ref int importedFiles, List<string> warnings)
    {
        text = text.Trim();
        if (text.Length == 0) return null;

        switch (targetProp.Type)
        {
            case PropertyTypes.Checkbox:
                if (TryParseBool(text, out var b)) return Cells.Checkbox(b);
                return null;
            case PropertyTypes.Number:
                return TryParseFlexibleNumber(text, out var num) ? Cells.Number(num) : null;
            case PropertyTypes.Date:
                return TryParseFlexibleDate(text, out var s, out var e, out var ht) ? Cells.Date(s, e, ht) : null;
            case PropertyTypes.Url:
            case PropertyTypes.Email:
            case PropertyTypes.Phone:
                return Cells.String(text);
            case PropertyTypes.Select:
            case PropertyTypes.Status:
                var opt = targetProp.FindOption(text);
                if (opt is null)
                {
                    var optId = ws.Databases.AddOption(editor, targetProp.Id, text);
                    return Cells.Option(optId);
                }
                return Cells.Option(opt.Id);
            case PropertyTypes.MultiSelect:
                var parts = text.Split([", ", "; "], StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (parts.Count == 0) return null;
                var ids = new List<string>();
                foreach (var part in parts)
                {
                    var found = targetProp.FindOption(part);
                    ids.Add(found?.Id ?? ws.Databases.AddOption(editor, targetProp.Id, part));
                }
                return Cells.Options([.. ids]);
            case PropertyTypes.Relation:
                if (targetProp.Relation is not { } rel || !relationCaches.TryGetValue(rel.DatabaseId, out var lookup)) return null;
                var relTokens = text.Split([", ", "; "], StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0);
                var matchedIds = new List<string>();
                foreach (var tok in relTokens)
                {
                    if (lookup.TryGetValue(tok, out var pid)) matchedIds.Add(pid);
                }
                return matchedIds.Count == 0 ? null : Cells.Relation([.. matchedIds.Distinct()]);
            case PropertyTypes.Files:
                var fileTokens = text.Split([", ", "; "], StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0);
                var filesArr = new JsonArray();
                foreach (var tok in fileTokens)
                {
                    var cleanTok = StripMarkdownLink(tok, out var label);
                    if (NotionMarkdown.IsWebLink(cleanTok))
                    {
                        filesArr.Add(new JsonObject { ["name"] = label ?? Path.GetFileName(cleanTok), ["ref"] = cleanTok });
                    }
                    else if (includeAttachments)
                    {
                        var imported = TryImportRelativeAttachment(ws, baseDir, cleanTok, label, assetCache, ref importedFiles, warnings);
                        if (imported is not null)
                            filesArr.Add(new JsonObject { ["name"] = label ?? imported.OriginalName, ["ref"] = imported.Reference });
                    }
                }
                return filesArr.Count == 0 ? null : filesArr;
            default:
                return Cells.Text(text);
        }
    }

    private static Asset? TryImportRelativeAttachment(
        Workspace ws, string baseDir, string relPath, string? preferredName,
        Dictionary<string, Asset> assetCache, ref int importedFiles, List<string> warnings)
    {
        try
        {
            var unescaped = Uri.UnescapeDataString(relPath.Split('#', '?')[0]).Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            var root = Path.GetFullPath(baseDir) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(baseDir, unescaped));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add($"Skipped unsafe attachment path: {relPath}");
                return null;
            }
            if (!File.Exists(full))
            {
                warnings.Add($"Missing attachment file: {relPath}");
                return null;
            }
            if (assetCache.TryGetValue(full, out var cached))
                return cached;

            var name = string.IsNullOrWhiteSpace(preferredName) ? Path.GetFileName(full) : Path.GetFileName(preferredName);
            if (AttachmentSafety.IsRisky(name) || AttachmentSafety.IsRisky(full))
                warnings.Add($"Imported potentially executable attachment '{name}' as inert data (never auto-launched).");

            using var fs = File.OpenRead(full);
            var asset = ws.Assets.Import(fs, name);
            assetCache[full] = asset;
            importedFiles++;
            return asset;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            warnings.Add($"Could not import attachment '{relPath}': {ex.Message}");
            return null;
        }
    }

    private static string StripMarkdownLink(string token, out string? label)
    {
        label = null;
        if (token.StartsWith('[') && token.Contains("](") && token.EndsWith(')'))
        {
            var mid = token.IndexOf("](", StringComparison.Ordinal);
            label = token[1..mid];
            return token[(mid + 2)..^1];
        }
        return token;
    }

    private static Dictionary<string, Dictionary<string, string>> BuildRelationTargetLookup(Workspace ws, IEnumerable<DbProperty> props)
    {
        var map = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var p in props.Where(x => x.Type == PropertyTypes.Relation && x.Relation is not null))
        {
            var dbId = p.Relation!.DatabaseId;
            if (map.ContainsKey(dbId)) continue;
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in ws.Databases.GetRows(dbId))
            {
                dict[r.PageId] = r.PageId;
                if (!string.IsNullOrWhiteSpace(r.Title)) dict.TryAdd(r.Title.Trim(), r.PageId);
            }
            map[dbId] = dict;
        }
        return map;
    }

    private sealed class TabularImportLinks(
        Workspace ws, string baseDir, bool includeAttachments,
        Dictionary<string, Asset> cache, List<string> warnings) : IImportLinks
    {
        public int ImportedFiles { get; private set; }
        public string? PageId(string link) => null;
        public string? Asset(string link)
        {
            if (!includeAttachments || NotionMarkdown.IsWebLink(link)) return null;
            var count = 0;
            var imported = TryImportRelativeAttachment(ws, baseDir, link, null, cache, ref count, warnings);
            ImportedFiles += count;
            return imported?.Reference;
        }
    }

    // ================================================================== column detection & parsing helpers

    private static List<DatabaseImportColumn> BuildColumns(
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows,
        Dictionary<int, (string Type, string ConfigJson)>? schemaHints,
        string baseDir)
    {
        var cols = new List<DatabaseImportColumn>(headers.Count);
        for (var c = 0; c < headers.Count; c++)
        {
            var name = headers[c];
            var values = rows.Select(r => c < r.Count ? r[c].Trim() : "").Where(v => v.Length > 0).ToList();
            var samples = values.Take(3).ToList();

            if (schemaHints is not null && schemaHints.TryGetValue(c, out var hint) && PropertyTypes.IsValid(hint.Type))
            {
                var opts = Array.Empty<string>();
                try
                {
                    if (JsonNode.Parse(hint.ConfigJson)?["options"] is JsonArray oa)
                        opts = [.. oa.OfType<JsonObject>().Select(o => o["name"]?.GetValue<string>() ?? "").Where(x => x.Length > 0)];
                }
                catch (JsonException) { }
                cols.Add(new DatabaseImportColumn(c, name, name, hint.Type, samples, opts, hint.ConfigJson));
                continue;
            }

            if (c == 0)
            {
                cols.Add(new DatabaseImportColumn(c, name, name, PropertyTypes.Title, samples, []));
                continue;
            }

            if (LooksLikeFilesColumn(name, values, baseDir))
            {
                cols.Add(new DatabaseImportColumn(c, name, name, PropertyTypes.Files, samples, []));
                continue;
            }

            if (values.Count > 0 && values.All(v => TryParseBool(v, out _)))
            {
                cols.Add(new DatabaseImportColumn(c, name, name, PropertyTypes.Checkbox, samples, []));
                continue;
            }

            if (values.Count > 0 && values.All(v => TryParseFlexibleNumber(v, out _)))
            {
                cols.Add(new DatabaseImportColumn(c, name, name, PropertyTypes.Number, samples, []));
                continue;
            }

            if (values.Count > 0 && values.All(v => TryParseFlexibleDate(v, out _, out _, out _)))
            {
                cols.Add(new DatabaseImportColumn(c, name, name, PropertyTypes.Date, samples, []));
                continue;
            }

            var inferred = CsvSchema.Infer([headers[0], name], rows.Select(r => (IReadOnlyList<string>)[r.Count > 0 ? r[0] : "", c < r.Count ? r[c] : ""]).ToList());
            var col = inferred[1];
            cols.Add(new DatabaseImportColumn(c, name, name, col.Type, samples, col.Options));
        }
        return cols;
    }

    private static bool LooksLikeFilesColumn(string header, List<string> values, string baseDir)
    {
        if (values.Count == 0)
        {
            return header.Contains("file", StringComparison.OrdinalIgnoreCase)
                || header.Contains("attach", StringComparison.OrdinalIgnoreCase)
                || header.Contains("файл", StringComparison.OrdinalIgnoreCase);
        }
        var root = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return values.All(v => v.Split([", ", "; "], StringSplitOptions.RemoveEmptyEntries).All(tok =>
        {
            var link = StripMarkdownLink(tok.Trim(), out _);
            if (link.StartsWith("files/", StringComparison.OrdinalIgnoreCase) || link.StartsWith("files\\", StringComparison.OrdinalIgnoreCase))
                return true;
            try
            {
                var unescaped = Uri.UnescapeDataString(link).Replace('/', Path.DirectorySeparatorChar);
                if (Path.IsPathRooted(unescaped) || unescaped.StartsWith('\\') || unescaped.StartsWith('/'))
                    return false;
                var full = Path.GetFullPath(Path.Combine(baseDir, unescaped));
                return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(full);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UriFormatException)
            {
                return false;
            }
        }));
    }

    private static int CountAttachmentsInColumnsAndFilesDir(IReadOnlyList<IReadOnlyList<string>> rows, string baseDir, List<string> riskyNames, List<string> warnings)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var filesDir = Path.Combine(baseDir, "files");
        if (Directory.Exists(filesDir))
        {
            foreach (var f in Directory.EnumerateFiles(filesDir, "*", SearchOption.AllDirectories))
            {
                found.Add(Path.GetFullPath(f));
                var name = Path.GetFileName(f);
                if (AttachmentSafety.IsRisky(name)) riskyNames.Add(name);
            }
        }
        foreach (var r in rows)
        {
            foreach (var cell in r)
            {
                if (string.IsNullOrWhiteSpace(cell) || (!cell.Contains('/') && !cell.Contains('\\'))) continue;
                foreach (var tok in cell.Split([", ", "; "], StringSplitOptions.RemoveEmptyEntries))
                {
                    var link = StripMarkdownLink(tok.Trim(), out _);
                    if (NotionMarkdown.IsWebLink(link)) continue;
                    try
                    {
                        var unescaped = Uri.UnescapeDataString(link).Replace('/', Path.DirectorySeparatorChar);
                        if (Path.IsPathRooted(unescaped) || unescaped.StartsWith('\\') || unescaped.StartsWith('/')) continue;
                        var root = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                        var full = Path.GetFullPath(Path.Combine(baseDir, unescaped));
                        if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(full))
                        {
                            found.Add(full);
                            var name = Path.GetFileName(full);
                            if (AttachmentSafety.IsRisky(name)) riskyNames.Add(name);
                        }
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UriFormatException) { }
                }
            }
        }
        if (riskyNames.Count > 0)
            warnings.Add($"Executable or script attachments detected ({string.Join(", ", riskyNames.Distinct().Take(5))}); they will never be executed automatically.");
        return found.Count;
    }

    private static (List<string> Headers, List<IReadOnlyList<string>> Rows, Dictionary<string, string> RowMarkdownFiles) LoadTabularData(
        DatabaseImportPreview preview, string baseDir)
    {
        var rowMd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (preview.Format == DatabaseImportFormat.NotionZip)
        {
            var csvFile = Directory.EnumerateFiles(baseDir, "*_all.csv", SearchOption.AllDirectories).FirstOrDefault()
                ?? Directory.EnumerateFiles(baseDir, "*.csv", SearchOption.AllDirectories).First();
            var stem = Path.GetFileNameWithoutExtension(csvFile);
            if (stem.EndsWith("_all", StringComparison.Ordinal)) stem = stem[..^4];
            var subDir = Path.Combine(Path.GetDirectoryName(csvFile)!, stem);
            if (Directory.Exists(subDir))
            {
                foreach (var md in Directory.EnumerateFiles(subDir, "*.md", SearchOption.TopDirectoryOnly))
                    rowMd.TryAdd(NotionNames.TitleOf(md), md);
            }
            var table = Csv.Parse(File.ReadAllText(csvFile));
            var headers = table.Count > 0 ? table[0] : ["Name"];
            return (headers, table.Skip(1).Select(r => (IReadOnlyList<string>)r).ToList(), rowMd);
        }
        if (preview.Format == DatabaseImportFormat.Csv)
        {
            var table = Csv.Parse(File.ReadAllText(preview.SourcePath));
            return (table[0], table.Skip(1).Select(r => (IReadOnlyList<string>)r).ToList(), rowMd);
        }
        if (preview.Format == DatabaseImportFormat.Json)
        {
            var (_, headers, rows, _) = ParseJsonTable(File.ReadAllText(preview.SourcePath), preview.SuggestedTitle);
            return (headers, rows, rowMd);
        }
        if (preview.Format == DatabaseImportFormat.Excel)
        {
            var (_, headers, rows, _) = DatabaseTransferExcel.Read(preview.SourcePath);
            return (headers, rows.Select(r => (IReadOnlyList<string>)r).ToList(), rowMd);
        }
        throw new InvalidOperationException("Unsupported tabular format.");
    }

    private static (string Title, List<string> Headers, List<IReadOnlyList<string>> Rows, Dictionary<int, (string Type, string ConfigJson)> SchemaHints)
        ParseJsonTable(string jsonText, string fallbackTitle)
    {
        var root = JsonNode.Parse(jsonText) ?? throw new InvalidDataException("JSON file is empty.");
        var schemaHints = new Dictionary<int, (string Type, string ConfigJson)>();

        // Case 1: Skalda JSON database format
        if (root is JsonObject obj && obj["format"]?.GetValue<string>() == JsonExportFormatId)
        {
            var title = obj["title"]?.GetValue<string>() ?? fallbackTitle;
            var propsArr = (obj["properties"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            var rowsArr = (obj["rows"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            var headers = propsArr.Select(p => p["name"]?.GetValue<string>() ?? "Column").ToList();
            for (var i = 0; i < propsArr.Count; i++)
            {
                var t = propsArr[i]["type"]?.GetValue<string>();
                var c = propsArr[i]["config"]?.ToJsonString() ?? "{}";
                if (!string.IsNullOrWhiteSpace(t)) schemaHints[i] = (t, c);
            }
            var rows = new List<IReadOnlyList<string>>(rowsArr.Count);
            foreach (var r in rowsArr)
            {
                var line = new List<string>(headers.Count);
                foreach (var h in headers)
                    line.Add(JsonNodeToCellText(r[h]));
                rows.Add(line);
            }
            return (title, headers, rows, schemaHints);
        }

        // Case 2: Generic JSON array of row objects
        var arr = root as JsonArray ?? (root as JsonObject)?["rows"] as JsonArray
            ?? throw new InvalidDataException("JSON must be a database export object or an array of row objects.");
        var objects = arr.OfType<JsonObject>().ToList();
        if (objects.Count == 0)
            return (fallbackTitle, ["Name"], [], schemaHints);

        var headerSet = new List<string>();
        foreach (var o in objects)
        {
            foreach (var kv in o)
            {
                if (string.Equals(kv.Key, "id", StringComparison.OrdinalIgnoreCase) && objects.All(x => x.ContainsKey("id")) && headerSet.Count > 0)
                    continue;
                if (!headerSet.Contains(kv.Key, StringComparer.Ordinal))
                    headerSet.Add(kv.Key);
            }
        }
        if (headerSet.Count == 0) headerSet.Add("id");

        var genericRows = objects.Select(o => (IReadOnlyList<string>)headerSet.Select(h => JsonNodeToCellText(o[h])).ToList()).ToList();
        return (fallbackTitle, headerSet, genericRows, schemaHints);
    }

    private static string JsonNodeToCellText(JsonNode? node)
    {
        if (node is null) return "";
        if (node is JsonValue jv)
        {
            if (jv.TryGetValue<bool>(out var b)) return b ? "Yes" : "No";
            if (jv.TryGetValue<double>(out var d)) return d.ToString("0.############", CultureInfo.InvariantCulture);
            return jv.ToString();
        }
        if (node is JsonArray arr)
        {
            var items = new List<string>();
            foreach (var el in arr)
            {
                if (el is JsonObject fo)
                {
                    var p = fo["path"]?.GetValue<string>();
                    var u = fo["url"]?.GetValue<string>();
                    var n = fo["name"]?.GetValue<string>();
                    items.Add(!string.IsNullOrWhiteSpace(p) ? p : !string.IsNullOrWhiteSpace(u) ? u : (n ?? ""));
                }
                else if (el is not null)
                {
                    items.Add(JsonNodeToCellText(el));
                }
            }
            return string.Join(", ", items.Where(x => x.Length > 0));
        }
        return node.ToJsonString();
    }

    private static JsonObject ReadPackageJson(string extractedDir)
    {
        var jsonPath = Path.Combine(extractedDir, PackageJsonName);
        if (!File.Exists(jsonPath)) throw new InvalidDataException($"Missing {PackageJsonName} inside archive.");
        var doc = JsonNode.Parse(File.ReadAllText(jsonPath)) as JsonObject ?? throw new InvalidDataException($"Invalid {PackageJsonName}.");
        if (doc["format"]?.GetValue<string>() != PackageFormatId)
            throw new InvalidDataException($"Archive is not a {PackageFormatId} package.");
        if ((doc["version"]?.GetValue<int>() ?? 0) > PackageFormatVersion)
            throw new InvalidDataException("This database package was created by a newer version of Skalda.");
        return doc;
    }

    private static string ExtractPackageCellDisplay(JsonObject row, JsonObject srcProp)
    {
        var pid = srcProp["id"]?.GetValue<string>() ?? "";
        var cells = row["cells"] as JsonObject;
        if (cells?[pid] is JsonObject cellObj) return cellObj["display"]?.GetValue<string>() ?? "";
        if (cells?[pid] is JsonArray arr)
            return string.Join(", ", arr.OfType<JsonObject>().Select(f => f["path"]?.GetValue<string>() ?? f["url"]?.GetValue<string>() ?? f["name"]?.GetValue<string>() ?? "").Where(x => x.Length > 0));
        return "";
    }

    private static JsonObject BuildOptionsConfigFromValues(string type, IReadOnlyList<string> distinctOptions)
    {
        string[] palette = ["blue", "green", "orange", "purple", "pink", "yellow", "red", "brown", "gray"];
        if (type == PropertyTypes.Status)
        {
            var cfg = PropertyConfig.Status();
            if (distinctOptions.Count > 0)
            {
                cfg["options"] = PropertyConfig.OptionsArray(distinctOptions.Select(o =>
                    new SelectOption(PropertyConfig.NewOptionId(), o, "default", "to_do")));
            }
            return cfg;
        }
        return PropertyConfig.Options(distinctOptions.Select((o, i) =>
            new SelectOption(PropertyConfig.NewOptionId(), o, palette[i % palette.Length])));
    }

    private static bool TryParseBool(string text, out bool value)
    {
        var t = text.Trim().ToLowerInvariant();
        if (t is "yes" or "true" or "1" or "да" or "✓") { value = true; return true; }
        if (t is "no" or "false" or "0" or "нет" or "✗") { value = false; return true; }
        value = false;
        return false;
    }

    private static bool TryParseFlexibleNumber(string s, out double n)
    {
        if (CsvSchema.TryNumber(s, out n)) return true;
        var clean = s.Trim().TrimEnd('%').TrimStart('$', '€', '£', '¥', '₽').Replace(" ", "");
        if (clean.Count(c => c == ',') == 1 && !clean.Contains('.'))
        {
            var norm = clean.Replace(',', '.');
            if (double.TryParse(norm, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && double.IsFinite(n))
            {
                if (s.Trim().EndsWith('%')) n /= 100;
                return true;
            }
        }
        n = 0;
        return false;
    }

    private static bool TryParseFlexibleDate(string s, out DateTime start, out DateTime? end, out bool hasTime)
    {
        if (CsvSchema.TryDate(s, out start, out end, out hasTime)) return true;
        end = null;
        hasTime = false;
        // Guard against bare integers being parsed as dates
        if (s.All(char.IsDigit) || !s.Any(c => c is '-' or '/' or '.' or 'T' or ':' or ' '))
        {
            start = default;
            return false;
        }
        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out start))
        {
            hasTime = start.TimeOfDay != TimeSpan.Zero;
            return true;
        }
        return false;
    }

    private static void ExtractZipSafely(string zipPath, string targetDir, long maxUnpackedBytes, List<string> warnings)
    {
        Directory.CreateDirectory(targetDir);
        var root = Path.GetFullPath(targetDir) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(zipPath);
        ZipLimits.Check(zip, maxUnpackedBytes);
        long used = 0;
        foreach (var entry in zip.Entries)
        {
            var dest = Path.GetFullPath(Path.Combine(targetDir, entry.FullName));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add($"Skipped unsafe archive entry '{entry.FullName}'.");
                continue;
            }
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(dest);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            used += ZipLimits.ExtractTo(entry, dest, maxUnpackedBytes - used);
        }
    }

    private static string UnwrapSingleFolder(string dir)
    {
        while (Directory.GetFiles(dir).Length == 0 && Directory.GetDirectories(dir) is [var only]) dir = only;
        return dir;
    }

    private static string WriteToZipOrFolder(string outputPath, Action<string> writeTo)
    {
        outputPath = Path.GetFullPath(outputPath);
        var temp = Path.Combine(Path.GetTempPath(), "skalda-db-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            writeTo(temp);
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            var tmpZip = outputPath + $".{Guid.NewGuid():N}.tmp";
            try
            {
                ZipFile.CreateFromDirectory(temp, tmpZip, CompressionLevel.Optimal, includeBaseDirectory: false);
                File.Move(tmpZip, outputPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tmpZip)) try { File.Delete(tmpZip); } catch (IOException) { }
            }
            return outputPath;
        }
        finally
        {
            if (Directory.Exists(temp)) try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
        }
    }

    private static void WriteFileAtomic(string outputPath, string text, Encoding encoding)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        var tmp = outputPath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, text, encoding);
            File.Move(tmp, outputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    private static string WriteCsvString(IEnumerable<IEnumerable<string>> rows) =>
        string.Join("\r\n", rows.Select(r => string.Join(",", r.Select(Csv.Field)))) + "\r\n";

    private static string MakeUniqueName(string desired, HashSet<string> used)
    {
        var candidate = desired;
        for (var n = 2; !used.Add(candidate); n++)
            candidate = $"{desired} ({n})";
        return candidate;
    }
}

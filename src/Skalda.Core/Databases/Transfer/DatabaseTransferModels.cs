namespace Skalda.Core.Databases.Transfer;

public enum DatabaseExportFormat
{
    SkaldaPackage, // .skaldadb.zip
    NotionZip,    // .zip (CSV + Markdown row cards + files)
    Csv,          // .csv (UTF-8 BOM)
    Json,         // .json
    Excel,        // .xlsx (ClosedXML)
}

public enum DatabaseImportFormat
{
    SkaldaPackage,
    NotionZip,
    Csv,
    Json,
    Excel,
}

public sealed record DatabaseExportOptions(
    DatabaseExportFormat Format,
    bool IncludeAttachments = true);

public sealed record DatabaseExportResult(
    string Path,
    string DatabaseId,
    string DatabaseTitle,
    DatabaseExportFormat Format,
    int Rows,
    int Properties,
    int Files);

public sealed record DatabaseImportColumn(
    int SourceIndex,
    string SourceName,
    string TargetName,
    string SuggestedType,
    IReadOnlyList<string> SampleValues,
    IReadOnlyList<string> DetectedOptions,
    string? SourceConfigJson = null);

public sealed record DatabaseImportPreview(
    string SourcePath,
    DatabaseImportFormat Format,
    string SuggestedTitle,
    IReadOnlyList<DatabaseImportColumn> Columns,
    int RowCount,
    int AttachmentsCount,
    IReadOnlyList<string> RiskyAttachmentNames,
    IReadOnlyList<string> Warnings);

public sealed record DatabaseImportColumnMapping(
    int SourceIndex,
    string TargetName,
    string TargetType,
    bool Include = true,
    string? RelationTargetDatabaseId = null);

public sealed record DatabaseImportOptions(
    string DatabaseTitle,
    IReadOnlyList<DatabaseImportColumnMapping> Columns,
    bool IncludeAttachments = true);

public sealed record DatabaseImportResult(
    string DatabaseId,
    string DatabaseTitle,
    int Properties,
    int Rows,
    int Blocks,
    int Files,
    IReadOnlyList<string> Warnings);

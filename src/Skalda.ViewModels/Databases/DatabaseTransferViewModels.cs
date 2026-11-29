using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Skalda.Core.Databases;
using Skalda.Core.Databases.Transfer;
using Skalda.Core.Localization;

namespace Skalda.ViewModels.Databases;

/// <summary>One mappable column row in the database import wizard.</summary>
public sealed partial class ImportColumnMappingRow : ObservableObject
{
    public ImportColumnMappingRow(DatabaseImportColumn source, IReadOnlyList<(string Id, string Title)> availableDatabases)
    {
        SourceIndex = source.SourceIndex;
        SourceName = source.SourceName;
        TargetName = source.TargetName;
        SuggestedType = source.SuggestedType;
        TargetType = MappableTypes.Contains(source.SuggestedType) ? source.SuggestedType : PropertyTypes.Text;
        SamplePreview = source.SampleValues.Count == 0 ? L.T("common.empty") : string.Join(" · ", source.SampleValues);
        AvailableDatabases = availableDatabases;
        if (availableDatabases.Count > 0) RelationTargetDatabaseId = availableDatabases[0].Id;
    }

    public static readonly IReadOnlyList<string> MappableTypes =
    [
        PropertyTypes.Title,
        PropertyTypes.Text,
        PropertyTypes.Number,
        PropertyTypes.Select,
        PropertyTypes.MultiSelect,
        PropertyTypes.Status,
        PropertyTypes.Date,
        PropertyTypes.Checkbox,
        PropertyTypes.Url,
        PropertyTypes.Email,
        PropertyTypes.Phone,
        PropertyTypes.Relation,
        PropertyTypes.Files,
    ];

    public int SourceIndex { get; }
    public string SourceName { get; }
    public string SuggestedType { get; }
    public string SamplePreview { get; }
    public IReadOnlyList<(string Id, string Title)> AvailableDatabases { get; }

    [ObservableProperty] public partial bool Include { get; set; } = true;
    [ObservableProperty] public partial string TargetName { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRelation))] public partial string TargetType { get; set; }
    [ObservableProperty] public partial string? RelationTargetDatabaseId { get; set; }

    public bool IsRelation => TargetType == PropertyTypes.Relation;

    public DatabaseImportColumnMapping ToMapping() =>
        new(SourceIndex, TargetName, TargetType, Include, IsRelation ? RelationTargetDatabaseId : null);
}

/// <summary>View model for the interactive column mapping dialog on database import.</summary>
public sealed partial class DatabaseImportMappingViewModel : ObservableObject
{
    public DatabaseImportMappingViewModel(
        DatabaseImportPreview preview,
        IReadOnlyList<(string Id, string Title)> existingDatabases,
        bool canIncludeAttachments)
    {
        Preview = preview;
        CanIncludeAttachments = canIncludeAttachments;
        DatabaseTitle = preview.SuggestedTitle;
        IncludeAttachments = canIncludeAttachments && preview.AttachmentsCount > 0;
        Columns = [.. preview.Columns.Select(c => new ImportColumnMappingRow(c, existingDatabases))];
    }

    public DatabaseImportPreview Preview { get; }
    public bool CanIncludeAttachments { get; }
    public bool HasAttachments => Preview.AttachmentsCount > 0;
    public bool HasRiskyAttachments => Preview.RiskyAttachmentNames.Count > 0;
    public string RiskyWarningText => HasRiskyAttachments
        ? L.T("dbx.riskyWarning", string.Join(", ", Preview.RiskyAttachmentNames.Take(5)))
        : "";
    public string SummaryText => L.T("dbx.importSummary",
        FormatDisplayName(Preview.Format),
        L.Plural("count.rows", Preview.RowCount),
        L.Plural("count.files", Preview.AttachmentsCount));
    public string AttachmentBlockedHint => L.T("dbx.filesLocalOnlyTip");

    public ObservableCollection<ImportColumnMappingRow> Columns { get; }

    [ObservableProperty] public partial string DatabaseTitle { get; set; }
    [ObservableProperty] public partial bool IncludeAttachments { get; set; }

    partial void OnIncludeAttachmentsChanged(bool value)
    {
        if (value && !CanIncludeAttachments) IncludeAttachments = false;
    }

    public DatabaseImportOptions BuildOptions() =>
        new(DatabaseTitle.Trim(), Columns.Select(c => c.ToMapping()).ToList(), CanIncludeAttachments && IncludeAttachments);

    public static string FormatDisplayName(DatabaseImportFormat f) => f switch
    {
        DatabaseImportFormat.SkaldaPackage => "Skalda DB (.skaldadb.zip)",
        DatabaseImportFormat.NotionZip => "Notion (.zip)",
        DatabaseImportFormat.Csv => "CSV",
        DatabaseImportFormat.Json => "JSON",
        DatabaseImportFormat.Excel => "Excel (.xlsx)",
        _ => f.ToString(),
    };
}

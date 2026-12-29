using System.Collections.ObjectModel;
using Skalda.Core.Localization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.ViewModels.BlockEditor;

public sealed record TocEntry(string Id, string Text, int Level)
{
    public double Indent => (Level - 1) * 16;
}

/// <summary>One cell of a simple table row.</summary>
public sealed partial class TableCellViewModel(BlockViewModel row, int index, string text) : ObservableObject
{
    public BlockViewModel Row { get; } = row;
    public int Index { get; } = index;
    [ObservableProperty] public partial string Text { get; set; } = text;
}

/// <summary>
/// One block occurrence in the editor tree. The view edits <see cref="Content"/>; when the model changes it
/// from outside (undo, shortcuts, merges) <see cref="ContentVersion"/> increments so the view reloads the text.
/// </summary>
public sealed partial class BlockViewModel : ObservableObject
{
    internal BlockViewModel(PageEditorViewModel editor, string id, string type)
    {
        Editor = editor;
        Id = id;
        Type = type;
    }

    public PageEditorViewModel Editor { get; }
    public string Id { get; }
    public ObservableCollection<BlockViewModel> Children { get; } = [];
    public ObservableCollection<TableCellViewModel> Cells { get; } = [];
    public ObservableCollection<TocEntry> Toc { get; } = [];
    public BlockViewModel? Parent { get; internal set; }

    [ObservableProperty] public partial string Type { get; set; }
    [ObservableProperty] public partial RichText Content { get; set; } = RichText.Empty;
    [ObservableProperty] public partial int ContentVersion { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPresence))] public partial string? PresencePeerName { get; set; }
    [ObservableProperty] public partial string? PresenceDeviceName { get; set; }
    [ObservableProperty] public partial string? PresenceLabel { get; set; }
    [ObservableProperty] public partial string? PresenceBackgroundHex { get; set; }
    [ObservableProperty] public partial string? PresenceForegroundHex { get; set; }
    public bool HasPresence => !string.IsNullOrEmpty(PresencePeerName);
    [ObservableProperty] public partial bool Checked { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowChildren), nameof(ToggleGlyph))] public partial bool IsOpen { get; set; }
    [ObservableProperty] public partial string Color { get; set; } = "default";
    [ObservableProperty] public partial string Icon { get; set; } = "💡";
    [ObservableProperty] public partial string Language { get; set; } = "plain";
    [ObservableProperty] public partial string Expression { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUrl))] public partial string Url { get; set; } = "";
    [ObservableProperty] public partial string Caption { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasAsset), nameof(NeedsUpload))] public partial string? AssetPath { get; set; }
    [ObservableProperty] public partial string AssetName { get; set; } = "";
    [ObservableProperty] public partial string Number { get; set; } = "1.";
    [ObservableProperty] public partial string LinkedTitle { get; set; } = "";
    [ObservableProperty] public partial string LinkedIcon { get; set; } = "📄";
    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] public partial bool IsFocused { get; set; }
    [ObservableProperty] public partial int Columns { get; set; } = 2;
    [ObservableProperty] public partial bool IsEmptyText { get; set; } = true;

    /// <summary>Extra room above a heading that follows another block (see <see cref="HeadingSpacing"/>); 0 for everything else.</summary>
    [ObservableProperty] public partial double HeadingGap { get; set; }

    /// <summary>The page a link-to-page block points to (null for other blocks).</summary>
    public string? LinkTarget { get; internal set; }

    /// <summary>Embedded database (inline database block or linked view), else null.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsInlineDatabase), nameof(IsDatabaseLink), nameof(IsLink))]
    public partial Databases.DatabaseViewModel? Database { get; set; }

    public string Text => Content.PlainText;
    public bool HasAsset => AssetPath is not null;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUrl))] public partial bool EditingBookmark { get; set; }
    public bool HasUrl => !EditingBookmark && Url.Length > 0;
    public bool NeedsUpload => AssetPath is null;
    public bool HasChildren => Children.Count > 0;

    // ---- type flags (used with x:Load in the view)
    public bool IsText => BlockCommands.IsTextType(Type);
    public bool IsHeading1 => Type is BlockTypes.Heading1 or BlockTypes.ToggleHeading1;
    public bool IsHeading2 => Type is BlockTypes.Heading2 or BlockTypes.ToggleHeading2;
    public bool IsHeading3 => Type is BlockTypes.Heading3 or BlockTypes.ToggleHeading3;
    public bool IsHeading => IsHeading1 || IsHeading2 || IsHeading3;
    public bool IsBulleted => Type == BlockTypes.Bulleted;
    public bool IsNumbered => Type == BlockTypes.Numbered;
    public bool IsTodo => Type == BlockTypes.Todo;
    public bool IsToggle => BlockCommands.IsToggle(Type);
    public bool IsQuote => Type == BlockTypes.Quote;
    public bool IsCallout => Type == BlockTypes.Callout;
    public bool IsCode => Type == BlockTypes.Code;
    public bool IsDivider => Type == BlockTypes.Divider;
    public bool IsEquation => Type == BlockTypes.Equation;
    public bool IsImage => Type == BlockTypes.Image;
    public bool IsInk => Type is BlockTypes.Ink or BlockTypes.Sketch;
    public bool IsFile => Type == BlockTypes.File;
    public bool IsBookmark => Type == BlockTypes.Bookmark;
    public bool IsPageLink => Type == BlockTypes.Page;
    /// <summary>A full-page database shown as a link (inline databases and linked views are embedded instead).</summary>
    public bool IsDatabaseLink => Type == BlockTypes.Database && Database is null;
    /// <summary>A link to an existing page elsewhere (the page is not a child of this one).</summary>
    public bool IsLinkToPage => Type == BlockTypes.LinkToPage;
    public bool IsLink => IsPageLink || IsDatabaseLink || IsLinkToPage;
    public bool IsInlineDatabase => Database is not null;
    public bool IsToc => Type == BlockTypes.Toc;
    public bool IsTable => Type == BlockTypes.Table;
    public bool IsTableRow => Type == BlockTypes.TableRow;
    public bool IsColumnList => Type == BlockTypes.ColumnList;
    public bool IsColumn => Type == BlockTypes.Column;
    public bool IsSynced => Type is BlockTypes.SyncedSource or BlockTypes.SyncedRef;
    public bool HasMarker => IsBulleted || IsNumbered || IsTodo || IsToggle || IsCallout;

    /// <summary>Nested blocks are shown (indented) unless this is a closed toggle; columns/tables lay them out themselves.</summary>
    public bool ShowChildren => !IsColumnList && !IsTable && (!IsToggle || IsOpen);
    public string ToggleGlyph => IsOpen ? "▾" : "▸";

    public string Placeholder => Type switch
    {
        BlockTypes.Heading1 or BlockTypes.ToggleHeading1 => L.T("ph.heading1"),
        BlockTypes.Heading2 or BlockTypes.ToggleHeading2 => L.T("ph.heading2"),
        BlockTypes.Heading3 or BlockTypes.ToggleHeading3 => L.T("ph.heading3"),
        BlockTypes.Todo => L.T("ph.todo"),
        BlockTypes.Bulleted or BlockTypes.Numbered => L.T("ph.list"),
        BlockTypes.Toggle => L.T("ph.toggle"),
        BlockTypes.Quote => L.T("ph.quote"),
        BlockTypes.Callout => L.T("ph.callout"),
        _ => L.T("ph.default"),
    };

    public double FontSize => Type switch
    {
        BlockTypes.Heading1 or BlockTypes.ToggleHeading1 => 30,
        BlockTypes.Heading2 or BlockTypes.ToggleHeading2 => 24,
        BlockTypes.Heading3 or BlockTypes.ToggleHeading3 => 20,
        _ => 16,
    };

    partial void OnTypeChanged(string value)
    {
        foreach (var name in new[]
        {
            nameof(IsText), nameof(IsHeading1), nameof(IsHeading2), nameof(IsHeading3), nameof(IsHeading), nameof(IsBulleted),
            nameof(IsNumbered), nameof(IsTodo), nameof(IsToggle), nameof(IsQuote), nameof(IsCallout), nameof(IsCode), nameof(IsDivider),
            nameof(IsEquation), nameof(IsImage), nameof(IsInk), nameof(IsFile), nameof(IsBookmark), nameof(IsPageLink), nameof(IsDatabaseLink), nameof(IsLink), nameof(IsLinkToPage),
            nameof(IsToc), nameof(IsTable), nameof(IsTableRow), nameof(IsColumnList), nameof(IsColumn), nameof(IsSynced),
            nameof(HasMarker), nameof(ShowChildren), nameof(Placeholder), nameof(FontSize),
        })
            OnPropertyChanged(name);
    }

    partial void OnContentChanged(RichText value)
    {
        IsEmptyText = value.IsEmpty;
        OnPropertyChanged(nameof(Text));
    }

    /// <summary>Called by the view for user typing (does not bump <see cref="ContentVersion"/>).</summary>
    internal void SetContentFromView(RichText content) => Content = content;

    private bool _resetTypingMarks;

    /// <summary>After an inline shortcut, typing continues without the new mark (read once by the view).</summary>
    public bool ConsumeTypingReset()
    {
        var r = _resetTypingMarks;
        _resetTypingMarks = false;
        return r;
    }

    internal void RequestTypingReset() => _resetTypingMarks = true;

    /// <summary>Content changed by the model; the view must reload the text.</summary>
    internal void SetContentFromModel(RichText content)
    {
        if (content.Equals(Content)) return;
        Content = content;
        ContentVersion++;
    }

    internal void ApplyProps(JsonObject p)
    {
        Checked = p["checked"]?.GetValue<bool>() == true;
        Color = p["color"]?.GetValue<string>() ?? "default";
        Icon = p["icon"]?.GetValue<string>() ?? "💡";
        Language = NormalizeCodeLanguage(p["language"]?.GetValue<string>());
        Expression = p["expression"]?.GetValue<string>() ?? "";
        Url = p["url"]?.GetValue<string>() ?? "";
        Caption = p["caption"]?.GetValue<string>() ?? "";
        Columns = p["columns"]?.GetValue<int>() ?? 2;
    }

    internal static string NormalizeCodeLanguage(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "plain";
        var key = raw.Trim().ToLowerInvariant();
        var mapped = key switch
        {
            "csharp" or "cs" or "c-sharp" => "c#",
            "cpp" or "cxx" or "cc" or "c++" => "c++",
            "js" or "jsx" or "mjs" => "javascript",
            "ts" or "tsx" => "typescript",
            "py" or "py3" => "python",
            "sh" or "shell" or "zsh" => "bash",
            "bat" or "batch" or "dos" => "cmd",
            "ps" or "ps1" or "pwsh" => "powershell",
            "yml" => "yaml",
            "md" => "markdown",
            "kt" or "kts" => "kotlin",
            "rs" => "rust",
            "rb" => "ruby",
            "htm" => "html",
            "text" or "txt" or "plaintext" or "plain text" => "plain",
            _ => key
        };
        return BlockCatalog.CodeLanguages.Contains(mapped) ? mapped : "plain";
    }
}

using Skalda.Core.Databases.Transfer;
using Skalda.Core.Localization;
using Skalda.ViewModels.Databases;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Skalda.UI.WinUI.Views;

/// <summary>Dialog content for choosing database export format and attachment inclusion (blocked on SMB vaults).</summary>
internal sealed partial class DatabaseExportDialogView : UserControl
{
    private static readonly (DatabaseExportFormat Format, string Key)[] Formats =
    [
        (DatabaseExportFormat.SkaldaPackage, "dbx.fmt.skalda"),
        (DatabaseExportFormat.NotionZip, "dbx.fmt.notion"),
        (DatabaseExportFormat.Csv, "dbx.fmt.csv"),
        (DatabaseExportFormat.Json, "dbx.fmt.json"),
        (DatabaseExportFormat.Excel, "dbx.fmt.xlsx"),
    ];

    private readonly TextBlock _desc;
    private readonly ComboBox _formatBox;
    private readonly CheckBox _includeFilesBox;

    public DatabaseExportDialogView(string databaseTitle, bool canIncludeAttachments)
    {
        Width = 440;
        var root = new StackPanel { Spacing = 12 };

        _desc = new TextBlock
        {
            Text = L.T("dbx.exportDesc", databaseTitle),
            TextWrapping = TextWrapping.Wrap,
        };
        root.Children.Add(_desc);

        _formatBox = new ComboBox
        {
            Header = L.T("dbx.format"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 32,
            ItemsSource = Formats.Select(f => L.T(f.Key)).ToList(),
            SelectedIndex = 0,
        };
        AutomationProperties.SetAutomationId(_formatBox, "DbExportFormatCombo");
        AutomationProperties.SetName(_formatBox, L.T("dbx.format"));
        root.Children.Add(_formatBox);

        _includeFilesBox = new CheckBox
        {
            Content = L.T("dbx.includeFiles"),
            IsChecked = canIncludeAttachments,
            IsEnabled = canIncludeAttachments,
            MinHeight = 32,
        };
        AutomationProperties.SetAutomationId(_includeFilesBox, "DbExportIncludeFilesCheck");
        AutomationProperties.SetName(_includeFilesBox, L.T("dbx.includeFiles"));
        if (!canIncludeAttachments)
            ToolTipService.SetToolTip(_includeFilesBox, L.T("dbx.filesLocalOnlyTip"));
        root.Children.Add(_includeFilesBox);

        if (!canIncludeAttachments)
        {
            root.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Informational,
                IsTabStop = false,
                Message = L.T("dbx.filesLocalOnlyTip"),
            });
        }

        Content = root;

        Loaded += (_, _) => ApplyTheme();
        ActualThemeChanged += (_, _) => ApplyTheme();
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        _desc.Foreground = Helpers.Bind.ThemeBrush("TextFillColorSecondaryBrush", ActualTheme == ElementTheme.Dark);
    }

    public DatabaseExportOptions BuildOptions()
    {
        var idx = Math.Clamp(_formatBox.SelectedIndex, 0, Formats.Length - 1);
        return new DatabaseExportOptions(Formats[idx].Format, _includeFilesBox.IsEnabled && _includeFilesBox.IsChecked == true);
    }
}

/// <summary>Interactive column mapping dialog for importing a database from .skaldadb.zip, Notion .zip, CSV, JSON or .xlsx.</summary>
internal sealed partial class DatabaseImportMappingView : UserControl
{
    private readonly DatabaseImportMappingViewModel _vm;
    private readonly List<TextBlock> _secondaryTexts = [];
    private readonly List<Border> _cards = [];

    public DatabaseImportMappingView(DatabaseImportMappingViewModel vm)
    {
        _vm = vm;
        Width = 680;
        var root = new StackPanel { Spacing = 10 };

        var titleBox = new TextBox
        {
            Header = L.T("dbx.databaseName"),
            Text = vm.DatabaseTitle,
            MinHeight = 32,
        };
        AutomationProperties.SetAutomationId(titleBox, "DbImportTitleBox");
        AutomationProperties.SetName(titleBox, L.T("dbx.databaseName"));
        titleBox.TextChanged += (_, _) => vm.DatabaseTitle = titleBox.Text;
        root.Children.Add(titleBox);

        var summary = new TextBlock
        {
            Text = vm.SummaryText,
            TextWrapping = TextWrapping.Wrap,
        };
        _secondaryTexts.Add(summary);
        root.Children.Add(summary);

        if (vm.HasRiskyAttachments)
        {
            root.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Warning,
                IsTabStop = false,
                Message = vm.RiskyWarningText,
            });
        }

        var includeFilesBox = new CheckBox
        {
            Content = L.T("dbx.includeImportFiles"),
            IsChecked = vm.IncludeAttachments,
            IsEnabled = vm.CanIncludeAttachments,
            MinHeight = 32,
        };
        AutomationProperties.SetAutomationId(includeFilesBox, "DbImportIncludeFilesCheck");
        AutomationProperties.SetName(includeFilesBox, L.T("dbx.includeImportFiles"));
        if (!vm.CanIncludeAttachments)
            ToolTipService.SetToolTip(includeFilesBox, vm.AttachmentBlockedHint);
        includeFilesBox.Checked += (_, _) => vm.IncludeAttachments = true;
        includeFilesBox.Unchecked += (_, _) => vm.IncludeAttachments = false;
        root.Children.Add(includeFilesBox);

        if (!vm.CanIncludeAttachments)
        {
            root.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Informational,
                IsTabStop = false,
                Message = vm.AttachmentBlockedHint,
            });
        }

        root.Children.Add(new TextBlock
        {
            Text = L.T("dbx.columnMapping"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            Margin = new Thickness(0, 4, 0, 0),
        });

        var typeChoices = ImportColumnMappingRow.MappableTypes.Select(t => (Id: t, Label: DisplayFormat.TypeLabel(t))).ToList();
        var list = new StackPanel { Spacing = 6 };
        foreach (var col in vm.Columns)
        {
            var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(8, 6, 8, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var includeCheck = new CheckBox { IsChecked = col.Include, MinWidth = 32, MinHeight = 32, Padding = new Thickness(0) };
            AutomationProperties.SetName(includeCheck, col.SourceName);
            includeCheck.Checked += (_, _) => col.Include = true;
            includeCheck.Unchecked += (_, _) => col.Include = false;
            row.Children.Add(includeCheck);

            var nameBox = new TextBox { Text = col.TargetName, MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(nameBox, L.T("dbx.colName", col.SourceName));
            nameBox.TextChanged += (_, _) => col.TargetName = nameBox.Text;
            Grid.SetColumn(nameBox, 1);
            row.Children.Add(nameBox);

            var sample = new TextBlock
            {
                Text = col.SamplePreview,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 12,
            };
            _secondaryTexts.Add(sample);
            ToolTipService.SetToolTip(sample, col.SamplePreview);
            Grid.SetColumn(sample, 2);
            row.Children.Add(sample);

            var typeBox = new ComboBox
            {
                ItemsSource = typeChoices.Select(x => x.Label).ToList(),
                SelectedIndex = Math.Max(0, typeChoices.FindIndex(x => x.Id == col.TargetType)),
                MinHeight = 32,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(typeBox, L.T("dbx.colType", col.SourceName));
            Grid.SetColumn(typeBox, 3);
            row.Children.Add(typeBox);

            ComboBox? relBox = null;
            if (col.AvailableDatabases.Count > 0)
            {
                relBox = new ComboBox
                {
                    ItemsSource = col.AvailableDatabases.Select(d => d.Title).ToList(),
                    SelectedIndex = 0,
                    MinHeight = 32,
                    MinWidth = 120,
                    Visibility = col.IsRelation ? Visibility.Visible : Visibility.Collapsed,
                };
                AutomationProperties.SetName(relBox, L.T("db.relatedDatabase"));
                relBox.SelectionChanged += (_, _) =>
                {
                    if (relBox.SelectedIndex >= 0 && relBox.SelectedIndex < col.AvailableDatabases.Count)
                        col.RelationTargetDatabaseId = col.AvailableDatabases[relBox.SelectedIndex].Id;
                };
                Grid.SetColumn(relBox, 4);
                row.Children.Add(relBox);
            }

            typeBox.SelectionChanged += (_, _) =>
            {
                if (typeBox.SelectedIndex >= 0 && typeBox.SelectedIndex < typeChoices.Count)
                {
                    col.TargetType = typeChoices[typeBox.SelectedIndex].Id;
                    if (relBox is not null)
                        relBox.Visibility = col.IsRelation ? Visibility.Visible : Visibility.Collapsed;
                }
            };

            var card = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Child = row,
            };
            _cards.Add(card);
            list.Children.Add(card);
        }

        root.Children.Add(new ScrollViewer
        {
            Content = list,
            MaxHeight = 340,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            Padding = new Thickness(0, 0, 8, 0),
        });

        Content = root;

        Loaded += (_, _) => ApplyTheme();
        ActualThemeChanged += (_, _) => ApplyTheme();
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        var cardBg = Helpers.Bind.ThemeBrush("CardBackgroundFillColorDefaultBrush", dark);
        var cardStroke = Helpers.Bind.ThemeBrush("CardStrokeColorDefaultBrush", dark);
        var secondary = Helpers.Bind.ThemeBrush("TextFillColorSecondaryBrush", dark);
        foreach (var c in _cards)
        {
            c.Background = cardBg;
            c.BorderBrush = cardStroke;
        }
        foreach (var t in _secondaryTexts)
            t.Foreground = secondary;
    }
}

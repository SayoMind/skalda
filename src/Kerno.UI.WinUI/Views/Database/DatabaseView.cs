using System.ComponentModel;
using System.Globalization;
using Kerno.Core.Databases;
using Kerno.ViewModels.Databases;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Kerno.UI.WinUI.Views.Database;

/// <summary>
/// A database with its view tabs, toolbar (search, filter, sort, group, properties, new) and the body for the
/// selected view type: table, board, gallery, list, calendar or timeline. Built in code because columns,
/// groups and cards depend on the data; rebuilt whenever <see cref="DatabaseViewModel.Version"/> changes.
/// </summary>
public sealed partial class DatabaseView : UserControl
{
    public static readonly DependencyProperty DatabaseProperty = DependencyProperty.Register(
        nameof(Database), typeof(object), typeof(DatabaseView), new PropertyMetadata(null, (d, e) => ((DatabaseView)d).OnDatabaseChanged(e.OldValue as DatabaseViewModel)));

    private const string RowDragPrefix = "kerno-row:";
    private readonly StackPanel _root = new() { Spacing = 6 };
    private bool _rebuildQueued;

    public DatabaseView()
    {
        Content = _root;
        AutomationProperties.SetAutomationId(this, "DatabaseView");
    }

    public DatabaseViewModel? Database
    {
        get => GetValue(DatabaseProperty) as DatabaseViewModel;
        set => SetValue(DatabaseProperty, value);
    }

    /// <summary>Inline databases show an editable title above the tabs.</summary>
    public bool ShowTitle { get; set; }

    private DatabaseViewModel Vm => Database!;
    private bool ReadOnly => Vm.IsReadOnly;

    private void OnDatabaseChanged(DatabaseViewModel? old)
    {
        if (old is not null) old.PropertyChanged -= Vm_PropertyChanged;
        if (Database is not null) Database.PropertyChanged += Vm_PropertyChanged;
        Rebuild();
    }

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DatabaseViewModel.Version) || _rebuildQueued) return;
        _rebuildQueued = true;
        DispatcherQueue.TryEnqueue(() => { _rebuildQueued = false; Rebuild(); });
    }

    // ================================================================== layout

    private void Rebuild()
    {
        _root.Children.Clear();
        if (Database is null) return;
        if (!Vm.IsAvailable)
        {
            _root.Children.Add(DbUi.Text("This database is in the trash or was deleted.", 14, DbUi.Secondary));
            return;
        }
        if (ShowTitle) _root.Children.Add(TitleBox());
        _root.Children.Add(Header());
        _root.Children.Add(FilterBar());
        _root.Children.Add(Vm.ViewType switch
        {
            ViewTypes.Board => Board(),
            ViewTypes.Gallery => Gallery(),
            ViewTypes.List => ListBody(),
            ViewTypes.Calendar => Calendar(),
            ViewTypes.Timeline => Timeline(),
            _ => Table(),
        });
    }

    private UIElement TitleBox()
    {
        var box = new TextBox
        {
            Text = Vm.Title, PlaceholderText = "Untitled", FontSize = 20, FontWeight = FontWeights.Bold, BorderThickness = new Thickness(0),
            Background = DbUi.Transparent, Padding = new Thickness(0, 4, 0, 4), IsReadOnly = ReadOnly,
        };
        AutomationProperties.SetAutomationId(box, "DatabaseTitle");
        foreach (var key in new[] { "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            box.Resources[key] = DbUi.Transparent;
        box.LostFocus += (_, _) => Vm.SetTitle(box.Text);
        box.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Vm.SetTitle(box.Text); } };
        return box;
    }

    private UIElement Header()
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.BorderBrush = DbUi.Divider;
        grid.BorderThickness = new Thickness(0, 0, 0, 1);

        // view tabs
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var v in Vm.Views)
        {
            var selected = v.Id == Vm.SelectedView?.Id;
            var content = DbUi.Row(6, DbUi.Glyph(v.Glyph), DbUi.Text(v.Name, 14, selected ? null : DbUi.Secondary, selected));
            var b = DbUi.Button(content, (_, _) => Vm.SelectedView = v, v.Name);
            AutomationProperties.SetAutomationId(b, "ViewTab");
            if (selected) { b.BorderThickness = new Thickness(0, 0, 0, 2); b.BorderBrush = DbUi.Res("TextFillColorPrimaryBrush"); }
            b.ContextFlyout = ViewMenu(v);
            tabs.Children.Add(b);
        }
        if (!ReadOnly)
        {
            var add = DbUi.Button(DbUi.Glyph(""), (_, _) => { }, "Add view", "AddViewButton");
            var menu = new MenuFlyout();
            foreach (var (type, label) in new[] { (ViewTypes.Table, "Table"), (ViewTypes.Board, "Board"), (ViewTypes.Gallery, "Gallery"), (ViewTypes.List, "List"), (ViewTypes.Calendar, "Calendar"), (ViewTypes.Timeline, "Timeline") })
                menu.Items.Add(DbUi.Item(label, () => Vm.AddView(type), new ViewTab("", "", type).Glyph));
            add.Flyout = menu;
            tabs.Children.Add(add);
        }
        grid.Children.Add(new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollMode = ScrollMode.Auto, VerticalScrollMode = ScrollMode.Disabled });

        // toolbar
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var search = new TextBox { Text = Vm.Search, PlaceholderText = "Search", Width = 150, Padding = new Thickness(8, 3, 8, 3), MinHeight = 28, Name = "DbSearchBox" };
        AutomationProperties.SetAutomationId(search, "DatabaseSearch");
        search.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Vm.Search = search.Text; } };
        search.LostFocus += (_, _) => { if (search.Text != Vm.Search) Vm.Search = search.Text; };
        tools.Children.Add(search);
        tools.Children.Add(ToolButton("", "Filter", FilterMenu(), Vm.HasActiveFilter, "FilterButton"));
        tools.Children.Add(ToolButton("", "Sort", SortMenu(), Vm.Sorts.Count > 0, "SortButton"));
        if (Vm.ViewType is ViewTypes.Table or ViewTypes.Board or ViewTypes.List or ViewTypes.Gallery)
            tools.Children.Add(ToolButton("", "Group", GroupMenu(), Vm.Group is not null, "GroupButton"));
        tools.Children.Add(ToolButton("", "Properties", PropertiesMenu(), false, "PropertiesButton"));
        if (!ReadOnly)
        {
            var newRow = new Button { Content = "New", Style = (Style)Application.Current.Resources["AccentButtonStyle"], Padding = new Thickness(12, 3, 12, 3) };
            AutomationProperties.SetAutomationId(newRow, "NewRowButton");
            newRow.Click += (_, _) => NewRow();
            tools.Children.Add(newRow);
        }
        Grid.SetColumn(tools, 1);
        grid.Children.Add(tools);
        return grid;
    }

    private Button ToolButton(string glyph, string name, FlyoutBase menu, bool active, string id)
    {
        var b = DbUi.Button(DbUi.Row(4, DbUi.Glyph(glyph), DbUi.Text(name, 13, active ? DbUi.Res("AccentTextFillColorPrimaryBrush") : DbUi.Secondary)), (_, _) => { }, name, id);
        b.Flyout = menu;
        return b;
    }

    private void NewRow()
    {
        var id = Vm.ViewType == ViewTypes.Calendar ? Vm.AddRow(date: DateTime.Today) : Vm.AddRow();
        if (id is not null && Vm.ViewType is not ViewTypes.Table) Vm.OpenRow(id);
    }

    private MenuFlyout ViewMenu(ViewTab v)
    {
        var menu = new MenuFlyout();
        if (ReadOnly) return menu;
        menu.Items.Add(DbUi.Item("Rename…", async () =>
        {
            var name = await Vm.Dialogs.PromptAsync("Rename view", v.Name);
            if (name is not null) Vm.RenameView(v.Id, name);
        }, ""));
        var layout = DbUi.Sub("Layout", "");
        foreach (var type in new[] { ViewTypes.Table, ViewTypes.Board, ViewTypes.Gallery, ViewTypes.List, ViewTypes.Calendar, ViewTypes.Timeline })
            layout.Items.Add(DbUi.Item(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(type), () => { Vm.SelectedView = v; Vm.ChangeViewType(type); }));
        menu.Items.Add(layout);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(DbUi.Item("Delete view", () => Vm.DeleteView(v.Id), ""));
        return menu;
    }

    // ================================================================== toolbar menus

    private Flyout FilterMenu()
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var panel = new StackPanel { Spacing = 8, MinWidth = 420 };
        flyout.Content = panel;
        if (Vm.IsFilterAdvanced)
        {
            panel.Children.Add(DbUi.Text("This view uses an advanced (nested) filter.", 13, DbUi.Secondary));
            panel.Children.Add(DbUi.Button("Clear filter", (_, _) => { flyout.Hide(); Vm.ClearFilter(); }, subtle: false));
            return flyout;
        }
        var props = Vm.AllProperties;
        for (var i = 0; i < Vm.FilterRules.Count; i++)
        {
            var index = i;
            var rule = Vm.FilterRules[i];
            var prop = props.FirstOrDefault(p => p.Id == rule.PropertyId);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var propBox = new ComboBox { ItemsSource = props.Select(p => p.Name).ToList(), SelectedIndex = prop is null ? -1 : props.ToList().IndexOf(prop), MinWidth = 120 };
            var ops = DatabaseViewModel.OperatorsFor(prop?.Type ?? PropertyTypes.Text);
            var opBox = new ComboBox { ItemsSource = ops.Select(o => o.Label).ToList(), SelectedIndex = Math.Max(0, ops.ToList().FindIndex(o => o.Op == rule.Op)), MinWidth = 110 };
            var value = new TextBox { Text = rule.Value, MinWidth = 120, PlaceholderText = "Value", Visibility = DatabaseViewModel.OperatorNeedsValue(rule.Op) ? Visibility.Visible : Visibility.Collapsed };
            AutomationProperties.SetAutomationId(value, "FilterValue");
            if (prop?.Type == PropertyTypes.Checkbox) value.PlaceholderText = "true / false";
            if (prop?.Type is PropertyTypes.Date or PropertyTypes.CreatedTime or PropertyTypes.LastEditedTime) value.PlaceholderText = "today, 2027-01-31, past_week…";
            void Save() => Vm.UpdateFilter(index, new FilterRule(props[Math.Max(0, propBox.SelectedIndex)].Id, ops[Math.Max(0, opBox.SelectedIndex)].Op, value.Text));
            propBox.SelectionChanged += (_, _) => { if (props[propBox.SelectedIndex].Id != rule.PropertyId) Save(); };
            opBox.SelectionChanged += (_, _) => { if (ops[opBox.SelectedIndex].Op != rule.Op) Save(); };
            value.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Save(); } };
            value.LostFocus += (_, _) => { if (value.Text != rule.Value) Save(); };
            row.Children.Add(DbUi.Text(i == 0 ? "Where" : Vm.FilterMatchAny ? "Or" : "And", 13, DbUi.Secondary));
            row.Children.Add(propBox);
            row.Children.Add(opBox);
            row.Children.Add(value);
            row.Children.Add(DbUi.Button(DbUi.Glyph(""), (_, _) => Vm.RemoveFilter(index), "Remove filter"));
            panel.Children.Add(row);
        }
        if (Vm.FilterRules.Count > 1)
        {
            var any = new ToggleSwitch { Header = "Match any condition (or)", IsOn = Vm.FilterMatchAny };
            any.Toggled += (_, _) => Vm.SetFilterMatchAny(any.IsOn);
            panel.Children.Add(any);
        }
        var add = DbUi.Button(DbUi.Row(6, DbUi.Glyph(""), DbUi.Text("Add a filter", 13)), (_, _) => { }, "Add a filter", "AddFilterButton");
        var addMenu = new MenuFlyout();
        foreach (var p in props) addMenu.Items.Add(DbUi.Item(p.Name, () => Vm.AddFilter(p.Id), DisplayFormat.TypeGlyph(p.Type)));
        add.Flyout = addMenu;
        panel.Children.Add(add);
        return flyout;
    }

    private MenuFlyout SortMenu()
    {
        var menu = new MenuFlyout();
        for (var i = 0; i < Vm.Sorts.Count; i++)
        {
            var index = i;
            var s = Vm.Sorts[i];
            var name = Vm.AllProperties.FirstOrDefault(p => p.Id == s.Property)?.Name ?? "?";
            var desc = s.Direction == SortSpec.Descending;
            var sub = DbUi.Sub($"{name} {(desc ? "↓" : "↑")}", "");
            sub.Items.Add(DbUi.Item("Ascending", () => Vm.SetSort(index, s.Property, false)));
            sub.Items.Add(DbUi.Item("Descending", () => Vm.SetSort(index, s.Property, true)));
            sub.Items.Add(DbUi.Item("Remove", () => Vm.RemoveSort(index), ""));
            menu.Items.Add(sub);
        }
        if (Vm.Sorts.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        var add = DbUi.Sub("Add a sort", "");
        foreach (var p in Vm.AllProperties)
        {
            add.Items.Add(DbUi.Item(p.Name + " ↑", () => Vm.AddSort(p.Id)));
            add.Items.Add(DbUi.Item(p.Name + " ↓", () => Vm.AddSort(p.Id, true)));
        }
        menu.Items.Add(add);
        if (Vm.Sorts.Count > 0) menu.Items.Add(DbUi.Item("Clear sorts", Vm.ClearSorts, ""));
        return menu;
    }

    private MenuFlyout GroupMenu()
    {
        var menu = new MenuFlyout();
        menu.Items.Add(DbUi.Toggle("None", Vm.Group is null, _ => Vm.SetGroupBy(null)));
        foreach (var p in Vm.AllProperties.Where(p => p.Type is not (PropertyTypes.Title or PropertyTypes.Files)))
            menu.Items.Add(DbUi.Toggle(p.Name, Vm.Group?.Property == p.Id, _ => Vm.SetGroupBy(p.Id)));
        if (Vm.Group is not null)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(DbUi.Toggle("Hide empty groups", Vm.Group.HideEmpty, on => Vm.SetHideEmptyGroups(on)));
            if (Vm.AllProperties.FirstOrDefault(p => p.Id == Vm.Group.Property)?.Type is PropertyTypes.Date or PropertyTypes.CreatedTime or PropertyTypes.LastEditedTime)
            {
                var g = DbUi.Sub("Date grouping");
                foreach (var gran in new[] { "day", "week", "month", "year" }) g.Items.Add(DbUi.Item(gran, () => Vm.SetGroupGranularity(gran)));
                menu.Items.Add(g);
            }
        }
        return menu;
    }

    private MenuFlyout PropertiesMenu()
    {
        var menu = new MenuFlyout();
        foreach (var (p, visible) in Vm.PropertyLayout())
        {
            if (p.Type == PropertyTypes.Title && Vm.ViewType == ViewTypes.Table) continue;
            menu.Items.Add(DbUi.Toggle(p.Name, visible, on => Vm.SetPropertyVisible(p.Id, on)));
        }
        if (Vm.ViewType is ViewTypes.Calendar or ViewTypes.Timeline)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            var dates = Vm.AllProperties.Where(p => p.Type is PropertyTypes.Date or PropertyTypes.CreatedTime or PropertyTypes.LastEditedTime).ToList();
            var show = DbUi.Sub(Vm.ViewType == ViewTypes.Timeline ? "Start date by" : "Show calendar by", "");
            foreach (var d in dates) show.Items.Add(DbUi.Toggle(d.Name, Vm.DateProperty == d.Id, _ => Vm.SetDateProperty(d.Id)));
            menu.Items.Add(show);
            if (Vm.ViewType == ViewTypes.Timeline)
            {
                var end = DbUi.Sub("End date by");
                end.Items.Add(DbUi.Toggle("Same as start", Vm.EndDateProperty is null, _ => Vm.SetEndDateProperty(null)));
                foreach (var d in dates) end.Items.Add(DbUi.Toggle(d.Name, Vm.EndDateProperty == d.Id, _ => Vm.SetEndDateProperty(d.Id)));
                menu.Items.Add(end);
            }
        }
        if (Vm.ViewType == ViewTypes.Gallery)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            var preview = DbUi.Sub("Card preview", "");
            preview.Items.Add(DbUi.Toggle("None", Vm.CardPreview == "none", _ => Vm.SetCardPreview("none")));
            preview.Items.Add(DbUi.Toggle("Page cover", Vm.CardPreview == "page_cover", _ => Vm.SetCardPreview("page_cover")));
            foreach (var f in Vm.AllProperties.Where(p => p.Type == PropertyTypes.Files))
                preview.Items.Add(DbUi.Toggle(f.Name, Vm.CardPreview == f.Id, _ => Vm.SetCardPreview(f.Id)));
            menu.Items.Add(preview);
            var size = DbUi.Sub("Card size");
            foreach (var s in new[] { "small", "medium", "large" }) size.Items.Add(DbUi.Toggle(s, Vm.CardSize == s, _ => Vm.SetCardSize(s)));
            menu.Items.Add(size);
        }
        if (!ReadOnly)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(AddPropertyMenu());
        }
        return menu;
    }

    private MenuFlyoutSubItem AddPropertyMenu()
    {
        var add = DbUi.Sub("New property", "");
        AddPropertyItems(add.Items);
        return add;
    }

    private void AddPropertyItems(IList<MenuFlyoutItemBase> items)
    {
        foreach (var t in DisplayFormat.AddableTypes)
        {
            if (t == PropertyTypes.Relation)
            {
                var rel = DbUi.Sub(DisplayFormat.TypeLabel(t), DisplayFormat.TypeGlyph(t));
                foreach (var (id, title) in Vm.OtherDatabases())
                    rel.Items.Add(DbUi.Item(title + (id == Vm.DatabaseId ? " (this database)" : ""), () => Vm.AddRelation(id, twoWay: id != Vm.DatabaseId)));
                items.Add(rel);
                continue;
            }
            items.Add(DbUi.Item(DisplayFormat.TypeLabel(t), () => Vm.AddProperty(t), DisplayFormat.TypeGlyph(t)));
        }
    }

    /// <summary>The column header menu: rename, type, format, formula, sort, filter, hide, delete.</summary>
    private MenuFlyout PropertyMenu(DbProperty p)
    {
        var menu = new MenuFlyout();
        if (!ReadOnly)
        {
            menu.Items.Add(DbUi.Item("Rename…", async () =>
            {
                var name = await Vm.Dialogs.PromptAsync("Rename property", p.Name);
                if (name is not null) Vm.RenameProperty(p.Id, name);
            }, ""));
            if (p.Type != PropertyTypes.Title)
            {
                var type = DbUi.Sub("Type: " + DisplayFormat.TypeLabel(p.Type), DisplayFormat.TypeGlyph(p.Type));
                foreach (var t in DisplayFormat.AddableTypes.Where(t => t != PropertyTypes.Rollup))
                    type.Items.Add(DbUi.Toggle(DisplayFormat.TypeLabel(t), t == p.Type, _ => Vm.ChangePropertyType(p.Id, t)));
                menu.Items.Add(type);
            }
            if (p.Type == PropertyTypes.Number)
            {
                var fmt = DbUi.Sub("Number format", "");
                foreach (var (id, label) in DisplayFormat.NumberFormats) fmt.Items.Add(DbUi.Toggle(label, p.NumberFormat == id, _ => Vm.SetNumberFormat(p.Id, id)));
                menu.Items.Add(fmt);
            }
            if (p.Type == PropertyTypes.Formula)
                menu.Items.Add(DbUi.Item("Edit formula…", async () =>
                {
                    var expr = await Vm.Dialogs.PromptAsync("Formula", p.FormulaExpression ?? "");
                    if (expr is not null) Vm.SetFormula(p.Id, expr);
                }, ""));
            if (p.Type == PropertyTypes.Rollup) menu.Items.Add(RollupMenu(p));
            if (p.Type == PropertyTypes.Relation)
            {
                var target = DbUi.Sub("Related database", "");
                foreach (var (id, title) in Vm.OtherDatabases())
                    target.Items.Add(DbUi.Toggle(title, p.Relation?.DatabaseId == id, _ => Vm.SetRelationTarget(p.Id, id)));
                menu.Items.Add(target);
            }
            if (p.Type is PropertyTypes.Select or PropertyTypes.MultiSelect or PropertyTypes.Status && p.Options.Count > 0)
            {
                var opts = DbUi.Sub("Options");
                foreach (var o in p.Options) opts.Items.Add(DbUi.Item("Delete \"" + o.Name + "\"", () => Vm.RemoveOption(p.Id, o.Id), ""));
                menu.Items.Add(opts);
            }
            menu.Items.Add(new MenuFlyoutSeparator());
        }
        menu.Items.Add(DbUi.Item("Sort ascending", () => Vm.AddSort(p.Id), ""));
        menu.Items.Add(DbUi.Item("Sort descending", () => Vm.AddSort(p.Id, true), ""));
        menu.Items.Add(DbUi.Item("Filter", () => Vm.AddFilter(p.Id), ""));
        if (p.Type != PropertyTypes.Title)
        {
            menu.Items.Add(DbUi.Item("Hide in view", () => Vm.SetPropertyVisible(p.Id, false), ""));
            if (!ReadOnly) menu.Items.Add(DbUi.Item("Delete property", () => _ = Vm.DeletePropertyAsync(p.Id), ""));
        }
        return menu;
    }

    private MenuFlyoutSubItem RollupMenu(DbProperty p)
    {
        var sub = DbUi.Sub("Rollup", "");
        var cfg = p.Rollup;
        foreach (var rel in Vm.AllProperties.Where(x => x.Type == PropertyTypes.Relation && x.Relation is not null))
        {
            var relSub = DbUi.Sub("Via " + rel.Name);
            var targetProps = Vm.AllProperties.Count == 0 ? [] : new DatabaseViewModelProbe(rel.Relation!.DatabaseId).Properties(Vm);
            foreach (var tp in targetProps)
            {
                var propSub = DbUi.Sub(tp.Name);
                foreach (var (fn, label) in DatabaseViewModel.CalculationsFor(tp.Type).Prepend((Aggregates.ShowOriginal, "Show original")))
                    propSub.Items.Add(DbUi.Toggle(label, cfg?.RelationPropertyId == rel.Id && cfg.TargetPropertyId == tp.Id && cfg.Function == fn,
                        _ => Vm.SetRollup(p.Id, rel.Id, tp.Id, fn)));
                relSub.Items.Add(propSub);
            }
            sub.Items.Add(relSub);
        }
        return sub;
    }

    /// <summary>Reads another database's properties through the same view model's service.</summary>
    private sealed class DatabaseViewModelProbe(string databaseId)
    {
        public IReadOnlyList<DbProperty> Properties(DatabaseViewModel vm) => vm.PropertiesOf(databaseId);
    }

    private UIElement FilterBar()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (Vm.Sorts.Count > 0)
            panel.Children.Add(DbUi.Chip("Sorted by " + string.Join(", ", Vm.Sorts.Select(s => Vm.AllProperties.FirstOrDefault(p => p.Id == s.Property)?.Name)), "blue"));
        foreach (var r in Vm.FilterRules)
        {
            var name = Vm.AllProperties.FirstOrDefault(p => p.Id == r.PropertyId)?.Name ?? "?";
            panel.Children.Add(DbUi.Chip($"{name} {DatabaseViewModel.OperatorLabel(r.Op)} {r.Value}".Trim(), "purple"));
        }
        if (Vm.IsFilterAdvanced) panel.Children.Add(DbUi.Chip("Advanced filter", "purple"));
        panel.Visibility = panel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        return panel;
    }

    // ================================================================== table

    private UIElement Table()
    {
        var outer = new StackPanel { Spacing = 0 };
        var columns = Vm.Columns;
        if (Vm.HasGroups)
        {
            foreach (var g in Vm.Groups)
            {
                outer.Children.Add(GroupHeader(g));
                outer.Children.Add(TableGrid(columns, g.Rows, g.Calcs, g.Key));
            }
        }
        else
        {
            outer.Children.Add(TableGrid(columns, Vm.Rows, Vm.Columns.ToDictionary(c => c.Id, c => c.CalcText), null));
        }
        return new ScrollViewer
        {
            Content = outer, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollMode = ScrollMode.Disabled,
        };
    }

    /// <summary>"Load more" under a list of rows that is cut at <see cref="DatabaseViewModel.RowLimit"/>.</summary>
    private Button LoadMoreButton(int hidden)
    {
        var next = Math.Min(hidden, DatabaseViewModel.RowPageSize);
        var b = DbUi.Button(DbUi.Row(6, DbUi.Glyph("оќ‹"), DbUi.Text($"Load {next} more ({hidden.ToString("N0", CultureInfo.InvariantCulture)} not shown)", 13, DbUi.Secondary)),
            (_, _) => Vm.LoadMoreRows(), "Load more rows", "LoadMoreRows");
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Left;
        return b;
    }

    private UIElement GroupHeader(GroupViewModel g) => new Border
    {
        Margin = new Thickness(0, 12, 0, 4),
        Child = DbUi.Row(8, DbUi.Chip(g.Label.Length == 0 ? "No value" : g.Label, g.Color, 13), DbUi.Text(g.Count.ToString(CultureInfo.InvariantCulture), 13, DbUi.Tertiary)),
    };

    private UIElement TableGrid(IReadOnlyList<ColumnViewModel> columns, IReadOnlyList<RowViewModel> allRows, IReadOnlyDictionary<string, string> calcs, string? groupKey)
    {
        var rows = Vm.Visible(allRows);
        var hidden = Vm.HiddenCount(allRows);
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(grid, "DatabaseTable");
        foreach (var c in columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });

        // header
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            var head = DbUi.Button(DbUi.Row(6, DbUi.Glyph(col.Glyph), DbUi.Text(col.Name, 13, DbUi.Secondary)), (_, _) => { }, col.Name);
            AutomationProperties.SetAutomationId(head, "ColumnHeader");
            head.HorizontalAlignment = HorizontalAlignment.Stretch;
            head.HorizontalContentAlignment = HorizontalAlignment.Left;
            head.Flyout = PropertyMenu(col.Property);
            Place(grid, Cell(head, true), 0, i);
        }
        if (!ReadOnly)
        {
            var add = DbUi.Button(DbUi.Glyph(""), (_, _) => { }, "Add a property", "AddPropertyButton");
            var fl = new MenuFlyout();
            AddPropertyItems(fl.Items);
            add.Flyout = fl;
            Place(grid, Cell(add, true), 0, columns.Count);
        }

        // rows
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var i = 0; i < columns.Count; i++)
            {
                var col = columns[i];
                UIElement content = new CellView(row.Cell(col.Id), Vm.Cells, Vm.Dialogs, ReadOnly);
                if (col.IsTitle) content = TitleCell(row, content);
                Place(grid, Cell(content, false), r + 1, i);
            }
            var rowMenuButton = DbUi.Button(DbUi.Glyph(""), (_, _) => { }, "Row options");
            rowMenuButton.Flyout = RowMenu(row);
            Place(grid, Cell(rowMenuButton, false), r + 1, columns.Count);
        }

        // footer: load more, new row + calculations
        var footer = rows.Count + 1;
        if (hidden > 0)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var more = LoadMoreButton(hidden);
            Place(grid, more, footer, 0);
            Grid.SetColumnSpan(more, Math.Max(1, columns.Count));
            footer++;
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (!ReadOnly)
        {
            var newRow = DbUi.Button(DbUi.Row(6, DbUi.Glyph(""), DbUi.Text("New", 13, DbUi.Secondary)), (_, _) => Vm.AddRow(groupKey), "New row", "TableNewRow");
            newRow.HorizontalAlignment = HorizontalAlignment.Stretch;
            newRow.HorizontalContentAlignment = HorizontalAlignment.Left;
            Place(grid, newRow, footer, 0);
            Grid.SetColumnSpan(newRow, Math.Max(1, columns.Count));
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            var text = calcs.GetValueOrDefault(col.Id) ?? "";
            var label = col.CalcFunction.Length == 0 ? "" : CalcLabel(col);
            var b = DbUi.Button(DbUi.Text(text.Length == 0 && label.Length == 0 ? "Calculate" : $"{label} {text}".Trim(), 12, DbUi.Tertiary), (_, _) => { }, "Calculate " + col.Name);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Right;
            b.Opacity = text.Length == 0 ? 0.6 : 1;
            var menu = new MenuFlyout();
            menu.Items.Add(DbUi.Toggle("None", col.CalcFunction.Length == 0, _ => Vm.SetCalculation(col.Id, null)));
            foreach (var (fn, name) in DatabaseViewModel.CalculationsFor(col.Property.Type))
                menu.Items.Add(DbUi.Toggle(name, col.CalcFunction == fn, _ => Vm.SetCalculation(col.Id, fn)));
            b.Flyout = menu;
            Place(grid, b, footer + 1, i);
        }
        return grid;
    }

    private static string CalcLabel(ColumnViewModel col) =>
        DatabaseViewModel.CalculationsFor(col.Property.Type).FirstOrDefault(c => c.Id == col.CalcFunction).Label ?? "";

    private UIElement TitleCell(RowViewModel row, UIElement editor)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = DbUi.Text(row.Icon ?? "📄", 13);
        icon.Margin = new Thickness(6, 0, 0, 0);
        g.Children.Add(icon);
        Grid.SetColumn((FrameworkElement)editor, 1);
        g.Children.Add(editor);
        var open = DbUi.Button(DbUi.Text("Open", 12, DbUi.Secondary), (_, _) => Vm.OpenRow(row.PageId), "Open " + row.Title, "OpenRowButton");
        Grid.SetColumn(open, 2);
        g.Children.Add(open);
        return g;
    }

    private MenuFlyout RowMenu(RowViewModel row)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(DbUi.Item("Open", () => Vm.OpenRow(row.PageId), ""));
        if (!ReadOnly)
        {
            if (Vm.Sorts.Count == 0)
            {
                var idx = Vm.Rows.ToList().FindIndex(r => r.PageId == row.PageId);
                if (idx > 0) menu.Items.Add(DbUi.Item("Move up", () => Vm.MoveRow(row.PageId, Vm.Rows[idx - 1].PageId), ""));
                if (idx >= 0 && idx < Vm.Rows.Count - 1)
                    menu.Items.Add(DbUi.Item("Move down", () => Vm.MoveRow(row.PageId, idx + 2 < Vm.Rows.Count ? Vm.Rows[idx + 2].PageId : null), ""));
            }
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(DbUi.Item("Delete", () => Vm.DeleteRows([row.PageId]), ""));
        }
        return menu;
    }

    private static Border Cell(UIElement content, bool header) => new()
    {
        BorderBrush = DbUi.Divider,
        BorderThickness = new Thickness(0, header ? 1 : 0, 1, 1),
        Child = content,
        MinHeight = 34,
    };

    private static void Place(Grid grid, FrameworkElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    // ================================================================== board

    private UIElement Board()
    {
        var lanes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        AutomationProperties.SetAutomationId(lanes, "DatabaseBoard");
        IReadOnlyList<GroupViewModel> groups = Vm.HasGroups ? Vm.Groups : [new GroupViewModel("", "All", "default", Vm.Rows, new Dictionary<string, string>())];
        if (!Vm.HasGroups && Vm.Group is null)
            lanes.Children.Add(DbUi.Text("Group the board by a select or status property (Group ▸).", 13, DbUi.Secondary));
        foreach (var g in groups)
        {
            var lane = new StackPanel { Width = 260, Spacing = 6, Padding = new Thickness(6), Background = DbUi.Res("LayerOnAcrylicFillColorDefaultBrush") };
            AutomationProperties.SetName(lane, g.Label.Length == 0 ? "No value" : g.Label);
            lane.Children.Add(DbUi.Row(8, DbUi.Chip(g.Label.Length == 0 ? "No value" : g.Label, g.Color, 13), DbUi.Text(g.Count.ToString(CultureInfo.InvariantCulture), 13, DbUi.Tertiary)));
            foreach (var row in Vm.Visible(g.Rows)) lane.Children.Add(CardFor(row, g.Key, 260 - 12, showCover: false));
            if (Vm.HiddenCount(g.Rows) is > 0 and var laneHidden) lane.Children.Add(LoadMoreButton(laneHidden));
            if (!ReadOnly)
            {
                var add = DbUi.Button(DbUi.Row(6, DbUi.Glyph(""), DbUi.Text("New", 13, DbUi.Secondary)), (_, _) => Vm.AddRow(Vm.HasGroups ? g.Key : null), "New in " + g.Label);
                add.HorizontalAlignment = HorizontalAlignment.Stretch;
                add.HorizontalContentAlignment = HorizontalAlignment.Left;
                lane.Children.Add(add);
                var key = g.Key;
                lane.AllowDrop = true;
                lane.DragOver += (_, e) => { if (e.DataView.Contains(StandardDataFormats.Text)) e.AcceptedOperation = DataPackageOperation.Move; };
                lane.Drop += async (_, e) =>
                {
                    var text = await e.DataView.GetTextAsync();
                    if (!text.StartsWith(RowDragPrefix, StringComparison.Ordinal)) return;
                    var parts = text[RowDragPrefix.Length..].Split('|');
                    if (parts.Length == 2) Vm.MoveRowToGroup(parts[0], parts[1], key);
                };
            }
            lanes.Children.Add(lane);
        }
        return new ScrollViewer { Content = lanes, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Auto, VerticalScrollMode = ScrollMode.Disabled };
    }

    /// <summary>A card (board and gallery): optional cover, title, visible property values; click opens the row.</summary>
    private UIElement CardFor(RowViewModel row, string? groupKey, double width, bool showCover)
    {
        var stack = new StackPanel { Spacing = 4 };
        if (showCover && Vm.CardPreview != "none")
        {
            var coverHeight = Vm.CardSize switch { "small" => 90, "large" => 200, _ => 140 };
            stack.Children.Add(new Border
            {
                Height = coverHeight, CornerRadius = new CornerRadius(4, 4, 0, 0), Margin = new Thickness(-10, -8, -10, 0),
                Background = row.CoverImagePath is { } path && File.Exists(path)
                    ? new ImageBrush { ImageSource = new BitmapImage(new Uri(path)), Stretch = Stretch.UniformToFill }
                    : row.Cover is { } c && !c.StartsWith("asset:", StringComparison.Ordinal) ? Helpers.Bind.CoverBrush(c) : DbUi.Res("ControlAltFillColorSecondaryBrush"),
            });
        }
        stack.Children.Add(DbUi.Text((row.Icon is null ? "" : row.Icon + " ") + row.Title, 14, bold: true));
        foreach (var col in Vm.Columns.Where(c => !c.IsTitle))
        {
            var cell = row.Cell(col.Id);
            if (cell.IsEmpty && !cell.IsCheckbox) continue;
            stack.Children.Add(new CellView(cell, Vm.Cells, Vm.Dialogs, readOnly: true, compact: true) { Margin = new Thickness(-6, 0, 0, 0) });
        }
        var card = new Button
        {
            Content = stack, Width = width, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 8, 10, 8),
            Background = DbUi.Card, BorderBrush = DbUi.CardStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
        };
        AutomationProperties.SetName(card, row.Title);
        AutomationProperties.SetAutomationId(card, "DatabaseCard");
        card.Click += (_, _) => Vm.OpenRow(row.PageId);
        card.ContextFlyout = RowMenu(row);
        if (!ReadOnly && groupKey is not null)
        {
            card.CanDrag = true;
            card.DragStarting += (_, e) => { e.Data.SetText($"{RowDragPrefix}{row.PageId}|{groupKey}"); e.Data.RequestedOperation = DataPackageOperation.Move; };
        }
        return card;
    }

    // ================================================================== gallery and list

    private UIElement Gallery()
    {
        var width = Vm.CardSize switch { "small" => 180, "large" => 320, _ => 240 };
        var wrap = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = width + 12, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(wrap, "DatabaseGallery");
        foreach (var row in Vm.Visible(Vm.Rows))
        {
            var card = CardFor(row, null, width, showCover: true);
            ((FrameworkElement)card).Margin = new Thickness(0, 0, 12, 12);
            wrap.Children.Add(card);
        }
        if (!ReadOnly)
        {
            var add = new Button { Content = DbUi.Row(6, DbUi.Glyph(""), DbUi.Text("New", 13, DbUi.Secondary)), Width = width, Height = 80, Background = DbUi.Transparent };
            add.Click += (_, _) => { if (Vm.AddRow() is { } id) Vm.OpenRow(id); };
            wrap.Children.Add(add);
        }
        if (Vm.HiddenCount(Vm.Rows) is > 0 and var galleryHidden)
            return new StackPanel { Spacing = 6, Children = { wrap, LoadMoreButton(galleryHidden) } };
        return wrap;
    }

    private UIElement ListBody()
    {
        var list = new StackPanel { Spacing = 0 };
        AutomationProperties.SetAutomationId(list, "DatabaseList");
        void AddRows(IReadOnlyList<RowViewModel> allRows)
        {
            foreach (var row in Vm.Visible(allRows))
            {
                var line = new Grid { ColumnSpacing = 12, Padding = new Thickness(4, 2, 4, 2) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var title = DbUi.Button(DbUi.Text((row.Icon ?? "📄") + "  " + row.Title, 14), (_, _) => Vm.OpenRow(row.PageId), row.Title, "ListRow");
                title.HorizontalAlignment = HorizontalAlignment.Stretch;
                title.HorizontalContentAlignment = HorizontalAlignment.Left;
                title.ContextFlyout = RowMenu(row);
                line.Children.Add(title);
                var props = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                foreach (var col in Vm.Columns.Where(c => !c.IsTitle))
                {
                    var cell = row.Cell(col.Id);
                    if (!cell.IsEmpty || cell.IsCheckbox) props.Children.Add(new CellView(cell, Vm.Cells, Vm.Dialogs, readOnly: true, compact: true));
                }
                Grid.SetColumn(props, 1);
                line.Children.Add(props);
                list.Children.Add(new Border { BorderBrush = DbUi.Divider, BorderThickness = new Thickness(0, 0, 0, 1), Child = line });
            }
            if (Vm.HiddenCount(allRows) is > 0 and var listHidden) list.Children.Add(LoadMoreButton(listHidden));
        }
        if (Vm.HasGroups) foreach (var g in Vm.Groups) { list.Children.Add(GroupHeader(g)); AddRows(g.Rows); }
        else AddRows(Vm.Rows);
        if (!ReadOnly)
        {
            var add = DbUi.Button(DbUi.Row(6, DbUi.Glyph(""), DbUi.Text("New", 13, DbUi.Secondary)), (_, _) => { if (Vm.AddRow() is { } id) Vm.OpenRow(id); }, "New row");
            list.Children.Add(add);
        }
        return list;
    }

    // ================================================================== calendar

    private UIElement PeriodBar(string title)
    {
        return DbUi.Row(4,
            DbUi.Text(title, 16, bold: true),
            DbUi.Button(DbUi.Glyph(""), (_, _) => Vm.PreviousPeriod(), "Previous", "PreviousPeriod"),
            DbUi.Button(DbUi.Text("Today", 13), (_, _) => Vm.GoToToday(), "Today", "TodayButton"),
            DbUi.Button(DbUi.Glyph(""), (_, _) => Vm.NextPeriod(), "Next", "NextPeriod"));
    }

    private UIElement Calendar()
    {
        var root = new StackPanel { Spacing = 6 };
        root.Children.Add(PeriodBar(Vm.CalendarTitle));
        if (Vm.DateProperty is null)
        {
            root.Children.Add(DbUi.Text("Add a Date property to use the calendar (Properties ▸ New property ▸ Date).", 13, DbUi.Secondary));
            return root;
        }
        var grid = new Grid();
        AutomationProperties.SetAutomationId(grid, "DatabaseCalendar");
        for (var i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var names = new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
        for (var i = 0; i < 7; i++)
        {
            var h = DbUi.Text(names[i], 12, DbUi.Secondary);
            h.Margin = new Thickness(6, 0, 0, 4);
            Place(grid, h, 0, i);
        }
        for (var w = 0; w < Vm.Weeks.Count; w++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });
            for (var d = 0; d < 7; d++) Place(grid, DayCell(Vm.Weeks[w][d]), w + 1, d);
        }
        root.Children.Add(grid);
        return root;
    }

    private FrameworkElement DayCell(CalendarDay day)
    {
        var stack = new StackPanel { Spacing = 2, MinHeight = 96, Padding = new Thickness(4) };
        var number = DbUi.Text(day.DayText, 12, day.IsCurrentMonth ? null : DbUi.Tertiary, day.IsToday);
        var head = new Grid();
        head.Children.Add(number);
        if (day.IsToday) number.Foreground = DbUi.Res("AccentTextFillColorPrimaryBrush");
        if (!ReadOnly)
        {
            var add = DbUi.Button(DbUi.Glyph("", 10), (_, _) => Vm.AddRow(date: day.Date), "New on " + day.Date.ToString("MMM d", CultureInfo.InvariantCulture));
            add.HorizontalAlignment = HorizontalAlignment.Right;
            add.Padding = new Thickness(4, 0, 4, 0);
            add.Opacity = 0.5;
            head.Children.Add(add);
        }
        stack.Children.Add(head);
        foreach (var row in day.Rows.Take(4))
        {
            var chip = DbUi.Button(DbUi.Text(row.Title, 12), (_, _) => Vm.OpenRow(row.PageId), row.Title, "CalendarItem");
            chip.Background = DbUi.Card;
            chip.BorderBrush = DbUi.CardStroke;
            chip.BorderThickness = new Thickness(1);
            chip.HorizontalAlignment = HorizontalAlignment.Stretch;
            chip.HorizontalContentAlignment = HorizontalAlignment.Left;
            chip.Padding = new Thickness(6, 1, 6, 1);
            if (!ReadOnly)
            {
                chip.CanDrag = true;
                chip.DragStarting += (_, e) => e.Data.SetText(RowDragPrefix + row.PageId + "|");
            }
            stack.Children.Add(chip);
        }
        if (day.Rows.Count > 4) stack.Children.Add(DbUi.Text($"+{day.Rows.Count - 4} more", 11, DbUi.Secondary));
        var border = new Border
        {
            Child = stack, BorderBrush = DbUi.Divider, BorderThickness = new Thickness(0, 1, 1, 0),
            Background = day.IsCurrentMonth ? DbUi.Transparent : DbUi.Res("ControlAltFillColorSecondaryBrush"),
            AllowDrop = !ReadOnly,
        };
        AutomationProperties.SetName(border, day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        border.DragOver += (_, e) => { if (e.DataView.Contains(StandardDataFormats.Text)) e.AcceptedOperation = DataPackageOperation.Move; };
        border.Drop += async (_, e) =>
        {
            var text = await e.DataView.GetTextAsync();
            if (text.StartsWith(RowDragPrefix, StringComparison.Ordinal)) Vm.MoveRowToDate(text[RowDragPrefix.Length..].Split('|')[0], day.Date);
        };
        return border;
    }

    // ================================================================== timeline

    private UIElement Timeline()
    {
        const double dayWidth = 34, labelWidth = 200;
        var root = new StackPanel { Spacing = 6 };
        var end = Vm.TimelineStart.AddDays(DatabaseViewModel.TimelineDays - 1);
        var inv = CultureInfo.InvariantCulture;
        root.Children.Add(PeriodBar($"{Vm.TimelineStart.ToString("MMM d", inv)} – {end.ToString("MMM d, yyyy", inv)}"));
        if (Vm.DateProperty is null)
        {
            root.Children.Add(DbUi.Text("Add a Date property to use the timeline.", 13, DbUi.Secondary));
            return root;
        }
        var grid = new Grid();
        AutomationProperties.SetAutomationId(grid, "DatabaseTimeline");
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        for (var i = 0; i < DatabaseViewModel.TimelineDays; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(dayWidth) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var today = DateTime.Today;
        for (var i = 0; i < DatabaseViewModel.TimelineDays; i++)
        {
            var d = Vm.TimelineStart.AddDays(i);
            var label = DbUi.Text(d.Day == 1 || i == 0 ? d.ToString("MMM d", CultureInfo.InvariantCulture) : d.Day.ToString(CultureInfo.InvariantCulture), 11,
                d.Date == today ? DbUi.Res("AccentTextFillColorPrimaryBrush") : d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? DbUi.Tertiary : DbUi.Secondary, d.Date == today, trim: false);
            var cell = new Border { Child = label, BorderBrush = DbUi.Divider, BorderThickness = new Thickness(1, 0, 0, 1), Padding = new Thickness(2) };
            Place(grid, cell, 0, i + 1);
        }
        for (var r = 0; r < Vm.TimelineItems.Count; r++)
        {
            var item = Vm.TimelineItems[r];
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
            var title = DbUi.Button(DbUi.Text(item.Row.Title, 13), (_, _) => Vm.OpenRow(item.Row.PageId), item.Row.Title);
            title.HorizontalAlignment = HorizontalAlignment.Stretch;
            title.HorizontalContentAlignment = HorizontalAlignment.Left;
            Place(grid, title, r + 1, 0);
            var bar = new Button
            {
                Content = DbUi.Text(item.Row.Title, 12), Background = DbUi.Res("AccentFillColorDefaultBrush"), Foreground = DbUi.Res("TextOnAccentFillColorPrimaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(1, 4, 1, 4),
                CornerRadius = new CornerRadius(item.ClippedStart ? 0 : 4, item.ClippedEnd ? 0 : 4, item.ClippedEnd ? 0 : 4, item.ClippedStart ? 0 : 4), Padding = new Thickness(6, 0, 6, 0),
            };
            AutomationProperties.SetAutomationId(bar, "TimelineBar");
            AutomationProperties.SetName(bar, item.Row.Title);
            bar.Click += (_, _) => Vm.OpenRow(item.Row.PageId);
            Place(grid, bar, r + 1, item.StartIndex + 1);
            Grid.SetColumnSpan(bar, item.Length);
        }
        if (Vm.TimelineItems.Count == 0)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var empty = DbUi.Text("No rows with dates in this period.", 13, DbUi.Secondary);
            empty.Margin = new Thickness(6, 10, 0, 10);
            Place(grid, empty, 1, 0);
            Grid.SetColumnSpan(empty, 12);
        }
        root.Children.Add(new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Auto, VerticalScrollMode = ScrollMode.Disabled });
        return root;
    }
}

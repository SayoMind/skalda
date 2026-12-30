using System.ComponentModel;
using Skalda.Core.Localization;
using Skalda.Core.Theming;
using Skalda.ViewModels;
using System.Globalization;
using Skalda.Core.Databases;
using Skalda.ViewModels.Databases;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Skalda.UI.WinUI.Views.Database;

/// <summary>
/// A database with its view tabs, toolbar (search, filter, sort, group, properties, new) and the body for the
/// selected view type: table, board, gallery, list, calendar or timeline. Built in code because columns,
/// groups and cards depend on the data; rebuilt whenever <see cref="DatabaseViewModel.Version"/> changes.
/// </summary>
public sealed partial class DatabaseView : UserControl
{
    public static readonly DependencyProperty DatabaseProperty = DependencyProperty.Register(
        nameof(Database), typeof(object), typeof(DatabaseView), new PropertyMetadata(null, (d, e) => ((DatabaseView)d).OnDatabaseChanged(e.OldValue as DatabaseViewModel)));

    private const string RowDragPrefix = "skalda-row:";
    private readonly StackPanel _root = new() { Spacing = 6 };
    private readonly Border _titleHost = new() { Visibility = Visibility.Collapsed };
    private readonly Border _headerHost = new() { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 4) };
    private readonly Border _filterHost = new() { Visibility = Visibility.Collapsed };
    private readonly Border _selectionHost = new() { Visibility = Visibility.Collapsed };
    private readonly Border _bodyHost = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private bool _rebuildQueued;
    private string? _lastRenderedViewId;
    private string? _lastRenderedViewType;

    public DatabaseView()
    {
        _root.Children.Add(_titleHost);
        _root.Children.Add(_headerHost);
        _root.Children.Add(_filterHost);
        _root.Children.Add(_selectionHost);
        _root.Children.Add(_bodyHost);
        Content = _root;
        AutomationProperties.SetAutomationId(this, "DatabaseView");
        ActualThemeChanged += (_, _) => QueueRebuild();
        Loaded += (_, _) => AttachDatabaseEvents(Database);
        Unloaded += (_, _) => DetachDatabaseEvents(Database);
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

    private void AttachDatabaseEvents(DatabaseViewModel? db)
    {
        if (db is null) return;
        db.PropertyChanged -= Vm_PropertyChanged;
        db.Main.PropertyChanged -= Main_PropertyChanged;
        db.Main.LocalizationRefreshed -= Main_LocalizationRefreshed;
        db.Main.AppearanceChanged -= Main_AppearanceChanged;
        db.PropertyChanged += Vm_PropertyChanged;
        db.Main.PropertyChanged += Main_PropertyChanged;
        db.Main.LocalizationRefreshed += Main_LocalizationRefreshed;
        db.Main.AppearanceChanged += Main_AppearanceChanged;
    }

    private void DetachDatabaseEvents(DatabaseViewModel? db)
    {
        if (db is null) return;
        db.PropertyChanged -= Vm_PropertyChanged;
        db.Main.PropertyChanged -= Main_PropertyChanged;
        db.Main.LocalizationRefreshed -= Main_LocalizationRefreshed;
        db.Main.AppearanceChanged -= Main_AppearanceChanged;
    }

    private void Main_AppearanceChanged(object? sender, EventArgs e) => QueueRebuild();

    private void OnDatabaseChanged(DatabaseViewModel? old)
    {
        DetachDatabaseEvents(old);
        _lastRenderedViewId = null;
        _lastRenderedViewType = null;
        if (Database is not null)
        {
            AttachDatabaseEvents(Database);
            _builtFor = Database.Main.Metrics;
        }
        Rebuild();
    }

    private Skalda.ViewModels.Layout.LayoutMetrics? _builtFor;
    private readonly List<FrameworkElement> _frozen = [];

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        DispatcherQueue.TryEnqueue(() => { _rebuildQueued = false; Rebuild(); });
    }

    /// <summary>Compact toolbars, stacked header and the frozen column depend on the layout; rebuild only when those flags change.</summary>
    private void Main_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.Metrics) || Database is null) return;
        var m = Database.Main.Metrics;
        if (_builtFor is { } b && b.CompactToolbars == m.CompactToolbars && b.FreezeFirstColumn == m.FreezeFirstColumn) return;
        _builtFor = m;
        QueueRebuild();
    }

    private void Main_LocalizationRefreshed(object? sender, EventArgs e) => QueueRebuild();

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(DatabaseViewModel.Version) or nameof(DatabaseViewModel.IsReadOnly)) || _rebuildQueued) return;
        _rebuildQueued = true;
        DispatcherQueue.TryEnqueue(() => { _rebuildQueued = false; Rebuild(); });
    }

    // ================================================================== layout

    private void Rebuild()
    {
        if (Database is null)
        {
            _titleHost.Visibility = Visibility.Collapsed;
            _titleHost.Child = null;
            _headerHost.Visibility = Visibility.Collapsed;
            _headerHost.Child = null;
            _filterHost.Visibility = Visibility.Collapsed;
            _filterHost.Child = null;
            _selectionHost.Visibility = Visibility.Collapsed;
            _selectionHost.Child = null;
            _bodyHost.Child = null;
            return;
        }
        if (!Vm.IsAvailable)
        {
            _titleHost.Visibility = Visibility.Collapsed;
            _headerHost.Visibility = Visibility.Collapsed;
            _filterHost.Visibility = Visibility.Collapsed;
            _selectionHost.Visibility = Visibility.Collapsed;
            _bodyHost.Child = DbUi.Text(L.T("db.gone"), 14, DbUi.Secondary);
            return;
        }

        var nextViewId = Vm.SelectedView?.Id;
        var nextViewType = Vm.ViewType;
        var viewSwitched = _lastRenderedViewId is not null
            && (!string.Equals(_lastRenderedViewId, nextViewId, StringComparison.Ordinal)
                || !string.Equals(_lastRenderedViewType, nextViewType, StringComparison.Ordinal));

        if (ShowTitle)
        {
            _titleHost.Visibility = Visibility.Visible;
            if (_titleHost.Child is TextBox existingTitle && existingTitle.FocusState == FocusState.Unfocused)
                existingTitle.Text = Vm.Title;
            else if (_titleHost.Child is not TextBox)
                _titleHost.Child = TitleBox();
        }
        else
        {
            _titleHost.Visibility = Visibility.Collapsed;
            _titleHost.Child = null;
        }

        _headerHost.BorderBrush = DbUi.Divider;
        _headerHost.Visibility = Visibility.Visible;
        _headerHost.Child = HeaderBar();

        var filterBar = FilterBar();
        _filterHost.Child = filterBar;
        _filterHost.Visibility = filterBar.Visibility;

        var selection = SelectionBar();
        _selectionHost.Child = selection;
        _selectionHost.Visibility = selection is not null ? Visibility.Visible : Visibility.Collapsed;

        // Swap body atomically in place without clearing _root so scroll position never jumps and view transitions never flicker
        var nextBody = nextViewType switch
        {
            ViewTypes.Board => Board(),
            ViewTypes.Gallery => Gallery(),
            ViewTypes.List => ListBody(),
            ViewTypes.Calendar => Calendar(),
            ViewTypes.Timeline => Timeline(),
            _ => Table(),
        };
        _bodyHost.Child = nextBody;
        if (viewSwitched)
            Helpers.Motion.FadeSwitch(_bodyHost, 100);

        _lastRenderedViewId = nextViewId;
        _lastRenderedViewType = nextViewType;
    }

    private UIElement TitleBox()
    {
        var box = new TextBox
        {
            Text = Vm.Title, PlaceholderText = L.T("common.untitled"), FontSize = 20, FontWeight = FontWeights.Bold, BorderThickness = new Thickness(0),
            Background = DbUi.Transparent, Padding = new Thickness(0, 4, 0, 4), IsReadOnly = ReadOnly,
        };
        AutomationProperties.SetAutomationId(box, "DatabaseTitle");
        foreach (var key in new[] { "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            box.Resources[key] = DbUi.Transparent;
        box.LostFocus += (_, _) => Vm.SetTitle(box.Text);
        box.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Vm.SetTitle(box.Text); } };
        return box;
    }

    /// <summary>
    /// The header: view tabs, search, tools and "New" in one 32 DIP row that adapts to the width without ever overlapping
    /// or scrolling (see <see cref="ResponsiveDatabaseToolbar"/>).
    /// </summary>
    private UIElement HeaderBar()
    {
        var views = Vm.Views.Select(v => new ViewSpec(v.Name, v.Glyph, v.Id == Vm.SelectedView?.Id, () => Vm.SelectedView = v, ReadOnly ? null : ViewMenu(v))).ToList();
        Button? add = null;
        if (!ReadOnly)
        {
            add = DbUi.Button(DbUi.Glyph(""), (_, _) => { }, L.T("db.addView"), "AddViewButton");
            var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
            foreach (var (type, label) in new[] { (ViewTypes.Table, L.T("db.view.table")), (ViewTypes.Board, L.T("db.view.board")), (ViewTypes.Gallery, L.T("db.view.gallery")), (ViewTypes.List, L.T("db.view.list")), (ViewTypes.Calendar, L.T("db.view.calendar")), (ViewTypes.Timeline, L.T("db.view.timeline")) })
                menu.Items.Add(DbUi.Item(label, () => Vm.AddView(type), new ViewTab("", "", type).Glyph));
            menu.Opening += (_, _) => Helpers.ThemeResolver.SyncFlyoutTheme(menu, add);
            add.Flyout = menu;
        }
        var tools = new List<ToolSpec>
        {
            new("FilterButton", "", L.T("db.filter"), FilterMenu, Vm.HasActiveFilter),
            new("SortButton", "", L.T("db.sort"), SortMenu, Vm.Sorts.Count > 0),
        };
        if (Vm.ViewType is ViewTypes.Table or ViewTypes.Board or ViewTypes.List or ViewTypes.Gallery)
            tools.Add(new("GroupButton", "", L.T("db.group"), GroupMenu, Vm.Group is not null));
        tools.Add(new("PropertiesButton", "", L.T("db.properties"), PropertiesMenu, false));
        Button? newRow = null;
        if (!ReadOnly)
        {
            newRow = new Button { Content = L.T("common.new") };
            AutomationProperties.SetAutomationId(newRow, "NewRowButton");
            newRow.Click += (_, _) => NewRow();
        }
        var search = new SearchSpec(Vm.Search, () => _searchOpen, open => _searchOpen = open, q => { if (q != Vm.Search) Vm.Search = q; });
        _toolbar = new ResponsiveDatabaseToolbar(views, add, search, tools, newRow, motionKey: Vm);
        var moreMenu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var exportItem = new MenuFlyoutItem
        {
            Text = L.T("dbx.exportMenu"),
            Icon = Helpers.Icons.Create("export"),
        };
        AutomationProperties.SetAutomationId(exportItem, "DbHeaderExportItem");
        exportItem.Click += async (_, _) =>
        {
            try { if (Database is { } db) await db.ExportDatabase(); }
            catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Database export failed", ex); }
        };
        moreMenu.Items.Add(exportItem);
        if (!ReadOnly)
        {
            var importItem = new MenuFlyoutItem
            {
                Text = L.T("dbx.importMenu"),
                Icon = Helpers.Icons.Create("upload"),
            };
            AutomationProperties.SetAutomationId(importItem, "DbHeaderImportItem");
            importItem.Click += async (_, _) =>
            {
                try { if (Database is { } db) await db.ImportDatabase(); }
                catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Database import failed", ex); }
            };
            moreMenu.Items.Add(importItem);
        }
        var moreBtn = Helpers.Toolbar.Subtle(new Button
        {
            Content = Helpers.Icons.Create("more"),
            Flyout = moreMenu,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Top,
        });
        moreMenu.Opening += (_, _) => Helpers.ThemeResolver.SyncFlyoutTheme(moreMenu, moreBtn);
        AutomationProperties.SetAutomationId(moreBtn, "DatabaseHeaderMenuButton");
        AutomationProperties.SetName(moreBtn, L.T("page.options"));
        ToolTipService.SetToolTip(moreBtn, L.T("page.options"));

        var barRow = new Grid { ColumnSpacing = 4 };
        barRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barRow.Children.Add(_toolbar);
        Grid.SetColumn(moreBtn, 1);
        barRow.Children.Add(moreBtn);

        return barRow;
    }

    private bool _searchOpen;
    private ResponsiveDatabaseToolbar? _toolbar;

    private void NewRow()
    {
        var id = Vm.ViewType == ViewTypes.Calendar ? Vm.AddRow(date: DateTime.Today) : Vm.AddRow();
        if (id is not null && Vm.ViewType is not ViewTypes.Table) Vm.OpenRow(id);
    }

    private MenuFlyout ViewMenu(ViewTab v)
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        menu.Opening += (_, _) => Helpers.ThemeResolver.SyncFlyoutTheme(menu, this);
        if (ReadOnly) return menu;
        menu.Items.Add(DbUi.Item(L.T("common.rename"), async () =>
        {
            try
            {
                if (Database is not { } db) return;
                var name = await db.Dialogs.PromptAsync(L.T("db.renameView"), v.Name);
                if (name is not null && Database is { } cur) cur.RenameView(v.Id, name);
            }
            catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Rename view failed", ex); }
        }, ""));
        var layout = DbUi.Sub(L.T("db.layout"), "");
        foreach (var type in new[] { ViewTypes.Table, ViewTypes.Board, ViewTypes.Gallery, ViewTypes.List, ViewTypes.Calendar, ViewTypes.Timeline })
            layout.Items.Add(DbUi.Item(L.T("db.view." + type), () => { Vm.SelectedView = v; Vm.ChangeViewType(type); }));
        menu.Items.Add(layout);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(DbUi.Item(L.T("db.deleteView"), () => Vm.DeleteView(v.Id), ""));
        return menu;
    }

    // ================================================================== toolbar menus

    private Flyout FilterMenu()
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var panel = new StackPanel { Spacing = 8, MinWidth = Vm.FilterRules.Count == 0 ? 260 : 420 };
        flyout.Content = panel;
        if (Vm.IsFilterAdvanced)
        {
            panel.Children.Add(DbUi.Text(L.T("db.advancedFilter"), 13, DbUi.Secondary));
            panel.Children.Add(DbUi.Button(L.T("db.clearFilter"), (_, _) => { flyout.Hide(); Vm.ClearFilter(); }, subtle: false));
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
            var value = new TextBox { Text = rule.Value, MinWidth = 120, PlaceholderText = L.T("db.value"), Visibility = DatabaseViewModel.OperatorNeedsValue(rule.Op) ? Visibility.Visible : Visibility.Collapsed };
            AutomationProperties.SetAutomationId(value, "FilterValue");
            if (prop?.Type == PropertyTypes.Checkbox) value.PlaceholderText = L.T("db.valueBool");
            if (prop?.Type is PropertyTypes.Date or PropertyTypes.CreatedTime or PropertyTypes.LastEditedTime) value.PlaceholderText = L.T("db.valueDate");
            void Save()
            {
                if (propBox.SelectedIndex < 0 || propBox.SelectedIndex >= props.Count) return;
                var targetProp = props[propBox.SelectedIndex];
                var targetOps = DatabaseViewModel.OperatorsFor(targetProp.Type);
                var opIndex = opBox.SelectedIndex;
                var selectedOp = (opIndex >= 0 && opIndex < ops.Count && targetOps.Any(o => o.Op == ops[opIndex].Op))
                    ? ops[opIndex].Op
                    : targetOps[0].Op;
                var nextVal = targetProp.Type == prop?.Type ? value.Text : "";
                Vm.UpdateFilter(index, new FilterRule(targetProp.Id, selectedOp, nextVal));
            }
            propBox.SelectionChanged += (_, _) =>
            {
                if (propBox.SelectedIndex < 0 || propBox.SelectedIndex >= props.Count) return;
                if (props[propBox.SelectedIndex].Id != rule.PropertyId) Save();
            };
            opBox.SelectionChanged += (_, _) =>
            {
                if (opBox.SelectedIndex < 0 || opBox.SelectedIndex >= ops.Count) return;
                if (ops[opBox.SelectedIndex].Op != rule.Op) Save();
            };
            value.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Save(); } };
            value.LostFocus += (_, _) => { if (value.Text != rule.Value) Save(); };
            row.Children.Add(DbUi.Text(i == 0 ? L.T("db.where") : Vm.FilterMatchAny ? L.T("db.or") : L.T("db.and"), 13, DbUi.Secondary));
            row.Children.Add(propBox);
            row.Children.Add(opBox);
            row.Children.Add(value);
            row.Children.Add(DbUi.Button(DbUi.Glyph(""), (_, _) => Vm.RemoveFilter(index), L.T("db.removeFilter")));
            panel.Children.Add(row);
        }
        if (Vm.FilterRules.Count > 1)
        {
            var any = new ToggleSwitch { Header = L.T("db.matchAny"), IsOn = Vm.FilterMatchAny };
            any.Toggled += (_, _) => Vm.SetFilterMatchAny(any.IsOn);
            panel.Children.Add(any);
        }
        var add = DbUi.Button(DbUi.Row(6, DbUi.Glyph(""), DbUi.Text(L.T("db.addFilter"), 13)), (_, _) => { }, L.T("db.addFilter"), "AddFilterButton");
        var addMenu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        addMenu.Opening += (_, _) => Helpers.ThemeResolver.SyncFlyoutTheme(addMenu, add);
        foreach (var p in props) addMenu.Items.Add(DbUi.Item(p.Name, () => Vm.AddFilter(p.Id), DisplayFormat.TypeGlyph(p.Type)));
        add.Flyout = addMenu;
        panel.Children.Add(add);
        return flyout;
    }

    private MenuFlyout SortMenu()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        menu.Opening += (_, _) => Helpers.ThemeResolver.SyncFlyoutTheme(menu, this);
        for (var i = 0; i < Vm.Sorts.Count; i++)
        {
            var index = i;
            var s = Vm.Sorts[i];
            var name = Vm.AllProperties.FirstOrDefault(p => p.Id == s.Property)?.Name ?? "?";
            var desc = s.Direction == SortSpec.Descending;
            var sub = DbUi.Sub($"{name} {(desc ? "↓" : "↑")}", "");
            sub.Items.Add(DbUi.Item(L.T("db.ascending"), () => Vm.SetSort(index, s.Property, false)));
            sub.Items.Add(DbUi.Item(L.T("db.descending"), () => Vm.SetSort(index, s.Property, true)));
            sub.Items.Add(DbUi.Item(L.T("common.remove"), () => Vm.RemoveSort(index), ""));
            menu.Items.Add(sub);
        }
        if (Vm.Sorts.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        var add = DbUi.Sub(L.T("db.addSort"), "");
        foreach (var p in Vm.AllProperties)
        {
            add.Items.Add(DbUi.Item(p.Name + " ↑", () => Vm.AddSort(p.Id)));
            add.Items.Add(DbUi.Item(p.Name + " ↓", () => Vm.AddSort(p.Id, true)));
        }
        menu.Items.Add(add);
        if (Vm.Sorts.Count > 0) menu.Items.Add(DbUi.Item(L.T("db.clearSorts"), Vm.ClearSorts, ""));
        return menu;
    }

    private MenuFlyout GroupMenu()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        menu.Opening += (_, _) => Helpers.ThemeResolver.SyncFlyoutTheme(menu, this);
        menu.Items.Add(DbUi.Toggle(L.T("common.none"), Vm.Group is null, _ => Vm.SetGroupBy(null)));
        foreach (var p in Vm.AllProperties.Where(p => p.Type is not (PropertyTypes.Title or PropertyTypes.Files)))
            menu.Items.Add(DbUi.Toggle(p.Name, Vm.Group?.Property == p.Id, _ => Vm.SetGroupBy(p.Id)));
        if (Vm.Group is not null)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(DbUi.Toggle(L.T("db.hideEmptyGroups"), Vm.Group.HideEmpty, on => Vm.SetHideEmptyGroups(on)));
            if (Vm.AllProperties.FirstOrDefault(p => p.Id == Vm.Group.Property)?.Type is PropertyTypes.Date or PropertyTypes.CreatedTime or PropertyTypes.LastEditedTime)
            {
                var g = DbUi.Sub(L.T("db.dateGrouping"));
                foreach (var gran in new[] { "day", "week", "month", "year" }) g.Items.Add(DbUi.Item(L.T("db.gran." + gran), () => Vm.SetGroupGranularity(gran)));
                menu.Items.Add(g);
            }
        }
        return menu;
    }

    private MenuFlyout PropertiesMenu()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        menu.Opening += (_, _) => Helpers.ThemeResolver.SyncFlyoutTheme(menu, this);
        foreach (var (p, visible) in Vm.PropertyLayout())
        {
            if (p.Type == PropertyTypes.Title && Vm.ViewType == ViewTypes.Table) continue;
            menu.Items.Add(DbUi.Toggle(p.Name, visible, on => Vm.SetPropertyVisible(p.Id, on)));
        }
        if (Vm.ViewType is ViewTypes.Calendar or ViewTypes.Timeline)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            var dates = Vm.AllProperties.Where(p => p.Type is PropertyTypes.Date or PropertyTypes.CreatedTime or PropertyTypes.LastEditedTime).ToList();
            var show = DbUi.Sub(Vm.ViewType == ViewTypes.Timeline ? L.T("db.startDateBy") : L.T("db.showCalendarBy"), "");
            foreach (var d in dates) show.Items.Add(DbUi.Toggle(d.Name, Vm.DateProperty == d.Id, _ => Vm.SetDateProperty(d.Id)));
            menu.Items.Add(show);
            if (Vm.ViewType == ViewTypes.Timeline)
            {
                var end = DbUi.Sub(L.T("db.endDateBy"));
                end.Items.Add(DbUi.Toggle(L.T("db.sameAsStart"), Vm.EndDateProperty is null, _ => Vm.SetEndDateProperty(null)));
                foreach (var d in dates) end.Items.Add(DbUi.Toggle(d.Name, Vm.EndDateProperty == d.Id, _ => Vm.SetEndDateProperty(d.Id)));
                menu.Items.Add(end);
            }
        }
        if (Vm.ViewType == ViewTypes.Gallery)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            var preview = DbUi.Sub(L.T("db.cardPreview"), "");
            preview.Items.Add(DbUi.Toggle(L.T("common.none"), Vm.CardPreview == "none", _ => Vm.SetCardPreview("none")));
            preview.Items.Add(DbUi.Toggle(L.T("db.pageCover"), Vm.CardPreview == "page_cover", _ => Vm.SetCardPreview("page_cover")));
            foreach (var f in Vm.AllProperties.Where(p => p.Type == PropertyTypes.Files))
                preview.Items.Add(DbUi.Toggle(f.Name, Vm.CardPreview == f.Id, _ => Vm.SetCardPreview(f.Id)));
            menu.Items.Add(preview);
            var size = DbUi.Sub(L.T("db.cardSize"));
            foreach (var s in new[] { "small", "medium", "large" }) size.Items.Add(DbUi.Toggle(L.T("db.size." + s), Vm.CardSize == s, _ => Vm.SetCardSize(s)));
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
        var add = DbUi.Sub(L.T("db.newProperty"), "");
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
                    rel.Items.Add(DbUi.Item(title + (id == Vm.DatabaseId ? L.T("db.thisDatabaseSuffix") : ""), () => Vm.AddRelation(id, twoWay: id != Vm.DatabaseId)));
                items.Add(rel);
                continue;
            }
            items.Add(DbUi.Item(DisplayFormat.TypeLabel(t), () => Vm.AddProperty(t), DisplayFormat.TypeGlyph(t)));
        }
    }

    /// <summary>The column header menu: rename, type, format, formula, sort, filter, hide, delete.</summary>
    private MenuFlyout PropertyMenu(DbProperty p)
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        menu.Opening += (_, _) => Helpers.ThemeResolver.SyncFlyoutTheme(menu, this);
        if (!ReadOnly)
        {
            menu.Items.Add(DbUi.Item(L.T("common.rename"), async () =>
            {
                try
                {
                    if (Database is not { } db) return;
                    var name = await db.Dialogs.PromptAsync(L.T("db.renameProperty"), p.Name);
                    if (name is not null && Database is { } cur) cur.RenameProperty(p.Id, name);
                }
                catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Rename property failed", ex); }
            }, ""));
            if (p.Type != PropertyTypes.Title)
            {
                var type = DbUi.Sub(L.T("db.typeLabel", DisplayFormat.TypeLabel(p.Type)), DisplayFormat.TypeGlyph(p.Type));
                foreach (var t in DisplayFormat.AddableTypes.Where(t => t != PropertyTypes.Rollup))
                    type.Items.Add(DbUi.Toggle(DisplayFormat.TypeLabel(t), t == p.Type, async _ => await Vm.ConfirmPropertyChangeAsync(p.Id, t)));
                menu.Items.Add(type);
            }
            if (p.Type == PropertyTypes.Number)
            {
                var fmt = DbUi.Sub(L.T("db.numberFormat"), "");
                foreach (var (id, label) in DisplayFormat.NumberFormats) fmt.Items.Add(DbUi.Toggle(label, p.NumberFormat == id, _ => Vm.SetNumberFormat(p.Id, id)));
                menu.Items.Add(fmt);
            }
            if (p.Type == PropertyTypes.Formula)
                menu.Items.Add(DbUi.Item(L.T("db.editFormula"), async () =>
                {
                    try
                    {
                        if (Database is not { } db) return;
                        var expr = await db.Dialogs.PromptAsync(L.T("db.formula"), p.FormulaExpression ?? "");
                        if (expr is not null && Database is { } cur) cur.SetFormula(p.Id, expr);
                    }
                    catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Edit formula failed", ex); }
                }, ""));
            if (p.Type == PropertyTypes.Rollup) menu.Items.Add(RollupMenu(p));
            if (p.Type == PropertyTypes.Relation)
            {
                var target = DbUi.Sub(L.T("db.relatedDatabase"), "");
                foreach (var (id, title) in Vm.OtherDatabases())
                    target.Items.Add(DbUi.Toggle(title, p.Relation?.DatabaseId == id, _ => Vm.SetRelationTarget(p.Id, id)));
                menu.Items.Add(target);
            }
            if (p.Type is PropertyTypes.Select or PropertyTypes.MultiSelect or PropertyTypes.Status && p.Options.Count > 0)
            {
                var opts = DbUi.Sub(L.T("db.options"));
                foreach (var o in p.Options) opts.Items.Add(DbUi.Item(L.T("db.deleteOption", o.Name), () => Vm.RemoveOption(p.Id, o.Id), ""));
                menu.Items.Add(opts);
            }
            menu.Items.Add(new MenuFlyoutSeparator());
        }
        menu.Items.Add(DbUi.Item(L.T("db.sortAsc"), () => Vm.AddSort(p.Id), ""));
        menu.Items.Add(DbUi.Item(L.T("db.sortDesc"), () => Vm.AddSort(p.Id, true), ""));
        menu.Items.Add(DbUi.Item(L.T("db.filter"), () => Vm.AddFilter(p.Id), ""));
        if (p.Type != PropertyTypes.Title)
        {
            menu.Items.Add(DbUi.Item(L.T("db.hideInView"), () => Vm.SetPropertyVisible(p.Id, false), ""));
            if (!ReadOnly) menu.Items.Add(DbUi.Item(L.T("db.deleteProperty"), () => _ = Vm.DeletePropertyAsync(p.Id), ""));
        }
        return menu;
    }

    private MenuFlyoutSubItem RollupMenu(DbProperty p)
    {
        var sub = DbUi.Sub(L.T("db.rollup"), "");
        var cfg = p.Rollup;
        foreach (var rel in Vm.AllProperties.Where(x => x.Type == PropertyTypes.Relation && x.Relation is not null))
        {
            var relSub = DbUi.Sub(L.T("db.via", rel.Name));
            var targetProps = Vm.AllProperties.Count == 0 ? [] : new DatabaseViewModelProbe(rel.Relation!.DatabaseId).Properties(Vm);
            foreach (var tp in targetProps)
            {
                var propSub = DbUi.Sub(tp.Name);
                foreach (var (fn, label) in DatabaseViewModel.CalculationsFor(tp.Type).Prepend((Aggregates.ShowOriginal, L.T("db.showOriginal"))))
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
            panel.Children.Add(DbUi.Chip(L.T("db.sortedBy", string.Join(", ", Vm.Sorts.Select(s => Vm.AllProperties.FirstOrDefault(p => p.Id == s.Property)?.Name))), "blue"));
        foreach (var r in Vm.FilterRules)
        {
            var name = Vm.AllProperties.FirstOrDefault(p => p.Id == r.PropertyId)?.Name ?? "?";
            panel.Children.Add(DbUi.Chip($"{name} {DatabaseViewModel.OperatorLabel(r.Op)} {r.Value}".Trim(), "purple"));
        }
        if (Vm.IsFilterAdvanced) panel.Children.Add(DbUi.Chip(L.T("db.advancedFilterChip"), "purple"));
        panel.Visibility = panel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        return panel;
    }

    // ================================================================== table

    private UIElement Table()
    {
        var outer = new StackPanel { Spacing = 0 };
        _frozen.Clear();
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
        var scroller = new ScrollViewer
        {
            Content = outer, HorizontalScrollBarVisibility = ScrollBarVisibility.Visible, HorizontalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollMode = ScrollMode.Disabled,
        };
        AutomationProperties.SetAutomationId(scroller, "DatabaseTableScroller");
        if (Vm.Main.Metrics.FreezeFirstColumn)
        {
            // The first column (the title) slides with the scroll offset, so it stays visible while the rest scrolls sideways.
            var frozen = _frozen.ToList();
            scroller.ViewChanged += (_, _) =>
            {
                foreach (var f in frozen) ((TranslateTransform)f.RenderTransform).X = scroller.HorizontalOffset;
            };
        }
        return scroller;
    }

    private Border Freezable(Border cell, int column)
    {
        if (column != 0 || !Vm.Main.Metrics.FreezeFirstColumn) return cell;
        cell.Background = DbUi.Res("SolidBackgroundFillColorBaseBrush");
        cell.RenderTransform = new TranslateTransform();
        Canvas.SetZIndex(cell, 5);
        _frozen.Add(cell);
        return cell;
    }

    private const double HandleColumn = 36, SelectColumn = 40;
    private readonly HashSet<string> _selectedRows = [];

    private FrameworkElement FreezeLead(FrameworkElement cell)
    {
        if (!Vm.Main.Metrics.FreezeFirstColumn) return cell;
        if (cell is Border b) b.Background = DbUi.Res("SolidBackgroundFillColorBaseBrush");
        cell.RenderTransform = new TranslateTransform();
        Canvas.SetZIndex(cell, 5);
        _frozen.Add(cell);
        return cell;
    }

    /// <summary>The drag handle: drag it onto another row to move the row there (only when the view is not sorted); a click opens the row menu.</summary>
    private FrameworkElement RowHandle(RowViewModel row)
    {
        // 28×30 grab area with six dots and the move cursor
        var handle = new Helpers.GripButton
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7, Tag = "hover-affordance",
        };
        AutomationProperties.SetAutomationId(handle, "RowHandle");
        AutomationProperties.SetName(handle, L.T("db.dragRow"));
        ToolTipService.SetToolTip(handle, L.T("db.dragRow"));
        handle.Flyout = RowMenu(row);
        handle.PointerEntered += (_, _) => handle.Opacity = 1;
        handle.PointerExited += (_, _) => handle.Opacity = 0.7;
        if (!ReadOnly && Vm.Sorts.Count == 0)
        {
            handle.CanDrag = true;
            handle.DragStarting += (_, e) => { e.Data.SetText(RowDragPrefix + row.PageId + "|"); e.Data.RequestedOperation = DataPackageOperation.Move; };
        }
        return handle;
    }

    private void AcceptRowDrop(Border target, RowViewModel row)
    {
        if (ReadOnly || Vm.Sorts.Count > 0) return;
        target.AllowDrop = true;
        target.DragOver += (_, e) => { if (e.DataView.Contains(StandardDataFormats.Text)) e.AcceptedOperation = DataPackageOperation.Move; };
        target.Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.Text)) return;
            var deferral = e.GetDeferral();
            try
            {
                var text = await e.DataView.GetTextAsync();
                if (!text.StartsWith(RowDragPrefix, StringComparison.Ordinal)) return;
                var id = text[RowDragPrefix.Length..].Split('|')[0];
                if (id != row.PageId && Database is { } db) db.MoveRow(id, row.PageId);
            }
            catch (Exception ex)
            {
                Skalda.Core.Diagnostics.Log.Warning("Database table row drop failed", ex);
            }
            finally
            {
                deferral.Complete();
            }
        };
    }

    private CheckBox RowSelectBox(RowViewModel row)
    {
        var box = new CheckBox { IsChecked = _selectedRows.Contains(row.PageId), MinWidth = 32, MinHeight = 32, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(box, "RowSelect");
        AutomationProperties.SetName(box, L.T("db.selectRow", row.Title));
        box.Click += (_, _) =>
        {
            if (box.IsChecked == true) _selectedRows.Add(row.PageId); else _selectedRows.Remove(row.PageId);
            QueueRebuild();
        };
        return box;
    }

    private CheckBox SelectAllBox(IReadOnlyList<RowViewModel> rows)
    {
        var selected = rows.Count(r => _selectedRows.Contains(r.PageId));
        var box = new CheckBox
        {
            IsChecked = selected == 0 ? false : selected == rows.Count ? true : null,
            MinWidth = 32, MinHeight = 32, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(box, "RowSelectAll");
        AutomationProperties.SetName(box, L.T("db.selectAll"));
        box.Click += (_, _) =>
        {
            if (rows.Count > 0 && selected == rows.Count) foreach (var r in rows) _selectedRows.Remove(r.PageId);
            else foreach (var r in rows) _selectedRows.Add(r.PageId);
            QueueRebuild();
        };
        return box;
    }

    /// <summary>Shown while rows are selected: how many, delete them, clear the selection.</summary>
    private UIElement? SelectionBar()
    {
        _selectedRows.IntersectWith(Vm.Rows.Select(r => r.PageId));
        if (_selectedRows.Count == 0 || Vm.ViewType != ViewTypes.Table) return null;
        var delete = Helpers.Toolbar.Subtle(DbUi.Button(DbUi.Row(6, DbUi.Glyph("\uE74D"), DbUi.Text(L.T("db.deleteSelected"), 13)), (_, _) =>
        {
            var ids = _selectedRows.ToList();
            _selectedRows.Clear();
            Vm.DeleteRows(ids);
        }, L.T("db.deleteSelected"), "DeleteSelectedRows"));
        delete.IsEnabled = !ReadOnly;
        var clear = Helpers.Toolbar.Subtle(DbUi.Button(DbUi.Text(L.T("db.clearSelection"), 13), (_, _) => { _selectedRows.Clear(); QueueRebuild(); }, L.T("db.clearSelection"), "ClearSelection"));
        var count = DbUi.Text(L.T("db.selectedCount", _selectedRows.Count), 13, bold: true);
        AutomationProperties.SetAutomationId(count, "SelectedRowsCount");
        return DbUi.Row(8, count, delete, clear);
    }

    /// <summary>"Load more" under a list of rows that is cut at <see cref="DatabaseViewModel.RowLimit"/>.</summary>
    private Button LoadMoreButton(int hidden)
    {
        var next = Math.Min(hidden, DatabaseViewModel.RowPageSize);
        var b = DbUi.Button(DbUi.Row(6, DbUi.Glyph(""), DbUi.Text(L.T("db.loadMore", next, L.Service.FormatNumber(hidden)), 13, DbUi.Secondary)),
            (_, _) => Vm.LoadMoreRows(), L.T("db.loadMoreRows"), "LoadMoreRows");
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Left;
        return b;
    }

    private UIElement GroupHeader(GroupViewModel g) => new Border
    {
        Margin = new Thickness(0, 12, 0, 4),
        Child = DbUi.Row(8, DbUi.Chip(g.Label.Length == 0 ? L.T("common.noValue") : g.Label, g.Color, 13), DbUi.Text(g.Count.ToString(CultureInfo.InvariantCulture), 13, DbUi.Tertiary)),
    };

    private UIElement TableGrid(IReadOnlyList<ColumnViewModel> columns, IReadOnlyList<RowViewModel> allRows, IReadOnlyDictionary<string, string> calcs, string? groupKey)
    {
        var rows = Vm.Visible(allRows);
        var hidden = Vm.HiddenCount(allRows);
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(grid, "DatabaseTable");
        // Two fixed lead columns that never share space with a property: the drag handle, then the row selection box.
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(HandleColumn) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SelectColumn) });
        foreach (var c in columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        const int lead = 2;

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
            Place(grid, Freezable(Cell(head, true), i), 0, i + lead);
        }
        Place(grid, FreezeLead(new Border { BorderBrush = DbUi.Divider, BorderThickness = new Thickness(0, 1, 0, 1), MinHeight = 34 }), 0, 0);
        Place(grid, FreezeLead(Cell(SelectAllBox(rows), true)), 0, 1);
        if (!ReadOnly)
        {
            var add = DbUi.Button(DbUi.Glyph(""), (_, _) => { }, L.T("page.addProperty"), "AddPropertyButton");
            var fl = new MenuFlyout();
            AddPropertyItems(fl.Items);
            add.Flyout = fl;
            Place(grid, Cell(add, true), 0, columns.Count + lead);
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
                var cell = Freezable(Cell(content, false), i);
                if (i == 0) AcceptRowDrop(cell, row);
                Place(grid, cell, r + 1, i + lead);
            }
            var handleCell = new Border { BorderBrush = DbUi.Divider, BorderThickness = new Thickness(0, 0, 0, 1), MinHeight = 34, Child = RowHandle(row) };
            AcceptRowDrop(handleCell, row);
            Place(grid, FreezeLead(handleCell), r + 1, 0);
            Place(grid, FreezeLead(Cell(RowSelectBox(row), false)), r + 1, 1);
            var rowMenuButton = DbUi.Button(DbUi.Glyph(""), (_, _) => { }, L.T("db.rowOptions"));
            rowMenuButton.Flyout = RowMenu(row);
            Place(grid, Cell(rowMenuButton, false), r + 1, columns.Count + lead);
        }

        // footer: load more, new row + calculations
        var footer = rows.Count + 1;
        if (hidden > 0)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var more = LoadMoreButton(hidden);
            Place(grid, more, footer, lead);
            Grid.SetColumnSpan(more, Math.Max(1, columns.Count));
            footer++;
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (!ReadOnly)
        {
            var newRow = DbUi.Button(DbUi.Row(6, DbUi.Glyph(""), DbUi.Text(L.T("common.new"), 13, DbUi.Secondary)), (_, _) => Vm.AddRow(groupKey), L.T("db.newRow"), "TableNewRow");
            newRow.HorizontalAlignment = HorizontalAlignment.Stretch;
            newRow.HorizontalContentAlignment = HorizontalAlignment.Left;
            Place(grid, newRow, footer, lead);
            Grid.SetColumnSpan(newRow, Math.Max(1, columns.Count));
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            var text = calcs.GetValueOrDefault(col.Id) ?? "";
            var label = col.CalcFunction.Length == 0 ? "" : CalcLabel(col);
            var b = DbUi.Button(DbUi.Text(text.Length == 0 && label.Length == 0 ? L.T("db.calculate") : $"{label} {text}".Trim(), 12, DbUi.Secondary), (_, _) => { }, L.T("db.calculateCol", col.Name));
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Right;
            b.Padding = new Thickness(4, 0, 4, 0);
            var menu = new MenuFlyout();
            menu.Items.Add(DbUi.Toggle(L.T("common.none"), col.CalcFunction.Length == 0, _ => Vm.SetCalculation(col.Id, null)));
            foreach (var (fn, name) in DatabaseViewModel.CalculationsFor(col.Property.Type))
                menu.Items.Add(DbUi.Toggle(name, col.CalcFunction == fn, _ => Vm.SetCalculation(col.Id, fn)));
            b.Flyout = menu;
            Place(grid, b, footer + 1, i + lead);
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
        var open = DbUi.Button(DbUi.Text(L.T("common.open"), 12, DbUi.Secondary), (_, _) => Vm.OpenRow(row.PageId), L.T("db.openRow", row.Title), "OpenRowButton");
        Grid.SetColumn(open, 2);
        g.Children.Add(open);
        return g;
    }

    private MenuFlyout RowMenu(RowViewModel row)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(DbUi.Item(L.T("common.open"), () => Vm.OpenRow(row.PageId), ""));
        if (!ReadOnly)
        {
            if (Vm.Sorts.Count == 0)
            {
                var idx = Vm.Rows.ToList().FindIndex(r => r.PageId == row.PageId);
                if (idx > 0) menu.Items.Add(DbUi.Item(L.T("block.moveUp"), () => Vm.MoveRow(row.PageId, Vm.Rows[idx - 1].PageId), ""));
                if (idx >= 0 && idx < Vm.Rows.Count - 1)
                    menu.Items.Add(DbUi.Item(L.T("block.moveDown"), () => Vm.MoveRow(row.PageId, idx + 2 < Vm.Rows.Count ? Vm.Rows[idx + 2].PageId : null), ""));
            }
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(DbUi.Item(L.T("common.delete"), () => Vm.DeleteRows([row.PageId]), ""));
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
        const double laneWidth = ConceptATokens.BoardLaneWidth;
        const double inset = ConceptATokens.BoardLanePadding;
        var lanes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = ConceptATokens.BoardLaneGap, Padding = new Thickness(0, 0, 24, 16) };
        AutomationProperties.SetAutomationId(lanes, "DatabaseBoard");
        IReadOnlyList<GroupViewModel> groups = Vm.HasGroups ? Vm.Groups : [new GroupViewModel("", L.T("common.all"), "default", Vm.Rows, new Dictionary<string, string>())];
        if (!Vm.HasGroups && Vm.Group is null)
            lanes.Children.Add(DbUi.Text(L.T("db.boardHint"), 13, DbUi.Secondary));
        foreach (var g in groups)
        {
            var lane = new StackPanel { Width = laneWidth, Spacing = ConceptATokens.CardGap, Padding = new Thickness(inset), CornerRadius = new CornerRadius(ConceptATokens.CardRadius + inset), Background = DbUi.Res("SubtleFillColorSecondaryBrush") };
            AutomationProperties.SetName(lane, g.Label.Length == 0 ? L.T("common.noValue") : g.Label);
            lane.Children.Add(DbUi.Row(8, DbUi.Chip(g.Label.Length == 0 ? L.T("common.noValue") : g.Label, g.Color, 13), DbUi.Text(g.Count.ToString(CultureInfo.InvariantCulture), 13, DbUi.Tertiary)));
            foreach (var row in Vm.Visible(g.Rows)) lane.Children.Add(CardFor(row, g.Key, laneWidth - 2 * inset, showCover: false));
            if (Vm.HiddenCount(g.Rows) is > 0 and var laneHidden) lane.Children.Add(LoadMoreButton(laneHidden));
            if (!ReadOnly)
            {
                var add = DbUi.Button(DbUi.Row(6, DbUi.Glyph(""), DbUi.Text(L.T("common.new"), 13, DbUi.Secondary)), (_, _) => Vm.AddRow(Vm.HasGroups ? g.Key : null), L.T("db.newIn", g.Label));
                add.HorizontalAlignment = HorizontalAlignment.Stretch;
                add.HorizontalContentAlignment = HorizontalAlignment.Left;
                lane.Children.Add(add);
                var key = g.Key;
                lane.AllowDrop = true;
                lane.DragOver += (_, e) => { if (e.DataView.Contains(StandardDataFormats.Text)) e.AcceptedOperation = DataPackageOperation.Move; };
                lane.Drop += async (_, e) =>
                {
                    if (!e.DataView.Contains(StandardDataFormats.Text)) return;
                    var deferral = e.GetDeferral();
                    try
                    {
                        var text = await e.DataView.GetTextAsync();
                        if (!text.StartsWith(RowDragPrefix, StringComparison.Ordinal)) return;
                        var parts = text[RowDragPrefix.Length..].Split('|');
                        if (parts.Length == 2 && Database is { } db) db.MoveRowToGroup(parts[0], parts[1], key);
                    }
                    catch (Exception ex)
                    {
                        Skalda.Core.Diagnostics.Log.Warning("Database board lane drop failed", ex);
                    }
                    finally
                    {
                        deferral.Complete();
                    }
                };
            }
            lanes.Children.Add(lane);
        }
        var boardScroller = new ScrollViewer
        {
            Content = lanes,
            HorizontalScrollBarVisibility = groups.Count > 2 ? ScrollBarVisibility.Visible : ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsHorizontalRailEnabled = true,
        };
        return boardScroller;
    }

    /// <summary>A card (board and gallery): optional cover, title, visible property values; click opens the row.</summary>
    private UIElement CardFor(RowViewModel row, string? groupKey, double width, bool showCover)
    {
        var stack = new StackPanel { Spacing = 4 };
        if (showCover && Vm.CardPreview != "none" && (row.Cover is not null || row.CoverImagePath is not null))
        {
            var coverHeight = Vm.CardSize switch { "small" => 90, "large" => 200, _ => 140 };
            stack.Children.Add(new Border
            {
                Height = coverHeight, CornerRadius = new CornerRadius(7, 7, 0, 0), Margin = new Thickness(-10, -10, -10, 4),
                Background = row.CoverImagePath is { } path && File.Exists(path)
                    ? new ImageBrush { ImageSource = new BitmapImage(new Uri(path)), Stretch = Stretch.UniformToFill }
                    : row.Cover is { } c && !c.StartsWith("asset:", StringComparison.Ordinal) ? Helpers.Bind.CoverBrush(c) : DbUi.Res("ControlAltFillColorSecondaryBrush"),
            });
        }
        var title = string.IsNullOrWhiteSpace(row.Title) ? L.T("common.untitled") : row.Title;
        var heading = DbUi.Text((row.Icon ?? "📄") + " " + title, 14, bold: true);
        heading.TextWrapping = TextWrapping.Wrap;
        heading.MaxLines = 2;
        stack.Children.Add(heading);
        foreach (var col in Vm.Columns.Where(c => !c.IsTitle))
        {
            var cell = row.Cell(col.Id);
            if (cell.IsEmpty && !cell.IsCheckbox) continue;
            stack.Children.Add(new CellView(cell, Vm.Cells, Vm.Dialogs, readOnly: true, compact: true) { Margin = new Thickness(-6, 0, 0, 0) });
        }
        var card = new Button
        {
            Content = stack, Width = width, MinHeight = showCover ? 80 : 44,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top,
            Padding = new Thickness(10, 10, 10, 10),
            Background = DbUi.Card, BorderBrush = DbUi.CardStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(ConceptATokens.CardRadius),
        };
        AutomationProperties.SetName(card, title);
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
            var add = new Button { Content = DbUi.Row(6, DbUi.Glyph(""), DbUi.Text(L.T("common.new"), 13, DbUi.Secondary)), Width = width, Height = 80, Background = DbUi.Transparent };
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
            var add = DbUi.Button(DbUi.Row(6, DbUi.Glyph(""), DbUi.Text(L.T("common.new"), 13, DbUi.Secondary)), (_, _) => { if (Vm.AddRow() is { } id) Vm.OpenRow(id); }, L.T("db.newRow"));
            list.Children.Add(add);
        }
        return list;
    }

    // ================================================================== calendar

    private UIElement PeriodBar(string title)
    {
        return DbUi.Row(4,
            DbUi.Text(title, 16, bold: true),
            DbUi.Button(DbUi.Glyph(""), (_, _) => Vm.PreviousPeriod(), L.T("common.previous"), "PreviousPeriod"),
            DbUi.Button(DbUi.Text(L.T("common.today"), 13), (_, _) => Vm.GoToToday(), L.T("common.today"), "TodayButton"),
            DbUi.Button(DbUi.Glyph(""), (_, _) => Vm.NextPeriod(), L.T("common.next"), "NextPeriod"));
    }

    private UIElement Calendar()
    {
        var root = new StackPanel { Spacing = 6 };
        root.Children.Add(PeriodBar(Vm.CalendarTitle));
        if (Vm.DateProperty is null)
        {
            root.Children.Add(DbUi.Text(L.T("db.calendarNeedsDate"), 13, DbUi.Secondary));
            return root;
        }
        var grid = new Grid();
        AutomationProperties.SetAutomationId(grid, "DatabaseCalendar");
        for (var i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var firstDay = (int)Vm.FirstDayOfWeek;
        var names = Enumerable.Range(0, 7).Select(i => L.Service.Culture.DateTimeFormat.AbbreviatedDayNames[(firstDay + i) % 7]).ToArray();
        for (var i = 0; i < 7; i++)
        {
            var h = DbUi.Text(names[i], 12, DbUi.Secondary);
            h.Margin = new Thickness(8, 6, 0, 6);
            Place(grid, h, 0, i);
        }
        for (var w = 0; w < Vm.Weeks.Count; w++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });
            for (var d = 0; d < 7; d++) Place(grid, DayCell(Vm.Weeks[w][d], d == 6), w + 1, d);
        }
        root.Children.Add(new Border
        {
            Child = grid, BorderBrush = DbUi.Divider, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(CoverGeometry.ShellCornerRadius),
        });

        return root;
    }

    private FrameworkElement DayCell(CalendarDay day, bool lastColumn)
    {
        var stack = new StackPanel { Spacing = 2, MinHeight = 96, Padding = new Thickness(4) };
        var number = DbUi.Text(day.DayText, 12, day.IsCurrentMonth ? null : DbUi.Tertiary, day.IsToday);
        var head = new Grid();
        head.Children.Add(number);
        number.Margin = new Thickness(4, 0, 0, 0);
        if (day.IsToday)
        {
            number.Foreground = DbUi.Res("AccentTextFillColorPrimaryBrush");
            number.FontSize = 14;
        }
        if (!ReadOnly)
        {
            var add = DbUi.Button(DbUi.Glyph("", 10), (_, _) => Vm.AddRow(date: day.Date), L.T("db.newOn", L.Service.FormatDate(day.Date, DateStyle.DayMonthShort)));
            add.HorizontalAlignment = HorizontalAlignment.Right;
            add.Padding = new Thickness(4, 0, 4, 0);
            add.Foreground = DbUi.Secondary;
            add.Opacity = 0.6;
            bool over = false;
            void RevealAdd() => add.Opacity = add.FocusState != FocusState.Unfocused || over ? 1 : 0.6;
            stack.PointerEntered += (_, _) => { over = true; RevealAdd(); };
            stack.PointerExited += (_, _) => { over = false; RevealAdd(); };
            add.GotFocus += (_, _) => RevealAdd();
            add.LostFocus += (_, _) => RevealAdd();
            add.Width = 32;
            head.Children.Add(add);
        }
        stack.Children.Add(head);
        foreach (var row in day.Rows.Take(4))
        {
            var label = DbUi.Text(row.Title, 12);
            label.TextWrapping = TextWrapping.Wrap;
            label.MaxLines = 2;
            var chip = DbUi.Button(label, (_, _) => Vm.OpenRow(row.PageId), row.Title, "CalendarItem", subtle: false);
            chip.Height = double.NaN;
            chip.CornerRadius = new CornerRadius(CoverGeometry.ShellInnerCornerRadius);
            chip.Background = DbUi.Card;
            chip.BorderBrush = DbUi.CardStroke;
            chip.BorderThickness = new Thickness(1);
            chip.HorizontalAlignment = HorizontalAlignment.Stretch;
            chip.HorizontalContentAlignment = HorizontalAlignment.Left;
            chip.Padding = new Thickness(6, 4, 6, 4);
            if (!ReadOnly)
            {
                chip.CanDrag = true;
                chip.DragStarting += (_, e) => e.Data.SetText(RowDragPrefix + row.PageId + "|");
            }
            stack.Children.Add(chip);
        }
        if (day.Rows.Count > 4)
        {
            var count = L.T("db.moreCount", day.Rows.Count - 4);
            var menu = new MenuFlyout();
            foreach (var row in day.Rows.Skip(4))
            {
                var item = new MenuFlyoutItem { Text = row.Title };
                item.Click += (_, _) => Vm.OpenRow(row.PageId);
                menu.Items.Add(item);
            }
            var more = new Button { Content = DbUi.Text(count, 12, DbUi.Secondary), Flyout = menu, MinWidth = 32 };
            Helpers.Toolbar.Subtle(more);
            AutomationProperties.SetAutomationId(more, "CalendarMore");
            AutomationProperties.SetName(more, count);
            stack.Children.Add(more);
        }
        var border = new Border
        {
            Child = stack, BorderBrush = DbUi.Divider, BorderThickness = new Thickness(0, 1, lastColumn ? 0 : 1, 0),
            Background = day.IsToday ? DbUi.Res("SubtleFillColorSecondaryBrush") : day.IsCurrentMonth ? DbUi.Transparent : DbUi.Res("ControlAltFillColorSecondaryBrush"),
            AllowDrop = !ReadOnly,
        };
        AutomationProperties.SetName(border, day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        border.DragOver += (_, e) => { if (e.DataView.Contains(StandardDataFormats.Text)) e.AcceptedOperation = DataPackageOperation.Move; };
        border.Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.Text)) return;
            var deferral = e.GetDeferral();
            try
            {
                var text = await e.DataView.GetTextAsync();
                if (text.StartsWith(RowDragPrefix, StringComparison.Ordinal) && Database is { } db)
                    db.MoveRowToDate(text[RowDragPrefix.Length..].Split('|')[0], day.Date);
            }
            catch (Exception ex)
            {
                Skalda.Core.Diagnostics.Log.Warning("Database calendar drop failed", ex);
            }
            finally
            {
                deferral.Complete();
            }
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
        root.Children.Add(PeriodBar($"{L.Service.FormatDate(Vm.TimelineStart, DateStyle.DayMonthShort)} – {L.Service.FormatDate(end, DateStyle.Medium)}"));
        if (Vm.DateProperty is null)
        {
            root.Children.Add(DbUi.Text(L.T("db.timelineNeedsDate"), 13, DbUi.Secondary));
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
            var label = DbUi.Text(d.Day == 1 || i == 0 ? L.Service.FormatDate(d, DateStyle.DayMonthShort) : d.Day.ToString(CultureInfo.InvariantCulture), 11,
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
            var empty = DbUi.Text(L.T("db.noRowsPeriod"), 13, DbUi.Secondary);
            empty.Margin = new Thickness(6, 10, 0, 10);
            Place(grid, empty, 1, 0);
            Grid.SetColumnSpan(empty, 12);
        }
        root.Children.Add(new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Auto, VerticalScrollMode = ScrollMode.Disabled });
        return root;
    }
}

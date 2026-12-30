using System.Collections.ObjectModel;
using Skalda.Core.Localization;
using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Ordering;

namespace Skalda.ViewModels.Databases;

public sealed record ViewTab(string Id, string Name, string Type)
{
    public string Glyph => Type switch
    {
        ViewTypes.Board => "",
        ViewTypes.Gallery => "",
        ViewTypes.List => "",
        ViewTypes.Calendar => "",
        ViewTypes.Timeline => "",
        _ => "",
    };
}

/// <summary>A visible property in the current view (table column / card line).</summary>
public sealed record ColumnViewModel(DbProperty Property, double Width, string CalcFunction, string CalcText)
{
    public string Id => Property.Id;
    public string Name => Property.Name;
    public string Glyph => DisplayFormat.TypeGlyph(Property.Type);
    public bool IsTitle => Property.Type == PropertyTypes.Title;
}

/// <summary>A row with its cells for the visible properties (plus every property for filtering UIs).</summary>
public sealed class RowViewModel
{
    internal RowViewModel(QueryRow row, IReadOnlyList<DbProperty> all)
    {
        PageId = row.PageId;
        Title = row.Title.Length == 0 ? L.T("common.untitled") : row.Title;
        Icon = row.Icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal) ? i : null;
        Cover = row.Cover;
        Cells = all.ToDictionary(p => p.Id, p => new CellViewModel(row.PageId, p, row[p.Id]));
    }

    public string PageId { get; }
    public string Title { get; }
    public string? Icon { get; }
    public string? Cover { get; }
    /// <summary>Cover image path for gallery cards (page cover asset or first image of the preview files property).</summary>
    public string? CoverImagePath { get; internal set; }
    public IReadOnlyDictionary<string, CellViewModel> Cells { get; }
    public CellViewModel Cell(string propertyId) => Cells[propertyId];
}

public sealed record GroupViewModel(string Key, string Label, string Color, IReadOnlyList<RowViewModel> Rows, IReadOnlyDictionary<string, string> Calcs)
{
    public int Count => Rows.Count;
}

public sealed record CalendarDay(DateTime Date, bool IsCurrentMonth, bool IsToday, IReadOnlyList<RowViewModel> Rows)
{
    public string DayText => Date.Day.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A bar on the timeline: columns are days from <see cref="DatabaseViewModel.TimelineStart"/>.</summary>
public sealed record TimelineItem(RowViewModel Row, int StartIndex, int Length, bool ClippedStart, bool ClippedEnd);

/// <summary>One condition of the (flat) filter editor.</summary>
public sealed record FilterRule(string PropertyId, string Op, string Value);

/// <summary>
/// A database (full page, inline block or linked view): its views, the rows of the selected view, and every
/// schema/view/row edit. Edits are undoable steps on the window's editor; the view model refreshes from the
/// workspace's Changed event (through the owning tab or page editor).
/// </summary>
public sealed partial class DatabaseViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private ViewConfig _config = new();
    private string? _selectedViewId;

    public DatabaseViewModel(MainViewModel main, string databaseId, string? ownerBlock = null)
    {
        _main = main;
        DatabaseId = databaseId;
        OwnerBlock = ownerBlock;
        Cells = new CellEditor(main, () => IsReadOnly);
        _selectedViewId = main.SavedDatabaseView(ownerBlock ?? databaseId); // the view shown in the last session

        var today = Db.ToLocalNow().Date;
        CalendarMonth = new DateTime(today.Year, today.Month, 1);
        TimelineStart = today.AddDays(-7);
        Refresh();
    }

    public string DatabaseId { get; }
    /// <summary>The linked_view block whose views are shown (null = the database's own views).</summary>
    public string? OwnerBlock { get; }
    public bool IsLinked => OwnerBlock is not null;
    public CellEditor Cells { get; }
    public IDialogService Dialogs => _main.Dialogs;

    public ObservableCollection<ViewTab> Views { get; } = [];

    /// <summary>The window, for layout (compact toolbars, frozen column) and language changes.</summary>
    public MainViewModel Main => _main;
    public IReadOnlyList<DbProperty> AllProperties { get; private set; } = [];
    public IReadOnlyList<ColumnViewModel> Columns { get; private set; } = [];
    public IReadOnlyList<RowViewModel> Rows { get; private set; } = [];
    public IReadOnlyList<GroupViewModel> Groups { get; private set; } = [];
    public IReadOnlyList<IReadOnlyList<CalendarDay>> Weeks { get; private set; } = [];
    public IReadOnlyList<TimelineItem> TimelineItems { get; private set; } = [];
    public IReadOnlyList<FilterRule> FilterRules { get; private set; } = [];
    public IReadOnlyList<SortSpec> Sorts => _config.Sorts;
    public GroupSpec? Group => _config.Group;
    public ViewConfig Config => _config;

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial ViewTab? SelectedView { get; set; }
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool IsReadOnly { get; set; }
    [ObservableProperty] public partial bool IsAvailable { get; set; } = true;
    [ObservableProperty] public partial bool FilterMatchAny { get; set; }
    [ObservableProperty] public partial bool IsFilterAdvanced { get; set; }
    [ObservableProperty] public partial DateTime CalendarMonth { get; set; }
    [ObservableProperty] public partial DateTime TimelineStart { get; set; }
    /// <summary>Incremented after every refresh; code-built views rebuild when it changes.</summary>
    [ObservableProperty] public partial int Version { get; set; }

    public const int TimelineDays = 42;
    public string ViewType => SelectedView?.Type ?? ViewTypes.Table;
    public bool HasGroups => Groups.Count > 0;
    public int RowCount => Rows.Count;
    public string CalendarTitle => L.Service.FormatDate(CalendarMonth, DateStyle.MonthYear);
    public DayOfWeek FirstDayOfWeek => _main.Settings.WeekStartIndex switch
    {
        1 => DayOfWeek.Sunday,
        2 => DayOfWeek.Saturday,
        _ => DayOfWeek.Monday,
    };
    public string? DateProperty => _config.DateProperty;
    public string? EndDateProperty => _config.EndDateProperty;
    public string CardPreview => _config.Card?.Preview ?? (ViewType == ViewTypes.Gallery ? "page_cover" : "none");
    public string CardSize => _config.Card?.Size ?? "medium";
    public bool HasActiveFilter => _config.Filter is not null;

    private DatabaseService Db => _main.Workspace.Databases;
    private Skalda.Core.Editing.Editor Editor => _main.Editor;

    partial void OnSelectedViewChanged(ViewTab? value)
    {
        if (value is not null && value.Id != _selectedViewId)
        {
            _selectedViewId = value.Id;
            RowLimit = RowPageSize;
            Refresh();
        }
        if (value is not null) _main.ReportDatabaseView(OwnerBlock ?? DatabaseId, value.Id);

    }

    partial void OnSearchChanged(string value) { RowLimit = RowPageSize; Refresh(); }

    // ================================================================== paging

    /// <summary>
    /// Rows shown per list, board lane, table or group before "Load more". Views are built from real controls,
    /// so showing every row of a large database would freeze the window (like Notion, rows load in pages).
    /// Counts and calculations always cover all rows.
    /// </summary>
    public const int RowPageSize = 50;

    public int RowLimit { get; private set; } = RowPageSize;

    /// <summary>The first <see cref="RowLimit"/> rows of a list.</summary>
    public IReadOnlyList<RowViewModel> Visible(IReadOnlyList<RowViewModel> rows) => rows.Count <= RowLimit ? rows : rows.Take(RowLimit).ToList();

    /// <summary>How many rows of a list are not shown yet.</summary>
    public int HiddenCount(IReadOnlyList<RowViewModel> rows) => Math.Max(0, rows.Count - RowLimit);

    [RelayCommand]
    public void LoadMoreRows()
    {
        RowLimit += RowPageSize;
        Version++;
    }
    partial void OnCalendarMonthChanged(DateTime value) { OnPropertyChanged(nameof(CalendarTitle)); Refresh(); }
    partial void OnTimelineStartChanged(DateTime value) => Refresh();

    // ================================================================== loading

    private HashSet<string> _rowIds = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether a committed change can alter what this database shows. Every database operation touches the
    /// database id; new, moved or trashed rows touch a page whose parent is the database. Relations and rollups
    /// show data from other databases, so those databases refresh on any change. Null (no change known) = yes.
    /// </summary>
    public bool IsAffectedBy(Skalda.Core.ChangeSet? change)
    {
        if (change is null || !IsAvailable) return true;
        if (AllProperties.Any(p => p.Type is PropertyTypes.Relation or PropertyTypes.Rollup)) return true;
        foreach (var id in change.Pages.Concat(change.Blocks))
        {
            if (id == DatabaseId || id == OwnerBlock || _rowIds.Contains(id)) return true;
            var b = _main.Workspace.Blocks.Get(id, includeDeleted: true);
            if (b is null || b.ParentId == DatabaseId) return true;
        }
        return false;
    }

    public void Refresh()
    {
        var block = _main.Workspace.Blocks.Get(DatabaseId);
        if (block is not { Type: BlockTypes.Database })
        {
            IsAvailable = false;
            Rows = []; Groups = []; Columns = [];
            Version++;
            return;
        }
        IsAvailable = true;
        Title = _main.Workspace.Blocks.GetTitle(DatabaseId);

        var views = OwnerBlock is null ? Db.GetViews(DatabaseId) : Db.GetViewsOwnedBy(OwnerBlock);
        SyncViews(views);
        var view = views.FirstOrDefault(v => v.Id == _selectedViewId) ?? views.FirstOrDefault();
        _selectedViewId = view?.Id;
        var tab = view is null ? null : Views.First(v => v.Id == view.Id);
        if (!Equals(SelectedView, tab)) SelectedView = tab; // also after a rename or type change of the same view
        _config = view?.Config ?? new ViewConfig();

        AllProperties = Db.GetProperties(DatabaseId);
        var type = view?.Type ?? ViewTypes.Table;
        QueryOptions options = new(Search: string.IsNullOrWhiteSpace(Search) ? null : Search);
        if (type == ViewTypes.Calendar)
        {
            var (first, last) = CalendarRange();
            options = options with { WindowStart = first, WindowEnd = last };
        }
        else if (type == ViewTypes.Timeline)
        {
            options = options with { WindowStart = TimelineStart, WindowEnd = TimelineStart.AddDays(TimelineDays - 1) };
        }

        var result = Db.Query(DatabaseId, _config, options);
        var layout = _config.Layout(AllProperties, type);
        Columns = layout.Where(l => l.Visible).Select(l =>
        {
            var calcFn = _config.Calcs.GetValueOrDefault(l.Property.Id) ?? "";
            return new ColumnViewModel(l.Property, l.Width ?? (l.Property.Type == PropertyTypes.Title ? 260 : 180),
                calcFn, CalcText(result.Calculations, l.Property, calcFn));
        }).ToList();

        var map = result.Rows.ToDictionary(r => r.PageId, r => MakeRow(r));
        _rowIds = new HashSet<string>(map.Keys, StringComparer.Ordinal);
        Rows = result.Rows.Select(r => map[r.PageId]).ToList();
        Groups = result.Groups?.Select(g => new GroupViewModel(g.Key, g.Label, g.Color ?? "default", g.Rows.Select(r => map[r.PageId]).ToList(),
            AllProperties.Where(p => g.Calculations.ContainsKey(p.Id)).ToDictionary(p => p.Id, p => CalcText(g.Calculations, p, _config.Calcs.GetValueOrDefault(p.Id))))).ToList() ?? [];
        BuildFilterRules();
        if (type == ViewTypes.Calendar) BuildCalendar();
        if (type == ViewTypes.Timeline) BuildTimeline();

        OnPropertyChanged(nameof(ViewType));
        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(RowCount));
        OnPropertyChanged(nameof(Sorts));
        OnPropertyChanged(nameof(Group));
        OnPropertyChanged(nameof(DateProperty));
        OnPropertyChanged(nameof(EndDateProperty));
        OnPropertyChanged(nameof(CardPreview));
        OnPropertyChanged(nameof(HasActiveFilter));
        Version++;
    }

    private RowViewModel MakeRow(QueryRow r)
    {
        var row = new RowViewModel(r, AllProperties);
        var assets = _main.Workspace.Assets;
        if (CardPreview == "page_cover" && assets.Resolve(r.Cover) is { } cover) row.CoverImagePath = assets.GetPath(cover);
        else if (CardPreview is not ("none" or "page_cover" or "page_content") && Db.GetValueJson(r.PageId, CardPreview) is { } json
            && JsonNode.Parse(json) is JsonArray files)
        {
            foreach (var f in files.OfType<JsonObject>())
            {
                if (assets.Resolve(f["ref"]?.GetValue<string>()) is { } a && a.Mime.StartsWith("image/", StringComparison.Ordinal))
                {
                    row.CoverImagePath = assets.GetPath(a);
                    break;
                }
            }
        }
        return row;
    }

    private void SyncViews(IReadOnlyList<DbView> views)
    {
        var tabs = views.Select(v => new ViewTab(v.Id, v.Name, v.Type)).ToList();
        if (Views.SequenceEqual(tabs)) return;
        var keep = _selectedViewId;
        Views.Clear();
        foreach (var t in tabs) Views.Add(t);
        _selectedViewId = keep;
    }

    internal static string CalcText(IReadOnlyDictionary<string, Value> calcs, DbProperty p, string? calcFn)
    {
        if (!calcs.TryGetValue(p.Id, out var v)) return "";
        if (v is NumberValue n)
        {
            var fmt = calcFn switch
            {
                Aggregates.CountAll or Aggregates.CountValues or Aggregates.CountUnique
                    or Aggregates.CountEmpty or Aggregates.CountNotEmpty
                    or Aggregates.Checked or Aggregates.Unchecked or Aggregates.DateRange => "number",
                Aggregates.PercentEmpty or Aggregates.PercentNotEmpty
                    or Aggregates.PercentChecked or Aggregates.PercentUnchecked => "percent",
                _ => p.Type == PropertyTypes.Number ? p.NumberFormat : "number",
            };
            return DisplayFormat.Number(n.Number, fmt);
        }
        return DisplayFormat.Text(v, p);
    }

    // ================================================================== views

    [RelayCommand]
    public void AddView(string type)
    {
        if (IsReadOnly) return;
        var name = L.T("db.view." + type);
        string? id = null;
        if (Run(() => id = Db.AddView(Editor, DatabaseId, name, type, ownerBlock: OwnerBlock)))
        {
            _selectedViewId = id;
            Refresh();
        }
    }

    public void RenameView(string viewId, string name)
    {
        if (!string.IsNullOrWhiteSpace(name)) Run(() => Db.RenameView(Editor, viewId, name.Trim()));
    }

    public void ChangeViewType(string type)
    {
        if (_selectedViewId is { } id) Run(() => Db.ChangeViewType(Editor, id, type));
    }

    public void DeleteView(string viewId) => Run(() => Db.RemoveView(Editor, viewId));

    private void UpdateConfig(Action<ViewConfig> change, string? label = null)
    {
        if (IsReadOnly || _selectedViewId is not { } id) return;
        var cfg = ViewConfig.Parse(_config.ToJson());
        change(cfg);
        if (cfg.ToJson() == _config.ToJson()) return;
        Run(() => Db.UpdateViewConfig(Editor, id, cfg));
    }

    // ================================================================== layout

    public void SetPropertyVisible(string propertyId, bool visible) => UpdateConfig(cfg =>
    {
        EnsureLayout(cfg);
        var i = cfg.Properties.FindIndex(p => p.Id == propertyId);
        if (i >= 0) cfg.Properties[i] = cfg.Properties[i] with { Visible = visible };
    });

    public void SetColumnWidth(string propertyId, double width) => UpdateConfig(cfg =>
    {
        EnsureLayout(cfg);
        var i = cfg.Properties.FindIndex(p => p.Id == propertyId);
        if (i >= 0) cfg.Properties[i] = cfg.Properties[i] with { Width = Math.Clamp(Math.Round(width), 80, 800) };
    });

    /// <summary>Moves a property in the view's property order.</summary>
    public void MoveProperty(string propertyId, int toIndex) => UpdateConfig(cfg =>
    {
        EnsureLayout(cfg);
        var i = cfg.Properties.FindIndex(p => p.Id == propertyId);
        if (i < 0) return;
        var item = cfg.Properties[i];
        cfg.Properties.RemoveAt(i);
        cfg.Properties.Insert(Math.Clamp(toIndex, 0, cfg.Properties.Count), item);
    });

    /// <summary>Materializes the full property layout so edits keep the order and visibility of the others.</summary>
    private void EnsureLayout(ViewConfig cfg) =>
        cfg.Properties = cfg.Layout(AllProperties, ViewType).Select(l => new ViewProperty(l.Property.Id, l.Visible, l.Width)).ToList();

    /// <summary>All properties with their visibility in this view (for the "Properties" menu).</summary>
    public IReadOnlyList<(DbProperty Property, bool Visible)> PropertyLayout() =>
        _config.Layout(AllProperties, ViewType).Select(l => (l.Property, l.Visible)).ToList();

    public void SetCalculation(string propertyId, string? function) => UpdateConfig(cfg =>
    {
        if (string.IsNullOrEmpty(function)) cfg.Calcs.Remove(propertyId);
        else cfg.Calcs[propertyId] = function;
    });

    /// <summary>Calculation functions that make sense for a property type.</summary>
    public static IReadOnlyList<(string Id, string Label)> CalculationsFor(string type)
    {
        var common = new List<(string, string)>
        {
            (Aggregates.CountAll, L.T("calc.countAll")), (Aggregates.CountValues, L.T("calc.countValues")), (Aggregates.CountUnique, L.T("calc.countUnique")),
            (Aggregates.CountEmpty, L.T("calc.countEmpty")), (Aggregates.CountNotEmpty, L.T("calc.countNotEmpty")),
            (Aggregates.PercentEmpty, L.T("calc.percentEmpty")), (Aggregates.PercentNotEmpty, L.T("calc.percentNotEmpty")),
        };
        switch (type)
        {
            case PropertyTypes.Number:
            case PropertyTypes.Formula:
            case PropertyTypes.Rollup:
                common.AddRange([(Aggregates.Sum, L.T("calc.sum")), (Aggregates.Average, L.T("calc.average")), (Aggregates.Median, L.T("calc.median")),
                    (Aggregates.Min, L.T("calc.min")), (Aggregates.Max, L.T("calc.max")), (Aggregates.Range, L.T("calc.range"))]);
                break;
            case PropertyTypes.Date:
            case PropertyTypes.CreatedTime:
            case PropertyTypes.LastEditedTime:
                common.AddRange([(Aggregates.Earliest, L.T("calc.earliest")), (Aggregates.Latest, L.T("calc.latest")), (Aggregates.DateRange, L.T("calc.dateRange"))]);
                break;
            case PropertyTypes.Checkbox:
                return [(Aggregates.CountAll, L.T("calc.countAll")), (Aggregates.Checked, L.T("calc.checked")), (Aggregates.Unchecked, L.T("calc.unchecked")),
                    (Aggregates.PercentChecked, L.T("calc.percentChecked")), (Aggregates.PercentUnchecked, L.T("calc.percentUnchecked"))];
        }
        return common;
    }

    public void SetCardPreview(string preview) => UpdateConfig(cfg => { cfg.Card ??= new CardSpec(); cfg.Card.Preview = preview; });
    public void SetCardSize(string size) => UpdateConfig(cfg => { cfg.Card ??= new CardSpec(); cfg.Card.Size = size; });
    public void SetDateProperty(string? propertyId) => UpdateConfig(cfg => cfg.DateProperty = propertyId);
    public void SetEndDateProperty(string? propertyId) => UpdateConfig(cfg => cfg.EndDateProperty = propertyId);

    // ================================================================== sorts and grouping

    public void AddSort(string propertyId, bool descending = false) => UpdateConfig(cfg =>
    {
        cfg.Sorts.RemoveAll(s => s.Property == propertyId);
        cfg.Sorts.Add(new SortSpec(propertyId, descending ? SortSpec.Descending : SortSpec.Ascending));
    });

    public void SetSort(int index, string propertyId, bool descending) => UpdateConfig(cfg =>
    {
        if (index >= 0 && index < cfg.Sorts.Count) cfg.Sorts[index] = new SortSpec(propertyId, descending ? SortSpec.Descending : SortSpec.Ascending);
    });

    public void RemoveSort(int index) => UpdateConfig(cfg => { if (index >= 0 && index < cfg.Sorts.Count) cfg.Sorts.RemoveAt(index); });
    public void ClearSorts() => UpdateConfig(cfg => cfg.Sorts.Clear());

    public void SetGroupBy(string? propertyId) => UpdateConfig(cfg =>
        cfg.Group = propertyId is null ? null : new GroupSpec { Property = propertyId, HideEmpty = cfg.Group?.HideEmpty ?? false });

    public void SetHideEmptyGroups(bool hide) => UpdateConfig(cfg => { if (cfg.Group is not null) cfg.Group.HideEmpty = hide; });
    public void SetGroupGranularity(string granularity) => UpdateConfig(cfg => { if (cfg.Group is not null) cfg.Group.Granularity = granularity; });

    // ================================================================== filters

    /// <summary>Filter operators offered for a property type (id, label).</summary>
    public static IReadOnlyList<(string Op, string Label)> OperatorsFor(string type)
    {
        (string, string) O(string op) => (op, OperatorLabel(op));
        return type switch
        {
            PropertyTypes.Number => [O(FilterOps.Equals_), O(FilterOps.DoesNotEqual), O(FilterOps.GreaterThan), O(FilterOps.LessThan),
                O(FilterOps.GreaterThanOrEqual), O(FilterOps.LessThanOrEqual), O(FilterOps.IsEmpty), O(FilterOps.IsNotEmpty)],
            PropertyTypes.Select or PropertyTypes.Status => [O(FilterOps.Equals_), O(FilterOps.DoesNotEqual), O(FilterOps.IsEmpty), O(FilterOps.IsNotEmpty)],
            PropertyTypes.MultiSelect or PropertyTypes.Relation or PropertyTypes.Files =>
                [O(FilterOps.Contains), O(FilterOps.DoesNotContain), O(FilterOps.IsEmpty), O(FilterOps.IsNotEmpty)],
            PropertyTypes.Date or PropertyTypes.CreatedTime or PropertyTypes.LastEditedTime =>
                [O(FilterOps.Equals_), O(FilterOps.Before), O(FilterOps.After), O(FilterOps.OnOrBefore), O(FilterOps.OnOrAfter),
                 O(FilterOps.IsWithin), O(FilterOps.IsEmpty), O(FilterOps.IsNotEmpty)],
            PropertyTypes.Checkbox => [O(FilterOps.Equals_)],
            PropertyTypes.Formula or PropertyTypes.Rollup => [O(FilterOps.Contains), O(FilterOps.Equals_), O(FilterOps.DoesNotEqual),
                O(FilterOps.GreaterThan), O(FilterOps.LessThan), O(FilterOps.IsEmpty), O(FilterOps.IsNotEmpty)],
            _ => [O(FilterOps.Contains), O(FilterOps.DoesNotContain), O(FilterOps.Equals_), O(FilterOps.DoesNotEqual),
                O(FilterOps.StartsWith), O(FilterOps.EndsWith), O(FilterOps.IsEmpty), O(FilterOps.IsNotEmpty)],
        };
    }

    public static string OperatorLabel(string op) => op switch
    {
        FilterOps.Equals_ => L.T("op.is"),
        FilterOps.DoesNotEqual => L.T("op.isNot"),
        FilterOps.Contains => L.T("op.contains"),
        FilterOps.DoesNotContain => L.T("op.notContains"),
        FilterOps.StartsWith => L.T("op.startsWith"),
        FilterOps.EndsWith => L.T("op.endsWith"),
        FilterOps.IsEmpty => L.T("op.isEmpty"),
        FilterOps.IsNotEmpty => L.T("op.isNotEmpty"),
        FilterOps.GreaterThan => ">",
        FilterOps.LessThan => "<",
        FilterOps.GreaterThanOrEqual => "≥",
        FilterOps.LessThanOrEqual => "≤",
        FilterOps.Before => L.T("op.before"),
        FilterOps.After => L.T("op.after"),
        FilterOps.OnOrBefore => L.T("op.onOrBefore"),
        FilterOps.OnOrAfter => L.T("op.onOrAfter"),
        FilterOps.IsWithin => L.T("op.within"),
        _ => op,
    };

    public static bool OperatorNeedsValue(string op) => op is not (FilterOps.IsEmpty or FilterOps.IsNotEmpty);

    /// <summary>Reads the stored filter as a flat list of conditions when it is one AND/OR group (else "advanced").</summary>
    private void BuildFilterRules()
    {
        var rules = new List<FilterRule>();
        var advanced = false;
        var any = false;
        var f = _config.Filter as JsonObject;
        IEnumerable<JsonNode?> items = f is null ? [] : f["and"] is JsonArray and ? and : f["or"] is JsonArray or ? Set(or, out any) : [f];
        foreach (var n in items)
        {
            if (n is JsonObject o && o["property"] is JsonValue p && o["op"] is JsonValue op)
                rules.Add(new FilterRule(p.GetValue<string>(), op.GetValue<string>(), o["value"] is JsonValue v ? v.ToString() : ""));
            else advanced = true;
        }
        FilterRules = rules;
        IsFilterAdvanced = advanced;
        FilterMatchAny = any;
        OnPropertyChanged(nameof(FilterRules));
        static IEnumerable<JsonNode?> Set(JsonArray a, out bool flag) { flag = true; return a; }
    }

    private void SaveFilter(IReadOnlyList<FilterRule> rules, bool matchAny) => UpdateConfig(cfg =>
    {
        if (rules.Count == 0) { cfg.Filter = null; return; }
        var nodes = rules.Select(r => (JsonNode)Filters.Where(r.PropertyId, r.Op, FilterValue(r))).ToArray();
        cfg.Filter = matchAny ? Filters.Or(nodes) : Filters.And(nodes);
    });

    private JsonNode? FilterValue(FilterRule r)
    {
        if (!OperatorNeedsValue(r.Op)) return null;
        var type = AllProperties.FirstOrDefault(p => p.Id == r.PropertyId)?.Type;
        if (type == PropertyTypes.Checkbox) return JsonValue.Create(r.Value is "true" or "True" or "1");
        if (type == PropertyTypes.Number && CellEditor.TryParseNumber(r.Value, out var n)) return JsonValue.Create(n);
        return JsonValue.Create(r.Value);
    }

    public void AddFilter(string propertyId)
    {
        if (IsFilterAdvanced) { _main.ShowError(L.T("db.err.advancedFilter")); return; }
        var type = AllProperties.FirstOrDefault(p => p.Id == propertyId)?.Type ?? PropertyTypes.Text;
        var op = OperatorsFor(type)[0].Op;
        SaveFilter([.. FilterRules, new FilterRule(propertyId, op, type == PropertyTypes.Checkbox ? "true" : "")], FilterMatchAny);
    }

    public void UpdateFilter(int index, FilterRule rule)
    {
        if (IsFilterAdvanced || index < 0 || index >= FilterRules.Count) return;
        var list = FilterRules.ToList();
        var type = AllProperties.FirstOrDefault(p => p.Id == rule.PropertyId)?.Type ?? PropertyTypes.Text;
        if (!OperatorsFor(type).Any(o => o.Op == rule.Op)) rule = rule with { Op = OperatorsFor(type)[0].Op };
        list[index] = rule;
        SaveFilter(list, FilterMatchAny);
    }

    public void RemoveFilter(int index)
    {
        if (IsFilterAdvanced || index < 0 || index >= FilterRules.Count) return;
        var list = FilterRules.ToList();
        list.RemoveAt(index);
        SaveFilter(list, FilterMatchAny);
    }

    public void SetFilterMatchAny(bool any) { if (!IsFilterAdvanced) SaveFilter(FilterRules, any); }
    public void ClearFilter() => UpdateConfig(cfg => cfg.Filter = null);

    // ================================================================== schema

    /// <summary>Adds a property (relations target this database until configured; rollups need a relation).</summary>
    public string? AddProperty(string type, string? name = null)
    {
        if (IsReadOnly) return null;
        name ??= UniqueName(DisplayFormat.TypeLabel(type));
        string? id = null;
        Run(() =>
        {
            if (type == PropertyTypes.Relation)
            {
                id = Db.AddRelation(Editor, DatabaseId, name, DatabaseId).PropertyId;
                return;
            }
            JsonObject? config = null;
            if (type == PropertyTypes.Rollup)
            {
                var rel = AllProperties.FirstOrDefault(p => p.Type == PropertyTypes.Relation)
                    ?? throw new InvalidOperationException(L.T("db.error.rollupNeedsRelation"));
                var targetTitle = Db.GetTitleProperty(rel.Relation!.DatabaseId);
                config = PropertyConfig.Rollup(rel.Id, targetTitle.Id, Aggregates.CountAll);
            }
            id = Db.AddProperty(Editor, DatabaseId, name, type, config);
            if (_config.Properties.Count > 0) SetPropertyVisible(id, true);
        });
        return id;
    }

    /// <summary>A two-way relation to another database.</summary>
    public string? AddRelation(string targetDatabaseId, bool twoWay, string? name = null)
    {
        string? id = null;
        Run(() => id = Db.AddRelation(Editor, DatabaseId, name ?? UniqueName(_main.Workspace.Blocks.GetTitle(targetDatabaseId) is { Length: > 0 } t ? t : L.T("db.related")),
            targetDatabaseId, twoWay).PropertyId);
        return id;
    }

    private string UniqueName(string baseName)
    {
        var names = AllProperties.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(baseName)) return baseName;
        for (var i = 2; ; i++) if (!names.Contains($"{baseName} {i}")) return $"{baseName} {i}";
    }

    public void RenameProperty(string propertyId, string name)
    {
        if (!string.IsNullOrWhiteSpace(name)) Run(() => Db.RenameProperty(Editor, propertyId, name.Trim()));
    }

    public async Task ConfirmPropertyChangeAsync(string propertyId, string type)
    {
        if (IsReadOnly) return;
        var count = Db.CountClearedValues(propertyId, type);
        if (count > 0 && !await _main.Dialogs.ConfirmAsync(L.T("db.changeType"),
            L.T("db.clearValues", count), L.T("common.ok"))) return;
        ChangePropertyType(propertyId, type);
    }

    public void ChangePropertyType(string propertyId, string type)
    {
        Run(() =>
        {
            JsonObject? config = type == PropertyTypes.Relation ? PropertyConfig.Relation(DatabaseId) : null;
            if (type == PropertyTypes.Rollup) throw new InvalidOperationException(L.T("db.error.rollupCannotConvert"));
            Db.ChangePropertyType(Editor, propertyId, type, config);
        });
    }

    public async Task DeletePropertyAsync(string propertyId)
    {
        if (IsReadOnly) return;
        var p = Db.GetProperty(propertyId);
        if (p is null || p.Type == PropertyTypes.Title) return;
        if (!await _main.Dialogs.ConfirmAsync(L.T("db.confirmProperty.title"), L.T("db.confirmProperty.body", p.Name), L.T("common.delete"))) return;
        Run(() => Db.RemoveProperty(Editor, propertyId));
    }

    public void SetNumberFormat(string propertyId, string format)
    {
        if (Db.GetProperty(propertyId) is not { Type: PropertyTypes.Number } p) return;
        var cfg = p.Config;
        cfg["format"] = format;
        Run(() => Db.UpdatePropertyConfig(Editor, propertyId, cfg));
    }

    public void SetFormula(string propertyId, string expression)
    {
        if (Db.GetProperty(propertyId) is not { Type: PropertyTypes.Formula }) return;
        var check = Skalda.Core.Formulas.FormulaEngine.Check(expression);
        if (!check.IsValid && expression.Trim().Length > 0) _main.ShowError(L.T("db.err.formula", check.Error, check.Position + 1));
        Run(() => Db.UpdatePropertyConfig(Editor, propertyId, PropertyConfig.Formula(expression)));
    }

    public void SetRollup(string propertyId, string relationPropertyId, string targetPropertyId, string function) =>
        Run(() => Db.UpdatePropertyConfig(Editor, propertyId, PropertyConfig.Rollup(relationPropertyId, targetPropertyId, function)));

    public void SetRelationTarget(string propertyId, string targetDatabaseId)
    {
        if (Db.GetProperty(propertyId) is not { Type: PropertyTypes.Relation }) return;
        Run(() => Db.UpdatePropertyConfig(Editor, propertyId, PropertyConfig.Relation(targetDatabaseId)));
    }

    public void AddOption(string propertyId, string name, string color = "default") =>
        Run(() => Db.AddOption(Editor, propertyId, name, color));

    public void RemoveOption(string propertyId, string optionId) => Run(() => Db.RemoveOption(Editor, propertyId, optionId));

    /// <summary>Properties of another database (rollup targets).</summary>
    public IReadOnlyList<DbProperty> PropertiesOf(string databaseId) => Db.GetProperties(databaseId);

    /// <summary>Other databases in the workspace (relation targets).</summary>
    public IReadOnlyList<(string Id, string Title)> OtherDatabases() =>
        _main.Workspace.Blocks.GetPageTree().Where(p => p.IsDatabase).Select(p => (p.Id, p.Title.Length == 0 ? L.T("common.untitled") : p.Title)).ToList();

    public void SetTitle(string title)
    {
        var meta = _main.Workspace.Blocks.GetPageMeta(DatabaseId);
        if (meta is null || IsReadOnly) return;
        title = title.Trim();
        if (title != meta.Title) Run(() => Editor.Commit([new SetPageMeta(DatabaseId, meta with { Title = title })], "Rename database"));
    }

    // ================================================================== rows

    /// <summary>Adds a row. In a group (board column), the row gets that group's value; on a date, the date.</summary>
    public string? AddRow(string? groupKey = null, DateTime? date = null, string? title = null)
    {
        if (IsReadOnly) return null;
        var values = new Dictionary<string, JsonNode?>();
        if (groupKey is not null && GroupValue(groupKey) is { } gv) values[_config.Group!.Property] = gv;
        if (date is not null && _config.DateProperty is { } dp && Db.GetProperty(dp) is { Type: PropertyTypes.Date })
            values[dp] = Skalda.Core.Databases.Cells.Date(date.Value);
        string? id = null;
        Run(() => id = Db.CreateRow(Editor, DatabaseId, title, values));
        return id;
    }

    /// <summary>The stored value that puts a row into the group with this key (null = not settable).</summary>
    private JsonNode? GroupValue(string key)
    {
        if (_config.Group is null || Db.GetProperty(_config.Group.Property) is not { } p || key.Length == 0) return null;
        return p.Type switch
        {
            PropertyTypes.Select or PropertyTypes.Status => Skalda.Core.Databases.Cells.Option(key),
            PropertyTypes.MultiSelect => Skalda.Core.Databases.Cells.Options(key),
            PropertyTypes.Checkbox => key == "true" ? Skalda.Core.Databases.Cells.Checkbox(true) : null,
            PropertyTypes.Relation => Skalda.Core.Databases.Cells.Relation(key),
            _ => null,
        };
    }

    /// <summary>Board drag: moves a row from one group to another (multi-select swaps the two options).</summary>
    public bool MoveRowToGroup(string rowId, string fromKey, string toKey)
    {
        if (IsReadOnly || _config.Group is null || fromKey == toKey || Db.GetProperty(_config.Group.Property) is not { } p) return false;
        JsonNode? value;
        switch (p.Type)
        {
            case PropertyTypes.Select:
            case PropertyTypes.Status:
                value = toKey.Length == 0 ? null : Skalda.Core.Databases.Cells.Option(toKey);
                break;
            case PropertyTypes.Checkbox:
                value = toKey == "true" ? Skalda.Core.Databases.Cells.Checkbox(true) : null;
                break;
            case PropertyTypes.MultiSelect:
            {
                var ids = Db.GetValueJson(rowId, p.Id) is { } json ? Skalda.Core.Databases.Cells.RelationIds(json).ToList() : [];
                ids.Remove(fromKey);
                if (toKey.Length > 0 && !ids.Contains(toKey)) ids.Add(toKey);
                if (toKey.Length == 0) ids.Clear();
                value = ids.Count == 0 ? null : Skalda.Core.Databases.Cells.Options([.. ids]);
                break;
            }
            default:
                _main.ShowError(L.T("db.err.groupMove", DisplayFormat.TypeLabel(p.Type)));
                return false;
        }
        return Run(() => Db.SetValue(Editor, rowId, p.Id, value));
    }

    /// <summary>Manual reorder (when the view has no sort): puts the row before <paramref name="beforeRowId"/> (null = at the end).</summary>
    public bool MoveRow(string rowId, string? beforeRowId)
    {
        if (IsReadOnly || _config.Sorts.Count > 0 || rowId == beforeRowId) return false;
        var blocks = _main.Workspace.Blocks;
        var siblings = blocks.GetChildren(DatabaseId).Where(b => b.Id != rowId).ToList();
        string key;
        if (beforeRowId is null) key = FractionalIndex.Between(siblings.LastOrDefault()?.SortKey, null);
        else
        {
            var idx = siblings.FindIndex(b => b.Id == beforeRowId);
            if (idx < 0) return false;
            key = FractionalIndex.Between(idx > 0 ? siblings[idx - 1].SortKey : null, siblings[idx].SortKey);
        }
        return Run(() => Editor.Commit([new MoveBlock(rowId, DatabaseId, key)], "Move row"));
    }

    /// <summary>Calendar drag: moves a row to another day, keeping its time and duration.</summary>
    public bool MoveRowToDate(string rowId, DateTime day)
    {
        if (IsReadOnly || _config.DateProperty is not { } dp || Db.GetProperty(dp) is not { Type: PropertyTypes.Date }) return false;
        var current = Db.GetValue(rowId, dp) as DateValue;
        var start = day.Date + (current?.Start.TimeOfDay ?? TimeSpan.Zero);
        DateTime? end = current?.End is { } e ? start + (e - current.Start) : null;
        return Run(() => Db.SetValue(Editor, rowId, dp, Skalda.Core.Databases.Cells.Date(start, end, current?.HasTime ?? false)));
    }

    public void OpenRow(string rowId) => _main.OpenPage(rowId);

    [RelayCommand]
    public Task ExportDatabase() => _main.ExportDatabaseAsync(DatabaseId);

    [RelayCommand]
    public Task ImportDatabase() => _main.ImportDatabaseAsync();

    public void DeleteRows(IEnumerable<string> rowIds)
    {
        if (IsReadOnly) return;
        var ops = rowIds.Where(id => _main.Workspace.Blocks.Get(id) is not null).Select(id => (Operation)new DeleteBlock(id)).ToList();
        if (ops.Count > 0) Run(() => Editor.Commit(ops, ops.Count == 1 ? "Delete row" : "Delete rows"));
    }

    // ================================================================== calendar and timeline

    private (DateTime First, DateTime Last) CalendarRange()
    {
        var startDay = FirstDayOfWeek;
        var diff = (7 + ((int)CalendarMonth.DayOfWeek - (int)startDay)) % 7;
        var first = CalendarMonth.AddDays(-diff);
        return (first, first.AddDays(41));
    }

    private void BuildCalendar()
    {
        var (first, last) = CalendarRange();
        var today = Db.ToLocalNow().Date;
        var byDay = new Dictionary<DateTime, List<RowViewModel>>();
        if (_config.DateProperty is { } dp)
        {
            foreach (var r in Rows)
            {
                if (r.Cells.GetValueOrDefault(dp)?.Value is not DateValue d) continue;
                var start = d.Start.Date;
                var end = (d.End ?? d.Start).Date;
                if (end < start) (start, end) = (end, start);
                if (end < first || start > last) continue;
                var cur = start < first ? first : start;
                var stop = end > last ? last : end;
                for (var day = cur; ; day = day.AddDays(1))
                {
                    if (!byDay.TryGetValue(day, out var list)) byDay[day] = list = [];
                    list.Add(r);
                    if (day >= stop) break;
                }
            }
        }
        var weeks = new List<IReadOnlyList<CalendarDay>>();
        for (var w = 0; w < 6; w++)
        {
            var days = new List<CalendarDay>();
            for (var i = 0; i < 7; i++)
            {
                var day = first.AddDays(w * 7 + i);
                days.Add(new CalendarDay(day, day.Month == CalendarMonth.Month, day == today, byDay.GetValueOrDefault(day) ?? []));
            }
            weeks.Add(days);
        }
        Weeks = weeks;
    }

    private void BuildTimeline()
    {
        var items = new List<TimelineItem>();
        if (_config.DateProperty is { } dp)
        {
            var last = TimelineStart.AddDays(TimelineDays - 1);
            foreach (var r in Rows)
            {
                if (r.Cells.GetValueOrDefault(dp)?.Value is not DateValue d) continue;
                var start = d.Start.Date;
                var end = (d.End ?? d.Start).Date;
                if (_config.EndDateProperty is { } edp && r.Cells.GetValueOrDefault(edp)?.Value is DateValue e) end = (e.End ?? e.Start).Date;
                if (end < start) end = start;
                var s = Math.Max(0, (int)(start - TimelineStart).TotalDays);
                var en = Math.Min(TimelineDays - 1, (int)(end - TimelineStart).TotalDays);
                if (en < 0 || s > TimelineDays - 1) continue;
                items.Add(new TimelineItem(r, s, en - s + 1, start < TimelineStart, end > last));
            }
        }
        TimelineItems = items;
    }

    [RelayCommand] public void NextPeriod() { if (ViewType == ViewTypes.Timeline) TimelineStart = TimelineStart.AddDays(14); else CalendarMonth = CalendarMonth.AddMonths(1); }
    [RelayCommand] public void PreviousPeriod() { if (ViewType == ViewTypes.Timeline) TimelineStart = TimelineStart.AddDays(-14); else CalendarMonth = CalendarMonth.AddMonths(-1); }

    [RelayCommand]
    public void GoToToday()
    {
        var today = Db.ToLocalNow().Date;
        if (ViewType == ViewTypes.Timeline) TimelineStart = today.AddDays(-7);
        else CalendarMonth = new DateTime(today.Year, today.Month, 1);
    }

    // ================================================================== helpers

    private bool Run(Action action)
    {
        if (IsReadOnly) return false;
        try { action(); return true; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            _main.ShowError(ex.Message);
            return false;
        }
    }
}

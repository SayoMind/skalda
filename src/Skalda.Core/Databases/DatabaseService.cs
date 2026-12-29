using System.Globalization;
using System.Text.Json.Nodes;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Skalda.Core.Storage;

namespace Skalda.Core.Databases;

public sealed record DatabaseInfo(string DatabaseId, string TitlePropertyId, string ViewId);

/// <summary>
/// Databases: schema, rows, values, views, templates and queries. Every change goes through an
/// <see cref="Editor"/> as one undoable step. A database is a block of type <c>database</c>; a row is a
/// page whose parent is the database.
/// </summary>
public sealed class DatabaseService
{
    private const string PropCols = "id, database_id, name, type, config, sort_key";
    private const string ViewCols = "id, database_id, owner_block, name, type, config, sort_key";

    internal Workspace Workspace { get; }
    private Microsoft.Data.Sqlite.SqliteConnection C => Workspace.Vault.Connection;

    internal DatabaseService(Workspace ws) => Workspace = ws;

    /// <summary>Formula engine used for formula properties (set by the workspace; null = formulas evaluate to empty).</summary>
    public IFormulaEngine? FormulaEngine { get; set; }

    /// <summary>Time zone for created/edited times and relative date filters ("today").</summary>
    public TimeZoneInfo TimeZone { get; set; } = TimeZoneInfo.Local;

    /// <summary>Current wall-clock time in <see cref="TimeZone"/>.</summary>
    public DateTime ToLocalNow() => ToLocal(Workspace.Vault.Clock.NowMs);

    internal DateTime ToLocal(long unixMs) =>
        DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(unixMs), TimeZone).DateTime, DateTimeKind.Unspecified);

    /// <summary>Hook for future caching; called by operations after schema or value changes.</summary>
    internal void OnSchemaOrValuesChanged() { }

    // ================================================================== reads

    public IReadOnlyList<DbProperty> GetProperties(string databaseId) =>
        C.Query($"SELECT {PropCols} FROM db_properties WHERE database_id=@db ORDER BY sort_key, id", MapProperty, ("@db", databaseId));

    public DbProperty? GetProperty(string id) =>
        C.Query($"SELECT {PropCols} FROM db_properties WHERE id=@id", MapProperty, ("@id", id)).FirstOrDefault();

    public DbProperty GetTitleProperty(string databaseId) =>
        GetProperties(databaseId).FirstOrDefault(p => p.Type == PropertyTypes.Title)
        ?? throw new InvalidOperationException($"Database {databaseId} has no title property.");

    /// <summary>Views of the source database (not those owned by linked-view blocks).</summary>
    public IReadOnlyList<DbView> GetViews(string databaseId) =>
        C.Query($"SELECT {ViewCols} FROM db_views WHERE database_id=@db AND owner_block IS NULL ORDER BY sort_key, id", MapView, ("@db", databaseId));

    /// <summary>Views owned by a linked_view block.</summary>
    public IReadOnlyList<DbView> GetViewsOwnedBy(string blockId) =>
        C.Query($"SELECT {ViewCols} FROM db_views WHERE owner_block=@b ORDER BY sort_key, id", MapView, ("@b", blockId));

    public DbView? GetView(string id) => C.Query($"SELECT {ViewCols} FROM db_views WHERE id=@id", MapView, ("@id", id)).FirstOrDefault();

    public IReadOnlyList<DbTemplate> GetTemplates(string databaseId) =>
        C.Query("SELECT id, database_id, name, payload, is_default FROM db_templates WHERE database_id=@db ORDER BY name, id", MapTemplate, ("@db", databaseId));

    public DbTemplate? GetTemplate(string id) =>
        C.Query("SELECT id, database_id, name, payload, is_default FROM db_templates WHERE id=@id", MapTemplate, ("@id", id)).FirstOrDefault();

    public string? GetValueJson(string pageId, string propertyId) =>
        C.Scalar("SELECT value FROM db_values WHERE page_id=@p AND property_id=@pr", ("@p", pageId), ("@pr", propertyId)) as string;

    internal IReadOnlyList<KeyValuePair<string, string>> GetStoredValues(string propertyId) =>
        C.Query("SELECT page_id, value FROM db_values WHERE property_id=@pr ORDER BY page_id", r => new KeyValuePair<string, string>(r.GetString(0), r.GetString(1)), ("@pr", propertyId));

    /// <summary>The database a page is a row of, or null.</summary>
    public string? GetDatabaseOfRow(string pageId)
    {
        var b = Workspace.Blocks.Get(pageId);
        if (b is null || b.Type != BlockTypes.Page || b.ParentId is null) return null;
        return Workspace.Blocks.Get(b.ParentId)?.Type == BlockTypes.Database ? b.ParentId : null;
    }

    /// <summary>Computed value of one cell (stored, title, timestamps, relation, rollup or formula).</summary>
    public Value GetValue(string pageId, string propertyId)
    {
        var p = GetProperty(propertyId) ?? throw new KeyNotFoundException($"Property {propertyId} not found.");
        return new Evaluator(this).Get(p.DatabaseId, pageId, p);
    }

    /// <summary>Alive rows in manual order.</summary>
    public IReadOnlyList<RowInfo> GetRows(string databaseId) => new Evaluator(this).Rows(databaseId);

    public QueryResult Query(string viewId, QueryOptions? options = null)
    {
        var v = GetView(viewId) ?? throw new KeyNotFoundException($"View {viewId} not found.");
        return Query(v.DatabaseId, v.Config, options);
    }

    public QueryResult Query(string databaseId, ViewConfig config, QueryOptions? options = null)
    {
        if (Workspace.Blocks.Get(databaseId) is not { Type: BlockTypes.Database })
            throw new InvalidOperationException($"Database {databaseId} not found or in the trash.");
        return QueryEngine.Run(new Evaluator(this), databaseId, config, options);
    }

    // ================================================================== schema

    /// <summary>Creates a database with a "Name" title property and a default table view.</summary>
    public DatabaseInfo CreateDatabase(Editor editor, string? parentId, string sortKey, string title = "", bool inline = false, string? id = null)
    {
        var dbId = id ?? Ids.New();
        var titleProp = new DbProperty(Ids.New(), dbId, Localization.L.T("id.name"), PropertyTypes.Title, "{}", "V");
        var view = new DbView(Ids.New(), dbId, null, "Table", ViewTypes.Table, new ViewConfig().ToJson(), "V");
        editor.Commit(
        [
            new InsertBlock(new Block
            {
                Id = dbId, Type = BlockTypes.Database, ParentId = parentId, SortKey = sortKey,
                PropsJson = new JsonObject { ["inline"] = inline }.ToJsonString(),
            }, PageMeta.Default with { Title = title }),
            new AddProperty(titleProp),
            new AddView(view),
        ], "Create database");
        return new DatabaseInfo(dbId, titleProp.Id, view.Id);
    }

    public string AddProperty(Editor editor, string databaseId, string name, string type, JsonObject? config = null)
    {
        if (type == PropertyTypes.Relation && config?["database"] is null)
            throw new ArgumentException("A relation needs a target database; use AddRelation.");
        var p = NewProperty(databaseId, name, type, config);
        editor.Commit([new AddProperty(p)], $"Add property {name}");
        return p.Id;
    }

    /// <summary>Adds a relation; with <paramref name="twoWay"/> a paired property is created in the target database.</summary>
    public (string PropertyId, string? BackPropertyId) AddRelation(Editor editor, string databaseId, string name, string targetDatabaseId, bool twoWay = false, string? backName = null)
    {
        if (Workspace.Blocks.Get(targetDatabaseId) is not { Type: BlockTypes.Database })
            throw new InvalidOperationException("The relation target must be a database.");
        var id = Ids.New();
        string? backId = twoWay ? Ids.New() : null;
        var ops = new List<Operation>
        {
            new AddProperty(NewProperty(databaseId, name, PropertyTypes.Relation, PropertyConfig.Relation(targetDatabaseId, backId), id)),
        };
        if (backId is not null)
        {
            var back = backName ?? (Workspace.Blocks.GetTitle(databaseId) is { Length: > 0 } t ? t : "Related");
            ops.Add(new AddProperty(NewProperty(targetDatabaseId, back, PropertyTypes.Relation, PropertyConfig.Relation(databaseId, id), backId,
                afterExtra: databaseId == targetDatabaseId ? 1 : 0)));
        }
        editor.Commit(ops, $"Add relation {name}");
        return (id, backId);
    }

    public void RenameProperty(Editor editor, string propertyId, string name) =>
        editor.Commit([new UpdateProperty(propertyId, Name: name)], "Rename property");

    public void UpdatePropertyConfig(Editor editor, string propertyId, JsonObject config) =>
        editor.Commit([new UpdateProperty(propertyId, ConfigJson: config.ToJsonString())], "Edit property");

    /// <summary>Removes a property; a two-way partner becomes a one-way relation.</summary>
    public void RemoveProperty(Editor editor, string propertyId)
    {
        var p = GetProperty(propertyId) ?? throw new KeyNotFoundException($"Property {propertyId} not found.");
        var ops = new List<Operation>();
        ops.AddRange(UnpairOps(p));
        ops.Add(new RemoveProperty(propertyId));
        editor.Commit(ops, $"Delete property {p.Name}");
    }

    /// <summary>
    /// Changes a property's type and converts existing values (e.g. text → select creates options,
    /// select → multi-select keeps choices, anything → text uses the displayed text). Values that cannot be
    /// converted are cleared. Undo restores the old type and values.
    /// </summary>
    public void ChangePropertyType(Editor editor, string propertyId, string newType, JsonObject? config = null)
    {
        var p = GetProperty(propertyId) ?? throw new KeyNotFoundException($"Property {propertyId} not found.");
        if (p.Type == newType) return;
        if (newType == PropertyTypes.Relation && config?["database"] is null)
            throw new ArgumentException("Converting to a relation needs a target database in config.");

        var ev = new Evaluator(this);
        var current = ev.Rows(p.DatabaseId).Select(r => (r.PageId, Value: ev.Get(p.DatabaseId, r.PageId, p))).ToList();

        var newConfig = config ?? PropertyConfig.DefaultFor(newType);
        var options = new List<SelectOption>();
        if (PropertyTypes.HasOptions(newType) && config is null)
        {
            options.AddRange(p.Options.Select(o => o with { Group = null }));
        }
        else if (PropertyTypes.HasOptions(newType))
        {
            options.AddRange(PropertyConfig.ReadOptions(newConfig));
        }

        var newValues = new List<KeyValuePair<string, string>>();
        if (!PropertyTypes.IsComputed(newType) && newType is not (PropertyTypes.Relation or PropertyTypes.Files))
        {
            foreach (var (pageId, v) in current)
            {
                var json = Convert(v, newType, options);
                if (json is not null) newValues.Add(new(pageId, json.ToJsonString()));
            }
        }

        if (PropertyTypes.HasOptions(newType))
        {
            if (newType == PropertyTypes.Status)
            {
                var groups = PropertyConfig.ReadStatusGroups(newConfig);
                options = options.Select(o => o.Group is null ? o with { Group = groups[0].Id } : o).ToList();
                newConfig["groups"] = new JsonArray(groups.Select(g => (JsonNode)new JsonObject { ["id"] = g.Id, ["name"] = g.Name, ["color"] = g.Color }).ToArray());
            }
            newConfig["options"] = PropertyConfig.OptionsArray(options);
        }

        var ops = new List<Operation>();
        ops.AddRange(UnpairOps(p));
        ops.Add(new UpdateProperty(propertyId, Type: newType, ConfigJson: newConfig.ToJsonString()));
        ops.Add(new ReplaceValues(propertyId, newValues));
        editor.Commit(ops, "Change property type");
    }

    /// <summary>Adds an option to a select / multi-select / status property and returns its id.</summary>
    public string AddOption(Editor editor, string propertyId, string name, string color = "default", string? statusGroup = null)
    {
        var p = GetProperty(propertyId) ?? throw new KeyNotFoundException($"Property {propertyId} not found.");
        if (!PropertyTypes.HasOptions(p.Type)) throw new InvalidOperationException($"'{p.Name}' has no options.");
        if (p.FindOption(name) is { } existing && ValueComparer.TextEquals(existing.Name, name)) return existing.Id;
        var opt = new SelectOption(PropertyConfig.NewOptionId(), name.Trim(), color,
            p.Type == PropertyTypes.Status ? statusGroup ?? p.StatusGroups[0].Id : null);
        var cfg = p.Config;
        cfg["options"] = PropertyConfig.OptionsArray([.. p.Options, opt]);
        editor.Commit([new UpdateProperty(propertyId, ConfigJson: cfg.ToJsonString())], "Add option");
        return opt.Id;
    }

    /// <summary>Removes an option and clears it from every row.</summary>
    public void RemoveOption(Editor editor, string propertyId, string optionId)
    {
        var p = GetProperty(propertyId) ?? throw new KeyNotFoundException($"Property {propertyId} not found.");
        var cfg = p.Config;
        cfg["options"] = PropertyConfig.OptionsArray(p.Options.Where(o => o.Id != optionId));
        var ops = new List<Operation>();
        foreach (var (pageId, json) in GetStoredValues(propertyId))
        {
            var node = JsonNode.Parse(json);
            if (node is JsonValue v && v.TryGetValue<string>(out var id) && id == optionId)
                ops.Add(new SetValue(pageId, propertyId, null));
            else if (node is JsonArray arr && arr.Any(x => x?.GetValue<string>() == optionId))
            {
                var rest = arr.Select(x => x!.GetValue<string>()).Where(x => x != optionId).ToArray();
                ops.Add(new SetValue(pageId, propertyId, rest.Length == 0 ? null : Cells.Options(rest).ToJsonString()));
            }
        }
        ops.Add(new UpdateProperty(propertyId, ConfigJson: cfg.ToJsonString()));
        editor.Commit(ops, "Delete option");
    }

    // ================================================================== rows and values

    /// <summary>Sets one cell. Title writes the page title; relations keep two-way partners in sync.</summary>
    public void SetValue(Editor editor, string pageId, string propertyId, JsonNode? value) =>
        editor.Commit(BuildSetValueOps(pageId, propertyId, value), "Edit value");

    /// <summary>Sets several cells of one row in one undo step.</summary>
    public void SetValues(Editor editor, string pageId, IReadOnlyDictionary<string, JsonNode?> values) =>
        editor.Commit(values.SelectMany(kv => BuildSetValueOps(pageId, kv.Key, kv.Value)).ToList(), "Edit values");

    /// <summary>The operations that set one cell (exposed so callers can batch them with other edits).</summary>
    public IReadOnlyList<Operation> BuildSetValueOps(string pageId, string propertyId, JsonNode? value, IReadOnlyCollection<string>? pendingRows = null)
    {
        var p = GetProperty(propertyId) ?? throw new KeyNotFoundException($"Property {propertyId} not found.");
        if (p.Type == PropertyTypes.Title)
        {
            var title = value is null ? "" : value is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : RichText.FromJson(value.ToJsonString()).PlainText;
            var meta = Workspace.Blocks.GetPageMeta(pageId) ?? PageMeta.Default;
            return [new SetPageMeta(pageId, meta with { Title = title })];
        }
        if (p.Type != PropertyTypes.Relation)
            return [new SetValue(pageId, propertyId, value?.ToJsonString())];

        var rel = p.Relation ?? throw new InvalidOperationException("Relation is not configured.");
        var alive = GetRows(rel.DatabaseId).Select(r => r.PageId).ToHashSet();
        var newIds = (value is null ? [] : Cells.RelationIds(value.ToJsonString())).Distinct().ToList();
        var invalid = newIds.Where(id => !alive.Contains(id)).ToList();
        if (invalid.Count > 0) throw new ArgumentException($"Not rows of the related database: {string.Join(", ", invalid)}");

        var ops = new List<Operation> { new SetValue(pageId, propertyId, newIds.Count == 0 ? null : Cells.Relation([.. newIds]).ToJsonString()) };
        if (rel.SyncedPropertyId is { } backId && GetProperty(backId) is not null)
        {
            var oldIds = Cells.RelationIds(GetValueJson(pageId, propertyId));
            foreach (var t in newIds.Except(oldIds))
            {
                var list = Cells.RelationIds(GetValueJson(t, backId)).ToList();
                if (!list.Contains(pageId)) list.Add(pageId);
                ops.Add(new SetValue(t, backId, Cells.Relation([.. list]).ToJsonString()));
            }
            foreach (var t in oldIds.Except(newIds).Where(alive.Contains))
            {
                var list = Cells.RelationIds(GetValueJson(t, backId)).Where(x => x != pageId).ToArray();
                ops.Add(new SetValue(t, backId, list.Length == 0 ? null : Cells.Relation(list).ToJsonString()));
            }
        }
        return ops;
    }

    /// <summary>
    /// Creates a row. Template: <paramref name="templateId"/>, else the default template when
    /// <paramref name="useDefaultTemplate"/>. Explicit values override template values.
    /// </summary>
    public string CreateRow(Editor editor, string databaseId, string? title = null, IReadOnlyDictionary<string, JsonNode?>? values = null,
        string? templateId = null, bool useDefaultTemplate = true, string? afterRowId = null, string? id = null)
    {
        var template = templateId is not null
            ? GetTemplate(templateId) ?? throw new KeyNotFoundException($"Template {templateId} not found.")
            : useDefaultTemplate ? GetTemplates(databaseId).FirstOrDefault(t => t.IsDefault) : null;
        var payload = template?.Payload;

        var rowId = id ?? Ids.New();
        var key = afterRowId is null ? Workspace.Blocks.KeyAtEnd(databaseId) : Workspace.Blocks.KeyAfter(afterRowId);
        var ops = new List<Operation>
        {
            new InsertBlock(new Block { Id = rowId, Type = BlockTypes.Page, ParentId = databaseId, SortKey = key },
                PageMeta.Default with { Title = title ?? payload?.Title ?? "", Icon = payload?.Icon }),
        };

        var merged = new Dictionary<string, JsonNode?>(payload?.Values ?? [], StringComparer.Ordinal);
        if (values is not null) foreach (var (k, v) in values) merged[k] = v;
        var props = GetProperties(databaseId).ToDictionary(p => p.Id);
        foreach (var (propId, v) in merged)
        {
            if (v is null || !props.TryGetValue(propId, out var p) || PropertyTypes.IsComputed(p.Type) && p.Type != PropertyTypes.Title) continue;
            if (p.Type == PropertyTypes.Title && title is not null) continue;
            ops.AddRange(BuildSetValueOps(rowId, propId, v.DeepClone()).Select(op => op is SetPageMeta sm ? new SetPageMetaTitle(sm.Id, sm.Meta.Title) : op));
        }
        if (payload is not null) ops.AddRange(TemplateBlockOps(rowId, payload.Blocks));

        editor.Commit(ops, "New row");
        return rowId;
    }

    private static IEnumerable<Operation> TemplateBlockOps(string parentId, List<TemplateBlock> blocks)
    {
        var keys = FractionalIndex.Sequence(null, null, blocks.Count);
        for (var i = 0; i < blocks.Count; i++)
        {
            var tb = blocks[i];
            var id = Ids.New();
            yield return new InsertBlock(new Block
            {
                Id = id, Type = tb.Type, ParentId = parentId, SortKey = keys[i],
                Content = RichText.FromJson(tb.Content), PropsJson = tb.Props,
            });
            foreach (var child in TemplateBlockOps(id, tb.Children)) yield return child;
        }
    }

    // ================================================================== views

    public string AddView(Editor editor, string databaseId, string name, string type, ViewConfig? config = null, string? ownerBlock = null)
    {
        var existing = ownerBlock is null ? GetViews(databaseId) : GetViewsOwnedBy(ownerBlock);
        var key = FractionalIndex.Between(existing.Count == 0 ? null : existing.Max(v => v.SortKey), null);
        config ??= DefaultViewConfig(databaseId, type);
        var view = new DbView(Ids.New(), databaseId, ownerBlock, name, type, config.ToJson(), key);
        editor.Commit([new AddView(view)], "Add view");
        return view.Id;
    }

    public void UpdateViewConfig(Editor editor, string viewId, ViewConfig config) =>
        editor.Commit([new UpdateView(viewId, ConfigJson: config.ToJson())], "Edit view");

    public void RenameView(Editor editor, string viewId, string name) => editor.Commit([new UpdateView(viewId, Name: name)], "Rename view");

    public void ChangeViewType(Editor editor, string viewId, string type)
    {
        var v = GetView(viewId) ?? throw new KeyNotFoundException($"View {viewId} not found.");
        var cfg = v.Config;
        if (type is ViewTypes.Board && cfg.Group is null && DefaultViewConfig(v.DatabaseId, type).Group is { } g) cfg.Group = g;
        if (type is ViewTypes.Calendar or ViewTypes.Timeline && cfg.DateProperty is null)
            cfg.DateProperty = DefaultViewConfig(v.DatabaseId, type).DateProperty;
        editor.Commit([new UpdateView(viewId, Type: type, ConfigJson: cfg.ToJson())], "Change view type");
    }

    /// <summary>Removes a view. The last view of a database (or linked view) cannot be removed.</summary>
    public void RemoveView(Editor editor, string viewId)
    {
        var v = GetView(viewId) ?? throw new KeyNotFoundException($"View {viewId} not found.");
        var siblings = v.OwnerBlock is null ? GetViews(v.DatabaseId) : GetViewsOwnedBy(v.OwnerBlock);
        if (siblings.Count <= 1) throw new InvalidOperationException("A database needs at least one view.");
        editor.Commit([new RemoveView(viewId)], "Delete view");
    }

    /// <summary>Inserts a linked_view block showing <paramref name="databaseId"/>, with its own first view.</summary>
    public (string BlockId, string ViewId) CreateLinkedView(Editor editor, string parentId, string sortKey, string databaseId, string viewType = ViewTypes.Table)
    {
        if (Workspace.Blocks.Get(databaseId) is not { Type: BlockTypes.Database }) throw new InvalidOperationException("Source must be a database.");
        var blockId = Ids.New();
        var view = new DbView(Ids.New(), databaseId, blockId, ViewTitle(viewType), viewType, DefaultViewConfig(databaseId, viewType).ToJson(), "V");
        editor.Commit(
        [
            new InsertBlock(new Block
            {
                Id = blockId, Type = BlockTypes.LinkedView, ParentId = parentId, SortKey = sortKey,
                PropsJson = new JsonObject { ["database"] = databaseId }.ToJsonString(),
            }),
            new AddView(view),
        ], "Create linked view");
        return (blockId, view.Id);
    }

    private ViewConfig DefaultViewConfig(string databaseId, string type)
    {
        var cfg = new ViewConfig();
        var props = GetProperties(databaseId);
        if (type == ViewTypes.Board)
        {
            var g = props.FirstOrDefault(p => p.Type == PropertyTypes.Status) ?? props.FirstOrDefault(p => p.Type == PropertyTypes.Select);
            if (g is not null) cfg.Group = new GroupSpec { Property = g.Id };
        }
        if (type is ViewTypes.Calendar or ViewTypes.Timeline)
            cfg.DateProperty = props.FirstOrDefault(p => p.Type == PropertyTypes.Date)?.Id;
        if (type == ViewTypes.Gallery) cfg.Card = new CardSpec { Preview = "page_cover" };
        return cfg;
    }

    private static string ViewTitle(string type) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(type);

    // ================================================================== templates

    public string AddTemplate(Editor editor, string databaseId, string name, TemplatePayload payload, bool isDefault = false)
    {
        var t = new DbTemplate(Ids.New(), databaseId, name, payload.ToJson(), isDefault);
        editor.Commit([new AddTemplate(t)], "Add template");
        return t.Id;
    }

    public void UpdateTemplate(Editor editor, string templateId, string? name = null, TemplatePayload? payload = null) =>
        editor.Commit([new UpdateTemplate(templateId, name, payload?.ToJson())], "Edit template");

    public void SetDefaultTemplate(Editor editor, string templateId, bool isDefault = true) =>
        editor.Commit([new UpdateTemplate(templateId, IsDefault: isDefault)], "Set default template");

    public void RemoveTemplate(Editor editor, string templateId) => editor.Commit([new RemoveTemplate(templateId)], "Delete template");

    // ================================================================== helpers

    private DbProperty NewProperty(string databaseId, string name, string type, JsonObject? config, string? id = null, int afterExtra = 0)
    {
        if (!PropertyTypes.IsValid(type)) throw new ArgumentException($"Unknown property type '{type}'.");
        var last = GetProperties(databaseId).Select(p => p.SortKey).DefaultIfEmpty().Max(StringComparer.Ordinal);
        var key = FractionalIndex.Between(last, null);
        for (var i = 0; i < afterExtra; i++) key = FractionalIndex.Between(key, null);
        return new DbProperty(id ?? Ids.New(), databaseId, name, type, (config ?? PropertyConfig.DefaultFor(type)).ToJsonString(), key);
    }

    /// <summary>When a two-way relation goes away, its partner becomes one-way.</summary>
    private IEnumerable<Operation> UnpairOps(DbProperty p)
    {
        if (p.Relation is { SyncedPropertyId: { } backId } && GetProperty(backId) is { } back)
        {
            var cfg = back.Config;
            cfg["synced_property"] = null;
            yield return new UpdateProperty(backId, ConfigJson: cfg.ToJsonString());
        }
    }

    private static readonly HashSet<string> TruthyWords = new(StringComparer.OrdinalIgnoreCase) { "true", "yes", "y", "1", "checked", "x", "✓", "✔", "да", "on" };

    /// <summary>Converts a value to stored JSON of another type; null when it cannot be converted.</summary>
    internal static JsonNode? Convert(Value v, string newType, List<SelectOption> options)
    {
        if (v.IsEmpty || v is ErrorValue) return null;
        var plain = v.ToPlainString().Trim();
        switch (newType)
        {
            case PropertyTypes.Text:
                return plain.Length == 0 ? null : Cells.Text(plain);
            case PropertyTypes.Url:
            case PropertyTypes.Email:
            case PropertyTypes.Phone:
                return plain.Length == 0 ? null : Cells.String(plain);
            case PropertyTypes.Number:
                if (v is NumberValue n) return double.IsFinite(n.Number) ? Cells.Number(n.Number) : null;
                if (v is BoolValue b) return Cells.Number(b.Bool ? 1 : 0);
                var numericPart = new string(plain.Where(ch => char.IsDigit(ch) || ch is '.' or '-' or '+' or ',' or 'e' or 'E' or '%').ToArray());
                return TryParseFlexibleNumber(numericPart, CultureInfo.CurrentCulture, out var d) ? Cells.Number(d) : null;
            case PropertyTypes.Checkbox:
                var on = v switch { BoolValue bb => bb.Bool, NumberValue nn => nn.Number != 0, _ => TruthyWords.Contains(plain) };
                return on ? Cells.Checkbox(true) : null;
            case PropertyTypes.Date:
                if (v is DateValue dv) return Cells.Date(dv.Start, dv.End, dv.HasTime);
                return DateValue.TryParse(plain, out var parsed, out var hasTime) ? Cells.Date(parsed, null, hasTime) : null;
            case PropertyTypes.Select:
            case PropertyTypes.Status:
            {
                var name = v is ListValue l ? l.Items[0].ToPlainString() : plain;
                return name.Length == 0 ? null : Cells.Option(OptionFor(name, options));
            }
            case PropertyTypes.MultiSelect:
            {
                var names = v is ListValue l ? l.Items.Select(i => i.ToPlainString()) : plain.Split(',');
                var ids = names.Select(s => s.Trim()).Where(s => s.Length > 0).Select(s => OptionFor(s, options)).Distinct().ToArray();
                return ids.Length == 0 ? null : Cells.Options(ids);
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// Parses a user-entered or converted number across locales (both <c>12,5</c> and <c>12.5</c>),
    /// handles thousands separators (<c>1,234.56</c>, <c>1 234,56</c>, <c>1.234,56</c>),
    /// normalizes trailing <c>%</c> (<c>50%</c> → <c>0.5</c>), and rejects non-finite values.
    /// </summary>
    public static bool TryParseFlexibleNumber(string? raw, CultureInfo? culture, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var s = raw.Trim();
        var isPercent = s.EndsWith('%');
        if (isPercent) s = s[..^1].Trim();

        s = s.Replace("CN¥", "", StringComparison.Ordinal)
             .Replace("$", "", StringComparison.Ordinal)
             .Replace("€", "", StringComparison.Ordinal)
             .Replace("£", "", StringComparison.Ordinal)
             .Replace("₽", "", StringComparison.Ordinal)
             .Replace("₹", "", StringComparison.Ordinal)
             .Replace("₩", "", StringComparison.Ordinal)
             .Replace("¥", "", StringComparison.Ordinal)
             .Replace("\u00A0", "", StringComparison.Ordinal)
             .Replace("\u202F", "", StringComparison.Ordinal)
             .Replace(" ", "", StringComparison.Ordinal)
             .Trim();
        if (s.Length == 0) return false;

        var commaCount = 0;
        var dotCount = 0;
        var lastComma = -1;
        var lastDot = -1;
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (ch == ',') { commaCount++; lastComma = i; }
            else if (ch == '.') { dotCount++; lastDot = i; }
        }

        string normalized;
        if (commaCount > 0 && dotCount > 0)
        {
            // Both separators present: whichever comes last is the decimal separator.
            normalized = lastComma > lastDot
                ? s.Replace(".", "", StringComparison.Ordinal).Replace(",", ".", StringComparison.Ordinal)
                : s.Replace(",", "", StringComparison.Ordinal);
        }
        else if (commaCount > 0)
        {
            if (commaCount > 1)
            {
                normalized = s.Replace(",", "", StringComparison.Ordinal);
            }
            else
            {
                var afterComma = s[(lastComma + 1)..];
                var digitsAfter = afterComma.TakeWhile(char.IsDigit).Count();
                var cultureUsesComma = string.Equals((culture ?? CultureInfo.CurrentCulture).NumberFormat.NumberDecimalSeparator, ",", StringComparison.Ordinal);
                // A single comma is a decimal separator if the active culture uses ',' OR if there aren't exactly 3 digits after it (e.g. "12,5", "12,50").
                var treatAsDecimal = cultureUsesComma || digitsAfter != 3 || afterComma.Length != 3;
                normalized = treatAsDecimal
                    ? s.Replace(",", ".", StringComparison.Ordinal)
                    : s.Replace(",", "", StringComparison.Ordinal);
            }
        }
        else if (dotCount > 1)
        {
            normalized = s.Replace(".", "", StringComparison.Ordinal);
        }
        else
        {
            normalized = s;
        }

        if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) || !double.IsFinite(parsed))
            return false;

        if (isPercent) parsed /= 100.0;
        if (!double.IsFinite(parsed)) return false;
        value = parsed;
        return true;
    }

    private static string OptionFor(string name, List<SelectOption> options)
    {
        var existing = options.FirstOrDefault(o => ValueComparer.TextEquals(o.Name, name));
        if (existing is not null) return existing.Id;
        var opt = new SelectOption(PropertyConfig.NewOptionId(), name);
        options.Add(opt);
        return opt.Id;
    }

    private static DbProperty MapProperty(Microsoft.Data.Sqlite.SqliteDataReader r) =>
        new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5));

    private static DbView MapView(Microsoft.Data.Sqlite.SqliteDataReader r) =>
        new(r.GetString(0), r.GetString(1), r.StringOrNull(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6));

    private static DbTemplate MapTemplate(Microsoft.Data.Sqlite.SqliteDataReader r) =>
        new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4) != 0);
}

/// <summary>Sets only the title of a page created earlier in the same batch (its meta is not readable yet).</summary>
public sealed record SetPageMetaTitle(string Id, string Title) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var meta = ctx.Store.GetPageMeta(Id) ?? PageMeta.Default;
        return new SetPageMeta(Id, meta with { Title = Title }).Apply(ctx);
    }
}

using Skalda.Core.Storage;

namespace Skalda.Core.Databases;

/// <summary>Pluggable formula engine (implemented in Skalda.Core.Formulas).</summary>
public interface IFormulaEngine
{
    Value Evaluate(string expression, FormulaContext context);
}

/// <summary>What a formula can see while evaluating for one row.</summary>
public sealed class FormulaContext(string pageId, string title, DateTime now, Func<string, Value> prop)
{
    public string PageId { get; } = pageId;
    public string Title { get; } = title;
    /// <summary>Current wall-clock time in the workspace time zone.</summary>
    public DateTime Now { get; } = now;
    /// <summary>Value of a property of the same row, by name (case-insensitive) or id.</summary>
    public Value Prop(string nameOrId) => prop(nameOrId);
}

/// <summary>Row metadata loaded with a database.</summary>
public sealed record RowInfo(string PageId, string Title, string? Icon, string? Cover, string SortKey, DateTime CreatedAt, DateTime UpdatedAt);

/// <summary>
/// Computes cell values (stored, title, timestamps, relations, rollups, formulas) for one query.
/// Loads each involved database once and memoizes values; detects circular rollups/formulas.
/// </summary>
internal sealed class Evaluator(DatabaseService service)
{
    private sealed class DbData
    {
        public required IReadOnlyList<DbProperty> Properties;
        public required Dictionary<string, DbProperty> ById;
        public required Dictionary<string, RowInfo> Rows; // alive rows only
        public required List<RowInfo> Ordered;
        public required Dictionary<(string Page, string Prop), string> Values;
    }

    private readonly Dictionary<string, DbData> _dbs = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, string), Value> _memo = [];
    private readonly HashSet<(string, string)> _inProgress = [];
    private readonly DateTime _now = service.ToLocal(service.Workspace.Vault.Clock.NowMs);

    public DateTime Now => _now;

    public IReadOnlyList<DbProperty> Properties(string dbId) => Load(dbId).Properties;
    public IReadOnlyList<RowInfo> Rows(string dbId) => Load(dbId).Ordered;
    public RowInfo? Row(string dbId, string pageId) => Load(dbId).Rows.GetValueOrDefault(pageId);

    public Value Get(string dbId, string pageId, DbProperty p)
    {
        var key = (pageId, p.Id);
        if (_memo.TryGetValue(key, out var cached)) return cached;
        if (!_inProgress.Add(key)) return new ErrorValue("circular reference");
        try
        {
            var v = Compute(Load(dbId), pageId, p);
            _memo[key] = v;
            return v;
        }
        finally
        {
            _inProgress.Remove(key);
        }
    }

    private Value Compute(DbData db, string pageId, DbProperty p)
    {
        if (!db.Rows.TryGetValue(pageId, out var row)) return Value.Null;
        switch (p.Type)
        {
            case PropertyTypes.Title: return Value.OfText(row.Title);
            case PropertyTypes.CreatedTime: return new DateValue(row.CreatedAt, null, true);
            case PropertyTypes.LastEditedTime: return new DateValue(row.UpdatedAt, null, true);
            case PropertyTypes.Rollup: return ComputeRollup(db, pageId, p);
            case PropertyTypes.Formula: return ComputeFormula(db, row, p);
            case PropertyTypes.Relation:
            {
                var target = p.Relation is { } rel ? Load(rel.DatabaseId) : null;
                return Cells.ToValue(p, db.Values.GetValueOrDefault((pageId, p.Id)),
                    id => target is not null && target.Rows.TryGetValue(id, out var r) ? r.Title : null);
            }
            default:
                return Cells.ToValue(p, db.Values.GetValueOrDefault((pageId, p.Id)), _ => null);
        }
    }

    private Value ComputeRollup(DbData db, string pageId, DbProperty p)
    {
        if (p.Rollup is not { } cfg) return new ErrorValue("rollup is not configured");
        if (!db.ById.TryGetValue(cfg.RelationPropertyId, out var relProp) || relProp.Relation is not { } rel)
            return new ErrorValue("rollup relation is missing");
        var target = Load(rel.DatabaseId);
        if (!target.ById.TryGetValue(cfg.TargetPropertyId, out var targetProp)) return new ErrorValue("rollup property is missing");

        var ids = Cells.RelationIds(db.Values.GetValueOrDefault((pageId, relProp.Id))).Where(target.Rows.ContainsKey).Distinct().ToList();
        var values = new List<Value>(ids.Count);
        foreach (var id in ids)
        {
            var v = Get(rel.DatabaseId, id, targetProp);
            if (v is ErrorValue) return v;
            values.Add(v);
        }
        return Aggregates.Apply(cfg.Function, values);
    }

    private Value ComputeFormula(DbData db, RowInfo row, DbProperty p)
    {
        var expr = p.FormulaExpression;
        if (string.IsNullOrWhiteSpace(expr)) return Value.Null;
        var engine = service.FormulaEngine;
        if (engine is null) return Value.Null;
        var ctx = new FormulaContext(row.PageId, row.Title, _now, nameOrId =>
        {
            var target = db.ById.GetValueOrDefault(nameOrId)
                ?? db.Properties.FirstOrDefault(x => ValueComparer.TextEquals(x.Name, nameOrId));
            if (target is null) throw new FormulaPropertyException(nameOrId);
            var v = Get(p.DatabaseId, row.PageId, target);
            if (v is ErrorValue e) throw new FormulaPropertyException(nameOrId, e.Message);
            return v;
        });
        try
        {
            return engine.Evaluate(expr, ctx);
        }
        catch (FormulaPropertyException ex) { return new ErrorValue(ex.Message); }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException or ArithmeticException)
        {
            return new ErrorValue(ex.Message);
        }
    }

    private DbData Load(string dbId)
    {
        if (_dbs.TryGetValue(dbId, out var d)) return d;
        var c = service.Workspace.Vault.Connection;
        var props = service.GetProperties(dbId);
        var rows = c.Query(
            """
            SELECT b.id, COALESCE(p.title, ''), p.icon, p.cover, b.sort_key, b.created_at, b.updated_at
            FROM blocks b LEFT JOIN pages p ON p.id = b.id
            WHERE b.parent_id = @db AND b.type = 'page' AND b.deleted_at IS NULL
            ORDER BY b.sort_key, b.id
            """,
            r => new RowInfo(r.GetString(0), r.GetString(1), r.StringOrNull(2), r.StringOrNull(3), r.GetString(4),
                service.ToLocal(r.GetInt64(5)), service.ToLocal(r.GetInt64(6))),
            ("@db", dbId));
        var values = new Dictionary<(string, string), string>();
        foreach (var (page, prop, value) in c.Query(
            "SELECT v.page_id, v.property_id, v.value FROM db_values v JOIN db_properties pr ON pr.id = v.property_id WHERE pr.database_id = @db",
            r => (r.GetString(0), r.GetString(1), r.GetString(2)), ("@db", dbId)))
            values[(page, prop)] = value;

        d = new DbData
        {
            Properties = props,
            ById = props.ToDictionary(p => p.Id),
            Rows = rows.ToDictionary(r => r.PageId),
            Ordered = rows,
            Values = values,
        };
        _dbs[dbId] = d;
        return d;
    }
}

/// <summary>Raised by <see cref="FormulaContext.Prop"/> when a referenced property is missing or failed.</summary>
public sealed class FormulaPropertyException(string property, string? reason = null)
    : Exception(reason is null ? $"unknown property \"{property}\"" : $"property \"{property}\": {reason}");

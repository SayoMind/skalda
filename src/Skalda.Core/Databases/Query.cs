using System.Globalization;

namespace Skalda.Core.Databases;

/// <summary>Extra per-query options.</summary>
/// <param name="WindowStart">Calendar/timeline: only rows whose date property intersects the window.</param>
/// <param name="Search">View search box: rows whose title or text-like values contain this text.</param>
public sealed record QueryOptions(DateTime? WindowStart = null, DateTime? WindowEnd = null, string? Search = null);

public sealed record QueryRow(string PageId, string Title, string? Icon, string? Cover, string SortKey, IReadOnlyDictionary<string, Value> Values)
{
    public Value this[string propertyId] => Values.GetValueOrDefault(propertyId) ?? Value.Null;
}

/// <param name="Key">Stable group key: option id, "true"/"false", date bucket, page id or text; "" = no value.</param>
public sealed record QueryGroup(string Key, string Label, string? Color, IReadOnlyList<QueryRow> Rows, IReadOnlyDictionary<string, Value> Calculations);

public sealed record QueryResult(
    IReadOnlyList<DbProperty> Properties,
    IReadOnlyList<QueryRow> Rows,
    IReadOnlyList<QueryGroup>? Groups,
    IReadOnlyDictionary<string, Value> Calculations);

/// <summary>Filter → sort → group → calculate, for one database and one view config.</summary>
internal static class QueryEngine
{
    public static QueryResult Run(Evaluator ev, string dbId, ViewConfig config, QueryOptions? options)
    {
        options ??= new QueryOptions();
        var props = ev.Properties(dbId);
        var byId = props.ToDictionary(p => p.Id);

        var rows = new List<QueryRow>();
        foreach (var r in ev.Rows(dbId))
        {
            var values = new Dictionary<string, Value>(props.Count, StringComparer.Ordinal);
            foreach (var p in props) values[p.Id] = ev.Get(dbId, r.PageId, p);
            var row = new QueryRow(r.PageId, r.Title, r.Icon, r.Cover, r.SortKey, values);

            if (!Filters.Matches(config.Filter, id => values.GetValueOrDefault(id), ev.Now)) continue;
            if (!InWindow(row, config, options)) continue;
            if (!MatchesSearch(row, props, options.Search)) continue;
            rows.Add(row);
        }

        rows.Sort(new RowComparer(config.Sorts.Where(s => byId.ContainsKey(s.Property)).Select(s => (byId[s.Property], s.Direction == SortSpec.Descending)).ToList()));

        IReadOnlyList<QueryGroup>? groups = null;
        if (config.Group is { } g && byId.TryGetValue(g.Property, out var groupProp))
            groups = Group(rows, groupProp, g, config, byId);

        return new QueryResult(props, rows, groups, Calculate(rows, config, byId));
    }

    private static bool InWindow(QueryRow row, ViewConfig config, QueryOptions o)
    {
        if (o.WindowStart is null && o.WindowEnd is null) return true;
        if (config.DateProperty is null || row[config.DateProperty] is not DateValue d) return false;
        var start = d.Start;
        var end = d.End ?? start;
        if (config.EndDateProperty is not null && row[config.EndDateProperty] is DateValue e) end = e.End ?? e.Start;
        return (o.WindowEnd is null || start.Date <= o.WindowEnd.Value.Date) && (o.WindowStart is null || end.Date >= o.WindowStart.Value.Date);
    }

    private static bool MatchesSearch(QueryRow row, IReadOnlyList<DbProperty> props, string? search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        var ci = CultureInfo.InvariantCulture.CompareInfo;
        foreach (var p in props)
        {
            if (p.Type is PropertyTypes.Title or PropertyTypes.Text or PropertyTypes.Url or PropertyTypes.Email or PropertyTypes.Phone
                or PropertyTypes.Select or PropertyTypes.MultiSelect or PropertyTypes.Status or PropertyTypes.Formula)
            {
                if (ci.IndexOf(row[p.Id].ToPlainString(), search.Trim(), CompareOptions.IgnoreCase) >= 0) return true;
            }
        }
        return false;
    }

    private sealed class RowComparer(List<(DbProperty Prop, bool Desc)> sorts) : IComparer<QueryRow>
    {
        public int Compare(QueryRow? a, QueryRow? b)
        {
            foreach (var (p, desc) in sorts)
            {
                var x = a![p.Id];
                var y = b![p.Id];
                // empty values always sort last, whatever the direction
                if (x.IsEmpty != y.IsEmpty) return x.IsEmpty ? 1 : -1;
                if (x.IsEmpty) continue;
                var c = PropertyHasOptionOrder(p) ? OptionIndex(p, x).CompareTo(OptionIndex(p, y)) : ValueComparer.Instance.Compare(x, y);
                if (c != 0) return desc ? -c : c;
            }
            var k = string.CompareOrdinal(a!.SortKey, b!.SortKey);
            return k != 0 ? k : string.CompareOrdinal(a.PageId, b.PageId);
        }
    }

    private static bool PropertyHasOptionOrder(DbProperty p) => p.Type is PropertyTypes.Select or PropertyTypes.Status or PropertyTypes.MultiSelect;

    private static int OptionIndex(DbProperty p, Value v)
    {
        var name = v is ListValue l ? (l.IsEmpty ? "" : l.Items[0].ToPlainString()) : v.ToPlainString();
        var opts = p.Options;
        for (var i = 0; i < opts.Count; i++)
            if (ValueComparer.TextEquals(opts[i].Name, name)) return i;
        return int.MaxValue;
    }

    private static List<QueryGroup> Group(List<QueryRow> rows, DbProperty p, GroupSpec spec, ViewConfig config, Dictionary<string, DbProperty> byId)
    {
        // natural group list (option-backed properties list every option, even empty ones)
        var defs = new List<(string Key, string Label, string? Color)>();
        var members = new Dictionary<string, List<QueryRow>>(StringComparer.Ordinal);
        if (PropertyHasOptionOrder(p))
            foreach (var o in p.Options) defs.Add((o.Id, o.Name, o.Color));
        else if (p.Type == PropertyTypes.Checkbox)
            defs.AddRange([("false", Skalda.Core.Localization.L.T("db.group.unchecked"), null), ("true", Skalda.Core.Localization.L.T("db.group.checked"), null)]);

        var dynamicDefs = new List<(string Key, string Label, Value Sort)>();
        foreach (var row in rows)
        {
            foreach (var (key, label, sortValue) in KeysOf(p, row[p.Id], spec))
            {
                if (!members.TryGetValue(key, out var list))
                {
                    members[key] = list = [];
                    if (key.Length > 0 && !defs.Any(d => d.Key == key)) dynamicDefs.Add((key, label, sortValue));
                }
                list.Add(row);
            }
        }
        dynamicDefs.Sort((a, b) => ValueComparer.Instance.Compare(a.Sort, b.Sort));
        defs.AddRange(dynamicDefs.Select(d => (d.Key, d.Label, (string?)null)));
        if (members.ContainsKey("")) defs.Insert(0, ("", Skalda.Core.Localization.L.T("db.group.empty", p.Name), null));

        if (spec.Order is { Count: > 0 } order)
        {
            var rank = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < order.Count; i++) rank.TryAdd(order[i], i);
            defs = defs.Select((d, i) => (d, i)).OrderBy(t => rank.GetValueOrDefault(t.d.Key, order.Count + t.i)).Select(t => t.d).ToList();
        }

        var hidden = spec.Hidden?.ToHashSet() ?? [];
        var result = new List<QueryGroup>();
        foreach (var (key, label, color) in defs)
        {
            if (hidden.Contains(key)) continue;
            var groupRows = members.GetValueOrDefault(key) ?? [];
            if (spec.HideEmpty && groupRows.Count == 0) continue;
            result.Add(new QueryGroup(key, label, color, groupRows, Calculate(groupRows, config, byId)));
        }
        return result;
    }

    private static IEnumerable<(string Key, string Label, Value Sort)> KeysOf(DbProperty p, Value v, GroupSpec spec)
    {
        if (v.IsEmpty || v is ErrorValue)
        {
            yield return ("", "", Value.Null);
            yield break;
        }
        switch (p.Type)
        {
            case PropertyTypes.Select:
            case PropertyTypes.Status:
            case PropertyTypes.MultiSelect:
                var matchedOption = false;
                foreach (var item in v is ListValue l ? l.Items.AsEnumerable() : [v])
                {
                    var opt = p.FindOption(item.ToPlainString());
                    if (opt is not null)
                    {
                        matchedOption = true;
                        yield return (opt.Id, opt.Name, item);
                    }
                }
                if (!matchedOption)
                    yield return ("", "", Value.Null);
                yield break;
            case PropertyTypes.Checkbox:
                yield return (v is BoolValue { Bool: true } ? "true" : "false", "", v);
                yield break;
        }

        foreach (var item in v is ListValue list ? list.Items.AsEnumerable() : [v])
        {
            switch (item)
            {
                case PageValue pv: yield return (pv.Id, pv.Title, pv); break;
                case DateValue d:
                {
                    var (key, label, bucket) = DateBucket(d.Start, spec.Granularity ?? "month");
                    yield return (key, label, new DateValue(bucket));
                    break;
                }
                default:
                {
                    var s = item.ToPlainString();
                    yield return (s.ToLowerInvariant(), s, item);
                    break;
                }
            }
        }
    }

    internal static (string Key, string Label, DateTime Bucket) DateBucket(DateTime d, string granularity)
    {
        var inv = CultureInfo.InvariantCulture;
        var ui = Skalda.Core.Localization.L.Service.Culture;
        switch (granularity)
        {
            case "day": return (d.ToString("yyyy-MM-dd", inv), d.ToString("MMM d, yyyy", ui), d.Date);
            case "week":
            {
                var monday = d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));
                return ("w" + monday.ToString("yyyy-MM-dd", inv), Skalda.Core.Localization.L.T("db.group.weekOf", monday.ToString("MMM d, yyyy", ui)), monday);
            }
            case "year": return (d.ToString("yyyy", inv), d.ToString("yyyy", ui), new DateTime(d.Year, 1, 1));
            default: return (d.ToString("yyyy-MM", inv), d.ToString("MMMM yyyy", ui), new DateTime(d.Year, d.Month, 1));
        }
    }

    private static Dictionary<string, Value> Calculate(List<QueryRow> rows, ViewConfig config, Dictionary<string, DbProperty> byId)
    {
        var result = new Dictionary<string, Value>(StringComparer.Ordinal);
        foreach (var (propId, fn) in config.Calcs)
        {
            if (!byId.ContainsKey(propId)) continue;
            result[propId] = Aggregates.Apply(fn, rows.Select(r => r[propId]).ToList());
        }
        return result;
    }
}

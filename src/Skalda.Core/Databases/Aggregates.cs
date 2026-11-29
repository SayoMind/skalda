namespace Skalda.Core.Databases;

/// <summary>Aggregate functions shared by rollups and view column calculations.</summary>
public static class Aggregates
{
    public const string ShowOriginal = "show_original", ShowUnique = "show_unique";
    public const string CountAll = "count_all", CountValues = "count_values", CountUnique = "count_unique";
    public const string CountEmpty = "count_empty", CountNotEmpty = "count_not_empty";
    public const string PercentEmpty = "percent_empty", PercentNotEmpty = "percent_not_empty";
    public const string Sum = "sum", Average = "average", Median = "median", Min = "min", Max = "max", Range = "range";
    public const string Earliest = "earliest", Latest = "latest", DateRange = "date_range";
    public const string Checked = "checked", Unchecked = "unchecked", PercentChecked = "percent_checked", PercentUnchecked = "percent_unchecked";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        ShowOriginal, ShowUnique, CountAll, CountValues, CountUnique, CountEmpty, CountNotEmpty, PercentEmpty, PercentNotEmpty,
        Sum, Average, Median, Min, Max, Range, Earliest, Latest, DateRange, Checked, Unchecked, PercentChecked, PercentUnchecked,
    };

    /// <summary>
    /// Applies <paramref name="function"/> to one value per row/related page. List values are flattened for
    /// value-level functions (count_values, sum, show_original…); empty/not-empty count whole entries.
    /// Percentages are 0..1. date_range is in days.
    /// </summary>
    public static Value Apply(string function, IReadOnlyList<Value> entries)
    {
        var flat = entries.SelectMany(Flatten).Where(v => !v.IsEmpty).ToList();
        double n = entries.Count;
        int empty = entries.Count(IsEmptyEntry);
        var numbers = flat.OfType<NumberValue>().Select(v => v.Number).ToList();
        var dates = flat.OfType<DateValue>().ToList();
        int isChecked = entries.Count(e => e is BoolValue { Bool: true });

        return function switch
        {
            ShowOriginal => Value.OfList(flat),
            ShowUnique => Value.OfList(flat.Distinct()),
            CountAll => Value.OfNumber(n),
            CountValues => Value.OfNumber(flat.Count),
            CountUnique => Value.OfNumber(flat.Distinct().Count()),
            CountEmpty => Value.OfNumber(empty),
            CountNotEmpty => Value.OfNumber(n - empty),
            PercentEmpty => Value.OfNumber(n == 0 ? 0 : empty / n),
            PercentNotEmpty => Value.OfNumber(n == 0 ? 0 : (n - empty) / n),
            Sum => Value.OfNumber(numbers.Sum()),
            Average => numbers.Count == 0 ? Value.Null : Value.OfNumber(numbers.Average()),
            Median => numbers.Count == 0 ? Value.Null : Value.OfNumber(MedianOf(numbers)),
            Min => numbers.Count == 0 ? Value.Null : Value.OfNumber(numbers.Min()),
            Max => numbers.Count == 0 ? Value.Null : Value.OfNumber(numbers.Max()),
            Range => numbers.Count == 0 ? Value.Null : Value.OfNumber(numbers.Max() - numbers.Min()),
            Earliest => dates.Count == 0 ? Value.Null : dates.MinBy(d => d.Start)! with { End = null },
            Latest => dates.Count == 0 ? Value.Null : LatestOf(dates),
            DateRange => dates.Count == 0 ? Value.Null
                : Value.OfNumber((dates.Max(d => d.End ?? d.Start) - dates.Min(d => d.Start)).TotalDays),
            Checked => Value.OfNumber(isChecked),
            Unchecked => Value.OfNumber(n - isChecked),
            PercentChecked => Value.OfNumber(n == 0 ? 0 : isChecked / n),
            PercentUnchecked => Value.OfNumber(n == 0 ? 0 : (n - isChecked) / n),
            _ => new ErrorValue($"unknown function '{function}'"),
        };
    }

    private static bool IsEmptyEntry(Value v) => v is BoolValue ? false : v.IsEmpty;

    private static IEnumerable<Value> Flatten(Value v) => v is ListValue l ? l.Items.SelectMany(Flatten) : [v];

    private static DateValue LatestOf(List<DateValue> dates)
    {
        var l = dates.MaxBy(d => d.End ?? d.Start)!;
        return new DateValue(l.End ?? l.Start, null, l.HasTime);
    }

    private static double MedianOf(List<double> xs)
    {
        xs.Sort();
        var mid = xs.Count / 2;
        return xs.Count % 2 == 1 ? xs[mid] : (xs[mid - 1] + xs[mid]) / 2;
    }
}

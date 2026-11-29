using System.Collections.Immutable;
using System.Globalization;

namespace Skalda.Core.Databases;

/// <summary>
/// A runtime value of a database cell, rollup or formula. Stored JSON is converted to a Value for
/// filtering, sorting, grouping, aggregation and formulas.
/// </summary>
public abstract record Value
{
    public static readonly Value Null = NullValue.Instance;

    public virtual bool IsEmpty => false;

    /// <summary>Kind order used when values of different kinds are compared.</summary>
    internal abstract int KindRank { get; }

    public static Value OfText(string s) => new TextValue(s);
    public static Value OfNumber(double n) => new NumberValue(n);
    public static Value OfBool(bool b) => b ? BoolValue.True : BoolValue.False;
    public static Value OfList(IEnumerable<Value> items) => new ListValue([.. items]);

    /// <summary>Plain, culture-invariant text (used by conversions, text filters and exports).</summary>
    public abstract string ToPlainString();
    public override string ToString() => ToPlainString();
}

public sealed record NullValue : Value
{
    public static readonly NullValue Instance = new();
    private NullValue() { }
    public override bool IsEmpty => true;
    internal override int KindRank => 9;
    public override string ToPlainString() => "";
}

public sealed record TextValue(string Text) : Value
{
    public override bool IsEmpty => Text.Length == 0;
    internal override int KindRank => 2;
    public override string ToPlainString() => Text;
}

public sealed record NumberValue(double Number) : Value
{
    public override bool IsEmpty => double.IsNaN(Number);
    internal override int KindRank => 1;
    public override string ToPlainString() => Number.ToString("0.############", CultureInfo.InvariantCulture);
}

public sealed record BoolValue(bool Bool) : Value
{
    public static readonly BoolValue True = new(true), False = new(false);
    internal override int KindRank => 0;
    public override string ToPlainString() => Bool ? "true" : "false";
}

/// <summary>A date or date-time (wall-clock time in the workspace time zone) with an optional end.</summary>
public sealed record DateValue(DateTime Start, DateTime? End = null, bool HasTime = false) : Value
{
    internal override int KindRank => 3;

    public static string Format(DateTime d, bool hasTime) =>
        hasTime ? d.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public override string ToPlainString() =>
        End is null ? Format(Start, HasTime) : $"{Format(Start, HasTime)} → {Format(End.Value, HasTime)}";

    public static bool TryParse(string? s, out DateTime value, out bool hasTime)
    {
        hasTime = false;
        value = default;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim();
        string[] dateOnly = ["yyyy-MM-dd", "yyyy/MM/dd", "dd.MM.yyyy", "MM/dd/yyyy", "MMMM d, yyyy", "MMM d, yyyy", "d MMMM yyyy"];
        if (DateTime.TryParseExact(s, dateOnly, CultureInfo.InvariantCulture, DateTimeStyles.None, out value)) return true;
        string[] withTime = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"];
        if (DateTime.TryParseExact(s, withTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out value)) { hasTime = true; return true; }
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dto))
        {
            value = dto.LocalDateTime;
            hasTime = value.TimeOfDay != TimeSpan.Zero;
            return true;
        }
        return false;
    }
}

public sealed record PageValue(string Id, string Title) : Value
{
    internal override int KindRank => 4;
    public override string ToPlainString() => Title;
}

public sealed record ListValue(ImmutableArray<Value> Items) : Value
{
    public override bool IsEmpty => Items.IsDefaultOrEmpty;
    internal override int KindRank => 5;
    public override string ToPlainString() => Items.IsDefaultOrEmpty ? "" : string.Join(", ", Items.Select(i => i.ToPlainString()));
    public bool Equals(ListValue? other) => other is not null && Items.SequenceEqual(other.Items);
    public override int GetHashCode() => Items.Aggregate(17, (h, v) => h * 31 + v.GetHashCode());
}

public sealed record ErrorValue(string Message) : Value
{
    internal override int KindRank => 8;
    public override string ToPlainString() => "#ERROR: " + Message;
}

/// <summary>
/// Orders values: numbers numerically, text case-insensitively (invariant culture), dates by start,
/// false before true, lists by their first item, pages by title. Mixed kinds are ordered by kind.
/// </summary>
public sealed class ValueComparer : IComparer<Value>
{
    public static readonly ValueComparer Instance = new();
    private static readonly StringComparer Text = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase);

    public int Compare(Value? x, Value? y)
    {
        x ??= Value.Null;
        y ??= Value.Null;
        if (x is ListValue lx) x = lx.IsEmpty ? Value.Null : lx.Items[0];
        if (y is ListValue ly) y = ly.IsEmpty ? Value.Null : ly.Items[0];
        return (x, y) switch
        {
            (NumberValue a, NumberValue b) => a.Number.CompareTo(b.Number),
            (TextValue a, TextValue b) => Text.Compare(a.Text, b.Text),
            (DateValue a, DateValue b) => a.Start.CompareTo(b.Start),
            (BoolValue a, BoolValue b) => a.Bool.CompareTo(b.Bool),
            (PageValue a, PageValue b) => Text.Compare(a.Title, b.Title),
            _ when x.KindRank == y.KindRank => Text.Compare(x.ToPlainString(), y.ToPlainString()),
            _ => x.KindRank.CompareTo(y.KindRank),
        };
    }

    public static bool TextEquals(string a, string b) => Text.Equals(a, b);
}

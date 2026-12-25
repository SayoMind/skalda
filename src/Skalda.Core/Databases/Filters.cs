using System.Globalization;
using System.Text.Json.Nodes;

namespace Skalda.Core.Databases;

/// <summary>Filter operators.</summary>
public static class FilterOps
{
    public const string Equals_ = "equals", DoesNotEqual = "does_not_equal";
    public const string Contains = "contains", DoesNotContain = "does_not_contain", StartsWith = "starts_with", EndsWith = "ends_with";
    public const string IsEmpty = "is_empty", IsNotEmpty = "is_not_empty";
    public const string GreaterThan = "greater_than", LessThan = "less_than";
    public const string GreaterThanOrEqual = "greater_than_or_equal_to", LessThanOrEqual = "less_than_or_equal_to";
    public const string Before = "before", After = "after", OnOrBefore = "on_or_before", OnOrAfter = "on_or_after", IsWithin = "is_within";
}

/// <summary>
/// Evaluates a filter tree against a row. Groups: <c>{"and":[...]}</c> / <c>{"or":[...]}</c> (nestable).
/// Conditions: <c>{"property":"&lt;id&gt;","op":"contains","value":...}</c>. Operators work on the runtime
/// <see cref="Value"/>, so they apply equally to stored cells, rollups and formulas. Text matching is
/// case-insensitive. Date values may be ISO dates or: today, tomorrow, yesterday, one_week_ago,
/// one_week_from_now, one_month_ago, one_month_from_now; is_within takes past_week, next_week,
/// past_month, next_month, past_year, next_year.
/// </summary>
public static class Filters
{
    private static readonly CompareInfo Cmp = CultureInfo.InvariantCulture.CompareInfo;

    public static JsonObject And(params JsonNode[] items) => new() { ["and"] = new JsonArray(items) };
    public static JsonObject Or(params JsonNode[] items) => new() { ["or"] = new JsonArray(items) };
    public static JsonObject Where(string propertyId, string op, JsonNode? value = null) =>
        new() { ["property"] = propertyId, ["op"] = op, ["value"] = value };

    /// <summary>
    /// True when the row passes. <paramref name="valueOf"/> returns null for an unknown property; such
    /// conditions are ignored (e.g. after the property was deleted).
    /// </summary>
    public static bool Matches(JsonNode? filter, Func<string, Value?> valueOf, DateTime now)
    {
        if (filter is not JsonObject o) return true;
        if (o["and"] is JsonArray and) return and.All(n => Matches(n, valueOf, now));
        if (o["or"] is JsonArray or) return or.Count == 0 || or.Any(n => Matches(n, valueOf, now));
        var prop = o["property"]?.GetValue<string>();
        var op = o["op"]?.GetValue<string>();
        if (prop is null || op is null) return true;
        var v = valueOf(prop);
        return v is null || Test(v, op, o["value"], now);
    }

    public static bool Test(Value v, string op, JsonNode? arg, DateTime now)
    {
        switch (op)
        {
            case FilterOps.IsEmpty: return v.IsEmpty || v is ErrorValue;
            case FilterOps.IsNotEmpty: return !(v.IsEmpty || v is ErrorValue);
        }
        if (v is ErrorValue) return false;
        if (v is NullValue) return op is FilterOps.DoesNotEqual or FilterOps.DoesNotContain;

        if (v is ListValue list)
        {
            bool any = list.Items.Any(i => ItemEquals(i, arg));
            bool textContains = TextOp(list.ToPlainString(), FilterOps.Contains, arg);
            return op switch
            {
                FilterOps.Equals_ => any,
                FilterOps.DoesNotEqual => !any,
                FilterOps.Contains => any || textContains,
                FilterOps.DoesNotContain => !any && !textContains,
                FilterOps.StartsWith or FilterOps.EndsWith => TextOp(list.ToPlainString(), op, arg),
                _ => list.Items.Any(i => Test(i, op, arg, now)),
            };
        }

        return v switch
        {
            TextValue t => TextOp(t.Text, op, arg),
            PageValue p => ItemEquals(p, arg) ? op is FilterOps.Equals_ or FilterOps.Contains : TextOp(p.Title, op, arg),
            NumberValue n => NumberOp(n.Number, op, arg),
            BoolValue b => BoolArg(arg) is { } want && (op switch
            {
                FilterOps.Equals_ => b.Bool == want,
                FilterOps.DoesNotEqual => b.Bool != want,
                _ => false,
            }),
            DateValue d => DateOp(d, op, arg, now),
            _ => false,
        };
    }

    private static bool ItemEquals(Value item, JsonNode? arg)
    {
        var s = ArgString(arg);
        if (s is null) return false;
        return item switch
        {
            PageValue p => p.Id == s || ValueComparer.TextEquals(p.Title, s),
            _ => ValueComparer.TextEquals(item.ToPlainString(), s),
        };
    }

    private static bool TextOp(string text, string op, JsonNode? arg)
    {
        var s = ArgString(arg) ?? "";
        const CompareOptions ci = CompareOptions.IgnoreCase;
        return op switch
        {
            FilterOps.Equals_ => Cmp.Compare(text, s, ci) == 0,
            FilterOps.DoesNotEqual => Cmp.Compare(text, s, ci) != 0,
            FilterOps.Contains => Cmp.IndexOf(text, s, ci) >= 0,
            FilterOps.DoesNotContain => Cmp.IndexOf(text, s, ci) < 0,
            FilterOps.StartsWith => Cmp.IsPrefix(text, s, ci),
            FilterOps.EndsWith => Cmp.IsSuffix(text, s, ci),
            _ => false,
        };
    }

    private static bool NumberOp(double x, string op, JsonNode? arg)
    {
        if (ArgNumber(arg) is not { } y) return op == FilterOps.DoesNotEqual;
        return op switch
        {
            FilterOps.Equals_ => x == y,
            FilterOps.DoesNotEqual => x != y,
            FilterOps.GreaterThan => x > y,
            FilterOps.LessThan => x < y,
            FilterOps.GreaterThanOrEqual => x >= y,
            FilterOps.LessThanOrEqual => x <= y,
            _ => false,
        };
    }

    private static bool DateOp(DateValue d, string op, JsonNode? arg, DateTime now)
    {
        var start = d.Start.Date;
        var end = (d.End ?? d.Start).Date;
        var today = now.Date;
        if (op == FilterOps.IsWithin)
        {
            (DateTime From, DateTime To)? window = ArgString(arg) switch
            {
                "past_week" => (today.AddDays(-7), today),
                "next_week" => (today, today.AddDays(7)),
                "past_month" => (today.AddMonths(-1), today),
                "next_month" => (today, today.AddMonths(1)),
                "past_year" => (today.AddYears(-1), today),
                "next_year" => (today, today.AddYears(1)),
                _ => null,
            };
            return window is { } w && start <= w.To && end >= w.From;
        }
        if (ResolveDate(ArgString(arg), today) is not { } t) return false;
        return op switch
        {
            FilterOps.Equals_ => start <= t && t <= end,
            FilterOps.DoesNotEqual => !(start <= t && t <= end),
            FilterOps.Before => start < t,
            FilterOps.After => start > t,
            FilterOps.OnOrBefore => start <= t,
            FilterOps.OnOrAfter => start >= t,
            _ => false,
        };
    }

    internal static DateTime? ResolveDate(string? s, DateTime today) => s switch
    {
        null => null,
        "today" => today,
        "tomorrow" => today.AddDays(1),
        "yesterday" => today.AddDays(-1),
        "one_week_ago" => today.AddDays(-7),
        "one_week_from_now" => today.AddDays(7),
        "one_month_ago" => today.AddMonths(-1),
        "one_month_from_now" => today.AddMonths(1),
        _ => DateValue.TryParse(s, out var d, out _) ? d.Date : null,
    };

    // A JsonValue built in code (e.g. from an int) only yields its exact CLR type, so read every argument
    // through a properly disposed JsonDocument (no ArrayPool buffer leaks).
    private static string? ArgString(JsonNode? arg)
    {
        if (arg is not JsonValue v) return null;
        using var doc = System.Text.Json.JsonDocument.Parse(v.ToJsonString());
        return doc.RootElement.ValueKind switch
        {
            System.Text.Json.JsonValueKind.String => doc.RootElement.GetString(),
            System.Text.Json.JsonValueKind.Number => doc.RootElement.GetDouble().ToString(CultureInfo.InvariantCulture),
            System.Text.Json.JsonValueKind.True => "true",
            System.Text.Json.JsonValueKind.False => "false",
            _ => null,
        };
    }

    private static double? ArgNumber(JsonNode? arg)
    {
        if (arg is not JsonValue v) return null;
        using var doc = System.Text.Json.JsonDocument.Parse(v.ToJsonString());
        return doc.RootElement.ValueKind switch
        {
            System.Text.Json.JsonValueKind.Number => doc.RootElement.GetDouble(),
            System.Text.Json.JsonValueKind.String when double.TryParse(doc.RootElement.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) => p,
            _ => null,
        };
    }

    private static bool? BoolArg(JsonNode? arg)
    {
        if (arg is not JsonValue v) return null;
        using var doc = System.Text.Json.JsonDocument.Parse(v.ToJsonString());
        return doc.RootElement.ValueKind switch
        {
            System.Text.Json.JsonValueKind.True => true,
            System.Text.Json.JsonValueKind.False => false,
            System.Text.Json.JsonValueKind.String when bool.TryParse(doc.RootElement.GetString(), out var p) => p,
            _ => null,
        };
    }
}

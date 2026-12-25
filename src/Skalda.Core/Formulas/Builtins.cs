using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Skalda.Core.Databases;
using static Skalda.Core.Formulas.Interpreter;

namespace Skalda.Core.Formulas;

/// <summary>Eagerly-evaluated built-in functions. Control flow (if, let, map…) lives in <see cref="Interpreter"/>.</summary>
internal static class Builtins
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>Every function name the language knows (for validation and editor autocomplete).</summary>
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal)
    {
        // control flow (Interpreter)
        "if", "ifs", "and", "or", "let", "lets", "map", "filter", "find", "findIndex", "some", "every", "count", "prop",
        // logic
        "not", "empty",
        // math
        "add", "subtract", "multiply", "divide", "mod", "pow", "sqrt", "cbrt", "abs", "sign", "round", "floor", "ceil",
        "exp", "ln", "log10", "log2", "min", "max", "sum", "mean", "average", "median", "toNumber", "pi", "e",
        // text
        "length", "contains", "includes", "replace", "replaceAll", "test", "match", "lower", "upper", "trim", "split",
        "join", "slice", "substring", "repeat", "padStart", "padEnd", "startsWith", "endsWith", "format", "concat",
        "link", "style", "unstyle", "equal", "unequal",
        // dates
        "now", "today", "dateAdd", "dateSubtract", "dateBetween", "dateRange", "dateStart", "dateEnd", "start", "end",
        "formatDate", "parseDate", "year", "month", "date", "day", "week", "hour", "minute", "timestamp", "fromTimestamp",
        // lists
        "at", "first", "last", "sort", "reverse", "unique", "flat",
        // page
        "id",
    };

    public static bool IsReserved(string name) => name is "true" or "false" or "current" or "index" or "not" or "and" or "or";

    public static Value Call(Interpreter it, CallNode call, Value[] a)
    {
        int P(int i) => call.Args[i].Pos;
        double N(int i) => Num(a[i], P(i));
        string T(int i) => Text(a[i]);
        void Arity(int min, int max) => Interpreter.Arity(call, min, max);

        switch (call.Name)
        {
            // ------------------------------------------------------------ logic
            case "not": Arity(1, 1); return Value.OfBool(!Truthy(a[0], P(0)));
            case "empty": Arity(1, 1); return Value.OfBool(a[0].IsEmpty || a[0] is NumberValue { Number: 0 });
            case "equal": Arity(2, 2); return Value.OfBool(ValuesEqual(a[0], a[1]));
            case "unequal": Arity(2, 2); return Value.OfBool(!ValuesEqual(a[0], a[1]));

            // ------------------------------------------------------------ math
            case "add":
                Arity(2, 2);
                return a[0] is TextValue || a[1] is TextValue ? Value.OfText(T(0) + T(1)) : Value.OfNumber(N(0) + N(1));
            case "subtract": Arity(2, 2); return Value.OfNumber(N(0) - N(1));
            case "multiply": Arity(2, 2); return Value.OfNumber(N(0) * N(1));
            case "divide":
                Arity(2, 2);
                if (N(1) == 0) throw new FormulaException("Division by zero", call.Pos);
                return Value.OfNumber(N(0) / N(1));
            case "mod":
                Arity(2, 2);
                if (N(1) == 0) throw new FormulaException("Division by zero", call.Pos);
                return Value.OfNumber(N(0) % N(1));
            case "pow": Arity(2, 2); return Value.OfNumber(Math.Pow(N(0), N(1)));
            case "sqrt": Arity(1, 1); return Finite(Math.Sqrt(N(0)), call);
            case "cbrt": Arity(1, 1); return Value.OfNumber(Math.Cbrt(N(0)));
            case "abs": Arity(1, 1); return Value.OfNumber(Math.Abs(N(0)));
            case "sign": Arity(1, 1); return Value.OfNumber(Math.Sign(N(0)));
            case "round":
            {
                Arity(1, 2);
                var places = a.Length > 1 ? (int)N(1) : 0;
                var f = Math.Pow(10, places);
                return Value.OfNumber(Math.Floor(N(0) * f + 0.5) / f); // half up, like Notion
            }
            case "floor": Arity(1, 1); return Value.OfNumber(Math.Floor(N(0)));
            case "ceil": Arity(1, 1); return Value.OfNumber(Math.Ceiling(N(0)));
            case "exp": Arity(1, 1); return Value.OfNumber(Math.Exp(N(0)));
            case "ln": Arity(1, 1); return Finite(Math.Log(N(0)), call);
            case "log10": Arity(1, 1); return Finite(Math.Log10(N(0)), call);
            case "log2": Arity(1, 1); return Finite(Math.Log2(N(0)), call);
            case "pi": Arity(0, 0); return Value.OfNumber(Math.PI);
            case "e": Arity(0, 0); return Value.OfNumber(Math.E);
            case "min": case "max": case "sum": case "mean": case "average": case "median":
            {
                Arity(1, int.MaxValue);
                var nums = new List<double>();
                for (var i = 0; i < a.Length; i++)
                    foreach (var v in a[i] is ListValue l ? l.Items.AsEnumerable() : [a[i]])
                        if (!v.IsEmpty) nums.Add(Num(v, P(i)));
                if (call.Name == "sum") return Value.OfNumber(nums.Sum());
                if (nums.Count == 0) return Value.Null;
                return call.Name switch
                {
                    "min" => Value.OfNumber(nums.Min()),
                    "max" => Value.OfNumber(nums.Max()),
                    "median" => Aggregates.Apply(Aggregates.Median, nums.Select(Value.OfNumber).ToList()),
                    _ => Value.OfNumber(nums.Average()),
                };
            }
            case "toNumber":
            {
                Arity(1, 1);
                return a[0] switch
                {
                    NumberValue n => n,
                    BoolValue b => Value.OfNumber(b.Bool ? 1 : 0),
                    DateValue d => Value.OfNumber(Timestamp(d.Start)),
                    NullValue => Value.Null,
                    _ => double.TryParse(T(0).Trim(), NumberStyles.Float, Inv, out var parsed) ? Value.OfNumber(parsed) : Value.Null,
                };
            }

            // ------------------------------------------------------------ text
            case "length":
                Arity(1, 1);
                return Value.OfNumber(a[0] is ListValue lv ? lv.Items.Length : new StringInfo(T(0)).LengthInTextElements);
            case "contains": case "includes":
                Arity(2, 2);
                return a[0] is ListValue cl
                    ? Value.OfBool(cl.Items.Any(i => ValuesEqual(i, a[1])))
                    : Value.OfBool(T(0).Contains(T(1), StringComparison.Ordinal));
            case "startsWith": Arity(2, 2); return Value.OfBool(T(0).StartsWith(T(1), StringComparison.Ordinal));
            case "endsWith": Arity(2, 2); return Value.OfBool(T(0).EndsWith(T(1), StringComparison.Ordinal));
            case "replace": Arity(3, 3); return Value.OfText(ExecRegex(call, () => Rx(T(1), call).Replace(T(0), T(2), 1)));
            case "replaceAll": Arity(3, 3); return Value.OfText(ExecRegex(call, () => Rx(T(1), call).Replace(T(0), T(2))));
            case "test": Arity(2, 2); return Value.OfBool(ExecRegex(call, () => Rx(T(1), call).IsMatch(T(0))));
            case "match": Arity(2, 2); return Value.OfList(ExecRegex(call, () => Rx(T(1), call).Matches(T(0)).Select(m => Value.OfText(m.Value)).ToArray()));
            case "lower": Arity(1, 1); return Value.OfText(T(0).ToLowerInvariant());
            case "upper": Arity(1, 1); return Value.OfText(T(0).ToUpperInvariant());
            case "trim": Arity(1, 1); return Value.OfText(T(0).Trim());
            case "split":
                Arity(1, 2);
                return Value.OfList((a.Length > 1 && T(1).Length > 0 ? T(0).Split(T(1)) : T(0).Select(c => c.ToString()).ToArray()).Select(Value.OfText));
            case "join":
                Arity(1, 2);
                return Value.OfText(string.Join(a.Length > 1 ? T(1) : "", AsList(a[0], P(0)).Select(Text)));
            case "slice": case "substring":
            {
                Arity(2, 3);
                if (a[0] is ListValue sl)
                {
                    var (s, e) = Range(sl.Items.Length, N(1), a.Length > 2 ? N(2) : null);
                    return Value.OfList(sl.Items[s..e]);
                }
                var text = T(0);
                var (ts, te) = Range(text.Length, N(1), a.Length > 2 ? N(2) : null);
                return Value.OfText(text[ts..te]);
            }
            case "repeat":
            {
                Arity(2, 2);
                var times = (int)N(1);
                if (times < 0 || times * (long)T(0).Length > 100_000) throw new FormulaException("repeat() count is out of range", call.Pos);
                return Value.OfText(new StringBuilder().Insert(0, T(0), times).ToString());
            }
            case "padStart": case "padEnd":
            {
                Arity(2, 3);
                var width = Math.Clamp((int)N(1), 0, 10_000);
                var pad = a.Length > 2 && T(2).Length > 0 ? T(2) : " ";
                var s = T(0);
                var fill = new StringBuilder();
                while (s.Length + fill.Length < width) fill.Append(pad);
                var f = fill.ToString()[..Math.Max(0, width - s.Length)];
                return Value.OfText(call.Name == "padStart" ? f + s : s + f);
            }
            case "format": Arity(1, 1); return Value.OfText(T(0));
            case "concat":
                Arity(1, int.MaxValue);
                return a.All(v => v is ListValue or NullValue)
                    ? Value.OfList(a.SelectMany((v, i) => AsList(v, P(i))))
                    : Value.OfText(string.Concat(a.Select(Text)));
            case "link": Arity(2, 2); return Value.OfText(T(0));
            case "style": Arity(1, int.MaxValue); return Value.OfText(T(0));
            case "unstyle": Arity(1, 2); return Value.OfText(T(0));

            // ------------------------------------------------------------ dates
            case "now": Arity(0, 0); return new DateValue(Trim(it.Context.Now), null, true);
            case "today": Arity(0, 0); return new DateValue(it.Context.Now.Date);
            case "dateAdd": case "dateSubtract":
            {
                Arity(3, 3);
                var d = Date(a[0], P(0));
                var amount = N(1) * (call.Name == "dateSubtract" ? -1 : 1);
                var unit = T(2);
                return new DateValue(AddUnits(d.Start, amount, unit, call), d.End is { } e ? AddUnits(e, amount, unit, call) : null,
                    d.HasTime || unit.StartsWith("hour", StringComparison.Ordinal) || unit.StartsWith("minute", StringComparison.Ordinal) || unit.StartsWith("second", StringComparison.Ordinal));
            }
            case "dateBetween":
                Arity(3, 3);
                return Value.OfNumber(Between(Date(a[0], P(0)).Start, Date(a[1], P(1)).Start, T(2), call));
            case "dateRange":
            {
                Arity(2, 2);
                var s = Date(a[0], P(0));
                var e = Date(a[1], P(1));
                return new DateValue(s.Start, e.End ?? e.Start, s.HasTime || e.HasTime);
            }
            case "dateStart": case "start": Arity(1, 1); { var d = Date(a[0], P(0)); return d with { End = null }; }
            case "dateEnd": case "end": Arity(1, 1); { var d = Date(a[0], P(0)); return new DateValue(d.End ?? d.Start, null, d.HasTime); }
            case "formatDate":
                Arity(1, 2);
                return Value.OfText(FormatDate(Date(a[0], P(0)).Start, a.Length > 1 ? T(1) : "MMMM D, YYYY"));
            case "parseDate":
                Arity(1, 1);
                return DateValue.TryParse(T(0), out var pd, out var hasTime) ? new DateValue(pd, null, hasTime) : throw new FormulaException($"Cannot parse \"{T(0)}\" as a date", P(0));
            case "year": Arity(1, 1); return Value.OfNumber(Date(a[0], P(0)).Start.Year);
            case "month": Arity(1, 1); return Value.OfNumber(Date(a[0], P(0)).Start.Month);
            case "date": Arity(1, 1); return Value.OfNumber(Date(a[0], P(0)).Start.Day);
            case "day": Arity(1, 1); return Value.OfNumber(((int)Date(a[0], P(0)).Start.DayOfWeek + 6) % 7 + 1); // 1 = Monday … 7 = Sunday
            case "week": Arity(1, 1); return Value.OfNumber(ISOWeek.GetWeekOfYear(Date(a[0], P(0)).Start));
            case "hour": Arity(1, 1); return Value.OfNumber(Date(a[0], P(0)).Start.Hour);
            case "minute": Arity(1, 1); return Value.OfNumber(Date(a[0], P(0)).Start.Minute);
            case "timestamp": Arity(1, 1); return Value.OfNumber(Timestamp(Date(a[0], P(0)).Start));
            case "fromTimestamp":
            {
                Arity(1, 1);
                var rawMs = N(0);
                if (!double.IsFinite(rawMs) || rawMs < -62135596800000.0 || rawMs > 253402300799999.0)
                    throw new FormulaException("Timestamp is out of range", P(0));
                try
                {
                    return new DateValue(DateTime.SpecifyKind(DateTimeOffset.FromUnixTimeMilliseconds((long)rawMs).UtcDateTime, DateTimeKind.Unspecified), null, true);
                }
                catch (ArgumentOutOfRangeException)
                {
                    throw new FormulaException("Timestamp is out of range", P(0));
                }
            }

            // ------------------------------------------------------------ lists
            case "at":
            {
                Arity(2, 2);
                var l = AsList(a[0], P(0));
                var i = (int)N(1);
                if (i < 0) i += l.Length;
                return i >= 0 && i < l.Length ? l[i] : Value.Null;
            }
            case "first": Arity(1, 1); { var l = AsList(a[0], P(0)); return l.Length > 0 ? l[0] : Value.Null; }
            case "last": Arity(1, 1); { var l = AsList(a[0], P(0)); return l.Length > 0 ? l[^1] : Value.Null; }
            case "sort": Arity(1, 1); return Value.OfList(AsList(a[0], P(0)).OrderBy(v => v, ValueComparer.Instance));
            case "reverse": Arity(1, 1); return Value.OfList(AsList(a[0], P(0)).Reverse());
            case "unique":
            {
                Arity(1, 1);
                var result = new List<Value>();
                foreach (var v in AsList(a[0], P(0)))
                    if (!result.Any(r => ValuesEqual(r, v))) result.Add(v);
                return Value.OfList(result);
            }
            case "flat": Arity(1, 1); return Value.OfList(AsList(a[0], P(0)).SelectMany(v => v is ListValue l ? l.Items.AsEnumerable() : [v]));

            // ------------------------------------------------------------ page
            case "id":
                Arity(0, 1);
                return a.Length == 0 ? Value.OfText(it.Context.PageId)
                    : a[0] is PageValue pv ? Value.OfText(pv.Id) : throw new FormulaException("id() expects a page", P(0));

            default:
                throw new FormulaException($"Unknown function '{call.Name}'", call.Pos);
        }
    }

    private static Value Finite(double d, CallNode call) =>
        double.IsFinite(d) ? Value.OfNumber(d) : throw new FormulaException($"{call.Name}() is undefined for this value", call.Pos);

    private static (int Start, int End) Range(int length, double start, double? end)
    {
        int Norm(double x) { var i = (int)x; if (i < 0) i += length; return Math.Clamp(i, 0, length); }
        var s = Norm(start);
        var e = end is null ? length : Norm(end.Value);
        return (s, Math.Max(s, e));
    }

    private static Regex Rx(string pattern, CallNode call)
    {
        try { return new Regex(pattern, RegexOptions.CultureInvariant, RegexTimeout); }
        catch (ArgumentException ex) { throw new FormulaException($"Invalid regular expression: {ex.Message}", call.Pos); }
    }

    private static DateValue Date(Value v, int pos) => v switch
    {
        DateValue d => d,
        TextValue t when DateValue.TryParse(t.Text, out var d, out var hasTime) => new DateValue(d, null, hasTime),
        _ => throw new FormulaException($"Expected a date but got {Describe(v)}", pos),
    };

    private static DateTime Trim(DateTime d) => new(d.Year, d.Month, d.Day, d.Hour, d.Minute, 0);

    /// <summary>Wall-clock time treated as UTC (formulas have no time zone of their own).</summary>
    private static double Timestamp(DateTime d) => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    private static string Unit(string unit, CallNode call)
    {
        var u = unit.Trim().ToLowerInvariant();
        if (u.EndsWith('s')) u = u[..^1];
        return u is "year" or "quarter" or "month" or "week" or "day" or "hour" or "minute" or "second" or "millisecond"
            ? u : throw new FormulaException($"Unknown date unit \"{unit}\" (use years, quarters, months, weeks, days, hours, minutes or seconds)", call.Pos);
    }

    private static DateTime AddUnits(DateTime d, double n, string unit, CallNode call)
    {
        try
        {
            return Unit(unit, call) switch
            {
                "year" => d.AddYears((int)n),
                "quarter" => d.AddMonths((int)n * 3),
                "month" => d.AddMonths((int)n),
                "week" => d.AddDays(n * 7),
                "day" => d.AddDays(n),
                "hour" => d.AddHours(n),
                "minute" => d.AddMinutes(n),
                "second" => d.AddSeconds(n),
                _ => d.AddMilliseconds(n),
            };
        }
        catch (ArgumentOutOfRangeException) { throw new FormulaException("Resulting date is out of range", call.Pos); }
    }

    /// <summary>Whole units from b to a (a − b), truncated toward zero.</summary>
    private static double Between(DateTime a, DateTime b, string unit, CallNode call)
    {
        var u = Unit(unit, call);
        if (u is "year" or "quarter" or "month")
        {
            var months = (a.Year - b.Year) * 12 + a.Month - b.Month;
            var anchored = b.AddMonths(months);
            if (months > 0 && anchored > a) months--;
            else if (months < 0 && anchored < a) months++;
            return u switch { "year" => Math.Truncate(months / 12.0), "quarter" => Math.Truncate(months / 3.0), _ => months };
        }
        var span = a - b;
        return Math.Truncate(u switch
        {
            "week" => span.TotalDays / 7,
            "day" => span.TotalDays,
            "hour" => span.TotalHours,
            "minute" => span.TotalMinutes,
            "second" => span.TotalSeconds,
            _ => span.TotalMilliseconds,
        });
    }

    /// <summary>Moment.js-style format tokens: YYYY YY MMMM MMM MM M Do DD D dddd ddd HH H hh h mm m ss s A a, [literal].</summary>
    internal static string FormatDate(DateTime d, string format)
    {
        string[] tokens = ["YYYY", "YY", "MMMM", "MMM", "MM", "M", "Do", "DD", "D", "dddd", "ddd", "HH", "H", "hh", "h", "mm", "m", "ss", "s", "A", "a"];
        var sb = new StringBuilder();
        var i = 0;
        while (i < format.Length)
        {
            if (format[i] == '[')
            {
                var close = format.IndexOf(']', i + 1);
                if (close < 0) { sb.Append(format[(i + 1)..]); break; }
                sb.Append(format, i + 1, close - i - 1);
                i = close + 1;
                continue;
            }
            var tok = tokens.FirstOrDefault(t => string.CompareOrdinal(format, i, t, 0, t.Length) == 0);
            if (tok is null) { sb.Append(format[i++]); continue; }
            var h12 = d.Hour % 12 == 0 ? 12 : d.Hour % 12;
            sb.Append(tok switch
            {
                "YYYY" => d.Year.ToString("0000", Inv),
                "YY" => (d.Year % 100).ToString("00", Inv),
                "MMMM" => d.ToString("MMMM", Inv),
                "MMM" => d.ToString("MMM", Inv),
                "MM" => d.Month.ToString("00", Inv),
                "M" => d.Month.ToString(Inv),
                "Do" => d.Day + Ordinal(d.Day),
                "DD" => d.Day.ToString("00", Inv),
                "D" => d.Day.ToString(Inv),
                "dddd" => d.ToString("dddd", Inv),
                "ddd" => d.ToString("ddd", Inv),
                "HH" => d.Hour.ToString("00", Inv),
                "H" => d.Hour.ToString(Inv),
                "hh" => h12.ToString("00", Inv),
                "h" => h12.ToString(Inv),
                "mm" => d.Minute.ToString("00", Inv),
                "m" => d.Minute.ToString(Inv),
                "ss" => d.Second.ToString("00", Inv),
                "s" => d.Second.ToString(Inv),
                "A" => d.Hour < 12 ? "AM" : "PM",
                _ => d.Hour < 12 ? "am" : "pm",
            });
            i += tok.Length;
        }
        return sb.ToString();
    }

    private static T ExecRegex<T>(CallNode call, Func<T> action)
    {
        try { return action(); }
        catch (RegexMatchTimeoutException)
        {
            throw new FormulaException("Regular expression timed out", call.Pos);
        }
    }

    private static string Ordinal(int n) => (n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
}

using Skalda.Core.Databases;

namespace Skalda.Core.Formulas;

/// <summary>Result of checking a formula without evaluating it (for the formula editor).</summary>
public sealed record FormulaCheck(bool IsValid, string? Error, int Position, IReadOnlyList<string> ReferencedProperties);

/// <summary>
/// The Notion-2.0-style formula language. Parsed formulas are cached. Evaluation errors become an
/// <see cref="ErrorValue"/> with a message (the cell shows it); they never throw to the caller.
/// </summary>
public sealed class FormulaEngine : IFormulaEngine
{
    private const int CacheLimit = 1024;
    private readonly Dictionary<string, object> _cache = new(StringComparer.Ordinal); // Node or FormulaException

    public Value Evaluate(string expression, FormulaContext context)
    {
        try
        {
            var node = ParseCached(expression);
            var v = new Interpreter(context).Eval(node, Env.Empty);
            return v is NumberValue { Number: var n } && !double.IsFinite(n) ? new ErrorValue("Result is not a finite number") : v;
        }
        catch (FormulaException ex)
        {
            return new ErrorValue(ex.Message);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return new ErrorValue("Regular expression timed out");
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return new ErrorValue(ex.Message);
        }
    }

    /// <summary>Parses and validates function names; lists the properties referenced via prop("…").</summary>
    public static FormulaCheck Check(string expression)
    {
        try
        {
            var node = Parser.Parse(expression);
            var props = new List<string>();
            Walk(node, props);
            return new FormulaCheck(true, null, -1, props.Distinct(StringComparer.Ordinal).ToList());
        }
        catch (FormulaException ex)
        {
            return new FormulaCheck(false, ex.Message, ex.Position, []);
        }
    }

    /// <summary>Known function names (for autocomplete).</summary>
    public static IReadOnlySet<string> FunctionNames => Builtins.Names;

    private static void Walk(Node n, List<string> props)
    {
        switch (n)
        {
            case CallNode c:
                if (!Builtins.Names.Contains(c.Name)) throw new FormulaException($"Unknown function '{c.Name}'", c.Pos);
                if (c.Name == "prop" && c.Args is [LiteralNode { Value: TextValue t }]) props.Add(t.Text);
                foreach (var a in c.Args) Walk(a, props);
                break;
            case ListNode l: foreach (var i in l.Items) Walk(i, props); break;
            case UnaryNode u: Walk(u.Operand, props); break;
            case BinaryNode b: Walk(b.Left, props); Walk(b.Right, props); break;
            case ConditionalNode c: Walk(c.Condition, props); Walk(c.Then, props); Walk(c.Else, props); break;
        }
    }

    private Node ParseCached(string expression)
    {
        lock (_cache)
        {
            if (_cache.TryGetValue(expression, out var cached))
                return cached is Node n ? n : throw (FormulaException)cached;
        }
        object result;
        try { result = Parser.Parse(expression); }
        catch (FormulaException ex) { result = ex; }
        lock (_cache)
        {
            if (_cache.Count >= CacheLimit) _cache.Clear();
            _cache[expression] = result;
        }
        return result is Node node ? node : throw (FormulaException)result;
    }
}

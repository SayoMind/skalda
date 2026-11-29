using System.Collections.Immutable;
using Skalda.Core.Databases;

namespace Skalda.Core.Formulas;

/// <summary>Variables in scope (let/lets, and current/index inside list functions).</summary>
internal sealed class Env(Env? parentEnv, string varName, Value varValue)
{
    private readonly Env? parent = parentEnv;
    private readonly string name = varName;
    private readonly Value value = varValue;

    public static readonly Env Empty = new(null, "", Value.Null);

    public Env With(string n, Value v) => new(this, n, v);

    public bool TryGet(string n, out Value v)
    {
        // Empty is the only Env without a parent; it holds no variable.
        for (var e = this; e.parent is not null; e = e.parent)
            if (e.name == n) { v = e.value; return true; }
        v = Value.Null;
        return false;
    }
}

/// <summary>Tree-walking evaluator. Control-flow functions evaluate their arguments lazily.</summary>
internal sealed class Interpreter(FormulaContext ctx)
{
    private int _depth;
    private const int MaxDepth = 256;

    public FormulaContext Context => ctx;

    public Value Eval(Node node, Env env)
    {
        if (++_depth > MaxDepth) throw new FormulaException("Formula is nested too deeply", node.Pos);
        try
        {
            var v = node switch
            {
                LiteralNode l => l.Value,
                ListNode l => Value.OfList(l.Items.Select(i => Eval(i, env))),
                IdentNode id => Ident(id, env),
                UnaryNode u => Unary(u, env),
                BinaryNode b => Binary(b, env),
                ConditionalNode c => Truthy(Eval(c.Condition, env), c.Condition.Pos) ? Eval(c.Then, env) : Eval(c.Else, env),
                CallNode call => Call(call, env),
                _ => throw new FormulaException("Unsupported expression", node.Pos),
            };
            if (v is ErrorValue e) throw new FormulaException(e.Message, node.Pos);
            return v;
        }
        finally
        {
            _depth--;
        }
    }

    private static Value Ident(IdentNode id, Env env)
    {
        if (env.TryGet(id.Name, out var v)) return v;
        return id.Name switch
        {
            "pi" => Value.OfNumber(Math.PI),
            "e" => Value.OfNumber(Math.E),
            "current" or "index" => throw new FormulaException($"'{id.Name}' can only be used inside map, filter and similar functions", id.Pos),
            _ => throw new FormulaException($"Unknown name '{id.Name}' (use prop(\"{id.Name}\") for a property)", id.Pos),
        };
    }

    private Value Unary(UnaryNode u, Env env)
    {
        var v = Eval(u.Operand, env);
        return u.Op switch
        {
            "-" => Value.OfNumber(-Num(v, u.Operand.Pos)),
            "!" => Value.OfBool(!Truthy(v, u.Operand.Pos)),
            _ => throw new FormulaException($"Unknown operator '{u.Op}'", u.Pos),
        };
    }

    private Value Binary(BinaryNode b, Env env)
    {
        if (b.Op == "&&") return Value.OfBool(Truthy(Eval(b.Left, env), b.Left.Pos) && Truthy(Eval(b.Right, env), b.Right.Pos));
        if (b.Op == "||") return Value.OfBool(Truthy(Eval(b.Left, env), b.Left.Pos) || Truthy(Eval(b.Right, env), b.Right.Pos));

        var l = Eval(b.Left, env);
        var r = Eval(b.Right, env);
        switch (b.Op)
        {
            case "+":
                if (l is TextValue || r is TextValue) return Value.OfText(Text(l) + Text(r));
                if (l is ListValue la && r is ListValue lb) return new ListValue(la.Items.AddRange(lb.Items));
                return Value.OfNumber(Num(l, b.Left.Pos) + Num(r, b.Right.Pos));
            case "-": return Value.OfNumber(Num(l, b.Left.Pos) - Num(r, b.Right.Pos));
            case "*": return Value.OfNumber(Num(l, b.Left.Pos) * Num(r, b.Right.Pos));
            case "/":
            {
                var d = Num(r, b.Right.Pos);
                if (d == 0) throw new FormulaException("Division by zero", b.Pos);
                return Value.OfNumber(Num(l, b.Left.Pos) / d);
            }
            case "%":
            {
                var d = Num(r, b.Right.Pos);
                if (d == 0) throw new FormulaException("Division by zero", b.Pos);
                return Value.OfNumber(Num(l, b.Left.Pos) % d);
            }
            case "^": return Value.OfNumber(Math.Pow(Num(l, b.Left.Pos), Num(r, b.Right.Pos)));
            case "==": return Value.OfBool(ValuesEqual(l, r));
            case "!=": return Value.OfBool(!ValuesEqual(l, r));
            case "<": return Value.OfBool(Compare(l, r, b.Pos) < 0);
            case ">": return Value.OfBool(Compare(l, r, b.Pos) > 0);
            case "<=": return Value.OfBool(Compare(l, r, b.Pos) <= 0);
            case ">=": return Value.OfBool(Compare(l, r, b.Pos) >= 0);
            default: throw new FormulaException($"Unknown operator '{b.Op}'", b.Pos);
        }
    }

    private Value Call(CallNode call, Env env)
    {
        var name = call.Name;
        var args = call.Args;
        switch (name)
        {
            case "if":
                Arity(call, 3, 3);
                return Truthy(Eval(args[0], env), args[0].Pos) ? Eval(args[1], env) : Eval(args[2], env);
            case "ifs":
                Arity(call, 2, int.MaxValue);
                for (var i = 0; i + 1 < args.Count; i += 2)
                    if (Truthy(Eval(args[i], env), args[i].Pos)) return Eval(args[i + 1], env);
                return args.Count % 2 == 1 ? Eval(args[^1], env) : Value.Null;
            case "and":
                Arity(call, 1, int.MaxValue);
                return Value.OfBool(args.All(a => Truthy(Eval(a, env), a.Pos)));
            case "or":
                Arity(call, 1, int.MaxValue);
                return Value.OfBool(args.Any(a => Truthy(Eval(a, env), a.Pos)));
            case "let":
                Arity(call, 3, 3);
                return Eval(args[2], env.With(VarName(args[0]), Eval(args[1], env)));
            case "lets":
            {
                if (args.Count < 3 || args.Count % 2 == 0) throw new FormulaException("lets(name1, value1, …, expression) needs name/value pairs and an expression", call.Pos);
                var e = env;
                for (var i = 0; i + 1 < args.Count; i += 2) e = e.With(VarName(args[i]), Eval(args[i + 1], e));
                return Eval(args[^1], e);
            }
            case "map": case "filter": case "find": case "findIndex": case "some": case "every": case "count":
                return ListFunction(call, env);
            case "sort" when args.Count == 2:
            {
                var list = AsList(Eval(args[0], env), args[0].Pos);
                var keyed = list.Select((v, i) => (v, key: Eval(args[1], env.With("current", v).With("index", Value.OfNumber(i))))).ToList();
                return Value.OfList(keyed.OrderBy(k => k.key, ValueComparer.Instance).Select(k => k.v));
            }
            case "prop":
            {
                if (args.Count == 2) throw new FormulaException("Reading properties of related pages is not supported yet", call.Pos);
                Arity(call, 1, 1);
                var propName = Text(Eval(args[0], env));
                try { return ctx.Prop(propName); }
                catch (FormulaPropertyException ex) { throw new FormulaException(ex.Message, args[0].Pos); }
            }
        }

        var values = new Value[args.Count];
        for (var i = 0; i < args.Count; i++) values[i] = Eval(args[i], env);
        return Builtins.Call(this, call, values);
    }

    private Value ListFunction(CallNode call, Env env)
    {
        Arity(call, 2, 2);
        var list = AsList(Eval(call.Args[0], env), call.Args[0].Pos);
        var body = call.Args[1];
        Value Apply(Value item, int i) => Eval(body, env.With("current", item).With("index", Value.OfNumber(i)));
        bool Test(Value item, int i) => Truthy(Apply(item, i), body.Pos);

        switch (call.Name)
        {
            case "map": return Value.OfList(list.Select(Apply));
            case "filter": return Value.OfList(list.Where(Test));
            case "count": return Value.OfNumber(list.Where(Test).Count());
            case "some": return Value.OfBool(list.Select((v, i) => (v, i)).Any(t => Test(t.v, t.i)));
            case "every": return Value.OfBool(list.Select((v, i) => (v, i)).All(t => Test(t.v, t.i)));
            case "find":
                for (var i = 0; i < list.Length; i++) if (Test(list[i], i)) return list[i];
                return Value.Null;
            default: // findIndex
                for (var i = 0; i < list.Length; i++) if (Test(list[i], i)) return Value.OfNumber(i);
                return Value.OfNumber(-1);
        }
    }

    private static string VarName(Node n) => n is IdentNode id && !Builtins.IsReserved(id.Name)
        ? id.Name
        : throw new FormulaException("Expected a variable name", n.Pos);

    // ---------------------------------------------------------------- coercions shared with Builtins

    internal static void Arity(CallNode call, int min, int max)
    {
        if (call.Args.Count < min || call.Args.Count > max)
        {
            var expected = min == max ? $"{min}" : max == int.MaxValue ? $"at least {min}" : $"{min} to {max}";
            throw new FormulaException($"{call.Name}() takes {expected} argument{(min == 1 && max == 1 ? "" : "s")}, got {call.Args.Count}", call.Pos);
        }
    }

    internal static double Num(Value v, int pos) => v switch
    {
        NumberValue n => n.Number,
        NullValue => 0,
        BoolValue b => throw new FormulaException($"Expected a number but got {(b.Bool ? "true" : "false")}", pos),
        _ => throw new FormulaException($"Expected a number but got {Describe(v)}", pos),
    };

    internal static string Text(Value v) => v is NullValue ? "" : v.ToPlainString();

    internal static ImmutableArray<Value> AsList(Value v, int pos) => v switch
    {
        ListValue l => l.Items.IsDefault ? [] : l.Items,
        NullValue => [],
        _ => throw new FormulaException($"Expected a list but got {Describe(v)}", pos),
    };

    internal static bool Truthy(Value v, int pos) => v switch
    {
        BoolValue b => b.Bool,
        NumberValue n => n.Number != 0 && !double.IsNaN(n.Number),
        TextValue t => t.Text.Length > 0,
        ListValue l => !l.IsEmpty,
        NullValue => false,
        DateValue or PageValue => true,
        ErrorValue e => throw new FormulaException(e.Message, pos),
        _ => false,
    };

    internal static bool ValuesEqual(Value a, Value b)
    {
        if (a.IsEmpty && b.IsEmpty && a is not NumberValue && b is not NumberValue) return true;
        return (a, b) switch
        {
            (NumberValue x, NumberValue y) => x.Number == y.Number,
            (TextValue x, TextValue y) => string.Equals(x.Text, y.Text, StringComparison.Ordinal),
            (DateValue x, DateValue y) => x.Start == y.Start && x.End == y.End,
            (PageValue x, PageValue y) => x.Id == y.Id,
            (ListValue x, ListValue y) => x.Items.Length == y.Items.Length && x.Items.Zip(y.Items).All(t => ValuesEqual(t.First, t.Second)),
            _ => a.Equals(b),
        };
    }

    internal static int Compare(Value a, Value b, int pos) => (a, b) switch
    {
        (NumberValue x, NumberValue y) => x.Number.CompareTo(y.Number),
        (NumberValue x, NullValue) => x.Number.CompareTo(0),
        (NullValue, NumberValue y) => 0.0.CompareTo(y.Number),
        (TextValue x, TextValue y) => string.Compare(x.Text, y.Text, StringComparison.InvariantCulture),
        (DateValue x, DateValue y) => x.Start.CompareTo(y.Start),
        (BoolValue x, BoolValue y) => x.Bool.CompareTo(y.Bool),
        _ => throw new FormulaException($"Cannot compare {Describe(a)} with {Describe(b)}", pos),
    };

    internal static string Describe(Value v) => v switch
    {
        NumberValue => "a number",
        TextValue => "text",
        BoolValue => "a boolean",
        DateValue => "a date",
        ListValue => "a list",
        PageValue => "a page",
        NullValue => "an empty value",
        _ => "a value",
    };
}

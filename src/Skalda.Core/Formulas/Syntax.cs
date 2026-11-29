using System.Globalization;
using System.Text;
using Skalda.Core.Databases;

namespace Skalda.Core.Formulas;

/// <summary>A formula error. <see cref="Position"/> is the 0-based character offset (−1 when unknown).</summary>
public sealed class FormulaException(string message, int position = -1) : InvalidOperationException(message)
{
    public int Position { get; } = position;
}

internal enum Tok { Number, String, Ident, LParen, RParen, LBracket, RBracket, Comma, Dot, Op, End }

internal readonly record struct Token(Tok Kind, string Text, int Pos, double Number = 0);

internal static class Lexer
{
    private static readonly string[] Ops = ["==", "!=", "<=", ">=", "&&", "||", "+", "-", "*", "/", "%", "^", "<", ">", "!", "?", ":"];

    public static List<Token> Tokenize(string src)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < src.Length)
        {
            var ch = src[i];
            if (char.IsWhiteSpace(ch)) { i++; continue; }
            var start = i;

            if (char.IsDigit(ch) || (ch == '.' && i + 1 < src.Length && char.IsDigit(src[i + 1])))
            {
                while (i < src.Length && (char.IsDigit(src[i]) || src[i] == '.')) i++;
                if (i < src.Length && src[i] is 'e' or 'E' && i + 1 < src.Length
                    && (char.IsDigit(src[i + 1]) || (src[i + 1] is '+' or '-' && i + 2 < src.Length && char.IsDigit(src[i + 2]))))
                {
                    i += 2;
                    while (i < src.Length && char.IsDigit(src[i])) i++;
                }
                var text = src[start..i];
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                    throw new FormulaException($"Invalid number '{text}'", start);
                tokens.Add(new Token(Tok.Number, text, start, n));
                continue;
            }

            if (ch is '"' or '\'' or '“' or '”')
            {
                var close = ch == '“' ? '”' : ch;
                var sb = new StringBuilder();
                i++;
                while (true)
                {
                    if (i >= src.Length) throw new FormulaException("Unterminated string", start);
                    var c = src[i];
                    if (c == close || (close == '"' && c == '”')) { i++; break; }
                    if (c == '\\' && i + 1 < src.Length)
                    {
                        i++;
                        sb.Append(src[i] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', var other => other });
                        i++;
                        continue;
                    }
                    sb.Append(c);
                    i++;
                }
                tokens.Add(new Token(Tok.String, sb.ToString(), start));
                continue;
            }

            if (char.IsLetter(ch) || ch == '_')
            {
                while (i < src.Length && (char.IsLetterOrDigit(src[i]) || src[i] == '_')) i++;
                tokens.Add(new Token(Tok.Ident, src[start..i], start));
                continue;
            }

            Tok? single = ch switch
            {
                '(' => Tok.LParen, ')' => Tok.RParen, '[' => Tok.LBracket, ']' => Tok.RBracket, ',' => Tok.Comma, '.' => Tok.Dot,
                _ => null,
            };
            if (single is { } s)
            {
                tokens.Add(new Token(s, ch.ToString(), start));
                i++;
                continue;
            }

            var op = Ops.FirstOrDefault(o => string.CompareOrdinal(src, i, o, 0, o.Length) == 0);
            if (op is null)
                throw new FormulaException(ch == '=' ? "Use '==' to compare values" : $"Unexpected character '{ch}'", start);
            tokens.Add(new Token(Tok.Op, op, start));
            i += op.Length;
        }
        tokens.Add(new Token(Tok.End, "", src.Length));
        return tokens;
    }
}

// ---------------------------------------------------------------- AST

internal abstract record Node(int Pos);
internal sealed record LiteralNode(Value Value, int Pos) : Node(Pos);
internal sealed record ListNode(IReadOnlyList<Node> Items, int Pos) : Node(Pos);
internal sealed record IdentNode(string Name, int Pos) : Node(Pos);
internal sealed record UnaryNode(string Op, Node Operand, int Pos) : Node(Pos);
internal sealed record BinaryNode(string Op, Node Left, Node Right, int Pos) : Node(Pos);
internal sealed record ConditionalNode(Node Condition, Node Then, Node Else, int Pos) : Node(Pos);
/// <summary>Function call; <c>a.f(b)</c> is parsed as <c>f(a, b)</c>.</summary>
internal sealed record CallNode(string Name, IReadOnlyList<Node> Args, int Pos) : Node(Pos);

/// <summary>
/// Pratt parser. Precedence (low → high): ?: , or/||, and/&amp;&amp;, == !=, &lt; &gt; &lt;= &gt;=, + -, * / %,
/// prefix - not !, ^ (right-assoc), postfix .method() and calls.
/// </summary>
internal sealed class Parser
{
    private readonly List<Token> _t;
    private int _i;

    private Parser(List<Token> tokens) => _t = tokens;

    public static Node Parse(string src)
    {
        if (string.IsNullOrWhiteSpace(src)) throw new FormulaException("Formula is empty", 0);
        var p = new Parser(Lexer.Tokenize(src));
        var node = p.Expr(0);
        if (p.Peek.Kind != Tok.End) throw new FormulaException($"Unexpected '{p.Peek.Text}'", p.Peek.Pos);
        return node;
    }

    private Token Peek => _t[_i];
    private Token Next() => _t[_i++];

    private Token Expect(Tok kind, string what)
    {
        var t = Peek;
        if (t.Kind != kind) throw new FormulaException(t.Kind == Tok.End ? $"Expected {what} at end of formula" : $"Expected {what} but found '{t.Text}'", t.Pos);
        return Next();
    }

    private static int InfixPrecedence(Token t) => t.Kind switch
    {
        Tok.Op => t.Text switch
        {
            "?" => 1,
            "||" => 2,
            "&&" => 3,
            "==" or "!=" => 4,
            "<" or ">" or "<=" or ">=" => 5,
            "+" or "-" => 6,
            "*" or "/" or "%" => 7,
            "^" => 9,
            _ => -1,
        },
        Tok.Ident => t.Text switch { "or" => 2, "and" => 3, _ => -1 },
        _ => -1,
    };

    private const int MaxNesting = 200;
    private int _nesting;

    // Guards recursion so hostile input (e.g. thousands of "(") fails cleanly instead of overflowing the stack.
    private Node Expr(int minPrec)
    {
        if (++_nesting > MaxNesting) throw new FormulaException("Formula is nested too deeply", Peek.Pos);
        try { return ExprCore(minPrec); }
        finally { _nesting--; }
    }

    private Node ExprCore(int minPrec)
    {
        var left = Prefix();
        while (true)
        {
            var t = Peek;
            var prec = InfixPrecedence(t);
            if (prec < 0 || prec < minPrec) break;
            Next();
            var op = t.Text switch { "or" => "||", "and" => "&&", var x => x };
            if (op == "?")
            {
                var then = Expr(0);
                var colon = Expect(Tok.Op, "':'");
                if (colon.Text != ":") throw new FormulaException("Expected ':'", colon.Pos);
                var otherwise = Expr(1);
                left = new ConditionalNode(left, then, otherwise, t.Pos);
                continue;
            }
            var right = op == "^" ? Expr(prec) : Expr(prec + 1); // ^ is right-associative
            left = new BinaryNode(op, left, right, t.Pos);
        }
        return left;
    }

    private Node Prefix()
    {
        var t = Next();
        Node node;
        switch (t.Kind)
        {
            case Tok.Number: node = new LiteralNode(Value.OfNumber(t.Number), t.Pos); break;
            case Tok.String: node = new LiteralNode(Value.OfText(t.Text), t.Pos); break;
            case Tok.LParen:
                node = Expr(0);
                Expect(Tok.RParen, "')'");
                break;
            case Tok.LBracket:
            {
                var items = new List<Node>();
                if (Peek.Kind != Tok.RBracket)
                {
                    do items.Add(Expr(0)); while (TryComma());
                }
                Expect(Tok.RBracket, "']'");
                node = new ListNode(items, t.Pos);
                break;
            }
            case Tok.Op when t.Text is "-" or "!" or "+":
                // binds looser than ^ so -2^2 == -(2^2)
                node = t.Text == "+" ? Expr(8) : new UnaryNode(t.Text == "-" ? "-" : "!", Expr(8), t.Pos);
                return node;
            case Tok.Ident:
                switch (t.Text)
                {
                    case "true": node = new LiteralNode(Value.OfBool(true), t.Pos); break;
                    case "false": node = new LiteralNode(Value.OfBool(false), t.Pos); break;
                    case "not": return new UnaryNode("!", Expr(8), t.Pos);
                    default:
                        node = Peek.Kind == Tok.LParen ? new CallNode(t.Text, Args(), t.Pos) : new IdentNode(t.Text, t.Pos);
                        break;
                }
                break;
            case Tok.End: throw new FormulaException("Unexpected end of formula", t.Pos);
            default: throw new FormulaException($"Unexpected '{t.Text}'", t.Pos);
        }
        return Postfix(node);
    }

    private Node Postfix(Node node)
    {
        while (Peek.Kind == Tok.Dot)
        {
            Next();
            var name = Expect(Tok.Ident, "a function name after '.'");
            var args = Peek.Kind == Tok.LParen ? Args() : [];
            node = new CallNode(name.Text, [node, .. args], name.Pos);
        }
        return node;
    }

    private List<Node> Args()
    {
        Expect(Tok.LParen, "'('");
        var args = new List<Node>();
        if (Peek.Kind != Tok.RParen)
        {
            do args.Add(Expr(0)); while (TryComma());
        }
        Expect(Tok.RParen, "')'");
        return args;
    }

    private bool TryComma()
    {
        if (Peek.Kind != Tok.Comma) return false;
        Next();
        return true;
    }
}

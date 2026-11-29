using Skalda.Core.Databases;
using Skalda.Core.Formulas;

namespace Skalda.Core.Tests.Formulas;

public class FormulaTests
{
    private static readonly DateTime Now = new(2027, 1, 15, 9, 30, 0); // a Friday
    private static readonly FormulaEngine Engine = new();

    private static readonly Dictionary<string, Value> Props = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Price"] = Value.OfNumber(12.5),
        ["Qty"] = Value.OfNumber(4),
        ["Name"] = Value.OfText("Skalda notes"),
        ["Done"] = Value.OfBool(false),
        ["Due"] = new DateValue(new DateTime(2027, 1, 20)),
        ["Tags"] = Value.OfList([Value.OfText("ui"), Value.OfText("core")]),
        ["Empty"] = Value.Null,
        ["Scores"] = Value.OfList([Value.OfNumber(3), Value.OfNumber(9), Value.OfNumber(6)]),
    };

    private static Value Eval(string expr) =>
        Engine.Evaluate(expr, new FormulaContext("page1", "Skalda notes", Now,
            name => Props.TryGetValue(name, out var v) ? v : throw new FormulaPropertyException(name)));

    private static void Is(string expr, Value expected) => Assert.Equal(expected, Eval(expr));
    private static void Num(string expr, double expected) => Assert.Equal(Value.OfNumber(expected), Eval(expr));
    private static void Txt(string expr, string expected) => Assert.Equal(Value.OfText(expected), Eval(expr));
    private static void Bool(string expr, bool expected) => Assert.Equal(Value.OfBool(expected), Eval(expr));

    [Theory]
    [InlineData("1 + 2 * 3", 7)]
    [InlineData("(1 + 2) * 3", 9)]
    [InlineData("2 ^ 3 ^ 2", 512)]
    [InlineData("-2 ^ 2", -4)]
    [InlineData("10 % 4", 2)]
    [InlineData("7 / 2", 3.5)]
    [InlineData("1.5e2 + .5", 150.5)]
    [InlineData("prop(\"Price\") * prop(\"Qty\")", 50)]
    [InlineData("prop(\"Empty\") + 1", 1)]
    public void Arithmetic(string expr, double expected) => Num(expr, expected);

    [Theory]
    [InlineData("1 < 2 and 2 < 3", true)]
    [InlineData("1 > 2 or not false", true)]
    [InlineData("!(1 == 1) || 2 != 2", false)]
    [InlineData("\"a\" == \"A\"", false)]
    [InlineData("\"apple\" < \"banana\"", true)]
    [InlineData("prop(\"Due\") > now()", true)]
    [InlineData("prop(\"Done\") ? false : true", true)]
    [InlineData("empty(prop(\"Empty\")) && empty(\"\") && empty(0) && empty([])", true)]
    [InlineData("prop(\"Empty\") == \"\"", true)]
    public void LogicAndComparison(string expr, bool expected) => Bool(expr, expected);

    [Fact]
    public void Conditionals()
    {
        Txt("if(prop(\"Qty\") > 3, \"bulk\", \"single\")", "bulk");
        Txt("ifs(prop(\"Price\") > 100, \"high\", prop(\"Price\") > 10, \"mid\", \"low\")", "mid");
        Is("ifs(false, 1)", Value.Null);
        Txt("prop(\"Qty\") > 10 ? \"a\" : prop(\"Qty\") > 3 ? \"b\" : \"c\"", "b");
        Num("if(true, 1, 1 / 0)", 1); // lazy: the other branch is not evaluated
    }

    [Fact]
    public void MethodSyntax_IsSugarForCalls()
    {
        Num("prop(\"Name\").length()", 12);
        Txt("prop(\"Name\").upper().slice(0, 6)", "SKALDA");
        Num("prop(\"Scores\").sum()", 18);
        Num("prop(\"Name\").length", 12);
    }

    [Fact]
    public void Text()
    {
        Txt("\"Total: \" + prop(\"Price\")", "Total: 12.5");
        Txt("concat(\"a\", \"b\", 1)", "ab1");
        Txt("replace(\"a-b-c\", \"-\", \"+\")", "a+b-c");
        Txt("replaceAll(\"a-b-c\", \"[-]\", \"\")", "abc");
        Bool("test(\"order 42\", \"\\\\d+\")", true);
        Is("match(\"a1b22\", \"[0-9]+\")", Value.OfList([Value.OfText("1"), Value.OfText("22")]));
        Bool("contains(prop(\"Name\"), \"notes\")", true);
        Is("split(\"a,b\", \",\")", Value.OfList([Value.OfText("a"), Value.OfText("b")]));
        Txt("join(prop(\"Tags\"), \" · \")", "ui · core");
        Txt("padStart(\"7\", 3, \"0\")", "007");
        Txt("repeat(\"ab\", 3)", "ababab");
        Txt("trim(\"  x \")", "x");
        Txt("format(3.10)", "3.1");
        Txt("'single' + \"\\\"q\\\"\"", "single\"q\"");
        Num("length(\"Привет\")", 6);
        Txt("slice(\"abcdef\", -3)", "def");
        Txt("link(\"Skalda\", \"https://x\")", "Skalda");
    }

    [Fact]
    public void Math()
    {
        Num("round(2.345, 2)", 2.35);
        Num("round(2.5)", 3);
        Num("round(-2.5)", -2);
        Num("floor(-1.5) + ceil(1.2) + abs(-3)", 3);
        Num("min(3, [1, 7], 5)", 1);
        Num("max(prop(\"Scores\"))", 9);
        Num("median(prop(\"Scores\"))", 6);
        Num("mean(2, 4)", 3);
        Num("toNumber(\"42.5\") + toNumber(true)", 43.5);
        Num("sqrt(16) + pow(2, 3) + mod(7, 3)", 13);
        Assert.Equal(System.Math.PI, ((NumberValue)Eval("pi")).Number, 10);
    }

    [Fact]
    public void Dates()
    {
        Is("now()", new DateValue(Now, null, true));
        Is("today()", new DateValue(Now.Date));
        Is("dateAdd(prop(\"Due\"), 2, \"weeks\")", new DateValue(new DateTime(2027, 2, 3)));
        Is("dateSubtract(prop(\"Due\"), 1, \"month\")", new DateValue(new DateTime(2026, 12, 20)));
        Num("dateBetween(prop(\"Due\"), today(), \"days\")", 5);
        Num("dateBetween(parseDate(\"2027-03-14\"), parseDate(\"2026-03-15\"), \"years\")", 0);
        Num("dateBetween(parseDate(\"2027-03-15\"), parseDate(\"2026-03-15\"), \"months\")", 12);
        Txt("formatDate(prop(\"Due\"), \"dddd, MMMM Do YYYY\")", "Wednesday, January 20th 2027");
        Txt("formatDate(now(), \"YYYY-MM-DD HH:mm [at] h A\")", "2027-01-15 09:30 at 9 AM");
        Num("year(prop(\"Due\")) + month(prop(\"Due\")) + date(prop(\"Due\"))", 2027 + 1 + 20);
        Num("day(today())", 5);
        Num("week(prop(\"Due\"))", 3);
        Is("dateRange(today(), prop(\"Due\"))", new DateValue(Now.Date, new DateTime(2027, 1, 20)));
        Is("dateEnd(dateRange(today(), prop(\"Due\")))", new DateValue(new DateTime(2027, 1, 20)));
        Is("fromTimestamp(timestamp(prop(\"Due\")))", new DateValue(new DateTime(2027, 1, 20), null, true));
    }

    [Fact]
    public void Lists_AndVariables()
    {
        Is("prop(\"Scores\").map(current * 2)", Value.OfList([Value.OfNumber(6), Value.OfNumber(18), Value.OfNumber(12)]));
        Is("prop(\"Scores\").filter(current > 4)", Value.OfList([Value.OfNumber(9), Value.OfNumber(6)]));
        Is("prop(\"Scores\").map(index)", Value.OfList([Value.OfNumber(0), Value.OfNumber(1), Value.OfNumber(2)]));
        Num("prop(\"Scores\").find(current > 5)", 9);
        Num("prop(\"Scores\").findIndex(current == 6)", 2);
        Bool("prop(\"Scores\").some(current > 8) and prop(\"Scores\").every(current > 2)", true);
        Num("prop(\"Scores\").count(current >= 6)", 2);
        Is("sort(prop(\"Scores\"))", Value.OfList([Value.OfNumber(3), Value.OfNumber(6), Value.OfNumber(9)]));
        Is("sort(prop(\"Scores\"), 0 - current).first()", Value.OfNumber(9));
        Is("[1, [2, 3], 2].flat().unique()", Value.OfList([Value.OfNumber(1), Value.OfNumber(2), Value.OfNumber(3)]));
        Num("at(prop(\"Scores\"), -1)", 6);
        Bool("includes(prop(\"Tags\"), \"core\")", true);
        Is("concat([1], [2])", Value.OfList([Value.OfNumber(1), Value.OfNumber(2)]));
        Num("let(x, 3, x * x)", 9);
        Num("lets(a, 2, b, a + 1, a * b)", 6);
        Num("[1, 2, 3].map(let(sq, current * current, sq + 1)).sum()", 17);
        Num("[[1, 2], [3]].map(current.map(current * 10).sum()).sum()", 60);
        Txt("id()", "page1");
    }

    [Theory]
    [InlineData("1 +", "Unexpected end of formula", 3)]
    [InlineData("(1 + 2", "Expected ')' at end of formula", 6)]
    [InlineData("1 = 2", "Use '==' to compare values", 2)]
    [InlineData("\"abc", "Unterminated string", 0)]
    [InlineData("foo(1)", "Unknown function 'foo'", 0)]
    [InlineData("1 2", "Unexpected '2'", 2)]
    [InlineData("a.", "Expected a function name after '.' at end of formula", 2)]
    public void Check_ReportsErrorsWithPositions(string expr, string message, int position)
    {
        var check = FormulaEngine.Check(expr);
        Assert.False(check.IsValid);
        Assert.Equal(message, check.Error);
        Assert.Equal(position, check.Position);
    }

    [Fact]
    public void Check_ListsReferencedProperties()
    {
        var check = FormulaEngine.Check("prop(\"Price\") * prop(\"Qty\") + prop(\"Price\")");
        Assert.True(check.IsValid);
        Assert.Equal(["Price", "Qty"], check.ReferencedProperties);
    }

    [Theory]
    [InlineData("1 / 0", "Division by zero")]
    [InlineData("prop(\"Missing\")", "unknown property \"Missing\"")]
    [InlineData("\"a\" * 2", "Expected a number but got text")]
    [InlineData("if(1, 2)", "if() takes 3 arguments, got 2")]
    [InlineData("current", "'current' can only be used inside map, filter and similar functions")]
    [InlineData("Price", "Unknown name 'Price' (use prop(\"Price\") for a property)")]
    [InlineData("dateAdd(today(), 1, \"fortnights\")", "Unknown date unit \"fortnights\" (use years, quarters, months, weeks, days, hours, minutes or seconds)")]
    [InlineData("test(\"x\", \"(\")", "Invalid regular expression")]
    [InlineData("sqrt(-1)", "sqrt() is undefined for this value")]
    [InlineData("[1] < 2", "Cannot compare a list with a number")]
    public void RuntimeErrors_BecomeErrorValues(string expr, string messageStart)
    {
        var v = Assert.IsType<ErrorValue>(Eval(expr));
        Assert.StartsWith(messageStart, v.Message);
    }

    [Fact]
    public void DeepNesting_IsAnErrorNotACrash()
    {
        var expr = string.Concat(Enumerable.Repeat("(", 300)) + "1" + string.Concat(Enumerable.Repeat(")", 300));
        Assert.IsType<ErrorValue>(Eval(expr));
        var calls = string.Concat(Enumerable.Repeat("abs(", 300)) + "1" + string.Concat(Enumerable.Repeat(")", 300));
        Assert.IsType<ErrorValue>(Eval(calls));
        var hostile = new string('(', 100_000);
        Assert.Equal("Formula is nested too deeply", Assert.IsType<ErrorValue>(Eval(hostile)).Message);
        Num(string.Concat(Enumerable.Repeat("(", 50)) + "1" + string.Concat(Enumerable.Repeat(")", 50)), 1);
    }
}

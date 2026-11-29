using System.Text.Json.Nodes;
using Skalda.Core.Databases;

namespace Skalda.Core.Tests.Databases;

public class ValueAndAggregateTests
{
    private static readonly IReadOnlyList<Value> Nums = [Value.OfNumber(4), Value.Null, Value.OfNumber(1), Value.OfNumber(7)];

    [Theory]
    [InlineData(Aggregates.CountAll, 4)]
    [InlineData(Aggregates.CountValues, 3)]
    [InlineData(Aggregates.CountEmpty, 1)]
    [InlineData(Aggregates.PercentNotEmpty, 0.75)]
    [InlineData(Aggregates.Sum, 12)]
    [InlineData(Aggregates.Average, 4)]
    [InlineData(Aggregates.Median, 4)]
    [InlineData(Aggregates.Min, 1)]
    [InlineData(Aggregates.Max, 7)]
    [InlineData(Aggregates.Range, 6)]
    public void NumberAggregates(string fn, double expected) =>
        Assert.Equal(Value.OfNumber(expected), Aggregates.Apply(fn, Nums));

    [Fact]
    public void DateAndCheckboxAggregates()
    {
        IReadOnlyList<Value> dates = [new DateValue(new DateTime(2027, 1, 10)), new DateValue(new DateTime(2027, 1, 1), new DateTime(2027, 1, 3))];
        Assert.Equal(new DateValue(new DateTime(2027, 1, 1)), Aggregates.Apply(Aggregates.Earliest, dates));
        Assert.Equal(new DateValue(new DateTime(2027, 1, 10)), Aggregates.Apply(Aggregates.Latest, dates));
        Assert.Equal(Value.OfNumber(9), Aggregates.Apply(Aggregates.DateRange, dates));

        IReadOnlyList<Value> checks = [Value.OfBool(true), Value.OfBool(false), Value.OfBool(true), Value.OfBool(true)];
        Assert.Equal(Value.OfNumber(3), Aggregates.Apply(Aggregates.Checked, checks));
        Assert.Equal(Value.OfNumber(0.25), Aggregates.Apply(Aggregates.PercentUnchecked, checks));
        Assert.Equal(Value.OfNumber(0), Aggregates.Apply(Aggregates.CountEmpty, checks)); // unchecked is a value
        Assert.Equal(Value.Null, Aggregates.Apply(Aggregates.Average, []));
        Assert.IsType<ErrorValue>(Aggregates.Apply("nope", []));
    }

    [Fact]
    public void Comparer_OrdersAcrossKindsAndCases()
    {
        var list = new List<Value> { Value.OfText("b"), Value.OfNumber(10), Value.OfText("A"), Value.OfNumber(2), Value.Null, Value.OfBool(true) };
        list.Sort(ValueComparer.Instance);
        Assert.Equal(["true", "2", "10", "A", "b", ""], list.Select(v => v.ToPlainString()));
    }

    [Fact]
    public void Lists_CompareByContent()
    {
        Assert.Equal(Value.OfList([Value.OfText("x")]), Value.OfList([Value.OfText("x")]));
        Assert.NotEqual(Value.OfList([Value.OfText("x")]), Value.OfList([Value.OfText("y")]));
        Assert.True(Value.OfList([]).IsEmpty);
    }

    [Theory]
    [InlineData("2027-01-02", 2027, 1, 2, false)]
    [InlineData("02.01.2027", 2027, 1, 2, false)]
    [InlineData("2027-01-02T13:45", 2027, 1, 2, true)]
    [InlineData("January 2, 2027", 2027, 1, 2, false)]
    public void DateParsing(string s, int y, int m, int d, bool time)
    {
        Assert.True(DateValue.TryParse(s, out var v, out var hasTime));
        Assert.Equal(new DateTime(y, m, d), v.Date);
        Assert.Equal(time, hasTime);
    }

    [Fact]
    public void Filters_OnRawValues()
    {
        var now = new DateTime(2027, 1, 15, 9, 0, 0);
        Assert.True(Filters.Test(new PageValue("id1", "Skalda"), FilterOps.Contains, JsonValue.Create("id1"), now));
        Assert.True(Filters.Test(Value.OfList([new PageValue("id1", "Skalda")]), FilterOps.Contains, JsonValue.Create("skalda"), now));
        Assert.True(Filters.Test(Value.Null, FilterOps.DoesNotEqual, JsonValue.Create("x"), now));
        Assert.False(Filters.Test(Value.Null, FilterOps.Equals_, JsonValue.Create("x"), now));
        Assert.True(Filters.Test(new DateValue(new DateTime(2027, 1, 14), new DateTime(2027, 1, 16)), FilterOps.Equals_, JsonValue.Create("today"), now));
        Assert.True(Filters.Test(new DateValue(new DateTime(2027, 1, 8)), FilterOps.OnOrAfter, JsonValue.Create("one_week_ago"), now));
        Assert.True(Filters.Test(new ErrorValue("x"), FilterOps.IsEmpty, null, now));
        Assert.True(Filters.Test(Value.OfNumber(5), FilterOps.LessThanOrEqual, JsonValue.Create("5"), now));
        Assert.True(Filters.Test(Value.OfText("Ёлка"), FilterOps.Contains, JsonValue.Create("ёл"), now));
    }
}

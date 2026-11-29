using Skalda.Core.Ordering;

namespace Skalda.Core.Tests.Model;

public class FractionalIndexTests
{
    [Fact]
    public void Between_OpenEnds_ReturnsValidKey()
    {
        var k = FractionalIndex.Between(null, null);
        Assert.True(FractionalIndex.IsValid(k));
    }

    [Theory]
    [InlineData("1", "2")]
    [InlineData("V", "W")]
    [InlineData("a", "a1")]
    [InlineData("0V", "1")]
    [InlineData("z", null)]
    [InlineData(null, "1")]
    [InlineData("zzz", null)]
    public void Between_IsStrictlyBetween(string? a, string? b)
    {
        var k = FractionalIndex.Between(a, b);
        Assert.True(FractionalIndex.IsValid(k), k);
        if (a is not null) Assert.True(string.CompareOrdinal(a, k) < 0, $"{a} < {k}");
        if (b is not null) Assert.True(string.CompareOrdinal(k, b) < 0, $"{k} < {b}");
    }

    [Fact]
    public void RepeatedAppendPrependAndMiddleInserts_StayOrdered()
    {
        var keys = new List<string> { FractionalIndex.Between(null, null) };
        var rnd = new Random(42);
        for (var i = 0; i < 2000; i++)
        {
            var pos = rnd.Next(keys.Count + 1);
            var k = FractionalIndex.Between(pos == 0 ? null : keys[pos - 1], pos == keys.Count ? null : keys[pos]);
            keys.Insert(pos, k);
        }
        var sorted = keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.Equal(sorted, keys);
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.All(keys, k => Assert.True(FractionalIndex.IsValid(k)));
    }

    [Fact]
    public void ManyAppends_KeysStayShort()
    {
        string? last = null;
        for (var i = 0; i < 1000; i++) last = FractionalIndex.Between(last, null);
        Assert.True(last!.Length <= 40, $"length {last.Length}");
    }

    [Fact]
    public void Sequence_ReturnsSortedDistinctKeysWithinBounds()
    {
        var seq = FractionalIndex.Sequence("a", "b", 100);
        Assert.Equal(100, seq.Count);
        Assert.Equal(seq.OrderBy(k => k, StringComparer.Ordinal), seq);
        Assert.Equal(100, seq.Distinct().Count());
        Assert.All(seq, k => Assert.True(string.CompareOrdinal("a", k) < 0 && string.CompareOrdinal(k, "b") < 0));
        Assert.True(seq.Max(k => k.Length) <= 4);
    }

    [Theory]
    [InlineData("b", "a")]
    [InlineData("a", "a")]
    [InlineData("a0", null)]
    [InlineData("a!", null)]
    public void Between_RejectsBadInput(string a, string? b) =>
        Assert.Throws<ArgumentException>(() => FractionalIndex.Between(a, b));
}

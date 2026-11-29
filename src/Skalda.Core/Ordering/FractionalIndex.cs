namespace Skalda.Core.Ordering;

/// <summary>
/// Fractional index keys for sibling ordering. Keys are base-62 strings compared ordinally
/// (<see cref="StringComparer.Ordinal"/>); a key never ends with the zero digit, so a key can always be
/// generated between any two distinct keys. Inserting or moving a block rewrites only that block's key.
/// </summary>
public static class FractionalIndex
{
    public const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
    private const int Base = 62;

    /// <summary>A key strictly between <paramref name="a"/> and <paramref name="b"/> (null = open end).</summary>
    public static string Between(string? a, string? b)
    {
        a ??= "";
        if (a.Length > 0) Validate(a, nameof(a));
        if (b is not null)
        {
            Validate(b, nameof(b));
            if (string.CompareOrdinal(a, b) >= 0)
                throw new ArgumentException($"Lower key '{a}' must be less than upper key '{b}'.");
        }
        // Appending/prepending is the common case: step by one digit instead of halving the gap,
        // so a long run of appends grows keys by one char per ~61 inserts.
        if (b is null && a.Length > 0 && TryIncrement(a) is { } up) return up;
        if (a.Length == 0 && b is not null && TryDecrement(b) is { } down) return down;
        return Midpoint(a, b);
    }

    // Shortest key > a: bump the first digit that is not the max digit, dropping the rest.
    private static string? TryIncrement(string a)
    {
        for (var i = 0; i < a.Length; i++)
        {
            var d = Digits.IndexOf(a[i]);
            if (d < Base - 1) return a[..i] + Digits[d + 1];
        }
        return null;
    }

    // Shortest key < b without a trailing zero: lower the first digit greater than 1, dropping the rest.
    private static string? TryDecrement(string b)
    {
        for (var i = 0; i < b.Length; i++)
        {
            var d = Digits.IndexOf(b[i]);
            if (d > 1) return b[..i] + Digits[d - 1];
            if (d == 1 && i == b.Length - 1) return null;
        }
        return null;
    }

    /// <summary><paramref name="count"/> ascending keys strictly between a and b, kept short by bisection.</summary>
    public static IReadOnlyList<string> Sequence(string? a, string? b, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var result = new List<string>(count);
        Fill(a, b, count, result);
        return result;
    }

    public static bool IsValid(string key)
    {
        if (string.IsNullOrEmpty(key) || key[^1] == '0') return false;
        foreach (var ch in key)
            if (Digits.IndexOf(ch) < 0) return false;
        return true;
    }

    private static void Fill(string? a, string? b, int count, List<string> into)
    {
        if (count == 0) return;
        var mid = Between(a, b);
        var left = (count - 1) / 2;
        Fill(a, mid, left, into);
        into.Add(mid);
        Fill(mid, b, count - 1 - left, into);
    }

    private static void Validate(string key, string name)
    {
        if (!IsValid(key)) throw new ArgumentException($"Invalid fractional index key '{key}'.", name);
    }

    // a < b, a may be "", b == null means +infinity. Neither has a trailing zero digit.
    private static string Midpoint(string a, string? b)
    {
        if (b is not null)
        {
            var n = 0;
            while ((n < a.Length ? a[n] : '0') == b[n]) n++;
            if (n > 0)
                return b[..n] + Midpoint(n < a.Length ? a[n..] : "", b[n..]);
        }

        var digitA = a.Length > 0 ? Digits.IndexOf(a[0]) : 0;
        var digitB = b is not null ? Digits.IndexOf(b[0]) : Base;
        if (digitB - digitA > 1)
            return Digits[(digitA + digitB + 1) / 2].ToString();

        if (b is not null && b.Length > 1)
            return b[..1];

        return Digits[digitA] + Midpoint(a.Length > 0 ? a[1..] : "", null);
    }
}

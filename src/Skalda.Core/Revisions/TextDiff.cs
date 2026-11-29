using System.Text;
using System.Text.RegularExpressions;

namespace Skalda.Core.Revisions;

public enum DiffKind { Equal, Insert, Delete }

public readonly record struct DiffSegment(DiffKind Kind, string Text);

/// <summary>Word-level diff for the history viewer: removed text is red, added text green.</summary>
public static partial class TextDiff
{
    private const long MaxCells = 4_000_000;

    [GeneratedRegex(@"\s+|\w+|[^\w\s]", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();

    public static IReadOnlyList<DiffSegment> Compute(string? before, string? after)
    {
        var a = Tokenize(before ?? "");
        var b = Tokenize(after ?? "");

        var prefix = 0;
        while (prefix < a.Count && prefix < b.Count && a[prefix] == b[prefix]) prefix++;
        var suffix = 0;
        while (suffix < a.Count - prefix && suffix < b.Count - prefix && a[^(suffix + 1)] == b[^(suffix + 1)]) suffix++;

        var result = new List<DiffSegment>();
        void Add(DiffKind k, string t)
        {
            if (t.Length == 0) return;
            if (result.Count > 0 && result[^1].Kind == k) result[^1] = new DiffSegment(k, result[^1].Text + t);
            else result.Add(new DiffSegment(k, t));
        }

        Add(DiffKind.Equal, string.Concat(a.Take(prefix)));
        var ma = a.Skip(prefix).Take(a.Count - prefix - suffix).ToList();
        var mb = b.Skip(prefix).Take(b.Count - prefix - suffix).ToList();
        foreach (var seg in Middle(ma, mb)) Add(seg.Kind, seg.Text);
        Add(DiffKind.Equal, string.Concat(a.Skip(a.Count - suffix)));
        return result;
    }

    private static IEnumerable<DiffSegment> Middle(List<string> a, List<string> b)
    {
        if (a.Count == 0 && b.Count == 0) yield break;
        if (a.Count == 0 || b.Count == 0 || (long)a.Count * b.Count > MaxCells)
        {
            if (a.Count > 0) yield return new DiffSegment(DiffKind.Delete, string.Concat(a));
            if (b.Count > 0) yield return new DiffSegment(DiffKind.Insert, string.Concat(b));
            yield break;
        }
        var n = a.Count; var m = b.Count;
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (a[x] == b[y]) { yield return new DiffSegment(DiffKind.Equal, a[x]); x++; y++; }
            else if (lcs[x + 1, y] >= lcs[x, y + 1]) { yield return new DiffSegment(DiffKind.Delete, a[x]); x++; }
            else { yield return new DiffSegment(DiffKind.Insert, b[y]); y++; }
        }
        while (x < n) yield return new DiffSegment(DiffKind.Delete, a[x++]);
        while (y < m) yield return new DiffSegment(DiffKind.Insert, b[y++]);
    }

    private static List<string> Tokenize(string s)
    {
        var list = new List<string>();
        foreach (Match m in TokenRegex().Matches(s)) list.Add(m.Value);
        return list;
    }
}

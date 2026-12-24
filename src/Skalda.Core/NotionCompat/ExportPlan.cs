using System.IO.Compression;
using System.Text.RegularExpressions;
using Skalda.Core.Model;

namespace Skalda.Core.NotionCompat;

public sealed record ExportResult(string Path, int Pages, int Databases, int Files);

/// <summary>
/// File layout shared by the Markdown and HTML exporters (the same as Notion's): "Title id.ext" for each page,
/// a sibling folder "Title id/" for its subpages and attachments, "Title id.csv" for databases.
/// </summary>
internal sealed partial class ExportPlan
{
    public sealed record Entry(string PageId, string RelPath, string RelDir, bool IsDatabase, bool IsRow);

    private readonly Workspace _ws;
    private readonly string _ext;
    public Dictionary<string, Entry> Entries { get; } = new(StringComparer.Ordinal);
    public List<Entry> Order { get; } = [];

    public ExportPlan(Workspace ws, IEnumerable<string> rootIds, string ext)
    {
        _ws = ws;
        _ext = ext;
        foreach (var id in rootIds) Add(id, "", isRow: false);
    }

    private void Add(string pageId, string dir, bool isRow)
    {
        var b = _ws.Blocks.Get(pageId);
        if (b is null || !b.IsPageLike || Entries.ContainsKey(pageId)) return;
        var stem = NotionNames.Stem(_ws.Blocks.GetTitle(pageId), pageId);
        var isDb = b.Type == BlockTypes.Database;
        var entry = new Entry(pageId, Join(dir, stem + (isDb && _ext == ".md" ? ".csv" : _ext)), Join(dir, stem), isDb, isRow);
        Entries[pageId] = entry;
        Order.Add(entry);
        if (isDb)
        {
            foreach (var row in _ws.Databases.GetRows(pageId)) Add(row.PageId, entry.RelDir, isRow: true);
            return;
        }
        // subpages anywhere in the page's content tree (inside toggles, columns…)
        foreach (var child in _ws.Blocks.GetPageContent(pageId).Where(x => x.IsPageLike).OrderBy(x => x.SortKey, StringComparer.Ordinal))
            Add(child.Id, entry.RelDir, isRow: false);
    }

    private static string Join(string dir, string name) => dir.Length == 0 ? name : dir + "/" + name;

    /// <summary>Relative link from the folder of <paramref name="fromRelPath"/> to <paramref name="toRelPath"/>.</summary>
    public static string Relative(string fromRelPath, string toRelPath)
    {
        var from = fromRelPath.Split('/')[..^1];
        var to = toRelPath.Split('/');
        var common = 0;
        while (common < from.Length && common < to.Length - 1 && from[common] == to[common]) common++;
        var parts = Enumerable.Repeat("..", from.Length - common).Concat(to[common..]);
        return NotionNames.LinkPath(string.Join("/", parts));
    }

    /// <summary>Copies an asset next to the page that uses it and returns the relative link (deduplicated per folder).</summary>
    public string? CopyAsset(string root, Entry page, string? reference, Dictionary<string, string> copied)
    {
        var asset = _ws.Assets.Resolve(reference);
        if (asset is null) return null;
        var key = page.RelDir + "|" + asset.Hash;
        if (copied.TryGetValue(key, out var existing)) return Relative(page.RelPath, existing);
        var name = SafeFileName().Replace(asset.OriginalName.Length == 0 ? asset.Hash[..12] + "." + asset.Ext : asset.OriginalName, "_");
        var rel = page.RelDir + "/" + name;
        var n = 2;
        while (copied.ContainsValue(rel)) rel = page.RelDir + "/" + Path.GetFileNameWithoutExtension(name) + $" {n++}" + Path.GetExtension(name);
        var src = _ws.Assets.GetPath(asset);
        if (!File.Exists(src)) return null;
        var target = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(src, target, overwrite: true);
        copied[key] = rel;
        return Relative(page.RelPath, rel);
    }

    /// <summary>Writes to a folder, or to a temp folder that is zipped when <paramref name="output"/> ends with .zip.</summary>
    public static string Write(string output, Action<string> writeTo)
    {
        output = Path.GetFullPath(output);
        if (!output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(output);
            writeTo(output);
            return output;
        }
        var temp = Path.Combine(Path.GetTempPath(), "skalda-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            writeTo(temp);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            var tmpZip = output + $".{Guid.NewGuid():N}.tmp";
            try
            {
                ZipFile.CreateFromDirectory(temp, tmpZip, CompressionLevel.Optimal, includeBaseDirectory: false);
                File.Move(tmpZip, output, overwrite: true);
            }
            finally
            {
                if (File.Exists(tmpZip)) try { File.Delete(tmpZip); } catch (IOException) { }
            }
            return output;
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [GeneratedRegex(@"[\\/:*?""<>|#%]")] private static partial Regex SafeFileName();
}

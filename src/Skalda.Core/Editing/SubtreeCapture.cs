using System.Text.Json;
using Skalda.Core.Model;
using Skalda.Core.Storage;

namespace Skalda.Core.Editing;

/// <summary>
/// Every row that belongs to a block subtree (blocks plus dependent rows in pages, database tables and
/// snapshots), captured so a hard removal can be undone exactly.
/// </summary>
public sealed class SubtreeCapture
{
    // Dependent tables in insert order, with the condition that selects rows belonging to the subtree.
    private static readonly (string Table, string Where)[] Dependents =
    [
        ("pages", "id IN (SELECT value FROM json_each(@ids))"),
        ("db_properties", "database_id IN (SELECT value FROM json_each(@ids))"),
        ("db_views", "database_id IN (SELECT value FROM json_each(@ids)) OR owner_block IN (SELECT value FROM json_each(@ids))"),
        ("db_templates", "database_id IN (SELECT value FROM json_each(@ids))"),
        ("db_values", "page_id IN (SELECT value FROM json_each(@ids)) OR property_id IN (SELECT id FROM db_properties WHERE database_id IN (SELECT value FROM json_each(@ids)))"),
        ("comment_threads", "page_id IN (SELECT value FROM json_each(@ids))"),
        ("comments", "thread_id IN (SELECT id FROM comment_threads WHERE page_id IN (SELECT value FROM json_each(@ids)))"),
        ("comment_reactions", "comment_id IN (SELECT c.id FROM comments c JOIN comment_threads t ON t.id=c.thread_id WHERE t.page_id IN (SELECT value FROM json_each(@ids)))"),
        ("revisions", "page_id IN (SELECT value FROM json_each(@ids))"),
        ("snapshots", "page_id IN (SELECT value FROM json_each(@ids))"),
    ];

    /// <summary>Blocks in parent-before-child order; the first one is the root.</summary>
    public IReadOnlyList<Block> Blocks { get; }
    private readonly List<(string Table, List<Dictionary<string, object?>> Rows)> _rows;
    private bool Imported { get; init; }

    private SubtreeCapture(IReadOnlyList<Block> blocks, List<(string, List<Dictionary<string, object?>>)> rows)
    {
        Blocks = blocks;
        _rows = rows;
    }

    internal static SubtreeCapture Take(Workspace ws, string rootId, bool includeHistory = false)
    {
        var blocks = ws.Blocks.GetSubtree(rootId);
        var ids = JsonSerializer.Serialize(blocks.Select(b => b.Id));
        var c = ws.Vault.Connection;
        var rows = new List<(string, List<Dictionary<string, object?>>)>();
        foreach (var (table, where) in Dependents)
        {
            if (!includeHistory && table is "comment_threads" or "comments" or "comment_reactions" or "revisions") continue;
            var list = c.Query($"SELECT * FROM {table} WHERE {where}", r =>
            {
                var d = new Dictionary<string, object?>(r.FieldCount, StringComparer.Ordinal);
                for (var i = 0; i < r.FieldCount; i++) d[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
                return d;
            }, ("@ids", ids));
            rows.Add((table, list));
        }
        return new SubtreeCapture(blocks, rows);
    }

    /// <summary>The captured rows of the dependent tables (snapshots excluded on request).</summary>
    internal IEnumerable<(string Table, List<Dictionary<string, object?>> Rows)> Tables(bool includeSnapshots) =>
        _rows.Where(t => includeSnapshots || t.Table != "snapshots");

    /// <summary>Builds a capture from serialized data (Skalda JSON import).</summary>
    internal static SubtreeCapture Create(IReadOnlyList<Block> blocks, IEnumerable<(string Table, List<Dictionary<string, object?>> Rows)> tables)
    {
        var known = Dependents.Select(d => d.Table).ToHashSet(StringComparer.Ordinal);
        var rows = tables.Where(t => known.Contains(t.Table))
            .OrderBy(t => Array.FindIndex(Dependents, d => d.Table == t.Table)).ToList();
        return new SubtreeCapture(blocks, rows) { Imported = true };
    }

    internal void Restore(Workspace ws)
    {
        foreach (var b in Blocks) ws.Blocks.InsertRow(b);
        var c = ws.Vault.Connection;
        var insert = Imported ? "INSERT" : "INSERT OR REPLACE";
        foreach (var (table, list) in _rows)
        {
            foreach (var row in list)
            {
                var cols = row.Keys.ToList();
                c.Exec(
                    $"{insert} INTO {table} ({string.Join(",", cols)}) VALUES ({string.Join(",", cols.Select((_, i) => "@p" + i))})",
                    cols.Select((col, i) => ("@p" + i, row[col])).ToArray());
            }
        }
    }
}

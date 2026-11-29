using System.Text.Json.Nodes;
using Skalda.Core.Model;

namespace Skalda.Core.NotionCompat;

/// <summary>
/// A parsed block before it is written to the vault. <see cref="ChildPageId"/> marks the position of a
/// subpage or database (already planned with that id) instead of a content block.
/// </summary>
public sealed class ImportBlock
{
    public ImportBlock(string type, RichText? content = null, JsonObject? props = null)
    {
        Type = type;
        Content = content ?? RichText.Empty;
        Props = props ?? [];
    }

    public string Type { get; set; }
    public RichText Content { get; set; }
    public JsonObject Props { get; }
    public List<ImportBlock> Children { get; } = [];
    public string? ChildPageId { get; init; }

    public static ImportBlock ChildRef(string id) => new(BlockTypes.Page) { ChildPageId = id };

    public int Count => 1 + Children.Sum(c => c.Count);
}

/// <summary>Resolves links found in an exported page.</summary>
public interface IImportLinks
{
    /// <summary>Skalda id of the page/database an exported link points to (relative to the current file), or null.</summary>
    string? PageId(string link);

    /// <summary>Imports a linked local file into the vault and returns "asset:&lt;hash&gt;" (null if missing).</summary>
    string? Asset(string link);

    /// <summary>Skalda id of the page a wiki link (<c>[[Title]]</c>) names, or null.</summary>
    string? PageByTitle(string title) => null;
}


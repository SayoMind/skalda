using System.Text.Json.Nodes;

namespace Skalda.Core.Model;

/// <summary>Block type names as stored in <c>blocks.type</c>.</summary>
public static class BlockTypes
{
    public const string Paragraph = "paragraph";
    public const string Heading1 = "heading_1", Heading2 = "heading_2", Heading3 = "heading_3";
    public const string Bulleted = "bulleted", Numbered = "numbered", Todo = "todo", Toggle = "toggle";
    public const string ToggleHeading1 = "toggle_heading_1", ToggleHeading2 = "toggle_heading_2", ToggleHeading3 = "toggle_heading_3";
    public const string Quote = "quote", Callout = "callout", Divider = "divider", Toc = "toc", Code = "code";
    public const string Table = "table", TableRow = "table_row";
    public const string Image = "image", File = "file", Bookmark = "bookmark", Equation = "equation";
    public const string Ink = "ink", Sketch = "sketch";
    public const string SyncedSource = "synced_source", SyncedRef = "synced_ref";
    public const string Page = "page", Database = "database", LinkedView = "linked_view";
    /// <summary>A link to an existing page elsewhere in the workspace (props: <c>{"page": id}</c>); the target is not moved.</summary>
    public const string LinkToPage = "link_to_page";
    public const string ColumnList = "column_list", Column = "column";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Paragraph, Heading1, Heading2, Heading3, Bulleted, Numbered, Todo, Toggle,
        ToggleHeading1, ToggleHeading2, ToggleHeading3, Quote, Callout, Divider, Toc, Code,
        Table, TableRow, Image, File, Bookmark, Equation, Ink, Sketch, SyncedSource, SyncedRef,
        Page, Database, LinkedView, ColumnList, Column, LinkToPage,
    };

    public static bool IsValid(string type) => All.Contains(type);

    /// <summary>Page-like blocks own a row in <c>pages</c> and start a new <c>page_id</c> scope.</summary>
    public static bool IsPageLike(string type) => type is Page or Database;
}

/// <summary>A row of the <c>blocks</c> table. Immutable snapshot; change it through operations.</summary>
public sealed record Block
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public string? ParentId { get; init; }
    /// <summary>Nearest page-like ancestor (excluding the block itself). Maintained by the store.</summary>
    public string? PageId { get; init; }
    public required string SortKey { get; init; }
    public RichText Content { get; init; } = RichText.Empty;
    /// <summary>Type-specific properties as a JSON object string.</summary>
    public string PropsJson { get; init; } = "{}";
    public long CreatedAt { get; init; }
    public long UpdatedAt { get; init; }
    public long? DeletedAt { get; init; }
    public bool DeletedRoot { get; init; }

    public bool IsPageLike => BlockTypes.IsPageLike(Type);
    public bool IsDeleted => DeletedAt is not null;

    /// <summary>A fresh, mutable copy of the props (returns an empty object if stored JSON is corrupted).</summary>
    public JsonObject Props
    {
        get
        {
            if (string.IsNullOrWhiteSpace(PropsJson)) return new JsonObject();
            try { return JsonNode.Parse(PropsJson) as JsonObject ?? new JsonObject(); }
            catch (System.Text.Json.JsonException) { return new JsonObject(); }
        }
    }
}

/// <summary>A page or database as listed in the sidebar tree.</summary>
public sealed record PageTreeEntry(string Id, string Type, string? ParentPageId, string SortKey, string Title, string? Icon, string? FavoriteKey)
{
    public bool IsDatabase => Type == BlockTypes.Database;
}

/// <summary>A row of the <c>pages</c> table (metadata of page/database blocks).</summary>
public sealed record PageMeta(
    string Title = "",
    string? Icon = null,
    string? Cover = null,
    double CoverOffset = 0.5,
    string Font = "sans",
    bool SmallText = false,
    bool FullWidth = false,
    bool Locked = false,
    string? FavoriteKey = null,
    /// <summary>Page background: a preset key of <see cref="Theming.PageColors"/> or <c>#RRGGBB</c>; null = the theme default.</summary>
    string? Background = null,
    /// <summary>Room above headings: <c>compact</c>, <c>standard</c> (default) or <c>spacious</c>; see <see cref="HeadingSpacing"/>.</summary>
    string HeadingSpacing = Model.HeadingSpacing.Standard)
{
    public static readonly PageMeta Default = new();
}

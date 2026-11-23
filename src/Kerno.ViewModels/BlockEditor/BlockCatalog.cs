using Kerno.Core.Model;

namespace Kerno.ViewModels.BlockEditor;

/// <summary>An entry of the slash menu / "turn into" menu.</summary>
/// <param name="Id">Usually the block type; special entries: "columns_2", "columns_3", "database_inline".</param>
public sealed record BlockKind(string Id, string Label, string Description, string Icon, string Group, params string[] Keywords)
{
    public bool IsTextType => Kerno.Core.Editing.BlockCommands.IsTextType(Id);
}

public static class BlockCatalog
{
    public const string Columns2 = "columns_2", Columns3 = "columns_3", DatabaseInline = "database_inline";

    public static readonly IReadOnlyList<BlockKind> All =
    [
        new(BlockTypes.Paragraph, "Text", "Just start writing with plain text.", "Aa", "Basic", "paragraph", "plain", "текст"),
        new(BlockTypes.Heading1, "Heading 1", "Big section heading.", "H1", "Basic", "h1", "title", "заголовок"),
        new(BlockTypes.Heading2, "Heading 2", "Medium section heading.", "H2", "Basic", "h2", "subtitle", "заголовок"),
        new(BlockTypes.Heading3, "Heading 3", "Small section heading.", "H3", "Basic", "h3", "заголовок"),
        new(BlockTypes.Bulleted, "Bulleted list", "Create a simple bulleted list.", "•", "Basic", "ul", "bullet", "list", "список"),
        new(BlockTypes.Numbered, "Numbered list", "Create a list with numbering.", "1.", "Basic", "ol", "number", "list", "список"),
        new(BlockTypes.Todo, "To-do list", "Track tasks with a to-do list.", "☑", "Basic", "todo", "task", "checkbox", "задача"),
        new(BlockTypes.Toggle, "Toggle list", "Toggles can hide and show content inside.", "▸", "Basic", "toggle", "collapse", "details"),
        new(BlockTypes.ToggleHeading1, "Toggle heading 1", "Hide content inside a large heading.", "▸H1", "Basic", "toggle", "h1"),
        new(BlockTypes.ToggleHeading2, "Toggle heading 2", "Hide content inside a medium heading.", "▸H2", "Basic", "toggle", "h2"),
        new(BlockTypes.ToggleHeading3, "Toggle heading 3", "Hide content inside a small heading.", "▸H3", "Basic", "toggle", "h3"),
        new(BlockTypes.Quote, "Quote", "Capture a quote.", "❝", "Basic", "blockquote", "цитата"),
        new(BlockTypes.Callout, "Callout", "Make writing stand out.", "💡", "Basic", "note", "info", "warning"),
        new(BlockTypes.Divider, "Divider", "Visually divide blocks.", "—", "Basic", "hr", "line", "separator"),
        new(BlockTypes.Page, "Page", "Embed a sub-page inside this page.", "📄", "Basic", "subpage", "страница"),
        new(BlockTypes.Code, "Code", "Capture a code snippet.", "</>", "Advanced", "snippet", "pre", "код"),
        new(BlockTypes.Equation, "Block equation", "Display a standalone math equation.", "∑", "Advanced", "math", "latex", "tex", "формула"),
        new(BlockTypes.Toc, "Table of contents", "Show an outline of the headings on this page.", "☰", "Advanced", "toc", "outline", "оглавление"),
        new(BlockTypes.Table, "Table", "Add a simple table.", "▦", "Advanced", "grid", "таблица"),
        new(Columns2, "2 columns", "Create two columns of blocks.", "▥", "Advanced", "columns", "layout", "колонки"),
        new(Columns3, "3 columns", "Create three columns of blocks.", "▥", "Advanced", "columns", "layout", "колонки"),
        new(BlockTypes.SyncedSource, "Synced block", "Content you can reuse in several places.", "⟳", "Advanced", "sync", "reuse"),
        new(DatabaseInline, "Database – inline", "Add an inline database to this page.", "🗃️", "Database", "table", "db", "база"),
        new(BlockTypes.LinkedView, "Linked view of database", "Show a view of an existing database.", "🔗", "Database", "linked", "view", "db"),
        new(BlockTypes.Image, "Image", "Upload an image from your computer.", "🖼️", "Media", "picture", "photo", "картинка"),
        new(BlockTypes.File, "File", "Attach a file from your computer.", "📎", "Media", "attachment", "upload", "файл"),
        new(BlockTypes.Bookmark, "Web bookmark", "Save a link to a web page.", "🔖", "Media", "link", "url", "ссылка"),
    ];

    /// <summary>Kinds a text block can be turned into.</summary>
    public static readonly IReadOnlyList<BlockKind> TurnInto =
        All.Where(k => k.IsTextType || k.Id == BlockTypes.Page).ToList();

    public static BlockKind? Find(string id) => All.FirstOrDefault(k => k.Id == id);

    /// <summary>Kinds matching a slash query: label prefix first, then label/keyword substring.</summary>
    public static IReadOnlyList<BlockKind> Filter(string query)
    {
        query = query.Trim();
        if (query.Length == 0) return All;
        bool Contains(string s) => s.Contains(query, StringComparison.OrdinalIgnoreCase);
        return All
            .Select(k => (k, rank: k.Label.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 0
                : k.Label.Split(' ').Any(w => w.StartsWith(query, StringComparison.OrdinalIgnoreCase)) ? 1
                : Contains(k.Label) || k.Keywords.Any(Contains) || Contains(k.Id) ? 2 : 3))
            .Where(t => t.rank < 3)
            .OrderBy(t => t.rank)
            .Select(t => t.k)
            .ToList();
    }

    /// <summary>Notion block colors (text) and their "_background" variants.</summary>
    public static readonly IReadOnlyList<string> Colors = ["default", "gray", "brown", "orange", "yellow", "green", "blue", "purple", "pink", "red"];

    public static readonly IReadOnlyList<string> CodeLanguages =
    [
        "plain", "bash", "c", "c#", "c++", "css", "diff", "go", "html", "java", "javascript", "json", "kotlin", "markdown",
        "php", "powershell", "python", "ruby", "rust", "sql", "swift", "typescript", "xml", "yaml",
    ];
}

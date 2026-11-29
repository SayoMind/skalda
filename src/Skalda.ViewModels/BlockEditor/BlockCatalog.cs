using Skalda.Core.Localization;
using Skalda.Core.Model;

namespace Skalda.ViewModels.BlockEditor;

/// <summary>An entry of the slash menu / "turn into" menu.</summary>
/// <param name="Id">Usually the block type; special entries: "columns_2", "columns_3", "database_inline".</param>
public sealed record BlockKind(string Id, string Icon, string Group, params string[] Keywords)
{
    private string Key => "blockkind." + Id.Replace("columns_", "columns");
    public string Label => L.T(Key);
    public string Description => L.T(Key + ".desc");
    public string GroupLabel => L.T("blockgroup." + Group.ToLowerInvariant());
    public bool IsTextType => Skalda.Core.Editing.BlockCommands.IsTextType(Id);
}

public static class BlockCatalog
{
    public const string Columns2 = "columns_2", Columns3 = "columns_3", DatabaseInline = "database_inline";
    public const string DatabaseBoard = "database_board", DatabaseCalendar = "database_calendar", DatabaseList = "database_list",
        DatabaseGallery = "database_gallery", DatabaseTimeline = "database_timeline";

    /// <summary>The view type of an inline-database entry ("database_board" → board), or null.</summary>
    public static string? InlineDatabaseView(string id) => id switch
    {
        DatabaseInline => Skalda.Core.Databases.ViewTypes.Table,
        DatabaseBoard => Skalda.Core.Databases.ViewTypes.Board,
        DatabaseCalendar => Skalda.Core.Databases.ViewTypes.Calendar,
        DatabaseList => Skalda.Core.Databases.ViewTypes.List,
        DatabaseGallery => Skalda.Core.Databases.ViewTypes.Gallery,
        DatabaseTimeline => Skalda.Core.Databases.ViewTypes.Timeline,
        _ => null,
    };

    public static readonly IReadOnlyList<BlockKind> All =
    [
        new(BlockTypes.Paragraph, "Aa", "Basic", "paragraph", "plain", "текст"),
        new(BlockTypes.Heading1, "H1", "Basic", "h1", "title", "заголовок"),
        new(BlockTypes.Heading2, "H2", "Basic", "h2", "subtitle", "заголовок"),
        new(BlockTypes.Heading3, "H3", "Basic", "h3", "заголовок"),
        new(BlockTypes.Bulleted, "•", "Basic", "ul", "bullet", "list", "список"),
        new(BlockTypes.Numbered, "1.", "Basic", "ol", "number", "list", "список"),
        new(BlockTypes.Todo, "☑", "Basic", "todo", "task", "checkbox", "задача"),
        new(BlockTypes.Toggle, "▸", "Basic", "toggle", "collapse", "details"),
        new(BlockTypes.ToggleHeading1, "▸H1", "Basic", "toggle", "h1"),
        new(BlockTypes.ToggleHeading2, "▸H2", "Basic", "toggle", "h2"),
        new(BlockTypes.ToggleHeading3, "▸H3", "Basic", "toggle", "h3"),
        new(BlockTypes.Quote, "❝", "Basic", "blockquote", "цитата"),
        new(BlockTypes.Callout, "💡", "Basic", "note", "info", "warning"),
        new(BlockTypes.Divider, "—", "Basic", "hr", "line", "separator"),
        new(BlockTypes.Page, "📄", "Basic", "subpage", "страница"),
        new(BlockTypes.LinkToPage, "↗", "Basic", "link", "mention", "page", "ссылка", "страница"),
        new(BlockTypes.Code, "</>", "Advanced", "snippet", "pre", "код"),
        new(BlockTypes.Equation, "∑", "Advanced", "math", "latex", "tex", "формула"),
        new(BlockTypes.Toc, "☰", "Advanced", "toc", "outline", "оглавление"),
        new(BlockTypes.Table, "▦", "Advanced", "grid", "таблица"),
        new(Columns2, "▥", "Advanced", "columns", "layout", "колонки"),
        new(Columns3, "▥", "Advanced", "columns", "layout", "колонки"),
        new(BlockTypes.SyncedSource, "⟳", "Advanced", "sync", "reuse"),
        new(DatabaseInline, "🗃️", "Database", "table", "db", "база", "таблица"),
        new(DatabaseBoard, "🗂️", "Database", "board", "kanban", "доска", "канбан"),
        new(DatabaseCalendar, "📅", "Database", "calendar", "календарь"),
        new(DatabaseList, "📋", "Database", "list", "список"),
        new(DatabaseGallery, "🖼️", "Database", "gallery", "cards", "галерея"),
        new(DatabaseTimeline, "📊", "Database", "timeline", "gantt", "таймлайн"),
        new(BlockTypes.LinkedView, "🔗", "Database", "linked", "view", "db"),
        new(BlockTypes.Image, "🖼️", "Media", "picture", "photo", "картинка"),
        new(BlockTypes.File, "📎", "Media", "attachment", "upload", "файл"),
        new(BlockTypes.Bookmark, "🔖", "Media", "link", "url", "ссылка"),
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
        "plain", "bash", "c", "c#", "c++", "cmd", "css", "diff", "go", "html", "java", "javascript", "json", "kotlin", "markdown",
        "php", "powershell", "python", "ruby", "rust", "sql", "svg", "swift", "typescript", "xml", "yaml",
    ];
}

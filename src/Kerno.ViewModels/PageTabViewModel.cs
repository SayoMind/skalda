using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kerno.Core.Editing;
using Kerno.Core.Model;

namespace Kerno.ViewModels;

public sealed record BreadcrumbItem(string PageId, string Title, string Icon, bool ShowSeparator);

/// <summary>Read-only preview of one block until the block editor lands (Stage 4).</summary>
public sealed record BlockPreview(string Id, string Type, string Text, int Depth, bool Checked)
{
    public bool IsHeading => Type.StartsWith("heading", StringComparison.Ordinal) || Type.StartsWith("toggle_heading", StringComparison.Ordinal);
    public double FontSize => Type switch
    {
        BlockTypes.Heading1 or BlockTypes.ToggleHeading1 => 30,
        BlockTypes.Heading2 or BlockTypes.ToggleHeading2 => 24,
        BlockTypes.Heading3 or BlockTypes.ToggleHeading3 => 20,
        _ => 16,
    };
    public string Prefix => Type switch
    {
        BlockTypes.Bulleted => "•  ",
        BlockTypes.Numbered => "1.  ",
        BlockTypes.Todo => Checked ? "☑  " : "☐  ",
        BlockTypes.Toggle => "▸  ",
        BlockTypes.Quote => "│  ",
        BlockTypes.Page => "📄  ",
        BlockTypes.Database => "🗃️  ",
        _ => "",
    };
    public double Indent => Depth * 24;
}

/// <summary>An open page: header (icon, cover, title, layout options), breadcrumbs and a content preview.</summary>
public sealed partial class PageTabViewModel : ObservableObject
{
    public static readonly IReadOnlyList<string> Emojis =
    [
        "📄", "📝", "📓", "📔", "📚", "📌", "📎", "🗂️", "🗃️", "📅", "✅", "☑️", "⭐", "🌟", "💡", "🔥", "🚀", "🎯", "🏆", "🎉",
        "❤️", "💼", "🏠", "🌱", "🌍", "☀️", "🌙", "⚡", "🔒", "🔑", "🛠️", "⚙️", "🧪", "🧠", "💬", "📣", "🎨", "🎵", "📷", "🎬",
        "🍎", "☕", "🍕", "🐱", "🐶", "🦊", "🐢", "🌸", "🍀", "🌊", "✈️", "🚲", "🏃", "💪", "🧘", "📈", "💰", "🧾", "🗓️", "⏰",
        "👋", "🙂", "😎", "🤔", "👀", "👍", "🙏", "✨", "🧩", "🔖",
    ];

    public const int GradientCount = 8;

    private readonly MainViewModel _main;
    private bool _loading;

    internal PageTabViewModel(MainViewModel main, string pageId)
    {
        _main = main;
        PageId = pageId;
        Refresh();
    }

    public string PageId { get; }

    /// <summary>Set by the view while the title box has focus; refreshes then keep the typed text.</summary>
    public bool IsEditingTitle { get; set; }
    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = [];
    public ObservableCollection<BlockPreview> Blocks { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayTitle))] public partial string Title { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayIcon), nameof(HasIcon))] public partial string? Icon { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCover))] public partial string? Cover { get; set; }
    [ObservableProperty] public partial string Font { get; set; } = "sans";
    [ObservableProperty] public partial bool FullWidth { get; set; }
    [ObservableProperty] public partial bool SmallText { get; set; }
    [ObservableProperty] public partial bool Locked { get; set; }
    [ObservableProperty] public partial bool IsFavorite { get; set; }
    [ObservableProperty] public partial bool IsDatabase { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string Placeholder { get; set; } = "";

    public string DisplayTitle => Title.Length == 0 ? "Untitled" : Title;
    public bool HasIcon => Icon is { Length: > 0 };
    public bool HasCover => Cover is { Length: > 0 };
    public string DisplayIcon => HasIcon && !Icon!.StartsWith("asset:", StringComparison.Ordinal) ? Icon! : IsDatabase ? "🗃️" : "📄";

    private PageMeta Meta => _main.Workspace.Blocks.GetPageMeta(PageId) ?? PageMeta.Default;

    /// <summary>Reloads everything from the vault. Returns false when the page is gone (trashed/purged).</summary>
    public bool Refresh()
    {
        var ws = _main.Workspace;
        var block = ws.Blocks.Get(PageId);
        if (block is null) return false;
        _loading = true;
        try
        {
            var m = Meta;
            IsDatabase = block.Type == BlockTypes.Database;
            if (!IsEditingTitle) Title = m.Title; // never clobber text the user is typing
            Icon = m.Icon;
            Cover = m.Cover;
            Font = m.Font;
            FullWidth = m.FullWidth;
            SmallText = m.SmallText;
            Locked = m.Locked;
            IsFavorite = m.FavoriteKey is not null;

            Breadcrumbs.Clear();
            var path = ws.Blocks.GetPagePath(PageId);
            foreach (var b in path)
            {
                var bm = ws.Blocks.GetPageMeta(b.Id) ?? PageMeta.Default;
                Breadcrumbs.Add(new BreadcrumbItem(b.Id, bm.Title.Length == 0 ? "Untitled" : bm.Title,
                    bm.Icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal) ? i : b.Type == BlockTypes.Database ? "🗃️" : "📄",
                    b.Id != path[^1].Id));
            }

            Blocks.Clear();
            if (IsDatabase)
            {
                var rows = ws.Databases.GetRows(PageId).Count;
                Placeholder = $"Database · {rows} row{(rows == 1 ? "" : "s")}. Table, board and other views arrive in Stage 5.";
            }
            else
            {
                AddPreview(PageId, 0);
                Placeholder = "This page is empty. Block editing arrives in Stage 4.";
            }
            IsEmpty = Blocks.Count == 0;
        }
        finally
        {
            _loading = false;
        }
        return true;
    }

    private void AddPreview(string parentId, int depth)
    {
        foreach (var b in _main.Workspace.Blocks.GetChildren(parentId))
        {
            var text = b.IsPageLike ? (_main.Workspace.Blocks.GetTitle(b.Id) is { Length: > 0 } t ? t : "Untitled") : b.Content.PlainText;
            var isChecked = b.Type == BlockTypes.Todo && b.Props["checked"]?.GetValue<bool>() == true;
            Blocks.Add(new BlockPreview(b.Id, b.Type, text, depth, isChecked));
            if (!b.IsPageLike && depth < 8) AddPreview(b.Id, depth + 1);
        }
    }

    private void SetMeta(Func<PageMeta, PageMeta> change, string label)
    {
        if (_loading) return;
        var before = Meta;
        var after = change(before);
        if (after == before) return;
        _main.Editor.Commit([new SetPageMeta(PageId, after)], label);
    }

    /// <summary>Commits the title typed in the title box (called on Enter / focus loss) as one undo step.</summary>
    [RelayCommand]
    public void CommitTitle()
    {
        var title = (Title ?? "").ReplaceLineEndings(" ").Trim();
        if (title != Title) Title = title;
        SetMeta(m => m with { Title = title }, "Rename page");
    }

    [RelayCommand] private void SetIcon(string emoji) => SetMeta(m => m with { Icon = emoji }, "Change icon");
    [RelayCommand] private void RandomIcon() => SetMeta(m => m with { Icon = Emojis[Random.Shared.Next(Emojis.Count)] }, "Change icon");
    [RelayCommand] private void RemoveIcon() => SetMeta(m => m with { Icon = null }, "Remove icon");

    [RelayCommand] private void AddCover() => SetMeta(m => m with { Cover = $"gradient:{Random.Shared.Next(GradientCount)}", CoverOffset = 0.5 }, "Add cover");
    [RelayCommand]
    private void NextCover() => SetMeta(m =>
    {
        var n = m.Cover is { } c && c.StartsWith("gradient:", StringComparison.Ordinal) && int.TryParse(c[9..], out var i) ? i : -1;
        return m with { Cover = $"gradient:{(n + 1) % GradientCount}" };
    }, "Change cover");
    [RelayCommand] private void RemoveCover() => SetMeta(m => m with { Cover = null }, "Remove cover");

    [RelayCommand] private void ToggleFullWidth() => SetMeta(m => m with { FullWidth = !m.FullWidth }, "Full width");
    [RelayCommand] private void ToggleSmallText() => SetMeta(m => m with { SmallText = !m.SmallText }, "Small text");
    [RelayCommand] private void ToggleLock() => SetMeta(m => m with { Locked = !m.Locked }, "Lock page");
    [RelayCommand]
    private void SetFont(string font)
    {
        if (font is "sans" or "serif" or "mono") SetMeta(m => m with { Font = font }, "Change font");
    }

    [RelayCommand] private void ToggleFavorite() => _main.ToggleFavorite(PageId);
    [RelayCommand] private void Delete() => _main.DeletePage(PageId);
    [RelayCommand] private void OpenBreadcrumb(string pageId) => _main.OpenPage(pageId);
    [RelayCommand] private void AddSubpage() => _main.CreatePage(PageId);
}

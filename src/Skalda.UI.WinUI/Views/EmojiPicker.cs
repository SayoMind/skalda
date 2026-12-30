using Skalda.Core.Content.Emoji;
using Skalda.Core.Localization;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// The full emoji picker (profile avatars, page icons, callouts): every standard emoji in nine categories plus "Recent",
/// a skin-tone choice, and a search over the CLDR names and keywords in the interface language and English.
/// Picking raises <see cref="Picked"/> and puts the emoji first in the person's "Recent" row.
/// </summary>
internal sealed partial class EmojiPicker : UserControl
{
    private const string RecentId = "recent";
    private static readonly Dictionary<string, string> CategoryIcons = new()
    {
        [RecentId] = "🕘", ["smileys"] = "😀", ["people"] = "👋", ["animals"] = "🐻", ["food"] = "🍔", ["activities"] = "⚽",
        ["travel"] = "🚗", ["objects"] = "💡", ["symbols"] = "❤️", ["flags"] = "🏁",
    };
    private static readonly string[] ToneSamples = ["✋", "✋🏻", "✋🏼", "✋🏽", "✋🏾", "✋🏿"];

    private readonly MainViewModel _main;
    private readonly TextBox _search;
    private readonly GridView _grid;
    private readonly TextBlock _heading;
    private readonly StackPanel _categoryBar;
    private readonly Button _toneButton;
    private string _category;

    public event EventHandler<string>? Picked;

    public EmojiPicker(MainViewModel main)
    {
        _main = main;
        _category = main.RecentEmoji.Count > 0 ? RecentId : "smileys";
        Width = 360;
        AutomationProperties.SetAutomationId(this, "EmojiPicker");

        _search = Toolbar.Field(new TextBox { PlaceholderText = L.T("emoji.search") });
        AutomationProperties.SetAutomationId(_search, "EmojiSearch");
        AutomationProperties.SetName(_search, L.T("emoji.search"));
        _search.TextChanged += (_, _) => Refresh();

        _toneButton = Toolbar.Subtle(new Button { Width = 32, Padding = new Thickness(0), Content = EmojiText(ToneSamples[_main.EmojiSkinTone], 16) });
        AutomationProperties.SetAutomationId(_toneButton, "EmojiSkinTone");
        AutomationProperties.SetName(_toneButton, L.T("emoji.skinTone"));
        ToolTipService.SetToolTip(_toneButton, L.T("emoji.skinTone"));
        var toneFlyout = new Flyout { Placement = FlyoutPlacementMode.Bottom };
        var tones = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        for (var i = 0; i < ToneSamples.Length; i++)
        {
            var tone = i;
            var b = Toolbar.Subtle(new Button { Width = 36, Padding = new Thickness(0), Content = EmojiText(ToneSamples[i], 18) });
            AutomationProperties.SetName(b, L.T("emoji.tone" + i));
            AutomationProperties.SetAutomationId(b, "EmojiTone" + i);
            b.Click += (_, _) =>
            {
                _main.EmojiSkinTone = tone;
                _toneButton.Content = EmojiText(ToneSamples[tone], 16);
                toneFlyout.Hide();
                Refresh();
            };
            tones.Children.Add(b);
        }
        toneFlyout.Content = tones;
        toneFlyout.Opening += (_, _) => ThemeResolver.SyncFlyoutTheme(toneFlyout, this);
        _toneButton.Flyout = toneFlyout;

        var top = new Grid { ColumnSpacing = 4 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(_search);
        Grid.SetColumn(_toneButton, 1);
        top.Children.Add(_toneButton);

        _categoryBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var id in new[] { RecentId }.Concat(EmojiCatalog.Categories))
        {
            var cat = id;
            var b = Toolbar.Subtle(new Button { Width = 34, Padding = new Thickness(0), Content = EmojiText(CategoryIcons[id], 16), Tag = id });
            AutomationProperties.SetAutomationId(b, "EmojiCategory_" + id);
            AutomationProperties.SetName(b, L.T("emoji.cat." + id));
            ToolTipService.SetToolTip(b, L.T("emoji.cat." + id));
            b.Click += (_, _) => { _search.Text = ""; _category = cat; Refresh(); };
            _categoryBar.Children.Add(b);
        }

        var dark = ThemeResolver.IsDark;
        RequestedTheme = ThemeResolver.EffectiveElementTheme;
        _heading = new TextBlock { FontSize = 12, Foreground = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark), Margin = new Thickness(4, 2, 0, 0) };
        AutomationProperties.SetAutomationId(_heading, "EmojiHeading");

        _grid = new GridView
        {
            Height = 7 * 40, SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, Padding = new Thickness(0),
            ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
                "<DataTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">" +
                "<TextBlock Text=\"{Binding}\" FontSize=\"26\" IsColorFontEnabled=\"True\" UseLayoutRounding=\"True\" FontFamily=\"Segoe UI Emoji\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" /></DataTemplate>"),
        };
        AutomationProperties.SetAutomationId(_grid, "EmojiGrid");
        AutomationProperties.SetName(_grid, L.T("emoji.title"));
        _grid.ItemContainerStyle = ItemStyle();
        _grid.ItemClick += (_, e) => { if (e.ClickedItem is string s) Pick(s); };
        // names in the interface language for screen readers and tooltips, set only for the items actually shown
        _grid.ContainerContentChanging += (_, e) =>
        {
            if (e.Item is not string s || e.ItemContainer is null) return;
            var name = EmojiCatalog.NameOf(s, L.Service.LanguageTag);
            AutomationProperties.SetName(e.ItemContainer, name.Length > 0 ? name : s);
            ToolTipService.SetToolTip(e.ItemContainer, name.Length > 0 ? name : null);
        };

        Content = new StackPanel { Spacing = 6, Children = { top, new ScrollViewer { Content = _categoryBar, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Disabled }, _heading, _grid } };
        Loaded += (_, _) => { Refresh(); _search.Focus(FocusState.Programmatic); };
    }

    private static Style ItemStyle()
    {
        var style = new Style(typeof(GridViewItem));
        style.Setters.Add(new Setter(WidthProperty, 40.0));
        style.Setters.Add(new Setter(HeightProperty, 40.0));
        style.Setters.Add(new Setter(MinWidthProperty, 40.0));
        style.Setters.Add(new Setter(MinHeightProperty, 40.0));
        style.Setters.Add(new Setter(CornerRadiusProperty, Toolbar.Radius));
        style.Setters.Add(new Setter(PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(MarginProperty, new Thickness(0)));
        return style;
    }

    private static TextBlock EmojiText(string text, double size) => new()
    {
        Text = text, FontSize = size, FontFamily = (FontFamily)Application.Current.Resources["SkaldaEmojiFont"],
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>The emoji shown for the current search, category and skin tone.</summary>
    internal IReadOnlyList<string> Current { get; private set; } = [];

    private void Refresh()
    {
        var tone = _main.EmojiSkinTone;
        var query = _search.Text.Trim();
        IReadOnlyList<string> items;
        if (query.Length > 0)
        {
            items = EmojiCatalog.Search(query, L.Service.LanguageTag).Select(e => e.WithTone(tone)).ToList();
            _heading.Text = items.Count == 0 ? L.T("emoji.noResults") : L.T("emoji.results", items.Count);
        }
        else if (_category == RecentId)
        {
            items = _main.RecentEmoji.ToList();
            _heading.Text = items.Count == 0 ? L.T("emoji.noRecent") : L.T("emoji.cat.recent");
        }
        else
        {
            items = EmojiCatalog.InCategory(_category).Select(e => e.WithTone(tone)).ToList();
            _heading.Text = L.T("emoji.cat." + _category);
        }
        Current = items;
        _grid.ItemsSource = items;
        var dark = ThemeResolver.IsDark;
        foreach (var b in _categoryBar.Children.OfType<Button>())
        {
            var selected = query.Length == 0 && (string)b.Tag == _category;
            b.Background = selected ? ThemeResolver.Brush("SubtleFillColorSecondaryBrush", dark) : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            AutomationProperties.SetItemStatus(b, selected ? "selected" : "");
        }
    }

    private void Pick(string emoji)
    {
        _main.RememberEmoji(emoji);
        Picked?.Invoke(this, emoji);
    }

    /// <summary>A flyout with a picker: <paramref name="picked"/> runs, then the flyout closes.</summary>
    public static Flyout CreateFlyout(MainViewModel main, Action<string> picked)
    {
        var flyout = new Flyout();
        flyout.Opening += (_, _) =>
        {
            var picker = new EmojiPicker(main);
            picker.Picked += (_, e) => { flyout.Hide(); picked(e); };
            flyout.Content = picker;
            ThemeResolver.SyncFlyoutTheme(flyout);
        };
        return flyout;
    }
}

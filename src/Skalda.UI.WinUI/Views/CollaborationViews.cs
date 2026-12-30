using Skalda.Core.Comments;
using Skalda.Core.Localization;
using Skalda.Core.Revisions;
using Skalda.Core.Theming;
using Skalda.UI.WinUI.Helpers;
using Skalda.UI.WinUI.Views.Database;
using Skalda.ViewModels;
using Skalda.ViewModels.Collaboration;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Skalda.UI.WinUI.Views;

/// <summary>Builds the cards of comment threads. Used by the side panel and by the pop-over next to a block.</summary>
internal static class CommentCards
{
    private static FontFamily Emoji => (FontFamily)Application.Current.Resources["SkaldaEmojiFont"];

    public static UIElement Thread(PageCommentsViewModel vm, BlockCommentThread t)
    {
        var card = new StackPanel { Spacing = 6 };
        AutomationProperties.SetAutomationId(card, "CommentThread");
        var open = t.Status == ThreadStatus.Open;
        var head = DbUi.Row(8, DbUi.Chip(open ? L.T("cmt.statusOpen") : L.T("cmt.statusResolved"), open ? "yellow" : "green", 11));
        if (!open && t.ResolvedBy is not null) head.Children.Add(DbUi.Text(L.T("cmt.resolvedBy", t.ResolvedBy), 11, DbUi.Tertiary));
        card.Children.Add(head);

        if (t.IsFragment)
        {
            var quote = new Border
            {
                BorderBrush = DbUi.Res("SystemFillColorCautionBrush"), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(8, 2, 0, 2),
                Child = DbUi.Text("“" + t.QuotedText + "”", 12, DbUi.Secondary, trim: false),
            };
            ((TextBlock)quote.Child).TextWrapping = TextWrapping.Wrap;
            card.Children.Add(quote);
            if (t.IsDetached) card.Children.Add(DbUi.Text(L.T("cmt.detached"), 11, DbUi.Tertiary, trim: false));
        }
        else card.Children.Add(DbUi.Text(L.T("cmt.wholeBlock"), 12, DbUi.Secondary));

        var byId = t.Comments.ToDictionary(c => c.Id);
        foreach (var c in t.Comments)
        {
            var depth = 0;
            for (var p = c.ParentId; p is not null && byId.TryGetValue(p, out var parent) && depth < 3; p = parent.ParentId) depth++;
            var view = Comment(vm, t, c);
            view.Margin = new Thickness(depth * 16, 0, 0, 0);
            card.Children.Add(view);
        }

        if (!vm.IsReadOnly) card.Children.Add(Composer(vm, L.T("cmt.reply"), text => vm.Reply(t.Id, text), "ReplyInput"));
        var resolve = DbUi.Button(open ? L.T("cmt.resolve") : L.T("cmt.reopen"), (_, _) => vm.SetResolved(t.Id, open), id: open ? "ResolveThreadButton" : "ReopenThreadButton", subtle: false);
        resolve.HorizontalAlignment = HorizontalAlignment.Left;
        if (!vm.IsReadOnly) card.Children.Add(resolve);

        return new Border
        {
            Padding = new Thickness(10), CornerRadius = new CornerRadius(6), Background = DbUi.Card, BorderBrush = DbUi.CardStroke,
            BorderThickness = new Thickness(1), Child = card,
        };
    }

    private static StackPanel Comment(PageCommentsViewModel vm, BlockCommentThread t, BlockComment c)
    {
        var box = new StackPanel { Spacing = 2 };
        var who = c.AuthorDomainAccount is null ? c.AuthorName : $"{c.AuthorName}";
        var meta = DbUi.Row(6, DbUi.Text(who, 13, bold: true, trim: false));
        if (c.AuthorDomainAccount is not null) meta.Children.Add(DbUi.Text(c.AuthorDomainAccount, 11, DbUi.Tertiary, trim: false));
        box.Children.Add(meta);
        var time = vm.Format(c.CreatedUtc) + (c.EditedUtc is { } e ? " · " + L.T("cmt.edited", vm.Format(e)) : "");
        box.Children.Add(DbUi.Text(time, 11, DbUi.Tertiary, trim: false));

        var body = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        if (c.IsDeleted) { body.Text = L.T("cmt.deleted"); body.FontStyle = Windows.UI.Text.FontStyle.Italic; body.Foreground = DbUi.Tertiary; }
        else body.Text = c.Body;
        AutomationProperties.SetAutomationId(body, "CommentBody");
        box.Children.Add(body);
        if (c.IsDeleted || vm.IsReadOnly) return box;

        // reactions
        var reactions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var r in c.Reactions)
        {
            var b = DbUi.Button(DbUi.Row(4, new TextBlock { Text = r.Emoji, FontFamily = Emoji }, DbUi.Text(r.Count.ToString(), 12)),
                (_, _) => vm.React(c.Id, r.Emoji), string.Join(", ", r.AuthorNames), subtle: !r.ByMe);
            b.Padding = new Thickness(6, 0, 6, 0);
            reactions.Children.Add(b);
        }
        var add = DbUi.Button(Helpers.Icons.Create("smile", 14), (_, _) => { }, L.T("cmt.react"), "AddReactionButton");
        var flyout = new Flyout();
        var grid = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var emoji in PageCommentsViewModel.Reactions)
        {
            var eb = DbUi.Button(new TextBlock { Text = emoji, FontFamily = Emoji, FontSize = 18 }, (_, _) => { flyout.Hide(); vm.React(c.Id, emoji); }, emoji);
            grid.Children.Add(eb);
        }
        flyout.Content = grid;
        flyout.Opening += (_, _) => ThemeResolver.SyncFlyoutTheme(flyout, add);
        add.Flyout = flyout;
        reactions.Children.Add(add);
        box.Children.Add(reactions);

        // actions
        var actions = DbUi.Row(2);
        var inline = new StackPanel { Spacing = 4 };
        var reply = DbUi.Button(DbUi.Text(L.T("cmt.reply"), 12, DbUi.Secondary), (_, _) =>
        {
            if (inline.Children.Count > 0) { inline.Children.Clear(); return; }
            inline.Children.Add(Composer(vm, L.T("cmt.reply"), text => vm.Reply(t.Id, text, c.Id), "ReplyInput"));
        }, id: "ReplyToCommentButton");
        actions.Children.Add(reply);
        if (c.AuthorId == vm.MyId)
        {
            actions.Children.Add(DbUi.Button(DbUi.Text(L.T("cmt.edit"), 12, DbUi.Secondary), (_, _) =>
            {
                if (inline.Children.Count > 0) { inline.Children.Clear(); return; }
                var edit = Composer(vm, L.T("cmt.edit"), text => vm.Edit(c.Id, text), "EditInput", c.Body, L.T("cmt.save"));
                inline.Children.Add(edit);
            }, id: "EditCommentButton"));
            actions.Children.Add(DbUi.Button(DbUi.Text(L.T("cmt.delete"), 12, DbUi.Secondary), (_, _) => vm.Delete(c.Id), id: "DeleteCommentButton"));
        }
        box.Children.Add(actions);
        box.Children.Add(inline);
        return box;
    }

    /// <summary>A text box with a send button. <paramref name="send"/> returns false when the comment was refused.</summary>
    public static UIElement Composer(PageCommentsViewModel vm, string placeholder, Func<string, bool> send, string id, string initial = "", string? sendText = null)
    {
        var input = new TextBox
        {
            PlaceholderText = placeholder, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 36, MaxHeight = 140, Text = initial,
        };
        AutomationProperties.SetAutomationId(input, id);
        AutomationProperties.SetName(input, placeholder);
        var dark = ThemeResolver.IsDark;
        var surfaceRgb = dark ? new Rgb(38, 38, 42) : new Rgb(249, 249, 249);
        var errBrush = ThemeResolver.ToBrush(AdaptiveContrastEngine.AdaptAccentForContrast(new Rgb(212, 76, 71), surfaceRgb, Wcag.AaNormalText));
        var error = new TextBlock { Foreground = errBrush, FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        void Send()
        {
            if (send(input.Text)) { input.Text = ""; return; }
            error.Text = vm.Error ?? "";
            error.Visibility = Visibility.Visible;
        }
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            { e.Handled = true; Send(); }
        };
        var button = DbUi.Button(sendText ?? L.T("cmt.send"), (_, _) => Send(), id: id.Replace("Input", "Send"), subtle: false);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        return new StackPanel { Spacing = 4, Children = { input, error, button } };
    }
}

/// <summary>The side panel with every comment thread of the page, a filter for resolved threads and a new-comment hint.</summary>
public sealed class CommentsPanel : Grid
{
    private readonly PageCommentsViewModel _vm;
    private readonly StackPanel _list = new() { Spacing = 8 };
    private readonly TextBlock _empty;
    private readonly TextBlock _count;

    public CommentsPanel(PageTabViewModel tab)
    {
        _vm = tab.Comments;
        AutomationProperties.SetAutomationId(this, "CommentsPanel");
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Margin = new Thickness(12);

        var title = DbUi.Text(L.T("cmt.title"), 16, bold: true);
        _count = DbUi.Text("", 12, DbUi.Secondary);
        var close = DbUi.Button(DbUi.Glyph(""), (_, _) => tab.CloseSidePanelCommand.Execute(null), L.T("common.close"), "CloseSidePanelButton");
        var show = new ToggleSwitch { OnContent = "", OffContent = "", IsOn = _vm.ShowResolved, MinWidth = 0, Header = null };
        AutomationProperties.SetName(show, L.T("cmt.showResolved"));
        AutomationProperties.SetAutomationId(show, "ShowResolvedSwitch");
        show.Toggled += (_, _) => _vm.ShowResolved = show.IsOn;
        var showRow = DbUi.Row(8, show, DbUi.Text(L.T("cmt.showResolved"), 13, DbUi.Secondary, trim: false));

        var head = new Grid { RowSpacing = 4, Margin = new Thickness(0, 0, 0, 8) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.Children.Add(title);
        Place(head, close, 1, 0);
        Place(head, _count, 0, 1, 2);
        Place(head, showRow, 0, 2, 2);
        Children.Add(head);

        _empty = DbUi.Text(L.T("cmt.none"), 13, DbUi.Secondary, trim: false);
        _empty.TextWrapping = TextWrapping.Wrap;
        _empty.Margin = new Thickness(0, 12, 0, 0);
        var stack = new StackPanel { Spacing = 8, Children = { _list, _empty } };
        var scroll = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled };
        SetRow(scroll, 1);
        Children.Add(scroll);

        _vm.Reloaded += OnReloaded;
        Unloaded += (_, _) => _vm.Reloaded -= OnReloaded;
        ActualThemeChanged += (_, _) => Rebuild();
        Rebuild();
    }

    private static void Place(Grid g, FrameworkElement e, int col, int row, int span = 1)
    {
        SetColumn(e, col); SetRow(e, row); SetColumnSpan(e, span);
        g.Children.Add(e);
    }

    private void OnReloaded(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Rebuild);

    private void Rebuild()
    {
        _list.Children.Clear();
        foreach (var t in _vm.Threads) _list.Children.Add(CommentCards.Thread(_vm, t));
        _empty.Visibility = _vm.Threads.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _count.Text = L.T("cmt.openCount", _vm.OpenCount);
    }
}

/// <summary>The history side panel: feed with author/date filters, a coloured diff, who and when, restore buttons.</summary>
public sealed class HistoryPanel : Grid
{
    private static Brush AdaptiveRed()
    {
        var dark = ThemeResolver.IsDark;
        var surface = dark ? new Rgb(38, 38, 42) : new Rgb(249, 249, 249);
        return ThemeResolver.ToBrush(AdaptiveContrastEngine.AdaptAccentForContrast(new Rgb(214, 64, 64), surface, Wcag.AaNormalText));
    }

    private static Brush AdaptiveGreen()
    {
        var dark = ThemeResolver.IsDark;
        var surface = dark ? new Rgb(38, 38, 42) : new Rgb(249, 249, 249);
        return ThemeResolver.ToBrush(AdaptiveContrastEngine.AdaptAccentForContrast(new Rgb(46, 160, 90), surface, Wcag.AaNormalText));
    }

    private readonly PageHistoryViewModel _vm;
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 280 };
    private readonly StackPanel _detail = new() { Spacing = 8 };
    private readonly ComboBox _authors = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CalendarDatePicker _from = new() { PlaceholderText = L.T("his.from") };
    private readonly CalendarDatePicker _to = new() { PlaceholderText = L.T("his.to") };
    private readonly TextBlock _empty;
    private bool _syncing;

    public HistoryPanel(PageTabViewModel tab)
    {
        _vm = tab.History;
        AutomationProperties.SetAutomationId(this, "HistoryPanel");
        Margin = new Thickness(12);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var head = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        var close = DbUi.Button(DbUi.Glyph(""), (_, _) => tab.CloseSidePanelCommand.Execute(null), L.T("common.close"), "CloseSidePanelButton");
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(DbUi.Text(L.T("his.title"), 16, bold: true));
        SetColumn(close, 1);
        top.Children.Add(close);
        head.Children.Add(top);

        AutomationProperties.SetAutomationId(_authors, "HistoryAuthorFilter");
        AutomationProperties.SetName(_authors, L.T("his.author"));
        _authors.SelectionChanged += (_, _) => { if (!_syncing && _authors.SelectedItem is AuthorFilterItem a) _vm.SelectedAuthor = a; };
        head.Children.Add(_authors);
        AutomationProperties.SetAutomationId(_from, "HistoryFromDate");
        AutomationProperties.SetAutomationId(_to, "HistoryToDate");
        AutomationProperties.SetName(_from, L.T("his.from"));
        AutomationProperties.SetName(_to, L.T("his.to"));
        _from.DateChanged += (_, e) => { if (!_syncing) _vm.FromDate = e.NewDate; };
        _to.DateChanged += (_, e) => { if (!_syncing) _vm.ToDate = e.NewDate; };
        var clear = DbUi.Button(DbUi.Text(L.T("his.clearDates"), 13, DbUi.Secondary), (_, _) => { _from.Date = null; _to.Date = null; _vm.ClearDates(); }, id: "HistoryClearDates");
        var dates = new Grid { ColumnSpacing = 8 };
        dates.ColumnDefinitions.Add(new ColumnDefinition());
        dates.ColumnDefinitions.Add(new ColumnDefinition());
        _from.MinWidth = _to.MinWidth = 0;
        _from.HorizontalAlignment = _to.HorizontalAlignment = HorizontalAlignment.Stretch;
        _from.CornerRadius = _to.CornerRadius = Toolbar.Radius;
        SetColumn(_to, 1);
        dates.Children.Add(_from);
        dates.Children.Add(_to);
        head.Children.Add(dates);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        clear.IsEnabled = _from.Date.HasValue || _to.Date.HasValue;
        _from.DateChanged += (_, _) => clear.IsEnabled = _from.Date.HasValue || _to.Date.HasValue;
        _to.DateChanged += (_, _) => clear.IsEnabled = _from.Date.HasValue || _to.Date.HasValue;
        head.Children.Add(clear);
        head.Children.Add(DbUi.Text(L.T("his.legend"), 12, DbUi.Secondary, trim: false));
        Children.Add(head);

        AutomationProperties.SetAutomationId(_list, "HistoryList");
        _list.SelectionChanged += (_, _) => { if (!_syncing) _vm.Selected = (_list.SelectedItem as ListViewItem)?.Tag as RevisionItem; };
        _empty = DbUi.Text(L.T("his.empty"), 13, DbUi.Secondary, trim: false);
        var body = new StackPanel { Spacing = 10, Children = { _list, _empty, _detail } };
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled };
        SetRow(scroll, 1);
        Children.Add(scroll);

        _list.ItemTemplate = null;
        _vm.Reloaded += OnReloaded;
        _vm.PropertyChanged += OnVmChanged;
        Unloaded += (_, _) => { _vm.Reloaded -= OnReloaded; _vm.PropertyChanged -= OnVmChanged; };
        ActualThemeChanged += (_, _) => Rebuild();
        _vm.Refresh();
        Rebuild();
    }

    private void OnReloaded(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Rebuild);

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PageHistoryViewModel.Selected) or nameof(PageHistoryViewModel.Notice)) DispatcherQueue.TryEnqueue(BuildDetail);
    }

    private void Rebuild()
    {
        _syncing = true;
        try
        {
            _authors.ItemsSource = _vm.Authors.ToList();
            _authors.DisplayMemberPath = nameof(AuthorFilterItem.Label);
            _authors.SelectedItem = _vm.Authors.FirstOrDefault(a => a.Id == _vm.SelectedAuthor.Id);

            _list.Items.Clear();
            foreach (var item in _vm.Items) _list.Items.Add(Row(item));
            _list.SelectedIndex = _vm.Selected is null ? -1 : _vm.Items.ToList().FindIndex(i => i.Entry.RevisionId == _vm.Selected.Entry.RevisionId);
            _empty.Visibility = _vm.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _syncing = false; }
        BuildDetail();
    }

    /// <summary>One feed line: what happened, who, when, a text preview.</summary>
    private static ListViewItem Row(RevisionItem i)
    {
        var sig = i.Signature switch { SignatureStatus.Valid => "", SignatureStatus.Invalid => "", _ => "" };
        var stack = new StackPanel
        {
            Spacing = 3, Children =
            {
                DbUi.Row(6, DbUi.Text(i.ActionText, 13, bold: true), DbUi.Text(i.AuthorText, 12, DbUi.Secondary, trim: false)),
                DbUi.Text(i.TimeText, 12, DbUi.Secondary, trim: false),
            },
        };
        if (i.Preview.Length > 0) stack.Children.Add(DbUi.Text(i.Preview, 12, DbUi.Secondary));
        var line = new Grid { ColumnSpacing = 6 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.Children.Add(stack);
        if (sig.Length > 0)
        {
            var g = DbUi.Glyph(sig, 12);
            g.Foreground = i.Signature == SignatureStatus.Valid ? AdaptiveGreen() : AdaptiveRed();
            ToolTipService.SetToolTip(g, i.SignatureText);
            SetColumn(g, 1);
            line.Children.Add(g);
        }
        var item = new ListViewItem
        {
            Content = line, Tag = i, Margin = new Thickness(0, 3, 0, 3),
            CornerRadius = Toolbar.Radius, Padding = new Thickness(12, 8, 12, 8),
            Background = DbUi.Card, BorderBrush = DbUi.CardStroke, BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(item, $"{i.ActionText}, {i.AuthorText}, {i.TimeText}");
        return item;
    }

    private void BuildDetail()
    {
        _detail.Children.Clear();
        if (_vm.Selected is not { } sel)
        {
            _detail.Children.Add(DbUi.Text(L.T("his.selectEntry"), 12, DbUi.Tertiary, trim: false));
            return;
        }
        var e = sel.Entry;
        var red = AdaptiveRed();
        var green = AdaptiveGreen();
        _detail.Children.Add(DbUi.Text($"{sel.ActionText} · {sel.AuthorText}", 13, bold: true, trim: false));
        _detail.Children.Add(DbUi.Text($"{sel.TimeText} · {sel.SignatureText}", 12, sel.Signature == SignatureStatus.Invalid ? red : DbUi.Secondary, trim: false));

        // the diff: removed words red and struck through, added words green and underlined
        var diff = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetAutomationId(diff, "HistoryDiff");
        foreach (var seg in _vm.Diff)
        {
            var run = new Run { Text = seg.Text };
            if (seg.Kind == DiffKind.Delete) { run.Foreground = red; run.TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough; }
            else if (seg.Kind == DiffKind.Insert) { run.Foreground = green; run.TextDecorations = Windows.UI.Text.TextDecorations.Underline; }
            diff.Inlines.Add(run);
        }
        _detail.Children.Add(new Border
        {
            Padding = new Thickness(10), CornerRadius = new CornerRadius(6), Background = DbUi.Card, BorderBrush = DbUi.CardStroke,
            BorderThickness = new Thickness(1), Child = diff,
        });

        var buttons = new StackPanel { Spacing = 6 };
        if (_vm.CanRestoreBlock)
            buttons.Children.Add(DbUi.Button(L.T("his.restoreBlock"), (_, _) => _vm.RestoreSelectedBlock(), id: "RestoreBlockButton", subtle: false));
        buttons.Children.Add(DbUi.Button(L.T("his.restorePage"), async (_, _) =>
        {
            try { await _vm.RestorePageAsync(); }
            catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Restore page from history failed", ex); }
        }, id: "RestorePageButton", subtle: false));
        foreach (var b in buttons.Children.OfType<Button>()) b.HorizontalAlignment = HorizontalAlignment.Left;
        _detail.Children.Add(buttons);
        if (_vm.Notice is not null) _detail.Children.Add(DbUi.Text(_vm.Notice, 12, DbUi.Secondary, trim: false));
    }
}

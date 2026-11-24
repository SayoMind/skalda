using Kerno.ViewModels;
using Kerno.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Kerno.UI.WinUI.Views;

/// <summary>One open page: cover, icon, title, page options and (until Stage 4) a read-only content preview.</summary>
public sealed partial class PageView : UserControl
{
    public static readonly DependencyProperty TabProperty = DependencyProperty.Register(
        nameof(Tab), typeof(PageTabViewModel), typeof(PageView), new PropertyMetadata(null, (d, _) => ((PageView)d).OnTabChanged()));

    public PageView()
    {
        InitializeComponent();
        EmojiGrid.ItemsSource = PageTabViewModel.Emojis;
        Loaded += (_, _) => FocusTitleIfNew();
    }

    public PageTabViewModel? Tab
    {
        get => (PageTabViewModel?)GetValue(TabProperty);
        set => SetValue(TabProperty, value);
    }

    private PageTabViewModel? _subscribed;

    private void OnTabChanged()
    {
        if (_subscribed is not null)
        {
            _subscribed.RowProperties.CollectionChanged -= RowProperties_CollectionChanged;
            _subscribed.PropertyChanged -= Tab_PropertyChanged;
            _subscribed.Comments.Reloaded -= Comments_Reloaded;
        }
        _subscribed = Tab;
        if (Tab is not null)
        {
            Tab.RowProperties.CollectionChanged += RowProperties_CollectionChanged;
            Tab.PropertyChanged += Tab_PropertyChanged;
            Tab.Comments.Reloaded += Comments_Reloaded;
        }
        Bindings.Update();
        BuildSidePanel();
        UpdateCommentCount();
        BuildRowProperties();
        FocusTitleIfNew();
    }

    private void Tab_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PageTabViewModel.SidePanel)) BuildSidePanel();
    }

    private void Comments_Reloaded(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(UpdateCommentCount);

    private void UpdateCommentCount() => CommentCountText.Text = Tab is { Comments.OpenCount: > 0 } t ? t.Comments.OpenCount.ToString() : "";

    /// <summary>Shows the comments or history panel to the right of the page (or hides it).</summary>
    private void BuildSidePanel()
    {
        SidePanelHost.Child = Tab switch
        {
            { IsCommentsOpen: true } t => new CommentsPanel(t),
            { IsHistoryOpen: true } t => new HistoryPanel(t),
            _ => null,
        };
        SidePanelHost.Visibility = SidePanelHost.Child is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool _rowRebuildQueued;

    private void RowProperties_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_rowRebuildQueued) return;
        _rowRebuildQueued = true;
        DispatcherQueue.TryEnqueue(() => { _rowRebuildQueued = false; BuildRowProperties(); });
    }

    /// <summary>Name + editable value for every property of a database row page.</summary>
    private void BuildRowProperties()
    {
        RowPropertiesPanel.Children.Clear();
        if (Tab is not { IsRow: true } tab) return;
        foreach (var cell in tab.RowProperties)
        {
            var row = new Grid { ColumnSpacing = 8, MinHeight = 34 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var label = Database.DbUi.Row(8, Database.DbUi.Glyph(Kerno.ViewModels.Databases.DisplayFormat.TypeGlyph(cell.Type)), Database.DbUi.Text(cell.Property.Name, 14, Database.DbUi.Secondary));
            label.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);
            var value = new Database.CellView(cell, tab.CellEditor, tab.Dialogs, tab.Locked);
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            RowPropertiesPanel.Children.Add(row);
        }
        if (!tab.Locked)
            RowPropertiesPanel.Children.Add(Database.DbUi.Button(Database.DbUi.Row(6, Database.DbUi.Glyph("E710"), Database.DbUi.Text(L.T("page.addProperty"), 13, Database.DbUi.Secondary)),
                (_, _) => tab.AddRowPropertyCommand.Execute(null), L.T("page.addProperty"), "AddRowPropertyButton"));
    }

    /// <summary>A brand-new page starts with the cursor in its title.</summary>
    private void FocusTitleIfNew()
    {
        if (Tab is { Title.Length: 0, Locked: false } && IsLoaded)
            DispatcherQueue.TryEnqueue(() => TitleBox.Focus(FocusState.Programmatic));
    }

    private void TitleBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (Tab is not null) Tab.IsEditingTitle = true;
    }

    private void TitleBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (Tab is null) return;
        Tab.IsEditingTitle = false;
        Tab.CommitTitle();
    }

    private void TitleBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || Tab is null) return;
        e.Handled = true;
        Tab.IsEditingTitle = false;
        Tab.TitleEnter(); // commits and moves the caret into the first block
    }

    private void Breadcrumb_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) Tab?.OpenBreadcrumbCommand.Execute(id);
    }

    private void Emoji_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is string emoji) Tab?.SetIconCommand.Execute(emoji);
        IconFlyout.Hide();
    }

    private void IconAction_Click(object sender, RoutedEventArgs e) => IconFlyout.Hide();
}

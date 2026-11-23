using Kerno.ViewModels;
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

    private void OnTabChanged()
    {
        Bindings.Update();
        FocusTitleIfNew();
    }

    /// <summary>A brand-new page starts with the cursor in its title.</summary>
    private void FocusTitleIfNew()
    {
        if (Tab is { Title.Length: 0, Locked: false } && IsLoaded)
            DispatcherQueue.TryEnqueue(() => TitleBox.Focus(FocusState.Programmatic));
    }

    public Visibility PlaceholderVisibility(bool isEmpty, bool isDatabase) =>
        isEmpty || isDatabase ? Visibility.Visible : Visibility.Collapsed;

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
        Tab.CommitTitle();
        Scroller.Focus(FocusState.Programmatic);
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

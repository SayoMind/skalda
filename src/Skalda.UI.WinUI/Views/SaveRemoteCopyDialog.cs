using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Skalda.Core.Localization;
using Skalda.Core.P2P;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Dialog for saving a remote (network-shared) page or subtree as an autonomous offline copy
/// in the user's local workspace ("Сохранить копию к себе"), conforming to DESIGN_SYSTEM.md.
/// </summary>
public sealed class SaveRemoteCopyDialog : ContentDialog
{
    public string? CreatedPageId { get; private set; }

    public SaveRemoteCopyDialog(
        MainViewModel main,
        string sectionPageId,
        string targetPageId,
        XamlRoot xamlRoot,
        ElementTheme theme)
    {
        XamlRoot = xamlRoot;
        RequestedTheme = theme;
        Title = L.T("p2p.saveCopyTitle");
        CloseButtonText = L.T("common.cancel");
        PrimaryButtonText = L.T("p2p.saveCopyAction");
        DefaultButton = ContentDialogButton.Primary;

        var dark = theme == ElementTheme.Dark;
        var root = new StackPanel { Spacing = 12, MinWidth = 400 };

        var scopeBox = new ComboBox
        {
            Header = L.T("p2p.saveCopyScope"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        scopeBox.Items.Add(new ComboBoxItem { Content = L.T("p2p.saveCopyPageOnly"), Tag = false });
        scopeBox.Items.Add(new ComboBoxItem { Content = L.T("p2p.saveCopyWholeBranch"), Tag = true });
        scopeBox.SelectedIndex = 1;

        var destBox = new ComboBox
        {
            Header = L.T("p2p.saveCopyDest"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        destBox.Items.Add(new ComboBoxItem { Content = L.T("p2p.saveCopyRoot"), Tag = null });
        foreach (var entry in main.Workspace.Blocks.GetPageTree().Where(e => e.ParentPageId is null))
        {
            var label = string.IsNullOrWhiteSpace(entry.Title) ? L.T("common.untitled") : entry.Title;
            destBox.Items.Add(new ComboBoxItem { Content = label, Tag = entry.Id });
        }
        destBox.SelectedIndex = 0;

        var progress = new ProgressBar
        {
            IsIndeterminate = true,
            Visibility = Visibility.Collapsed
        };

        var errorText = new TextBlock
        {
            Foreground = ThemeResolver.Brush("SystemFillColorCriticalBrush", dark),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };

        root.Children.Add(scopeBox);
        root.Children.Add(destBox);
        root.Children.Add(progress);
        root.Children.Add(errorText);
        Content = root;

        PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            args.Cancel = true;
            IsPrimaryButtonEnabled = false;
            progress.Visibility = Visibility.Visible;
            errorText.Visibility = Visibility.Collapsed;

            try
            {
                var includeSub = (scopeBox.SelectedItem as ComboBoxItem)?.Tag is true;
                var parentId = (destBox.SelectedItem as ComboBoxItem)?.Tag as string;

                var result = await Task.Run(() => P2PForkService.SaveLocalForkAsync(
                    main.Workspace,
                    main.P2P.Coordinator,
                    sectionPageId,
                    targetPageId,
                    includeSub,
                    parentId)).ConfigureAwait(false);

                CreatedPageId = result.NewRootPageId;
                DispatcherQueue.TryEnqueue(() =>
                {
                    args.Cancel = false;
                    deferral.Complete();
                    Hide();
                    main.OpenPage(result.NewRootPageId);
                    main.ShowInfo(L.T("p2p.saveCopySuccess", result.PageCount));
                });
            }
            catch (Exception ex)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    progress.Visibility = Visibility.Collapsed;
                    errorText.Text = ex.Message;
                    errorText.Visibility = Visibility.Visible;
                    IsPrimaryButtonEnabled = true;
                    deferral.Complete();
                });
            }
        };
    }
}

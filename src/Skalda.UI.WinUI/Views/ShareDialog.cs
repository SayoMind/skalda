using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Skalda.Core.Localization;
using Skalda.Core.P2P;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels.Collaboration;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Section-level LAN sharing & access control dialog conforming to DESIGN_SYSTEM.md
/// (theme-resolved brushes, 4/8/12 DIP spacing, 32 DIP controls, inline validation).
/// </summary>
public sealed class ShareDialog : ContentDialog
{
    public bool SignInClicked { get; private set; }

    public ShareDialog(P2PViewModel p2p, string sectionPageId, string sectionTitle, XamlRoot xamlRoot, ElementTheme theme)
    {
        XamlRoot = xamlRoot;
        RequestedTheme = theme;
        Title = L.T("p2p.shareTitle", sectionTitle);
        CloseButtonText = L.T("common.close");
        DefaultButton = ContentDialogButton.Close;

        BuildContent(p2p, sectionPageId, sectionTitle, theme);
        System.ComponentModel.PropertyChangedEventHandler onP2PChanged = (_, e) =>
        {
            if (e.PropertyName is nameof(P2PViewModel.IsAuthenticated) or nameof(P2PViewModel.IsAnonymousBlocked))
                DispatcherQueue.TryEnqueue(() => BuildContent(p2p, sectionPageId, sectionTitle, theme));
        };
        p2p.PropertyChanged += onP2PChanged;
        Closed += (_, _) => p2p.PropertyChanged -= onP2PChanged;
    }

    private void BuildContent(P2PViewModel p2p, string sectionPageId, string sectionTitle, ElementTheme theme)
    {
        var dark = theme == ElementTheme.Dark;
        var root = new StackPanel { Spacing = 12, MinWidth = 420 };

        if (p2p.IsAnonymousBlocked)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                Background = ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark),
                BorderBrush = ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark),
                BorderThickness = new Thickness(1)
            };
            var stack = new StackPanel { Spacing = 8 };
            stack.Children.Add(new TextBlock { Text = L.T("p2p.anonBlockedTitle"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            stack.Children.Add(new TextBlock { Text = L.T("p2p.anonBlockedDesc"), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
            var signInBtn = new Button { Content = L.T("p2p.signInAction"), Height = 32 };
            signInBtn.Click += (_, _) =>
            {
                SignInClicked = true;
                Hide();
                p2p.OpenAccountSwitcherCommand.Execute(null);
            };
            stack.Children.Add(signInBtn);
            card.Child = stack;
            root.Children.Add(card);
            Content = root;
            return;
        }

        p2p.RefreshFirewallStatus();
        if (p2p.FirewallActionNeeded && !p2p.FirewallPromptDismissed)
        {
            var fwBanner = new InfoBar
            {
                IsOpen = true,
                Severity = InfoBarSeverity.Warning,
                Title = L.T("p2p.fw.bannerTitle"),
                Message = p2p.FirewallStatusText,
                IsClosable = false
            };
            var fwActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var allowBtn = new Button { Content = L.T("p2p.fw.allowButton"), Height = 32 };
            allowBtn.Click += async (_, _) =>
            {
                allowBtn.IsEnabled = false;
                await p2p.AllowFirewallAccessCommand.ExecuteAsync(null);
                fwBanner.IsOpen = p2p.FirewallActionNeeded;
                allowBtn.IsEnabled = true;
            };
            var dismissBtn = new Button { Content = L.T("p2p.fw.dontAsk"), Height = 32 };
            dismissBtn.Click += (_, _) =>
            {
                p2p.DismissFirewallPromptCommand.Execute(null);
                fwBanner.IsOpen = false;
            };
            fwActions.Children.Add(allowBtn);
            fwActions.Children.Add(dismissBtn);
            fwBanner.Content = fwActions;
            root.Children.Add(fwBanner);
        }

        var modeBox = new ComboBox { Header = L.T("p2p.admissionMode"), HorizontalAlignment = HorizontalAlignment.Stretch };
        modeBox.Items.Add(new ComboBoxItem { Content = L.T("p2p.admissionManual"), Tag = ShareAdmissionMode.ManualApproval });
        modeBox.Items.Add(new ComboBoxItem { Content = L.T("p2p.admissionAd"), Tag = ShareAdmissionMode.AdDomainOrGroup });
        modeBox.SelectedIndex = 0;

        var accessBox = new ComboBox { Header = L.T("p2p.defaultAccess"), HorizontalAlignment = HorizontalAlignment.Stretch };
        accessBox.Items.Add(new ComboBoxItem { Content = L.T("p2p.access.readOnly"), Tag = ShareAccessLevel.ReadOnly });
        accessBox.Items.Add(new ComboBoxItem { Content = L.T("p2p.access.edit"), Tag = ShareAccessLevel.Edit });
        accessBox.SelectedIndex = 0;

        var domainBox = new TextBox { Header = L.T("p2p.allowedDomain"), PlaceholderText = "CORP", Visibility = Visibility.Collapsed };
        var groupBox = new TextBox { Header = L.T("p2p.allowedGroup"), PlaceholderText = "Domain Users", Visibility = Visibility.Collapsed };

        modeBox.SelectionChanged += (_, _) =>
        {
            var isAd = (modeBox.SelectedItem as ComboBoxItem)?.Tag is ShareAdmissionMode.AdDomainOrGroup;
            domainBox.Visibility = isAd ? Visibility.Visible : Visibility.Collapsed;
            groupBox.Visibility = isAd ? Visibility.Visible : Visibility.Collapsed;
        };

        var errorText = new TextBlock
        {
            Foreground = ThemeResolver.Brush("SystemFillColorCriticalBrush", dark),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };

        var actionsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var shareBtn = new Button { Content = L.T("p2p.publishSection"), Height = 32 };
        shareBtn.Click += (_, _) =>
        {
            var mode = (modeBox.SelectedItem as ComboBoxItem)?.Tag is ShareAdmissionMode m ? m : ShareAdmissionMode.ManualApproval;
            var access = (accessBox.SelectedItem as ComboBoxItem)?.Tag is ShareAccessLevel a ? a : ShareAccessLevel.ReadOnly;
            if (mode == ShareAdmissionMode.AdDomainOrGroup &&
                string.IsNullOrWhiteSpace(domainBox.Text) &&
                string.IsNullOrWhiteSpace(groupBox.Text))
            {
                errorText.Text = L.T("p2p.err.adTargetRequired");
                errorText.Visibility = Visibility.Visible;
                return;
            }
            errorText.Visibility = Visibility.Collapsed;
            p2p.ShareSection(sectionPageId, sectionTitle, mode, access, domainBox.Text.Trim(), groupBox.Text.Trim());
            BuildContent(p2p, sectionPageId, sectionTitle, theme);
        };
        var nearbyBtn = new Button { Content = L.T("p2p.shareNearby"), Height = 32 };
        nearbyBtn.Click += (_, _) =>
        {
            Hide();
            p2p.RequestShareNearby(sectionPageId, sectionTitle);
        };
        actionsRow.Children.Add(shareBtn);
        actionsRow.Children.Add(nearbyBtn);

        root.Children.Add(modeBox);
        root.Children.Add(accessBox);
        root.Children.Add(domainBox);
        root.Children.Add(groupBox);
        root.Children.Add(errorText);
        root.Children.Add(actionsRow);

        if (p2p.HostRunning)
        {
            var qrPayload = p2p.BuildQrPayload(sectionPageId, sectionTitle);
            var qrCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                Background = ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark),
                BorderBrush = ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark),
                BorderThickness = new Thickness(1)
            };
            var qrGrid = new Grid { ColumnSpacing = 12 };
            qrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            qrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var qrVisual = QrCodeView.Create(qrPayload, 132);
            qrGrid.Children.Add(qrVisual);

            var infoStack = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            infoStack.Children.Add(new TextBlock { Text = L.T("p2p.qrTitle"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            infoStack.Children.Add(new TextBlock { Text = p2p.LocalEndpointsSummary, TextWrapping = TextWrapping.Wrap, Opacity = 0.85, FontSize = 12 });
            var copyQrBtn = new Button { Content = L.T("p2p.copyQrLink"), Height = 32 };
            copyQrBtn.Click += (_, _) => p2p.CopyQrLink(qrPayload);
            infoStack.Children.Add(copyQrBtn);
            Grid.SetColumn(infoStack, 1);
            qrGrid.Children.Add(infoStack);
            qrCard.Child = qrGrid;
            root.Children.Add(qrCard);
        }

        Content = root;
    }
}

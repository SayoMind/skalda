using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Skalda.Core.Localization;
using Skalda.Core.P2P;
using Skalda.Core.Theming;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels.Collaboration;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Section-level LAN sharing &amp; access control dialog conforming to DESIGN_SYSTEM.md
/// (AdaptiveContrastEngine >= 4.5:1 text, theme-resolved brushes, 4/8/12 DIP spacing, 32 DIP controls, inline validation).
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

        BuildContent(p2p, sectionPageId, sectionTitle, EffectiveDark(theme));
        System.ComponentModel.PropertyChangedEventHandler onP2PChanged = (_, e) =>
        {
            if (e.PropertyName is nameof(P2PViewModel.IsAuthenticated) or nameof(P2PViewModel.IsAnonymousBlocked) or nameof(P2PViewModel.HostRunning))
                DispatcherQueue.TryEnqueue(() => BuildContent(p2p, sectionPageId, sectionTitle, EffectiveDark(ActualTheme)));
        };
        p2p.PropertyChanged += onP2PChanged;
        ActualThemeChanged += (_, _) => BuildContent(p2p, sectionPageId, sectionTitle, EffectiveDark(ActualTheme));
        Closed += (_, _) => p2p.PropertyChanged -= onP2PChanged;
    }

    private static bool EffectiveDark(ElementTheme theme) =>
        theme == ElementTheme.Default ? ThemeResolver.IsDark : theme == ElementTheme.Dark;

    private void BuildContent(P2PViewModel p2p, string sectionPageId, string sectionTitle, bool dark)
    {
        var primaryBrush = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        var secondaryBrush = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        var surfaceRgb = dark ? new Rgb(40, 40, 40) : new Rgb(249, 249, 249);
        var criticalRgb = AdaptiveContrastEngine.AdaptAccentForContrast(new Rgb(220, 38, 38), surfaceRgb, Wcag.AaNormalText);
        var criticalBrush = ThemeResolver.ToBrush(criticalRgb);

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
            stack.Children.Add(new TextBlock
            {
                Text = L.T("p2p.anonBlockedTitle"),
                Foreground = primaryBrush,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            stack.Children.Add(new TextBlock
            {
                Text = L.T("p2p.anonBlockedDesc"),
                Foreground = secondaryBrush,
                TextWrapping = TextWrapping.Wrap
            });
            var signInBtn = Toolbar.Accent(new Button { Content = L.T("p2p.signInAction") });
            AutomationProperties.SetAutomationId(signInBtn, "ShareDialogSignInButton");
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
            var allowBtn = Toolbar.Accent(new Button { Content = L.T("p2p.fw.allowButton") });
            allowBtn.Click += async (_, _) =>
            {
                allowBtn.IsEnabled = false;
                await p2p.AllowFirewallAccessCommand.ExecuteAsync(null);
                fwBanner.IsOpen = p2p.FirewallActionNeeded;
                allowBtn.IsEnabled = true;
            };
            var dismissBtn = Toolbar.Subtle(new Button { Content = L.T("p2p.fw.dontAsk") });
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

        var existingPolicy = p2p.SharedSections.FirstOrDefault(s => s.SectionPageId == sectionPageId);

        var modeBox = new ComboBox { Header = L.T("p2p.admissionMode"), HorizontalAlignment = HorizontalAlignment.Stretch, Foreground = primaryBrush };
        modeBox.Items.Add(new ComboBoxItem { Content = L.T("p2p.admissionManual"), Tag = ShareAdmissionMode.ManualApproval });
        modeBox.Items.Add(new ComboBoxItem { Content = L.T("p2p.admissionAd"), Tag = ShareAdmissionMode.AdDomainOrGroup });
        modeBox.SelectedIndex = existingPolicy?.AdmissionMode == ShareAdmissionMode.AdDomainOrGroup ? 1 : 0;

        var accessBox = new ComboBox { Header = L.T("p2p.defaultAccess"), HorizontalAlignment = HorizontalAlignment.Stretch, Foreground = primaryBrush };
        accessBox.Items.Add(new ComboBoxItem { Content = L.T("p2p.access.readOnly"), Tag = ShareAccessLevel.ReadOnly });
        accessBox.Items.Add(new ComboBoxItem { Content = L.T("p2p.access.edit"), Tag = ShareAccessLevel.Edit });
        accessBox.SelectedIndex = existingPolicy?.DefaultAccess == ShareAccessLevel.Edit ? 1 : 0;

        var showAdBoxes = existingPolicy?.AdmissionMode == ShareAdmissionMode.AdDomainOrGroup;
        var domainBox = new TextBox
        {
            Header = L.T("p2p.allowedDomain"),
            PlaceholderText = L.T("p2p.allowedDomainPlaceholder"),
            Text = existingPolicy?.AllowedDomain ?? "",
            Foreground = primaryBrush,
            Visibility = showAdBoxes ? Visibility.Visible : Visibility.Collapsed
        };
        var groupBox = new TextBox
        {
            Header = L.T("p2p.allowedGroup"),
            PlaceholderText = L.T("p2p.allowedGroupPlaceholder"),
            Text = existingPolicy?.AllowedGroup ?? "",
            Foreground = primaryBrush,
            Visibility = showAdBoxes ? Visibility.Visible : Visibility.Collapsed
        };

        modeBox.SelectionChanged += (_, _) =>
        {
            var isAd = (modeBox.SelectedItem as ComboBoxItem)?.Tag is ShareAdmissionMode.AdDomainOrGroup;
            domainBox.Visibility = isAd ? Visibility.Visible : Visibility.Collapsed;
            groupBox.Visibility = isAd ? Visibility.Visible : Visibility.Collapsed;
        };

        var errorText = new TextBlock
        {
            Foreground = criticalBrush,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };

        var actionsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var shareBtn = Toolbar.Accent(new Button { Content = L.T("p2p.publishSection") });
        AutomationProperties.SetAutomationId(shareBtn, "ShareDialogPublishButton");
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
            BuildContent(p2p, sectionPageId, sectionTitle, dark);
        };
        var nearbyBtn = Toolbar.Subtle(new Button { Content = L.T("p2p.shareNearby") });
        AutomationProperties.SetAutomationId(nearbyBtn, "ShareDialogNearbyButton");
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

        if (p2p.HostRunning && p2p.IsSectionShared(sectionPageId))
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
            var qrVisual = QrCodeView.Create(qrPayload, 136);
            qrGrid.Children.Add(qrVisual);

            var infoStack = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            infoStack.Children.Add(new TextBlock
            {
                Text = L.T("p2p.qrTitle"),
                Foreground = primaryBrush,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            infoStack.Children.Add(new TextBlock
            {
                Text = p2p.LocalEndpointsSummary,
                Foreground = secondaryBrush,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12
            });
            var copyQrBtn = Toolbar.Subtle(new Button { Content = L.T("p2p.copyQrLink") });
            AutomationProperties.SetAutomationId(copyQrBtn, "ShareDialogCopyQrButton");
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

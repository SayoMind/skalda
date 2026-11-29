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
    public ShareDialog(P2PViewModel p2p, string sectionPageId, string sectionTitle, XamlRoot xamlRoot, ElementTheme theme)
    {
        XamlRoot = xamlRoot;
        RequestedTheme = theme;
        Title = L.T("p2p.shareTitle", sectionTitle);
        CloseButtonText = L.T("common.close");
        DefaultButton = ContentDialogButton.Close;

        var root = new StackPanel { Spacing = 12, MinWidth = 420 };

        if (p2p.IsAnonymousBlocked)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
                BorderBrush = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Microsoft.UI.Xaml.Media.Brush,
                BorderThickness = new Thickness(1)
            };
            var stack = new StackPanel { Spacing = 8 };
            stack.Children.Add(new TextBlock { Text = L.T("p2p.anonBlockedTitle"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            stack.Children.Add(new TextBlock { Text = L.T("p2p.anonBlockedDesc"), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
            var signInBtn = new Button { Content = L.T("p2p.signInAction"), Height = 32 };
            signInBtn.Click += (_, _) =>
            {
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
            Foreground = Application.Current.Resources["SystemFillColorCriticalBrush"] as Microsoft.UI.Xaml.Media.Brush,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };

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
            Hide();
        };

        root.Children.Add(modeBox);
        root.Children.Add(accessBox);
        root.Children.Add(domainBox);
        root.Children.Add(groupBox);
        root.Children.Add(errorText);
        root.Children.Add(shareBtn);

        Content = root;
    }
}

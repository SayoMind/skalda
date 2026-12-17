using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Skalda.Core.Localization;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels;
using Skalda.ViewModels.Settings;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Quick-access flyout attached to <c>RailP2PButton</c> on <c>LeftActivityRail</c>:
/// shows live LAN node state, discovered nearby peers, active sessions, one-click sharing of the open page,
/// and direct jump to Settings → LAN Collaboration.
/// </summary>
internal static class RailP2PFlyout
{
    public static Flyout Create(MainViewModel main, Action<string, string> requestSharePage)
    {
        var flyout = new Flyout
        {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.RightEdgeAlignedTop,
        };
        var host = new Border { Width = 300, Padding = new Thickness(4) };
        flyout.Content = host;
        flyout.Opening += (_, _) =>
        {
            if (main.P2P.IsAuthenticated)
                main.P2P.EnsureAutoReady();
            else
                main.P2P.RefreshFirewallStatus();
            var dark = ThemeResolver.IsDark;
            host.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
            host.Child = BuildBody(main, flyout, requestSharePage, dark);
        };
        return flyout;
    }

    private static UIElement BuildBody(MainViewModel main, Flyout flyout, Action<string, string> requestSharePage, bool dark)
    {
        var p2p = main.P2P;
        var pri = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        var sec = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        var stroke = ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
        var cardBg = ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark);

        var root = new StackPanel { Spacing = 10 };

        // Header + live status dot
        var headerRow = new Grid { ColumnSpacing = 8 };
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var dot = new Ellipse
        {
            Width = 8,
            Height = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Fill = p2p.HasActiveCollaboration
                ? ThemeResolver.Brush("SystemFillColorSuccessBrush", dark)
                : sec,
        };
        headerRow.Children.Add(dot);
        var titleStack = new StackPanel { Spacing = 1 };
        titleStack.Children.Add(new TextBlock
        {
            Text = L.T("shell.p2p"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 14,
            Foreground = pri,
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = p2p.HostRunning && !string.IsNullOrWhiteSpace(p2p.LocalEndpointDisplay)
                ? $"{p2p.NodeStatusSummary} · {p2p.LocalEndpointDisplay}"
                : p2p.NodeStatusSummary,
            FontSize = 12,
            Foreground = sec,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetColumn(titleStack, 1);
        headerRow.Children.Add(titleStack);
        root.Children.Add(headerRow);

        // Discovered peers / active sessions summary
        var listCard = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 8),
            Background = cardBg,
            BorderBrush = stroke,
            BorderThickness = new Thickness(1),
        };
        var peersStack = new StackPanel { Spacing = 6 };
        // Incoming invitations (1-click Accept right from the rail flyout)
        if (p2p.IncomingInvites.Count > 0)
        {
            foreach (var inv in p2p.IncomingInvites.Take(2))
            {
                var invRow = new StackPanel { Spacing = 4 };
                invRow.Children.Add(new TextBlock
                {
                    Text = L.T("p2p.inviteCardTitle", inv.DisplayName, inv.SectionTitle),
                    FontSize = 12,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = pri,
                    TextWrapping = TextWrapping.Wrap,
                });
                var invBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                var acc = Toolbar.Accent(new Button { Content = L.T("p2p.accept") });
                acc.Click += async (_, _) => { flyout.Hide(); await p2p.AcceptShareInviteAsync(inv.InviteId); };
                var dec = Toolbar.Subtle(new Button { Content = L.T("p2p.decline") });
                dec.Click += (_, _) => { p2p.DeclineShareInvite(inv.InviteId); flyout.Hide(); };
                invBtns.Children.Add(acc);
                invBtns.Children.Add(dec);
                invRow.Children.Add(invBtns);
                peersStack.Children.Add(invRow);
            }
        }
        else if (p2p.ActiveSessions.Count > 0)
        {
            foreach (var sess in p2p.ActiveSessions.Take(4))
            {
                var row = new Grid { ColumnSpacing = 6 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new Ellipse
                {
                    Width = 7, Height = 7,
                    VerticalAlignment = VerticalAlignment.Center,
                    Fill = ThemeResolver.Brush("SystemFillColorSuccessBrush", dark),
                });
                var nameTb = new TextBlock
                {
                    Text = sess.DisplayName,
                    FontSize = 13,
                    Foreground = pri,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(nameTb, 1);
                row.Children.Add(nameTb);
                var accessTb = new TextBlock
                {
                    Text = sess.AccessLabel,
                    FontSize = 11,
                    Foreground = sec,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(accessTb, 2);
                row.Children.Add(accessTb);
                peersStack.Children.Add(row);
            }
        }
        else if (p2p.DiscoveredPeers.Count > 0)
        {
            foreach (var peer in p2p.DiscoveredPeers.Take(4))
            {
                var devLabel = string.IsNullOrWhiteSpace(peer.DeviceName)
                    ? peer.DisplayName
                    : $"{peer.DisplayName} ({peer.DeviceName})";
                var btn = Toolbar.Subtle(new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Content = new TextBlock
                    {
                        Text = devLabel,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Foreground = pri,
                    },
                });
                btn.Click += async (_, _) =>
                {
                    flyout.Hide();
                    if (peer.SharedSectionIds.Count > 0)
                        await p2p.ConnectToPeerSectionAsync(peer.Host, peer.Port, peer.SharedSectionIds[0]);
                    else if (main.SelectedTab is { IsRemote: false } tab)
                        requestSharePage(tab.PageId, tab.DisplayTitle);
                    else
                        await p2p.ConnectToPeerSectionAsync(peer.Host, peer.Port, "");
                };
                peersStack.Children.Add(btn);
            }
        }
        else
        {
            peersStack.Children.Add(new TextBlock
            {
                Text = p2p.IsAnonymousBlocked ? L.T("p2p.anonBlockedTitle") : L.T("shell.p2pNoPeers"),
                FontSize = 12,
                Foreground = sec,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        listCard.Child = peersStack;
        root.Children.Add(listCard);

        // Quick actions
        var actions = new StackPanel { Spacing = 4 };
        if (main.SelectedTab is { IsRemote: false } activeTab)
        {
            var shareBtn = Toolbar.Accent(new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = BuildActionContent("network", L.T("shell.p2pShareCurrent")),
            });
            AutomationProperties.SetAutomationId(shareBtn, "RailShareCurrentPageButton");
            shareBtn.Click += (_, _) =>
            {
                flyout.Hide();
                requestSharePage(activeTab.PageId, activeTab.DisplayTitle);
            };
            actions.Children.Add(shareBtn);
        }

        var settingsBtn = Toolbar.Subtle(new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Content = BuildActionContent("settings", L.T("shell.p2pOpenSettings")),
        });
        AutomationProperties.SetAutomationId(settingsBtn, "RailOpenP2PSettingsButton");
        settingsBtn.Click += (_, _) =>
        {
            flyout.Hide();
            main.Settings.Open(SettingsCategoryId.Collaboration);
        };
        actions.Children.Add(settingsBtn);
        root.Children.Add(actions);

        return root;
    }

    private static StackPanel BuildActionContent(string iconName, string label)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(Icons.Create(iconName));
        sp.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }
}

using System.Collections.Specialized;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Skalda.Core.Localization;
using Skalda.Core.P2P;
using Skalda.Core.Theming;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels.Collaboration;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Human-first 2-click LAN sharing &amp; nearby collaboration dialog ported from Skalda Android:
/// Auto-Ready node + mDNS, Firewall UAC 1-click, VPN hint, Step 1 (page + scope + Edit together / View only),
/// Step 2 (live nearby devices &amp; shared pages — 1 click to invite or join), QR code &amp; Windows Nearby Share,
/// and a collapsed-by-default IP fallback accordion (no mandatory Section Page ID).
/// Conforms to DESIGN_SYSTEM.md (AdaptiveContrastEngine, theme-resolved brushes, 4/8/12 DIP spacing, 32 DIP controls).
/// </summary>
public sealed class ShareDialog : ContentDialog
{
    private ShareAccessLevel _selectedAccess = ShareAccessLevel.Edit;
    private bool _shareEntireBranch = true;
    private bool _showQr;
    private string _statusMessage = "";
    private bool _statusIsError;

    public bool SignInClicked { get; private set; }

    public ShareDialog(P2PViewModel p2p, string sectionPageId, string sectionTitle, XamlRoot xamlRoot, ElementTheme theme)
    {
        XamlRoot = xamlRoot;
        RequestedTheme = theme;
        Title = L.T("p2p.shareTitle", sectionTitle);
        CloseButtonText = L.T("common.close");
        DefaultButton = ContentDialogButton.Close;

        var existing = p2p.Coordinator.GetSharedSections().FirstOrDefault(s => s.SectionPageId == sectionPageId);
        if (existing is not null)
        {
            _selectedAccess = existing.DefaultAccess;
            _shareEntireBranch = existing.IncludeSubpages;
        }

        // Auto-Ready: start P2P node & mDNS automatically when authenticated
        if (p2p.IsAuthenticated)
            p2p.EnsureAutoReady();

        BuildContent(p2p, sectionPageId, sectionTitle, EffectiveDark(theme));

        void Rebuild()
        {
            if (_closed) return;
            if (_ipBoxFocused)
            {
                _pendingRebuildAfterIpBlur = true;
                return;
            }
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed || _ipBoxFocused) return;
                BuildContent(p2p, sectionPageId, sectionTitle, EffectiveDark(ActualTheme));
            });
        }

        _rebuildDelegate = Rebuild;

        System.ComponentModel.PropertyChangedEventHandler onP2PChanged = (_, e) =>
        {
            if (e.PropertyName is nameof(P2PViewModel.IsAuthenticated)
                or nameof(P2PViewModel.IsAnonymousBlocked)
                or nameof(P2PViewModel.HostRunning)
                or nameof(P2PViewModel.IsVpnActive)
                or nameof(P2PViewModel.FirewallActionNeeded)
                or nameof(P2PViewModel.HasIncomingInvites)
                or nameof(P2PViewModel.HasPendingRequests))
                Rebuild();
        };
        NotifyCollectionChangedEventHandler onCollectionChanged = (_, _) => Rebuild();
        Action<ShareInviteDeclinedEvent> onInviteDeclined = evt =>
        {
            if (_closed) return;
            if (!string.IsNullOrEmpty(evt.SectionPageId) &&
                !string.Equals(evt.SectionPageId, sectionPageId, StringComparison.Ordinal))
                return;
            _statusIsError = true;
            _statusMessage = L.T("p2p.inviteDeclined", evt.Peer.DisplayName);
            Rebuild();
        };

        p2p.PropertyChanged += onP2PChanged;
        p2p.ShareInviteDeclined += onInviteDeclined;
        p2p.DiscoveredPeers.CollectionChanged += onCollectionChanged;
        p2p.IncomingInvites.CollectionChanged += onCollectionChanged;
        p2p.PendingRequests.CollectionChanged += onCollectionChanged;
        p2p.ActiveSessions.CollectionChanged += onCollectionChanged;
        ActualThemeChanged += (_, _) => { if (!_closed) BuildContent(p2p, sectionPageId, sectionTitle, EffectiveDark(ActualTheme)); };
        Closed += (_, _) =>
        {
            _closed = true;
            p2p.PropertyChanged -= onP2PChanged;
            p2p.ShareInviteDeclined -= onInviteDeclined;
            p2p.DiscoveredPeers.CollectionChanged -= onCollectionChanged;
            p2p.IncomingInvites.CollectionChanged -= onCollectionChanged;
            p2p.PendingRequests.CollectionChanged -= onCollectionChanged;
            p2p.ActiveSessions.CollectionChanged -= onCollectionChanged;
        };
    }

    private bool _closed;
    private bool _ipExpanded;
    private bool _ipBoxFocused;
    private bool _pendingRebuildAfterIpBlur;
    private Action? _rebuildDelegate;

    private static bool EffectiveDark(ElementTheme theme) => Helpers.ThemeResolver.IsEffectiveDark(theme);

    private void BuildContent(P2PViewModel p2p, string sectionPageId, string sectionTitle, bool dark)
    {
        var primaryBrush = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        var secondaryBrush = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        var cardBg = ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark);
        var cardStroke = ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
        var surfaceRgb = dark ? new Rgb(40, 40, 40) : new Rgb(249, 249, 249);
        var criticalBrush = ThemeResolver.ToBrush(AdaptiveContrastEngine.AdaptAccentForContrast(new Rgb(220, 38, 38), surfaceRgb, Wcag.AaNormalText));
        var successBrush = ThemeResolver.ToBrush(AdaptiveContrastEngine.AdaptAccentForContrast(new Rgb(22, 163, 74), surfaceRgb, Wcag.AaNormalText));

        var root = new StackPanel { Spacing = 12, MinWidth = 440, MaxWidth = 520 };

        // 0. Anonymous profile guard
        if (p2p.IsAnonymousBlocked)
        {
            var card = MakeCard(cardBg, cardStroke);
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

        // 1. Firewall UAC banner (1 click if rule is missing)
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
            var fwActions = new StackPanel { Orientation = Orientation.Vertical, Spacing = 6, Margin = new Thickness(0, 0, 0, 12) };
            var allowBtn = Toolbar.Accent(new Button
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Content = MakeTrimmedLabel(L.T("p2p.fw.allowButton"))
            });
            allowBtn.Click += async (_, _) =>
            {
                allowBtn.IsEnabled = false;
                await p2p.AllowFirewallAccessCommand.ExecuteAsync(null);
                fwBanner.IsOpen = p2p.FirewallActionNeeded;
                allowBtn.IsEnabled = true;
            };
            var dismissBtn = Toolbar.Subtle(new Button
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Content = MakeTrimmedLabel(L.T("p2p.fw.dontAsk"))
            });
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

        // 2. Human-friendly VPN hint when an active VPN tunnel is detected
        if (p2p.IsVpnActive)
        {
            root.Children.Add(new InfoBar
            {
                IsOpen = true,
                Severity = InfoBarSeverity.Informational,
                Title = L.T("p2p.vpnHintTitle"),
                Message = L.T("p2p.vpnHintDesc"),
                IsClosable = false
            });
        }

        // 3. Incoming Share Invitations (1-click Accept / Decline)
        foreach (var inv in p2p.IncomingInvites)
        {
            var invCard = MakeCard(cardBg, cardStroke);
            var invStack = new StackPanel { Spacing = 8 };
            invStack.Children.Add(new TextBlock
            {
                Text = inv.CardHeadline,
                Foreground = primaryBrush,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            invStack.Children.Add(new TextBlock { Text = inv.AccessLabel, Foreground = secondaryBrush, FontSize = 12 });
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var accept = Toolbar.Accent(new Button { Content = L.T("p2p.accept") });
            accept.Click += async (_, _) =>
            {
                accept.IsEnabled = false;
                await p2p.AcceptShareInviteAsync(inv.InviteId);
                Hide();
            };
            var decline = Toolbar.Subtle(new Button { Content = L.T("p2p.decline") });
            decline.Click += (_, _) => p2p.DeclineShareInvite(inv.InviteId);
            btns.Children.Add(accept);
            btns.Children.Add(decline);
            invStack.Children.Add(btns);
            invCard.Child = invStack;
            root.Children.Add(invCard);
        }

        // 4. Pending Access Requests
        foreach (var req in p2p.PendingRequests)
        {
            var reqCard = MakeCard(cardBg, cardStroke);
            var reqStack = new StackPanel { Spacing = 8 };
            reqStack.Children.Add(new TextBlock
            {
                Text = L.T("p2p.requestCardTitle", req.DisplayName, req.SectionTitle),
                Foreground = primaryBrush,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var allowEdit = Toolbar.Accent(new Button { Content = L.T("p2p.modeEditTogether"), Command = req.AllowEditCommand });
            var allowRo = Toolbar.Subtle(new Button { Content = L.T("p2p.modeReadOnly"), Command = req.AllowReadOnlyCommand });
            var decline = Toolbar.Subtle(new Button { Content = L.T("p2p.decline"), Command = req.DeclineCommand });
            btns.Children.Add(allowEdit);
            btns.Children.Add(allowRo);
            btns.Children.Add(decline);
            reqStack.Children.Add(btns);
            reqCard.Child = reqStack;
            root.Children.Add(reqCard);
        }

        // STEP 1: What to share (Current page + Page/Branch scope + Edit together / Read only pills)
        root.Children.Add(new TextBlock
        {
            Text = L.T("p2p.step1What"),
            Foreground = secondaryBrush,
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        var whatCard = MakeCard(cardBg, cardStroke);
        var whatStack = new StackPanel { Spacing = 8 };
        whatStack.Children.Add(new TextBlock
        {
            Text = sectionTitle,
            Foreground = primaryBrush,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 14,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        // Scope pills: Only this page / Entire branch
        var scopeGrid = new Grid { ColumnSpacing = 8 };
        scopeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        scopeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var pageOnlyBtn = MakePillButton(L.T("p2p.scopePage"), !_shareEntireBranch, () =>
        {
            _shareEntireBranch = false;
            if (p2p.IsSectionShared(sectionPageId))
                p2p.ShareSection(sectionPageId, sectionTitle, ShareAdmissionMode.ManualApproval, _selectedAccess, null, null, includeSubpages: false);
            BuildContent(p2p, sectionPageId, sectionTitle, dark);
        });
        var branchBtn = MakePillButton(L.T("p2p.scopeBranch"), _shareEntireBranch, () =>
        {
            _shareEntireBranch = true;
            if (p2p.IsSectionShared(sectionPageId))
                p2p.ShareSection(sectionPageId, sectionTitle, ShareAdmissionMode.ManualApproval, _selectedAccess, null, null, includeSubpages: true);
            BuildContent(p2p, sectionPageId, sectionTitle, dark);
        });
        Grid.SetColumn(pageOnlyBtn, 0);
        Grid.SetColumn(branchBtn, 1);
        scopeGrid.Children.Add(pageOnlyBtn);
        scopeGrid.Children.Add(branchBtn);
        whatStack.Children.Add(scopeGrid);

        // Mode pills: Edit together / View only
        var modeGrid = new Grid { ColumnSpacing = 8 };
        modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var editPill = MakePillButton(L.T("p2p.modeEditTogether"), _selectedAccess == ShareAccessLevel.Edit, () =>
        {
            _selectedAccess = ShareAccessLevel.Edit;
            if (p2p.IsSectionShared(sectionPageId))
                p2p.ShareSection(sectionPageId, sectionTitle, ShareAdmissionMode.ManualApproval, _selectedAccess, null, null, includeSubpages: _shareEntireBranch);
            BuildContent(p2p, sectionPageId, sectionTitle, dark);
        });
        AutomationProperties.SetAutomationId(editPill, "ShareDialogEditPill");
        var readOnlyPill = MakePillButton(L.T("p2p.modeReadOnly"), _selectedAccess == ShareAccessLevel.ReadOnly, () =>
        {
            _selectedAccess = ShareAccessLevel.ReadOnly;
            if (p2p.IsSectionShared(sectionPageId))
                p2p.ShareSection(sectionPageId, sectionTitle, ShareAdmissionMode.ManualApproval, _selectedAccess, null, null, includeSubpages: _shareEntireBranch);
            BuildContent(p2p, sectionPageId, sectionTitle, dark);
        });
        AutomationProperties.SetAutomationId(readOnlyPill, "ShareDialogReadOnlyPill");
        Grid.SetColumn(editPill, 0);
        Grid.SetColumn(readOnlyPill, 1);
        modeGrid.Children.Add(editPill);
        modeGrid.Children.Add(readOnlyPill);
        whatStack.Children.Add(modeGrid);

        whatCard.Child = whatStack;
        root.Children.Add(whatCard);

        // STEP 2: Who (Nearby devices on Wi-Fi/LAN — 1 click to send invite, plus clickable shared pages from peers)
        root.Children.Add(new TextBlock
        {
            Text = L.T("p2p.step2Who"),
            Foreground = secondaryBrush,
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        var peersCard = MakeCard(cardBg, cardStroke);
        var peersStack = new StackPanel { Spacing = 6 };
        if (p2p.DiscoveredPeers.Count == 0)
        {
            peersStack.Children.Add(new TextBlock
            {
                Text = L.T("p2p.searchingNearby"),
                Foreground = secondaryBrush,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });
        }
        else
        {
            foreach (var peer in p2p.DiscoveredPeers)
            {
                var deviceSubtitle = string.IsNullOrWhiteSpace(peer.DeviceName)
                    ? peer.Host
                    : $"{peer.DeviceName} · {peer.Host}";
                var inviteRow = new Grid { ColumnSpacing = 8 };
                inviteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                inviteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                inviteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                inviteRow.Children.Add(new Ellipse
                {
                    Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center,
                    Fill = ThemeResolver.Brush("SystemFillColorSuccessBrush", dark)
                });
                var labelStack = new StackPanel { Spacing = 1 };
                labelStack.Children.Add(new TextBlock
                {
                    Text = peer.DisplayName,
                    Foreground = primaryBrush,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                labelStack.Children.Add(new TextBlock
                {
                    Text = deviceSubtitle,
                    Foreground = secondaryBrush,
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                Grid.SetColumn(labelStack, 1);
                inviteRow.Children.Add(labelStack);

                var sendBtn = Toolbar.Accent(new Button { Content = L.T("p2p.sendInviteAction") });
                sendBtn.Click += async (_, _) =>
                {
                    sendBtn.IsEnabled = false;
                    var (ok, err) = await p2p.SendShareInviteToPeerAsync(peer, sectionPageId, sectionTitle, _selectedAccess, includeSubpages: _shareEntireBranch);
                    _statusIsError = !ok;
                    _statusMessage = ok ? L.T("p2p.inviteSent", peer.DisplayName) : (err ?? "");
                    BuildContent(p2p, sectionPageId, sectionTitle, dark);
                };
                Grid.SetColumn(sendBtn, 2);
                inviteRow.Children.Add(sendBtn);
                peersStack.Children.Add(inviteRow);

                // If this nearby peer is sharing pages, show 1-click Join buttons right below!
                if (peer.SharedSectionIds.Count > 0)
                {
                    var titles = peer.SharedSectionTitles ?? [];
                    for (var i = 0; i < peer.SharedSectionIds.Count; i++)
                    {
                        var secId = peer.SharedSectionIds[i];
                        var secTitle = i < titles.Count && !string.IsNullOrWhiteSpace(titles[i])
                            ? titles[i]
                            : L.T("p2p.sharedPageFallback", peer.DisplayName);
                        var joinBtn = Toolbar.Subtle(new Button
                        {
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            HorizontalContentAlignment = HorizontalAlignment.Left,
                            Margin = new Thickness(16, 0, 0, 0),
                            Content = L.T("p2p.joinSharedPage", secTitle)
                        });
                        joinBtn.Click += async (_, _) =>
                        {
                            joinBtn.IsEnabled = false;
                            var (ok, err) = await p2p.ConnectToPeerSectionAsync(peer.Host, peer.Port, secId);
                            if (ok) { Hide(); return; }
                            _statusIsError = true;
                            _statusMessage = err ?? "";
                            BuildContent(p2p, sectionPageId, sectionTitle, dark);
                        };
                        peersStack.Children.Add(joinBtn);
                    }
                }
            }
        }
        peersCard.Child = peersStack;
        root.Children.Add(peersCard);

        // Inline status feedback (sent invite / error)
        if (!string.IsNullOrWhiteSpace(_statusMessage))
        {
            root.Children.Add(new TextBlock
            {
                Text = _statusMessage,
                Foreground = _statusIsError ? criticalBrush : successBrush,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });
        }

        // Quick alternatives row: QR Code & Windows Nearby Share
        var altRow = new Grid { ColumnSpacing = 8 };
        altRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 108 });
        altRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var qrToggleBtn = Toolbar.Subtle(new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = MakeTrimmedLabel(L.T("p2p.qrButton"))
        });
        AutomationProperties.SetAutomationId(qrToggleBtn, "ShareDialogPublishButton");
        qrToggleBtn.Click += (_, _) =>
        {
            if (!p2p.IsSectionShared(sectionPageId))
                p2p.ShareSection(sectionPageId, sectionTitle, ShareAdmissionMode.ManualApproval, _selectedAccess, null, null, includeSubpages: _shareEntireBranch);
            _showQr = !_showQr;
            BuildContent(p2p, sectionPageId, sectionTitle, dark);
        };
        Grid.SetColumn(qrToggleBtn, 0);
        altRow.Children.Add(qrToggleBtn);

        var nearbyBtn = Toolbar.Subtle(new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = MakeTrimmedLabel(L.T("p2p.shareNearby"))
        });
        AutomationProperties.SetAutomationId(nearbyBtn, "ShareDialogNearbyButton");
        nearbyBtn.Click += (_, _) =>
        {
            Hide();
            p2p.RequestShareNearby(sectionPageId, sectionTitle);
        };
        Grid.SetColumn(nearbyBtn, 1);
        altRow.Children.Add(nearbyBtn);
        root.Children.Add(altRow);

        // Expandable QR card (auto-shared so scanning from Android phone connects immediately)
        if (_showQr && p2p.HostRunning)
        {
            var qrPayload = p2p.BuildQrPayload(sectionPageId, sectionTitle);
            var qrCard = MakeCard(cardBg, cardStroke);
            var qrGrid = new Grid { ColumnSpacing = 12 };
            qrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            qrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            qrGrid.Children.Add(QrCodeView.Create(qrPayload, 136));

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

        // Collapsed-by-default IP fallback accordion (preserves expansion state & text across mDNS updates)
        var ipExpander = new Expander
        {
            Header = L.T("p2p.connectByIpAccordion"),
            IsExpanded = _ipExpanded,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        ipExpander.Expanding += (_, _) => _ipExpanded = true;
        ipExpander.Collapsed += (_, _) => _ipExpanded = false;
        var ipStack = new StackPanel { Spacing = 8 };
        var ipBox = new TextBox
        {
            PlaceholderText = "192.168.1.42:47820",
            Text = p2p.DirectAddressInput,
            Foreground = primaryBrush
        };
        ipBox.TextChanged += (_, _) => p2p.DirectAddressInput = ipBox.Text;
        ipBox.GotFocus += (_, _) => _ipBoxFocused = true;
        ipBox.LostFocus += (_, _) =>
        {
            _ipBoxFocused = false;
            if (_pendingRebuildAfterIpBlur && !_closed)
            {
                _pendingRebuildAfterIpBlur = false;
                _rebuildDelegate?.Invoke();
            }
        };
        var ipError = new TextBlock
        {
            Foreground = criticalBrush,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        var connectIpBtn = Toolbar.Accent(new Button { Content = L.T("p2p.connectButton") });
        connectIpBtn.Click += async (_, _) =>
        {
            var raw = ipBox.Text.Trim();
            if (!raw.Contains(':') && !raw.StartsWith("skalda-p2p://", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(raw))
                raw = $"{raw}:47820";
            p2p.DirectAddressInput = raw;
            p2p.DirectSectionInput = "";
            connectIpBtn.IsEnabled = false;
            await p2p.ConnectDirectCommand.ExecuteAsync(null);
            connectIpBtn.IsEnabled = true;
            if (!string.IsNullOrWhiteSpace(p2p.DirectConnectError))
            {
                ipError.Text = p2p.DirectConnectError;
                ipError.Visibility = Visibility.Visible;
            }
            else
            {
                Hide();
            }
        };
        ipStack.Children.Add(ipBox);
        ipStack.Children.Add(ipError);
        ipStack.Children.Add(connectIpBtn);
        ipExpander.Content = ipStack;
        root.Children.Add(ipExpander);

        Content = new ScrollViewer
        {
            Content = root,
            MaxHeight = 560,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    private static Border MakeCard(Microsoft.UI.Xaml.Media.Brush bg, Microsoft.UI.Xaml.Media.Brush stroke) =>
        new()
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Background = bg,
            BorderBrush = stroke,
            BorderThickness = new Thickness(1)
        };

    private static TextBlock MakeTrimmedLabel(string label)
    {
        var tb = new TextBlock
        {
            Text = label,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        TextTrimmingToolTip.SetIsEnabled(tb, true);
        return tb;
    }

    private static Button MakePillButton(string label, bool selected, Action onClick)
    {
        var btn = new Button
        {
            Content = MakeTrimmedLabel(label),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        btn = selected ? Toolbar.Accent(btn) : Toolbar.Subtle(btn);
        btn.Click += (_, _) => onClick();
        return btn;
    }
}

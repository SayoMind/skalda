using System.Collections.Specialized;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Skalda.Core.Localization;
using Skalda.Core.P2P;
using Skalda.Core.Theming;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels;
using Skalda.ViewModels.Collaboration;
using Skalda.ViewModels.Settings;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Unified Concept A "Nearby / Network" panel opened from BOTH <c>LeftActivityRail</c> (<c>RailP2PButton</c>),
/// the page/tree "Share" action, and Settings → Local Network P2P:
/// own node status (name, IP:port, on/off), current-page share controls (page/branch, edit/read-only),
/// incoming invitations, pending requests, live nearby devices &amp; active sessions, QR code,
/// Windows Nearby Share, and collapsible IP/QR direct connect — zero duplicate panels.
/// </summary>
public sealed class ShareDialog : ContentDialog
{
    private ShareAccessLevel _selectedAccess = ShareAccessLevel.Edit;
    private bool _shareEntireBranch = true;
    private bool _showQr;
    private string _statusMessage = "";
    private bool _statusIsError;
    private bool _closed;
    private bool _ipExpanded;
    private bool _ipBoxFocused;
    private bool _pendingRebuildAfterIpBlur;
    private string _directConnectError = "";
    private Action? _rebuildDelegate;

    public bool SignInClicked { get; private set; }
    public bool OpenSettingsClicked { get; private set; }

    public ShareDialog(
        P2PViewModel p2p,
        string? sectionPageId,
        string? sectionTitle,
        XamlRoot xamlRoot,
        ElementTheme theme,
        MainViewModel? main = null)
    {
        XamlRoot = xamlRoot;
        RequestedTheme = theme;
        var hasPage = !string.IsNullOrWhiteSpace(sectionPageId);
        Title = hasPage ? L.T("p2p.panelTitleWithPage", sectionTitle ?? L.T("common.untitled")) : L.T("p2p.panelTitle");
        CloseButtonText = L.T("common.close");
        DefaultButton = ContentDialogButton.Close;
        AutomationProperties.SetAutomationId(this, "UnifiedNetworkPanel");

        ApplyDialogConceptASurface(EffectiveDark(theme));

        if (hasPage)
        {
            var existing = p2p.Coordinator.GetSharedSections().FirstOrDefault(s => s.SectionPageId == sectionPageId);
            if (existing is not null)
            {
                _selectedAccess = existing.DefaultAccess;
                _shareEntireBranch = existing.IncludeSubpages;
            }
        }

        if (p2p.IsAuthenticated)
            p2p.EnsureAutoReady();
        else
            p2p.RefreshFirewallStatus();

        BuildContent(p2p, sectionPageId, sectionTitle, main, EffectiveDark(theme));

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
                var darkNow = EffectiveDark(ActualTheme);
                ApplyDialogConceptASurface(darkNow);
                BuildContent(p2p, sectionPageId, sectionTitle, main, darkNow);
            });
        }

        _rebuildDelegate = Rebuild;

        System.ComponentModel.PropertyChangedEventHandler onP2PChanged = (_, e) =>
        {
            if (e.PropertyName is nameof(P2PViewModel.IsAuthenticated)
                or nameof(P2PViewModel.IsAnonymousBlocked)
                or nameof(P2PViewModel.HostRunning)
                or nameof(P2PViewModel.LocalEndpointDisplay)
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
            if (hasPage && !string.IsNullOrEmpty(evt.SectionPageId) &&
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
        ActualThemeChanged += (_, _) =>
        {
            if (_closed) return;
            var darkNow = EffectiveDark(ActualTheme);
            ApplyDialogConceptASurface(darkNow);
            BuildContent(p2p, sectionPageId, sectionTitle, main, darkNow);
        };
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

    private static bool EffectiveDark(ElementTheme theme) => ThemeResolver.IsEffectiveDark(theme);

    private void ApplyDialogConceptASurface(bool dark)
    {
        var ladder = ConceptATokens.ForTheme(dark);
        Background = ThemeResolver.ToBrush(ladder.Sheet);
        BorderBrush = ThemeResolver.ToBrush(ladder.BorderBase, ladder.BorderAlphaMatte);
        CornerRadius = new CornerRadius(CoverGeometry.ShellCornerRadius);
        Resources["ContentDialogBackground"] = ThemeResolver.ToBrush(ladder.Sheet);
        Resources["ContentDialogTopOverlay"] = ThemeResolver.ToBrush(ladder.Sheet);
        Resources["ContentDialogBorderBrush"] = ThemeResolver.ToBrush(ladder.BorderBase, ladder.BorderAlphaMatte);
        Resources["ContentDialogMaxWidth"] = 580.0;
    }

    private void BuildContent(P2PViewModel p2p, string? sectionPageId, string? sectionTitle, MainViewModel? main, bool dark)
    {
        var ladder = ConceptATokens.ForTheme(dark);
        var sem = ConceptATokens.SemanticForTheme(dark);
        var primaryBrush = ThemeResolver.ToBrush(ladder.InkPrimary);
        var secondaryBrush = ThemeResolver.ToBrush(ladder.InkSecondary);
        var cardBg = ThemeResolver.ToBrush(ladder.ElevatedCard);
        var cardStroke = ThemeResolver.ToBrush(ladder.BorderBase, ladder.BorderAlphaGlass);
        var criticalBrush = ThemeResolver.ToBrush(sem.Error);
        var successBrush = ThemeResolver.ToBrush(sem.Live);
        var warnBrush = ThemeResolver.ToBrush(sem.Reconnecting);
        var infoBrush = ThemeResolver.ToBrush(dark ? new Rgb(0x7E, 0xB2, 0xE6) : new Rgb(0x2B, 0x5F, 0x96));

        var hasPage = !string.IsNullOrWhiteSpace(sectionPageId);
        var pageTitle = string.IsNullOrWhiteSpace(sectionTitle) ? L.T("common.untitled") : sectionTitle;

        var root = new StackPanel { Spacing = 10, MinWidth = 440, MaxWidth = 520 };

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

        // 1. Own Node Status Card (Device name, IP:Port, Live dot, ON/OFF switch, Copy, Settings jump)
        var nodeCard = MakeCard(cardBg, cardStroke);
        var nodeGrid = new Grid { ColumnSpacing = 10 };
        nodeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        nodeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nodeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        nodeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var statusDot = new Ellipse
        {
            Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center,
            Fill = ThemeResolver.ToBrush(p2p.HostRunning ? sem.Live : sem.Offline)
        };
        nodeGrid.Children.Add(statusDot);

        var nodeInfo = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var devName = string.IsNullOrWhiteSpace(p2p.Coordinator.DeviceName) ? Environment.MachineName : p2p.Coordinator.DeviceName;
        nodeInfo.Children.Add(new TextBlock
        {
            Text = $"{devName} · {p2p.NodeStatusSummary}",
            Foreground = primaryBrush,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        nodeInfo.Children.Add(new TextBlock
        {
            Text = p2p.HostRunning && !string.IsNullOrWhiteSpace(p2p.LocalEndpointsSummary)
                ? p2p.LocalEndpointsSummary
                : (p2p.HostRunning ? p2p.LocalEndpointDisplay : L.T("p2p.enableDesc")),
            Foreground = secondaryBrush,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetColumn(nodeInfo, 1);
        nodeGrid.Children.Add(nodeInfo);

        var nodeToggle = new ToggleSwitch
        {
            IsOn = p2p.HostRunning,
            OnContent = "",
            OffContent = "",
            MinWidth = 44,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(nodeToggle, "NetworkPanelNodeToggle");
        AutomationProperties.SetName(nodeToggle, L.T("p2p.enable"));
        nodeToggle.Toggled += async (_, _) =>
        {
            if (_closed || nodeToggle.IsOn == p2p.HostRunning) return;
            try
            {
                if (nodeToggle.IsOn)
                    p2p.EnsureAutoReady();
                else
                    await p2p.StopHostAsync();
            }
            catch (Exception ex)
            {
                Skalda.Core.Diagnostics.Log.Warning("Toggling P2P host failed", ex);
            }
        };
        Grid.SetColumn(nodeToggle, 2);
        nodeGrid.Children.Add(nodeToggle);

        if (main is not null)
        {
            var gearBtn = Toolbar.Subtle(new Button
            {
                Width = 32,
                Padding = new Thickness(0),
                Content = Icons.Create("settings", 16)
            });
            AutomationProperties.SetAutomationId(gearBtn, "NetworkPanelSettingsButton");
            AutomationProperties.SetName(gearBtn, L.T("shell.p2pOpenSettings"));
            ToolTipService.SetToolTip(gearBtn, L.T("shell.p2pOpenSettings"));
            gearBtn.Click += (_, _) =>
            {
                OpenSettingsClicked = true;
                Hide();
                main.Settings.Open(SettingsCategoryId.Collaboration);
            };
            Grid.SetColumn(gearBtn, 3);
            nodeGrid.Children.Add(gearBtn);
        }
        nodeCard.Child = nodeGrid;
        root.Children.Add(nodeCard);

        // 2. Concept A Firewall notice (calm accent stripe — zero acid-yellow InfoBar!)
        if (p2p.FirewallActionNeeded && !p2p.FirewallPromptDismissed)
        {
            var fwActions = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 6 };
            var allowBtn = Toolbar.Accent(new Button { Content = MakeTrimmedLabel(L.T("p2p.fw.allowButton")) });
            allowBtn.Click += async (_, _) =>
            {
                allowBtn.IsEnabled = false;
                try
                {
                    await p2p.AllowFirewallAccessCommand.ExecuteAsync(null);
                }
                catch (Exception ex)
                {
                    Skalda.Core.Diagnostics.Log.Warning("Firewall allow action failed", ex);
                }
                finally
                {
                    if (!_closed) allowBtn.IsEnabled = true;
                }
            };
            var dismissBtn = Toolbar.Subtle(new Button { Content = MakeTrimmedLabel(L.T("p2p.fw.dontAsk")) });
            dismissBtn.Click += (_, _) => p2p.DismissFirewallPromptCommand.Execute(null);
            fwActions.Children.Add(allowBtn);
            fwActions.Children.Add(dismissBtn);
            root.Children.Add(MakeNoticeCard(L.T("p2p.fw.bannerTitle"), p2p.FirewallStatusText, warnBrush, cardBg, cardStroke, primaryBrush, secondaryBrush, fwActions));
        }

        // 3. Concept A VPN hint
        if (p2p.IsVpnActive)
        {
            root.Children.Add(MakeNoticeCard(L.T("p2p.vpnHintTitle"), L.T("p2p.vpnHintDesc"), infoBrush, cardBg, cardStroke, primaryBrush, secondaryBrush));
        }

        // 4. Incoming Share Invitations (1-click Accept / Decline)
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
            var btns = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 6 };
            var accept = Toolbar.Accent(new Button { Content = L.T("p2p.accept") });
            accept.Click += async (_, _) =>
            {
                accept.IsEnabled = false;
                try
                {
                    await p2p.AcceptShareInviteAsync(inv.InviteId);
                    if (!_closed) Hide();
                }
                catch (Exception ex)
                {
                    Skalda.Core.Diagnostics.Log.Warning("Accept share invite failed", ex);
                    if (!_closed) accept.IsEnabled = true;
                }
            };
            var decline = Toolbar.Subtle(new Button { Content = L.T("p2p.decline") });
            decline.Click += (_, _) => p2p.DeclineShareInvite(inv.InviteId);
            btns.Children.Add(accept);
            btns.Children.Add(decline);
            invStack.Children.Add(btns);
            invCard.Child = invStack;
            root.Children.Add(invCard);
        }

        // 5. Pending Access Requests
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
            var btns = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 6 };
            btns.Children.Add(Toolbar.Accent(new Button { Content = L.T("p2p.modeEditTogether"), Command = req.AllowEditCommand }));
            btns.Children.Add(Toolbar.Subtle(new Button { Content = L.T("p2p.modeReadOnly"), Command = req.AllowReadOnlyCommand }));
            btns.Children.Add(Toolbar.Subtle(new Button { Content = L.T("p2p.decline"), Command = req.DeclineCommand }));
            reqStack.Children.Add(btns);
            reqCard.Child = reqStack;
            root.Children.Add(reqCard);
        }

        // 6. Share Current Page section (when an editable local page is active)
        if (hasPage)
        {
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
                Text = pageTitle,
                Foreground = primaryBrush,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                FontSize = 14,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var scopeGrid = new Grid { ColumnSpacing = 8 };
            scopeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scopeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var pageOnlyBtn = MakePillButton(L.T("p2p.scopePage"), !_shareEntireBranch, () =>
            {
                _shareEntireBranch = false;
                if (p2p.IsSectionShared(sectionPageId!))
                    p2p.ShareSection(sectionPageId!, pageTitle, ShareAdmissionMode.ManualApproval, _selectedAccess, null, null, includeSubpages: false);
                BuildContent(p2p, sectionPageId, sectionTitle, main, dark);
            });
            var branchBtn = MakePillButton(L.T("p2p.scopeBranch"), _shareEntireBranch, () =>
            {
                _shareEntireBranch = true;
                if (p2p.IsSectionShared(sectionPageId!))
                    p2p.ShareSection(sectionPageId!, pageTitle, ShareAdmissionMode.ManualApproval, _selectedAccess, null, null, includeSubpages: true);
                BuildContent(p2p, sectionPageId, sectionTitle, main, dark);
            });
            Grid.SetColumn(pageOnlyBtn, 0);
            Grid.SetColumn(branchBtn, 1);
            scopeGrid.Children.Add(pageOnlyBtn);
            scopeGrid.Children.Add(branchBtn);
            whatStack.Children.Add(scopeGrid);

            var modeGrid = new Grid { ColumnSpacing = 8 };
            modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var editPill = MakePillButton(L.T("p2p.modeEditTogether"), _selectedAccess == ShareAccessLevel.Edit, () =>
            {
                _selectedAccess = ShareAccessLevel.Edit;
                if (p2p.IsSectionShared(sectionPageId!))
                    p2p.ShareSection(sectionPageId!, pageTitle, ShareAdmissionMode.ManualApproval, _selectedAccess, null, null, includeSubpages: _shareEntireBranch);
                BuildContent(p2p, sectionPageId, sectionTitle, main, dark);
            });
            AutomationProperties.SetAutomationId(editPill, "ShareDialogEditPill");
            var readOnlyPill = MakePillButton(L.T("p2p.modeReadOnly"), _selectedAccess == ShareAccessLevel.ReadOnly, () =>
            {
                _selectedAccess = ShareAccessLevel.ReadOnly;
                if (p2p.IsSectionShared(sectionPageId!))
                    p2p.ShareSection(sectionPageId!, pageTitle, ShareAdmissionMode.ManualApproval, _selectedAccess, null, null, includeSubpages: _shareEntireBranch);
                BuildContent(p2p, sectionPageId, sectionTitle, main, dark);
            });
            AutomationProperties.SetAutomationId(readOnlyPill, "ShareDialogReadOnlyPill");
            Grid.SetColumn(editPill, 0);
            Grid.SetColumn(readOnlyPill, 1);
            modeGrid.Children.Add(editPill);
            modeGrid.Children.Add(readOnlyPill);
            whatStack.Children.Add(modeGrid);

            whatCard.Child = whatStack;
            root.Children.Add(whatCard);
        }

        // 7. Live Nearby Devices (1-click invite or join, multi-IP candidate fallback)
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
                    Fill = successBrush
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

                if (hasPage)
                {
                    var sendBtn = Toolbar.Accent(new Button { Content = L.T("p2p.sendInviteAction") });
                    sendBtn.Click += async (_, _) =>
                    {
                        sendBtn.IsEnabled = false;
                        try
                        {
                            var (ok, err) = await p2p.SendShareInviteToPeerAsync(peer, sectionPageId!, pageTitle, _selectedAccess, includeSubpages: _shareEntireBranch);
                            if (_closed) return;
                            _statusIsError = !ok;
                            _statusMessage = ok ? L.T("p2p.inviteSent", peer.DisplayName) : (err ?? "");
                            BuildContent(p2p, sectionPageId, sectionTitle, main, dark);
                        }
                        catch (Exception ex)
                        {
                            Skalda.Core.Diagnostics.Log.Warning("Send share invite failed", ex);
                            if (!_closed)
                            {
                                _statusIsError = true;
                                _statusMessage = ex.Message;
                                BuildContent(p2p, sectionPageId, sectionTitle, main, dark);
                            }
                        }
                    };
                    Grid.SetColumn(sendBtn, 2);
                    inviteRow.Children.Add(sendBtn);
                }
                peersStack.Children.Add(inviteRow);

                if (peer.SharedSectionIds.Count > 0)
                {
                    var titles = peer.SharedSectionTitles ?? [];
                    var peerCandidates = peer.CandidateHosts is { Count: > 0 } ? peer.CandidateHosts : [peer.Host];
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
                            try
                            {
                                var (ok, err) = await p2p.ConnectToPeerSectionAsync(peerCandidates, peer.Port, secId);
                                if (_closed) return;
                                if (ok) { Hide(); return; }
                                _statusIsError = true;
                                _statusMessage = err ?? "";
                                BuildContent(p2p, sectionPageId, sectionTitle, main, dark);
                            }
                            catch (Exception ex)
                            {
                                Skalda.Core.Diagnostics.Log.Warning("Join shared page failed", ex);
                                if (!_closed)
                                {
                                    _statusIsError = true;
                                    _statusMessage = ex.Message;
                                    BuildContent(p2p, sectionPageId, sectionTitle, main, dark);
                                }
                            }
                        };
                        peersStack.Children.Add(joinBtn);
                    }
                }
            }
        }
        peersCard.Child = peersStack;
        root.Children.Add(peersCard);

        // 8. Active peer sessions (when connected)
        if (p2p.ActiveSessions.Count > 0)
        {
            var activeCard = MakeCard(cardBg, cardStroke);
            var activeStack = new StackPanel { Spacing = 6 };
            activeStack.Children.Add(new TextBlock
            {
                Text = L.T("p2p.activePeersTitle"),
                Foreground = secondaryBrush,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            });
            foreach (var sess in p2p.ActiveSessions)
            {
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Fill = successBrush });
                var nameTb = new TextBlock
                {
                    Text = sess.DisplayName,
                    Foreground = primaryBrush,
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(nameTb, 1);
                row.Children.Add(nameTb);
                if (sess.IsIncoming)
                {
                    var accessBtn = Toolbar.Subtle(new Button { Content = sess.AccessLabel, Command = sess.ToggleAccessCommand });
                    Grid.SetColumn(accessBtn, 2);
                    row.Children.Add(accessBtn);
                    var kickBtn = Toolbar.Subtle(new Button { Content = L.T("p2p.kickButton"), Command = sess.KickCommand });
                    Grid.SetColumn(kickBtn, 3);
                    row.Children.Add(kickBtn);
                }
                else
                {
                    var accessLabel = new TextBlock { Text = sess.AccessLabel, Foreground = secondaryBrush, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetColumn(accessLabel, 2);
                    row.Children.Add(accessLabel);
                }
                activeStack.Children.Add(row);
            }
            activeCard.Child = activeStack;
            root.Children.Add(activeCard);
        }

        // Inline status feedback
        if (!string.IsNullOrWhiteSpace(_statusMessage))
        {
            root.Children.Add(MakeNoticeCard(
                null,
                _statusMessage,
                _statusIsError ? criticalBrush : successBrush,
                cardBg, cardStroke, primaryBrush, secondaryBrush));
        }

        // 9. Quick alternatives row: QR Code & Windows Nearby Share
        if (hasPage)
        {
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
                if (!p2p.IsSectionShared(sectionPageId!))
                    p2p.ShareSection(sectionPageId!, pageTitle, ShareAdmissionMode.ManualApproval, _selectedAccess, null, null, includeSubpages: _shareEntireBranch);
                _showQr = !_showQr;
                BuildContent(p2p, sectionPageId, sectionTitle, main, dark);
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
                p2p.RequestShareNearby(sectionPageId!, pageTitle);
            };
            Grid.SetColumn(nearbyBtn, 1);
            altRow.Children.Add(nearbyBtn);
            root.Children.Add(altRow);

            if (_showQr && p2p.HostRunning)
            {
                var qrPayload = p2p.BuildQrPayload(sectionPageId!, pageTitle);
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
        }

        // 10. Collapsed-by-default Direct IP / QR connection accordion
        var ipExpander = new Expander
        {
            Header = L.T("p2p.connectByIpAccordion"),
            IsExpanded = _ipExpanded,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(CoverGeometry.ShellCornerRadius)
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
        AutomationProperties.SetAutomationId(ipBox, "DirectAddressBox");
        ipBox.TextChanged += (_, _) =>
        {
            p2p.DirectAddressInput = ipBox.Text;
            if (!string.IsNullOrEmpty(_directConnectError)) _directConnectError = "";
        };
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
            Text = _directConnectError,
            Foreground = criticalBrush,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = string.IsNullOrWhiteSpace(_directConnectError) ? Visibility.Collapsed : Visibility.Visible
        };
        var connectIpBtn = Toolbar.Accent(new Button { Content = L.T("p2p.connectButton") });
        AutomationProperties.SetAutomationId(connectIpBtn, "DirectConnectButton");
        connectIpBtn.Click += async (_, _) =>
        {
            var raw = ipBox.Text.Trim();
            if (!raw.Contains(':') && !raw.StartsWith("skalda-p2p://", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(raw))
                raw = $"{raw}:47820";
            p2p.DirectAddressInput = raw;
            p2p.DirectSectionInput = "";
            _directConnectError = "";
            connectIpBtn.IsEnabled = false;
            try
            {
                await p2p.ConnectDirectCommand.ExecuteAsync(null);
                if (_closed) return;
                connectIpBtn.IsEnabled = true;
                if (!string.IsNullOrWhiteSpace(p2p.DirectConnectError))
                {
                    _directConnectError = p2p.DirectConnectError;
                    ipError.Text = _directConnectError;
                    ipError.Visibility = Visibility.Visible;
                    _rebuildDelegate?.Invoke();
                }
                else
                {
                    _directConnectError = "";
                    Hide();
                }
            }
            catch (Exception ex)
            {
                Skalda.Core.Diagnostics.Log.Warning("Direct IP connect failed", ex);
                if (!_closed)
                {
                    connectIpBtn.IsEnabled = true;
                    _directConnectError = ex.Message;
                    ipError.Text = _directConnectError;
                    ipError.Visibility = Visibility.Visible;
                    _rebuildDelegate?.Invoke();
                }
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
            CornerRadius = new CornerRadius(CoverGeometry.ShellCornerRadius),
            Padding = new Thickness(12),
            Background = bg,
            BorderBrush = stroke,
            BorderThickness = new Thickness(1)
        };

    private static Border MakeNoticeCard(
        string? title,
        string message,
        Microsoft.UI.Xaml.Media.Brush accentBar,
        Microsoft.UI.Xaml.Media.Brush bg,
        Microsoft.UI.Xaml.Media.Brush stroke,
        Microsoft.UI.Xaml.Media.Brush primaryBrush,
        Microsoft.UI.Xaml.Media.Brush secondaryBrush,
        UIElement? extraContent = null)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = accentBar,
            VerticalAlignment = VerticalAlignment.Stretch
        });
        var stack = new StackPanel { Spacing = 4 };
        if (!string.IsNullOrWhiteSpace(title))
        {
            stack.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = primaryBrush,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap
            });
        }
        if (!string.IsNullOrWhiteSpace(message))
        {
            stack.Children.Add(new TextBlock
            {
                Text = message,
                Foreground = string.IsNullOrWhiteSpace(title) ? primaryBrush : secondaryBrush,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });
        }
        if (extraContent is not null) stack.Children.Add(extraContent);
        Grid.SetColumn(stack, 1);
        grid.Children.Add(stack);
        return new Border
        {
            CornerRadius = new CornerRadius(CoverGeometry.ShellCornerRadius),
            Padding = new Thickness(10, 9, 12, 9),
            Background = bg,
            BorderBrush = stroke,
            BorderThickness = new Thickness(1),
            Child = grid
        };
    }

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

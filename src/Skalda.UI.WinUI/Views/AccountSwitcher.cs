using Skalda.Core.Localization;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels.Identity;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// The account switcher of the sidebar profile card, in the style of the Windows 11 Start menu account manager: the person
/// signed in (48 DIP avatar, name, login and e-mail, job title), "Edit profile" and "Sign out"; the other profiles, one
/// click away (a PIN is asked when set); "Create profile" and "Sign in to the domain". Acrylic, rounded corners, a soft
/// pop-in. Rebuilt every time it opens, so it always shows the current state.
/// </summary>
internal static class AccountSwitcher
{
    public static Flyout Create(IdentityViewModel identity)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft, ShouldConstrainToRootBounds = true };
        var style = new Style(typeof(FlyoutPresenter));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(8)));
        style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 400.0));
        flyout.FlyoutPresenterStyle = style;
        flyout.Opening += (_, _) =>
        {
            flyout.Content = Build(identity, flyout);
            ThemeResolver.SyncFlyoutTheme(flyout);
        };
        flyout.Opened += (_, _) => { if (flyout.Content is FrameworkElement fe) Motion.Pop(fe); };
        return flyout;
    }

    private static Brush Res(string key) => ThemeResolver.Brush(key, ThemeResolver.IsDark);

    private static FrameworkElement Build(IdentityViewModel id, Flyout flyout)
    {
        var dark = ThemeResolver.IsDark;
        var root = new StackPanel { Width = 380, RequestedTheme = ThemeResolver.EffectiveElementTheme };
        var primaryBrush = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        AutomationProperties.SetAutomationId(root, "AccountSwitcher");
        var current = id.Service.Current;

        // ---- the sign-in status (it used to be a line of its own in the sidebar; the sidebar now shows only the avatar)
        var status = new TextBlock
        {
            Text = current is null ? L.T("sw.statusNone") : id.StatusText,
            FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 14, 16, 0),
        };
        AutomationProperties.SetAutomationId(status, "SwitcherStatus");
        AutomationProperties.SetName(status, status.Text);
        var header = new Grid { ColumnSpacing = 4 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(status);
        var close = Toolbar.Subtle(new Button
        {
            Content = Icons.Create("close", 16), Width = 32, Height = 32, Padding = new Thickness(0),
            Margin = new Thickness(0, 6, 8, 0), VerticalAlignment = VerticalAlignment.Top,
        });
        AutomationProperties.SetAutomationId(close, "SwitcherClose");
        AutomationProperties.SetName(close, L.T("common.close"));
        ToolTipService.SetToolTip(close, L.T("common.close"));
        close.Click += (_, _) => flyout.Hide();
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        root.Children.Add(header);

        // ---- the person signed in
        var card = new Grid { ColumnSpacing = 14, Padding = new Thickness(16, 10, 16, 12) };
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var avatar = AvatarView.Create(id.Avatar, id.AvatarImage, 48);
        avatar.VerticalAlignment = VerticalAlignment.Top;
        card.Children.Add(avatar);
        var info = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = id.CardTitle, FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        AutomationProperties.SetAutomationId(name, "SwitcherName");
        TextTrimmingToolTip.Enable(name);
        info.Children.Add(name);
        if (current is not null)
        {
            var account = new TextBlock { Text = id.AccountLine, FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            AutomationProperties.SetAutomationId(account, "SwitcherAccount");
            TextTrimmingToolTip.Enable(account);
            info.Children.Add(account);
            if (id.RoleLine.Length > 0)
            {
                var role = new TextBlock { Text = id.RoleLine, FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
                AutomationProperties.SetAutomationId(role, "SwitcherRole");
                TextTrimmingToolTip.Enable(role);
                info.Children.Add(role);
            }
        }
        else info.Children.Add(new TextBlock { Text = L.T("sw.notSignedIn"), FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"), TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(info, 1);
        card.Children.Add(info);
        root.Children.Add(card);

        if (current is not null)
        {
            var actions = new WrapPanel { HorizontalSpacing = 6, Margin = new Thickness(16, 0, 16, 14) };
            actions.Children.Add(Action("", L.T("sw.editProfile"), "SwitcherEditProfile", () => { flyout.Hide(); id.EditProfileCommand.Execute(null); }, accent: true));
            actions.Children.Add(Action("", L.T("sw.signOut"), "SwitcherSignOut", () => { flyout.Hide(); id.SignOutCommand.Execute(null); }));
            root.Children.Add(actions);
        }

        // ---- other profiles
        var others = id.Profiles.Where(p => !p.IsCurrent).ToList();
        if (others.Count > 0)
        {
            root.Children.Add(Divider());
            root.Children.Add(new TextBlock { Text = L.T("sw.otherProfiles"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Res("TextFillColorSecondaryBrush"), Margin = new Thickness(16, 10, 16, 4) });
            var list = new StackPanel { Spacing = 2, Padding = new Thickness(8, 0, 8, 8) };
            foreach (var p in others)
            {
                var item = p;
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(AvatarView.Create(p.Avatar, p.AvatarImage, 32));
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var title = new TextBlock { Text = p.Title, TextTrimming = TextTrimming.CharacterEllipsis };
                TextTrimmingToolTip.Enable(title);
                text.Children.Add(title);
                text.Children.Add(new TextBlock { Text = p.Subtitle, FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                if (p.HasPin)
                {
                    var lockIcon = Skalda.UI.WinUI.Helpers.Icons.Create("lock", 12);
                    lockIcon.Foreground = Res("TextFillColorTertiaryBrush");
                    ToolTipService.SetToolTip(lockIcon, L.T("sw.pinProtected"));
                    Grid.SetColumn(lockIcon, 2);
                    row.Children.Add(lockIcon);
                }
                var button = new Button
                {
                    Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 6, 8, 6), MinHeight = 48, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(6),
                    Foreground = primaryBrush,
                };
                button.Resources["ButtonBackgroundPointerOver"] = Res("SubtleFillColorSecondaryBrush");
                button.Resources["ButtonBackgroundPressed"] = Res("SubtleFillColorTertiaryBrush");
                button.Resources["ButtonForeground"] = Helpers.ThemeResolver.CloneBrush(primaryBrush);
                button.Resources["ButtonForegroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(primaryBrush);
                AutomationProperties.SetAutomationId(button, "SwitcherProfile");
                AutomationProperties.SetName(button, L.T("sw.switchTo", p.Title));
                button.Click += (_, _) => { flyout.Hide(); id.SwitchCommand.Execute(item); };
                list.Children.Add(button);
            }
            root.Children.Add(list);
        }

        // ---- quick actions
        root.Children.Add(Divider());
        var footer = new Grid { Padding = new Thickness(8), ColumnSpacing = 4, Background = Res("LayerFillColorDefaultBrush") };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var create = Action("", L.T("sw.createProfile"), "SwitcherCreateProfile", () => { flyout.Hide(); id.CreateLocalCommand.Execute(null); }, accent: current is null);
        var domain = Action("", L.T("sw.signInDomain"), "SwitcherSignInDomain", () => { flyout.Hide(); id.SignInToDomainCommand.Execute(null); });
        var manage = Toolbar.Subtle(new Button { Content = new FontIcon { Glyph = "\uE77B", FontSize = 14 }, Width = 32, Padding = new Thickness(0) });
        AutomationProperties.SetAutomationId(manage, "SwitcherManageAccounts");
        AutomationProperties.SetName(manage, L.T("sw.manage"));
        ToolTipService.SetToolTip(manage, L.T("sw.manage"));
        manage.Click += (_, _) => { flyout.Hide(); id.Main.Settings.Open(Skalda.ViewModels.Settings.SettingsCategoryId.Accounts); };
        create.HorizontalAlignment = HorizontalAlignment.Stretch;
        domain.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(domain, 1);
        Grid.SetColumn(manage, 2);
        footer.Children.Add(create);
        footer.Children.Add(domain);
        footer.Children.Add(manage);
        root.Children.Add(footer);
        return root;
    }

    private static Border Divider() => new() { Height = 1, Background = Res("DividerStrokeColorDefaultBrush") };

    private static Button Action(string glyph, string text, string automationId, Action click, bool accent = false)
    {
        var label = new TextBlock { Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var content = new Grid { ColumnSpacing = 6 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(Icons.FromGlyph(glyph, 14));
        Grid.SetColumn(label, 1);
        content.Children.Add(label);
        var b = accent ? Toolbar.Accent(new Button { Content = content }) : Toolbar.Subtle(new Button { Content = content });
        b.Height = double.NaN;
        b.MaxHeight = double.PositiveInfinity;
        b.Padding = new Thickness(8, 4, 8, 4);
        AutomationProperties.SetAutomationId(b, automationId);
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }
}

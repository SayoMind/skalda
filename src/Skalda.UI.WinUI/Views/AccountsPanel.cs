using Skalda.Core.Localization;
using Skalda.UI.WinUI.Views.Database;
using Skalda.ViewModels.Identity;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// The Accounts &amp; Domain page: current user, "Create profile" (opens the profile form), domain sign-in (current Windows
/// user, or login + password + optional server) and the list of profiles. Built in code like the database views.
/// <para>
/// A language switch rebuilds the page from new elements: an element can have one parent only, and re-adding an old one
/// to a new section threw <c>0x800F1000</c> from inside the language switch (the crash on RU → EN → DE).
/// The language subscription lives only while the page is in the visual tree.
/// </para>
/// </summary>
public sealed class AccountsPanel : StackPanel
{
    private IdentityViewModel? _vm;
    private StackPanel _current = new();
    private StackPanel _profiles = new();
    private TextBlock _message = new();
    private TextBlock _domainText = new();
    private Button? _windowsButton, _domainButton;
    private PasswordBox? _password;

    public AccountsPanel()
    {
        Spacing = 16;
        Loaded += (_, _) =>
        {
            L.Service.LanguageChanged += OnLanguageChanged;
            if (_vm is not null && ActualThemeChangedOnce) RefreshTheme();
        };
        Unloaded += (_, _) => L.Service.LanguageChanged -= OnLanguageChanged;
        ActualThemeChanged += (_, _) => RefreshTheme();
    }

    private bool ActualThemeChangedOnce => Children.Count > 0;

    internal void RefreshTheme()
    {
        if (_vm is null || Children.Count == 0) return;
        Children.Clear();
        Build();
    }

    public void Attach(IdentityViewModel vm)
    {
        if (_vm is not null) return;
        _vm = vm;
        Build();
        vm.PropertyChanged += (_, e) => DispatcherQueue.TryEnqueue(() => OnVmChanged(e.PropertyName));
        vm.Reloaded += (_, _) => DispatcherQueue.TryEnqueue(Rebuild);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        Children.Clear();
        Build();
    }

    private void OnVmChanged(string? property)
    {
        if (_vm is not { } vm) return;
        switch (property)
        {
            case nameof(IdentityViewModel.Message):
            case nameof(IdentityViewModel.IsError): UpdateMessage(); break;
            case nameof(IdentityViewModel.DomainText): _domainText.Text = vm.DomainText; break;
            case nameof(IdentityViewModel.IsBusy):
                if (_windowsButton is not null) _windowsButton.IsEnabled = !vm.IsBusy;
                if (_domainButton is not null) _domainButton.IsEnabled = !vm.IsBusy;
                break;
            case nameof(IdentityViewModel.DomainPassword) when vm.DomainPassword.Length == 0 && _password is not null:
                _password.Password = "";
                break;
        }
    }

    private void Build()
    {
        var vm = _vm!;
        _current = new StackPanel { Spacing = 8 };
        _profiles = new StackPanel { Spacing = 4 };
        _message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(_message, "IdentityMessage");
        AutomationProperties.SetLiveSetting(_message, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _domainText = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = vm.DomainText };
        AutomationProperties.SetAutomationId(_domainText, "DomainStatusText");

        // ---- current user + message right under it (always visible, no need to scroll to see the result)
        Children.Add(Section("id.current", _current, _message));

        // ---- new local profile: the form opens in a dialog
        var create = DbUi.Button(DbUi.Row(8, DbUi.Glyph("", 14), DbUi.Text(L.T("id.create"), 14, trim: false)),
            (_, _) => vm.CreateLocalCommand.Execute(null), id: "CreateProfileButton", subtle: false);
        create.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        AutomationProperties.SetName(create, L.T("id.create"));
        Children.Add(Section("id.newLocal", Note(L.T("id.keyInfo")), create));

        // ---- domain
        _windowsButton = DbUi.Button(L.T("id.useWindows"), (_, _) => vm.UseWindowsAccountCommand.Execute(null), id: "UseWindowsAccountButton", subtle: false);
        _windowsButton.IsEnabled = !vm.IsBusy;
        var login = Field(L.T("id.login"), vm.DomainLogin, "DomainLoginBox", t => vm.DomainLogin = t);
        var server = Field(L.T("id.server"), vm.DomainServer, "DomainServerBox", t => vm.DomainServer = t);
        server.PlaceholderText = L.T("id.serverHint");
        _password = new PasswordBox { MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Stretch, Header = L.T("id.password") };
        AutomationProperties.SetAutomationId(_password, "DomainPasswordBox");
        _password.PasswordChanged += (_, _) => vm.DomainPassword = _password.Password;
        _domainButton = DbUi.Button(L.T("id.signInDomain"), (_, _) => vm.SignInDomainCommand.Execute(null), id: "DomainSignInButton", subtle: false);
        _domainButton.IsEnabled = !vm.IsBusy;
        Children.Add(Section("id.domainSection", _domainText, _windowsButton,
            DbUi.Text(L.T("id.manualHeader"), 14, bold: true, trim: false), login, _password, server, _domainButton, Note(L.T("id.passwordNote"))));

        Children.Add(Section("id.profiles", _profiles));
        Rebuild();
        UpdateMessage();
    }

    private static TextBox Field(string header, string value, string id, Action<string> changed)
    {
        var box = new TextBox { MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Stretch, Header = header, Text = value };
        AutomationProperties.SetAutomationId(box, id);
        box.TextChanged += (_, _) => changed(box.Text);
        return box;
    }

    private void UpdateMessage()
    {
        if (_vm is null) return;
        var dark = XamlRoot is not null ? ActualTheme == ElementTheme.Dark : Helpers.ThemeResolver.IsDark;
        _message.Text = _vm.Message ?? "";
        _message.Visibility = string.IsNullOrEmpty(_vm.Message) ? Visibility.Collapsed : Visibility.Visible;
        _message.Foreground = _vm.IsError ? Helpers.ThemeResolver.Brush("SystemFillColorCriticalBrush", dark) : DbUi.Secondary;
    }

    private static TextBlock Note(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = DbUi.Secondary, FontSize = 12 };

    private static StackPanel Section(string titleKey, params UIElement[] children)
    {
        var p = new StackPanel { Spacing = 8 };
        p.Children.Add(DbUi.Text(L.T(titleKey), 14, bold: true, trim: false));
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    private static FontFamily Emoji => (FontFamily)Application.Current.Resources["SkaldaEmojiFont"];

    private void Rebuild()
    {
        if (_vm is not { } vm) return;
        _current.Children.Clear();
        var status = DbUi.Text(vm.StatusText, 14, trim: false);
        status.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(status, "IdentityStatusText");
        _current.Children.Add(DbUi.Row(10, AvatarView.Create(vm.Avatar, vm.AvatarImage, 48), status));
        if (vm.CurrentDetails.Length > 0) _current.Children.Add(Note(vm.CurrentDetails));
        if (vm.HasUser)
            _current.Children.Add(DbUi.Row(8,
                DbUi.Button(L.T("sw.editProfile"), (_, _) => vm.EditProfileCommand.Execute(null), id: "EditProfileButton", subtle: false),
                DbUi.Button(L.T("id.signOut"), (_, _) => vm.SignOutCommand.Execute(null), id: "SignOutButton", subtle: false)));

        _profiles.Children.Clear();
        foreach (var item in vm.Profiles)
        {
            var title = DbUi.Text(item.Title + (item.IsCurrent ? $" · {L.T("id.isCurrent")}" : ""), 14, bold: item.IsCurrent, trim: false);
            title.TextWrapping = TextWrapping.Wrap;
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, Note(item.Subtitle + (item.HasPin ? " · PIN" : "")) } };
            var switchBtn = DbUi.Button(L.T("id.switch"), (_, _) => vm.SwitchCommand.Execute(item), id: "SwitchProfile_" + item.Id, subtle: false);
            switchBtn.IsEnabled = !item.IsCurrent;
            var delBtn = DbUi.Button(DbUi.Glyph(""), (_, _) => vm.DeleteCommand.Execute(item), L.T("common.delete"), "DeleteProfile_" + item.Id);
            var grid = new Grid { ColumnSpacing = 8 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var avatar = new TextBlock { Text = item.Avatar, FontSize = 22, VerticalAlignment = VerticalAlignment.Center, FontFamily = Emoji };
            Place(grid, avatar, 0); Place(grid, text, 1); Place(grid, switchBtn, 2); Place(grid, delBtn, 3);
            _profiles.Children.Add(grid);
        }
        if (vm.Profiles.Count == 0) _profiles.Children.Add(Note(L.T("id.noProfiles")));
    }

    private static void Place(Grid g, FrameworkElement e, int col)
    {
        Grid.SetColumn(e, col);
        g.Children.Add(e);
    }
}

using Kerno.Core.Localization;
using Kerno.UI.WinUI.Views.Database;
using Kerno.ViewModels.Identity;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Kerno.UI.WinUI.Views;

/// <summary>
/// The Accounts &amp; Domain page: current user, new local profile, domain sign-in (current Windows user or typed
/// credentials) and the list of profiles. Built in code like the database views; the form fields are created once so typing
/// is never interrupted, only the status and the profile list are rebuilt.
/// </summary>
public sealed class AccountsPanel : StackPanel
{
    private IdentityViewModel? _vm;
    private readonly StackPanel _current = new() { Spacing = 8 };
    private readonly StackPanel _profiles = new() { Spacing = 4 };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _domainText = new() { TextWrapping = TextWrapping.Wrap };
    private Button? _windowsButton, _domainButton;
    private TextBox? _name, _nick, _avatar, _login;
    private PasswordBox? _pin, _password;

    public AccountsPanel()
    {
        Spacing = 16;
    }

    public void Attach(IdentityViewModel vm)
    {
        if (_vm is not null) return;
        _vm = vm;
        Build();
        vm.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(IdentityViewModel.Message): UpdateMessage(); break;
                case nameof(IdentityViewModel.DomainText): _domainText.Text = vm.DomainText; break;
                case nameof(IdentityViewModel.IsBusy):
                case nameof(IdentityViewModel.CanUseWindowsAccount):
                    if (_windowsButton is not null) _windowsButton.IsEnabled = vm.CanUseWindowsAccount;
                    if (_domainButton is not null) _domainButton.IsEnabled = !vm.IsBusy;
                    break;
                case nameof(IdentityViewModel.DomainPassword) when vm.DomainPassword.Length == 0 && _password is not null: _password.Password = ""; break;
                case nameof(IdentityViewModel.NewName) when vm.NewName.Length == 0 && _name is not null:
                    _name.Text = ""; if (_nick is not null) _nick.Text = ""; if (_pin is not null) _pin.Password = ""; break;
            }
        };
        vm.Reloaded += (_, _) => Rebuild();
        L.Service.LanguageChanged += (_, _) => { Children.Clear(); _windowsButton = null; Build(); };
    }

    private void Build()
    {
        var vm = _vm!;
        Children.Add(Section("id.current", _current));

        // ---- new local profile
        _name = new TextBox { Width = 420, HorizontalAlignment = HorizontalAlignment.Left, Header = L.T("id.name"), Text = vm.NewName };
        AutomationProperties.SetAutomationId(_name, "DisplayNameBox");
        _name.TextChanged += (_, _) => vm.NewName = _name.Text;
        _nick = new TextBox { Width = 420, HorizontalAlignment = HorizontalAlignment.Left, Header = L.T("id.nickname"), Text = vm.NewNickname };
        AutomationProperties.SetAutomationId(_nick, "NicknameBox");
        _nick.TextChanged += (_, _) => vm.NewNickname = _nick.Text;
        _avatar = new TextBox { Width = 120, HorizontalAlignment = HorizontalAlignment.Left, Header = L.T("id.avatar"), Text = vm.NewAvatar };
        AutomationProperties.SetAutomationId(_avatar, "AvatarBox");
        _avatar.TextChanged += (_, _) => vm.NewAvatar = _avatar.Text;
        _pin = new PasswordBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Header = L.T("id.pin") };
        AutomationProperties.SetAutomationId(_pin, "PinBox");
        _pin.PasswordChanged += (_, _) => vm.NewPin = _pin.Password;
        var create = DbUi.Button(L.T("id.create"), (_, _) => vm.CreateLocalCommand.Execute(null), id: "CreateProfileButton", subtle: false);
        create.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        Children.Add(Section("id.newLocal", _name, _nick, _avatar, _pin, Note(L.T("id.keyInfo")), create));

        // ---- domain
        _domainText.Text = vm.DomainText;
        _windowsButton = DbUi.Button(L.T("id.useWindows"), (_, _) => vm.UseWindowsAccountCommand.Execute(null), id: "UseWindowsAccountButton", subtle: false);
        _windowsButton.IsEnabled = vm.CanUseWindowsAccount;
        _login = new TextBox { Width = 420, HorizontalAlignment = HorizontalAlignment.Left, Header = L.T("id.login"), Text = vm.DomainLogin };
        AutomationProperties.SetAutomationId(_login, "DomainLoginBox");
        _login.TextChanged += (_, _) => vm.DomainLogin = _login.Text;
        _password = new PasswordBox { Width = 420, HorizontalAlignment = HorizontalAlignment.Left, Header = L.T("id.password") };
        AutomationProperties.SetAutomationId(_password, "DomainPasswordBox");
        _password.PasswordChanged += (_, _) => vm.DomainPassword = _password.Password;
        _domainButton = DbUi.Button(L.T("id.signInDomain"), (_, _) => vm.SignInDomainCommand.Execute(null), id: "DomainSignInButton", subtle: false);
        Children.Add(Section("id.domainSection", _domainText, _windowsButton,
            DbUi.Text(L.T("id.manualHeader"), 14, bold: true, trim: false), _login, _password, _domainButton, Note(L.T("id.passwordNote"))));

        Children.Add(Section("id.profiles", _profiles));
        _message.Foreground = DbUi.Secondary;
        AutomationProperties.SetAutomationId(_message, "IdentityMessage");
        Children.Add(_message);
        Rebuild();
        UpdateMessage();
    }

    private void UpdateMessage() => _message.Text = _vm?.Message ?? "";

    private static TextBlock Note(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = DbUi.Secondary, FontSize = 12 };

    private static StackPanel Section(string titleKey, params UIElement[] children)
    {
        var p = new StackPanel { Spacing = 8 };
        p.Children.Add(DbUi.Text(L.T(titleKey), 14, bold: true, trim: false));
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    private void Rebuild()
    {
        var vm = _vm!;
        _current.Children.Clear();
        var status = DbUi.Text(vm.StatusText, 14, trim: false);
        status.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(status, "IdentityStatusText");
        _current.Children.Add(DbUi.Row(10, new TextBlock { Text = vm.Avatar, FontSize = 28, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["KernoEmojiFont"] }, status));
        if (vm.CurrentDetails.Length > 0) _current.Children.Add(Note(vm.CurrentDetails));
        if (vm.HasUser)
            _current.Children.Add(DbUi.Button(L.T("id.signOut"), (_, _) => vm.SignOutCommand.Execute(null), id: "SignOutButton", subtle: false));

        _profiles.Children.Clear();
        foreach (var item in vm.Profiles)
        {
            var title = DbUi.Text(item.Title + (item.IsCurrent ? $" · {L.T("id.isCurrent")}" : ""), 14, bold: item.IsCurrent, trim: false);
            title.TextWrapping = TextWrapping.Wrap;
            var sub = Note(item.Subtitle + (item.HasPin ? " · PIN" : ""));
            var text = new StackPanel { Children = { title, sub } };
            var switchBtn = DbUi.Button(L.T("id.switch"), (_, _) => vm.SwitchCommand.Execute(item), id: "SwitchProfile_" + item.Title, subtle: false);
            switchBtn.IsEnabled = !item.IsCurrent;
            var delBtn = DbUi.Button(DbUi.Glyph(""), (_, _) => vm.DeleteCommand.Execute(item), L.T("common.delete"), "DeleteProfile_" + item.Title);
            var grid = new Grid { ColumnSpacing = 8 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var avatar = new TextBlock { Text = item.Avatar, FontSize = 22, VerticalAlignment = VerticalAlignment.Center, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["KernoEmojiFont"] };
            Add(grid, avatar, 0); Add(grid, text, 1); Add(grid, switchBtn, 2); Add(grid, delBtn, 3);
            _profiles.Children.Add(grid);
        }
        _profiles.Visibility = vm.Profiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void Add(Grid g, FrameworkElement e, int col)
    {
        Grid.SetColumn(e, col);
        g.Children.Add(e);
    }
}

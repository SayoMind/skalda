using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Skalda.Core.Localization;
using Skalda.UI.WinUI.Helpers;
using Skalda.UI.WinUI.Views.Database;
using Skalda.ViewModels.Identity;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Accounts &amp; Domain settings section built with unified <see cref="SettingsCard"/> containers:
/// current profile card, local Ed25519 profile creation card, Windows / Samba AD sign-in card, and saved profiles list.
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
        Spacing = 8;
        Loaded += (_, _) =>
        {
            L.Service.LanguageChanged += OnLanguageChanged;
            if (_vm is not null && Children.Count > 0) RefreshTheme();
        };
        Unloaded += (_, _) => L.Service.LanguageChanged -= OnLanguageChanged;
        ActualThemeChanged += (_, _) => RefreshTheme();
    }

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
        _profiles = new StackPanel { Spacing = 6 };
        _message = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        AutomationProperties.SetAutomationId(_message, "IdentityMessage");
        AutomationProperties.SetLiveSetting(_message, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _domainText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = DbUi.Secondary, Text = vm.DomainText };
        AutomationProperties.SetAutomationId(_domainText, "DomainStatusText");

        // 1. Current user card
        var currentCard = new SettingsCard
        {
            Icon = "user",
            TitleKey = "id.current",
            BottomContent = new StackPanel { Spacing = 6, Children = { _current, _message } },
        };
        Children.Add(currentCard);

        // 2. Create new local profile card
        var create = DbUi.Button(DbUi.Row(8, Icons.Create("user-plus"), DbUi.Text(L.T("id.create"), 14, trim: false)),
            (_, _) => vm.CreateLocalCommand.Execute(null), id: "CreateProfileButton", subtle: false);
        create.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        create.Height = 32;
        AutomationProperties.SetName(create, L.T("id.create"));
        Children.Add(new SettingsCard
        {
            Icon = "user-plus",
            TitleKey = "id.newLocal",
            DescriptionKey = "id.keyInfo",
            ActionContent = create,
        });

        // 3. Domain / Windows AD card
        _windowsButton = DbUi.Button(L.T("id.useWindows"), (_, _) => vm.UseWindowsAccountCommand.Execute(null), id: "UseWindowsAccountButton", subtle: false);
        _windowsButton.Height = 32;
        _windowsButton.IsEnabled = !vm.IsBusy;

        var login = Field(L.T("id.login"), vm.DomainLogin, "DomainLoginBox", t => vm.DomainLogin = t);
        var server = Field(L.T("id.server"), vm.DomainServer, "DomainServerBox", t => vm.DomainServer = t);
        server.PlaceholderText = L.T("id.serverHint");
        _password = new PasswordBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = L.T("id.password") };
        AutomationProperties.SetName(_password, L.T("id.password"));
        AutomationProperties.SetAutomationId(_password, "DomainPasswordBox");
        _password.PasswordChanged += (_, _) => vm.DomainPassword = _password.Password;

        _domainButton = DbUi.Button(L.T("id.signInDomain"), (_, _) => vm.SignInDomainCommand.Execute(null), id: "DomainSignInButton", subtle: false);
        _domainButton.Height = 32;
        _domainButton.IsEnabled = !vm.IsBusy;

        var formGrid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Place(formGrid, login, 0, 0);
        Place(formGrid, _password, 1, 0);
        Place(formGrid, server, 0, 1);
        _domainButton.HorizontalAlignment = HorizontalAlignment.Right;
        Place(formGrid, _domainButton, 1, 1);

        var domainBottom = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                _domainText,
                DbUi.Text(L.T("id.manualHeader"), 13, bold: true, trim: false),
                formGrid,
                Note(L.T("id.passwordNote")),
            },
        };
        Children.Add(new SettingsCard
        {
            Icon = "building",
            TitleKey = "id.domainSection",
            ActionContent = _windowsButton,
            BottomContent = domainBottom,
        });

        // 4. Saved profiles card
        Children.Add(new SettingsCard
        {
            Icon = "list",
            TitleKey = "id.profiles",
            BottomContent = _profiles,
        });

        Rebuild();
        UpdateMessage();
    }

    private static TextBox Field(string placeholder, string value, string id, Action<string> changed)
    {
        var box = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = placeholder, Text = value };
        AutomationProperties.SetName(box, placeholder);
        AutomationProperties.SetAutomationId(box, id);
        box.TextChanged += (_, _) => changed(box.Text);
        return box;
    }

    private void UpdateMessage()
    {
        if (_vm is null) return;
        var dark = XamlRoot is not null ? ActualTheme == ElementTheme.Dark : ThemeResolver.IsDark;
        _message.Text = _vm.Message ?? "";
        _message.Visibility = string.IsNullOrEmpty(_vm.Message) ? Visibility.Collapsed : Visibility.Visible;
        _message.Foreground = _vm.IsError ? ThemeResolver.Brush("SystemFillColorCriticalBrush", dark) : DbUi.Secondary;
    }

    private static TextBlock Note(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = DbUi.Secondary, FontSize = 12 };

    private static FontFamily Emoji => (FontFamily)Application.Current.Resources["SkaldaEmojiFont"];

    private void Rebuild()
    {
        if (_vm is not { } vm) return;
        _current.Children.Clear();
        var status = DbUi.Text(vm.StatusText, 14, bold: true, trim: false);
        status.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(status, "IdentityStatusText");

        var headGrid = new Grid { ColumnSpacing = 12 };
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Place(headGrid, AvatarView.Create(vm.Avatar, vm.AvatarImage, 44), 0, 0);
        var infoStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { status } };
        if (vm.CurrentDetails.Length > 0) infoStack.Children.Add(Note(vm.CurrentDetails));
        Place(headGrid, infoStack, 1, 0);

        if (vm.HasUser)
        {
            var editBtn = DbUi.Button(L.T("sw.editProfile"), (_, _) => vm.EditProfileCommand.Execute(null), id: "EditProfileButton", subtle: false);
            editBtn.Height = 32;
            var outBtn = DbUi.Button(L.T("id.signOut"), (_, _) => vm.SignOutCommand.Execute(null), id: "SignOutButton", subtle: false);
            outBtn.Height = 32;
            var btnRow = DbUi.Row(6, editBtn, outBtn);
            btnRow.VerticalAlignment = VerticalAlignment.Center;
            Place(headGrid, btnRow, 2, 0);
        }
        _current.Children.Add(headGrid);

        _profiles.Children.Clear();
        foreach (var item in vm.Profiles)
        {
            var title = DbUi.Text(item.Title + (item.IsCurrent ? $" · {L.T("id.isCurrent")}" : ""), 14, bold: item.IsCurrent, trim: false);
            title.TextWrapping = TextWrapping.Wrap;
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, Note(item.Subtitle + (item.HasPin ? " · PIN" : "")) } };
            var switchBtn = DbUi.Button(L.T("id.switch"), (_, _) => vm.SwitchCommand.Execute(item), id: "SwitchProfile_" + item.Id, subtle: false);
            switchBtn.Height = 32;
            switchBtn.IsEnabled = !item.IsCurrent;
            var delBtn = DbUi.Button(Icons.Create("trash"), (_, _) => vm.DeleteCommand.Execute(item), L.T("common.delete"), "DeleteProfile_" + item.Id);
            var grid = new Grid { ColumnSpacing = 10, MinHeight = 38 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var avatar = new TextBlock { Text = item.Avatar, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontFamily = Emoji };
            Place(grid, avatar, 0, 0); Place(grid, text, 1, 0); Place(grid, switchBtn, 2, 0); Place(grid, delBtn, 3, 0);
            _profiles.Children.Add(grid);
        }
        if (vm.Profiles.Count == 0) _profiles.Children.Add(Note(L.T("id.noProfiles")));
    }

    private static void Place(Grid g, FrameworkElement e, int col, int row)
    {
        Grid.SetColumn(e, col);
        Grid.SetRow(e, row);
        g.Children.Add(e);
    }
}

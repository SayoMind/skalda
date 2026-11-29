using System.ComponentModel;
using Skalda.Core.Localization;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels.Identity;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// The profile editor: avatar (any emoji, an uploaded and cropped photo, the directory photo), name and contacts, and for
/// a domain user the block "Data from the domain" with a refresh button, the directory groups and, folded away, the
/// technical Windows tokens. Fields are bound two-way; the view model saves them by itself.
/// </summary>
internal sealed partial class ProfileEditorView : UserControl
{
    private readonly ProfileEditorViewModel _vm;
    private readonly Border _avatarHost = new();
    private readonly StackPanel _avatarButtons = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly StackPanel _directory = new() { Spacing = 8 };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };

    /// <summary>"Upload photo" was clicked: the dialog closes, the crop dialog runs, then the editor opens again.</summary>
    public event EventHandler? UploadPhotoRequested;

    public ProfileEditorView(ProfileEditorViewModel vm)
    {
        _vm = vm;
        AutomationProperties.SetAutomationId(this, "ProfileEditor");
        var root = new StackPanel { Spacing = 16, Width = 600 };

        // avatar
        var avatarRow = new Grid { ColumnSpacing = 16 };
        avatarRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        avatarRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        avatarRow.Children.Add(_avatarHost);
        var avatarSide = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        avatarSide.Children.Add(new TextBlock { Text = L.T("prof.avatar"), FontWeight = FontWeights.SemiBold });
        avatarSide.Children.Add(_avatarButtons);
        Grid.SetColumn(avatarSide, 1);
        avatarRow.Children.Add(avatarSide);
        root.Children.Add(avatarRow);

        var dark = ThemeResolver.IsDark;
        RequestedTheme = ThemeResolver.EffectiveElementTheme;
        Foreground = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);

        _message.Foreground = ThemeResolver.Brush("SystemFillColorCriticalBrush", dark);
        AutomationProperties.SetAutomationId(_message, "ProfileEditorMessage");
        root.Children.Add(_message);

        root.Children.Add(Section(L.T("prof.section.main"),
            Field(nameof(vm.FullName), "prof.fullName", "ProfileFullName"), Field(nameof(vm.Nickname), "prof.nickname", "ProfileNickname"),
            Field(nameof(vm.FirstName), "prof.firstName", "ProfileFirstName"), Field(nameof(vm.LastName), "prof.lastName", "ProfileLastName")));
        var about = Field(nameof(vm.About), "prof.about", "ProfileAbout");
        about.AcceptsReturn = true;
        about.TextWrapping = TextWrapping.Wrap;
        about.MinHeight = 64;
        root.Children.Add(about);
        root.Children.Add(Section(L.T("prof.section.work"),
            Field(nameof(vm.Title), "prof.title", "ProfileTitle", vm.DirectoryTitle), Field(nameof(vm.Department), "prof.department", "ProfileDepartment", vm.DirectoryDepartment),
            Field(nameof(vm.Company), "prof.company", "ProfileCompany", vm.DirectoryCompany)));
        root.Children.Add(Section(L.T("prof.section.contacts"),
            Field(nameof(vm.Email), "prof.email", "ProfileEmail", vm.DirectoryEmail), Field(nameof(vm.WorkPhone), "prof.workPhone", "ProfileWorkPhone", vm.DirectoryPhone),
            Field(nameof(vm.PersonalPhone), "prof.personalPhone", "ProfilePersonalPhone"), Field(nameof(vm.Messenger), "prof.messenger", "ProfileMessenger"),
            Field(nameof(vm.Website), "prof.website", "ProfileWebsite")));
        if (vm.IsDomain) root.Children.Add(_directory);
        root.Children.Add(new TextBlock
        {
            Text = L.T("prof.autosaveNote"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeResolver.Brush("TextFillColorTertiaryBrush", dark),
        });

        Content = root;
        RebuildAvatar();
        RebuildDirectory();
        UpdateMessage();
        vm.PropertyChanged += Vm_PropertyChanged;
        Unloaded += (_, _) => vm.PropertyChanged -= Vm_PropertyChanged;
    }

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ProfileEditorViewModel.Avatar) or nameof(ProfileEditorViewModel.AvatarImage)
                or nameof(ProfileEditorViewModel.HasPhoto) or nameof(ProfileEditorViewModel.HasDirectoryPhoto):
                RebuildAvatar(); break;
            case nameof(ProfileEditorViewModel.DirectoryFields) or nameof(ProfileEditorViewModel.Groups)
                or nameof(ProfileEditorViewModel.SystemGroups) or nameof(ProfileEditorViewModel.DirectoryStatus) or nameof(ProfileEditorViewModel.IsRefreshing):
                RebuildDirectory(); break;
            case nameof(ProfileEditorViewModel.Message) or nameof(ProfileEditorViewModel.IsError):
                UpdateMessage(); break;
        }
    }

    private void UpdateMessage()
    {
        _message.Text = _vm.Message ?? "";
        _message.Visibility = string.IsNullOrEmpty(_vm.Message) ? Visibility.Collapsed : Visibility.Visible;
        _message.Foreground = ThemeResolver.Brush(_vm.IsError ? "SystemFillColorCriticalBrush" : "SystemFillColorSuccessBrush", ThemeResolver.IsDark);
    }

    private void RebuildAvatar()
    {
        var avatar = AvatarView.Create(_vm.Avatar, _vm.AvatarImage, 80);
        AutomationProperties.SetAutomationId(avatar, "ProfileEditorAvatar");
        _avatarHost.Child = avatar;
        _avatarButtons.Children.Clear();
        var emoji = Toolbar.Subtle(new Button { Content = Row("", L.T("prof.chooseEmoji")) });
        AutomationProperties.SetAutomationId(emoji, "ProfileChooseEmoji");
        emoji.Flyout = EmojiPicker.CreateFlyout(_vm.Main, e => _vm.SetEmojiCommand.Execute(e));
        _avatarButtons.Children.Add(emoji);
        var upload = Toolbar.Subtle(new Button { Content = Row("", L.T("prof.uploadPhoto")) });
        AutomationProperties.SetAutomationId(upload, "ProfileUploadPhoto");
        upload.Click += (_, _) => UploadPhotoRequested?.Invoke(this, EventArgs.Empty);
        _avatarButtons.Children.Add(upload);
        if (_vm.HasDirectoryPhoto && _vm.AvatarImage is null || _vm.HasDirectoryPhoto && _vm.HasPhoto)
        {
            var dir = Toolbar.Subtle(new Button { Content = Row("", L.T("prof.useDirectoryPhoto")) });
            AutomationProperties.SetAutomationId(dir, "ProfileUseDirectoryPhoto");
            dir.Click += (_, _) => _vm.UseDirectoryPhotoCommand.Execute(null);
            _avatarButtons.Children.Add(dir);
        }
        if (_vm.AvatarImage is not null)
        {
            var reset = Toolbar.Subtle(new Button { Content = Row("", L.T("prof.useEmoji")) });
            AutomationProperties.SetAutomationId(reset, "ProfileUseEmoji");
            reset.Click += (_, _) => _vm.UseEmojiAvatarCommand.Execute(null);
            _avatarButtons.Children.Add(reset);
        }
    }

    private void RebuildDirectory()
    {
        if (!_vm.IsDomain) return;
        _directory.Children.Clear();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = L.T("prof.dir.title"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        var refresh = Toolbar.Subtle(new Button { Content = Row("", L.T("prof.dir.refresh")), IsEnabled = !_vm.IsRefreshing });
        AutomationProperties.SetAutomationId(refresh, "ProfileRefreshDirectory");
        refresh.Click += (_, _) => _vm.RefreshFromDirectoryCommand.Execute(null);
        Grid.SetColumn(refresh, 1);
        head.Children.Add(refresh);
        _directory.Children.Add(head);
        var dark = ThemeResolver.IsDark;
        var secondary = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        _directory.Children.Add(new TextBlock { Text = _vm.IsRefreshing ? L.T("prof.dir.refreshing") : _vm.DirectoryStatus, FontSize = 12, Foreground = secondary });

        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 4 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < _vm.DirectoryFields.Count; i++)
        {
            var f = _vm.DirectoryFields[i];
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = f.Label, Foreground = secondary, TextWrapping = TextWrapping.Wrap };
            var value = new TextBlock { Text = f.Value, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetName(value, f.Label + ": " + f.Value);
            Grid.SetRow(label, i); Grid.SetRow(value, i); Grid.SetColumn(value, 1);
            grid.Children.Add(label); grid.Children.Add(value);
        }
        var card = new Border
        {
            Padding = new Thickness(12), CornerRadius = new CornerRadius(8), Child = grid,
            Background = ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark),
            BorderBrush = ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark), BorderThickness = new Thickness(1),
        };
        _directory.Children.Add(card);

        _directory.Children.Add(new TextBlock { Text = L.T("prof.dir.groups", _vm.Groups.Count), FontWeight = FontWeights.SemiBold });
        var chips = new StackPanel { Spacing = 4 };
        foreach (var g in _vm.Groups) chips.Children.Add(Chip(g, dark));
        if (_vm.Groups.Count == 0) chips.Children.Add(new TextBlock { Text = L.T("prof.dir.noGroups"), Foreground = secondary });
        AutomationProperties.SetAutomationId(chips, "ProfileGroups");
        _directory.Children.Add(chips);

        var system = new StackPanel { Spacing = 2 };
        foreach (var t in _vm.SystemGroups) system.Children.Add(new TextBlock { Text = t, FontSize = 12, Foreground = secondary, IsTextSelectionEnabled = true });
        var expander = new Expander
        {
            Header = L.T("prof.dir.systemTokens", _vm.SystemGroups.Count), Content = system, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left, IsExpanded = false,
        };
        AutomationProperties.SetAutomationId(expander, "ProfileSystemTokens");
        if (_vm.SystemGroups.Count > 0) _directory.Children.Add(expander);
    }

    private static Border Chip(string text, bool dark) => new()
    {
        Padding = new Thickness(8, 3, 8, 3), CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left,
        Background = ThemeResolver.Brush("SubtleFillColorSecondaryBrush", dark),
        Child = new TextBlock { Text = text, FontSize = 13, IsTextSelectionEnabled = true },
    };

    private static StackPanel Row(string glyph, string text) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 6,
        Children = { Skalda.UI.WinUI.Helpers.Icons.FromGlyph(glyph, 14), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } },
    };

    private TextBox Field(string property, string labelKey, string automationId, string placeholder = "")
    {
        var box = new TextBox { Header = L.T(labelKey), PlaceholderText = placeholder };
        AutomationProperties.SetAutomationId(box, automationId);
        AutomationProperties.SetName(box, L.T(labelKey));
        box.SetBinding(TextBox.TextProperty, new Binding { Source = _vm, Path = new PropertyPath(property), Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        return box;
    }

    /// <summary>A titled group of fields, two per row.</summary>
    private static StackPanel Section(string title, params TextBox[] fields)
    {
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < fields.Length; i++)
        {
            if (i % 2 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(fields[i], i / 2);
            Grid.SetColumn(fields[i], i % 2);
            grid.Children.Add(fields[i]);
        }
        return new StackPanel { Spacing = 8, Children = { new TextBlock { Text = title, FontWeight = FontWeights.SemiBold }, grid } };
    }
}

using Skalda.Core.Localization;
using Skalda.ViewModels.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Modal content for Settings → Storage wizard: create a new vault on SMB/Samba, connect to an existing SMB vault,
/// or migrate the current workspace between local disk and SMB share with R/W probe and copy progress bar.
/// </summary>
internal sealed partial class StorageWizardView : UserControl
{
    private readonly StorageWizardViewModel _vm;
    private readonly Border _currentInfo;
    private readonly TextBlock _currentCaption;
    private readonly ComboBox _modeBox;
    private readonly TextBox _pathBox;
    private readonly Button _browseBtn;
    private readonly StackPanel _credsPanel;
    private readonly ComboBox _credModeBox;
    private readonly StackPanel _credFieldsPanel;
    private readonly TextBox _userBox;
    private readonly PasswordBox _passBox;
    private readonly CheckBox _saveCredsBox;
    private readonly Button _testBtn;
    private readonly InfoBar _probeBar;
    private readonly StackPanel _progressPanel;
    private readonly ProgressBar _progressBar;
    private readonly TextBlock _progressLabel;
    private readonly InfoBar _errorBar;

    public StorageWizardView(StorageWizardViewModel vm)
    {
        _vm = vm;
        Width = 520;

        var root = new StackPanel { Spacing = 12 };

        _currentCaption = new TextBlock
        {
            Text = L.T("smb.wiz.current"),
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
        };
        _currentInfo = new Border
        {
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    _currentCaption,
                    new TextBlock { Text = vm.CurrentLocation, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                },
            },
        };
        root.Children.Add(_currentInfo);

        _modeBox = new ComboBox
        {
            Header = L.T("smb.wiz.mode"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 32,
            ItemsSource = new[]
            {
                L.T("smb.wiz.modeCreate"),
                L.T("smb.wiz.modeConnect"),
                L.T("smb.wiz.modeMigrate"),
            },
            SelectedIndex = vm.SelectedModeIndex,
        };
        AutomationProperties.SetAutomationId(_modeBox, "StorageWizardMode");
        AutomationProperties.SetName(_modeBox, L.T("smb.wiz.mode"));
        _modeBox.SelectionChanged += (_, _) => _vm.SelectedModeIndex = Math.Max(0, _modeBox.SelectedIndex);
        root.Children.Add(_modeBox);

        var pathGrid = new Grid { ColumnSpacing = 8 };
        pathGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _pathBox = new TextBox
        {
            Header = L.T("smb.wiz.targetPath"),
            PlaceholderText = L.T("smb.wiz.targetPlaceholder"),
            Text = vm.TargetPath,
            MinHeight = 32,
        };
        AutomationProperties.SetAutomationId(_pathBox, "StorageWizardPath");
        AutomationProperties.SetName(_pathBox, L.T("smb.wiz.targetPath"));
        _pathBox.TextChanged += (_, _) => _vm.TargetPath = _pathBox.Text;
        pathGrid.Children.Add(_pathBox);

        _browseBtn = new Button
        {
            Content = L.T("smb.wiz.browse"),
            MinHeight = 32,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        AutomationProperties.SetAutomationId(_browseBtn, "StorageWizardBrowse");
        AutomationProperties.SetName(_browseBtn, L.T("smb.wiz.browse"));
        _browseBtn.Click += async (_, _) =>
        {
            try { await _vm.BrowseTargetCommand.ExecuteAsync(null); }
            catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Storage wizard browse failed", ex); }
        };
        Grid.SetColumn(_browseBtn, 1);
        pathGrid.Children.Add(_browseBtn);
        root.Children.Add(pathGrid);

        _credsPanel = new StackPanel { Spacing = 8 };
        _credModeBox = new ComboBox
        {
            Header = L.T("smb.wiz.authMode"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 32,
            ItemsSource = new[]
            {
                L.T("smb.wiz.authCurrent"),
                L.T("smb.wiz.authStored"),
            },
            SelectedIndex = vm.CredentialModeIndex,
        };
        AutomationProperties.SetAutomationId(_credModeBox, "StorageWizardAuthMode");
        AutomationProperties.SetName(_credModeBox, L.T("smb.wiz.authMode"));
        _credModeBox.SelectionChanged += (_, _) => _vm.CredentialModeIndex = Math.Max(0, _credModeBox.SelectedIndex);
        _credsPanel.Children.Add(_credModeBox);

        _credFieldsPanel = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed };
        _userBox = new TextBox { Header = L.T("id.login"), PlaceholderText = L.T("smb.wiz.userHint"), MinHeight = 32 };
        AutomationProperties.SetAutomationId(_userBox, "StorageWizardUsername");
        AutomationProperties.SetName(_userBox, L.T("id.login"));
        _userBox.TextChanged += (_, _) => _vm.Username = _userBox.Text;

        _passBox = new PasswordBox { Header = L.T("id.password"), MinHeight = 32 };
        AutomationProperties.SetAutomationId(_passBox, "StorageWizardPassword");
        AutomationProperties.SetName(_passBox, L.T("id.password"));
        _passBox.PasswordChanged += (_, _) => _vm.Password = _passBox.Password;

        _saveCredsBox = new CheckBox { Content = L.T("smb.wiz.saveCreds"), IsChecked = vm.SaveCredentials, MinHeight = 32 };
        AutomationProperties.SetAutomationId(_saveCredsBox, "StorageWizardSaveCreds");
        AutomationProperties.SetName(_saveCredsBox, L.T("smb.wiz.saveCreds"));
        _saveCredsBox.Checked += (_, _) => _vm.SaveCredentials = true;
        _saveCredsBox.Unchecked += (_, _) => _vm.SaveCredentials = false;

        _credFieldsPanel.Children.Add(_userBox);
        _credFieldsPanel.Children.Add(_passBox);
        _credFieldsPanel.Children.Add(_saveCredsBox);
        _credsPanel.Children.Add(_credFieldsPanel);
        root.Children.Add(_credsPanel);

        _testBtn = new Button
        {
            MinHeight = 32,
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    Helpers.Icons.Create("network"),
                    new TextBlock { Text = L.T("smb.wiz.testAccess"), VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        AutomationProperties.SetAutomationId(_testBtn, "StorageWizardTestAccess");
        AutomationProperties.SetName(_testBtn, L.T("smb.wiz.testAccess"));
        _testBtn.Click += async (_, _) =>
        {
            try { await _vm.TestAccessCommand.ExecuteAsync(null); }
            catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Storage wizard access test failed", ex); }
        };
        root.Children.Add(_testBtn);

        _probeBar = new InfoBar { IsOpen = false, IsClosable = false, IsTabStop = false };
        AutomationProperties.SetAutomationId(_probeBar, "StorageWizardProbeBar");
        root.Children.Add(_probeBar);

        _progressPanel = new StackPanel { Spacing = 4, Visibility = Visibility.Collapsed };
        _progressLabel = new TextBlock { FontSize = 12 };
        _progressBar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 6 };
        AutomationProperties.SetAutomationId(_progressBar, "StorageWizardProgress");
        _progressPanel.Children.Add(_progressLabel);
        _progressPanel.Children.Add(_progressBar);
        root.Children.Add(_progressPanel);

        _errorBar = new InfoBar { IsOpen = false, IsClosable = false, Severity = InfoBarSeverity.Error, IsTabStop = false };
        AutomationProperties.SetAutomationId(_errorBar, "StorageWizardErrorBar");
        root.Children.Add(_errorBar);

        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 12, 0) };

        Loaded += (_, _) => ApplyTheme();
        ActualThemeChanged += (_, _) => ApplyTheme();
        ApplyTheme();

        _vm.PropertyChanged += (_, _) => DispatcherQueue.TryEnqueue(SyncFromVm);
        SyncFromVm();
    }

    private void ApplyTheme()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        _currentInfo.Background = Helpers.Bind.ThemeBrush("CardBackgroundFillColorDefaultBrush", dark);
        _currentInfo.BorderBrush = Helpers.Bind.ThemeBrush("CardStrokeColorDefaultBrush", dark);
        var secondary = Helpers.Bind.ThemeBrush("TextFillColorSecondaryBrush", dark);
        _currentCaption.Foreground = secondary;
        _progressLabel.Foreground = secondary;
    }

    private void SyncFromVm()
    {
        if (_pathBox.Text != _vm.TargetPath) _pathBox.Text = _vm.TargetPath;
        if (_credModeBox.SelectedIndex != _vm.CredentialModeIndex) _credModeBox.SelectedIndex = _vm.CredentialModeIndex;
        if (_userBox.Text != _vm.Username) _userBox.Text = _vm.Username;

        _credsPanel.Visibility = _vm.ShowCredentialsSection ? Visibility.Visible : Visibility.Collapsed;
        _credFieldsPanel.Visibility = _vm.UseSeparateCredentials ? Visibility.Visible : Visibility.Collapsed;

        _modeBox.IsEnabled = !_vm.IsBusy;
        _pathBox.IsEnabled = !_vm.IsBusy;
        _browseBtn.IsEnabled = !_vm.IsBusy;
        _credModeBox.IsEnabled = !_vm.IsBusy;
        _userBox.IsEnabled = !_vm.IsBusy;
        _passBox.IsEnabled = !_vm.IsBusy;
        _saveCredsBox.IsEnabled = !_vm.IsBusy;
        _testBtn.IsEnabled = !_vm.IsBusy;

        _progressPanel.Visibility = _vm.IsBusy && _vm.ProgressPercent > 0 ? Visibility.Visible : Visibility.Collapsed;
        _progressBar.Value = _vm.ProgressPercent;
        _progressLabel.Text = _vm.ProgressPhase;

        if (!string.IsNullOrWhiteSpace(_vm.ProbeMessage))
        {
            _probeBar.Message = _vm.ProbeMessage;
            _probeBar.Severity = _vm.ProbeSucceeded ? InfoBarSeverity.Success : InfoBarSeverity.Informational;
            _probeBar.IsOpen = true;
        }
        else _probeBar.IsOpen = false;

        if (!string.IsNullOrWhiteSpace(_vm.ErrorMessage))
        {
            _errorBar.Message = _vm.ErrorMessage;
            _errorBar.IsOpen = true;
        }
        else _errorBar.IsOpen = false;
    }
}

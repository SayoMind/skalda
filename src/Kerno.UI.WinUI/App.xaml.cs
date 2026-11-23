using Kerno.Core;
using Kerno.Core.Storage;
using Kerno.UI.WinUI.Services;
using Kerno.ViewModels;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;

namespace Kerno.UI.WinUI;

public partial class App : Application
{
    private MainWindow? _window;
    private SettingsStore _store = null!;
    private AppSettings _settings = null!;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => CrashLog.Write(e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var options = LaunchOptions.Parse(Environment.GetCommandLineArgs().Skip(1).ToList());
        _store = SettingsStore.InDirectory(options.SettingsDir ?? SettingsStore.DefaultDirectory);
        _settings = _store.Load();
        OpenWindow(VaultLauncher.ChooseVaultPath(options, _settings));
        if (options.ImportPath is { } import && _window is not null)
        {
            var vm = _window.ViewModel;
            _window.DispatcherQueue.TryEnqueue(() => vm.ImportFrom(Path.GetFullPath(import)));
        }
    }

    /// <summary>Opens a window on a vault. If it cannot be opened, falls back to the default vault and says why.</summary>
    private void OpenWindow(string vaultPath)
    {
        string? error = null;
        Workspace ws;
        try
        {
            ws = VaultLauncher.Open(vaultPath, _settings);
        }
        catch (Exception ex) when (ex is VaultFormatException or IOException or UnauthorizedAccessException or SqliteException)
        {
            CrashLog.Write(ex);
            if (string.Equals(Path.GetFullPath(vaultPath), Path.GetFullPath(Vault.DefaultPath), StringComparison.OrdinalIgnoreCase)) throw;
            error = $"Could not open \"{vaultPath}\": {ex.Message}";
            ws = VaultLauncher.Open(Vault.DefaultPath, _settings);
        }

        var dialogs = new DialogService();
        var vm = new MainViewModel(ws, _settings, _store, dialogs);
        if (error is not null) vm.ShowError(error);
        vm.VaultSwitchRequested += (_, path) =>
        {
            var old = _window;
            OpenWindow(path);
            old?.Close();
        };

        _window = new MainWindow(vm, dialogs);
        _window.Activate();
    }
}

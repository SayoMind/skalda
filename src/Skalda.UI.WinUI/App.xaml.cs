using Skalda.Core;
using Skalda.Core.Diagnostics;
using Skalda.Core.Localization;
using Skalda.Core.Storage;
using Skalda.UI.WinUI.Services;
using Skalda.ViewModels;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;

namespace Skalda.UI.WinUI;

public partial class App : Application
{
    private MainWindow? _window;
    private SettingsStore _store = null!;
    private AppSettings _settings = null!;
    private LaunchOptions _options = null!;
    private ILocalizationService _loc = null!;
    private readonly Queue<DateTime> _recentErrors = new();

    public App()
    {
        // Fast headless exit for elevated UAC firewall helper BEFORE initializing WinUI XAML / WindowsAppSDK UI.
        try
        {
            var earlyArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
            if (TryHandleFirewallConfigureCli(earlyArgs, out var fwExit))
            {
                Environment.Exit(fwExit);
                return;
            }
        }
        catch (Exception ex) { Log.Error("Elevated firewall CLI failed", ex); Environment.Exit(1); return; }

        // The application theme can only be chosen here. Starting in the saved theme keeps menus, dialogs and every resource
        // resolved at load time consistent with the window (a light window on a dark Windows used to get dark menus and white
        // text in some boxes). Later switches are applied to the window root and to every dialog.
        try
        {
            var opts = LaunchOptions.Parse(Environment.GetCommandLineArgs().Skip(1).ToList());
            var theme = SettingsStore.InDirectory(opts.SettingsDir ?? SettingsStore.DefaultDirectory).Load().Theme;
            var isDark = Services.SystemThemeService.ResolveIsDark(theme);
            RequestedTheme = isDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
            Helpers.PageSurface.SetTheme(isDark);
        }
        catch (Exception ex) { Log.Warning("Could not read the saved theme at start", ex); }
        InitializeComponent();
        // Global safety nets. Everything is logged; a UI-thread exception keeps the app alive when it can and is shown in the
        // window's error bar instead of the window silently disappearing.
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Fatal($"Unhandled exception (terminating: {e.IsTerminating})", e.ExceptionObject as Exception);
        // last chance at shutdown (logoff, Task Manager "End task" sends WM_CLOSE first; a kill skips this)
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { _window?.ViewModel.PrepareForCloseOrSwitch("process exit"); }
            catch (Exception ex) { Log.Warning("Saving at process exit failed", ex); }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        var ex = e.Exception;
        // A storm of errors means the UI is broken beyond repair: let the process end (after logging) instead of looping.
        var now = DateTime.UtcNow;
        _recentErrors.Enqueue(now);
        while (_recentErrors.Count > 0 && now - _recentErrors.Peek() > TimeSpan.FromMinutes(1)) _recentErrors.Dequeue();
        var recoverable = _window is not null && _recentErrors.Count <= 10;
        Log.Write(recoverable ? LogLevel.Error : LogLevel.Fatal, $"Unhandled UI exception ({(recoverable ? "kept running" : "terminating")}): {e.Message}", ex);
        if (!recoverable) return;
        e.Handled = true;
        try
        {
            var message = L.T("error.unexpected", ex?.Message ?? e.Message);
            _window!.DispatcherQueue.TryEnqueue(() => _window?.ViewModel.ShowError(message));
        }
        catch (Exception inner) { Log.Error("Could not show the error to the user", inner); }
    }

    /// <summary>
    /// Built-in WinUI texts (text box menus, date pickers…) follow this override; controls created after a switch use the
    /// new language. Failing to set it only leaves those built-in texts in the Windows language.
    /// </summary>
    internal static void ApplyWinUiLanguage(string tag)
    {
        try { Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = tag; }
        catch (Exception ex) { Log.Warning($"Could not set the WinUI language override to {tag}", ex); }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var cliArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (TryHandleFirewallConfigureCli(cliArgs, out var exitCode))
        {
            Environment.Exit(exitCode);
            return;
        }
        var options = _options = LaunchOptions.Parse(cliArgs);
        var settingsDir = options.SettingsDir ?? SettingsStore.DefaultDirectory;
        // logs live next to settings.json: %LOCALAPPDATA%\Skalda\logs, or the private folder a test passes with --settings-dir
        Log.Directory = Path.Combine(Path.GetFullPath(settingsDir), "logs");
        _store = SettingsStore.InDirectory(settingsDir);
        _settings = _store.Load();
        Helpers.ThemeResolver.ApplyAccent(_settings.Appearance.AccentTheme);
        // First start: the saved language is "auto", so the system language is detected. --language overrides it for one run.
        _loc = L.Service = new LocalizationService(options.Language ?? _settings.Language);
        ApplyWinUiLanguage(_loc.LanguageTag);
        Log.Context = () => $"language={L.Service.LanguageTag} theme={_settings.Theme} backdrop={_settings.Appearance.Backdrop} gradient={(_settings.Appearance.Gradient.Enabled ? "on" : "off")}";
        Log.Info($"Skalda {Log.Version} started ({System.Runtime.InteropServices.RuntimeInformation.OSDescription}, {L.Service.LanguageTag})");
        _resolver = new UserVaultResolver(settingsDir, options, _settings);
        OpenWindowForCurrentUser();
        if (options.ImportPath is { } import && _window is not null)
        {
            var vm = _window.ViewModel;
            _window.DispatcherQueue.TryEnqueue(() => vm.ImportFrom(Path.GetFullPath(import)));
        }
    }

    private UserVaultResolver _resolver = null!;
    private readonly Services.WindowsSmbConnector _smbConnector = new();

    private Skalda.Core.Identity.IdentityService NewIdentity() => new(
        Path.Combine(Path.GetDirectoryName(_resolver.GlobalStore.Path)!, "profiles.json"), new DpapiSecretProtector(), new WindowsDomainProvider());

    /// <summary>
    /// Opens the window of the person signed in: their own vault (Users\&lt;folder&gt;\Default), settings, open tabs,
    /// language and theme. Nobody signed in uses the shared settings and, until someone adopts it, the existing vault.
    /// </summary>
    private void OpenWindowForCurrentUser(string? vaultOverride = null)
    {
        var identity = NewIdentity();
        var target = _resolver.For(identity.Current);
        _store = target.Store;
        _settings = _store.Load();
        // --language wins for the whole run (tests); otherwise each person keeps their own language
        if (_options.Language is null) _loc.SetLanguage(_settings.Language);
        ApplyWinUiLanguage(_loc.LanguageTag);
        OpenWindow(vaultOverride ?? target.VaultPath, identity, target.Key);
    }

    /// <summary>Opens a window on a vault. If it cannot be opened, falls back to the default vault and says why.</summary>
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int ShowOpenError(IntPtr owner, string message, string title, uint flags);

    private void OpenWindow(string vaultPath, Skalda.Core.Identity.IdentityService identity, string userKey)
    {
        string? error = null;
        Workspace ws;
        try
        {
            ws = VaultLauncher.Open(vaultPath, _settings, seedDemo: !_options.NoDemo, smbConnector: _smbConnector);
        }
        catch (Exception ex) when (ex is VaultFormatException or IOException or UnauthorizedAccessException or SqliteException or System.Text.Json.JsonException)
        {
            Log.Error($"Could not open the vault {vaultPath}", ex);
            var fallback = _resolver.Router.ResolveKey(userKey);
            error = L.T("error.openVault", vaultPath, ex.Message);
            if (string.Equals(Skalda.Core.Storage.StoragePathHelper.Normalize(vaultPath), Skalda.Core.Storage.StoragePathHelper.Normalize(fallback), StringComparison.OrdinalIgnoreCase))
            {
                if (!Skalda.Core.Storage.Vault.IsDatabaseCorruption(ex))
                {
                    ShowOpenError(IntPtr.Zero, error, "Skalda", 0x10);
                    Exit();
                    return;
                }
                var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
                var backupDir = $"{fallback}.corrupt-{stamp}";
                try
                {
                    if (Directory.Exists(fallback))
                        Directory.Move(fallback, backupDir);
                }
                catch (Exception moveEx)
                {
                    Log.Warning($"Could not move corrupt vault '{fallback}' to '{backupDir}': {moveEx.Message}");
                    fallback = Path.Combine(Path.GetDirectoryName(fallback) ?? Path.GetTempPath(), $"Recovery-{stamp}");
                }
            }
            ws = VaultLauncher.Open(fallback, _settings, seedDemo: !_options.NoDemo, smbConnector: _smbConnector);
        }

        if (ws.Vault.StorageProvider is Skalda.Core.Storage.LocalDiskStorageProvider { RecoveredMetadata: true })
        {
            error = L.T("vault.recoveredMetadata");
            Log.Warning(error);
        }
        var dialogs = new DialogService();
        var firewall = new WindowsFirewallCoordinator();
        var dispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        Skalda.Core.Saving.ISaveScheduler? saveScheduler = dispatcherQueue is not null
            ? new DispatcherQueueSaveScheduler(dispatcherQueue)
            : null;
        Action<Action>? dispatchUi = dispatcherQueue is not null
            ? action =>
            {
                if (dispatcherQueue.HasThreadAccess) action();
                else dispatcherQueue.TryEnqueue(() => action());
            }
            : null;
        var vm = new MainViewModel(
            ws, _settings, _store, dialogs, _loc, identity,
            saveScheduler: saveScheduler,
            smbConnector: _smbConnector,
            firewall: firewall,
            elevateFirewallAsync: WindowsFirewallCoordinator.RequestElevatedConfigureAsync,
            elevateFirewallDetailedAsync: WindowsFirewallCoordinator.RequestElevatedConfigureDetailedAsync,
            dispatchUi: dispatchUi);
        if (_options.Language is not null) vm.Settings.CliLanguageOverride = _loc.LanguageTag;
        if (error is not null) vm.ShowError(error);
        vm.VaultSwitchRequested += (_, path) =>
        {
            // a folder opened by hand becomes this person's vault
            _resolver.Router.Bind(identity.Current, path);
            Reopen(() => OpenWindow(path, identity, userKey));
        };
        vm.UserSwitchRequested += (_, _) => SwitchUser(vm, identity);

        _window = new MainWindow(vm, dialogs, _options);
        _window.Activate();
    }

    internal static bool TryHandleFirewallConfigureCli(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (!args.Any(a => string.Equals(a, "--configure-firewall", StringComparison.OrdinalIgnoreCase)))
            return false;

        var port = WindowsFirewallCoordinator.DefaultP2PTcpPort;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--port", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(args[i + 1], out var parsed) && parsed is >= 1024 and <= 65535)
            {
                port = parsed;
            }

        }

        if (string.IsNullOrWhiteSpace(Log.Directory))
            Log.Directory = Path.Combine(SettingsStore.DefaultDirectory, "logs");

        var exePath = Skalda.Core.P2P.Firewall.FirewallPolicy.ExecutableForConfiguration(args);
        if (exePath is null) { exitCode = 2; return true; }
        var res = new WindowsFirewallCoordinator().TryConfigureRules(exePath, port);
        if (res.Success)
            Log.Info($"[P2P][Firewall] CLI configured inbound TCP {port} & UDP 5353 rules for '{exePath}' (status={res.ResultingStatus}).");
        else
            Log.Warning($"[P2P][Firewall] CLI failed to configure rules for '{exePath}': {res.ErrorMessage ?? res.ResultingStatus.ToString()}");
        exitCode = res.Success ? 0 : 1;
        return true;
    }

    /// <summary>
    /// Another person signed in (or the current one signed out). Unsaved edits were written and the vault is closed with
    /// a WAL checkpoint when the old window closes; the new window opens the person's vault. When both share the vault
    /// (the first sign-in adopts the existing one) the window stays and only the settings file changes.
    /// </summary>
    private void SwitchUser(MainViewModel vm, Skalda.Core.Identity.IdentityService identity)
    {
        var target = _resolver.For(identity.Current);
        Log.Info($"Signed-in user changed to {target.Key}");
        if (string.Equals(Skalda.Core.Storage.StoragePathHelper.Normalize(target.VaultPath), Skalda.Core.Storage.StoragePathHelper.Normalize(vm.VaultPath), StringComparison.OrdinalIgnoreCase))
        {
            _store = target.Store;
            vm.UseSettingsStore(target.Store);
            return;
        }
        Reopen(() => OpenWindowForCurrentUser());
    }

    /// <summary>
    /// Flushes and detaches all active editors from the old vault first, opens the new window, and then closes the old one
    /// so delayed XAML LostFocus/Unloaded events during window teardown can never touch a closed SqliteConnection.
    /// </summary>
    private void Reopen(Action open)
    {
        var old = _window;
        old?.DispatcherQueue.TryEnqueue(() =>
        {
            try { old.PrepareForClose("profile-switch"); } catch (Exception ex) { Log.Warning("Flushing before the switch failed", ex); }
            open();
            old.Close();
        });
    }
}

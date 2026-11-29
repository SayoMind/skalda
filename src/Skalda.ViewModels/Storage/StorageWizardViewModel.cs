using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core;
using Skalda.Core.Localization;
using Skalda.Core.Storage;
using Skalda.Core.Storage.Smb;

namespace Skalda.ViewModels.Storage;

public enum StorageWizardMode
{
    CreateSmb,
    ConnectSmb,
    MigrateCurrent,
}

public sealed record StorageWizardResult(
    string TargetPath,
    StorageLocationKind TargetKind,
    SmbCredentialMode CredentialMode,
    string? Username);

/// <summary>
/// View model for the Settings → Storage wizard: create a new SMB vault, connect to an existing
/// SMB/Samba share (current Windows/Samba AD session or stored credentials), or migrate the current
/// workspace between local disk and an SMB share with R/W verification and progress reporting.
/// </summary>
public sealed partial class StorageWizardViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly ISmbSessionConnector _connector;

    public StorageWizardViewModel(MainViewModel main, ISmbSessionConnector? connector = null)
    {
        _main = main;
        _connector = connector ?? NullSmbSessionConnector.Instance;
        CurrentLocation = main.VaultPath;
        IsCurrentSmb = main.IsSmbVault;
        // Default migration target suggestion: if current is SMB, suggest local; otherwise SMB mode.
        SelectedModeIndex = 0;
        CredentialModeIndex = 0;
    }

    public string CurrentLocation { get; }
    public bool IsCurrentSmb { get; }

    /// <summary>0 = Create on SMB, 1 = Connect to SMB, 2 = Migrate current workspace.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Mode), nameof(IsSmbTarget), nameof(ShowCredentialsSection), nameof(ActionLabel))]
    public partial int SelectedModeIndex { get; set; }

    public StorageWizardMode Mode => SelectedModeIndex switch
    {
        1 => StorageWizardMode.ConnectSmb,
        2 => StorageWizardMode.MigrateCurrent,
        _ => StorageWizardMode.CreateSmb,
    };

    /// <summary>0 = Current Windows / Samba AD session, 1 = Separate credentials.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CredentialMode), nameof(UseSeparateCredentials))]
    public partial int CredentialModeIndex { get; set; }

    public SmbCredentialMode CredentialMode =>
        CredentialModeIndex == 1 ? SmbCredentialMode.StoredCredentials : SmbCredentialMode.CurrentSession;

    public bool UseSeparateCredentials => CredentialMode == SmbCredentialMode.StoredCredentials;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSmbTarget), nameof(ShowCredentialsSection), nameof(CanRun))]
    public partial string TargetPath { get; set; } = "";

    [ObservableProperty] public partial string Username { get; set; } = "";
    [ObservableProperty] public partial string Password { get; set; } = "";
    [ObservableProperty] public partial bool SaveCredentials { get; set; } = true;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanRun))] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial double ProgressPercent { get; set; }
    [ObservableProperty] public partial string ProgressPhase { get; set; } = "";
    [ObservableProperty] public partial string? ProbeMessage { get; set; }
    [ObservableProperty] public partial bool ProbeSucceeded { get; set; }
    [ObservableProperty] public partial string? ErrorMessage { get; set; }

    public bool IsSmbTarget => Mode != StorageWizardMode.MigrateCurrent || _connector.IsNetworkPath(TargetPath) || StoragePathHelper.IsNetworkOrUncPath(TargetPath);
    public bool ShowCredentialsSection => IsSmbTarget;
    public bool CanRun => !IsBusy && !string.IsNullOrWhiteSpace(TargetPath);

    public string ActionLabel => Mode switch
    {
        StorageWizardMode.CreateSmb => L.T("smb.wiz.createBtn"),
        StorageWizardMode.ConnectSmb => L.T("smb.wiz.connectBtn"),
        _ => L.T("smb.wiz.migrateBtn"),
    };

    public StorageWizardResult? CompletedResult { get; private set; }

    [RelayCommand]
    private async Task BrowseTargetAsync()
    {
        var picked = await _main.Dialogs.PickFolderAsync(L.T("smb.wiz.pickTarget"));
        if (picked is not null)
        {
            TargetPath = picked;
            if (_connector.HasSavedCredentials(picked))
            {
                CredentialModeIndex = 1;
                Username = _connector.GetSavedUsername(picked) ?? Username;
            }
        }
    }

    [RelayCommand]
    public async Task TestAccessAsync()
    {
        ErrorMessage = null;
        ProbeMessage = null;
        ProbeSucceeded = false;
        if (string.IsNullOrWhiteSpace(TargetPath))
        {
            ErrorMessage = L.T("smb.err.emptyPath");
            return;
        }

        IsBusy = true;
        try
        {
            var probe = await StorageMigrationService.ProbeTargetAsync(
                TargetPath,
                _connector,
                CredentialMode,
                Username,
                Password,
                saveCredentials: false);

            if (!probe.Reachable)
            {
                ErrorMessage = L.T("smb.err.unreachable", probe.ErrorMessage ?? "");
                return;
            }
            if (!probe.CanRead || !probe.CanWrite)
            {
                ErrorMessage = L.T("smb.err.noWrite", probe.ErrorMessage ?? "");
                return;
            }
            if (probe.HasActiveLock && probe.ActiveLock is { } lk)
            {
                ProbeSucceeded = true;
                ProbeMessage = L.T("smb.probe.locked", lk.User, lk.Machine);
                return;
            }

            ProbeSucceeded = true;
            var resolved = probe.ResolvedUncPath is { Length: > 0 } u ? $" ({u})" : "";
            ProbeMessage = probe.VaultExists
                ? L.T("smb.probe.okExisting", resolved)
                : L.T("smb.probe.okEmpty", resolved);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<bool> ExecuteAsync(CancellationToken ct = default)
    {
        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(TargetPath))
        {
            ErrorMessage = L.T("smb.err.emptyPath");
            return false;
        }

        var path = StoragePathHelper.Normalize(TargetPath);
        var isSmb = Mode != StorageWizardMode.MigrateCurrent || _connector.IsNetworkPath(path) || StoragePathHelper.IsNetworkOrUncPath(path);
        var kind = isSmb ? StorageLocationKind.SmbNetwork : StorageLocationKind.LocalDisk;

        IsBusy = true;
        ProgressPercent = 0;
        ProgressPhase = L.T("smb.wiz.checking");

        try
        {
            if (isSmb)
            {
                var conn = await Task.Run(() => _connector.Connect(path, CredentialMode, Username, Password, SaveCredentials && CredentialMode == SmbCredentialMode.StoredCredentials), ct);
                if (!conn.Success)
                {
                    ErrorMessage = L.T("smb.err.authFailed", conn.ErrorMessage ?? "");
                    return false;
                }
            }

            if (Mode == StorageWizardMode.CreateSmb)
            {
                var probe = await StorageMigrationService.ProbeTargetAsync(path, _connector, CredentialMode, Username, Password, saveCredentials: false, ct);
                if (!probe.Reachable || !probe.CanWrite)
                {
                    ErrorMessage = L.T("smb.err.noWrite", probe.ErrorMessage ?? "");
                    return false;
                }
                if (probe.VaultExists)
                {
                    ErrorMessage = L.T("smb.err.alreadyExists");
                    return false;
                }

                ProgressPhase = L.T("smb.wiz.creating");
                ProgressPercent = 50;
                var provider = new SmbNetworkStorageProvider(path, _connector, CredentialMode, Username, Password);
                using (var ws = Workspace.Create(provider, Path.GetFileName(path) is { Length: > 0 } n ? n : "Skalda"))
                {
                    VaultLauncher.SeedWelcome(ws);
                }
                ProgressPercent = 100;
            }
            else if (Mode == StorageWizardMode.ConnectSmb)
            {
                var probe = await StorageMigrationService.ProbeTargetAsync(path, _connector, CredentialMode, Username, Password, saveCredentials: false, ct);
                if (!probe.Reachable)
                {
                    ErrorMessage = L.T("smb.err.unreachable", probe.ErrorMessage ?? "");
                    return false;
                }
                if (!probe.VaultExists)
                {
                    ErrorMessage = L.T("smb.err.noVault");
                    return false;
                }
                if (probe.HasActiveLock && probe.ActiveLock is { } lk)
                {
                    ErrorMessage = L.T("smb.probe.locked", lk.User, lk.Machine);
                    return false;
                }
                ProgressPercent = 100;
            }
            else // MigrateCurrent
            {
                _main.AutoSave.FlushNow("storage migration");
                _main.FlushAllEditors();

                var progress = new Progress<StorageTransferProgress>(p =>
                {
                    ProgressPhase = L.T(p.PhaseKey);
                    ProgressPercent = p.TotalBytes > 0
                        ? Math.Clamp(p.CopiedBytes * 100.0 / p.TotalBytes, 5, 99)
                        : (p.TotalItems > 0 ? p.CompletedItems * 100.0 / p.TotalItems : 50);
                });

                await StorageMigrationService.MigrateWorkspaceAsync(
                    _main.Workspace,
                    path,
                    kind,
                    _connector,
                    CredentialMode,
                    Username,
                    Password,
                    SaveCredentials && CredentialMode == SmbCredentialMode.StoredCredentials,
                    progress: progress,
                    ct: ct);

                ProgressPercent = 100;
            }

            CompletedResult = new StorageWizardResult(path, kind, CredentialMode, Username);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SmbLockException or VaultFormatException)
        {
            ErrorMessage = ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }
}

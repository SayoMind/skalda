using Skalda.Core;
using Skalda.Core.Identity;
using Skalda.Core.Localization;

namespace Skalda.ViewModels.Tests;

public sealed class FakeClock : IClock
{
    public long NowMs { get; set; } = 1_800_000_000_000;
}

public sealed class FakeDialogs : IDialogService
{
    public bool ConfirmResult { get; set; } = true;
    public string? PromptResult { get; set; }
    public string? FolderResult { get; set; }
    public List<string> Confirmations { get; } = [];

    public Task<bool> ConfirmAsync(string title, string message, string confirmText) { Confirmations.Add(title); return Task.FromResult(ConfirmResult); }
    public Task<string?> PromptAsync(string title, string initialText) => Task.FromResult(PromptResult);
    public Task<string?> PickFolderAsync(string title) => Task.FromResult(FolderResult);
    public string? FileResult { get; set; }
    public Task<string?> PickFileAsync(string title, IReadOnlyList<string> extensions) => Task.FromResult(FileResult);
    public List<string> FilesResult { get; set; } = [];
    public Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<string> extensions) => Task.FromResult<IReadOnlyList<string>>(FilesResult);
    public List<string> ChooseTitles { get; } = [];
    public string? SaveResult { get; set; }
    public Task<string?> PickSaveFileAsync(string title, string suggestedName, string extension) => Task.FromResult(SaveResult);
    public string? ChooseResult { get; set; }
    public Task<string?> ChooseAsync(string title, IReadOnlyList<(string Id, string Label)> items) { ChooseTitles.Add(title); return Task.FromResult(ChooseResult ?? (items.Count > 0 ? items[0].Id : null)); }
    public ProfileForm? ProfileFormResult { get; set; }
    public int ProfileFormShown { get; private set; }
    public Task<ProfileForm?> ShowProfileFormAsync(IReadOnlyList<string> avatars) { ProfileFormShown++; return Task.FromResult(ProfileFormResult); }
    public string? TemplateResult { get; set; }
    public Task<string?> ChooseTemplateAsync(IReadOnlyList<Skalda.Core.Content.StarterTemplate> templates) => Task.FromResult(TemplateResult);
    public List<string> OpenedFolders { get; } = [];
    public void OpenFolder(string path) => OpenedFolders.Add(path);
    public string? Clipboard { get; private set; }
    public void CopyText(string text) => Clipboard = text;
    public int ProfileEditorShown { get; private set; }
    public Skalda.ViewModels.Identity.ProfileEditorViewModel? LastProfileEditor { get; private set; }
    public Task ShowProfileEditorAsync(Skalda.ViewModels.Identity.ProfileEditorViewModel editor) { ProfileEditorShown++; LastProfileEditor = editor; return Task.CompletedTask; }
    public string? PinResult { get; set; }
    public Queue<string> PinAttempts { get; } = new();
    public List<string> PinErrors { get; } = [];

    public Task<string?> PromptPinAsync(string title, Func<string, string?>? validate = null)
    {
        if (PinAttempts.Count == 0 || validate is null)
            return Task.FromResult(PinResult);

        while (PinAttempts.Count > 0)
        {
            var attempt = PinAttempts.Dequeue();
            var error = validate(attempt);
            if (error is null) return Task.FromResult<string?>(attempt);
            PinErrors.Add(error);
        }
        return Task.FromResult<string?>(null);
    }

    public Skalda.Core.Databases.Transfer.DatabaseExportOptions? DatabaseExportResult { get; set; }
    public Task<Skalda.Core.Databases.Transfer.DatabaseExportOptions?> ShowDatabaseExportAsync(string databaseTitle, bool canIncludeAttachments) =>
        Task.FromResult(DatabaseExportResult);

    public Skalda.Core.Databases.Transfer.DatabaseImportOptions? DatabaseImportMappingResult { get; set; }
    public bool CancelDatabaseImport { get; set; }
    public Skalda.ViewModels.Databases.DatabaseImportMappingViewModel? LastImportMappingVm { get; private set; }
    public Task<Skalda.Core.Databases.Transfer.DatabaseImportOptions?> ShowDatabaseImportMappingAsync(Skalda.ViewModels.Databases.DatabaseImportMappingViewModel vm)
    {
        LastImportMappingVm = vm;
        return Task.FromResult<Skalda.Core.Databases.Transfer.DatabaseImportOptions?>(
            CancelDatabaseImport ? null : (DatabaseImportMappingResult ?? vm.BuildOptions()));
    }

    public Skalda.ViewModels.Storage.StorageWizardResult? StorageWizardResult { get; set; }
    public Task<Skalda.ViewModels.Storage.StorageWizardResult?> ShowStorageWizardAsync(Skalda.ViewModels.Storage.StorageWizardViewModel vm) =>
        Task.FromResult(StorageWizardResult);
}

/// <summary>A main view model over a fresh temp vault and settings folder.</summary>
public sealed class Harness : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "skalda-vm-tests", Guid.NewGuid().ToString("N"));
    public string VaultDir => Path.Combine(Root, "vault");
    public string SettingsDir => Path.Combine(Root, "settings");
    public FakeClock Clock { get; } = new();
    public FakeDialogs Dialogs { get; } = new();
    public SettingsStore Store { get; }
    public AppSettings Settings { get; private set; }
    public MainViewModel Main { get; private set; }
    /// <summary>This harness's own language service (the global one is shared by parallel tests).</summary>
    public ILocalizationService Loc { get; } = new LocalizationService("en-US");

    public Harness(IDomainProvider? domain = null, Skalda.Core.Saving.ISaveScheduler? scheduler = null, string? root = null)
    {
        _domain = domain;
        _scheduler = scheduler;
        if (root is not null) Root = root;
        Store = SettingsStore.InDirectory(SettingsDir);
        Settings = Store.Load();
        Main = Create();
    }

    private readonly IDomainProvider? _domain;
    private readonly Skalda.Core.Saving.ISaveScheduler? _scheduler;

    private MainViewModel Create() => new(VaultLauncher.Open(VaultDir, Settings, Clock), Settings, Store, Dialogs, Loc,
        new IdentityService(Path.Combine(SettingsDir, "profiles.json"), new PlainSecretProtector(), _domain), _scheduler);

    /// <summary>Closes the window state and reopens it from disk (simulates an app restart).</summary>
    public void Restart()
    {
        Main.Dispose();
        Settings = Store.Load();
        Main = Create();
    }

    public void Dispose()
    {
        Main.Dispose();
        try { Directory.Delete(Root, true); } catch (IOException) { }
    }
}

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core.Localization;
using Skalda.ViewModels.Layout;

namespace Skalda.ViewModels.Settings;

public enum SettingsCategoryId { General, Appearance, Accounts, Storage, Collaboration, Calendar, Ai, About }

/// <summary>One entry of the left menu. <paramref name="TitleKey"/> is a dictionary key.</summary>
/// <summary>One entry of the settings menu. Its title follows the interface language (<see cref="Refresh"/>).</summary>
public sealed class SettingsCategory(SettingsCategoryId id, string titleKey, string glyph) : ObservableObject
{
    public SettingsCategoryId Id { get; } = id;
    public string TitleKey { get; } = titleKey;
    public string Glyph { get; } = glyph;
    public string Title => L.T(TitleKey);
    public void Refresh() => OnPropertyChanged(nameof(Title));
    public override string ToString() => Title;
}

/// <summary>One row of the language picker. <see cref="Tag"/> is <c>auto</c> for "follow the system".</summary>
public sealed record LanguageOption(string Tag, string NativeName, string EnglishName, bool IsSelected)
{
    public string Check => IsSelected ? "" : "";
    public string DisplayLabel => Tag.Equals(LocalizationService.Auto, StringComparison.OrdinalIgnoreCase)
        || string.Equals(NativeName, EnglishName, StringComparison.OrdinalIgnoreCase)
        ? NativeName
        : $"{NativeName} — {EnglishName}";
    public override string ToString() => DisplayLabel;
}

/// <summary>
/// The settings hub. Every change is written to <c>settings.json</c> at once and applied at once (theme, language, layout),
/// without touching the open tabs. Features that do not exist yet (LAN collaboration, calendar reminders, AI) only
/// store their preferences.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly AppSettings _s;
    private readonly ILocalizationService _loc;

    internal SettingsViewModel(MainViewModel main, AppSettings settings, ILocalizationService loc)
    {
        _main = main;
        _s = settings;
        _loc = loc;
        Categories =
        [
            new(SettingsCategoryId.General, "cat.general", ""),
            new(SettingsCategoryId.Appearance, "cat.appearance", ""),
            new(SettingsCategoryId.Accounts, "cat.accounts", ""),
            new(SettingsCategoryId.Storage, "cat.storage", ""),
            new(SettingsCategoryId.Collaboration, "cat.p2p", ""),
            new(SettingsCategoryId.About, "cat.about", ""),
        ];
        _selected = Categories[0];
        RebuildLanguages();
        LoadMyThemes();
    }

    public MainViewModel Main => _main;
    public IReadOnlyList<SettingsCategory> Categories { get; }

    // ------------------------------------------------------------------ navigation

    [ObservableProperty] public partial bool IsOpen { get; set; }

    private SettingsCategory _selected;
    public SettingsCategory SelectedCategory
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                if (IsOpen && _selected.Id == SettingsCategoryId.Collaboration)
                    P2P.RefreshFirewallStatus();
                foreach (var n in new[] { nameof(IsGeneral), nameof(IsAppearance), nameof(IsAccounts), nameof(IsStorage), nameof(StorageStatus), nameof(IsCollaboration), nameof(IsCalendar), nameof(IsAi), nameof(IsAbout), nameof(SelectedTitle) })
                    OnPropertyChanged(n);
            }
        }
    }

    public bool IsGeneral => _selected.Id == SettingsCategoryId.General;
    public bool IsAppearance => _selected.Id == SettingsCategoryId.Appearance;
    public bool IsAccounts => _selected.Id == SettingsCategoryId.Accounts;
    public bool IsStorage => _selected.Id == SettingsCategoryId.Storage;
    public bool IsCollaboration => _selected.Id == SettingsCategoryId.Collaboration;
    public bool IsCalendar => _selected.Id == SettingsCategoryId.Calendar;
    public bool IsAi => _selected.Id == SettingsCategoryId.Ai;
    public bool IsAbout => _selected.Id == SettingsCategoryId.About;
    public string SelectedTitle => _selected.Title;

    /// <summary>Zero placeholder sections remain in navigation; every visible category is 100% functional.</summary>
    public bool ShowNotAvailable => false;

    [RelayCommand]
    public void Open(SettingsCategoryId? category = null)
    {
        if (category is { } c && Categories.FirstOrDefault(x => x.Id == c) is { } found)
            SelectedCategory = found;
        P2P.RefreshFirewallStatus();
        RefreshLocalized();
        IsOpen = true;
    }

    [RelayCommand] public void Close() => IsOpen = false;

    [RelayCommand]
    private void SelectCategory(SettingsCategory category)
    {
        SelectedCategory = category;
        OnPropertyChanged(nameof(ShowNotAvailable));
    }

    partial void OnIsOpenChanged(bool value) { if (value) OnPropertyChanged(nameof(ShowNotAvailable)); }

    // ------------------------------------------------------------------ language

    public ObservableCollection<LanguageOption> Languages { get; } = [];

    private string _languageQuery = "";
    public string LanguageQuery
    {
        get => _languageQuery;
        set { if (SetProperty(ref _languageQuery, value ?? "")) RebuildLanguages(); }
    }

    public bool HasNoLanguages => Languages.Count == 0;

    public LanguageOption? SelectedLanguageOption => Languages.FirstOrDefault(l => l.IsSelected) ?? Languages.FirstOrDefault();

    /// <summary>The saved choice: <c>auto</c> or a tag.</summary>
    public string LanguageSetting => string.IsNullOrWhiteSpace(_s.Language) ? LocalizationService.Auto : _s.Language;

    /// <summary>Optional active language tag forced by CLI <c>--language</c> so the picker highlights the live UI language.</summary>
    public string? CliLanguageOverride
    {
        get => _cliLanguageOverride;
        set
        {
            if (SetProperty(ref _cliLanguageOverride, value))
                RebuildLanguages();
        }
    }
    private string? _cliLanguageOverride;

    private void RebuildLanguages()
    {
        Languages.Clear();
        var auto = LocalizationService.Auto;
        var detected = _loc.Languages.First(l => l.Tag == _loc.DetectSystemLanguage());
        var autoName = _loc.Get("gen.languageAuto", detected.NativeName);
        var activeTag = _loc.LanguageTag;
        var explicitOverride = !string.IsNullOrWhiteSpace(_cliLanguageOverride)
            || (!LanguageSetting.Equals(auto, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(activeTag, LocalizationService.Resolve(LanguageSetting), StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrWhiteSpace(_languageQuery) || autoName.Contains(_languageQuery.Trim(), StringComparison.CurrentCultureIgnoreCase)
            || detected.Matches(_languageQuery))
            Languages.Add(new LanguageOption(auto, autoName, detected.EnglishName, !explicitOverride && LanguageSetting == auto));
        foreach (var l in _loc.Languages.Where(l => l.Matches(_languageQuery)))
            Languages.Add(new LanguageOption(l.Tag, l.NativeName, l.EnglishName,
                explicitOverride
                    ? activeTag.Equals(l.Tag, StringComparison.OrdinalIgnoreCase)
                    : LanguageSetting.Equals(l.Tag, StringComparison.OrdinalIgnoreCase)));
        OnPropertyChanged(nameof(HasNoLanguages));
        OnPropertyChanged(nameof(SelectedLanguageOption));
    }

    /// <summary>Switches the language now: saved, applied to the whole UI, tabs stay open.</summary>
    [RelayCommand]
    public void SelectLanguage(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return;
        _cliLanguageOverride = null;
        _s.Language = tag.Equals(LocalizationService.Auto, StringComparison.OrdinalIgnoreCase) ? LocalizationService.Auto : LocalizationService.Resolve(tag);
        _loc.SetLanguage(_s.Language);
        Save();
        RefreshLocalized();
    }

    public string SampleDate
    {
        get
        {
            var now = DateTime.Now;
            var timeFmt = Clock24 ? "HH:mm" : "h:mm tt";
            return $"{_loc.FormatDate(now, DateStyle.Long)} · {now.ToString(timeFmt, _loc.Culture)}";
        }
    }
    public string SampleNumber => _loc.FormatNumber(1234567.89, "N2");
    public string SampleSize => _loc.FormatFileSize(3_145_728);
    public string SamplePlural => string.Join(" · ", new long[] { 1, 2, 5 }.Select(n => _loc.Plural("count.pages", n)));
    public string DirectionText => _loc.IsRightToLeft ? _loc["gen.rtl"] : _loc["gen.ltr"];

    /// <summary>Re-reads every translated text (called after a language switch and when the hub opens).</summary>
    public void RefreshLocalized()
    {
        RebuildLanguages();
        foreach (var c in Categories) c.Refresh();
        if (IsOpen) P2P.RefreshFirewallStatus();
        else P2P.RelocalizeFirewallStatus();
        OnPropertyChanged(string.Empty); // every bound text and sample changes with the language
    }

    public void NotifyLayoutChanged() => OnPropertyChanged(nameof(LayoutInfo));

    // ------------------------------------------------------------------ appearance

    /// <summary>0 = system, 1 = light, 2 = dark.</summary>
    public int ThemeIndex
    {
        get => _main.Theme switch { AppSettings.ThemeLight => 1, AppSettings.ThemeDark => 2, _ => 0 };
        set
        {
            var theme = value switch { 1 => AppSettings.ThemeLight, 2 => AppSettings.ThemeDark, _ => AppSettings.ThemeSystem };
            if (_main.Theme == theme) return;
            _main.Theme = theme;
            OnPropertyChanged();
        }
    }

    public bool DensityCompact
    {
        get => _s.Appearance.Density == AppearanceSettings.DensityCompact;
        set => Set(DensityCompact, value, v => _s.Appearance.Density = v ? AppearanceSettings.DensityCompact : AppearanceSettings.DensityStandard, ApplyAppearance);
    }

    public bool LimitTextWidth
    {
        get => _s.Appearance.LimitTextWidth;
        set => Set(LimitTextWidth, value, v => _s.Appearance.LimitTextWidth = v, ApplyAppearance);
    }

    /// <summary>"Continue where you left off": the next start reopens the tabs, scroll positions and window of this session.</summary>
    public bool RestoreSession
    {
        get => _s.RestoreSession;
        set => Set(RestoreSession, value, v => _s.RestoreSession = v, () => _main.RequestSessionSave());
    }

    public bool StartSidebarCollapsed

    {
        get => _s.SidebarCollapsed;
        set => Set(StartSidebarCollapsed, value, v => _s.SidebarCollapsed = v);
    }

    private void ApplyAppearance() => _main.Layout.Configure(_s.Appearance.LimitTextWidth, _s.Appearance.Density == AppearanceSettings.DensityCompact);

    public string LayoutInfo
    {
        get
        {
            var m = _main.Layout.Current;
            return _loc.Get("app.layoutNow", _loc[m.ModeKey], (int)Math.Round(m.WidthDip * m.UiZoom), (int)Math.Round(m.HeightDip * m.UiZoom), (int)Math.Round(m.DpiScale * 100));
        }
    }

    // ------------------------------------------------------------------ accounts (stored only)

    public string DisplayName { get => _s.Account.DisplayName; set => Set(DisplayName, value, v => _s.Account.DisplayName = v); }
    public string Email { get => _s.Account.Email; set => Set(Email, value, v => _s.Account.Email = v); }
    public string Domain { get => _s.Account.Domain; set => Set(Domain, value, v => _s.Account.Domain = v); }

    // ------------------------------------------------------------------ storage and backups

    public string VaultPath => _main.VaultPath;

    /// <summary>The storage diagnostics (moved here from the sidebar): "Local storage ready · SQLite x · FTS5 on".</summary>
    public string StorageStatus => _main.StorageStatus;

    public bool IsSmbVault => _main.IsSmbVault;
    public bool IsOfflineCache => _main.IsOfflineCache;
    public string StorageKindLabel => _main.IsSmbVault ? _loc["sto.kindSmb"] : _loc["sto.kindLocal"];
    public string StorageCachePath => _main.StorageCachePath;
    public bool HasStorageCachePath => _main.IsSmbVault && !string.IsNullOrWhiteSpace(_main.StorageCachePath);
    public string StorageSyncBadge => _main.StorageIndicatorText;
    public string StorageChunkSummary
    {
        get
        {
            var assets = _main.Workspace.Assets.List();
            var indexed = assets.Count(a => _main.Workspace.Assets.GetChunkManifest(a.Hash) is not null);
            return _loc.Get("sto.chunkSummary", indexed, assets.Count);
        }
    }

    internal void NotifyStorageChanged()
    {
        OnPropertyChanged(nameof(VaultPath));
        OnPropertyChanged(nameof(StorageStatus));
        OnPropertyChanged(nameof(IsSmbVault));
        OnPropertyChanged(nameof(IsOfflineCache));
        OnPropertyChanged(nameof(StorageKindLabel));
        OnPropertyChanged(nameof(StorageCachePath));
        OnPropertyChanged(nameof(HasStorageCachePath));
        OnPropertyChanged(nameof(StorageSyncBadge));
        OnPropertyChanged(nameof(StorageChunkSummary));
    }

    /// <summary>Result of "Open database folder" when it could not open (the folder is gone, or Explorer failed).</summary>
    [ObservableProperty] public partial string? StorageNotice { get; set; }

    /// <summary>Opens the active profile's vault folder in File Explorer, after checking that it still exists (it is never created here).</summary>
    [RelayCommand]
    private void OpenVaultFolder()
    {
        var path = VaultPath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) { StorageNotice = _loc.Get("sto.folderMissing", path); return; }
        try { _main.Dialogs.OpenFolder(path); StorageNotice = null; }
        catch (InvalidOperationException ex) { StorageNotice = ex.Message; }
    }

    [RelayCommand]
    private Task OpenStorageWizard() => _main.OpenStorageWizardAsync();

    [RelayCommand]
    private Task SyncSmbNow() => _main.SyncSmbNowAsync();

    [RelayCommand]
    private Task ImportDatabase() => _main.ImportDatabaseAsync();

    [RelayCommand]
    private Task ExportDatabase() => _main.ExportAnyDatabaseAsync();

    public IReadOnlyList<string> RecentVaults => _main.RecentVaults;
    public bool HasRecentVaults => _main.RecentVaults.Count > 1;

    public bool AutoBackup { get => _s.Backup.Auto; set => Set(AutoBackup, value, v => _s.Backup.Auto = v); }
    public double BackupIntervalDays { get => _s.Backup.IntervalDays; set => Set(BackupIntervalDays, Clamp(value, 1, 365), v => _s.Backup.IntervalDays = (int)v); }
    public double BackupKeep { get => _s.Backup.Keep; set => Set(BackupKeep, Clamp(value, 1, 100), v => _s.Backup.Keep = (int)v); }
    public string BackupFolder => BackupService.ResolveFolder(_s.Backup);

    public string LastBackupText => _s.Backup.LastBackupUtc is { } t
        ? _loc.Get("sto.lastBackup", _loc.FormatDate(t.ToLocalTime(), DateStyle.DateTime))
        : _loc.Get("sto.neverBacked");

    [RelayCommand]
    private async Task PickBackupFolder()
    {
        var path = await _main.Dialogs.PickFolderAsync(_loc["sto.folder"]);
        if (path is null) return;
        _s.Backup.Folder = path;
        Save();
        OnPropertyChanged(nameof(BackupFolder));
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        var path = BackupFolder;
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Directory.CreateDirectory(path);
            _main.Dialogs.OpenFolder(path);
            StorageNotice = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StorageNotice = ex.Message;
        }
    }

    [RelayCommand]
    private void BackupNow()
    {
        _main.BackupNow();
        OnPropertyChanged(nameof(LastBackupText));
    }

    // ------------------------------------------------------------------ LAN collaboration

    public Collaboration.P2PViewModel P2P => _main.P2P;

    public bool CollabEnabled
    {
        get => _s.Collaboration.Enabled;
        set
        {
            if (CollabEnabled == value) return;
            Set(CollabEnabled, value, v => _s.Collaboration.Enabled = v);
            if (value && P2P.IsAuthenticated)
            {
                try { P2P.StartHost(_s.Collaboration.Port, _s.Collaboration.Discoverable); }
                catch { /* port busy or restricted */ }
            }
            else if (!value)
            {
                _ = P2P.StopHostAsync();
            }
        }
    }
    public string DeviceName
    {
        get => _s.Collaboration.DeviceName;
        set => Set(DeviceName, value, v =>
        {
            _s.Collaboration.DeviceName = v;
            if (!string.IsNullOrWhiteSpace(v))
                P2P.Coordinator.DeviceName = v.Trim();
        });
    }
    public double Port { get => _s.Collaboration.Port; set => Set(Port, Clamp(value, 1024, 65535), v => _s.Collaboration.Port = (int)v); }
    public bool Discoverable { get => _s.Collaboration.Discoverable; set => Set(Discoverable, value, v => _s.Collaboration.Discoverable = v); }
    public bool RequirePairing { get => _s.Collaboration.RequirePairing; set => Set(RequirePairing, value, v => _s.Collaboration.RequirePairing = v); }

    // ------------------------------------------------------------------ regional calendar formats (wired live to Database Calendar views)

    public int WeekStartIndex
    {
        get => _s.Calendar.WeekStart;
        set => Set(WeekStartIndex, Math.Clamp(value, 0, 2), v => _s.Calendar.WeekStart = v, () => _main.RefreshOpenDatabasesCalendar());
    }

    public bool Clock24
    {
        get => _s.Calendar.Clock24;
        set => Set(Clock24, value, v => _s.Calendar.Clock24 = v, () =>
        {
            OnPropertyChanged(nameof(SampleDate));
            _main.RefreshOpenDatabasesCalendar();
        });
    }
    public bool Notifications { get => _s.Calendar.Notifications; set => Set(Notifications, value, v => _s.Calendar.Notifications = v); }
    public bool Sound { get => _s.Calendar.Sound; set => Set(Sound, value, v => _s.Calendar.Sound = v); }
    public double ReminderMinutes { get => _s.Calendar.ReminderMinutes; set => Set(ReminderMinutes, Clamp(value, 0, 1440), v => _s.Calendar.ReminderMinutes = (int)v); }

    // ------------------------------------------------------------------ AI (stored only)

    public bool AiEnabled { get => _s.Ai.Enabled; set => Set(AiEnabled, value, v => _s.Ai.Enabled = v); }
    public int AiProviderIndex { get => _s.Ai.Provider; set => Set(AiProviderIndex, Math.Clamp(value, 0, 1), v => _s.Ai.Provider = v); }
    public string AiEndpoint { get => _s.Ai.Endpoint; set => Set(AiEndpoint, value, v => _s.Ai.Endpoint = v); }
    public string AiModel { get => _s.Ai.Model; set => Set(AiModel, value, v => _s.Ai.Model = v); }
    public bool AiSendContent { get => _s.Ai.SendContent; set => Set(AiSendContent, value, v => _s.Ai.SendContent = v); }

    // ------------------------------------------------------------------ about

    public string VersionText => _loc.Get("about.version", AppVersion);

    /// <summary>"Added" after Settings ▸ General ▸ Add example pages.</summary>
    [ObservableProperty] public partial string? DemoNotice { get; set; }

    [RelayCommand]
    private void AddExamplePages()
    {
        if (_main.AddExamplePages() is not null)
        {
            DemoNotice = _loc["demo.added"];
            IsOpen = false; // show the new pages
        }
    }

    /// <summary>Folder of the application log (skalda-YYYY-MM-DD.log).</summary>
    public string LogsFolder => Skalda.Core.Diagnostics.Log.Directory;

    /// <summary>Result of the last log action ("Copied.", "No errors recorded.").</summary>
    [ObservableProperty] public partial string? LogNotice { get; set; }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        try { _main.Dialogs.OpenFolder(LogsFolder); LogNotice = null; }
        catch (InvalidOperationException ex) { LogNotice = ex.Message; }
    }

    [RelayCommand]
    private void CopyLastError()
    {
        var last = Skalda.Core.Diagnostics.Log.LastError;
        if (last is null) { LogNotice = _loc["about.noError"]; return; }
        _main.Dialogs.CopyText(last);
        LogNotice = _loc["about.copied"];
    }
    public string RuntimeText => _loc.Get("about.runtime", System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
    public string OsText => _loc.Get("about.os", System.Runtime.InteropServices.RuntimeInformation.OSDescription);

    public static string AppVersion =>
        typeof(SettingsViewModel).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+')[0] ?? "0.1.0";

    // ------------------------------------------------------------------ plumbing

    private static double Clamp(double v, double min, double max) => double.IsNaN(v) ? min : Math.Clamp(v, min, max);

    private void Set<T>(T current, T value, Action<T> apply, Action? after = null, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value)) return;
        apply(value);
        Save();
        after?.Invoke();
        OnPropertyChanged(name);
    }

    private void Save() => _main.SaveSettings();
}

using System.Text.Json;
using System.Text.Json.Serialization;
using Skalda.Core.Theming;

namespace Skalda.ViewModels;

/// <summary>App-level settings, stored in <c>%LOCALAPPDATA%\Skalda\settings.json</c>.</summary>
public sealed class AppSettings
{
    public const string ThemeSystem = "system", ThemeLight = "light", ThemeDark = "dark";

    [JsonPropertyName("recentVaults")] public List<string> RecentVaults { get; set; } = [];
    [JsonPropertyName("lastVault")] public string? LastVault { get; set; }
    [JsonPropertyName("theme")] public string Theme { get; set; } = ThemeSystem;
    [JsonPropertyName("sidebarWidth")] public double SidebarWidth { get; set; } = MainViewModel.DefaultSidebarWidth;
    [JsonPropertyName("sidebarCollapsed")] public bool SidebarCollapsed { get; set; }
    /// <summary>Interface language: <c>auto</c> (follow the system, detected at every start) or a tag such as <c>ru-RU</c>.</summary>
    [JsonPropertyName("language")] public string Language { get; set; } = "auto";
    /// <summary>
    /// "Continue where you left off": reopen the last session's tabs (order, active tab, scroll positions, caret block, database
    /// views) and the window's size and place at the next start. Off = start on the first page only.
    /// </summary>
    [JsonPropertyName("restoreSession")] public bool RestoreSession { get; set; } = true;

    [JsonPropertyName("appearance")] public AppearanceSettings Appearance { get; set; } = new();
    [JsonPropertyName("account")] public AccountSettings Account { get; set; } = new();
    [JsonPropertyName("backup")] public BackupSettings Backup { get; set; } = new();
    [JsonPropertyName("collaboration")] public CollaborationSettings Collaboration { get; set; } = new();
    [JsonPropertyName("calendar")] public CalendarSettings Calendar { get; set; } = new();
    [JsonPropertyName("ai")] public AiSettings Ai { get; set; } = new();
    /// <summary>Emoji picked recently (newest first), for the "Recent" row of the emoji picker.</summary>
    [JsonPropertyName("recentEmoji")] public List<string> RecentEmoji { get; set; } = [];
    /// <summary>Skin tone of the emoji picker: 0 = default, 1–5 = light … dark.</summary>
    [JsonPropertyName("emojiSkinTone")] public int EmojiSkinTone { get; set; }
    /// <summary>Per-vault UI state, keyed by vault id.</summary>
    [JsonPropertyName("vaults")] public Dictionary<string, VaultUiState> Vaults { get; set; } = [];
    /// <summary>Known SMB / network share vaults and their saved credential mode (passwords stay in Windows Credential Manager).</summary>
    [JsonPropertyName("smbVaults")] public List<SmbVaultBinding> SmbVaults { get; set; } = [];

    public const int MaxRecentVaults = 10;

    public void RememberVault(string path)
    {
        path = Skalda.Core.Storage.StoragePathHelper.Normalize(path);
        RecentVaults.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentVaults.Insert(0, path);
        if (RecentVaults.Count > MaxRecentVaults) RecentVaults.RemoveRange(MaxRecentVaults, RecentVaults.Count - MaxRecentVaults);
        LastVault = path;
    }

    public void RememberSmbVault(string path, Skalda.Core.Storage.SmbCredentialMode credentialMode, string? username)
    {
        path = Skalda.Core.Storage.StoragePathHelper.Normalize(path);
        SmbVaults.RemoveAll(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
        SmbVaults.Insert(0, new SmbVaultBinding
        {
            Path = path,
            CredentialMode = credentialMode,
            Username = string.IsNullOrWhiteSpace(username) ? null : username.Trim(),
        });
    }

    public SmbVaultBinding? FindSmbVault(string? path) =>
        string.IsNullOrWhiteSpace(path)
            ? null
            : SmbVaults.FirstOrDefault(s => string.Equals(s.Path, Skalda.Core.Storage.StoragePathHelper.Normalize(path), StringComparison.OrdinalIgnoreCase));

    public VaultUiState StateFor(string vaultId)
    {
        if (!Vaults.TryGetValue(vaultId, out var s)) Vaults[vaultId] = s = new VaultUiState();
        return s;
    }
}

public sealed class AppearanceSettings
{
    public const string DensityStandard = "standard", DensityCompact = "compact";
    [JsonPropertyName("density")] public string Density { get; set; } = DensityStandard;
    /// <summary>Keeps the page text column readable on very wide windows (pages set to Full width ignore it).</summary>
    [JsonPropertyName("limitTextWidth")] public bool LimitTextWidth { get; set; } = true;

    /// <summary>Window material (see <see cref="BackdropKinds"/>).</summary>
    [JsonPropertyName("backdrop")] public string Backdrop { get; set; } = BackdropKinds.Mica;
    /// <summary>The sidebar lets the window material show through (otherwise it is a solid panel).</summary>
    [JsonPropertyName("translucentSidebar")] public bool TranslucentSidebar { get; set; } = true;
    /// <summary>Menus, flyouts and modal panels use acrylic (otherwise they are solid).</summary>
    [JsonPropertyName("translucentPopups")] public bool TranslucentPopups { get; set; } = true;
    /// <summary>TintOpacity of the system backdrop, 0..1.</summary>
    [JsonPropertyName("tintOpacity")] public double TintOpacity { get; set; } = 0.5;
    /// <summary>LuminosityOpacity of the system backdrop, 0..1.</summary>
    [JsonPropertyName("luminosityOpacity")] public double LuminosityOpacity { get; set; } = 0.8;
    /// <summary>The active gradient theme (<see cref="ThemeSpec.Enabled"/> turns it on).</summary>
    [JsonPropertyName("gradient")] public ThemeSpec Gradient { get; set; } = new ThemeSpec { Name = "Aurora" }.Normalize();
    /// <summary>Themes the user saved.</summary>
    [JsonPropertyName("myThemes")] public List<ThemeSpec> MyThemes { get; set; } = [];
    /// <summary>A subtle 1×1 px micro-grain texture on the page (off by default for clean profiles; 1.5–3% opacity when enabled).</summary>
    [JsonPropertyName("paperTexture")] public bool PaperTexture { get; set; } = false;
    /// <summary>
    /// No transparency anywhere: no window material, opaque sidebar, tab strip, menus, flyouts and dialogs. The light/dark
    /// theme and the gradient palette still apply, as solid colours.
    /// </summary>
    [JsonPropertyName("disableTransparency")] public bool DisableTransparency { get; set; }
    /// <summary>Animations on (they also follow the Windows "Animation effects" setting).</summary>
    [JsonPropertyName("animations")] public bool Animations { get; set; } = true;
    /// <summary>Duration multiplier of every animation: 0 (off), 0.5 (snappy), 1 (standard), 1.5 (smooth), 2 (slow).</summary>
    [JsonPropertyName("animationSpeed")] public double AnimationSpeed { get; set; } = 1.0;
    /// <summary>Application icon color skin (<see cref="AppIconThemes"/>: paper, walnut, cranberry, ochre, moss, slate). Default: paper.</summary>
    [JsonPropertyName("appIconTheme")] public string AppIconTheme { get; set; } = AppIconThemes.Paper;
    /// <summary>Concept A accent preset id (cranberry, rowan, ochre, moss, ladoga, slate, plum, espresso) or <c>custom:#RRGGBB</c>.</summary>
    [JsonPropertyName("accentTheme")] public string AccentTheme { get; set; } = ConceptATokens.DefaultAccent.Id;
}

/// <summary>The window materials of Windows 11 that Skalda can use.</summary>
public static class BackdropKinds
{
    public const string Mica = "mica", MicaAlt = "micaAlt", Acrylic = "acrylic", Solid = "solid";
    public static readonly IReadOnlyList<string> All = [Mica, MicaAlt, Acrylic, Solid];
    public static string Normalize(string? kind) => All.Contains(kind ?? "") ? kind! : Mica;
}

/// <summary>A local profile only: Skalda has no sign-in. Stored for future sharing features and never sent anywhere.</summary>
public sealed class AccountSettings
{
    [JsonPropertyName("displayName")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("email")] public string Email { get; set; } = "";
    [JsonPropertyName("domain")] public string Domain { get; set; } = "";
}

public sealed class BackupSettings
{
    [JsonPropertyName("auto")] public bool Auto { get; set; }
    [JsonPropertyName("intervalDays")] public int IntervalDays { get; set; } = 7;
    [JsonPropertyName("keep")] public int Keep { get; set; } = 5;
    /// <summary>Empty = <c>Documents\Skalda\Backups</c>.</summary>
    [JsonPropertyName("folder")] public string Folder { get; set; } = "";
    [JsonPropertyName("lastBackupUtc")] public DateTime? LastBackupUtc { get; set; }
}

/// <summary>Preferences for LAN collaboration. The feature is not implemented yet; the values are only stored.</summary>
public sealed class CollaborationSettings
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("deviceName")] public string DeviceName { get; set; } = Environment.MachineName;
    [JsonPropertyName("port")] public int Port { get; set; } = 47820;
    [JsonPropertyName("discoverable")] public bool Discoverable { get; set; } = true;
    [JsonPropertyName("requirePairing")] public bool RequirePairing { get; set; } = true;
    [JsonPropertyName("firewallPromptDismissed")] public bool FirewallPromptDismissed { get; set; }
}

public sealed class CalendarSettings
{
    /// <summary>0 = Monday, 1 = Sunday, 2 = Saturday.</summary>
    [JsonPropertyName("weekStart")] public int WeekStart { get; set; }
    [JsonPropertyName("clock24")] public bool Clock24 { get; set; } = true;
    [JsonPropertyName("notifications")] public bool Notifications { get; set; } = true;
    [JsonPropertyName("sound")] public bool Sound { get; set; }
    [JsonPropertyName("reminderMinutes")] public int ReminderMinutes { get; set; } = 10;
}

/// <summary>Preferences for the AI assistant. The feature is not implemented yet; nothing is ever sent anywhere.</summary>
public sealed class AiSettings
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    /// <summary>0 = local model, 1 = custom endpoint.</summary>
    [JsonPropertyName("provider")] public int Provider { get; set; }
    [JsonPropertyName("endpoint")] public string Endpoint { get; set; } = "";
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("sendContent")] public bool SendContent { get; set; }
}

public sealed class SmbVaultBinding
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("credentialMode")] public Skalda.Core.Storage.SmbCredentialMode CredentialMode { get; set; } = Skalda.Core.Storage.SmbCredentialMode.CurrentSession;
    [JsonPropertyName("username")] public string? Username { get; set; }
}

public sealed class VaultUiState
{
    [JsonPropertyName("openTabs")] public List<string> OpenTabs { get; set; } = [];
    [JsonPropertyName("activeTab")] public string? ActiveTab { get; set; }
    [JsonPropertyName("expanded")] public List<string> Expanded { get; set; } = [];
    [JsonPropertyName("recentPages")] public List<string> RecentPages { get; set; } = [];
}

/// <summary>Loads and saves <see cref="AppSettings"/>. A corrupt file is kept as <c>settings.json.bad</c> and defaults are used.</summary>
public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public string Path { get; } = path;

    public static string DefaultDirectory =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Skalda");

    public static SettingsStore InDirectory(string dir) => new(System.IO.Path.Combine(dir, "settings.json"));

    public AppSettings Load()
    {
        if (!File.Exists(Path)) return new AppSettings();
        try
        {
            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path), Options) ?? new AppSettings();
            return Normalize(loaded);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            try { Skalda.Core.Storage.CorruptFileBackup.Preserve(Path); } catch { /* ignore backup error */ }
            return new AppSettings();
        }
    }

    private static AppSettings Normalize(AppSettings s)
    {
        s.RecentVaults ??= [];
        s.Theme ??= AppSettings.ThemeSystem;
        s.Language ??= "auto";
        s.Appearance ??= new AppearanceSettings();
        s.Appearance.Density ??= AppearanceSettings.DensityStandard;
        s.Appearance.Backdrop ??= BackdropKinds.Mica;
        s.Appearance.Gradient ??= new ThemeSpec { Name = "Aurora" }.Normalize();
        // Legacy gradient theme has been retired in favor of unified Concept A theming.
        // Keep the JSON field for backward-compatible loading, but always disable its effect.
        s.Appearance.Gradient.Enabled = false;
        s.Appearance.MyThemes ??= [];
        s.Appearance.AppIconTheme ??= AppIconThemes.Paper;
        s.Appearance.AccentTheme = ConceptATokens.NormalizeAccentId(s.Appearance.AccentTheme);
        s.Account ??= new AccountSettings();
        s.Backup ??= new BackupSettings();
        s.Collaboration ??= new CollaborationSettings();
        s.Calendar ??= new CalendarSettings();
        s.Ai ??= new AiSettings();
        s.RecentEmoji ??= [];
        s.Vaults ??= new Dictionary<string, VaultUiState>();
        s.SmbVaults ??= [];
        return s;
    }

    /// <summary>Writes atomically (temp file + replace) so a crash never leaves a half-written file.</summary>
    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var tmp = Path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, Path, overwrite: true);
    }
}

/// <summary>
/// Command-line options: <c>--vault &lt;folder&gt;</c>, <c>--settings-dir &lt;folder&gt;</c> (used by UI tests) and
/// <c>--import &lt;file or folder&gt;</c> (imports a Notion or Skalda export at startup).
/// </summary>
public sealed record LaunchOptions(string? VaultPath, string? SettingsDir, string? ImportPath = null,
    string? Language = null, string? Viewport = null, string? AuditOut = null, bool NoDemo = false)
{
    /// <summary>
    /// <c>--language &lt;tag&gt;</c> overrides the saved language for this run (UI tests use en-US),
    /// <c>--viewport WxH@S</c> simulates a screen of W×H physical pixels at S% scale (for example <c>7680x4320@250</c>),
    /// <c>--audit-out &lt;file&gt;</c> runs the layout audit on every screen, writes the report and exits,
    /// <c>--no-demo</c> (or <c>SKALDA_NO_DEMO=1</c>) creates a new vault without the example pages (UI tests use it).
    /// </summary>
    public static LaunchOptions Parse(IReadOnlyList<string> args)
    {
        string? vault = null, import = null, settings = Environment.GetEnvironmentVariable("SKALDA_SETTINGS_DIR");
        string? language = Environment.GetEnvironmentVariable("SKALDA_LANGUAGE"), viewport = null, audit = null;
        var noDemo = Environment.GetEnvironmentVariable("SKALDA_NO_DEMO") == "1";
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--vault" when i + 1 < args.Count: vault = args[++i]; break;
                case "--settings-dir" when i + 1 < args.Count: settings = args[++i]; break;
                case "--import" when i + 1 < args.Count: import = args[++i]; break;
                case "--language" when i + 1 < args.Count: language = args[++i]; break;
                case "--viewport" when i + 1 < args.Count: viewport = args[++i]; break;
                case "--audit-out" when i + 1 < args.Count: audit = args[++i]; break;
                case "--no-demo": noDemo = true; break;
            }
        }
        return new LaunchOptions(vault, string.IsNullOrWhiteSpace(settings) ? null : settings, import,
            string.IsNullOrWhiteSpace(language) ? null : language, viewport, audit, noDemo);
    }
}

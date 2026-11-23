using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kerno.ViewModels;

/// <summary>App-level settings, stored in <c>%LOCALAPPDATA%\Kerno\settings.json</c>.</summary>
public sealed class AppSettings
{
    public const string ThemeSystem = "system", ThemeLight = "light", ThemeDark = "dark";

    [JsonPropertyName("recentVaults")] public List<string> RecentVaults { get; set; } = [];
    [JsonPropertyName("lastVault")] public string? LastVault { get; set; }
    [JsonPropertyName("theme")] public string Theme { get; set; } = ThemeSystem;
    [JsonPropertyName("sidebarWidth")] public double SidebarWidth { get; set; } = 260;
    [JsonPropertyName("sidebarCollapsed")] public bool SidebarCollapsed { get; set; }
    /// <summary>Per-vault UI state, keyed by vault id.</summary>
    [JsonPropertyName("vaults")] public Dictionary<string, VaultUiState> Vaults { get; set; } = [];

    public const int MaxRecentVaults = 10;

    public void RememberVault(string path)
    {
        path = Path.GetFullPath(path);
        RecentVaults.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentVaults.Insert(0, path);
        if (RecentVaults.Count > MaxRecentVaults) RecentVaults.RemoveRange(MaxRecentVaults, RecentVaults.Count - MaxRecentVaults);
        LastVault = path;
    }

    public VaultUiState StateFor(string vaultId)
    {
        if (!Vaults.TryGetValue(vaultId, out var s)) Vaults[vaultId] = s = new VaultUiState();
        return s;
    }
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
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kerno");

    public static SettingsStore InDirectory(string dir) => new(System.IO.Path.Combine(dir, "settings.json"));

    public AppSettings Load()
    {
        if (!File.Exists(Path)) return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path), Options) ?? new AppSettings();
        }
        catch (JsonException)
        {
            File.Copy(Path, Path + ".bad", overwrite: true);
            return new AppSettings();
        }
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
/// <c>--import &lt;file or folder&gt;</c> (imports a Notion or Kerno export at startup).
/// </summary>
public sealed record LaunchOptions(string? VaultPath, string? SettingsDir, string? ImportPath = null)
{
    public static LaunchOptions Parse(IReadOnlyList<string> args)
    {
        string? vault = null, import = null, settings = Environment.GetEnvironmentVariable("KERNO_SETTINGS_DIR");
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--vault" when i + 1 < args.Count: vault = args[++i]; break;
                case "--settings-dir" when i + 1 < args.Count: settings = args[++i]; break;
                case "--import" when i + 1 < args.Count: import = args[++i]; break;
            }
        }
        return new LaunchOptions(vault, string.IsNullOrWhiteSpace(settings) ? null : settings, import);
    }
}

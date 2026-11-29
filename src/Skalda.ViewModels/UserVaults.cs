using System.Text.Json;
using Skalda.Core.Identity;
using Skalda.Core.Storage;

namespace Skalda.ViewModels;

/// <summary>Where one person's data lives: their vault and their settings file (open tabs, language, theme…).</summary>
public sealed record UserVault(string Key, string VaultPath, SettingsStore Store);

/// <summary>
/// Picks the vault and the settings file of the person signed in. Nobody signed in uses the app-wide
/// <c>settings.json</c>; a person uses <c>users\&lt;folder&gt;\settings.json</c>, started as a copy of the app-wide file the
/// first time (so their language and theme carry over). Vaults come from <see cref="ProfileVaultRouter"/>: by default
/// <c>Documents\Skalda\Users\&lt;folder&gt;\Default</c>, next to the vault passed with <c>--vault</c> when there is one.
/// </summary>
public sealed class UserVaultResolver
{
    private readonly string _settingsDir;

    public UserVaultResolver(string settingsDir, LaunchOptions options, AppSettings globalSettings)
    {
        _settingsDir = Path.GetFullPath(settingsDir);
        GlobalStore = SettingsStore.InDirectory(_settingsDir);
        var legacy = VaultLauncher.ChooseVaultPath(options, globalSettings);
        var usersRoot = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(
            string.IsNullOrWhiteSpace(options.VaultPath) ? Vault.DefaultPath : options.VaultPath))!, "Users");
        Router = new ProfileVaultRouter(usersRoot, legacy, Path.Combine(_settingsDir, "vaults.json"));
    }

    public ProfileVaultRouter Router { get; }
    public SettingsStore GlobalStore { get; }

    public UserVault For(UserProfile? profile)
    {
        var key = ProfileVaultRouter.KeyFor(profile);
        return new UserVault(key, Router.ResolveKey(key), StoreFor(key));
    }

    /// <summary>The settings file of a person; created from the app-wide settings the first time.</summary>
    public SettingsStore StoreFor(string key)
    {
        if (key == ProfileVaultRouter.GuestKey) return GlobalStore;
        var store = SettingsStore.InDirectory(Path.Combine(_settingsDir, "users", ProfileVaultRouter.FolderFor(key)));
        if (!File.Exists(store.Path))
        {
            var template = GlobalStore.Load();
            // the copy keeps preferences (language, theme, materials, sidebar) but not the list of opened folders
            var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(template))!;
            copy.RecentVaults.Clear();
            copy.LastVault = null;
            store.Save(copy);
        }
        return store;
    }
}

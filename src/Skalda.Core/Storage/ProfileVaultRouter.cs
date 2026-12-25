using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Skalda.Core.Identity;

namespace Skalda.Core.Storage;

/// <summary>
/// Gives every person on the PC a vault of their own: a local profile gets <c>Users\local_&lt;id&gt;\Default</c>, a domain user
/// <c>Users\CORP_alice\Default</c> (a sanitized <c>DOMAIN_user</c>), nobody signed in <c>Users\guest\Default</c>. Each vault has
/// its own SQLite database and <c>assets</c>.
/// <para>
/// Migration: the vault used before per-user vaults existed (<c>Documents\Skalda\Default</c>, or the last vault opened) is
/// given to the first person who signs in, so nobody loses notes; until then it is the vault of "nobody signed in".
/// A folder opened by hand (Settings → Storage) is remembered for the person who opened it.
/// </para>
/// The bindings are kept in <c>vaults.json</c> next to the settings.
/// </summary>
public sealed class ProfileVaultRouter
{
    public const string GuestKey = "guest";
    private const string DomainPrefix = "domain_", LocalPrefix = "local_";

    private sealed class Registry
    {
        [JsonPropertyName("legacyVault")] public string? LegacyVault { get; set; }
        [JsonPropertyName("legacyOwner")] public string? LegacyOwner { get; set; }
        [JsonPropertyName("vaults")] public Dictionary<string, string> Vaults { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _registryPath;
    private readonly Registry _registry;

    /// <param name="usersRoot">The folder holding one folder per person (<c>Documents\Skalda\Users</c>).</param>
    /// <param name="legacyVault">The vault that existed before per-user vaults (it is adopted by the first person who signs in).</param>
    /// <param name="registryPath"><c>vaults.json</c>.</param>
    public ProfileVaultRouter(string usersRoot, string legacyVault, string registryPath)
    {
        UsersRoot = Path.GetFullPath(usersRoot);
        _registryPath = registryPath;
        _registry = Load();
        // the legacy vault is fixed the first time: later "last vault" changes must not move it
        _registry.LegacyVault ??= StoragePathHelper.Normalize(legacyVault);
        LegacyVault = _registry.LegacyVault;
    }

    public string UsersRoot { get; }
    public string LegacyVault { get; }
    /// <summary>The person the legacy vault was given to, or null while nobody signed in yet.</summary>
    public string? LegacyOwner => _registry.LegacyOwner;

    /// <summary><c>guest</c>, <c>local_&lt;id&gt;</c> or <c>domain_&lt;DOMAIN&gt;_&lt;user&gt;</c>.</summary>
    public static string KeyFor(UserProfile? profile)
    {
        if (profile is null) return GuestKey;
        if (profile.Kind == ProfileKind.Domain)
        {
            var account = profile.DomainAccount ?? profile.UserPrincipalName ?? profile.Id;
            string domain, user;
            if (account.Contains('\\')) { domain = account[..account.IndexOf('\\')]; user = account[(account.IndexOf('\\') + 1)..]; }
            else if (account.Contains('@')) { user = account[..account.IndexOf('@')]; domain = account[(account.IndexOf('@') + 1)..].Split('.')[0]; }
            else { domain = "DOMAIN"; user = account; }
            return DomainPrefix + Sanitize(domain).ToUpperInvariant() + "_" + Sanitize(user).ToLowerInvariant();
        }
        return LocalPrefix + Sanitize(profile.Id);
    }

    /// <summary>The folder name under <see cref="UsersRoot"/>: <c>CORP_alice</c> for a domain user, the key otherwise.</summary>
    public static string FolderFor(string key) => key.StartsWith(DomainPrefix, StringComparison.Ordinal) ? key[DomainPrefix.Length..] : key;

    /// <summary>Letters, digits, '-' and '.' only (no path tricks); anything else becomes '_'.</summary>
    public static string Sanitize(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value.Normalize(NormalizationForm.FormC))
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '.' ? c : '_');
        var s = sb.ToString().Trim('.', '_');
        if (s.Length == 0) s = "user";
        if (s.Length > 64) s = s[..64];
        // reserved device names cannot be folders on Windows
        if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "LPT1" }.Contains(s, StringComparer.OrdinalIgnoreCase)) s = "_" + s;
        return s;
    }

    /// <summary>The vault for a person (null: nobody signed in). Records a new binding the first time.</summary>
    public string Resolve(UserProfile? profile) => ResolveKey(KeyFor(profile));

    public string ResolveKey(string key)
    {
        if (_registry.Vaults.TryGetValue(key, out var bound)) return bound;
        var legacyExists = Vault.Exists(LegacyVault);
        if (key == GuestKey)
            return _registry.LegacyOwner is null ? LegacyVault : Path.Combine(UsersRoot, GuestKey, "Default");
        string path;
        if (_registry.LegacyOwner is null && legacyExists && !IsBoundToOther(LegacyVault, key))
        {
            _registry.LegacyOwner = key;
            path = LegacyVault;
        }
        else path = Path.Combine(UsersRoot, FolderFor(key), "Default");
        _registry.Vaults[key] = path;
        Save();
        return path;
    }

    /// <summary>Remembers a folder (or SMB share path) the person opened by hand as their vault.</summary>
    public void Bind(UserProfile? profile, string vaultPath)
    {
        var key = KeyFor(profile);
        var normalized = StoragePathHelper.Normalize(vaultPath);
        _registry.Vaults[key] = normalized;
        if (key != GuestKey && _registry.LegacyOwner is null && string.Equals(normalized, LegacyVault, StringComparison.OrdinalIgnoreCase))
            _registry.LegacyOwner = key;
        Save();
    }

    private bool IsBoundToOther(string path, string key) =>
        _registry.Vaults.Any(kv => kv.Key != key && string.Equals(kv.Value, path, StringComparison.OrdinalIgnoreCase));

    private Registry Load()
    {
        try
        {
            if (File.Exists(_registryPath))
            {
                var r = JsonSerializer.Deserialize<Registry>(File.ReadAllText(_registryPath), Json);
                if (r is not null)
                {
                    r.Vaults = r.Vaults is not null
                        ? new Dictionary<string, string>(r.Vaults, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    return r;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            try { File.Copy(_registryPath, _registryPath + ".bad", overwrite: true); } catch { /* ignore backup error */ }
        }
        return new Registry();
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_registryPath))!);
        var tmp = _registryPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_registry, Json));
        File.Move(tmp, _registryPath, overwrite: true);
    }
}

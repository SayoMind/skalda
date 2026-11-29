using System.Text.Json;
using System.Text.Json.Serialization;

namespace Skalda.Core.Storage.Smb;

internal sealed class SmbSyncStateFile
{
    [JsonPropertyName("remoteRoot")] public string RemoteRoot { get; set; } = "";
    [JsonPropertyName("vaultHash")] public string VaultHash { get; set; } = "";
    [JsonPropertyName("lastSyncedRemoteDbSha256")] public string? LastSyncedRemoteDbSha256 { get; set; }
    [JsonPropertyName("hasPendingDbSync")] public bool HasPendingDbSync { get; set; }
    [JsonPropertyName("pendingAssets")] public List<string> PendingAssets { get; set; } = [];
    [JsonPropertyName("lastSyncedUtcMs")] public long? LastSyncedUtcMs { get; set; }
}

/// <summary>
/// Manages local cache paths under <c>%LOCALAPPDATA%\Skalda\SmbCache\&lt;vault_hash&gt;</c>
/// so SQLite runs in WAL mode purely on fast local storage, never over SMB.
/// </summary>
public static class SmbCacheLayout
{
    public const string SyncStateFileName = "smb-state.json";
    public const string StageDirName = ".sync-stage";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string DefaultBaseCacheRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Skalda", "SmbCache");

    public static string GetCacheDirectory(string remoteRoot, string? baseCacheRoot = null)
    {
        var hash = StoragePathHelper.ComputeVaultHash(remoteRoot);
        var root = string.IsNullOrWhiteSpace(baseCacheRoot) ? DefaultBaseCacheRoot : Path.GetFullPath(baseCacheRoot);
        return Path.Combine(root, hash);
    }

    internal static SmbSyncStateFile LoadState(string cacheDir, string remoteRoot)
    {
        var path = Path.Combine(cacheDir, SyncStateFileName);
        if (File.Exists(path))
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<SmbSyncStateFile>(File.ReadAllText(path), JsonOptions);
                if (loaded is not null) return loaded;
            }
            catch (Exception ex) when (ex is IOException or JsonException) { }
        }
        return new SmbSyncStateFile
        {
            RemoteRoot = StoragePathHelper.Normalize(remoteRoot),
            VaultHash = StoragePathHelper.ComputeVaultHash(remoteRoot),
        };
    }

    internal static void SaveState(string cacheDir, SmbSyncStateFile state)
    {
        Directory.CreateDirectory(cacheDir);
        var path = Path.Combine(cacheDir, SyncStateFileName);
        var tmp = path + $".{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }
}

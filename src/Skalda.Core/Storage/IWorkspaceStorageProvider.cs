using Skalda.Core.Assets;
using Microsoft.Data.Sqlite;

namespace Skalda.Core.Storage;

public enum StorageLocationKind { LocalDisk, SmbNetwork }

public enum StorageSyncState { LocalOnly, Synced, Syncing, OfflineCache, Conflict, Error }

public enum SmbCredentialMode { CurrentSession, StoredCredentials }

public sealed record StorageStatusSnapshot(
    StorageLocationKind Kind,
    StorageSyncState SyncState,
    string DisplayLocation,
    string WorkingRoot,
    DateTimeOffset? LastSyncedUtc,
    string? Detail,
    int PendingUploads,
    bool SupportsTableAttachmentTransfer);

public sealed record StorageTransferProgress(
    string PhaseKey,
    int CompletedItems,
    int TotalItems,
    long CopiedBytes,
    long TotalBytes);

public sealed record SmbLockInfo(
    string OwnerId,
    string Machine,
    string User,
    long AcquiredUtcMs,
    long HeartbeatUtcMs,
    long TtlMs);

public sealed record SmbAccessProbeResult(
    bool Reachable,
    bool CanRead,
    bool CanWrite,
    bool VaultExists,
    bool HasActiveLock,
    SmbLockInfo? ActiveLock,
    string? ErrorMessage,
    string? ResolvedUncPath);

public sealed record SmbConnectResult(
    bool Success,
    string? ErrorMessage,
    string? ResolvedUncPath,
    int NativeErrorCode = 0);

/// <summary>Platform abstraction for connecting to SMB / Samba shares and storing network credentials.</summary>
public interface ISmbSessionConnector
{
    bool IsNetworkPath(string path);
    string? ResolveUncPath(string path);
    SmbConnectResult Connect(string remoteRoot, SmbCredentialMode mode, string? username = null, string? password = null, bool saveCredentials = false);
    void Disconnect(string remoteRoot);
    bool HasSavedCredentials(string remoteRoot);
    string? GetSavedUsername(string remoteRoot);
    void DeleteSavedCredentials(string remoteRoot);
}

/// <summary>Default cross-platform SMB connector using OS-mounted UNC/network paths without Windows-only APIs.</summary>
public sealed class NullSmbSessionConnector : ISmbSessionConnector
{
    public static readonly NullSmbSessionConnector Instance = new();

    public bool IsNetworkPath(string path) => StoragePathHelper.IsNetworkOrUncPath(path);
    public string? ResolveUncPath(string path) => StoragePathHelper.IsUncPath(path) ? StoragePathHelper.Normalize(path) : null;

    public SmbConnectResult Connect(string remoteRoot, SmbCredentialMode mode, string? username = null, string? password = null, bool saveCredentials = false)
    {
        if (string.IsNullOrWhiteSpace(remoteRoot))
            return new SmbConnectResult(false, "Remote path is empty.", null);
        return new SmbConnectResult(true, null, ResolveUncPath(remoteRoot));
    }

    public void Disconnect(string remoteRoot) { }
    public bool HasSavedCredentials(string remoteRoot) => false;
    public string? GetSavedUsername(string remoteRoot) => null;
    public void DeleteSavedCredentials(string remoteRoot) { }
}

/// <summary>Path classification helpers for local folders vs UNC/DFS/mapped network drives.</summary>
public static class StoragePathHelper
{
    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(path.Trim());
        return Path.TrimEndingDirectorySeparator(full);
    }

    public static bool IsUncPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var p = path.Trim();
        return p.StartsWith(@"\\", StringComparison.Ordinal) || p.StartsWith("//", StringComparison.Ordinal);
    }

    public static bool IsNetworkOrUncPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (IsUncPath(path)) return true;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path.Trim()));
            if (string.IsNullOrEmpty(root)) return false;
            return new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Computes a stable, filesystem-safe hash for an SMB vault path.</summary>
    public static string ComputeVaultHash(string remoteRoot)
    {
        var norm = Normalize(remoteRoot).ToLowerInvariant();
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(norm));
        return Convert.ToHexStringLower(bytes.AsSpan(0, 16));
    }
}

/// <summary>
/// Cross-platform workspace storage provider separating SQLite/asset persistence from local disk vs network SMB shares.
/// </summary>
public interface IWorkspaceStorageProvider : IDisposable
{
    string ProviderId { get; }
    StorageLocationKind Kind { get; }
    /// <summary>Logical vault location (local folder or SMB share path).</summary>
    string VaultRoot { get; }
    /// <summary>Local filesystem directory where SQLite <c>skalda.db</c> (WAL) and local working cache reside.</summary>
    string LocalWorkingRoot { get; }
    /// <summary>True only on local storage where importing/exporting database table attachments will not saturate network links.</summary>
    bool SupportsTableAttachmentTransfer { get; }
    StorageStatusSnapshot Status { get; }

    event EventHandler<StorageStatusSnapshot>? StatusChanged;

    bool VaultExists();
    VaultInfo PrepareOpen(bool createIfMissing, string? newVaultName = null);
    void OnAssetWritten(Asset asset, string localAssetPath);
    string? EnsureAssetAvailable(Asset asset, string localAssetPath);
    void OnAssetDeleted(Asset asset, string localAssetPath);
    StorageSyncState FlushAndSync(SqliteConnection? activeConnection, bool releaseLock = false);
    Task<StorageSyncState> SyncAsync(Func<string, bool>? snapshotDb = null, CancellationToken ct = default);
    void Heartbeat();
    StorageSyncState TryReconnectAndSync(SqliteConnection? activeConnection = null);
}

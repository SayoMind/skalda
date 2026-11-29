using System.Text;
using System.Text.Json;

namespace Skalda.Core.Storage.Smb;

public enum LockHeartbeatStatus { Renewed, LostToOther, Missing }

public sealed record LockHeartbeatResult(LockHeartbeatStatus Status, SmbLockInfo? CurrentHolder = null);

public sealed class SmbLockException(string message, SmbLockInfo? holder = null, Exception? inner = null)
    : IOException(message, inner)
{
    public SmbLockInfo? Holder { get; } = holder;
}

/// <summary>
/// Distributed lock via <c>.skalda.lock</c> on the SMB share with TTL and owner heartbeat.
/// Prevents two machines from concurrently mutating SQLite or overwriting each other's checkpoints.
/// </summary>
public sealed class DistributedVaultLock
{
    public const string LockFileName = ".skalda.lock";
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly IRemoteVaultChannel _channel;
    private readonly IClock _clock;
    private readonly string _ownerId;
    private readonly string _machine;
    private readonly string _user;
    private readonly TimeSpan _ttl;

    public DistributedVaultLock(
        IRemoteVaultChannel channel,
        IClock? clock = null,
        string? ownerId = null,
        string? machine = null,
        string? user = null,
        TimeSpan? ttl = null)
    {
        _channel = channel;
        _clock = clock ?? SystemClock.Instance;
        _ownerId = ownerId ?? Guid.NewGuid().ToString("N");
        _machine = machine ?? Environment.MachineName;
        _user = user ?? Environment.UserName;
        _ttl = ttl ?? DefaultTtl;
        if (_ttl <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(ttl));
    }

    public string OwnerId => _ownerId;
    public TimeSpan Ttl => _ttl;
    public bool IsHeld { get; private set; }

    public SmbLockInfo? ReadCurrent()
    {
        if (!_channel.FileExists(LockFileName)) return null;
        try
        {
            var json = _channel.ReadAllText(LockFileName);
            return JsonSerializer.Deserialize<SmbLockInfo>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    public bool IsExpired(SmbLockInfo info) =>
        _clock.NowMs - info.HeartbeatUtcMs > (long)_ttl.TotalMilliseconds &&
        _clock.NowMs - info.HeartbeatUtcMs > info.TtlMs;

    /// <summary>Acquires the distributed lock, taking over an expired lock if its TTL elapsed.</summary>
    public SmbLockInfo Acquire()
    {
        var ttlMs = (long)_ttl.TotalMilliseconds;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var now = _clock.NowMs;
            var current = ReadCurrent();
            if (current is not null)
            {
                if (current.OwnerId == _ownerId)
                {
                    var refreshed = current with { HeartbeatUtcMs = now, TtlMs = ttlMs };
                    _channel.WriteTempAndReplace(LockFileName, Serialize(refreshed));
                    IsHeld = true;
                    return refreshed;
                }
                if (!IsExpired(current))
                    throw new SmbLockException($"The SMB vault is currently in use by {current.User} on {current.Machine}.", current);

                // Stale lock whose TTL has expired: remove and race cleanly for atomic creation.
                try { _channel.DeleteFile(LockFileName); } catch (IOException) { }
            }

            var candidate = new SmbLockInfo(_ownerId, _machine, _user, now, now, ttlMs);
            if (_channel.TryCreateNewFile(LockFileName, Serialize(candidate)))
            {
                var verify = ReadCurrent();
                if (verify?.OwnerId == _ownerId)
                {
                    IsHeld = true;
                    return verify;
                }
            }
        }

        var blocker = ReadCurrent();
        throw new SmbLockException(
            blocker is not null
                ? $"The SMB vault is currently in use by {blocker.User} on {blocker.Machine}."
                : "Could not acquire the SMB vault lock due to concurrent contention.",
            blocker);
    }

    /// <summary>Renews the lock heartbeat while still active; detects if another owner took over after TTL expiry.</summary>
    public LockHeartbeatResult RenewHeartbeat()
    {
        var now = _clock.NowMs;
        var current = ReadCurrent();
        if (current is not null && current.OwnerId != _ownerId && !IsExpired(current))
        {
            IsHeld = false;
            return new LockHeartbeatResult(LockHeartbeatStatus.LostToOther, current);
        }
        var acquired = current?.OwnerId == _ownerId ? current.AcquiredUtcMs : now;
        var updated = new SmbLockInfo(_ownerId, _machine, _user, acquired, now, (long)_ttl.TotalMilliseconds);
        if (current is null)
        {
            if (!_channel.TryCreateNewFile(LockFileName, Serialize(updated)))
            {
                var winner = ReadCurrent();
                if (winner is not null && winner.OwnerId != _ownerId)
                {
                    IsHeld = false;
                    return new LockHeartbeatResult(LockHeartbeatStatus.LostToOther, winner);
                }
                _channel.WriteTempAndReplace(LockFileName, Serialize(updated));
            }
        }
        else
        {
            _channel.WriteTempAndReplace(LockFileName, Serialize(updated));
        }
        IsHeld = true;
        return new LockHeartbeatResult(LockHeartbeatStatus.Renewed, updated);
    }

    /// <summary>Releases the lock only if this instance still owns it.</summary>
    public void Release()
    {
        try
        {
            var current = ReadCurrent();
            if (current?.OwnerId == _ownerId)
                _channel.DeleteFile(LockFileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Offline or permission dropped during close; TTL guarantees eventual expiry.
        }
        finally
        {
            IsHeld = false;
        }
    }

    private static byte[] Serialize(SmbLockInfo info) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(info, JsonOptions));
}

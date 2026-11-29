namespace Skalda.Core;

/// <summary>Time source (unix milliseconds, UTC). Replaced by a fake in tests.</summary>
public interface IClock
{
    long NowMs { get; }
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();
    public long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public static class Ids
{
    /// <summary>New block/page/property id: a GUID in "N" format (32 lowercase hex chars).</summary>
    public static string New() => Guid.NewGuid().ToString("N");
}

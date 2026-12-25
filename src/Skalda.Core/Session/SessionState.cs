using System.Text.Json;
using System.Text.Json.Serialization;
using Skalda.Core.Saving;

namespace Skalda.Core.Session;

/// <summary>
/// Where one person left off: the open tabs of each vault (order, the active one, scroll position, the block they were typing in),
/// the database view each database showed, the sidebar, and the window's size and place. Stored in that person's own settings
/// folder (<c>session.json</c> next to their <c>settings.json</c>), so people who share a PC never see each other's tabs.
/// </summary>
public sealed class SessionState
{
    public const int CurrentFormat = 1;

    [JsonPropertyName("format")] public int Format { get; set; } = CurrentFormat;
    [JsonPropertyName("savedUtc")] public DateTime SavedUtc { get; set; }
    [JsonPropertyName("window")] public WindowGeometry? Window { get; set; }
    /// <summary>Per vault id.</summary>
    [JsonPropertyName("vaults")] public Dictionary<string, VaultSession> Vaults { get; set; } = [];

    public VaultSession For(string vaultId)
    {
        if (!Vaults.TryGetValue(vaultId, out var s)) Vaults[vaultId] = s = new VaultSession();
        return s;
    }
}

public sealed class VaultSession
{
    [JsonPropertyName("tabs")] public List<TabSession> Tabs { get; set; } = [];
    [JsonPropertyName("activeTab")] public string? ActiveTab { get; set; }
    [JsonPropertyName("expanded")] public List<string> Expanded { get; set; } = [];
    [JsonPropertyName("sidebarWidth")] public double? SidebarWidth { get; set; }
    [JsonPropertyName("sidebarCollapsed")] public bool? SidebarCollapsed { get; set; }
    /// <summary>The view each database (or linked view block) showed last: database id / owner block id → view id.</summary>
    [JsonPropertyName("databaseViews")] public Dictionary<string, string> DatabaseViews { get; set; } = [];
}

public sealed class TabSession
{
    [JsonPropertyName("page")] public string PageId { get; set; } = "";
    /// <summary>Vertical scroll position of the page (DIP).</summary>
    [JsonPropertyName("scroll")] public double ScrollOffset { get; set; }
    /// <summary>Horizontal scroll position (wide tables, full-page databases).</summary>
    [JsonPropertyName("scrollX")] public double HorizontalOffset { get; set; }
    /// <summary>The block the caret was in, if any.</summary>
    [JsonPropertyName("focus")] public string? FocusBlockId { get; set; }
    [JsonPropertyName("caret")] public int Caret { get; set; } = -1;
}

/// <summary>The window's normal (restored) bounds in physical pixels and whether it was maximized.</summary>
public sealed record WindowGeometry
{
    [JsonPropertyName("x")] public int X { get; init; }
    [JsonPropertyName("y")] public int Y { get; init; }
    [JsonPropertyName("width")] public int Width { get; init; }
    [JsonPropertyName("height")] public int Height { get; init; }
    [JsonPropertyName("maximized")] public bool Maximized { get; init; }

    public const int MinWidth = 500, MinHeight = 400;

    /// <summary>A rectangle of a monitor's work area, in physical pixels.</summary>
    public readonly record struct Area(int X, int Y, int Width, int Height)
    {
        public int Right => X + Width;
        public int Bottom => Y + Height;
    }

    /// <summary>
    /// Makes the saved bounds usable on the monitors there are now: a window whose title bar is not at least partly on a work area
    /// (a monitor was unplugged or the layout changed) is moved to the centre of the first (primary) area; a window larger than its
    /// area is shrunk to fit. Returns null when there is no area to fit into.
    /// </summary>
    public WindowGeometry? FitInto(IReadOnlyList<Area> areas)
    {
        if (areas.Count == 0) return null;
        var w = Math.Max(MinWidth, Width);
        var h = Math.Max(MinHeight, Height);
        // the title bar's middle part (the drag area) must be reachable: 120 × 32 px of it on some monitor
        var target = areas.FirstOrDefault(a => Overlap(X + 40, Y, w - 80, 32, a) >= 120 * 24);
        if (target == default)
        {
            var p = areas[0];
            w = Math.Min(w, p.Width);
            h = Math.Min(h, p.Height);
            return this with { X = p.X + (p.Width - w) / 2, Y = p.Y + (p.Height - h) / 2, Width = w, Height = h };
        }
        w = Math.Min(w, target.Width);
        h = Math.Min(h, target.Height);
        var x = Math.Clamp(X, target.X - w + 160, target.Right - 160);
        var y = Math.Clamp(Y, target.Y, target.Bottom - 48);
        return this with { X = x, Y = y, Width = w, Height = h };
    }

    private static long Overlap(int x, int y, int w, int h, Area a)
    {
        var ix = Math.Max(0, Math.Min(x + w, a.Right) - Math.Max(x, a.X));
        var iy = Math.Max(0, Math.Min(y + h, a.Bottom) - Math.Max(y, a.Y));
        return (long)ix * iy;
    }
}

/// <summary>
/// Reads and writes <see cref="SessionState"/>. Writes are atomic (a temp file flushed to disk, then renamed over the old one), so
/// a crash or a power cut leaves either the previous or the new session, never half of one. A damaged file is kept as
/// <c>session.json.bad</c> and an empty session is used.
/// </summary>
public sealed class SessionStateStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly object _gate = new();

    public string Path { get; } = path;

    /// <summary>The session file of the person whose settings file is <paramref name="settingsPath"/>.</summary>
    public static SessionStateStore NextTo(string settingsPath) =>
        new(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(settingsPath))!, "session.json"));

    public bool Exists => File.Exists(Path);

    public SessionState Load()
    {
        lock (_gate)
        {
            if (!File.Exists(Path)) return new SessionState();
            try
            {
                var s = JsonSerializer.Deserialize<SessionState>(File.ReadAllText(Path), Options) ?? new SessionState();
                s.Vaults ??= [];
                foreach (var v in s.Vaults.Values)
                {
                    v.Tabs = [.. (v.Tabs ?? []).Where(t => t is not null && !string.IsNullOrEmpty(t.PageId))];
                    v.Expanded ??= [];
                    v.DatabaseViews ??= [];
                }
                return s;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                try { File.Copy(Path, Path + ".bad", overwrite: true); } catch (IOException) { }
                Diagnostics.Log.Warning("The session file was damaged and is ignored", ex);
                return new SessionState();
            }
            catch (IOException ex)
            {
                Diagnostics.Log.Warning("The session file could not be read", ex);
                return new SessionState();
            }
        }
    }

    public void Save(SessionState state)
    {
        lock (_gate)
        {
            state.SavedUtc = DateTime.UtcNow;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var tmp = Path + ".tmp";
            var bytes = JsonSerializer.SerializeToUtf8Bytes(state, Options);
            using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                f.Write(bytes);
                f.Flush(flushToDisk: true);
            }
            File.Move(tmp, Path, overwrite: true);
        }
    }
}

/// <summary>
/// Collapses bursts of requests (every scroll tick, every tab switch) into one action <see cref="Delay"/> after the last one, on the
/// given scheduler (the UI thread in the app, a manual clock in tests). <see cref="FlushNow"/> runs a pending action at once.
/// </summary>
public sealed class Debouncer(ISaveScheduler scheduler, TimeSpan delay, Action action) : IDisposable
{
    private IDisposable? _pending;
    private bool _disposed;

    public TimeSpan Delay { get; } = delay;
    public bool IsPending => _pending is not null;

    public void Request()
    {
        if (_disposed) return;
        _pending?.Dispose();
        _pending = scheduler.Schedule(Delay, Fire);
    }

    private void Fire()
    {
        var pending = _pending;
        _pending = null;
        pending?.Dispose();
        if (!_disposed) action();
    }

    public void FlushNow()
    {
        if (_pending is null) return;
        _pending.Dispose();
        _pending = null;
        action();
    }

    public void Dispose()
    {
        _pending?.Dispose();
        _pending = null;
        _disposed = true;
    }
}

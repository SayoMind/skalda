using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Skalda.Core.Diagnostics;

public enum LogLevel { Info, Warning, Error, Fatal }

/// <summary>
/// The application log: one file per day, <c>skalda-YYYY-MM-DD.log</c>, in <see cref="Directory"/>
/// (<c>%LOCALAPPDATA%\Skalda\logs</c> unless configured). Each entry has a UTC time stamp and the level; errors also carry the
/// build version, the OS, the current language and theme and the full exception with its stack trace. A file that grows
/// past <see cref="MaxFileBytes"/> continues in <c>skalda-YYYY-MM-DD.1.log</c>, <c>.2.log</c>…; files older than
/// <see cref="RetentionDays"/> days are deleted. Writing never throws: logging must not take the app down.
/// </summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _directory;
    private static string? _lastError;
    private static bool _cleaned;

    public static long MaxFileBytes { get; set; } = 10 * 1024 * 1024;
    public static int RetentionDays { get; set; } = 14;

    /// <summary>Returns "language=… theme=…" (set by the app); included in error entries.</summary>
    public static Func<string>? Context { get; set; }

    /// <summary>Clock used for file names and time stamps (tests replace it).</summary>
    public static Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Skalda", "logs");

    public static string Directory
    {
        get => _directory ?? DefaultDirectory;
        set { lock (Gate) { _directory = value; _cleaned = false; } }
    }

    public static string Version { get; set; } =
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown";

    /// <summary>The newest Error/Fatal entry of this session, or of the newest log file when this session had none.</summary>
    public static string? LastError
    {
        get
        {
            lock (Gate) if (_lastError is not null) return _lastError;
            return ReadLastErrorFromFiles();
        }
    }

    public static void Info(string message) => Write(LogLevel.Info, message, null);
    public static void Warning(string message, Exception? ex = null) => Write(LogLevel.Warning, message, ex);
    public static void Error(string message, Exception? ex = null) => Write(LogLevel.Error, message, ex);
    public static void Fatal(string message, Exception? ex = null) => Write(LogLevel.Fatal, message, ex);

    /// <summary>The file today's entries go to (before rotation by size).</summary>
    public static string CurrentFile => Path.Combine(Directory, $"skalda-{Now().UtcDateTime:yyyy-MM-dd}.log");

    public static void Write(LogLevel level, string message, Exception? ex)
    {
        try
        {
            var now = Now();
            var sb = new StringBuilder();
            sb.Append('[').Append(now.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append("Z] ")
              .Append(level.ToString().ToUpperInvariant()).Append(' ').Append(message).Append('\n');
            if (level >= LogLevel.Error || ex is not null)
            {
                sb.Append("  version=").Append(Version)
                  .Append(" os=").Append(RuntimeInformation.OSDescription.Trim())
                  .Append(" runtime=").Append(RuntimeInformation.FrameworkDescription);
                string? ctx = null;
                try { ctx = Context?.Invoke(); } catch (Exception) { /* the context provider itself failed: log without it */ }
                if (!string.IsNullOrEmpty(ctx)) sb.Append(' ').Append(ctx);
                sb.Append('\n');
            }
            if (ex is not null) sb.Append("  ").Append(ex.ToString().Replace("\n", "\n  ")).Append('\n');
            var entry = sb.ToString();

            lock (Gate)
            {
                if (level >= LogLevel.Error) _lastError = entry.TrimEnd();
                var dir = Directory;
                System.IO.Directory.CreateDirectory(dir);
                if (!_cleaned) { _cleaned = true; Cleanup(dir, now); }
                File.AppendAllText(TargetFile(dir, now, Encoding.UTF8.GetByteCount(entry)), entry, Encoding.UTF8);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // never throw from logging
        }
    }

    private static string TargetFile(string dir, DateTimeOffset now, int incoming)
    {
        var day = now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var path = Path.Combine(dir, $"skalda-{day}.log");
        for (var i = 1; File.Exists(path) && new FileInfo(path).Length + incoming > MaxFileBytes; i++)
            path = Path.Combine(dir, $"skalda-{day}.{i}.log");
        return path;
    }

    private static void Cleanup(string dir, DateTimeOffset now)
    {
        var cutoff = now.UtcDateTime.Date.AddDays(-RetentionDays);
        foreach (var f in System.IO.Directory.EnumerateFiles(dir, "skalda-*.log"))
        {
            var name = Path.GetFileNameWithoutExtension(f)["skalda-".Length..];
            var datePart = name.Length >= 10 ? name[..10] : name;
            if (DateTime.TryParseExact(datePart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d < cutoff)
            {
                try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static string? ReadLastErrorFromFiles()
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return null;
            foreach (var f in System.IO.Directory.EnumerateFiles(Directory, "skalda-*.log").OrderByDescending(File.GetLastWriteTimeUtc))
            {
                string text;
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var r = new StreamReader(fs)) text = r.ReadToEnd();
                var entries = text.Split("\n[", StringSplitOptions.RemoveEmptyEntries);
                for (var i = entries.Length - 1; i >= 0; i--)
                {
                    var e = (i == 0 ? entries[i] : "[" + entries[i]).TrimEnd();
                    if (e.Contains("Z] ERROR ", StringComparison.Ordinal) || e.Contains("Z] FATAL ", StringComparison.Ordinal)) return e;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>Forgets the in-memory last error (tests).</summary>
    public static void ResetForTests()
    {
        lock (Gate) { _lastError = null; _cleaned = false; }
    }
}

using System.Runtime.CompilerServices;
using Skalda.Core.Diagnostics;
using Skalda.Core.Localization;

namespace Skalda.Core.Tests.Diagnostics;

/// <summary>The log is global: these tests run one at a time and restore it afterwards.</summary>
[CollectionDefinition("Log", DisableParallelization = true)]
public sealed class LogCollection;

internal static class TestLogSetup
{
    /// <summary>Tests never write into %LOCALAPPDATA%\Skalda: every test run logs into a temp folder.</summary>
    [ModuleInitializer]
    internal static void RedirectLog() =>
        Log.Directory = Path.Combine(Path.GetTempPath(), "skalda-tests-logs", Environment.ProcessId.ToString());
}

[Collection("Log")]
public sealed class LogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "skalda-tests", Guid.NewGuid().ToString("N"), "logs");
    private readonly string _before = Log.Directory;
    private DateTimeOffset _now = new(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);

    public LogTests()
    {
        Log.Directory = _dir;
        Log.Now = () => _now;
        Log.ResetForTests();
    }

    public void Dispose()
    {
        Log.Directory = _before;
        Log.Now = () => DateTimeOffset.UtcNow;
        Log.MaxFileBytes = 10 * 1024 * 1024;
        Log.Context = null;
        Log.ResetForTests();
        try { Directory.Delete(Path.GetDirectoryName(_dir)!, true); } catch (IOException) { }
    }

    [Fact]
    public void Error_IsWrittenToTheDailyFile_WithVersionOsContextAndStackTrace()
    {
        Log.Context = () => "language=de-DE theme=dark";
        Exception thrown;
        try { throw new InvalidOperationException("boom"); } catch (InvalidOperationException e) { thrown = e; }
        Log.Error("Saving failed", thrown);

        var file = Path.Combine(_dir, "skalda-2026-11-24.log");
        var text = File.ReadAllText(file);
        Assert.Contains("[2026-11-24 10:00:00.000Z] ERROR Saving failed", text);
        Assert.Contains("version=", text);
        Assert.Contains("os=", text);
        Assert.Contains("language=de-DE theme=dark", text);
        Assert.Contains("System.InvalidOperationException: boom", text);
        Assert.Contains(nameof(Error_IsWrittenToTheDailyFile_WithVersionOsContextAndStackTrace), text); // the stack trace
    }

    [Fact]
    public void Info_IsShort_AndLevelsAreMarked()
    {
        Log.Info("started");
        Log.Warning("slow");
        Log.Fatal("gone");
        var lines = File.ReadAllText(Log.CurrentFile);
        Assert.Contains("INFO started", lines);
        Assert.Contains("WARNING slow", lines);
        Assert.Contains("FATAL gone", lines);
        Assert.DoesNotContain("version=", lines.Split('\n')[0]);
    }

    [Fact]
    public void NewDay_NewFile_AndOldFilesAreDeleted()
    {
        Directory.CreateDirectory(_dir);
        var old = Path.Combine(_dir, "skalda-2026-10-01.log");
        File.WriteAllText(old, "old");
        var recent = Path.Combine(_dir, "skalda-2026-11-20.log");
        File.WriteAllText(recent, "recent");

        Log.Info("today");
        _now = _now.AddDays(1);
        Log.Info("tomorrow");

        Assert.False(File.Exists(old), "files older than the retention are removed");
        Assert.True(File.Exists(recent));
        Assert.Contains("today", File.ReadAllText(Path.Combine(_dir, "skalda-2026-11-24.log")));
        Assert.Contains("tomorrow", File.ReadAllText(Path.Combine(_dir, "skalda-2026-11-25.log")));
    }

    [Fact]
    public void BigFile_RollsOverBySize()
    {
        Log.MaxFileBytes = 300;
        for (var i = 0; i < 10; i++) Log.Info(new string('x', 100) + i);
        var files = Directory.GetFiles(_dir, "skalda-2026-11-24*.log").Select(Path.GetFileName).Order().ToList();
        Assert.True(files.Count >= 3, string.Join(",", files));
        Assert.Contains("skalda-2026-11-24.1.log", files);
        Assert.All(files, f => Assert.True(new FileInfo(Path.Combine(_dir, f!)).Length <= 300));
    }

    [Fact]
    public void LastError_ComesFromMemory_OrFromTheNewestFile()
    {
        Assert.Null(Log.LastError);
        Log.Info("fine");
        Log.Error("first", new IOException("disk"));
        Log.Error("second");
        Assert.StartsWith("[2026-11-24 10:00:00.000Z] ERROR second", Log.LastError);

        Log.ResetForTests(); // a new session: read it back from the file
        Assert.StartsWith("[2026-11-24 10:00:00.000Z] ERROR second", Log.LastError);
    }

    [Fact]
    public void BrokenContextProvider_DoesNotBreakLogging()
    {
        Log.Context = () => throw new InvalidOperationException("context");
        Log.Error("still written");
        Assert.Contains("still written", File.ReadAllText(Log.CurrentFile));
    }

    [Fact]
    public void UnwritableFolder_NeverThrows()
    {
        Log.Directory = "\0invalid";
        Log.Error("lost");
        Assert.StartsWith("[2026-11-24", Log.LastError);
    }

    [Fact]
    public void ALanguageListenerThatThrows_IsLogged_AndTheOthersStillRun()
    {
        var loc = new LocalizationService("en-US");
        var after = false;
        loc.LanguageChanged += (_, _) => throw new InvalidOperationException("broken view");
        loc.LanguageChanged += (_, _) => after = true;

        loc.SetLanguage("de-DE");

        Assert.True(after);
        Assert.Equal("de-DE", loc.LanguageTag);
        Assert.Contains("broken view", Log.LastError);
        Assert.Contains("while switching to de-DE", Log.LastError);
    }
}

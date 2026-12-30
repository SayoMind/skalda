using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using Skalda.Setup;
using Microsoft.Win32;

namespace Skalda.Setup.Tests;

/// <summary>The installer engine against a tiny fake package, in temp folders and a temp registry key. Never touches a real install.</summary>
public sealed class InstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "skalda-setup-tests", Guid.NewGuid().ToString("N"));
    private readonly string _key = @"Software\SkaldaSetupTests\" + Guid.NewGuid().ToString("N");

    public InstallerTests()
    {
        Strings.Russian = false; // the messages are asserted in English whatever language Windows runs in
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);
        try { Directory.Delete(_root, true); } catch (IOException) { }
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\SkaldaSetupTests", throwOnMissingSubKey: false); } catch (ArgumentException) { }
    }

    [Theory]
    [InlineData(5000, 3)]
    [InlineData(10000, 2)]
    public void ExtractionLimitsRejectBeforeWriting(long bytes, int entries)
    {
        var archive = MakeZip();
        var target = Dir("limited");
        Assert.Throws<InstallException>(() => InstallerEngine.Extract(archive, target, null, default, bytes, entries));
        Assert.Empty(Directory.GetFileSystemEntries(target));
    }

    [Fact]
    public void DisposingEngineLeavesInjectedClientAvailable()
    {
        using var client = new HttpClient();
        new InstallerEngine(client).Dispose();
        client.CancelPendingRequests();
    }

    private string Dir(string name) => Path.Combine(_root, name);

    private string MakeZip(string name = "payload.zip", bool withExe = true, string? extraEntry = null, string version = "1")
    {
        var path = Dir(name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        if (withExe) Write(zip, "Skalda.exe", "MZ fake exe v" + version);
        Write(zip, "Assets/readme.txt", "hello " + version);
        Write(zip, "deep/er/file.bin", new string('x', 5000));
        if (extraEntry is not null) Write(zip, extraEntry, "evil");
        return path;
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        using var w = new StreamWriter(zip.CreateEntry(name).Open());
        w.Write(text);
    }

    private InstallOptions Options(string payload, string? sha = null, string install = "app") => new()
    {
        InstallDir = Dir(install), PayloadSource = payload, Sha256 = sha ?? "", Launch = false, AddFirewallException = false, Version = "9.9.9-test",
        DesktopDir = Dir("desktop"), StartMenuDir = Dir("startmenu"), UninstallKey = _key, SetupExePath = Dir("fake-setup.exe"),
    };

    private static string Sha(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));

    [Fact]
    public async Task Install_ExtractsFiles_AddsShortcutsAndUninstallEntry()
    {
        File.WriteAllText(Dir("fake-setup.exe"), "setup");
        var zip = MakeZip();
        var progress = new List<Progress>();

        await new InstallerEngine().InstallAsync(Options(zip, Sha(zip)), new SyncProgress(progress.Add));

        var app = Dir("app");
        Assert.Equal("MZ fake exe v1", File.ReadAllText(Path.Combine(app, "Skalda.exe")));
        Assert.True(File.Exists(Path.Combine(app, "Assets", "readme.txt")));
        Assert.True(File.Exists(Path.Combine(app, "deep", "er", "file.bin")));
        Assert.True(File.Exists(Path.Combine(app, "Skalda.Setup.exe")), "the uninstaller is copied next to the app");
        Assert.True(File.Exists(Path.Combine(Dir("desktop"), "Skalda.lnk")));
        Assert.True(File.Exists(Path.Combine(Dir("startmenu"), "Skalda.lnk")));
        using (var key = Registry.CurrentUser.OpenSubKey(_key))
        {
            Assert.NotNull(key);
            Assert.Equal("Skalda", key!.GetValue("DisplayName"));
            Assert.Equal("9.9.9-test", key.GetValue("DisplayVersion"));
            Assert.Equal(app, key.GetValue("InstallLocation"));
            Assert.Contains("--uninstall", (string)key.GetValue("UninstallString")!);
        }
        Assert.Equal(1.0, progress.Last().Fraction);
        Assert.Equal(progress.Select(p => p.Fraction).OrderBy(x => x), progress.Select(p => p.Fraction));
        Assert.False(Directory.Exists(app + ".setup-new") || Directory.Exists(app + ".setup-old"), "no leftovers");
    }

    [Fact]
    public async Task LockedOldBackupDoesNotPreventUpgrade()
    {
        using var engine = new InstallerEngine();
        await engine.InstallAsync(Options(MakeZip()));
        var previous = Dir("app.setup-old");
        Directory.CreateDirectory(previous);
        using var held = File.Open(Path.Combine(previous, "locked.bin"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        await engine.InstallAsync(Options(MakeZip("update.zip", version: "2")));
        Assert.Equal("MZ fake exe v2", File.ReadAllText(Path.Combine(Dir("app"), InstallerEngine.AppExe)));
        Assert.True(held.CanWrite);
        Assert.Empty(Directory.GetDirectories(_root, "app.setup-old-*"));
    }

    [Fact]
    public async Task Shortcut_PointsAtTheInstalledExe()
    {
        var zip = MakeZip();
        await new InstallerEngine().InstallAsync(Options(zip));
        var lnk = File.ReadAllBytes(Path.Combine(Dir("desktop"), "Skalda.lnk"));
        var text = System.Text.Encoding.Unicode.GetString(lnk) + System.Text.Encoding.ASCII.GetString(lnk);
        Assert.Contains("Skalda.exe", text);
    }

    [Fact]
    public async Task Uninstall_RemovesProgram_Shortcuts_AndRegistryEntry()
    {
        var zip = MakeZip();
        var engine = new InstallerEngine();
        await engine.InstallAsync(Options(zip));

        engine.Uninstall(Options(zip));

        Assert.False(Directory.Exists(Dir("app")));
        Assert.False(File.Exists(Path.Combine(Dir("desktop"), "Skalda.lnk")));
        Assert.False(File.Exists(Path.Combine(Dir("startmenu"), "Skalda.lnk")));
        Assert.Null(Registry.CurrentUser.OpenSubKey(_key));
    }

    [Fact]
    public async Task Uninstall_LeavesTheUsersNotesAlone()
    {
        var vault = Dir("vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "skalda.db"), "notes");
        var zip = MakeZip();
        var engine = new InstallerEngine();
        await engine.InstallAsync(Options(zip));
        engine.Uninstall(Options(zip));
        Assert.Equal("notes", File.ReadAllText(Path.Combine(vault, "skalda.db")));
    }

    [Fact]
    public async Task WrongChecksum_InstallsNothing_AndKeepsTheOldVersion()
    {
        var good = MakeZip("good.zip", version: "1");
        await new InstallerEngine().InstallAsync(Options(good, Sha(good)));

        var other = MakeZip("other.zip", version: "2");
        var ex = await Assert.ThrowsAsync<InstallException>(() => new InstallerEngine().InstallAsync(Options(other, new string('0', 64))));

        Assert.Equal("hash", ex.Key);
        Assert.Equal("MZ fake exe v1", File.ReadAllText(Path.Combine(Dir("app"), "Skalda.exe")));
        Assert.False(Directory.Exists(Dir("app") + ".setup-new"));
    }

    [Fact]
    public async Task WrongChecksum_OnAFreshInstall_CreatesNoFolder()
    {
        var zip = MakeZip();
        await Assert.ThrowsAsync<InstallException>(() => new InstallerEngine().InstallAsync(Options(zip, new string('a', 64))));
        Assert.False(Directory.Exists(Dir("app")));
        Assert.False(File.Exists(Path.Combine(Dir("desktop"), "Skalda.lnk")));
        Assert.Null(Registry.CurrentUser.OpenSubKey(_key));
    }

    [Fact]
    public async Task ZipSlip_IsRejected_NothingWrittenOutside()
    {
        var zip = MakeZip(extraEntry: "../escaped.txt");
        var ex = await Assert.ThrowsAsync<InstallException>(() => new InstallerEngine().InstallAsync(Options(zip)));
        Assert.Equal("badPayload", ex.Key);
        Assert.False(File.Exists(Path.Combine(_root, "escaped.txt")));
        Assert.False(Directory.Exists(Dir("app")));
    }

    [Fact]
    public async Task PackageWithoutTheExe_IsRejected()
    {
        var zip = MakeZip(withExe: false);
        var ex = await Assert.ThrowsAsync<InstallException>(() => new InstallerEngine().InstallAsync(Options(zip)));
        Assert.Equal("badPayload", ex.Key);
        Assert.False(Directory.Exists(Dir("app")));
    }

    [Fact]
    public async Task Reinstall_ReplacesTheOldFiles()
    {
        var v1 = MakeZip("v1.zip", extraEntry: "old-only.txt", version: "1");
        await new InstallerEngine().InstallAsync(Options(v1));
        Assert.True(File.Exists(Path.Combine(Dir("app"), "old-only.txt")));

        var v2 = MakeZip("v2.zip", version: "2");
        await new InstallerEngine().InstallAsync(Options(v2));

        Assert.Equal("MZ fake exe v2", File.ReadAllText(Path.Combine(Dir("app"), "Skalda.exe")));
        Assert.False(File.Exists(Path.Combine(Dir("app"), "old-only.txt")), "files of the old version are gone");
    }

    [Theory]
    [InlineData(@"C:\"), InlineData(@"C:\Windows"), InlineData(@"C:\Program Files")]
    public async Task SystemFolders_AreRefused(string folder)
    {
        var zip = MakeZip();
        var ex = await Assert.ThrowsAsync<InstallException>(() => new InstallerEngine().InstallAsync(Options(zip) with { InstallDir = folder }));
        Assert.Equal("badFolder", ex.Key);
    }

    [Fact]
    public void PersonalFolders_AreDangerous_ButASkaldaSubfolderIsFine()
    {
        Assert.True(InstallerEngine.IsDangerous(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Assert.True(InstallerEngine.IsDangerous(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
        Assert.True(InstallerEngine.IsDangerous(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)));
        Assert.False(InstallerEngine.IsDangerous(InstallOptions.DefaultInstallDir));
        Assert.False(InstallerEngine.IsDangerous(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Skalda App")));
    }

    [Fact]
    public async Task NoPayloadConfigured_IsExplained()
    {
        var ex = await Assert.ThrowsAsync<InstallException>(() => new InstallerEngine().InstallAsync(Options("")));
        Assert.Equal("noPayload", ex.Key);
        Assert.Contains("release", Strings.Describe(ex), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PlainHttpToTheInternet_IsRefused()
    {
        var ex = await Assert.ThrowsAsync<InstallException>(() => new InstallerEngine().InstallAsync(Options("http://example.com/Skalda-win-x64.zip")));
        Assert.Equal("insecure", ex.Key);
    }

    [Fact]
    public async Task Downloads_FromAServer_ReportsProgress_AndVerifiesTheHash()
    {
        var zip = MakeZip();
        var bytes = File.ReadAllBytes(zip);
        using var server = Serve(ctx => { ctx.Response.ContentLength64 = bytes.Length; ctx.Response.OutputStream.Write(bytes); }, out var url);
        var seen = new List<string>();

        await new InstallerEngine().InstallAsync(Options(url, Sha(zip)), new SyncProgress(p => seen.Add(p.Phase)));

        Assert.True(File.Exists(Path.Combine(Dir("app"), "Skalda.exe")));
        Assert.Contains("verifying", seen);
        Assert.Contains("extracting", seen);
    }

    [Fact]
    public async Task Server404_IsReportedAsAnHttpError()
    {
        using var server = Serve(ctx => ctx.Response.StatusCode = 404, out var url);
        var ex = await Assert.ThrowsAsync<InstallException>(() => new InstallerEngine().InstallAsync(Options(url)));
        Assert.Equal("http", ex.Key);
        Assert.Contains("404", ex.Detail);
        Assert.False(Directory.Exists(Dir("app")));
    }

    [Fact]
    public async Task RemoteDownload_WithoutSha256_IsRefused()
    {
        var zip = MakeZip();
        var bytes = File.ReadAllBytes(zip);
        using var server = Serve(ctx => { ctx.Response.ContentLength64 = bytes.Length; ctx.Response.OutputStream.Write(bytes); }, out var url);
        var ex = await Assert.ThrowsAsync<InstallException>(() => new InstallerEngine().InstallAsync(Options(url, sha: "")));
        Assert.Equal("hash", ex.Key);
        Assert.False(Directory.Exists(Dir("app")));
    }

    [Fact]
    public async Task CorruptedDownload_IsCaughtByTheChecksum()
    {
        var zip = MakeZip();
        var bytes = File.ReadAllBytes(zip);
        var broken = bytes.ToArray();
        broken[^1] ^= 0xFF;
        using var server = Serve(ctx => { ctx.Response.ContentLength64 = broken.Length; ctx.Response.OutputStream.Write(broken); }, out var url);
        var ex = await Assert.ThrowsAsync<InstallException>(() => new InstallerEngine().InstallAsync(Options(url, Sha(zip))));
        Assert.Equal("hash", ex.Key);
    }

    [Fact]
    public async Task Cancel_StopsTheDownload_AndLeavesNothing()
    {
        // a slow server: 64 KB every 40 ms until the client goes away
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
        using var server = Serve(async ctx =>
        {
            ctx.Response.ContentLength64 = 500_000_000;
            var chunk = new byte[64 * 1024];
            try
            {
                while (true)
                {
                    await ctx.Response.OutputStream.WriteAsync(chunk);
                    await ctx.Response.OutputStream.FlushAsync();
                    await Task.Delay(40);
                }
            }
            catch (Exception) { /* the client cancelled */ }
        }, out var url);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new InstallerEngine().InstallAsync(Options(url), null, cts.Token));

        Assert.False(Directory.Exists(Dir("app")));
        Assert.False(Directory.Exists(Dir("app") + ".setup-new"));
    }

    // ------------------------------------------------------------------ the real exe

    [Fact]
    public void Cli_Silent_InstallsAndUninstalls_WithExitCodes()
    {
        var zip = MakeZip();
        var exe = typeof(InstallerEngine).Assembly.Location.Replace(".dll", ".exe");
        Assert.True(File.Exists(exe), exe);
        var args = new[] { "--silent", "--no-firewall", "--payload", zip, "--sha256", Sha(zip), "--dir", Dir("cli-app"), "--no-launch", "--desktop-dir", Dir("d"), "--start-menu-dir", Dir("s"), "--uninstall-key", _key };

        Assert.Equal(0, Run(exe, args));
        Assert.True(File.Exists(Path.Combine(Dir("cli-app"), "Skalda.exe")));
        Assert.True(File.Exists(Path.Combine(Dir("d"), "Skalda.lnk")));

        Assert.Equal(0, Run(exe, new[] { "--silent", "--uninstall", "--dir", Dir("cli-app"), "--desktop-dir", Dir("d"), "--start-menu-dir", Dir("s"), "--uninstall-key", _key }));
        Assert.False(Directory.Exists(Dir("cli-app")));
    }

    [Fact]
    public void Cli_ExitCodes_ForBadHashAndBadArguments()
    {
        var zip = MakeZip();
        var exe = typeof(InstallerEngine).Assembly.Location.Replace(".dll", ".exe");
        var log = Dir("log.txt");
        Assert.Equal(1, Run(exe, new[] { "--silent", "--payload", zip, "--sha256", new string('0', 64), "--dir", Dir("x"), "--no-launch", "--uninstall-key", _key, "--log", log }));
        Assert.Contains("checksum", File.ReadAllText(log), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, Run(exe, new[] { "--silent", "--frobnicate" }));
    }

    private static int Run(string exe, string[] args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("--lang");
        psi.ArgumentList.Add("en");
        using var p = Process.Start(psi)!;
        Assert.True(p.WaitForExit(60_000), "the installer did not finish");
        return p.ExitCode;
    }

    private static HttpListener Serve(Func<HttpListenerContext, Task> handler, out string url)
    {
        for (var port = 18250; ; port++)
        {
            var l = new HttpListener();
            l.Prefixes.Add($"http://127.0.0.1:{port}/");
            try { l.Start(); }
            catch (HttpListenerException) { continue; }
            url = $"http://127.0.0.1:{port}/Skalda-win-x64.zip";
            _ = Task.Run(async () =>
            {
                while (l.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = await l.GetContextAsync(); }
                    catch (Exception) { return; }
                    try { await handler(ctx); }
                    catch (Exception) { /* client went away */ }
                    finally { try { ctx.Response.Close(); } catch (Exception) { } }
                }
            });
            return l;
        }
    }

    private static HttpListener Serve(Action<HttpListenerContext> handler, out string url) => Serve(ctx => { handler(ctx); return Task.CompletedTask; }, out url);

    /// <summary>Progress&lt;T&gt; posts to the thread pool; tests want the reports in order and at once.</summary>
    private sealed class SyncProgress(Action<Progress> report) : IProgress<Progress>
    {
        public void Report(Progress value) => report(value);
    }

    [Fact]
    public async Task WinNet08_LiteralPercentPathCreatesShortcutsAndRegistration()
    {
        var o = Options(MakeZip(), install: "100% complete");
        await new InstallerEngine().InstallAsync(o);
        Assert.True(File.Exists(Dir("desktop/Skalda.lnk")));
        Assert.True(File.Exists(Dir("startmenu/Skalda.lnk")));
        using var entry = Registry.CurrentUser.OpenSubKey(_key);
        Assert.Equal(o.InstallDir, entry!.GetValue("InstallLocation"));
    }

    [Fact]
    public async Task WinNet09_LockedExecutablePreservesUninstallEntry()
    {
        var o = Options(MakeZip());
        var engine = new InstallerEngine(removeFirewall: _ => true);
        await engine.InstallAsync(o);
        using var held = File.OpenRead(Dir("app/Skalda.exe"));
        Assert.Equal("running", Assert.Throws<InstallException>(() => engine.Uninstall(o)).Key);
        using var entry = Registry.CurrentUser.OpenSubKey(_key);
        Assert.NotNull(entry);
    }

    [Fact]
    public async Task WinNet10_CleanupDenialAllowsRetry()
    {
        var o = Options(MakeZip());
        bool allowed = false;
        var engine = new InstallerEngine(removeFirewall: _ => allowed);
        await engine.InstallAsync(o);
        Assert.Equal("removeFirewall", Assert.Throws<InstallException>(() => engine.Uninstall(o)).Key);
        Assert.True(File.Exists(Dir("app/Skalda.exe")));
        allowed = true;
        engine.Uninstall(o);
        Assert.False(Directory.Exists(o.InstallDir));
    }
}

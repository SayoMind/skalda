using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Skalda.Setup;

/// <summary>Everything a run of the installer needs. The folders and the registry key can be redirected (tests do).</summary>
internal sealed record InstallOptions
{
    public string InstallDir { get; init; } = DefaultInstallDir;
    public bool DesktopShortcut { get; init; } = true;
    public bool StartMenuShortcut { get; init; } = true;
    public bool Launch { get; init; } = true;
    public bool AddFirewallException { get; init; } = true;
    /// <summary>An https URL, or the path of a local Skalda-win-x64.zip.</summary>
    public string PayloadSource { get; init; } = "";
    /// <summary>Expected SHA-256 (hex) of the payload. Empty = not checked (only allowed for local files).</summary>
    public string Sha256 { get; init; } = "";
    public string Version { get; init; } = "0.0.0";
    public string? DesktopDir { get; init; }
    public string? StartMenuDir { get; init; }
    public string UninstallKey { get; init; } = DefaultUninstallKey;
    /// <summary>The file copied into the install folder as the uninstaller (default: this exe).</summary>
    public string? SetupExePath { get; init; } = Environment.ProcessPath;

    public const string DefaultUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Skalda";
    public static string DefaultInstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Skalda");
}

/// <summary>A failure with a message the person can act on. <see cref="Key"/> picks the translated text.</summary>
internal sealed class InstallException(string key, string detail = "", Exception? inner = null) : Exception(key + (detail.Length > 0 ? ": " + detail : ""), inner)
{
    public string Key { get; } = key;
    public string Detail { get; } = detail;
}

internal sealed record Progress(double Fraction, string Phase);

/// <summary>Download, verify, unpack, shortcuts and "Apps &amp; features" entry; and the reverse.</summary>
internal sealed class InstallerEngine(
    HttpClient? http = null,
    Func<string, int, bool>? configureFirewall = null,
    Func<string, bool>? removeFirewall = null) : IDisposable
{
    public const string AppExe = "Skalda.exe", UninstallerName = "Skalda.Setup.exe";
    private readonly bool _ownsHttp = http is null;
    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }

    private readonly HttpClient _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    private readonly Func<string, int, bool> _configureFirewall = configureFirewall ?? SetupFirewallHelper.TryConfigureRules;
    private readonly Func<string, bool> _removeFirewall = removeFirewall ?? SetupFirewallHelper.TryRemoveRules;
    public bool LastFirewallConfigured { get; private set; } = true;

    public async Task InstallAsync(InstallOptions o, IProgress<Progress>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(o.PayloadSource)) throw new InstallException("noPayload");
        if (string.IsNullOrWhiteSpace(o.InstallDir)) throw new InstallException("badFolder", o.InstallDir ?? "");
        string dir;
        try { dir = Path.GetFullPath(o.InstallDir); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InstallException("badFolder", o.InstallDir, ex);
        }
        if (IsDangerous(dir)) throw new InstallException("badFolder", dir);

        var work = Path.Combine(Path.GetTempPath(), "SkaldaSetup", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var staging = dir.TrimEnd('\\', '/') + ".setup-new";
        var backup = dir.TrimEnd('\\', '/') + ".setup-old";
        try
        {
            // 1. get the zip
            var zip = Path.Combine(work, "payload.zip");
            var isRemoteUrl = Uri.TryCreate(o.PayloadSource, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
            if (isRemoteUrl)
            {
                if (uri!.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback) throw new InstallException("insecure", o.PayloadSource);
                await DownloadAsync(uri, zip, progress, ct);
            }
            else
            {
                if (!File.Exists(o.PayloadSource)) throw new InstallException("noFile", o.PayloadSource);
                File.Copy(o.PayloadSource, zip);
                progress?.Report(new Progress(0.7, "downloading"));
            }

            // 2. verify
            progress?.Report(new Progress(0.7, "verifying"));
            if (isRemoteUrl && string.IsNullOrWhiteSpace(o.Sha256))
                throw new InstallException("hash", "SHA-256 checksum is required for remote downloads.");
            if (!string.IsNullOrWhiteSpace(o.Sha256))
            {
                var actual = await HashAsync(zip, ct);
                if (!actual.Equals(o.Sha256.Trim(), StringComparison.OrdinalIgnoreCase)) throw new InstallException("hash", $"expected {o.Sha256.Trim()}, got {actual}");
            }

            // 3. unpack next to the target, then swap, so a failed install never leaves half an app behind
            progress?.Report(new Progress(0.75, "extracting"));
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Extract(zip, staging, progress, ct);
            if (!File.Exists(Path.Combine(staging, AppExe))) throw new InstallException("badPayload", AppExe + " is missing");

            progress?.Report(new Progress(0.95, "finishing"));
            if (Directory.Exists(backup))
            {
                TryDelete(backup);
                if (Directory.Exists(backup))
                {
                    Trace.TraceWarning("Previous installation backup is locked. Using a separate rollback directory.");
                    backup += "-" + Guid.NewGuid().ToString("N");
                }
            }
            try
            {
                if (Directory.Exists(dir)) Directory.Move(dir, backup);
            }
            catch (IOException ex) { throw new InstallException("running", dir, ex); }
            catch (UnauthorizedAccessException ex) { throw new InstallException("running", dir, ex); }
            try { Directory.Move(staging, dir); }
            catch
            {
                if (Directory.Exists(backup) && !Directory.Exists(dir)) Directory.Move(backup, dir); // put the old version back
                throw;
            }
            TryDelete(backup);
            if (Directory.Exists(backup)) Trace.TraceWarning("Previous installation files remain locked after upgrade.");

            // 4. the uninstaller, shortcuts, registry
            if (o.SetupExePath is { } self && File.Exists(self))
                File.Copy(self, Path.Combine(dir, UninstallerName), overwrite: true);
            var exe = Path.Combine(dir, AppExe);
            WriteUninstallEntry(o, dir);
            if (o.DesktopShortcut) ShellLink.Create(Path.Combine(DesktopDir(o), "Skalda.lnk"), exe, dir);
            if (o.StartMenuShortcut) ShellLink.Create(Path.Combine(StartMenuDir(o), "Skalda.lnk"), exe, dir);
            LastFirewallConfigured = !o.AddFirewallException || _configureFirewall(exe, SetupFirewallHelper.DefaultP2PTcpPort);
            progress?.Report(new Progress(1, "done"));

            if (o.Launch && !SetupFirewallHelper.IsProcessElevated())
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = true })?.Dispose();
        }
        finally
        {
            TryDelete(work);
            if (Directory.Exists(staging)) TryDelete(staging);
        }
    }

    /// <summary>Removes the program, shortcuts and the registry entry. Notes and vaults are the person's data and stay.</summary>
    public void Uninstall(InstallOptions o)
    {
        string? dir = null;
        using (var key = Registry.CurrentUser.OpenSubKey(o.UninstallKey)) dir = key?.GetValue("InstallLocation") as string;
        dir ??= o.InstallDir;
        dir = Path.GetFullPath(dir);
        if (IsDangerous(dir)) throw new InstallException("badFolder", dir);

        var app = Path.Combine(dir, AppExe);
        try
        {
            if (File.Exists(app))
            {
                using var exclusive = File.Open(app, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InstallException("running", dir, ex);
        }
        if (!_removeFirewall(app)) throw new InstallException("removeFirewall", app);
        try { File.Delete(app); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InstallException("running", dir, ex);
        }
        TryDeleteFile(Path.Combine(DesktopDir(o), "Skalda.lnk"));
        TryDeleteFile(Path.Combine(StartMenuDir(o), "Skalda.lnk"));
        Registry.CurrentUser.DeleteSubKeyTree(o.UninstallKey, throwOnMissingSubKey: false);
        if (!Directory.Exists(dir)) return;
        TryDelete(dir);
        if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
        {
            // This very exe is inside the folder: schedule a stdin-safe, env-var-passed deferred delete without cmd.exe %VAR% expansion
            Process.Start(BuildDeferredSelfDeleteStartInfo(dir));
        }
    }

    internal static ProcessStartInfo BuildDeferredSelfDeleteStartInfo(string dir)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add("Start-Sleep -Seconds 3; if ($env:SKALDA_DELETE_DIR -and (Test-Path -LiteralPath $env:SKALDA_DELETE_DIR)) { Remove-Item -LiteralPath $env:SKALDA_DELETE_DIR -Recurse -Force -ErrorAction SilentlyContinue }");
        psi.Environment["SKALDA_DELETE_DIR"] = dir;
        return psi;
    }

    // ------------------------------------------------------------------ pieces

    private async Task DownloadAsync(Uri uri, string target, IProgress<Progress>? progress, CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) throw new InstallException("http", $"{(int)response.StatusCode} {response.ReasonPhrase} — {uri}");
            var total = response.Content.Headers.ContentLength ?? 0;
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(target);
            var buffer = new byte[256 * 1024];
            long read = 0;
            int n;
            var lastReport = Stopwatch.StartNew();
            while ((n = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, n), ct);
                read += n;
                if (lastReport.ElapsedMilliseconds > 100)
                {
                    lastReport.Restart();
                    progress?.Report(new Progress(total > 0 ? 0.7 * read / total : 0.35, $"downloading|{read}|{total}"));
                }
            }
        }
        catch (HttpRequestException ex) { throw new InstallException("network", ex.Message, ex); }
    }

    internal static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        await using var s = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(s, ct));
    }

    /// <summary>Unpacks without trusting entry names: nothing may land outside <paramref name="target"/>.</summary>
    internal static void Extract(string zipPath, string target, IProgress<Progress>? progress, CancellationToken ct,
        long maxBytes = 2L * 1024 * 1024 * 1024, int maxEntries = 20000)
    {
        Directory.CreateDirectory(target);
        var root = Path.GetFullPath(target).TrimEnd('\\') + Path.DirectorySeparatorChar;
        var rootNoSlash = root.TrimEnd('\\');
        using var zip = ZipFile.OpenRead(zipPath);
        if (zip.Entries.Count > maxEntries) throw new InstallException("badPayload", "Too many entries");
        foreach (var entry in zip.Entries)
        {
            if (entry.Length < 0 || entry.Length > maxBytes) throw new InstallException("badPayload", "Archive too large");
            maxBytes -= entry.Length;
        }
        var buffer = new byte[81920];
        var done = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var dest = Path.GetFullPath(Path.Combine(target, entry.FullName));
            var isRootDirEntry = string.Equals(dest.TrimEnd('\\', '/'), rootNoSlash, StringComparison.OrdinalIgnoreCase)
                                 && (string.IsNullOrEmpty(entry.Name) || entry.FullName is "." or "./" or ".\\");
            if (isRootDirEntry) continue;
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InstallException("badPayload", "unsafe path " + entry.FullName);
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) { Directory.CreateDirectory(dest); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var input = entry.Open();
            using var output = File.Create(dest);
            long remaining = entry.Length;
            int read;
            while ((read = input.Read(buffer)) != 0)
            {
                ct.ThrowIfCancellationRequested();
                if (read > remaining) throw new InstallException("badPayload", "Invalid entry size");
                output.Write(buffer, 0, read);
                remaining -= read;
            }
            if (remaining != 0) throw new InstallException("badPayload", "Truncated entry");
            if (++done % 25 == 0) progress?.Report(new Progress(0.75 + 0.2 * done / Math.Max(1, zip.Entries.Count), "extracting"));
        }
    }

    private static void WriteUninstallEntry(InstallOptions o, string dir)
    {
        using var key = Registry.CurrentUser.CreateSubKey(o.UninstallKey);
        var exe = Path.Combine(dir, AppExe);
        key.SetValue("DisplayName", "Skalda");
        key.SetValue("DisplayVersion", o.Version);
        key.SetValue("Publisher", "Skalda");
        key.SetValue("InstallLocation", dir);
        key.SetValue("DisplayIcon", exe);
        key.SetValue("UninstallString", $"\"{Path.Combine(dir, UninstallerName)}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(DirSize(dir) / 1024), RegistryValueKind.DWord);
    }

    private static string DesktopDir(InstallOptions o) => o.DesktopDir ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private static string StartMenuDir(InstallOptions o) => o.StartMenuDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs));

    /// <summary>Refuses roots, drive letters, UNC share roots, the user profile itself and the system folders.</summary>
    internal static bool IsDangerous(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return true;
        string full;
        try { full = Path.GetFullPath(dir).TrimEnd('\\', '/'); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return true; }
        if (full.Length <= 3) return true; // "C:" / "C:\"
        var pathRoot = Path.GetPathRoot(full)?.TrimEnd('\\', '/');
        if (!string.IsNullOrEmpty(pathRoot) && string.Equals(pathRoot, full, StringComparison.OrdinalIgnoreCase))
            return true; // Drive root or UNC share root (\\server\share)
        var guarded = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        };
        return guarded.Any(g => g.Length > 0 && string.Equals(Path.GetFullPath(g).TrimEnd('\\', '/'), full, StringComparison.OrdinalIgnoreCase));
    }

    private static long DirSize(string dir) =>
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);

    private static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>The build-time settings baked in by the release script.</summary>
    public static (string Url, string Sha256, string Version) Baked()
    {
        var asm = typeof(InstallerEngine).Assembly;
        string Meta(string key) => asm.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value ?? "";
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        return (Meta("PayloadUrl"), Meta("PayloadSha256"), info.Split('+')[0]);
    }
}

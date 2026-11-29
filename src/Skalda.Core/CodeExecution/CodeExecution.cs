using System.Diagnostics;
using System.Text;

namespace Skalda.Core.CodeExecution;

/// <summary>What a code block can be run as.</summary>
public enum ScriptKind { None, PowerShell, Cmd, Bash, Python, Node, CSharp, Html, Svg }

/// <summary>Where the output goes: a panel under the block, or a real shell window.</summary>
public enum RunMode { Inline, Terminal }

/// <summary>Maps the language name of a code block to what can be run. Names are the ones of the language picker plus common aliases.</summary>
public static class RunnableLanguages
{
    public static ScriptKind Resolve(string? language) => (language ?? "").Trim().ToLowerInvariant() switch
    {
        "powershell" or "pwsh" or "ps1" or "ps" => ScriptKind.PowerShell,
        "cmd" or "bat" or "batch" => ScriptKind.Cmd,
        "bash" or "sh" or "shell" or "zsh" => ScriptKind.Bash,
        "python" or "py" or "python3" => ScriptKind.Python,
        "javascript" or "js" or "node" or "nodejs" => ScriptKind.Node,
        "c#" or "csharp" or "cs" => ScriptKind.CSharp,
        "html" or "htm" => ScriptKind.Html,
        "svg" => ScriptKind.Svg,
        _ => ScriptKind.None, // json, yaml, xml, markdown, text, css, sql … : nothing to run
    };

    public static bool IsRunnable(string? language) => Resolve(language) != ScriptKind.None;

    /// <summary>Only the shells and a few interpreters have an interactive window; a page preview has none.</summary>
    public static bool SupportsTerminal(ScriptKind kind) => kind is not (ScriptKind.None or ScriptKind.Html or ScriptKind.Svg);

    public static bool SupportsInline(ScriptKind kind) => kind is not (ScriptKind.None or ScriptKind.Html or ScriptKind.Svg);
}

/// <summary>A tool needed to run a block is not installed. <see cref="Tool"/> names it for the message ("pwsh / powershell", "Python", …).</summary>
public sealed class MissingToolException(string tool) : Exception($"Tool not found: {tool}")
{
    public string Tool { get; } = tool;
}

/// <summary>Finds executables. Injectable so tests do not depend on what is installed.</summary>
public interface IToolLocator
{
    string? Find(string exeName);
    string? DotnetMajorVersion();
}

/// <summary>Looks on PATH and in the usual install folders (Git Bash, .NET, Windows Terminal). The Microsoft Store "python.exe" stubs are skipped.</summary>
public sealed class ToolLocator : IToolLocator
{
    public static ToolLocator Default { get; } = new();

    public string? Find(string exeName)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), exeName);
                if (!File.Exists(candidate)) continue;
                if (IsStoreStub(candidate)) continue;
                return candidate;
            }
            catch (ArgumentException) { /* an invalid PATH entry */ }
        }
        return null;
    }

    /// <summary>A zero-byte alias in WindowsApps opens the Store instead of running Python.</summary>
    private static bool IsStoreStub(string path)
    {
        if (path.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) < 0) return false;
        var name = Path.GetFileName(path);
        if (!name.StartsWith("python", StringComparison.OrdinalIgnoreCase)) return false;
        try { return new FileInfo(path).Length == 0; } catch (IOException) { return true; }
    }

    public string? DotnetMajorVersion()
    {
        var dotnet = Find("dotnet.exe") ?? Find("dotnet");
        if (dotnet is null) return null;
        try
        {
            var psi = new ProcessStartInfo(dotnet, "--version") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            if (p is null) return null;
            var text = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit(8000);
            var dot = text.IndexOf('.');
            return dot > 0 && int.TryParse(text[..dot], out _) ? text[..dot] : null;
        }
        catch (Exception) { return null; }
    }
}

/// <summary>What will be started for one run. <see cref="Arguments"/> is what the process gets (already quoted), <see cref="Files"/> the temp files to clean up later.</summary>
public sealed record RunPlan(ScriptKind Kind, string FileName, IReadOnlyList<string> ArgumentList, string WorkingDirectory, string ScriptPath, string ToolName)
{
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();
}

/// <summary>The outcome of an inline run.</summary>
public sealed record RunResult(int ExitCode, long ElapsedMs, bool Cancelled, bool TimedOut)
{
    public bool Succeeded => ExitCode == 0 && !Cancelled && !TimedOut;
}

/// <summary>A line of output from a running script.</summary>
public readonly record struct OutputLine(bool IsError, string Text);

/// <summary>
/// Turns the code of a block into a script file (UTF-8 so Cyrillic, quotes, pipes and several lines survive) and runs it, either captured
/// in the panel under the block or in a real shell window. Nothing here runs by itself: the UI calls it only after an explicit click.
/// </summary>
public sealed class CodeRunner
{
    private readonly IToolLocator _tools;
    private readonly string _runsDir;

    /// <param name="runsDir">Where script files are written: <c>%TEMP%\Skalda\Runs</c> by default.</param>
    public CodeRunner(IToolLocator? tools = null, string? runsDir = null)
    {
        _tools = tools ?? ToolLocator.Default;
        _runsDir = runsDir ?? DefaultRunsDirectory;
    }

    public static string DefaultRunsDirectory => Path.Combine(Path.GetTempPath(), "Skalda", "Runs");

    public string RunsDirectory => _runsDir;

    // ------------------------------------------------------------------ script text

    private static readonly UTF8Encoding Utf8Bom = new(true);
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>PowerShell reads a .ps1 as ANSI unless it has a BOM: UTF-8 with BOM, CRLF, and the console switched to UTF-8 for the output.</summary>
    public static byte[] PowerShellScript(string code) =>
        Utf8Bom.GetPreamble().Concat(Utf8NoBom.GetBytes(
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8\r\n$OutputEncoding = [System.Text.Encoding]::UTF8\r\n" + NormalizeLines(code, "\r\n"))).ToArray();

    /// <summary>cmd: the code page is switched to UTF-8 first; CRLF line ends.</summary>
    public static byte[] CmdScript(string code) =>
        Utf8NoBom.GetBytes("@echo off\r\nchcp 65001 >nul\r\n" + NormalizeLines(code, "\r\n"));

    /// <summary>A shell script must have LF line ends (a CR breaks every command) and no BOM.</summary>
    public static byte[] ShellScript(string code) => Utf8NoBom.GetBytes(NormalizeLines(code, "\n"));

    public static byte[] PlainScript(string code) => Utf8NoBom.GetBytes(NormalizeLines(code, "\n"));

    private static string NormalizeLines(string code, string eol)
    {
        var text = (code ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        if (!text.EndsWith('\n')) text += "\n";
        return eol == "\n" ? text : text.Replace("\n", eol);
    }

    /// <summary>The Windows path as WSL sees it: <c>C:\a\b.sh</c> → <c>/mnt/c/a/b.sh</c>.</summary>
    public static string ToWslPath(string windowsPath)
    {
        var full = Path.GetFullPath(windowsPath).Replace('\\', '/');
        return full.Length > 2 && full[1] == ':' ? "/mnt/" + char.ToLowerInvariant(full[0]) + full[2..] : full;
    }

    // ------------------------------------------------------------------ planning

    /// <summary>
    /// Writes the script file and works out the command line. Throws <see cref="MissingToolException"/> when the interpreter is not
    /// installed (nothing is written then).
    /// </summary>
    public RunPlan Plan(ScriptKind kind, string code, RunMode mode)
    {
        if (kind is ScriptKind.None or ScriptKind.Html or ScriptKind.Svg) throw new InvalidOperationException($"{kind} has no command line");
        Directory.CreateDirectory(_runsDir);
        var id = "run-" + Guid.NewGuid().ToString("N")[..10];
        switch (kind)
        {
            case ScriptKind.PowerShell:
            {
                var exe = _tools.Find("pwsh.exe") ?? _tools.Find("powershell.exe") ?? throw new MissingToolException("PowerShell (pwsh / powershell)");
                var file = Write(id + ".ps1", PowerShellScript(code));
                var args = new List<string> { "-NoProfile", "-ExecutionPolicy", "Bypass" };
                if (mode == RunMode.Terminal) args.Add("-NoExit");
                args.AddRange(["-File", file]);
                return new RunPlan(kind, exe, args, _runsDir, file, Path.GetFileNameWithoutExtension(exe));
            }
            case ScriptKind.Cmd:
            {
                var exe = _tools.Find("cmd.exe") ?? Path.Combine(Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows", "System32", "cmd.exe");
                var file = Write(id + ".cmd", CmdScript(code));
                var args = new List<string> { "/d", mode == RunMode.Terminal ? "/k" : "/c", file };
                return new RunPlan(kind, exe, args, _runsDir, file, "cmd");
            }
            case ScriptKind.Bash:
            {
                var file = Write(id + ".sh", ShellScript(code));
                var git = FindGitBash();
                if (git is not null) return new RunPlan(kind, git, [file.Replace('\\', '/')], _runsDir, file, "Git Bash");
                var wsl = _tools.Find("wsl.exe") ?? throw new MissingToolException("Git Bash (bash.exe) or WSL (wsl.exe)");
                return new RunPlan(kind, wsl, ["-e", "bash", ToWslPath(file)], _runsDir, file, "WSL");
            }
            case ScriptKind.Python:
            {
                var env = new Dictionary<string, string> { ["PYTHONIOENCODING"] = "utf-8", ["PYTHONUTF8"] = "1" };
                var python = _tools.Find("python.exe");
                var py = python is null ? _tools.Find("py.exe") ?? throw new MissingToolException("Python (python / py)") : null;
                var file = Write(id + ".py", PlainScript(code));
                if (python is not null) return new RunPlan(kind, python, ["-u", file], _runsDir, file, "Python") { Environment = env };
                return new RunPlan(kind, py!, ["-3", "-u", file], _runsDir, file, "Python") { Environment = env };
            }
            case ScriptKind.Node:
            {
                var node = _tools.Find("node.exe") ?? throw new MissingToolException("Node.js (node)");
                var file = Write(id + ".js", PlainScript(code));
                return new RunPlan(kind, node, [file], _runsDir, file, "Node.js");
            }
            case ScriptKind.CSharp:
            {
                var dotnet = _tools.Find("dotnet.exe") ?? throw new MissingToolException(".NET SDK (dotnet)");
                var major = _tools.DotnetMajorVersion() ?? throw new MissingToolException(".NET SDK (dotnet)");
                var dir = Path.Combine(_runsDir, id);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, id + ".csproj"),
                    $"""
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup>
                        <OutputType>Exe</OutputType>
                        <TargetFramework>net{major}.0</TargetFramework>
                        <ImplicitUsings>enable</ImplicitUsings>
                        <Nullable>enable</Nullable>
                        <InvariantGlobalization>true</InvariantGlobalization>
                        <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
                      </PropertyGroup>
                    </Project>
                    """, Utf8NoBom);
                File.WriteAllText(Path.Combine(dir, "SkaldaInit.cs"),
                    "static class SkaldaInit { [System.Runtime.CompilerServices.ModuleInitializer] internal static void Init() { try { Console.OutputEncoding = new System.Text.UTF8Encoding(false); Console.InputEncoding = new System.Text.UTF8Encoding(false); } catch (Exception) { } } }\n", Utf8NoBom);
                var program = Path.Combine(dir, "Program.cs");
                File.WriteAllBytes(program, PlainScript(code));
                var env = new Dictionary<string, string> { ["DOTNET_NOLOGO"] = "1", ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1", ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1" };
                return new RunPlan(kind, dotnet, ["run", "--project", dir, "--nologo", "-v", "q"], dir, program, ".NET SDK") { Environment = env };
            }
            default:
                throw new InvalidOperationException(kind.ToString());
        }
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_runsDir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>Git Bash, not the WSL launcher that sits at System32\bash.exe.</summary>
    private string? FindGitBash()
    {
        string?[] roots =
        [
            Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetEnvironmentVariable("ProgramW6432"),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
            Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "Programs"),
        ];
        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r)))
            foreach (var rel in new[] { @"Git\bin\bash.exe", @"Git\usr\bin\bash.exe" })
            {
                var p = Path.Combine(root!, rel);
                if (File.Exists(p)) return p;
            }
        // git.exe sits in <Git>\cmd or <Git>\bin: bash.exe is next to it
        var git = _tools.Find("git.exe");
        if (git is not null)
        {
            var dir = Path.GetDirectoryName(git)!;
            foreach (var p in new[] { Path.Combine(dir, "..", "bin", "bash.exe"), Path.Combine(dir, "..", "usr", "bin", "bash.exe") })
                if (File.Exists(p)) return Path.GetFullPath(p);
        }
        return null;
    }

    // ------------------------------------------------------------------ inline run

    /// <summary>
    /// Runs the plan with stdout/stderr captured line by line. Cancelling kills the whole process tree (a hung script and its
    /// children). The standard input is closed, so a script that waits for input ends instead of hanging.
    /// </summary>
    public static async Task<RunResult> RunInlineAsync(RunPlan plan, Action<OutputLine> onOutput, CancellationToken cancel = default, TimeSpan? timeout = null)
    {
        var psi = new ProcessStartInfo(plan.FileName)
        {
            WorkingDirectory = plan.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom,
        };
        foreach (var a in plan.ArgumentList) psi.ArgumentList.Add(a);
        foreach (var (k, v) in plan.Environment) psi.Environment[k] = v;

        var sw = Stopwatch.StartNew();
        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var gate = new object();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (gate) onOutput(new OutputLine(false, e.Data)); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (gate) onOutput(new OutputLine(true, e.Data)); };
        if (!process.Start()) throw new InvalidOperationException("The process did not start");
        try { process.StandardInput.Close(); } catch (IOException) { }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var cancelled = false;
        var timedOut = false;
        using var timeoutCts = timeout is { } t ? new CancellationTokenSource(t) : new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, timeoutCts.Token);
        try { await process.WaitForExitAsync(linked.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            timedOut = timeout is not null && timeoutCts.IsCancellationRequested && !cancel.IsCancellationRequested;
            cancelled = !timedOut;
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            try { await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false); } catch (InvalidOperationException) { }
        }
        // drain the asynchronous readers
        try { process.WaitForExit(); } catch (InvalidOperationException) { }
        sw.Stop();
        int code;
        try { code = process.ExitCode; } catch (InvalidOperationException) { code = -1; }
        return new RunResult(cancelled ? -1 : code, sw.ElapsedMilliseconds, cancelled, timedOut);
    }

    // ------------------------------------------------------------------ terminal run

    /// <summary>What <see cref="LaunchInTerminal"/> will start, split from the start itself so it can be tested.</summary>
    public sealed record TerminalLaunch(string FileName, string Arguments, bool UseShellExecute, string WorkingDirectory, string Description);

    /// <summary>
    /// A real window that stays open: Windows Terminal (<c>wt.exe</c>) when installed, else a native console window. PowerShell gets
    /// <c>-NoExit</c>; everything else runs inside <c>cmd /k</c> through a small launcher so the window shows the result and the
    /// exit code and accepts more input.
    /// </summary>
    public TerminalLaunch PlanTerminal(RunPlan plan)
    {
        string shellExe, shellArgs;
        if (plan.Kind == ScriptKind.PowerShell)
        {
            shellExe = plan.FileName;
            shellArgs = string.Join(' ', plan.ArgumentList.Select(Quote));
        }
        else if (plan.Kind == ScriptKind.Cmd)
        {
            shellExe = plan.FileName;
            shellArgs = "/d /k " + Quote(plan.ScriptPath);
        }
        else
        {
            var launcher = Path.Combine(_runsDir, Path.GetFileNameWithoutExtension(plan.ScriptPath) + "-launch.cmd");
            var line = Quote(plan.FileName) + " " + string.Join(' ', plan.ArgumentList.Select(Quote));
            var sets = string.Concat(plan.Environment.Select(kv => $"set \"{kv.Key}={kv.Value}\"\r\n"));
            File.WriteAllBytes(launcher, Utf8NoBom.GetBytes($"@echo off\r\nchcp 65001 >nul\r\ncd /d {Quote(plan.WorkingDirectory)}\r\n{sets}{line}\r\necho.\r\necho [exit code %errorlevel%]\r\n"));
            shellExe = _tools.Find("cmd.exe") ?? "cmd.exe";
            shellArgs = "/d /k " + Quote(launcher);
        }

        var wt = _tools.Find("wt.exe");
        if (wt is not null)
            return new TerminalLaunch(wt, $"-d {Quote(plan.WorkingDirectory)} {Quote(shellExe)} {shellArgs}", false, plan.WorkingDirectory, "Windows Terminal");
        // cmd /k needs its whole command line in one more pair of quotes when the path has spaces
        return new TerminalLaunch(shellExe, shellArgs, true, plan.WorkingDirectory, "console window");
    }

    /// <summary>Opens the terminal window for a plan.</summary>
    public TerminalLaunch LaunchInTerminal(RunPlan plan)
    {
        var launch = PlanTerminal(plan);
        Process.Start(new ProcessStartInfo(launch.FileName, launch.Arguments) { UseShellExecute = launch.UseShellExecute, WorkingDirectory = launch.WorkingDirectory })?.Dispose();
        return launch;
    }

    private static string Quote(string s) => s.Length > 0 && s.IndexOfAny([' ', '\t', '"', '&', '(', ')', '^', '%', ';']) < 0 ? s : "\"" + s.Replace("\"", "\\\"") + "\"";

    // ------------------------------------------------------------------ preview and housekeeping

    /// <summary>Writes the page or image to a file and opens it with the default program (the browser).</summary>
    public string WritePreview(ScriptKind kind, string code)
    {
        Directory.CreateDirectory(_runsDir);
        var ext = kind == ScriptKind.Svg ? ".svg" : ".html";
        var text = code ?? "";
        if (kind == ScriptKind.Html && text.IndexOf("<meta charset", StringComparison.OrdinalIgnoreCase) < 0)
            text = "<meta charset=\"utf-8\">\n" + text;
        return Write("preview-" + Guid.NewGuid().ToString("N")[..10] + ext, Utf8NoBom.GetBytes(text));
    }

    public static void OpenWithDefaultProgram(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();

    /// <summary>Deletes script files older than <paramref name="maxAge"/>; the runs folder never grows without end.</summary>
    public void CleanOld(TimeSpan maxAge)
    {
        try
        {
            if (!Directory.Exists(_runsDir)) return;
            var limit = DateTime.UtcNow - maxAge;
            foreach (var entry in Directory.EnumerateFileSystemEntries(_runsDir))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(entry) > limit) continue;
                    if (Directory.Exists(entry)) Directory.Delete(entry, true); else File.Delete(entry);
                }
                catch (Exception) { /* in use: next time */ }
            }
        }
        catch (Exception) { }
    }
}

/// <summary>Which pages the person has allowed to run code in this session ("Remember for this page"). Nothing is stored on disk.</summary>
public sealed class RunConsent
{
    private readonly HashSet<string> _pages = [];

    public bool IsApproved(string pageId) => _pages.Contains(pageId);
    public void Approve(string pageId) => _pages.Add(pageId);
    public void Revoke(string pageId) => _pages.Remove(pageId);
}

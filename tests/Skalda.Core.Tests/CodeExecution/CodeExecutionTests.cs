using System.Text;
using Skalda.Core.CodeExecution;

namespace Skalda.Core.Tests.CodeExecution;

public class CodeExecutionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "skalda-run-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private sealed class FakeTools(params string[] present) : IToolLocator
    {
        public string? Find(string exeName) => present.Contains(exeName, StringComparer.OrdinalIgnoreCase) ? @"C:\fake\" + exeName : null;
        public string? DotnetMajorVersion() => present.Contains("dotnet.exe") ? "10" : null;
    }

    private static List<OutputLine> Collect(RunPlan plan, out RunResult result, CancellationToken ct = default, TimeSpan? timeout = null)
    {
        var lines = new List<OutputLine>();
        result = CodeRunner.RunInlineAsync(plan, lines.Add, ct, timeout).GetAwaiter().GetResult();
        return lines;
    }

    // ------------------------------------------------------------------ languages

    [Theory]
    [InlineData("powershell", ScriptKind.PowerShell)]
    [InlineData("pwsh", ScriptKind.PowerShell)]
    [InlineData("ps1", ScriptKind.PowerShell)]
    [InlineData("cmd", ScriptKind.Cmd)]
    [InlineData("bat", ScriptKind.Cmd)]
    [InlineData("batch", ScriptKind.Cmd)]
    [InlineData("bash", ScriptKind.Bash)]
    [InlineData("sh", ScriptKind.Bash)]
    [InlineData("python", ScriptKind.Python)]
    [InlineData("py", ScriptKind.Python)]
    [InlineData("javascript", ScriptKind.Node)]
    [InlineData("js", ScriptKind.Node)]
    [InlineData("node", ScriptKind.Node)]
    [InlineData("c#", ScriptKind.CSharp)]
    [InlineData("csharp", ScriptKind.CSharp)]
    [InlineData("cs", ScriptKind.CSharp)]
    [InlineData("html", ScriptKind.Html)]
    [InlineData("svg", ScriptKind.Svg)]
    [InlineData("PowerShell", ScriptKind.PowerShell)]
    public void Language_Resolves(string name, ScriptKind kind) => Assert.Equal(kind, RunnableLanguages.Resolve(name));

    [Theory]
    [InlineData("json")] [InlineData("yaml")] [InlineData("xml")] [InlineData("markdown")] [InlineData("plain")] [InlineData("css")] [InlineData("text")] [InlineData("")] [InlineData(null)]
    public void NonExecutableFormats_HaveNoRunButton(string? name) => Assert.False(RunnableLanguages.IsRunnable(name));

    // ------------------------------------------------------------------ script files

    [Fact]
    public void PowerShellScript_IsUtf8WithBom_AndCrLf_AndKeepsCyrillic()
    {
        var bytes = CodeRunner.PowerShellScript("Write-Output 'Привет'\nGet-Date | Out-Null");
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var text = new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("Привет", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        Assert.Contains("OutputEncoding", text);
    }

    [Fact]
    public void CmdScript_SwitchesToUtf8_AndUsesCrLf()
    {
        var text = Encoding.UTF8.GetString(CodeRunner.CmdScript("echo Привет\necho two"));
        Assert.StartsWith("@echo off\r\nchcp 65001 >nul\r\n", text);
        Assert.Contains("echo Привет\r\necho two\r\n", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
    }

    [Fact]
    public void ShellScript_HasLfOnly_AndNoBom()
    {
        var bytes = CodeRunner.ShellScript("echo a\r\necho b\r\n");
        Assert.NotEqual(0xEF, bytes[0]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Equal("echo a\necho b\n", text);
        Assert.DoesNotContain('\r', text);
    }

    [Fact]
    public void WslPath_IsTranslated() => Assert.Equal("/mnt/c/Users/me/x.sh", CodeRunner.ToWslPath(@"C:\Users\me\x.sh"));

    // ------------------------------------------------------------------ planning

    [Fact]
    public void PowerShell_PrefersPwsh_ThenWindowsPowerShell_AndUsesAFileWithBypass()
    {
        var both = new CodeRunner(new FakeTools("pwsh.exe", "powershell.exe"), _dir).Plan(ScriptKind.PowerShell, "Get-Date", RunMode.Inline);
        Assert.EndsWith("pwsh.exe", both.FileName);
        Assert.Equal(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File"], both.ArgumentList.Take(4).ToArray());
        Assert.EndsWith(".ps1", both.ArgumentList[^1]);
        Assert.StartsWith(_dir, both.ArgumentList[^1]);
        Assert.DoesNotContain("-NoExit", both.ArgumentList);

        var only = new CodeRunner(new FakeTools("powershell.exe"), _dir).Plan(ScriptKind.PowerShell, "x", RunMode.Terminal);
        Assert.EndsWith("powershell.exe", only.FileName);
        Assert.Contains("-NoExit", only.ArgumentList);
    }

    [Fact]
    public void Cmd_UsesSlashC_Inline_AndSlashK_InTerminal()
    {
        var runner = new CodeRunner(new FakeTools("cmd.exe"), _dir);
        Assert.Equal("/c", runner.Plan(ScriptKind.Cmd, "echo 1", RunMode.Inline).ArgumentList[1]);
        Assert.Equal("/k", runner.Plan(ScriptKind.Cmd, "echo 1", RunMode.Terminal).ArgumentList[1]);
    }

    [Theory]
    [InlineData(ScriptKind.PowerShell, "PowerShell")]
    [InlineData(ScriptKind.Python, "Python")]
    [InlineData(ScriptKind.Node, "Node.js")]
    [InlineData(ScriptKind.CSharp, ".NET SDK")]
    public void MissingInterpreter_NamesTheTool_AndWritesNothing(ScriptKind kind, string tool)
    {
        var runner = new CodeRunner(new FakeTools(), _dir);
        var ex = Assert.Throws<MissingToolException>(() => runner.Plan(kind, "x", RunMode.Inline));
        Assert.Contains(tool, ex.Tool);
        Assert.False(Directory.Exists(_dir) && Directory.EnumerateFileSystemEntries(_dir).Any());
    }

    [Fact]
    public void Python_FallsBackToThePyLauncher()
    {
        var plan = new CodeRunner(new FakeTools("py.exe"), _dir).Plan(ScriptKind.Python, "print(1)", RunMode.Inline);
        Assert.EndsWith("py.exe", plan.FileName);
        Assert.Equal("-3", plan.ArgumentList[0]);
        Assert.Equal("utf-8", plan.Environment["PYTHONIOENCODING"]);
    }

    [Fact]
    public void CSharp_BuildsAnIsolatedMiniProject()
    {
        var plan = new CodeRunner(new FakeTools("dotnet.exe"), _dir).Plan(ScriptKind.CSharp, "Console.WriteLine(\"hi\");", RunMode.Inline);
        Assert.Equal("run", plan.ArgumentList[0]);
        var projectDir = plan.WorkingDirectory;
        Assert.StartsWith(_dir, projectDir);
        var csproj = File.ReadAllText(Directory.GetFiles(projectDir, "*.csproj").Single());
        Assert.Contains("<TargetFramework>net10.0</TargetFramework>", csproj);
        Assert.Contains("Console.WriteLine(\"hi\");", File.ReadAllText(Path.Combine(projectDir, "Program.cs")));
    }

    [Fact]
    public void Bash_FallsBackToWsl_WithTranslatedPath_WhenThereIsNoGitBash()
    {
        // only meaningful where Git Bash is absent; where it is present the plan simply uses it
        var plan = new CodeRunner(new FakeTools("wsl.exe"), _dir).Plan(ScriptKind.Bash, "echo hi", RunMode.Inline);
        if (plan.ToolName == "WSL") Assert.StartsWith("/mnt/", plan.ArgumentList[^1]);
        else Assert.Equal("Git Bash", plan.ToolName);
    }

    [Fact]
    public void Terminal_UsesWindowsTerminal_WhenInstalled_AndAConsoleWindowOtherwise()
    {
        var withWt = new CodeRunner(new FakeTools("powershell.exe", "wt.exe"), _dir);
        var launch = withWt.PlanTerminal(withWt.Plan(ScriptKind.PowerShell, "x", RunMode.Terminal));
        Assert.EndsWith("wt.exe", launch.FileName);
        Assert.Contains("-NoExit", launch.Arguments);
        Assert.False(launch.UseShellExecute);

        var without = new CodeRunner(new FakeTools("powershell.exe"), _dir);
        var plain = without.PlanTerminal(without.Plan(ScriptKind.PowerShell, "x", RunMode.Terminal));
        Assert.EndsWith("powershell.exe", plain.FileName);
        Assert.True(plain.UseShellExecute);
    }

    [Fact]
    public void Terminal_ForPython_GoesThroughACmdKLauncher_ThatShowsTheExitCode()
    {
        var runner = new CodeRunner(new FakeTools("python.exe"), _dir);
        var launch = runner.PlanTerminal(runner.Plan(ScriptKind.Python, "print(1)", RunMode.Terminal));
        Assert.Contains("/k", launch.Arguments);
        var launcher = Directory.GetFiles(_dir, "*-launch.cmd").Single();
        var text = File.ReadAllText(launcher);
        Assert.Contains("chcp 65001", text);
        Assert.Contains("python.exe", text);
        Assert.Contains("exit code", text);
    }

    [Fact]
    public void Preview_WritesHtmlWithACharset_AndSvgAsSvg()
    {
        var runner = new CodeRunner(new FakeTools(), _dir);
        var html = runner.WritePreview(ScriptKind.Html, "<p>Привет</p>");
        Assert.EndsWith(".html", html);
        Assert.Contains("charset", File.ReadAllText(html));
        Assert.EndsWith(".svg", runner.WritePreview(ScriptKind.Svg, "<svg/>"));
    }

    [Fact]
    public void CleanOld_RemovesOnlyOldFiles()
    {
        var runner = new CodeRunner(new FakeTools(), _dir);
        Directory.CreateDirectory(_dir);
        var old = Path.Combine(_dir, "old.ps1"); var fresh = Path.Combine(_dir, "fresh.ps1");
        File.WriteAllText(old, "x"); File.WriteAllText(fresh, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-3));
        runner.CleanOld(TimeSpan.FromDays(1));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
    }

    [Fact]
    public void Consent_IsPerPage_AndInMemoryOnly()
    {
        var c = new RunConsent();
        Assert.False(c.IsApproved("p1"));
        c.Approve("p1");
        Assert.True(c.IsApproved("p1"));
        Assert.False(c.IsApproved("p2"));
        c.Revoke("p1");
        Assert.False(c.IsApproved("p1"));
    }

    // ------------------------------------------------------------------ real runs (Windows shells are always there)

    private static bool Windows => OperatingSystem.IsWindows();

    [Fact]
    public void PowerShell_RunsInline_CapturesStdoutStderrAndExitCode_WithCyrillicAndQuotesAndPipes()
    {
        if (!Windows) return;
        var runner = new CodeRunner(ToolLocator.Default, _dir);
        var code = "$s = \"Привет, 'мир'\"\nWrite-Output $s\n'a','b' | ForEach-Object { \"item $_\" }\n[Console]::Error.WriteLine('oops')\nexit 3";
        var plan = runner.Plan(ScriptKind.PowerShell, code, RunMode.Inline);
        var lines = Collect(plan, out var result);
        Assert.Equal(3, result.ExitCode);
        Assert.False(result.Succeeded);
        Assert.Contains(lines, l => !l.IsError && l.Text == "Привет, 'мир'");
        Assert.Contains(lines, l => !l.IsError && l.Text == "item a");
        Assert.Contains(lines, l => !l.IsError && l.Text == "item b");
        Assert.Contains(lines, l => l.IsError && l.Text.Contains("oops"));
        Assert.True(result.ElapsedMs >= 0);
    }

    [Fact]
    public void Cmd_RunsInline_WithUtf8Output_AndExitCode()
    {
        if (!Windows) return;
        var runner = new CodeRunner(ToolLocator.Default, _dir);
        var plan = runner.Plan(ScriptKind.Cmd, "echo Привет мир\necho error text 1>&2\nexit /b 5", RunMode.Inline);
        var lines = Collect(plan, out var result);
        Assert.Equal(5, result.ExitCode);
        Assert.Contains(lines, l => !l.IsError && l.Text.Contains("Привет мир"));
        Assert.Contains(lines, l => l.IsError && l.Text.Contains("error text"));
    }

    [Fact]
    public void Python_RunsInline_WhenInstalled()
    {
        if (ToolLocator.Default.Find("python.exe") is null && ToolLocator.Default.Find("py.exe") is null) return;
        var runner = new CodeRunner(ToolLocator.Default, _dir);
        var plan = runner.Plan(ScriptKind.Python, "import sys\nprint('Привет')\nprint('err', file=sys.stderr)\nsys.exit(2)", RunMode.Inline);
        var lines = Collect(plan, out var result);
        Assert.Equal(2, result.ExitCode);
        Assert.Contains(lines, l => !l.IsError && l.Text == "Привет");
        Assert.Contains(lines, l => l.IsError && l.Text.Contains("err"));
    }

    [Fact]
    public async Task Stop_KillsAHungScript()
    {
        if (!Windows) return;
        var runner = new CodeRunner(ToolLocator.Default, _dir);
        var plan = runner.Plan(ScriptKind.PowerShell, "Write-Output 'started'\nStart-Sleep -Seconds 60", RunMode.Inline);
        using var cts = new CancellationTokenSource();
        var lines = new List<OutputLine>();
        var task = CodeRunner.RunInlineAsync(plan, l => { lines.Add(l); if (l.Text == "started") cts.Cancel(); }, cts.Token);
        var result = await task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(result.Cancelled);
        Assert.True(result.ElapsedMs < 25_000);
    }

    [Fact]
    public void Timeout_EndsARunAwayScript()
    {
        if (!Windows) return;
        var runner = new CodeRunner(ToolLocator.Default, _dir);
        var plan = runner.Plan(ScriptKind.Cmd, "ping -n 30 127.0.0.1 >nul", RunMode.Inline);
        Collect(plan, out var result, timeout: TimeSpan.FromMilliseconds(800));
        Assert.True(result.TimedOut);
    }
}

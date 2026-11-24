using System.Drawing;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Kerno.UI.Tests;

/// <summary>
/// Code blocks in the real app: Copy puts the code on the clipboard and shows "Copied" for 1.5 s; Run asks once per page, runs a
/// PowerShell script inline and shows stdout (UTF-8, Cyrillic included), stderr and the exit code; Run is hidden for formats that
/// cannot run. Plus the Notion-style tint on the row under the pointer.
/// </summary>
[Collection("UI")]
public class CodeBlockUiTests
{
    private static void NewPage(AppSession s, string title)
    {
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("PageTitleBox") is { } t && t.AsTextBox().Text == "" && t.Properties.HasKeyboardFocus.ValueOrDefault));
        Kbd.Type(title);
        Kbd.Type(VirtualKeyShort.RETURN);
        Thread.Sleep(300);
    }

    /// <summary>A code block with <paramref name="code"/> in <paramref name="language"/>.</summary>
    private static void CodeBlock(AppSession s, string language, string code)
    {
        Kbd.Type("```");
        Assert.True(AppSession.WaitUntil(() => s.Find("CodeText") is not null), "``` makes a code block");
        var box = s.ById("CodeText").AsTextBox();
        box.Text = code;
        var combo = s.ById("PageScroller").FindFirstDescendant(cf => cf.ByName("Code language"))!.AsComboBox();
        combo.Expand();
        Thread.Sleep(300);
        combo.Select(language);
        Thread.Sleep(500);
    }

    [Fact]
    public void Copy_PutsTheCodeOnTheClipboard_AndShowsCopiedBriefly()
    {
        using var s = new AppSession();
        NewPage(s, "Copy");
        CodeBlock(s, "json", "{ \"answer\": 42 }");
        Assert.Null(s.Find("RunCodeButton")); // JSON cannot run: only Copy
        s.ById("CopyCodeButton").AsButton().Invoke();
        Assert.Empty(s.ById("CopyCodeButton").FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Text))); // an icon, no caption
        Assert.True(AppSession.WaitUntil(() => s.ById("CopyCodeButton").Name == "Copied", 1), "its name says Copied");
        Assert.Equal("{ \"answer\": 42 }", ClipboardText());
        Assert.True(AppSession.WaitUntil(() => s.ById("CopyCodeButton").Name == "Copy", 4), "and goes back to Copy");
    }

    [Fact]
    public void RunHere_AsksOnce_RunsPowerShell_AndShowsOutputErrorsAndExitCode()
    {
        using var s = new AppSession();
        NewPage(s, "Script");
        CodeBlock(s, "powershell", "Write-Output \"привет $((2+3))\"\n[Console]::Error.WriteLine('oops')\nexit 3");
        var run = s.ById("RunCodeButton");
        run.Patterns.Invoke.Pattern.Invoke();
        // first run on this page: a confirmation, "Remember for this page" ticked
        Assert.True(AppSession.WaitUntil(() => s.Find("RunConfirmRemember") is not null, 5), "the first run asks");
        s.ByName("Run", s.MainWindow.FindFirstDescendant(cf => cf.ByClassName("ContentDialog")) ?? s.MainWindow).AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("CodeOutputStatus")?.Name.StartsWith("Exit code 3") == true, 30), $"exit code shown ('{s.Find("CodeOutputStatus")?.Name}')");
        var text = s.ById("CodeOutputText").Patterns.Text.Pattern.DocumentRange.GetText(-1);
        Assert.Contains("привет 5", text);
        Assert.Contains("oops", text);
        Assert.Matches(@"\d+ ms", s.ById("CodeOutputStatus").Name);
        if (Environment.GetEnvironmentVariable("KERNO_SCREENSHOTS") == "1") s.Screenshot("code-output");

        // remembered for the page: the second run starts without asking
        run.Patterns.Invoke.Pattern.Invoke();
        Thread.Sleep(800);
        Assert.Null(s.Find("RunConfirmRemember"));
        Assert.True(AppSession.WaitUntil(() => s.Find("CodeOutputStatus")?.Name.StartsWith("Exit code 3") == true, 30), "ran again");

        s.ById("CodeClearButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("CodeOutputStatus") is null, 3), "Clear hides the output");
    }

    [Fact]
    public void RowUnderThePointer_GetsASoftTint()
    {
        using var s = new AppSession(extraArgs: ["--demo"]);
        Assert.True(AppSession.WaitUntil(() => s.Find("TodoCheck") is not null, 15));
        Thread.Sleep(800);
        var row = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("BlockText")).First(b => b.BoundingRectangle.Width > 200).BoundingRectangle;
        var area = Rectangle.FromLTRB(row.Left - 40, row.Top - 6, row.Right + 40, row.Bottom + 6);
        var win = s.MainWindow.BoundingRectangle;
        Mouse.MoveTo(new Point(win.Left + 4, win.Bottom - 4)); Thread.Sleep(500);
        using var before = Grab(area);
        // glide in from the left margin in small steps, as a hand does (the text box itself takes the pointer over the words)
        Mouse.MoveTo(new Point(row.Left - 120, row.Top + row.Height / 2)); Thread.Sleep(200);
        for (var i = 0; i < 16; i++) { mouse_event(0x0001, 10, 0, 0, IntPtr.Zero); Thread.Sleep(20); } // relative moves, like a real mouse
        Thread.Sleep(500);
        using var after = Grab(area);
        Mouse.MoveTo(new Point(win.Left + 4, win.Bottom - 4));
        // the tint covers the row: many pixels change, and they reach beyond the text itself
        var changed = 0;
        for (var y = 0; y < before.Height; y += 2)
            for (var x = 0; x < before.Width; x += 2)
            {
                var p = before.GetPixel(x, y); var q = after.GetPixel(x, y);
                if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) >= 4) changed++;
            }
        var total = (before.Width / 2) * (before.Height / 2);
        Assert.True(changed > total / 4, $"the hovered row is tinted ({changed} of {total} sampled pixels changed)");
    }

    private static Bitmap Grab(Rectangle r)
    {
        var bmp = new Bitmap(r.Width, r.Height);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size);
        return bmp;
    }

    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);

    private static string? ClipboardText()
    {
        for (var i = 0; i < 10; i++)
        {
            if (OpenClipboard(IntPtr.Zero))
            {
                try
                {
                    var h = GetClipboardData(13); // CF_UNICODETEXT
                    if (h == IntPtr.Zero) return null;
                    var p = GlobalLock(h);
                    try { return Marshal.PtrToStringUni(p); } finally { GlobalUnlock(h); }
                }
                finally { CloseClipboard(); }
            }
            Thread.Sleep(100);
        }
        return null;
    }
}

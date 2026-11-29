using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

/// <summary>Screenshots of the block editor for visual review (SKALDA_SCREENSHOTS=1).</summary>
[Collection("UI")]
public class EditorProbe
{
    [Fact]
    public void Take()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_SCREENSHOTS") != "1") return;
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", "probe");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        using var s = new AppSession(root);
        Thread.Sleep(1200);
        s.Screenshot("e1-welcome");

        s.ById("NewPageButton").AsButton().Invoke();
        Thread.Sleep(600);
        Kbd.Type("Editor demo");
        Kbd.Type(VirtualKeyShort.RETURN);
        Thread.Sleep(500);
        Kbd.Type("# Heading one");
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type("Some **bold** text and *italic* too");
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type("- first bullet");
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type("second bullet");
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type("[] a task");
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type("/quo");
        Thread.Sleep(500);
        s.Screenshot("e2-slash");
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type("A quote");
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type("```");
        Thread.Sleep(300);
        Kbd.Type("var x = 42;");
        Thread.Sleep(900);
        s.Screenshot("e3-editor");
        s.Close();
        foreach (var l in VaultReader.Page(s.VaultDir, "Editor demo")) Console.WriteLine($"PROBE {new string(' ', l.Depth * 2)}{l.Type}: [{l.Text}]");
    }
}

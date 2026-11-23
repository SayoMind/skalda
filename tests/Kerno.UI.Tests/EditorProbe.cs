using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Kerno.UI.Tests;

/// <summary>Screenshots of the block editor for visual review (KERNO_SCREENSHOTS=1).</summary>
[Collection("UI")]
public class EditorProbe
{
    [Fact]
    public void Take()
    {
        if (Environment.GetEnvironmentVariable("KERNO_SCREENSHOTS") != "1") return;
        var root = Path.Combine(Path.GetTempPath(), "kerno-ui-tests", "probe");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        using var s = new AppSession(root);
        Thread.Sleep(1200);
        s.Screenshot("e1-welcome");

        s.ById("NewPageButton").AsButton().Invoke();
        Thread.Sleep(600);
        Keyboard.Type("Editor demo");
        Keyboard.Type(VirtualKeyShort.RETURN);
        Thread.Sleep(500);
        Keyboard.Type("# Heading one");
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type("Some **bold** text and *italic* too");
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type("- first bullet");
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type("second bullet");
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type("[] a task");
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type("/quo");
        Thread.Sleep(500);
        s.Screenshot("e2-slash");
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type("A quote");
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type("```");
        Thread.Sleep(300);
        Keyboard.Type("var x = 42;");
        Thread.Sleep(900);
        s.Screenshot("e3-editor");
        s.Close();
        foreach (var l in VaultReader.Page(s.VaultDir, "Editor demo")) Console.WriteLine($"PROBE {new string(' ', l.Depth * 2)}{l.Type}: [{l.Text}]");
    }
}

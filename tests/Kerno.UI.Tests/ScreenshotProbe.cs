using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Kerno.UI.Tests;

/// <summary>
/// Writes screenshots to %TEMP%\kerno-ui-screenshots for visual review.
/// Run on demand with: set KERNO_SCREENSHOTS=1 and dotnet test --filter ScreenshotProbe.
/// </summary>
[Collection("UI")]
public class ScreenshotProbe
{
    [Fact]
    public void Take()
    {
        if (Environment.GetEnvironmentVariable("KERNO_SCREENSHOTS") != "1") return;

        using var s = new AppSession();
        Thread.Sleep(1000);
        s.Screenshot("1-welcome");

        s.ById("NewPageButton").AsButton().Invoke();
        Thread.Sleep(500);
        Keyboard.Type("Design review");
        Keyboard.Type(VirtualKeyShort.RETURN);
        s.ById("AddCoverButton").AsButton().Invoke();
        s.ById("AddIconButton").AsButton().Invoke();
        Thread.Sleep(600);
        s.Screenshot("2-cover");

        s.Shortcut(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_P);
        Thread.Sleep(300);
        Keyboard.Type("page");
        Thread.Sleep(600);
        s.Screenshot("3-search");
        Keyboard.Type(VirtualKeyShort.ESCAPE);

        s.ById("PageMenuButton").AsButton().Invoke();
        s.ByName("Move to trash").AsMenuItem().Invoke();
        s.ById("TrashButton").AsButton().Invoke();
        Thread.Sleep(600);
        s.Screenshot("4-trash");
    }
}

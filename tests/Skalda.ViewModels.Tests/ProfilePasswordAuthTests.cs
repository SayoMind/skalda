namespace Skalda.ViewModels.Tests;

public class ProfilePasswordAuthTests
{
    [Fact]
    public async Task WrongPin_ValidatesInsideDialog_DoesNotSwitchAndRetriesUntilCorrect()
    {
        using var h = new Harness();
        var id = h.Main.Identity;
        h.Dialogs.ProfileFormResult = new ProfileForm("Work", "", "💼", "7391");
        await id.CreateLocalCommand.ExecuteAsync(null);
        h.Dialogs.ProfileFormResult = new ProfileForm("Personal", "", "🏠", null);
        await id.CreateLocalCommand.ExecuteAsync(null);

        var work = id.Profiles.Single(p => p.Title == "Work");
        h.Dialogs.PinAttempts.Enqueue("0000");
        h.Dialogs.PinAttempts.Enqueue("9999");
        h.Dialogs.PinAttempts.Enqueue("7391");

        await id.SwitchCommand.ExecuteAsync(work);

        Assert.Equal(2, h.Dialogs.PinErrors.Count);
        Assert.All(h.Dialogs.PinErrors, e => Assert.False(string.IsNullOrWhiteSpace(e)));
        Assert.Equal("Local profile: Work", id.StatusText);
        Assert.False(id.IsError);
    }

    [Fact]
    public async Task WrongPin_CancelledAfterFailedAttempts_KeepsCurrentProfile()
    {
        using var h = new Harness();
        var id = h.Main.Identity;
        h.Dialogs.ProfileFormResult = new ProfileForm("Work", "", "💼", "7391");
        await id.CreateLocalCommand.ExecuteAsync(null);
        h.Dialogs.ProfileFormResult = new ProfileForm("Personal", "", "🏠", null);
        await id.CreateLocalCommand.ExecuteAsync(null);

        var work = id.Profiles.Single(p => p.Title == "Work");
        var beforeMsg = id.Message;
        h.Dialogs.PinAttempts.Enqueue("1111");
        h.Dialogs.PinAttempts.Enqueue("2222");

        await id.SwitchCommand.ExecuteAsync(work);

        Assert.Equal(2, h.Dialogs.PinErrors.Count);
        Assert.Equal("Local profile: Personal", id.StatusText);
        Assert.False(id.IsError);
        Assert.Equal(beforeMsg, id.Message);
    }
}

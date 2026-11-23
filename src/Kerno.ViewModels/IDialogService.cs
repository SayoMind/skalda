namespace Kerno.ViewModels;

/// <summary>Modal UI the view models need; implemented by the WinUI layer (and by fakes in tests).</summary>
public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message, string confirmText);
    Task<string?> PromptAsync(string title, string initialText);
    Task<string?> PickFolderAsync(string title);
}

namespace Kerno.ViewModels;

/// <summary>Modal UI the view models need; implemented by the WinUI layer (and by fakes in tests).</summary>
public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message, string confirmText);
    Task<string?> PromptAsync(string title, string initialText);
    Task<string?> PickFolderAsync(string title);
    /// <summary>Picks one file; <paramref name="extensions"/> like ".png" (empty = any file).</summary>
    Task<string?> PickFileAsync(string title, IReadOnlyList<string> extensions);
    /// <summary>Lets the user choose one item (id, label); null when cancelled.</summary>
    /// <summary>Asks where to save a file; <paramref name="extension"/> like ".zip". Null when cancelled.</summary>
    Task<string?> PickSaveFileAsync(string title, string suggestedName, string extension);
    Task<string?> ChooseAsync(string title, IReadOnlyList<(string Id, string Label)> items);
}

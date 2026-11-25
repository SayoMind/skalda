namespace Kerno.ViewModels;

/// <summary>What the "new local profile" form returns.</summary>
public sealed record ProfileForm(string Name, string Nickname, string Avatar, string? Pin);

/// <summary>Modal UI and shell actions the view models need; implemented by the WinUI layer (and by fakes in tests).</summary>
public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message, string confirmText);
    Task<string?> PromptAsync(string title, string initialText);
    Task<string?> PickFolderAsync(string title);
    /// <summary>Picks one file; <paramref name="extensions"/> like ".png" (empty = any file).</summary>
    Task<string?> PickFileAsync(string title, IReadOnlyList<string> extensions);
    /// <summary>Picks one or more files; empty when cancelled.</summary>
    Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<string> extensions);
    /// <summary>Asks where to save a file; <paramref name="extension"/> like ".zip". Null when cancelled.</summary>
    Task<string?> PickSaveFileAsync(string title, string suggestedName, string extension);
    /// <summary>Lets the user choose one item (id, label); null when cancelled.</summary>
    Task<string?> ChooseAsync(string title, IReadOnlyList<(string Id, string Label)> items);
    /// <summary>The "new local profile" form (name, nickname, avatar, optional PIN); null when cancelled.</summary>
    Task<ProfileForm?> ShowProfileFormAsync(IReadOnlyList<string> avatars);
    /// <summary>The template gallery: returns the chosen template id, or null.</summary>
    Task<string?> ChooseTemplateAsync(IReadOnlyList<Kerno.Core.Content.StarterTemplate> templates);
    /// <summary>Opens a folder in Explorer (created if missing).</summary>
    void OpenFolder(string path);
    /// <summary>Puts text on the clipboard.</summary>
    void CopyText(string text);
    /// <summary>The profile editor (avatar, emoji, photo, contacts, directory data). Every change saves itself.</summary>
    Task ShowProfileEditorAsync(Identity.ProfileEditorViewModel editor);
    /// <summary>Asks for the PIN of a profile (a password box); null when cancelled.</summary>
    Task<string?> PromptPinAsync(string title);
}

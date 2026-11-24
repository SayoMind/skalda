using Kerno.ViewModels;
using Kerno.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Kerno.UI.WinUI.Services;

/// <summary>ContentDialog / folder picker implementation of <see cref="IDialogService"/>.</summary>
internal sealed class DialogService : IDialogService
{
    private Window? _window;

    public void Attach(Window window) => _window = window;

    private XamlRoot Root => _window?.Content?.XamlRoot ?? throw new InvalidOperationException("No window attached.");

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Root,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = confirmText,
            CloseButtonText = L.T("common.cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public async Task<string?> PromptAsync(string title, string initialText)
    {
        var box = new TextBox { Text = initialText, SelectionStart = 0, SelectionLength = initialText.Length };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(box, "PromptBox");
        var dialog = new ContentDialog
        {
            XamlRoot = Root,
            Title = title,
            Content = box,
            PrimaryButtonText = L.T("common.ok"),
            CloseButtonText = L.T("common.cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text : null;
    }

    public async Task<string?> PickSaveFileAsync(string title, string suggestedName, string extension)
    {
        if (_window is null) return null;
        var picker = new Microsoft.Windows.Storage.Pickers.FileSavePicker(_window.AppWindow.Id)
        {
            SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
            SuggestedFileName = string.Concat(suggestedName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)),
        };
        picker.FileTypeChoices.Add(L.T("dialog.fileSuffix", extension.TrimStart('.').ToUpperInvariant()), [extension]);
        var result = await picker.PickSaveFileAsync();
        return result?.Path;
    }

    public async Task<string?> ChooseAsync(string title, IReadOnlyList<(string Id, string Label)> items)
    {
        var list = new ListView { ItemsSource = items.Select(i => i.Label).ToList(), SelectionMode = ListViewSelectionMode.Single, MaxHeight = 360, SelectedIndex = items.Count > 0 ? 0 : -1 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(list, "ChooseList");
        var dialog = new ContentDialog
        {
            XamlRoot = Root,
            Title = title,
            Content = list,
            PrimaryButtonText = L.T("common.ok"),
            CloseButtonText = L.T("common.cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        var doubleTapped = false;
        list.DoubleTapped += (_, _) => { doubleTapped = true; dialog.Hide(); };
        var result = await dialog.ShowAsync();
        var accepted = result == ContentDialogResult.Primary || doubleTapped;
        return accepted && list.SelectedIndex >= 0 ? items[list.SelectedIndex].Id : null;
    }

    public async Task<string?> PickFileAsync(string title, IReadOnlyList<string> extensions)
    {
        if (_window is null) return null;
        var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(_window.AppWindow.Id)
        {
            SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
        };
        if (extensions.Count == 0) picker.FileTypeFilter.Add("*");
        else foreach (var ext in extensions) picker.FileTypeFilter.Add(ext);
        var result = await picker.PickSingleFileAsync();
        return result?.Path;
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        if (_window is null) return null;
        var picker = new Microsoft.Windows.Storage.Pickers.FolderPicker(_window.AppWindow.Id)
        {
            SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
        };
        var result = await picker.PickSingleFolderAsync();
        return result?.Path;
    }
}

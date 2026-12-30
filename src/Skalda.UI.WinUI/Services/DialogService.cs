using System.Diagnostics;
using System.Runtime.CompilerServices;
using Skalda.Core.Databases.Transfer;
using Skalda.Core.Diagnostics;
using Skalda.Core.Localization;
using Skalda.ViewModels;
using Skalda.ViewModels.Databases;
using Skalda.ViewModels.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// ContentDialog / picker / shell implementation of <see cref="IDialogService"/>. Every dialog gets the window's
/// <see cref="XamlRoot"/>, the window's current theme and reading direction (so dialogs follow the light/dark theme and Arabic),
/// and only one dialog is shown at a time (WinUI throws when a second ContentDialog opens).
/// </summary>
internal sealed class DialogService : IDialogService
{
    internal sealed class DialogState
    {
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal bool IsOpen => Gate.CurrentCount == 0;
        internal event Action? Changed;
        internal void Notify() => Changed?.Invoke();
    }

    private static readonly ConditionalWeakTable<XamlRoot, DialogState> States = new();
    internal static DialogState StateFor(XamlRoot root) => States.GetOrCreateValue(root);
    private Window? _window;

    /// <summary>
    /// Serializes ALL ContentDialog instances on a given XamlRoot across DialogService, MainWindow, and views
    /// so concurrent ShowAsync() calls never collide with COMException (0x80000019).
    /// </summary>
    public static async Task<ContentDialogResult> ShowExclusiveAsync(ContentDialog dialog)
    {
        if (dialog.XamlRoot is not { } root)
            return ContentDialogResult.None;
        return await RunExclusiveAsync(root, async () =>
            dialog.XamlRoot is null ? ContentDialogResult.None : await dialog.ShowAsync(), ContentDialogResult.None);
    }

    public static async Task<T> RunExclusiveAsync<T>(XamlRoot? root, Func<Task<T>> action, T fallback)
    {
        if (root is null) return fallback;
        var state = StateFor(root);
        await state.Gate.WaitAsync();
        try
        {
            state.Notify();
            return await action();
        }
        finally
        {
            state.Gate.Release();
            state.Notify();
        }
    }

    public void Attach(Window window) => _window = window;

    private FrameworkElement RootElement => _window?.Content as FrameworkElement ?? throw new InvalidOperationException("No window attached.");

    /// <summary>A dialog themed like the window it belongs to with unified Concept A surface and active accent.</summary>
    private ContentDialog Dialog(string title, object content, string primary, ContentDialogButton defaultButton = ContentDialogButton.Primary)
    {
        var root = RootElement;
        var dark = Helpers.ThemeResolver.IsEffectiveDark(root);
        var theme = dark ? ElementTheme.Dark : ElementTheme.Light;
        var dialog = new ContentDialog
        {
            XamlRoot = root.XamlRoot,
            RequestedTheme = theme,
            FlowDirection = L.Service.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            CornerRadius = new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius),
            Title = title,
            Content = content,
            PrimaryButtonText = primary,
            CloseButtonText = L.T("common.cancel"),
            DefaultButton = defaultButton,
        };
        Helpers.ThemeResolver.ApplyDialogConceptA(dialog, dark);
        if (content is DependencyObject dep)
            Helpers.ThemeResolver.RefreshAccentInSubtree(dep, dark);
        // a soft pop-in (scale 0.96 → 1 + fade) at the configured animation speed
        dialog.Opened += (_, _) =>
        {
            if (dialog.Content is FrameworkElement fe)
            {
                Helpers.ThemeResolver.RefreshAccentInSubtree(fe, dark);
                Helpers.Motion.Pop(fe);
            }
        };
        return dialog;
    }

    private static Task<ContentDialogResult> Show(ContentDialog dialog) => ShowExclusiveAsync(dialog);

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText) =>
        await Show(Dialog(title, new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, confirmText, ContentDialogButton.Close)) == ContentDialogResult.Primary;

    public async Task<string?> PromptAsync(string title, string initialText)
    {
        var box = new TextBox { Text = initialText, SelectionStart = 0, SelectionLength = initialText.Length };
        AutomationProperties.SetAutomationId(box, "PromptBox");
        AutomationProperties.SetName(box, title);
        return await Show(Dialog(title, box, L.T("common.ok"))) == ContentDialogResult.Primary ? box.Text : null;
    }

    public async Task<string?> PromptPinAsync(string title, Func<string, string?>? validate = null)
    {
        var dark = Helpers.ThemeResolver.IsEffectiveDark(RootElement);
        var errorBrush = Helpers.ThemeResolver.Brush("SystemFillColorCriticalBrush", dark);
        var box = new PasswordBox { PlaceholderText = L.T("id.pinEnter") };
        AutomationProperties.SetAutomationId(box, "PinBox");
        AutomationProperties.SetName(box, title);
        var errorText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = errorBrush,
            FontSize = 12,
            Margin = new Thickness(0, 4, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetAutomationId(errorText, "PinErrorText");
        AutomationProperties.SetLiveSetting(errorText, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        var content = new StackPanel { Spacing = 4, Children = { box, errorText } };
        var dialog = Dialog(title, content, L.T("common.ok"));
        var pinEnter = false;
        var clearing = false;

        bool ValidateAttempt()
        {
            if (validate is null) return true;
            var error = validate(box.Password);
            if (error is null) return true;
            errorText.Text = error;
            AutomationProperties.SetName(errorText, error);
            errorText.Visibility = Visibility.Visible;
            Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(errorText)?.InvalidatePeer();
            Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(content)?.InvalidatePeer();
            box.BorderBrush = errorBrush;
            clearing = true;
            try { box.Password = ""; }
            finally { clearing = false; }
            box.Focus(FocusState.Programmatic);
            return false;
        }

        box.PasswordChanged += (_, _) =>
        {
            if (clearing || errorText.Visibility != Visibility.Visible || box.Password.Length == 0) return;
            errorText.Text = "";
            AutomationProperties.SetName(errorText, "");
            errorText.Visibility = Visibility.Collapsed;
            box.ClearValue(Control.BorderBrushProperty);
        };
        dialog.PrimaryButtonClick += (_, e) =>
        {
            if (!ValidateAttempt()) e.Cancel = true;
        };
        dialog.Opened += (_, _) => { box.Focus(FocusState.Programmatic); };
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            if (ValidateAttempt())
            {
                pinEnter = true;
                dialog.Hide();
            }
        };
        var result = await Show(dialog);
        return result == ContentDialogResult.Primary || (pinEnter && (validate is not null || box.Password.Length > 0)) ? box.Password : null;
    }

    /// <summary>
    /// The profile editor. The photo crop is a dialog of its own and WinUI shows one dialog at a time, so "Upload photo"
    /// closes the editor, runs the file picker and the crop, and opens the editor again.
    /// </summary>
    public async Task ShowProfileEditorAsync(Skalda.ViewModels.Identity.ProfileEditorViewModel editor)
    {
        while (true)
        {
            var view = new Views.ProfileEditorView(editor);
            var uploadAsked = false;
            var dialog = Dialog(L.T("prof.editorTitle"), new ScrollViewer { Content = view, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 16, 0) }, "");
            dialog.PrimaryButtonText = "";
            dialog.CloseButtonText = L.T("common.done");
            dialog.DefaultButton = ContentDialogButton.Close;
            dialog.Resources["ContentDialogMaxWidth"] = 720.0;
            dialog.Resources["ContentDialogMaxHeight"] = 860.0;
            view.UploadPhotoRequested += (_, _) => { uploadAsked = true; dialog.Hide(); };
            await Show(dialog);
            if (!uploadAsked) return;

            var path = await PickFileAsync(L.T("prof.uploadPhoto"), [".png", ".jpg", ".jpeg", ".webp", ".bmp"]);
            if (path is null) continue;
            try
            {
                var result = await RunExclusiveAsync(RootElement.XamlRoot, () =>
                {
                    var effTheme = Helpers.ThemeResolver.IsEffectiveDark(RootElement) ? ElementTheme.Dark : ElementTheme.Light;
                    return Views.PhotoCropDialog.CropAsync(RootElement.XamlRoot, effTheme, path);
                }, ((byte[] Large, byte[] Small)?)null);
                if (result is { } r) editor.SetPhoto(r.Large, r.Small);
            }
            catch (InvalidOperationException ex)
            {
                Log.Warning("The photo could not be used", ex);
                editor.Message = ex.Message;
                editor.IsError = true;
            }
        }
    }

    public async Task<ProfileForm?> ShowProfileFormAsync(IReadOnlyList<string> avatars)
    {
        var name = new TextBox { Header = L.T("id.name") };
        AutomationProperties.SetAutomationId(name, "ProfileNameBox");
        var nick = new TextBox { Header = L.T("id.nickname") };
        AutomationProperties.SetAutomationId(nick, "ProfileNicknameBox");
        var pin = new PasswordBox { Header = L.T("id.pin") };
        AutomationProperties.SetAutomationId(pin, "ProfilePinBox");
        var grid = new GridView { SelectionMode = ListViewSelectionMode.Single, ItemsSource = avatars, SelectedIndex = 0, MaxHeight = 160 };
        AutomationProperties.SetAutomationId(grid, "ProfileAvatarGrid");
        AutomationProperties.SetName(grid, L.T("id.avatar"));
        grid.ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            "<DataTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><TextBlock Text=\"{Binding}\" FontSize=\"22\" FontFamily=\"Segoe UI Emoji\" /></DataTemplate>");
        var dark = Helpers.ThemeResolver.IsEffectiveDark(RootElement);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Helpers.ThemeResolver.Brush("SystemFillColorCriticalBrush", dark) };
        AutomationProperties.SetAutomationId(error, "ProfileFormError");
        var note = new TextBlock { Text = L.T("id.keyInfo"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark) };
        var panel = new StackPanel { Spacing = 10, Width = 380, Children = { name, nick, new TextBlock { Text = L.T("id.avatar") }, grid, pin, note, error } };
        var dialog = Dialog(L.T("id.newLocal"), new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, L.T("id.create"));
        dialog.IsPrimaryButtonEnabled = false;
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = name.Text.Trim().Length > 0;
        dialog.PrimaryButtonClick += (_, e) =>
        {
            if (pin.Password.Length is > 0 and < 4) { error.Text = L.T("id.pinTooShort"); e.Cancel = true; }
        };
        dialog.Opened += (_, _) => name.Focus(FocusState.Programmatic);
        if (await Show(dialog) != ContentDialogResult.Primary) return null;
        return new ProfileForm(name.Text.Trim(), nick.Text.Trim(), grid.SelectedItem as string ?? avatars[0], pin.Password.Length == 0 ? null : pin.Password);
    }

    // Only opt in panels whose dismissal has no destructive or confirmation semantics.
    internal static void EnableScrimDismiss(ContentDialog dialog)
    {
        dialog.Opened += (_, _) =>
        {
            for (var node = dialog.Content as DependencyObject; node is not null;
                 node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
            {
                if (node is not Grid { Name: "LayoutRoot" } layout) continue;
                if (layout.FindName("SmokeLayerBackground") is UIElement scrim)
                {
                    scrim.Tapped += (_, args) =>
                    {
                        args.Handled = true;
                        dialog.Hide();
                    };
                    return;
                }
            }
        };
    }

    public async Task<string?> ChooseTemplateAsync(IReadOnlyList<Skalda.Core.Content.StarterTemplate> templates)
    {
        var list = new GridView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 480, SelectedIndex = -1 };
        AutomationProperties.SetAutomationId(list, "TemplateGallery");
        AutomationProperties.SetName(list, L.T("tpl.gallery"));
        var darkGallery = Helpers.ThemeResolver.IsEffectiveDark(RootElement);
        var ladder = Skalda.Core.Theming.ConceptATokens.ForTheme(darkGallery);
        var cardBg = Helpers.ThemeResolver.ToBrush(ladder.Sheet);
        var wellBg = Helpers.ThemeResolver.ToBrush(ladder.RecessedWell);
        var borderBrush = Helpers.ThemeResolver.Brush("CardStrokeColorDefaultBrush", darkGallery);
        var primaryBrush = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", darkGallery);
        var secondaryBrush = Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", darkGallery);
        foreach (var t in templates)
        {
            var iconBadge = new Border
            {
                Width = 34, Height = 34,
                CornerRadius = new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellInnerCornerRadius),
                Background = wellBg,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock
                {
                    Text = t.Icon,
                    FontSize = 18,
                    FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["SkaldaEmojiFont"],
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var cardStack = new StackPanel { Spacing = 5 };
            cardStack.Children.Add(iconBadge);
            cardStack.Children.Add(new TextBlock
            {
                Text = t.Name,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                FontSize = 14,
                Foreground = primaryBrush,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            cardStack.Children.Add(new TextBlock
            {
                Text = t.Description,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 4,
                FontSize = 12,
                LineHeight = 16,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = secondaryBrush,
            });
            var card = new Border
            {
                Width = 208,
                Height = 172,
                Padding = new Thickness(14, 12, 14, 12),
                CornerRadius = new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius),
                Background = cardBg,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                Child = cardStack,
            };
            var item = new GridViewItem { Content = card, Tag = t.Id, Margin = new Thickness(4) };
            AutomationProperties.SetName(item, t.Name);
            AutomationProperties.SetAutomationId(item, "Template_" + t.Id);
            list.Items.Add(item);
        }
        var dialog = Dialog(L.T("tpl.gallery"), list, L.T("tpl.use"));
        EnableScrimDismiss(dialog);
        dialog.Resources["ContentDialogMaxWidth"] = 720.0;
        dialog.IsPrimaryButtonEnabled = false;
        list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedItem is not null;
        var doubleTapped = false;
        list.DoubleTapped += (_, _) => { if (list.SelectedItem is not null) { doubleTapped = true; dialog.Hide(); } };
        var result = await Show(dialog);
        return (result == ContentDialogResult.Primary || doubleTapped) && list.SelectedItem is GridViewItem { Tag: string id } ? id : null;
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
        // long lists (pages to link to) get a filter box above them
        var shown = items.ToList();
        var list = new ListView { ItemsSource = shown.Select(i => i.Label).ToList(), SelectionMode = ListViewSelectionMode.Single, MaxHeight = 360, SelectedIndex = items.Count > 0 ? 0 : -1 };
        AutomationProperties.SetAutomationId(list, "ChooseList");
        FrameworkElement content = list;
        TextBox? filter = null;
        if (items.Count > 8)
        {
            filter = new TextBox { PlaceholderText = L.T("common.search"), Margin = new Thickness(0, 0, 0, 8) };
            AutomationProperties.SetAutomationId(filter, "ChooseFilter");
            AutomationProperties.SetName(filter, L.T("common.search"));
            filter.TextChanged += (_, _) =>
            {
                var q = filter.Text.Trim();
                shown = items.Where(i => q.Length == 0 || i.Label.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
                list.ItemsSource = shown.Select(i => i.Label).ToList();
                list.SelectedIndex = shown.Count > 0 ? 0 : -1;
            };
            var panel = new StackPanel();
            panel.Children.Add(filter);
            panel.Children.Add(list);
            content = panel;
        }
        var dialog = Dialog(title, content, L.T("common.ok"));
        var doubleTapped = false;
        list.DoubleTapped += (_, _) => { doubleTapped = true; dialog.Hide(); };
        if (filter is not null)
        {
            dialog.Opened += (_, _) => filter.Focus(FocusState.Programmatic);
            filter.KeyDown += (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Down && shown.Count > 0) { list.SelectedIndex = Math.Min(list.SelectedIndex + 1, shown.Count - 1); e.Handled = true; }
                else if (e.Key == Windows.System.VirtualKey.Up && shown.Count > 0) { list.SelectedIndex = Math.Max(list.SelectedIndex - 1, 0); e.Handled = true; }
                else if (e.Key == Windows.System.VirtualKey.Enter && list.SelectedIndex >= 0) { doubleTapped = true; e.Handled = true; dialog.Hide(); }
            };
        }
        var result = await Show(dialog);
        var accepted = result == ContentDialogResult.Primary || doubleTapped;
        return accepted && list.SelectedIndex >= 0 && list.SelectedIndex < shown.Count ? shown[list.SelectedIndex].Id : null;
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

    public async Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<string> extensions)
    {
        if (_window is null) return [];
        var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(_window.AppWindow.Id)
        {
            SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
        };
        if (extensions.Count == 0) picker.FileTypeFilter.Add("*");
        else foreach (var ext in extensions) picker.FileTypeFilter.Add(ext);
        var result = await picker.PickMultipleFilesAsync();
        return result is null ? [] : [.. result.Select(f => f.Path)];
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

    public void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Error($"Could not open the folder {path}", ex);
            throw new InvalidOperationException(ex.Message, ex);
        }
    }

    public void CopyText(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        Clipboard.Flush();
    }

    public async Task<DatabaseExportOptions?> ShowDatabaseExportAsync(string databaseTitle, bool canIncludeAttachments)
    {
        var view = new Views.DatabaseExportDialogView(databaseTitle, canIncludeAttachments);
        var dialog = Dialog(L.T("dbx.exportTitle"), view, L.T("dbx.exportBtn"));
        var result = await Show(dialog);
        return result == ContentDialogResult.Primary ? view.BuildOptions() : null;
    }

    public async Task<DatabaseImportOptions?> ShowDatabaseImportMappingAsync(DatabaseImportMappingViewModel vm)
    {
        var view = new Views.DatabaseImportMappingView(vm);
        var dialog = Dialog(L.T("dbx.importTitle"), view, L.T("dbx.importBtn"));
        dialog.Resources["ContentDialogMaxWidth"] = 760.0;
        dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(vm.DatabaseTitle);
        void OnChanged(object? _, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(DatabaseImportMappingViewModel.DatabaseTitle) or "")
                dialog.DispatcherQueue.TryEnqueue(() => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(vm.DatabaseTitle));
        }
        vm.PropertyChanged += OnChanged;
        try
        {
            var result = await Show(dialog);
            return result == ContentDialogResult.Primary ? vm.BuildOptions() : null;
        }
        finally
        {
            vm.PropertyChanged -= OnChanged;
        }
    }

    public async Task<StorageWizardResult?> ShowStorageWizardAsync(StorageWizardViewModel vm)
    {
        var view = new Views.StorageWizardView(vm);
        var dialog = Dialog(L.T("smb.wiz.title"), view, vm.ActionLabel);
        dialog.Resources["ContentDialogMaxWidth"] = 600.0;
        dialog.IsPrimaryButtonEnabled = vm.CanRun;
        void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            dialog.DispatcherQueue.TryEnqueue(() =>
            {
                dialog.PrimaryButtonText = vm.ActionLabel;
                dialog.IsPrimaryButtonEnabled = vm.CanRun;
            });
        }
        vm.PropertyChanged += OnChanged;
        dialog.Closing += (_, e) =>
        {
            if (vm.IsBusy && e.Result != ContentDialogResult.Primary)
                e.Cancel = true;
        };
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            var def = e.GetDeferral();
            try
            {
                if (!await vm.ExecuteAsync())
                    e.Cancel = true;
            }
            catch (Exception ex)
            {
                Skalda.Core.Diagnostics.Log.Warning("Storage wizard execution failed", ex);
                e.Cancel = true;
            }
            finally
            {
                def.Complete();
            }
        };
        try
        {
            var result = await Show(dialog);
            return result == ContentDialogResult.Primary ? vm.CompletedResult : null;
        }
        finally
        {
            vm.PropertyChanged -= OnChanged;
        }
    }
}

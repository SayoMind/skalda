using System.Text;
using Skalda.Core.CodeExecution;
using Skalda.Core.Localization;
using Skalda.UI.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// The header of a code block: Copy (the icon turns into a check mark for 1.5 s) and Run, a split button with two modes:
/// "Run here" (a collapsible output panel under the block: stdout, stderr in the error colour, exit code, time in ms, Stop and
/// Clear) and "Run in terminal" (a real Windows Terminal / console window that stays open). HTML and SVG open a preview in the
/// default browser; formats that cannot run (JSON, YAML, XML, Markdown, CSS, plain text…) have no Run button at all.
/// <para>
/// Code only ever runs on an explicit click. The first run on a page in a session asks for confirmation, with "Remember for this
/// page" (kept in memory only). A missing interpreter is reported by name, never as a crash.
/// </para>
/// </summary>
public sealed partial class BlockView
{
    private static readonly CodeRunner Runner = CreateRunner();
    private static readonly RunConsent Consent = new();
    private CancellationTokenSource? _runCancel;
    private CodeOutputPanel? _output;
    private DispatcherTimer? _copiedTimer;

    private void CleanupCodeExecution()
    {
        if (_copiedTimer is not null)
        {
            _copiedTimer.Stop();
            _copiedTimer.Tick -= CopiedTimer_Tick;
            _copiedTimer = null;
        }
        if (_runCancel is not null)
        {
            try { _runCancel.Cancel(); } catch { }
            _runCancel = null;
        }
    }

    private static CodeRunner CreateRunner()
    {
        var runner = new CodeRunner();
        runner.CleanOld(TimeSpan.FromDays(2)); // the runs folder never grows without end
        return runner;
    }

    private ScriptKind CodeKind(string? language = null) => RunnableLanguages.Resolve(language ?? Block?.Language);

    /// <summary>Shows Run only for languages that can run; terminal and inline entries follow what the kind supports.</summary>
    private void UpdateRunAvailability(string? language = null)
    {
        if (RunCodeButton is null) return;
        var kind = CodeKind(language);
        RunCodeButton.Visibility = kind == ScriptKind.None ? Visibility.Collapsed : Visibility.Visible;
        var preview = kind is ScriptKind.Html or ScriptKind.Svg;
        Loc.SetAutomationName(RunCodeButton, preview ? "code.preview" : "code.run");
        Loc.SetTooltip(RunCodeButton, preview ? "code.preview" : "code.runTip");
        RunCodeIcon.Data = Icons.Geometry(preview ? "external" : "play");
        RunHereItem.Visibility = RunnableLanguages.SupportsInline(kind) ? Visibility.Visible : Visibility.Collapsed;
        RunTerminalItem.Visibility = RunnableLanguages.SupportsTerminal(kind) ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ copy

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(CodeBox?.Text ?? "");
        Clipboard.SetContent(package);
        CopyCodeIcon.Data = Icons.Geometry("check");
        Loc.SetAutomationName(CopyCodeButton, "code.copied");
        Loc.SetTooltip(CopyCodeButton, "code.copied");
        _copiedTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _copiedTimer.Stop();
        _copiedTimer.Tick -= CopiedTimer_Tick;
        _copiedTimer.Tick += CopiedTimer_Tick;
        _copiedTimer.Start();
        Motion.Pop(CopyCodeIcon);
    }

    private void CopiedTimer_Tick(object? sender, object e)
    {
        _copiedTimer?.Stop();
        CopyCodeIcon.Data = Icons.Geometry("copy");
        Loc.SetAutomationName(CopyCodeButton, "code.copy");
        Loc.SetTooltip(CopyCodeButton, "code.copyTip");
    }

    // ------------------------------------------------------------------ run

    /// <summary>The main part of the split button: run inline (or open the preview for HTML / SVG).</summary>
    private void RunCode_Click(SplitButton sender, SplitButtonClickEventArgs args) =>
        _ = RunAsync(RunnableLanguages.SupportsInline(CodeKind()) ? RunMode.Inline : RunMode.Terminal);

    private void RunHere_Click(object sender, RoutedEventArgs e) => _ = RunAsync(RunMode.Inline);
    private void RunTerminal_Click(object sender, RoutedEventArgs e) => _ = RunAsync(RunMode.Terminal);

    private async Task RunAsync(RunMode mode)
    {
        var kind = CodeKind();
        if (kind == ScriptKind.None || Block is null) return;
        var code = CodeBox?.Text ?? "";
        var pageId = Editor?.PageId ?? "";
        if (!Consent.IsApproved(pageId) && !await ConfirmRunAsync(pageId)) return;

        try
        {
            if (kind is ScriptKind.Html or ScriptKind.Svg)
            {
                CodeRunner.OpenWithDefaultProgram(Runner.WritePreview(kind, code));
                return;
            }
            var plan = await Task.Run(() => Runner.Plan(kind, code, mode));
            if (mode == RunMode.Terminal)
            {
                var launch = Runner.LaunchInTerminal(plan);
                ShowOutput().Notice(L.T("code.terminalOpened", launch.Description), false);
                return;
            }
            await RunInlineAsync(plan);
        }
        catch (MissingToolException ex)
        {
            ShowOutput().Notice(L.T("code.missingTool", ex.Tool), true);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Skalda.Core.Diagnostics.Log.Error("Running a code block failed", ex);
            ShowOutput().Notice(ex.Message, true);
        }
    }

    private async Task RunInlineAsync(RunPlan plan)
    {
        _runCancel?.Cancel();
        using var cancel = _runCancel = new CancellationTokenSource();
        var panel = ShowOutput();
        panel.Start();
        var queue = DispatcherQueue;
        try
        {
            var result = await Task.Run(() => CodeRunner.RunInlineAsync(plan,
                line => queue.TryEnqueue(() => { if (_runCancel == cancel) panel.Append(line); }),
                cancel.Token, TimeSpan.FromMinutes(10)));
            if (_runCancel == cancel) panel.Finish(result);
        }
        finally
        {
            if (_runCancel == cancel) _runCancel = null;
        }
    }

    private CodeOutputPanel ShowOutput()
    {
        if (_output is null)
        {
            _output = new CodeOutputPanel();
            _output.StopRequested += (_, _) => _runCancel?.Cancel();
            _output.ClearRequested += (_, _) =>
            {
                _runCancel?.Cancel();
                Motion.FadeOutThen(CodeOutputHost, 110, () => { CodeOutputHost.Visibility = Visibility.Collapsed; _output.Reset(); });
            };
            CodeOutputHost.Child = _output;
        }
        if (CodeOutputHost.Visibility != Visibility.Visible)
        {
            CodeOutputHost.Visibility = Visibility.Visible;
            Motion.Enter(CodeOutputHost, 6);
        }
        return _output;
    }

    /// <summary>The first run on a page in this session: a short warning, with "Remember for this page".</summary>
    private async Task<bool> ConfirmRunAsync(string pageId)
    {
        if (XamlRoot is null) return false;
        var remember = new CheckBox { Content = L.T("code.confirmRemember"), IsChecked = true };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(remember, "RunConfirmRemember");
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L.T("code.confirmTitle"),
            Content = new StackPanel
            {
                Spacing = 12,
                Children = { new TextBlock { Text = L.T("code.confirmBody"), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 }, remember },
            },
            PrimaryButtonText = L.T("code.run"),
            CloseButtonText = L.T("common.cancel"),
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = ActualTheme,
        };
        dialog.Opened += (_, _) => { if (dialog.Content is FrameworkElement fe) Motion.Pop(fe); };
        ContentDialogResult answer;
        try { answer = await Services.DialogService.ShowExclusiveAsync(dialog); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { return false; } // another dialog is open
        if (answer != ContentDialogResult.Primary) return false;
        if (remember.IsChecked == true) Consent.Approve(pageId);
        return true;
    }
}

/// <summary>
/// The output under a code block: a header (state, exit code, time; Stop while running, Clear, collapse) and a scrolling, selectable
/// monospace log where stderr lines are drawn in the error colour. Lines are capped so a chatty script cannot freeze the page.
/// </summary>
internal sealed partial class CodeOutputPanel : UserControl
{
    private const int MaxLines = 4000;
    private readonly TextBlock _status = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _stop, _clear, _collapse;
    private readonly RichTextBlock _log = new() { IsTextSelectionEnabled = true, FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer _scroll;
    private readonly Paragraph _para = new();
    private int _lines;
    private bool _collapsed;

    public event EventHandler? StopRequested;
    public event EventHandler? ClearRequested;

    public CodeOutputPanel()
    {
        _log.FontFamily = (FontFamily)Application.Current.Resources["SkaldaMonoFont"];
        _log.Blocks.Add(_para);
        _stop = IconButton("stop", "code.stop", "CodeStopButton", (_, _) => StopRequested?.Invoke(this, EventArgs.Empty));
        _clear = IconButton("clear", "code.clear", "CodeClearButton", (_, _) => ClearRequested?.Invoke(this, EventArgs.Empty));
        _collapse = IconButton("chevron-up", "code.collapse", "CodeCollapseButton", (_, _) => SetCollapsed(!_collapsed));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_status, "CodeOutputStatus");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_log, "CodeOutputText");

        var header = new Grid { ColumnSpacing = 4, MinHeight = 32 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < 3; i++) header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(_status);
        Grid.SetColumn(_stop, 1); header.Children.Add(_stop);
        Grid.SetColumn(_clear, 2); header.Children.Add(_clear);
        Grid.SetColumn(_collapse, 3); header.Children.Add(_collapse);

        _scroll = new ScrollViewer { Content = _log, MaxHeight = 280, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 4, 12, 4) };
        var root = new StackPanel { Spacing = 2 };
        root.Children.Add(header);
        root.Children.Add(_scroll);
        var border = new Border
        {
            Child = root,
            Padding = new Thickness(10, 4, 4, 8),
            Margin = new Thickness(0, 6, 0, 0),
            CornerRadius = new CornerRadius(6),
            Background = ThemeResolver.Brush("LayerFillColorDefaultBrush", ThemeResolver.IsDark),
            BorderBrush = ThemeResolver.Brush("CardStrokeColorDefaultBrush", ThemeResolver.IsDark),
            BorderThickness = new Thickness(1),
        };
        Content = border;
        ActualThemeChanged += (_, _) =>
        {
            var dark = ActualTheme == ElementTheme.Dark;
            border.Background = ThemeResolver.Brush("LayerFillColorDefaultBrush", dark);
            border.BorderBrush = ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
            _status.Foreground = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        };
        Reset();
    }

    private static Button IconButton(string icon, string key, string id, RoutedEventHandler click)
    {
        var b = new Button { Content = Icons.Create(icon), Width = 32, Height = 32, MinWidth = 32, MinHeight = 32, Padding = new Thickness(0) };
        Toolbar.SetKind(b, "Subtle");
        Loc.SetAutomationName(b, key);
        Loc.SetTooltip(b, key);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(b, id);
        b.Click += click;
        return b;
    }

    public void Reset()
    {
        _para.Inlines.Clear();
        _lines = 0;
        _status.Text = L.T("code.output");
        _status.Foreground = ThemeResolver.Brush("TextFillColorSecondaryBrush", XamlRoot is not null ? ActualTheme == ElementTheme.Dark : ThemeResolver.IsDark);
        _stop.Visibility = Visibility.Collapsed;
        SetCollapsed(false);
    }

    public void Start()
    {
        Reset();
        _status.Text = L.T("code.running");
        _status.Foreground = ThemeResolver.Brush("TextFillColorSecondaryBrush", XamlRoot is not null ? ActualTheme == ElementTheme.Dark : ThemeResolver.IsDark);
        _stop.Visibility = Visibility.Visible;
    }

    public void Append(OutputLine line)
    {
        if (_lines >= MaxLines) return;
        _lines++;
        var run = new Run { Text = (_lines > 1 ? "\n" : "") + (_lines == MaxLines ? L.T("code.truncated") : line.Text) };
        if (line.IsError) run.Foreground = ThemeResolver.Brush("SystemFillColorCriticalBrush", XamlRoot is not null ? ActualTheme == ElementTheme.Dark : ThemeResolver.IsDark);
        _para.Inlines.Add(run);
        _scroll.ChangeView(null, double.MaxValue, null, disableAnimation: true);
    }

    public void Finish(RunResult result)
    {
        _stop.Visibility = Visibility.Collapsed;
        var state = result.Cancelled ? L.T("code.cancelled") : result.TimedOut ? L.T("code.timedOut") : L.T("code.exitCode", result.ExitCode);
        _status.Text = $"{state} · {L.T("code.elapsed", result.ElapsedMs)}";
        var dark = XamlRoot is not null ? ActualTheme == ElementTheme.Dark : ThemeResolver.IsDark;
        _status.Foreground = ThemeResolver.Brush(result.Succeeded ? "SystemFillColorSuccessBrush" : "SystemFillColorCriticalBrush", dark);
    }

    /// <summary>A one-line message instead of output (terminal opened, tool missing).</summary>
    public void Notice(string text, bool error)
    {
        Reset();
        _status.Text = text;
        var dark = XamlRoot is not null ? ActualTheme == ElementTheme.Dark : ThemeResolver.IsDark;
        _status.Foreground = ThemeResolver.Brush(error ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush", dark);
        _scroll.Visibility = Visibility.Collapsed;
    }

    private void SetCollapsed(bool collapsed)
    {
        var opening = _collapsed && !collapsed;
        _collapsed = collapsed;
        _scroll.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        if (opening) Motion.Enter(_scroll, 4);
        if (_collapse.Content is PathIcon icon) icon.Data = Icons.Geometry(collapsed ? "chevron-down" : "chevron-up");
        Loc.SetAutomationName(_collapse, collapsed ? "code.expand" : "code.collapse");
        Loc.SetTooltip(_collapse, collapsed ? "code.expand" : "code.collapse");
    }
}

using Skalda.Core.Databases;
using Skalda.Core.Localization;
using Skalda.ViewModels;
using Skalda.ViewModels.Databases;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Skalda.UI.WinUI.Views.Database;

/// <summary>
/// Displays and edits one database cell. Text-like values edit in place (commit on Enter or focus loss);
/// options, relations and files open a flyout; checkboxes and dates use their native controls.
/// </summary>
internal sealed partial class CellView : ContentControl
{
    private readonly CellViewModel _cell;
    private readonly CellEditor _editor;
    private readonly IDialogService _dialogs;
    private readonly bool _readOnly;
    private readonly bool _compact;
    private readonly bool _rowCard;

    /// <param name="compact">Cards and lists: display only (no inline text boxes).</param>
    public CellView(CellViewModel cell, CellEditor editor, IDialogService dialogs, bool readOnly, bool compact = false, bool rowCard = false)
    {
        _cell = cell;
        _editor = editor;
        _dialogs = dialogs;
        _readOnly = readOnly || !cell.IsEditable;
        _compact = compact;
        _rowCard = rowCard;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(this, $"{cell.Property.Name}: {cell.Text}");
        Content = Build();
    }

    private UIElement Build()
    {
        var c = _cell;
        if (c.IsCheckbox)
        {
            var box = new CheckBox { IsChecked = c.IsChecked, MinWidth = 32, MinHeight = 32, Padding = new Thickness(0), IsEnabled = !_readOnly };
            AutomationProperties.SetName(box, c.Property.Name);
            box.Click += (_, _) => _editor.SetChecked(c, box.IsChecked == true);
            return box;
        }
        if (c.IsDate && !_compact && !_readOnly)
        {
            // A CalendarDatePicker per row made large tables slow to build, so the cell shows text and creates
            // the picker (already open) on the first click.
            var show = new Button
            {
                Content = DbUi.Text(c.Text.Length == 0 ? L.T("common.empty") : c.Text, 14, c.Text.Length == 0 ? DbUi.Tertiary : null),
                Background = DbUi.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(6, 4, 6, 4),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 32,
            };
            AutomationProperties.SetName(show, $"{c.Property.Name}: {(c.Text.Length == 0 ? L.T("common.empty") : c.Text)}");
            show.Click += (_, _) =>
            {
                var p = DatePicker();
                Content = p;
                p.Loaded += (_, _) => p.IsCalendarOpen = true;
            };
            return show;
        }
        if (IsTextLike(c.Type) && !_compact && !_readOnly) return TextDisplay();
        return Display();
    }

    private CalendarDatePicker DatePicker()
    {
        var c = _cell;
        {
            var picker = new CalendarDatePicker
            {
                PlaceholderText = L.T("common.empty"),
                Date = c.Date is { } d ? new DateTimeOffset(d.Start.Date) : null,
                BorderThickness = new Thickness(0),
                Background = DbUi.Transparent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                IsTodayHighlighted = true,
                DateFormat = "{month.abbreviated} {day.integer}, {year.full}",
                Language = L.Service.LanguageTag,
            };
            AutomationProperties.SetName(picker, c.Property.Name);
            picker.DateChanged += (_, e) =>
            {
                var newDate = e.NewDate?.Date;
                if (newDate == c.Date?.Start.Date) return;
                if (newDate is null) { _editor.SetDate(c, null); return; }
                var end = c.Date?.End is { } oldEnd ? newDate.Value + (oldEnd - c.Date.Start) : (DateTime?)null;
                _editor.SetDate(c, newDate.Value + (c.Date?.Start.TimeOfDay ?? TimeSpan.Zero), end, c.Date?.HasTime ?? false);
            };
            return picker;
        }
    }

    private UIElement Display()
    {
        var c = _cell;
        // display + flyout editors
        UIElement display = c.HasChips ? Chips(c.Chips)
            : c.IsRelation ? Chips(c.Related.Select(r => new Chip("↗ " + r.Title, "default")).ToList())
            : DbUi.Text(c.IsFiles ? FilesText() : c.Text, 14, c.IsError ? DbUi.Res("SystemFillColorCriticalBrush") : null);
        if (_readOnly || _compact) return Wrap(display);
        var button = new Button
        {
            Content = display, Background = DbUi.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(6, 4, 6, 4),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 32,
        };
        AutomationProperties.SetName(button, $"{c.Property.Name}: {(c.Text.Length == 0 ? L.T("common.empty") : c.Text)}");
        button.Click += (_, _) => OpenEditor(button);
        return button;
    }

    private static bool IsTextLike(string type) =>
        type is PropertyTypes.Title or PropertyTypes.Text or PropertyTypes.Number or PropertyTypes.Url or PropertyTypes.Email or PropertyTypes.Phone;

    private UIElement Wrap(UIElement content) => new Border { Padding = new Thickness(6, 4, 6, 4), Child = content };

    private string FilesText() => string.Join(", ", _editor.Files(_cell).Select(f => f.Name));

    private static UIElement Chips(IReadOnlyList<Chip> chips)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var ch in chips) panel.Children.Add(DbUi.Chip(ch.Name, ch.Color));
        return panel;
    }

    /// <summary>
    /// The value as text in a button; the click swaps in a focused text box. A TextBox in every cell made large
    /// tables slow to lay out. The button keeps the cell's automation id and property name.
    /// </summary>
    private Button TextDisplay()
    {
        var c = _cell;
        var empty = c.Text.Length == 0;
        var label = DbUi.Text(empty ? (c.IsTitle ? L.T("common.untitled") : "") : c.Text, 14, empty ? DbUi.Tertiary : null);
        var button = new Button
        {
            Content = label, Background = DbUi.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(6, 4, 6, 4),
            HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 32,
            HorizontalContentAlignment = !_rowCard && c.Type == PropertyTypes.Number ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(button, c.Property.Name);
        AutomationProperties.SetHelpText(button, c.Text);
        AutomationProperties.SetAutomationId(button, c.IsTitle ? "RowTitleCell" : "CellText");
        button.Click += (_, _) => StartEditing();
        return button;
    }

    /// <summary>Replaces the display with a focused text box, synchronously so that keys typed next land in it.</summary>
    private void StartEditing()
    {
        var box = TextEditor();
        Content = box;
        UpdateLayout();
        box.Focus(FocusState.Keyboard);
        box.SelectionStart = box.Text.Length;
    }

    private TextBox TextEditor()
    {
        var c = _cell;
        var box = new TextBox
        {
            Text = c.EditText, BorderThickness = new Thickness(0), Background = DbUi.Transparent, Padding = new Thickness(6, 4, 6, 4),
            PlaceholderText = c.IsTitle ? L.T("common.untitled") : "", TextWrapping = TextWrapping.NoWrap, MinHeight = 32,
            TextAlignment = !_rowCard && c.Type == PropertyTypes.Number ? TextAlignment.Right : TextAlignment.Left,
        };
        AutomationProperties.SetName(box, c.Property.Name);
        AutomationProperties.SetAutomationId(box, c.IsTitle ? "RowTitleCell" : "CellText");
        foreach (var key in new[] { "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            box.Resources[key] = DbUi.Transparent;
        if (c.Type == PropertyTypes.Number && c.Text.Length > 0 && c.Text != c.EditText)
            ToolTipService.SetToolTip(box, c.Text); // formatted value
        box.TextChanging += (input, _) =>
        {
            var value = input.Text;
            _editor.AutoSave.QueueInput(input, () => _editor.SaveFocusedText(c, value));
        };
        void Commit()
        {
            _editor.AutoSave.FlushNow("database cell");
            _editor.FinishFocusedText();
        }
        // An unchanged value commits nothing and so rebuilds nothing: go back to the display by hand.
        box.LostFocus += (_, _) => { Commit(); if (ReferenceEquals(Content, box)) Content = TextDisplay(); };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter) { e.Handled = true; Commit(); if (ReferenceEquals(Content, box)) Content = TextDisplay(); }
            else if (e.Key == VirtualKey.Escape) { e.Handled = true; _editor.AutoSave.CancelInput(box); Content = TextDisplay(); }
        };
        return box;
    }

    private void OpenEditor(FrameworkElement anchor)
    {
        var c = _cell;
        if (c.HasChips) { OptionsFlyout(anchor); return; }
        if (c.IsRelation) { RelationFlyout(anchor); return; }
        if (c.IsFiles) { FilesMenu(anchor); return; }
    }

    private void OptionsFlyout(FrameworkElement anchor)
    {
        var c = _cell;
        var multi = c.Type == PropertyTypes.MultiSelect;
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var panel = new StackPanel { Width = 260, Spacing = 6 };
        var input = new TextBox { PlaceholderText = multi ? L.T("cell.searchOptions") : L.T("cell.searchOption") };
        AutomationProperties.SetAutomationId(input, "OptionSearch");
        var list = new StackPanel { Spacing = 2 };
        panel.Children.Add(input);
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 280 });
        flyout.Content = panel;

        void Pick(string name)
        {
            flyout.Hide();
            if (multi) _editor.ToggleOption(c, name);
            else _editor.SelectOption(c, c.Chips.Any(x => x.Name == name) ? null : name);
        }

        void Fill()
        {
            list.Children.Clear();
            var q = input.Text.Trim();
            var selected = c.Chips.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var o in c.Property.Options.Where(o => q.Length == 0 || o.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
            {
                var row = DbUi.Row(8, DbUi.Glyph(selected.Contains(o.Name) ? "" : " "), DbUi.Chip(o.Name, o.Color));
                var b = DbUi.Button(row, (_, _) => Pick(o.Name));
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.HorizontalContentAlignment = HorizontalAlignment.Left;
                AutomationProperties.SetName(b, o.Name);
                list.Children.Add(b);
            }
            if (q.Length > 0 && !c.Property.Options.Any(o => string.Equals(o.Name, q, StringComparison.OrdinalIgnoreCase)))
            {
                var create = DbUi.Button(DbUi.Row(6, DbUi.Text(L.T("common.create")), DbUi.Chip(q, "default")), (_, _) => Pick(q), L.T("cell.createNamed", q));
                create.HorizontalAlignment = HorizontalAlignment.Stretch;
                create.HorizontalContentAlignment = HorizontalAlignment.Left;
                list.Children.Add(create);
            }
            if (!multi && c.Chips.Count > 0 && q.Length == 0)
                list.Children.Add(DbUi.Button(DbUi.Text(L.T("common.clear"), 13, DbUi.Secondary), (_, _) => { flyout.Hide(); _editor.SelectOption(c, null); }));
        }

        input.TextChanged += (_, _) => Fill();
        input.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter || input.Text.Trim().Length == 0) return;
            e.Handled = true;
            var q = input.Text.Trim();
            Pick(c.Property.Options.FirstOrDefault(o => o.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase))?.Name ?? q);
        };
        Fill();
        flyout.Opened += (_, _) => input.Focus(FocusState.Programmatic);
        Helpers.ThemeResolver.SyncFlyoutTheme(flyout, anchor);
        flyout.ShowAt(anchor);
    }

    private void RelationFlyout(FrameworkElement anchor)
    {
        var c = _cell;
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var panel = new StackPanel { Width = 280, Spacing = 6 };
        var input = new TextBox { PlaceholderText = L.T("cell.searchPages") };
        var list = new StackPanel { Spacing = 2 };
        panel.Children.Add(input);
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 300 });
        flyout.Content = panel;
        var linked = c.Related.Select(r => r.Id).ToHashSet();
        var candidates = _editor.RelationCandidates(c);
        void Fill()
        {
            list.Children.Clear();
            foreach (var p in candidates.Where(p => input.Text.Length == 0 || p.Title.Contains(input.Text, StringComparison.CurrentCultureIgnoreCase)).Take(50))
            {
                var b = DbUi.Button(DbUi.Row(8, DbUi.Glyph(linked.Contains(p.Id) ? "" : " "), DbUi.Text("📄 " + p.Title)), (_, _) =>
                {
                    flyout.Hide();
                    _editor.ToggleRelation(c, p.Id);
                });
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.HorizontalContentAlignment = HorizontalAlignment.Left;
                AutomationProperties.SetName(b, p.Title);
                list.Children.Add(b);
            }
            if (list.Children.Count == 0) list.Children.Add(DbUi.Text(L.T("cell.noPages"), 13, DbUi.Secondary));
        }
        input.TextChanged += (_, _) => Fill();
        Fill();
        Helpers.ThemeResolver.SyncFlyoutTheme(flyout, anchor);
        flyout.ShowAt(anchor);
    }

    private void FilesMenu(FrameworkElement anchor)
    {
        var c = _cell;
        var menu = new MenuFlyout();
        foreach (var (name, path) in _editor.Files(c))
        {
            menu.Items.Add(DbUi.Item(name, async () =>
            {
                try { if (path is not null) await Helpers.SafeOpen.OpenAsync(path); }
                catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Open attached file failed", ex); }
            }, ""));
        }
        if (menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(DbUi.Item(L.T("cell.uploadFile"), async () =>
        {
            try
            {
                var path = await _dialogs.PickFileAsync(L.T("dialog.chooseFile"), []);
                if (path is not null) _editor.AttachFile(c, path);
            }
            catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Attach file failed", ex); }
        }, ""));
        if (!c.IsEmpty) menu.Items.Add(DbUi.Item(L.T("cell.removeAllFiles"), () => _editor.ClearFiles(c), ""));
        Helpers.ThemeResolver.SyncFlyoutTheme(menu, anchor);
        menu.ShowAt(anchor);
    }
}

using System.Collections.ObjectModel;
using Skalda.Core.Localization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using Skalda.Core;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Ordering;

namespace Skalda.ViewModels.BlockEditor;

/// <summary>Ask the view to put the caret in a block (<see cref="Caret"/> −1 = at the end).</summary>
public sealed record BlockFocusRequest(string BlockId, int Caret);

public sealed record PickerItem(string Key, string Label, string Description, string Icon);

/// <summary>A popup list anchored at the caret: the slash menu or the @-mention picker.</summary>
public sealed partial class InlinePickerViewModel : ObservableObject
{
    public ObservableCollection<PickerItem> Items { get; } = [];
    [ObservableProperty] public partial bool IsOpen { get; set; }
    [ObservableProperty] public partial int SelectedIndex { get; set; } = -1;
    [ObservableProperty] public partial string Query { get; set; } = "";
    public BlockViewModel? Block { get; private set; }
    /// <summary>Index of the trigger ('/', '@' or "[[") in the block text.</summary>
    internal int Start { get; private set; }
    /// <summary>What opened the picker: "/", "@" or "[[" (the wiki-link form lists pages only).</summary>
    public string Trigger { get; private set; } = "";
    internal int TriggerLength => Trigger.Length;

    internal void Open(BlockViewModel block, int start, string trigger)
    {
        Block = block;
        Start = start;
        Trigger = trigger;
        Query = "";
        IsOpen = true;
    }

    internal void Close()
    {
        IsOpen = false;
        Block = null;
        Items.Clear();
    }

    internal void SetItems(IEnumerable<PickerItem> items)
    {
        Items.Clear();
        foreach (var i in items) Items.Add(i);
        SelectedIndex = Items.Count > 0 ? 0 : -1;
    }

    public void MoveSelection(int delta)
    {
        if (Items.Count == 0) return;
        SelectedIndex = ((SelectedIndex + delta) % Items.Count + Items.Count) % Items.Count;
    }

    public PickerItem? Selected => SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex] : null;
}

/// <summary>
/// Extension helper methods on PageEditorViewModel for UI dismissal without direct view-model coupling.
/// </summary>
public partial class PageEditorViewModel
{
    /// <summary>Closes any open slash or mention inline picker menu cleanly (e.g. on outside light-dismiss clicks).</summary>
    public void DismissPickers()
    {
        Slash.Close();
        Mention.Close();
    }
}

/// <summary>
/// The block editor of one page. All editing behaviour lives here (and in Core's <see cref="BlockCommands"/>);
/// the view only forwards text changes and keys. Typing is buffered and committed by <see cref="FlushPending"/>
/// (the view calls it after ~400 ms of inactivity, on focus loss, and before structural edits), so one pause
/// in typing is one undo step.
/// </summary>
public sealed partial class PageEditorViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    /// <summary>The window (layout metrics, language changes).</summary>
    public MainViewModel Main => _main;
    private readonly Dictionary<string, RichText> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _openToggles = new(StringComparer.Ordinal);
    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);
    private string? _selectionAnchor;

    internal PageEditorViewModel(MainViewModel main, string pageId)
    {
        _main = main;
        PageId = pageId;
        Comments = new Collaboration.PageCommentsViewModel(main, pageId, () => IsReadOnly);
    }

    public string PageId { get; }

    /// <summary>Comment threads of this page: the blocks mark commented fragments and show a badge from it.</summary>
    public Collaboration.PageCommentsViewModel Comments { get; }
    public ObservableCollection<BlockViewModel> Blocks { get; } = [];
    public InlinePickerViewModel Slash { get; } = new();
    public InlinePickerViewModel Mention { get; } = new();

    [ObservableProperty] public partial bool IsReadOnly { get; set; }

    /// <summary>The page's "Space before headings" setting (<see cref="Skalda.Core.Model.HeadingSpacing"/>); applied on the next refresh.</summary>
    public string HeadingSpacingMode { get; set; } = Skalda.Core.Model.HeadingSpacing.Standard;

    /// <summary>The text of a page mention: the page's icon and its current title.</summary>
    public static string MentionText(string icon, string title) => icon.Length > 0 ? icon + " " + title : title;
    [ObservableProperty] public partial bool IsEmpty { get; set; } = true;

    public event EventHandler<BlockFocusRequest>? FocusRequested;

    /// <summary>Raised after typing was buffered; the view (re)starts its ~400 ms flush timer.</summary>
    public event EventHandler? PendingChanged;

    /// <summary>Raised after <see cref="Refresh"/> reconciles the block tree so page-level overlays (such as live P2P Presence) re-bind newly inserted blocks.</summary>
    public event EventHandler? BlocksRefreshed;

    partial void OnIsReadOnlyChanged(bool value)
    {
        if (value)
        {
            _pending.Clear();
            ClosePickers();
        }
        Comments.Refresh();
        foreach (var block in AllBlocks())
            if (block.Database is { } db) db.IsReadOnly = value;
    }

    public void Undo() { if (!IsReadOnly && _main.UndoCommand.CanExecute(null)) _main.UndoCommand.Execute(null); }
    public void Redo() { if (!IsReadOnly && _main.RedoCommand.CanExecute(null)) _main.RedoCommand.Execute(null); }

    /// <summary>Ctrl+B/I/U/E/Shift+S on a text selection: toggles the mark through the model.</summary>
    public void ToggleMark(BlockViewModel b, int start, int end, MarkKind kind)
    {
        if (IsReadOnly || start >= end || !b.IsText) return;
        var content = b.Content.ToggleMark(start, end, kind);
        b.SetContentFromModel(content);
        _pending[b.Id] = content;
        PendingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ctrl+K: sets or clears a link on the selection.</summary>
    public void SetLink(BlockViewModel b, int start, int end, string? url)
    {
        if (IsReadOnly || start >= end || !b.IsText) return;
        var content = b.Content.SetLink(start, end, url);
        b.SetContentFromModel(content);
        _pending[b.Id] = content;
        FlushPending();
    }

    public IReadOnlyCollection<string> SelectedIds => _selected;
    public bool HasPending => !_detached && _pending.Count > 0 && !_main.IsDisposed && Ws.IsOpen;
    private bool _detached;

    internal void Detach()
    {
        if (_detached) return;
        FlushPending();
        _detached = true;
        _pending.Clear();
        DismissPickers();
    }

    private Workspace Ws => _main.Workspace;
    private BlockCommands Commands => new(Ws);

    // ================================================================== loading

    /// <summary>Reloads the tree from the vault, reusing view models (and keeping unsaved typing).</summary>
    public void Refresh()
    {
        // The whole content tree of the page in one query, grouped by parent (rows come sorted by parent, key).
        var content = Ws.Blocks.GetPageContent(PageId);
        _kids.Clear();
        _contentIds.Clear();
        foreach (var b in content)
        {
            _contentIds.Add(b.Id);
            if (b.ParentId is null) continue;
            if (!_kids.TryGetValue(b.ParentId, out var list)) _kids[b.ParentId] = list = [];
            list.Add(b);
        }

        _titles = null;
        Reconcile(Blocks, Kids(PageId), null, 0);
        var toc = new List<TocEntry>();
        CollectHeadings(Blocks, toc);
        foreach (var b in AllBlocks().Where(b => b.IsToc))
        {
            b.Toc.Clear();
            foreach (var e in toc) b.Toc.Add(e);
        }
        IsEmpty = Blocks.Count == 0;
        BlocksRefreshed?.Invoke(this, EventArgs.Empty);
    }

    private readonly Dictionary<string, List<Block>> _kids = new(StringComparer.Ordinal);
    private readonly HashSet<string> _contentIds = new(StringComparer.Ordinal);

    /// <summary>Children of a block: from the loaded page content, or from the vault for blocks of other pages (synced sources).</summary>
    private IReadOnlyList<Block> Kids(string id) =>
        id == PageId || _contentIds.Contains(id)
            ? _kids.TryGetValue(id, out var k) ? k : []
            : Ws.Blocks.GetChildren(id);

    private void Reconcile(ObservableCollection<BlockViewModel> target, IReadOnlyList<Block> source, BlockViewModel? parent, int depth)
    {
        var existing = new Dictionary<string, BlockViewModel>(target.Count, StringComparer.Ordinal);
        foreach (var v in target) existing.TryAdd(v.Id, v);
        for (var i = 0; i < source.Count; i++)
        {
            var b = source[i];
            var vm = existing.GetValueOrDefault(b.Id) ?? new BlockViewModel(this, b.Id, b.Type);
            vm.Parent = parent;
            vm.Type = b.Type;
            var props = b.Props;
            vm.ApplyProps(props);
            if (!_pending.ContainsKey(b.Id)) vm.SetContentFromModel(LiveMentions(b.Content));
            vm.HeadingGap = i > 0 && vm.IsHeading
                ? Skalda.Core.Model.HeadingSpacing.Gap(HeadingSpacingMode, vm.IsHeading1 ? 1 : vm.IsHeading2 ? 2 : 3)
                : 0;
            vm.IsOpen = _openToggles.Contains(b.Id);
            vm.IsSelected = _selected.Contains(b.Id);

            switch (b.Type)
            {
                case BlockTypes.Page:
                case BlockTypes.Database:
                {
                    if (b.Type == BlockTypes.Database && props["inline"]?.GetValue<bool>() == true)
                    {
                        // Embedded databases re-run their query only when the change can affect them.
                        if (vm.Database is null) vm.Database = new Databases.DatabaseViewModel(_main, b.Id); // queries once
                        else if (vm.Database.IsAffectedBy(_main.CurrentChange)) vm.Database.Refresh();
                        vm.Database.IsReadOnly = IsReadOnly;
                    }
                    var m = Ws.Blocks.GetPageMeta(b.Id) ?? PageMeta.Default;
                    vm.LinkedTitle = m.Title.Length == 0 ? L.T("common.untitled") : m.Title;
                    vm.LinkedIcon = m.Icon is { Length: > 0 } ic && !ic.StartsWith("asset:", StringComparison.Ordinal) ? ic : b.Type == BlockTypes.Database ? "🗃️" : "📄";
                    break;
                }
                case BlockTypes.LinkToPage:
                {
                    var linkTarget = PageLinks.TargetOf(b);
                    vm.LinkTarget = linkTarget;
                    if (linkTarget is not null && PageInfo(linkTarget) is { } info) (vm.LinkedTitle, vm.LinkedIcon) = (info.Title, info.Icon);
                    else (vm.LinkedTitle, vm.LinkedIcon) = (L.T("link.missing"), "⚠️");
                    break;
                }
                case BlockTypes.LinkedView:
                {
                    var db = props["database"]?.GetValue<string>();
                    if (db is not null)
                    {
                        if (vm.Database is null || vm.Database.DatabaseId != db) vm.Database = new Databases.DatabaseViewModel(_main, db, b.Id);
                        else if (vm.Database.IsAffectedBy(_main.CurrentChange)) vm.Database.Refresh();
                        vm.Database.IsReadOnly = IsReadOnly;
                    }
                    vm.LinkedTitle = db is null ? L.T("editor.linkedView") : L.T("editor.linkedSuffix", Ws.Blocks.GetTitle(db) is { Length: > 0 } t ? t : L.T("common.untitled"));
                    vm.LinkedIcon = "🗃️";
                    break;
                }
                case BlockTypes.Image:
                case BlockTypes.File:
                {
                    var asset = Ws.Assets.Resolve(props["src"]?.GetValue<string>());
                    var path = asset is null ? null : Ws.Assets.GetPath(asset);
                    vm.AssetPath = path is not null && File.Exists(path) ? path : null;
                    vm.AssetName = props["name"]?.GetValue<string>() ?? asset?.OriginalName ?? "";
                    break;
                }
                case BlockTypes.Ink:
                case BlockTypes.Sketch:
                {
                    var refStr = props["previewAsset"]?.GetValue<string>()
                                 ?? props["src"]?.GetValue<string>()
                                 ?? (props["hash"]?.GetValue<string>() is { Length: 64 } h ? Core.Assets.AssetStore.ReferencePrefix + h : null);
                    var asset = Ws.Assets.Resolve(refStr);
                    var path = asset is null ? null : Ws.Assets.GetPath(asset);
                    vm.AssetPath = path is not null && File.Exists(path) ? path : null;
                    vm.AssetName = props["recognizedText"]?.GetValue<string>() ?? "";
                    break;
                }
                case BlockTypes.TableRow:
                {
                    var cells = props["cells"] as JsonArray;
                    var count = parent?.Columns ?? cells?.Count ?? 2;
                    var texts = Enumerable.Range(0, count).Select(c => cells is not null && c < cells.Count ? cells[c]?.GetValue<string>() ?? "" : "").ToList();
                    if (vm.Cells.Count != count || !vm.Cells.Select(c => c.Text).SequenceEqual(texts))
                    {
                        vm.Cells.Clear();
                        for (var c = 0; c < count; c++) vm.Cells.Add(new TableCellViewModel(vm, c, texts[c]));
                    }
                    break;
                }
            }

            IReadOnlyList<Block> children = b.Type switch
            {
                BlockTypes.Page or BlockTypes.Database or BlockTypes.LinkedView => [],
                BlockTypes.SyncedRef when depth < 4 && props["source"]?.GetValue<string>() is { } src => Kids(src),
                BlockTypes.SyncedRef => [],
                _ => depth < 40 ? Kids(b.Id) : [],
            };
            Reconcile(vm.Children, children, vm, depth + 1);

            if (i < target.Count && ReferenceEquals(target[i], vm)) continue;
            var at = target.IndexOf(vm);
            if (at < 0) target.Insert(i, vm);
            else if (at != i) target.Move(at, i);
        }
        while (target.Count > source.Count) target.RemoveAt(target.Count - 1);

        var n = 0;
        foreach (var vm in target)
        {
            n = vm.IsNumbered ? n + 1 : 0;
            if (vm.IsNumbered) vm.Number = n + ".";
        }
    }

    private Dictionary<string, (string Title, string Icon)>? _titles;

    /// <summary>Title and icon of a live (not trashed) page, for mentions and link-to-page blocks; null when it is gone.</summary>
    private (string Title, string Icon)? PageInfo(string pageId)
    {
        _titles ??= Ws.Blocks.GetPageTree().ToDictionary(p => p.Id, p => (p.Title.Length == 0 ? L.T("common.untitled") : p.Title, IconOf(p.Icon, p.IsDatabase)), StringComparer.Ordinal);
        if (_titles.TryGetValue(pageId, out var known)) return known;
        // database rows are pages too, but they are not in the sidebar tree
        if (Ws.Blocks.Get(pageId) is not { IsPageLike: true, IsDeleted: false } block) return null;
        var m = Ws.Blocks.GetPageMeta(pageId) ?? PageMeta.Default;
        (string, string) info = (m.Title.Length == 0 ? L.T("common.untitled") : m.Title, IconOf(m.Icon, block.Type == BlockTypes.Database));
        _titles[pageId] = info;
        return info;
    }

    private static string IconOf(string? icon, bool database) =>
        icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal) ? i : database ? "🗃️" : "📄";

    /// <summary>
    /// Page mentions always show the target's current icon and title: a rename or a new icon updates every mention on the next
    /// refresh (every commit refreshes the open pages). Mentions of a page that is gone keep their last text.
    /// </summary>
    private RichText LiveMentions(RichText content)
    {
        if (!content.Spans.Any(s => s.Mention is not null)) return content;
        var changed = false;
        var spans = content.Spans.Select(s =>
        {
            if (s.Mention is null || PageInfo(s.Mention) is not { } info) return s;
            var text = MentionText(info.Icon, info.Title);
            if (text == s.Text) return s;
            changed = true;
            return s with { Text = text };
        }).ToList();
        return changed ? RichText.From(spans) : content;
    }

    private static void CollectHeadings(IEnumerable<BlockViewModel> blocks, List<TocEntry> into)
    {
        foreach (var b in blocks)
        {
            if (b.IsHeading) into.Add(new TocEntry(b.Id, b.Text.Length == 0 ? L.T("common.untitled") : b.Text, b.IsHeading1 ? 1 : b.IsHeading2 ? 2 : 3));
            if (!b.IsSynced) CollectHeadings(b.Children, into);
        }
    }

    // ================================================================== lookup

    public BlockViewModel? Find(string id) => AllBlocks().FirstOrDefault(b => b.Id == id);

    public IEnumerable<BlockViewModel> AllBlocks()
    {
        var stack = new Stack<BlockViewModel>(Blocks.Reverse());
        while (stack.Count > 0)
        {
            var b = stack.Pop();
            yield return b;
            for (var i = b.Children.Count - 1; i >= 0; i--) stack.Push(b.Children[i]);
        }
    }

    /// <summary>Visible blocks in reading order (closed toggles hide their children).</summary>
    public List<BlockViewModel> FlatVisible()
    {
        var list = new List<BlockViewModel>();
        void Walk(IEnumerable<BlockViewModel> blocks)
        {
            foreach (var b in blocks)
            {
                list.Add(b);
                if (b.ShowChildren || b.IsColumnList || b.IsTable) Walk(b.Children);
            }
        }
        Walk(Blocks);
        return list;
    }

    private static bool IsCaretTarget(BlockViewModel b) => b.IsText || b.IsCode || b.IsEquation;

    // ================================================================== commit helpers

    private bool Commit(List<Operation> ops, string label)
    {
        if (IsReadOnly) return false;
        if (ops.Count == 0 || _detached || _main.IsDisposed || !Ws.IsOpen) return false;
        try
        {
            _main.Editor.Commit(ops, label);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            if (!_detached && !_main.IsDisposed && Ws.IsOpen)
                _main.ShowError(ex.Message);
            return false;
        }
    }

    public void Focus(string blockId, int caret) => FocusRequested?.Invoke(this, new BlockFocusRequest(blockId, caret));

    /// <summary>Commits buffered typing as one undo step.</summary>
    public void FlushPending()
    {
        if (_pending.Count == 0) return;
        if (_detached || _main.IsDisposed || !Ws.IsOpen)
        {
            _pending.Clear();
            return;
        }
        var ops = new List<Operation>();
        foreach (var (id, content) in _pending)
        {
            var b = Ws.Blocks.Get(id);
            if (b is not null && !b.Content.Equals(content)) ops.Add(new UpdateBlock(id, content));
        }
        _pending.Clear();
        Commit(ops, "Typing");
    }

    // ================================================================== typing

    /// <summary>The view reports the block's new text and caret after each edit.</summary>
    public void TextChanged(BlockViewModel b, RichText content, int caret)
    {
        if (IsReadOnly || _detached || _main.IsDisposed || !Ws.IsOpen) return;
        b.SetContentFromView(content);
        _pending[b.Id] = content;
        PendingChanged?.Invoke(this, EventArgs.Empty);
        if (caret < 0) return; // code/equation editors: no shortcuts

        var text = content.PlainText;
        if (b.IsText && caret > 0 && caret <= text.Length && b.Type is BlockTypes.Paragraph or BlockTypes.Bulleted or BlockTypes.Numbered or BlockTypes.Todo
            && MarkdownShortcuts.MatchBlock(text[..caret]) is { } shortcut && shortcut.Type != b.Type)
        {
            ApplyBlockShortcut(b, shortcut);
            return;
        }

        if (b.IsText && MarkdownShortcuts.MatchInline(content, caret) is { } inline)
        {
            b.RequestTypingReset();
            b.SetContentFromModel(inline.Text);
            _pending[b.Id] = inline.Text;
            caret = inline.Caret;
            text = inline.Text.PlainText;
            Focus(b.Id, caret);
        }

        if (b.IsText) UpdatePickers(b, text, caret);
    }

    private void ApplyBlockShortcut(BlockViewModel b, BlockShortcut sc)
    {
        var rest = b.Content.Delete(0, sc.PrefixLength);
        FlushPending();
        Slash.Close();
        if (sc.Type == BlockTypes.Divider)
        {
            var next = Ids.New();
            Commit(
            [
                new UpdateBlock(b.Id, RichText.Empty, "{}", BlockTypes.Divider),
                Ops.CreateBlock(BlockTypes.Paragraph, Ws.Blocks.Get(b.Id)!.ParentId!, Ws.Blocks.KeyAfter(b.Id), rest, id: next),
            ], "Divider");
            Focus(next, 0);
            return;
        }
        var props = BlockCommands.PropsFor(sc.Type, Ws.Blocks.Get(b.Id)?.Props);
        foreach (var (k, v) in MarkdownShortcuts.PropsFor(sc)) props[k] = v?.DeepClone();
        if (BlockCommands.IsToggle(sc.Type)) _openToggles.Add(b.Id);
        if (Commit([new UpdateBlock(b.Id, rest, props.ToJsonString(), sc.Type)], "Turn into"))
        {
            b.SetContentFromModel(rest);
            Focus(b.Id, 0);
        }
    }

    private void UpdatePickers(BlockViewModel b, string text, int caret)
    {
        foreach (var picker in new[] { Slash, Mention })
        {
            if (picker.IsOpen && picker.Block == b)
            {
                var queryStart = picker.Start + picker.TriggerLength;
                if (caret < queryStart || queryStart > text.Length || caret - picker.Start > 40
                    || string.CompareOrdinal(text, picker.Start, picker.Trigger, 0, picker.TriggerLength) != 0)
                {
                    picker.Close();
                    continue;
                }
                var query = text[queryStart..caret];
                if (query.Contains('\n') || query.StartsWith(' ') || query.Contains("  ") || query.Contains(']')) { picker.Close(); continue; }
                picker.Query = query;
                FillPicker(picker);
                if (picker.Items.Count == 0 && query.EndsWith(' ')) picker.Close();
            }
            else
            {
                string? trigger = picker == Slash
                    ? EndsWith(text, caret, "/") ? "/" : null
                    : EndsWith(text, caret, "[[") ? "[[" : EndsWith(text, caret, "@") ? "@" : null;
                if (trigger is null) continue;
                var start = caret - trigger.Length;
                if (start > 0 && !char.IsWhiteSpace(text[start - 1])) continue;
                (picker == Slash ? Mention : Slash).Close();
                picker.Open(b, start, trigger);
                FillPicker(picker);
            }
        }
    }

    private static bool EndsWith(string text, int caret, string trigger) =>
        caret >= trigger.Length && caret <= text.Length && string.CompareOrdinal(text, caret - trigger.Length, trigger, 0, trigger.Length) == 0;

    private void FillPicker(InlinePickerViewModel picker)
    {
        if (picker == Slash)
        {
            picker.SetItems(BlockCatalog.Filter(picker.Query).Select(k => new PickerItem(k.Id, k.Label, k.Description, k.Icon)));
            return;
        }
        var q = picker.Query.Trim();
        var items = new List<PickerItem>();
        if (picker.Trigger != "[[") // the wiki-link form lists pages only
            foreach (var (key, label) in new[] { ("date:today", L.T("common.today")), ("date:tomorrow", L.T("common.tomorrow")), ("date:yesterday", L.T("common.yesterday")) })
                if (q.Length > 0 && label.StartsWith(q, StringComparison.OrdinalIgnoreCase)) items.Add(new PickerItem(key, label, L.T("common.date"), "📅"));
        items.AddRange(Ws.Blocks.GetPageTree()
            .Where(p => p.Id != PageId && (q.Length == 0 || p.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
            .Take(12)
            .Select(p => new PickerItem(p.Id, p.Title.Length == 0 ? L.T("common.untitled") : p.Title, L.T("common.page"),
                p.Icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal) ? i : p.IsDatabase ? "🗃️" : "📄")));
        picker.SetItems(items);
    }

    /// <summary>Enter / click in the open popup.</summary>
    public void AcceptPicker(PickerItem? item = null)
    {
        if (IsReadOnly) return;
        if (Slash.IsOpen) AcceptSlash(item ?? Slash.Selected);
        else if (Mention.IsOpen) AcceptMention(item ?? Mention.Selected);
    }

    public void ClosePickers()
    {
        Slash.Close();
        Mention.Close();
    }

    private void AcceptSlash(PickerItem? item)
    {
        var b = Slash.Block;
        var start = Slash.Start;
        var end = start + Slash.TriggerLength + Slash.Query.Length;
        Slash.Close();
        if (b is null || item is null) return;
        var content = b.Content.Delete(start, end);
        b.SetContentFromModel(content);
        _pending[b.Id] = content;
        ApplyKind(b, item.Key);
    }

    private void AcceptMention(PickerItem? item)
    {
        var b = Mention.Block;
        var start = Mention.Start;
        var end = start + Mention.TriggerLength + Mention.Query.Length;
        Mention.Close();
        if (b is null || item is null) return;
        TextSpan span;
        if (item.Key.StartsWith("date:", StringComparison.Ordinal))
        {
            var today = _main.Workspace.Databases.ToLocalNow().Date;
            var d = item.Key switch { "date:tomorrow" => today.AddDays(1), "date:yesterday" => today.AddDays(-1), _ => today };
            span = new TextSpan(L.Service.FormatDate(d, DateStyle.LongNoWeekday), Date: d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        }
        else
        {
            span = new TextSpan(MentionText(item.Icon, item.Label), Mention: item.Key);
        }
        var content = b.Content.Delete(start, end).Insert(start, RichText.From(span, new TextSpan(" ")));
        b.SetContentFromModel(content);
        _pending[b.Id] = content;
        FlushPending();
        Focus(b.Id, start + span.Text.Length + 1);
    }

    // ================================================================== block kinds (slash menu, + button)

    /// <summary>
    /// Applies a block kind at <paramref name="b"/>: an empty text block is converted in place; otherwise a new
    /// block is inserted after it.
    /// </summary>
    public void ApplyKind(BlockViewModel b, string kindId)
    {
        if (IsReadOnly) return;
        FlushPending(); // typed text (e.g. without the "/query") is its own undo step
        var stored = Ws.Blocks.Get(b.Id);
        if (stored is null) return;
        var ops = new List<Operation>();
        var replace = b.IsText && b.Content.IsEmpty;
        var kind = BlockCatalog.Find(kindId);

        if (kind is not null && kind.IsTextType && b.IsText)
        {
            if (BlockCommands.IsToggle(kindId)) _openToggles.Add(b.Id);
            if (replace || stored.Type == BlockTypes.Paragraph)
            {
                ops.Add(new UpdateBlock(b.Id, PropsJson: BlockCommands.PropsFor(kindId, stored.Props).ToJsonString(), Type: kindId));
                Commit(ops, "Turn into");
                Focus(b.Id, -1);
                return;
            }
        }

        var parent = stored.ParentId!;
        var key = Ws.Blocks.KeyAfter(b.Id);
        var newId = Ids.New();
        string? focus = newId;
        switch (kindId)
        {
            case BlockTypes.Page:
            {
                var page = Ops.CreatePage(parent, key, id: newId);
                ops.Add(page);
                if (replace) ops.Add(new RemoveBlock(b.Id));
                if (Commit(ops, "New page")) _main.OpenPage(newId);
                return;
            }
            case BlockCatalog.DatabaseInline:
            case BlockCatalog.DatabaseBoard:
            case BlockCatalog.DatabaseCalendar:
            case BlockCatalog.DatabaseList:
            case BlockCatalog.DatabaseGallery:
            case BlockCatalog.DatabaseTimeline:
            {
                if (ops.Count > 0) Commit(ops, "Typing");
                try
                {
                    Skalda.Core.Content.DatabaseKit.Create(Ws, _main.Editor, parent, key, "", BlockCatalog.InlineDatabaseView(kindId)!, inline: true);
                    if (replace) Commit([new RemoveBlock(b.Id)], "Remove empty block");
                }
                catch (InvalidOperationException ex) { _main.ShowError(ex.Message); }
                Refresh();
                return;
            }
            case BlockTypes.LinkedView:
            {
                if (ops.Count > 0) Commit(ops, "Typing");
                _ = InsertLinkedViewAsync(parent, key, replace ? b.Id : null);
                return;
            }
            case BlockTypes.LinkToPage:
            {
                if (ops.Count > 0) Commit(ops, "Typing");
                _ = InsertLinkToPageAsync(parent, key, replace ? b.Id : null);
                return;
            }
            case BlockCatalog.Columns2:
            case BlockCatalog.Columns3:
            {
                var n = kindId == BlockCatalog.Columns2 ? 2 : 3;
                ops.Add(Ops.CreateBlock(BlockTypes.ColumnList, parent, key, id: newId));
                var colKeys = FractionalIndex.Sequence(null, null, n);
                for (var c = 0; c < n; c++)
                {
                    var colId = Ids.New();
                    ops.Add(Ops.CreateBlock(BlockTypes.Column, newId, colKeys[c], props: new JsonObject { ["ratio"] = 1.0 / n }, id: colId));
                    var paraId = Ids.New();
                    ops.Add(Ops.CreateBlock(BlockTypes.Paragraph, colId, "V", id: paraId));
                    if (c == 0) focus = paraId;
                }
                break;
            }
            case BlockTypes.Table:
            {
                ops.Add(Ops.CreateBlock(BlockTypes.Table, parent, key, props: BlockCommands.PropsFor(BlockTypes.Table), id: newId));
                var rowKeys = FractionalIndex.Sequence(null, null, 2);
                foreach (var rk in rowKeys)
                    ops.Add(Ops.CreateBlock(BlockTypes.TableRow, newId, rk, props: new JsonObject { ["cells"] = new JsonArray("", "") }));
                focus = null;
                break;
            }
            case BlockTypes.SyncedSource:
            {
                ops.Add(Ops.CreateBlock(BlockTypes.SyncedSource, parent, key, id: newId));
                var paraId = Ids.New();
                ops.Add(Ops.CreateBlock(BlockTypes.Paragraph, newId, "V", id: paraId));
                focus = paraId;
                break;
            }
            case BlockTypes.Toggle:
            case BlockTypes.ToggleHeading1:
            case BlockTypes.ToggleHeading2:
            case BlockTypes.ToggleHeading3:
                _openToggles.Add(newId);
                ops.Add(Ops.CreateBlock(kindId, parent, key, props: BlockCommands.PropsFor(kindId), id: newId));
                break;
            default:
            {
                if (kind is null && !BlockTypes.IsValid(kindId)) return;
                ops.Add(Ops.CreateBlock(kindId, parent, key, props: BlockCommands.PropsFor(kindId), id: newId));
                if (kindId is BlockTypes.Divider or BlockTypes.Toc or BlockTypes.Image or BlockTypes.File or BlockTypes.Bookmark)
                    focus = null;
                break;
            }
        }
        if (replace) ops.Add(new RemoveBlock(b.Id));
        if (!Commit(ops, kind?.Label ?? "Insert block")) return;

        if (kindId is BlockTypes.Image or BlockTypes.File && Find(newId) is { } media)
            _ = UploadAsset(media);
        else if (focus is not null) Focus(focus, 0);
        else if (kindId is BlockTypes.Divider or BlockTypes.Toc && !replace) Focus(b.Id, -1);
    }

    /// <summary>Asks which database to show and inserts a linked view of it.</summary>
    private async Task InsertLinkedViewAsync(string parentId, string sortKey, string? replaceId)
    {
        var dbs = Ws.Blocks.GetPageTree().Where(p => p.IsDatabase).Select(p => (p.Id, p.Title.Length == 0 ? L.T("common.untitled") : p.Title)).ToList();
        if (dbs.Count == 0) { _main.ShowError(L.T("editor.noDatabase")); return; }
        var dbId = await _main.Dialogs.ChooseAsync(L.T("editor.linkedViewOf"), dbs);
        if (IsReadOnly || dbId is null) return;
        try
        {
            Ws.Databases.CreateLinkedView(_main.Editor, parentId, sortKey, dbId);
            if (replaceId is not null && Ws.Blocks.Get(replaceId) is not null) Commit([new RemoveBlock(replaceId)], "Remove empty block");
        }
        catch (InvalidOperationException ex) { _main.ShowError(ex.Message); }
    }

    /// <summary>Asks which page to link to and inserts a link-to-page block (the page itself stays where it is).</summary>
    private async Task InsertLinkToPageAsync(string parentId, string sortKey, string? replaceId)
    {
        var pages = Ws.Blocks.GetPageTree().Where(p => p.Id != PageId)
            .Select(p => (p.Id, MentionText(IconOf(p.Icon, p.IsDatabase), p.Title.Length == 0 ? L.T("common.untitled") : p.Title))).ToList();
        if (pages.Count == 0) { _main.ShowError(L.T("link.noPages")); return; }
        var target = await _main.Dialogs.ChooseAsync(L.T("link.choose"), pages);
        if (target is null) return;
        InsertLinkToPage(parentId, sortKey, target, replaceId);
    }

    /// <summary>Inserts a link-to-page block pointing at <paramref name="targetPageId"/> (one undo step).</summary>
    public string? InsertLinkToPage(string parentId, string sortKey, string targetPageId, string? replaceId = null)
    {
        if (IsReadOnly) return null;
        var id = Ids.New();
        var ops = new List<Operation> { Ops.CreateBlock(BlockTypes.LinkToPage, parentId, sortKey, props: new JsonObject { ["page"] = targetPageId }, id: id) };
        if (replaceId is not null && Ws.Blocks.Get(replaceId) is not null) ops.Add(new RemoveBlock(replaceId));
        return Commit(ops, "Link to page") ? id : null;
    }

    /// <summary>Inserts a live mention of <paramref name="pageId"/> at <paramref name="caret"/> (pasting a skalda://page link).</summary>
    public bool InsertMention(BlockViewModel b, int caret, string pageId)
    {
        if (IsReadOnly || !b.IsText || PageInfo(pageId) is not { } info) return false;
        var span = new TextSpan(MentionText(info.Icon, info.Title), Mention: pageId);
        caret = Math.Clamp(caret, 0, b.Content.Length());
        var content = b.Content.Insert(caret, RichText.From(span, new TextSpan(" ")));
        b.SetContentFromModel(content);
        _pending[b.Id] = content;
        FlushPending();
        Focus(b.Id, caret + span.Text.Length + 1);
        return true;
    }

    /// <summary>
    /// A click on a page link (a mention or a link-to-page block): a plain click opens the page in this tab, Ctrl+click or a
    /// middle click opens it in a new tab.
    /// </summary>
    public void OpenPageLink(string pageId, bool newTab)
    {
        FlushPending();
        if (newTab) _main.OpenPage(pageId);
        else _main.NavigateCurrentTab(pageId);
    }

    /// <summary>The "+" handle: inserts an empty paragraph after the block, focuses it, and opens the slash menu on it.</summary>
    public void InsertBelowWithMenu(BlockViewModel b)
    {
        if (IsReadOnly) return;
        FlushPending();
        var stored = Ws.Blocks.Get(b.Id);
        if (stored?.ParentId is null) return;
        var id = Ids.New();
        if (!Commit([Ops.CreateBlock(BlockTypes.Paragraph, stored.ParentId, Ws.Blocks.KeyAfter(b.Id), RichText.Plain("/"), id: id)], "Insert block")) return;
        Focus(id, 1);
        if (Find(id) is { } vm)
        {
            Slash.Open(vm, 0, "/");
            FillPicker(Slash);
        }
    }

    /// <summary>Click below the last block / Enter in the title: focus the first (or a new) empty paragraph.</summary>
    public void FocusEnd()
    {
        if (IsReadOnly) return;
        var last = Blocks.LastOrDefault();
        if (last is { Type: BlockTypes.Paragraph, IsEmptyText: true }) { Focus(last.Id, 0); return; }
        var id = Ids.New();
        if (Commit([Ops.CreateBlock(BlockTypes.Paragraph, PageId, Ws.Blocks.KeyAtEnd(PageId), id: id)], "New block")) Focus(id, 0);
    }

    public void FocusStart()
    {
        var first = FlatVisible().FirstOrDefault(IsCaretTarget);
        if (first is null) FocusEnd(); else Focus(first.Id, 0);
    }

    // ================================================================== keys

    /// <summary>Enter (without Shift) in a text block.</summary>
    public void Enter(BlockViewModel b, int caret)
    {
        if (IsReadOnly) return;
        if (Slash.IsOpen || Mention.IsOpen) { AcceptPicker(); return; }
        var content = b.Content;

        if ((BlockCommands.ContinuesOnEnter(b.Type) || b.Type == BlockTypes.Toggle || b.Type == BlockTypes.Quote) && content.IsEmpty)
        {
            if (!Outdent(b, 0)) TurnInto(b, BlockTypes.Paragraph);
            return;
        }

        FlushPending();
        var (ops, focus) = Commands.Split(b.Id, content, caret, b.IsToggle && b.IsOpen);
        if (!Commit(ops, "New block")) return;
        Focus(focus, 0);
    }

    /// <summary>Backspace with the caret at position 0 and no selection. Returns false if nothing happened.</summary>
    public bool BackspaceAtStart(BlockViewModel b)
    {
        if (IsReadOnly || !IsCaretTarget(b)) return false;
        if (b.IsText && b.Type != BlockTypes.Paragraph) { TurnInto(b, BlockTypes.Paragraph); Focus(b.Id, 0); return true; }
        if (b.Parent is { } parent && parent.IsText && Outdent(b, 0)) return true;

        var flat = FlatVisible();
        var idx = flat.IndexOf(b);
        var prev = idx > 0 ? flat[idx - 1] : null;
        if (prev is null) return false;

        FlushPending();
        if (prev.IsText && b.IsText && !b.IsChildOfColumnStart(prev))
        {
            var (ops, caret) = Commands.Merge(b.Id, b.Content, prev.Id, prev.Content);
            if (Commit(ops, "Merge blocks")) Focus(prev.Id, caret);
            return true;
        }
        if (b.Content.IsEmpty && !b.HasChildren)
        {
            if (Commit([new DeleteBlock(b.Id)], "Delete block"))
            {
                var target = flat.Take(idx).LastOrDefault(IsCaretTarget);
                if (target is not null) Focus(target.Id, -1);
            }
            return true;
        }
        if (!prev.IsText && !prev.IsColumnList && !prev.IsColumn && !prev.IsTable && !prev.IsTableRow && !prev.IsSynced)
        {
            Commit([new DeleteBlock(prev.Id)], "Delete block");
            Focus(b.Id, 0);
            return true;
        }
        return false;
    }

    /// <summary>Delete with the caret at the end: pulls the next text block into this one.</summary>
    public bool DeleteAtEnd(BlockViewModel b)
    {
        if (IsReadOnly || !b.IsText) return false;
        var flat = FlatVisible();
        var idx = flat.IndexOf(b);
        var next = idx >= 0 && idx + 1 < flat.Count ? flat[idx + 1] : null;
        if (next is null || !next.IsText) return false;
        FlushPending();
        var (ops, caret) = Commands.Merge(next.Id, next.Content, b.Id, b.Content);
        if (Commit(ops, "Merge blocks")) Focus(b.Id, caret);
        return true;
    }

    public bool Indent(BlockViewModel b, int caret)
    {
        if (IsReadOnly) return false;
        FlushPending();
        var ids = _selected.Count > 0 ? OrderedSelection() : [b.Id];
        foreach (var id in ids)
        {
            var step = Commands.Indent(id);
            if (step is null) return false;
            if (!Commit(step, "Indent")) return false; // each step depends on the previous state
        }
        if (_selected.Count == 0) Focus(b.Id, caret);
        return true;
    }

    public bool Outdent(BlockViewModel b, int caret)
    {
        if (IsReadOnly) return false;
        FlushPending();
        var ids = _selected.Count > 0 ? OrderedSelection() : [b.Id];
        var moved = false;
        foreach (var id in Enumerable.Reverse(ids))
        {
            var step = Commands.Outdent(id);
            if (step is null) continue;
            moved |= Commit(step, "Outdent");
        }
        if (moved && _selected.Count == 0) Focus(b.Id, caret);
        return moved;
    }

    /// <summary>Arrow up/down out of a block: moves the caret to the neighbouring editable block.</summary>
    public bool MoveFocus(BlockViewModel b, int direction)
    {
        var flat = FlatVisible().Where(IsCaretTarget).ToList();
        var idx = flat.IndexOf(b);
        var target = idx < 0 ? null : direction < 0 ? (idx > 0 ? flat[idx - 1] : null) : (idx + 1 < flat.Count ? flat[idx + 1] : null);
        if (target is null) return false;
        FlushPending();
        Focus(target.Id, direction < 0 ? -1 : 0);
        return true;
    }

    /// <summary>Ctrl+Shift+Up/Down: moves the block among its siblings.</summary>
    public void MoveBlock(BlockViewModel b, int direction, int caret)
    {
        if (IsReadOnly) return;
        FlushPending();
        var ops = Commands.MoveByOne(b.Id, direction);
        if (ops is not null && Commit(ops, "Move block")) Focus(b.Id, caret);
    }

    // ================================================================== block menu

    public void TurnInto(BlockViewModel b, string type)
    {
        if (IsReadOnly) return;
        FlushPending();
        if (Ws.Blocks.Get(b.Id) is null) return;
        try
        {
            var (turn, id) = Commands.TurnInto(b.Id, type);
            if (BlockCommands.IsToggle(type)) _openToggles.Add(id);
            Commit(turn, "Turn into");
        }
        catch (InvalidOperationException ex) { _main.ShowError(ex.Message); }
    }

    public void SetColor(BlockViewModel b, string color) => SetProp(b, "color", color == "default" ? null : JsonValue.Create(color), "Color");
    public void ToggleChecked(BlockViewModel b) => SetProp(b, "checked", JsonValue.Create(!b.Checked), "Check");
    public void SetLanguage(BlockViewModel b, string language) => SetProp(b, "language", JsonValue.Create(language), "Code language");
    public void SetExpression(BlockViewModel b, string expression) => SetProp(b, "expression", JsonValue.Create(expression), "Equation");
    public void SetUrl(BlockViewModel b, string url) => SetProp(b, "url", JsonValue.Create(url.Trim()), "Bookmark");
    public void SetCaption(BlockViewModel b, string caption) => SetProp(b, "caption", JsonValue.Create(caption), "Caption");
    public void SetCalloutIcon(BlockViewModel b, string icon) => SetProp(b, "icon", JsonValue.Create(icon), "Callout icon");

    private void SetProp(BlockViewModel b, string key, JsonNode? value, string label)
    {
        if (IsReadOnly) return;
        var stored = Ws.Blocks.Get(b.Id);
        if (stored is null) return;
        var props = stored.Props;
        if (JsonNode.DeepEquals(props[key], value)) return;
        if (value is null) props.Remove(key); else props[key] = value;
        FlushPending();
        Commit([UpdateBlock.Props(b.Id, props)], label);
    }

    public void ToggleOpen(BlockViewModel b)
    {
        if (!_openToggles.Remove(b.Id)) _openToggles.Add(b.Id);
        b.IsOpen = _openToggles.Contains(b.Id);
        if (b.IsOpen && b.Children.Count == 0 && !IsReadOnly)
        {
            // an empty open toggle gets a first line to type in
            var id = Ids.New();
            FlushPending();
            if (Commit([Ops.CreateBlock(BlockTypes.Paragraph, b.Id, "V", id: id)], "Toggle content")) Focus(id, 0);
        }
    }

    public void Delete(BlockViewModel b)
    {
        if (IsReadOnly) return;
        var ids = _selected.Contains(b.Id) ? OrderedSelection() : [b.Id];
        var flat = FlatVisible();
        var before = flat.Take(Math.Max(0, flat.IndexOf(b))).LastOrDefault(x => IsCaretTarget(x) && !ids.Contains(x.Id));
        FlushPending();
        ClearSelection();
        if (Commit(Commands.Delete(ids), "Delete") && before is not null) Focus(before.Id, -1);
    }

    public void Duplicate(BlockViewModel b)
    {
        if (IsReadOnly) return;
        var ids = _selected.Contains(b.Id) ? OrderedSelection() : [b.Id];
        FlushPending();
        try
        {
            var (ops, newIds) = Commands.Duplicate(ids);
            if (Commit(ops, "Duplicate") && newIds.Count > 0 && Find(newIds[0]) is { } first && IsCaretTarget(first)) Focus(first.Id, -1);
        }
        catch (InvalidOperationException ex) { _main.ShowError(ex.Message); }
    }

    /// <summary>Drag-and-drop of a block (or the selection) onto another block.</summary>
    public bool MoveBlocks(string draggedId, string targetId, Placement placement)
    {
        if (IsReadOnly) return false;
        var ids = _selected.Contains(draggedId) ? OrderedSelection() : [draggedId];
        FlushPending();
        var ops = Commands.Move(ids, targetId, placement);
        return ops is not null && Commit(ops, "Move blocks");
    }

    public void OpenLinked(BlockViewModel b, bool newTab = false)
    {
        FlushPending();
        if (b.IsLinkToPage)
        {
            if (b.LinkTarget is { } target && PageInfo(target) is not null) OpenPageLink(target, newTab);
            return;
        }
        if (b.IsPageLink || b.Type == BlockTypes.Database) _main.OpenPage(b.Id);
        else if (b.Type == BlockTypes.LinkedView && Ws.Blocks.Get(b.Id)?.Props["database"]?.GetValue<string>() is { } db) _main.OpenPage(db);
    }

    /// <summary>Called when a block's text editor gets focus.</summary>
    public void BlockFocused(BlockViewModel b)
    {
        foreach (var x in AllBlocks()) x.IsFocused = ReferenceEquals(x, b);
        if (!_selected.Contains(b.Id)) ClearSelection();
        FocusedBlockChanged?.Invoke(this, b.Id);
    }

    /// <summary>Clears focused-block state when focus leaves every block editor on the page.</summary>
    public void ClearFocusIfUnfocused()
    {
        if (AllBlocks().Any(x => x.IsFocused)) return;
        FocusedBlockChanged?.Invoke(this, null);
    }

    /// <summary>The caret moved into another block (or null when focus left all blocks).</summary>
    public event EventHandler<string?>? FocusedBlockChanged;

    // ================================================================== tables

    public void SetCell(TableCellViewModel cell, string text)
    {
        var row = cell.Row;
        var stored = Ws.Blocks.Get(row.Id);
        if (stored is null || IsReadOnly) return;
        var cells = row.Cells.Select(c => c.Index == cell.Index ? text : c.Text).ToArray();
        cell.Text = text;
        var props = stored.Props;
        var newCells = new JsonArray(cells.Select(c => (JsonNode)JsonValue.Create(c)).ToArray());
        if (JsonNode.DeepEquals(props["cells"], newCells)) return;
        props["cells"] = newCells;
        FlushPending();
        Commit([UpdateBlock.Props(row.Id, props)], "Edit cell");
    }

    public void AddTableRow(BlockViewModel table)
    {
        if (IsReadOnly) return;
        FlushPending();
        Commit([Ops.CreateBlock(BlockTypes.TableRow, table.Id, Ws.Blocks.KeyAtEnd(table.Id),
            props: new JsonObject { ["cells"] = new JsonArray(Enumerable.Repeat(0, table.Columns).Select(_ => (JsonNode)JsonValue.Create("")).ToArray()) })], "Add row");
    }

    public void AddTableColumn(BlockViewModel table)
    {
        if (IsReadOnly) return;
        var stored = Ws.Blocks.Get(table.Id);
        if (stored is null) return;
        var props = stored.Props;
        props["columns"] = table.Columns + 1;
        FlushPending();
        Commit([UpdateBlock.Props(table.Id, props)], "Add column");
    }

    // ================================================================== assets

    public static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg"];

    /// <summary>Picks a file and attaches it to an image/file block.</summary>
    public async Task UploadAsset(BlockViewModel b)
    {
        if (IsReadOnly) return;
        var path = await _main.Dialogs.PickFileAsync(b.IsImage ? L.T("dialog.chooseImage") : L.T("dialog.chooseFile"), b.IsImage ? ImageExtensions : []);
        if (path is null) return;
        AttachFile(b, path);
    }

    /// <summary>Imports a file into the vault and points the block at it.</summary>
    public void AttachFile(BlockViewModel b, string path)
    {
        if (IsReadOnly) return;
        try
        {
            var asset = Ws.Assets.Import(path);
            var stored = Ws.Blocks.Get(b.Id);
            if (stored is null) return;
            var props = stored.Props;
            props["src"] = asset.Reference;
            props["name"] = asset.OriginalName;
            FlushPending();
            Commit([UpdateBlock.Props(b.Id, props)], "Attach file");
        }
        catch (IOException ex) { _main.ShowError(L.T("error.importFile", ex.Message)); }
        catch (UnauthorizedAccessException ex) { _main.ShowError(L.T("error.importFile", ex.Message)); }
    }

    /// <summary>Files dropped on a block: images become image blocks, others file blocks, inserted after it.</summary>
    public void DropFiles(BlockViewModel? after, IReadOnlyList<string> paths)
    {
        if (IsReadOnly) return;
        // Markdown notes and folders dropped from Explorer become pages (the Markdown import); other files are attached here
        var markdown = paths.Where(p => Directory.Exists(p) || Skalda.Core.Markdown.MarkdownImportService.IsMarkdownFile(p)).ToList();
        if (markdown.Count > 0)
        {
            _main.ImportMarkdown(markdown);
            paths = [.. paths.Except(markdown)];
        }
        if (paths.Count == 0) return;
        FlushPending();
        var parent = after is null ? PageId : Ws.Blocks.Get(after.Id)?.ParentId ?? PageId;
        var lo = after is null ? Ws.Blocks.GetChildren(PageId).LastOrDefault()?.SortKey : Ws.Blocks.Get(after.Id)!.SortKey;
        var hi = after is null ? null : Ws.Blocks.GetChildren(parent).Select(x => x.SortKey).Where(k => string.CompareOrdinal(k, lo) > 0).FirstOrDefault();
        var keys = FractionalIndex.Sequence(lo, hi, paths.Count);
        var ops = new List<Operation>();
        for (var i = 0; i < paths.Count; i++)
        {
            try
            {
                var asset = Ws.Assets.Import(paths[i]);
                var isImage = ImageExtensions.Contains(Path.GetExtension(paths[i]).ToLowerInvariant());
                ops.Add(Ops.CreateBlock(isImage ? BlockTypes.Image : BlockTypes.File, parent, keys[i],
                    props: new JsonObject { ["src"] = asset.Reference, ["name"] = asset.OriginalName }));
            }
            catch (IOException ex) { _main.ShowError(L.T("error.importNamed", Path.GetFileName(paths[i]), ex.Message)); }
        }
        Commit(ops, "Insert files");
    }

    // ================================================================== clipboard

    /// <summary>
    /// Paste plain text into a text block.
    /// </summary>
    public void Paste(BlockViewModel b, int caret, string text) => Paste(b, caret, text, html: null);

    /// <summary>
    /// Lossless paste into a text block supporting both Windows <c>CF_HTML</c> (Notion / browser rich structure)
    /// and <c>CF_UNICODETEXT</c> plain text / Markdown with automatic fallback and single-transaction Undo/Redo.
    /// </summary>
    public void Paste(BlockViewModel b, int caret, string? plainText, string? html)
    {
        if (IsReadOnly || (string.IsNullOrEmpty(plainText) && string.IsNullOrEmpty(html))) return;
        caret = Math.Clamp(caret, 0, b.Content.Length());

        // a copied page link (skalda://page/<id>) becomes a live mention of that page
        if (!string.IsNullOrWhiteSpace(plainText) && PageLinks.TryParse(plainText.Trim(), out var linkedPage) && InsertMention(b, caret, linkedPage))
            return;

        if (string.IsNullOrWhiteSpace(html) && !string.IsNullOrEmpty(plainText))
        {
            var normalized = plainText.Replace("\r\n", "\n").Replace('\r', '\n');
            if (!normalized.Contains('\n'))
            {
                var content = b.Content.InsertText(caret, normalized);
                b.SetContentFromModel(content);
                _pending[b.Id] = content;
                Focus(b.Id, caret + normalized.Length);
                return;
            }
        }

        var blocks = ClipboardPasteParser.Parse(html, plainText).ToList();
        if (blocks.Count == 0) return;

        // Single inline paragraph pasted into an existing text block: merge rich-text spans inline at caret
        if (blocks.Count == 1 && blocks[0].Type == BlockTypes.Paragraph && (blocks[0].Children is null or { Count: 0 }) && b.IsText && !b.Content.IsEmpty)
        {
            var leftInline = b.Content.Slice(0, caret);
            var rightInline = b.Content.Slice(caret, b.Content.Length());
            var merged = RichText.From(leftInline.Spans.Concat(blocks[0].Content.Spans).Concat(rightInline.Spans));
            b.SetContentFromModel(merged);
            _pending[b.Id] = merged;
            Focus(b.Id, caret + blocks[0].Content.Length());
            return;
        }

        var stored = Ws.Blocks.Get(b.Id);
        if (stored?.ParentId is null) return;
        FlushPending();

        var left = b.Content.Slice(0, caret);
        var right = b.Content.Slice(caret, b.Content.Length());
        var ops = new List<Operation>();
        if (!right.IsEmpty) blocks.Add(new NewBlock(BlockTypes.Paragraph, right));
        var replace = left.IsEmpty && b.Type == BlockTypes.Paragraph;
        ops.Add(new UpdateBlock(b.Id, left));
        var (insert, newIds) = Commands.InsertAfter(stored.ParentId, b.Id, blocks);
        ops.AddRange(insert);
        if (replace) ops.Add(new RemoveBlock(b.Id));
        if (Commit(ops, "Paste") && newIds.Count > 0 && Find(newIds[^1]) is { } last && IsCaretTarget(last)) Focus(last.Id, -1);
    }

    /// <summary>Markdown of the selected blocks (for copy / cut).</summary>
    public string CopySelection()
    {
        FlushPending();
        var ids = OrderedSelection().ToHashSet();
        var list = new List<(Block, int, string?)>();
        void Walk(IEnumerable<BlockViewModel> blocks, int depth, bool include)
        {
            foreach (var vm in blocks)
            {
                var inc = include || ids.Contains(vm.Id);
                if (inc && Ws.Blocks.Get(vm.Id) is { } blk)
                    list.Add((blk, depth, blk.IsPageLike ? Ws.Blocks.GetTitle(blk.Id) : null));
                Walk(vm.Children, inc ? depth + 1 : depth, inc);
            }
        }
        Walk(Blocks, 0, false);
        return PlainTextBlocks.ToMarkdown(list);
    }

    public string CutSelection()
    {
        var md = CopySelection();
        if (_selected.Count > 0 && Find(OrderedSelection()[0]) is { } first) Delete(first);
        return md;
    }

    // ================================================================== selection

    /// <summary>Block selection (Esc in a block, Shift+click on handles, Ctrl+A).</summary>
    public void Select(BlockViewModel b, bool extend = false)
    {
        FlushPending();
        ClosePickers();
        if (!extend || _selectionAnchor is null)
        {
            ClearSelection();
            _selectionAnchor = b.Id;
            _selected.Add(b.Id);
        }
        else
        {
            var flat = FlatVisible();
            var a = flat.FindIndex(x => x.Id == _selectionAnchor);
            var z = flat.IndexOf(b);
            if (a < 0 || z < 0) return;
            _selected.Clear();
            for (var i = Math.Min(a, z); i <= Math.Max(a, z); i++) _selected.Add(flat[i].Id);
        }
        SyncSelection();
    }

    /// <summary>Shift+Up/Down with a block selection.</summary>
    public void ExtendSelection(int direction)
    {
        if (_selected.Count == 0) return;
        var flat = FlatVisible();
        var indices = _selected.Select(id => flat.FindIndex(x => x.Id == id)).Where(i => i >= 0).ToList();
        var anchor = flat.FindIndex(x => x.Id == _selectionAnchor);
        var edge = direction < 0 ? indices.Min() : indices.Max();
        if (anchor >= 0 && ((direction < 0 && indices.Max() > anchor) || (direction > 0 && indices.Min() < anchor)))
            edge = direction < 0 ? indices.Max() : indices.Min(); // shrink from the far side
        var next = Math.Clamp(edge + direction, 0, flat.Count - 1);
        Select(flat[next], extend: true);
    }

    public void SelectAll()
    {
        FlushPending();
        _selected.Clear();
        foreach (var b in Blocks) _selected.Add(b.Id);
        _selectionAnchor = Blocks.FirstOrDefault()?.Id;
        SyncSelection();
    }

    public void ClearSelection()
    {
        if (_selected.Count == 0) return;
        _selected.Clear();
        _selectionAnchor = null;
        SyncSelection();
    }

    private void SyncSelection()
    {
        foreach (var b in AllBlocks()) b.IsSelected = _selected.Contains(b.Id);
    }

    private List<string> OrderedSelection() => FlatVisible().Where(b => _selected.Contains(b.Id)).Select(b => b.Id).ToList();
}

/// <summary>One set of editor event handlers per realized block, independent of the current data context.</summary>
public sealed class BlockEditorSubscriptions(
    System.ComponentModel.PropertyChangedEventHandler mainChanged, EventHandler appearanceChanged,
    EventHandler commentsReloaded, System.ComponentModel.PropertyChangedEventHandler slashChanged)
{
    private PageEditorViewModel? _editor;

    public void Bind(PageEditorViewModel? editor)
    {
        if (ReferenceEquals(editor, _editor)) return;
        if (_editor is { } old)
        {
            old.Main.PropertyChanged -= mainChanged;
            old.Main.AppearanceChanged -= appearanceChanged;
            old.Comments.Reloaded -= commentsReloaded;
            old.Slash.PropertyChanged -= slashChanged;
        }
        _editor = editor;
        if (editor is null) return;
        editor.Main.PropertyChanged += mainChanged;
        editor.Main.AppearanceChanged += appearanceChanged;
        editor.Comments.Reloaded += commentsReloaded;
        editor.Slash.PropertyChanged += slashChanged;
    }
}

internal static class BlockViewModelExtensions
{
    /// <summary>True when <paramref name="b"/> is the first block of a column and <paramref name="prev"/> lies outside it.</summary>
    public static bool IsChildOfColumnStart(this BlockViewModel b, BlockViewModel prev) =>
        b.Parent is { IsColumn: true } col && col.Children.FirstOrDefault() == b && prev.Parent != col;
}

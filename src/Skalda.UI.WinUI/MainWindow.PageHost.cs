using System.Collections.Specialized;
using Skalda.UI.WinUI.Views;
using Skalda.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI;

/// <summary>
/// LRU pool of <see cref="PageView"/> instances hosted inside <see cref="PageHost"/> so switching
/// between open tabs toggles visibility in 1 frame instead of tearing down and rebuilding the
/// entire visual tree on every click.
/// </summary>
public sealed partial class MainWindow
{
    private const int MaxPooledPageViews = 12;
    private readonly Dictionary<PageTabViewModel, LinkedListNode<(PageTabViewModel Tab, PageView View)>> _pageViewPool = [];
    private readonly LinkedList<(PageTabViewModel Tab, PageView View)> _pageViewLru = new();
    private PageView? _activePageView;
    private bool _pageHostHooked;

    private void InitPageHost()
    {
        if (_pageHostHooked) return;
        _pageHostHooked = true;
        ViewModel.Tabs.CollectionChanged += Tabs_CollectionChangedForPool;
        PageHost.Loaded += (_, _) => ClipPageHost(new Windows.Foundation.Size(PageHost.ActualWidth, PageHost.ActualHeight));
        PageHost.SizeChanged += (_, e) => ClipPageHost(e.NewSize);
        EmptyPageSurface.Loaded += (_, _) => ClipRoundedElement(EmptyPageSurface, new Windows.Foundation.Size(EmptyPageSurface.ActualWidth, EmptyPageSurface.ActualHeight), new CornerRadius(WorkAreaRadius));
        EmptyPageSurface.SizeChanged += (_, e) => ClipRoundedElement(EmptyPageSurface, e.NewSize, new CornerRadius(WorkAreaRadius));
        SyncPageHost();
    }

    private void ClipPageHost(Windows.Foundation.Size size)
    {
        var corners = EffectiveSheetCorners();
        ClipRoundedElement(PageHost, size, corners);
        foreach (var pv in Descendants(PageHost).OfType<PageView>())
            pv.SyncOuterCorners(corners);
    }

    internal static void ClipRoundedElement(UIElement element, Windows.Foundation.Size size, CornerRadius corners)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        try
        {
            element.Clip = null;
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(element);
            var c = visual.Compositor;
            System.Numerics.Vector2 R(double v) => v > 0 ? new System.Numerics.Vector2((float)v) : System.Numerics.Vector2.Zero;
            visual.Clip = c.CreateRectangleClip(0, 0, (float)size.Width, (float)size.Height,
                R(corners.TopLeft), R(corners.TopRight), R(corners.BottomRight), R(corners.BottomLeft));
        }
        catch (Exception)
        {
            element.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, size.Width, size.Height) };
        }
    }

    private void Tabs_CollectionChangedForPool(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            var alive = new HashSet<PageTabViewModel>(ViewModel.Tabs);
            foreach (var tab in _pageViewPool.Keys.Where(t => !alive.Contains(t)).ToList())
                EvictPageView(tab);
            return;
        }
        if (e.OldItems is not null)
        {
            // WinUI TabView drag-reorder raises RemoveAt followed immediately by Insert on the same UI tick.
            // Defer eviction to the next dispatcher tick so a reordered tab keeps its pooled PageView intact.
            var candidates = e.OldItems.OfType<PageTabViewModel>().ToList();
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_windowClosed) return;
                var reordered = false;
                foreach (var oldTab in candidates)
                {
                    if (!ViewModel.Tabs.Contains(oldTab))
                        EvictPageView(oldTab);
                    else
                        reordered = true;
                }
                if (reordered)
                {
                    SyncPageHost();
                    QueueTabGeometry();
                    ViewModel.RequestSessionSave();
                }
            });
        }
    }

    private void SyncPageHost()
    {
        var selected = ViewModel.SelectedTab;
        if (selected is null)
        {
            if (_activePageView is not null)
            {
                _activePageView.DismissPopups();
                _activePageView.Visibility = Visibility.Collapsed;
                _activePageView.IsHitTestVisible = false;
                _activePageView = null;
            }
            return;
        }

        if (_pageViewPool.TryGetValue(selected, out var node))
        {
            _pageViewLru.Remove(node);
            _pageViewLru.AddFirst(node);
            var target = node.Value.View;
            if (!ReferenceEquals(_activePageView, target))
            {
                var hadPrevious = _activePageView is not null;
                if (_activePageView is not null)
                {
                    _activePageView.DismissPopups();
                    _activePageView.Visibility = Visibility.Collapsed;
                    _activePageView.IsHitTestVisible = false;
                }
                target.Visibility = Visibility.Visible;
                target.IsHitTestVisible = true;
                _activePageView = target;
                target.SyncOuterCorners(EffectiveSheetCorners());
                if (hadPrevious && _startupTabsSettled)
                    Helpers.Motion.ContentSwitch(target);
            }
            return;
        }

        if (_activePageView is not null)
        {
            _activePageView.DismissPopups();
            _activePageView.Visibility = Visibility.Collapsed;
            _activePageView.IsHitTestVisible = false;
        }

        PageView view;
        if (_pageViewPool.Count >= MaxPooledPageViews && _pageViewLru.Last is { } oldest && !ReferenceEquals(oldest.Value.Tab, selected))
        {
            _pageViewLru.RemoveLast();
            _pageViewPool.Remove(oldest.Value.Tab);
            view = oldest.Value.View;
            view.Tab = selected;
            view.Visibility = Visibility.Visible;
            view.IsHitTestVisible = true;
        }
        else
        {
            view = new PageView { Tab = selected };
            PageHost.Children.Add(view);
        }

        var entry = _pageViewLru.AddFirst((selected, view));
        _pageViewPool[selected] = entry;
        _activePageView = view;
        view.SyncOuterCorners(EffectiveSheetCorners());
    }

    private void EvictPageView(PageTabViewModel tab)
    {
        _coverPages.Remove(tab);
        if (!_pageViewPool.Remove(tab, out var node)) return;
        _pageViewLru.Remove(node);
        var view = node.Value.View;
        if (ReferenceEquals(_activePageView, view)) _activePageView = null;
        PageHost.Children.Remove(view);
        view.Tab = null;
    }

    private void DisposePageHost()
    {
        ViewModel.Tabs.CollectionChanged -= Tabs_CollectionChangedForPool;
        _coverPages.Clear();
        foreach (var node in _pageViewLru)
            node.View.Tab = null;
        _pageViewLru.Clear();
        _pageViewPool.Clear();
        PageHost.Children.Clear();
        _activePageView = null;
    }
}

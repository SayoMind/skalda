using Skalda.Core.Theming;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// Attached behavior powering Skalda's minimalist Fluent 2 overlay scrollbar across all vertical and horizontal
/// ScrollViewers (page editor, sidebar tree/favorites, settings, search, trash, pickers, panels, databases).
/// <para>
/// Rests completely hidden (<c>Opacity = 0</c>) consuming zero layout width. Appears instantaneously when the
/// pointer enters the right-edge (or bottom-edge) proximity band without show/hide hover timers, expands from
/// 4 DIP to 6 DIP on direct thumb hover/drag, and softly fades out after wheel scrolling completes when the
/// pointer is outside the edge zone. Colors adapt algorithmically to background luminance via
/// <see cref="AdaptiveContrastEngine"/>.
/// </para>
/// </summary>
public static class OverlayScrollBar
{
    public const double EdgeZoneDip = 28.0;
    public const double RestThicknessDip = 4.0;
    public const double HoverThicknessDip = 6.0;
    private const int ScrollSettleFadeDelayMs = 550;

    public static readonly DependencyProperty AttachProperty = DependencyProperty.RegisterAttached(
        "Attach", typeof(bool), typeof(OverlayScrollBar), new PropertyMetadata(false, OnAttachChanged));

    public static bool GetAttach(DependencyObject obj) => (bool)obj.GetValue(AttachProperty);
    public static void SetAttach(DependencyObject obj, bool value) => obj.SetValue(AttachProperty, value);

    private static void OnAttachChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement root || e.NewValue is not true) return;
        new Controller(root);
    }

    private sealed class Controller
    {
        private readonly FrameworkElement _root;
        private ScrollBar? _bar;
        private ScrollViewer? _scroller;
        private Grid? _verticalRoot, _horizontalRoot;
        private Thumb? _verticalThumb, _horizontalThumb;
        private Border? _verticalPill, _horizontalPill;
        private DispatcherQueueTimer? _wheelFadeTimer;

        private bool _pointerInEdgeZone;
        private bool _thumbHovered;
        private bool _dragging;
        private bool _scrollingActive;
        private bool _visible;
        private long _OrientationCallback;
        private long _MaximumCallback;
        private long _ViewportCallback;

        public Controller(FrameworkElement root)
        {
            _root = root;
            _onScrollerPointer = (_, e) => HandleScrollerPointer(e);
            _onScrollerExit = (_, e) => HandleScrollerExit(e);
            _onScrollerCancel = (_, _) => { _pointerInEdgeZone = false; UpdateState(); };
            _root.Loaded += OnLoaded;
            _root.Unloaded += OnUnloaded;
            _root.ActualThemeChanged += (_, _) => UpdatePillAppearance();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_bar is not null) return;
            _bar = FindAncestor<ScrollBar>(_root);
            _scroller = _bar is not null ? FindAncestor<ScrollViewer>(_bar) : null;
            if (_bar is null) return;

            _verticalRoot = _root.FindName("VerticalRoot") as Grid;
            _horizontalRoot = _root.FindName("HorizontalRoot") as Grid;
            _verticalThumb = _root.FindName("VerticalThumb") as Thumb;
            _horizontalThumb = _root.FindName("HorizontalThumb") as Thumb;
            _verticalPill = _root.FindName("VerticalPill") as Border;
            _horizontalPill = _root.FindName("HorizontalPill") as Border;

            _OrientationCallback = _bar.RegisterPropertyChangedCallback(ScrollBar.OrientationProperty, (_, _) => SyncOrientation());
            _MaximumCallback = _bar.RegisterPropertyChangedCallback(RangeBase.MaximumProperty, (_, _) => UpdateState());
            _ViewportCallback = _bar.RegisterPropertyChangedCallback(ScrollBar.ViewportSizeProperty, (_, _) => UpdateState());

            HookThumb(_verticalThumb);
            HookThumb(_horizontalThumb);

            if (_scroller is not null)
            {
                _scroller.ViewChanged += Scroller_ViewChanged;
                _scroller.SizeChanged += Scroller_SizeChanged;
                _scroller.AddHandler(UIElement.PointerEnteredEvent, _onScrollerPointer, handledEventsToo: true);
                _scroller.AddHandler(UIElement.PointerMovedEvent, _onScrollerPointer, handledEventsToo: true);
                _scroller.AddHandler(UIElement.PointerExitedEvent, _onScrollerExit, handledEventsToo: true);
                _scroller.AddHandler(UIElement.PointerCanceledEvent, _onScrollerCancel, handledEventsToo: true);
            }

            SyncOrientation();
            UpdateState();
            UpdatePillAppearance();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_wheelFadeTimer is { } timer)
            {
                timer.Stop();
                timer.Tick -= WheelFadeTick;
                _wheelFadeTimer = null;
            }
            _scrollingActive = false;
            UnhookThumb(_verticalThumb);
            UnhookThumb(_horizontalThumb);
            if (_bar is not null)
            {
                if (_OrientationCallback != 0) _bar.UnregisterPropertyChangedCallback(ScrollBar.OrientationProperty, _OrientationCallback);
                if (_MaximumCallback != 0) _bar.UnregisterPropertyChangedCallback(RangeBase.MaximumProperty, _MaximumCallback);
                if (_ViewportCallback != 0) _bar.UnregisterPropertyChangedCallback(ScrollBar.ViewportSizeProperty, _ViewportCallback);
                _OrientationCallback = _MaximumCallback = _ViewportCallback = 0;
            }
            if (_scroller is not null)
            {
                _scroller.ViewChanged -= Scroller_ViewChanged;
                _scroller.SizeChanged -= Scroller_SizeChanged;
                _scroller.RemoveHandler(UIElement.PointerEnteredEvent, _onScrollerPointer);
                _scroller.RemoveHandler(UIElement.PointerMovedEvent, _onScrollerPointer);
                _scroller.RemoveHandler(UIElement.PointerExitedEvent, _onScrollerExit);
                _scroller.RemoveHandler(UIElement.PointerCanceledEvent, _onScrollerCancel);
            }
            _verticalThumb = null;
            _horizontalThumb = null;
            _bar = null;
            _scroller = null;
        }

        private readonly PointerEventHandler _onScrollerPointer;
        private readonly PointerEventHandler _onScrollerExit;
        private readonly PointerEventHandler _onScrollerCancel;

        private bool IsScrollable =>
            _bar is not null && _bar.Maximum > _bar.Minimum + 0.5 && _bar.IsEnabled && _bar.Visibility == Visibility.Visible;

        private void HookThumb(Thumb? thumb)
        {
            if (thumb is null) return;
            UnhookThumb(thumb);
            thumb.PointerEntered += Thumb_PointerEntered;
            thumb.PointerExited += Thumb_PointerExited;
            thumb.PointerCanceled += Thumb_PointerCanceled;
            thumb.DragStarted += Thumb_DragStarted;
            thumb.DragCompleted += Thumb_DragCompleted;
        }

        private void UnhookThumb(Thumb? thumb)
        {
            if (thumb is null) return;
            thumb.PointerEntered -= Thumb_PointerEntered;
            thumb.PointerExited -= Thumb_PointerExited;
            thumb.PointerCanceled -= Thumb_PointerCanceled;
            thumb.DragStarted -= Thumb_DragStarted;
            thumb.DragCompleted -= Thumb_DragCompleted;
        }

        private void Thumb_PointerEntered(object sender, PointerRoutedEventArgs e) { _thumbHovered = true; UpdatePillAppearance(); UpdateState(); }
        private void Thumb_PointerExited(object sender, PointerRoutedEventArgs e) { _thumbHovered = false; UpdatePillAppearance(); UpdateState(); }
        private void Thumb_PointerCanceled(object sender, PointerRoutedEventArgs e) { _thumbHovered = false; UpdatePillAppearance(); UpdateState(); }
        private void Thumb_DragStarted(object sender, DragStartedEventArgs e) { _dragging = true; UpdatePillAppearance(); UpdateState(); }
        private void Thumb_DragCompleted(object sender, DragCompletedEventArgs e) { _dragging = false; UpdatePillAppearance(); UpdateState(); }

        private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateState();

        private void Scroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
        {
            if (!IsScrollable) return;
            _scrollingActive = true;
            UpdateState();
            RestartWheelFadeTimer();
        }

        private void HandleScrollerPointer(PointerRoutedEventArgs e)
        {
            if (_scroller is null || _bar is null) return;
            var pt = e.GetCurrentPoint(_scroller).Position;
            var inBounds = pt.X >= 0 && pt.Y >= 0 && pt.X <= _scroller.ActualWidth && pt.Y <= _scroller.ActualHeight;
            var near = inBounds && (_bar.Orientation == Orientation.Vertical
                ? _scroller.ActualWidth > 0 && pt.X >= _scroller.ActualWidth - EdgeZoneDip
                : _scroller.ActualHeight > 0 && pt.Y >= _scroller.ActualHeight - EdgeZoneDip);
            if (_pointerInEdgeZone == near) return;
            _pointerInEdgeZone = near;
            if (near) _wheelFadeTimer?.Stop();
            UpdateState();
        }

        private void HandleScrollerExit(PointerRoutedEventArgs e)
        {
            if (_scroller is null) return;
            var pt = e.GetCurrentPoint(_scroller).Position;
            if (pt.X >= 0 && pt.Y >= 0 && pt.X < _scroller.ActualWidth && pt.Y < _scroller.ActualHeight) return;
            _pointerInEdgeZone = false;
            UpdateState();
        }

        private void RestartWheelFadeTimer()
        {
            _wheelFadeTimer ??= BuildFadeTimer();
            if (_wheelFadeTimer is null) return;
            _wheelFadeTimer.Stop();
            _wheelFadeTimer.Start();
        }

        private DispatcherQueueTimer? BuildFadeTimer()
        {
            if (_root.DispatcherQueue is not { } dq) return null;
            var t = dq.CreateTimer();
            t.Interval = TimeSpan.FromMilliseconds(ScrollSettleFadeDelayMs);
            t.IsRepeating = false;
            t.Tick += WheelFadeTick;
            return t;
        }

        private void WheelFadeTick(DispatcherQueueTimer sender, object args)
        {
            _scrollingActive = false;
            UpdateState();
        }

        private void SyncOrientation()
        {
            if (_bar is null) return;
            var vertical = _bar.Orientation == Orientation.Vertical;
            if (_verticalRoot is not null) _verticalRoot.Visibility = vertical ? Visibility.Visible : Visibility.Collapsed;
            if (_horizontalRoot is not null) _horizontalRoot.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateState()
        {
            var canScroll = IsScrollable;
            var show = canScroll && (_pointerInEdgeZone || _thumbHovered || _dragging || _scrollingActive);
            var target = show ? 1.0 : 0.0;
            if (_verticalRoot is not null) _verticalRoot.Opacity = target;
            if (_horizontalRoot is not null) _horizontalRoot.Opacity = target;
            if (_visible == show) return;
            _visible = show;
            UpdatePillAppearance();
        }

        private void UpdatePillAppearance()
        {
            var thick = _thumbHovered || _dragging ? HoverThicknessDip : RestThicknessDip;
            if (_verticalPill is not null)
            {
                _verticalPill.Width = thick;
                _verticalPill.Background = ResolveThumbBrush();
            }
            if (_horizontalPill is not null)
            {
                _horizontalPill.Height = thick;
                _horizontalPill.Background = ResolveThumbBrush();
            }
        }

        private Brush ResolveThumbBrush()
        {
            var surface = ResolveSurfaceRgb();
            var (rgb, alpha) = AdaptiveContrastEngine.ComputeScrollbarThumb(surface, _thumbHovered, _dragging);
            return new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), rgb.R, rgb.G, rgb.B));
        }

        private Rgb ResolveSurfaceRgb()
        {
            for (DependencyObject? p = _root; p is not null; p = VisualTreeHelper.GetParent(p))
            {
                switch (p)
                {
                    case Views.PageView pv when pv.Tab?.Palette is { } pp:
                        return pp.Background;
                    case Panel panel when panel.Background is SolidColorBrush { Color.A: > 200 } scb:
                        return new Rgb(scb.Color.R, scb.Color.G, scb.Color.B);
                    case Border border when border.Background is SolidColorBrush { Color.A: > 200 } bscb:
                        return new Rgb(bscb.Color.R, bscb.Color.G, bscb.Color.B);
                }
            }
            var dark = ThemeResolver.IsEffectiveDark(_root);
            return dark ? new Rgb(0x1E, 0x1E, 0x1E) : new Rgb(0xFF, 0xFF, 0xFF);
        }

        private static T? FindAncestor<T>(DependencyObject node) where T : DependencyObject
        {
            for (var p = VisualTreeHelper.GetParent(node); p is not null; p = VisualTreeHelper.GetParent(p))
                if (p is T match) return match;
            return null;
        }
    }
}

using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Skalda.UI.WinUI.Helpers;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Windows 11 Settings-style horizontal card (<see cref="CardGrid"/>):
/// left 16×16 outline <see cref="PathIcon"/> + localized title and secondary description,
/// right vertically-centered control (<see cref="ActionContent"/>), and optional full-width <see cref="BottomContent"/>.
/// Automatically participates in <see cref="SettingsView.RefreshTheme"/> for Light, Dark, and Zen palettes.
/// </summary>
[ContentProperty(Name = nameof(ActionContent))]
public sealed partial class SettingsCard : CardGrid
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(string), typeof(SettingsCard), new PropertyMetadata(null, (d, _) => ((SettingsCard)d).SyncIcon()));

    public static readonly DependencyProperty TitleKeyProperty = DependencyProperty.Register(
        nameof(TitleKey), typeof(string), typeof(SettingsCard), new PropertyMetadata(null, (d, _) => ((SettingsCard)d).SyncTextKeys()));

    public static readonly DependencyProperty DescriptionKeyProperty = DependencyProperty.Register(
        nameof(DescriptionKey), typeof(string), typeof(SettingsCard), new PropertyMetadata(null, (d, _) => ((SettingsCard)d).SyncTextKeys()));

    public static readonly DependencyProperty CustomTitleProperty = DependencyProperty.Register(
        nameof(CustomTitle), typeof(string), typeof(SettingsCard), new PropertyMetadata(null, (d, _) => ((SettingsCard)d).SyncCustomText()));

    public static readonly DependencyProperty CustomDescriptionProperty = DependencyProperty.Register(
        nameof(CustomDescription), typeof(string), typeof(SettingsCard), new PropertyMetadata(null, (d, _) => ((SettingsCard)d).SyncCustomText()));

    public static readonly DependencyProperty DescriptionAutomationIdProperty = DependencyProperty.Register(
        nameof(DescriptionAutomationId), typeof(string), typeof(SettingsCard), new PropertyMetadata(null, (d, _) => ((SettingsCard)d).SyncDescriptionAutomationId()));

    public static readonly DependencyProperty ActionContentProperty = DependencyProperty.Register(
        nameof(ActionContent), typeof(object), typeof(SettingsCard), new PropertyMetadata(null, (d, _) => ((SettingsCard)d).SyncAction()));

    public static readonly DependencyProperty BottomContentProperty = DependencyProperty.Register(
        nameof(BottomContent), typeof(object), typeof(SettingsCard), new PropertyMetadata(null, (d, _) => ((SettingsCard)d).SyncBottom()));

    private readonly Border _iconBox;
    private readonly PathIcon _icon;
    private readonly TextBlock _titleBlock;
    private readonly TextBlock _descBlock;
    private readonly ContentPresenter _actionHost;
    private readonly Border _bottomSeparator;
    private readonly ContentPresenter _bottomHost;

    public SettingsCard()
    {
        MinHeight = 62;
        Padding = new Thickness(16, 12, 16, 12);
        CornerRadius = new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius);
        BorderThickness = new Thickness(1);
        BackgroundSizing = BackgroundSizing.InnerBorderEdge;
        Loaded += (_, _) => { SyncOwnTheme(); SurfaceDepth.Raise(this, 5); };
        ActualThemeChanged += (_, _) => SyncOwnTheme();

        HorizontalAlignment = HorizontalAlignment.Stretch;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        SyncOwnTheme();

        var topGrid = new Grid { ColumnSpacing = 12, MinHeight = 36, VerticalAlignment = VerticalAlignment.Center };
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _icon = new PathIcon { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _iconBox = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _icon,
            Visibility = Visibility.Collapsed,
        };
        topGrid.Children.Add(_iconBox);

        var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        _titleBlock = new TextBlock
        {
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        _descBlock = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeResolver.Brush("TextFillColorSecondaryBrush", ThemeResolver.IsDark),
            Visibility = Visibility.Collapsed,
        };
        textStack.Children.Add(_titleBlock);
        textStack.Children.Add(_descBlock);
        SetColumn(textStack, 1);
        topGrid.Children.Add(textStack);

        _actionHost = new ContentPresenter
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = Visibility.Collapsed,
        };
        SetColumn(_actionHost, 2);
        topGrid.Children.Add(_actionHost);
        topGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        topGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // Keep a useful reading width when the category pane is narrow.
        topGrid.SizeChanged += (_, e) =>
        {
            var stacked = e.NewSize.Width < 520;
            if (GetRow(_actionHost) == (stacked ? 1 : 0)) return;
            SetRow(_actionHost, stacked ? 1 : 0);
            SetColumn(_actionHost, stacked ? 0 : 2);
            SetColumnSpan(_actionHost, stacked ? 3 : 1);
            SetColumnSpan(textStack, stacked ? 2 : 1);
            _actionHost.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            _actionHost.Margin = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(0);
        };

        Children.Add(topGrid);

        _bottomSeparator = new Border
        {
            Height = 1,
            Margin = new Thickness(0, 12, 0, 12),
            Background = ThemeResolver.Brush("DividerStrokeColorDefaultBrush", ThemeResolver.IsDark),
            Visibility = Visibility.Collapsed,
        };
        SetRow(_bottomSeparator, 1);
        Children.Add(_bottomSeparator);

        _bottomHost = new ContentPresenter
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Visibility = Visibility.Collapsed,
        };
        SetRow(_bottomHost, 2);
        Children.Add(_bottomHost);
    }

    public string? Icon
    {
        get => (string?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string? TitleKey
    {
        get => (string?)GetValue(TitleKeyProperty);
        set => SetValue(TitleKeyProperty, value);
    }

    public string? DescriptionKey
    {
        get => (string?)GetValue(DescriptionKeyProperty);
        set => SetValue(DescriptionKeyProperty, value);
    }

    public string? CustomTitle
    {
        get => (string?)GetValue(CustomTitleProperty);
        set => SetValue(CustomTitleProperty, value);
    }

    public string? CustomDescription
    {
        get => (string?)GetValue(CustomDescriptionProperty);
        set => SetValue(CustomDescriptionProperty, value);
    }

    public string? DescriptionAutomationId
    {
        get => (string?)GetValue(DescriptionAutomationIdProperty);
        set => SetValue(DescriptionAutomationIdProperty, value);
    }

    public object? ActionContent
    {
        get => GetValue(ActionContentProperty);
        set => SetValue(ActionContentProperty, value);
    }

    public object? BottomContent
    {
        get => GetValue(BottomContentProperty);
        set => SetValue(BottomContentProperty, value);
    }

    internal TextBlock TitleElement => _titleBlock;
    internal TextBlock DescriptionElement => _descBlock;
    internal PathIcon IconElement => _icon;
    internal Border SeparatorElement => _bottomSeparator;
    internal bool HasCustomSurface { get; set; }

    private void SyncOwnTheme()
    {
        if (HasCustomSurface) return;
        var dark = ThemeResolver.IsEffectiveDark(this);
        Background = ThemeResolver.Brush("CardBackgroundFillColorDefaultBrush", dark);
        BorderBrush = ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
        if (_titleBlock is not null) _titleBlock.Foreground = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        if (_descBlock is not null) _descBlock.Foreground = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        if (_icon is not null) _icon.Foreground = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        if (_bottomSeparator is not null) _bottomSeparator.Background = ThemeResolver.Brush("DividerStrokeColorDefaultBrush", dark);
    }

    private void SyncIcon()
    {
        if (string.IsNullOrWhiteSpace(Icon))
        {
            _iconBox.Visibility = Visibility.Collapsed;
            return;
        }
        _icon.Data = Icons.Geometry(Icon);
        _iconBox.Visibility = Visibility.Visible;
    }

    private void SyncTextKeys()
    {
        if (!string.IsNullOrWhiteSpace(TitleKey))
            Loc.SetText(_titleBlock, TitleKey);
        if (!string.IsNullOrWhiteSpace(DescriptionKey))
        {
            Loc.SetText(_descBlock, DescriptionKey);
            _descBlock.Visibility = Visibility.Visible;
        }
        else if (string.IsNullOrWhiteSpace(CustomDescription))
        {
            _descBlock.Visibility = Visibility.Collapsed;
        }
    }

    private void SyncCustomText()
    {
        if (string.IsNullOrWhiteSpace(TitleKey) && CustomTitle is not null)
            _titleBlock.Text = CustomTitle;
        if (string.IsNullOrWhiteSpace(DescriptionKey))
        {
            _descBlock.Text = CustomDescription ?? "";
            _descBlock.Visibility = string.IsNullOrWhiteSpace(CustomDescription) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void SyncDescriptionAutomationId()
    {
        if (!string.IsNullOrWhiteSpace(DescriptionAutomationId))
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_descBlock, DescriptionAutomationId);
    }

    private void SyncAction()
    {
        _actionHost.Content = ActionContent;
        _actionHost.Visibility = ActionContent is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SyncBottom()
    {
        _bottomHost.Content = BottomContent;
        var has = BottomContent is not null;
        _bottomSeparator.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        _bottomHost.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
    }
}

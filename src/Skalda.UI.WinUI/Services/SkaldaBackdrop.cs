using Skalda.ViewModels;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// The window material: Mica, Mica Alt or Acrylic through the Windows App SDK system backdrop controllers, with live
/// tint and luminosity. <see cref="IsSupported"/> must be checked first; an unsupported material is replaced by a solid color
/// by the caller (<c>MainWindow.ApplyBackdrop</c>).
/// </summary>
internal sealed class SkaldaBackdrop : SystemBackdrop
{
    private MicaController? _mica;
    private DesktopAcrylicController? _acrylic;
    private SystemBackdropConfiguration? _config;
    private ICompositionSupportsSystemBackdrop? _target;

    public SkaldaBackdrop(string kind) => Kind = kind;

    public string Kind { get; }
    private double _tint = 0.5, _luminosity = 0.8;
    private Color _tintColor = Color.FromArgb(255, 32, 32, 32), _fallback = Color.FromArgb(255, 32, 32, 32);
    private bool _dark = true;

    public static bool IsSupported(string kind) => kind switch
    {
        BackdropKinds.Mica or BackdropKinds.MicaAlt => MicaController.IsSupported(),
        BackdropKinds.Acrylic => DesktopAcrylicController.IsSupported(),
        _ => true,
    };

    /// <summary>Applies new tint settings to the live controller (no flicker, no new backdrop).</summary>
    public void Update(double tintOpacity, double luminosityOpacity, Color tint, Color fallback, bool dark)
    {
        (_tint, _luminosity, _tintColor, _fallback, _dark) = (tintOpacity, luminosityOpacity, tint, fallback, dark);
        Configure();
    }

    private XamlRoot? _root;

    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        if (_target is null || target != _target || _root != xamlRoot || _config is null) return;
        try
        {
            if (xamlRoot.Content is not null) base.OnDefaultSystemBackdropConfigurationChanged(target, xamlRoot);
        }
        catch (ArgumentException) { /* Native target already detached during a theme change. */ }
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        if (target is null || xamlRoot?.Content is null) return;
        base.OnTargetConnected(target, xamlRoot);
        _root = xamlRoot;
        _target = target;
        _config = GetDefaultSystemBackdropConfiguration(target, xamlRoot);
        if (Kind == BackdropKinds.Acrylic)
        {
            _acrylic = new DesktopAcrylicController();
            _acrylic.AddSystemBackdropTarget(target);
            _acrylic.SetSystemBackdropConfiguration(_config);
        }
        else
        {
            _mica = new MicaController { Kind = Kind == BackdropKinds.MicaAlt ? MicaKind.BaseAlt : MicaKind.Base };
            _mica.AddSystemBackdropTarget(target);
            _mica.SetSystemBackdropConfiguration(_config);
        }
        Configure();
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        if (_target != target) return;
        _root = null;
        base.OnTargetDisconnected(target);
        _mica?.RemoveSystemBackdropTarget(target);
        _mica?.Dispose();
        _mica = null;
        _acrylic?.RemoveSystemBackdropTarget(target);
        _acrylic?.Dispose();
        _acrylic = null;
        _target = null;
        _config = null;
    }

    private void Configure()
    {
        if (_config is not null) _config.Theme = _dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;
        if (_mica is not null)
        {
            _mica.TintColor = _tintColor; _mica.FallbackColor = _fallback; _mica.TintOpacity = (float)_tint; _mica.LuminosityOpacity = (float)_luminosity;
        }
        if (_acrylic is not null)
        {
            _acrylic.TintColor = _tintColor; _acrylic.FallbackColor = _fallback; _acrylic.TintOpacity = (float)_tint; _acrylic.LuminosityOpacity = (float)_luminosity;
        }
    }
}

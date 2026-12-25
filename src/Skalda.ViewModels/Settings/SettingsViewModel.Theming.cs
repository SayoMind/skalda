using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core.Theming;

namespace Skalda.ViewModels.Settings;

/// <summary>Appearance &amp; Themes: window material (Mica, Mica Alt, Acrylic, Solid) and the Zen-style gradient palette.</summary>
public sealed partial class SettingsViewModel
{
    private AppearanceSettings Ap => _s.Appearance;
    private ThemeSpec Spec => Ap.Gradient;

    /// <summary>Raised on every change of the gradient theme, also during a drag, so the editor and the window redraw live.</summary>
    public event EventHandler? SpecChanged;

    // ------------------------------------------------------------------ window material

    /// <summary>0 = Mica, 1 = Mica Alt, 2 = Acrylic, 3 = Solid.</summary>
    public int BackdropIndex
    {
        get => Math.Max(0, BackdropKinds.All.ToList().IndexOf(BackdropKinds.Normalize(Ap.Backdrop)));
        set => Set(BackdropIndex, Math.Clamp(value, 0, BackdropKinds.All.Count - 1), v => Ap.Backdrop = BackdropKinds.All[v], ApplyMaterial);
    }

    /// <summary>Paper texture on the page (main appearance block).</summary>
    public bool PaperTexture { get => Ap.PaperTexture; set => Set(PaperTexture, value, v => Ap.PaperTexture = v, () => _main.NotifyAppearanceChanged()); }

    /// <summary>
    /// "Turn off transparency completely": no system backdrop, every surface opaque. The material and transparency controls of
    /// the Experimental section are disabled while it is on.
    /// </summary>
    public bool DisableAllTransparency
    {
        get => Ap.DisableTransparency;
        set => Set(DisableAllTransparency, value, v => Ap.DisableTransparency = v, () =>
        {
            OnPropertyChanged(nameof(TransparencyAllowed));
            OnPropertyChanged(nameof(TransparencyNotice));
            ApplyMaterial();
        });
    }

    /// <summary>The material, tint and translucency controls can be used (transparency is not turned off).</summary>
    public bool TransparencyAllowed => !Ap.DisableTransparency;

    /// <summary>Shown in the Experimental section while transparency is off.</summary>
    public string TransparencyNotice => Ap.DisableTransparency ? _loc["thm.transparencyOffNotice"] : "";

    public bool TranslucentSidebar { get => Ap.TranslucentSidebar; set => Set(TranslucentSidebar, value, v => Ap.TranslucentSidebar = v, ApplyMaterial); }
    public bool TranslucentPopups { get => Ap.TranslucentPopups; set => Set(TranslucentPopups, value, v => Ap.TranslucentPopups = v, ApplyMaterial); }

    /// <summary>TintOpacity as 0..100 (live: the window follows the slider).</summary>
    public double TintPercent { get => Math.Round(Ap.TintOpacity * 100); set => Set(TintPercent, Clamp(value, 0, 100), v => Ap.TintOpacity = v / 100, ApplyMaterial); }

    /// <summary>LuminosityOpacity as 0..100.</summary>
    public double LuminosityPercent { get => Math.Round(Ap.LuminosityOpacity * 100); set => Set(LuminosityPercent, Clamp(value, 0, 100), v => Ap.LuminosityOpacity = v / 100, ApplyMaterial); }

    private string? _backdropNotice;
    /// <summary>Set by the window when the chosen material is not supported on this system and a solid color is used instead.</summary>
    public string? BackdropNotice
    {
        get => _backdropNotice;
        private set { if (SetProperty(ref _backdropNotice, value)) OnPropertyChanged(nameof(HasBackdropNotice)); }
    }
    public bool HasBackdropNotice => !string.IsNullOrEmpty(_backdropNotice);
    public void ReportBackdropFallback(string? notice) => BackdropNotice = notice;

    /// <summary>The sliders only matter for Mica, Mica Alt and Acrylic.</summary>
    public bool BackdropHasTint => BackdropIndex != 3 && TransparencyAllowed;

    private void ApplyMaterial()
    {
        OnPropertyChanged(nameof(BackdropHasTint));
        _main.NotifyAppearanceChanged();
    }

    // ------------------------------------------------------------------ application icon theme

    /// <summary>Active application icon skin id (paper, walnut, cranberry, ochre, moss, slate).</summary>
    public string AppIconTheme
    {
        get => AppIconThemes.Normalize(Ap.AppIconTheme);
        set
        {
            var normalized = AppIconThemes.Normalize(value);
            if (string.Equals(AppIconThemes.Normalize(Ap.AppIconTheme), normalized, StringComparison.Ordinal))
            {
                if (Ap.AppIconTheme != normalized) Ap.AppIconTheme = normalized;
                return;
            }
            Ap.AppIconTheme = normalized;
            Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(AppIconThemeLabel));
            _main.NotifyAppIconThemeChanged(normalized);
        }
    }

    public string AppIconThemeLabel => _loc[AppIconThemes.Get(AppIconTheme).LabelKey];

    [RelayCommand]
    private void SelectAppIconTheme(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        AppIconTheme = id;
    }

    // ------------------------------------------------------------------ Concept A accent theme

    /// <summary>Active Concept A accent id (one of 8 presets or <c>custom:#RRGGBB</c>).</summary>
    public string AccentTheme
    {
        get => ConceptATokens.NormalizeAccentId(Ap.AccentTheme);
        set
        {
            var normalized = ConceptATokens.NormalizeAccentId(value);
            if (string.Equals(ConceptATokens.NormalizeAccentId(Ap.AccentTheme), normalized, StringComparison.Ordinal))
            {
                if (Ap.AccentTheme != normalized) Ap.AccentTheme = normalized;
                return;
            }
            Ap.AccentTheme = normalized;
            Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(CustomAccentHex));
            _main.NotifyAppearanceChanged();
        }
    }

    public string CustomAccentHex =>
        AccentTheme.StartsWith(ConceptATokens.CustomAccentPrefix, StringComparison.Ordinal)
            ? AccentTheme[ConceptATokens.CustomAccentPrefix.Length..]
            : "";

    [RelayCommand]
    private void SelectAccentTheme(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        AccentTheme = id;
    }

    public bool TryApplyCustomAccentHex(string? hex)
    {
        if (!Rgb.TryParse(hex, out var rgb)) return false;
        AccentTheme = ConceptATokens.CustomAccentPrefix + rgb.Hex;
        return true;
    }

    // ------------------------------------------------------------------ animations (Experimental)

    public static readonly IReadOnlyList<double> AnimationSpeeds = [0, 0.5, 1.0, 1.5, 2.0];

    /// <summary>Raised when animations are switched on/off or their speed changes (the window reconfigures them live).</summary>
    public event EventHandler? AnimationChanged;

    public bool AnimationsEnabled { get => Ap.Animations; set => Set(AnimationsEnabled, value, v => Ap.Animations = v, OnAnimationChanged); }

    public double AnimationSpeed => Math.Clamp(Ap.AnimationSpeed, 0, 2);

    /// <summary>0 off (0×), 1 snappy (0.5×), 2 standard (1×), 3 smooth (1.5×), 4 slow (2×).</summary>
    public double AnimationSpeedIndex
    {
        get
        {
            var i = AnimationSpeeds.Select((v, idx) => (v, idx)).OrderBy(t => Math.Abs(t.v - Ap.AnimationSpeed)).First().idx;
            return i;
        }
        set => Set(AnimationSpeedIndex, Math.Clamp(Math.Round(value), 0, AnimationSpeeds.Count - 1), v => Ap.AnimationSpeed = AnimationSpeeds[(int)v], OnAnimationChanged);
    }

    public string AnimationSpeedLabel => _loc["anim.speed" + (int)AnimationSpeedIndex];

    private void OnAnimationChanged()
    {
        OnPropertyChanged(nameof(AnimationSpeed));
        OnPropertyChanged(nameof(AnimationSpeedLabel));
        AnimationChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ gradient palette

    public bool GradientEnabled { get => Spec.Enabled; set => SetSpec(GradientEnabled, value, v => Spec.Enabled = v); }

    /// <summary>0 analogous, 1 complementary, 2 split-complementary, 3 triadic, 4 custom.</summary>
    public int HarmonyIndex
    {
        get => (int)Spec.Harmony;
        set => SetSpec(HarmonyIndex, Math.Clamp(value, 0, 4), v => { Spec.Harmony = (HarmonyMode)v; Harmony.Apply(Spec); });
    }

    public double GradientAngle { get => Math.Round(Spec.Angle); set => SetSpec(GradientAngle, Clamp(value, 0, 360), v => Spec.Angle = v); }
    /// <summary>Position of the middle stop, 15..85 (%).</summary>
    public double GradientSpread { get => Math.Round(Spec.Spread * 100); set => SetSpec(GradientSpread, Clamp(value, 15, 85), v => Spec.Spread = v / 100); }
    public double GradientIntensity { get => Math.Round(Spec.Intensity * 100); set => SetSpec(GradientIntensity, Clamp(value, 0, 100), v => Spec.Intensity = v / 100); }
    /// <summary>Grain 0..15 (%).</summary>
    public double GradientGrain { get => Math.Round(Spec.Grain * 100); set => SetSpec(GradientGrain, Clamp(value, 0, 15), v => Spec.Grain = v / 100); }
    /// <summary>0 = window frame and sidebar, 1 = whole workspace.</summary>
    public int ZoneIndex { get => (int)Spec.Zone; set => SetSpec(ZoneIndex, Math.Clamp(value, 0, 1), v => Spec.Zone = (GradientZone)v); }

    public ThemeSpec CurrentSpec => Spec;
    public IReadOnlyList<ThemeSpec> Presets => ThemePresets.All;
    public ObservableCollection<ThemeSpec> MyThemes { get; } = [];
    public bool HasMyThemes => MyThemes.Count > 0;

    public bool CanAddPoint => Spec.Colors.Count < ThemeSpec.MaxPoints;
    public bool CanRemovePoint => Spec.Colors.Count > ThemeSpec.MinPoints;

    public ThemePalette LightPalette => GradientEngine.Generate(Spec, dark: false);
    public ThemePalette DarkPalette => GradientEngine.Generate(Spec, dark: true);

    /// <summary>One line about the contrast of text on the gradient in the current (light or dark) theme.</summary>
    public string ContrastSummary
    {
        get
        {
            var p = GradientEngine.Generate(Spec, IsDarkNow);
            return _loc.Get("thm.contrast", p.MinContrast.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                _loc[p.PassesAa ? "thm.contrastOk" : "thm.contrastFail"]);
        }
    }

    /// <summary>Whether the effective theme is dark: set by the window (it knows the system theme).</summary>
    public bool IsDarkNow { get; private set; }

    public void ReportEffectiveTheme(bool dark)
    {
        _main.IsDarkTheme = dark;
        if (IsDarkNow == dark) return;
        IsDarkNow = dark;
        OnPropertyChanged(nameof(ContrastSummary));
    }

    private string? _themeNotice;
    public string? ThemeNotice
    {
        get => _themeNotice;
        private set { if (SetProperty(ref _themeNotice, value)) OnPropertyChanged(nameof(HasThemeNotice)); }
    }
    public bool HasThemeNotice => !string.IsNullOrEmpty(_themeNotice);

    private void LoadMyThemes()
    {
        MyThemes.Clear();
        foreach (var t in Ap.MyThemes) MyThemes.Add(t);
        OnPropertyChanged(nameof(HasMyThemes));
    }

    // ---- editing the points (the color wheel calls these)

    /// <summary>Moves a point to a color. While dragging pass <paramref name="commit"/> = false (live preview, no disk write).</summary>
    public void MovePoint(int index, Rgb color, bool commit)
    {
        if (index < 0 || index >= Spec.Colors.Count) return;
        Harmony.MovePoint(Spec, index, color);
        Changed(commit);
    }

    /// <summary>Applies a typed hex code. Returns false (and changes nothing) for text that is not a color.</summary>
    public bool SetPointHex(int index, string? text)
    {
        if (!Rgb.TryParse(text, out var color) || index < 0 || index >= Spec.Colors.Count) return false;
        MovePoint(index, color, commit: true);
        return true;
    }

    /// <summary>Saves after a drag ended.</summary>
    public void CommitTheme() => Changed(commit: true);

    [RelayCommand]
    private void AddPoint()
    {
        if (Harmony.AddPoint(Spec)) Changed(true);
    }

    [RelayCommand]
    private void RemovePoint(int? index)
    {
        if (Harmony.RemovePoint(Spec, index ?? Spec.Colors.Count - 1)) Changed(true);
    }

    [RelayCommand]
    private void ApplyPreset(ThemeSpec? preset)
    {
        if (preset is null) return;
        Ap.Gradient = preset.Clone().Normalize();
        Ap.Gradient.Enabled = true;
        Changed(true);
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private async Task SaveTheme()
    {
        var name = await _main.Dialogs.PromptAsync(_loc["thm.saveName"], Spec.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        var copy = Spec.Clone();
        copy.Name = name.Trim();
        copy.Enabled = true;
        copy.Normalize();
        Ap.MyThemes.RemoveAll(t => t.Name.Equals(copy.Name, StringComparison.OrdinalIgnoreCase));
        Ap.MyThemes.Add(copy);
        Spec.Name = copy.Name;
        Save();
        LoadMyThemes();
        ThemeNotice = _loc.Get("thm.saved", copy.Name);
    }

    [RelayCommand]
    private void DeleteMyTheme(ThemeSpec? theme)
    {
        if (theme is null) return;
        Ap.MyThemes.Remove(theme);
        Save();
        LoadMyThemes();
    }

    [RelayCommand]
    private async Task ExportTheme()
    {
        var path = await _main.Dialogs.PickSaveFileAsync(_loc["thm.export"], SafeFileName(Spec.Name), ".json");
        if (path is null) return;
        try
        {
            File.WriteAllText(path, ThemeSerializer.ToJson(Spec));
            ThemeNotice = _loc.Get("thm.exported", path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ThemeNotice = _loc.Get("thm.exportFailed", e.Message);
        }
    }

    [RelayCommand]
    private async Task ImportTheme()
    {
        var path = await _main.Dialogs.PickFileAsync(_loc["thm.import"], [".json"]);
        if (path is null) return;
        try
        {
            if (new FileInfo(path).Length > ThemeSerializer.MaxBytes) { ThemeNotice = _loc.Get("thm.importFailed", "too-large"); return; }
            if (!ThemeSerializer.TryParse(File.ReadAllText(path), out var spec, out var error))
            {
                ThemeNotice = _loc.Get("thm.importFailed", error);
                return;
            }
            spec.Enabled = true;
            Ap.Gradient = spec;
            Changed(true);
            OnPropertyChanged(string.Empty);
            ThemeNotice = _loc.Get("thm.imported", spec.Name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ThemeNotice = _loc.Get("thm.importFailed", e.Message);
        }
    }

    // ---- reset

    /// <summary>"Appearance reset" after the reset button; cleared on the next change.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] public partial string? ResetNotice { get; set; }

    /// <summary>
    /// Back to the factory look: theme follows Windows, default material, tint and luminosity, translucent sidebar and menus, the
    /// default gradient (off) with no grain, standard density and the limited text width. Saved themes are kept. Applied at once.
    /// </summary>
    [RelayCommand]
    private void ResetAppearance()
    {
        var d = new AppearanceSettings();
        Ap.Backdrop = d.Backdrop;
        Ap.TranslucentSidebar = d.TranslucentSidebar;
        Ap.TranslucentPopups = d.TranslucentPopups;
        Ap.TintOpacity = d.TintOpacity;
        Ap.LuminosityOpacity = d.LuminosityOpacity;
        Ap.Gradient = d.Gradient;
        Ap.Density = d.Density;
        Ap.LimitTextWidth = d.LimitTextWidth;
        Ap.Animations = d.Animations;
        Ap.PaperTexture = d.PaperTexture;
        Ap.DisableTransparency = d.DisableTransparency;
        var iconChanged = !string.Equals(AppIconThemes.Normalize(Ap.AppIconTheme), d.AppIconTheme, StringComparison.Ordinal);
        Ap.AnimationSpeed = d.AnimationSpeed;
        Ap.AppIconTheme = d.AppIconTheme;
        Ap.AccentTheme = d.AccentTheme;
        _main.Theme = AppSettings.ThemeSystem; // saves
        ApplyAppearance();
        Save();
        SpecChanged?.Invoke(this, EventArgs.Empty);
        _main.NotifyAppearanceChanged();
        if (iconChanged) _main.NotifyAppIconThemeChanged(d.AppIconTheme);
        OnPropertyChanged(string.Empty);
        ResetNotice = _loc["thm.resetDone"];
        AnimationChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- plumbing

    private void SetSpec<T>(T current, T value, Action<T> apply, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value)) return;
        apply(value);
        Changed(commit: true);
        OnPropertyChanged(name);
    }

    private void Changed(bool commit)
    {
        if (commit) Save();
        foreach (var n in new[] { nameof(CanAddPoint), nameof(CanRemovePoint), nameof(ContrastSummary), nameof(LightPalette), nameof(DarkPalette),
                     nameof(HarmonyIndex), nameof(GradientEnabled) })
            OnPropertyChanged(n);
        SpecChanged?.Invoke(this, EventArgs.Empty);
        _main.NotifyAppearanceChanged();
    }

    private static string SafeFileName(string name)
    {
        var cleaned = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        return string.IsNullOrEmpty(cleaned) ? "skalda-theme" : cleaned;
    }
}

namespace Skalda.Core.Theming;

/// <summary>
/// Palette definition for one of the 6 Concept A selectable Skalda application icon skins (V6 / K2B — Clean Two-Tier Deck).
/// </summary>
public sealed record AppIconThemeSpec(
    string Id,
    string LabelKey,
    string FileName,
    Rgb SurfaceTop,
    Rgb SurfaceBottom,
    Rgb Accent,
    Rgb OnSurface,
    Rgb OnSurfaceMuted,
    byte OnSurfaceMutedAlpha,
    Rgb Rim,
    byte RimAlpha);

/// <summary>
/// Canonical registry for Skalda's 6 selectable application icon color skins.
/// </summary>
public static class AppIconThemes
{
    public const string Paper = "paper";
    public const string Walnut = "walnut";
    public const string Cranberry = "cranberry";
    public const string Ochre = "ochre";
    public const string Moss = "moss";
    public const string Slate = "slate";

    public static readonly IReadOnlyList<string> All = [Paper, Walnut, Cranberry, Ochre, Moss, Slate];

    public static readonly IReadOnlyList<AppIconThemeSpec> Specs =
    [
        new(
            Paper,
            "app.icon.paper",
            "skalda-icon-paper.ico",
            SurfaceTop: new Rgb(0xFA, 0xF7, 0xF1),
            SurfaceBottom: new Rgb(0xEC, 0xE4, 0xD7),
            Accent: new Rgb(0xB3, 0x43, 0x4E),
            OnSurface: new Rgb(0x24, 0x1E, 0x1A),
            OnSurfaceMuted: new Rgb(0x24, 0x1E, 0x1A),
            OnSurfaceMutedAlpha: 0x3D,
            Rim: new Rgb(0x36, 0x2A, 0x20),
            RimAlpha: 0x29),
        new(
            Walnut,
            "app.icon.walnut",
            "skalda-icon-walnut.ico",
            SurfaceTop: new Rgb(0x2B, 0x25, 0x20),
            SurfaceBottom: new Rgb(0x16, 0x12, 0x0F),
            Accent: new Rgb(0xDB, 0x71, 0x77),
            OnSurface: new Rgb(0xFA, 0xF7, 0xF1),
            OnSurfaceMuted: new Rgb(0xFA, 0xF7, 0xF1),
            OnSurfaceMutedAlpha: 0x4D,
            Rim: new Rgb(0xF5, 0xE7, 0xD4),
            RimAlpha: 0x2E),
        new(
            Cranberry,
            "app.icon.cranberry",
            "skalda-icon-cranberry.ico",
            SurfaceTop: new Rgb(0xBA, 0x48, 0x53),
            SurfaceBottom: new Rgb(0x8B, 0x2B, 0x34),
            Accent: new Rgb(0xE9, 0xBE, 0x72),
            OnSurface: new Rgb(0xFA, 0xF7, 0xF1),
            OnSurfaceMuted: new Rgb(0xFA, 0xF7, 0xF1),
            OnSurfaceMutedAlpha: 0x57,
            Rim: new Rgb(0xFA, 0xF7, 0xF1),
            RimAlpha: 0x3D),
        new(
            Ochre,
            "app.icon.ochre",
            "skalda-icon-ochre.ico",
            SurfaceTop: new Rgb(0xD8, 0xA6, 0x5C),
            SurfaceBottom: new Rgb(0xA9, 0x76, 0x2C),
            Accent: new Rgb(0x9F, 0x33, 0x3E),
            OnSurface: new Rgb(0x24, 0x1E, 0x1A),
            OnSurfaceMuted: new Rgb(0x24, 0x1E, 0x1A),
            OnSurfaceMutedAlpha: 0x47,
            Rim: new Rgb(0x36, 0x22, 0x0C),
            RimAlpha: 0x38),
        new(
            Moss,
            "app.icon.moss",
            "skalda-icon-moss.ico",
            SurfaceTop: new Rgb(0x36, 0x75, 0x4D),
            SurfaceBottom: new Rgb(0x22, 0x50, 0x33),
            Accent: new Rgb(0xE5, 0xB8, 0x69),
            OnSurface: new Rgb(0xFA, 0xF7, 0xF1),
            OnSurfaceMuted: new Rgb(0xFA, 0xF7, 0xF1),
            OnSurfaceMutedAlpha: 0x52,
            Rim: new Rgb(0xFA, 0xF7, 0xF1),
            RimAlpha: 0x38),
        new(
            Slate,
            "app.icon.slate",
            "skalda-icon-slate.ico",
            SurfaceTop: new Rgb(0x43, 0x56, 0x6A),
            SurfaceBottom: new Rgb(0x29, 0x37, 0x44),
            Accent: new Rgb(0xDB, 0x71, 0x77),
            OnSurface: new Rgb(0xFA, 0xF7, 0xF1),
            OnSurfaceMuted: new Rgb(0xFA, 0xF7, 0xF1),
            OnSurfaceMutedAlpha: 0x52,
            Rim: new Rgb(0xF5, 0xEE, 0xE6),
            RimAlpha: 0x38),
    ];

    /// <summary>Normalizes any stored/user input to a valid icon theme id, falling back to <see cref="Paper"/>.</summary>
    public static string Normalize(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return Paper;
        var trimmed = id.Trim();
        foreach (var candidate in All)
        {
            if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }
        return Paper;
    }

    public static AppIconThemeSpec Get(string? id)
    {
        var normalized = Normalize(id);
        foreach (var spec in Specs)
        {
            if (spec.Id == normalized) return spec;
        }
        return Specs[0];
    }

    public static string IconFileName(string? id) => Get(id).FileName;
}

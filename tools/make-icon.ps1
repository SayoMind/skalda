# Generates Skalda's V6 (K2B - Clean Two-Tier Deck) brand icons in all 6 Concept A color skins
# plus the monochrome mark: multi-layer Windows .ico files (16, 20, 24, 32, 40, 48, 64, 128, 256 px),
# SVGs, branding PNGs, and the Skalda.Setup header icon.
# Usage: powershell -ExecutionPolicy Bypass -File tools/make-icon.ps1 [-PreviewOut <path>]
param(
    [string]$AssetsDir = "src/Skalda.UI.WinUI/Assets",
    [string]$BrandingDir = "assets/branding",
    [string]$SetupPng = "src/Skalda.Setup/skalda-icon-64.png",
    [string]$PreviewOut = ""
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Compile a fast C# helper for exact separable Gaussian blur on ARGB bitmaps (used for feDropShadow).
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class IconBlurHelper
{
    public static Bitmap CreateDropShadow(Bitmap sourceMask, float dx, float dy, float sigma, byte r, byte g, byte b, byte alpha)
    {
        int w = sourceMask.Width;
        int h = sourceMask.Height;
        var rect = new Rectangle(0, 0, w, h);
        var srcData = sourceMask.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        int stride = srcData.Stride;
        byte[] srcBytes = new byte[stride * h];
        Marshal.Copy(srcData.Scan0, srcBytes, 0, srcBytes.Length);
        sourceMask.UnlockBits(srcData);

        float[] aBuf = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            for (int x = 0; x < w; x++)
            {
                aBuf[y * w + x] = srcBytes[row + x * 4 + 3] / 255f;
            }
        }

        // Shift by (dx, dy)
        int idx = (int)Math.Round(dx);
        int idy = (int)Math.Round(dy);
        float[] shifted = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int sy = y - idy;
            if (sy < 0 || sy >= h) continue;
            for (int x = 0; x < w; x++)
            {
                int sx = x - idx;
                if (sx < 0 || sx >= w) continue;
                shifted[y * w + x] = aBuf[sy * w + sx];
            }
        }

        if (sigma > 0.25f)
        {
            int radius = Math.Max(1, (int)Math.Ceiling(sigma * 3f));
            float[] kernel = new float[radius * 2 + 1];
            float sum = 0f;
            float inv2s2 = 1f / (2f * sigma * sigma);
            for (int i = -radius; i <= radius; i++)
            {
                float v = (float)Math.Exp(-(i * i) * inv2s2);
                kernel[i + radius] = v;
                sum += v;
            }
            for (int i = 0; i < kernel.Length; i++) kernel[i] /= sum;

            float[] tmp = new float[w * h];
            // Horizontal pass
            for (int y = 0; y < h; y++)
            {
                int yw = y * w;
                for (int x = 0; x < w; x++)
                {
                    float acc = 0f;
                    for (int k = -radius; k <= radius; k++)
                    {
                        int sx = x + k;
                        if (sx >= 0 && sx < w) acc += shifted[yw + sx] * kernel[k + radius];
                    }
                    tmp[yw + x] = acc;
                }
            }
            // Vertical pass
            for (int y = 0; y < h; y++)
            {
                int yw = y * w;
                for (int x = 0; x < w; x++)
                {
                    float acc = 0f;
                    for (int k = -radius; k <= radius; k++)
                    {
                        int sy = y + k;
                        if (sy >= 0 && sy < h) acc += tmp[sy * w + x] * kernel[k + radius];
                    }
                    shifted[yw + x] = acc;
                }
            }
        }

        var outBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var outData = outBmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        byte[] outBytes = new byte[outData.Stride * h];
        float aScale = alpha / 255f;
        for (int y = 0; y < h; y++)
        {
            int row = y * outData.Stride;
            int yw = y * w;
            for (int x = 0; x < w; x++)
            {
                float aVal = shifted[yw + x] * aScale;
                int clamped = (int)Math.Round(aVal * 255f);
                if (clamped < 0) clamped = 0; else if (clamped > 255) clamped = 255;
                byte oa = (byte)clamped;
                if (oa > 0)
                {
                    outBytes[row + x * 4 + 0] = b;
                    outBytes[row + x * 4 + 1] = g;
                    outBytes[row + x * 4 + 2] = r;
                    outBytes[row + x * 4 + 3] = oa;
                }
            }
        }
        Marshal.Copy(outBytes, 0, outData.Scan0, outBytes.Length);
        outBmp.UnlockBits(outData);
        return outBmp;
    }
}
"@

function Parse-HexColor([string]$hex, [int]$alpha = 255) {
    $h = $hex.TrimStart('#')
    return [System.Drawing.Color]::FromArgb(
        $alpha,
        [Convert]::ToInt32($h.Substring(0, 2), 16),
        [Convert]::ToInt32($h.Substring(2, 2), 16),
        [Convert]::ToInt32($h.Substring(4, 2), 16))
}

function Parse-RgbaColor([int]$r, [int]$g, [int]$b, [double]$a) {
    return [System.Drawing.Color]::FromArgb([int][Math]::Round($a * 255.0), $r, $g, $b)
}

# Exact 6 palettes from V6 (K2B) Concept A specification
$Palettes = [ordered]@{
    paper = @{
        id = 'paper'; name = 'Warm Paper'
        surfaceTop = '#FAF7F1'; surfaceBot = '#ECE4D7'
        accent = '#B3434E'; onSurface = '#241E1A'
        onSurfaceMutedCss = 'rgba(36, 30, 26, 0.24)'
        onSurfaceMuted = (Parse-RgbaColor 36 30 26 0.24)
        rimCss = 'rgba(54, 42, 32, 0.16)'
        rim = (Parse-RgbaColor 54 42 32 0.16)
        shadowCss = 'rgba(36, 30, 26, 0.20)'
        shadow = (Parse-RgbaColor 36 30 26 0.20)
    }
    walnut = @{
        id = 'walnut'; name = 'Dark Walnut'
        surfaceTop = '#2B2520'; surfaceBot = '#16120F'
        accent = '#DB7177'; onSurface = '#FAF7F1'
        onSurfaceMutedCss = 'rgba(250, 247, 241, 0.30)'
        onSurfaceMuted = (Parse-RgbaColor 250 247 241 0.30)
        rimCss = 'rgba(245, 231, 212, 0.18)'
        rim = (Parse-RgbaColor 245 231 212 0.18)
        shadowCss = 'rgba(8, 6, 4, 0.44)'
        shadow = (Parse-RgbaColor 8 6 4 0.44)
    }
    cranberry = @{
        id = 'cranberry'; name = 'Cranberry'
        surfaceTop = '#BA4853'; surfaceBot = '#8B2B34'
        accent = '#E9BE72'; onSurface = '#FAF7F1'
        onSurfaceMutedCss = 'rgba(250, 247, 241, 0.34)'
        onSurfaceMuted = (Parse-RgbaColor 250 247 241 0.34)
        rimCss = 'rgba(250, 247, 241, 0.24)'
        rim = (Parse-RgbaColor 250 247 241 0.24)
        shadowCss = 'rgba(54, 10, 16, 0.36)'
        shadow = (Parse-RgbaColor 54 10 16 0.36)
    }
    ochre = @{
        id = 'ochre'; name = 'Ochre'
        surfaceTop = '#D8A65C'; surfaceBot = '#A9762C'
        accent = '#9F333E'; onSurface = '#241E1A'
        onSurfaceMutedCss = 'rgba(36, 30, 26, 0.28)'
        onSurfaceMuted = (Parse-RgbaColor 36 30 26 0.28)
        rimCss = 'rgba(54, 34, 12, 0.22)'
        rim = (Parse-RgbaColor 54 34 12 0.22)
        shadowCss = 'rgba(54, 34, 10, 0.30)'
        shadow = (Parse-RgbaColor 54 34 10 0.30)
    }
    moss = @{
        id = 'moss'; name = 'Pine Moss'
        surfaceTop = '#36754D'; surfaceBot = '#225033'
        accent = '#E5B869'; onSurface = '#FAF7F1'
        onSurfaceMutedCss = 'rgba(250, 247, 241, 0.32)'
        onSurfaceMuted = (Parse-RgbaColor 250 247 241 0.32)
        rimCss = 'rgba(250, 247, 241, 0.22)'
        rim = (Parse-RgbaColor 250 247 241 0.22)
        shadowCss = 'rgba(12, 34, 20, 0.38)'
        shadow = (Parse-RgbaColor 12 34 20 0.38)
    }
    slate = @{
        id = 'slate'; name = 'Storm Slate'
        surfaceTop = '#43566A'; surfaceBot = '#293744'
        accent = '#DB7177'; onSurface = '#FAF7F1'
        onSurfaceMutedCss = 'rgba(250, 247, 241, 0.32)'
        onSurfaceMuted = (Parse-RgbaColor 250 247 241 0.32)
        rimCss = 'rgba(245, 238, 230, 0.22)'
        rim = (Parse-RgbaColor 245 238 230 0.22)
        shadowCss = 'rgba(12, 18, 26, 0.42)'
        shadow = (Parse-RgbaColor 12 18 26 0.42)
    }
}

# Exact V6 (K2B) Win11 paths in 128x128 space
function New-BackCardPath {
    # M 16 32 C 16 24.3 22.3 18 30 18 L 62 18 L 62 16 C 62 12.1 65.1 9 69 9 L 99 9 C 106.7 9 113 15.3 113 23 L 113 62 L 16 62 Z
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.StartFigure()
    $p.AddBezier(16, 32, 16, 24.3, 22.3, 18, 30, 18)
    $p.AddLine(30, 18, 62, 18)
    $p.AddLine(62, 18, 62, 16)
    $p.AddBezier(62, 16, 62, 12.1, 65.1, 9, 69, 9)
    $p.AddLine(69, 9, 99, 9)
    $p.AddBezier(99, 9, 106.7, 9, 113, 15.3, 113, 23)
    $p.AddLine(113, 23, 113, 62)
    $p.AddLine(113, 62, 16, 62)
    $p.CloseFigure()
    return $p
}

function New-FrontCardPath {
    # M 10 38 C 10 31.4 15.4 26 22 26 L 54 26 C 60.6 26 66 31.4 66 38 L 66 42 L 100 42 C 109.9 42 118 50.1 118 60 L 118 101 C 118 110.9 109.9 119 100 119 L 28 119 C 18.1 119 10 110.9 10 101 Z
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.StartFigure()
    $p.AddBezier(10, 38, 10, 31.4, 15.4, 26, 22, 26)
    $p.AddLine(22, 26, 54, 26)
    $p.AddBezier(54, 26, 60.6, 26, 66, 31.4, 66, 38)
    $p.AddLine(66, 38, 66, 42)
    $p.AddLine(66, 42, 100, 42)
    $p.AddBezier(100, 42, 109.9, 42, 118, 50.1, 118, 60)
    $p.AddLine(118, 60, 118, 101)
    $p.AddBezier(118, 101, 118, 110.9, 109.9, 119, 100, 119)
    $p.AddLine(100, 119, 28, 119)
    $p.AddBezier(28, 119, 18.1, 119, 10, 110.9, 10, 101)
    $p.CloseFigure()
    return $p
}

function New-PillPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $d = $r * 2
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Render-K2BWin11Bitmap([hashtable]$pal, [int]$targetSize) {
    # Render at 512px (or 4x targetSize for 512/1024) for crisp supersampled edges & clean Gaussian shadow
    $ss = if ($targetSize -le 128) { 512 } elseif ($targetSize -le 256) { 512 } else { [Math]::Min(2048, $targetSize * 2) }
    $scale = [float]($ss / 128.0)

    $backPath = New-BackCardPath
    $frontPath = New-FrontCardPath
    $bar1Path = New-PillPath 51.0 67.5 48.0 13.0 6.5
    $bar2Path = New-PillPath 24.0 92.0 58.0 10.0 5.0

    # 1. Silhouette mask for drop shadow (skip heavy blur at <=24px so tiny tray/taskbar silhouettes stay crisp)
    $hi = New-Object System.Drawing.Bitmap $ss, $ss, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($hi)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    if ($targetSize -ge 32) {
        $mask = New-Object System.Drawing.Bitmap $ss, $ss, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $mg = [System.Drawing.Graphics]::FromImage($mask)
        $mg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $mg.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $mg.Clear([System.Drawing.Color]::Transparent)
        $mg.ScaleTransform($scale, $scale)
        $blackBrush = [System.Drawing.Brushes]::Black
        $mg.FillPath($blackBrush, $backPath)
        $mg.FillPath($blackBrush, $frontPath)
        $mg.Dispose()

        $shColor = $pal.shadow
        $shadowBmp = [IconBlurHelper]::CreateDropShadow(
            $mask,
            0.0,
            [float](3.4 * $scale),
            [float](3.4 * $scale),
            $shColor.R, $shColor.G, $shColor.B, $shColor.A)
        $mask.Dispose()
        $g.DrawImageUnscaled($shadowBmp, 0, 0)
        $shadowBmp.Dispose()
    }

    # 2. Vector shapes
    $g.ScaleTransform($scale, $scale)

    $accentColor = Parse-HexColor $pal.accent
    $onSurfaceColor = Parse-HexColor $pal.onSurface
    $surfTopColor = Parse-HexColor $pal.surfaceTop
    $surfBotColor = Parse-HexColor $pal.surfaceBot

    $accentBrush = New-Object System.Drawing.SolidBrush $accentColor
    $onSurfaceBrush = New-Object System.Drawing.SolidBrush $onSurfaceColor
    $mutedBrush = New-Object System.Drawing.SolidBrush $pal.onSurfaceMuted
    $surfBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (
        (New-Object System.Drawing.PointF 12, 6),
        (New-Object System.Drawing.PointF 116, 122),
        $surfTopColor,
        $surfBotColor
    )
    $rimPen = New-Object System.Drawing.Pen $pal.rim, 1.5
    $rimPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    # Back card (accent)
    $g.FillPath($accentBrush, $backPath)
    # Front card (gradient surface + rim stroke)
    $g.FillPath($surfBrush, $frontPath)
    $g.DrawPath($rimPen, $frontPath)
    # Dot + marker strip + muted lower strip
    $g.FillEllipse($accentBrush, 24.0, 65.0, 18.0, 18.0)
    $g.FillPath($onSurfaceBrush, $bar1Path)
    $g.FillPath($mutedBrush, $bar2Path)

    $accentBrush.Dispose()
    $onSurfaceBrush.Dispose()
    $mutedBrush.Dispose()
    $surfBrush.Dispose()
    $rimPen.Dispose()
    $backPath.Dispose()
    $frontPath.Dispose()
    $bar1Path.Dispose()
    $bar2Path.Dispose()
    $g.Dispose()

    # 3. HighQualityBicubic downscale to targetSize
    $outBmp = New-Object System.Drawing.Bitmap $targetSize, $targetSize, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $dg = [System.Drawing.Graphics]::FromImage($outBmp)
    $dg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $dg.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $dg.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $dg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $dg.Clear([System.Drawing.Color]::Transparent)
    $dg.DrawImage($hi, 0, 0, $targetSize, $targetSize)
    $dg.Dispose()
    $hi.Dispose()
    return $outBmp
}

function Render-K2BMonoBitmap([int]$targetSize, [string]$fgHex = "#241E1A") {
    $ss = [Math]::Max(512, $targetSize * 4)
    $scale = [float]($ss / 128.0)
    $hi = New-Object System.Drawing.Bitmap $ss, $ss, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($hi)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform($scale, $scale)

    $fg = Parse-HexColor $fgHex 255
    $fgTab = Parse-HexColor $fgHex ([int][Math]::Round(0.88 * 255))

    # Back tab: M 66 36 C 66 33.2 68.2 31 71 31 L 87 31 C 90.3 31 93 33.7 93 37 L 93 43 L 66 43 Z
    $tabPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $tabPath.StartFigure()
    $tabPath.AddBezier(66, 36, 66, 33.2, 68.2, 31, 71, 31)
    $tabPath.AddLine(71, 31, 87, 31)
    $tabPath.AddBezier(87, 31, 90.3, 31, 93, 33.7, 93, 37)
    $tabPath.AddLine(93, 37, 93, 43)
    $tabPath.AddLine(93, 43, 66, 43)
    $tabPath.CloseFigure()

    $tabBrush = New-Object System.Drawing.SolidBrush $fgTab
    $g.FillPath($tabBrush, $tabPath)

    # EvenOdd foreground sheet with cut-out circle and two pills
    $mainPath = New-Object System.Drawing.Drawing2D.GraphicsPath ([System.Drawing.Drawing2D.FillMode]::Alternate)
    $mainPath.StartFigure()
    $mainPath.AddBezier(35, 42, 35, 37.6, 38.6, 34, 43, 34)
    $mainPath.AddLine(43, 34, 57, 34)
    $mainPath.AddBezier(57, 34, 60.8, 34, 64, 37.2, 64, 41)
    $mainPath.AddLine(64, 41, 64, 47)
    $mainPath.AddLine(64, 47, 83, 47)
    $mainPath.AddBezier(83, 47, 89.1, 47, 94, 51.9, 94, 58)
    $mainPath.AddLine(94, 58, 94, 84)
    $mainPath.AddBezier(94, 84, 94, 90.1, 89.1, 95, 83, 95)
    $mainPath.AddLine(83, 95, 46, 95)
    $mainPath.AddBezier(46, 95, 39.9, 95, 35, 90.1, 35, 84)
    $mainPath.CloseFigure()

    # Cutout circle cx=47 cy=69 r=5
    $mainPath.AddEllipse(42.0, 64.0, 10.0, 10.0)
    # Cutout bar 1: x=53.5..85.5, y=65.5..72.5 (r=3.5, straight 57..82)
    $b1 = New-PillPath 53.5 65.5 32.0 7.0 3.5
    $mainPath.AddPath($b1, $false)
    # Cutout bar 2: x=41.8..77.2, y=78.5..84.9 (r=3.2, straight 45..74)
    $b2 = New-PillPath 41.8 78.5 35.4 6.4 3.2
    $mainPath.AddPath($b2, $false)

    $fgBrush = New-Object System.Drawing.SolidBrush $fg
    $g.FillPath($fgBrush, $mainPath)

    $tabBrush.Dispose(); $fgBrush.Dispose(); $tabPath.Dispose(); $mainPath.Dispose(); $b1.Dispose(); $b2.Dispose(); $g.Dispose()

    $outBmp = New-Object System.Drawing.Bitmap $targetSize, $targetSize, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $dg = [System.Drawing.Graphics]::FromImage($outBmp)
    $dg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $dg.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $dg.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $dg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $dg.Clear([System.Drawing.Color]::Transparent)
    $dg.DrawImage($hi, 0, 0, $targetSize, $targetSize)
    $dg.Dispose(); $hi.Dispose()
    return $outBmp
}

function Build-Win11Svg([hashtable]$pal) {
    return @"
<?xml version="1.0" encoding="UTF-8"?>
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 128 128" role="img" aria-label="Skalda K2B $($pal.name)">
  <defs>
    <linearGradient id="sk-surf" x1="12" y1="6" x2="116" y2="122" gradientUnits="userSpaceOnUse">
      <stop offset="0%" stop-color="$($pal.surfaceTop)"/>
      <stop offset="100%" stop-color="$($pal.surfaceBot)"/>
    </linearGradient>
    <filter id="sk-sh" x="-20%" y="-18%" width="140%" height="142%">
      <feDropShadow dx="0" dy="3.4" stdDeviation="3.4" flood-color="$($pal.shadowCss)" flood-opacity="1"/>
    </filter>
  </defs>
  <g class="layer-fg" filter="url(#sk-sh)">
    <path d="M 16 32 C 16 24.3 22.3 18 30 18 L 62 18 L 62 16 C 62 12.1 65.1 9 69 9 L 99 9 C 106.7 9 113 15.3 113 23 L 113 62 L 16 62 Z" fill="$($pal.accent)"/>
    <path d="M 10 38 C 10 31.4 15.4 26 22 26 L 54 26 C 60.6 26 66 31.4 66 38 L 66 42 L 100 42 C 109.9 42 118 50.1 118 60 L 118 101 C 118 110.9 109.9 119 100 119 L 28 119 C 18.1 119 10 110.9 10 101 Z" fill="url(#sk-surf)" stroke="$($pal.rimCss)" stroke-width="1.5"/>
    <circle cx="33" cy="74" r="9" fill="$($pal.accent)"/>
    <rect x="51" y="67.5" width="48" height="13" rx="6.5" fill="$($pal.onSurface)"/>
    <rect x="24" y="92" width="58" height="10" rx="5" fill="$($pal.onSurfaceMutedCss)"/>
  </g>
</svg>
"@
}

function Build-MonoSvg([string]$fg = "#000000") {
    return @"
<?xml version="1.0" encoding="UTF-8"?>
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 128 128" role="img" aria-label="Skalda K2B Monochrome">
  <g class="layer-fg">
    <path d="M 66 36 C 66 33.2 68.2 31 71 31 L 87 31 C 90.3 31 93 33.7 93 37 L 93 43 L 66 43 Z" fill="$fg" opacity="0.88"/>
    <path fill-rule="evenodd" d="M 35 42 C 35 37.6 38.6 34 43 34 L 57 34 C 60.8 34 64 37.2 64 41 L 64 47 L 83 47 C 89.1 47 94 51.9 94 58 L 94 84 C 94 90.1 89.1 95 83 95 L 46 95 C 39.9 95 35 90.1 35 84 Z M 47 64 A 5 5 0 1 0 47 74 A 5 5 0 1 0 47 64 Z M 57 65.5 A 3.5 3.5 0 0 0 57 72.5 L 82 72.5 A 3.5 3.5 0 0 0 82 65.5 Z M 45 78.5 A 3.2 3.2 0 0 0 45 84.9 L 74 84.9 A 3.2 3.2 0 0 0 74 78.5 Z" fill="$fg"/>
  </g>
</svg>
"@
}

function Write-MultiLayerIco([string]$icoPath, [int[]]$sizes, [hashtable]$pngBytesBySize) {
    $fs = [System.IO.File]::Create($icoPath)
    $w = New-Object System.IO.BinaryWriter $fs
    try {
        $w.Write([uint16]0)
        $w.Write([uint16]1)
        $w.Write([uint16]$sizes.Count)
        $offset = 6 + 16 * $sizes.Count
        foreach ($sz in $sizes) {
            $dim = if ($sz -ge 256) { 0 } else { $sz }
            $bytes = $pngBytesBySize[$sz]
            $w.Write([byte]$dim)
            $w.Write([byte]$dim)
            $w.Write([byte]0)
            $w.Write([byte]0)
            $w.Write([uint16]1)
            $w.Write([uint16]32)
            $w.Write([uint32]$bytes.Length)
            $w.Write([uint32]$offset)
            $offset += $bytes.Length
        }
        foreach ($sz in $sizes) {
            $w.Write($pngBytesBySize[$sz])
        }
    } finally {
        $w.Close()
    }
}

$PngDir = Join-Path $BrandingDir "png"
New-Item -ItemType Directory -Path $AssetsDir -Force | Out-Null
New-Item -ItemType Directory -Path $BrandingDir -Force | Out-Null
New-Item -ItemType Directory -Path $PngDir -Force | Out-Null
New-Item -ItemType Directory -Path (Split-Path -Parent $SetupPng) -Force | Out-Null

$icoSizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$paperPngSizes = 16, 20, 24, 32, 40, 48, 64, 128, 256, 512, 1024
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)

foreach ($key in $Palettes.Keys) {
    $pal = $Palettes[$key]
    $icoPngs = @{}
    foreach ($sz in $icoSizes) {
        $bmp = Render-K2BWin11Bitmap $pal $sz
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $icoPngs[$sz] = $ms.ToArray()
        $ms.Dispose()

        if ($sz -eq 128) {
            $bmp.Save((Join-Path $PngDir "skalda-icon-$key-128.png"), [System.Drawing.Imaging.ImageFormat]::Png)
        }
        if ($key -eq 'paper') {
            $bmp.Save((Join-Path $PngDir "skalda-icon-$sz.png"), [System.Drawing.Imaging.ImageFormat]::Png)
            if ($sz -eq 64) {
                $bmp.Save($SetupPng, [System.Drawing.Imaging.ImageFormat]::Png)
            }
        }
        $bmp.Dispose()
    }

    if ($key -eq 'paper') {
        foreach ($sz in @(512, 1024)) {
            $bmp = Render-K2BWin11Bitmap $pal $sz
            $bmp.Save((Join-Path $PngDir "skalda-icon-$sz.png"), [System.Drawing.Imaging.ImageFormat]::Png)
            $bmp.Dispose()
        }
    }

    $icoPath = Join-Path $AssetsDir "skalda-icon-$key.ico"
    Write-MultiLayerIco $icoPath $icoSizes $icoPngs
    Write-Output "Generated $icoPath ($($icoSizes.Count) frames)"

    $svgContent = Build-Win11Svg $pal
    [System.IO.File]::WriteAllText((Join-Path $BrandingDir "skalda-icon-$key.svg"), $svgContent, $utf8NoBom)
    if ($key -eq 'paper') {
        Copy-Item $icoPath (Join-Path $AssetsDir "Skalda.ico") -Force
        [System.IO.File]::WriteAllText((Join-Path $BrandingDir "skalda-icon.svg"), $svgContent, $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $BrandingDir "skalda-mark.svg"), $svgContent, $utf8NoBom)
    }
}

# Monochrome SVG + 128px PNG
[System.IO.File]::WriteAllText((Join-Path $BrandingDir "skalda-mark-mono.svg"), (Build-MonoSvg "#000000"), $utf8NoBom)
$monoBmp = Render-K2BMonoBitmap 128 "#241E1A"
$monoBmp.Save((Join-Path $PngDir "skalda-icon-mono-128.png"), [System.Drawing.Imaging.ImageFormat]::Png)
$monoBmp.Dispose()
Write-Output "Generated monochrome mark SVG & PNG"

if ($PreviewOut) {
    $sheet = New-Object System.Drawing.Bitmap 1120, 660, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $sg = [System.Drawing.Graphics]::FromImage($sheet)
    $sg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $sg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $darkBrush = New-Object System.Drawing.SolidBrush (Parse-HexColor "#14110F")
    $lightBrush = New-Object System.Drawing.SolidBrush (Parse-HexColor "#FAF7F1")
    $sg.FillRectangle($darkBrush, 0, 0, 1120, 330)
    $sg.FillRectangle($lightBrush, 0, 330, 1120, 330)
    $keys = @($Palettes.Keys)
    for ($i = 0; $i -lt $keys.Count; $i++) {
        $k = $keys[$i]
        $cx = 36 + $i * 176
        $b128 = [System.Drawing.Bitmap]::FromFile((Join-Path $PngDir "skalda-icon-$k-128.png"))
        $b32 = Render-K2BWin11Bitmap $Palettes[$k] 32
        $b16 = Render-K2BWin11Bitmap $Palettes[$k] 16
        $sg.DrawImage($b128, $cx, 44, 128, 128)
        $sg.DrawImage($b32, $cx + 22, 206, 32, 32)
        $sg.DrawImage($b16, $cx + 76, 214, 16, 16)
        $sg.DrawImage($b128, $cx, 374, 128, 128)
        $sg.DrawImage($b32, $cx + 22, 536, 32, 32)
        $sg.DrawImage($b16, $cx + 76, 544, 16, 16)
        $b128.Dispose(); $b32.Dispose(); $b16.Dispose()
    }
    $sg.Dispose()
    $sheet.Save($PreviewOut, [System.Drawing.Imaging.ImageFormat]::Png)
    $sheet.Dispose()
    Write-Output "Wrote preview sheet to $PreviewOut"
}

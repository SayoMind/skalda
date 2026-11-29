# Generates Skalda's geometric brand icon (squircle + interlocked 45-deg "S" monogram)
# using 4x supersampling and HighQualityBicubic downscaling.
# Usage: powershell -ExecutionPolicy Bypass -File tools/make-icon.ps1
param(
    [string]$OutIco = "src/Skalda.UI.WinUI/Assets/Skalda.ico",
    [string]$PngDir = "assets/branding/png",
    [string]$PreviewOut = ""
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-SquirclePath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $d = $r * 2
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-PolyPath([float[]]$pts) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p = New-Object 'System.Drawing.PointF[]' ($pts.Length / 2)
    for ($i = 0; $i -lt $p.Length; $i++) {
        $p[$i] = New-Object System.Drawing.PointF $pts[$i * 2], $pts[$i * 2 + 1]
    }
    $path.AddPolygon($p)
    return $path
}

function Render-SkaldaIconBitmap([int]$targetSize) {
    # 4x supersampling (at least 1024 for small sizes for ultra-clean AA, or 4 * targetSize)
    $ss = [Math]::Max(1024, $targetSize * 4)
    $scale = [float]($ss / 512.0)

    $hi = New-Object System.Drawing.Bitmap $ss, $ss, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($hi)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform($scale, $scale)

    # Squircle container (512x512, rx=112)
    $bgPath = New-SquirclePath 0.75 0.75 510.5 510.5 112
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (
        (New-Object System.Drawing.PointF 64, 0),
        (New-Object System.Drawing.PointF 448, 512),
        ([System.Drawing.Color]::FromArgb(255, 0x10, 0x13, 0x1A)),
        ([System.Drawing.Color]::FromArgb(255, 0x18, 0x1D, 0x29))
    )
    $g.FillPath($bgBrush, $bgPath)

    # Subtle glass rim (1.5 px)
    $rimBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (
        (New-Object System.Drawing.PointF 256, 0),
        (New-Object System.Drawing.PointF 256, 512),
        ([System.Drawing.Color]::FromArgb(41, 255, 255, 255)),
        ([System.Drawing.Color]::FromArgb(8, 255, 255, 255))
    )
    $rimPen = New-Object System.Drawing.Pen $rimBrush, 1.5
    $g.DrawPath($rimPen, $bgPath)

    # Upper Ribbon ("S" top + left + upper-middle)
    $upperPts = [float[]]@(396,100, 172,100, 116,156, 116,226, 172,282, 202,282, 254,230, 194,230, 168,204, 168,178, 194,152, 344,152)
    $upperPath = New-PolyPath $upperPts
    $upperBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (
        (New-Object System.Drawing.PointF 116, 100),
        (New-Object System.Drawing.PointF 396, 282),
        ([System.Drawing.Color]::FromArgb(255, 0xE2, 0xF1, 0xFF)),
        ([System.Drawing.Color]::FromArgb(255, 0x60, 0xA5, 0xFA))
    )
    $upperBlend = New-Object System.Drawing.Drawing2D.ColorBlend 3
    $upperBlend.Colors = @(
        [System.Drawing.Color]::FromArgb(255, 0xE2, 0xF1, 0xFF),
        [System.Drawing.Color]::FromArgb(255, 0x93, 0xDC, 0xFC),
        [System.Drawing.Color]::FromArgb(255, 0x60, 0xA5, 0xFA)
    )
    $upperBlend.Positions = [float[]]@(0.0, 0.55, 1.0)
    $upperBrush.InterpolationColors = $upperBlend
    $g.FillPath($upperBrush, $upperPath)

    # Lower Ribbon ("S" lower-middle + right + bottom)
    $lowerPts = [float[]]@(116,412, 340,412, 396,356, 396,286, 340,230, 310,230, 258,282, 318,282, 344,308, 344,334, 318,360, 168,360)
    $lowerPath = New-PolyPath $lowerPts
    $lowerBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (
        (New-Object System.Drawing.PointF 116, 230),
        (New-Object System.Drawing.PointF 396, 412),
        ([System.Drawing.Color]::FromArgb(255, 0x7D, 0xD3, 0xFC)),
        ([System.Drawing.Color]::FromArgb(255, 0x4F, 0x46, 0xE5))
    )
    $lowerBlend = New-Object System.Drawing.Drawing2D.ColorBlend 3
    $lowerBlend.Colors = @(
        [System.Drawing.Color]::FromArgb(255, 0x7D, 0xD3, 0xFC),
        [System.Drawing.Color]::FromArgb(255, 0x63, 0x66, 0xF1),
        [System.Drawing.Color]::FromArgb(255, 0x4F, 0x46, 0xE5)
    )
    $lowerBlend.Positions = [float[]]@(0.0, 0.50, 1.0)
    $lowerBrush.InterpolationColors = $lowerBlend
    $g.FillPath($lowerBrush, $lowerPath)

    $g.Dispose()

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

New-Item -ItemType Directory -Path $PngDir -Force | Out-Null
New-Item -ItemType Directory -Path (Split-Path -Parent $OutIco) -Force | Out-Null

$allPngSizes = 16, 24, 32, 48, 64, 128, 256, 512, 1024
$icoSizes = 16, 24, 32, 48, 64, 128, 256
$icoPngs = @{}

foreach ($sz in $allPngSizes) {
    $bmp = Render-SkaldaIconBitmap $sz
    $pngPath = Join-Path $PngDir "skalda-icon-$sz.png"
    $bmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($icoSizes -contains $sz) {
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $icoPngs[$sz] = $ms.ToArray()
        $ms.Dispose()
    }
    $bmp.Dispose()
}

# Write multi-layer ICO
$fs = [System.IO.File]::Create($OutIco)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$icoSizes.Count)
$offset = 6 + 16 * $icoSizes.Count
foreach ($sz in $icoSizes) {
    $dim = if ($sz -ge 256) { 0 } else { $sz }
    $bytes = $icoPngs[$sz]
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$bytes.Length); $w.Write([uint32]$offset)
    $offset += $bytes.Length
}
foreach ($sz in $icoSizes) { $w.Write($icoPngs[$sz]) }
$w.Close()
Write-Output "Wrote $OutIco and PNGs in $PngDir"

if ($PreviewOut) {
    # Contact sheet: 256, 64, 32, 16 on dark (#18181B) and light (#F4F4F5)
    $sheet = New-Object System.Drawing.Bitmap 920, 620, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $sg = [System.Drawing.Graphics]::FromImage($sheet)
    $darkBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0x18, 0x18, 0x1B))
    $lightBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0xF4, 0xF4, 0xF5))
    $sg.FillRectangle($darkBrush, 0, 0, 920, 310)
    $sg.FillRectangle($lightBrush, 0, 310, 920, 310)
    $sizes = 256, 64, 32, 16
    $xs = 40, 340, 460, 550
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $sz = $sizes[$i]
        $x = $xs[$i]
        $bmp = [System.Drawing.Bitmap]::FromFile((Join-Path $PngDir "skalda-icon-$sz.png"))
        $sg.DrawImage($bmp, $x, [int](155 - $sz / 2), $sz, $sz)
        $sg.DrawImage($bmp, $x, [int](465 - $sz / 2), $sz, $sz)
        $bmp.Dispose()
    }
    $sg.Dispose()
    $sheet.Save($PreviewOut, [System.Drawing.Imaging.ImageFormat]::Png)
    $sheet.Dispose()
    Write-Output "Wrote preview sheet to $PreviewOut"
}

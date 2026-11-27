# Builds Windows .ico / MSIX tile assets from the canonical BeaconFix artwork.
# Source: data/icons/beaconfix_high.png (1024x1024, transparent outside the roundel).
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot          # ...\beaconfix\windows
$repo = Split-Path -Parent $root
$sourcePath = Join-Path $repo 'data\icons\beaconfix_high.png'
$shared = Join-Path $root 'assets'
$desktopAssets = Join-Path $root 'BeaconFix.Desktop\Assets'
$widgetAssets = Join-Path $root 'BeaconFix.Widget\Assets'
$providerAssets = Join-Path $root 'BeaconFix.Widget\ProviderAssets'
New-Item -ItemType Directory -Force $shared, $desktopAssets, $widgetAssets, $providerAssets | Out-Null

$source = [System.Drawing.Bitmap]::FromFile((Resolve-Path $sourcePath))
$sourceSize = [Math]::Min($source.Width, $source.Height)
$sourceRect = New-Object System.Drawing.Rectangle(
    [int](($source.Width - $sourceSize) / 2), [int](($source.Height - $sourceSize) / 2), $sourceSize, $sourceSize)

function New-IconBitmap([int]$size, [double]$fill = 0.94, [bool]$darkBackground = $false) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    if ($darkBackground) {
        $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            (New-Object System.Drawing.Rectangle(0, 0, $size, $size)),
            [System.Drawing.Color]::FromArgb(255, 8, 14, 26),
            [System.Drawing.Color]::FromArgb(255, 15, 32, 51), 45.0)
        $g.FillRectangle($bg, 0, 0, $size, $size)
    }
    else { $g.Clear([System.Drawing.Color]::Transparent) }
    $pad = [int](($size * (1 - $fill)) / 2)
    $inner = [int]($size - 2 * $pad)
    $destRect = [System.Drawing.Rectangle]::new([int]$pad, [int]$pad, $inner, $inner)
    $srcRect = [System.Drawing.Rectangle]::new(0, 0, [int]$sourceSize, [int]$sourceSize)
    $g.DrawImage($source, $destRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    return $bmp
}

function Save-Png([System.Drawing.Bitmap]$bmp, [string]$path) {
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

# Multi-resolution .ico with PNG-compressed entries (Vista+).
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s 0.96
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += ,$ms.ToArray()
    $bmp.Dispose(); $ms.Dispose()
}
$icoPath = Join-Path $shared 'beaconfix.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $bw.Write([Byte]$(if ($s -ge 256) { 0 } else { $s }))
    $bw.Write([Byte]$(if ($s -ge 256) { 0 } else { $s }))
    $bw.Write([Byte]0); $bw.Write([Byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($png in $pngs) { $bw.Write($png) }
$bw.Close(); $fs.Close()

# WPF/tray copy in both projects.
Copy-Item $icoPath (Join-Path $desktopAssets 'beaconfix.ico') -Force
Copy-Item $icoPath (Join-Path $widgetAssets 'beaconfix.ico') -Force

# MSIX square / wide / splash tiles from the same roundel.
foreach ($spec in @(
    @{ Name = 'Square44x44Logo.png'; Size = 44 },
    @{ Name = 'Square50x50Logo.png'; Size = 50 },
    @{ Name = 'StoreLogo.png'; Size = 50 },
    @{ Name = 'Square150x150Logo.png'; Size = 150 },
    @{ Name = 'Square310x310Logo.png'; Size = 310 },
    @{ Name = 'Square620x620Logo.png'; Size = 620 },
    @{ Name = 'Square44x44Logo.targetsize-24_altform-unplated.png'; Size = 24 }
)) {
    $bmp = New-IconBitmap $spec.Size 0.94 $false
    Save-Png $bmp (Join-Path $widgetAssets $spec.Name)
}

# Wide tile and splash keep the dark suite background and put the roundel next to the name.
function New-Wide([int]$w, [int]$h, [string]$path, [double]$iconSize) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Rectangle(0, 0, $w, $h)),
        [System.Drawing.Color]::FromArgb(255, 8, 14, 26),
        [System.Drawing.Color]::FromArgb(255, 15, 32, 51), 30.0)
    $g.FillRectangle($bg, 0, 0, $w, $h)
    $icon = New-IconBitmap ([int]$iconSize) 0.98
    $g.DrawImage($icon, (New-Object System.Drawing.Rectangle([int]($h * 0.16), [int](($h - $iconSize) / 2), [int]$iconSize, [int]$iconSize)))
    $icon.Dispose()
    $cyan = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0, 229, 255))
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 230, 237, 247))
    $muted = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 145, 160, 184))
    $titleSize = [Math]::Max(14, $h * 0.19)
    $subSize = [Math]::Max(9, $h * 0.095)
    $fTitle = New-Object System.Drawing.Font('Segoe UI', $titleSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $fSub = New-Object System.Drawing.Font('Segoe UI', $subSize, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
    $tx = [single]($h * 0.16 + $iconSize + $h * 0.08)
    $g.DrawString('BEACONFIX', $fTitle, $cyan, $tx, [single]($h * 0.27))
    $g.DrawString('Wi-Fi position · RF map · weather', $fSub, $white, $tx, [single]($h * 0.55))
    $g.DrawString('Gattrose-NG', $fSub, $muted, $tx, [single]($h * 0.70))
    $g.Dispose(); $fTitle.Dispose(); $fSub.Dispose(); $cyan.Dispose(); $white.Dispose(); $muted.Dispose()
    Save-Png $bmp $path
}
New-Wide 310 150 (Join-Path $widgetAssets 'Wide310x150Logo.png') 92
New-Wide 620 300 (Join-Path $widgetAssets 'SplashScreen.png') 190

# Widget picker icon + a card-like picker screenshot using the real artwork.
$bmp = New-IconBitmap 128 0.96
Save-Png $bmp (Join-Path $providerAssets 'BeaconFix_Icon.png')

$bmp = New-Object System.Drawing.Bitmap(600, 300, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
$bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Rectangle(0, 0, 600, 300)),
    [System.Drawing.Color]::FromArgb(255, 8, 14, 26), [System.Drawing.Color]::FromArgb(255, 15, 32, 51), 25.0)
$g.FillRectangle($bg, 0, 0, 600, 300)
$icon = New-IconBitmap 96 0.98
$g.DrawImage($icon, 22, 26, 96, 96); $icon.Dispose()
$cyan = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0, 229, 255))
$white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 230, 237, 247))
$muted = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 145, 160, 184))
$green = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 95, 183, 96))
$fTitle = New-Object System.Drawing.Font('Segoe UI', 25, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
$fTemp = New-Object System.Drawing.Font('Segoe UI', 46, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
$fBody = New-Object System.Drawing.Font('Segoe UI', 14, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$fSmall = New-Object System.Drawing.Font('Segoe UI', 11, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$g.DrawString('BEACONFIX', $fTitle, $cyan, 136, 34)
$g.DrawString('Springfield, US', $fBody, $muted, 136, 70)
$g.DrawString('71°F', $fTemp, $white, 136, 98)
$g.DrawString('Mostly sunny · feels 71°F', $fBody, $white, 270, 116)
$g.DrawString('±1 m Wi-Fi fix · 41 APs · NOAA Weather Radio online', $fSmall, $cyan, 24, 156)
$g.DrawString('No rain in the next 2 h · nearest rain 38 km W', $fSmall, $green, 24, 180)
$g.DrawString('Next hours   Now 71°  ·  3 PM 73°  ·  4 PM 72°  ·  5 PM 69°', $fSmall, $muted, 24, 222)
$g.DrawString('Gattrose-NG · SpectraNode + Atlas', $fSmall, $muted, 24, 260)
$g.Dispose(); $fTitle.Dispose(); $fTemp.Dispose(); $fBody.Dispose(); $fSmall.Dispose()
$cyan.Dispose(); $white.Dispose(); $muted.Dispose(); $green.Dispose()
Save-Png $bmp (Join-Path $providerAssets 'BeaconFix_Screenshot.png')

$source.Dispose()
Write-Host "Wrote $icoPath and BeaconFix MSIX assets."

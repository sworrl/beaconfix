# BeaconFix rich taskbar weather chip + modal.
# Owned by BeaconFix: no TaskbarWidgets flyout/settings menu, no host repaint.
param(
    [string] $SnapshotPath = (Join-Path $env:LOCALAPPDATA 'BeaconFix\widget.json'),
    [string] $IconRoot = (Join-Path $env:LOCALAPPDATA 'BeaconFix\weather-icons')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ChipNative {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string name);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
}
'@

function Brush([string] $hex) { return [System.Windows.Media.BrushConverter]::new().ConvertFromString($hex) }
function Gradient([string] $start, [string] $end, [double] $angle = 45) {
    $b = New-Object System.Windows.Media.LinearGradientBrush
    $b.StartPoint = [System.Windows.Point]::new(0, 0)
    $b.EndPoint = [System.Windows.Point]::new(1, 1)
    $b.GradientStops.Add([System.Windows.Media.GradientStop]::new((Brush $start).Color, 0))
    $b.GradientStops.Add([System.Windows.Media.GradientStop]::new((Brush $end).Color, 1))
    return $b
}

function Read-Snapshot {
    try {
        $path = $SnapshotPath
        if ([string]::IsNullOrWhiteSpace($path)) { $path = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'BeaconFix\widget.json' }
        if (-not (Test-Path -LiteralPath $path)) { Add-Content "$env:TEMP\beaconfix-overlay.log" "$(Get-Date -Format o) missing $path"; return $null }
        $raw = Get-Content -LiteralPath $path -Raw
        $obj = ConvertFrom-Json -InputObject $raw
        Add-Content "$env:TEMP\beaconfix-overlay.log" "$(Get-Date -Format o) read temp=$($obj.weather.current.temp) place=$($obj.location.city)"
        return $obj
    } catch { Add-Content "$env:TEMP\beaconfix-overlay.log" "$(Get-Date -Format o) ERR $($_.Exception.Message)"; return $null }
}

function Get-TextValue($Object, [string] $Path, [string] $Default = '') {
    $cur = $Object
    foreach ($part in $Path.Split('.')) {
        if ($null -eq $cur) { return $Default }
        $prop = $cur.PSObject.Properties[$part]
        if ($null -eq $prop) { return $Default }
        $cur = $prop.Value
    }
    if ($null -eq $cur) { return $Default }
    return [string]$cur
}

function Get-IconPath([string] $icon, [string] $condition) {
    $n = $icon.ToLowerInvariant(); $t = $condition.ToLowerInvariant(); $f = 'Clear.png'
    if ($n -match 'storm|thunder') { $f = 'Thunderstorm.png' }
    elseif ($n -match 'freezing|sleet|hail' -or $t -match 'freezing|sleet|hail') { $f = 'Freezing-Rain.png' }
    elseif ($n -match 'snow' -or $t -match 'snow') { $f = if ($t -match 'heavy|blizzard') { 'Heavy-Snow.png' } else { 'Light-Snow.png' } }
    elseif ($n -match 'showers-scattered|drizzle' -or $t -match 'drizzle|shower') { $f = 'Shower.png' }
    elseif ($n -match 'showers|rain' -or $t -match 'rain') { $f = 'Rain.png' }
    elseif ($n -match 'fog|haze|mist' -or $t -match 'fog|haze|mist|smoke') { $f = 'Fog.png' }
    elseif ($n -match 'many-clouds' -or $t -match 'overcast') { $f = 'Cloudy.png' }
    elseif ($n -match 'few-clouds' -or $t -match 'mostly clear') { $f = 'Mostly-Clear.png' }
    elseif ($n -match 'clouds' -or $t -match 'cloudy|partly') { $f = 'Partly-Cloudy.png' }
    elseif ($n -match 'wind' -or $t -match 'wind') { $f = 'Windy.png' }
    $root = $IconRoot
    if ([string]::IsNullOrWhiteSpace($root)) { $root = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'BeaconFix\weather-icons' }
    $p = Join-Path $root $f
    if (Test-Path -LiteralPath $p) { return $p }
    return (Join-Path $root 'Clear.png')
}

function Get-TempColor([double] $t) {
    if ($t -le 20) { return '#FF7FB8FF' }
    if ($t -le 32) { return '#FF9FD2FF' }
    if ($t -le 45) { return '#FF9BE7FF' }
    if ($t -le 60) { return '#FF9BE8C6' }
    if ($t -le 72) { return '#FFFFD98A' }
    if ($t -le 84) { return '#FFFFB067' }
    if ($t -le 95) { return '#FFFF8A5B' }
    return '#FFFF6B6B'
}

function Get-Theme($j) {
    $cur = $j.weather.current
    $t = 70.0; try { $t = [double]$cur.tempValue } catch { }
    $c = ([string]$cur.condition).ToLowerInvariant()
    $alert = $false; try { $alert = @($j.weather.alerts).Count -gt 0 } catch { }
    $rain = $false; try { $rain = ([string]$j.weather.rain.level) -in @('now','soon') } catch { }
    if ($alert) { return @{ Start = '#FF3A0B12'; End = '#FF120A16'; Accent = '#FFFF8A8F' } }
    if ($rain) { return @{ Start = '#FF082033'; End = '#FF0B3A4A'; Accent = '#FF6CC7F0' } }
    if ($t -ge 85) { return @{ Start = '#FF3A1608'; End = '#FF2A1B08'; Accent = '#FFFFB067' } }
    if ($t -le 35) { return @{ Start = '#FF071A2E'; End = '#FF0E2A44'; Accent = '#FF9FD2FF' } }
    if ($c -match 'snow|sleet') { return @{ Start = '#FF0C1B2B'; End = '#FF1B3B52'; Accent = '#FFBFE6FF' } }
    if ($c -match 'storm|thunder') { return @{ Start = '#FF140B24'; End = '#FF1E1238'; Accent = '#FFB28DFF' } }
    if ($c -match 'rain|shower|drizzle') { return @{ Start = '#FF081A27'; End = '#FF103545'; Accent = '#FF55B7E8' } }
    if ($c -match 'cloud|overcast') { return @{ Start = '#FF101A27'; End = '#FF223247'; Accent = '#FF9FB8D6' } }
    return @{ Start = '#FF071E33'; End = '#FF0B3550'; Accent = '#FFFFD166' }
}

function Make-Text([string] $text, [double] $size, $weight, [string] $color) {
    $t = New-Object System.Windows.Controls.TextBlock
    $t.Text = $text; $t.FontSize = $size
    if ($weight) { $t.FontWeight = $weight }
    $t.Foreground = Brush $color
    return $t
}

function Make-Icon([string] $path, [double] $size) {
    $bmp = New-Object System.Windows.Media.Imaging.BitmapImage
    $bmp.BeginInit(); $bmp.CacheOption = 'OnLoad'; $bmp.UriSource = [uri]::new($path); $bmp.EndInit()
    $img = New-Object System.Windows.Controls.Image
    $img.Source = $bmp; $img.Width = $size; $img.Height = $size; $img.Stretch = 'Uniform'
    return $img
}

$script:currentSnapshot = $null
$script:parented = $false
$script:modalOpen = $false

$chip = New-Object System.Windows.Window
$chip.WindowStyle = 'None'; $chip.AllowsTransparency = $false
$chip.Background = Brush '#FF101418'
$chip.Topmost = $true; $chip.ShowInTaskbar = $false; $chip.ShowActivated = $false
$chip.ResizeMode = 'NoResize'; $chip.Width = 200; $chip.Height = 46
$chip.WindowStartupLocation = 'Manual'

$shell = New-Object System.Windows.Controls.Border
$shell.CornerRadius = [System.Windows.CornerRadius]::new(10)
$shell.Background = Brush '#FF101418'
$shell.BorderBrush = Brush '#33FFFFFF'
$shell.BorderThickness = [System.Windows.Thickness]::new(1)
$shell.Padding = [System.Windows.Thickness]::new(7, 2, 9, 2)
$shell.Effect = New-Object System.Windows.Media.Effects.DropShadowEffect -Property @{ BlurRadius = 12; ShadowDepth = 2; Opacity = 0.35; Color = [System.Windows.Media.Colors]::Black }

$grid = New-Object System.Windows.Controls.Grid
$grid.ColumnDefinitions.Add((New-Object System.Windows.Controls.ColumnDefinition -Property @{ Width = [System.Windows.GridLength]::new(46) }))
$grid.ColumnDefinitions.Add((New-Object System.Windows.Controls.ColumnDefinition -Property @{ Width = [System.Windows.GridLength]::new(6) }))
$grid.ColumnDefinitions.Add((New-Object System.Windows.Controls.ColumnDefinition -Property @{ Width = [System.Windows.GridLength]::new(114) }))

$left = New-Object System.Windows.Controls.StackPanel
$left.VerticalAlignment = 'Center'
$chipIcon = New-Object System.Windows.Controls.Image
$chipIcon.Width = 30; $chipIcon.Height = 30; $chipIcon.Stretch = 'Uniform'
$chipCondition = Make-Text '—' 7 $null '#FFC9D3DF'
$chipCondition.HorizontalAlignment = 'Center'; $chipCondition.TextTrimming = 'CharacterEllipsis'
$left.Children.Add($chipIcon) | Out-Null
$left.Children.Add($chipCondition) | Out-Null
[System.Windows.Controls.Grid]::SetColumn($left, 0); $grid.Children.Add($left) | Out-Null

$right = New-Object System.Windows.Controls.StackPanel
$right.VerticalAlignment = 'Center'
$chipTemp = Make-Text '--' 17 ([System.Windows.FontWeights]::Bold) '#FFFFFFFF'
$chipPlace = Make-Text 'Current location' 8 $null '#FFB9C7D8'
$chipPlace.TextTrimming = 'CharacterEllipsis'
$right.Children.Add($chipTemp) | Out-Null
$right.Children.Add($chipPlace) | Out-Null
[System.Windows.Controls.Grid]::SetColumn($right, 2); $grid.Children.Add($right) | Out-Null

$shell.Child = $grid
$chip.Content = $shell

function Get-TaskbarRect {
    $h = [ChipNative]::FindWindow('Shell_TrayWnd', $null)
    $r = New-Object ChipNative+RECT
    if ([ChipNative]::GetWindowRect($h, [ref]$r)) {
        $dpi = [ChipNative]::GetDpiForWindow($h)
        $scale = if ($dpi -gt 0) { $dpi / 96.0 } else { 1.0 }
        return @{ Left = $r.Left / $scale; Top = $r.Top / $scale; Height = ($r.Bottom - $r.Top) / $scale; Scale = $scale }
    }
    return $null
}

function Show-WeatherModal {
    $j = $script:currentSnapshot
    if ($null -eq $j) { return }
    $cur = $j.weather.current
    $t = 70.0; try { $t = [double]$cur.tempValue } catch { }
    $theme = Get-Theme $j
    $condition = [string]$cur.condition
    $place = Get-TextValue $j 'location.place' 'Current location'
    $icon = Get-IconPath ([string]$cur.icon) $condition
    $feels = [string]$cur.feels
    $wind = [string]$cur.wind
    $humidity = if ($null -ne $cur.humidity) { "$($cur.humidity)%" } else { '—' }
    $pressure = [string]$cur.pressure
    $rain = Get-TextValue $j 'weather.rain.text' 'No rain nowcast'
    $alert = ''
    try { if (@($j.weather.alerts).Count -gt 0) { $alert = [string]$j.weather.alerts[0].event } } catch { }
    $updated = Get-TextValue $j 'weather.updated' ''

    $modal = New-Object System.Windows.Window
    $modal.WindowStyle = 'None'; $modal.AllowsTransparency = $true
    $modal.Background = [System.Windows.Media.Brushes]::Transparent
    $modal.Topmost = $true; $modal.ShowInTaskbar = $false; $modal.ResizeMode = 'NoResize'
    $modal.Width = 540; $modal.Height = 390; $modal.WindowStartupLocation = 'Manual'; $modal.Owner = $chip

    $border = New-Object System.Windows.Controls.Border
    $border.CornerRadius = [System.Windows.CornerRadius]::new(16)
    $border.Background = Gradient $theme.Start $theme.End
    $border.BorderBrush = Brush $theme.Accent
    $border.BorderThickness = [System.Windows.Thickness]::new(1)
    $border.Padding = [System.Windows.Thickness]::new(22, 18, 22, 16)
    $border.Effect = New-Object System.Windows.Media.Effects.DropShadowEffect -Property @{ BlurRadius = 24; ShadowDepth = 4; Opacity = 0.55; Color = [System.Windows.Media.Colors]::Black }

    $root = New-Object System.Windows.Controls.StackPanel

    $head = New-Object System.Windows.Controls.StackPanel
    $head.Orientation = 'Horizontal'
    $head.Children.Add((Make-Icon $icon 82)) | Out-Null
    $ht = New-Object System.Windows.Controls.StackPanel
    $ht.Margin = [System.Windows.Thickness]::new(18, 0, 0, 0)
    $ht.Children.Add((Make-Text ([string]$cur.temp) 42 ([System.Windows.FontWeights]::Bold) (Get-TempColor $t))) | Out-Null
    $ht.Children.Add((Make-Text $condition 16 $null '#FFEAF2FC')) | Out-Null
    $ht.Children.Add((Make-Text $place 11 $null '#FFB9C7D8')) | Out-Null
    if ($feels) { $ht.Children.Add((Make-Text "Feels like $feels" 10 $null '#FF9FB0C2')) | Out-Null }
    $head.Children.Add($ht) | Out-Null
    $root.Children.Add($head) | Out-Null

    $sep = New-Object System.Windows.Controls.Border
    $sep.Height = 1; $sep.Background = Brush '#33FFFFFF'; $sep.Margin = [System.Windows.Thickness]::new(0, 14, 0, 12)
    $root.Children.Add($sep) | Out-Null

    $details = New-Object System.Windows.Controls.Grid
    $details.ColumnDefinitions.Add((New-Object System.Windows.Controls.ColumnDefinition -Property @{ Width = [System.Windows.GridLength]::new(1, [System.Windows.GridUnitType]::Star) }))
    $details.ColumnDefinitions.Add((New-Object System.Windows.Controls.ColumnDefinition -Property @{ Width = [System.Windows.GridLength]::new(1, [System.Windows.GridUnitType]::Star) }))
    $details.RowDefinitions.Add((New-Object System.Windows.Controls.RowDefinition))
    $details.RowDefinitions.Add((New-Object System.Windows.Controls.RowDefinition))
    $cells = @(
        @('Humidity', $humidity), @('Wind', $(if ($wind) { $wind } else { '—' })),
        @('Pressure', $(if ($pressure) { $pressure } else { '—' })), @('Rain', $rain)
    )
    for ($i = 0; $i -lt 4; $i++) {
        $cell = New-Object System.Windows.Controls.StackPanel
        $cell.Margin = [System.Windows.Thickness]::new(0, 3, 10, 3)
        $cell.Children.Add((Make-Text $cells[$i][0] 9 $null '#FF8FA0B3')) | Out-Null
        $line = Make-Text ([string]$cells[$i][1]) 11 $null '#FFE6EEF8'
        $line.TextWrapping = 'Wrap'; $line.MaxWidth = 230
        $cell.Children.Add($line) | Out-Null
        [System.Windows.Controls.Grid]::SetColumn($cell, ($i % 2))
        [System.Windows.Controls.Grid]::SetRow($cell, [Math]::Floor($i / 2))
        $details.Children.Add($cell) | Out-Null
    }
    $root.Children.Add($details) | Out-Null

    $forecastTitle = Make-Text 'NEXT DAYS' 9 ([System.Windows.FontWeights]::Bold) '#FF8FA0B3'
    $forecastTitle.Margin = [System.Windows.Thickness]::new(0, 14, 0, 6)
    $root.Children.Add($forecastTitle) | Out-Null

    $forecast = New-Object System.Windows.Controls.StackPanel
    $forecast.Orientation = 'Horizontal'
    $days = @()
    try { $days = @($j.weather.daily) } catch { }
    foreach ($d in ($days | Select-Object -First 4)) {
        $card = New-Object System.Windows.Controls.Border
        $card.Width = 112; $card.Height = 86; $card.Margin = [System.Windows.Thickness]::new(0, 0, 8, 0)
        $card.CornerRadius = [System.Windows.CornerRadius]::new(9)
        $card.Background = Brush '#22FFFFFF'
        $card.Padding = [System.Windows.Thickness]::new(9, 7, 9, 7)
        $cs = New-Object System.Windows.Controls.StackPanel
        $cs.Children.Add((Make-Text ([string]$d.day) 9 $null '#FFB9C7D8')) | Out-Null
        $cs.Children.Add((Make-Text ([string]$d.glyph) 20 $null '#FFFFFFFF')) | Out-Null
        $cs.Children.Add((Make-Text ("{0}  {1}" -f $d.hi, $d.lo) 10 ([System.Windows.FontWeights]::SemiBold) '#FFF2F6FB')) | Out-Null
        $card.Child = $cs
        $forecast.Children.Add($card) | Out-Null
    }
    $root.Children.Add($forecast) | Out-Null

    if ($alert) {
        $a = Make-Text "ALERT  $alert" 10 ([System.Windows.FontWeights]::Bold) '#FFFF9A9F'
        $a.Margin = [System.Windows.Thickness]::new(0, 10, 0, 0)
        $root.Children.Add($a) | Out-Null
    }
    if ($updated) {
        $u = Make-Text "Updated $updated" 9 $null '#FF6F7F96'
        $u.Margin = [System.Windows.Thickness]::new(0, 8, 0, 0)
        $root.Children.Add($u) | Out-Null
    }

    $content = New-Object System.Windows.Controls.Grid
    $content.Children.Add($root) | Out-Null
    $close = New-Object System.Windows.Controls.Button
    $close.Content = '✕'; $close.Width = 26; $close.Height = 26
    $close.HorizontalAlignment = 'Right'; $close.VerticalAlignment = 'Top'
    $close.Background = [System.Windows.Media.Brushes]::Transparent
    $close.Foreground = Brush '#FFC9D3DF'; $close.BorderThickness = [System.Windows.Thickness]::new(0)
    $close.FontSize = 13; $close.Add_Click({ $modal.Close() })
    $content.Children.Add($close) | Out-Null
    $border.Child = $content
    $modal.Content = $border

    $modal.Add_Deactivated({ $modal.Close() })
    $modal.Add_KeyDown({ param($s, $e) if ($e.Key -eq 'Escape') { $modal.Close() } })
    $tb = Get-TaskbarRect
    $modal.Left = $chip.Left
    $modal.Top = [Math]::Max(8, $chip.Top - 396)
    if ($tb -and $modal.Top -lt 8) { $modal.Top = $tb.Top - 396 }
    $modal.ShowDialog() | Out-Null
}

$chip.Add_MouseLeftButtonUp({
    if ($script:modalOpen) { return }
    $script:modalOpen = $true
    try { Show-WeatherModal } finally { $script:modalOpen = $false }
})

function Update-Chip {
    $j = Read-Snapshot; $script:currentSnapshot = $j
    if ($null -eq $j) {
        $chipTemp.Text = '--'; $chipCondition.Text = 'Start BeaconFix'; $chipPlace.Text = 'BeaconFix'; return
    }
    $cur = $j.weather.current
    $t = 70.0; try { $t = [double]$cur.tempValue } catch { }
    $theme = Get-Theme $j
    $shell.Background = Brush '#FF101418'
    $chipTemp.Text = [string]$cur.temp
    $chipTemp.Foreground = Brush (Get-TempColor $t)
    $chipCondition.Text = [string]$cur.condition
    $city = Get-TextValue $j 'location.city' ''
    $region = Get-TextValue $j 'location.region' ''
    $regionShort = if ($region -match '\s') { (($region -split '\s+') | ForEach-Object { $_.Substring(0,1) }) -join '' } else { $region }
    $chipPlace.Text = if ($city -and $regionShort) { "$city, $regionShort" } elseif ($city) { $city } else { Get-TextValue $j 'location.place' 'Current location' }
    $iconPath = Get-IconPath ([string]$cur.icon) ([string]$cur.condition)
    if (-not $chipIcon.Source -or $chipIcon.Source.UriSource -ne [uri]::new($iconPath)) {
        $chipIcon.Source = (Make-Icon $iconPath 34).Source
    }
}

function Position-Chip {
    try {
        $tb = Get-TaskbarRect
        if (-not $tb) { return }
        $chip.Left = $tb.Left + 6
        $chip.Top = $tb.Top + 1
        $hwnd = (New-Object System.Windows.Interop.WindowInteropHelper($chip)).Handle
        [ChipNative]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0010 -bor 0x0040) | Out-Null
    } catch { }
}
$chip.Add_SourceInitialized({
    $hwnd = (New-Object System.Windows.Interop.WindowInteropHelper($chip)).Handle
    $ex = [ChipNative]::GetWindowLongPtr($hwnd, -20).ToInt64()
    $ex = $ex -bor 0x00000080
    [ChipNative]::SetWindowLongPtr($hwnd, -20, [IntPtr]$ex) | Out-Null
})

$chip.Show() | Out-Null
$chip.Activate()
Position-Chip
Update-Chip

$timer = New-Object System.Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromSeconds(2); $timer.Add_Tick({ Position-Chip }); $timer.Start()
$dataTimer = New-Object System.Windows.Threading.DispatcherTimer
$dataTimer.Interval = [TimeSpan]::FromSeconds(5); $dataTimer.Add_Tick({ Update-Chip }); $dataTimer.Start()

[System.Windows.Threading.Dispatcher]::Run()


















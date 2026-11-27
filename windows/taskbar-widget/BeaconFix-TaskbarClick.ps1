# BeaconFix taskbar weather launcher / optional legacy hook.
# BeaconFix.Desktop.exe now hosts a native Per-Monitor V2 taskbar weather pill + flyout directly,
# so by default this script simply ensures BeaconFix.Desktop.exe --tray is running and exits cleanly
# without installing a global WH_MOUSE_LL mouse hook. Pass -LegacyHook only for standalone testing.
param(
    [string] $Snapshot = (Join-Path $env:LOCALAPPDATA 'BeaconFix\widget.json'),
    [string] $IconRoot = (Join-Path $env:LOCALAPPDATA 'BeaconFix\weather-icons'),
    [switch] $LegacyHook
)

$ErrorActionPreference = 'Stop'

if (-not $LegacyHook) {
    $desktopExe = Join-Path $env:LOCALAPPDATA 'BeaconFix\BeaconFix.Desktop.exe'
    if (Test-Path -LiteralPath $desktopExe) {
        Start-Process -FilePath $desktopExe -ArgumentList '--tray'
    }
    exit 0
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ChipClick {
    public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData; public uint flags; public uint time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("user32.dll")] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string name);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    private static HookProc _proc;
    private static IntPtr _hook;
    private static Func<int, int, bool> _callback;
    private static bool _suppressUp;
    public static void EnablePerMonitorDpi() {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
    }
    public static bool Start(Func<int, int, bool> callback) {
        _callback = callback;
        _proc = Hook;
        _hook = SetWindowsHookEx(14, _proc, GetModuleHandle(null), 0);
        return _hook != IntPtr.Zero;
    }
    private static IntPtr Hook(int code, IntPtr wParam, IntPtr lParam) {
        if (code >= 0 && (wParam == (IntPtr)0x0201 || wParam == (IntPtr)0x0202)) {
            try {
                if (wParam == (IntPtr)0x0201) {
                    var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    if (_callback != null && _callback(data.pt.X, data.pt.Y)) {
                        _suppressUp = true;
                        return (IntPtr)1;
                    }
                }
                if (wParam == (IntPtr)0x0202 && _suppressUp) {
                    _suppressUp = false;
                    return (IntPtr)1;
                }
            } catch { }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }
}
'@
[ChipClick]::EnablePerMonitorDpi()
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

function Brush([string] $hex) { return [System.Windows.Media.BrushConverter]::new().ConvertFromString($hex) }
function Gradient([string] $start, [string] $end) {
    $b = New-Object System.Windows.Media.LinearGradientBrush
    $b.StartPoint = [System.Windows.Point]::new(0, 0); $b.EndPoint = [System.Windows.Point]::new(1, 1)
    $b.GradientStops.Add([System.Windows.Media.GradientStop]::new((Brush $start).Color, 0))
    $b.GradientStops.Add([System.Windows.Media.GradientStop]::new((Brush $end).Color, 1))
    return $b
}
function Read-Snapshot {
    try { if (-not (Test-Path -LiteralPath $Snapshot)) { return $null }; return Get-Content -LiteralPath $Snapshot -Raw | ConvertFrom-Json } catch { return $null }
}
function TextValue($Object, [string] $Path, [string] $Default = '') {
    $cur = $Object
    foreach ($part in $Path.Split('.')) {
        if ($null -eq $cur) { return $Default }
        $p = $cur.PSObject.Properties[$part]; if ($null -eq $p) { return $Default }; $cur = $p.Value
    }
    if ($null -eq $cur) { return $Default }; return [string]$cur
}
function IconPath([string] $icon, [string] $condition) {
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
    $p = Join-Path $IconRoot $f; if (Test-Path -LiteralPath $p) { return $p }; return (Join-Path $IconRoot 'Clear.png')
}
function TempColor([double] $t) {
    if ($t -le 20) { return '#FF7FB8FF' }; if ($t -le 32) { return '#FF9FD2FF' }
    if ($t -le 45) { return '#FF9BE7FF' }; if ($t -le 60) { return '#FF9BE8C6' }
    if ($t -le 72) { return '#FFFFD98A' }; if ($t -le 84) { return '#FFFFB067' }
    if ($t -le 95) { return '#FFFF8A5B' }; return '#FFFF6B6B'
}
function Theme($j) {
    $cur = $j.weather.current; $t = 70.0; try { $t = [double]$cur.tempValue } catch { }
    $c = ([string]$cur.condition).ToLowerInvariant()
    $alert = $false; try { $alert = @($j.weather.alerts).Count -gt 0 } catch { }
    $rain = $false; try { $rain = ([string]$j.weather.rain.level) -in @('now', 'soon') } catch { }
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
function T([string] $text, [double] $size, $weight, [string] $color) {
    $x = New-Object System.Windows.Controls.TextBlock
    $x.Text = $text; $x.FontSize = $size; if ($weight) { $x.FontWeight = $weight }; $x.Foreground = Brush $color; return $x
}
function I([string] $path, [double] $size) {
    $b = New-Object System.Windows.Media.Imaging.BitmapImage
    $b.BeginInit(); $b.CacheOption = 'OnLoad'; $b.UriSource = [uri]::new($path); $b.EndInit()
    $i = New-Object System.Windows.Controls.Image; $i.Source = $b; $i.Width = $size; $i.Height = $size; $i.Stretch = 'Uniform'; return $i
}
function TaskbarRect {
    $h = [ChipClick]::FindWindow('Shell_TrayWnd', $null); $r = New-Object ChipClick+RECT
    if ([ChipClick]::GetWindowRect($h, [ref]$r)) {
        $dpi = [ChipClick]::GetDpiForWindow($h); $scale = if ($dpi -gt 0) { $dpi / 96.0 } else { 1.0 }
        return @{ Left = $r.Left; Top = $r.Top; Bottom = $r.Bottom; Height = $r.Bottom - $r.Top; Scale = $scale }
    }
    return $null
}

$script:modalOpen = $false
$dispatcher = [System.Windows.Threading.Dispatcher]::CurrentDispatcher

function Show-Modal {
    $j = Read-Snapshot; if ($null -eq $j) { return }
    $cur = $j.weather.current; $t = 70.0; try { $t = [double]$cur.tempValue } catch { }
    $theme = Theme $j
    $condition = [string]$cur.condition
    $place = TextValue $j 'location.place' 'Current location'
    $icon = IconPath ([string]$cur.icon) $condition
    $feels = [string]$cur.feels; $wind = [string]$cur.wind
    $humidity = if ($null -ne $cur.humidity) { "$($cur.humidity)%" } else { '—' }
    $pressure = [string]$cur.pressure
    $visibility = [string]$cur.visibility
    $dew = [string]$cur.dewPoint
    $uv = [string]$cur.uvLabel
    $aqi = [string]$cur.aqiLabel
    $cloud = if ($null -ne $cur.cloud) { "$($cur.cloud)%" } else { '—' }
    $rain = TextValue $j 'weather.rain.text' 'No rain nowcast'
    $sun = TextValue $j 'weather.sun.rise' ''; $set = TextValue $j 'weather.sun.set' ''
    $moon = TextValue $j 'weather.sun.moon' ''
    $alert = ''; try { if (@($j.weather.alerts).Count -gt 0) { $alert = [string]$j.weather.alerts[0].event } } catch { }
    $updated = TextValue $j 'weather.updated' ''

    $modal = New-Object System.Windows.Window
    $modal.WindowStyle = 'None'; $modal.AllowsTransparency = $true; $modal.Background = [System.Windows.Media.Brushes]::Transparent
    $modal.Topmost = $true; $modal.ShowInTaskbar = $false; $modal.ResizeMode = 'NoResize'
    $modal.Width = 720; $modal.Height = 540; $modal.WindowStartupLocation = 'Manual'

    $border = New-Object System.Windows.Controls.Border
    $border.CornerRadius = [System.Windows.CornerRadius]::new(18)
    $border.Background = Gradient $theme.Start $theme.End
    $border.BorderBrush = Brush $theme.Accent; $border.BorderThickness = [System.Windows.Thickness]::new(1)
    $border.Padding = [System.Windows.Thickness]::new(26, 22, 26, 18)
    $border.Effect = New-Object System.Windows.Media.Effects.DropShadowEffect -Property @{ BlurRadius = 30; ShadowDepth = 6; Opacity = 0.6; Color = [System.Windows.Media.Colors]::Black }

    $root = New-Object System.Windows.Controls.StackPanel
    $head = New-Object System.Windows.Controls.StackPanel; $head.Orientation = 'Horizontal'
    $head.Children.Add((I $icon 100)) | Out-Null
    $ht = New-Object System.Windows.Controls.StackPanel; $ht.Margin = [System.Windows.Thickness]::new(22, 0, 0, 0)
    $ht.Children.Add((T ([string]$cur.temp) 52 ([System.Windows.FontWeights]::Bold) (TempColor $t))) | Out-Null
    $ht.Children.Add((T $condition 20 $null '#FFEAF2FC')) | Out-Null
    $ht.Children.Add((T $place 12 $null '#FFB9C7D8')) | Out-Null
    if ($feels) { $ht.Children.Add((T "Feels like $feels" 11 $null '#FF9FB0C2')) | Out-Null }
    $head.Children.Add($ht) | Out-Null
    $root.Children.Add($head) | Out-Null

    $sep = New-Object System.Windows.Controls.Border; $sep.Height = 1; $sep.Background = Brush '#33FFFFFF'; $sep.Margin = [System.Windows.Thickness]::new(0, 16, 0, 14)
    $root.Children.Add($sep) | Out-Null

    $grid = New-Object System.Windows.Controls.Grid
    for ($i = 0; $i -lt 3; $i++) { $grid.ColumnDefinitions.Add((New-Object System.Windows.Controls.ColumnDefinition -Property @{ Width = [System.Windows.GridLength]::new(1, [System.Windows.GridUnitType]::Star) })) }
    for ($r = 0; $r -lt 2; $r++) { $grid.RowDefinitions.Add((New-Object System.Windows.Controls.RowDefinition)) }
    $cells = @(
        @('HUMIDITY', $humidity), @('WIND', $(if ($wind) { $wind } else { '—' })), @('PRESSURE', $(if ($pressure) { $pressure } else { '—' })),
        @('VISIBILITY', $(if ($visibility) { $visibility } else { '—' })), @('DEW POINT', $(if ($dew) { $dew } else { '—' })), @('CLOUD COVER', $cloud)
    )
    for ($i = 0; $i -lt 6; $i++) {
        $cell = New-Object System.Windows.Controls.StackPanel; $cell.Margin = [System.Windows.Thickness]::new(0, 3, 12, 5)
        $cell.Children.Add((T $cells[$i][0] 8 ([System.Windows.FontWeights]::Bold) '#FF7F93A8')) | Out-Null
        $cell.Children.Add((T ([string]$cells[$i][1]) 12 $null '#FFF2F7FC')) | Out-Null
        [System.Windows.Controls.Grid]::SetColumn($cell, ($i % 3)); [System.Windows.Controls.Grid]::SetRow($cell, [Math]::Floor($i / 3))
        $grid.Children.Add($cell) | Out-Null
    }
    $root.Children.Add($grid) | Out-Null

    $hourTitle = T 'NEXT HOURS' 9 ([System.Windows.FontWeights]::Bold) '#FF7F93A8'; $hourTitle.Margin = [System.Windows.Thickness]::new(0, 12, 0, 6)
    $root.Children.Add($hourTitle) | Out-Null
    $hours = New-Object System.Windows.Controls.StackPanel; $hours.Orientation = 'Horizontal'
    $hourly = @(); try { $hourly = @($j.weather.hourly) } catch { }
    foreach ($h in ($hourly | Select-Object -First 8)) {
        $c = New-Object System.Windows.Controls.Border; $c.Width = 72; $c.Height = 78; $c.Margin = [System.Windows.Thickness]::new(0, 0, 7, 0)
        $c.CornerRadius = [System.Windows.CornerRadius]::new(9); $c.Background = Brush '#22FFFFFF'; $c.Padding = [System.Windows.Thickness]::new(7, 6, 7, 6)
        $cs = New-Object System.Windows.Controls.StackPanel
        $cs.Children.Add((T ([string]$h.label) 8 $null '#FFB9C7D8')) | Out-Null
        $cs.Children.Add((T ([string]$h.glyph) 18 $null '#FFFFFFFF')) | Out-Null
        $cs.Children.Add((T ([string]$h.temp) 11 ([System.Windows.FontWeights]::SemiBold) '#FFF2F7FC')) | Out-Null
        $c.Child = $cs; $hours.Children.Add($c) | Out-Null
    }
    $root.Children.Add($hours) | Out-Null

    $dayTitle = T 'NEXT DAYS' 9 ([System.Windows.FontWeights]::Bold) '#FF7F93A8'; $dayTitle.Margin = [System.Windows.Thickness]::new(0, 12, 0, 6)
    $root.Children.Add($dayTitle) | Out-Null
    $days = New-Object System.Windows.Controls.StackPanel; $days.Orientation = 'Horizontal'
    $daily = @(); try { $daily = @($j.weather.daily) } catch { }
    foreach ($d in ($daily | Select-Object -First 5)) {
        $c = New-Object System.Windows.Controls.Border; $c.Width = 122; $c.Height = 82; $c.Margin = [System.Windows.Thickness]::new(0, 0, 8, 0)
        $c.CornerRadius = [System.Windows.CornerRadius]::new(9); $c.Background = Brush '#22FFFFFF'; $c.Padding = [System.Windows.Thickness]::new(9, 7, 9, 7)
        $cs = New-Object System.Windows.Controls.StackPanel
        $cs.Children.Add((T ([string]$d.day) 9 $null '#FFB9C7D8')) | Out-Null
        $cs.Children.Add((T ([string]$d.glyph) 20 $null '#FFFFFFFF')) | Out-Null
        $cs.Children.Add((T ("{0}  {1}" -f $d.hi, $d.lo) 10 ([System.Windows.FontWeights]::SemiBold) '#FFF2F7FC')) | Out-Null
        $cs.Children.Add((T ("{0}% rain" -f $d.pop) 8 $null '#FF8FA0B3')) | Out-Null
        $c.Child = $cs; $days.Children.Add($c) | Out-Null
    }
    $root.Children.Add($days) | Out-Null

    $foot = New-Object System.Windows.Controls.StackPanel; $foot.Orientation = 'Horizontal'; $foot.Margin = [System.Windows.Thickness]::new(0, 12, 0, 0)
    if ($sun -and $set) { $foot.Children.Add((T "☀ $sun – $set" 9 $null '#FF9FB0C2')) | Out-Null }
    if ($moon) { $m = T "   ☾ $moon" 9 $null '#FF9FB0C2'; $foot.Children.Add($m) | Out-Null }
    if ($alert) { $foot.Children.Add((T "   ⚠ $alert" 9 ([System.Windows.FontWeights]::Bold) '#FFFF9A9F')) | Out-Null }
    if ($updated) { $foot.Children.Add((T "   updated $updated" 8 $null '#FF6F7F96')) | Out-Null }
    $root.Children.Add($foot) | Out-Null

    $content = New-Object System.Windows.Controls.Grid; $content.Children.Add($root) | Out-Null
    $close = New-Object System.Windows.Controls.Button; $close.Content = '✕'; $close.Width = 28; $close.Height = 28
    $close.HorizontalAlignment = 'Right'; $close.VerticalAlignment = 'Top'
    $close.Background = [System.Windows.Media.Brushes]::Transparent; $close.Foreground = Brush '#FFC9D3DF'
    $close.BorderThickness = [System.Windows.Thickness]::new(0); $close.FontSize = 14
    $close.Add_Click({ $modal.Close() }); $content.Children.Add($close) | Out-Null
    $border.Child = $content
    $modal.Content = $border

    $modal.Add_Deactivated({ $modal.Close() })
    $modal.Add_KeyDown({ param($s, $e) if ($e.Key -eq 'Escape') { $modal.Close() } })
    $tb = TaskbarRect
    if ($null -ne $tb) {
        $modal.Left = [Math]::Max(8, ($tb.Left / $tb.Scale) + 6)
        $modal.Top = [Math]::Max(8, ($tb.Top / $tb.Scale) - 552)
    }
    $modal.ShowDialog() | Out-Null
}

$script:panelAvailable = $false
$callback = [Func[int, int, bool]] {
    param($x, $y)
    $tb = TaskbarRect
    if ($null -eq $tb) { return $false }
    $right = $tb.Left + (178 * $tb.Scale)
    if ($x -ge $tb.Left -and $x -le $right -and $y -ge $tb.Top -and $y -le $tb.Bottom) {
        if ($script:panelAvailable) {
            try { Start-Process 'ms-actioncenter:'; return $true } catch { }
        }
        if ($script:modalOpen) { return $false }
        $script:modalOpen = $true
        $dispatcher.BeginInvoke([Action] {
            try { Show-Modal } finally { $script:modalOpen = $false }
        }) | Out-Null
        return $true
    }
    return $false
}

if (-not [ChipClick]::Start($callback)) { throw 'Could not install the mouse hook.' }
[System.Windows.Threading.Dispatcher]::Run()





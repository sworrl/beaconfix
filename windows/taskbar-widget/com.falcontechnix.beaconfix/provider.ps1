$ErrorActionPreference = 'Stop'
try {
    Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class ConsoleHide { [DllImport("user32.dll")] public static extern IntPtr GetConsoleWindow(); [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n); }'
    $consoleWindow = [ConsoleHide]::GetConsoleWindow()
    if ($consoleWindow -ne [IntPtr]::Zero) { [ConsoleHide]::ShowWindow($consoleWindow, 0) | Out-Null }
} catch { }
# The host reads UTF-8 JSON lines. Do not touch InputEncoding: setting it on redirected
# stdin can block PowerShell 5.1 before the protocol loop starts.
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$OutputEncoding = [Text.UTF8Encoding]::new($false)

Add-Type -TypeDefinition @'
using System;
using System.Collections.Concurrent;
using System.Threading;
public static class BeaconFixWidgetInput {
    private static readonly ConcurrentQueue<string> Lines = new ConcurrentQueue<string>();
    private static int started;
    private static volatile bool ended;
    public static bool Ended { get { return ended; } }
    public static void Start() {
        if (Interlocked.Exchange(ref started, 1) != 0) return;
        var t = new Thread(ReadLoop) { IsBackground = true, Name = "BeaconFix widget protocol reader" };
        t.Start();
    }
    public static bool TryRead(out string line) { return Lines.TryDequeue(out line); }
    private static void ReadLoop() {
        try { string line; while ((line = Console.In.ReadLine()) != null) Lines.Enqueue(line); }
        finally { ended = true; }
    }
}
'@

$script:WidgetDirectory = $PSScriptRoot
$script:Instances = @{}
$script:LastSignatures = @{}
$script:ActiveChipPath = ''

function Get-Text {
    param($Object, [string] $Path, [string] $Default = '')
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

function Get-WeatherIconFile {
    param([string] $IconName, [string] $ConditionText, [bool] $IsDay = $true)
    $name = $IconName.ToLowerInvariant()
    $text = $ConditionText.ToLowerInvariant()
    $night = $name.EndsWith('-night') -or (-not $IsDay -and -not $name.EndsWith('-day'))
    if ($name -match 'storm|thunder' -or $text -match 'storm|thunder') { return 'Thunderstorm.png' }
    if ($name -match 'freezing|sleet|hail' -or $text -match 'freezing|sleet|hail') { return 'Freezing-Rain.png' }
    if ($name -match 'snow' -or $text -match 'snow|blizzard|flurr') {
        if ($text -match 'heavy|blizzard') { return 'Heavy-Snow.png' }
        return 'Light-Snow.png'
    }
    if ($name -match 'showers-scattered' -or $name -match 'drizzle' -or $text -match 'drizzle|light rain|shower') { return 'Shower.png' }
    if ($name -match 'showers' -or $name -match 'rain' -or $text -match 'rain') { return 'Rain.png' }
    if ($text -match 'smoke') { return 'Smoke.png' }
    if ($name -match 'fog|haze|mist' -or $text -match 'fog|haze|mist') { return 'Fog.png' }
    if ($name -match 'many-clouds' -or $text -match 'overcast') { return 'Cloudy.png' }
    if ($name -match 'few-clouds' -or $text -match 'mostly clear') {
        if ($night) { return 'Mostly-Clear.png' }
        return 'Partly-Cloudy.png'
    }
    if ($name -match 'clouds' -or $text -match 'cloudy|partly') {
        if ($night) { return 'Mostly-Clear.png' }
        if ($text -match 'mostly cloudy') { return 'Mostly-Cloudy.png' }
        return 'Partly-Cloudy.png'
    }
    if ($name -match 'wind' -or $text -match 'wind') { return 'Windy.png' }
    if ($night) { return 'Clear.png' }
    return 'Sunny.png'
}

function Get-SnapshotPath {
    if (-not [string]::IsNullOrWhiteSpace($env:BEACONFIX_SNAPSHOT)) { return $env:BEACONFIX_SNAPSHOT }
    return Join-Path $env:LOCALAPPDATA 'BeaconFix\widget.json'
}

function Read-BeaconFix {
    $path = Get-SnapshotPath
    try {
        if (-not [IO.File]::Exists($path)) { return $null }
        $raw = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
        if ([string]::IsNullOrWhiteSpace($raw)) { return $null }
        return ConvertFrom-Json -InputObject $raw
    } catch {
        return $null
    }
}

function Convert-HexColor {
    param([string] $Hex)
    $h = $Hex.TrimStart('#')
    try {
        if ($h.Length -eq 8) {
            $r = [Convert]::ToInt32($h.Substring(2, 2), 16)
            $g = [Convert]::ToInt32($h.Substring(4, 2), 16)
            $b = [Convert]::ToInt32($h.Substring(6, 2), 16)
            return [System.Drawing.Color]::FromArgb(255, $r, $g, $b)
        }
        if ($h.Length -eq 6) {
            $r = [Convert]::ToInt32($h.Substring(0, 2), 16)
            $g = [Convert]::ToInt32($h.Substring(2, 2), 16)
            $b = [Convert]::ToInt32($h.Substring(4, 2), 16)
            return [System.Drawing.Color]::FromArgb(255, $r, $g, $b)
        }
    } catch { }
    return [System.Drawing.Color]::White
}

function Render-ChipImage {
    param(
        [string] $IconPath,
        [string] $TempText,
        [string] $ConditionText,
        [string] $PlaceText,
        [string] $TempColorHex,
        [string] $ContentKey
    )
    try {
        Add-Type -AssemblyName System.Drawing
        $dir = Join-Path $env:LOCALAPPDATA 'BeaconFix'
        if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force $dir | Out-Null }

        $sha = [System.Security.Cryptography.SHA256]::Create()
        $hashBytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($ContentKey))
        $sha.Dispose()
        $shortHash = ([BitConverter]::ToString($hashBytes, 0, 6) -replace '-', '').ToLowerInvariant()
        $out = Join-Path $dir ("chip-$shortHash.png")
        if (Test-Path -LiteralPath $out) {
            $script:ActiveChipPath = $out
            return $out
        }

        $S = 3.0
        $w = [int](158 * $S); $h = [int](44 * $S)
        $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $g.Clear([System.Drawing.Color]::Transparent)

        if ($IconPath -and (Test-Path -LiteralPath $IconPath)) {
            $img = [System.Drawing.Image]::FromFile($IconPath)
            $box = [single](28 * $S)
            $iw = [single]$img.Width; $ih = [single]$img.Height
            $ratio = if ($iw -gt 0 -and $ih -gt 0) { [Math]::Min($box / $iw, $box / $ih) } else { 1.0 }
            $dw = $iw * $ratio; $dh = $ih * $ratio
            $dx = [single](6 * $S) + (($box - $dw) / 2)
            $dy = [single](8 * $S) + (($box - $dh) / 2)
            $g.DrawImage($img, $dx, $dy, $dw, $dh)
            $img.Dispose()
        }

        $sfTrim = New-Object System.Drawing.StringFormat
        $sfTrim.FormatFlags = [System.Drawing.StringFormatFlags]::NoWrap
        $sfTrim.Trimming = [System.Drawing.StringTrimming]::EllipsisCharacter

        $tempFont = [System.Drawing.Font]::new('Segoe UI', [single](15 * $S), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        $tempBrush = [System.Drawing.SolidBrush]::new((Convert-HexColor $TempColorHex))
        $tempRect = New-Object System.Drawing.RectangleF([single](40 * $S), [single](3 * $S), [single](114 * $S), [single](20 * $S))
        $g.DrawString($TempText, $tempFont, $tempBrush, $tempRect, $sfTrim)

        $subLine = if ($ConditionText) { $ConditionText } else { $PlaceText }
        $condFont = [System.Drawing.Font]::new('Segoe UI', [single](11 * $S), [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
        $condBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(242, 208, 220, 235))
        $condRect = New-Object System.Drawing.RectangleF([single](40 * $S), [single](23 * $S), [single](114 * $S), [single](17 * $S))
        $g.DrawString($subLine, $condFont, $condBrush, $condRect, $sfTrim)

        $tempFont.Dispose(); $tempBrush.Dispose()
        $condFont.Dispose(); $condBrush.Dispose(); $sfTrim.Dispose()
        $g.Dispose()

        $tmp = "$out.tmp"
        $bmp.Save($tmp, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        Move-Item -LiteralPath $tmp -Destination $out -Force
        $script:ActiveChipPath = $out

        Get-ChildItem $dir -Filter 'chip-*.png' -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -ne $out } |
            Sort-Object LastWriteTime -Descending |
            Select-Object -Skip 5 |
            Remove-Item -Force -ErrorAction SilentlyContinue
        return $out
    } catch {
        return $null
    }
}

function Get-State {
    $snapshot = Read-BeaconFix
    $icon = Join-Path $script:WidgetDirectory 'assets\icon.png'
    if ($null -eq $snapshot) {
        return [ordered]@{
            iconPath = $icon
            line1 = 'BeaconFix · start the app'
            line2 = 'No live snapshot yet'
            place = 'BeaconFix'
            placeShort = 'BeaconFix'
            compactSub = 'Open BeaconFix'
            temp = '--'
            tempColor = '#FFFFFFFF'
            condition = 'Start BeaconFix'
            glyph = '📻'
            weatherIcon = (Join-Path $script:WidgetDirectory 'assets\weather\Sunny.png')
            source = 'BeaconFix desktop app'
            detail = 'Open BeaconFix to collect a location and weather.'
            rain = 'No weather data yet'
            rainColor = '#FF8A8F98'
            alert = ''
            updated = ''
            accent = '#FF00E5FF'
            muted = '#FF9AA9BF'
            bgStart = '#FF08101C'
            bgEnd = '#FF12263A'
            internetTemp = ''
            radioTemp = ''
            radioName = ''
        }
    }

    $place = Get-Text $snapshot 'location.place' 'Current location'
    $city = Get-Text $snapshot 'location.city' ''
    $region = Get-Text $snapshot 'location.region' ''
    $regionMap = @{
        'Alabama'='AL';'Alaska'='AK';'Arizona'='AZ';'Arkansas'='AR';'California'='CA';'Colorado'='CO';'Connecticut'='CT'
        'Delaware'='DE';'District of Columbia'='DC';'Florida'='FL';'Georgia'='GA';'Hawaii'='HI';'Idaho'='ID';'Illinois'='IL'
        'Indiana'='IN';'Iowa'='IA';'Kansas'='KS';'Kentucky'='KY';'Louisiana'='LA';'Maine'='ME';'Maryland'='MD'
        'Massachusetts'='MA';'Michigan'='MI';'Minnesota'='MN';'Mississippi'='MS';'Missouri'='MO';'Montana'='MT'
        'Nebraska'='NE';'Nevada'='NV';'New Hampshire'='NH';'New Jersey'='NJ';'New Mexico'='NM';'New York'='NY'
        'North Carolina'='NC';'North Dakota'='ND';'Ohio'='OH';'Oklahoma'='OK';'Oregon'='OR';'Pennsylvania'='PA'
        'Rhode Island'='RI';'South Carolina'='SC';'South Dakota'='SD';'Tennessee'='TN';'Texas'='TX';'Utah'='UT'
        'Vermont'='VT';'Virginia'='VA';'Washington'='WA';'West Virginia'='WV';'Wisconsin'='WI';'Wyoming'='WY'
        'Alberta'='AB';'British Columbia'='BC';'Manitoba'='MB';'New Brunswick'='NB';'Newfoundland and Labrador'='NL'
        'Nova Scotia'='NS';'Ontario'='ON';'Prince Edward Island'='PE';'Quebec'='QC';'Saskatchewan'='SK'
    }
    $cityShort = $city -replace '(?i)\s+Charter\s+Township$', ' Twp' -replace '(?i)\s+Township$', ' Twp' -replace '(?i)\s+Borough$', ' Boro'
    $regionShort = if ($regionMap.ContainsKey($region)) { $regionMap[$region] } elseif ($region.Length -le 3 -and $region.Length -gt 0) { $region.ToUpperInvariant() } elseif ($region -match '\s') { (($region -split '\s+') | ForEach-Object { $_.Substring(0,1).ToUpperInvariant() }) -join '' } else { $region }
    $placeShort = if ($cityShort -and $regionShort) { "$cityShort, $regionShort" } elseif ($cityShort) { $cityShort } else { $place }
    $temp = Get-Text $snapshot 'weather.current.temp' '--'
    $condition = Get-Text $snapshot 'weather.current.condition' 'Weather unavailable'
    $glyph = Get-Text $snapshot 'weather.current.glyph' ''
    $iconName = Get-Text $snapshot 'weather.current.icon' ''
    $isDay = $true; try { if ($null -ne $snapshot.weather.isDay) { $isDay = [bool]$snapshot.weather.isDay } } catch { }
    $weatherIcon = Join-Path $script:WidgetDirectory ("assets\weather\" + (Get-WeatherIconFile $iconName $condition $isDay))
    $sourceName = Get-Text $snapshot 'weather.provider' 'BeaconFix'
    $updated = Get-Text $snapshot 'weather.updated' ''
    $stale = $false; try { $stale = [bool]$snapshot.weather.stale } catch { }
    $offline = $false; try { $offline = [bool]$snapshot.weather.offline } catch { }
    $rain = Get-Text $snapshot 'weather.rain.short' ''
    $rainText = Get-Text $snapshot 'weather.rain.text' ''
    $rainColor = Get-Text $snapshot 'weather.rain.color' '#FF5FB760'
    $alert = ''
    try {
        if ($null -ne $snapshot.weather.alerts -and @($snapshot.weather.alerts).Count -gt 0) {
            $alert = 'ALERT ' + [string]$snapshot.weather.alerts[0].event
        }
    } catch { }
    $wind = Get-Text $snapshot 'weather.current.wind' ''
    $humidity = Get-Text $snapshot 'weather.current.humidity' ''
    $pressure = Get-Text $snapshot 'weather.current.pressure' ''
    $detail = @()
    if ($wind) { $detail += "Wind $wind" }
    if ($humidity) { $detail += "$humidity% RH" }
    if ($pressure) { $detail += $pressure }
    $detailText = ($detail -join ' - ')
    $source = $sourceName
    if ($offline) { $source += ' - offline' }
    if ($stale) { $source += ' - stale' }
    if ($updated) { $source += " - $updated" }

    $netTemp = ''; $radioTemp = ''; $radioName = ''
    try {
        foreach ($s in @($snapshot.weather.sources)) {
            if ($null -eq $s) { continue }
            if ([string]$s.kind -eq 'internet') { $netTemp = [string]$s.temp }
            elseif ([string]$s.kind -eq 'radio') { $radioTemp = [string]$s.temp; $radioName = [string]$s.name }
        }
    } catch { }

    $line1 = if ($glyph) { "$glyph $temp  $condition" } else { "$temp  $condition" }
    $line2 = $place
    if ($netTemp -and $radioTemp -and $netTemp -ne $radioTemp) { $line2 += " - Net $netTemp / NWR $radioTemp" }
    elseif ($radioTemp -and -not $netTemp) { $line2 += " - NWR $radioTemp" }
    if ($rain) { $line2 += " - $rain" }
    elseif ($alert) { $line2 += " - $alert" }

    $tempValue = 70.0; try { $tempValue = [double]$snapshot.weather.current.tempValue } catch { }
    $tempColor = '#FFFFFFFF'
    if ($tempValue -le 20) { $tempColor = '#FF7FB8FF' }
    elseif ($tempValue -le 32) { $tempColor = '#FF9FD2FF' }
    elseif ($tempValue -le 45) { $tempColor = '#FF9BE7FF' }
    elseif ($tempValue -le 60) { $tempColor = '#FF9BE8C6' }
    elseif ($tempValue -le 72) { $tempColor = '#FFFFD98A' }
    elseif ($tempValue -le 84) { $tempColor = '#FFFFB067' }
    elseif ($tempValue -le 95) { $tempColor = '#FFFF8A5B' }
    else { $tempColor = '#FFFF6B6B' }
    $bgStart = '#FF071E33'; $bgEnd = '#FF0B3550'
    if ($alert) { $bgStart = '#FF2A0B12'; $bgEnd = '#FF120A16' }
    elseif ($rainColor -and $rainColor -notmatch '8a8f98') { $bgStart = '#FF082033'; $bgEnd = '#FF0B3A4A' }
    elseif ($tempValue -ge 90) { $bgStart = '#FF3A1608'; $bgEnd = '#FF2A1B08' }
    elseif ($tempValue -le 35) { $bgStart = '#FF071A2E'; $bgEnd = '#FF0E2A44' }

    $compactSub = $placeShort
    if ($alert) { $compactSub = "$placeShort · $alert" }
    elseif ($rain) { $compactSub = "$placeShort · $rain" }

    return [ordered]@{
        iconPath = $weatherIcon
        line1 = $line1
        line2 = $line2
        place = $place
        placeShort = $placeShort
        compactSub = $compactSub
        temp = $temp
        tempColor = $tempColor
        condition = $condition
        glyph = $glyph
        weatherIcon = $weatherIcon
        source = $source
        detail = $detailText
        rain = $(if ($rainText) { $rainText } else { 'Nowcast unavailable' })
        rainColor = $rainColor
        alert = $alert
        updated = $(if ($updated) { "updated $updated" } else { '' })
        accent = $(if ($rainColor -match '^#') { $rainColor } else { '#FF00E5FF' })
        muted = '#FF9AA9BF'
        bgStart = $bgStart
        bgEnd = $bgEnd
        internetTemp = $netTemp
        radioTemp = $radioTemp
        radioName = $radioName
    }
}

function Publish-Snapshots {
    param([bool] $Force)
    $state = Get-State
    foreach ($key in @($script:Instances.Keys)) {
        $signature = @($state.temp, $state.condition, $state.weatherIcon, $state.rain, $state.alert, $state.compactSub) -join '|'
        if (-not $Force -and $script:LastSignatures[$key] -eq $signature) {
            continue
        }
        $script:LastSignatures[$key] = $signature
        [ordered]@{
            type = 'snapshot'
            instanceId = [string]$key
            status = 'ok'
            data = $state
        } | ConvertTo-Json -Compress -Depth 8 | ForEach-Object {
            [Console]::Out.WriteLine($_)
            [Console]::Out.Flush()
        }
    }
}

function Set-Instances {
    param($Message)
    $next = @{}
    foreach ($instance in @($Message.instances)) {
        if ($null -ne $instance -and -not [string]::IsNullOrWhiteSpace([string]$instance.instanceId)) {
            $next[[string]$instance.instanceId] = $true
        }
    }
    $script:Instances = $next
}

[BeaconFixWidgetInput]::Start()
$shutdown = $false
$force = $true
$nextPoll = [datetime]::UtcNow

while (-not $shutdown) {
    $line = $null
    while ([BeaconFixWidgetInput]::TryRead([ref]$line)) {
        try {
            $message = $line | ConvertFrom-Json
            switch ([string]$message.type) {
                'initialize' {
                    $script:WidgetDirectory = [string]$message.widgetDirectory
                    Set-Instances $message
                    $force = $true
                    $nextPoll = [datetime]::UtcNow
                }
                'instancesChanged' {
                    Set-Instances $message
                    $force = $true
                }
                'action' {
                    $exe = Join-Path $env:LOCALAPPDATA 'BeaconFix\BeaconFix.Desktop.exe'
                    if (Test-Path -LiteralPath $exe) {
                        if ([string]$message.action -eq 'openApp') {
                            Start-Process -FilePath $exe -ArgumentList '--weather'
                        }
                        elseif ([string]$message.action -eq 'openRadar') {
                            Start-Process -FilePath $exe -ArgumentList '--radar'
                        }
                    }
                }
                'shutdown' { $shutdown = $true }
            }
        } catch {
            [Console]::Error.WriteLine('BeaconFix widget input failed: ' + $_.Exception.Message)
        }
    }
    if ([BeaconFixWidgetInput]::Ended -and $null -eq $line) { break }

    if (-not $shutdown -and [datetime]::UtcNow -ge $nextPoll) {
        try { Publish-Snapshots $force; $force = $false }
        catch { [Console]::Error.WriteLine('BeaconFix widget publish failed: ' + $_.Exception.Message) }
        $nextPoll = [datetime]::UtcNow.AddSeconds(30)
    }
    Start-Sleep -Milliseconds 100
}








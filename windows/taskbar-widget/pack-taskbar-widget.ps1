# Packages the BeaconFix Weather community widget for Taskbar Widgets.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot          # ...\beaconfix\windows
$repo = Split-Path -Parent $root
$package = Join-Path $root 'taskbar-widget\com.falcontechnix.beaconfix'
$dist = Join-Path $repo 'dist\windows-widget'
$out = Join-Path $dist 'com.falcontechnix.beaconfix.twidget'

if (-not (Test-Path (Join-Path $package 'widget.json'))) {
    throw "Widget package not found at $package"
}
New-Item -ItemType Directory -Force $dist | Out-Null
if (Test-Path $out) { Remove-Item -Force $out }
$twdev = Join-Path $env:LOCALAPPDATA 'Programs\TaskbarWidgets\twdev.exe'
if (Test-Path $twdev) {
    & $twdev validate $package
    if ($LASTEXITCODE -ne 0) { throw "twdev validate failed ($LASTEXITCODE)" }
    & $twdev pack $package $out
    if ($LASTEXITCODE -eq 0 -and (Test-Path $out)) {
        Write-Host "Built $out"
        return
    }
}
$zipTemp = "$out.zip"
if (Test-Path $zipTemp) { Remove-Item -Force $zipTemp }
Compress-Archive -Path (Join-Path $package '*') -DestinationPath $zipTemp -CompressionLevel Optimal
Move-Item -LiteralPath $zipTemp -Destination $out -Force
Write-Host "Built $out"

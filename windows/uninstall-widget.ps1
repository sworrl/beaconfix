# Removes the BeaconFix widget package and the per-user desktop install.
[CmdletBinding()]
param([switch]$KeepDesktop)

$ErrorActionPreference = 'Continue'
$pkg = Get-AppxPackage -Name 'FalconTechnix.BeaconFix.Widget' -ErrorAction SilentlyContinue
if ($pkg) {
    Remove-AppxPackage -Package $pkg.PackageFullName
    Write-Host 'Removed the BeaconFix widget package.'
}
else {
    Write-Host 'BeaconFix widget package was not installed.'
}

if (-not $KeepDesktop) {
    $local = Join-Path $env:LOCALAPPDATA 'BeaconFix'
    if (Test-Path $local) {
        Remove-Item -Recurse -Force $local
        Write-Host "Removed $local"
    }
}

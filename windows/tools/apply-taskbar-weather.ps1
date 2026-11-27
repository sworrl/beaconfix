# Applies the BeaconFix taskbar-weather preference. No cmd window, no scheduled tasks.
# Explorer is only restarted when explicitly asked: -RestartExplorer.
[CmdletBinding()]
param([switch]$RestartExplorer)

$ErrorActionPreference = 'Stop'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
Set-ItemProperty -Path $key -Name 'TaskbarDa' -Value 0 -Type DWord -Force
Write-Host 'TaskbarDa = 0 (Microsoft Widgets button hidden).'

if ($RestartExplorer) {
    Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
    if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }
    Write-Host 'Explorer restarted.'
} else {
    Write-Host 'Explorer not restarted. Pass -RestartExplorer when you are ready for it.'
}

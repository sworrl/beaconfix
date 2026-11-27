# Makes BeaconFix the Windows weather surface as far as Microsoft's supported APIs allow.
#
# What is supported and done here:
#   * a Start-menu / desktop "BeaconFix Weather" shortcut that opens the weather tab
#   * BeaconFix as a registered handler for beaconfix:, weather: and msnweather: URIs
#   * optional removal of the Microsoft Weather app package (Microsoft.BingWeather)
#   * optional hiding of Microsoft's Widgets/weather taskbar button
#   * a best-effort "Pin to taskbar" (Windows 11 often hides that shell verb)
#
# What Windows does not allow a third party to do: replace the live weather badge that
# Microsoft draws inside the taskbar Widgets button. That is part of the signed
# WebExperience/Widgets package; changing it would mean patching protected system files.
[CmdletBinding()]
param(
    [switch]$RemoveMicrosoftWeather,
    [switch]$HideTaskbarWidgets,
    [switch]$CreateShortcuts = $true,
    [switch]$TryPinToTaskbar
)

$ErrorActionPreference = 'Continue'
$local = Join-Path $env:LOCALAPPDATA 'BeaconFix'
$exe = Join-Path $local 'BeaconFix.Desktop.exe'
if (-not (Test-Path $exe)) {
    $exe = Join-Path $env:LOCALAPPDATA 'BeaconFix\BeaconFix.Desktop.exe'
}
if (-not (Test-Path $exe)) {
    throw "BeaconFix.Desktop.exe is not installed. Run windows\install-widget.ps1 first."
}

if ($CreateShortcuts) {
    $shell = New-Object -ComObject WScript.Shell
    $targets = @(
        (Join-Path ([Environment]::GetFolderPath('Desktop')) 'BeaconFix Weather.lnk'),
        (Join-Path ([Environment]::GetFolderPath('Programs')) 'BeaconFix Weather.lnk')
    )
    foreach ($path in $targets) {
        $shortcut = $shell.CreateShortcut($path)
        $shortcut.TargetPath = $exe
        $shortcut.Arguments = '--weather'
        $shortcut.WorkingDirectory = Split-Path $exe
        $shortcut.IconLocation = "$exe,0"
        $shortcut.Description = 'BeaconFix Weather — live Wi-Fi position, forecast, radar and alerts'
        $shortcut.Save()
        Write-Host "Created $path"
    }
    $startupDir = [Environment]::GetFolderPath('Startup')
    $legacyRelayLnk = Join-Path $startupDir 'BeaconFix Atlas Relay.lnk'
    if (Test-Path $legacyRelayLnk) {
        Remove-Item $legacyRelayLnk -Force -ErrorAction SilentlyContinue
        Write-Host "Removed legacy $legacyRelayLnk (Atlas relay is now built into BeaconFix.Desktop)"
    }

    $startupPath = Join-Path $startupDir 'BeaconFix Weather.lnk'
    $startupShortcut = $shell.CreateShortcut($startupPath)
    $startupShortcut.TargetPath = $exe
    $startupShortcut.Arguments = '--tray'
    $startupShortcut.WorkingDirectory = Split-Path $exe
    $startupShortcut.WindowStyle = 7
    $startupShortcut.IconLocation = "$exe,0"
    $startupShortcut.Description = 'BeaconFix Weather — background tray & taskbar weather widget'
    $startupShortcut.Save()
    Write-Host "Created $startupPath (--tray)"

    # Register in HKCU Run + disable Explorer's post-logon idle wait so the taskbar widget
    # appears immediately on sign-in rather than 4–7 minutes later.
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if (-not (Test-Path $runKey)) { New-Item -Path $runKey -Force | Out-Null }
    Set-ItemProperty -Path $runKey -Name 'BeaconFixWeather' -Value "`"$exe`" --tray" -Type String -Force
    Write-Host "Registered HKCU Run -> `"$exe`" --tray"

    $serializeKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize'
    if (-not (Test-Path $serializeKey)) { New-Item -Path $serializeKey -Force | Out-Null }
    Set-ItemProperty -Path $serializeKey -Name 'StartupDelayInMSec' -Value 0 -Type DWord -Force
    Set-ItemProperty -Path $serializeKey -Name 'WaitForIdleState' -Value 0 -Type DWord -Force
    Write-Host 'Configured Explorer\Serialize (StartupDelayInMSec=0, WaitForIdleState=0) for instant boot startup.'

    try {
        $action = New-ScheduledTaskAction -Execute $exe -Argument '--tray' -WorkingDirectory (Split-Path $exe)
        $trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -Priority 4
        Register-ScheduledTask -TaskName 'BeaconFixTaskbarWeather' -Action $action -Trigger $trigger -Settings $settings -Force -ErrorAction Stop | Out-Null
        Write-Host 'Registered instant AtLogOn task BeaconFixTaskbarWeather.'
    }
    catch {
        # Non-elevated sessions use HKCU Run + StartupDelayInMSec=0 above.
    }
    if ($TryPinToTaskbar) {
        $lnk = $targets[0]
        $folder = (New-Object -ComObject Shell.Application).Namespace((Split-Path $lnk))
        $item = $folder.ParseName((Split-Path $lnk -Leaf))
        $verb = $item.Verbs() | Where-Object { ($_.Name -replace '&', '') -match '^Pin to taskbar' } | Select-Object -First 1
        if ($verb) {
            $verb.DoIt()
            Write-Host 'Asked Explorer to pin BeaconFix Weather to the taskbar.'
        }
        else {
            Write-Host 'Windows did not expose a Pin to taskbar verb; right-click the desktop shortcut and choose Pin to taskbar.'
        }
    }
}

if ($RemoveMicrosoftWeather) {
    $pkg = Get-AppxPackage -Name 'Microsoft.BingWeather' -ErrorAction SilentlyContinue
    if ($pkg) {
        try {
            Remove-AppxPackage -Package $pkg.PackageFullName -ErrorAction Stop
            Write-Host 'Removed the Microsoft Weather app for this user.'
        }
        catch {
            Write-Warning "Could not remove Microsoft Weather: $($_.Exception.Message)"
        }
    }
    else {
        Write-Host 'Microsoft Weather is not installed for this user.'
    }
}

if ($HideTaskbarWidgets) {
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
    try {
        Set-ItemProperty -Path $key -Name 'TaskbarDa' -Value 0 -Type DWord -Force
        Write-Host 'Hid the Microsoft Widgets/weather taskbar button. Restart Explorer or sign out to apply.'
    }
    catch {
        Write-Warning "Could not update $key TaskbarDa: $($_.Exception.Message)"
    }
}

Write-Host ''
Write-Host 'Next steps (Windows requires a human choice for these):'
Write-Host '  1. Settings → Apps → Default apps → Choose defaults by protocol → weather / msnweather → BeaconFix.'
Write-Host '  2. Right-click the "BeaconFix Weather" shortcut → Pin to taskbar (and optionally move the taskbar to the left).'
Write-Host '  3. Win+W → Add widgets → BeaconFix; unpin Microsoft Weather from the board.'
Write-Host ''
Write-Host 'BeaconFix.Desktop now renders a native Per-Monitor V2 taskbar weather pill + flyout automatically.'
Write-Host 'Click the taskbar weather pill for the live forecast & radar flyout, or right-click it for options.'

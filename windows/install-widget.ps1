# Installs the BeaconFix Windows desktop app and the Windows 11 Widgets-board provider.
# No administrator rights are needed for a per-user (sideload / loose-layout) install.
[CmdletBinding()]
param(
    [switch]$SkipDesktop,
    [switch]$SkipWidget,
    [switch]$StartApp
)

$ErrorActionPreference = 'Stop'
$windows = $PSScriptRoot
$repo = Split-Path -Parent $windows
$dist = Join-Path $repo 'dist\windows-widget'
$local = Join-Path $env:LOCALAPPDATA 'BeaconFix'
$dotnet = Join-Path $repo '.tools\dotnet\dotnet.exe'
$toolRoots = @(
    (Join-Path $repo '.tools'),
    (Join-Path $env:USERPROFILE 'OneDrive - Falcon Technix\Documents\GitHub\beaconfix\.tools')
) | Where-Object { Test-Path $_ }
$sdkDll = $toolRoots |
    ForEach-Object { Get-ChildItem (Join-Path $_ 'dotnet\sdk') -Directory -ErrorAction SilentlyContinue } |
    Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName 'dotnet.dll' } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1
$activeToolRoot = if ($sdkDll) { Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $sdkDll)) } else { Join-Path $repo '.tools' }
$sysDotnet = 'C:\Program Files\dotnet\dotnet.exe'

function Invoke-DotnetTool {
    if ((Test-Path $sysDotnet) -and $sdkDll) {
        $env:DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR = Join-Path $activeToolRoot 'dotnet'
        $env:MSBuildSDKsPath = Join-Path (Split-Path -Parent $sdkDll) 'Sdks'
        $packsDir = Join-Path $activeToolRoot 'dotnet\packs'
        if (Test-Path $packsDir) {
            & $sysDotnet $sdkDll @args "-p:NetCoreTargetingPackRoot=$packsDir"
        }
        else {
            & $sysDotnet $sdkDll @args
        }
        return
    }
    if (Test-Path $dotnet) {
        & $dotnet @args
        return
    }
    & dotnet @args
}

# Keep dotnet/MSBuild caches inside the checkout; some locked-down profiles deny the
# per-user MSBuild temp directory.
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_HOME = Join-Path $repo '.tools\home'
$env:APPDATA = Join-Path $repo '.tools\appdata'
$env:NUGET_PACKAGES = if (Test-Path (Join-Path $activeToolRoot 'nuget')) { Join-Path $activeToolRoot 'nuget' } else { Join-Path $repo '.tools\nuget' }
$env:TEMP = Join-Path $repo '.tools\temp'
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Force $env:DOTNET_CLI_HOME, $env:APPDATA, $env:NUGET_PACKAGES, $env:TEMP | Out-Null

if (-not $SkipDesktop) {
    Write-Host 'Publishing the desktop app (self-contained)…'
    Invoke-DotnetTool publish (Join-Path $windows 'BeaconFix.Desktop\BeaconFix.Desktop.csproj') `
        -c Release -r win-x64 --self-contained true -o (Join-Path $dist 'desktop') -v minimal -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw "Desktop publish failed ($LASTEXITCODE)" }

    $running = Get-Process -Name 'BeaconFix.Desktop' -ErrorAction SilentlyContinue
    if ($running) {
        $running | Stop-Process -Force -ErrorAction SilentlyContinue
        $running | Wait-Process -Timeout 8 -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 400
    }

    New-Item -ItemType Directory -Force $local | Out-Null
    Copy-Item (Join-Path $dist 'desktop\*') $local -Recurse -Force
    # Keep the checkout's last known state beside the app so a Windows-only machine has an honest fallback.
    $stateFile = Join-Path $repo 'state.json'
    if (-not (Test-Path (Join-Path $local 'state.json')) -and (Test-Path $stateFile)) {
        Copy-Item $stateFile (Join-Path $local 'state.json') -Force
    }
    $installedExe = Join-Path $local 'BeaconFix.Desktop.exe'
    if (Test-Path $installedExe) {
        & $installedExe --export-icons (Join-Path $local 'weather-icons') | Out-Null
        $pkgIcons = Join-Path $windows 'taskbar-widget\com.falcontechnix.beaconfix\assets\weather'
        if (Test-Path $pkgIcons) {
            & $installedExe --export-icons $pkgIcons | Out-Null
        }
    }
    Write-Host "Desktop installed to $local"
}

if (-not $SkipWidget) {
    Write-Host 'Building the widget provider…'
    $buildLog = Join-Path $dist 'widget-build.log'
    & (Join-Path $windows 'build-widget.ps1') -NoSign 2>&1 | Tee-Object -FilePath $buildLog
    if ($LASTEXITCODE -ne 0) { throw "Widget build failed ($LASTEXITCODE); see $buildLog" }

    $layout = Join-Path $dist 'layout'
    $installLayout = Join-Path $local 'widget-package'
    if (Test-Path $installLayout) { Remove-Item -Recurse -Force $installLayout }
    New-Item -ItemType Directory -Force $installLayout | Out-Null
    Copy-Item (Join-Path $layout '*') $installLayout -Recurse -Force

    Write-Host 'Registering the widget provider for this user…'
    try {
        $existing = Get-AppxPackage -Name 'FalconTechnix.BeaconFix.Widget' -ErrorAction SilentlyContinue
        if ($existing) { Remove-AppxPackage -Package $existing.PackageFullName -ErrorAction SilentlyContinue }
        Add-AppxPackage -Register (Join-Path $installLayout 'AppxManifest.xml') -ErrorAction Stop
        Write-Host 'BeaconFix widget registered. Open the Widgets board with Win+W and add BeaconFix.'
    }
    catch {
        Write-Warning "Could not register the widget package: $($_.Exception.Message)"
        Write-Host 'Enable Developer Mode (Settings → System → For developers) and run this script again.'
    }
}

if ($StartApp) {
    $exe = Join-Path $local 'BeaconFix.Desktop.exe'
    if (Test-Path $exe) { Start-Process $exe }
}

# The optional taskbar package is always built next to the MSIX; installing it is a
# deliberate action in Taskbar Widgets Settings (it is a private-XAML beta runtime).
if (Test-Path (Join-Path $windows 'taskbar-widget\pack-taskbar-widget.ps1')) {
    & (Join-Path $windows 'taskbar-widget\pack-taskbar-widget.ps1')
}

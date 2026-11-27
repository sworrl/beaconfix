# Builds the BeaconFix Windows 11 widget provider and packs a signed MSIX.
# Everything is repo-local; it does not require Visual Studio.
[CmdletBinding()]
param(
    [switch]$NoSign,
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot                       # ...\beaconfix\windows
$repo = Split-Path -Parent $root            # ...\beaconfix
$project = Join-Path $root 'BeaconFix.Widget\BeaconFix.Widget.csproj'
$out = Join-Path $root "BeaconFix.Widget\bin\$Configuration\net8.0-windows10.0.18362.0\win-x64"
$dist = Join-Path $repo 'dist\windows-widget'
$layout = Join-Path $dist 'layout'
$package = Join-Path $dist 'BeaconFix.Widget.msix'

$dotnet = Join-Path $repo '.tools\dotnet\dotnet.exe'
$sdkDll = Get-ChildItem (Join-Path $repo '.tools\dotnet\sdk') -Directory -ErrorAction SilentlyContinue |
    Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName 'dotnet.dll' } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1
$sysDotnet = 'C:\Program Files\dotnet\dotnet.exe'

function Invoke-DotnetTool {
    if ((Test-Path $sysDotnet) -and $sdkDll) {
        $env:MSBuildSDKsPath = Join-Path (Split-Path -Parent $sdkDll) 'Sdks'
        & $sysDotnet $sdkDll @args
        return
    }
    if (Test-Path $dotnet) {
        & $dotnet @args
        return
    }
    & dotnet @args
}

$makeappx = Get-ChildItem (Join-Path $repo '.tools\pkg-buildtools\bin') -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1 -ExpandProperty FullName
if (-not $makeappx) { throw 'makeappx.exe not found. Run tools\fetch-toolchain.ps1 first.' }
$signtool = Get-ChildItem (Join-Path $repo '.tools\pkg-buildtools\bin') -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1 -ExpandProperty FullName

# Isolated dotnet environment (also works when the sandbox blocks the user profile).
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_HOME = Join-Path $repo '.tools\home'
$env:APPDATA = Join-Path $repo '.tools\appdata'
$env:USERPROFILE = Join-Path $repo '.tools\userprofile'
$env:NUGET_PACKAGES = Join-Path $repo '.tools\nuget'
$env:TEMP = Join-Path $repo '.tools\temp'
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Force $env:TEMP | Out-Null

Write-Host "Building $project ($Configuration)…"
if (-not (Test-Path (Join-Path $root 'assets\beaconfix.ico'))) {
    & (Join-Path $root 'tools\Generate-BeaconFixAssets.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Could not generate BeaconFix icons.' }
}
Invoke-DotnetTool build $project -c $Configuration -v minimal -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }

if (Test-Path $layout) { Remove-Item -Recurse -Force $layout }
New-Item -ItemType Directory -Force $layout | Out-Null
Get-ChildItem $out -File | Where-Object { $_.Extension -notin '.pdb', '.xml' -and $_.Name -notlike '*.build.appxrecipe' } |
    Copy-Item -Destination $layout
Copy-Item (Join-Path $root 'BeaconFix.Widget\Assets') $layout -Recurse
Copy-Item (Join-Path $root 'BeaconFix.Widget\ProviderAssets') $layout -Recurse
Copy-Item (Join-Path $root 'BeaconFix.Widget\Public') $layout -Recurse
Copy-Item (Join-Path $out 'AppxManifest.xml') $layout

New-Item -ItemType Directory -Force $dist | Out-Null
if (Test-Path $package) { Remove-Item -Force $package }
Write-Host 'Packing MSIX…'
& $makeappx pack /d $layout /p $package /o
if ($LASTEXITCODE -ne 0) { throw "makeappx failed ($LASTEXITCODE)" }

if (-not $NoSign) {
    $certPath = Join-Path $dist 'BeaconFix.Widget.pfx'
    $password = 'beaconfix-dev'
    if (-not (Test-Path $certPath)) {
        Write-Host 'Creating a self-signed developer certificate…'
        & (Join-Path $PSScriptRoot 'tools\make-dev-cert.ps1') -PfxPath $certPath -CerPath (Join-Path $dist 'BeaconFix.Widget.cer') -Password $password
        if ($LASTEXITCODE -ne 0) { throw 'Could not create the developer certificate.' }
    }
    if (-not $signtool) { throw 'signtool.exe not found.' }
    Write-Host 'Signing MSIX…'
    & $signtool sign /fd SHA256 /f $certPath /p $password $package
    if ($LASTEXITCODE -ne 0) { throw "signtool failed ($LASTEXITCODE)" }
}

Write-Host "Built $package"


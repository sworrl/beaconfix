# Builds libbeaconfix_core.so for Android arm64-v8a and armeabi-v7a using NDK 26
$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Repo = Split-Path -Parent $Root
$NdkBin = "C:\Android\sdk\ndk\26.1.10909125\toolchains\llvm\prebuilt\windows-x86_64\bin"

if (-not (Test-Path "$NdkBin\aarch64-linux-android26-clang.cmd")) {
    throw "NDK clang linker not found at $NdkBin"
}

$RemapFlags = "--remap-path-prefix=$env:USERPROFILE=/user --remap-path-prefix=$Repo=/src"
if ($env:CARGO_HOME) { $RemapFlags += " --remap-path-prefix=$env:CARGO_HOME=/cargo" }

$env:CARGO_TARGET_AARCH64_LINUX_ANDROID_LINKER = "$NdkBin\aarch64-linux-android26-clang.cmd"
$env:CARGO_TARGET_AARCH64_LINUX_ANDROID_RUSTFLAGS = "-C link-arg=-Wl,-z,max-page-size=16384 $RemapFlags"
$env:CC_aarch64_linux_android = "$NdkBin\aarch64-linux-android26-clang.cmd"
$env:AR_aarch64_linux_android = "$NdkBin\llvm-ar.exe"

$env:CARGO_TARGET_ARMV7_LINUX_ANDROIDEABI_LINKER = "$NdkBin\armv7a-linux-androideabi26-clang.cmd"
$env:CARGO_TARGET_ARMV7_LINUX_ANDROIDEABI_RUSTFLAGS = "-C link-arg=-Wl,-z,max-page-size=16384 $RemapFlags"
$env:CC_armv7_linux_androideabi = "$NdkBin\armv7a-linux-androideabi26-clang.cmd"
$env:AR_armv7_linux_androideabi = "$NdkBin\llvm-ar.exe"

$Manifest = Join-Path $Root "Cargo.toml"
$TargetDir = Join-Path $Root "target"

Write-Host "Building beaconfix-ffi (arm64-v8a)..."
cargo build --manifest-path $Manifest -p beaconfix-ffi --release --target aarch64-linux-android
if ($LASTEXITCODE -ne 0) { throw "arm64 build failed" }

Write-Host "Building beaconfix-ffi (armeabi-v7a)..."
cargo build --manifest-path $Manifest -p beaconfix-ffi --release --target armv7-linux-androideabi
if ($LASTEXITCODE -ne 0) { throw "armv7 build failed" }

$Arm64Out = Join-Path $Repo "android\app\src\main\jniLibs\arm64-v8a"
$Armv7Out = Join-Path $Repo "android\app\src\main\jniLibs\armeabi-v7a"
New-Item -ItemType Directory -Force -Path $Arm64Out | Out-Null
New-Item -ItemType Directory -Force -Path $Armv7Out | Out-Null

Copy-Item -Force (Join-Path $TargetDir "aarch64-linux-android\release\libbeaconfix_native.so") (Join-Path $Arm64Out "libbeaconfix_native.so")
Copy-Item -Force (Join-Path $TargetDir "armv7-linux-androideabi\release\libbeaconfix_native.so") (Join-Path $Armv7Out "libbeaconfix_native.so")

Get-Item (Join-Path $Arm64Out "libbeaconfix_native.so"), (Join-Path $Armv7Out "libbeaconfix_native.so") | Select-Object FullName, Length
Write-Host "Android native libraries built successfully."

# Builds the native TinyASR library (tinyasr.dll) for Windows x64 and copies it
# into src/TinyVoice.Engine.TinyAsr/runtimes/win-x64/native/.
#
# Prerequisites:
#   - Rust toolchain (rustup / cargo) supporting edition 2024
#   - Either x86_64-pc-windows-gnu (MinGW) or x86_64-pc-windows-msvc toolchain

[CmdletBinding()]
param(
    [switch]$ForceClone,
    [string]$TinyAsrCommit = "fcb04d3b46fde69a6f73461a75567f94d613f0f9"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$TinyAsrDir = Join-Path $PSScriptRoot "tinyasr"
$OutDir = Join-Path $RepoRoot "src\TinyVoice.Engine.TinyAsr\runtimes\win-x64\native"

if ($ForceClone -and (Test-Path $TinyAsrDir)) {
    Remove-Item -Recurse -Force $TinyAsrDir
}

if (-not (Test-Path (Join-Path $TinyAsrDir "Cargo.toml"))) {
    Write-Host "Fetching dkaraush/tinyasr (sparse checkout: include, src)..." -ForegroundColor Cyan
    git clone --depth 1 --filter=blob:none --no-checkout https://github.com/dkaraush/tinyasr.git $TinyAsrDir
    if ($LASTEXITCODE -ne 0) { throw "git clone failed" }
    Push-Location $TinyAsrDir
    try {
        git sparse-checkout init --cone
        git sparse-checkout set include src
        git checkout
        if ($LASTEXITCODE -ne 0) { throw "git checkout failed" }
    } finally {
        Pop-Location
    }
}

Write-Host "Building tinyasr.dll (release, c-api, cdylib)..." -ForegroundColor Cyan
Push-Location $TinyAsrDir
try {
    cargo rustc --lib --release --features c-api --crate-type cdylib
    if ($LASTEXITCODE -ne 0) { throw "cargo rustc failed with exit code $LASTEXITCODE" }
} finally {
    Pop-Location
}

$DllSource = Join-Path $TinyAsrDir "target\release\tinyasr.dll"
if (-not (Test-Path $DllSource)) {
    throw "Expected native DLL not found at $DllSource"
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$DllDest = Join-Path $OutDir "tinyasr.dll"
Copy-Item -Force $DllSource $DllDest

$SizeKB = [math]::Round((Get-Item $DllDest).Length / 1KB, 1)
Write-Host "Successfully built $DllDest ($SizeKB KB)" -ForegroundColor Green

if (Get-Command objdump -ErrorAction SilentlyContinue) {
    Write-Host "Runtime DLL dependencies:" -ForegroundColor DarkGray
    objdump -p $DllDest | Select-String "DLL Name:" | ForEach-Object { "  " + $_.Line.Trim() }
}

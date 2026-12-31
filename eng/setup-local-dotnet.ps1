<#
.SYNOPSIS
    Installs a user-local .NET SDK plus the maui-windows workload, without admin rights.

.DESCRIPTION
    The machine SDK cannot always be updated: installing workloads into
    "C:\Program Files\dotnet" needs elevation, and Visual Studio may ship MAUI packs
    older than the SDK band pinned in global.json. The symptom is restore failing with
    NU1015 (MAUI PackageReference without version) and NETSDK1147 naming the
    maui-tizen workload, even though this Windows-only project never needs tizen:
    the SDK suggests tizen because it is a workload that provides the missing MAUI
    packs. See docs/archive/maui-local-build-plan.md.

    This script installs the SDK version from global.json and the maui-windows
    workload only (no tizen, no android/ios) into a user-local folder using
    Microsoft's dotnet-install.ps1. The machine SDK and Visual Studio are untouched.
    Re-running it is safe: both steps are idempotent.

.PARAMETER InstallDir
    Folder for the user-local SDK. Defaults to "$env:USERPROFILE\.dotnet-alyce".

.EXAMPLE
    .\eng\setup-local-dotnet.ps1
    # then, in the same PowerShell session:
    $env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet-alyce"
    $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
    dotnet build LogAnalyzer.Maui\LogAnalyzer.Maui.csproj -f net10.0-windows10.0.19041.0
#>
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:USERPROFILE '.dotnet-alyce')
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$globalJson = Join-Path $repoRoot 'global.json'
if (-not (Test-Path $globalJson)) {
    throw "global.json not found at $globalJson - run this script from the repository."
}
$sdkVersion = (Get-Content $globalJson -Raw | ConvertFrom-Json).sdk.version
if (-not $sdkVersion) {
    throw "No sdk.version in $globalJson."
}

Write-Host "Installing .NET SDK $sdkVersion into $InstallDir (user-local, no admin)..."
$installer = Join-Path ([System.IO.Path]::GetTempPath()) 'dotnet-install.ps1'
Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer
& $installer -Version $sdkVersion -InstallDir $InstallDir -NoPath

$dotnet = Join-Path $InstallDir 'dotnet.exe'
if (-not (Test-Path $dotnet)) {
    throw "SDK install did not produce $dotnet."
}

Write-Host 'Installing the maui-windows workload only (no tizen)...'
# Run from the repo root so global.json selects the pinned SDK band.
Push-Location $repoRoot
try {
    & $dotnet workload install maui-windows
    if ($LASTEXITCODE -ne 0) { throw "dotnet workload install maui-windows failed ($LASTEXITCODE)." }
    & $dotnet workload list
}
finally {
    Pop-Location
}

Write-Host ''
Write-Host 'Done. To build with this SDK in the current PowerShell session:'
Write-Host "  `$env:DOTNET_ROOT = `"$InstallDir`""
Write-Host '  $env:PATH = "$env:DOTNET_ROOT;$env:PATH"'
Write-Host '  dotnet restore LogAnalyzer.Maui\LogAnalyzer.Maui.csproj --force-evaluate'
Write-Host '  dotnet build LogAnalyzer.Maui\LogAnalyzer.Maui.csproj -f net10.0-windows10.0.19041.0'
Write-Host ''
Write-Host 'The restore also generates LogAnalyzer.Maui\packages.lock.json: commit it and'
Write-Host 'remove the RestorePackagesWithLockFile opt-out in the csproj when it appears.'

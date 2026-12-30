<#
.SYNOPSIS
    Builds and launches the MAUI desktop app in one command, without admin rights.

.DESCRIPTION
    Uses the user-local SDK installed by eng\setup-local-dotnet.ps1
    (%USERPROFILE%\.dotnet-alyce by default): the SDK version pinned in
    global.json plus the maui-windows workload only. If that SDK or the
    workload is missing, the setup script runs first. The machine SDK and
    Visual Studio are untouched, so this also works when Visual Studio ships
    MAUI packs older than the pinned SDK band and the IDE build fails with
    NETSDK1147 naming maui-tizen (see README, "Build from Source").

    After a successful build the app is started detached and its process id
    is printed, so Visual Studio can attach to it for debugging
    (Debug > Attach to Process). Re-running the script is safe.

.PARAMETER Configuration
    Build configuration: Debug (default) or Release.

.PARAMETER BuildOnly
    Build without launching the app.

.PARAMETER InstallDir
    Folder of the user-local SDK. Defaults to "$env:USERPROFILE\.dotnet-alyce",
    matching eng\setup-local-dotnet.ps1.

.EXAMPLE
    .\eng\run-maui.ps1
    # Sets up the local SDK if needed, builds Debug and launches the app.

.EXAMPLE
    .\eng\run-maui.ps1 -Configuration Release -BuildOnly
    # Release build only, no launch.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [switch]$BuildOnly,
    [string]$InstallDir = (Join-Path $env:USERPROFILE '.dotnet-alyce')
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'LogAnalyzer.Maui\LogAnalyzer.Maui.csproj'
if (-not (Test-Path $project)) {
    throw "Project not found at $project - run this script from the repository."
}
$targetFramework = 'net10.0-windows10.0.19041.0'
$dotnet = Join-Path $InstallDir 'dotnet.exe'

function Test-MauiWindowsWorkload {
    if (-not (Test-Path $dotnet)) { return $false }
    Push-Location $repoRoot
    try {
        $list = & $dotnet workload list 2>$null
        return ($LASTEXITCODE -eq 0 -and ($list -match '(?m)^maui-windows\s'))
    }
    finally {
        Pop-Location
    }
}

if (-not (Test-MauiWindowsWorkload)) {
    Write-Host 'User-local SDK or maui-windows workload missing - running eng\setup-local-dotnet.ps1...'
    & (Join-Path $PSScriptRoot 'setup-local-dotnet.ps1') -InstallDir $InstallDir
    if (-not (Test-MauiWindowsWorkload)) {
        throw "maui-windows workload still not available in $InstallDir after setup. See README, 'Build from Source'."
    }
}

# Point this session (and the app process) at the user-local SDK.
$env:DOTNET_ROOT = $InstallDir
$env:PATH = "$InstallDir;$env:PATH"

Write-Host "Building LogAnalyzer.Maui ($Configuration, $targetFramework)..."
Push-Location $repoRoot
try {
    & $dotnet build $project -c $Configuration -f $targetFramework
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed ($LASTEXITCODE). If the error names maui-tizen, the MAUI packs are stale - see README, 'Build from Source'."
    }
}
finally {
    Pop-Location
}

$exe = Join-Path $repoRoot "LogAnalyzer.Maui\bin\$Configuration\$targetFramework\LogAnalyzer.Maui.exe"
if (-not (Test-Path $exe)) {
    throw "Build succeeded but the executable was not found at $exe."
}
Write-Host "Built: $exe"

if ($BuildOnly) {
    Write-Host 'BuildOnly set - not launching.'
    return
}

$process = Start-Process -FilePath $exe -PassThru
Write-Host "Launched AlyCE Log Analyzer (PID $($process.Id))."
Write-Host 'To debug from Visual Studio: Debug > Attach to Process, pick that PID.'

<#
.SYNOPSIS
    Builds all AlyCE Log Analyzer projects, including the MAUI desktop app.

.DESCRIPTION
    The repository has no .sln file, so this script builds each project in turn:
    Core, the web host, the CLI, the tests and the MAUI desktop app.

    It uses the user-local SDK in %USERPROFILE%\.dotnet-alyce when it exists (see
    eng\setup-local-dotnet.ps1). That SDK already has the maui-windows workload at
    the version the repo pins, so the MAUI build works without admin rights and
    without changing environment variables. If the local SDK is missing, it falls
    back to the dotnet found on PATH.

    Nothing is installed, and no files are changed except build output (bin/ and obj/).

.PARAMETER Configuration
    Build configuration: Debug (default) or Release.

.PARAMETER SkipMaui
    Build only the cross-platform projects. Use this when the MAUI workload is not
    available on the machine.

.PARAMETER IncludeBenchmarks
    Also build LogAnalyzer.Benchmarks.

.EXAMPLE
    .\eng\build-solution.ps1

.EXAMPLE
    .\eng\build-solution.ps1 -Configuration Release
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [switch]$SkipMaui,

    [switch]$IncludeBenchmarks
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$localDotnet = Join-Path $env:USERPROFILE '.dotnet-alyce\dotnet.exe'

if (Test-Path $localDotnet) {
    $dotnet = $localDotnet
    Write-Host "Using user-local SDK: $localDotnet" -ForegroundColor Cyan
}
else {
    $found = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $found) {
        throw 'No .NET SDK found. Run eng\setup-local-dotnet.ps1 or install the SDK from global.json.'
    }
    $dotnet = $found.Source
    Write-Host "User-local SDK not found; using $dotnet" -ForegroundColor Yellow
}

# Run from the repo root so global.json selects the pinned SDK band.
Push-Location $repoRoot
try {
    Write-Host "SDK version: $(& $dotnet --version)"

    $projects = @(
        @{ Name = 'LogAnalyzer.Core';  Path = 'LogAnalyzer.Core\LogAnalyzer.Core.csproj';   Args = @() },
        @{ Name = 'LogAnalyzer (web)'; Path = 'LogAnalyzer\LogAnalyzer.csproj';             Args = @() },
        @{ Name = 'LogAnalyzer.Cli';   Path = 'LogAnalyzer.Cli\LogAnalyzer.Cli.csproj';     Args = @() },
        @{ Name = 'LogAnalyzer.Tests'; Path = 'LogAnalyzer.Tests\LogAnalyzer.Tests.csproj'; Args = @() }
    )

    if (-not $SkipMaui) {
        $projects += @{
            Name = 'LogAnalyzer.Maui'
            Path = 'LogAnalyzer.Maui\LogAnalyzer.Maui.csproj'
            Args = @('-f', 'net10.0-windows10.0.19041.0')
        }
    }

    if ($IncludeBenchmarks) {
        $projects += @{ Name = 'LogAnalyzer.Benchmarks'; Path = 'LogAnalyzer.Benchmarks\LogAnalyzer.Benchmarks.csproj'; Args = @() }
    }

    $failed = @()
    $started = Get-Date

    foreach ($project in $projects) {
        Write-Host ''
        Write-Host "=== Building $($project.Name) ($Configuration) ===" -ForegroundColor Cyan
        & $dotnet build $project.Path -c $Configuration @($project.Args)
        if ($LASTEXITCODE -ne 0) {
            $failed += $project.Name
            Write-Host "FAILED: $($project.Name) (exit $LASTEXITCODE)" -ForegroundColor Red
        }
    }

    $elapsed = (Get-Date) - $started
    Write-Host ''
    if ($failed.Count -eq 0) {
        Write-Host "Build succeeded for $($projects.Count) project(s) in $([int]$elapsed.TotalSeconds) s." -ForegroundColor Green
    }
    else {
        Write-Host "Build failed for: $($failed -join ', ')" -ForegroundColor Red
        if (-not $SkipMaui -and $failed -contains 'LogAnalyzer.Maui') {
            Write-Host 'If the error names maui-tizen, the machine MAUI packs are stale. See README, "Build from Source".' -ForegroundColor Yellow
            Write-Host 'Re-run with -SkipMaui to build everything else.' -ForegroundColor Yellow
        }
        exit 1
    }
}
finally {
    Pop-Location
}

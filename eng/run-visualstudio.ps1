<#
.SYNOPSIS
    Opens the AlyCE Log Analyzer solution in Visual Studio with the user-local .NET SDK.

.DESCRIPTION
    Visual Studio builds with the machine-wide .NET SDK, whose MAUI workload can be older
    than the one this project pins, so the build fails with a message that names maui-tizen.
    This script starts Visual Studio with the user-local SDK (installed by
    eng\setup-local-dotnet.ps1 into %USERPROFILE%\.dotnet-alyce) placed first in
    DOTNET_ROOT and PATH, so Visual Studio inherits it. No admin rights are needed.

    Visual Studio is located with vswhere; if that fails, devenv.exe is searched for under
    "C:\Program Files\Microsoft Visual Studio". The machine SDK and Visual Studio are not changed.

    Does not reach Visual Studio's own settings. Whether Visual Studio picks up the
    user-local SDK this way is not verified in every setup: if the build still reports
    maui-tizen, build from the command line instead (see LogAnalyzer.Maui\README.md).

.PARAMETER Solution
    Solution to open. Defaults to LogAnalyzer.Maui\LogAnalyzer.Maui.slnx in the repository.

.PARAMETER InstallDir
    Folder of the user-local SDK. Defaults to "$env:USERPROFILE\.dotnet-alyce".

.PARAMETER WhatIf
    Prints what would run without starting Visual Studio.

.EXAMPLE
    .\eng\run-visualstudio.ps1

.EXAMPLE
    .\eng\run-visualstudio.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$Solution = (Join-Path (Split-Path -Parent $PSScriptRoot) 'LogAnalyzer.Maui\LogAnalyzer.Maui.slnx'),
    [string]$InstallDir = (Join-Path $env:USERPROFILE '.dotnet-alyce')
)

$ErrorActionPreference = 'Stop'

# 1. Locate Visual Studio (devenv.exe).
$devenv = $null
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (Test-Path $vswhere) {
    $devenv = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.CoreEditor `
        -find 'Common7\IDE\devenv.exe' | Select-Object -First 1
}
if (-not $devenv) {
    $devenv = Get-ChildItem -Path (Join-Path $env:ProgramFiles 'Microsoft Visual Studio') -Filter devenv.exe `
        -Recurse -Depth 4 -ErrorAction SilentlyContinue | Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}
if (-not $devenv -or -not (Test-Path $devenv)) {
    throw 'Visual Studio (devenv.exe) was not found. Install Visual Studio or edit this script.'
}

# 2. Check the solution and the user-local SDK.
if (-not (Test-Path $Solution)) {
    throw "Solution not found: $Solution"
}
$localDotnet = Join-Path $InstallDir 'dotnet.exe'
if (-not (Test-Path $localDotnet)) {
    throw "User-local SDK not found at $InstallDir. Run .\eng\setup-local-dotnet.ps1 first."
}

# 3. Start Visual Studio with the user-local SDK first in its environment.
# Set in this process; the started process inherits the values.
$env:DOTNET_ROOT = $InstallDir
$env:PATH = "$InstallDir;$env:PATH"

Write-Host "Visual Studio : $devenv"
Write-Host "Solution      : $Solution"
Write-Host "DOTNET_ROOT   : $env:DOTNET_ROOT"

if ($PSCmdlet.ShouldProcess($Solution, 'Open in Visual Studio')) {
    Start-Process -FilePath $devenv -ArgumentList ('"{0}"' -f $Solution)
}

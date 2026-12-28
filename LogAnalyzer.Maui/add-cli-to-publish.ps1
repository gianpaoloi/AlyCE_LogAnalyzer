<#
.SYNOPSIS
    Adds the alyce-log command-line tool to a published win-x64 app folder, next to LogAnalyzer.Maui.exe.

.DESCRIPTION
    The CLI is published self-contained into a scratch folder, and only what the app folder does not
    already hold is copied in (alyce-log.exe/.dll/.deps.json/.runtimeconfig.json plus any dependency the
    app does not use). Both are built by the same SDK, so they share one copy of the .NET runtime: the
    CLI costs a few hundred KB instead of a second ~100 MB runtime, and needs no sub-folder or setup of
    its own. Existing app files are never overwritten (the app's copies are ReadyToRun-compiled).

.PARAMETER PublishDir
    The app's publish output (the folder containing LogAnalyzer.Maui.exe).

.PARAMETER Version
    Optional version stamped on the CLI (InformationalVersion).
#>
param(
    [Parameter(Mandatory = $true)] [string]$PublishDir,
    [string]$Version
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$cliProject = Join-Path $repoRoot "LogAnalyzer.Cli\LogAnalyzer.Cli.csproj"
$PublishDir = (Resolve-Path -LiteralPath $PublishDir).Path
$scratch = Join-Path ([System.IO.Path]::GetTempPath()) ("alyce-cli-" + [guid]::NewGuid().ToString("N"))

try {
    $publishArgs = @(
        "publish", $cliProject, "-c", "Release", "--runtime", "win-x64", "--self-contained",
        "-p:PublishTrimmed=false", "-p:DebugType=none", "-p:DebugSymbols=false", "-o", $scratch
    )
    if ($Version) { $publishArgs += "-p:InformationalVersion=$Version" }
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for the command-line tool" }

    $added = 0
    foreach ($file in Get-ChildItem -LiteralPath $scratch -Recurse -File) {
        $relative = $file.FullName.Substring($scratch.Length).TrimStart('\')
        $target = Join-Path $PublishDir $relative
        $isCliOwn = $file.Name -like "alyce-log.*"
        if ($isCliOwn -or -not (Test-Path -LiteralPath $target)) {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $target -Force
            $added++
        }
    }
    Write-Host "alyce-log added to $PublishDir ($added files)"
}
finally {
    if (Test-Path -LiteralPath $scratch) { [System.IO.Directory]::Delete($scratch, $true) }
}

$exe = Join-Path $PublishDir "alyce-log.exe"
& $exe --version
if ($LASTEXITCODE -ne 0) { throw "alyce-log.exe --version failed after merging into the app folder" }
& $exe anonymize --help | Out-Null
if ($LASTEXITCODE -ne 0) { throw "alyce-log.exe anonymize --help failed after merging into the app folder" }

<#
.SYNOPSIS
    Builds the Linux/macOS archives of the self-hosted web build for a release.

.DESCRIPTION
    Publishes LogAnalyzer (Blazor Server on loopback) self-contained for linux-x64,
    osx-arm64 and osx-x64, adds the launcher scripts from this folder and the
    command-line tool (cli/ plus the alyce-log launcher), and packs each
    publish output as AlyCE-LogAnalyzer-<version>-<rid>.tar.gz in the output folder.

    Cross-publishing is deliberate: this runs inside the existing Windows release job,
    so the Windows installer/ZIP/winget path keeps its single job, its tag-on-main
    check and its tests-before-publish order. The one thing cross-publishing cannot
    preserve is the Unix executable bit inside the tar; the launcher script chmods
    the server binary before starting it, and the README tells users to start the
    launcher with bash if their extractor dropped the bit from the script itself.

    Writes web-archives.json (name + SHA256 per archive) into the output folder so
    the release-notes step can list the archives and their hashes without
    recomputing them.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string] $Version,
    [string] $OutputDir = "dist-web",
    [string[]] $Rids = @("linux-x64", "osx-arm64", "osx-x64")
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$outputPath = Join-Path $repoRoot $OutputDir
New-Item -ItemType Directory -Force -Path $outputPath | Out-Null

$archives = @()
foreach ($rid in $Rids) {
    $publishDir = Join-Path $repoRoot "LogAnalyzer/bin/Release/net10.0/$rid/publish"
    Write-Host "Publishing web host for $rid..."
    dotnet publish (Join-Path $repoRoot "LogAnalyzer/LogAnalyzer.csproj") `
        -c Release `
        --runtime $rid `
        --self-contained `
        -p:PublishTrimmed=false `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -p:InformationalVersion="$Version"
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $rid" }

    # The command-line tool (alyce-log) rides along in cli/, with a launcher at the archive root.
    # It is a separate self-contained publish so it does not depend on the web host's files.
    Write-Host "Publishing command-line tool for $rid..."
    dotnet publish (Join-Path $repoRoot "LogAnalyzer.Cli/LogAnalyzer.Cli.csproj") `
        -c Release `
        --runtime $rid `
        --self-contained `
        -p:PublishTrimmed=false `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -p:InformationalVersion="$Version" `
        -o (Join-Path $publishDir "cli")
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish (CLI) failed for $rid" }
    Copy-Item (Join-Path $PSScriptRoot "alyce-log") $publishDir

    # Launchers live next to the server binary in the archive.
    Copy-Item (Join-Path $PSScriptRoot "AlyCE-LogAnalyzer.sh") $publishDir
    if ($rid -like "osx-*") {
        # Finder double-click entry point; delegates to the .sh.
        Copy-Item (Join-Path $PSScriptRoot "AlyCE-LogAnalyzer.command") $publishDir
    }

    $archiveName = "AlyCE-LogAnalyzer-$Version-$rid.tar.gz"
    $archivePath = Join-Path $outputPath $archiveName
    if (Test-Path -LiteralPath $archivePath) { Remove-Item -LiteralPath $archivePath }

    # tar.exe ships with Windows 10+ and with every Linux/macOS; -C keeps the
    # archive rooted at the publish folder's contents, not at an absolute path.
    tar -czf $archivePath -C $publishDir .
    if ($LASTEXITCODE -ne 0) { throw "tar failed for $rid" }

    $hash = (Get-FileHash $archivePath -Algorithm SHA256).Hash.ToUpper()
    Write-Host "$archiveName  SHA256 $hash"
    $archives += [ordered]@{ rid = $rid; name = $archiveName; sha256 = $hash }
}

$manifestPath = Join-Path $outputPath "web-archives.json"
$archives | ConvertTo-Json | Set-Content -LiteralPath $manifestPath -Encoding utf8
Write-Host "Wrote $manifestPath"

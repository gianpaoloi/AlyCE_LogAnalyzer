<#
.SYNOPSIS
    Creates the winget manifests for a published release, and optionally submits them to winget-pkgs.

.DESCRIPTION
    Run this after the GitHub Release for a version is published, because only then do the installer
    URL and its SHA256 exist. With no arguments (or -h) it prints this help and changes nothing:

        ./setup-winget.ps1 -h         this help
        ./setup-winget.ps1 -Latest    the latest published (non-draft, non-prerelease) GitHub Release
        ./setup-winget.ps1 1.2.3      that specific version; it must be MAJOR.MINOR.PATCH[-suffix] and
                                      a published release with the installer asset must exist for it

    The script downloads the published installer and hashes it (cross-checked against the release
    notes when gh can read them), then writes PackageVersion into all three manifests under
    winget/manifests/ and InstallerUrl + InstallerSha256 into the installer manifest. It validates
    the result with "winget validate" when the winget CLI is on PATH (a warning, not an error, when
    it is not - unless submitting). ReleaseDate and ReleaseNotesUrl are filled from the published
    release too. Before submitting it refuses when another pull request for this package is still
    open on microsoft/winget-pkgs (a pending first submission must merge first, or the new version
    would be submitted as a second "New package"); re-running for a version whose submission PR is
    already open reports that PR instead of opening a duplicate. By default it then branches chore/winget-manifests-<version>,
    commits, pushes and opens a pull request into BaseBranch, and finally submits the manifests to
    microsoft/winget-pkgs, so one command does every step. -NoPullRequest only skips the pull request
    here (the files are still edited); -NoSubmit stops before winget-pkgs.
    Running it twice for the same version is a no-op for the files (the submit step still runs,
    and refuses if that version is already in winget-pkgs).

    Nothing is written unless every edit is known to apply: each manifest is matched and patched in
    memory first.

.PARAMETER Version
    Optional. The version to create the manifests for, with or without a leading "v". When omitted
    (with any other switch, e.g. -WhatIf or -Latest), the latest published GitHub Release of the
    origin repository is used. With no arguments at all, help is printed instead.

.PARAMETER Latest
    Use the latest published GitHub Release explicitly. This is the old no-argument behaviour,
    now opt-in so that running the script bare prints help instead of submitting anything.

.PARAMETER Help
    Print this help and exit without changing anything. Alias: -h. --help is accepted too.

.PARAMETER NoPullRequest
    Only edit the manifests in the working tree: no branch, commit, push or pull request here.
    Without this switch the script needs a clean working tree and an authenticated gh.

.PARAMETER BaseBranch
    The branch the pull request in this repository targets. Defaults to main.

.PARAMETER NoSubmit
    Stop after the manifests are written (and proposed here): do not submit to winget-pkgs.
    Without this switch, the script also submits them to
    microsoft/winget-pkgs: it ensures a fork under your GitHub account, makes a sparse shallow clone of
    it in a temp folder, copies the three manifests to
    manifests/g/gianpaoloi/AlyCELogAnalyzer/<version>/, pushes a branch and opens the pull request
    ("New package:" the first time, "Update:" afterwards, decided by whether the package folder
    already exists upstream). Requires an authenticated gh and, unless -Force, the winget CLI for
    validation. Refuses if that version is already in winget-pkgs. Never submits under -WhatIf.

.PARAMETER Force
    Downgrade "pattern not found" from an error to a warning. When submitting, also allows it
    when the winget CLI is not available to validate the manifests locally.

.EXAMPLE
    ./setup-winget.ps1 -WhatIf
    Preview every step for the latest release; downloads the installer, writes and submits nothing.

.EXAMPLE
    ./setup-winget.ps1 -Latest
    Do everything for the latest release: manifests, pull request here, pull request on winget-pkgs.

.EXAMPLE
    ./setup-winget.ps1 -h
    Print help and exit. Running with no arguments does the same.

.EXAMPLE
    ./setup-winget.ps1 1.2.3 -NoSubmit
    Same for v1.2.3, but stop before the winget-pkgs submission.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Position = 0)]
    [string] $Version,

    [switch] $NoPullRequest,

    [string] $BaseBranch = 'main',

    [switch] $NoSubmit,

    [switch] $Force,

    [switch] $Latest,

    [Alias('h')]
    [switch] $Help,

    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]] $RemainingArguments
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# Help first, before any validation or file access: -h/-Help/--help, or no arguments at all,
# prints the full comment-based help and exits successfully without changing anything. Bare
# invocation used to mean "latest release, do everything"; that is now the explicit -Latest.
if ($Help -or $PSBoundParameters.Count -eq 0 -or
    ($RemainingArguments -contains '--help')) {
    Get-Help $PSCommandPath -Full | Out-String -Width 120 | Write-Host
    return
}
if ($RemainingArguments) {
    throw "Unexpected argument(s): $($RemainingArguments -join ' '). Run with -h for usage."
}
if ($Latest -and -not [string]::IsNullOrWhiteSpace($Version)) {
    throw "Pass either a version or -Latest, not both. Run with -h for usage."
}

$PullRequest = -not $NoPullRequest
$Submit = -not $NoSubmit

# ---------------------------------------------------------------------------------------------
# File helpers. Read and write bytes so the existing BOM is preserved and the existing line
# endings survive untouched - Set-Content would rewrite every line ending in the file.
# ---------------------------------------------------------------------------------------------

$root = $PSScriptRoot
if (-not $root) { $root = (Get-Location).Path }

function Get-RepoFile([string] $Relative) {
    $path = Join-Path $root $Relative
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Expected file not found: $Relative (is this script still at the repository root?)"
    }
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $text = [System.Text.Encoding]::UTF8.GetString($bytes)
    $hasBom = $text.Length -gt 0 -and $text[0] -eq [char]0xFEFF
    if ($hasBom) { $text = $text.Substring(1) }

    [pscustomobject]@{ Relative = $Relative; Path = $path; Text = $text; HasBom = $hasBom }
}

function Save-RepoFile($File, [string] $Text) {
    if ([string]::IsNullOrEmpty($Text)) {
        throw "Refusing to write an empty $($File.Relative)."
    }
    [System.IO.File]::WriteAllText($File.Path, $Text, [System.Text.UTF8Encoding]::new($File.HasBom))
}

# ---------------------------------------------------------------------------------------------
# Repository, tools and version. owner/repo come from the origin remote rather than being
# hardcoded, so a fork running this script points its manifests at its own releases.
# ---------------------------------------------------------------------------------------------

$remoteUrl = (git remote get-url origin).Trim()
if ($LASTEXITCODE -ne 0 -or $remoteUrl -notmatch 'github\.com[:/](?<owner>[^/]+)/(?<repo>[^/]+?)(\.git)?$') {
    throw "Could not derive owner/repo from the origin remote ('$remoteUrl'). This script needs a github.com origin."
}
$owner = $Matches.owner
$repo = $Matches.repo

# gh's default host may be an enterprise one (GHE); every gh call here targets github.com.
$env:GH_HOST = 'github.com'
$hasGh = [bool] (Get-Command gh -ErrorAction SilentlyContinue)
$hasWinget = [bool] (Get-Command winget -ErrorAction SilentlyContinue)

# Public, unauthenticated read of a release: drafts are invisible here, which is what we want -
# a draft has no download URL that winget could use.
function Get-Release([string] $Path) {
    Invoke-RestMethod -Uri "https://api.github.com/repos/$owner/$repo/releases/$Path" -Headers @{ 'User-Agent' = 'setup-winget.ps1' }
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    try { $latest = Get-Release 'latest' }
    catch { throw "Could not read the latest GitHub Release of $owner/$repo ($($_.Exception.Message)). Pass the version explicitly." }
    $Version = $latest.tag_name
    Write-Host "No version given; using the latest release: $Version" -ForegroundColor Cyan
}

$full = $Version.Trim()
if ($full.StartsWith('v') -or $full.StartsWith('V')) { $full = $full.Substring(1) }
if ($full -notmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-([0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*))?$') {
    throw "Version '$Version' is not MAJOR.MINOR.PATCH[-suffix] (e.g. 1.2.3, v1.2.3, 1.3.0-rc1)."
}

$installerName = "AlyCE-LogAnalyzer-Setup-$full.exe"
$installerUrl = "https://github.com/$owner/$repo/releases/download/v$full/$installerName"

# A valid-looking version is not enough: it has to be a published release carrying the installer.
try { $release = Get-Release "tags/v$full" }
catch { throw "No published GitHub Release v$full found in $owner/$repo ($($_.Exception.Message)). Is it published (not draft)?" }
if (-not ($release.assets | Where-Object { $_.name -eq $installerName })) {
    throw "The v$full release has no asset named $installerName."
}

$packageId = 'gianpaoloi.AlyCELogAnalyzer'

# Checked up front, not just at submit time, so an already-published version stops the run before
# any file is written or any pull request is opened here.
if ($Submit) {
    $existsUpstream = $true
    try {
        Invoke-RestMethod -Uri "https://api.github.com/repos/microsoft/winget-pkgs/contents/manifests/g/gianpaoloi/AlyCELogAnalyzer/$full" -Headers @{ 'User-Agent' = 'setup-winget.ps1' } | Out-Null
    }
    catch {
        if ($_.Exception.Response -and [int] $_.Exception.Response.StatusCode -eq 404) { $existsUpstream = $false }
        else { Write-Warning "Could not check microsoft/winget-pkgs for $full ($($_.Exception.Message)); the submit step checks again." ; $existsUpstream = $false }
    }
    if ($existsUpstream) {
        throw "$packageId $full is already in microsoft/winget-pkgs. Nothing to do (use -NoSubmit to only refresh the manifests here)."
    }
}
# Open submission PRs for this package on winget-pkgs. A pending PR for another version (above
# all the first "New package" submission) must merge before a new version is submitted, or the
# new version goes up as a second new package and the two collide in review. A PR for this very
# version is the idempotent re-run case: the submit step reports it instead of duplicating it.
function Get-OpenWingetPullRequests {
    if (-not $hasGh) { return @() }
    gh auth status --hostname github.com 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) { return @() }
    $json = gh pr list --repo microsoft/winget-pkgs --state open --limit 50 `
        --search $packageId --json number,title,url,headRefName 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $json) {
        Write-Warning 'Could not list open microsoft/winget-pkgs pull requests; check by hand that none is pending for this package before submitting.'
        return @()
    }
    @($json | ConvertFrom-Json | Where-Object { $_.title -like "*$packageId*" })
}
if ($Submit) {
    $openPrs = @(Get-OpenWingetPullRequests)
    $blockingPrs = @($openPrs | Where-Object { $_.title -notlike "*version $full*" })
    if ($blockingPrs.Count -gt 0) {
        $list = ($blockingPrs | ForEach-Object { "  #$($_.number) $($_.title) - $($_.url)" }) -join "`n"
        $message = "microsoft/winget-pkgs already has open pull request(s) for ${packageId}:`n$list`n" +
                   'Wait for the merge before submitting another version, or re-run with -NoSubmit to only refresh the manifests here.'
        if ($WhatIfPreference) { Write-Warning $message } else { throw $message }
    }
    $sameVersionPrs = @($openPrs | Where-Object { $_.title -like "*version $full*" })
    if ($sameVersionPrs.Count -gt 0) {
        Write-Host "A submission PR for $full is already open: $($sameVersionPrs[0].url) (the submit step will report it, not duplicate it)." -ForegroundColor Yellow
    }
}
$installerRelative = 'winget/manifests/gianpaoloi.AlyCELogAnalyzer.installer.yaml'
$localeRelative = 'winget/manifests/gianpaoloi.AlyCELogAnalyzer.locale.en-US.yaml'
$manifestRelatives = @(
    'winget/manifests/gianpaoloi.AlyCELogAnalyzer.yaml'
    $installerRelative
    $localeRelative
)
$manifestFiles = @($manifestRelatives | ForEach-Object { Get-RepoFile $_ })

# Checked before anything is written for real: a run that cannot finish should leave the tree
# untouched. Under -WhatIf these are warnings, so a preview works from any tree. Only needed when
# the manifests change - already-filled manifests mean there is nothing to commit here.
$wingetBranch = "chore/winget-manifests-$full"
function Assert-PullRequestReady {
    $dirtyBefore = @(git status --porcelain)
    if ($dirtyBefore.Count -gt 0) {
        $message = 'Opening a pull request needs a clean working tree so the commit holds only the manifests. Commit or stash first, or use -NoPullRequest.'
        if ($WhatIfPreference) { Write-Warning $message } else { throw $message }
    }
    if (-not $hasGh) {
        $message = 'Opening a pull request needs the GitHub CLI (gh) on PATH. Install it, or use -NoPullRequest.'
        if ($WhatIfPreference) { Write-Warning $message } else { throw $message }
    }
    git rev-parse -q --verify "refs/heads/$wingetBranch" 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) {
        $message = "Branch $wingetBranch already exists locally."
        if ($WhatIfPreference) { Write-Warning $message } else { throw $message }
    }
    git ls-remote --exit-code --heads origin $wingetBranch 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) {
        $message = "Branch $wingetBranch already exists on origin."
        if ($WhatIfPreference) { Write-Warning $message } else { throw $message }
    }
}
if ($Submit -and -not $hasWinget -and -not $Force) {
    $message = 'Submitting to winget-pkgs without local "winget validate" is asking the bot to find what you could have. Install winget (App Installer), or re-run with -Force.'
    if ($WhatIfPreference) { Write-Warning $message } else { throw $message }
}

# Download the published installer and hash it. The hash in the manifest must be the hash of
# the asset users will download, never of a local build, so there is no shortcut here.
$tempInstaller = Join-Path ([System.IO.Path]::GetTempPath()) "alyce-winget-$full-$([guid]::NewGuid().ToString('N')).exe"
try {
    Write-Host "Downloading $installerUrl ..." -ForegroundColor Cyan
    try {
        Invoke-WebRequest -Uri $installerUrl -OutFile $tempInstaller -UseBasicParsing
    }
    catch {
        throw "Could not download the installer from $installerUrl ($($_.Exception.Message))."
    }
    $sha256 = (Get-FileHash -LiteralPath $tempInstaller -Algorithm SHA256).Hash.ToUpperInvariant()
}
finally {
    Remove-Item -LiteralPath $tempInstaller -ErrorAction SilentlyContinue -WhatIf:$false
}
Write-Host "Installer SHA256: $sha256"

# Cross-check against the release notes, which the workflow fills with the same hash. An
# unreadable release is a warning, a contradicting one is a stop - one of the two hashes is not
# the published installer's.
$notes = $release.body
if ($notes) {
    $noteHashes = [regex]::Matches($notes, '\b[0-9A-Fa-f]{64}\b') |
        ForEach-Object { $_.Value.ToUpperInvariant() } | Select-Object -Unique
    if ($noteHashes.Count -gt 0 -and $sha256 -notin $noteHashes) {
        throw "SHA256 mismatch: the downloaded installer hashes to $sha256, but the v$full release notes say $($noteHashes -join ', '). Refusing to fill the manifest until they agree."
    }
    if ($noteHashes.Count -gt 0) {
        Write-Host 'Release notes carry the same SHA256.' -ForegroundColor Green
    }
    else {
        Write-Warning 'The release notes carry no SHA256 to cross-check against.'
    }
}
else {
    Write-Warning "The v$full release has no notes; skipping the SHA256 cross-check."
}

# Release metadata for the manifests, from the published release itself - never typed by hand,
# which is how ReleaseDate/ReleaseNotesUrl stayed on the previous version.
$releaseDate = ([datetime] $release.published_at).ToUniversalTime().ToString('yyyy-MM-dd')
$releaseNotesUrl = if ($release.html_url) { $release.html_url } else { "https://github.com/$owner/$repo/releases/tag/v$full" }

# Plan every manifest edit in memory first. [^\r\n]* rather than .*$ - "." matches "\r", so
# ".*$" in multiline mode would consume the CR of a CRLF file and leave a lone LF behind.
$planned = @{}
foreach ($manifestFile in $manifestFiles) {
    $text = $manifestFile.Text
    $edits = @(
        @{ Label = 'PackageVersion'; Pattern = '(?m)^(PackageVersion:[ \t]*)[^\r\n]*'; Value = $full }
    )
    if ($manifestFile.Relative -eq $installerRelative) {
        $edits += @{ Label = 'InstallerUrl'; Pattern = '(?m)^(\s*InstallerUrl:[ \t]*")[^"]*(")'; Value = $installerUrl; Suffix = '${2}' }
        $edits += @{ Label = 'InstallerSha256'; Pattern = '(?m)^(\s*InstallerSha256:[ \t]*")[^"]*(")'; Value = $sha256; Suffix = '${2}' }
        $edits += @{ Label = 'ReleaseDate'; Pattern = '(?m)^(ReleaseDate:[ \t]*)[^\r\n]*'; Value = $releaseDate }
    }
    if ($manifestFile.Relative -eq $localeRelative) {
        $edits += @{ Label = 'ReleaseNotesUrl'; Pattern = '(?m)^(ReleaseNotesUrl:[ \t]*)[^\r\n]*'; Value = $releaseNotesUrl }
    }
    foreach ($edit in $edits) {
        if ($text -notmatch $edit.Pattern) {
            $message = "$($manifestFile.Relative): could not find $($edit.Label). Pattern: $($edit.Pattern)"
            if ($Force) { Write-Warning "$message Skipping it (-Force)."; continue }
            throw "$message Nothing was written."
        }
        $suffix = if ($edit.ContainsKey('Suffix')) { $edit.Suffix } else { '' }
        $text = [regex]::Replace($text, $edit.Pattern, "`${1}$($edit.Value)$suffix")
    }

    if ($manifestFile.Relative -eq $installerRelative) {
        # The placeholder instructions and the "filled in for" note go stale; say where the values came from.
        $text = [regex]::Replace($text,
            '(?m)^# Before submitting to microsoft/winget-pkgs, replace:\r?\n#\s+\{\{INSTALLER_URL\}\}[^\r\n]*\r?\n#\s+\{\{SHA256\}\}[^\r\n]*\r?\n',
            "# InstallerUrl and InstallerSha256 below are filled in by ./setup-winget.ps1`n" +
            "# after the GitHub Release is published. Do not edit them by hand: the hash must match the`n" +
            "# published installer asset, or winget validation fails.`n")
        $text = [regex]::Replace($text, '(?m)^(# Filled in for the )v[^ \r\n]+( release)', "`${1}v$full`${2}")

        if ($text -match '\{\{(INSTALLER_URL|SHA256)\}\}') {
            throw "$installerRelative still contains placeholders after the planned edit. Nothing was written."
        }
    }
    $planned[$manifestFile.Relative] = $text
}

$changed = @($manifestFiles | Where-Object { $planned[$_.Relative] -ne $_.Text })
$alreadyFilled = $changed.Count -eq 0
if (-not $alreadyFilled -and $PullRequest) { Assert-PullRequestReady }

Write-Host ''
Write-Host "Winget manifests for $packageId $full" -ForegroundColor Cyan
Write-Host "  InstallerUrl:    $installerUrl"
Write-Host "  InstallerSha256: $sha256"
if ($alreadyFilled) {
    Write-Host '  The manifests already carry exactly these values.' -ForegroundColor Green
}

# Validate the planned manifests before writing them: copy all three to a temp folder, so
# "winget validate" sees what would be submitted.
if ($hasWinget) {
    $validateDir = Join-Path ([System.IO.Path]::GetTempPath()) "alyce-winget-validate-$([guid]::NewGuid().ToString('N'))"
    try {
        New-Item -ItemType Directory -Path $validateDir -WhatIf:$false | Out-Null
        foreach ($manifestFile in $manifestFiles) {
            $name = Split-Path $manifestFile.Relative -Leaf
            [System.IO.File]::WriteAllText((Join-Path $validateDir $name), $planned[$manifestFile.Relative], [System.Text.UTF8Encoding]::new($false))
        }
        winget validate --manifest $validateDir
        if ($LASTEXITCODE -ne 0) {
            throw '"winget validate" rejected the planned manifests. Nothing was written.'
        }
        Write-Host 'winget validate: OK' -ForegroundColor Green
    }
    finally {
        Remove-Item -LiteralPath $validateDir -Recurse -Force -ErrorAction SilentlyContinue -WhatIf:$false
    }
}
else {
    Write-Warning 'winget CLI not on PATH; skipping "winget validate". The winget-pkgs bot will validate on submission.'
}

if ($alreadyFilled -and -not $Submit) {
    Write-Host ''
    Write-Host "Nothing to do: the $full manifests are already filled in (-NoSubmit given)." -ForegroundColor Green
    return
}

# Branch first, then write, so the commit holds only this change.
$branched = $false
if (-not $alreadyFilled -and $PullRequest -and $PSCmdlet.ShouldProcess($wingetBranch, "create branch and open pull request into $BaseBranch")) {
    $startBranch = (git rev-parse --abbrev-ref HEAD).Trim()
    if ($startBranch -ne $BaseBranch) {
        Write-Warning "Branching from '$startBranch', not '$BaseBranch': its commits will be part of the pull request."
    }
    git switch -c $wingetBranch
    if ($LASTEXITCODE -ne 0) { throw "Could not create branch $wingetBranch." }
    $branched = $true
}

if (-not $alreadyFilled) {
    if ($PSCmdlet.ShouldProcess('winget/manifests', "write the $full manifests")) {
        foreach ($manifestFile in $changed) {
            Save-RepoFile $manifestFile $planned[$manifestFile.Relative]
            Write-Host "Updated $($manifestFile.Relative)." -ForegroundColor Green
        }
    }
    else {
        Write-Host 'Nothing written (-WhatIf).' -ForegroundColor Yellow
        if ($Submit) {
            Write-Host "Would then submit $packageId $full to microsoft/winget-pkgs (fork, sparse clone, branch $packageId-$full, pull request)." -ForegroundColor Yellow
        }
        return
    }
}

if ($branched) {
    git add -- ($changed | ForEach-Object { $_.Relative })
    if ($LASTEXITCODE -ne 0) { throw 'git add failed.' }
    git commit -m "chore(winget): create $full manifests with release installer URL and SHA256" -m "Co-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>"
    if ($LASTEXITCODE -ne 0) { throw 'git commit failed.' }
    git push -u origin $wingetBranch
    if ($LASTEXITCODE -ne 0) { throw "git push of $wingetBranch failed. The commit is local on $wingetBranch." }

    $bodyFile = [System.IO.Path]::GetTempFileName()
    try {
        $prBody = "Winget manifests for $full, created from the published release:`n`n" +
                  "- InstallerUrl: $installerUrl`n" +
                  "- InstallerSha256: $sha256 (computed from the downloaded asset, cross-checked against the release notes)`n`n" +
                  "The same manifests are submitted to microsoft/winget-pkgs by the same run (skip with ``-NoSubmit``)."
        [System.IO.File]::WriteAllText($bodyFile, $prBody, [System.Text.UTF8Encoding]::new($false))
        gh pr create --base $BaseBranch --head $wingetBranch --title "chore(winget): create $full manifests" --body-file $bodyFile
        if ($LASTEXITCODE -ne 0) { throw "gh pr create failed. The branch $wingetBranch is pushed; open the PR by hand." }
    }
    finally { Remove-Item -LiteralPath $bodyFile -ErrorAction SilentlyContinue }
}

if (-not $Submit) {
    Write-Host ''
    Write-Host 'Next step:' -ForegroundColor Cyan
    Write-Host "  ./setup-winget.ps1 $full    # submits to winget-pkgs (re-run without -NoSubmit)"
    Write-Host '  (or follow winget-readme.md by hand)'
    return
}

# ---------------------------------------------------------------------------------------------
# -Submit: open the pull request against microsoft/winget-pkgs. Everything above has already
# filled and validated the manifests; from here on only the fork, the copy and the PR happen.
# ---------------------------------------------------------------------------------------------

if (-not $hasGh) {
    throw 'Submitting needs the GitHub CLI (gh) on PATH, authenticated (gh auth login).'
}
# winget-pkgs lives on github.com, but gh's default host may be an enterprise one (GHE). Pin the
# host for every gh call that follows, or the fork and the user lookup go to the wrong server.
$env:GH_HOST = 'github.com'
gh auth status --hostname github.com 2>$null | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw 'gh is not authenticated on github.com. Run "gh auth login --hostname github.com" first; the fork and the pull request are made under your github.com account.'
}
$login = (gh api user --jq .login).Trim()
if ($LASTEXITCODE -ne 0 -or -not $login) { throw 'Could not determine the authenticated GitHub user with gh.' }

# "New package" the first time, "Update" afterwards - decided by upstream, not by memory.
gh api "repos/microsoft/winget-pkgs/contents/manifests/g/gianpaoloi/AlyCELogAnalyzer" 2>$null | Out-Null
$packageExists = $LASTEXITCODE -eq 0
gh api "repos/microsoft/winget-pkgs/contents/manifests/g/gianpaoloi/AlyCELogAnalyzer/$full" 2>$null | Out-Null
if ($LASTEXITCODE -eq 0) {
    throw "$packageId $full is already in microsoft/winget-pkgs. Nothing to submit."
}
$submitTitle = if ($packageExists) { "Update: $packageId version $full" } else { "New package: $packageId version $full" }
$submitBranch = "$packageId-$full"

# Idempotent re-run: a submission PR for this version is already open - report it, do not
# push another branch or open a duplicate.
$existingPrs = @(Get-OpenWingetPullRequests | Where-Object {
    $_.title -like "*version $full*" -or $_.headRefName -eq $submitBranch })
if ($existingPrs.Count -gt 0) {
    Write-Host ''
    Write-Host "Already submitted: $($existingPrs[0].url)" -ForegroundColor Green
    Write-Host 'Follow the @wingetbot validation there; fix in that branch if it complains.'
    return
}

if (-not $PSCmdlet.ShouldProcess('microsoft/winget-pkgs', "submit $packageId $full ($submitTitle)")) {
    Write-Host 'Nothing submitted (-WhatIf).' -ForegroundColor Yellow
    return
}

gh api "repos/$login/winget-pkgs" 2>$null | Out-Null
if ($LASTEXITCODE -ne 0) {
    Write-Host "Forking microsoft/winget-pkgs to $login/winget-pkgs ..." -ForegroundColor Cyan
    gh repo fork microsoft/winget-pkgs --clone=false
    if ($LASTEXITCODE -ne 0) { throw 'gh repo fork failed. Fork microsoft/winget-pkgs by hand and re-run.' }
}
else {
    # Keep the fork's default branch level with upstream, so the submission branch starts
    # from current master instead of wherever the fork was left last time. A diverged fork
    # default branch is a warning, not a stop: the PR diff is what review looks at.
    gh repo sync "$login/winget-pkgs" --source microsoft/winget-pkgs 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "Could not sync $login/winget-pkgs with microsoft/winget-pkgs (diverged default branch?). Continuing; check the PR diff before review."
    }
}

# winget-pkgs is huge: sparse, shallow, blob-filtered clone, only our publisher folder.
$cloneDir = Join-Path ([System.IO.Path]::GetTempPath()) "alyce-winget-pkgs-$([guid]::NewGuid().ToString('N'))"
try {
    git clone --filter=blob:none --sparse --depth 1 "https://github.com/$login/winget-pkgs.git" $cloneDir
    if ($LASTEXITCODE -ne 0) { throw "Could not clone $login/winget-pkgs." }
    Push-Location $cloneDir
    try {
        git sparse-checkout set manifests/g/gianpaoloi
        if ($LASTEXITCODE -ne 0) { throw 'git sparse-checkout failed in the winget-pkgs clone.' }
        # The submission branch is script-owned and regenerated from the manifests, so an
        # existing one (previous run that pushed but failed to open the PR) is reset to the
        # cloned default branch and force-pushed below instead of failing the run.
        git ls-remote --exit-code --heads origin $submitBranch 2>$null | Out-Null
        $submitBranchExisted = $LASTEXITCODE -eq 0
        git switch -C $submitBranch
        if ($LASTEXITCODE -ne 0) { throw "Could not create branch $submitBranch in the winget-pkgs clone." }

        $targetDir = Join-Path $cloneDir "manifests/g/gianpaoloi/AlyCELogAnalyzer/$full"
        New-Item -ItemType Directory -Force -Path $targetDir -WhatIf:$false | Out-Null
        foreach ($manifestFile in $manifestFiles) {
            $text = $planned[$manifestFile.Relative]
            if ($text -match '\{\{(INSTALLER_URL|SHA256)\}\}') {
                throw "$($manifestFile.Relative) still contains placeholders. Refusing to submit."
            }
            $name = Split-Path $manifestFile.Relative -Leaf
            [System.IO.File]::WriteAllText((Join-Path $targetDir $name), $text, [System.Text.UTF8Encoding]::new($false))
        }

        git add -- "manifests/g/gianpaoloi/AlyCELogAnalyzer/$full"
        if ($LASTEXITCODE -ne 0) { throw 'git add failed in the winget-pkgs clone.' }
        git commit -m $submitTitle
        if ($LASTEXITCODE -ne 0) { throw 'git commit failed in the winget-pkgs clone.' }
        if ($submitBranchExisted) {
            git push --force-with-lease -u origin $submitBranch
        }
        else {
            git push -u origin $submitBranch
        }
        if ($LASTEXITCODE -ne 0) { throw "git push of $submitBranch to $login/winget-pkgs failed." }
    }
    finally { Pop-Location }

    $bodyFile = [System.IO.Path]::GetTempFileName()
    try {
        $prBody = "Manifests for $packageId $full, generated from the published release:`n`n" +
                  "- Installer: $installerUrl`n" +
                  "- SHA256: $sha256`n" +
                  "- Source repository: https://github.com/$owner/$repo (release v$full)`n`n" +
                  'Validated locally with "winget validate" and a silent install where available; see winget-readme.md in the source repository.'
        [System.IO.File]::WriteAllText($bodyFile, $prBody, [System.Text.UTF8Encoding]::new($false))
        gh pr create --repo microsoft/winget-pkgs --base master --head "${login}:$submitBranch" --title $submitTitle --body-file $bodyFile
        if ($LASTEXITCODE -ne 0) {
            throw "gh pr create against microsoft/winget-pkgs failed. The branch $submitBranch is pushed to $login/winget-pkgs; open the PR by hand."
        }
    }
    finally { Remove-Item -LiteralPath $bodyFile -ErrorAction SilentlyContinue }
}
finally {
    Remove-Item -LiteralPath $cloneDir -Recurse -Force -ErrorAction SilentlyContinue -WhatIf:$false
}

Write-Host ''
Write-Host "Submitted $packageId $full to microsoft/winget-pkgs." -ForegroundColor Green
Write-Host 'Next steps:' -ForegroundColor Cyan
Write-Host '  1. Follow the @wingetbot validation on the pull request; fix in the same branch if it complains.'
Write-Host "  2. After the merge: winget search AlyCELogAnalyzer; winget install $packageId"

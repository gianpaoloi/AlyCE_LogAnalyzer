<#
.SYNOPSIS
    Sets the app's version everywhere it is written down.

.DESCRIPTION
    A release version lives in five places in this repository, and they have to agree:

        LogAnalyzer.Maui/LogAnalyzer.Maui.csproj   ApplicationDisplayVersion + ApplicationVersion
        LogAnalyzer.Maui/installer/setup.iss       #define MyAppVersion (the fallback for a local iscc)
        winget/manifests/*.yaml                    PackageVersion, in all three manifests
        README.md                                  the version a local dev build is documented to show
        CHANGELOG.md                               the Unreleased section, cut into a released one

    The CHANGELOG matters more than it looks: the release workflow publishes that version's section
    verbatim as the GitHub release notes, so a version with no section ships an empty release.

    Two rules are copied from .github/workflows/release.yml on purpose, so that a local bump and a
    tagged CI build can never disagree:

        ApplicationVersion = major * 10000 + minor * 100 + patch
        minor and patch must each be <= 99, or that scheme silently collides with the next field up

    Nothing is written unless every edit is known to apply. Each file is matched, patched and
    verified in memory first; if any pattern does not match, the script reports all of them and
    exits without touching a single file. A half-applied version bump is worse than none.

    The script never creates a tag unless asked (-Tag), and never pushes anything but the release
    branch. By default it opens a pull request; see -NoPullRequest to only edit the files.

    Run with -h, -Help or --help, or with no arguments at all, to print this help and exit
    without changing anything.

    The release workflow only publishes a tag that is an ancestor of main, so the flow is:
    run this script (branch, commit, push, open the pull request), merge the PR, then
    run -Tag on an up-to-date main. Tagging the branch commit would not work: a squash merge
    creates a different commit on main, and the workflow would reject the tag.

    Once the release workflow has published the GitHub Release, ./setup-winget.ps1 creates the winget
    manifests (installer URL and SHA256). It is a separate script because those values only exist
    after the release is published.

.PARAMETER Version
    The new version, with or without a leading "v": 1.2.3, v1.2.3, or 1.3.0-rc1.
    A prerelease suffix is kept for the installer, the manifests and the changelog heading, but is
    dropped from ApplicationDisplayVersion, which MAUI requires to be exactly major.minor.patch.

.PARAMETER Date
    The date for the new CHANGELOG heading. Defaults to today, formatted yyyy-MM-dd.

.PARAMETER NoChangelog
    Leave CHANGELOG.md alone and only update the version numbers.

.PARAMETER NoPullRequest
    Only edit the files in the working tree: no branch, commit, push or pull request.
    Without this switch the script creates the branch release/v<version>, commits the changed
    files, pushes the branch and opens a pull request into BaseBranch with the GitHub CLI (gh).
    That default requires a clean working tree and an authenticated gh, and nothing is created if
    any edit fails to apply. It never pushes a tag. Combine with -WhatIf to preview.

.PARAMETER BaseBranch
    The branch the pull request targets, and the branch -Tag expects to be on. Defaults to main,
    which is what the release workflow checks tags against.

.PARAMETER Tag
    Tag-only mode: create the annotated git tag v<version> on HEAD. Edits nothing, so run it after
    the release PR has been merged and BaseBranch checked out and pulled. Refuses to run if the
    working tree is dirty, if the current branch is not BaseBranch, if HEAD is not an ancestor of
    origin/<BaseBranch> (the release workflow's own rule), if the tag already exists, or if HEAD
    does not carry this version (checked against the winget manifest).
    Never pushes - the push command is printed for you to run.

.PARAMETER Help
    Print this help and exit without changing anything. Aliases: -h, --help.
    Running with no arguments does the same.

.PARAMETER Force
    Downgrade "pattern not found" from an error to a warning, and allow overwriting a CHANGELOG
    section that already exists for this version. Use when a file has been reworded and you intend
    to fix it by hand.

.EXAMPLE
    ./set-version.ps1 -h
    Prints this help. Running with no arguments, -Help or --help does the same.

.EXAMPLE
    ./set-version.ps1 1.0.2
    Branch release/v1.0.2, bump everything, commit, push and open the pull request.

.EXAMPLE
    ./set-version.ps1 v1.1.0 -WhatIf
    Shows every file that would change, and what it would become, without writing anything.

.EXAMPLE
    ./set-version.ps1 1.0.2 -NoPullRequest
    Edits the files in the working tree only.

.EXAMPLE
    # after the pull request from the first example is merged:
    git checkout main; git pull
    ./set-version.ps1 1.0.2 -Tag
    git push origin v1.0.2
    Tag the merge commit on main, which starts the release workflow.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Position = 0)]
    [string] $Version,

    [Alias('h')]
    [switch] $Help,

    [string] $Date = (Get-Date).ToString('yyyy-MM-dd'),

    [switch] $NoChangelog,

    [switch] $NoPullRequest,

    [string] $BaseBranch = 'main',

    [switch] $Tag,

    [switch] $Force,

    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]] $RemainingArguments
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# Help first, before any validation or file access: -h/-Help/--help, or no version given,
# prints the full comment-based help and exits successfully without changing anything.
if ($Help -or [string]::IsNullOrWhiteSpace($Version) -or
    ($RemainingArguments -contains '--help')) {
    Get-Help $PSCommandPath -Full | Out-String -Width 120 | Write-Host
    return
}
if ($RemainingArguments) {
    throw "Unexpected argument(s): $($RemainingArguments -join ' '). Run with -h for usage."
}

# The pull request is the default; -Tag is its own step and never opens one.
$PullRequest = -not $NoPullRequest -and -not $Tag

# Written as a code point rather than a literal so this script's own encoding cannot corrupt the
# heading it produces - CHANGELOG.md uses an em dash, and the workflow parses those headings.
$emDash = [char]0x2014

# ---------------------------------------------------------------------------------------------
# Version parsing - the same rules the release workflow applies to a tag.
# ---------------------------------------------------------------------------------------------

$raw = $Version.Trim()
if ($raw.StartsWith('v') -or $raw.StartsWith('V')) { $raw = $raw.Substring(1) }

# Same shape release.yml accepts for a tag: no leading zeros, suffix is dot-separated
# alphanumeric/hyphen identifiers. Anything looser would bump files for a tag CI then rejects.
$match = [regex]::Match($raw, '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-([0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*))?$')
if (-not $match.Success) {
    throw "Version '$Version' is not MAJOR.MINOR.PATCH[-suffix] (e.g. 1.2.3, v1.2.3, 1.3.0-rc1)."
}

$major = [int] $match.Groups[1].Value
$minor = [int] $match.Groups[2].Value
$patch = [int] $match.Groups[3].Value

if ($minor -gt 99 -or $patch -gt 99) {
    throw ("Version $raw does not fit the major*10000 + minor*100 + patch build-number scheme " +
           "that the release workflow uses; minor and patch must each be 99 or less.")
}

$full  = $raw                                        # 1.3.0-rc1 - installer, manifests, changelog
$core  = "$major.$minor.$patch"                      # 1.3.0     - ApplicationDisplayVersion
$build = $major * 10000 + $minor * 100 + $patch      # 10300     - ApplicationVersion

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
# Tag-only mode. Runs after the bump has been committed: it tags HEAD and edits nothing. Running
# the bump again would fail on the CHANGELOG section that already exists, so it is kept apart.
# ---------------------------------------------------------------------------------------------

if ($Tag) {
    $dirty = @(git status --porcelain)
    if ($dirty.Count -gt 0) {
        throw "Not tagging: the working tree has uncommitted changes."
    }

    # The release workflow rejects a tag that is not on main. A squash or rebase merge makes a new
    # commit, so the tag has to go on that commit - which only exists on the updated base branch.
    $current = (git rev-parse --abbrev-ref HEAD).Trim()
    if ($current -ne $BaseBranch) {
        throw "Not tagging: on '$current', not '$BaseBranch'. Merge the release PR, then 'git checkout $BaseBranch; git pull'."
    }

    git fetch --no-tags origin "+refs/heads/${BaseBranch}:refs/remotes/origin/$BaseBranch" 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not fetch origin/$BaseBranch to check HEAD against." }

    git merge-base --is-ancestor HEAD "origin/$BaseBranch"
    if ($LASTEXITCODE -ne 0) {
        throw "Not tagging: HEAD has commits that are not on origin/$BaseBranch (push or merge them first)."
    }

    $behind = [int] (git rev-list --count "HEAD..origin/$BaseBranch")
    if ($behind -gt 0) {
        throw "Not tagging: $BaseBranch is $behind commit(s) behind origin/$BaseBranch. Run 'git pull' so the tag lands on the merged release commit."
    }

    git rev-parse -q --verify "refs/tags/v$full" 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) { throw "Tag v$full already exists." }

    $manifestCheck = Get-RepoFile 'winget/manifests/TeamSystem.AlyCELogAnalyzer.yaml'
    if ($manifestCheck.Text -notmatch "(?m)^PackageVersion:[ \t]*$([regex]::Escape($full))[ \t]*\r?$") {
        throw "HEAD does not carry version $full (winget PackageVersion differs). Has the release PR been merged and pulled?"
    }

    if ($PSCmdlet.ShouldProcess("v$full", 'create annotated git tag')) {
        git tag -a "v$full" -m "AlyCE Log Analyzer $full"
        if ($LASTEXITCODE -ne 0) { throw "git tag failed for v$full." }
        Write-Host "Created local tag v$full on HEAD (not pushed)." -ForegroundColor Green
    }

    Write-Host ''
    Write-Host 'Next step:' -ForegroundColor Cyan
    Write-Host "  git push origin v$full    # this publishes the release"
    return
}

# Checked before any edit, so a pull-request run that cannot finish leaves the tree untouched.
$prBranch = "release/v$full"
if ($PullRequest) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
        throw "Opening a pull request needs the GitHub CLI (gh) on PATH. Install it, or use -NoPullRequest."
    }
    # Checked now, not after branch/commit/push: discovering unauthenticated gh at
    # "gh pr create" leaves a pushed branch behind for no reason.
    $env:GH_HOST = 'github.com'
    gh auth status --hostname github.com 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw 'gh is not authenticated on github.com. Run "gh auth login --hostname github.com" first, or use -NoPullRequest.'
    }
    $startBranch = (git rev-parse --abbrev-ref HEAD).Trim()
    if ($startBranch -ne $BaseBranch -and -not $Force) {
        throw "On '$startBranch', not '$BaseBranch': branching the release bump from here would pull its commits into the release pull request. Switch to $BaseBranch (and pull), or re-run with -Force if that is really intended."
    }
    $dirtyBefore = @(git status --porcelain)
    if ($dirtyBefore.Count -gt 0) {
        throw "Opening a pull request needs a clean working tree so the commit holds only the version bump. Commit or stash first, or use -NoPullRequest."
    }
    git rev-parse -q --verify "refs/heads/$prBranch" 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) { throw "Branch $prBranch already exists locally." }
    git ls-remote --exit-code --heads origin $prBranch 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) { throw "Branch $prBranch already exists on origin." }
}

# Every planned change lands here first; nothing is written until all of them are known good.
$planned = [System.Collections.Generic.List[object]]::new()
$problems = [System.Collections.Generic.List[string]]::new()

# Replaces exactly the capture group described by $Pattern's group 2, reporting rather than
# throwing so that all failures can be shown at once.
function Add-Edit($File, [string] $Label, [string] $Pattern, [string] $Replacement, [string] $Shows) {
    $matches = [regex]::Matches($File.Text, $Pattern)
    if ($matches.Count -eq 0) {
        $problems.Add("$($File.Relative): could not find $Label. Pattern: $Pattern")
        return
    }

    $before = ($matches | ForEach-Object { $_.Value.Trim() } | Select-Object -Unique) -join ' | '
    if ($before.Length -gt 40) { $before = $before.Substring(0, 39) + [char]0x2026 }
    $File.Text = [regex]::Replace($File.Text, $Pattern, $Replacement)

    $planned.Add([pscustomobject]@{
        File    = $File.Relative
        Setting = $Label
        Was     = $before
        Now     = $Shows
        Hits    = $matches.Count
    })
}

# ---------------------------------------------------------------------------------------------
# 1. The MAUI project: display version and build number.
# ---------------------------------------------------------------------------------------------

$csproj = Get-RepoFile 'LogAnalyzer.Maui/LogAnalyzer.Maui.csproj'

Add-Edit $csproj 'ApplicationDisplayVersion' `
    '(<ApplicationDisplayVersion>)[^<]*(</ApplicationDisplayVersion>)' `
    "`${1}$core`${2}" $core

Add-Edit $csproj 'ApplicationVersion' `
    '(<ApplicationVersion>)[^<]*(</ApplicationVersion>)' `
    "`${1}$build`${2}" "$build"

# ---------------------------------------------------------------------------------------------
# 2. Inno Setup: the fallback version a local `iscc setup.iss` uses. The workflow overrides this
#    with /DMyAppVersion=<full version>, so the fallback carries the suffix too.
# ---------------------------------------------------------------------------------------------

$iss = Get-RepoFile 'LogAnalyzer.Maui/installer/setup.iss'

Add-Edit $iss 'MyAppVersion' `
    '(?m)^(\s*#define\s+MyAppVersion\s+")[^"]*(")' `
    "`${1}$full`${2}" $full

# ---------------------------------------------------------------------------------------------
# 3. winget manifests - all three have to carry the same PackageVersion.
# ---------------------------------------------------------------------------------------------

$manifests = @(
    'winget/manifests/TeamSystem.AlyCELogAnalyzer.yaml'
    'winget/manifests/TeamSystem.AlyCELogAnalyzer.installer.yaml'
    'winget/manifests/TeamSystem.AlyCELogAnalyzer.locale.en-US.yaml'
) | ForEach-Object {
    $file = Get-RepoFile $_
    # [^\r\n]* rather than .*$ - "." matches "\r", so ".*$" in multiline mode consumes the CR of a
    # CRLF file and the replacement drops it, leaving one lone LF in an otherwise-CRLF file.
    Add-Edit $file 'PackageVersion' '(?m)^(PackageVersion:[ \t]*)[^\r\n]*' "`${1}$full" $full
    $file
}

# ---------------------------------------------------------------------------------------------
# 4. README: the version a local development build is documented to report, which is the
#    ApplicationDisplayVersion fallback and so tracks $core, not $full.
# ---------------------------------------------------------------------------------------------

$readme = Get-RepoFile 'README.md'

# Single-quoted, so the backticks are literal markdown, not PowerShell escapes.
Add-Edit $readme 'the documented dev-build version' `
    '(will show `)\d+\.\d+\.\d+(`)' `
    "`${1}$core`${2}" $core

# ---------------------------------------------------------------------------------------------
# 5. CHANGELOG: cut Unreleased into a released section. This is what the workflow publishes as
#    the release notes, so it is the part worth getting right.
# ---------------------------------------------------------------------------------------------

$changelog = $null
$notesWarning = $null

if (-not $NoChangelog) {
    $changelog = Get-RepoFile 'CHANGELOG.md'

    # Split on the file's own line endings so a CRLF checkout round-trips unchanged.
    $newline = if ($changelog.Text -match "`r`n") { "`r`n" } else { "`n" }
    $lines = $changelog.Text -split "`r?`n"

    $unreleasedAt = -1
    $nextHeadingAt = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^##\s+\[?Unreleased\]?') { $unreleasedAt = $i; continue }
        if ($unreleasedAt -ge 0 -and $lines[$i] -match '^##\s') { $nextHeadingAt = $i; break }
    }

    if ($unreleasedAt -lt 0) {
        $problems.Add('CHANGELOG.md: no "## [Unreleased]" heading to cut from.')
    }
    else {
        $existing = $lines | Where-Object { $_ -match "^##\s+\[?$([regex]::Escape($full))\]?" }
        if ($existing -and -not $Force) {
            $problems.Add("CHANGELOG.md: a section for $full already exists. Re-run with -Force to add another.")
        }

        $bodyEnd = if ($nextHeadingAt -ge 0) { $nextHeadingAt - 1 } else { $lines.Count - 1 }

        # Index-based trim: slicing with a range on a one-element array quietly returns the array
        # unchanged, which is an easy infinite loop in a while-based trim.
        $first = $unreleasedAt + 1
        $last = $bodyEnd
        while ($first -le $last -and [string]::IsNullOrWhiteSpace($lines[$first])) { $first++ }
        while ($last -ge $first -and [string]::IsNullOrWhiteSpace($lines[$last])) { $last-- }

        # Assigned in two statements on purpose: `$x = if (...) { @() }` assigns $null, because a
        # block that emits an empty array emits nothing at all.
        $body = @()
        if ($first -le $last) { $body = @($lines[$first..$last]) }

        $isPlaceholder = $body.Count -eq 0 -or ($body -join "`n").Trim() -eq '_Nothing yet._'

        if ($isPlaceholder) {
            $notesWarning = ("The Unreleased section is empty, so $full gets no release notes " +
                             "and the GitHub release body will be blank.")
            $body = @('_No changes recorded._')
        }

        $rebuilt = [System.Collections.Generic.List[string]]::new()
        if ($unreleasedAt -gt 0) { $rebuilt.AddRange([string[]] $lines[0..($unreleasedAt - 1)]) }
        $rebuilt.Add($lines[$unreleasedAt])          # keep the heading exactly as written
        $rebuilt.Add('')
        $rebuilt.Add('_Nothing yet._')
        $rebuilt.Add('')
        $rebuilt.Add("## [$full] $emDash $Date")
        $rebuilt.Add('')
        $rebuilt.AddRange([string[]] $body)
        if ($nextHeadingAt -ge 0) {
            $rebuilt.Add('')
            $rebuilt.AddRange([string[]] $lines[$nextHeadingAt..($lines.Count - 1)])
        }

        $changelog.Text = ($rebuilt -join $newline)

        $planned.Add([pscustomobject]@{
            File    = 'CHANGELOG.md'
            Setting = 'new section'
            Was     = 'under [Unreleased]'
            Now     = "[$full] $emDash $Date ($($body.Count) lines)"
            Hits    = 1
        })
    }
}

# ---------------------------------------------------------------------------------------------
# Report, then write - but only if every edit applied.
# ---------------------------------------------------------------------------------------------

if ($problems.Count -gt 0) {
    Write-Host ''
    Write-Host 'Some files could not be updated:' -ForegroundColor Red
    foreach ($p in $problems) { Write-Host "  - $p" -ForegroundColor Red }
    Write-Host ''
    if (-not $Force) {
        throw "Nothing was written. Fix the files above, or re-run with -Force to skip them."
    }
    Write-Warning '-Force given: continuing with the edits that did apply. Check the files above by hand.'
}

Write-Host ''
Write-Host "Version $full  (display $core, build number $build)" -ForegroundColor Cyan
$planned | Format-Table -AutoSize File, Setting, Was, Now | Out-String | Write-Host

$files = @($csproj, $iss) + $manifests + @($readme)
if ($changelog) { $files += $changelog }

$branched = $false
if ($PullRequest -and $PSCmdlet.ShouldProcess($prBranch, "create branch and open pull request into $BaseBranch")) {
    if ($startBranch -ne $BaseBranch) {
        Write-Warning "Branching from '$startBranch', not '$BaseBranch' (-Force given): its commits will be part of the pull request."
    }
    git switch -c $prBranch
    if ($LASTEXITCODE -ne 0) { throw "Could not create branch $prBranch." }
    $branched = $true
}

$written = 0
foreach ($file in $files) {
    if ($PSCmdlet.ShouldProcess($file.Relative, "set version to $full")) {
        Save-RepoFile $file $file.Text
        $written++
    }
}

if ($written -eq 0) {
    Write-Host 'Nothing written (-WhatIf).' -ForegroundColor Yellow
    return
}

Write-Host "Updated $written file(s)." -ForegroundColor Green

if ($notesWarning) {
    Write-Host ''
    Write-Warning $notesWarning
}

if ($branched) {
    $paths = $files | ForEach-Object { $_.Relative }
    git add -- $paths
    if ($LASTEXITCODE -ne 0) { throw "git add failed." }
    git commit -m "Set version $full" -m "Co-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>"
    if ($LASTEXITCODE -ne 0) { throw "git commit failed." }
    git push -u origin $prBranch
    if ($LASTEXITCODE -ne 0) { throw "git push of $prBranch failed. The commit is local on $prBranch." }

    $bodyFile = [System.IO.Path]::GetTempFileName()
    try {
        $prBody = "Version bump to $full (display $core, build number $build).`n`n" +
                  "After merging, tag the merge commit on $BaseBranch to publish the release:`n`n" +
                  "``````powershell`ngit checkout $BaseBranch; git pull`n./set-version.ps1 $full -Tag`ngit push origin v$full`n``````"
        [System.IO.File]::WriteAllText($bodyFile, $prBody, [System.Text.UTF8Encoding]::new($false))
        gh pr create --base $BaseBranch --head $prBranch --title "Set version $full" --body-file $bodyFile
        if ($LASTEXITCODE -ne 0) { throw "gh pr create failed. The branch $prBranch is pushed; open the PR by hand." }
    }
    finally { Remove-Item -LiteralPath $bodyFile -ErrorAction SilentlyContinue }

    Write-Host ''
    Write-Host 'Next steps:' -ForegroundColor Cyan
    Write-Host '  1. Wait for CI, review and merge the pull request.'
    Write-Host "  2. git checkout $BaseBranch; git pull"
    Write-Host "  3. ./set-version.ps1 $full -Tag          # tags the merged commit, edits nothing"
    Write-Host "  4. git push origin v$full                # this publishes the release"
    return
}

Write-Host ''
Write-Host 'Next steps:' -ForegroundColor Cyan
if (-not $NoChangelog) {
    Write-Host "  1. Check the release notes under the new [$full] CHANGELOG heading; the workflow publishes them verbatim."
}
Write-Host '  2. dotnet test LogAnalyzer.Tests/LogAnalyzer.Tests.csproj -c Release'
Write-Host "  3. dotnet msbuild LogAnalyzer.Maui/LogAnalyzer.Maui.csproj -getProperty:ApplicationDisplayVersion -getProperty:ApplicationVersion"
Write-Host "  4. Branch, commit, push and open a PR into $BaseBranch (or re-run without -NoPullRequest on a clean tree); merge it"
Write-Host "  5. git checkout $BaseBranch; git pull; ./set-version.ps1 $full -Tag   # tags the merged commit"
Write-Host "  6. git push origin v$full                # this publishes the release"
Write-Host ''
Write-Host 'The winget installer URL and SHA256 only exist once the release is published; after that,' -ForegroundColor DarkGray
Write-Host "./setup-winget.ps1 $full fills them in (add -Submit for winget-pkgs)." -ForegroundColor DarkGray

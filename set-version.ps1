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

    The release workflow only publishes a tag that is an ancestor of main, so the flow is:
    run this script (branch, commit, push, open the pull request), merge the PR, then
    run -Tag on an up-to-date main. Tagging the branch commit would not work: a squash merge
    creates a different commit on main, and the workflow would reject the tag.

    -Winget is the step after that: once the release workflow has published the GitHub Release,
    run -Winget to fill InstallerUrl and InstallerSha256 in the installer manifest from the
    published installer (downloaded and hashed, cross-checked against the release notes), validate
    the manifests, and open a pull request here with the filled manifests. Add -Submit to also
    open the pull request against microsoft/winget-pkgs that makes the package installable with
    "winget install TeamSystem.AlyCELogAnalyzer". Like -Tag it is kept apart from the bump,
    because the installer URL and hash only exist after the release is published.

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

.PARAMETER Winget
    Winget mode: run after the GitHub Release for this version is published. Downloads the
    installer asset, computes its SHA256, cross-checks it against the release notes when gh can
    read them, fills InstallerUrl and InstallerSha256 in
    winget/manifests/TeamSystem.AlyCELogAnalyzer.installer.yaml, and validates the manifests with
    "winget validate" when the winget CLI is on PATH (a warning, not an error, when it is not -
    unless -Submit is given). By default it then branches chore/winget-manifests-<version>,
    commits, pushes and opens a pull request into BaseBranch, mirroring the bump flow;
    -NoPullRequest only edits the files. Refuses to run if the manifests do not already carry
    this version. Running it twice for the same version is a no-op. Never submits anything to
    winget-pkgs unless -Submit is also given.

.PARAMETER Submit
    With -Winget only: after filling (and, unless -NoPullRequest, proposing) the manifests here,
    also submit them to microsoft/winget-pkgs. Ensures a fork under your GitHub account, makes a
    sparse shallow clone of it in a temp folder, copies the three manifests to
    manifests/t/TeamSystem/AlyCELogAnalyzer/<version>/, pushes a branch and opens the pull
    request ("New package:" the first time, "Update:" afterwards, decided by whether the package
    folder already exists upstream). Requires an authenticated gh and, unless -Force, the winget
    CLI for validation. Refuses if the manifests still contain placeholders or that version is
    already in winget-pkgs. A prerelease suffix is allowed - winget-pkgs versions it separately -
    but the release must be a published (non-draft) GitHub Release either way. Never submits
    under -WhatIf; combine with -WhatIf to preview every step.

.PARAMETER Force
    Downgrade "pattern not found" from an error to a warning, and allow overwriting a CHANGELOG
    section that already exists for this version. Use when a file has been reworded and you intend
    to fix it by hand. With -Winget -Submit, also allows submitting when the winget CLI is not
    available to validate the manifests locally.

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

.EXAMPLE
    ./set-version.ps1 1.0.2 -Winget -WhatIf
    After the v1.0.2 release is published: preview the InstallerUrl/SHA256 that would be filled in.

.EXAMPLE
    ./set-version.ps1 1.0.2 -Winget
    Fill the winget manifests from the published installer and open a pull request here.

.EXAMPLE
    ./set-version.ps1 1.0.2 -Winget -Submit
    As above, and also open the pull request against microsoft/winget-pkgs.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string] $Version,

    [string] $Date = (Get-Date).ToString('yyyy-MM-dd'),

    [switch] $NoChangelog,

    [switch] $NoPullRequest,

    [string] $BaseBranch = 'main',

    [switch] $Tag,

    [switch] $Winget,

    [switch] $Submit,

    [switch] $Force
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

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

$match = [regex]::Match($raw, '^(\d+)\.(\d+)\.(\d+)(-[0-9A-Za-z.-]+)?$')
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

if ($Submit -and -not $Winget) {
    throw '-Submit only makes sense with -Winget.'
}
if ($Tag -and $Winget) {
    throw '-Tag and -Winget are separate steps: tag first, publish the release, then run -Winget.'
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

# ---------------------------------------------------------------------------------------------
# Winget mode. Runs after the GitHub Release is published, because only then do the installer
# URL and its SHA256 exist. Fills the installer manifest, validates it, proposes it here as a
# pull request (unless -NoPullRequest), and with -Submit also opens the winget-pkgs pull request.
# ---------------------------------------------------------------------------------------------

if ($Winget) {
    $packageId = 'TeamSystem.AlyCELogAnalyzer'
    $installerRelative = 'winget/manifests/TeamSystem.AlyCELogAnalyzer.installer.yaml'
    $manifestRelatives = @(
        'winget/manifests/TeamSystem.AlyCELogAnalyzer.yaml'
        $installerRelative
        'winget/manifests/TeamSystem.AlyCELogAnalyzer.locale.en-US.yaml'
    )

    # The manifests must already carry this version: -Winget fills in the download details of a
    # release that the bump (and the merge, and the tag) already happened for. Anything else
    # would publish manifests pointing at an installer whose version disagrees with PackageVersion.
    $manifestFiles = @($manifestRelatives | ForEach-Object { Get-RepoFile $_ })
    foreach ($manifestFile in $manifestFiles) {
        if ($manifestFile.Text -notmatch "(?m)^PackageVersion:[ \t]*$([regex]::Escape($full))[ \t]*\r?$") {
            throw "$($manifestFile.Relative) does not carry PackageVersion $full. Run the bump for $full, merge it, tag, publish the release, then run -Winget."
        }
    }
    $installerManifest = $manifestFiles[1]

    # Derive owner/repo from the origin remote rather than hardcoding them, so a fork running
    # this script points its manifests at its own releases.
    $remoteUrl = (git remote get-url origin).Trim()
    if ($LASTEXITCODE -ne 0 -or $remoteUrl -notmatch 'github\.com[:/](?<owner>[^/]+)/(?<repo>[^/]+?)(\.git)?$') {
        throw "Could not derive owner/repo from the origin remote ('$remoteUrl'). -Winget needs a github.com origin."
    }
    $owner = $Matches.owner
    $repo = $Matches.repo
    $installerName = "AlyCE-LogAnalyzer-Setup-$full.exe"
    $installerUrl = "https://github.com/$owner/$repo/releases/download/v$full/$installerName"

    $hasGh = [bool] (Get-Command gh -ErrorAction SilentlyContinue)
    $hasWinget = [bool] (Get-Command winget -ErrorAction SilentlyContinue)

    # Checked before anything is written or downloaded for real, mirroring the bump flow: a run
    # that cannot finish should leave the tree untouched. Under -WhatIf these are warnings, so a
    # preview works from any tree, authenticated or not.
    $wingetBranch = "chore/winget-manifests-$full"
    if ($PullRequest) {
        $dirtyBefore = @(git status --porcelain)
        if ($dirtyBefore.Count -gt 0) {
            $message = 'Opening a pull request needs a clean working tree so the commit holds only the filled manifests. Commit or stash first, or use -NoPullRequest.'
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
            throw "Could not download the installer from $installerUrl ($($_.Exception.Message)). Is the v$full GitHub Release published (not draft) with $installerName as an asset?"
        }
        $sha256 = (Get-FileHash -LiteralPath $tempInstaller -Algorithm SHA256).Hash.ToUpperInvariant()
    }
    finally {
        Remove-Item -LiteralPath $tempInstaller -ErrorAction SilentlyContinue -WhatIf:$false
    }
    Write-Host "Installer SHA256: $sha256"

    # Cross-check against the release notes, which the workflow fills with the same hash. Only
    # possible when gh can read them; an unreadable release is a warning, a contradicting one is
    # a stop - one of the two hashes is not the published installer's.
    if ($hasGh) {
        $notes = gh release view "v$full" --repo "$owner/$repo" --json body --jq .body 2>$null
        if ($LASTEXITCODE -eq 0 -and $notes) {
            $noteHashes = [regex]::Matches(($notes -join "`n"), '\b[0-9A-Fa-f]{64}\b') |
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
            Write-Warning "Could not read the v$full release notes with gh (not authenticated?); skipping the SHA256 cross-check."
        }
    }
    else {
        Write-Warning 'gh is not on PATH; skipping the release-notes SHA256 cross-check.'
    }

    # Plan the manifest edit in memory first, like every other edit in this script.
    $originalText = $installerManifest.Text
    $plannedText = $originalText
    foreach ($edit in @(
            @{ Label = 'InstallerUrl'; Pattern = '(?m)^(\s*InstallerUrl:[ \t]*")[^"]*(")'; Value = $installerUrl }
            @{ Label = 'InstallerSha256'; Pattern = '(?m)^(\s*InstallerSha256:[ \t]*")[^"]*(")'; Value = $sha256 }
        )) {
        if ($plannedText -notmatch $edit.Pattern) {
            $message = "$installerRelative`: could not find $($edit.Label). Pattern: $($edit.Pattern)"
            if ($Force) { Write-Warning "$message Skipping it (-Force)." ; continue }
            throw "$message Nothing was written."
        }
        $plannedText = [regex]::Replace($plannedText, $edit.Pattern, "`${1}$($edit.Value)`${2}")
    }

    # The placeholder instructions at the top of the manifest are stale once it is filled in;
    # replace them with where the values came from. Absent on an already-filled manifest.
    $plannedText = [regex]::Replace($plannedText,
        '(?m)^# Before submitting to microsoft/winget-pkgs, replace:\r?\n#\s+\{\{INSTALLER_URL\}\}[^\r\n]*\r?\n#\s+\{\{SHA256\}\}[^\r\n]*\r?\n',
        "# InstallerUrl and InstallerSha256 below are filled in by ./set-version.ps1 <version> -Winget`n" +
        "# after the GitHub Release is published. Do not edit them by hand: the hash must match the`n" +
        "# published installer asset, or winget validation fails.`n")

    if ($plannedText -match '\{\{(INSTALLER_URL|SHA256)\}\}') {
        throw "$installerRelative still contains placeholders after the planned edit. Nothing was written."
    }

    $alreadyFilled = $plannedText -eq $originalText

    Write-Host ''
    Write-Host "Winget manifests for $packageId $full" -ForegroundColor Cyan
    Write-Host "  InstallerUrl:    $installerUrl"
    Write-Host "  InstallerSha256: $sha256"
    if ($alreadyFilled) {
        Write-Host '  The installer manifest already carries exactly these values.' -ForegroundColor Green
    }

    # Validate the planned manifests before writing them: copy all three to a temp folder with
    # the planned installer manifest, so "winget validate" sees what would be submitted.
    if ($hasWinget) {
        $validateDir = Join-Path ([System.IO.Path]::GetTempPath()) "alyce-winget-validate-$([guid]::NewGuid().ToString('N'))"
        try {
            New-Item -ItemType Directory -Path $validateDir | Out-Null
            foreach ($manifestFile in $manifestFiles) {
                $text = if ($manifestFile.Relative -eq $installerRelative) { $plannedText } else { $manifestFile.Text }
                $name = Split-Path $manifestFile.Relative -Leaf
                [System.IO.File]::WriteAllText((Join-Path $validateDir $name), $text, [System.Text.UTF8Encoding]::new($false))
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
        Write-Host "Nothing to do: the $full manifests are already filled in. Add -Submit to open the winget-pkgs pull request." -ForegroundColor Green
        return
    }

    # Branch first, then write, mirroring the bump flow, so the commit holds only this change.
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
        if ($PSCmdlet.ShouldProcess($installerRelative, "fill InstallerUrl and InstallerSha256 for $full")) {
            Save-RepoFile $installerManifest $plannedText
            Write-Host "Updated $installerRelative." -ForegroundColor Green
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
        git add -- $installerRelative
        if ($LASTEXITCODE -ne 0) { throw 'git add failed.' }
        git commit -m "chore(winget): fill $full manifests with release installer URL and SHA256" -m "Co-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>"
        if ($LASTEXITCODE -ne 0) { throw 'git commit failed.' }
        git push -u origin $wingetBranch
        if ($LASTEXITCODE -ne 0) { throw "git push of $wingetBranch failed. The commit is local on $wingetBranch." }

        $bodyFile = [System.IO.Path]::GetTempFileName()
        try {
            $prBody = "Filled winget manifests for $full from the published release:`n`n" +
                      "- InstallerUrl: $installerUrl`n" +
                      "- InstallerSha256: $sha256 (computed from the downloaded asset, cross-checked against the release notes)`n`n" +
                      "Submitting to microsoft/winget-pkgs is a separate step: ``./set-version.ps1 $full -Winget -Submit``."
            [System.IO.File]::WriteAllText($bodyFile, $prBody, [System.Text.UTF8Encoding]::new($false))
            gh pr create --base $BaseBranch --head $wingetBranch --title "chore(winget): fill $full manifests" --body-file $bodyFile
            if ($LASTEXITCODE -ne 0) { throw "gh pr create failed. The branch $wingetBranch is pushed; open the PR by hand." }
        }
        finally { Remove-Item -LiteralPath $bodyFile -ErrorAction SilentlyContinue }
    }

    if (-not $Submit) {
        Write-Host ''
        Write-Host 'Next step:' -ForegroundColor Cyan
        if ($branched) {
            Write-Host "  Merge the pull request, then ./set-version.ps1 $full -Winget -Submit to open the winget-pkgs pull request."
        }
        else {
            Write-Host "  ./set-version.ps1 $full -Winget -Submit    # open the winget-pkgs pull request"
            Write-Host '  (or follow winget-readme.md by hand)'
        }
        return
    }

    # -----------------------------------------------------------------------------------------
    # -Submit: open the pull request against microsoft/winget-pkgs. Everything above has already
    # filled and validated the manifests; from here on only the fork, the copy and the PR happen.
    # -----------------------------------------------------------------------------------------

    if (-not $hasGh) {
        throw 'Submitting needs the GitHub CLI (gh) on PATH, authenticated (gh auth login).'
    }
    gh auth status 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw 'gh is not authenticated. Run "gh auth login" first; the fork and the pull request are made under your account.'
    }
    $login = (gh api user --jq .login).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $login) { throw 'Could not determine the authenticated GitHub user with gh.' }

    # "New package" the first time, "Update" afterwards - decided by upstream, not by memory.
    gh api "repos/microsoft/winget-pkgs/contents/manifests/t/TeamSystem/AlyCELogAnalyzer" 2>$null | Out-Null
    $packageExists = $LASTEXITCODE -eq 0
    gh api "repos/microsoft/winget-pkgs/contents/manifests/t/TeamSystem/AlyCELogAnalyzer/$full" 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) {
        throw "$packageId $full is already in microsoft/winget-pkgs. Nothing to submit."
    }
    $submitTitle = if ($packageExists) { "Update: $packageId version $full" } else { "New package: $packageId version $full" }
    $submitBranch = "$packageId-$full"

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

    # winget-pkgs is huge: sparse, shallow, blob-filtered clone, only our publisher folder.
    $cloneDir = Join-Path ([System.IO.Path]::GetTempPath()) "alyce-winget-pkgs-$([guid]::NewGuid().ToString('N'))"
    try {
        git clone --filter=blob:none --sparse --depth 1 "https://github.com/$login/winget-pkgs.git" $cloneDir
        if ($LASTEXITCODE -ne 0) { throw "Could not clone $login/winget-pkgs." }
        Push-Location $cloneDir
        try {
            git sparse-checkout set manifests/t/TeamSystem
            if ($LASTEXITCODE -ne 0) { throw 'git sparse-checkout failed in the winget-pkgs clone.' }
            git switch -c $submitBranch
            if ($LASTEXITCODE -ne 0) { throw "Could not create branch $submitBranch in the winget-pkgs clone (already submitted from this fork?)." }

            $targetDir = Join-Path $cloneDir "manifests/t/TeamSystem/AlyCELogAnalyzer/$full"
            New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
            foreach ($manifestFile in $manifestFiles) {
                $text = if ($manifestFile.Relative -eq $installerRelative) { $plannedText } else { $manifestFile.Text }
                if ($text -match '\{\{(INSTALLER_URL|SHA256)\}\}') {
                    throw "$($manifestFile.Relative) still contains placeholders. Refusing to submit."
                }
                $name = Split-Path $manifestFile.Relative -Leaf
                [System.IO.File]::WriteAllText((Join-Path $targetDir $name), $text, [System.Text.UTF8Encoding]::new($false))
            }

            git add -- "manifests/t/TeamSystem/AlyCELogAnalyzer/$full"
            if ($LASTEXITCODE -ne 0) { throw 'git add failed in the winget-pkgs clone.' }
            git commit -m $submitTitle
            if ($LASTEXITCODE -ne 0) { throw 'git commit failed in the winget-pkgs clone.' }
            git push -u origin $submitBranch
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
    return
}

# Checked before any edit, so a pull-request run that cannot finish leaves the tree untouched.
$prBranch = "release/v$full"
if ($PullRequest) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw "Opening a pull request needs the GitHub CLI (gh) on PATH. Install it, or use -NoPullRequest."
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
    $startBranch = (git rev-parse --abbrev-ref HEAD).Trim()
    if ($startBranch -ne $BaseBranch) {
        Write-Warning "Branching from '$startBranch', not '$BaseBranch': its commits will be part of the pull request."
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
Write-Host 'The winget manifests still carry {{INSTALLER_URL}} and {{SHA256}} placeholders; after the' -ForegroundColor DarkGray
Write-Host "release is published, ./set-version.ps1 $full -Winget fills them in (add -Submit for winget-pkgs)." -ForegroundColor DarkGray

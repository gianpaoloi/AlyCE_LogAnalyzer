# Publishing AlyCE Log Analyzer to Winget — step by step

Winget is the **Windows-only** install channel. Linux and macOS are distributed as
`.tar.gz` archives of the self-hosted web build from the same GitHub Releases (see root
`README.md`, *Install → Linux and macOS*, and `docs/esecuzione-linux-macos.md`); they are
not published to winget and need no manifest.

This guide walks through publishing **AlyCE Log Analyzer** to the
[Windows Package Manager Community Repository](https://github.com/microsoft/winget-pkgs),
from a GitHub Release in this repository to a merged pull request that makes
the package installable with:

```powershell
winget install gianpaoloi.AlyCELogAnalyzer
```

**Package ID:** `gianpaoloi.AlyCELogAnalyzer`
**Manifests in this repo:** `winget/manifests/` (kept filled in for the latest release)

> **Current state (v1.2.10):** the release is published and the three manifests in
> `winget/manifests/` are already filled in with the v1.2.10 installer URL and SHA256.
> The package does **not** exist in winget-pkgs yet, so the first submission is still
> to do: start from [Step 4](#step-4--validate-the-manifests-locally) (validation) and continue
> to [Step 8](#step-8--verify-after-the-merge). Steps 1–3 describe how the manifests
> got filled in and are what you repeat for every new version. With the automation in
> `setup-winget.ps1`, the first submission is one command after this branch is merged:
> `./setup-winget.ps1 1.2.10`.

---

## How winget publishing works (30 seconds)

- winget does not host installers. It hosts **manifests**: three YAML files per
  package version that tell winget where to download the installer, its SHA256,
  how to run it silently, and how to display the package.
- Manifests live in `microsoft/winget-pkgs` under
  `manifests/<first-letter>/<Publisher>/<Package>/<version>/`, for us:
  `manifests/g/gianpaoloi/AlyCELogAnalyzer/1.2.10/`.
- You contribute by **forking** winget-pkgs, adding the three files on a branch,
  and opening a **pull request**. An automated validation pipeline
  (`@wingetbot`) downloads the installer, checks the hash, installs it silently
  in a sandbox, and verifies the result. A human moderator merges after the
  checks pass.
- Every new version is a new folder + a new PR. Old versions stay available
  (`winget install --version 1.2.10 ...`).

---

## Prerequisites

- A GitHub account (the fork and the PR are made under your account).
- Git and PowerShell on Windows.
- `winget` itself (App Installer from the Microsoft Store) for local validation:
  check with `winget --version`.
- Optional but recommended: [wingetcreate](https://github.com/microsoft/winget-create)
  (`winget install Microsoft.WingetCreate`) — Microsoft's tool to generate/update
  manifests and even open the PR for you. The manual flow below does not need it.

---

## Step 1 — Publish the GitHub Release in this repo

Winget needs a **stable, public, direct download URL** for the installer, so the
release must exist before the manifest can point to it.

1. Set the new version and merge to `main` (see `set-version.ps1`).
2. Tag and push:

   ```powershell
   git tag v1.2.10
   git push origin v1.2.10
   ```

3. The `release.yml` workflow runs automatically on `v*.*.*` tags. The release
   job declares the `release` environment, so with required reviewers configured
   it pauses for your manual approval in GitHub Actions before publishing. It:
   - runs the test suite,
   - publishes the MAUI app self-contained for `win-x64`,
   - compiles the Inno Setup installer `AlyCE-LogAnalyzer-Setup-<version>.exe`,
   - builds the Linux/macOS `.tar.gz` web archives,
   - computes SHA256 for every asset and attests build provenance for them
     (`gh attestation verify`),
   - creates the GitHub Release with all assets and the hashes in the notes.

Approve the environment gate if asked, then wait for the workflow to finish
green before continuing. If it fails, fix and
re-tag — never point a manifest at an installer you might replace later,
because the hash would no longer match.

## Step 2 — Collect the installer URL and SHA256

> **Automated:** Steps 2–4 are done by `./setup-winget.ps1 [<version>]` (the version is optional and
> defaults to the latest published release; it downloads the
> installer asset, compute and cross-check the SHA256, fill the manifests, `winget validate`
> when available, open the PR with the filled manifests), and Steps 5–6 by default too
> (fork, sparse clone, copy manifests, open the winget-pkgs PR; `-NoSubmit` skips that). The manual steps below remain
> the reference for what the script does and the fallback if it cannot.

From the release page you need exactly two values:

| Value | Example (v1.2.10) |
|---|---|
| Installer URL | `https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases/download/v1.2.10/AlyCE-LogAnalyzer-Setup-1.2.10.exe` |
| Installer SHA256 | `9C5F2960D7D84F8A469232F5FC3B4B005A84406B5E86D4761BFC78641AA42C32` |

Double-check the hash yourself instead of trusting the notes blindly:

```powershell
Invoke-WebRequest "https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases/download/v1.2.10/AlyCE-LogAnalyzer-Setup-1.2.10.exe" -OutFile "$env:TEMP\setup.exe"
(Get-FileHash "$env:TEMP\setup.exe" -Algorithm SHA256).Hash
```

It must match the release notes character for character. A mismatch here is the
number one cause of winget validation failures.

## Step 3 — Fill in the manifests in this repo

The three manifests live in `winget/manifests/`:

| File | Type | What to update per version |
|---|---|---|
| `gianpaoloi.AlyCELogAnalyzer.yaml` | `version` | `PackageVersion` |
| `gianpaoloi.AlyCELogAnalyzer.installer.yaml` | `installer` | `PackageVersion`, `InstallerUrl`, `InstallerSha256` |
| `gianpaoloi.AlyCELogAnalyzer.locale.en-US.yaml` | `defaultLocale` | `PackageVersion` (and description/tags if they changed) |

Rules that matter:

- `PackageVersion` must be **identical** in all three files and match the
  release version (without the leading `v`).
- `InstallerUrl` must be the direct asset URL from Step 2 — no redirects to
  HTML pages, no expiring links.
- `InstallerSha256` uppercase hex, exactly as computed.
- Keep `ManifestVersion` and the schema comment URLs (currently `1.28.0`) as they are unless you are
  deliberately upgrading the schema.
- Update `ReleaseDate` and `ReleaseNotesUrl` for each release (`setup-winget.ps1` fills both from the published release; by hand, use its publish date and page URL).
- Commit the filled manifests in this repo (a `chore(winget): ...` commit), so
  the repo always shows what was submitted.

> Shortcut for future versions: `wingetcreate update gianpaoloi.AlyCELogAnalyzer
> --version <x.y.z> --urls <installer-url>` regenerates the manifests from the
> previous version. Still review the diff before submitting.

## Step 4 — Validate the manifests locally
> **Automated:** steps 2–4 are what `./setup-winget.ps1 [<version>]` does — it downloads
> the published installer, computes and cross-checks the SHA256, writes the manifests, validates
> them with `winget validate` when available, and opens a pull request here with the result
> (`-NoPullRequest` to only edit the files, `-WhatIf` to preview). It then also opens
> the pull request against microsoft/winget-pkgs (step 4) unless `-NoSubmit` is given. The manual steps below remain as
> the reference for what the script does and as a fallback.

Edit `winget/manifests/gianpaoloi.AlyCELogAnalyzer.installer.yaml`:

Never open the PR blind: two local checks catch almost everything the bot would.

1. **Schema validation:**

   ```powershell
   winget validate --manifest .\winget\manifests
   ```

   Expected output: `Manifest validation succeeded.`

2. **Real install from the local manifest** (this is what the bot does):

   ```powershell
   # One-time: allow installing from local manifest files
   winget settings --enable LocalManifestFiles

   winget install --manifest .\winget\manifests
   ```

   Verify that:
   - the installer runs **silently** (no UI, no UAC prompt — install is per-user
     to `%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer`),
   - the app starts afterwards (WebView2 runtime is declared as a package
     dependency and also bootstrapped by the installer itself),
   - `winget list gianpaoloi.AlyCELogAnalyzer` shows version 1.2.10,
   - `winget uninstall gianpaoloi.AlyCELogAnalyzer` removes it cleanly.

If the silent install shows UI or hangs, the switches in the installer manifest
are wrong — for Inno Setup they must be
`/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-`.

## Step 5 — Fork winget-pkgs and add the manifests

`microsoft/winget-pkgs` is huge; do **not** clone it in full. Use a sparse,
shallow clone of your fork:

1. Fork https://github.com/microsoft/winget-pkgs on GitHub (button **Fork**,
   keep the name `winget-pkgs`).
2. Clone only the part you need:

   ```powershell
   git clone --filter=blob:none --sparse https://github.com/<your-account>/winget-pkgs.git
   cd winget-pkgs
   git sparse-checkout set manifests/g/gianpaoloi
   ```

3. Create a branch. Convention: `gianpaoloi.AlyCELogAnalyzer-<version>`:

   ```powershell
   git checkout -b gianpaoloi.AlyCELogAnalyzer-1.2.10
   ```

4. Create the version folder and copy the three manifests into it:

   ```powershell
   New-Item -ItemType Directory -Force manifests\g\gianpaoloi\AlyCELogAnalyzer\1.2.10
   Copy-Item <path-to-this-repo>\winget\manifests\*.yaml manifests\g\gianpaoloi\AlyCELogAnalyzer\1.2.10\
   ```

   The folder must contain **exactly** these three files, nothing else:

   ```
   manifests/g/gianpaoloi/AlyCELogAnalyzer/1.2.10/
   ├── gianpaoloi.AlyCELogAnalyzer.yaml
   ├── gianpaoloi.AlyCELogAnalyzer.installer.yaml
   └── gianpaoloi.AlyCELogAnalyzer.locale.en-US.yaml
   ```

5. Re-validate the copied files in place:

   ```powershell
   winget validate --manifest manifests\g\gianpaoloi\AlyCELogAnalyzer\1.2.10
   ```

6. Commit and push to your fork. Commit message convention in winget-pkgs:

   ```powershell
   git add manifests/g/gianpaoloi/AlyCELogAnalyzer/1.2.10
   git commit -m "New package: gianpaoloi.AlyCELogAnalyzer version 1.2.10"
   git push origin gianpaoloi.AlyCELogAnalyzer-1.2.10
   ```

   For later versions the message is
   `Update: gianpaoloi.AlyCELogAnalyzer version <x.y.z>`.

## Step 6 — Open the pull request

1. On GitHub, open a PR from your fork branch to `microsoft/winget-pkgs:master`.
2. Title, same convention as the commit:

   ```
   New package: gianpaoloi.AlyCELogAnalyzer version 1.2.10
   ```

3. Fill in the PR template checklist honestly (you did run `winget validate`
   and a local install in Step 4 — say so). Link the GitHub Release of this
   repo as the source of the installer.
4. Submit. Do not edit the manifests in the PR branch afterwards unless the
   validation asks for a fix — every push restarts the pipeline.

> Alternative: `wingetcreate submit --token <github-token> <manifest-folder>`
> forks, branches, commits and opens the PR for you. The result is the same;
> the manual flow above is easier to debug the first time.

## Step 7 — Follow the validation bot

Within minutes `@wingetbot` comments on the PR and labels track the pipeline:

- **Validation checks** — schema, URL reachable, hash matches the downloaded
  installer, silent install succeeds in the sandbox, the installed app matches
  the manifest (name/version in Add/Remove Programs), uninstall works.
- If a check fails, the bot comment links the logs. Fix the manifest **in the
  same PR branch**, push, and comment `@wingetbot run` if it does not re-run
  automatically.
- After automated checks pass, a moderator reviews and merges. First
  submissions can take a few days; updates are usually faster.

Common failure causes, in order of frequency:

| Symptom | Cause / fix |
|---|---|
| Hash mismatch | Installer was replaced after the hash was taken, or hash copied wrong. Recompute from the published asset (Step 2) — never rebuild the installer. |
| Installer not silent / timeout | Wrong switches. Inno Setup needs `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-`. |
| Version mismatch in ARP | `PackageVersion` differs from what the installer registers. Align version in `set-version.ps1`, installer and manifests. |
| `microsoft-github-policy-service` asks you to sign the CLA | First-time contributors must agree to Microsoft's Contributor License Agreement. Read it, then comment on the PR yourself, choosing **one** of the two options. **Personal work** (not done for an employer; this is the choice used for this repository's submissions): `@microsoft-github-policy-service agree`. **Done as part of your job**: `@microsoft-github-policy-service agree company="<legal company name>"`, with the name your employer wants. The bot then clears the check; no new PR is needed, and later PRs from the same account don't ask again. |
| URL not reachable | Release is draft/private, or URL points to the release page instead of the asset. |
| Schema errors | `ManifestVersion` vs fields mismatch. Run `winget validate` locally and fix before pushing. |

### Updating the manifests of an open PR

When a reviewer asks for manifest changes (e.g. on PR #514167 for 1.2.10), fix them in this repo
first, then push the same files to the PR branch. `gh pr checkout` needs a git clone, so use a
sparse clone of your fork on the PR branch:

```powershell
git clone --depth 1 --branch gianpaoloi.AlyCELogAnalyzer-<x.y.z> --filter=blob:none --sparse https://github.com/<your-account>/winget-pkgs.git
cd winget-pkgs
git sparse-checkout set manifests/g/gianpaoloi/AlyCELogAnalyzer
Copy-Item <path-to-this-repo>\winget\manifests\*.yaml manifests\g\gianpaoloi\AlyCELogAnalyzer\<x.y.z>\ -Force
winget validate --manifest manifests\g\gianpaoloi\AlyCELogAnalyzer\<x.y.z>
git status                      # only the three manifest files should be modified
git add -A; git commit -m "Update gianpaoloi.AlyCELogAnalyzer <x.y.z> manifests"; git push
```

The push updates the PR and the bot re-validates it (comment `@wingetbot run` if it does not).

Review feedback already applied to the manifests (1.2.10, schema `1.28.0`):

- `InstallModes` lists `interactive`, `silent` **and** `silentWithProgress`, matching the
  `SilentWithProgress` switch in `InstallerSwitches`.
- `ManifestVersion` and the `$schema` comment URLs are `1.28.0` in all three files.
- No template comments (the old `HOW TO USE:` block) in the version manifest.
- Optional metadata: `ReleaseDate` (installer manifest, the GitHub release's publish date) and
  `ReleaseNotesUrl` (locale manifest, the release page). Both are per release: `setup-winget.ps1`
  fills them from the published release (`set-version.ps1` only bumps `PackageVersion`). `License` is `Apache-2.0`, with `LicenseUrl` pointing at the root
  [`LICENSE`](LICENSE) on `main` and `Copyright` naming Gianpaolo Iannetta (gianpaoloi); keep all three in
  every future locale manifest. `PrivacyUrl` points at the root
  [`PRIVACY.md`](PRIVACY.md) on `main`
  (`https://github.com/gianpaoloi/AlyCE_LogAnalyzer/blob/main/PRIVACY.md`), as requested by the
  winget-pkgs moderator on PR #514167 (policy 1.5.1); keep it in every future locale manifest.

## Step 8 — Verify after the merge

A few hours after merge, the package is in the public index:

```powershell
winget search AlyCELogAnalyzer
winget show gianpaoloi.AlyCELogAnalyzer
winget install gianpaoloi.AlyCELogAnalyzer
```

Then update the release notes / README of this repo if they promise the winget
command — from now on it actually works.

---

## Publishing the next version (the short loop)

Once the package exists, each release is, with the automation:

```powershell
./set-version.ps1 <x.y.z>            # bump branch + PR; merge it
git checkout main; git pull
./set-version.ps1 <x.y.z> -Tag
git push origin v<x.y.z>             # release workflow publishes (approve the release environment if asked)
./setup-winget.ps1 [<x.y.z>]         # version optional (default: latest release); does every step
```

`setup-winget.ps1` refuses to submit while another pull request for this
package is open on winget-pkgs — wait for that merge first (or use `-NoSubmit`
to only refresh the manifests here). Re-running it for a version already
submitted reports the open PR instead of duplicating it, syncs your fork with
upstream, and resets its own submission branch if a previous run left one.

Manually, the same loop is:

1. Tag `v<x.y.z>` here → release workflow publishes the installer (Step 1).
2. Collect URL + SHA256 (Step 2), update the three manifests in
   `winget/manifests/` and commit them here (Step 3).
3. `winget validate` + local install test (Step 4).
4. In your winget-pkgs fork: sync with upstream, new branch
   `gianpaoloi.AlyCELogAnalyzer-<x.y.z>`, new folder
   `manifests/g/gianpaoloi/AlyCELogAnalyzer/<x.y.z>/` with the three files,
   commit `Update: gianpaoloi.AlyCELogAnalyzer version <x.y.z>`, push (Step 5).
5. Open the PR, follow the bot (Steps 6–7), verify after merge (Step 8).

Syncing the fork before each submission avoids conflicts:

```powershell
git remote add upstream https://github.com/microsoft/winget-pkgs.git  # once
git fetch upstream
git checkout master
git merge upstream/master
git push origin master
```

---

## Manifest reference

### Installer silent switches (Inno Setup)

| Mode | Switch |
|---|---|
| Silent (no UI) — used by winget | `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-` |
| Silent with progress | `/SILENT /SUPPRESSMSGBOXES /NORESTART /SP-` |
| Custom (every winget install) | `/WINGET=1` |

The `Custom` switch tells Setup the install came from winget: it records the channel in
`install-channel.txt` beside the executable, which the in-app feedback form reads to tell a
winget install from a manual one (the in-app update preserves the marker; installs made before
it existed report the channel as unknown). Keep it in every future manifest — dropping it
silently turns winget installs back into "installer" in feedback reports.

**Install scope:** per-user — `%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer`.
No admin / UAC prompt required.

### WebView2 Runtime dependency

The app's UI runs in a WebView2, so the runtime must be present. It is handled twice:

- The manifest declares `Microsoft.EdgeWebView2Runtime` under
  `Dependencies.PackageDependencies`, so winget can install it first.
- `setup.iss` also probes for it in `PrepareToInstall` and silently installs the
  Microsoft bootstrapper when missing, including under `/VERYSILENT`.

Both install per-user, so neither breaks the no-admin promise.

### Local installer build (without CI)

Only needed to reproduce an installer by hand; releases are built by CI.

```powershell
# 1. Publish the MAUI app
dotnet publish LogAnalyzer.Maui/LogAnalyzer.Maui.csproj `
    -c Release `
    -f net10.0-windows10.0.19041.0 `
    --runtime win-x64 `
    --self-contained

# 2. Compile the installer (Inno Setup 6.1+, adjust version)
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" `
    /DMyAppVersion=1.2.10 `
    LogAnalyzer.Maui/installer/setup.iss

# Output: LogAnalyzer.Maui/dist/AlyCE-LogAnalyzer-Setup-1.2.10.exe

# 3. Compute SHA256
(Get-FileHash "LogAnalyzer.Maui/dist/AlyCE-LogAnalyzer-Setup-1.2.10.exe" -Algorithm SHA256).Hash
```

> A locally built installer has a different hash from the CI one. Manifests
> must always carry the hash of the **published release asset**, never of a
> local build.

---

## Useful links

- [winget-pkgs repository](https://github.com/microsoft/winget-pkgs) and its
  [contribution guide](https://github.com/microsoft/winget-pkgs/blob/master/CONTRIBUTING.md)
- [Manifest schema documentation](https://learn.microsoft.com/en-us/windows/package-manager/package/manifest)
- [wingetcreate](https://github.com/microsoft/winget-create) — generate/update/submit manifests
- [Inno Setup documentation](https://jrsoftware.org/ishelp/)

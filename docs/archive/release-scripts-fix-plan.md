> **Archived 2026-12-31.** Implemented or superseded; kept as a historical record. See the [documentation index](../README.md).

# Release scripts fix plan (set-version.ps1, setup-winget.ps1)

- **Date:** 2026-12-30
- **Base:** `main` @ `e174ed5` (Phase 2/3 security merged via PR #48/#49)
- **Branch:** `fix/release-scripts-winget` — `main` untouched, no PR opened by the agent
- **Parallel work:** Dependabot PRs #50-#52 (workflow action bumps) and the logo branch
  may touch README/CHANGELOG; this branch touches scripts, `winget-readme.md` and
  the README release section only, so merge order is not critical. No CHANGELOG
  entry: scripts/tooling/docs only.
- **Language rule:** repository documentation and code comments in English;
  in-app documentation and UI strings stay en/it/sq.

## Findings being fixed (audit 2026-12-30)

1. **High — double winget submission.** `setup-winget.ps1` checks whether the
   version exists in microsoft/winget-pkgs, not whether a PR for
   `TeamSystem.AlyCELogAnalyzer` is already open (microsoft/winget-pkgs#514167
   is still open). Submitting a new version now would open a second
   "New package" PR. Fix: query open winget-pkgs PRs for the package before
   submitting and stop with an explicit message naming them; `-NoSubmit`
   remains the way to only refresh manifests.
2. **Medium — stale manifest metadata.** `ReleaseDate` (installer manifest) and
   `ReleaseNotesUrl` (locale manifest) still point at 1.2.10; no script
   updates them. Fix: fill both from the published release
   (`published_at`, `html_url`) in the same planned-edit pass.
3. **Medium — submit idempotency.** Re-running with an existing fork branch or
   an already-open submission PR can fail on push or duplicate the PR, and the
   fork is never synced with upstream. Fix: sync the fork default branch with
   upstream before cloning, reuse an existing submission branch by resetting it
   to upstream master, and if a PR for this version already exists report its
   URL instead of opening another.
4. **Low — set-version hardening.** Version regex aligned with
   `.github/workflows/release.yml` (no leading zeros, suffix shape); `gh auth
   status` checked up front when a PR will be opened; branching from a branch
   other than the base is refused unless `-Force` (commits would leak into the
   release PR).
5. **Low — documentation.** `winget-readme.md` and the README release section
   updated for Linux/macOS archives, attestations, and the `release`
   environment approval gate after pushing the tag.

## Defaults chosen

- Open-PR guard applies to any open winget-pkgs PR mentioning the package id,
  not only the same version: a pending first submission blocks an "Update"
  submission just as much. The message names each PR and says to wait for the
  merge or re-run with `-NoSubmit`.
- The guard needs `gh` authenticated; when `gh` is missing/unauthenticated the
  submit step already refuses, and the early check degrades to a warning so
  `-WhatIf`/manifest refresh still work.
- Existing fork submission branch is force-reset to upstream `master` before
  committing: the branch is script-owned (`TeamSystem.AlyCELogAnalyzer-<version>`)
  and its content is regenerated from the manifests.
- No real submission or release is performed to verify; verification is
  PowerShell parsing where available plus logic/regex simulation, declared in
  the final report. `-WhatIf` on Windows remains the maintainer's final check.

## Status

- [x] Plan published
- [x] setup-winget.ps1: open-PR guard, ReleaseDate/ReleaseNotesUrl, idempotent submit
- [x] set-version.ps1: regex, gh auth, base-branch guard
- [x] Docs: winget-readme.md, README release section
- [x] Verification

## Verification (2026-12-30)

- Version regex simulated against accepted/rejected shapes (leading zeros and
  malformed suffixes rejected, `1.3.0-rc1` accepted); manifest edit patterns
  matched against the current manifests.
- `pwsh` is not available in the agent environment, so no PowerShell parse or
  `-WhatIf` run was possible here. On Windows before the next release:
  `./set-version.ps1 <version> -WhatIf` and `./setup-winget.ps1 -WhatIf`
  (the latter should name the still-open winget-pkgs PR as a warning).
- No real submission, tag or release was performed.

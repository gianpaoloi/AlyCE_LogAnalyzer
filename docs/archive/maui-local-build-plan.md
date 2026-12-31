> **Archived 2026-12-31.** Implemented or superseded; kept as a historical record. See the [documentation index](../README.md).

# MAUI local build without the tizen workload — plan

- **Date:** 2026-12-30
- **Base:** `main` @ `e174ed5` (Phase 3 supply chain merged via PR #49)
- **Branch:** `fix/maui-senza-tizen` — `main` untouched, no PR opened by the agent
- **Parallel branches:** logo (`feature/logo-restyling`), release scripts
  (`fix/release-scripts-winget`), Dependabot PRs on workflows. Overlap: none expected —
  this branch touches `LogAnalyzer.Maui/LogAnalyzer.Maui.csproj`, `LogAnalyzer.Maui/README.md`,
  a new `eng/` script and this plan.
- **Language rule:** repository documentation and code comments in English; in-app
  documentation and UI strings stay en/it/sq.
- **Changelog:** none — build/tooling only, no app or installer behaviour change.

## Problem

After the Phase 3 merge, `global.json` pins SDK 10.0.405. On the maintainer's machine
(SDK 10.0.405 + 11.0.101, Visual Studio workloads android/ios/maccatalyst/maui-windows at
manifest 10.0.0/10.0.100, no admin rights) restoring `LogAnalyzer.Maui` fails with:

- NU1015: `Microsoft.AspNetCore.Components.WebView.Maui` and `Microsoft.Maui.Controls`
  have no version specified (`Version="$(MauiVersion)"`, and `MauiVersion` is supplied by
  the installed MAUI workload packs);
- NETSDK1147: the `maui-tizen` workload must be installed.

## Diagnosis (verified by reproduction)

The project does **not** need tizen: it is Windows-only
(`net10.0-windows10.0.19041.0`), and in the MAUI workload manifest `maui-windows` extends
only `maui-blazor` → `maui-core`; `maui-tizen` is a sibling under `maui-mobile`, not a
dependency of `maui-windows`.

NETSDK1147 names `maui-tizen` because the SDK's missing-pack resolver suggests *a*
workload that provides the missing MAUI packs, and tizen is the one not installed.
Reproduced in a clean user-local SDK 10.0.405 with no workloads: restore of a minimal
Windows-only MAUI project fails with exactly NETSDK1147 naming `maui-tizen`. After
`dotnet workload install maui-windows` **only** (manifest 10.0.110), restore succeeds —
no tizen, no NU1015. The maintainer's machine has the packs at manifest 10.0.0, older than
what SDK band 10.0.400 expects (10.0.110), so the packs count as missing and
`MauiVersion` stays empty.

So there is no project property to "exclude tizen" — tizen was never required. The fix is
to get current `maui-windows` packs for the pinned SDK band without admin rights, and to
stop depending on the workload for the package version.

## Changes

1. **Pin `MauiVersion` in the csproj** to the current servicing release (10.0.110,
   matching the workload manifest for SDK 10.0.405). NU1015 disappears even on a machine
   whose workload packs are missing or stale, restore becomes reproducible (audit D4
   noted the version was unpinned), and CI uses the same version it already resolves.
   Bump it together with the SDK pin in `global.json`.
2. **`eng/setup-local-dotnet.ps1`** — installs the SDK from `global.json` plus the
   `maui-windows` workload only into a user-local folder
   (`%USERPROFILE%\.dotnet-alyce` by default) via Microsoft's `dotnet-install.ps1`.
   No admin rights, machine SDK and Visual Studio untouched. Prints the exact session
   commands to build with it.
3. **Document** the no-admin route and the NETSDK1147/maui-tizen explanation in
   `LogAnalyzer.Maui/README.md` (*Run* section).

## Defaults chosen

- User-local SDK instead of relaxing `global.json` (`rollForward: latestMajor` would
  silently build with SDK 11 locally while CI pins 10.0.405 — the opposite of the
  Phase 3 reproducibility goal).
- `MauiVersion` pinned to 10.0.110, the manifest version the pinned SDK installs today;
  it is a servicing pin, not a feature choice, and moves with `global.json`.
- The MAUI lock file opt-out stays: generating `packages.lock.json` still needs a
  Windows restore, which the local SDK now makes possible without admin — follow-up,
  not part of this branch.

## Verification

- Reproduced NETSDK1147 (`maui-tizen`) and its disappearance after installing only
  `maui-windows` in a clean user-local SDK 10.0.405 (Linux sandbox, minimal project,
  `EnableWindowsTargeting` for the restore).
- Not verified here: the real Windows build/publish and the PowerShell script on the
  maintainer's machine. Exact commands are in `LogAnalyzer.Maui/README.md`.
- CI risk: low. The csproj pin matches what CI already resolves; the script and docs do
  not run in CI. First CI run on the branch is the proof.

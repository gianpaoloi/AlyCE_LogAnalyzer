# Logo implementation plan

Status: implemented on this branch (2026-12-30); verified by rendering
appicon/foreground/favicon/transparent at 16/24/32/48/64 px on light and
dark backgrounds (favicon dots readable at 16 px, full logo from 32 px).
MAUI/Windows build not run in this environment; no code logic changed. Branch `feature/logo-restyling` from `main@99a7fcb`.
No pull request: merging is the owner's decision. `main` stays untouched.

## What was already on main (verified live, 2026-12-30)

The owner had already applied most of the branding directly on `main`:
approved SVG assets in `docs/assets/` (navy stylized wing, transparent
purple-outline feathered wing, both 16x16 favicon candidates), the owner
ICO set (`docs/assets/icone_ico-v2.zip`, `docs/assets/ala_asset-v3/`),
`MauiIcon` from `Resources/AppIcon/alyce.png`, Windows `ApplicationIcon`
and Inno Setup `SetupIconFile` from `alyce.ico`, splash `splash.png`,
`favicon.ico` + `logo.png` in both wwwroots, sidebar brand logo, and a
changelog entry ("New branding..."). The old roadmap branch
`docs/logo-restyling-roadmap` no longer exists on the remote; its assets
are on `main`, so nothing had to be reconstructed.

## Remaining gaps this branch closes

1. `LogAnalyzer.Maui/Resources/AppIcon/appicon.svg` / `appiconfg.svg`
   still hold the default .NET template artwork. Replace them with the
   approved navy logo (background) and its foreground (document + wing),
   so the SVG sources match the shipped PNG/ICO. The csproj keeps using
   `alyce.png`/`alyce.ico`; no build behaviour change.
2. SVG favicon: add `favicon.svg` (three-dots simplified variant as the
   reversible default, pending the owner's choice between the two 16x16
   candidates) to both wwwroots and link it before `favicon.ico`.
3. README header: show the transparent logo above the title.
4. Roadmap section D in `docs/esecuzione-linux-macos.md` still says
   "not yet implemented": update it (in English, per repo rule) to the
   implemented state, recording the intentional navy/transparent wing
   divergence (owner decision 2026-12-29: navy keeps the stylized wing)
   and the pending favicon choice.
5. Changelog entry for the app-visible part (SVG favicon).

## Defaults chosen

- Favicon 16x16 default: three-dots variant, reversible by swapping one
  file; the red-dot-plus-line candidate stays in `docs/assets/`.
- Social preview: cannot be set from the repository; the owner uploads
  `docs/assets/ala_asset-v3/ala.png` in GitHub Settings > Social preview.
- Binary assets (PNG/ICO) are already in the repo; the connector route
  is text-only, so no new binaries are added here.

## Overlap

Open branches `fix/sicurezza-fase-2` and `fix/sicurezza-fase-3-supply-chain`
also touch `CHANGELOG.md` (Unreleased). Merge order: security phases
first, then this branch, resolving the changelog section if needed.

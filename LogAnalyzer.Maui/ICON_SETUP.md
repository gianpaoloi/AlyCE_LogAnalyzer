# AlyCE Log Analyzer icon assets

The branding is already applied; there is no setup step left. This note maps
each shipped icon to its source asset so the set can be regenerated or
replaced consistently. (The previous version of this file described the old
`log_15199.png` / `copy-icon.ps1` flow, which no longer exists.)

## Where each icon comes from

| Surface | Shipped file | Wired in |
| --- | --- | --- |
| MAUI app icon | `LogAnalyzer.Maui/Resources/AppIcon/alyce.png` | `<MauiIcon>` in `LogAnalyzer.Maui.csproj` |
| Windows executable, window and taskbar | `LogAnalyzer.Maui/alyce.ico` | `<ApplicationIcon>` plus a copied `Content` item in the csproj |
| Inno Setup installer | `LogAnalyzer.Maui/installer/alyce.ico` | `SetupIconFile=alyce.ico` in `installer/setup.iss` |
| Splash screen | `LogAnalyzer.Maui/Resources/Splash/splash.png` | `<MauiSplashScreen>` in the csproj |
| Web favicon (web host and MAUI WebView) | `favicon.svg` + `favicon.ico` in both `LogAnalyzer/wwwroot/` and `LogAnalyzer.Maui/wwwroot/` | linked from `App.razor` / `index.html` |
| In-app sidebar logo | `logo.png` in both wwwroots | layout markup |

## Source artwork

Approved sources live in `docs/assets/`:

- `alyce-logo-concept-v1.svg` — navy version, stylized wing in three
  longitudinal shades. This is the app/installer/favicon artwork.
- `alyce-logo-concept-v1-transparent.svg` — transparent version, purple
  document outline and feathered wing close to the owner's ICO. Used for
  the README header and light/dark backgrounds. The two wings intentionally
  differ (owner decision, 2026-12-29); do not align them.
- `alyce-logo-favicon-16-dots.svg` — simplified 16x16 favicon, three
  severity dots, no lines. Currently shipped as `favicon.svg` in both
  wwwroots (reversible default, pending the owner's final choice).
- `alyce-logo-favicon-16.svg` — alternative 16x16 candidate, single red
  dot plus one thick line. To switch, copy it over both `favicon.svg`
  files.
- `icone_ico-v2.zip` and `ala_asset-v3/` — the owner's multi-resolution
  ICO set (transparent, navy squircle/circle/square, 16-256 px) and the
  `ala.png` / `ala-svg.svg` artwork.

`LogAnalyzer.Maui/Resources/AppIcon/appicon.svg` and `appiconfg.svg` hold
the same navy logo as background/foreground SVG sources, matching the
shipped PNG/ICO, in case the MAUI icon is ever regenerated from SVG.

## Regenerating the shipped files

1. Edit the SVG source in `docs/assets/` first, then re-export the derived
   files; never edit only a derived PNG/ICO.
2. `alyce.png`: export the navy SVG at 1024x1024 PNG. MAUI's resizer
   derives the platform sizes from it at build time.
3. `alyce.ico` (both copies, project root and `installer/`): build a
   multi-resolution ICO (16/24/32/48/64/128/256 px) from the navy artwork,
   or reuse the matching file from `docs/assets/ala_asset-v3/`. Keep the
   two copies identical.
4. `splash.png`: export the logo centred on the splash background colour
   declared in the csproj (`#0f1021`).
5. Favicons: copy the chosen 16x16 candidate to both wwwroots as
   `favicon.svg`, and regenerate both `favicon.ico` files from the same
   artwork. Verify legibility at 16/24/32 px on light and dark
   backgrounds; the full logo only reads from 32 px up.
6. Rebuild (`dotnet build` on Windows for the MAUI head) and check the
   executable, taskbar, installer and browser tab icons.

Binary assets (PNG/ICO) are committed from a local clone; the GitHub
connector route used by automation is text-only.

## Manual step: GitHub social preview

The repository social preview cannot be set from the repo. Upload
`docs/assets/ala_asset-v3/ala.png` in GitHub Settings > Social preview
whenever the artwork changes.

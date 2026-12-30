# Icon and logo assets

Map of the AlyCE branding assets: which file ships on each surface, where it is
wired, and how to regenerate everything coherently. The old
`log_15199.png` / `copy-icon.ps1` flow is gone; do not use it.

## Shipped files and wiring

| Surface | Shipped file | Wired in |
| --- | --- | --- |
| MAUI app icon | `LogAnalyzer.Maui/Resources/AppIcon/alyce.png` | `MauiIcon` in `LogAnalyzer.Maui.csproj` |
| Windows executable icon | `LogAnalyzer.Maui/alyce.ico` | `ApplicationIcon` (Windows target) in `LogAnalyzer.Maui.csproj` |
| Window / taskbar icon | `alyce.ico` copied beside the executable | `Content` item in the csproj; applied at startup in `App.xaml.cs` (multi-size ICO, sharper than the single frame MAUI generates from the PNG) |
| Installer icon | `LogAnalyzer.Maui/installer/alyce.ico` | `SetupIconFile=alyce.ico` in `installer/setup.iss` |
| Splash screen | `LogAnalyzer.Maui/Resources/Splash/splash.png` | `MauiSplashScreen` in the csproj (`Color="#0f1021"`, `BaseSize="256,256"`) |
| Web favicon (web host) | `LogAnalyzer/wwwroot/favicon.ico` | served from the web host wwwroot |
| Web favicon (MAUI WebView) | `LogAnalyzer.Maui/wwwroot/favicon.ico` | linked from `LogAnalyzer.Maui/wwwroot/index.html` |
| Sidebar logo | `logo.png` in both wwwroots (`LogAnalyzer/wwwroot/`, `LogAnalyzer.Maui/wwwroot/`) | `NavMenu.razor` in `LogAnalyzer.Core` (`<img class="brand-logo" src="logo.png">`) |

Keep the two `alyce.ico` copies (project root and `installer/`) and the two
wwwroot pairs (`favicon.ico`, `logo.png`) identical.

## Approved sources

Vector sources live in `docs/assets/`:

- `alyce-logo-concept-v1.svg` — navy-background logo: white log document with
  green/orange/red severity dots and a stylized purple wing on the right, in
  three longitudinal shades. Used for the app icon, installer and favicon.
- `alyce-logo-concept-v1-transparent.svg` — transparent variant: violet outline
  around the document and a wide layered feathered wing matching the original
  ICO. Used where a transparent background is needed (README, splash-style
  surfaces).
- `alyce-logo-favicon-16.svg` and `alyce-logo-favicon-16-dots.svg` — simplified
  16x16 favicon candidates (single red dot plus one line, or the three severity
  dots with no lines). The full logo is only legible from 32 px up; at 16 px
  use a simplified variant.
- `icone_ico-v2.zip` and `ala_asset-v3/` — the multi-resolution ICO set and
  the exported asset bundle the shipped PNG/ICO files were taken from.

The navy and transparent variants intentionally have different wings
(stylized vs ICO-like feathered). Do not align them without a new decision.

`Resources/AppIcon/appicon.svg` and `appiconfg.svg` are still the default
.NET template files and are not used: the icon comes from `alyce.png`. If
icons are ever regenerated from SVG, replace those two files first.

## Regenerating

1. Edit the source SVG in `docs/assets/` first; never edit only a shipped
   raster.
2. Re-export `alyce.png` (1024x1024) from the navy variant and replace
   `Resources/AppIcon/alyce.png` and `Resources/Splash/splash.png`.
3. Rebuild the multi-resolution `alyce.ico` (16/32/48/64/128/256 px) and
   replace both copies (project root and `installer/`), keeping them
   identical.
4. Re-export `favicon.ico` and `logo.png` into both wwwroots, keeping the
   pairs identical; verify the favicon at 16/24/32 px on light and dark
   backgrounds, using a simplified 16x16 candidate if detail disappears.
5. Binary assets (PNG/ICO/ZIP) are committed from a local clone; they cannot
   go through text-only tooling.
6. Build and check the executable, taskbar, installer and sidebar surfaces
   before release.

## GitHub social preview

The repository social preview image is set manually in GitHub
(Settings -> General -> Social preview) and cannot be configured from the
repository. Upload `docs/assets/ala_asset-v3/ala.png` there after a branding
change.

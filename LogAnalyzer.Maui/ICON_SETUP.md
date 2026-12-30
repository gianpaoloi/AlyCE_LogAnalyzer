# Icon and logo assets

Map of the AlyCE branding assets: which file ships on each surface, where it is
wired, and how to regenerate everything coherently. The old
`log_15199.png` / `copy-icon.ps1` flow is gone; do not use it.

The canonical exported icon set is `docs/assets/ala_asset-v3/`. Use the files
in that folder as the source for every icon surface below; do not pick icons
from older bundles or ad-hoc exports.

## Canonical assets: `docs/assets/ala_asset-v3/`

| Asset | What it is | Used for |
| --- | --- | --- |
| `ala-svg.svg` | Vector source of the wing/log mark | Regenerating every raster/ICO below |
| `ala.png` | Large PNG export | GitHub social preview upload; reference raster |
| `ala_blu_navy_circle.ico` | Multi-resolution ICO, navy circular background | Alternative Windows icon variant (not currently shipped) |
| `ala_blu_navy_square.ico` | Multi-resolution ICO, navy square background | Alternative Windows icon variant (not currently shipped) |
| `ala_trasparent.ico` | Multi-resolution ICO, transparent background | Alternative Windows icon variant (not currently shipped) |
| `favicon.ico` | Favicon ICO | Shipped as-is in both wwwroots (byte-identical copies) |
| `icona_blu_navy_squircle.ico` | Multi-resolution ICO, navy squircle background | Source variant for the shipped Windows/installer icon |

## Shipped files and wiring

| Surface | Shipped file | Source in `ala_asset-v3/` | Wired in |
| --- | --- | --- | --- |
| MAUI app icon | `LogAnalyzer.Maui/Resources/AppIcon/alyce.png` | Derived from `ala-svg.svg` / `ala.png` (not byte-identical to either) | `MauiIcon` in `LogAnalyzer.Maui.csproj` |
| Windows executable icon | `LogAnalyzer.Maui/alyce.ico` | Derived from the navy ICO variant (not byte-identical to any single `ala_asset-v3` ICO) | `ApplicationIcon` (Windows target) in `LogAnalyzer.Maui.csproj` |
| Window / taskbar icon | `alyce.ico` copied beside the executable | Same shipped `alyce.ico` as above | `Content` item in the csproj; applied at startup in `App.xaml.cs` (multi-size ICO, sharper than the single frame MAUI generates from the PNG) |
| Installer icon | `LogAnalyzer.Maui/installer/alyce.ico` | Same shipped `alyce.ico` as above | `SetupIconFile=alyce.ico` in `installer/setup.iss` |
| Splash screen | `LogAnalyzer.Maui/Resources/Splash/splash.png` | Same image as the shipped `alyce.png`, derived from `ala-svg.svg` / `ala.png` | `MauiSplashScreen` in the csproj (`Color="#0f1021"`, `BaseSize="256,256"`) |
| Web favicon (web host) | `LogAnalyzer/wwwroot/favicon.ico` | `favicon.ico`, byte-identical copy | served from the web host wwwroot |
| Web favicon (MAUI WebView) | `LogAnalyzer.Maui/wwwroot/favicon.ico` | `favicon.ico`, byte-identical copy | linked from `LogAnalyzer.Maui/wwwroot/index.html` |
| Sidebar logo | `logo.png` in both wwwroots (`LogAnalyzer/wwwroot/`, `LogAnalyzer.Maui/wwwroot/`) | Derived from `ala-svg.svg` / `ala.png` (not byte-identical; no dedicated sidebar PNG in `ala_asset-v3/`) | `NavMenu.razor` in `LogAnalyzer.Core` (`<img class="brand-logo" src="logo.png">`) |

Keep the two `alyce.ico` copies (project root and `installer/`) and the two
wwwroot pairs (`favicon.ico`, `logo.png`) identical.

Surfaces whose shipped file is not a byte-identical copy of an
`ala_asset-v3/` asset: MAUI app icon, Windows executable/window/installer
icon, splash screen and sidebar logo. They are exports derived from that set;
when regenerating, re-export them from `ala-svg.svg` (or the navy ICO variant
for `alyce.ico`) instead of editing the shipped raster directly. If a future
export is meant to be a direct copy, replace the shipped file with the
`ala_asset-v3/` file itself so this table can say byte-identical.

## Other sources in `docs/assets/`

Outside `ala_asset-v3/`, `docs/assets/` also holds the concept vectors
(`alyce-logo-concept-v1.svg`, `alyce-logo-concept-v1-transparent.svg`,
simplified 16x16 favicon candidates) and `icone_ico-v2.zip`. These are design
history and candidates, not the canonical export set: the navy and
transparent variants intentionally have different wings (stylized vs ICO-like
feathered), and that divergence is recorded there. For shipped icons, start
from `ala_asset-v3/` above.

`Resources/AppIcon/appicon.svg` and `appiconfg.svg` are still the default
.NET template files and are not used: the icon comes from `alyce.png`. If
icons are ever regenerated from SVG, replace those two files first, using
`docs/assets/ala_asset-v3/ala-svg.svg` as the source.

## Regenerating

1. Edit `docs/assets/ala_asset-v3/ala-svg.svg` first; never edit only a
   shipped raster. Re-export `ala.png` and the ICO variants in
   `ala_asset-v3/` from it.
2. Re-export `alyce.png` (1024x1024) and replace
   `Resources/AppIcon/alyce.png` and `Resources/Splash/splash.png`.
3. Rebuild the multi-resolution `alyce.ico` (16/32/48/64/128/256 px) from the
   navy ICO variant and replace both copies (project root and `installer/`),
   keeping them identical.
4. Copy `docs/assets/ala_asset-v3/favicon.ico` into both wwwroots and
   re-export `logo.png` into both wwwroots, keeping the pairs identical;
   verify the favicon at 16/24/32 px on light and dark backgrounds.
5. Binary assets (PNG/ICO/ZIP) are committed from a local clone; they cannot
   go through text-only tooling.
6. Build and check the executable, taskbar, installer and sidebar surfaces
   before release.

## GitHub social preview

The repository social preview image is set manually in GitHub
(Settings -> General -> Social preview) and cannot be configured from the
repository. Upload `docs/assets/ala_asset-v3/ala.png` there after a branding
change.

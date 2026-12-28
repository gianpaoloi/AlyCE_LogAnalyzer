<!--
  Template inserito automaticamente nelle note di ogni GitHub Release dal
  workflow di release (step "Build release notes"): il segnaposto {version}
  viene sostituito con la versione del tag. Questo commento non viene
  pubblicato. Se il workflow non è ancora attivo, il testo qui sotto può
  essere copiato a mano nelle note, sostituendo {version}.
  Guida completa (italiano): docs/esecuzione-linux-macos.md
-->
### Linux and macOS: install and run

The `.tar.gz` archives are the self-hosted web build: the same app, running
as a self-contained server on a loopback port with your browser as the UI.
No .NET runtime, no installer and no admin rights are needed.

**1. Pick the right archive**

| Archive | For |
|---|---|
| `AlyCE-LogAnalyzer-{version}-linux-x64.tar.gz` | Linux x64 |
| `AlyCE-LogAnalyzer-{version}-osx-arm64.tar.gz` | macOS on Apple Silicon (M1 and later) |
| `AlyCE-LogAnalyzer-{version}-osx-x64.tar.gz` | macOS on Intel |

Not sure which Mac you have? Apple menu → *About This Mac*: *Chip* means
Apple Silicon, *Processor* means Intel.

**2. (Optional) Verify the download**

Compare the SHA256 of the downloaded file with the one in the SHA256
section below:

```bash
# Linux
sha256sum AlyCE-LogAnalyzer-{version}-linux-x64.tar.gz
# macOS
shasum -a 256 AlyCE-LogAnalyzer-{version}-osx-arm64.tar.gz
```

**3. Extract and start**

```bash
tar -xzf AlyCE-LogAnalyzer-{version}-linux-x64.tar.gz
cd <extracted-folder>
./AlyCE-LogAnalyzer.sh
```

On macOS you can instead double-click `AlyCE-LogAnalyzer.command` in Finder.
If your extractor dropped the executable bit from the script, start it with
`bash AlyCE-LogAnalyzer.sh`.

The launcher picks a free loopback port (5000 by default, walking up if it
is taken; set `ALYCE_PORT=5050` to prefer another), starts the server bound
to `127.0.0.1` only — it has no authentication, by design, so it is never
reachable from the network — and opens your browser on it. Press **Ctrl+C**
in the terminal (or close the terminal) to stop the server; closing the
browser tab alone does not stop it.

**Command-line tool:** the archive also contains `alyce-log` (the `cli/` folder
plus the wrapper script), which anonymizes log files, folders and ZIPs with
no UI and no browser: `./alyce-log anonymize app.log` (`bash alyce-log` if
the executable bit was lost; `./alyce-log help` lists the commands). It uses
the same JSON rules as the app's Config page (`-c rules.json`).

**macOS Gatekeeper:** the archive is not signed or notarized yet, so macOS
may refuse the first start ("developer cannot be verified" / "file is
damaged"). Right-click (Ctrl+click) `AlyCE-LogAnalyzer.command` → *Open* →
*Open*; if it is still blocked, use *System Settings → Privacy & Security →
Open Anyway*, or remove the quarantine flag from the extracted folder:
`xattr -dr com.apple.quarantine <extracted-folder>`. This is expected for
non-notarized software, not a broken archive.

**Updating:** there is no auto-update on Linux/macOS. The app still tells
you in the sidebar when a newer release exists; download the new archive,
extract it and replace the old folder. Your data lives outside the
extracted folder (`~/.local/share/TeamSystem/AlyCE Log Analyzer Data/` on
Linux, `~/Library/Application Support/TeamSystem/AlyCE Log Analyzer Data/`
on macOS), so replacing the folder does not touch it. To uninstall, delete
the extracted folder — and the data folder above if you also want your
settings and saved presets gone.

**Known differences from the Windows desktop app:** no `.log` file
association (load files by path with the built-in file browser — the better
route for large logs — or drag them onto the page); no native file dialog;
saved secrets (AI API key, Grafana token/cookie) live in the macOS Keychain
/ Linux Secret Service (GNOME Keyring, KWallet), with a logged fallback to
unencrypted on-disk keys when no keyring is reachable; on macOS the
firewall may ask about incoming connections the first time you start the
Network Live Watch UDP listener, and protected folders (Documents, Desktop,
Downloads) may need a permission grant in *Privacy & Security* before
path-based loads from them succeed.

# AlyCE Log Analyzer

**Read, filter and tail structured application logs on Windows, Linux and macOS.** Point it at a folder of `.log` files —
or a ZIP straight off a server — and it parses them into something you can search, chart, group by error
and watch live. It is a desktop app rather than a service: the logs stay on the machine, except for the
text you explicitly send to an AI provider you configured (AI assistance is off by default; see [Privacy](#privacy)).

On Windows it is a desktop app built with .NET MAUI + Blazor Hybrid; on Linux and macOS it runs
as the self-hosted web build in your browser (see [Linux and macOS](#linux-and-macos)).
Self-contained on every platform: no .NET runtime to install.

AlyCE Log Analyzer is a personal project by Gianpaolo (gianpaoloi). It is not a TeamSystem product and is not affiliated with or endorsed by TeamSystem; it analyzes AlyCE-format logs produced by other software.
A companion command-line tool, `ala`, anonymizes logs without opening the UI (see [Command line](#command-line-anonymize-logs-without-the-ui)).

![The Overview page: entry counts, error and warning totals, time span, and log volume stacked by level](docs/screenshots/01-overview.png)

---

## Contents

- [A quick tour](#a-quick-tour) — what the five pages do · [Grafana Cloud import](#grafana-cloud-import)
- [Features](#features)
- [System requirements](#system-requirements)
- [Install](#install) — Windows: [winget](#install-via-winget-pending-submission) · [manual](#manual-install) · [Linux and macOS](#linux-and-macos)
- [Benchmarks](#benchmarks) — load results, execution environment and how to re-run them
- [Command line](#command-line-anonymize-logs-without-the-ui) — anonymize files and folders without the UI
- [Staying up to date](#staying-up-to-date) — the built-in updater
- [Build from source](#build-from-source)
- [Versioning](#versioning) — how a git tag becomes a release · [setting the version](#setting-the-version)
- [Publishing a new release](#publishing-a-new-release)
- [Privacy](#privacy) — what stays local, what can leave the machine, and the [privacy policy](PRIVACY.md)
- [Projects](#projects)

---

## A quick tour

Five pages, grouped in the sidebar the way they divide up in practice: **File analysis** (Overview, Explorer,
Triage) over logs already written to disk, and **Live watch** (File Live Watch, Network Live Watch) over
events arriving as you look at them.

### Overview — is anything wrong?

The landing page after a load: how many entries came in, from how many files, across how many
environments and loggers, and how many of them are errors or warnings. Below that, log volume stacked by
level over the whole time span, and errors and warnings on their own axis so a spike is obvious.

The **Load files** panel collapses to a one-line summary once a load succeeds — visible in the screenshot
above as `1.356 entries · 2 files · …` — because after the first load the screen is better spent on the
logs than on the folder picker.

### Explorer — every line, filterable

![The Explorer page: search boxes, a draggable log volume chart, per-column filters and the log grid](docs/screenshots/02-explorer.png)

The full table. Search the message text, filter by level, environment, company or time from the column
headers, and add optional columns (correlation id, user, thread) from **Add columns…**. Drag a window on
the **Log volume** chart to restrict everything below it to that period; click a level in the legend to
drop it.

**Download** exports what you are currently looking at — filters applied — as CSV or in the original log
format.

**Saved views** (in **Search and options**, under **Advanced**) keep a named Explorer state: search text,
message and logger filters, advanced include/exclude rules, level/environment/company selections, excluded
loggers, visible columns, duplicate grouping and its sort. Type a name and **Save view**; pick a view and
**Apply** to put it back into the controls and re-run the query on the rows already loaded — applying never
reloads data. **Rename** and **Delete** work on the picked view, and saving under an existing name replaces
that view. The time window is deliberately not stored, because an absolute range from an old dataset would
usually select nothing on the next one; applying a view clears it. Views live in the app database, so they
survive restarts and travel with the configuration export/import, whose preview lists them by name and count
only, never by what they search for.

### Triage — group the noise

![The Triage page: 30 distinct issues grouped by signature, with occurrence counts and sample messages](docs/screenshots/03-triage.png)

The same errors and warnings, collapsed by message *signature* rather than listed one by one: 636
occurrences in the screenshot become 30 distinct issues, ordered by how often each happened. Volatile
parts of a message (ids, GUIDs, paths, durations) are normalised away before grouping, so one bug that
fired 153 times is one row instead of 153. Click a row to expand the occurrences behind it.

This is usually the fastest way into an unfamiliar log: read fifteen rows instead of fifteen thousand.

### Incident analysis — what changed, and a report you can share

The Triage page also carries an **Incident analysis** card for the classic incident question: *what is
new since it last worked?*

1. Load a known-good dataset (for example yesterday's log, or the same service before a deploy) and press
   **SET BASELINE**. Only aggregated signature statistics are kept — level, logger, masked message
   signature, count, first/last seen and one sample message per signature. The entries themselves are
   not retained, so there is no second snapshot in memory and the load guardrail is unaffected.
2. Load the incident dataset. Triage compares it against the baseline and lists **new signatures**
   (errors first), **vanished signatures** and **changed volume** for signatures present in both.
   The comparison key is `Level|Logger|Signature`, where the signature masks volatile parts of the
   message (numbers, ids, GUIDs, quoted values), so the same error with different ids does not show up
   as new. A signature that only changed logger or level counts as vanished plus new.
3. Press **HTML REPORT** to download a self-contained report: one HTML file, inline CSS, no external
   requests, a restrictive Content-Security-Policy (`default-src 'none'`), readable offline in any
   browser. It contains the summary, the baseline comparison when one is set, and the top signature
   groups (up to 100 per section).

Every string taken from the log passes through the same redactor used for AI requests and is
HTML-escaped, and the report header declares how many values were masked. Redaction is **best-effort,
not a guarantee**: patterns it does not recognise can survive, so review the file before sharing it.
If anonymization was incomplete — for example a load warning — the report says so in a warning banner
instead of presenting itself as clean. Bookmarks are not included yet, and the two datasets are not
loaded at the same time: the baseline is the aggregate captured in step 1.

### File Live Watch — tail a file as it is written

![File Live Watch actively tailing a log file: a WATCHING badge, 761 lines read, and rows arriving with level badges](docs/screenshots/04-live-watch.png)

Follow a log while it grows, on a local path or a UNC share. Tick **from start** to read the existing
contents first. The same column filters apply to the tail, so you can watch only errors from one
environment.

Untick **auto-scroll** to freeze the view on the lines currently shown — the tail keeps reading and
buffering behind it, and a *Show N new lines* button catches you up. That means you can read or click a
row without it sliding away, which is otherwise the fundamental problem with tailing a busy log.

### Network Live Watch — no file at all

Some processes are awkward to read from a file: the log is on a machine you cannot reach, it is rotated
away before you get there, or the interesting run lasts thirty seconds. This page listens for log events
pushed straight at it over the network by [NLog's `NLogViewer`
target](https://github.com/NLog/NLog/wiki/NLogViewer-target), so an application can be watched while it
runs without writing anything you have to find.

Add the target to the sending application's `NLog.config` and restart it:

```xml
<target name="viewer" xsi:type="NLogViewer" address="udp://127.0.0.1:9999"
        includeScopeProperties="true" />
<logger name="*" minlevel="Trace" writeTo="viewer" />
```

(`includeScopeProperties` is what fills the Machine, Company, Username and Cid columns — it defaults to off.
On NLog 6 the target ships in the `NLog.Targets.Network` package; NLog 5 has it built in.)

Then set the same port on the page and press **Start listening**. The page shows the snippet for the port
you picked, with a **Copy** button, so there is nothing to remember. Events arrive with the same columns,
filters, logger tree, auto-scroll freeze and detail dialog as a tailed file — and **Download** writes them
out as `.log` lines, so a capture can be re-loaded on Overview or Explorer afterwards like any other log.

By default it binds the loopback address only, so it hears an application on this machine and opens no
port to the network. Tick **all interfaces** to also accept events from other machines.

### Pick a file instead of typing a path

![The Browse dialog: a filesystem browser with favourites, listing folders and files with size and modified date](docs/screenshots/06-file-browser.png)

**Browse…** opens a filesystem browser — drives, then folders, then files with size and modified date,
newest first. It browses the machine that reads the logs, which is the same machine the tail runs on, so
local paths and UNC shares both work. Pin the folders you keep coming back to with **Add to favorites**;
they are remembered between runs, as are the paths you have typed before. Right-click a file to open it
straight away instead of clicking it and then pressing **Select**.

You don't need the browser at all if you're already in Windows Explorer: right-click any `.log` file and
choose **Open with AlyCE Log Analyzer** to launch it there directly (added by the installer — see
[Install](#install)).

### Grafana Cloud import

Logs can come straight from Grafana Cloud's Loki, without exporting them first. Paste the Explore link from
the Loki logs page into the import dialog and press **Load**. The team, service, environment, level, field
and line-text filters, the datasource and the time range are read from the link, and you can edit, remove or
add any of them before importing.

Lines stream into Overview, Explorer and Triage while the download runs, with a progress line showing the
number of lines and the time of the newest one. **Cancel** keeps the lines loaded so far.

Sign in with the `grafana_session` cookie of your browser session or with a service account token. The **?**
beside the box explains where to find either, and a selector shows only the box for the chosen mode. Tick
**Remember sign-in on this computer** to keep it between runs: the token or cookie is stored encrypted for this
Windows account, and **Forget sign-in** removes it. Saved presets, the last link and which dialog sections
were open are remembered too.

### Built-in Quick Info

![The Quick Info page: in-app documentation of the log format and the workflow](docs/screenshots/05-quick-start.png)

The app documents itself — the log format it expects, the installation methods and the usual workflow — so
the README is not the only copy of that information. The page is a Markdown document with a clickable contents
menu on the left.

---

## Features

- Load log files from a local folder or a ZIP archive — drag & drop supported
- Path boxes remember previously used folders and files
- Interactive filtering and search across all columns
- Log volume time series stacked by level — drag it to filter a time window
- Real-time log tailing / live monitoring — pick the file to watch with a built-in browser (with favorites),
  and switch auto-scroll off to read a line while the tail keeps running
- Live monitoring over the network, with no log file involved — receives events from NLog's `NLogViewer`
  target over UDP, into the same grid, filters and export
- Right-click a file to open it — in the built-in browser, or straight from Windows Explorer's context menu
- Error and warning triage that groups occurrences by message signature
- Incident analysis: capture a baseline load, compare another dataset for new/vanished signatures and
  changed volume, and download a self-contained anonymized HTML report — see
  [Incident analysis](#incident-analysis--what-changed-and-a-report-you-can-share)
- Export filtered results to CSV or original log format
- Collapsible load / watch panels and side navigation to maximise screen space — the panels fold themselves
  once a load or a watch is under way
- Dark theme UI optimized for extended viewing sessions
- Import logs straight from Grafana Cloud Loki: filters are read from the Explore link and can be edited, lines
  stream in while the download runs, and Cancel keeps what is loaded
- Remembered Grafana sign-in, protected by the OS credential store (DPAPI on Windows, Keychain on
  macOS, Secret Service on Linux), plus saved import presets
- Command-line tool `ala` (included in every download) that anonymizes files, folders and ZIPs without the UI —
  see [Command line](#command-line-anonymize-logs-without-the-ui)
- Tells you when a new version has been released, and installs it for you

## System Requirements

- Windows 10 version 17763 (1809) or later — x64
- No .NET runtime required (self-contained)
- **Microsoft Edge WebView2 Runtime** — hosts the app's UI. Bundled with Windows 11; the installer
  downloads and installs it silently when missing (no admin rights needed). If you deploy the ZIP package
  instead, install it from
  [Microsoft](https://developer.microsoft.com/microsoft-edge/webview2/) — the app says so on startup if it
  can't find it.

On **Linux (x64)** and **macOS (Apple Silicon or Intel)** the app runs as the self-hosted web build:
a self-contained server on a loopback port with your browser as the UI. No .NET runtime and no
WebView2 are required — see [Linux and macOS](#linux-and-macos).

---

## Install

### Install via winget (pending submission)

```
winget install gianpaoloi.AlyCELogAnalyzer
```

> **Note:** this works only once the manifests have been submitted to the winget community repository
> and merged — publishing is done with [`setup-winget.ps1`](setup-winget.ps1), see
> [Publish to winget](#4-publish-to-winget). Until then, use the manual install below.
> The manifest files are in [`winget/manifests/`](winget/manifests/).

### Manual Install

On Windows every release ships two downloads on the [Releases](../../releases) page. Both contain
the same self-contained build — no .NET runtime is required either way. Linux and macOS downloads
are the three `.tar.gz` archives in [Linux and macOS](#linux-and-macos) below.

| Download | Use it when |
|---|---|
| `AlyCE-LogAnalyzer-Setup-{version}.exe` | **Recommended.** Installs per-user (no admin rights), adds Start-menu entries, installs the WebView2 runtime if it is missing, and updates itself: the app checks for new releases and installs them with one click. |
| `AlyCE-LogAnalyzer-{version}-win-x64.zip` | Portable / redistributable. Extract anywhere and run `Launch.bat`. Nothing is installed and nothing is written to the registry — handy for a locked-down machine, a network share or a USB stick. Requires the WebView2 runtime to be present already (see [System Requirements](#system-requirements)). |

The ZIP extracts to a single folder:

```
AlyCE-LogAnalyzer-{version}-win-x64/
├── Application/       the app and its runtime
│   └── ala.exe  the command-line tool, next to the app
├── Launch.bat         starts it from wherever you extracted it
├── ala.cmd      runs the command-line tool (see "Command line" below)
└── README.txt         usage instructions
```

### Linux and macOS

Every release also ships three archives of the self-hosted web build — the same app, served on a
loopback port and shown in your browser:

| Download | For |
|---|---|
| `AlyCE-LogAnalyzer-{version}-linux-x64.tar.gz` | Linux x64 |
| `AlyCE-LogAnalyzer-{version}-osx-arm64.tar.gz` | macOS on Apple Silicon |
| `AlyCE-LogAnalyzer-{version}-osx-x64.tar.gz` | macOS on Intel |

Extract the archive anywhere and start the launcher from the extracted folder:

```bash
tar -xzf AlyCE-LogAnalyzer-{version}-linux-x64.tar.gz
./AlyCE-LogAnalyzer.sh
```

On macOS you can instead double-click `AlyCE-LogAnalyzer.command` in Finder. The launcher picks a
free loopback port (5000 by default, walking up if it is taken; set `ALYCE_PORT` to prefer another),
starts the server, opens your browser on it, and stops the server when you press Ctrl+C or close
the terminal. If your extractor dropped the executable bit from the script, start it with
`bash AlyCE-LogAnalyzer.sh`. The server only ever binds to `127.0.0.1` — it has no authentication,
by design, so it is not reachable from the network. It accepts only loopback-host, same-origin
requests (against DNS rebinding and malicious web pages), and the launcher generates a random
per-launch access token, exchanged for a cookie when the browser first opens, so other local
users cannot use it either: open the app through the launcher, as a saved address without the
token is refused.

The archive also contains the command-line tool (`cli/` plus the `ala` wrapper), e.g.
`./ala anonymize app.log`; see [Command line](#command-line-anonymize-logs-without-the-ui).

Differences from the Windows desktop app:

- **No `.log` file association** — double-clicking a log file does not open the app. Load files by
  path with the built-in file browser, or drag them onto the page; drag & drop uploads the file
  through the local browser connection instead of passing its path, which is slower for files of
  hundreds of MB, so the path-based load is the better route for large logs.
- **No auto-update** — the app still tells you when a newer release exists, but updating means
  downloading the new archive and replacing the extracted folder.
- **Saved secrets live in the OS keyring.** The AI API key and the Grafana token/cookie are stored
  in the macOS Keychain / Linux Secret Service (GNOME Keyring, KWallet); only a reference is kept
  in the app database. Secrets saved by older versions migrate into the keyring on first read. If
  no keyring is reachable (headless session, no D-Bus), the app falls back to ASP.NET Core Data
  Protection and logs a warning — on Linux/macOS those keys are not encrypted at rest, so prefer a
  desktop session with a keyring.
- On macOS, the first time you start the **Network Live Watch** UDP listener, the system firewall
  may ask whether to allow incoming connections — that prompt is the listener opening its port.

The full guide — running on Linux and macOS step by step, Gatekeeper for the unsigned macOS
archive, where the data lives, every limitation against the Windows desktop app, and the release
checklist — is in [`docs/esecuzione-linux-macos.md`](docs/esecuzione-linux-macos.md) (Italian).
The short install-and-run help published on every release page comes from the template in
[`docs/release-notes-linux-macos.md`](docs/release-notes-linux-macos.md).

### Verify a download

Every Windows download (installer, portable ZIP) and every Linux/macOS archive carries a signed build-provenance
attestation, made by the release workflow. It proves the file was built by this repository's workflow from a given
commit and has not been replaced since. With the [GitHub CLI](https://cli.github.com/):

```bash
gh attestation verify AlyCE-LogAnalyzer-Setup-{version}.exe --repo gianpaoloi/AlyCE_LogAnalyzer
```

Use the file name you downloaded; a failure means the file is not the one the workflow produced. The attestation is
not a code-signing certificate, so Windows SmartScreen and macOS Gatekeeper still warn about an unknown publisher.

---

## Benchmarks

Load time and allocated memory by log size, measured with
[BenchmarkDotNet](https://benchmarkdotnet.org/) on synthetic JSON-lines logs (about 250 bytes per line,
a mix of plain messages, IPs, e-mails, hosts, user names and long exceptions), anonymizer off and on
(example rules plus about 100 user names). Allocated memory is temporary allocation during the load
(GC pressure), not memory kept afterwards.

| File size | Time off (s) | Time on (s) | MB/s off | MB/s on | Allocated off (MB) | Allocated on (MB) |
|---:|---:|---:|---:|---:|---:|---:|
| 1 MB | 0.03 | 0.05 | 31 | 18 | 3 | 4 |
| 10 MB | 0.17 | 0.24 | 59 | 41 | 25 | 32 |
| 50 MB | 0.41 | 0.58 | 122 | 87 | 132 | 171 |
| 100 MB | 0.72 | 0.72 | 140 | 138 | 270 | 348 |
| 250 MB | 1.18 | 1.70 | 211 | 147 | 675 | 916 |
| 500 MB | 3.06 | 2.64 | 163 | 189 | 1386 | 1736 |

How to read the columns:

- **File size** — size of the synthetic JSON-lines log loaded in that row.
- **Off / on** — the same load measured twice: **off** with the anonymizer disabled, **on** with
  it enabled (example rules plus about 100 user names masking IPs, e-mails, hosts and names while
  parsing). Comparing the two sides of a row shows what anonymization costs.
- **Time off / Time on (s)** — wall-clock seconds for the whole load: reading, parsing and
  building the in-memory snapshot (lower is better).
- **MB/s off / MB/s on** — load throughput, file size divided by load time (higher is better). It
  is the same measurement as the time columns expressed as a rate, which makes different file
  sizes and machines easier to compare.
- **Allocated off / Allocated on (MB)** — total managed memory allocated *temporarily* during the
  load, as reported by BenchmarkDotNet: a measure of garbage-collector pressure, **not** the RAM
  the app keeps afterwards and not the size of the loaded snapshot. Most of it is short-lived
  parsing garbage that the GC reclaims; the resident memory after loading is much smaller and is
  bounded by the load guardrail. Lower is better, and the on/off gap is the anonymizer's extra
  allocation.

Allocated memory grows linearly with file size (about 2.7 MB allocated per MB of log without the
anonymizer, about +25–36% with it). Throughput at 250–500 MB is between about 160 and 210 MB/s without the
anonymizer and between about 145 and 190 MB/s with it on the 2027-01-02 laptop. Single points are noisy, and
the three runs of the day differ by up to a factor of two in some rows, so read the trend. Filtering and
triage stay well under half a second even at 500 MB (query 0.04 s, triage 0.32 s); loading and exporting are
the expensive operations. Charts, operations table and anonymizer breakdown:
[`docs/benchmarks.md`](docs/benchmarks.md) and
[`docs/anonymizer-benchmarks.md`](docs/anonymizer-benchmarks.md).

**Execution environment.** The tables above were measured on 2027-01-02 on a Lenovo laptop with an Intel
Core Ultra 7 265U (12 cores, 14 logical processors), 32 GB RAM, Windows 11 (build 26200), .NET SDK 10.0.405 /
runtime 10.0.16, Release, BenchmarkDotNet 0.15.8 (Monitoring, 1 warmup + 3 iterations, median), non-concurrent
workstation GC. The corpus was regenerated that day and reused by every run. The machine was plugged in for the
whole run, and BenchmarkDotNet switches the power plan during a run. Absolute seconds do not travel between
machines: compare deltas measured back to back on the same machine and corpus. Full environment and tables:
[`docs/benchmarks.md`](docs/benchmarks.md#execution-environment).

Parallel single-file parsing, before (`dd0e06a`, before the parser was merged) and after (this branch), on the same
laptop: the branch is faster than the base in most large-file rows, but the gain changes between the two branch
runs of the day. At 500 MB with the anonymizer on it is −61% and −63%; at 250 MB without it −6% and −44%. Below
100 MB the runs disagree. Temporary allocation is about +2–8% at 250–500 MB. This is one before sample against two
after runs on one laptop, not a multi-core speedup factor for other hardware. Full environment, method and tables:
[`docs/parallel-parsing-benchmarks-2026-12.md`](docs/parallel-parsing-benchmarks-2026-12.md).

Duplicate grouping (deduplication presentation) was measured on the same laptop on 2027-01-02: warm similar
grouping costs about 20 ms at 100,000 filtered rows with 99% duplicates and about 477 ms / 320 MB allocated at
1,000,000 rows with no duplicates (the worst case, where every row is its own group); at 1,000,000 rows and 99%
duplicates it costs about 327 ms / 26 MB. Cold first activation, which also materialises message signatures,
costs more than the warm pass, most visibly in allocation (831 MB against 320 MB at 1,000,000 rows, no duplicates).
An earlier run of the same day, on battery, measured identical allocations and times about three times higher, so
the allocations are the stable signal. Full tables by rows, duplicate share, key, sort and warm/cold:
[`docs/deduplication-benchmarks-2026-12.md`](docs/deduplication-benchmarks-2026-12.md).

![Duplicate grouping time by duplicate share](docs/benchmarks/dedup-grouping-time.svg)

![Duplicate grouping allocations by duplicate share](docs/benchmarks/dedup-grouping-allocations.svg)

### Re-run the benchmarks locally

You need Git and the .NET SDK band pinned in [`global.json`](global.json) (currently 10.0.405) —
no Visual Studio, administrator rights or MAUI workload. Always run in `Release`. Building a
repository executes its code, so clone only a repository and commit you trust.

```powershell
git clone https://github.com/gianpaoloi/AlyCE_LogAnalyzer.git
Set-Location AlyCE_LogAnalyzer          # bash/zsh: cd AlyCE_LogAnalyzer
git rev-parse HEAD
dotnet --list-sdks

# Duplicate grouping with/without grouping, by rows and duplicate share
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*Deduplication*"

# Original load-by-file-size benchmark: 1-500 MB, anonymizer off/on
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*FileSizeLoadBenchmarks*"

# Load plus query/triage/export operations by file size
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*FileSize*"

# Everything, including line-count, anonymizer and parser benchmarks
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*"
```

The first run restores NuGet packages and generates the synthetic corpus (about 911 MB for the full
1–500 MB set) in `alyce-bench` under the temp directory; existing corpus files are reused unchanged,
which is what makes two branches comparable on one machine — do not delete or regenerate the corpus
between the sides of a comparison. Reports land in `BenchmarkDotNet.Artifacts/results/`. To compare
`main` with a branch, use two worktrees against the same reused corpus, record both commit SHAs,
alternate the sides at least three runs each and compare medians, not best runs. Record the machine
with the numbers: CPU model, logical CPUs **and any VM/container CPU quota**, RAM, OS and
`dotnet --info`. The complete procedure — no-admin SDK install, corpus reuse, worktree comparison and
how to read the result honestly — is in
[`docs/benchmarks.md#run-the-benchmarks-locally`](docs/benchmarks.md#run-the-benchmarks-locally).

---

## Command line: anonymize logs without the UI

`LogAnalyzer.Cli` builds `ala`, a console tool that anonymizes log files, folders and ZIP archives
with the same engine and the same JSON rules as the app's **Anonymize** option — no window is opened, so it
works in scripts and scheduled jobs. It is **not a separate download**: it ships in every app package, versioned with the app.

| Package | Location | Run it with |
|---|---|---|
| Windows installer | `{app}\ala.exe` | `ala` (the setup's "add to PATH" task, on by default; open a new terminal) |
| Windows portable ZIP | `Application\ala.exe` | `ala.cmd` in the extracted folder |
| Linux / macOS `.tar.gz` | `cli/` | `./ala` (or `bash ala`); global: `ln -s "$PWD/ala" ~/.local/bin/ala` |
| Source | `LogAnalyzer.Cli` | `dotnet run --project LogAnalyzer.Cli -- ...` |

`ala help` lists the commands and `ala <command> --help` shows one command's options. Anonymizing is
the only command today; the tool is structured as commands so others can be added later.

The rules file (`-c`) is the same JSON as the app's Config page (comments and trailing commas allowed).
`--exact-literals` mirrors turning the Config page's per-category "replace all" switch off. The CLI works line
by line, so the app's field-level "replace all" pseudonyms (every Username/Company/Environment value) do not apply.

```powershell
dotnet run --project LogAnalyzer.Cli -- anonymize <file|folder|wildcard>... [options]

ala anonymize app.log                                   # new file: app.anonymized.log
ala anonymize app.log -o clean\app.log -c rules.json    # explicit output + rules file
ala anonymize C:\logs -r -o C:\clean --app-config       # whole folder (recursive), structure kept
ala anonymize C:\logs\*.log --in-place --backup -c rules.json   # overwrite, keep .bak copies
ala anonymize 2026-06-30.zip                            # ZIPs are rewritten as ZIPs
```

Example `rules.json` (every section is optional; the same file works in the app's Config page):

```json
{
  "literals": {
    "real-app-hosts": ["app-srv.example.test"],
    "realcustomers": ["acmegroup"]
  },
  "users": ["j.doe", "a.smith"],
  "ips": { "192.0.2.50": "203.0.113.10" },
  "regex": [
    { "pattern": "(?i)\\bDOE JOHN\\b", "replacement": "ROSSI MARIO" }
  ],
  "keepEmails": "(?i)^maintainer@"
}
```

| Section | What it does |
|---|---|
| `literals` | Real values to hide, grouped by a category name you choose. Each value becomes `<category>-N` (e.g. `app-srv.example.test` → `real-app-hosts-1`), the same one every time. Matches every occurrence, ignoring case, even inside longer words; with `--exact-literals` only whole words |
| `users` | User names to hide; each becomes `user-N` |
| `ips` | Real IPv4 address → the address to show instead. Other addresses are replaced automatically (unless `--keep-ips`) |
| `regex` | Custom rules, applied first. `pattern` is a .NET regular expression (remember to double the backslashes in JSON), `replacement` the new text, where `$1` refers to the first group |
| `keepEmails` | Regular expression: e-mail addresses that match it are left as they are; all others are replaced |

| Option | Meaning |
|---|---|
| *(default)* | write `<name>.anonymized<ext>` next to each source; the source is untouched |
| `-o, --output <path>` | a file name (single input file) or a folder |
| `--in-place`, `--backup` | overwrite the source, optionally keeping `<name>.bak` |
| `-f, --force` | overwrite outputs that already exist |
| `-r, --recursive`, `--include <list>` | sub-folders; which file names to take from folders and ZIPs |
| `-c, --config <file>`, `--app-config`, `--keep-ips`, `--exact-literals` | rules file, rules saved in the app, keep IP addresses, replace only listed literals |
| `-n, --dry-run`, `-q, --quiet` | show the plan only; print only errors |

Exit code `0` = ok, `1` = some file failed, `2` = bad arguments or rules (nothing written). The full
reference is in [QUICK-INFO → Command line](QUICK-INFO.md#command-line-anonymize-files-without-the-ui).
Design notes and the CLI-library decision (read before adding commands): [`docs/cli-design.md`](docs/cli-design.md);
roadmap for UI-equivalent commands (Spectre.Console analysis): [`docs/cli-roadmap.md`](docs/cli-roadmap.md).

---

## Staying up to date

The desktop app checks for a newer release on its own. Once per run it asks GitHub for the latest
release of this repository, compares the tag with the version it is running, and — only if the tag is
newer — adds an **Update to v1.2.3** line above the version in the sidebar.

Clicking it shows the release notes and a **Download and install** button, which downloads the
release's `AlyCE-LogAnalyzer-Setup-{version}.exe`, checks it against the SHA256 published with the
release, and runs it silently. The app closes while it installs and starts again on the new version.
No admin rights are involved — the setup package is per-user, the same as a first install.

| Situation | What the app offers |
|---|---|
| Installed with `AlyCE-LogAnalyzer-Setup-*.exe` | Download and install, in place |
| Portable ZIP, or a build from source | The release page only — installing would leave the copy you are running behind, still on the old version, while the "update" landed in `%LOCALAPPDATA%` |
| Linux/macOS `.tar.gz` archive, or self-hosted web build (`LogAnalyzer`) | The release page only — download the new archive and replace the extracted folder; your data lives outside it |

A check that cannot complete — offline, behind a proxy, or past GitHub's anonymous rate limit —
shows nothing rather than an error, and is retried later in the session.

This is the app's **only outbound network request**. To switch it off, set:

```json
{ "LogAnalyzer": { "Updates": { "Enabled": false } } }
```

| Setting | Default | Meaning |
|---|---|---|
| `LogAnalyzer:Updates:Enabled` | `true` | Contact GitHub at all |
| `LogAnalyzer:Updates:Repository` | `gianpaoloi/AlyCE_LogAnalyzer` | Which repository's releases to read |
| `LogAnalyzer:Updates:CheckIntervalHours` | `6` | How long an answer is reused before asking again |

> Only versions tagged `vMAJOR.MINOR.PATCH` are offered, and comparison follows SemVer precedence:
> `1.10.0` beats `1.9.0`, and `1.3.0` beats `1.3.0-rc1`. Because GitHub's *latest release* excludes
> prereleases, a `v1.3.0-rc1` release is never offered as an update — deliberately, so a release
> candidate does not reach users who did not ask for one.

---

## Build from Source

### Prerequisites

- **.NET SDK pinned in [`global.json`](global.json)** (currently 10.0.405, `rollForward:
  latestPatch`). A newer major SDK alone is not enough: `global.json` selects the 10.0.4xx band,
  so that band must be installed for any command run from this repository.
- **MAUI workload `maui-windows`** — only for the desktop app (`LogAnalyzer.Maui`, Windows-only,
  `net10.0-windows10.0.19041.0`). Core, the web host, the CLI and the tests need no workload.
- **Visual Studio (Insiders) with the .NET MAUI workload**, updated so its MAUI packs match the
  pinned SDK band — only if you want to build and debug the desktop app from the IDE with F5.
  Visual Studio uses its own SDK under `Program Files` and ignores a user-local one.
- **No admin rights?** Installing workloads into the machine SDK needs elevation. Use the
  user-local SDK instead (next section): it installs the pinned SDK plus `maui-windows` only into
  `%USERPROFILE%\.dotnet-alyce`, leaving the machine SDK and Visual Studio untouched.

### Build and run the desktop app (one command, no admin)

```powershell
.\eng\run-maui.ps1                          # setup if needed, Debug build, launch
.\eng\run-maui.ps1 -Configuration Release   # Release build and launch
.\eng\run-maui.ps1 -BuildOnly               # build only
```

The script runs [`eng/setup-local-dotnet.ps1`](eng/setup-local-dotnet.ps1) first when the
user-local SDK or the `maui-windows` workload is missing, builds with that SDK and launches the
app, printing its PID. To debug from Visual Studio while the IDE build is unavailable:
**Debug > Attach to Process** and pick that PID.

Manual equivalent:

```powershell
.\eng\setup-local-dotnet.ps1
$env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet-alyce"
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
dotnet workload list   # expect maui-windows for the pinned SDK band
dotnet build LogAnalyzer.Maui\LogAnalyzer.Maui.csproj -f net10.0-windows10.0.19041.0
```

With a machine SDK that already has the pinned band and `maui-windows`
(`dotnet workload install maui-windows`, needs admin), plain
`dotnet run --project LogAnalyzer.Maui -f net10.0-windows10.0.19041.0` works too.

> **NETSDK1147 naming `maui-tizen` is misleading.** This project is Windows-only and never needs
> the tizen workload. That error (often with NU1015, *PackageReference without version*) means the
> installed MAUI packs are older than the SDK band in `global.json` expects, so they count as
> missing and the SDK suggests tizen only because it is a workload that provides the missing
> packs. Fix it by updating Visual Studio / the machine workloads to the pinned band, or build
> from the command line with the user-local SDK above. Background:
> [`docs/archive/maui-local-build-plan.md`](docs/archive/maui-local-build-plan.md) and
> [`LogAnalyzer.Maui/README.md`](LogAnalyzer.Maui/README.md).

The first MAUI restore also generates `LogAnalyzer.Maui/packages.lock.json`. Commit it and remove
the `RestorePackagesWithLockFile` opt-out in the csproj, so the desktop project gets the same
locked restore as the other projects.

### Build Core, web host and CLI; run the tests

No workload needed — the pinned SDK band is enough:

```powershell
dotnet build LogAnalyzer.Core/LogAnalyzer.Core.csproj
dotnet run --project LogAnalyzer            # web host, http://127.0.0.1:5000
dotnet build LogAnalyzer.Cli/LogAnalyzer.Cli.csproj
dotnet test LogAnalyzer.Tests/LogAnalyzer.Tests.csproj
```

The tests cover the parser, the UTF-8 line reader, the store, the file tailer, the exporter, the
filters and the update check. The release workflow runs them too, and will not publish if they
fail.

### Create a release package (local)

One-shot: cleans, builds, publishes and zips.

```powershell
cd LogAnalyzer.Maui
.\create-release-package.ps1
# Output ZIP is placed in .\dist\
```

### Reproduce the release artifacts locally

The same two steps CI runs, both fed by one publish — which is what guarantees the installer and the
ZIP contain identical binaries.

```powershell
# 1. Publish once
dotnet publish LogAnalyzer.Maui/LogAnalyzer.Maui.csproj `
    -c Release -f net10.0-windows10.0.19041.0 `
    --runtime win-x64 --self-contained `
    -p:PublishTrimmed=false -p:PublishReadyToRun=true `
    -p:DebugType=none -p:DebugSymbols=false

# 2a. Portable ZIP
.\LogAnalyzer.Maui\create-portable-zip.ps1 `
    -PublishDir "LogAnalyzer.Maui/bin/Release/net10.0-windows10.0.19041.0/win-x64/publish" `
    -Version 1.0.0 -OutputDir "LogAnalyzer.Maui/dist" -HowToPath "QUICK-INFO.md"
# Output: LogAnalyzer.Maui/dist/AlyCE-LogAnalyzer-1.0.0-win-x64.zip

# 2b. Installer (requires Inno Setup 6 — https://jrsoftware.org/isinfo.php)
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" `
    /DMyAppVersion=1.0.0 `
    LogAnalyzer.Maui/installer/setup.iss
# Output: LogAnalyzer.Maui/dist/AlyCE-LogAnalyzer-Setup-1.0.0.exe
```

> `create-portable-zip.ps1` deliberately does not build anything — it packages an existing publish
> output, so it can be pointed at the same directory the installer reads.

### Sample logs

[`Example-Logs/`](Example-Logs/) holds two real `.log` files and a ZIP. They are what the parser and
signature tests run against, and they are the quickest way to see the app with something in it — load
that folder and every screenshot above reproduces.

---

## Versioning

**The git tag is what makes a release.** Pushing `v1.2.3` is what makes the release `1.2.3` — no
file decides that, and nothing in the repository needs to name the version for the release to be
built correctly.

A few files do carry a version of their own: the fallbacks a local build falls back on when there is
no tag to read, and the winget manifests, which the workflow never touches.
[`set-version.ps1`](#setting-the-version) keeps those in step with the tag you are about to push.

From that one tag, the release workflow derives everything:

| Where the version ends up | How | Automatic? |
|---|---|---|
| The running app (sidebar footer) | `-p:InformationalVersion` (plus the commit, from SourceLink) | ✅ |
| Installer file name and Add/Remove Programs entry | `ISCC /DMyAppVersion` | ✅ |
| Portable ZIP file name and its `README.txt` | `create-portable-zip.ps1 -Version` | ✅ |
| Release title and SHA256 list | workflow | ✅ |
| **Release notes** — what changed in this version | the matching section of [`CHANGELOG.md`](CHANGELOG.md) | ✅ (but the section is yours to write — see step 1) |
| `winget/manifests/*.yaml` (`PackageVersion`) | `set-version.ps1` | ⚠️ scripted — the installer URL and SHA256 are created after the release by `setup-winget.ps1`, see step 4 |

### Which version am I running?

Look at the bottom of the navigation sidebar — it shows `v1.2.3`, and clicking it opens the releases
page on GitHub. The glyph beside it copies the full version including the commit
(`1.2.3+fe12a13c…`), which is what to paste into a bug report.

That value is read from the assembly at runtime, so it cannot go stale. A **local development build**
has no tag to take a version from and will show `1.2.10` (the `ApplicationDisplayVersion` fallback in
`LogAnalyzer.Maui.csproj`) with the commit you built from — which is exactly how you can tell a dev
build from a released one.

### Version numbers

Tags are `v<major>.<minor>.<patch>`, matching the workflow trigger `v*.*.*` — the leading `v` is
stripped for the version itself.

Note that `*` matches any character except `/`, so the trigger is looser than it looks: the trailing
`*` absorbs a suffix, and `v1.3.0-rc1` therefore **does** start a release. A tag whose version
contains a `-` is published as a GitHub *prerelease*; anything else is a full release.

| Tag | Result |
|---|---|
| `v1.2.3` | Release `1.2.3` |
| `v1.3.0-rc1` | **Pre**release `1.3.0-rc1` |
| `v1.2` | Matches the trigger, then **fails** the version step — needs all three parts |
| `v1.2.3.4` | Same — three parts exactly, not four |
| `release-1.2.3` | Ignored — needs the `v` prefix |

The workflow turns the tag into three separate values, because the MAUI SDK rejects a full SemVer
string in either of the properties it validates:

| Value | From `v1.3.0-rc1` | Used for |
|---|---|---|
| `VERSION` | `1.3.0-rc1` | `InformationalVersion`, so the sidebar shows the suffix; file names; release title |
| `CORE` | `1.3.0` | `ApplicationDisplayVersion`, which must be exactly `major.minor.patch` |
| `BUILD` | `10300` | `ApplicationVersion`, which must be a plain integer (`major*10000 + minor*100 + patch`) |

Because of that last column, a `minor` or `patch` above 99 fails the version step rather than
producing a build number that collides with a different release.

### Setting the version

The fallbacks and the winget manifests are the part a tag cannot reach, so
[`set-version.ps1`](set-version.ps1) sets them together with the changelog:

```powershell
./set-version.ps1 1.2.3
```

By default this is the whole bump: it creates the branch `release/v1.2.3`, edits the files below,
commits, pushes the branch and **opens a pull request into `main`** (needs `gh`, a clean working tree).
Use `-NoPullRequest` to only edit the files in your working tree. | To |
|---|---|
| `LogAnalyzer.Maui.csproj` — `ApplicationDisplayVersion` | `1.2.3` — always three parts, any suffix dropped |
| `LogAnalyzer.Maui.csproj` — `ApplicationVersion` | `10203` — `major*10000 + minor*100 + patch` |
| `installer/setup.iss` — `#define MyAppVersion` | `1.2.3`, suffix included |
| `winget/manifests/*.yaml` — `PackageVersion` | `1.2.3`, in all three manifests |
| `README.md` | the dev-build version quoted under *Which version am I running?* |
| `CHANGELOG.md` | cuts *Unreleased* into `## [1.2.3] — <today>`, leaving a fresh empty *Unreleased* |

| Option | What it does |
|---|---|
| `-WhatIf` | Lists every change and writes nothing. Worth running first. |
| `-Date 2026-09-30` | Dates the changelog heading something other than today. |
| `-NoChangelog` | Version numbers only — leaves `CHANGELOG.md` alone. |
| `-NoPullRequest` | Only edit the files: no branch, commit, push or PR. Use without `gh`, or to review the diff first. |
| `-BaseBranch main` | The PR target, and the branch `-Tag` must be run on. |
| `-Tag` | Creates the annotated tag `v1.2.3` locally, only on an up-to-date `main` that carries the bump. Never pushes. |
| `-Force` | Turns "pattern not found" into a warning, and allows a second section for a version that already has one. |

It takes `1.2.3`, `v1.2.3` or `1.3.0-rc1`, and rejects what the workflow would also reject — `1.2`,
`1.2.3.4`, or a `minor`/`patch` above 99 — applying the same build-number rule as the version step,
so a local bump and a tagged build cannot disagree about `ApplicationVersion`.

Two behaviours worth knowing:

- **Nothing is written unless every edit applies.** Each file is matched and patched in memory first;
  if a pattern misses because a file was reworded, the script reports every miss and exits having
  touched nothing — a half-applied version bump is worse than none.
- **`-Tag` only runs on `main`, after the release PR is merged and pulled.** The release workflow
  rejects tags that are not on `main`, and a squash merge creates a new commit, so tagging the branch
  commit would fail. The order is bump PR, merge, pull, then tag.

It also warns when *Unreleased* is empty, since that section becomes the release notes and an empty
one publishes a blank release page.

---

## Publishing a New Release

### The whole release at a glance

`main` is protected, and the release workflow **refuses a tag that is not an ancestor of `main`**, so a
release is always: *bump in a PR → merge → tag the merged commit on `main`*.

| # | Where | Command | What happens |
|---|---|---|---|
| 1 | `main`, clean tree | `git checkout main; git pull` | Start from the latest `main`. |
| 2 | — | write the user-facing entries under `## [Unreleased]` in `CHANGELOG.md` (merge that first if it is not already on `main`) | These become the release notes. |
| 3 | `main` | `./set-version.ps1 1.2.3 -WhatIf` | Preview every change; nothing is written. |
| 4 | `main` | `./set-version.ps1 1.2.3` | Creates `release/v1.2.3`, writes the version everywhere, commits, pushes the branch and opens a PR into `main`. |
| 5 | GitHub | wait for CI (`test`), review, **merge the PR** | The bump is now a commit on `main`. Squash is fine. |
| 6 | `main` | `git checkout main; git pull` | Get the merge commit locally. |
| 7 | `main` | `./set-version.ps1 1.2.3 -Tag` | Checks you are on an up-to-date, clean `main` that carries 1.2.3, then creates the annotated tag `v1.2.3`. |
| 8 | `main` | `git push origin v1.2.3` | **This starts the release workflow.** |
| 9 | GitHub Actions | watch *Release*, approve the `release` environment if asked | The job pauses for manual approval when the `release` environment has required reviewers. Then: tests, build, installer + ZIP + Linux/macOS archives, provenance attestation, GitHub Release (step 3 below). |
| 10 | `main` | `./setup-winget.ps1 1.2.3` | Does every winget step: creates the manifests from the published release, opens the PR here, and opens the PR against microsoft/winget-pkgs (step 4 below). The version is optional (default: latest release). |

Requirements: PowerShell 7, `git`, and the GitHub CLI (`gh`, logged in to github.com) for the pull request.
Without `gh`, use `./set-version.ps1 1.2.3 -NoPullRequest`, then branch, commit, push and open the PR yourself.

Things that will stop you, on purpose:

- The default (pull request) run refuses a dirty tree, a missing or unauthenticated `gh`, a starting
  branch other than `main` (unless `-Force`), a version shape the release workflow would reject
  (leading zeros, malformed suffix), or an existing `release/v1.2.3` branch.
- `-Tag` refuses a dirty tree, any branch but `main`, a `main` that is behind or ahead of `origin/main`,
  an existing tag, or a `HEAD` whose winget `PackageVersion` is not 1.2.3 (the PR is not merged/pulled yet).
- **Release tags are protected** by a repository ruleset: a pushed `v*` tag cannot be deleted or moved.
  Check the version number before step 8; if a tag was pushed wrongly, use the next patch version
  (or an admin must lift the rule temporarily).

### 1. Get the code onto `main`

Everything you want in the release must be merged. Before the bump, it is worth running the gate
locally so you don't discover a failure after the tag exists:

```bash
dotnet test LogAnalyzer.Tests/LogAnalyzer.Tests.csproj
```

**Set the version in a pull request.** [`set-version.ps1`](#setting-the-version) moves everything under
*Unreleased* in [`CHANGELOG.md`](CHANGELOG.md) under a heading for the new version, and updates the
in-file versions the tag cannot reach:

```powershell
./set-version.ps1 1.2.3 -WhatIf   # see what it would change
./set-version.ps1 1.2.3           # branch release/v1.2.3, commit, push, open PR into main
```

Wait for CI, then merge the PR before tagging.

That changelog section *becomes* the release notes, so it is what decides what users read on the
release page. The script moves your entries under the new heading; **writing them is still yours** —
it warns if *Unreleased* was empty. The heading it produces looks like this:

```markdown
## [1.2.3] — 2026-09-01
```

The workflow looks for `## [1.2.3]` (the brackets and the trailing date are both optional). If it
finds nothing it falls back to *Unreleased*, and if that is empty too it just links to the file —
either way it logs a warning and **the release still publishes**, so a forgotten changelog costs you
a tidy release page, not a failed build.

### 2. Tag and push

After the release PR is merged:

```powershell
git checkout main; git pull
./set-version.ps1 1.2.3 -Tag      # checks: on main, up to date, clean, carries 1.2.3
git push origin v1.2.3
```

Pushing the **tag** is what starts the release. Pushing to `main` does not.

### 3. Watch the workflow

[`.github/workflows/release.yml`](.github/workflows/release.yml) then, in order:

1. checks the tag is on `main` — fails fast if not;
2. runs the unit tests — **a failure here publishes nothing**;
3. publishes the app **once**, self-contained win-x64;
4. packages that single output twice — portable ZIP, then Inno Setup installer — so the two
   downloads can never contain different binaries; the self-hosted web build is also cross-published
   as Linux/macOS `.tar.gz` archives (`linux-x64`, `osx-arm64`, `osx-x64`);
5. hashes both and uploads them as workflow artifacts (14-day retention), so they survive a failure
   in the release step itself;
6. assembles the release notes — the `CHANGELOG.md` section for this version, then the download table,
   the hashes and the system requirements. The assembled file is echoed into the step log, so you can
   see exactly what was published without opening the release;
7. attests build provenance for the installer, the ZIP and the Linux/macOS archives
   (`gh attestation verify` checks a download was built by this workflow);
8. creates the GitHub Release with the files attached:
   - `AlyCE-LogAnalyzer-Setup-1.2.3.exe` — the installer
   - `AlyCE-LogAnalyzer-1.2.3-win-x64.zip` — the portable package
   - the Linux/macOS `.tar.gz` web archives, with install help in the notes

   plus SHA256 for every download in the release notes.

The release job declares the `release` environment: with required reviewers configured
(Settings → Environments → `release`) a tag push pauses until you approve the run in
GitHub Actions — nothing is published before that approval.

Then install the result and check the sidebar reads `v1.2.3` — that confirms the tag reached the
binary and not just the file names.

### 4. Publish to winget

Winget is the one channel the tag cannot reach: the package
(`gianpaoloi.AlyCELogAnalyzer`, installable with `winget install gianpaoloi.AlyCELogAnalyzer`) lives as
three YAML manifests in [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs), and every
version needs a pull request there. The manifests in this repo under
[`winget/manifests/`](winget/manifests/) are the source of truth for that submission.

`set-version.ps1` already bumps `PackageVersion` in all three manifests during step 1 (so the tag check
can tell the bump is on `main`). What it cannot know at bump time is the installer URL and SHA256 — those
exist only once the release workflow has published the asset — so creating the manifests for a published
release is a separate script, [`setup-winget.ps1`](setup-winget.ps1). The version is optional:

```powershell
# After the GitHub Release is published (step 9 in the table):
./setup-winget.ps1 -WhatIf          # latest release: preview every step, writes and submits nothing
./setup-winget.ps1                  # latest release: manifests, validate, PR here, PR on winget-pkgs
./setup-winget.ps1 1.2.3            # a specific version instead of the latest
./setup-winget.ps1 1.2.3 -NoSubmit  # stop before the winget-pkgs PR
```

What it does, in order: resolves the version (the latest published GitHub Release, or the one you pass —
which must be `MAJOR.MINOR.PATCH[-suffix]` and an existing, published release carrying
`AlyCE-LogAnalyzer-Setup-<version>.exe`), downloads that installer, computes its SHA256 and cross-checks it
against the release notes (a mismatch stops everything), writes `PackageVersion` in all three manifests,
`InstallerUrl`/`InstallerSha256`/`ReleaseDate` in the installer manifest and `ReleaseNotesUrl` in the
locale manifest (both from the published release), runs `winget validate` when the winget CLI
is available, then branches (`chore/winget-manifests-1.2.3`), commits and opens a pull request here so the
manifests land on `main`. `-NoPullRequest` only edits the files; re-running it for the same version is a
no-op.

Unless you pass `-NoSubmit`, it then opens the pull request against microsoft/winget-pkgs. It first
refuses when another pull request for this package is still open there — a pending first submission
must merge before the next version is submitted, or it would go up as a second "New package" — and
re-running for a version whose submission PR is already open just reports that PR. Otherwise it forks
that repository under your account if needed (syncing the fork with upstream first), copies the three manifests to
`manifests/g/gianpaoloi/AlyCELogAnalyzer/1.2.3/` on a branch, and titles the PR `New package:` or
`Update:` depending on whether the package already exists upstream. It refuses to submit a version that
is already there or manifests that still contain placeholders. With `-NoSubmit`, nothing leaves this
repository.

The first time you submit to winget-pkgs, Microsoft's bot asks you to sign its Contributor License
Agreement by commenting on the PR. Pick one: `@microsoft-github-policy-service agree` (personal work,
no company) or `@microsoft-github-policy-service agree company="<legal company name>"` (done as part of
your job). Details are in [`winget-readme.md`](winget-readme.md) (troubleshooting).

After the winget-pkgs PR is merged, the new version reaches users through `winget upgrade` — usually a
few hours after merge, and typically days after the in-app update notification, which reads GitHub
releases directly. The two channels do not conflict: both run the same installer, so whichever updates
first, the other sees the installed version as current.

The full walkthrough — prerequisites, local validation and install test, the manual fork/PR flow,
following the validation bot, and the common failure causes — is in
[`winget-readme.md`](winget-readme.md).

### If something goes wrong

A tag can be replaced, but a *published* release is visible to users — prefer a new patch version
over rewriting one. To retry a tag that failed before anything was published:

```bash
git push --delete origin v1.2.3   # remove the remote tag
git tag -d v1.2.3                 # and the local one
# fix, commit to main, then tag again
```

To rehearse the whole thing, tag `v0.0.1-test` — it matches the trigger and, because the version
carries a `-`, publishes as a **prerelease** rather than as the latest release. Delete the tag and
the release afterwards.

---

## Privacy

AlyCE is not a hosted service: there is no account, no AlyCE server, and no telemetry, analytics or
advertising identifiers. Logs are processed locally; preferences, saved views, presets, AI answer
history and remembered sign-ins are stored on your machine, with credentials protected by the
operating-system credential store where available. Network connections happen only for features you
use: Grafana import, AI assistance you explicitly send to a provider you configured, the GitHub update
check (disableable), feedback you confirm as a GitHub issue, and Network Live Watch listening for UDP
events. The full, dated policy — including the credential fallback, AI history retention and how to
remove your local data — is in [PRIVACY.md](PRIVACY.md).

---

## Projects

| Project | Target | Description |
|---|---|---|
| `LogAnalyzer.Maui` | `net10.0-windows10.0.19041.0` | **Main** — Windows desktop app (MAUI + Blazor Hybrid) |
| `LogAnalyzer.Core` | `net10.0` | Shared business logic, log parsing and the whole UI |
| `LogAnalyzer` | `net10.0` | Alternative Blazor Server variant (self-hosted web app) |
| `LogAnalyzer.Cli` | `net10.0` | `ala` console tool: anonymize files, folders and ZIPs without the UI |
| `LogAnalyzer.Tests` | `net10.0` | Unit tests for `LogAnalyzer.Core` |

Everything is on .NET 10, so the .NET 10 SDK is the only prerequisite — building *and* running the tests
need nothing else installed.

Every page above lives in `LogAnalyzer.Core`, which is why the desktop app and the web host look
identical: they are two hosts around one set of Blazor components.


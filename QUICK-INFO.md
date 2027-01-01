# AlyCE Log Analyzer — Quick Info

Read, filter and tail structured application logs on Windows, Linux and macOS. This page is also shipped in the Windows portable ZIP as `README.txt`.

AlyCE Log Analyzer is a personal project by Gianpaolo (gianpaoloi), not a TeamSystem product and not affiliated with or endorsed by TeamSystem.

## Install

Every release is published on the [Releases page](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases) of the repository. On Windows choose Setup, winget or the portable ZIP; on Linux and macOS use the `.tar.gz` archive (section 4).

### 1. Setup (recommended)

1. Download `AlyCE-LogAnalyzer-Setup-{version}.exe` from the latest release.
2. Run it. No administrator rights are needed.
3. Start it from the **AlyCE Log Analyzer** Start-menu entry. Tick **Create a desktop icon** during setup if you want one.

The setup:

- installs per user, into `%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer`;
- installs the Microsoft Edge WebView2 Runtime when it is missing;
- adds a right-click **Open with AlyCE Log Analyzer** entry for `.log` files;
- lets the app update itself later (see the Updates section).

To uninstall, use the **Uninstall AlyCE Log Analyzer** Start-menu entry.

### 2. winget (not available yet)

```
winget install gianpaoloi.AlyCELogAnalyzer
```

This command works only after the package is accepted into the winget community repository. Until then, use the Setup download above.

### 3. Portable version (ZIP)

Use the portable version when you cannot or do not want to install: a locked-down machine, a network share, or a USB stick. It needs no administrator rights and writes nothing to the registry.

1. Download `AlyCE-LogAnalyzer-{version}-win-x64.zip` from the [Releases page](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases) and extract it anywhere: a local folder, a network share or a USB stick.
2. Double-click `Launch.bat`, or run `Application\LogAnalyzer.Maui.exe` directly.

The ZIP extracts to this folder:

```
AlyCE-LogAnalyzer-{version}-win-x64/
├── Application/       the app and its runtime
├── Launch.bat         starts it from wherever you extracted it
└── README.txt         this page
```

Nothing is installed and nothing is written to the registry. The WebView2 Runtime must already be present (see the System requirements section). The ZIP does not update itself: download the new ZIP when a release is published.


### 4. Linux and macOS (`.tar.gz` archive)

On Linux and macOS the app is the self-hosted web build: the same app, running as a
self-contained server on a loopback port with your browser as the UI. No .NET runtime, no
installer and no admin rights are needed.

1. Download the archive for your system from the [Releases page](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases):
   `AlyCE-LogAnalyzer-{version}-linux-x64.tar.gz` (Linux x64),
   `AlyCE-LogAnalyzer-{version}-osx-arm64.tar.gz` (macOS on Apple Silicon) or
   `AlyCE-LogAnalyzer-{version}-osx-x64.tar.gz` (macOS on Intel).
2. Extract it anywhere and start the launcher from the extracted folder:
   `./AlyCE-LogAnalyzer.sh` on Linux; on macOS you can double-click
   `AlyCE-LogAnalyzer.command` in Finder. If the executable bit was lost, use
   `bash AlyCE-LogAnalyzer.sh`.
3. The launcher picks a free loopback port (5000 by default; set `ALYCE_PORT` to prefer
   another), opens your browser, and stops the server on Ctrl+C. It only binds to
   `127.0.0.1`, so it is never reachable from the network, and the launcher protects it with a
   random per-launch access token exchanged for a cookie: open the app through the launcher,
   as a saved address without the token is refused.

On macOS the archive is not signed or notarized yet, so Gatekeeper may refuse the first
start: right-click `AlyCE-LogAnalyzer.command` → **Open** → **Open**, or use
*System Settings → Privacy & Security → Open Anyway*. There is no `.log` file association
and no auto-update on Linux/macOS: load files by path with the built-in file browser, and
update by replacing the extracted folder (your data lives outside it). Saved secrets go
to the macOS Keychain / Linux Secret Service. Full guide:
[`docs/esecuzione-linux-macos.md`](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/blob/main/docs/esecuzione-linux-macos.md) (Italian).

### Silent install (Windows, for IT)

The Setup package accepts the standard Inno Setup switches:

```
AlyCE-LogAnalyzer-Setup-{version}.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-
```

Use `/SILENT` instead of `/VERYSILENT` to show a progress window.

## Updates

The desktop app checks for a newer release when it starts. When one exists, an **Update to v…** line appears above the version in the sidebar.

- **Installed with Setup:** click the line, read the release notes, and press **Download and install**. The app downloads the Setup package, checks its SHA256 against the release, installs it silently, and restarts on the new version.
- **Portable ZIP:** the line only links to the release page. Download the new ZIP and extract it again.
- **Linux/macOS archive:** the line only links to the release page. Download the new `.tar.gz`, extract it and replace the old folder; your data lives outside the extracted folder.

## System requirements

**Windows**

- Windows 10 version 17763 (1809) or later, or Windows 11. x64.
- No .NET runtime is needed; the package is self-contained.
- Minimum 4 GB RAM recommended.
- **Microsoft Edge WebView2 Runtime**: the app's interface runs inside it. It is included in Windows 11 and most updated Windows 10 machines. Setup installs it when it is missing. The ZIP needs it already present; get it from [Microsoft's WebView2 page](https://developer.microsoft.com/microsoft-edge/webview2/) (no administrator rights needed).

**Linux and macOS**

- Linux x64, or macOS on Apple Silicon / Intel. Self-contained: no .NET runtime, no WebView2, no admin rights.
- A modern browser (recent Chrome, Edge or Firefox) for the interface.
- Minimum 4 GB RAM recommended.

## Quick start

1. Start the app from the Start menu, the desktop icon, or `Launch.bat` on Windows; on Linux/macOS start the launcher (section 4) and use the browser tab it opens.
2. Load logs in one of the ways below. The file-based ways use the **Load files** panel.
3. Read the result on **Overview**, then use **Explorer** for every line and **Triage** for grouped errors and warnings.

### Ways to load logs

- **Folder or file path:** type a folder path (local or `\\server\share`) and press **Load**. Click the empty path box to pick a folder you used before.
- **Drag and drop, or pick:** drag `.log` files or a ZIP onto the drop zone, or click it to choose them.
- **Grafana `.json` export:** in Grafana, use **Download logs** on the Logs page to save a `.json` file. Drag it onto the drop zone, or pick it the same way. It is read like a `.log` file, and `.log`, `.zip` and `.json` files can be loaded together.
- **Paste from the clipboard:** copy lines from another program, then press **Paste** in the panel, or press Ctrl+V anywhere on the page. The pasted lines load as one log.
- **Open with:** with the Setup install, right-click a `.log` file in Explorer and choose **Open with AlyCE Log Analyzer**.
- **Grafana Cloud:** import the logs from a Loki page, with its filters and time range. The Grafana Cloud import section below explains the steps.
- **A file that is still growing:** **File Live Watch** follows it as new lines are written. The pages section below describes it.
- **Events sent over the network:** **Network Live Watch** receives NLog events with no file at all. The pages section below shows how to set it up.

## The pages

The sidebar groups the pages in two. **File analysis** works on log files already on disk. **Live watch** works on events arriving now.

### Overview

Summary statistics, log volume over time, and breakdown charts for the loaded logs.

### Explorer

Every log line with advanced filtering. Search the message text, filter by level, environment, company or time from the column headers, and add optional columns from **Add columns…**. Click any row for the full entry, with the complete message and the stack trace.

Pick a mode in **Group duplicates** above the grid to collapse repeated lines. **Similar messages** groups rows with the same level, logger and message signature, so messages differing only in numbers, ids or quoted values count as one group. **Exact message** compares the text as written. **Similar, any logger** ignores the logger. Each group becomes one row with an `xN` count and first/last seen, and the totals show rows and groups. Expand a group to list its occurrences and open any of them; grouping is display only, export and counts elsewhere keep using every row. Order groups by first seen or most frequent; the choice is remembered. While grouping is on, **Grouped CSV** in the download menu writes one row per group with its count and first/last seen. The same grouping control is on the File and Network Live Watch grids, where it collapses repeats on screen while the buffer and counters keep every line.

**Saved views** are in **Search and options** (open **Advanced** first): type a name and press **Save view** to keep the current search text, message and logger filters, advanced rules, level/environment/company selections, excluded loggers, visible columns, duplicate grouping and its sort. Pick a view and press **Apply** to restore it on the rows already loaded, without reloading data; **Rename** and **Delete** act on the picked view, and saving with an existing name replaces that view. The time window is not stored, and applying a view clears it. Views are kept in the app database, survive restarts, and are included in the configuration export/import, whose preview shows only their names and count.

### Triage

**Incident analysis** answers *what is new since it last worked?* Load a known-good dataset and press **SET BASELINE**: only aggregated statistics per signature are kept (level, logger, masked signature, count, first/last seen, one sample), not the entries, so memory use does not double. Then load the incident dataset: Triage lists **new signatures** (errors first), **vanished signatures** and **changed volume**. The key is level + logger + signature, and the signature masks numbers, ids and quoted values, so the same error with different ids is not reported as new; a change of logger or level appears as vanished plus new.

**HTML REPORT** downloads one self-contained HTML file that works offline, with the summary, the baseline comparison when set, and the top groups (up to 100 per section). Log strings are masked by the AI redactor and HTML-escaped, and the header declares how many values were masked. Redaction is best-effort, not a guarantee, and incomplete anonymization is declared with a warning: always review the report before sharing it.

The same errors and warnings, grouped by message signature. Volatile parts of a message (ids, GUIDs, paths, durations) are normalised before grouping. Click a row to see the occurrences behind it.

### File Live Watch

Follow a log file while it grows, on a local path or a UNC share. Tick **from start** to read the existing contents first. Untick **auto-scroll** to read a line while the tail keeps running; **Show N new lines** catches you up.

### Network Live Watch

Receives log events pushed over the network by NLog's `NLogViewer` target, with no log file involved.

1. Add this to the sending application's `NLog.config`, then restart that application:

   ```xml
   <target name="viewer" xsi:type="NLogViewer"
           address="udp://127.0.0.1:9999"
           includeScopeProperties="true" />
   <logger name="*" minlevel="Trace" writeTo="viewer" />
   ```

   `includeScopeProperties` fills the Machine, Company, Username and Cid columns. It defaults to off, so keep `includeScopeProperties="true"` in the snippet. On NLog 6 the target comes from the `NLog.Targets.Network` package; NLog 5 has it built in.
2. On the page, set the same port and press **Start listening**. The page shows the snippet for that port with a **Copy** button.
3. By default the page listens on this machine only (127.0.0.1). Tick **all interfaces** to also accept events from other machines.

If nothing appears, check that the port matches, that the application was restarted, and the **N datagrams ignored** badge: it means something is arriving that is not an NLogViewer event.

## Working with the logs

### Loading

- Type a folder path and press **Load**, or click the empty path box to pick a folder you used before. The last 12 paths are remembered between sessions.
- **include DEBUG** is ticked by default, so debug lines are loaded too. Untick it to skip them and use much less memory.
- Progress shows the current phase, for example *parsing 7 / 31 files*, then *sorting and computing statistics*.
- Click the **Load files** header to collapse the panel once you are done.

### Filtering

- Use the column headers to filter by level, logger or message content.
- Multiple filters combine.
- Filters stay in place when you switch pages.

### Log volume chart

- The chart above the Explorer grid shows entries over time, stacked by level, and always reflects the filters in use.
- The bucket size adapts to the time range, shown as for example *1h per bar*.
- Drag across the bars to filter the grid to that time window. A single click picks one bar. The **x** on the chip clears the window.
- Click a level in the legend to filter by it. Hover a bar for exact counts.

### Exporting

Use **Download** to export the filtered results as CSV or as the original `.log` lines.

## Large files and search

### Large-file protection (guardrails)

- Before loading, the app estimates the number of entries and the memory the load will need, and compares it with the memory available to the app.
- If the load looks too big, a **This load is very large** dialog shows the estimate (entries, RAM, peak, available RAM). Choose **Cancel**, **Load anyway**, or **Load less**. Tick **Don't ask again this session** to skip the dialog.
- **Load less** loads only the last hour, 6 hours, 24 hours, 3, 7, 14 or 30 days, counted back from the newest entry in the files (not from today), and optionally skips DEBUG lines. The estimate is checked again for what is left. When a load is too large to load in full at all, this is the way forward. The load panel then says which part was loaded.
- Large loads are progressive: entries read so far are already searchable while the rest is still parsing, and the panel shows *N entries loaded so far* and progress by bytes read.
- If you cancel a load, you keep what was read, marked as a **partial result**. Click **Reload** to read the same files or folder again.
- **Resources → This app → Estimated** shows, for the last load, the estimated rows and memory next to the real ones. The same line appears under the *Loaded…* summary in the load panel.

### Query language

Type in the Explorer search box (also in File and Network Live Watch):

- Plain words are one phrase: `connection timeout`. Combine with `AND`, `OR`, `NOT` (uppercase), group with parentheses, and negate with `-term`.
- Search a field with `field:value`. `level`, `env` and `company` match exactly (add `*` for a prefix, for example `level:ERR*`). `logger`, `user`, `cid`, `thread`, `source`, `file` and `msg` match as substrings.
- Regular expressions go between slashes, with optional flags `i m s x`: `msg:/timeout after \d+ ms/i`.
- Example: `level:ERROR AND (logger:Db OR logger:Jobs) NOT "cache miss"`.
- Searches over very large data run in the background, are cancelled when you keep typing (they start after a short pause) and never freeze the page. Syntax errors appear next to the box.
- An invalid query is reported instead of silently showing nothing.

### Advanced rules (text or regex)

- Each rule row matches literal text, or a regular expression when **Regex** is ticked. Rule rows do not use the query language.
- A regex that takes too long to run is stopped after 100 ms.

### Help and AI for queries

- Click the **i** button next to a search box or rule to see the syntax with examples.
- Click the red sparkle button, or use **Ask AI to write the query** in the help popup, to describe what you want in plain words. The AI proposes a query (or a rule); check it and click **Use**. Invalid proposals are rejected. The request is previewed first and redacted like any other AI call.

## Grafana Cloud import

Overview, Explorer and Triage can load logs straight from Grafana Cloud Loki.

1. Open the Loki logs page in your browser and copy its address.
2. In the import dialog, paste the address into the link box, or press **Paste link** to read it from the clipboard. **Open link** opens the pasted link in a new tab, or the Grafana Explore page when the box is empty. Press **Load** to fill the team, service, environment, filters and time range from the link.
3. Choose a sign-in: the `grafana_session` cookie of your browser session, or a service account token. Click **?** beside the box for where to find either.
4. Press **Import logs**. Lines appear while they download, and **Cancel** keeps the lines loaded so far.

To keep the sign-in for next time, tick **Remember sign-in on this computer**. The token or cookie is stored encrypted: for this Windows account in the desktop app, or with the server's keys in the web app. **Forget sign-in** removes it. Treat the cookie or token like a password, and use **Forget sign-in** on a shared computer.

## AI assistant (optional)

The AI assistant is off until you add a provider. Log text is sent over the internet to that provider only when you ask for it, never in the background.

### Set up a provider

1. Click **AI** in the top bar.
2. Press **Add provider**, choose the type, and fill in its fields:
   - **Claude (Anthropic)** or **ChatGPT (OpenAI)**: an API key and a model.
   - **Other gateway or local model**: an address and a model, plus an API key if the server needs one.
3. Press **Test connection**. A green check appears when the provider answers. Press **Save**.
4. Press **Use for explanations** on the provider you want active. You can save several and switch between them.

The API key is stored encrypted on this computer. A key is never sent to an address over plain `http`, unless that address is this computer.

Each saved provider shows the tokens used through it. **Reset usage** clears its totals.

### Compatible providers

- **Claude (Anthropic):** the Claude API. The address is fixed. Use an API key from the Claude Console.
- **ChatGPT (OpenAI):** the OpenAI API. The address is fixed. Use an API key from the OpenAI platform.
- **Google Gemini (native API):** Gemini's own `generateContent` API. Use it for Google's endpoint, or for a gateway that serves Gemini natively, such as Databricks AI Gateway. Enter the address up to the gateway root, for example `https://<workspace>.azuredatabricks.net/ai-gateway/gemini`; the app adds `/v1beta/models/<model>:generateContent`. Enter the model name as the endpoint lists it, and the token or key the gateway requires (for Databricks, a personal access token). Google's own address is filled in by default. For a key from [Google AI Studio](https://aistudio.google.com/), keep that address, enter a model name such as `gemini-2.5-flash`, and paste the key; the app sends it in the `x-goog-api-key` header that Google requires.
- **OpenAI Responses API:** OpenAI's `/v1/responses` API, which newer OpenAI models use, and gateways that serve it, such as Databricks AI Gateway. Enter the address up to the gateway root, for example `https://<workspace>.azuredatabricks.net/ai-gateway/mlflow`; the app adds `/v1/responses`. Enter the model name as the endpoint lists it, and the token or key the gateway requires. OpenAI's own address is filled in by default.
- **Other gateway or local model:** any server that offers the OpenAI chat-completions API (`/v1/chat/completions`). Examples are a LiteLLM gateway, which can route to Gemini, Claude and other models; Ollama; LM Studio; vLLM; and the llama.cpp server. Enter the server's address, with or without `/v1`, the model name exactly as the server lists it, and an API key only if the server requires one.

Not supported directly: Azure OpenAI and other formats that are neither OpenAI's nor Gemini's. Reach them through a gateway that offers an OpenAI-compatible or Gemini-native endpoint. Only the Claude and ChatGPT types have fixed addresses; a key is never sent over plain `http` unless the address is this computer, so a remote gateway needs `https`.

### Where AI helps

- **Log detail** (Explorer, Live, Network): **Explain** describes one message and its likely cause. In Explorer, **Find related logs** lists the entries with the same CID, or the same thread within two minutes in the same environment. These related lines are included in the explanation.
- **Triage**: **Analyse clusters with AI** ranks the groups on screen into *Fix soon*, *Look at later* and *Probably noise*. Each cluster also has **Explain** and **Draft issue with AI**. The draft opens on GitHub in your browser, where you still press Submit. The app never posts it.
- **Overview**: **Summarise with AI** describes the loaded file. For a file of 50,000 entries or more, the app asks you to confirm first.
- **Explorer**: type a question in plain words, for example *errors from payments yesterday*, and **Ask** sets the filters. With a time range selected on the chart, **Why did it change?** compares that range with the same length of time before it, and **Summarise this window** describes it. A large window asks for confirmation first.
- **Live**: **Explain new errors with AI** queues each new error for your approval. Nothing is sent until you press **Send** on it.

### Review before sending

The **Review text before sending** switch sits next to the AI buttons. It is on by default: you see the exact text before it leaves the computer, unless you switch it off for the session.

- **Off:** the request is sent as soon as you press the button. Its text is not shown, but values such as e-mail addresses, IP addresses, passwords and tokens are masked before it leaves the computer.
- **On:** the exact text is shown and you can edit it. Send sends what is in the box.

Every answer shows the tokens its request used, when the provider reports them.

## Configuration

The app keeps its settings and data in one SQLite database:

`%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer Data\alyce.db`

That folder is outside the program folder, so an update does not remove it. Uninstalling does not remove it either; delete the folder yourself if you want the data gone.

### What is stored

- **AI:** the providers and their API keys (encrypted), the active provider, the usage totals and the answer log behind the Usage dashboard (kept for 365 days, up to 5,000 answers; answers that drop out are first saved as CSV, zipped by month, in the `archive` folder next to the database), and the AI system prompts.
- **Languages:** your own languages, their READMEs, and the active language.
- **Skins:** your own skins and the active skin.
- **Grafana:** the import presets, the last link pasted, the open sections of the import dialog, and the remembered sign-in with its token (encrypted).
- **Interface text:** the built-in translations, copied in at start-up. Your own edits are kept.
- **App data:** one-time import flags and the database schema version.

The schema version is stored in the file itself (SQLite's `user_version`). A file written by a newer version of the app is refused, so keep the app up to date on every computer that uses the same file.

Not in this database: the Grafana session cookie and the recent paths. The cookie is encrypted and kept in the browser profile, because every session needs a new one. The recent paths stay there too, so neither moves with the file.

### Anonymizer cost

Ticking **Anonymize** when loading rewrites every line, so the load is slower and uses more resources. Measured with BenchmarkDotNet on logs from 10,000 to 1,000,000 lines (up to 250 MB) with a typical rule set (e-mails, IPs, hosts, users, customers). Charts and how to repeat the measurement: `docs/anonymizer-benchmarks.md`:

| | Time | Memory allocated during the load | Memory kept afterwards |
|---|---|---|---|
| Anonymize off | 1× | 1× | 1× |
| Anonymize on | about 1.3–2× | about 1.3–1.7× | about +10 % |

The extra allocations are temporary (the garbage collector reclaims them); the peak working set barely moves. The cost grows with the number of lines, the length of messages and the number of custom regex rules, and a rule that matches nothing is skipped quickly. The **Resources** page shows whether the last load was anonymized, next to its duration and rows per second, so you can compare. **Anonymize** on already-loaded logs (Explorer → Advanced) pays the same cost once and keeps both copies of the entries in memory until it finishes.

### Edit a setting by hand

Some settings have no editor in the app yet. For example, the AI system prompts are rows in the `ai_prompt` table, one per prompt and language. The names are `cluster`, `overview`, `spike`, `incident`, `query`, `issue`, `entry` and `triage`.

1. Close the app completely. While it runs, it keeps the database in use.
2. Copy `alyce.db` to a safe place.
3. Open the file with [DB Browser for SQLite](https://sqlitebrowser.org/) or the `sqlite3` command line.
4. Change the text, for example:

   ```sql
   UPDATE ai_prompt SET text = 'Your new text' WHERE name = 'triage' AND lang = 'en';
   ```

5. Save, then start the app. Changes are read at start-up.

To go back to the built-in text, delete the row. The next start inserts the built-in text again. Do not change the `seeded_hash` column: the app uses it to tell your edits from the built-in text.

### Move the configuration to a new installation

1. On the old computer, close the app and copy `alyce.db`.
2. On the new computer, install the app and start it once, then close it. This creates the folder. Replace the new `alyce.db` in `%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer Data` with your copy.
3. Start the app. A file from an older version is upgraded automatically; a file from a newer version is refused.
4. Enter the API keys and the Grafana token again. They are encrypted for the Windows account on the computer where they were saved, so they cannot be read on another computer or by another user. On the **AI** page, enter each provider's key again; in the Grafana import, sign in again.
5. The usage history, the AI prompts, the Grafana presets and the Grafana address move with the file. The Grafana session cookie and the recent paths must be set up again.

In the web version the keys are protected with the server's own keys, so the same rule applies.

## Command line: anonymize files without the UI

The `ala` tool (project `LogAnalyzer.Cli`) anonymizes log files, whole folders and ZIP archives from a terminal, using the same rules and the same engine as the app's **Anonymize** option. It opens no window, so it fits scripts and scheduled jobs. It is not a separate download: it ships inside every app package, next to the app executable, sharing its runtime, and has the same version as the app.

| Package | Where it is | How to run it |
|---|---|---|
| Windows installer | `{app}\ala.exe` | the setup has an **"Add the command-line tool to PATH"** task (on by default; removed on uninstall). Open a new terminal and run `ala` |
| Windows portable ZIP | `Application\ala.exe` | `ala.cmd` at the root of the extracted folder |
| Linux / macOS `.tar.gz` | `cli/` | `./ala` in the extracted folder (use `bash ala` if the executable bit was lost); for a global command: `ln -s "$PWD/ala" ~/.local/bin/ala` |
| From source | | `dotnet run --project LogAnalyzer.Cli -- anonymize <inputs> [options]` |

```powershell
ala help                  # list the commands
ala anonymize --help      # options of one command
ala --version
```

Today the only command is `anonymize`; the tool is organised as commands (`ala <command> ...`) so more can be added without changing how it is called.

**Inputs** — any mix of files, folders and wildcards (`C:\logs\*.log`). A folder takes the files matching `--include` (default `*.log;*.log.*;*.txt;*.xml;*.json;*.jsonl;*.zip`); add `-r` for sub-folders. A ZIP is rewritten as a ZIP and every matching entry inside is anonymized.

**Where the result goes** — by default the source is never touched:

| Option | Result |
|---|---|
| *(none)* | a new file next to each source: `app.log` → `app.anonymized.log` (`--suffix` changes the tag) |
| `-o, --output <path>` | for one input file, a file name; otherwise a folder (the sub-folder structure of an input folder is kept) |
| `--in-place` | overwrites the source; add `--backup` to keep the original as `app.log.bak` |
| `-f, --force` | allows overwriting outputs that already exist (otherwise the run stops before writing anything) |

**Rules** — `-c, --config <file>` reads a JSON file in the format of the Config page (`literals`, `users`, `ips`, `regex`, `keepEmails`); `--app-config` uses the rules saved in the app on this computer, including its "replace all" switches; `--keep-ips` leaves IP addresses alone except the ones listed in the rules; `--exact-literals` replaces only the exact literals listed (the Config page's per-category "replace all" switch turned off). The `-c` file is exactly the JSON of the Config page (comments and trailing commas are accepted), so you can export it from the app and reuse it. With neither `-c` nor `--app-config` only e-mail addresses and IPv4 addresses are replaced.

The CLI works on text lines, not on parsed fields: the app's field-level "replace all" pseudonyms (every Username / Company / Environment value) are not applied; listed users, customers, e-mails, IPs, literals and regex are.

**Other options** — `-n, --dry-run` lists what would be done and writes nothing; `-q, --quiet` prints only errors; `-h, --help`.

```powershell
ala anonymize app.log                                   # -> app.anonymized.log
ala anonymize C:\logs -r -o C:\clean --app-config       # whole folder, structure kept
ala anonymize C:\logs\*.log --in-place --backup -c rules.json
ala anonymize 2026-06-30.zip -o clean.zip -c rules.json
```

Example `rules.json` (every section is optional):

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

- `literals` — real values to hide, grouped by a category name you choose. Each value becomes `<category>-N` (`app-srv.example.test` → `real-app-hosts-1`), always the same one. Every occurrence is replaced, ignoring case and even inside longer words; with `--exact-literals` only whole words.
- `users` — user names to hide; each becomes `user-N`.
- `ips` — real IPv4 address → the address shown instead. Other addresses are replaced automatically (unless `--keep-ips`).
- `regex` — custom rules, applied first. `pattern` is a .NET regular expression (double the backslashes in JSON), `replacement` the new text; `$1` refers to the first group.
- `keepEmails` — regular expression: matching e-mail addresses are kept, all others replaced.

Good to know:

- The same value gets the same stand-in in every file of one run, so the files stay correlatable with each other.
- Each file is rewritten line by line and moved into place only when complete; the encoding (UTF-8, or UTF-16/32 with a byte-order mark) and the line endings are kept.
- Rules apply to one line at a time, so a pattern cannot match across lines. Files in a ZIP that `--include` does not match are copied unchanged, named in a warning and counted in the summary. A nested ZIP is not opened: it is copied unchanged, named, and makes the run exit with code `1`, as does an anonymization left incomplete by a regex timeout — in both cases the output may still contain values to hide.
- Exit code: `0` ok, `1` some file failed, a nested ZIP was copied, or anonymization was incomplete, `2` wrong arguments or rules (nothing was written).

## Performance

Measured with BenchmarkDotNet on synthetic logs from 1 MB to 500 MB. Times depend on the machine, so read the trend and the ratios. Full tables and how to repeat the runs: `docs/benchmarks.md`.

- **Loading** grows linearly with the file: about 100–130 MB/s, and about 2.6 MB of temporary memory per MB of log. **Anonymize** adds about 30–75% time and 30% allocations on large files (500 MB: 4.6 s → 8.1 s).
- **Filtering and triage** on a loaded log stay under half a second even at 500 MB.
- **Export** is the other heavy operation (1.3–1.5 s at 500 MB) because the whole file is built in memory.

![Load time by file size](docs/benchmarks/size-load-time.svg)

![Load throughput by file size](docs/benchmarks/size-load-throughput.svg)

![Memory allocated while loading](docs/benchmarks/size-load-allocations.svg)

![Operations on a loaded log, by file size](docs/benchmarks/size-ops-time.svg)

## Troubleshooting

### The application does not start

- Make sure you are running Windows 10 version 17763 or later.
- Try extracting the ZIP to a folder with a shorter path.
- If it still fails, try running it as Administrator.

### "WebView2 Runtime required", or "Couldn't find a compatible WebView2 Runtime"

- The Microsoft Edge WebView2 Runtime is missing.
- Answer **Yes** to the message to open the download page, or get it from [Microsoft's WebView2 page](https://developer.microsoft.com/microsoft-edge/webview2/), under *Evergreen Standalone Installer* (x64).
- It installs without administrator rights and needs no restart. Re-running the Setup package also installs it.
- Corporate machines may block the download. Ask IT for *Microsoft Edge WebView2 Runtime*, a standard Microsoft component.

### Logs do not load

- Make sure the `.log` files are plain text.
- Check that the application can read the files.
- Try a smaller set of files first.

### Performance is slow

- Close other applications to free memory.
- Hide columns you do not need.
- Filter to a smaller time range.

### Network Live Watch port in use

Only one copy of the app can listen on a UDP port at a time. If the port is busy, choose another port or close the other copy.

## About

The version you are running is shown at the bottom of the navigation sidebar. Click it to copy the exact version and commit. Include it in any bug report, or using the "Feedback" link directly from the app.

**Target platforms:** Windows x64, Linux x64, macOS Apple Silicon/Intel

For issues or feature requests, contact the author:

**Author:** Gianpaolo Iannetta
**Issues:** https://github.com/gianpaoloi/AlyCE_LogAnalyzer/issues

**LinkedIn:** [https://www.linkedin.com/in/gianpaoloiannetta/](https://www.linkedin.com/in/gianpaoloiannetta/)

Thanks for using it ;)

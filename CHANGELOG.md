# Changelog

All notable changes to **AlyCE Log Analyzer**, newest first. Entries reference the commit they come from.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Each released version has a
section here, and that section *is* what the release workflow publishes as the release notes — see
[README → Publishing a New Release](README.md#1-get-the-code-onto-main). Anything merged since the last
tag is collected under *Unreleased* until it is moved under a version heading.

## [Unreleased]

### Added

- **Log analysis page.** A new page under File analysis with three parts: a report builder (sections, log levels and limits) with an in-app
  preview, which prints or downloads the report as HTML, TXT, Markdown or PDF (HTML has no scripts and no external
  requests; the text is redacted and escaped in every format, and masked values are declared); Filter Templates (which sections, log levels and limits a report includes) saved in the app database and carried by the configuration export and import,
  whose preview lists them by name only; the HTML template of a report (Standard, Print in black and white, Compact, or your own) is chosen in the preview; *Template editor* in Appearance edits, saves, restores and deletes those HTML templates, with a sample preview and rules that refuse scripts, event handlers, external resources and forms; and an *Ask AI* command that shows the masked request before it is sent,
  with *Save prompt* to keep a question under a title (up to 50, text only, no answers or log lines) and a *Saved prompts* list to reuse or delete them.
- **Saved views in Explorer.** In *Search and options*, save the current search, advanced rules, facet
  filters, excluded loggers, visible columns, duplicate grouping and sort under a name; apply, rename or
  delete views without reloading data. Views persist in the app database and travel with the configuration
  export/import, whose preview lists them by name and count only. The time window is not stored.
- **Group duplicates in Explorer.** A dropdown in Search and options collapses the filtered result with three
  modes: similar messages (level, logger and message signature), exact message, or similar messages
  across any logger. Each group becomes one row with an `xN` count, first/last seen
  and expandable occurrences; totals show rows and groups. Presentation only: snapshot, counts
  elsewhere and export keep using every row. The order can be by first seen or most frequent, the
  choice is remembered, and *Grouped CSV* in the Explorer download menu writes one row per group
  with its count and first/last seen.
- **Group repeats in Live Watch and Network Live Watch.** The same dropdown collapses repeated lines
  in the grid with an `xN` badge. The buffer and its counters still hold every line.
- **Advanced message filters in Live Watch and Network Live Watch.** The Message column header now has the same
  *Advanced* button as the Explorer: several include/exclude rules, match case and regular expressions.

- **Build provenance attestations.** The release workflow now signs a provenance attestation for the installer, the
  portable ZIP and the Linux/macOS archives, so a download can be checked with `gh attestation verify <file> --repo
  gianpaoloi/AlyCE_LogAnalyzer`. See README → Verify a download.
- **Command-line anonymizer (`ala anonymize`).** A new `LogAnalyzer.Cli` console project anonymizes log
  files, whole folders (`-r` for sub-folders, `--include` to pick file names), wildcards and ZIP archives
  without opening any UI, using the same engine and JSON rules as the app (`--config <file>` or
  `--app-config`). The result is a new `<name>.anonymized<ext>` file by default, `-o` for a chosen file or
  folder (structure kept), or `--in-place` (with `--backup`) to overwrite. Also `--force`, `--dry-run`,
  `--quiet`; encoding and line endings are preserved, files are replaced atomically, and the same value gets
  the same stand-in across all files of a run. See README → Command line and QUICK-INFO → Command line.
  The CLI is not a separate download: it ships inside every app package (Windows installer and portable ZIP in
  `ala.exe` next to the app, sharing its runtime, Linux/macOS archives with an `ala` wrapper). The installer has an "add to PATH" task.
  It always carries the same version as the app (read from the MAUI project, so `set-version.ps1` covers it). It reads the same JSON rules as the Config page (`--config`), plus `--exact-literals`, and is organised as
  commands (`ala help`) so more can be added later.

- **Anonymizer benchmarks.** A `LogAnalyzer.Benchmarks` project (BenchmarkDotNet) measures the anonymizer on logs
  from 10k to 1M lines and renders the charts in `docs/anonymizer-benchmarks.md`. File-size benchmarks (1 – 500 MB:
  load, query, triage, export) are in the new `docs/benchmarks.md`, linked from the README.
- **Anonymizer cost on the Resources page and the Config page.** The Resources page shows whether the last load
  was anonymized (with a note on the expected overhead), and the anonymizer section of the Config page states it.

- **Updates and live auto-scroll settings.** The gear menu has an "Updates" page (turn the check on/off,
  repository, hours between checks, "Check now"; applied immediately), and the Live page now lets you choose
  whether File and Network Live Watch start with auto-scroll on when opened.

- **Anonymize while loading.** Every load panel has an "Anonymize" checkbox (off by default) that replaces
  names, hosts, IP addresses and e-mails in the loaded logs. The rules are edited on the new Config page
  (gear icon in the top bar); "replace all occurrences" checkboxes choose between replacing every user/IP
  found (or every occurrence of the listed literals) and only the listed values. Company and Environment
  values become `company-N` / `environment-N`, and saving the config re-applies it to a reloadable load.
- **More Configuration pages.** The gear menu in the top bar now also has "Load limits" (the RAM thresholds
  that make a load warn, ask for confirmation or refuse, and the number of entries that triggers a warning;
  they apply to the next load) and "Data & history" (clear recent folders, live files and favourites, forget
  the Grafana sign-in, delete Grafana presets, and see where the database is). The same page can export the
  whole configuration database to a file and import such a file back.
- **"Live & Network" and "Appearance" configuration pages.** Set the starting values of the live views (read the
  file from the beginning, how many entries they keep, UDP port, listen on all interfaces) and of the grids (rows
  per page in the Explorer, columns shown by default); Appearance also links to the Language and Skin pages.

- **Anonymize already-loaded logs.** The Explorer's Advanced panel has an "Anonymize" button, enabled while
  the loaded logs are not anonymized, that applies the saved rules to them in place (uploads and pasted
  text included). Downloads then contain the anonymized lines.

- **Feedback reports now name the operating system and installation mode.** The "open a GitHub
  issue" form shows the exact OS (name and version) and how this copy was installed — Windows
  installer, Windows portable ZIP, Linux/macOS web archive, self-hosted web folder or
  development build — in the preview, and includes both in the issue body for bug reports and
  feature requests alike. Winget and a manual installer run use the same setup package, so
  Setup now records the channel (`install-channel.txt`, driven by a `/WINGET=1` switch in the
  winget manifest; the in-app update preserves it): the distinction applies to installs made
  by a version carrying the marker, and older installs report the channel as unknown.
- **The Loggers panel highlights the selected log's logger.** With the panel open, selecting a row
  (Explorer, File Live Watch, Network) highlights that logger and its parent namespaces in the tree.
- **The Loggers panel is now a floating window** in Explorer, File Live Watch and Network: it overlays
  the grid instead of narrowing it, can be dragged by its handle, resized from its corner and closed.

### Fixed

- **Grouping no longer freezes the Live pages.** Duplicate grouping in Live Watch and Network
  Live Watch now runs off the UI thread, as in the Explorer, so a large buffer no longer causes
  micro-freezes on every new snapshot; a newer snapshot supersedes a pass still running. A failed
  grouping pass in the Explorer or the Live pages now stops the spinner and declares the error
  instead of leaving the spinner running.

### Changed

- **Large single files load in parallel.** One seekable file of 64 MB or more is split into
  line-aligned byte ranges parsed on all cores and merged in file order, with the same
  entries, order, guardrail cap and cancellation as the sequential load. Small files and
  ZIP entries keep the existing path.
- New branding: the AlyCE icon is now used for the app/exe icon, installer, splash screen, favicon and sidebar header.

- **Anonymizer is cheaper.** Regexes are compiled, a vectorized pre-check skips lines that contain none of the
  listed values, matches are replaced without per-match allocations, repeated short fields (logger, thread id,
  correlation id) are cached, and the entry's own user name is replaced without building a regex per line.
  On a 400,000-line log the allocations dropped by roughly 40 % compared with the previous implementation.
  Anonymizing still costs about 1.3–2× the load time and 1.3–1.7× the allocations of a plain load (about +10 %
  memory kept): see QUICK-INFO → Configuration → Anonymizer cost.

### Fixed

- **Installer verifies the WebView2 bootstrapper.** Before running the downloaded Microsoft Edge
  WebView2 Runtime installer, Setup now checks its Authenticode signature (valid, signed by
  Microsoft Corporation) and refuses to execute it otherwise; the install then continues without
  the runtime, as with a failed download.
- **Security hardening (audit Phase 2).** Inputs now carry generous but hard ceilings with
  explicit errors instead of silent truncation: Grafana Loki pages/downloads, UDP network log
  rate and buffers, uploaded files/ZIPs (the load guardrail is judged before anything is
  spooled to disk), AI provider answers and the update download. `ala anonymize` no longer
  copies nested ZIPs or unmatched entries in clear without naming them (nested ZIPs fail the
  run), and output entry names are made safe. Regex timeout budgets are enforced consistently
  in Explorer and Live (a suspended Live filter is declared in the UI and passes entries
  unfiltered). The AI/feedback redactor also masks JWTs, common API-key shapes, PEM private
  keys and URL credentials; feedback logs are masked before entering the report and the
  environment is no longer included by default. When secrets fall back to unencrypted-at-rest
  storage on Linux/macOS the app now warns in the UI; rotated/removed secrets are deleted
  from the OS keyring; API-key headers are stripped on cross-host AI redirects; logs no longer
  carry URL userinfo. Importing a configuration database or a language now shows a diff of
  the sensitive contents (providers, update repository, prompts, translations) and asks for
  explicit confirmation. Data files are owner-only (0600) on Unix, CSV export neutralizes
  formula-leading cells completely, the web host sends security headers (CSP included), and
  Blazor circuits/SignalR messages are bounded.

- **Security hardening (audit Phase 1).** The loopback web host now accepts only loopback-host,
  same-origin requests and, when started from the launcher, a random per-launch access token —
  a malicious web page or another local user can no longer drive it. Markdown rendering no
  longer lets generic attributes inject event handlers (Markdig updated to 1.7.0). Update
  installation is pinned to this project's repository — a custom repository can be checked but
  installing from it needs explicit confirmation — and rechecks that the release is newer.
  Every load carries a hard entry cap derived from available RAM, so a crafted log of minimal
  lines stops with an explanation instead of running out of memory. A saved Grafana credential
  is cleared, with a warning, when a pasted link changes host instead of being sent there.
  The AI request preview is on by default. An anonymizer rule that times out no longer skips
  the remaining masking silently: the other steps still run and the incomplete result is
  reported in the UI and by `ala anonymize` (which then exits non-zero).

- **Live tail no longer duplicates entries on Linux.** The watcher treated a changed file
  creation time as a rotation signal, but on Linux filesystems without a birth time .NET
  reports the older of the last status change and the last modification as the "creation"
  time — both move on every append, so each append restarted the tail from byte 0 and the
  entries already seen arrived again. The creation-time signal is now used only on Windows
  and macOS, where it is a real birth time; on Linux the head fingerprint and the shrink
  check carry rotation detection, as they already did for the common case.
- **Saved secrets on Linux/macOS now live in the OS keyring.** The web host stored the AI API key
  and the Grafana token/cookie under ASP.NET Core Data Protection, whose keys sit on disk
  unencrypted outside Windows. They now go into the macOS Keychain / Linux Secret Service
  (libsecret), with only a reference kept in the app database; secrets saved by older versions
  migrate on first read, and when no keyring is reachable the app falls back to Data Protection
  with a logged warning instead of failing.
- **Advanced message-filter regexes can no longer hang or silently under-report.** Each rule is
  compiled once into an immutable snapshot per search — editing a rule while a scan runs no longer
  changes what that scan matches — and regexes run on the non-backtracking engine where the pattern
  allows it, exactly like the search box. Patterns that need the classic engine (lookarounds,
  backreferences) get the same 100 ms per-match timeout, timeouts are counted and reported, and a
  pattern that times out too often is refused with an explanation instead of quietly returning
  incomplete results.
- **"Load less" estimates what a window really keeps.** The kept share of a "last N days" window
  was estimated assuming entries spread evenly over the files' time span, so a burst of recent
  entries kept far more than the confirmed estimate — potentially past the RAM limit the guardrail
  had just negotiated, with no final check. The estimate now samples each source's time
  distribution (and its DEBUG share, for "Skip DEBUG"), and a restricted load carries a hard cap
  on the entries it may actually keep: exceeding it stops the load with an explanation and the
  option to pick a shorter window, instead of outgrowing the budget in silence.

- **Downloaded file names are sanitised the same way on every OS.** The updater's guard that
  strips path components and invalid characters from a release asset's name relied on
  `Path.GetFileName`, which on Linux/macOS leaves backslashes in place — a `..\..\evil.exe`
  asset name survived intact there. Both separators and the Windows-invalid character set are
  now applied unconditionally, so the name is safe wherever it is written.

- **The installer no longer runs twice at once.** Setup now holds a mutex, so a `winget upgrade`
  and an in-app update started at the same moment cannot install over each other: the second one
  stops cleanly instead of contending for the same files and the same Apps & Features entry.

## [1.2.10] — 2026-12-21

### Changed

- **include DEBUG is now ticked by default**, so a first load shows everything. Untick it to skip DEBUG lines and save memory; the large-load dialog also offers "Skip DEBUG lines" when a load is too big.

### Added

- **Load less** in the large-load dialog: when a load is too big (or blocked), choose only the last hour/6 h/24 h/3/7/14/30 days (counted back from the newest entry in the files) and optionally skip DEBUG lines. The estimate is re-checked for what is left, and the load panel states which part was loaded.

- **"i" button explains the search syntax.** It sits beside every box that understands the query language — the
  Explorer search box, Live Watch and Network Watch — and next to each Advanced message filter row, where the popup
  also says that a filter row is a literal or regular expression rather than an AND/OR query. Beside the search
  boxes the popup also has **Ask AI to write the query**: describe what you want in plain words and, after the
  usual review of what is sent, it proposes a query that is checked before you can use it.

- **Large loads ask first, with numbers.** Before parsing, the app estimates the entry count and the RAM a
  load will need (peak included) from the source sizes — ZIP entries by their decompressed length, appends
  counting what is already loaded. Past a quarter of the available RAM it warns; past 40% it asks for
  confirmation with the concrete figures; past 80% it refuses, because an out-of-memory crash would lose the
  dataset already on screen too. The thresholds are configurable in `appsettings.json` under
  `LogAnalyzer:Load` (`WarnFraction`, `ConfirmFraction`, `BlockFraction`, `AllowOverrideBlock`), and
  "don't ask again this session" is offered in the dialog. A Grafana download, whose size is not known up
  front, is checked while it streams: refusing stops the download and keeps what arrived.
- **The Explorer search box understands a query language.** Plain text still searches the message as one
  phrase, exactly as before. Adding syntax opts into operators: `AND`, `OR`, `NOT` (uppercase; lowercase
  stays ordinary words), `-term`, parentheses, `"quoted phrases"`, `field:value` (`level`, `env`, `company`,
  `logger`, `user`, `cid`, `thread`, `msg`, `source`; the first three match exactly, a trailing `*` makes
  them a prefix) and `/regex/` with optional flags. Example:
  `level:ERROR AND (timeout OR "connection reset") -logger:HealthCheck`. An invalid query keeps the previous
  results and says which character is wrong instead of silently searching for something else. Regexes run on
  the non-backtracking engine where possible, so a pathological pattern cannot hang the search; patterns
  that need the classic engine (lookarounds, backreferences) get a 100 ms per-match timeout, timeouts are
  counted and reported, and a pattern that times out too often is refused with an explanation rather than
  under-reporting in silence. `level:`/`env:`/`company:` terms use the facet indexes, so they narrow the
  scan the same way the checkboxes do.
- **Long loads publish progressively.** While a multi-file load parses, the finished files are merged and
  shown as a partial dataset (marked as such, with the estimated total), so the Explorer, Overview and
  Triage are usable before the last file lands. Progress is now measured in bytes read against total source
  bytes instead of files processed, which no longer lies when file sizes differ wildly.
- **Search runs in parallel, off the UI thread, and typing debounces.** The Explorer scan is split across
  cores and cancellable; editing the search boxes waits 300 ms and a newer query always wins over a slower
  older one, so results never arrive out of order. Results read from a partial dataset say so.
- **Live and Network search boxes speak the same query language** as the Explorer — operators, fields and
  regex included — applied both to the incoming tail and to what is already buffered. An invalid query
  keeps the previous filter in force and shows why it did not parse.

- **Explorer logger tree selects several loggers.** Every node has a checkbox, and a checked node covers the loggers
  under it. Rows are kept when their logger falls under any checked node. Live Watch and Network Watch keep the
  single-select tree.
- **Explorer Advanced panel.** Opening *Advanced* with no rules starts one, set to *Exclude*. The panel holds the search
  and options row and the message rules; each part folds like the Log volume header. The panel sits below the volume
  chart, and the toolbar buttons have tooltips.
- **Reload button in the Load files panel.** Once data is loaded it re-reads the same files or folder from disk, or
  re-runs the same Grafana Loki query, after clearing what is loaded. A load from browser uploads, pasted text or a
  ZIP upload has no disk source, so the button is disabled for it. The Grafana sign-in used for a reload is kept in
  memory for the session only.
- **Explorer message filter takes several include and exclude rules.** A new *Advanced* button next to the Message box
  opens a panel where each rule has its own include/exclude choice, text, *Aa* (match case) and *.** (regular expression).
  Include rules must all match, an exclude rule hides any row it matches, and an invalid regular expression is ignored
  and reported in the panel. The Message box works as a plain include rule. Nothing is sent anywhere.
- **AI token usage is recorded per saved provider and per answer.** The AI windows show the token totals, with a reset
  button. The totals are kept on this computer only and are never sent anywhere. Token counts are not converted to a cost,
  and they are not split by task, so the figures do not show what each task costs.
- **AI providers and usage are kept in a local database.** The saved providers (their keys still encrypted), the active
  provider, the usage totals and the answer log now live in one SQLite file, `alyce.db`, in
  `%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer Data`. That folder is outside the install folder, so an update or an
  uninstall keeps it. The first start after the update copies the old browser-storage data into the database and then
  clears it. Nothing is sent anywhere. The database has a schema version (SQLite `user_version`, now 2): each start
  applies any newer steps in order, each in one transaction, and a file written by a newer version of the app is
  refused and left unchanged. The user's own interface languages, their READMEs and the active language moved there too
  (schema version 2), with the same one-time copy from the browser storage.
  The built-in interface translations are copied into the database at start-up (schema version 3, table `text_resource`),
  and the app reads them from there. A row that was not edited takes the new built-in text after an update; a row edited
  by hand is kept. The AI system prompts have their own table, `ai_prompt` (schema version 5), filled with the built-in
  prompts on first start; to change a prompt, edit its row and restart the app.
  The user's own colour skins and the active skin moved there as well (schema version 4), with the same one-time copy.
  The Grafana import presets, the last link, the open sections and the remembered sign-in moved there too (schema version
  6, tables `grafana_preset` and `grafana_sign_in`). The sign-in token is encrypted in the database; the session cookie
  stays in the browser, encrypted, because each session needs a new one.
- **AI usage log is archived before it is trimmed.** Answers older than 365 days, or beyond the 5,000 kept, are written as
  CSV into a zip file per month in the `archive` folder next to the database, and only then deleted. If the archive cannot be
  written, the answers stay in the log and the next answer tries again.
- **AI usage dashboard, by model and by day.** The AI page has a Usage card: each answer is recorded with its model,
  the time it took and its token counts. Filter by provider (or each provider's *Details* button) and by period (7, 30
  or 90 days, or all time). It shows the totals, a table by model (provider, requests, tokens, answer time, average,
  last used) and a table by day (requests, models used, tokens, time, last answer). It also draws four charts: a calendar
  of answers per day, tokens per day, answers by hour of the day, and each model's share of the answers. Failed requests are not recorded.
  The log keeps at most 5,000 answers for a year, in this browser only. Token counts a provider did not report are
  left out of the sums, not estimated.
- **Feedback: import a log file into Details.** For a "Problem or bug" report, an "Import a log file…" button under Details
  opens the file picker. In the desktop app it is the Windows Open dialog, which starts in the app's log folder; the browser
  build uses the browser's picker. The file's newest text (up to 60,000 characters) is added to Details inside a code block,
  and the file is read only when you choose it. A GitHub link cannot carry a long text, so when the text is too long for it
  the form says so: copy the whole Details box into the issue on GitHub.
- **Feedback: Details is a Markdown editor.** It has a Write tab (a taller monospace box) and a Preview tab that shows the
  text rendered as Markdown, as GitHub will show it. Raw HTML in the text is shown as text.
- **The app opens maximized** (desktop app).

### Changed

- **Cancelling a load keeps the partial result.** Once a progressive publish has put lines on screen,
  cancelling leaves them there, marked partial, instead of discarding everything back to the previous
  dataset. Cancelling before anything was published still leaves the previous dataset untouched. The same
  applies to a cancelled Grafana download, which now also publishes as partial.

- **Top bar regrouped.** Feedback and GitHub are one menu with icons, in the place the GitHub icon had. Quick Info, Changelog,
  Resources and AI stay single buttons, now in the same bordered style as the menus, with the current page highlighted in
  the brand colour. The gaps between the top-bar items are smaller and the same everywhere.
- **The self-hosted web build listens only on loopback.** Its default address is `http://127.0.0.1:5000`; `LogAnalyzer:BindUrl`
  can select another loopback address, but startup rejects non-loopback or HTTPS binds because this host has no authentication.
- **Grafana connections require HTTPS except on loopback.** The app allows HTTP for a local Grafana instance, and rejects remote
  HTTP addresses before sending credentials. Grafana redirects are not followed automatically.
- **Release workflows use pinned GitHub Actions and Inno Setup 6.4.3.** Release tags are read as environment data and validated
  before their version is used.

### Fixed

- **Feedback checklist shows its reminders.** The "Before you submit" items showed their raw keys instead of text, and the
  feature checklist had the same gap. Both are now written in English, Italian and Albanian.
- **Imported languages cannot inject arbitrary HTML.** Only the app's supported formatting tags are accepted, and the language
  introduction is rendered as text rather than raw markup.

## [1.2.9] — 2026-12-15

### Added

- **The app now keeps its own troubleshooting log.** One file per day, `app-YYYY-MM-DD.log`, in
  `logs` folder beside the app's executable. It records start-up (version, OS), each load's entry
  count and time, watcher and UDP listener errors, failed loads, and unhandled exceptions. Files older than
  14 days are removed automatically. Nothing is sent anywhere. This is separate from the logs you analyse.
- **Settings file (`appsettings.json`) beside the executable.** The desktop app now reads one; it holds the
  `LogAnalyzer:Log` section (`Enabled`, `Folder`, `Level` = Debug / Information / Warning / Error (default Error), `RetentionDays` 1–365)
  and `LogAnalyzer:Updates:Enabled`. Missing or invalid values fall back to the defaults.
- **AI provider connection tests are logged.** Each test records the provider, model and host (never the key or the
  address path), how long it took, the token counts, and why it failed. The provider's own exception is kept at Debug.
- **Unreachable AI gateway shows the "Could not reach the provider" message.** It used to escape as an unhandled
  `AggregateException` after the SDK's retries.
- **AI connection test failures explain what to fix.** Each failure now says what happened and what to check, and shows the
  address and model that were used. Provider errors (HTTP 400, 401, 403, 404, 429, 5xx) and network errors (unknown host,
  refused connection, timeout, TLS) each get their own message. The provider's own words are shown, with the API key removed.
- **The app log can be read while the app writes to it.** It is opened with read sharing, so an editor or a test does not block it.
- **Logging uses the standard `ILogger` abstraction.** Code logs through `ILogger<T>`, injected as usual, and the app log file is one of its providers. Level names are the standard ones (Trace to Critical, plus None); the default is still Error.

### Fixed

- **Grafana links keep the hostname filter.** A `hostname` (or any other equality label besides team, service_name and
  environment) in the Explore link was dropped, so the query loaded every host of the environment. It now shows in the
  import's field filters and is applied to the query.

## [1.2.8] — 2026-11-24

### Added

- **AI (opt-in).** A new **AI** link in the top bar opens the providers page. Add as many providers as you need, each
  with its own name and parameters, and choose the one used for explanations. A provider connects to an AI provider:
  Claude (Anthropic), ChatGPT (OpenAI), or any other OpenAI-compatible server such as a local model (Ollama, LM Studio)
  or a gateway. On **Triage**, **Explain** on a
  cluster shows the exact text that would be sent, with e-mail addresses, IP addresses and secrets masked; nothing is
  sent until you press **Send**. The API key is encrypted on the computer and never stored in clear text.
  Built on **Microsoft Agent Framework**: each provider is a model client behind one abstraction
  (`IAiChatClientFactory`), so models can be added without changing the explain flow.
- **AI features across the app** (all opt-in, all disabled until a provider is set up):
  - **Explorer:** ask in plain words to turn a question into a filter, and explain a time window (*Why did it change?*
    or an incident summary). **Find related logs** lists the same-thread and same-correlation-ID lines around a log.
  - **Live:** explain the newest error as it arrives. Each explanation waits for your approval in a queue.
  - **Overview:** summarise the loaded file. Large files ask for confirmation first.
  - **Triage:** rank the clusters (what to fix soon, what can wait, what is noise), explain a cluster, and draft a
    GitHub issue from it.
  - **Review switch** (off by default). On: you read and edit the exact text before it is sent. Off: the text is sent
    straight away, with values masked.
  - **Token usage** per saved provider and per answer, with a reset button.
  - **Providers:** Google Gemini (native API, for Google AI Studio and Databricks AI Gateway) and the OpenAI Responses
    API. Each provider type has a short note on how to configure it.
  - AI windows open from a button in Explorer, Triage and the Overview; closing one keeps its answer.
- **Draft a GitHub issue without AI.** On Triage, **Draft issue** writes a title and body from the cluster and opens a
  dialog to choose the GitHub repository (owner/name) before the new-issue page opens. You still press Submit on GitHub.
- **Languages.** The interface is available in English, Italiano and Shqip (Albanian). Choose the language from the
  selector in the top bar. A new **Language Editor** (Appearance in the sidebar) translates the app into any other
  language: duplicate a built-in language, edit the texts, save, and export or import the language as a file. Text
  left empty shows in English.
- **Language selector in the top bar.** An icon-only menu next to the skin selector; the open list shows the
  language names.
- **Quick Info in each language.** The Quick Info page shows its guide in the language in use: `QUICK-INFO.it.md`
  and `QUICK-INFO.sq.md` are shipped with the app, and any other language falls back to the English guide.
- **Custom guide per language.** In the Language Editor, a custom language can carry its own Quick Info guide:
  upload a Markdown file, view and edit it with a live preview, or remove it. Duplicating a language copies its guide,
  renaming keeps it, and deleting the language removes it. A custom language without a guide shows the English one.
- **Live search in the Language Editor.** The list of texts filters while you type.
- **Skins.** A new **Skin Editor** (Appearance in the sidebar) changes the colours of the app. Three built-in skins
  ship with the app: *Blue*, *Daylight* and *High contrast*, next to the original *Default* look. Duplicate a skin to
  edit it, or start a new one from the active skin. Edits preview on the page straight away, and **Save** keeps them.
  Skins can be **exported** to a `.json` file and **imported** back, including on another machine. The active skin
  is applied when the app starts. The top-bar skin selector switches skins from any page.

### Changed

- **Quick Info guide renamed** from `README-HOW-TO` to `QUICK-INFO`, in the files, the release workflow and the
  packaging scripts.
- **Built-in skins renamed:** *Launcher* is now *Default*, and *Slate* is now *Blue*, with its colours changed to
  blue. A saved choice of either old name still works.
- **Skin Editor and Language Editor:** **Save** and **Discard** sit in the top button row with the other actions.
- **AI drafts name AlyCE as the product.** An AI issue draft is titled `[AlyCE]` and states the product, not the log viewer.

### Fixed

- **No white line above the app in the desktop window.** The window's title bar now uses the app's dark colors, and
  the page and window backgrounds match the app, so no white strip shows under the title bar, including when the
  window is maximized on a monitor with a different display scale.
- **Removed an unused layout element** from the web host page.
- **Sidebar follows the language.** Its labels change as soon as the language changes, not on the next click.
- **Saved language updates at once.** Saving a custom language shows its new texts straight away, without reloading.

## [1.2.7] — 2026-11-18

### Changed

- **Setup download described as self-updating.** The README download table and the release-notes table now say
  the Setup install updates itself, as the Updates section of Quick Info already describes.
- **Grafana import: address and datasource on one line.** The Grafana address box and the Loki datasource list
  with **Find** now sit on the same row in the Connection section.
- **Quick Start is now called Quick Info** in the top bar, the page title and the Feedback page list. The web address is `/quick-info`.
- **Quick Info lists every way to load logs**: folder path, drag and drop, Grafana `.json` export, Paste from the clipboard, Open with, Grafana Cloud, File Live Watch and Network Live Watch. The *Network Live Watch port in use* note moved under Troubleshooting.

### Added

- **Copy the Grafana query.** A copy button beside the query preview in the Grafana import dialog puts the raw
  LogQL on the clipboard, with the line filters, "does not contain" lines and field filters, ready to run in Grafana.
- **Show the Grafana sign-in in clear.** An eye button beside the grafana_session cookie and service account
  token boxes shows the text, and hides it again. The boxes are password fields until then.
- **Resources: New section on top bar** Added new section "Resorces" in the top bar to show some computer and app informations.
- **Resources: a collapsible "Other network adapters" panel.** Under *This computer*, a collapsed panel lists
  every network connection (up or down) that does not report a link speed. These connections are kept out of the
  *Network adapters (up)* list, which now shows only up connections with a known speed.
- **Resources: a tooltip on every field.** Hover over a label, a gauge or a chart to read what it measures.
- **Resources: Copy on each panel.** The Copy button on *This computer*, *Computer usage* and *This app* puts the
  panel's figures on the clipboard as text, including the computer name and file paths.
- **Feedback: Include resources information.** A new checkbox adds the Resources figures to the issue text. It
  leaves out the computer name, file names, paths and the network address, and it is measured when you tick it.

## [1.2.6] — 2026-11-17

### Added

- **Grafana import shows lines while they download.** Overview, Explorer and Triage show the lines received
  so far, refreshed about every 1.5 seconds. The progress line shows the line count and the time of the
  newest line received. Cancel keeps the lines already loaded.
- **Grafana import reads more of the Explore link.** The level filter, the field filter (for example `cid`)
  and the line-text filter are read and sent with the query. Their values can be edited or removed in the
  dialog, and rows can be added.
- **Sign-in help.** A **?** button beside the sign-in box opens a popup with the steps to copy the
  `grafana_session` cookie, or to create a service account token. It shows only the section for the
  current mode.
- **Choose the sign-in mode.** A selector switches between the `grafana_session` cookie and a service
  account token. Only the box for the chosen mode is shown, and only its secret is used. The mode is
  remembered with the sign-in.
- **Grafana links keep every filter.** Line filters set to "does not contain" (`!=`) were dropped when a link
  was loaded. They now load, with a **does not contain** box on each line filter row. Label filters that are
  "not equal" are no longer read as the label value.
- **Paste link reads the clipboard.** The **Paste link** link fills the link box from the clipboard and loads
  the fields from it. It used to open the link instead. **Open link** opens the pasted link in a new tab, or
  the Grafana Explore page when the box holds no web address. Both use the same link style.
- **Remember the sign-in and the last link.** The Grafana address, datasource, sign-in and last pasted link
  are kept between sessions when **Remember sign-in on this computer** is ticked. **Forget sign-in** removes
  them.

### Changed

- **The Grafana import's Query, Connection and Presets sections collapse.** All start collapsed. **Load** fills
  the fields from the pasted link and opens Query and Connection; Presets stays as you left it.
- **The Grafana import's Sign-in section collapses.** It starts open, so the sign-in is visible as before.
- **Quick Start is a Markdown file, shown with a clickable contents menu.** The page renders `README-HOW-TO.md`
  (it was a plain-text file) and lists its sections on the left. The installation section now covers Setup,
  winget (not yet available), the portable ZIP, silent install and updates.
- **Resources page.** The top bar's **Resources** link shows this computer (machine, operating system, processor,
  memory, runtime, app version) and live CPU and memory use for the computer and for this app, refreshed every
  2 seconds. The app figures cover this process only, not the WebView2 processes it hosts.
- **The Resources page shows much more.** This computer: uptime, free and total space of the log drive, power
  source and battery, and the network adapters that are up. Usage: CPU and memory charts for the last 4 minutes.
  This app: garbage collector collections, pause time and allocations; the last load's source, duration, rows per
  second and bytes read; the Grafana download's pages, lines, lines per second, bytes downloaded and download speed;
  and the bytes received by the network listener.
- **The Resources page shows the number of loaded log rows**, and whether a load is running.
- **The Resources page's This app panel has a Live logs block**: the file watch and network listener states, the rows
  each has read or received, and the datagrams ignored.
- **The Changelog page opens on the latest release.** It skips `[Unreleased]` and selects the first version after it.
- **The Quick Start install section names the portable version** ("Portable version (ZIP)") and says when to use it.
- **Links to web pages in Quick Start and the Changelog are clickable.** They open in a new window, so the page
  stays open. Links to other sections switch the section in place.
- **Changelog page.** The top bar's **Changelog** link shows this file, with its versions in a contents menu.
  The Quick Start and Changelog pages share one Markdown viewer.
- **Quick Start contents switch sections in place.** Clicking a contents entry shows that section; it no longer
  follows a link, which closed the page in the desktop window. Links in the text are plain text.
- **The Grafana import remembers which sections are open.** Presets, Sign-in, Connection and Query reopen as
  you left them. Load still opens Query and Connection.
- **The top bar's About link is GitHub.** It shows the GitHub mark and still opens the repository in a new window.
- **No 250,000-line limit on Grafana imports.** A runaway query stops at 5,000,000 lines, a safeguard rather
  than a normal limit.
- **The remembered token and cookie are encrypted.** With **Remember sign-in on this computer** ticked, the
  desktop app encrypts them for the current Windows account (DPAPI), and the web app encrypts them with the
  server's keys. A sign-in saved before this change is encrypted the next time it is read. If the keys
  change, the import asks for the sign-in again.
- **Corrects 1.2.5:** the cookie and token were not "never saved". Version 1.2.5 kept them in plain text when
  **Remember sign-in on this computer** was ticked. They are now encrypted, and **Forget sign-in** removes them.

### Fixed

- **A `cid` filter written with the multi-value prefix is read.** Links that write the field filter as
  `__CVΩ__{"parser":…}` no longer lose it.
- **Clearer Grafana sign-in errors.** A 401 or 403 names the credential that was refused: the token or the
  `grafana_session` cookie.
- **Pasting a new cookie replaces the old one.** The cookie box selects its whole value when focused.

## [1.2.5] — 2026-11-05

### Added

- **Grafana log exports load directly.** Drop or pick a `.json` file downloaded from Grafana ("Download
  logs") and the app reads its records like a `.log` file. The export is streamed, so large files are not
  held in memory whole, and the entries show the export's file name as their source. `.log`, `.zip` and
  `.json` files can be loaded together.
- **Import logs straight from Grafana Cloud.** A new **Grafana** button on the load panel opens a dialog.
  Paste the Explore link from the browser address bar and the team, service_name, environment, datasource
  and time range are filled in. Sign in with the `grafana_session` cookie of your browser session, or with a
  service account token. The query pages through the whole window and loads like a `.log` file. Presets
  save the query under a name; the cookie and token are never saved.

## [1.2.4] — 2026-11-04

### Added

- **Feedback page: suggest a feature or report a problem.** A new **Feedback** link in the top bar opens a
  form with a title, details and a choice of *Feature suggestion* or *Problem or bug*. The form builds a
  new issue on GitHub, pre-filled with your text and labelled `enhancement` or `bug`. Nothing is sent from
  the app: the issue is only created when you press **Submit new issue** on GitHub.
- **Bug reports ask the questions a maintainer needs.** Choosing *Problem or bug* shows a page picker, the
  input kind, steps to reproduce, expected and actual behaviour, and how often it happens. A **Before you
  submit** checklist and a **Search existing issues** link sit beside the form. The report includes machine
  details (Windows version, CPU architecture, .NET runtime, memory, culture, local time) unless you untick
  them; the user name, computer name and file paths are never included.

## [1.2.3] — 2026-11-03

### Changed

- **Explorer, File Live Watch and Network Live Watch: every column filter sits on one header line.**
  Time and Message used Radzen's separate filter row; they are now header controls like Level,
  Environment and Company. The Time filter opens a From/To picker. In the Explorer it is the same window
  the volume chart selects, so dragging on the chart updates it and vice versa; Reset clears both. On the
  live pages an empty "To" stays open, so lines that arrive later keep showing.

## [1.2.2] — 2026-10-02

### Added

- **Paste log lines straight from the clipboard.** Copy a sequence of JSON log lines (from a file, a
  ticket, a chat…) and either press **Ctrl+V** anywhere on a page with the load panel — outside a text
  field — or click the new **Paste** button. The lines are appended to whatever is loaded, like a dropped
  file, under a `clipboard-HHmmss` source name. Text with no recognizable log line is refused with a
  message instead of loading an empty set; DEBUG-only text points at the *include DEBUG* switch.

## [1.2.1] — 2026-09-30

### Changed

- **The update dialog renders the release notes as Markdown** (`RadzenMarkdown`, already part of Radzen)
  instead of showing the raw text in a `<pre>` block, so headings, lists, tables and code blocks read as
  they do on GitHub. The notes come off the network, so embedded HTML is escaped rather than rendered.

### Fixed

- **Dropping a file onto the desktop window left its thumbnail stuck on screen**, frozen at the point where
  the pointer first entered the window. `MainPage` handled `DragOver` and `Drop` on the WebView2 but not
  `DragEnter`, so the WebView2 forwarded the enter to Chromium — which put up Explorer's drag image — and
  then never received the over / drop / leave that would have taken it down. `DragEnter` is now handled
  the same way as `DragOver`, so Chromium never takes part in a drop the app loads itself.

## [1.2.0] — 2026-09-24

### Added

- **Network Live Watch** — a second live page that takes its entries off a **UDP socket** instead of a file,
  from NLog's [`NLogViewer` target](https://github.com/NLog/NLog/wiki/NLogViewer-target). It exists for the
  process whose log file is on a machine you cannot reach, is rotated away before you get to it, or does not
  exist at all because the interesting run lasts half a minute. The sender's half is one target and one rule
  in its `NLog.config`:

  ```xml
  <target name="viewer" xsi:type="NLogViewer" address="udp://127.0.0.1:9999"
          includeScopeProperties="true" />
  <logger name="*" minlevel="Trace" writeTo="viewer" />
  ```

  The page shows that snippet for the port currently entered, with a *Copy* button, because a listener
  nobody is sending to looks exactly like one that is working. The whole path was checked against a real
  NLog 6 sender over a real socket, not just against the wiki, which is where `includeScopeProperties` comes
  from: it defaults to false, and without it the scope properties never reach the wire, so Machine, Company,
  Username and Cid stay empty on every row. (On NLog 6 the target itself now ships in the
  `NLog.Targets.Network` package; NLog 5 has it built in.) Beyond the settings card it *is* File Live
  Watch: same grid, same header filters, same logger tree, same auto-scroll freeze and *Show N new events*,
  same row detail, same CSV / `.log` download — and the `.log` export means a capture can be re-loaded on
  Overview or Explorer like any other log.

  - `NetworkLogListener` binds **loopback by default**, so it hears a process on this machine and opens no
    port to the network; *all interfaces* binds `0.0.0.0` for events from elsewhere. A port already taken is
    reported in the status bar *and* as a toast, rather than leaving a page that claims to be listening.
    Stopping publishes the events the flush had not got to yet instead of dropping them.
  - `Log4JXmlParser` turns one `<log4j:event>` fragment into a `LogEntry`. The fragment's `log4j:` / `nlog:`
    prefixes are never declared on it, so it is wrapped in a root that declares both and read with **DTDs
    prohibited and no resolver** — the input comes off a socket, so entity expansion and external references
    have to be impossible rather than merely unlikely. Levels are upper-cased (NLog sends `Warn`, the files
    say `WARN`, and they must be one entry in the filter); a `log4j:throwable` is appended behind the same
    `stackTrace:` marker the file format uses, so the row gets its **stack** badge and the detail dialog its
    trace; real newlines become `\CRLF` markers, so the grid keeps one line per event.
  - `Log4JEventSplitter` does the framing, which is not optional: the target sends **no delimiter** between
    events, splits a payload over `maxMessageSize` (65 000 bytes) across several sends, and can put several
    small events in one. It keeps one decode buffer **per sender** — including the `Decoder`, so a multi-byte
    character cut in half by a datagram boundary still decodes — and cuts on `</log4j:event>`. A buffer that
    cannot become an event is dropped at once and counted, which is what the *N datagrams ignored* badge
    reports: "something is arriving but it isn't NLogViewer" is otherwise indistinguishable from silence.
  - Two columns hold something a log4j event has but an AlyCE line does not, and are **renamed on this page**
    rather than mislabelled (`LogColumns.Network`): Environment → **Machine** (`log4jmachinename`, unless the
    sender sets an `environment` property) and Source file → **Application** (`log4japp`, falling back to the
    sender's `address:port`). `Cid` reads *Cid / NDC*, since `log4j:NDC` stands in when no correlation id was
    sent. The full mapping table is in
    [the server README](LogAnalyzer/README.md#network-live-watch-nlogviewer-listener).
  - UDP only, deliberately: nothing blocks and nothing retries, so pointing a production process at a
    listener that is not running costs it nothing, and a receiver that cannot keep up loses datagrams instead
    of slowing the sender down. `tcp://` and `http://` addresses are not supported, and there is no
    authentication or encryption on the wire — it is a diagnostic channel.

- **57 tests** for it, taking `LogAnalyzer.Tests` from 362 to 423: the parser against the payload the target
  really sends (including a DTD, a truncated fragment and traffic that is not XML at all), the splitter
  against batched, split and mid-character datagrams, and `NetworkLogListener` over a **real loopback
  socket** — a round trip, a reassembly across two datagrams, a port already taken, and a datagram that
  carries no event. Two of them found real faults before the feature shipped: non-XML traffic sat in the
  reassembly buffer instead of being counted as ignored, and events received in the last 200 ms before
  *Stop* were thrown away.

### Changed

- **The live page is now called *File Live Watch***, in the sidebar, the page heading and the browser title —
  it needed a name that distinguishes it from the new network page. The route (`/live`) and the class names
  are unchanged.

- **Both live pages now share one grid and one buffer.** `Components/Shared/LiveGrid.razor` holds the columns,
  the header filters and the logger panel; `Services/LiveEntryBuffer.cs` holds the ring, the published filter
  values and the four caps that keep a long watch flat (see *Staying responsive on a long watch*). Each page
  keeps only its own settings card, its own producer (`LogWatcher` / `NetworkLogListener`) and its own filter
  state in `SessionState`. Behaviour is unchanged — the point was not to have a second copy of the tuning
  that took several releases to get right, and the buffer can now be tested without a renderer (14 of the new
  tests do exactly that).

- **The sidebar is 230px wide** (was 190px), and nav labels no longer wrap. *Network Live Watch* on the old
  rail wrapped onto three lines and pushed its icon onto a line of its own.

- **The sidebar is split into two groups**, *File analysis* (Overview, Explorer, Triage) and *Live watch*
  (File Live Watch, Network Live Watch), separated by a hairline. Five items in one flat list no longer said
  anything about the fact that the first three work on files already on disk and the last two on events
  arriving now. The headings are `<h2>`s, so they are landmarks to a screen reader and not merely smaller
  text; nothing collapses, since a nav item you have to remember is hidden is worse than a long rail.

- **Starting a watch collapses its settings card** — *Start watching* on File Live Watch and *Start listening*
  on Network Live Watch now fold the card into its one-line summary, the way a successful load folds the
  *Load files* panel. Once the entries are arriving, the port or the path is no longer what you are looking
  at. Only a start that actually succeeded collapses: a path that would not open or a port already taken
  leaves the card open, since that is where the fix is made — and on the network page, where the target
  snippet is.

## [1.1.2] — 2026-09-08

### Added

- **Right-click a log file to open it** — from the built-in file browser, and from Windows Explorer itself.
  The Browse… dialog's grid answers a right-click with an *Open* item: a file closes the dialog and is
  picked immediately, a folder is navigated into — one step instead of click-then-press-Select. Built on
  Radzen's `ContextMenuService`/`CellContextMenu`, the first place in the app to use either.

  Separately, the installer now registers `.log` under `SystemFileAssociations`, which adds an *Open with
  AlyCE Log Analyzer* entry to that context menu in Explorer without touching the extension's default
  handler — double-click still opens whatever was already associated. Picking it launches the app with the
  path on the command line; `MainPage.LoadStartupFileIfAny` reads that once per process and hands it to
  `LogStore`, the same way dropping a file onto the desktop window already did. Registered per-user under
  `HKCU`, so it needs no admin rights and is removed on uninstall — and, like any registry change an
  installer makes, it only takes effect on installs made with the updated setup package; an already-installed
  copy won't gain the Explorer entry until it updates.

  Opening a file this way also collapses the **Load files** panel, same as any other load — except this
  load starts the instant the app launches, often before the panel exists to hear `LogStore`'s
  `DatasetChanged` and collapse itself, which is how a file opened from Explorer used to land on a page with
  the panel still open despite data already being loaded. The first `LoadPanel` to mount each session now
  syncs its collapsed state with the store directly (`SessionState.LoadPanelSyncedOnce`), rather than relying
  solely on an event that can fire before anything is listening.

- **Explorer grid row selection marked on the log volume chart** — opening a row's detail now marks the bar
  it falls into with an orange outline (`LogVolumeChart`'s new `SelectedTime` parameter / `.lv-bar-marked`),
  independent of the drag-selected time window, so a reader can place a row in context on the timeline even
  after the detail dialog closes.

### Removed

- **Folder-path loading from the Load files panel** — the "Log folder" textbox and its Load/Reload button are
  gone from `LoadPanel.razor`; the drop zone (drag/drop or click-to-pick `.log`/`.zip`) is now the only way to
  load from that panel. Once a dataset is loaded, the drop zone's text and tooltip show the loaded path in
  place of the generic "Click to load…" prompt — for a single file dropped onto the desktop window or opened
  via Explorer, `LogStore.LoadFromPathsAsync` now keeps the full path instead of trimming it to just the
  file name.

## [1.1.1] — 2026-09-01

### Added

- **55 regression tests** for the three fixes below, taking `LogAnalyzer.Tests` from 307 to 362: both
  line endings for the release-notes hash block, null through every clearable multi-select on
  `SessionState`, and the chart's CSS percentages under six cultures. Each was run against the unfixed
  code first — the culture tests fail 21 of 41 without the fix — so they are known to catch the fault
  rather than merely to pass.

### Fixed

- **Removing a filter in Explorer froze the whole app.** Clicking a filter dropdown's clear (×) makes Radzen
  write `default(TValue)` back through `@bind-Value` (`DropDownBase<T>.ClearAll`), and for
  `IEnumerable<string>` that is null rather than an empty set. `BuildFilter` enumerated it straight away, so
  clearing a Level, Environment or Company filter threw a `NullReferenceException` on the renderer — and an
  unhandled exception there ends the Blazor circuit, so every later click, redraw and nav-menu item silently
  did nothing. Nothing on screen said so, which is why it read as a freeze rather than as an error. The eight
  affected properties on `SessionState` now coalesce null to an empty set in the setter, so "no filter" has one
  representation for every reader; the same null would have hit Live's `AsCollection` and, for the "Add
  columns…" combo, `Contains` during `BuildRenderTree`.

- **The Log volume bars were drawn at the wrong height on any non-English Windows.** The chart writes its
  geometry into inline CSS, and the percentages went through the *current* culture — so on an Italian (or
  German, or French) locale a segment came out as `height:1,9%`, which is not a length any browser accepts.
  The declaration was dropped, the segment fell back to its `min-height: 1px`, and only the segments whose
  percentage happened to be a whole number were ever drawn to scale. With the sample 16 099-entry dataset the
  busiest 10-minute bucket — 1 590 entries — rendered 3px tall, one pixel per level, while a 343-entry bucket
  next to it rendered 20px because its INFO share worked out to exactly 14%. That is what made the y axis look
  wrong: it read 2K against bars a few pixels high, when the axis was the only part that was right. The same
  formatting positions the gridlines and the tick labels, so the x axis was stacking every label on the left
  edge as well. `Pct` now formats invariantly; the tallest bar measures 102.5px of a 130px plot, or 79.5% of
  the 2 000 the axis claims.

- **The installer hash was never found in a real release's notes.** `GitHubReleaseParser` reads the
  `<hash>  <file name>` block as a fallback for releases published before GitHub returned a per-asset
  `digest`, but its regex ended in `[ \t]*$` under `RegexOptions.Multiline`, where `$` matches before
  the `\n` only. GitHub returns release bodies with CRLF, so the `\r` sat between the file name and
  the anchor and no line ever matched — the fallback silently yielded no hash, leaving a download
  with nothing to verify against. The trailing class now admits `\r`. This passed locally and failed
  only in CI: the test's expected notes are a raw string literal, so its newlines are whatever git
  checked the file out with, and the repository has no `.gitattributes` while `core.autocrlf` is
  `true`. The regression test now spells out both endings rather than inheriting either.

## [1.0.1] — 2026-09-01

### Added

- **Automatic update check against GitHub Releases.** The app asks
  `api.github.com/repos/gianpaoloi/AlyCE_LogAnalyzer/releases/latest` once per run, compares the tag with the
  version the running assembly reports, and — only when the tag is newer — shows an *Update to v1.2.3* line
  above the version footer in the sidebar. Clicking it opens a dialog with the release notes, the download
  size and a **Download and install** button: the release's setup package is downloaded to `%TEMP%`, verified
  against the SHA256 published with the release, then run with `/SILENT` while the app closes so it can be
  replaced. `installer/setup.iss` gained a `/UPDATED=1` switch that restarts the app after a silent install —
  the existing launch step is `skipifsilent`, so without it the app would close to update and never come back.

  Versions are compared by SemVer precedence rather than as strings: `1.10.0` is newer than `1.9.0`, `1.3.0`
  is newer than `1.3.0-rc1`, and the SourceLink commit suffix is ignored so a local build of `1.2.3` does not
  see the released `1.2.3` as an update.

  Only a copy installed by the setup package offers to install. A portable or development build would install
  a *second* app into `%LOCALAPPDATA%` and carry on running the old one, so it is pointed at the download page
  instead — as is the self-hosted web build, which is a published folder someone replaces. A check that fails
  (offline, proxy, rate limit) shows nothing at all: this runs in the background of a log viewer and must not
  produce errors to dismiss. It is also the app's only outbound request, so it can be switched off with
  `LogAnalyzer:Updates:Enabled=false`. New `Services/Updates/` in Core, `Services/WindowsUpdateInstaller.cs`
  in the MAUI host, and 124 tests.

- **The running version is shown at the bottom of the navigation sidebar**, always on screen. It reads
  `AssemblyInformationalVersion` at runtime — which the SDK stamps with the version and, via SourceLink, the
  exact commit — so it reports what is actually running and cannot go stale. Clicking it copies the full
  `1.2.3+<commit>` string, which is what a bug report needs. New `Services/AppVersion.cs`.
- **A portable (redistributable) ZIP is now built and published alongside the installer** on every version
  tag. `create-portable-zip.ps1` wraps the publish output as
  `AlyCE-LogAnalyzer-{version}-win-x64.zip`, containing one top-level folder with `Application/`, a
  `Launch.bat` that resolves its own location, and a `README.txt` carrying the version, a WebView2 note and
  the usage instructions. The release workflow publishes **once** and feeds that same output to both the ZIP
  and Inno Setup, so the two downloads cannot contain different binaries. Both are attached to the release
  with their SHA256, and uploaded as workflow artifacts so they survive a failure in the release step.
- **The release workflow refuses a tag that is not an ancestor of `main`.** A tag trigger fires wherever the
  tag was placed, so a version tag pushed from a feature branch would otherwise publish a release built from
  unmerged code.
- **Unit test suite** (`LogAnalyzer.Tests`, 307 tests) covering the parser, the line reader, the store, the
  tailer, the exporter and the filters — including regression tests for every fix listed below. Runs in CI
  before a release is published. The message-signature scan is held against the regex pipeline it replaced
  over the real sample logs.
- **Cancel button on the load panel.** A folder load on a slow or offline share could not be escaped: the
  store supported cancellation but nothing ever passed a token, so the *Load cancelled.* path was
  unreachable.
- **Auto-scroll toggle on Live watch** — untick *auto-scroll* to freeze the grid on the lines currently shown
  while the tail keeps parsing and buffering behind it, so a row can be read or clicked without moving. Column
  filters, the logger tree and download still work on the frozen set; the status bar gains an *auto-scroll
  off* badge and a *Show N new lines* button to catch up. New `SessionState.LiveAutoScroll`. (`efe0a4d`)
- **File picker on Live watch** — a *Browse…* button opens `FileBrowserDialog`, a filesystem browser
  (drives → folders → files, with size and modified date, folders by name and files newest-first), so the file
  to tail no longer has to be typed. It browses the machine that reads the logs — the server for the web host,
  the desktop for MAUI — which is the same machine `LogWatcher` tails from, so local and UNC paths both work.
  Lists `.log` only until *all files* is ticked. (`1becf5e`)
- **Favorites in the file browser** — *Add to favorites* pins the selected file, or the current folder when
  nothing is selected. Pinned paths show as chips (last segment, full path in the tooltip); click to jump
  there, `×` to unpin. Persisted by `PathHistory` under `alyce.pathHistory.favorites`, capped at 30, so they
  survive a restart. `PathHistory` gained `RemoveAsync` and an optional per-key cap on `AddAsync`.
  (`1becf5e`)
- **Path history** on the two path boxes (log folder, Live watch file): autocompletes that suggest paths
  already used on this machine, most recent first, de-duplicated case-insensitively, capped at 12, and only
  recorded once a path actually worked. Stored in localStorage by the new `Services/PathHistory.cs` so they
  survive an app restart, unlike `SessionState`. (`ba7886b`)
- **Interactive log volume chart** on Explorer — drag a time window on the chart to filter, click a level in
  the legend to toggle it; new `Models/TimeRange.cs` carries the brushed range through `SessionState`.
  (`840bdad`)
- **Log volume chart** (`LogVolumeChart.razor`) — Grafana-style stacked-by-level time series of the currently
  filtered rows, above the Explorer grid. (`58c123e`)
- **Collapsible load panel** with a one-line summary while folded (entries, files, source path, or load
  progress), shared across every page through `SessionState.LoadPanelCollapsed`, plus a `LoadProgress`
  spinner component. (`58c123e`)
- **Collapsible *Watch settings* card** on Live watch, with its own `SessionState.LiveSettingsCollapsed` flag
  and a summary showing the watched file and the active text filter; raw detail also folds on click.
  (`25a57d3`)
- **WebView2 runtime pre-flight** — `Platforms/Windows/WebView2Runtime.cs` probes the registry on startup and
  tells the user where to get the runtime instead of failing with a blank window; the Inno Setup installer
  downloads and installs it silently when missing. (`0419db2`)

### Fixed

- **The Browse… dialog showed two scrollbars once the window was maximised.** The listing was capped at
  `46vh` — measured against the *viewport* — while the dialog itself is a fixed 640px, so on a large screen
  the listing alone was taller than the dialog that contained it and Radzen's `.rz-dialog-content` scrolled
  as well. A fixed pixel cap would only have moved the same fault to short windows, where `.rz-dialog`'s
  `max-height: 100%` shrinks the dialog instead, so the listing is now a flex item that takes exactly the
  space the toolbars leave. Of the three boxes that can scroll in that dialog, only the grid's own
  `.rz-data-grid-data` is ever given anything to scroll — verified in a browser: `scrollHeight` 860 against
  `clientHeight` 302 on the grid body, and `scrolls: false` on every ancestor.

  The first attempt at this over-corrected into *no* scrollbar, which is worth recording because the cause
  is a standing trap: `class="fb-root"` was put on a `RadzenStack`, and Blazor's CSS isolation only stamps
  its scope attribute onto elements written in the `.razor` file, never onto a child component's root
  element. The rule compiled to `.fb-root[b-<scope>]` and matched nothing, so the stack stayed
  content-sized and the overspill was clipped by the `overflow: hidden` with no scrollbar anywhere. It is a
  plain `<div>` wrapper now.

- **Setting a filter on Live watch, or clicking away to Triage or Explorer, froze the whole app.** One lock was
  shared between the tail's ingest handler and `RebuildSnapshot`, which every header filter calls — on the
  renderer. In Blazor Server the renderer is the single thread that serializes every click, every redraw and the
  nav menu for the circuit, so blocking it there stopped everything until the batch in flight finished. And the
  batches are large: `LogWatcher` hands over up to 4 MB × 16 chunks per poll, so one call could loop a quarter
  of a million entries under that lock — of which, with a 1 000-line buffer, all but the last thousand were
  `AddFirst` immediately undone by `RemoveLast`. The buffer is now a fixed ring, the lock covers nothing but
  array writes or a bounded copy, filtering runs on that copy outside the lock, and each batch is cut to the
  newest 1 000 matches *before* anything is pushed. The distinct-value tallies behind the header combos left the
  lock entirely — the tail is their only writer, and the renderer reads published immutable copies.
- **The Live watch text filter appeared to do nothing.** The box had no `@bind-Value:after`, so editing it
  triggered no redraw and left the lines buffered under the previous filter on screen — indistinguishable from a
  hang. It is now applied to the buffered lines as well as to the tail, so narrowing it takes effect
  immediately.
- **The Live watch logger tree could throw or spin.** It enumerated the logger tally while the poll thread was
  still counting into it, which a `Dictionary` does not allow; it now gets a snapshot published by the tail,
  republished only when a logger is new to the session.
- **Leaving Live watch always threw an `ObjectDisposedException` internally.** `Dispose` cancelled the refresh
  loop's token source and disposed it in the next statement, racing the loop's own
  `PeriodicTimer.WaitForNextTickAsync`. The loop now disposes it once it has unwound. Refreshing is also
  skipped entirely while auto-scroll is off, where handing the grid a new `Data` reference every 400 ms made it
  re-filter, re-sort and re-page for no visible change.
- **Quick Start reported a version and build date that were typed by hand and weeks out of date.** The page
  renders `README-HOW-TO.txt`, which stated `Version: 1.0 / Build Date: 2026-07-16` regardless of what was
  actually running — so anyone quoting it in a bug report was quoting a fiction. That block is gone; the real
  version comes from the assembly and is shown in the sidebar.
- **A prerelease tag published as a full release.** The workflow trigger `v*.*.*` is looser than it looks —
  the trailing `*` matches any suffix, so `v1.3.0-rc1` starts a release — while `prerelease:` was hardcoded
  to `false`. A version containing `-` is now published as a GitHub prerelease.
- **Dropping a .log file could crash the Explorer with "collection was modified".** Appending mutated and
  re-sorted the very list a query was walking, from a thread-pool thread on the MAUI drop path. Loads now
  publish an immutable `LogDataset` and swap the reference, so a reader that has taken it can never see it
  change. Appending also merges the two already-sorted sides instead of re-sorting everything loaded so far,
  which made dropping N files cost N sorts of a growing list.
- **Live watch could mix up two files.** Restarting a watch cancelled the previous poll loop but did not wait
  for it, then reset the shared read position and pending-line state underneath it — likely, because one poll
  on a slow share can sit in a blocking read for seconds. `StartAsync` now awaits `StopAsync`. The loop also
  swallowed only `OperationCanceledException`, leaving an unobserved `ObjectDisposedException` on the way out.
- **A rotated log went quiet for good.** Rotation was only detected when the file *shrank*, so the usual
  pattern — rename `all.log` away, create a fresh one — left a new file growing past the old read position and
  nothing was ever read again. The tailer now fingerprints the first 256 bytes of the file it is following.
  Creation time alone is not enough: NTFS file tunneling gives a file recreated within ~15 s of its
  predecessor that predecessor's creation timestamp, which is exactly what rotation does.
- **Catching up on a large file took minutes of waiting.** The 4 MB decode cap ended the poll rather than the
  chunk, so tailing a 1 GB file from the start took one 750 ms tick per 4 MB. Chunks now follow each other
  inside one poll (bounded, so the UI still breathes), and the file is opened once per poll instead of once
  per chunk — a round trip each time on a share.
- **Lines sharing a timestamp were reordered on every load.** `List.Sort` is unstable, and the sample logs are
  full of duplicate timestamps — two lines logged in the same tick came out in an arbitrary order that changed
  from load to load. Files are now merged by time with ties broken on file order, so the same input always
  gives the same result.
- **Timestamps depended on the machine's regional settings.** The fallback was a bare `DateTime.TryParse`,
  which reads the current culture; the same file parsed differently on an it-IT machine than on an en-US one,
  or silently became `DateTime.MinValue`. Now always invariant, and ISO-8601 with an offset is accepted.
- **Live watch could not filter for FATAL.** The level dropdown was a hardcoded ERROR/WARN/INFO/DEBUG array,
  while the rest of the app has always treated FATAL and WARNING as real levels — a FATAL line was displayed
  but unfilterable. The list now grows with the levels actually seen in the tail.
- **A failing store event could take the whole app down** instead of one component. The five `Store.Changed`
  handlers were `async void`, so an exception from dispatching to a renderer that had already gone away (a
  circuit closing as a load finishes) had no synchronization context to surface on. They now go through
  `ObservingComponentBase`.
- **Dropping more than 100 files blanked the page.** `GetMultipleFiles` throws past its cap rather than
  truncating, and nothing caught it.
- **Live watch started on a file that never existed.** The default path appended a hardcoded
  `all_2026-06-30.log` to the configured folder, so the first *Start watching* always failed.
- **The web host showed every visitor the same logs.** `LogStore` and `LogWatcher` were singletons, so one
  dataset and one tail were shared by everyone on the server: whoever loaded a folder showed their logs to all
  other users, *include DEBUG* was global, and either user could stop the other's watch. Both are scoped to a
  circuit now. The desktop app keeps singletons — one user, one window. (This host still has no
  authentication, and both the file browser and the tailer will read any path the machine can reach; it should
  stay on localhost or go behind auth.)
- **A large export could exhaust memory.** CSV was built as a `StringBuilder`, then a string, then a byte
  array — several copies of a set that can be hundreds of megabytes, all live at once, and the browser then
  made one more. Both formats now stream into a self-deleting temp file, and the JSON writer is created once
  instead of once per row. A leading `=`, `+` or `@` in a message is also defused, since log text ends up in a
  spreadsheet.
- **Removed two pieces of dead code that were traps**: `LogFilter.Clone()` copied the levels but silently
  dropped the environment and company filters, and `LogStore.QueryPage` buffered the whole result twice.
- **Live watch froze after watching for a long time.** Four unbounded growths, all in the tail path:
  the page queued a render per poll (and per status change), so the render queue outgrew the renderer — it
  now refreshes at most every 400 ms, only when something changed, and awaits each render;
  `LogWatcher` decoded the whole remainder of the file in one go when catching up, which allocated a
  large-object-heap string — capped at 4 MB per tick, with a `Decoder` kept across polls (which also fixes a
  multi-byte character split across two chunks decoding to garbage);
  `LogParser`'s intern pool retained every distinct `username` / `cid` / `company` for the life of the app,
  since the watcher keeps one parser — capped at 20 000 entries;
  the Environment / Company header combos and the logger tree collected new values for ever, making each
  refresh slower — capped at 500 values and 2 000 loggers, with known values still counting.

### Removed

- **The Dashboard page.** Its two charts moved to Overview, which already carried the other half of the same
  information — the *By level* pie and *Top loggers* breakdowns were on both pages, so the two were mostly a
  split view of one dataset summary. `/dashboard` no longer resolves.

### Changed

- **`README.md` leads with the app rather than with its release machinery.** Six screenshots under
  `docs/screenshots/` and a page-by-page tour come first, then install, then the updater; versioning and
  the release process — which only a maintainer needs — moved below them, and a table of contents was
  added because the file is long enough to need one. No content was dropped: the only rewritten passages
  are the intro, the "which version am I running" paragraph (the sidebar click now opens GitHub rather
  than copying) and two headings that changed level.

  The screenshots are captured from the repository's own `Example-Logs/`, so loading that folder
  reproduces them.

- **Clicking the version in the sidebar now opens the releases page on GitHub.** It used to copy the version
  to the clipboard, which is still available on the glyph beside it — that value (`1.2.3+<commit>`) is what a
  bug report wants and is not something a link can provide, so the two are now separate controls rather than
  one overloaded click. The link goes to the releases *list* rather than to `releases/tag/v<version>`: the
  repository has no version tags yet, and a development build reports the `1.0.0` fallback, so a
  tag-specific URL would 404 for everyone today.

- **The Browse… dialog's title carries the same `folder_open` icon as the button that opens it**, via
  Radzen's `DialogOptions.Icon`.

- **Release notes on the GitHub release page are now taken from `CHANGELOG.md`.** The workflow used to
  publish the same boilerplate — winget line, download table, hashes, system requirements — on every
  release, so the page never said what had actually changed. A new *Build release notes* step pulls the
  section matching the tag out of the changelog, strips the `` markers,
  and puts it above that boilerplate. The result is written to `release-notes.md` and passed as the
  action's `body_path` rather than inlined in the YAML: the changelog is arbitrary Markdown full of
  backticks, pipes and quotes, none of which survives a step output or a YAML scalar unescaped.

  Lookup order is the full tag version, then the `major.minor.patch` core (so `v1.3.0-rc1` picks up the
  `1.3.0` section), then *Unreleased*. Anything other than an exact match logs a GitHub warning, and a
  changelog with nothing usable in it falls back to a link. **None of these fail the release** — by the
  time this step runs the app is built, tested and packaged, and discarding that over a documentation slip
  would mean deleting the tag and starting again. The assembled notes are echoed into the step log, and
  the section is truncated on a line boundary if it would approach the 125,000-character limit on a
  release body.

- **All projects now target .NET 10.** `LogAnalyzer.Core`, `LogAnalyzer` and `LogAnalyzer.Tests` moved from
  `net8.0` to `net10.0`; `LogAnalyzer.Maui` was already there, so the solution is on one framework for the
  first time. .NET 8 support ends in November 2026. Two knock-on cleanups: the pinned
  `Microsoft.Extensions.Configuration.Abstractions` 8.0.0 reference in `LogAnalyzer.Core` turned out to be
  redundant — the Razor SDK already supplies it through the shared framework — and was removed rather than
  bumped; and `LogAnalyzer/create-release-package.ps1`, which had `net8.0` hardcoded in four places, now
  reads the target framework and version out of the csproj so it cannot fall behind again.
- **The load panel folds itself away once a load succeeds**, on every page that shows it, so the results get
  the screen straight after loading. The folded header still reports the entries, files and source path. It
  unfolds again if a load fails or the dataset is cleared, since the error alert and the load controls are both
  inside the folded part. Driven by the store, so a file dropped onto the desktop window — which bypasses the
  panel — collapses it too.
- **Overview now carries the whole dataset summary**: the totals and time span it already had, plus the log
  volume per time bucket stacked by level and the errors & warnings chart from the Dashboard, then the level /
  environment / logger breakdowns. Both timeline charts label their own bucket size, which adapts to the span.
  The bucket grouping moved out of the page into `TimelineView.Downsample` so it could be tested.
- **The volume timeline no longer undercounts.** `TimeBucket` gained an *other* series, so levels outside
  DEBUG/INFO/WARN/ERROR — TRACE, a custom level, or a line with no `level` field at all, which the parser
  stores as `UNKNOWN` — are counted instead of silently dropped. The bars now add up to the entry total, and
  the series only appears when such entries exist.
- **Loads are about twice as fast** (measured: 1 454 ms → 709 ms for 480 000 entries across 12 files,
  159 MB). Files are parsed on all cores with a parser each, lines are read as UTF-8 bytes rather than a
  string each, and each line goes through one `Utf8JsonReader` pass instead of a `JsonDocument` plus nine
  property lookups. Statistics and the filter indexes are computed side by side, and files that cover
  successive periods are concatenated instead of heap-merged.
- **Progress no longer makes every page redo its work.** A load raised one event per file, and each one made
  the Explorer re-filter the whole previous dataset and triage re-cluster it — for a 60-file load, 60 times
  over, when only a counter had changed. `DatasetChanged` and a throttled `ProgressChanged` are now separate.
- **Triage re-clusters about 6× faster** (404 ms → 57 ms on 480 000 entries) because a message's signature is
  computed once and cached on the entry, rather than seven chained `Regex.Replace` calls re-run on every
  checkbox toggle. The normaliser itself is now a single scan instead of seven passes.
- **The Explorer filters through per-facet indexes** on datasets above 50 000 entries, so narrowing by level,
  environment or company no longer scans everything.
- **Live watch rebuilds the grid's rows only when they change.** The source list was rebuilt — under the buffer
  lock — on *every* render, including renders caused by hovering or typing, and each one handed Radzen a new
  reference to re-filter, re-sort and re-page.
- **The dashboard's volume chart is capped at 180 columns.** It plotted one column per hour over the whole
  span, so a month of logs was 720 SVG columns and a year was 8 760.
- Level handling (WARN/WARNING, ERROR/FATAL) is centralised in `LogLevels`, which also removed the
  `ToUpperInvariant()` that the badges and chart colours allocated for every rendered row. Entry lists are
  pre-sized from the file size instead of always reserving room for a million entries.
- Picking a file in the Live watch browser starts the watch immediately, instead of only filling the path box.
- Live watch no longer freezes on a wrong or offline path. Every filesystem probe in the file browser runs off
  the UI thread under a 3 s timeout — `File.Exists` / `Directory.Exists` / `DriveInfo.IsReady` block for ~30 s
  on a dead UNC path, and the probing used to happen during dialog initialisation, so the app appeared hung
  before the dialog even painted. Existence checks and listing now share a single probe. Starting a watch was
  moved off the UI thread for the same reason; the button reads *Opening…* while the path resolves.
  (`1becf5e`)
- A wrong, unreachable or empty path in the file browser falls back to the system drive (`C:\`) with the
  reason shown in a warning, instead of an empty drive list. (`1becf5e`)
- Live watch records a path in the history once the watcher actually opened the file, rather than on a second
  blocking `File.Exists`. (`1becf5e`)
- Repository homepage / support links point at the public GitHub repo. (`64f79a4`)

## [1.0.0] — 2026-07-23

### Added

- **winget packaging and release automation** — an Inno Setup installer (`LogAnalyzer.Maui/installer/setup.iss`),
  winget manifests under `winget/manifests/` for `TeamSystem.AlyCELogAnalyzer`, a GitHub Actions release
  workflow (`.github/workflows/release.yml`) that builds and publishes the installer, and `winget-readme.md`
  documenting the submission. (`e407084`)

## 2026-07-16 — initial development

### Added

- **First working application** — a Blazor UI on Radzen components, in two hosts sharing one codebase: a
  .NET MAUI desktop app (WebView2) and an ASP.NET Core Blazor Server app. (`966fa67`)
  - **Pages**: Overview (totals and breakdown charts), Dashboard (volume per hour, errors/warnings per hour),
    Explorer (searchable paginated grid with per-column combo filters, logger tree, column picker, row
    detail), Triage (clusters similar ERROR/WARN messages into issue groups), Live watch (tails one file on a
    local or UNC path in real time).
  - **Services**: `LogParser` (JSON-lines log entries), `LogStore` (loads a folder or a ZIP, reports
    progress), `LogWatcher` (polling tail that works across network shares and while the writer holds the
    file), `MessageNormalizer` (masks guids/numbers/durations for clustering), `LogExport` (CSV with BOM for
    Excel, or original JSON lines), `SessionState` (filters that persist across navigation).
  - Drag & drop or click-to-pick loading of `.log` and `.zip` files, dark theme, `create-release-package.ps1`
    to produce a self-contained ZIP.
- **Quick start** page, linked from the top bar; the duplicated Blazor error banner was dropped from the
  layout and `index.html`. (`74c45cf`)
- Repository README. (`91b1c1f`, `d5f805f`)

### Changed

- **Shared `LogAnalyzer.Core` project** — pages, shared components, models and services moved out of the two
  host projects into one Razor class library referenced by both, so the MAUI app and the server app can no
  longer drift apart. The server host registers the extra assembly for routing. (`f475cf9`)

### Fixed

- Server host would not run the shared components: added the additional routing assembly, dropped the HTTPS
  redirect and HSTS that broke local use, and registered the native drop-zone JS (`registerNativeDropInput`)
  so click-to-pick and drag & drop work in the browser as well as in the WebView. (`0c7f339`)

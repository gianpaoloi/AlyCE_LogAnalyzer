# Log analysis tools similar to AlyCE Log Analyzer

> **Verification note (2026-12-31):** the AlyCE column describes this branch, including
> deduplication Phase 1 and Phase 2. Claims about other tools were checked on 2026-12-31 against
> the official sources listed at the end; a ❓ means the feature was not found in the official
> feature list checked that day, not that it is proven absent. Versions, licenses and pricing
> change: verify before making decisions.

AlyCE Log Analyzer is a desktop app (Windows with .NET MAUI + Blazor Hybrid; Linux and macOS as a
self-hosted web build) that reads folders or ZIPs of logs, groups errors by message signature,
groups duplicate rows in Explorer and Live, tails files, and receives NLog events over UDP
(`NLogViewer` target).

## Desktop log file viewers

- **LogExpert**: open source for Windows, file tailing, rule-based highlighting, filters, tabs and
  columnizers that split lines into columns. The closest direct comparison for this use case.
- **glogg / klogg**: fast cross-platform viewers for large files, with regular expression search and
  tailing; klogg is the actively developed fork and can open archives (`zip`, `7z`, `tar`).
- **BareTail**: freeware for Windows, tailing and string highlighting, files larger than 2 GB.
  Older, but still common in enterprise settings.
- **LogViewer (Styort)**: standalone Windows viewer that receives Chainsaw / NLogViewer XML over UDP
  or TCP and imports text files and archives. The reference point for the "Network Live Watch"
  feature. Note that "NLog Viewer" also names unrelated UI control libraries, so check which tool
  a comparison means.

### Feature matrix

Legend: ✅ supported · ⚠️ partial or indirect · ❌ not supported · ❓ not verified / not in the
official feature list checked 2026-12-31

| Feature | AlyCE Log Analyzer | LogExpert | glogg | klogg | BareTail | LogViewer (Styort) |
|---|---|---|---|---|---|---|
| Platform | Windows (desktop), Linux/macOS (web) | Windows | Windows, Linux, macOS | Windows, Linux, macOS | Windows | Windows |
| License / cost | ❓ (no LICENSE file in repo root) | Open source | Open source (GPL) | Open source (GPL) | Freeware | Open source (GPLv3) |
| Live tailing of a file | ✅ | ✅ | ✅ | ✅ | ✅ | ⚠️ (file watcher) |
| Receive events over network (NLog UDP/TCP) | ✅ (UDP) | ❓ | ❓ | ❓ | ❓ | ✅ (UDP and TCP) |
| Open a folder of logs | ✅ | ❓ | ❓ | ❓ | ❓ | ❓ |
| Open a ZIP directly | ✅ | ❓ | ❓ | ✅ (zip/7z/tar) | ❓ | ✅ (zip/rar import) |
| Regex search | ✅ | ✅ | ✅ | ✅ | ❌ (highlighting only) | ✅ |
| Highlighting rules | ⚠️ (by level) | ✅ | ✅ | ✅ | ✅ (strings) | ✅ (by level) |
| Multiple files open at once | ✅ | ✅ (tabs) | ✅ (tabs) | ✅ (tabs) | ⚠️ (multiple instances) | ❓ |
| Merge several files into one view | ✅ | ❓ | ❓ | ❓ | ❌ | ❓ |
| Structured columns (level, logger, time, correlation id) | ✅ | ⚠️ (columnizers) | ❌ | ❌ | ❌ | ✅ |
| Filter by level | ✅ | ⚠️ | ⚠️ (via regex) | ⚠️ (via regex) | ⚠️ (highlighting) | ✅ |
| Filter by time range | ✅ (drag on chart) | ❓ | ❓ | ⚠️ (search a file portion) | ❌ | ✅ (time interval) |
| Group errors by message signature | ✅ (Triage) | ❓ | ❓ | ❓ | ❓ | ❓ |
| Group duplicate rows with counts (dedup view) | ✅ (Explorer + Live, similar / exact / any-logger keys, xN badge, first/last seen, sort by count, persisted preference) | ❓ | ❓ | ❓ | ❓ | ❓ |
| Export grouped rows (one row per group with count) | ✅ (Grouped CSV, opt-in) | ❓ | ❓ | ❓ | ❓ | ❓ |
| Volume chart over time | ✅ | ❓ | ❓ | ❓ | ❓ | ❓ |
| Export filtered view (CSV) | ✅ | ❓ | ❓ | ❓ | ❌ (copy to clipboard) | ✅ (export to file) |
| Handling of very large files | ⚠️ (in-memory snapshot with load guardrail and hard cap) | ⚠️ (loads the complete file) | ✅ (reads from disk, 10+ GB) | ✅ (reads from disk, 10+ GB) | ✅ (> 2 GB) | ⚠️ (large in-memory buffer) |
| Command-line / scripting | ✅ (`ala` for anonymization) | ⚠️ (command-line arguments) | ⚠️ (command-line arguments) | ⚠️ (command-line arguments) | ⚠️ (command-line launch) | ⚠️ (command-line import) |

Notes:
- Deduplication in AlyCE is a presentation grouping, not a removal: the snapshot, counts,
  correlation, export of real rows and the load guardrail keep working on the real entries.
  Phase 1 added the Explorer grouping; Phase 2 added Live/Network grouping, Grouped CSV export,
  sort by count and persisted preferences. See `deduplication-phases.md`.
- A ❓ for another tool means only that the official feature list checked on 2026-12-31 does not
  mention the feature; plugins or newer versions may add it.

## Command line

- **lnav**: runs in a terminal, merges multiple files into a single view by timestamp, detects log
  formats, queries them with SQL and offers histogram and timeline views. The strongest competitor
  among non-graphical tools. SQL `GROUP BY` can count duplicates, but that is a query, not a
  grouped reading view.
- **Chainsaw / Hayabusa**: focused on security logs and Windows event logs, using Sigma rules. Better
  suited to threat hunting than application debugging. ❓ Not re-verified on 2026-12-31.

## Centralized platforms

- **Seq**: popular in the .NET ecosystem, structured search, signals and alerts, with clients for
  Serilog, Microsoft.Extensions.Logging and NLog. The most natural comparison for a .NET team.
  Aggregation queries can count repeated events server-side.
- **Elastic Stack (ELK)**, **Graylog**, **Splunk**: search, dashboards and alerts over large volumes, with
  costs and operational complexity to match. ❓ Not re-verified on 2026-12-31.
- **Grafana + Loki**: the closest reference for the Grafana Cloud import flow already present in the app.
  ❓ Not re-verified on 2026-12-31.
- **Azure Monitor / Log Analytics** (KQL), **Datadog**, **Papertrail**, **Sumo Logic**: managed cloud
  services. ❓ Not re-verified on 2026-12-31.
- **Dozzle**: lightweight viewer for Docker container logs. ❓ Not re-verified on 2026-12-31.

## Key differences

- AlyCE runs on the desktop and logs stay on the machine. Centralized platforms require a server or a
  cloud service.
- Grouping by message signature (Triage page) and the duplicate-grouping view in Explorer and Live
  are uncommon among desktop viewers in the direct form the app offers; no equivalent was found in
  the official feature lists checked on 2026-12-31.
- The self-contained binary, with no .NET runtime to install, simplifies distribution compared with tools
  that require installation.
- Very large files remain the weak point against glogg/klogg and BareTail: AlyCE loads an in-memory
  snapshot under a guardrail instead of reading from disk.

## Sources checked 2026-12-31

- LogExpert: <https://github.com/LogExperts/LogExpert>
- klogg: <https://github.com/variar/klogg> and its documentation
  <https://raw.githubusercontent.com/variar/klogg/master/DOCUMENTATION.md>
- BareTail: <https://baremetalsoft.com/baretail-2.05/index.php>
- LogViewer (Styort): <https://sourceforge.net/projects/styort-logviewer/>
- lnav: <https://lnav.org/features>
- Seq: <https://datalust.co/docs/using-serilog>

Anything not covered by these sources, and every ❓ above, remains unverified.

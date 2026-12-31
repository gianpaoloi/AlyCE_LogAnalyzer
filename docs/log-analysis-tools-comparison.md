# Log analysis tools similar to AlyCE Log Analyzer

> **Note:** information about versions, licenses, pricing and features has not been verified against
> current sources and comes from the model's knowledge. Verify before making decisions.

AlyCE Log Analyzer is a desktop app (Windows with .NET MAUI + Blazor Hybrid; Linux and macOS as a
self-hosted web build) that reads folders or ZIPs of logs, groups errors by message signature, tails
files, and receives NLog events over UDP (`NLogViewer` target).

## Desktop log file viewers

- **LogExpert**: open source for Windows, file tailing, rule-based highlighting, filters and multiple
  tabs. The closest direct comparison for this use case.
- **glogg / klogg**: fast cross-platform viewers for large files, with regular expression search and
  tailing.
- **BareTail**: freeware for Windows, tailing and simple highlighting. Older, but still common in
  enterprise settings.
- **NLog Viewer**: standalone Windows viewer that receives events from the `NLogViewer` target. The
  reference point for the "Network Live Watch" feature.

### Feature matrix

Legend: ✅ supported · ⚠️ partial or indirect · ❌ not supported · ❓ not verified

| Feature | AlyCE Log Analyzer | LogExpert | glogg | klogg | BareTail | NLog Viewer |
|---|---|---|---|---|---|---|
| Platform | Windows (desktop), Linux/macOS (web) | Windows | Windows, Linux, macOS | Windows, Linux, macOS | Windows | Windows |
| License / cost | ❓ (project's own) | Open source | Open source (GPL) | Open source (GPL) | Freeware | Open source |
| Live tailing of a file | ✅ | ✅ | ✅ | ✅ | ✅ | ❌ (receives events, no file tail) |
| Receive events over network (NLog UDP/TCP) | ✅ | ❌ | ❌ | ❌ | ❌ | ✅ |
| Open a folder of logs | ✅ | ❌ | ❌ | ❌ | ❌ | ❓ |
| Open a ZIP directly | ✅ | ❌ | ❌ | ❌ | ❌ | ❌ |
| Regex search | ❓ | ✅ | ✅ | ✅ | ⚠️ | ❓ |
| Highlighting rules | ⚠️ (by level) | ✅ | ✅ | ✅ | ✅ | ✅ (by level) |
| Multiple files open at once | ✅ | ✅ (tabs) | ✅ | ✅ | ✅ (tabs) | ❓ |
| Merge several files into one view | ✅ | ❓ | ❌ | ❌ | ❌ | ❌ |
| Structured columns (level, logger, time, correlation id) | ✅ | ⚠️ | ❌ | ❌ | ❌ | ✅ |
| Filter by level | ✅ | ⚠️ | ❌ | ❌ | ⚠️ | ✅ |
| Filter by time range | ✅ (drag on chart) | ❓ | ❌ | ❌ | ❌ | ❓ |
| Group errors by message signature | ✅ (Triage) | ❌ | ❌ | ❌ | ❌ | ❌ |
| Volume chart over time | ✅ | ❌ | ❌ | ❌ | ❌ | ❌ |
| Export filtered view (CSV) | ✅ | ❓ | ❌ | ❌ | ❌ | ❓ |
| Handling of very large files | ❓ | ⚠️ | ✅ | ✅ | ⚠️ | ❓ |
| Command-line / scripting | ✅ (`ala` for anonymization) | ❌ | ❌ | ❌ | ❌ | ❌ |

Notes:
- Entries marked ❓ have not been checked against current documentation; verify before relying on them.
- The matrix describes the tools as known to the model's knowledge; versions and features change.

## Command line

- **lnav**: runs in a terminal on Linux, macOS and Windows (via WSL). Merges multiple files, queries them
  with SQL and offers a timeline view. The strongest competitor among non-graphical tools.
- **Chainsaw / Hayabusa**: focused on security logs and Windows event logs, using Sigma rules. Better
  suited to threat hunting than application debugging.

## Centralized platforms

- **Seq**: popular in the .NET ecosystem, with sinks for NLog and Serilog, structured search and alerts.
  The most natural comparison for a .NET team.
- **Elastic Stack (ELK)**, **Graylog**, **Splunk**: search, dashboards and alerts over large volumes, with
  costs and operational complexity to match.
- **Grafana + Loki**: the closest reference for the Grafana Cloud import flow already present in the app.
- **Azure Monitor / Log Analytics** (KQL), **Datadog**, **Papertrail**, **Sumo Logic**: managed cloud
  services.
- **Dozzle**: lightweight viewer for Docker container logs.

## Key differences

- AlyCE runs on the desktop and logs stay on the machine. Centralized platforms require a server or a
  cloud service.
- Grouping by message signature (Triage page) is uncommon among desktop viewers in the direct form the
  app offers.
- The self-contained binary, with no .NET runtime to install, simplifies distribution compared with tools
  that require installation.

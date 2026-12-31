> **Archived 2026-12-31.** Implemented or superseded; kept as a historical record. See the [documentation index](../README.md).

# Performance and feature analysis — 2026-12-31

Static analysis of `main` after deduplication Phase 2 merged (PR #64), the
comparison matrix in `log-analysis-tools-comparison.md`, repository benchmarks,
and official competitor sources accessed 2026-12-31. No benchmark was rerun;
competitor performance figures are vendor/project claims, not verified here.

## Verdict

AlyCE is a well-engineered in-memory snapshot analyzer for its class: efficient
UTF-8 parsing, a serious load guardrail, parallel queries with facet indexes,
bounded Live buffers, signature triage, duplicate grouping, anonymization and
AI redaction. Its structural ceiling is RAM. It should not compete head-on
with disk-based text viewers on multi-GB files, terminal SQL tools, Windows
plugin ecosystems, or centralized log servers.

## Performance

Repository benchmarks (synthetic corpus, single file): about 110–130 MB/s load
without anonymization, 62–87 MB/s with it; allocated memory about 2.6x file
size, 3.4x with anonymization. The guardrail estimates 512 B/entry in RAM.
Strengths: byte-span line reading, one-pass `Utf8JsonReader`, capped interning,
facet posting lists above 50k entries, parallel cancellable search,
NonBacktracking regex by default, progressive publishing, bounded Live ring.
Honest limits: a single huge file parses on one core; free-text search is a
linear scan; Triage is serial; grouping copies references; grids paginate
rather than virtualize; benchmark hardware context is missing.

Highest-value performance work, in order: parallel parsing inside one file;
conditional Message string deduplication; cached Distinct values; cooperative
cancellation/incremental Live grouping; reproducible benchmarks with hardware,
long messages, regex, grouping and real streaming export. A disk-indexed mode
is a second engine and a product decision, not an optimization.

## Competitive position

No consulted official source declares an equivalent combination of local GUI
analysis, JSON-lines structure, similar-message duplicate grouping, anonymizer,
AI redaction, Grafana import, UDP/live and cross-platform desktop. klogg wins
huge-file regex; lnav wins formats/SQL/merge; LogExpert wins Windows plugins;
Seq/Loki win centralized retention, dashboards and alerts; Dozzle wins Docker
live viewing. AlyCE's space is the log already received — file, UDP stream or
Grafana export — analyzed locally, deduplicated, anonymized and ready to share
or give to an AI without a server.

## Suggested roadmap

0. Solid release: LICENSE, aligned docs, real smoke tests, macOS job, winget.
1. Daily-use quick wins: saved searches/views, bookmarks/annotations, user
   highlighting rules, TCP live input, more archive formats, anonymized HTML
   incident report.
2. Incident differentiation: baseline comparison of new/vanished signatures,
   Live pattern alerts, CID correlation timeline, `ala triage` / `ala query`.
3. Formats and protocols: configurable parsers/auto-detect for JSON lines,
   CLEF and syslog; OTLP/syslog/GELF ingestion.
4. Scale only on real demand: disk-indexed reading for multi-GB files.

Sources: official klogg, lnav, LogExpert, BareTail, Seq, Grafana Loki and
Dozzle documentation/repositories, accessed 2026-12-31; repository benchmarks
under `docs/benchmarks/`.

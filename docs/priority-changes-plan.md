# Priority changes plan

Status: incident phases 7 and 8 merged; Phase 1 (parallel parsing inside one file) implemented on branch `feature/parsing-parallelo`; other phases still plan only. Base: `main` after deduplication
Phase 2 merged (PR #64). Source analysis:
`docs/performance-and-feature-analysis-2026-12.md` on branch
`docs/analisi-prestazioni-features`, plus the comparison matrix
`docs/log-analysis-tools-comparison.md` on `main`.

This plan turns the suggested modifications into phases with design,
dependencies, tests, acceptance criteria and rough estimates. Estimates are
developer-days for one person including tests and documentation in the three
in-app languages (en/it/sq) where UI strings change; they exclude review and
release time. Repository documentation and code comments stay in English;
in-app documentation and UI strings stay en/it/sq. `CHANGELOG.md` gets an
entry only for app or installer changes, in the phase that ships them.

## Recommended order

| Phase | Change | Why now | Estimate |
| --- | --- | --- | --- |
| 0 | LICENSE in root | Blocks adoption, SignPath free signing, winget reputation | 0.5 day, maintainer decision |
| 1 | Parallel parsing inside one file | Largest performance lever, reuses ordered merge | 3–5 days |
| 2 | Saved searches and views | Daily-use win, small surface | 2–3 days |
| 3 | Bookmarks and annotations | Incident workflow | 2–4 days |
| 4 | User highlighting rules | Requested by every log viewer user eventually | 2–3 days |
| 5 | TCP live input | UDP loses packets; many senders speak TCP/syslog | 2–4 days |
| 6 | Archives `.gz` / `.7z` / `.tar` | Logs arrive compressed | 2–4 days |
| 7 | Anonymized HTML incident report | AlyCE differentiator: share safely | 3–5 days |
| 8 | Baseline signature comparison | Incident differentiation on triage/dedup | 3–5 days |
| 9 | CLI `ala triage` / `ala query` | Automation and CI | 3–5 days |

Phases 2–4 are independent of each other and can be reordered by demand.
Phase 7 builds on the anonymizer; Phase 8 builds on triage signatures;
Phase 9 reuses the Core query/triage APIs and is cheapest after Phase 8
stabilizes signature comparison output. Phase 1 is independent but should
land before any benchmark claim is published.

Out of scope for this plan: a disk-indexed engine for multi-GB files. That
is a second product decision, justified only by demonstrated demand, and it
must not be smuggled in as an optimization.

## Phase 0 — LICENSE

Design: maintainer chooses the licence (the comparison matrix currently
marks AlyCE licence as unknown because no root `LICENSE` exists). Add the
file, reference it from README, and check installer/winget metadata for a
licence field. If SignPath Foundation free signing is wanted later, the
licence must be OSI-approved and the repository public with CI builds.

Dependencies: none. This is a maintainer decision, not an implementation
choice; the plan does not pick a licence.

Tests: none. Acceptance: root `LICENSE` present, README links it, comparison
matrix licence cell updated from unknown to the chosen licence.

## Phase 1 — Parallel parsing inside one file

Implemented on `feature/parsing-parallelo`: seekable single source at or above
64 MB (threshold raised from the original 8 MB after the benchmarks below),
8 MB nominal ranges aligned to line boundaries (oversized lines discarded
whole, as sequential), load-wide guardrail budget and cancellation shared by
range workers, completed prefix ranges published in order, small files and
non-seekable ZIP entries sequential. Equivalence tests cover BOM, CRLF/LF,
empty and malformed lines, no trailing newline, equal/out-of-order timestamps,
one enormous line and cancellation. Before/after benchmarks were re-run on 2026-12-31 against the base on the same
host and corpus, original BenchmarkDotNet suite plus an interleaved harness:
see [parallel-parsing-benchmarks-2026-12.md](parallel-parsing-benchmarks-2026-12.md).
Headline: 100–500 MB loads 9–20% faster in the original suite (1–6% in the
drift-controlled harness) on a 1.5-CPU-quota host, files just above the 8 MB
threshold slower (10 MB: +55–139%), anonymizer allocation +21–29% in parallel.
The threshold was therefore raised to 64 MB on 2026-12-31, so files under
64 MB keep the sequential path and only the sizes that gained go parallel;
re-measure on a quiet multi-core machine before publishing a speedup number.

Problem: a single huge file parses on one core. Multi-file loads already
parse in parallel and merge in time order; one file does not benefit.

Design:

- Split the input into byte ranges aligned to line boundaries. For plain
  files, seek to nominal offsets and advance to the next newline; ranges
  must cover the file exactly once, with no line split or duplicated.
- Parse ranges concurrently with the existing one-pass `Utf8JsonReader`
  pipeline, bounded by processor count and by the load guardrail: the
  512 B/entry estimate and the hard entry cap apply to the whole load, not
  per range, and cancellation must stop all range workers.
- Merge range results in file order, then apply the existing stable time
  merge. Entry order for equal timestamps must stay deterministic and equal
  to the sequential result.
- Progressive publishing keeps working: publish completed prefix ranges in
  order, never a later range before an earlier one.
- ZIP entries and anonymized loads follow the same path when the entry is
  seekable or spooled; non-seekable streams keep the sequential parser.
- Fallback: small files stay sequential below a size threshold, so startup
  latency for the common case does not regress.

Dependencies: none. Guardrail accounting is the delicate part and must be
reviewed against the Phase 1–3 security caps (hard entry cap on every load).

Tests: equivalence tests sequential vs parallel on corpora with lines
crossing range boundaries, CRLF, no trailing newline, empty lines, malformed
JSON lines, one enormous line; cancellation mid-load; guardrail refusal
identical to sequential; benchmark before/after on the repository corpus
plus a long-message corpus, with hardware recorded.

Acceptance: identical entries and order vs sequential on all test corpora;
measurable load speedup on a large single file on a multi-core machine;
no regression below the sequential threshold; benchmark doc updated with
hardware context.

Risks: boundary alignment bugs duplicating or dropping lines — mitigated by
equivalence tests; memory spike from range buffers — bounded by guardrail.

## Phase 2 — Saved searches and views

Design: persist named Explorer states — search text, advanced rules, column
filters, visible columns, grouping mode and sort — in the existing SQLite
configuration store, with save, rename, delete and apply. Applying a view
never reloads data. Views are local configuration, exported/imported with
the existing configuration export, and shown in its sensitive-contents diff
only as names and counts, since a saved search can contain sensitive text.

Dependencies: none. Reuses advanced filter model and grouping preferences
already persisted separately for Explorer and Live.

Tests: round-trip serialization, applying a view reproduces the filtered
result, unknown/legacy fields sanitized on load, export/import diff lists
views without leaking search text.

Acceptance: save a view, restart, apply it, same rows and grouping; delete
and rename work; no data reload on apply.

## Phase 3 — Bookmarks and annotations

Design: mark entries with a bookmark and optional note, listed in a
bookmarks panel with jump-to-row. Identity problem: entries have no stable
id across loads. A bookmark therefore stores a fingerprint — timestamp,
level, logger, signature and occurrence index among identical fingerprints —
and re-resolves on load, reporting bookmarks that no longer resolve instead
of silently pointing at a different row. Bookmarks belong to a dataset
fingerprint (source files and load time), not to the application globally,
unless the user exports them with a report (Phase 7).

Dependencies: none, but the fingerprint design should be shared with
Phase 8 occurrence references.

Tests: bookmark survives grouping/sort/filter changes in-session; re-resolve
after reload of the same file; duplicate identical lines resolve by
occurrence index; unresolved bookmark is reported, not misplaced.

Acceptance: bookmark, filter away, jump back to the exact row; reload same
file and bookmarks reattach; different file does not inherit bookmarks.

## Phase 4 — User highlighting rules

Design: user rules of string or regex with a colour, applied to the Message
cell in Explorer and Live, evaluated after filtering on rendered rows only.
Regexes use NonBacktracking with the existing timeout budget; a rule that
times out is declared and suspended, mirroring the Live filter behaviour,
never silently ignored. Rules persist in configuration and are listed in
the export diff by name only. Highlighting must not change row height or
break text selection/copy.

Dependencies: none. Rendering cost bounded by visible rows; virtualization
is not assumed.

Tests: rule matching, colour application, regex timeout suspension,
persistence round-trip, performance sanity on a large filtered result.

Acceptance: create a rule, matching messages highlight in Explorer and
Live, disable/delete removes it, pathological regex is suspended with a
visible notice.

## Phase 5 — TCP live input

Design: a TCP listener beside the UDP NLogViewer listener, same loopback
default, same entry pipeline and bounded ring buffer. Framing: newline-
delimited JSON lines first; length-prefixed or syslog framing only if a
real sender needs it. Backpressure: bounded accept queue and per-connection
read cap; a flooding sender is throttled and drops are counted and shown,
like the UDP drop badge. Bind address changes follow the existing explicit
opt-in pattern; no silent LAN exposure. TLS is out of scope for the first
iteration and must be declared as such in the UI and QUICK-INFO.

Dependencies: Live buffer and drop-counter patterns from the security
phases. Security review required: an unauthenticated local listener is an
input surface, so caps and loopback default are acceptance criteria, not
options.

Tests: connect, send lines, entries appear grouped like UDP; partial line
then disconnect; flood beyond cap drops with counter; non-loopback bind
requires explicit confirmation; shutdown closes listener and connections.

Acceptance: a TCP sender (e.g. `nc` or an NLog TCP target) streams into
Network Live with grouping, counters and drop badge working.

## Phase 6 — Archives `.gz`, `.7z`, `.tar`

Design: extend load inputs beyond ZIP. `.gz` is a single stream; `.tar`
(and `.tar.gz`) is a container like ZIP; `.7z` needs a library decision —
check licence compatibility with the Phase 0 licence and supply-chain
pinning before adding a dependency. All formats go through the same
guardrail-before-spool, entry caps, duplicate-name rejection and
nested-archive rules as ZIP; nested archives are named and refused or
reported exactly as today, never silently copied in clear. Decompression
bombs are bounded by the same total-size and entry caps, judged on
decompressed size.

Dependencies: Phase 0 licence for any new dependency; security caps from
Phase 2 hardening.

Tests: each format loads a known corpus identically to the plain files;
bomb fixture refused by cap; nested archive reported; duplicate entry
names rejected; anonymizer behaviour unchanged and declared.

Acceptance: `.gz`, `.tar.gz` and, if the dependency is approved, `.7z`
logs load with the same guardrail messages as ZIP.

## Phase 7 — Anonymized HTML incident report

Design: export a self-contained HTML file — no external requests, inline
CSS only — containing dataset summary, triage signatures with counts,
grouped duplicates, bookmarks/annotations if present, and selected rows,
all passed through the anonymizer/redactor before rendering. The report
must state what was masked, whether anonymization was incomplete (timeout
or nested content), and that it was generated locally. HTML escaping is
mandatory everywhere; the Markdown XSS lesson applies: no raw HTML from log
content, no event attributes, CSP meta `default-src 'none'` where
compatible with inline styles.

Dependencies: anonymizer and redactor as they stand; bookmarks (Phase 3)
enrich but are not required.

Tests: report opens offline with no network requests; log content with
HTML/script payloads renders inert; masked values absent from the file
bytes; incomplete anonymization is declared in the report header.

Acceptance: generate a report from a real incident log, share it, recipient
opens it offline and sees triage, groups and masked rows only.

## Phase 8 — Baseline signature comparison

Design: load a baseline dataset and a current dataset, compare triage
signature sets: new signatures, vanished signatures, and count deltas for
shared ones, per level and logger. Comparison runs on signatures, not raw
rows, reusing `MessageNormalizer.Signature` and deduplication grouping.
The UI shows the three lists with first/last seen and sample rows from the
current dataset; samples follow the same masking rules as triage.
Memory: two snapshots coexist, so the guardrail estimate applies to the
sum and the second load can be refused with a clear message.

Dependencies: triage and grouping as they stand; fingerprint thinking from
Phase 3 helps occurrence references but is not blocking.

Tests: identical datasets show no new/vanished; crafted baseline/current
pairs classify correctly; count deltas exact; guardrail refusal when the
pair exceeds the cap.

Acceptance: load yesterday and today, see new error signatures first, with
counts and samples, without exporting anything.

## Phase 9 — CLI `ala triage` / `ala query`

Design: extend the existing `ala` CLI beside `ala anonymize`.
`ala triage <file>` prints signature counts (text and `--json`);
`ala query <file> "<search>"` prints matching rows or counts, reusing the
Explorer search grammar and advanced rules where they map cleanly. Exit
codes are contractual: 0 success, 1 findings threshold exceeded if a
`--fail-on` option is given, 2 usage/input error. Output is streamable and
bounded; loading respects the same guardrail caps with explicit errors.
No network, no telemetry, same privacy defaults as the app.

Dependencies: Core triage/query APIs; Phase 8 output shape should be
reused for a future `ala compare`, not designed twice.

Tests: golden output on fixture logs, exit codes, JSON schema stability,
guardrail refusal message, search grammar parity cases.

Acceptance: `ala triage app.log --json` in a script or CI step returns
stable machine-readable counts; `ala query` finds the same rows as Explorer
for the shared grammar subset, with differences documented.

## Cross-cutting rules for every phase

- Security caps are not regressed: every new input path inherits guardrail,
  size, rate and timeout limits, with explicit errors instead of silent
  truncation.
- Privacy defaults hold: nothing leaves the machine unless the user asks;
  exports declare masking completeness.
- UI strings and QUICK-INFO update in en/it/sq in the same phase;
  repository docs and comments in English.
- Changelog entry only for the app/installer part of a phase, under the
  existing Unreleased heading of its type.
- Each phase lands on its own branch with tests reported against `main`;
  visual UI changes are verified in the rendered layout, not only markup.
- Benchmarks record hardware; competitor claims stay labelled as claims.

## Decisions for the maintainer

1. Licence choice (Phase 0) — blocks SignPath and the matrix licence cell.
2. `.7z` dependency approval (Phase 6) — licence and supply-chain review.
3. TCP framing beyond newline JSON, and whether TLS is ever in scope
   (Phase 5).
4. Whether bookmarks may export inside the HTML report by default or only
   on explicit opt-in (Phases 3 and 7).

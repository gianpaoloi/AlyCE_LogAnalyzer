> **Archived 2026-12-31.** Implemented or superseded; kept as a historical record. See the [documentation index](../README.md).

# Deduplication phases

Status overview for duplicate grouping in AlyCE Log Analyzer. This file is
the map; each phase keeps its own plan or implementation record. Phase 1 is
specified in [deduplication-phase-1-plan.md](deduplication-phase-1-plan.md).

## Principle

Deduplication here is presentation, not deletion. Grouping collapses
repeated rows in a view, with counts and expandable occurrences, while the
loaded snapshot keeps every real entry. Overview and Triage counts,
correlation, export and the load guardrail always work on the real entries,
so frequency, time distribution and per-entry actions are never lost.

Load-time removal is out of scope in every phase below: silently dropping
entries at load would destroy frequency and correlation, break guardrail
accounting (estimate and hard cap would need recalibrating on the
post-dedup set while the pre-dedup peak still has to be held), and make
export and statistics unfaithful to the source. The one case where exact
duplicates are real — the same file loaded twice, overlapping merged
files — is better served by warning the user than by silent removal.

## Phase 1 — Explorer grouping by signature (implemented)

Status: implemented on `feature/deduplicazione-fase-1`; manual Windows UI
check pending. Plan and acceptance criteria:
[deduplication-phase-1-plan.md](deduplication-phase-1-plan.md).

- Explorer toggle "Group duplicates" in the Search and options section,
  off by default, session state only.
- Groups the already-filtered result by `Level|Logger|Signature`, reusing
  the cached per-entry signature (GUIDs, dates, durations, long hex,
  numbers and quoted values masked). Declared caveat: messages differing
  only in masked values form one group; the key is not exact equality.
- Group row shows representative fields, count badge `xN`, first/last
  seen; expanding lists occurrences (first 100 rendered, the rest
  counted), and selecting an occurrence opens detail/correlation on that
  real entry.
- Honest totals while grouping is on: "N rows, M groups". Toggling off
  restores the exact pre-toggle list.
- Core `DuplicateGrouper` is a pure function of the filtered list; no
  snapshot, guardrail, export, Triage or Live change.
- Strings and QUICK-INFO in en/it/sq; changelog entry under Unreleased.

## Phase 2 — Key choice, Live grouping, per-group export (implemented)

Implemented on `feature/deduplicazione-phase-2`; see the implementation
record at the end of this file. The candidate list below is kept as the
original scope.

- **Exact-normalized key choice**: let the user pick the grouping key —
  signature (Phase 1) or exact-normalized (same level/logger/message,
  ignoring timestamp, thread, cid, username). The exact key is the escape
  hatch when signature false-merges matter (e.g. "timeout after 30 ms" vs
  "timeout after 30000 ms" must stay apart). Needs a lazy cached message
  hash or a composite key with a custom comparer, plus UI wording that
  declares what each key merges.
- **Live grouping**: collapse repeats at render time in Live Watch and
  Network Live Watch with an in-place `xN` badge. The ring buffer and the
  logger/environment/company counters stay true; only rendering
  collapses. Must respect the existing Live filter suspension behaviour
  (declared, entries pass unfiltered) so grouping never hides that state.
- **Per-group export**: explicit opt-in export of one row per group with
  its count (and first/last seen), beside the default export of real
  rows. The exported file must declare itself grouped, so nobody mistakes
  it for the full log.
- **Smaller candidates**: sort groups by count, persist the toggle (and
  key choice) as a preference, cap grouping to a declared maximum result
  size with a UI note if profiling ever shows pressure.

## Phase 3 — Only if evidence demands it (speculative)

Nothing here is planned; listed so the boundary is explicit.

- **Duplicate-source warning**: detect the same file, or heavily
  overlapping files, loaded twice and warn instead of deduplicating.
  Exact-duplicate detection belongs here, as a load-time diagnostic with
  counts, never as silent removal.
- **Triage/Explorer unification**: one grouping surface if maintaining
  two (Triage `Level|Signature`, Explorer `Level|Logger|Signature`)
  proves confusing in practice.
- **Anonymizer**: stays out. It rewrites the source file; deduplicating
  there would change the produced file's semantics, so it would need its
  own explicit option and its own analysis, not a phase of this work.

## Transition criteria

- Phase 1 → Phase 2: Phase 1 merged and used on real logs; at least one
  concrete case where the signature key merged rows the user needed apart
  (justifies the exact key), or repeated-line noise in Live that grouping
  would visibly fix, or a real request to share a grouped export. No
  case, no phase: Phase 1 alone may be enough.
- Within Phase 2, ship the item the evidence names first; the others stay
  candidates.
- Phase 2 → Phase 3: only a demonstrated problem the earlier phases
  cannot express (double-loaded sources, grouping-surface confusion).
  Speculation does not open Phase 3.

## Out of scope, all phases

- Load-time or otherwise silent removal of entries.
- Changing Overview/Triage counts, correlation or default export to
  grouped numbers.
- Deduplication inside the anonymizer or the CLI, unless separately
  analysed and commissioned as its own feature.

## Status update (2026-12-31, maintainer addons)

The Explorer control is now a **dropdown** in Search and options with three
modes — Similar messages (`Level|Logger|Signature`), Exact message
(`Level|Logger|exact first line`), Similar any logger (`Level|Signature`) —
plus Off. The exact key and the any-logger key therefore landed early, ahead
of the Phase 2 gate; remaining Phase 2 candidates are Live render-time
grouping, per-group export, sort by count and a persisted preference.
Grouping runs off the UI thread with a spinner, occurrences are paged
(100 per page, every occurrence reachable), and the group of the last opened
row stays marked selected.

## Phase 2 — implementation record

Status: implemented; manual Windows UI check pending.

- **Exact key choice**: shipped with the dropdown (see the update above).
- **Live grouping**: the shared Live grid (File and Network Live Watch) groups the rows it
  shows, with an `xN` badge and first/last seen. The buffer, its counters and the header
  filters still see every line. Regrouping happens only when the page hands over a new
  snapshot, and runs off the UI thread with superseded passes discarded, as in the
  Explorer; a failed pass stops the spinner and declares the error. Not done: expanding a group to list its occurrences on the Live pages; the
  row opens the group's first occurrence.
- **Per-group export**: *Grouped CSV* in the Explorer download menu, enabled only while
  grouping is on. One row per group with `grouping`, `rows_in_group`, `first_seen`,
  `last_seen`, level, logger, environment, company and the first message line. The file
  name carries `grouped`, and every row names the key. Not done: a grouped export for the
  Live pages.
- **Sort by count**: a second dropdown, "First seen" or "Most frequent", shown while grouping
  is on. Applies to the Explorer and the Live pages.
- **Persisted preference**: the mode and sort of the Explorer and of the Live pages are kept
  in the app preferences, and restored on the next visit. Unknown stored values fall back to
  the defaults.
- **Not done**: a cap on grouped result size. It stays a candidate until profiling shows the
  need.

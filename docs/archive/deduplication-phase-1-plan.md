> **Archived 2026-12-31.** Implemented or superseded; kept as a historical record. See the [documentation index](../README.md).

# Deduplication Phase 1 — Explorer duplicate grouping plan

Status: Phase 1 implemented on `feature/deduplicazione-fase-1` (Core grouper,
Explorer toggle, strings, QUICK-INFO, changelog). Manual Windows UI check pending.

## Problem

Repeated identical or near-identical log lines (typically INFO/DEBUG
heartbeats, retries, polling) flood the Explorer and hide the lines that
matter. The existing signature triage groups `Level|Signature` with counts,
first/last seen, environments, loggers and a sample, but it lives only on
the Triage page, covers only the requested levels (normally WARN/ERROR),
filters only by environment, and does not interact with Explorer search.
The noise is in Explorer; the grouping is not.

## Goal and non-goals

Goal (Phase 1): an Explorer toggle, "Group duplicates", that collapses the
already-filtered result into groups keyed by `Level|Logger|Signature`,
showing count, first/last seen and expandable occurrences, with honest
totals ("1,240 rows, 87 groups").

Non-goals, explicitly out of scope for Phase 1:

- No load-time removal of entries. The snapshot, guardrail estimate and
  hard entry cap, Overview/Triage counts, correlation and export keep
  working on the real entries. Grouping is presentation only.
- No Live grouping (Phase 2 candidate: render-time `xN` badge).
- No key choice UI (Phase 2 candidate: exact-normalized vs signature).
- No per-group export (Phase 2 candidate; export keeps writing real rows).
- No anonymizer change: it works on the source file, where deduplication
  would change the produced file's semantics.

## Why this key

`LogEntry.Signature` already exists and is cached per entry:
`MessageNormalizer.Signature` masks GUIDs, dates, durations, long hex,
numbers and quoted values in the human part of the message (stack trace
excluded, truncated at 400 characters). Reusing it means:

- no new normalization to design, test or explain;
- grouping cost is one dictionary pass over the filtered result;
- behaviour matches what Triage already taught the user.

Adding `Logger` to the triage key (`Level|Logger|Signature` instead of
`Level|Signature`) avoids merging the same message text emitted by
different components, which in Explorer reads as a false duplicate.

Declared caveat, to surface in the UI tooltip/help: signature grouping
merges messages that differ only in masked values (numbers, ids, quoted
strings). "Timeout after 30 ms" and "timeout after 30000 ms" are one
group. That is the point for noise reduction, but the user must know the
key is not exact equality. Phase 2 can offer the exact-normalized key.

## Core design

New grouping logic in `LogAnalyzer.Core`, pure and testable, no UI types:

```csharp
public sealed record LogEntryGroup(
    LogEntry Representative,          // first occurrence in result order
    int Count,
    DateTime FirstSeen,
    DateTime LastSeen,
    IReadOnlyList<LogEntry> Occurrences);

public static class DuplicateGrouper
{
    public static IReadOnlyList<LogEntryGroup> Group(
        IReadOnlyList<LogEntry> filtered);
}
```

Rules:

- Input is the filtered Explorer result, in display order. Groups appear
  in first-occurrence order; occurrences keep result order. No sorting by
  count in Phase 1 (the timeline stays readable; count sort is a Phase 2
  option if real use asks for it).
- Key is a value tuple `(Level, Logger, Signature)` with ordinal string
  comparison; no string concatenation, no extra allocation per entry
  beyond the dictionary entry. `Signature` is already cached.
- `Representative` is the first occurrence; the group row renders its
  fields. `FirstSeen`/`LastSeen` are min/max `Time` over occurrences
  (result order is time order in practice, but do not rely on it).
- Singletons are groups with `Count == 1`, rendered as normal rows, so
  toggling never changes row identity for unique lines.
- Empty input returns an empty list. Null fields (logger, signature) are
  normalized to empty string in the key, never throw.
- No mutation of entries or snapshot; the grouper is a pure function of
  the filtered list, safe to rerun on every filter change.

Performance: O(n) over the filtered result with a dictionary; negligible
next to the search that produced the result. Apply after filters, never
to the whole snapshot unfiltered — same discipline Triage already uses.
No guardrail interaction: nothing is loaded, estimated or capped here.

Memory: groups reference existing entries; occurrence lists add one
reference per filtered row. Acceptable for a filtered result; if a future
profile shows pressure on huge unfiltered results, cap grouping to a
declared maximum result size with a UI note instead of failing silently.

## Explorer UI

- Toggle "Group duplicates" in the Explorer toolbar, off by default,
  session state only in Phase 1 (no persisted preference until real use
  shows it should stick).
- When on, the grid renders group rows: representative fields, count
  badge (`xN`, hidden for singletons), first/last seen when `Count > 1`.
- Expanding a group lists its occurrences inline (or in the existing
  detail pane, whichever matches current Explorer patterns — decide at
  implementation time by reading the page, not by inventing a new one).
  Each occurrence remains selectable so correlation, copy and detail
  actions work on a real entry, not on the representative by accident.
- Totals line shows both numbers whenever grouping is on:
  "1,240 rows, 87 groups". When off, unchanged.
- Changing search/filters recomputes groups from the new filtered result;
  expansion state resets. Toggling off restores the exact previous list.
- Selection: if the selected entry is inside a collapsed group, keep the
  group row selected and say so, rather than silently moving selection
  to the representative.
- Virtualization: group rows plus expanded occurrences must respect the
  grid's existing virtualization; do not materialize all occurrence rows
  in the DOM. Verify with a large synthetic result before calling it done.

## Localization

New UI strings in en/it/sq, following existing key conventions, at least:

- toggle label ("Group duplicates" / "Raggruppa duplicati" / sq equivalent);
- count badge format and totals line ("{rows} rows, {groups} groups");
- first/last seen labels if not already present;
- tooltip/help sentence declaring the signature key caveat above.

QUICK-INFO (en/it/sq) gains a short Explorer paragraph describing the
toggle, the key and the caveat, in the same change as the UI.

## Tests

Core unit tests for `DuplicateGrouper`, same style as existing suite:

- identical signature, same level/logger: one group, correct count,
  first/last, occurrence order;
- same signature, different logger or level: separate groups;
- masked-value variants (numbers, GUIDs, quoted strings) group together;
- singletons preserved, first-occurrence group order preserved;
- empty input, null logger/message entries, entries without signature;
- large synthetic input (e.g. 200k rows, few signatures) completes
  quickly and counts sum to the input size.

Report test counts against `main` with the same runner method, classify
pre-existing/environmental failures, and name what could not be verified
in this environment (interactive Blazor rendering, virtualization feel,
MAUI WebView) for a manual check on Windows.

## Acceptance criteria

1. Toggle on: filtered result collapses by `Level|Logger|Signature`,
   counts and first/last are correct, totals show rows and groups.
2. Expanding a group shows every occurrence; correlation/detail actions
   act on the chosen occurrence.
3. Toggle off: list is byte-for-byte the pre-toggle result.
4. Snapshot, Overview, Triage, export and Live are unchanged with the
   toggle on or off.
5. Strings present in en/it/sq; QUICK-INFO updated in the three languages.
6. Changelog entry under Unreleased (app feature) in the implementation
   branch; this plan branch carries no changelog entry.

## Risks

- Perceived data loss: mitigated by honest totals, expansion, and the
  declared signature caveat. Never hide the row count.
- False merges across masked values: inherent to the signature key,
  declared; exact key is the Phase 2 escape hatch.
- Grid performance with expansion on huge results: virtualization check
  is an acceptance item, not an afterthought.
- Scope creep into Live/export/key choice: each is Phase 2, gated on
  real use of Phase 1.

## Estimate and sequencing

Contained: one Core grouping type with tests, Explorer toggle/rendering,
three-language strings, QUICK-INFO paragraph, changelog entry. Roughly a
day of implementation plus manual UI verification on Windows. Sequence:
Core grouper + tests first (visible branch), then UI, then strings/docs.

Phase 2 candidates, only if Phase 1 use justifies them: exact-normalized
key choice, Live `xN` render grouping, per-group export with count,
count sorting, persisted toggle preference.

## Status update (2026-12-31, maintainer addons)

Implemented beyond this plan: the toggle became a dropdown with Similar /
Exact message / Similar any logger modes (`DuplicateKey` in Core), grouping
runs asynchronously with a spinner and superseded-pass protection,
occurrences are paged instead of capped, first/last seen render inline, and
the selected row's group is marked. See `deduplication-phases.md`.

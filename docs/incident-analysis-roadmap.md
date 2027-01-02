# Incident analysis — deferred roadmap

Status: **removed from the application for now, deferred to a later phase.** Nothing here is scheduled.
Origin: phases 7 and 8 of [priority-changes-plan.md](priority-changes-plan.md), which were implemented and merged
and then taken out of the app by decision of the maintainer.

## What was removed

In the Triage page, the **Incident analysis** card with these controls:

- **SET BASELINE** / **CLEAR BASELINE**: keep a signature-level snapshot of the loaded dataset.
- **HTML REPORT**: download a self-contained, anonymized HTML incident report.
- The **new signatures** and **vanished signatures** lists, with the changed-volume count.

Code and resources removed:

| Item | Was |
| --- | --- |
| `LogAnalyzer.Core/Services/BaselineComparison.cs` | Baseline capture and comparison (`SignatureStat`, `BaselineSnapshot`, `SignatureDelta`) |
| `LogAnalyzer.Core/Services/IncidentReport.cs` | Anonymized HTML report builder |
| `LogAnalyzer.Tests/IncidentAnalysisTests.cs` | Tests of comparison and report |
| `SessionState.IncidentBaseline` | Baseline held for the session |
| `Triage.razor` card and code-behind | UI and handlers |
| `triage.json` keys `incident.*` | Labels in en, it, sq |
| `README.md`, `QUICK-INFO*.md`, `PRIVACY.md`, `CHANGELOG.md` | User-facing mentions |

**Restoring the code.** The last commit that contains the full feature is `483b0c23749b`. To recover a file:

```
git show 483b0c23749b:LogAnalyzer.Core/Services/IncidentReport.cs
```

Restoring the feature means reverting the removal commit or cherry-picking the files above, then re-adding
the card and the `incident.*` keys.

**Not removed.** The Explorer AI window called **Incident** (*Summarise this window*, `WindowMode.Incident`)
is a different feature: it sends a digest of the selected time window to the AI provider, after a preview.
It stays in the app. Whether it belongs to this roadmap is an open question (see below).

## How it worked (for reference)

- **Baseline.** Only aggregates per signature are kept: level, logger, masked signature, count, first and last
  seen, one sample message. The entries are not retained, so there is no second full copy in memory.
- **Comparison key.** `Level|Logger|Signature`. The signature masks numbers, ids, GUIDs and quoted values, so the
  same error with different ids is not reported as new. A change of logger or level shows as vanished plus new.
- **Report.** One HTML file, inline CSS, no external requests, CSP `default-src 'none'`. Every log string goes
  through the AI redactor and HTML escaping. The header states how many values were masked and whether
  anonymization was incomplete.

## Known limits of the removed version

- The baseline lives in the session. It is lost on restart and is not shared between datasets.
- The two datasets are never loaded at the same time; the comparison uses the aggregate captured earlier.
- Redaction is best-effort, not a guarantee. The report says so, but a recipient must still review it.
- Bookmarks are not part of the report.
- Only the Triage page offers the feature; the CLI has no equivalent.

## Roadmap (proposed, to be prioritised)

Phases are proposals. Each one starts only when the maintainer reopens the feature.

1. **I-1 Engine restore.** Bring back the comparison engine and its tests from `483b0c23749b`, with no UI.
   Check that it still uses the current signature code (`MessageNormalizer`, `DuplicateGrouper`) and that the
   tests still pass.
2. **I-2 Triage card.** Re-add the card, with the localised labels in all three languages. Decide first whether
   the baseline should survive a restart (stored in the app database) or stay per session.
3. **I-3 Memory guardrail.** Define how the baseline and the current dataset count together against the load
   cap, and what message a refused second load shows.
4. **I-4 Anonymized HTML report.** Security review before release: redaction coverage on real incident logs,
   CSP and escaping, and the header wording about incomplete anonymization.
5. **I-5 Bookmarks in the report.** Depends on bookmarks (Phase 3 of the priority plan). Needs the maintainer's
   decision on whether bookmarks are exported by default or only on explicit opt-in.
6. **I-6 CLI.** Expose the comparison through the planned `ala` commands (Phase 9 of the priority plan).

## Open questions

- Should the feature come back as a Triage card, a page of its own, or a CLI command only?
- Does the Explorer AI *Incident* window stay separate, or is it merged into this feature under one name?
- Should the baseline persist across restarts, and where?
- Is the best-effort redaction acceptable for reports that leave the team, or does sharing need a stricter mode?

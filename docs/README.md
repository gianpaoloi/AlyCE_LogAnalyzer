# Documentation index

Reviewed 2026-12-31 against `main` at `76d8f47`. Active documents stay in
`docs/`; implemented plans, completed audits and superseded analyses move to
[`archive/`](archive/) with an archive banner, so the top level only holds
documents that still guide current work. Nothing was deleted: archived files
keep their content and history as historical records.

## Active documents

| Document | Status | Purpose |
| --- | --- | --- |
| [priority-changes-plan.md](priority-changes-plan.md) | Active plan | Phased priority work; saved views (Phase 2) merged, parallel parsing on its own branch, remaining phases plan only. Incident phases 7–8 moved out of the app |
| [incident-analysis-roadmap.md](incident-analysis-roadmap.md) | Deferred roadmap | Incident analysis (baseline comparison and HTML report), removed from the app for now; future phases and the commit to restore from |
| [piano-multipiattaforma.md](piano-multipiattaforma.md) | Active plan | Phase A merged; later desktop-shell phases not commissioned |
| [esecuzione-linux-macos.md](esecuzione-linux-macos.md) | User guide | Running on Linux/macOS, limitations, release checklist |
| [benchmarks.md](benchmarks.md) | Living | Load/memory benchmarks by file size |
| [anonymizer-benchmarks.md](anonymizer-benchmarks.md) | Living | Anonymizer cost while loading |
| [parallel-parsing-benchmarks-2026-12.md](parallel-parsing-benchmarks-2026-12.md) | Dated record | Parallel parsing before/after benchmarks and execution environment |
| [benchmarks/](benchmarks/) | Generated | Benchmark result tables and charts |
| [log-analysis-tools-comparison.md](log-analysis-tools-comparison.md) | Living | Comparison matrix against other tools, sources dated |
| [cli-design.md](cli-design.md) | Reference | `ala` CLI design notes for adding commands |
| [cli-roadmap.md](cli-roadmap.md) | Analysis | Feasibility of UI-equivalent CLI features; triage/query still future |
| [code-signing.md](code-signing.md) | Decision record | Signing purchase postponed 2026-12-30; where to buy and manage secrets |
| [../PRIVACY.md](../PRIVACY.md) | Living | Privacy policy: local persistence, credential store, network features; winget `PrivacyUrl` target |
| [grafana-analysis-template.md](grafana-analysis-template.md) | Template | Analyzing a Grafana log export |
| [release-notes-linux-macos.md](release-notes-linux-macos.md) | Template | Inserted into GitHub Release notes by the release workflow; path is load-bearing, do not move |
| [assets/](assets/) | Assets | Logo/icon source assets |
| [screenshots/](screenshots/) | Assets | README screenshots |

## Archived 2026-12-31

| Document | Date | Reason |
| --- | --- | --- |
| [archive/audit-sicurezza-2026-12.md](archive/audit-sicurezza-2026-12.md) | 2026-12-30 | Security audit completed; all three fix phases merged |
| [archive/piano-sicurezza-fase-1.md](archive/piano-sicurezza-fase-1.md) | 2026-12-30 | Phase 1 implemented and merged |
| [archive/piano-sicurezza-fase-2.md](archive/piano-sicurezza-fase-2.md) | 2026-12-30 | Phase 2 implemented and merged |
| [archive/security-phase-3-plan.md](archive/security-phase-3-plan.md) | 2026-12-30 | Phase 3 implemented and merged; signing follow-up lives in [code-signing.md](code-signing.md) |
| [archive/piano-guardrail-ricerca.md](archive/piano-guardrail-ricerca.md) | 2026-12 | Guardrail/search phases implemented; remaining A3/B3 only on real-use evidence |
| [archive/deduplication-phase-1-plan.md](archive/deduplication-phase-1-plan.md) | 2026-12-31 | Phase 1 implemented and merged |
| [archive/deduplication-phases.md](archive/deduplication-phases.md) | 2026-12-31 | Phases 1–2 implemented and merged; Phase 3 speculative only |
| [archive/docs-alignment-audit-2026-12.md](archive/docs-alignment-audit-2026-12.md) | 2026-12-30 | Point-in-time audit snapshot; fixes tracked in the documents themselves |
| [archive/maui-local-build-plan.md](archive/maui-local-build-plan.md) | 2026-12-30 | No-admin local build implemented; instructions live in the README |
| [archive/release-scripts-fix-plan.md](archive/release-scripts-fix-plan.md) | 2026-12-30 | Release-script fixes implemented and merged |
| [archive/performance-and-feature-analysis-2026-12.md](archive/performance-and-feature-analysis-2026-12.md) | 2026-12-31 | Analysis snapshot superseded by [priority-changes-plan.md](priority-changes-plan.md) |

## Convention

When a plan is fully implemented or an audit's findings are all addressed,
move the document to `archive/` in the same change that closes the work, add
the archive banner, update inbound links, and add a row to the table above.

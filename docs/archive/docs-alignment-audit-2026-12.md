> **Archived 2026-12-31.** Implemented or superseded; kept as a historical record. See the [documentation index](../README.md).

# Documentation alignment audit — 2026-12-30

Static audit of `main@57dc3cc` (README, QUICK-INFO en/it/sq, `docs/`,
`winget-readme.md`, `LogAnalyzer.Maui/README.md`, in-app help) against the code
after security Phases 1–3, multiplatform Phase A, the `ala` CLI, Live advanced
filters, branding and the release-script fixes. Open branches (logo,
changelog consolidation, Dependabot) are not included. No build or runtime
check was run; statements were verified by reading code, scripts, workflows
and manifests at that ref.

Verdict: the documentation is **not aligned**. The structure of the three
QUICK-INFO files is identical (47 headings each) and much is correct, but
several statements mislead users about installation, privacy and security,
and whole current features are undocumented. This branch fixes the small,
safe, high-severity items in QUICK-INFO (all three languages); the rest is
the plan below.

## Fixed on this branch (QUICK-INFO en/it/sq)

- "No authentication, by design" on the Linux/macOS web host replaced with the
  per-launch token + cookie description (Phase 1).
- `ala anonymize`: nested ZIPs and timeout-incomplete anonymization now
  declared, exit code 1 redefined (privacy-critical).
- `includeScopeProperties` defaults to off (en/sq had a pasted AI-review
  sentence and the wrong default; it was correct).
- Advanced-rule regex timeout 250 ms → 100 ms (250 ms is the anonymizer's).
- Target platform line now lists Windows/Linux/macOS.

## High severity — fix before the next tag

1. **README presents Unreleased work as released** (`README.md:3-11,170-172,
   205-207,225-255,282-291,303-317`): Linux/macOS archives, `ala` in every
   download, attestations, launcher token, Live advanced filters. Latest
   release is 1.2.10 (Windows Setup + ZIP only); `gh attestation verify`
   fails today. Add an "in the next release" banner until tagging.
2. **tar.gz extraction instructions are wrong**: `build-web-archives.ps1`
   packs the publish folder at the archive root (no top folder), while
   README, `docs/release-notes-linux-macos.md` and
   `docs/esecuzione-linux-macos.md` speak of an "extracted folder" to
   replace/delete. Either add a root folder to the archive or document
   `mkdir … && tar -xzf … -C …`. Decide before the first archive release.
3. **"No authentication" survives elsewhere**: release-notes template
   (`docs/release-notes-linux-macos.md:50-55`, shipped in every release) and
   the Italian guide's table (`docs/esecuzione-linux-macos.md:227`).
4. **Winget state is contradictory**: `winget-readme.md:20-27` says the first
   submission is still to do; PR microsoft/winget-pkgs#514167 is open and
   awaiting merge. State it once, at the top of both files; do not resubmit.
   Related: `/WINGET=1` is in the repo manifests but not in the submitted
   1.2.10 manifests, so winget 1.2.10 installs will not record the channel.
5. **Protected tags vs delete/re-tag instructions** (`README.md:671-673` vs
   `:808-819`, `winget-readme.md:66-88`): remove the delete/re-tag procedure.
6. **Privacy/outbound claims are false** (`README.md:5-6,395`): AI, Grafana,
   feedback and the WebView2 download also leave the machine. List them.
7. **Update pinning undocumented** (`README.md:377-410`, QUICK-INFO updates):
   a custom repository is check-only; installing from it needs explicit
   confirmation naming it; no published SHA256 means no install.
8. **Loading by typed path no longer exists** (QUICK-INFO:118,170;
   README:110-122,257-262): the load panel offers drop/pick, Paste, Grafana.
   Also undocumented: one ZIP *or* log/json files (never mixed), drop/paste
   append vs ZIP/Grafana replace, Clear. Stale UI strings say the same
   (`home.emptyIntro`, load prompts in `Localization/*.json`).
9. **Whole pages undocumented**: 18 UI pages exist; docs describe five.
   Missing: six Configuration pages (Anonymizer, Load limits, Live &
   Network, Updates, Appearance, Data & history) with their defaults,
   Feedback, Language/Skin editors, Resources, AI usage statistics.
   QUICK-INFO "move configuration" describes only manual DB copy, not the
   in-app export/import with sensitive-content diff and confirmation.
10. **Secrets fallback**: QUICK-INFO gives Keychain/Secret Service as certain
    and still says "server's keys"; the `dp1:` unencrypted-at-rest fallback
    and its UI banner (Phase 2) are absent.

## Medium

- Gatekeeper steps missing from README Linux/macOS section; signing
  postponement unexplained to users; broken references to the removed
  `docs/security-phase-3/` folder (`docs/code-signing.md:8`, `release.yml`,
  `Directory.Build.props:5`); the conditional PFX signing step does not match
  the cloud/hardware-key reality documented in `docs/code-signing.md`, and
  SignPath/Certum-OSS need an OSI licence the repo does not have (no LICENSE).
- Completed plans that look open: workflow-patch sections and logo section D
  in `docs/esecuzione-linux-macos.md`, `docs/piano-multipiattaforma.md`,
  security audit without a remediation header, guardrail plan, and
  "branch …, main untouched" headers on plan files now on main.
- `LogAnalyzer.Maui/README.md` largely stale (paths, archive name, feature
  set, config model, `win10-x64`, no `eng/run-maui.ps1`, no MauiVersion pin);
  `LogAnalyzer.Maui/ICON_SETUP.md` entirely obsolete (missing files, local
  POC path) — rewrite or delete.
- Feature tour/Features behind the app (query language, Advanced filters,
  Anonymize in-app, AI, feedback, skins/languages, Resources, guardrails);
  screenshots pre-branding.
- Grafana: credential host-pinning and HTTPS requirement undocumented;
  presets, time windows and Loki caps (5M rows, 64 MiB/page, 2 GiB, 30 min)
  missing; orphan stale `docs/grafana-analysis-template.md`.
- Release workflow description incomplete (ala smoke test, conditional
  signing, QUICK-INFO check, Inno install, archive hashes); whether the
  `release` environment actually has required reviewers is not stated.
- Script details: `setup-winget.ps1` validate is mandatory on submit
  (`-Force`/`-BaseBranch` undocumented); `set-version.ps1 -WhatIf` still
  requires gh auth, clean tree and `main`; broken table `README.md:602-611`;
  `eng/setup-local-dotnet.ps1` downloads and runs `dotnet-install.ps1`
  unpinned — declare it.
- CLI contract gaps: `-v/version`, `help anonymize`, `--name=value`, `--`,
  `--suffix` missing from README, `--exact-literals` also case-sensitive,
  size/count limits, `--app-config` paths on Linux/macOS.
- QUICK-INFO mediums: Live/Network Advanced filters absent; upload/Loki/UDP
  caps and the dropped-datagrams badge missing; all-interfaces warning
  missing; guardrail block/hard cap/Load limits not described; redactor
  scope understated and query preview stated as unconditional; it/sq UI
  labels left in English although the app localizes them; AI prompt list
  omits `searchquery`/`searchrule`; data paths for Linux/macOS missing.
- Dev-build version equals the released one (1.2.10), so README's "tell a dev
  build apart" claim rests only on the commit; Projects list omits
  Benchmarks and mislabels the web host; MauiVersion 10.0.110 never named in
  docs (add the bump-with-`global.json` rule).

## Low / language debt

- Italian pre-rule documents to translate or mark historical:
  `docs/archive/audit-sicurezza-2026-12.md`, `docs/archive/piano-sicurezza-fase-1.md`,
  `docs/esecuzione-linux-macos.md`, `docs/piano-multipiattaforma.md`,
  `docs/archive/piano-guardrail-ricerca.md`; unify `piano-*` vs `*-plan.md` names.
- QUICK-INFO lows: portable ZIP tree omits `ala.exe`/`ala.cmd`; it/sq claim
  the page ships as README.txt (only English does); installer PATH task text
  mistranslated; version-copy description wrong; attestation/SmartScreen
  absent; AI provider step omits Gemini/Responses; benchmark image paths
  dead inside the portable ZIP.
- UI localization itself is complete: 1085 keys, no missing en/it/sq
  translations. In-app Quick Info reads the QUICK-INFO files beside the
  executable (no wwwroot copy), so every QUICK-INFO gap is an in-app gap.

## Suggested order

1. Items 1–3 before tagging (first multiplatform release).
2. Items 4–7 (winget state, tags, privacy, update pinning).
3. QUICK-INFO en/it/sq: loading model, Configuration/Feedback/Language/Skin/
   Resources/Advanced Live sections, defaults and caps.
4. Close completed plans, rewrite Maui README, replace ICON_SETUP.
5. Translate or mark the Italian historical documents.

# Security fixes plan — Phase 2 (input and secrets hardening)

- **Base:** `main` @ `99a7fcb` (Phase 1 merged with PR #47 on 2026-12-30; branch `fix/sicurezza-fase-1` no longer exists on the remote, so no stacking: this branch starts from `main`).
- **Branch:** `fix/sicurezza-fase-2` — no PR (maintainer's decision), `main` untouched.
- **Source:** `docs/audit-sicurezza-2026-12.md`, section "Phase 2 — input and secrets hardening".
- **Changelog:** app/installer fixes only, under Unreleased.
- **Language:** repository documentation and code comments in English (standing rule, 2026-12-30); in-app documentation (QUICK-INFO, in-app help) and localized UI strings stay in the three languages en/it/sq — any Phase 2 fix touching in-app docs updates all three. Existing Italian repository documentation outside this scope is not translated here.

## Scope

1. **Byte/time/entry caps** — Loki import (R4), UDP rate limit/buffers (R5), upload spool after guardrail (R6), update/AI downloads (R13/R14/S10), anonymize CLI (R9) and safe ZIP entry names (D12/R9).
2. **Regex and redaction** — consistent regex timeouts in Live/Explorer (R8); extended AI redactor (JWT, `sk-`, `ghp_`, PEM, URL credentials) and feedback redaction (S4/S5).
3. **Secrets** — UI warning for the `dp1:` fallback (S3); orphan keyring secret deletion (S7); API key header removal on cross-host redirects (S8); logging without userinfo/secrets (S9).
4. **Import and local data** — DB/language import diff and warnings on provider/repository/translations (S6/D9); data file permissions 0600 on Unix (D10); complete CSV anti-formula (R20/D11); web security headers (R11); bounded Blazor circuits/SignalR messages (R10).

## Chosen defaults (reversible)

- Caps are generous relative to legitimate use (orders of magnitude above real cases) and produce explicit errors, never silent truncation: when a limit is hit, the user sees it.
- No behaviour change beyond security without declaring it here and in the changelog.
- Fixes needing new UI (`dp1:` warning, import diff) reuse existing patterns (localized en/it/sq banners/warnings where text is new).
- Where a complete fix would need a redesign (e.g. upload spool), apply the tightest compatible mitigation and declare the residual risk.

## Status

- [x] Plan published
- [ ] Block 1 — input caps
- [ ] Block 2 — regex/redaction
- [ ] Block 3 — secrets
- [ ] Block 4 — import/local data/headers/SignalR
- [ ] Test suite base vs branch, changelog, report

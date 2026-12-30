# Piano fix sicurezza — Fase 2 (hardening input e segreti)

- **Base:** `main` @ `99a7fcb` (Fase 1 mergiata con PR #47 il 2026-12-30; branch `fix/sicurezza-fase-1` non più presente sul remoto, quindi niente stacking: questo branch nasce da `main`).
- **Branch:** `fix/sicurezza-fase-2` — nessuna PR (decisione del maintainer), `main` intatto.
- **Fonte:** `docs/audit-sicurezza-2026-12.md`, sezione «Fase 2 — hardening input e segreti».
- **Changelog:** solo fix app/installer, in Unreleased.

## Scope

1. **Tetti byte/tempo/entry** — import Loki (R4), UDP rate limit/buffer (R5), upload spool dopo guardrail (R6), download update/AI (R13/R14/S10), CLI anonymize (R9) e nomi entry ZIP sicuri (D12/R9).
2. **Regex e redazione** — timeout regex coerente Live/Explorer (R8); redattore AI esteso (JWT, `sk-`, `ghp_`, PEM, credenziali URL) e redazione nel feedback (S4/S5).
3. **Segreti** — avviso UI fallback `dp1:` (S3); cancellazione segreti orfani nel keyring (S7); rimozione header API key su redirect cross-host (S8); logging senza userinfo/segreti (S9).
4. **Import e dati locali** — import DB/lingua con diff e avvisi su provider/repository/traduzioni (S6/D9); permessi file dati 0600 su Unix (D10); CSV anti-formula completo (R20/D11); header di sicurezza web (R11); circuiti/messaggi SignalR limitati (R10).

## Default scelti (reversibili)

- I tetti sono generosi rispetto all'uso legittimo (ordini di grandezza sopra i casi reali) e producono errori espliciti, mai troncamenti silenziosi: dove un limite viene colpito, l'utente lo vede.
- Nessun cambio di comportamento oltre la sicurezza senza dichiararlo qui e nel changelog.
- Le fix che richiedono UI nuova (avviso `dp1:`, diff import) riusano i pattern esistenti (banner/avvisi localizzati en/it/sq dove il testo è nuovo).
- Dove una fix completa richiederebbe una riprogettazione (es. spool upload), si applica la mitigazione più stretta compatibile e si dichiara il residuo.

## Stato

- [ ] Piano pubblicato
- [ ] Blocco 1 — tetti input
- [ ] Blocco 2 — regex/redazione
- [ ] Blocco 3 — segreti
- [ ] Blocco 4 — import/dati locali/header/SignalR
- [ ] Test suite base vs branch, changelog, report

# Audit di sicurezza — AlyCE_LogAnalyzer (dicembre 2026)

- **Data:** 2026-12-30
- **Base auditata:** `main` @ `f0fe147` (verificato live il 2026-12-30; unico branch remoto presente: `main`)
- **Branch di lavoro:** `docs/audit-sicurezza-2026-12` — solo documentazione, `main` intatto, nessuna PR, nessun changelog (regola: changelog solo app/installer)
- **Metodo:** lettura statica del codice su `main` con evidenza `file:riga` per ogni finding; nessun exploit distruttivo; eventuali verifiche locali innocue dichiarate come tali. Ogni finding distingue **verificato** da **non verificato**.
- **Threat model:** app desktop locale (MAUI Windows) + web host loopback su Linux/macOS/Windows. Attori considerati: (a) sito web malevolo aperto nel browser dell'utente mentre l'app gira (DNS rebinding/CSRF verso loopback); (b) altro processo/utente locale sulla stessa macchina; (c) file di log malevolo o compromesso aperto dall'utente; (d) server remoto malevolo o compromesso (AI, Grafana, update, GitHub); (e) rete locale (UDP listener); (f) supply chain (NuGet, GitHub Actions, release, winget).

## Scope

1. Superficie di rete: binding web host/loopback, `ALYCE_PORT`, assenza auth, DNS rebinding/CSRF su Blazor Server/SignalR, CORS, header; UDP NLogViewer (bind, parsing, DoS, spoofing); connessioni uscenti AI/Grafana/update/feedback GitHub (TLS, validazione URL/SSRF, redirect).
2. Input non fidato: parsing log JSON (DoS memoria/CPU, decompressione, path), upload/drag&drop, regex utente (ReDoS, NonBacktracking), query di ricerca, import Grafana Loki, associazione `.log`.
3. Segreti: DPAPI/Keychain/libsecret, fallback `dp1:`, token `kr1:`, API key AI, token Grafana, logging di segreti, redazione AI, dati condivisi nel feedback.
4. Update/installer: download update (firma/hash, URL, `SafeFileName`, path traversal), Inno Setup, manifest winget, marker install-channel, privilegi.
5. Dipendenze/supply chain: pacchetti NuGet (versioni, vulnerabilità note alla data), GitHub Actions (permessi, pinning, secrets), release workflow, attestations.
6. Dati locali: SQLite, permessi file/cartelle, path traversal in export/download, XSS nel rendering dei log (`MarkupString`), JS interop.
7. Privacy: telemetria, feedback, invio dati all'AI.

## Classificazione

Critico / Alto / Medio / Basso / Info, con impatto, sfruttabilità realistica nel threat model sopra, evidenza `file:riga` e raccomandazione concreta. Chiude con piano di rimedi prioritizzato a fasi.

## Stato

- [x] Piano e scope (questo commit)
- [ ] Analisi per area (rete, input, segreti, update, supply chain, dati locali/privacy)
- [ ] Finding classificati con evidenze
- [ ] Piano di rimedi prioritizzato

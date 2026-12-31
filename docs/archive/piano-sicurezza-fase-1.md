> **Archived 2026-12-31.** Implemented or superseded; kept as a historical record. See the [documentation index](../README.md).

# Piano — Fix di sicurezza Fase 1 (pre-release)

- **Base:** `main` @ `f0fe147` (verificato live il 2026-12-30)
- **Branch:** `fix/sicurezza-fase-1` — `main` intatto, nessuna PR (decisione del maintainer)
- **Fonte:** audit `docs/archive/audit-sicurezza-2026-12.md`, sezione "Fase 1 — prima della prossima
  release". Durante questo lavoro il report è stato mergiato su `main` con PR #46
  (`977a682`, solo documentazione): questo branch è basato su `f0fe147`, nessun overlap di
  codice, merge pulito atteso. Il report andrebbe aggiornato con lo stato delle fix.
- **Changelog:** entry in *Unreleased* solo per le fix app (regola del maintainer); il piano
  e i test non hanno entry.

## Scope (elenco esatto Fase 1 dal report)

| ID | Fix | Stato |
|----|-----|-------|
| R1 | Host filtering ristretto a loopback + validazione Origin/Sec-Fetch su hub Blazor/SignalR e richieste web host | ✅ |
| D1+D2 | Markdig: rimozione `GenericAttributesExtension` + test regressione XSS; aggiornamento Markdig ≥ 1.7.0 (CVE-2026-158274) | ✅ |
| S1 (mitigazione) | Pinning repository di update per l'installazione; validazione anche da `appsettings`; riverifica `IsNewerThan` in `InstallAsync` | ✅ |
| R2 | Tetto duro entry/byte in parsing indipendente dalla stima, abort pulito | ✅ |
| R3 | Credenziale Grafana azzerata/avviso quando il link Explore cambia host | ✅ |
| S4 | Anteprima AI attiva di default (opt-out consapevole) | ✅ |
| R7 | Timeout anonimizzazione mai silenzioso: isolamento per regola + segnalazione righe non complete | ✅ |

Fuori scope (Fase 2/3 dell'audit): tetti Loki/UDP/upload/download, redattore AI esteso,
redazione feedback (S5), avviso UI fallback `dp1:`, firma Authenticode, lock file/Dependabot,
servicing .NET. Il token per-avvio del launcher (R1 punto 3, "valutare") è valutato nel piano
di R1: se non entra in questa fase resta dichiarato come residuo.

## Default scelti (reversibili dal maintainer)

- R1: host ammessi `localhost`, `127.0.0.1`, `[::1]` in codice, non solo in config
  sovrascrivibile; richieste cross-site (`Origin`/`Sec-Fetch-Site` non same-origin) rifiutate
  con 403, incluso `/_blazor/negotiate` e upgrade WebSocket. Launcher/`ALYCE_PORT` e host
  MAUI (nessun web host) non devono rompersi.
- S1: la repository personalizzata resta possibile per il *controllo* aggiornamenti, ma
  l'*installazione* è pinnata a `gianpaoloi/AlyCE_LogAnalyzer` salvo conferma esplicita
  in UI nominando la repository diversa.
- S4: anteprima on di default; chi l'aveva già spenta consapevolmente la mantiene spenta
  (il default cambia solo per chi non ha mai scelto, se distinguibile; altrimenti on per
  tutti con opt-out persistito — da dichiarare nel commit).

## Verifica

- Test nuovi per ogni fix dove possibile; suite `LogAnalyzer.Tests` eseguita con lo stesso
  metodo su base `main` e su branch, conteggi confrontati, failure classificate.
- Non verificabile in questo ambiente: comportamento runtime browser (Private Network
  Access, DNS rebinding reale), WebView MAUI, macOS reale/Keychain, installer Inno compilato.

## Stato (2026-12-30)

Tutte le fix di Fase 1 implementate e pushate in commit separati su questo branch.
Decisioni prese rispetto ai default sopra:

- R1: token per-avvio **implementato** (launcher genera 256 bit, cookie
  `HttpOnly; SameSite=Strict`, redirect che rimuove il token dall'URL). Avvio manuale
  senza `ALYCE_ACCESS_TOKEN`: restano host/origin guard; altri utenti locali = rischio
  residuo dichiarato. Verificato a runtime con curl: 403 senza token, 400 host non
  loopback, 403 Origin cross-site su `/_blazor/negotiate`, 302+cookie con token, 200 con cookie.
- S1: repository personalizzata = solo controllo; installazione pinnata, conferma
  esplicita in dialog con checkbox che nomina la repository. Anti-downgrade riverificato
  in `WindowsUpdateInstaller.InstallAsync`. Firma Authenticode resta Fase 3.
- S4: `AiReview` è stato di sessione non persistito, quindi default on per ogni nuova
  sessione; opt-out per sessione dal toggle esistente.
- R7: isolamento per step + contatore `IncompleteCount`; warning UI via `LoadWarning`,
  CLI `ala anonymize` avvisa su stderr ed esce 1. Pattern utente su NonBacktracking con
  fallback classico, timeout 250 ms (era 2 s). `keepEmails` in timeout maschera (fail closed).
- R2: cap duro su **ogni** load (anche stream Grafana), derivato dalla quota Block della
  RAM disponibile; conferma oltre Block → cap alla RAM intera. Dataset parziale pubblicato
  resta, con errore esplicativo.
- R3: credenziale legata all'origin; cambio host da link o edit manuale → azzerata con
  avviso localizzato (en/it/sq) che nomina vecchio e nuovo host, `remember` spento.

Test: suite `LogAnalyzer.Tests` con runner in-process (vstest/testhost non si connette in
questo ambiente sandbox), stesso metodo su base e branch — conteggi nel report finale.
Build Release 0 warning: Core, Tests, web host. Non verificato: browser reale
(Private Network Access/DNS rebinding end-to-end), WebView MAUI e build MAUI Windows
(nessun workload Windows qui), macOS reale, installer Inno.

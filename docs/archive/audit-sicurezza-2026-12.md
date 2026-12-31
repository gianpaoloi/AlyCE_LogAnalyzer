> **Archived 2026-12-31.** Implemented or superseded; kept as a historical record. See the [documentation index](../README.md).

# Audit di sicurezza — AlyCE_LogAnalyzer (dicembre 2026)

- **Data:** 2026-12-30
- **Base auditata:** `main` @ `f0fe147` (verificato live il 2026-12-30; unico branch remoto presente a inizio audit: `main`)
- **Branch di lavoro:** `docs/audit-sicurezza-2026-12` — solo documentazione, `main` intatto, nessuna PR, nessun changelog (regola: changelog solo app/installer)
- **Metodo:** lettura statica del codice su `main` con evidenza `file:riga` per ogni finding; nessun clone/build/esecuzione del codice, nessun exploit. Ogni finding distingue **verificato** da **non verificato**; le vulnerabilità di dipendenze citano fonti e date di consultazione (2026-12-30).
- **Threat model:** app desktop locale (MAUI Windows) + web host loopback su Linux/macOS/Windows. Attori: (a) sito web malevolo aperto nel browser mentre l'app gira (DNS rebinding/CSRF verso loopback); (b) altro processo/utente locale; (c) file di log/config/lingua malevolo aperto o importato dall'utente; (d) server remoto malevolo o compromesso (AI, Grafana, update, GitHub); (e) rete locale (UDP); (f) supply chain (NuGet, GitHub Actions, release, winget).

## Sintesi esecutiva

Nessun finding **Critico**. **4 Alti, 18 Medi, 20 Bassi, 2 Info** (44 voci; 3 coppie descrivono lo stesso problema da aree diverse — S2=D8 bootstrapper WebView2, S6≈D9 import DB, R20=D11 CSV — quindi 41 problemi unici).

I quattro Alti:

1. **R1 — Web host loopback senza auth raggiungibile da un sito malevolo**: `AllowedHosts: "*"` annulla l'host filtering anti-DNS-rebinding e manca validazione Origin sull'hub Blazor/SignalR. È il finding con la superficie più seria per Linux/macOS (e web host Windows): un sito visitato mentre l'app gira potrebbe usarla come l'utente. Sfruttabilità runtime in browser/framework dichiarata non verificata.
2. **D1 — XSS via GenericAttributes di Markdig** in `SafeMarkdown` (`DisableHtml` senza rimuovere l'estensione): README di lingua importato o anteprima Feedback possono iniettare attributi evento renderizzati come `MarkupString` nel WebView.
3. **S1 — Update senza firma/pinning**: hash e URL dalla stessa sorgente GitHub e repository di update modificabile da UI/config/import DB → installer silenzioso per-utente. Account GitHub compromesso o config malevola importata bastano.
4. **R2 — Guardrail di caricamento aggirabile** con righe JSON minime (`{}`): stima RAM ~80× sotto il reale, nessun tetto duro in parsing → OOM da log/ZIP malevolo.

Temi ricorrenti nei Medi: tetti di dimensione/tempo mancanti su input di rete e file (Loki, UDP, upload, download), credenziali che possono finire sull'host sbagliato (link Grafana, redirect AI), anonimizzazione/redazione con buchi silenziosi (regex timeout, redattore AI stretto, feedback senza redazione), fallback segreti `dp1:` in chiaro a riposo su Linux/macOS senza avviso UI, dipendenze non aggiornate/non riproducibili (Markdig vulnerabile, servicing .NET, niente lock file/Dependabot), release non firmata.

**Punti di forza verificati:** bind loopback imposto in codice, antiforgery, niente CORS permissivo, UDP loopback di default con XML DTD proibita, credenziali Grafana HTTPS-only e redirect non seguiti, chiave AI rifiutata su HTTP non-loopback, update con allowlist host GitHub anche post-redirect e SHA256 obbligatorio, segreti in DPAPI/keyring OS con token opachi e mai plaintext come fallback, Inno per-user senza UAC, actions pinnate per SHA, CI `contents:read` senza `pull_request_target`, SQL parametrizzato, log renderizzati come testo, nessuna telemetria trovata.

## Piano di rimedi prioritizzato

### Fase 1 — prima della prossima release (Alti + Medi a basso costo)
- R1: host filtering ristretto (`AllowedHosts` loopback), validazione Origin/Sec-Fetch sull'hub, valutare token per-avvio nel launcher.
- D1+D2: rimuovere `GenericAttributesExtension` (o allowlist attributi) con test di regressione XSS; aggiornare Markdig ≥1.7.0.
- S1 (mitigazione immediata): pinning del repository di update per l'installazione (configurabile solo per il controllo, o avviso esplicito se diverso dal default); firma Authenticode pianificata in Fase 3.
- R2: tetto duro entry/byte in parsing indipendente dalla stima; stima ricalibrata sul caso peggiore.
- R3: azzerare/avvisare credenziale Grafana quando il link cambia host. S4: anteprima AI on di default. R7: timeout anonimizzazione mai silenzioso (fallisci chiuso o segnala).

### Fase 2 — hardening input e segreti
- Tetti byte/tempo/entry: import Loki (R4), UDP rate limit e buffer (R5), upload spool dopo guardrail (R6), download update/AI (R13/R14/S10), CLI anonymize (R9/R12).
- Regex: enforcement timeout coerente Live/Explorer (R8); redattore AI esteso (JWT, `sk-`, `ghp_`, PEM, credenziali URL) e redazione nel feedback (S4/S5).
- S3: avviso UI quando i segreti sono in fallback `dp1:`; S7 cancellazione segreti orfani; S8 rimozione header API key su redirect cross-host; S9 logging senza userinfo/segreti.
- Import DB/lingua: diff e avvisi su provider/repository/traduzioni (S6/D9), permessi file dati 0600 su Unix (D10), CSV anti-formula completo (R20/D11), header sicurezza web (R11), circuiti/messaggi SignalR limitati (R10).

### Fase 3 — supply chain e release
- D3/D4: allineare pacchetti/runtime al servicing corrente, `global.json`, lock file, Dependabot, source mapping NuGet.
- D5/S1/S2/D8: firma codice (Authenticode; notarizzazione macOS se si distribuisce), verifica firma/hash bootstrapper WebView2 in setup, environment di approvazione release.
- D6/D7: token release limitato agli step che pubblicano (`persist-credentials: false`), toolchain pinnata dove possibile.

## Dettaglio per area

I finding mantengono gli ID di area: **R** rete/input, **S** segreti/update/privacy, **D** dipendenze/dati locali. Ogni area chiude con controlli positivi verificati e limiti/non verificato.


## Area R — Superficie di rete e input non fidato

- **Repo / revisione:** `gianpaoloi/AlyCE_LogAnalyzer`, `main@f0fe147` (sha `f0fe1474e2f64ad5242d58fa63d597a202bc9755`), 2026-12-30.
- **Scope di questo documento:** (1) superficie di rete — web host loopback, `ALYCE_PORT`, assenza di auth, DNS rebinding/CSRF su Blazor Server/SignalR, CORS, header di sicurezza; listener UDP NLogViewer; connessioni uscenti AI/Grafana/update/feedback GitHub. (2) Input non fidato — parsing log JSON e guardrail, decompressione ZIP, upload/drag&drop, regex utente (search, `MessageRule`, regole di anonimizzazione incluse quelle documentate in PR #45, già merged in main), query di ricerca, import Grafana Loki, associazione `.log`/argomenti CLI.
- **Metodo:** lettura statica del codice esclusivamente tramite connector GitHub (`search_code` / `get_file_contents` sul ref sopra). Nessun clone, nessuna build/esecuzione del codice del repo, nessun exploit. I numeri di riga sono quelli del contenuto letto a quel ref.
- **Threat model:** app desktop locale (MAUI/WebView) e web host loopback Linux/macOS senza autenticazione; attaccanti considerati: sito malevolo aperto nel browser mentre il web host gira, altro utente/processo locale, host sulla rete locale (solo se l'utente attiva opzioni esposte), autore di un log/ZIP/link Grafana/config malevolo che l'utente apre o incolla, server AI/Grafana malevolo o compromesso a cui l'utente si collega.
- **Avvertenza:** dove scrivo "non verificato" intendo che il comportamento dipende dal runtime/framework/browser e non è stato provato eseguendo l'app, come da metodo imposto.

## Sintesi

| Severità | Conteggio | Finding |
|---|---|---|
| Critico | 0 | — |
| Alto | 2 | R1, R2 |
| Medio | 7 | R3–R9 |
| Basso | 11 | R10–R20 |
| Info | 1 | R21 |

I due problemi principali: **R1** — il web host loopback senza auth è raggiungibile da un sito malevolo (DNS rebinding favorito da `AllowedHosts: "*"`, e cross-site WebSocket verso l'hub Blazor senza controllo Origin nel codice), con impatto equivalente a usare l'app come l'utente; **R2** — il guardrail di caricamento stima la RAM dai byte sorgente assumendo ~250 byte/entry, ma una riga JSON minima (`{}`) è un'entry valida da 3 byte, quindi un log/ZIP malevolo può far allocare ~due ordini di grandezza più RAM della stima e mandare in OOM il processo prima che il guardrail blocchi.

---

## Finding

### R1 — Web host loopback senza auth raggiungibile da sito malevolo: DNS rebinding (`AllowedHosts: "*"`) e cross-site WebSocket su Blazor Server — **Alto**

- **Evidenza:**
  - Bind loopback imposto e motivato dall'assenza di auth: `LogAnalyzer/Program.cs:10-26` (rifiuta bind non-loopback/non-HTTP, `Listen(bindAddress, bindUri.Port)`).
  - Nessuna autenticazione/autorizzazione registrata; pipeline = static files + antiforgery + Razor Components interattivi: `LogAnalyzer/Program.cs:34-35,134-139`. Nessun `AddCors`/`UseCors` in tutto il repo (search_code: 0 risultati), nessun controllo `Origin`/`Host`/`Sec-Fetch-Site` nel codice applicativo.
  - Host filtering disattivato di fatto: `"AllowedHosts": "*"` in `LogAnalyzer/appsettings.json:8`.
  - Porta prevedibile: default 5000, launcher che sale di 1 fino a 50 tentativi (`packaging/AlyCE-LogAnalyzer.sh:39,51-58`).
  - Il commento stesso dichiara la posta in gioco: "both the file browser and the watcher will read any path the machine can reach" (`LogAnalyzer/Program.cs:47-48`); servizi scoped per circuito, ma singleton condivisi includono database, impostazioni AI/anonimizzatore/preferenze (`Program.cs:75-91`).
- **Impatto:** chi riesce ad aprire un circuito Blazor usa l'app con i privilegi dell'utente: leggere qualsiasi file/cartella raggiungibile dal processo (file browser, watcher, caricamento path), usare le credenziali salvate (AI, Grafana) tramite le funzioni dell'app, modificare configurazioni, esportare/importare il database di configurazione (`ConfigData.razor`), cancellare preset. Non è RCE diretto, ma è lettura file arbitraria + abuso di credenziali salvate.
- **Sfruttabilità:**
  - *DNS rebinding:* un dominio dell'attaccante che risolve prima su IP pubblico e poi su `127.0.0.1` diventa same-origin verso il web host; con `AllowedHosts: "*"` il server accetta qualsiasi `Host`, quindi la difesa standard (host filtering) è assente. Le mitigazioni browser (Private Network Access in Chrome) riducono ma non eliminano il vettore su tutti i browser/configurazioni — **non verificato** a runtime.
  - *Cross-site WebSocket hijacking:* i WebSocket non sono soggetti a SOP; se il server non valida `Origin` sull'upgrade verso `/_blazor`, una pagina malevola può parlare il protocollo SignalR/Blazor, leggere i render batch e invocare gli event handler. Nel codice applicativo non c'è validazione Origin né `DisableCors` metadata; l'antiforgery (`UseAntiforgery`, `Program.cs:135`) protegge i form SSR, non di per sé il canale SignalR. Se il framework .NET 10 aggiunga una protezione di default efficace in questo setup è **non verificato** (nessuna esecuzione consentita) e andrebbe provato con un test mirato prima di declassare il finding.
  - *Altri utenti/processi locali:* su macchina multi-utente, chiunque possa connettersi a loopback usa l'app come l'utente che l'ha avviata; la porta è prevedibile/scansionabile. Questo è in parte inerente al design "niente auth", ma va dichiarato.
  - Prerequisito: web host in esecuzione (build Linux/macOS o publish manuale) e, per il vettore browser, visita a sito malevolo durante l'esecuzione. La build desktop MAUI non espone questo host.
- **Raccomandazione concreta (in ordine):**
  1. `AllowedHosts` ristretto a `localhost;127.0.0.1;[::1]` (o host filtering equivalente in codice, non solo config sovrascrivibile).
  2. Middleware che valida `Host` e, per richieste con `Origin`/`Sec-Fetch-Site` cross-site, rifiuta tutto ciò che non è same-origin — incluso l'upgrade WebSocket e `/_blazor/negotiate`.
  3. Token per-avvio generato dal launcher (≥128 bit), passato via environment, scambiato al primo accesso con cookie `HttpOnly; SameSite=Strict` e richiesto per negotiate/WebSocket e per le pagine; così anche altri utenti locali senza il token restano fuori. Attenzione a non lasciarlo in URL/log più del necessario.
  4. Test di regressione: richiesta con `Host: evil.example`, `Origin: https://evil.example` su GET pagina, POST negotiate e upgrade WS devono dare 400/403.

### R2 — Guardrail di caricamento aggirabile con righe JSON minime: stima RAM ~80× sotto il reale, OOM da log/ZIP malevolo — **Alto**

- **Evidenza:**
  - La stima è puramente da byte sorgente: `SourceBytesPerEntry = 250`, `RamBytesPerEntry = 512` (`LogAnalyzer.Core/Services/LoadEstimate.cs:136,147`), `estimatedEntries = sourceBytes / 250` (`LoadEstimate.cs:171-178`). Il guardrail decide Warn/Confirm/Block su questa stima prima del parsing (`LogAnalyzer.Core/Services/LogStore.cs:855-866` circa, commento "The guardrail runs before a single line is parsed").
  - Ma il parser accetta come entry valida qualsiasi oggetto JSON, anche vuoto: fast-reject solo se il primo carattere non è `{` (`LogAnalyzer.Core/Services/LogParser.cs:88-89`), campi tutti opzionali, entry creata con default (`LogParser.cs:140-152`). Una riga `{}\n` = 3 byte = 1 entry completa (oggetto + stringhe + indici facet).
  - Durante il parsing non c'è un tetto duro su entry/RAM per un load normale: il `KeptEntryBudget` esiste solo per i load "restricted" (`LogStore.cs:986-1023` circa); `ParseSource` accumula in lista senza cap (`LogStore.cs:1146-1190` circa).
- **Impatto:** un file da ~100 MB di righe `{}` (o ZIP che si decomprime a tale) viene stimato ~400k entry / ~200 MB RAM e passa senza conferma su macchine tipiche, ma produce ~33M entry: diversi GB di heap, GC thrashing e probabile OOM/crash del processo, con perdita del dataset precedente e del lavoro in corso. Lo stesso vale, in scala, per righe corte con solo `message`.
- **Sfruttabilità:** log malevolo ricevuto da terzi (caso d'uso centrale dell'app: aprire log altrui, anche da ZIP). Nessuna interazione oltre l'apertura; il guardrail, che dovrebbe proteggere esattamente da questo, dà falsa sicurezza perché la stima è tarata sul corpus tipico, non sul caso peggiore.
- **Raccomandazione:** tetto duro durante il parsing indipendente dalla stima (entry massime e/o byte di heap stimati a consuntivo, con abort pulito e dataset parziale dichiarato, riusando `KeptEntryBudget` anche per i load normali con cap derivato da RAM disponibile); in alternativa stima prudente basata sul minimo byte/entry osservabile (campionare le prime righe e usare il rapporto reale byte/entry, con margine). Aggiungere un test con righe `{}` e con ZIP ad alta compressione di righe minime.

### R3 — Credenziale Grafana salvata inviata a un host diverso incollando un link Explore malevolo — **Medio**

- **Evidenza:** all'apertura del dialog vengono caricati base URL e credenziale salvati (`LogAnalyzer.Core/Components/Shared/GrafanaImportDialog.razor:350-356` circa: `_baseUrl = signIn.BaseUrl; _token = …; _sessionCookie = …`). Incollare un link Explore sovrascrive `_baseUrl` con l'host del link senza azzerare la credenziale né avvisare del cambio host (`GrafanaImportDialog.razor:528-537`, `ApplyLink`). "Find datasources" e "Import" inviano poi quella credenziale al nuovo host (`GrafanaImportDialog.razor:617-627,678-693`; invio in `GrafanaLoki.cs:288-291,346-349`).
- **Impatto:** esfiltrazione del token di servizio Grafana o del cookie `grafana_session` verso un server dell'attaccante (basta che risponda HTTPS; `IsAllowedAddress` accetta qualsiasi host HTTPS, `GrafanaLoki.cs:98-105`).
- **Sfruttabilità:** social engineering plausibile nel contesto: un collega/attaccante condivide un "link Explore" in chat/ticket; l'utente lo incolla (flusso promosso dalla UI come "the quickest way in") e clicca Find/Import. L'host è visibile nel campo Connection, il che mitiga ma non basta: il cambio è silenzioso e la credenziale è già compilata.
- **Raccomandazione:** legare la credenziale salvata all'origin per cui è stata salvata: se l'host del link/preset differisce, azzerare i campi credenziale (o chiedere conferma esplicita nominando vecchio e nuovo host) prima di qualsiasi invio; non salvare mai la credenziale associata a un host diverso senza conferma.

### R4 — Import Grafana Loki: risposta senza tetto per pagina/byte/tempo totale; guardrail chiesto una sola volta — **Medio**

- **Evidenza:** `MaxLines = 5_000_000` è l'unico tetto (`GrafanaLoki.cs:111`), applicato dopo aver parsato la pagina intera in memoria con `JsonDocument.ParseAsync` senza limite di byte (`GrafanaLoki.cs:298-301`); il numero di entry per pagina e la lunghezza di ogni linea non sono limitati lato client (il `limit=5000` è solo un parametro richiesto al server, `GrafanaLoki.cs:284-286`). Anche il corpo d'errore è letto per intero (`GrafanaLoki.cs:294,352`). Il timeout di 5 minuti è per richiesta (`GrafanaLoki.cs:131`), il loop di paging può proseguire indefinitamente fino a 5M linee. Lato `LogStore`, le entry si accumulano in lista e il guardrail viene chiesto una sola volta al raggiungimento di Confirm, poi mai più, anche superando Block (`LogStore.cs:445-515` circa, flag `guardrailAsked`); le linee Grafana sono parsate con l'overload stringa, senza il cap di 8 MB/linea del percorso file (`LogParser.cs:156-157` vs `Utf8LineReader.cs:27`).
- **Impatto:** server Grafana malevolo/compromesso (o link verso host attaccante, vedi R3) può causare OOM con una singola pagina JSON enorme o linee lunghissime, riempire il disco se il chiamante scrive su file, e tenere occupata l'app a tempo indeterminato con paging lento.
- **Sfruttabilità:** richiede che l'utente punti l'import a quell'host; combinato con R3, l'host può essere scelto dall'attaccante tramite link.
- **Raccomandazione:** tetto di byte per pagina (stream con conteggio e abort, `ByteCountingStream` esiste già ma conta soltanto: `GrafanaLoki.cs:398-437`), tetto su entry/pagina e lunghezza linea coerente col percorso file, budget totale byte/tempo per l'import, e ri-valutazione del guardrail a soglie successive (almeno a Block) invece di una sola domanda.

### R5 — Listener UDP: nessun rate limit, code e buffer dimensionati per il caso peggiore molto grandi, splitter quadratico — **Medio** (soprattutto con "all interfaces")

- **Evidenza:** bind loopback di default, `IPAddress.Any` se l'utente attiva l'opzione (`NetworkLogListener.cs:128,141`; default off in `PreferencesSettings`, opzione in `Network.razor:38-40`). Nessun rate limit né tetto byte/sec nel receive loop (`NetworkLogListener.cs:221-249`). Tetti presenti ma generosi e moltiplicativi: pending fino a 100.000 entry prima del flush ogni 200 ms (`NetworkLogListener.cs:48-55,290`), splitter per mittente fino a 4M caratteri (`Log4JEventSplitter.cs:29`) e fino a 256 mittenti (`NetworkLogListener.cs:61-67,274`) → in teoria ~1G caratteri di parziali più le entry in coda, ciascuna fino a ~4 MB. Lo splitter concatena stringhe e riscansiona l'intero buffer a ogni datagramma (`Log4JEventSplitter.cs:64,81-105`): con un parziale vicino al cap e datagrammi piccoli, ogni datagramma costa copia+scan di ~4 MB (amplificazione CPU).
- **Impatto:** DoS locale/di rete: CPU satura nel parsing XML, memoria, UI che insegue batch enormi (`LiveEntryBuffer.Ingest` processa batch illimitati). Con bind su tutte le interfacce, chiunque sulla LAN può farlo senza autenticazione (UDP, mittente spoofabile).
- **Sfruttabilità:** alta sulla LAN se l'opzione è attiva (è una scelta esplicita dell'utente, ma senza avvisi su rate/quote); da processo locale anche in loopback. Il parsing XML in sé è protetto (vedi controlli positivi), quindi è DoS, non RCE/XXE.
- **Raccomandazione:** budget globale (byte/sec e entry/sec con drop dichiarato in UI), tetto totale sui byte parziali di tutti gli splitter (non solo per-mittente), pending cap in byte oltre che in entry, splitter con buffer incrementale e ricerca del tag di chiusura solo sulla coda nuova; avviso esplicito in UI quando si attiva "all interfaces".

### R6 — Upload/drag&drop: spool su disco prima del guardrail, fino a ~50 GB; ZIP senza tetto su numero entry/duplicati — **Medio**

- **Evidenza:** drop fino a 100 file (`LoadPanel.razor:299-308`), ciascuno fino a 500 MB per i `.log` e 2 GB per lo ZIP (`LoadPanel.razor:334,345-346`). `EnqueueFromStreamsAsync` copia **tutti** gli upload su file temporanei prima che `RunLoadAsync` valuti il guardrail (`LogStore.cs:711-762` circa); anche lo ZIP viene copiato per intero su temp prima dell'apertura (`LogStore.cs:652-664`). Nel percorso ZIP non c'è tetto su numero di entry, dimensione totale decompressa dichiarata o rapporto di compressione; le entry `.log` sono tutte prese (`LogStore.cs:664-676` circa) e ogni entry viene riaperta con `archive.GetEntry(fullName)` (`LogStore.cs:1515-1528` circa), che con nomi duplicati restituisce la prima occorrenza: N entry duplicate fanno riparsare N volte la stessa entry (amplificazione CPU/RAM, e contenuto diverso dalle altre copie ignorato in silenzio).
- **Impatto:** riempimento del disco temporaneo (100×500 MB) prima di qualsiasi conferma; ZIP bomb decompressa in RAM via parsing (composto con R2); CPU da entry duplicate.
- **Sfruttabilità:** file malevolo trascinato dall'utente; nel web host anche da chi sfrutta R1. Le dimensioni sono visibili all'utente prima del drop, il che riduce ma non elimina (ZIP piccolo che si espande, 100 file apparentemente normali).
- **Raccomandazione:** valutare il guardrail sulle dimensioni dichiarate (file e entry ZIP) prima dello spool, spool con quota totale e abort, tetto su numero entry e totale decompresso, rifiuto o deduplica esplicita dei nomi entry duplicati, verifica che i byte effettivamente decompressi non superino di molto `entry.Length` dichiarato (se `ZipArchive` lo garantisca già è **non verificato**).

### R7 — Regex di anonimizzazione: motore classico con timeout 2 s per campo; al timeout il resto dell'anonimizzazione viene saltato in silenzio (privacy) — **Medio**

- **Evidenza:** regole utente e `keepEmails` compilate con `RegexOptions.Compiled` (backtracking) e timeout 2 s, senza provare `NonBacktracking` (`LogAnonymizer.cs:134,198-207`); anche email/IP built-in classiche con stesso timeout (`LogAnonymizer.cs:136-142`). `Text()` applica in sequenza regole custom → email → letterali → utenti → IP dentro un unico try; `RegexMatchTimeoutException` viene ingoiata e restituisce il testo con "whatever was applied before it" (`LogAnonymizer.cs:320-338` circa). Inoltre `IsMatch` seguito da `Replace` raddoppia il lavoro per regola (`LogAnonymizer.cs:323-324` circa), non ci sono tetti su numero/lunghezza regole o lunghezza replacement nella config (`LogAnonymizer.cs:42,109-111`), e un replacement con espansioni (`$&` ecc.) su match frequenti può gonfiare l'output.
- **Impatto:** (a) *Privacy:* se una regola custom va in timeout su una riga (pattern patologico + riga artigianale nel log), email/nomi/IP di quella riga restano in chiaro nel risultato che l'utente crede anonimizzato e può condividere — fallimento silenzioso nella direzione pericolosa. (b) *DoS:* 2 s per campo per riga, su più worker paralleli, con log malevolo che innesca il pattern dell'utente.
- **Sfruttabilità:** richiede regole custom configurate (funzione promossa, esempi in PR #45/docs) e log non fidato; il timeout è per chiamata, quindi il costo scala con le righe.
- **Raccomandazione:** isolare il timeout per regola (saltare solo quella regola, continuare le altre, e contare/segnalare le righe non completamente anonimizzate, idealmente marcandole o bloccando l'export "anonimizzato"); provare `NonBacktracking` con fallback come già fatto per query/`MessageRule`; timeout molto più basso e budget complessivo; tetti su numero/lunghezza regole e replacement.

### R8 — Timeout regex query/MessageRule: enforcement a buchi in Live e controllo ogni 4096 entry nello scan Explorer — **Medio**

- **Evidenza:** la query ha buoni limiti (2000 caratteri, profondità 32, 100 termini: `LogQuery.cs:89-98`) e regex `NonBacktracking` con fallback classico `Compiled` + timeout 100 ms (`LogQuery.cs:413-424`; idem `MessageRule.cs:148-157`, ma la lunghezza del testo regola non è limitata). Però:
  - In Explorer, `ScanRange` chiama `stats.ThrowIfTooSlow()` solo ogni 4096 entry (`LogStore.cs:1616-1628`): con un pattern classico che va in timeout su ogni entry, prima dell'abort si possono bruciare ~4096×100 ms ≈ 410 s per chunk (in parallelo su più core), nonostante `MaxRegexTimeouts = 100` (`LogQuery.cs:484`).
  - In Live/Network, `MatchesText` e le `MessageRule` sono valutate senza `QueryEvaluationStats` (`LiveEntryBuffer.cs:161,300` circa): nessun tetto cumulativo; l'ingest processa batch illimitati sul thread produttore e `Rebuild` gira sul renderer fino a `MaxKept` (clamp fino a 100.000, `LiveEntryBuffer.cs:73-82`). Un flusso UDP/file con messaggi artigianali + regola con lookaround/backreference può tenere la UI/produttore occupati a 100 ms/entry indefinitamente.
- **Impatto:** DoS locale (UI congelata/CPU) innescato da contenuto log + pattern utente legittimo ma con fallback classico; in Live è continuo finché arriva traffico.
- **Raccomandazione:** controllare `ThrowIfTooSlow` (o un budget tempo) a intervalli piccoli anche in `ScanRange`; passare stats/budget anche in Live ingest/rebuild e degradare in modo dichiarato (sospendere la regola con avviso); limitare lunghezza testo `MessageRule`; segnalare in UI quando una regola usa il motore classico (`UsedFallbackEngine` esiste già, `MessageRule.cs:120`).

### R9 — CLI `anonymize`: ZIP annidati e entry non corrispondenti copiati in chiaro; linea/disco senza tetti — **Medio**

- **Evidenza:** `RewriteZip` riscrive le entry che corrispondono a `--include`, ma copia **inalterate** le altre e in particolare gli ZIP annidati (`entry.Name.EndsWith(".zip")` escluso dalla riscrittura) (`AnonymizeCommand.cs:258-285` circa); il riepilogo conta le entry copiate ma non le nomina. `RewriteText` accumula la linea in uno `StringBuilder` senza cap (`AnonymizeCommand.cs:296-333` circa): una entry decompressa senza newline viene tenuta intera in RAM; `input.CopyTo(output)` per le entry copiate è senza quota disco. La config è letta con `File.ReadAllText` senza tetto (`AnonymizeCommand.cs:83-87`).
- **Impatto:** (a) *Privacy:* un archivio "anonimizzato" può contenere uno ZIP annidato o file non `.log` con i dati originali; chi lo condivide fidandosi del nome espone i dati. (b) *DoS:* zip bomb → RAM/disco.
- **Sfruttabilità:** archivio ricevuto da terzi passato alla CLI, flusso previsto; l'avviso numerico finale mitiga solo se letto e capito.
- **Raccomandazione:** elencare per nome le entry copiate in chiaro (e opzionalmente rifiutare ZIP annidati o ricorrerci con tetto di profondità/byte), cap su lunghezza linea coerente col resto dell'app (8 MB), quota totale byte scritti, tetto dimensione config.

### R10 — Circuiti Blazor illimitati e messaggi SignalR fino a 10 MB — **Basso**

- **Evidenza:** `MaximumReceiveMessageSize = 10 * 1024 * 1024` (`Program.cs:111-115`), nessun limite configurato su numero circuiti, retention circuiti disconnessi o rate di eventi; ogni circuito ha `LogStore`/`LogWatcher`/`NetworkLogListener` propri (`Program.cs:50-55`).
- **Impatto:** un client locale (o via R1) può aprire molti circuiti e far allocare stato/dataset per ciascuno; messaggi da 10 MB ripetuti sono un vettore CPU/memoria. Nel threat model loopback è secondario rispetto a R1.
- **Raccomandazione:** `CircuitOptions` con retention ridotta, limite circuiti concorrenti per processo, valutare se 10 MB servano davvero o bastino per gli upload a chunk di `InputFile`.

### R11 — Header di sicurezza assenti (CSP, X-Content-Type-Options, Referrer-Policy, frame protection esplicita) — **Basso**

- **Evidenza:** pipeline senza middleware header (`Program.cs:128-139`); `App.razor` senza meta CSP; search_code `Content-Security-Policy`: 0 risultati. Blazor può aggiungere `frame-ancestors 'self'` per la compressione WebSocket (comportamento framework, **non verificato** qui), ma non è una policy dichiarata dall'app.
- **Impatto:** clickjacking/embedding in iframe da sito malevolo (se frame-ancestors di default non copre tutti i casi), sniffing MIME sugli statici, fuga di URL loopback via referer verso link esterni. Impatto contenuto in loopback, ma la difesa è a basso costo.
- **Raccomandazione:** header espliciti: `Content-Security-Policy` restrittiva compatibile con Blazor/Radzen (almeno `frame-ancestors 'none'`, `base-uri 'self'`, `object-src 'none'`), `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `X-Frame-Options: DENY` come fallback.

### R12 — URL Grafana costruito per concatenazione dalla stringa grezza: path/query/userinfo non normalizzati, SSRF verso servizi locali — **Basso**

- **Evidenza:** la validazione usa `baseUri` parsato (`GrafanaLoki.cs:213-217,340-344`), ma l'URL effettivo è costruito da `query.BaseUrl.TrimEnd('/') + "/api/datasources/..."` (`GrafanaLoki.cs:223-224,346`): un BaseUrl con path, query o fragment sposta la richiesta su un percorso diverso dello stesso host, sempre con credenziale allegata. `IsAllowedAddress` consente HTTPS verso qualsiasi host (inclusi IP interni) e HTTP verso loopback su qualsiasi porta (`GrafanaLoki.cs:98-105`): un link Explore `http://127.0.0.1:<porta>` fa emettere GET con credenziale verso un servizio locale (path fisso `/api/datasources...`, quindi SSRF limitato ma reale, es. verso altri tool locali che reagiscono a GET).
- **Raccomandazione:** costruire l'URL da `baseUri` normalizzato (solo scheme+authority, rifiutare userinfo/query/fragment e path non vuoto o allowlistarlo), e avvisare quando l'host è loopback/privato ma diverso da quello salvato (collegato a R3).

### R13 — Client AI: redirect seguiti con header custom e corpo, risposta senza tetto — **Basso**

- **Evidenza:** `SharedHttp` è un `HttpClient` di default con timeout 2 minuti (`AiChatClientFactory.cs:29`): segue i redirect. L'header `Authorization` viene rimosso dal runtime sui redirect cross-host, ma header custom come `x-goog-api-key` (`GeminiChatClient.cs:50`) — e presumibilmente `x-api-key` dell'SDK Anthropic — no; un redirect 307/308 ripropone anche il corpo (testo log redatto ma pur sempre contenuto). La risposta Gemini è letta per intero senza cap (`GeminiChatClient.cs:54`); per gli SDK OpenAI/Anthropic il cap dipende dall'SDK (**non verificato**). La validazione endpoint è buona (https, http solo loopback se c'è chiave: `AiProvider.cs:48-56`) ma accetta userinfo/query/fragment nel BaseUrl, con concatenazioni `/v1` a stringa (`AiProvider.cs:81-91` circa).
- **Impatto:** gateway/provider malevolo o compromesso (o endpoint http loopback che redirige) può ricevere la chiave su un secondo host e/o far allocare memoria illimitata con la risposta.
- **Raccomandazione:** handler con `AllowAutoRedirect = false` per le chiamate AI (come già fatto per Grafana, `GrafanaLoki.cs:129`) gestendo esplicitamente eventuali 3xx legittimi; cap di byte sulla risposta; normalizzare il BaseUrl come in R12.

### R14 — Update: risposta GitHub e download installer senza tetto di dimensione — **Basso**

- **Evidenza:** check su `https://api.github.com/repos/{Repository}/releases/latest` con timeout 15 s ma `ReadAsStringAsync` senza cap (`UpdateChecker.cs:189-198`, `UpdateOptions.cs:39`); download installer streamato su disco con timeout 30 minuti ma senza tetto byte né confronto con la dimensione dichiarata dall'API (`WindowsUpdateInstaller.cs:107-141` circa: `total` usato solo per la progress bar).
- **Impatto:** disco pieno / memoria da risposta anomala; richiede compromissione lato GitHub/repo o MITM (TLS presente), quindi basso. Lo SHA256 obbligatorio e l'allowlist host (controlli positivi) impediscono l'esecuzione di contenuto arbitrario: resta solo DoS.
- **Raccomandazione:** cap risposta check (es. 2 MB) e cap download (dimensione dichiarata × margine, o tetto assoluto ragionevole), abort e cancellazione file parziale già presenti da riusare.

### R15 — UDP NLogViewer: nessuna autenticazione/integrità, iniezione di eventi falsi e spoofing mittente — **Basso** (by design, da dichiarare)

- **Evidenza:** qualsiasi datagramma ben formato diventa un entry (`NetworkLogListener.cs:248,268-292`); il "mittente" è solo IP:porta UDP, spoofabile, ed è usato come chiave di riassemblaggio (`NetworkLogListener.cs:61,367-373`). Con bind loopback può iniettare qualsiasi processo locale; con all-interfaces chiunque in LAN.
- **Impatto:** inquinamento della vista live (eventi falsi che nascondono o simulano errori), possibile avvelenamento di export/AI se l'utente analizza quel flusso come genuino. Nessun impatto oltre la sessione.
- **Raccomandazione:** dichiararlo in UI/docs accanto all'opzione all-interfaces; opzionalmente allowlist di IP mittente e marcatura visiva della sorgente non autenticata negli export.

### R16 — Retention di valori distinti illimitata in intern pool e mappe dinamiche anonimizzatore — **Basso**

- **Evidenza:** intern pool cappato a 20.000 **entry** ma non in byte: valori fino a 8 MB/linea possono restare trattenuti (`LogParser.cs:68-77`, linea max `Utf8LineReader.cs:27`); nel watcher/listener il parser vive a lungo. Le mappe dinamiche dell'anonimizzatore (`_dynamicUsers`, `_dynamicCompanies`, `_dynamicEnvironments`, `_emails`, `_dynamicIps`) crescono senza cap per valore distinto (`LogAnonymizer.cs:175-185` circa), a differenza della field cache cappata (`LogAnonymizer.cs:146-147,274-278`). Anche i gruppi Triage accumulano insiemi distinti environment/logger senza tetto e li riversano nel preview AI (`AiAssistant.cs:29-51`).
- **Impatto:** crescita memoria lenta ma illimitata con log/flussi ad alta cardinalità artigianale; soprattutto in live watch lunghi.
- **Raccomandazione:** cap in byte oltre che in conteggio, o eviction; per le mappe pseudonimi, tetto con comportamento dichiarato (oltre il tetto, pseudonimo non stabile ma memoria limitata).

### R17 — Launcher: race sullo squatting della porta e `ALYCE_PORT` non validata in aritmetica bash — **Basso**

- **Evidenza:** il launcher testa la porta libera, poi avvia il server e considera "su" qualsiasi cosa accetti connessioni su quella porta, aprendoci il browser (`packaging/AlyCE-LogAnalyzer.sh:23-27,51-72`): un processo locale che vinca la race (o occupi la porta tra check e bind facendo fallire il server) può far aprire all'utente una pagina attaccante indistinguibile a colpo d'occhio, utile per phishing di file/credenziali. `start_port="${ALYCE_PORT:-5000}"` entra in `$((start_port + offset))` senza validazione numerica (`AlyCE-LogAnalyzer.sh:39,52`): in bash l'espansione aritmetica valuta il contenuto, quindi un valore ambiente artigianale può eseguire comandi nel contesto del launcher — rilevante solo se `ALYCE_PORT` è controllata da terzi (wrapper, `.command` modificato, ambiente condiviso), ma la validazione costa una riga. Valori fuori range producono URL invalidi e 50 tentativi inutili.
- **Raccomandazione:** validare `ALYCE_PORT` come intero 1024–65535 (regex) prima dell'aritmetica; verificare che a rispondere sia proprio AlyCE (es. endpoint/health con token per-avvio di R1, o controllo che il PID avviato sia vivo **e** proprietario del listener) prima di aprire il browser.

### R18 — Parser link Explore: eccezioni su timestamp fuori range/overflow; escape LogQL incompleto per newline — **Basso**

- **Evidenza:** `AbsoluteTime` chiama `DateTimeOffset.FromUnixTimeMilliseconds(ms)` senza range-check: un `from`/`to` numerico estremo in un link incollato solleva `ArgumentOutOfRangeException` non gestita in `ApplyLink` (`GrafanaExploreLink.cs:71-72`, `GrafanaImportDialog.razor:528-537`) — errore di circuito/pagina. `RelativeWindowMinutes` moltiplica senza controllo overflow (`GrafanaExploreLink.cs:183-196`). `EscapeLogQl` escapa solo `\` e `"` (`GrafanaLoki.cs:192`): valori con newline/caratteri di controllo da link o input possono rompere la query LogQL (impatto limitato: query dell'utente stesso verso il suo Grafana; non è injection verso terzi).
- **Raccomandazione:** range-check e try/catch nel parser link (ritornare null), moltiplicazione checked/clampata, escape anche di `\n`/`\r`/controlli o rifiuto dei valori che li contengono.

### R19 — Markdown renderizzato: immagini esterne caricate automaticamente — **Basso**

- **Evidenza:** `SafeMarkdown` neutralizza HTML e schemi pericolosi ma consente `http/https` per le immagini (`SafeMarkdown.cs:18-36,54-60`); è usato per README di lingua caricati dall'utente e anteprima feedback (`Languages.razor`, `Feedback.razor`).
- **Impatto:** un README malevolo può far emettere GET dal browser/WebView verso host esterni (tracking, fingerprint) o verso servizi loopback/LAN (solo GET immagine, risposta non leggibile): SSRF cieco di basso impatto, più privacy che sicurezza.
- **Raccomandazione:** bloccare immagini remote di default (placeholder con click per caricare) o almeno verso host privati/loopback.

### R20 — Export CSV: neutralizzazione formula incompleta (`-` iniziale e spazi leading) — **Basso**

- **Evidenza:** `FormulaStart = "=+@\t\r"` (`LogExport.cs:32,141-149`): manca `-`, e un valore che inizia con spazi seguiti da `=` non viene neutralizzato; alcuni fogli di calcolo interpretano comunque `-2+3+...` o valori con whitespace iniziale come formule.
- **Impatto:** CSV injection quando l'export di un log malevolo viene aperto in Excel/Sheets da chi lo riceve; mitigato dal quoting presente.
- **Raccomandazione:** includere `-` e valutare il primo carattere non-spazio; test con valori `=`, `+`, `-`, `@`, `\t=`, ` =`.

### R21 — Confini di fiducia da dichiarare: path UNC, repository da config, import database — **Info**

- Path UNC passati come argomento/drag&drop/watcher possono innescare connessioni SMB verso host arbitrari (leak hash NTLM su Windows in reti ostili): `MainPage.xaml.cs:109-119` accetta qualsiasi path esistente da argv e lo passa a `LoadFromPathsAsync` (che filtra per estensione, `LogStore.cs:296-332` circa); l'associazione Explorer è corretta (`"%1"` quotato, `setup.iss:88-89` circa). Valutare un avviso per path UNC non richiesti esplicitamente.
- `LogAnalyzer:Updates:Repository` da config finisce senza validazione in URL GitHub API/pagina/issue (`UpdateOptions.cs:55-62`, `UpdateChecker.cs:189`, `IssueLink.cs:122-124,158-161`): chi controlla `appsettings.json` controlla già la cartella di installazione, quindi è solo igiene (validare `owner/name`).
- Import database di configurazione da file fino a 200 MB (`ConfigData.razor:59,82-95`): un `.db` condiviso può sostituire impostazioni inclusi endpoint AI/Grafana; è un'azione esplicita dell'utente, ma un riepilogo pre-import ("questo backup punta AI a X, Grafana a Y") ridurrebbe sorprese. (Parsing SQLite in sé fuori scope qui.)

---

## Controlli positivi verificati

Cose fatte bene, verificate nel codice letto — da non regredire:

- **Bind loopback imposto in codice**, non solo di default: bind non-loopback o non-HTTP rifiutati all'avvio, Kestrel legato esplicitamente all'indirizzo loopback (`Program.cs:10-26`); launcher che imposta `LogAnalyzer__BindUrl=http://127.0.0.1:<porta>` (`AlyCE-LogAnalyzer.sh:57-58`). Servizi scoped per circuito invece che singleton condivisi tra visitatori (`Program.cs:42-55`).
- **Antiforgery attivo** (`Program.cs:135`) e nessun CORS permissivo registrato.
- **UDP:** loopback di default, all-interfaces opt-in e non persistito come default pericoloso (`NetworkLogListener.cs:114-128`, `PreferencesSettings`); cap su mittenti (256), parziali per mittente (4M caratteri), pending (100k); parsing XML con `DtdProcessing.Prohibit` e `XmlResolver = null` (`Log4JXmlParser.cs:48-51` circa) → niente XXE/billion laughs; timestamp fuori range gestiti (`Log4JXmlParser.cs:247` circa); intern cap presente.
- **Grafana:** credenziali solo su HTTPS o HTTP loopback (`GrafanaLoki.cs:98-105`), redirect **non** seguiti (`AllowAutoRedirect = false`, `GrafanaLoki.cs:129`) → la credenziale non viene riproposta a un secondo host; escape LogQL di `\` e `"` e validazione nomi label (`GrafanaLoki.cs:183-197`); datasource uid URL-escaped (`GrafanaLoki.cs:223-224`); snippet d'errore troncato (`GrafanaLoki.cs:374-391`); link Explore parsato senza fetch (`GrafanaExploreLink.cs:22-25`) e BaseUrl ridotto ad authority (`GrafanaExploreLink.cs:55`).
- **AI:** chiave rifiutata su HTTP non-loopback (`AiProvider.cs:55-56`), invio solo dopo `Validate()` (`AiAssistant.cs:64`), preview esatta mostrata prima dell'invio con redazione e campione cappato a 12k caratteri (`AiAssistant.cs:20,29-51`), timeout 2 minuti, chiave mascherata nei messaggi d'errore Gemini (`GeminiChatClient.cs:58` circa), model name URL-escaped (`GeminiChatClient.cs:44`).
- **Update:** URL API hardcoded HTTPS su `api.github.com` (`UpdateChecker.cs:189`), timeout 15 s; installer scaricato solo da host GitHub con controllo anche **dopo** i redirect, SHA256 obbligatorio e verificato con file tenuto aperto in sola lettura fino al lancio, nome file sanificato anti-traversal (`UpdateDownload.cs:15-73`, `WindowsUpdateInstaller.cs:75-94,107-141` circa). Feedback GitHub senza token: si apre il browser su issue precompilata, URL cappato a 7000 caratteri e parametri escaped, `rel="noopener noreferrer"` (`IssueLink.cs:42-45,158-161`, `Feedback.razor:143-149`).
- **Parsing log:** linea massima 8 MB con scarto e ripresa (`Utf8LineReader.cs:27,124-136`), `Utf8JsonReader` streaming senza DOM (profondità JSON di default limitata dal runtime), intern pool cappato (`LogParser.cs:68-77`), guardrail con soglie Warn/Confirm/Block e override disabilitato di default (`LoadEstimate.cs:74-90`, `appsettings.json:17-23`) — il concetto è giusto, è la stima a essere aggirabile (R2). ZIP mai estratto su disco: entry parsate in streaming, niente zip-slip (`LogStore.cs:652-676,1515-1528` circa); temp con nomi GUID e `CreateNew`.
- **Upload:** tetti per file e numero file nel drop (`LoadPanel.razor:299,334,345`), import skin 256 KB / lingue 1 MB / feedback 20 MB con controllo dimensione (`Skins.razor`, `Languages.razor`, `Feedback.razor:248,274-284` circa); paste globale che non intercetta l'incolla nei campi (`download.js:133-149` circa).
- **Regex:** query con limiti lunghezza/profondità/termini e `NonBacktracking` con fallback a timeout 100 ms e conteggio timeout (`LogQuery.cs:89-98,413-424,481-496`); stessa strategia in `MessageRule` (`MessageRule.cs:142-177`); normalizzatore messaggi senza regex e con cap 400 caratteri (`MessageNormalizer.cs:19`).
- **Rendering:** Blazor escapa di default; `SafeMarkdown` con `DisableHtml()` e allowlist schemi link/immagini inclusa gestione offuscamenti (`SafeMarkdown.cs:18-60`); export CSV con quoting e neutralizzazione formula (quasi completa, vedi R20).
- **CLI/associazione file:** verb Explorer solo "Open with" senza rubare l'associazione `.log`, path quotato `"%1"`, installazione per-utente (`setup.iss:72-89` circa); CLI anonymize con piano preventivo anti-sovrascrittura, `--force`/`--in-place` espliciti, scrittura su temp + move atomico (`AnonymizeCommand.cs:186-246` circa); argomenti GUI filtrati per esistenza ed estensione (`MainPage.xaml.cs:109-119`, `LogStore.cs:296-332`).
- **Watcher file:** chunk e pending cappati (4 MB/chunk, 16 chunk/poll, 8 MB pending: `LogWatcher.cs:26-36`), polling invece di watcher OS.

## Non verificato / limiti dell'audit

- Nessuna esecuzione: sfruttabilità effettiva di R1 nei browser correnti (PNA, protezioni framework .NET 10 su negotiate/WebSocket, `frame-ancestors` di default) va provata con test mirati; se il framework blocca già l'upgrade cross-origin, R1 scende ma restano rebinding con `AllowedHosts: "*"` e accesso di altri utenti locali.
- Comportamento di `ZipArchive` con `entry.Length` dichiarato mendace e con entry duplicate oltre quanto letto in `LogStore` (R6).
- Cap di risposta interni agli SDK OpenAI/Anthropic e loro gestione redirect/header (R13); comportamento esatto di rimozione header su redirect cross-host per gli header custom.
- MAUI/WebView: navigazione verso link esterni, permessi WebView2 e gestione download non auditati in profondità (fuori dal perimetro rete/input qui assegnato, salvo associazione `.log`).
- Dipendenze (Radzen, Markdig, SDK AI, SQLite) non auditata per CVE: versioni lette in `LogAnalyzer.csproj`/`LogAnalyzer.Core.csproj` (net10.0) ma nessun controllo advisory eseguito.
- Storage segreti a riposo, database di configurazione e installer: fuori scope, citati solo dove incrociano rete/input.

## Area S — Segreti, update/installer, privacy

- Repo: `gianpaoloi/AlyCE_LogAnalyzer`, ref `f0fe1474e2f64ad5242d58fa63d597a202bc9755` (main@f0fe147), 2026-12-30.
- Metodo: lettura codice solo via connector GitHub (`search_code`/`get_file_contents`). Nessun clone, build, esecuzione o exploit. Numeri di riga dal contenuto restituito dal connector.
- Threat model: app desktop locale per-utente (MAUI/Windows) + web host loopback (Linux/macOS/Windows); attaccanti considerati: altro utente/processo locale (stesso utente ≠ stesso livello di fiducia solo in parte), furto di file/backup/home, server update o account GitHub compromesso, MITM di rete, provider AI/Grafana malevolo o compromesso, file di configurazione/DB importato da terzi.
- Sintesi: la postura è sopra la media (keyring OS, hash update obbligatorio, host allowlist, niente telemetria). I rischi residui sono concentrati in: (1) assenza di firma Authenticode/pinning nell'update — la fiducia è interamente nell'account GitHub e in una repository configurabile/importabile; (2) fallback `dp1:` con chiavi in chiaro su Linux/macOS segnalato solo nel log; (3) invio AI senza anteprima di default e redazione stretta; (4) feedback con log importato non redatto verso issue pubblica.

Conteggi: Critico 0 · Alto 1 · Medio 5 · Basso 4 · Info 0 (controlli positivi in sezione separata).

---

## S1 — Update: nessuna firma/pinning; fiducia totale in account GitHub e repository configurabile/importabile
- **Severità proposta:** Alto
- **Evidenza:**
  - Hash atteso dalla stessa sorgente dell'URL: digest asset API GitHub o blocco hash nelle release notes — `LogAnalyzer.Core/Services/Updates/GitHubReleaseParser.cs:67-69`, `:106-112`, `:120-135`. Nessuna verifica Authenticode/publisher in `WindowsUpdateInstaller.cs` (intero file) né `SignTool` in `LogAnalyzer.Maui/installer/setup.iss` (assente).
  - Repository di update modificabile da UI (`LogAnalyzer.Core/Components/Pages/ConfigUpdates.razor`, campo `_repository` + `Updates.Configure(...)`), persistita nel DB (`UpdateChecker.cs:96-135`, chiave `updates.options`), quindi trasportata da export/import DB (vedi S6); da `appsettings` senza validazione di formato (`UpdateOptions.cs:55,62` — la validazione `IsValidRepository` è applicata solo al valore salvato in DB, `UpdateChecker.cs:110`).
  - Esecuzione silenziosa per-utente: `WindowsUpdateInstaller.cs:30-31` (`/SILENT /NOCANCEL … /UPDATED=1`), `setup.iss:37` (`PrivilegesRequired=lowest`).
  - `InstallAsync` non riverifica che la versione sia più recente (il controllo `IsNewerThan` è solo in `UpdateChecker.cs`, `FetchAsync`): la garanzia anti-downgrade dipende dal chiamante UI.
- **Impatto:** chi compromette l'account/repo GitHub del maintainer, o convince l'utente a importare un DB / modificare la repository di update (social engineering, "configurazione aziendale" preconfezionata), ottiene esecuzione di codice arbitrario come l'utente al primo click su "aggiorna", con hash e URL coerenti tra loro. Lo stesso vale per il canale feedback, che usa la stessa repository (`Feedback.razor:396,424`).
- **Sfruttabilità:** server update/account compromesso = diretta (serve solo che l'utente accetti l'update, comportamento atteso). MITM puro = no (TLS + hash + allowlist host, vedi controlli positivi). Altro utente locale = no.
- **Raccomandazione:** firmare installer ed exe (Authenticode, anche Azure Trusted Signing) e verificare in `WindowsUpdateInstaller` firma valida + publisher atteso prima di `Process.Start`; in alternativa/almeno: pinnare la repository per l'installazione (repository personalizzata solo per il controllo, non per l'install), avviso esplicito e conferma quando la repository differisce dal default o cambia via import; validare `Repository` anche in `FromConfiguration`; riverificare `IsNewerThan` dentro `InstallAsync`.
- **Stato:** verificato (assenza firma/pinning nel codice letto; firma effettiva del binario pubblicato non verificata — fuori scope, nessun download).

## S2 — Setup scarica ed esegue il bootstrapper WebView2 senza hash né verifica firma
- **Severità proposta:** Medio
- **Evidenza:** `setup.iss:120` URL `https://go.microsoft.com/fwlink/p/?LinkId=2124703`; `setup.iss:251` `DownloadTemporaryFile(WebView2BootstrapperUrl, WebView2BootstrapperFile, '', @OnDownloadProgress)` — terzo parametro (SHA256 atteso in Inno Setup) vuoto; `setup.iss:263-264` esecuzione `/silent /install`. Avviene anche in installazioni silenziose/winget (`PrepareToInstall`, commento `setup.iss:110-112`).
- **Impatto:** l'integrità del codice eseguito durante l'installazione dipende solo da TLS verso Microsoft e dal redirect fwlink; un MITM con CA fidata (proxy aziendale compromesso) o compromissione del canale di download sostituisce il bootstrapper.
- **Sfruttabilità:** MITM con certificato fidato / compromissione lato Microsoft: possibile; MITM ordinario: no. Nota: il bootstrapper è evergreen, quindi un hash pinnato va aggiornato — la verifica firma Authenticode (publisher Microsoft) in Pascal Script o il passaggio alla dipendenza winget già dichiarata (`winget/manifests/TeamSystem.AlyCELogAnalyzer.installer.yaml`, `Microsoft.EdgeWebView2Runtime`) sono le vie praticabili.
- **Raccomandazione:** verificare la firma Authenticode del file scaricato prima di `Exec` (o distribuire il runtime come dipendenza e rimuovere il download da Setup); documentare il comportamento in winget-readme.
- **Stato:** verificato nel codice; semantica del parametro hash di `DownloadTemporaryFile` da documentazione Inno (non rieseguita).

## S3 — Fallback `dp1:` su Linux/macOS: chiavi Data Protection in chiaro a riposo, avviso solo nel log
- **Severità proposta:** Medio
- **Evidenza:**
  - `KeyringSecretProtector.cs:54-62` (fallback `dp1:` se keyring irraggiungibile), `:95-103` (warning una tantum solo su `ILogger`); nessuna superficie UI che mostri lo stato di protezione del segreto salvato.
  - Web host: `LogAnalyzer/Program.cs:89-91` usa `IDataProtectionProvider` di default senza `AddDataProtection().PersistKeysTo…/ProtectKeysWith…`: su Linux/macOS il key ring di default ASP.NET Core è XML non cifrato nella home (`~/.aspnet/DataProtection-Keys`), come riconosciuto in `KeyringSecretProtector.cs:24-25`. Su Windows le chiavi sono DPAPI-protette; MAUI usa DPAPI `CurrentUser` diretto (`LogAnalyzer.Maui/Services/DpapiSecretProtector.cs:15-16`).
  - I valori `dp1:`/legacy vivono nel DB app (`AiSettingsStore.cs:9,23-26`; token Grafana in DB, cookie in localStorage del browser: `GrafanaPresetStore.cs:24,125-129,211-213`). DB + home (backup, sync, furto laptop non cifrato) = segreti in chiaro. Anche i valori legacy senza prefisso restano apribili finché la migrazione `TryReseal` non riesce (`KeyringSecretProtector.cs:74-78,86-93`).
  - Unico purpose Data Protection per tutti i segreti: `DataProtectionSecretProtector.cs:15` (`"AlyCE.GrafanaSignIn"` usato anche per chiavi AI) — nessuna separazione di contesto.
- **Impatto:** in ambienti headless/container/SSH senza keyring (scenario plausibile per il web host Linux) l'utente crede la chiave "cifrata" ma è recuperabile da chiunque legga home+DB; l'avviso è in un file di log a livello Error di default (`LogAnalyzer/appsettings.json`: `Log.Level=Error`) — il warning del fallback potrebbe non essere nemmeno registrato.
- **Sfruttabilità:** altro utente locale: limitata dai permessi home (0600 tipici); furto file/backup/home: diretta. Processo stesso utente: già equivalente.
- **Raccomandazione:** mostrare in UI (pagina AI/Grafana) lo stato "protetto da keyring / fallback non cifrato a riposo" con icona persistente; rifiutare il salvataggio o chiedere conferma esplicita al primo fallback; alzare il warning sopra la soglia di log di default; purpose separati per AI e Grafana; valutare `ProtectKeysWithDpapi`/cifratura chiavi dove disponibile.
- **Stato:** verificato nel codice; percorso/permessi reali del key ring di default su Linux/macOS non verificati su macchina reale (comportamento noto ASP.NET Core, dichiarato anche nei commenti del repo).

## S4 — Invio AI: anteprima disattivata di default e redazione stretta
- **Severità proposta:** Medio
- **Evidenza:**
  - `SessionState.cs` (via search): `AiReview` "Off by default: the request is sent as built … and its text is not shown"; i pannelli inviano subito se review off (es. `AiExplainPanel.razor`, `Home.razor`, `Triage.razor`, `LogDetail.razor`, `Explorer.razor`, `QueryAiAssist.razor` — frammenti da `search_code`). Contraddice l'assunzione in `AiRedactor.cs:261-265` ("the user reads the exact text in the preview before anything is sent").
  - `AiRedactor.cs:268-276`: solo email, IPv4, `Bearer …`, e coppie `password|passwd|pwd|secret|token|api[_-]?key|apikey|authorization|connection[_-]?string` con valore `[^\\s\",;&}]+`. Non copre: JWT nudi, chiavi AWS/GCP/GitHub (`ghp_…`, `sk-…` fuori da coppia chiave=valore), chiavi private PEM, `Basic …`, header `Cookie:`/`Set-Cookie:`/session id, URL con credenziali o `?token=`, password quotate con spazi (troncate al primo spazio, resto in chiaro), connection string oltre il primo `;`, IPv6, hostname/username/percorsi, CF/IBAN/carte. La redazione è sempre applicata (non opt-in) nei flussi che costruiscono `AiPreview` (`AiLogAnalysis.cs`, `AiFeatures.cs`, `AiAssistant.cs` via search) — positivo — ma è l'unica barriera quando l'anteprima è off.
- **Impatto:** log di produzione (il caso d'uso dell'app) inviati a un provider esterno possono contenere segreti/PII non mascherati senza che l'utente veda il testo esatto; in ambito aziendale è una possibile violazione di policy/GDPR.
- **Sfruttabilità:** non è un attacco remoto: è disclosure accidentale indotta dal default. Il provider riceve comunque ciò che l'utente chiede di spiegare (consenso all'azione, non al contenuto esatto).
- **Raccomandazione:** anteprima attiva di default almeno alla prima richiesta per provider/sessione (opt-out consapevole, persistito con avviso); ampliare le regole (JWT, prefissi noti di chiavi, PEM, Basic/Cookie, credenziali in URL, valori quotati) con test; mostrare conteggio redazioni anche a review off; valutare integrazione con l'anonymizer esistente (`LogAnonymizer`) prima dell'invio.
- **Stato:** verificato (default e regole); elenco flussi AI completo non verificato file per file — basato su `search_code` di `AiRedactor`/`AiReview`.

## S5 — Feedback: log importato non redatto verso issue GitHub pubblica; ambiente incluso di default
- **Severità proposta:** Medio
- **Evidenza:** `Feedback.razor:268-355` importa fino a 60.000 caratteri (`ImportMaxChars`, riga ~250) di un file di log — il dialog parte dalla cartella dei log dell'app (`:296-305,358-359`) — e lo inserisce in Details senza passare da `AiRedactor` (nessuna occorrenza nel file); `_includeEnvironment = true` di default (`:238` circa, campo `_includeEnvironment`); invio via URL precompilata `IssueLink.Build` (`IssueLink.cs:57-79,157-161`) verso `Updates.Options.Repository` (`Feedback.razor:396,424`). Mitigazioni reali: testo visibile nell'editor, submit manuale su GitHub, `MachineInfo.cs:171-207` esclude nome macchina/utente/percorsi, footer con OS/installazione/architettura/cultura/ora locale.
- **Impatto:** un log applicativo a livello Error può contenere percorsi con username, hostname interni, URL Grafana/provider, messaggi di eccezione con dati cliente; pubblicato in issue pubblica è irreversibile (indicizzazione/copie). L'utente medio non rilegge 60k caratteri.
- **Sfruttabilità:** disclosure accidentale; aggravata se la repository è stata cambiata/importata (S1/S6) — il report va a terzi senza che la UI lo evidenzi.
- **Raccomandazione:** applicare `AiRedactor` (o anonymizer) all'import con conteggio mostrato e possibilità di vedere l'originale solo in locale; avviso esplicito "l'issue è pubblica" prima dell'apertura del browser; mostrare la repository di destinazione nel pulsante; valutare ambiente opt-in per le feature request.
- **Stato:** verificato.

## S6 — Export/import DB: trasporta configurazione sensibile senza avvisi né diff
- **Severità proposta:** Medio
- **Evidenza:** `ConfigData.razor:63-110` export/import dell'intero DB (`AppDatabase.cs:208-215` `VACUUM INTO`, `:226-252` import con controlli solo di formato/versione). Il DB contiene: provider AI con segreti protetti e BaseUrl (`AiSettingsStore.cs:9`), token Grafana protetto e BaseUrl (`GrafanaPresetStore.cs:125-128`), `updates.options` inclusa repository (`UpdateChecker.cs:96-135`), storico uso AI. Nessuna schermata che elenchi cosa cambia né avviso che l'export contiene segreti (anche se protetti) e configurazione di rete.
- **Impatto:** (a) import di un DB ricevuto da terzi ("usa la mia configurazione") ripunta update/AI/Grafana verso endpoint attaccante: al successivo update o invio AI con chiave reinserita, esecuzione codice o esfiltrazione chiave/log (catena con S1). (b) export condiviso/backup non cifrato espone metadati e, su Linux/macOS con `dp1:` o chiavi DP nella stessa home, i segreti stessi (S3); i token `kr1:` sono invece inutili fuori dal keyring (positivo).
- **Sfruttabilità:** richiede azione utente (import/export), ma senza segnali di rischio nella UI.
- **Raccomandazione:** all'import, diff delle impostazioni sensibili (repository update, BaseUrl AI/Grafana) con conferma; escludere o azzerare `updates.options` e i segreti dall'export di default (opzione esplicita per includerli); avviso "il file contiene configurazione e segreti protetti: trattalo come una password".
- **Stato:** verificato; testo localizzato di intro/backup (`config.data.*`) non letto — potrebbe contenere già un avviso generico.

## S7 — Keyring: segreti orfani mai cancellati a rotazione/rimozione
- **Severità proposta:** Basso
- **Evidenza:** `IKeyringBackend` ha solo `TryStore`/`TryLookup`, nessuna delete (`KeyringSecretProtector.cs:11-21`); ogni `Protect` crea un nuovo GUID (`:56`) senza rimuovere il precedente; rimozione provider (`AiSettingsStore.cs:205-221`) e "forget Grafana" toccano solo DB/localStorage. Keychain: nessun `kSecAttrAccessible` esplicito (`KeychainKeyringBackend.cs:73-103`, default del sistema); libsecret: schema/label fissi (`LibSecretKeyringBackend.cs:179-188`). Positivo: segreto mai su command line, P/Invoke diretto in entrambi i backend.
- **Impatto:** vecchie chiavi AI/token restano nel keyring a tempo indeterminato anche dopo rotazione o rimozione dall'app; chi accede al keyring sbloccato (processo stesso utente, backup keychain) le recupera tutte.
- **Raccomandazione:** aggiungere `TryDelete` ai backend (SecItemDelete già usato in `KeychainKeyringBackend.cs:28`; `secret_password_clear_sync` per libsecret) e chiamarla su rotazione/rimozione/forget e dopo `TryReseal` riuscito; impostare esplicitamente l'accessibilità Keychain desiderata.
- **Stato:** verificato.

## S8 — Client AI segue i redirect: header API key personalizzati non rimossi cross-host
- **Severità proposta:** Basso
- **Evidenza:** `AiChatClientFactory.cs:29` `SharedHttp = new HttpClient()` (redirect automatici, handler di default); chiave in header personalizzato `x-goog-api-key` (`GeminiChatClient.cs:50`) e presumibilmente `x-api-key` via SDK Anthropic (`AiChatClientFactory.cs:44-53`). .NET rimuove `Authorization` sui redirect cross-host, non gli header custom. Contrasto: Grafana disabilita i redirect (`GrafanaLoki.cs:128-130`, `AllowAutoRedirect=false`) e l'updater riverifica l'host finale (`WindowsUpdateInstaller.cs:114-118`).
- **Impatto:** un endpoint provider/gateway compromesso o un BaseUrl ostile che risponde 307/308 verso terzi riceve la chiave in chiaro all'host di destinazione.
- **Sfruttabilità:** richiede controllo/compromissione dell'endpoint configurato o MITM con CA fidata; non sfruttabile da MITM ordinario (TLS). La chiave va comunque all'endpoint configurato per design.
- **Raccomandazione:** handler con `AllowAutoRedirect=false` per le chiamate AI (gestire 3xx come errore di configurazione), come già fatto per Grafana.
- **Stato:** verificato per Gemini/factory; comportamento SDK Anthropic/OpenAI sui redirect non verificato.

## S9 — Logging: catena eccezioni provider e authority URL possono contenere segreti
- **Severità proposta:** Basso
- **Evidenza:** `AiAssistant.cs:191-205` logga a Debug l'intera catena `Type: Message` senza redazione della chiave (a differenza di `AiProvider.cs` `Clean`, che rimuove solo la chiave esatta se ≥4 caratteri, e `GeminiChatClient.cs:57-58`); `AiAssistant.cs:179-185` e `AiProvider.cs` `Compose` includono `uri.GetLeftPart(UriPartial.Authority)`, che comprende eventuali userinfo `user:password@` nel BaseUrl. File log accanto all'exe, retention 14 giorni, livello Error di default (`FileLoggerProvider.cs:55-63`, appsettings) — Debug/Information normalmente fuori, ma il file è pensato per essere allegato ai feedback (S5).
- **Impatto:** segreti finiti in messaggi SDK o in BaseUrl con credenziali possono persistere nel log e uscire con un feedback.
- **Raccomandazione:** applicare la stessa `Clean`/redazione alla catena loggata; usare `uri.Host` (+porta) invece dell'authority; rifiutare BaseUrl con userinfo in `AiSettings.Validate()` (`AiProvider.cs:48-56`, oggi controlla solo schema/https-se-chiave).
- **Stato:** verificato; nessun log diretto di chiavi/token trovato nelle occorrenze `LogInformation/LogWarning/LogError/LogDebug` cercate.

## S10 — Update: directory temporanea prevedibile, nessun cap di dimensione, handle verificato rilasciato presto
- **Severità proposta:** Basso
- **Evidenza:** `WindowsUpdateInstaller.cs:46-47` `%TEMP%\AlyCE-LogAnalyzer-update` fissa; `:102-105` `TryClear` (delete ricorsiva) + `CreateDirectory` + `FileMode.Create` senza controllo reparse point/junction; download senza limite di byte (`:131-142`, `InstallerSize` usato solo per la progress bar); handle verificato `FileShare.Read` rilasciato al ritorno di `StartAsync` dopo ~3s (`:91-94,198-231`), mentre Setup può ancora leggere il payload.
- **Impatto:** un processo dello stesso utente può pre-piantare una junction per far scrivere/cancellare fuori dalla temp, riempire il disco con un download abnorme (release compromessa), o tentare la sostituzione del file dopo il rilascio dell'handle. Tutti scenari "stesso utente", che ha già esecuzione di codice: valore soprattutto difensivo/robustezza.
- **Raccomandazione:** directory temporanea casuale per-download con ACL esplicita e rifiuto se reparse point; cap dimensione (es. `InstallerSize` × margine o limite assoluto); mantenere l'handle fino a uscita/chiusura app o verificare Authenticode (S1) rendendo la sostituzione irrilevante.
- **Stato:** verificato nel codice; comportamento junction di `Directory.Delete(recursive)` non verificato sperimentalmente.

---

## Controlli positivi verificati

**Segreti**
- Windows desktop: DPAPI `CurrentUser`, nessun entropy ma scope corretto; errori → null, mai plaintext (`DpapiSecretProtector.cs:15-30`). `AiSettingsCodec.Seal` ritorna null se la cifratura fallisce: "a plain-text key is never the fallback" (`AiSettingsStore.cs:18-32`).
- macOS Keychain e Linux libsecret via P/Invoke diretto, segreto mai su command line/log; nel DB solo riferimento opaco `kr1:<guid>` (`KeyringSecretProtector.cs:36-62`, backend citati in S7). Migrazione automatica legacy/`dp1:` → keyring alla lettura (`AiSettingsStore.cs:113-127`, `GrafanaPresetStore.cs:99-103`).
- Cookie di sessione Grafana non nel DB ma in localStorage, comunque protetto (`GrafanaPresetStore.cs:17-24,125-129`); token/cookie mai loggati nelle occorrenze cercate; messaggi d'errore AI rimuovono la chiave esatta (`AiProvider.cs` `Clean`, `GeminiChatClient.cs:57-58`).
- Credenziali solo su HTTPS o loopback HTTP, sia AI (`AiProvider.cs:50-56`) sia Grafana (`GrafanaLoki.cs:98-107`); Grafana: redirect disabilitati, token Bearer o cookie `grafana_session` con precedenza token (`GrafanaLoki.cs:57-80`).

**Update/installer**
- Hash SHA256 obbligatorio: senza digest valido niente download/esecuzione (`WindowsUpdateInstaller.cs:80-84`); verifica su handle aperto `FileShare.Read` (anti-swap tra check e lancio, `:88-94,159-184`); mismatch → file cancellato.
- Allowlist host `github.com`/`githubusercontent.com` con controllo label intera (niente `evil-github.com`), https obbligatorio, riverifica dopo redirect (`UpdateDownload.cs:15-37`, `WindowsUpdateInstaller.cs:75-78,114-118`).
- `SafeFileName`: strip path con entrambi i separatori, caratteri invalidi Windows, `.`/`..` → fallback (`UpdateDownload.cs:51-73`); selezione asset solo `.exe`, preferenza "setup" (`GitHubReleaseParser.cs:79-104`); draft rifiutati (`:45-46`).
- Inno Setup: per-user senza UAC (`setup.iss:27,37`), `SetupMutex` anti-concorrenza winget/update (`:46`), associazione `.log` solo "Open with" in HKCU con comando quotato `"%1"` (`:84-89`), PATH utente idempotente e rimosso in uninstall (`:82-83,179-215`), marker `install-channel.txt` con valori whitelist in lettura (`setup.iss:148-159`, `InstallInfo.cs` `ParseChannelMarker`), AppMutex deliberatamente assente con motivazione documentata (`setup.iss:49-52`).
- Manifest winget nel repo: URL GitHub ufficiale, `InstallerSha256` presente, `Scope: user`, switch `/WINGET=1`, dipendenza WebView2 dichiarata (`winget/manifests/TeamSystem.AlyCELogAnalyzer.installer.yaml`).
- `setup-winget.ps1`: scarica l'installer pubblicato, ne calcola SHA256 e lo incrocia con le release notes bloccando in caso di mismatch (righe 213-249); owner/repo derivati dal remote con validazione formato versione (righe 117-149); nessuna esecuzione del file scaricato. `set-version.ps1`: nessun download/esecuzione di codice remoto trovato (solo git/gh e edit file; grep su Invoke-*/Start-Process negativo).

**Privacy**
- Nessuna telemetria/analytics/crash-reporting trovata: ricerche `Sentry`, `telemetry|ApplicationInsights|analytics` (sintassi OR non supportata dal search: esito da prendere con cautela) e inventario `new HttpClient` = 11 occorrenze, tutte riconducibili a update check/download, AI, Grafana (più test). **Non verificato** in modo esaustivo su tutto il codice (dipendenze NuGet incluse).
- Inventario uscite di rete: (1) update check GitHub ogni 6h di default, User-Agent con versione, nessun dato utente oltre IP — disattivabile (`UpdateOptions.cs:23,33`, `UpdateChecker.cs:70-79,189`; `LogAnalyzer.Maui/appsettings.json` `Updates.Enabled=true`); consenso implicito, nessuna prompt al primo avvio trovata. (2) AI: solo su azione utente, testo redatto (S4), chiave all'endpoint configurato. (3) Grafana: solo su azione utente, query LogQL + credenziale all'istanza configurata. (4) Feedback: nessuna POST dell'app, URL precompilata nel browser, submit manuale (`IssueLink.cs:25-38`); `MachineInfo` esclude nome macchina/utente/percorsi. (5) Setup: download WebView2 (S2).
- Storico uso AI solo locale nel DB (conteggi token/modello/provider, `AiUsageStore.cs:24-39,79-101`), nessun invio.
- Web host vincolato a loopback HTTP con rifiuto di bind non-loopback (`LogAnalyzer/Program.cs:10-26`) — rilevante perché senza autenticazione espone segreti/configurazione a chi raggiunge la porta; resta esposto ad altri processi/utenti locali e a siti web via browser (DNS rebinding/CSRF su loopback: fuori scope, da incrociare con l'audit rete).

## Non verificato / limiti
- Firma Authenticode effettiva degli artefatti pubblicati, contenuto release workflow, dipendenze NuGet e loro telemetria, comportamento runtime keyring/DP su macchine reali, testi localizzati UI (`config.data.*`, hint review AI), flussi AI secondari (chat libera/query assist) letti solo via frammenti search.
- Ricerche `search_code` con `OR` hanno restituito 0 risultati anche dove attesi: le assenze dichiarate si basano su ricerche singole e inventario HttpClient, non su scansione completa del repo.

## Area D — Dipendenze/supply chain e dati locali

- Repo: `gianpaoloi/AlyCE_LogAnalyzer`, ref `f0fe1474e2f64ad5242d58fa63d597a202bc9755` (main@f0fe147), data audit 2026-12-30.
- Metodo: lettura codice solo via connector GitHub (`search_code`/`get_file_contents`); nessun clone, build, esecuzione o exploit. Numeri di riga dai file letti integralmente; dove l'evidenza viene da `search_code` è indicato come snippet.
- Vulnerabilità pacchetti: ricerca web 2026-12-30 su GitHub Advisory Database / annunci Microsoft / NuGet e fonti secondarie citate. Senza restore (vietato dal metodo) il grafo transitivo **non è verificabile** dal repo: nessun lock file presente (vedi D4). "Nessuna CVE trovata" significa nessuna advisory emersa dalle ricerche indicate, non garanzia di assenza.
- Threat model: app desktop locale (MAUI/WebView2, web host loopback Linux/macOS), log/README/config importati potenzialmente malevoli, supply chain (NuGet, Actions, installer, updater).

## Tabella pacchetti NuGet (PackageReference diretti, tutti i .csproj)

Nessun `Directory.Packages.props`, `Directory.Build.props`, `nuget.config`, `global.json`, `packages.lock.json`, `.github/dependabot.yml` nel repo (verificato: get_file_contents 404 + search_code filename: 0 risultati). Target `net10.0` ovunque; MAUI `net10.0-windows10.0.19041.0`.

| Progetto | Pacchetto | Versione | Note / advisory al 2026-12-30 |
|---|---|---|---|
| LogAnalyzer.Core, LogAnalyzer, LogAnalyzer.Maui | Radzen.Blazor | 11.0.5 | Nessuna CVE propria trovata; molto indietro (13.8.2 del 2026-12-23, fonte: release radzenhq/radzen-blazor). Transitive non verificabili (D4) |
| LogAnalyzer.Core | Markdig | 1.1.3 | **CVE-2026-158274 / GHSA-q6p6-p5c4-4wcc, DoS, fix 1.7.0** (D2) |
| LogAnalyzer.Core | Microsoft.Extensions.Logging | 10.0.0 | Servicing Dec 2026 è 10.0.16; nessuna CVE specifica per questo pacchetto verificata (D3) |
| LogAnalyzer.Core, LogAnalyzer.Maui | Microsoft.Extensions.Validation | 10.0.16 | Già alla versione fix di CVE-2026-136568 (GHSA-rqwp-67g9-2w53) |
| LogAnalyzer.Core | Microsoft.Agents.AI | 1.28.0 | Nessuna CVE NuGet trovata. Il furto credenziali Nov 2026 riguardava il pacchetto Python `agent-framework` 1.26.1/1.26.2 su PyPI, non il NuGet (fonte secondaria, 2026-11-28); 1.29.0 uscito 2026-12-07 |
| LogAnalyzer.Core | Microsoft.Extensions.AI.OpenAI | 10.11.1 | Nessuna CVE trovata |
| LogAnalyzer.Core | OpenAI | 2.15.0 | Nessuna vulnerabilità nota (scan ReversingLabs su 2.15.0) |
| LogAnalyzer.Core | Anthropic | 13.13.0 | Nessuna advisory NuGet trovata (le advisory Anthropic 2026 sono per SDK npm/pip) |
| LogAnalyzer.Core | Microsoft.Data.Sqlite | 10.0.14 | Transitivo SQLitePCLRaw bundle 2.1.13 / SQLite 3.53.3 secondo fonte secondaria; CVE-2025-6965 (SQLite <3.50.2) non applicabile a quel bundle. Servicing corrente 10.0.16 |
| LogAnalyzer.Maui | Microsoft.Maui.Controls | `$(MauiVersion)` | **Non pinnata nel repo**: viene dal workload installato in CI (D4/D7) |
| LogAnalyzer.Maui | Microsoft.AspNetCore.Components.WebView.Maui | `$(MauiVersion)` | Idem |
| LogAnalyzer.Maui | Microsoft.Extensions.Logging.Debug | 10.0.0 | Come Logging (D3) |
| LogAnalyzer.Maui | System.Security.Cryptography.ProtectedData | 10.0.0 | Come sopra (D3) |
| LogAnalyzer.Tests | Microsoft.NET.Test.Sdk | 17.14.1 | Solo test/CI. CVE-2026-105544 riguarda SDK/VSTest CLI, fix SDK 10.0.115+ (banda 1xx) |
| LogAnalyzer.Tests | xunit / xunit.runner.visualstudio | 2.9.3 / 3.1.4 | Solo test; nessuna CVE trovata |
| LogAnalyzer.Benchmarks | BenchmarkDotNet | 0.15.8 | Solo benchmark, non shippato; nessuna vulnerabilità registrata (Vulert, agg. 2026-12-28) |
| LogAnalyzer.Cli | — | — | Solo ProjectReference a Core |

Fonti web (consultate 2026-12-30): GitHub Advisory Database GHSA-q6p6-p5c4-4wcc (Markdig, pubbl. 2026-12-23) https://github.com/advisories/GHSA-q6p6-p5c4-4wcc ; GHSA-jhxf-6qff-p2jg / CVE-2026-128145 (System.Text.Json/runtime 10.0.0–10.0.15 → 10.0.16, advisory Microsoft 2026-12-08) https://github.com/advisories/GHSA-jhxf-6qff-p2jg e https://github.com/dotnet/announcements/issues/527 ; CVE-2026-136568 (Validation/runtime → 10.0.16); CVE-2026-133285 (ZIP DoS runtime → 10.0.16, via OSV); release Radzen 13.8.2 2026-12-23.

---

## Finding

### D1 — XSS via GenericAttributes di Markdig in SafeMarkdown (README lingua importato, anteprima Feedback)
- **Severità proposta: Alto**
- Evidenza: `LogAnalyzer.Core/Services/SafeMarkdown.cs:18-21` pipeline `UseAdvancedExtensions().DisableHtml()` senza rimuovere `GenericAttributesExtension`; filtro successivo solo su `href|src` (`SafeMarkdown.cs:24,43-52`). Output inserito come markup: `Languages.razor` snippet `@((MarkupString)RenderReadme(...))`, `Feedback.razor:70` `@((MarkupString)SafeMarkdown.ToHtml(_details))`, `MarkdownViewer.razor:15,34`. Il README di una lingua custom è caricabile da file (`Languages.razor` UploadReadme, max 1 MB, `ValidateReadme` controlla solo vuoto/lunghezza/NUL, `LanguageCatalog.cs:149-155`) e salvato in DB (`language_readme`).
- Impatto: `UseAdvancedExtensions()` include GenericAttributes, che scrive attributi arbitrari `{name=value}` nel tag renderizzato (comportamento documentato/fonte esterna 2026: es. `![x](https://a/404){onerror=alert(1)}` → stored XSS; `DisableHtml` non lo blocca perché non è HTML grezzo). Script eseguito nel contesto WebView/Blazor dell'app, con accesso JS-interop e alle API locali dell'host (in MAUI: bridge nativo; nel web host: sessione loopback). Test esistenti (`SafeMarkdownTests.cs`) coprono HTML grezzo e schemi `javascript:`/`data:` ma **non** generic attributes.
- Sfruttabilità: richiede che l'utente importi/apra un README lingua (o incolli markdown in Feedback) fornito da terzi — scenario realistico per file di lingua condivisi; nessuna interazione oltre l'apertura dell'anteprima se si usa `onerror` su immagine.
- Raccomandazione: rimuovere l'estensione (`builder.Extensions.TryRemove<GenericAttributesExtension>()`) o elencare esplicitamente le sole estensioni necessarie; aggiungere test con `{onerror=...}`, `{onclick=...}` su img/link/heading; valutare sanitizer HTML come difesa in profondità.
- Stato: **verificato** nel codice; comportamento Markdig da fonte esterna, non eseguito (metodo vieta build/esecuzione).

### D2 — Markdig 1.1.3 vulnerabile a CVE-2026-158274 (DoS algoritmico)
- **Severità: Medio**
- Evidenza: `LogAnalyzer.Core/LogAnalyzer.Core.csproj:13` `Markdig 1.1.3`; uso con `UseAdvancedExtensions()` (`SafeMarkdown.cs:19`), condizione citata dall'advisory (AutoLinkParser, complessità quadratica con molti candidati `http`/`www`/`mailto` in un paragrafo). GHSA-q6p6-p5c4-4wcc, CVSS 4.0 6.9 / 3.1 5.3, pubbl. 2026-12-23, fix **1.7.0**.
- Impatto/sfruttabilità: README importato (≤256 KB salvato) o testo Feedback con molti autolink → CPU elevata/blocco UI locale. Solo DoS locale, nessun dato compromesso.
- Raccomandazione: aggiornare Markdig ≥1.7.0 (insieme a D1) e aggiungere un limite di dimensione/tempo al rendering anteprima.
- Stato: **verificato** (versione + advisory ufficiale GitHub).

### D3 — Runtime/pacchetti Microsoft 10.0.x non allineati al servicing di sicurezza Dec 2026 (10.0.16), SDK non pinnato
- **Severità: Medio**
- Evidenza: `Microsoft.Extensions.Logging 10.0.0` (Core csproj:15), `Logging.Debug 10.0.0` e `ProtectedData 10.0.0` (Maui csproj:62,65), `Microsoft.Data.Sqlite 10.0.14` (Core:23); solo `Validation` è a 10.0.16. CI/release usano `dotnet-version: 10.0.x` (`ci.yml:34,55`, `release.yml:118`) e nessun `global.json`: la versione SDK/runtime self-contained shippata dipende da quando gira la release.
- Impatto: l'aggiornamento .NET Dec 2026 (10.0.16) corregge tra l'altro CVE-2026-128145 e CVE-2026-136570 (DoS System.Text.Json, standalone 10.0.0–10.0.15), CVE-2026-136568 (Validation/ASP.NET), CVE-2026-133285 (DoS ZIP) — tutti rilevanti per un'app che parsa JSON/ZIP di log malevoli. Se una release è stata/venisse buildata con SDK <10.0.16, runtime e/o copie standalone transitive restano vulnerabili; i pacchetti diretti 10.0.0/10.0.14 restano indietro rispetto al servicing anche se per essi non ho verificato una CVE specifica.
- Sfruttabilità: log JSON/ZIP artigianale aperto dall'utente → DoS; altre CVE Dec 2026 (MsQuic, socket, TLS) hanno superfici diverse, non valutate qui.
- Raccomandazione: `global.json` con SDK ≥ versione che porta runtime 10.0.16 (e `rollForward` controllato), bump di tutti i `Microsoft.* 10.0.x` diretti a 10.0.16, `NuGetAuditMode=all` + `-warnaserror:NU1903,NU1904` in CI/release.
- Stato: versioni **verificate**; quale runtime contengano le release già pubblicate **non verificato** (dipende dalla data di build).

### D4 — Nessun lock file / central package management / Dependabot / source mapping: grafo transitivo non riproducibile né auditabile dal repo
- **Severità: Medio**
- Evidenza: assenza verificata di `Directory.Packages.props`, `packages.lock.json`, `nuget.config`, `.github/dependabot.yml`, `global.json`; versioni duplicate a mano tra csproj (Radzen 11.0.5 ×3, Validation 10.0.16 ×2); `$(MauiVersion)` non definito nel repo (Maui csproj:60-61, unico uso nel repo da search_code) → risolto dal workload installato (`release.yml:124` `dotnet workload install maui-windows` senza versione).
- Impatto: due build dello stesso commit possono risolvere transitive diverse; impossibile stabilire dal repo se transitive note (es. System.Text.Json portato da Radzen/AI SDK — il changelog Radzen 13.6.1 segnala che `Microsoft.Extensions.AI` portava System.Text.Json 10.0.13 affetto da CVE-2026-128145) siano vulnerabili; nessun aggiornamento automatico proposto (Radzen fermo a 11.0.5 contro 13.8.2). Senza `nuget.config`/source mapping, un feed locale/aziendale mal configurato sulla macchina di build potrebbe servire pacchetti omonimi (dependency confusion) — mitigato in CI da runner pulito.
- Raccomandazione: `RestorePackagesWithLockFile` + lock committati + `RestoreLockedMode` in CI; CPM (`Directory.Packages.props`); Dependabot/Renovate per nuget+github-actions; `nuget.config` con `<clear/>` + solo nuget.org e package source mapping; pinnare workload MAUI (workload set) o `MauiVersion` esplicita.
- Stato: **verificato** (assenze e duplicazioni); transitive effettive **non verificate**.

### D5 — Release senza firma codice (Authenticode/codesign/notarizzazione); pubblicazione immediata da tag
- **Severità: Medio**
- Evidenza: `release.yml` — nessun passo di firma (ricerca `signtool/Authenticode/codesign/notarize`: 0 occorrenze); presenti SHA256 nelle note (`release.yml:247-270,465-473`) e attestazione SLSA (`release.yml:278-285`, `actions/attest` pinnata per SHA); `draft: false` (`release.yml:511`), trigger solo tag `v*.*.*` (`release.yml:3-6`) con verifica tag-su-main (`release.yml:32-50`); nessun `environment:` con approvazione. Ruleset versionati: tag `v*` non cancellabili/spostabili ma creazione libera per chi ha write (`.github/rulesets/protect-release-tags.json`, README rulesets — copie versionate, enforcement live non verificabile da qui).
- Impatto: installer/ZIP/tar.gz non firmati → SmartScreen/Gatekeeper, nessuna identità editore verificabile dall'OS; hash e attestation proteggono solo chi li verifica manualmente (`gh attestation verify`), l'app/updater non risulta verificarli automaticamente (fuori scope updater, da confermare). Chiunque ottenga write sul repo può taggare e pubblicare una release ufficiale senza secondo paio d'occhi.
- Raccomandazione: firma Authenticode (anche Azure Trusted Signing) di exe/installer e notarizzazione macOS; in alternativa dichiarare esplicitamente nelle note che i binari non sono firmati e come verificare attestation; environment `release` con required reviewer prima dello step di pubblicazione (o draft + pubblicazione manuale).
- Stato: **verificato** nel workflow; impostazioni live GitHub (ruleset/environment) **non verificate**.

### D6 — Token di release con `contents: write` esposto a tutti gli step di build/test
- **Severità: Basso**
- Evidenza: `release.yml:8-11` permessi a livello workflow (`contents/id-token/attestations: write`); `actions/checkout` senza `persist-credentials: false` (`release.yml:22`) → credenziali nel `.git/config` durante test, publish, script PowerShell del repo e restore NuGet (codice di terzi: pacchetti, workload, Inno Setup).
- Impatto: un pacchetto/script compromesso eseguito in build potrebbe usare il token per scrivere sul repo/release (supply chain → pubblicazione malevola con attestation valida).
- Raccomandazione: `persist-credentials: false` (verificando il `git fetch origin main` di `release.yml:40`: se il repo è pubblico funziona anonimo, altrimenti fetch con token esplicito solo in quello step); spostare `contents: write`/`id-token`/`attestations` sul solo job/step finale separando build e publish (artifact tra job).
- Stato: **verificato** nel workflow; visibilità repo non verificata.

### D7 — Toolchain di build flottante (runner, SDK, workload, Inno Setup preinstallato)
- **Severità: Basso**
- Evidenza: `runs-on: windows-latest/ubuntu-latest/macos-latest` (`ci.yml:28,50`, `release.yml:15`); `dotnet-version: 10.0.x`; `dotnet workload install maui-windows` senza versione (`release.yml:124`); Inno Setup: se presente sul runner si usa quello (versione ignota), altrimenti `choco install innosetup --version=6.4.3` (`release.yml:206-215`).
- Impatto: build non riproducibili; un aggiornamento runner/workload può cambiare binari shippati (o introdurre regressioni/vulnerabilità) senza commit; l'attestation attesta il workflow, non l'esatta toolchain.
- Raccomandazione: pinnare immagini runner (o almeno registrare versioni SDK/workload/Inno nei log/release notes), SDK via `global.json`, workload set versionato, Inno Setup sempre alla versione pinnata con verifica hash del pacchetto choco.
- Stato: **verificato**.

### D8 — Installer scarica ed esegue il bootstrapper WebView2 senza verifica hash/firma
- **Severità: Medio**
- Evidenza: `LogAnalyzer.Maui/installer/setup.iss:251` `DownloadTemporaryFile(WebView2BootstrapperUrl, WebView2BootstrapperFile, '', @OnDownloadProgress)` — terzo parametro (SHA256 richiesto) vuoto; poi `Exec(... '/silent /install' ...)` (`setup.iss:266-268` ca.). URL HTTPS `go.microsoft.com/fwlink` (`setup.iss:120`).
- Impatto: la fiducia è solo TLS+fwlink; un MITM con CA compromessa/installata (proxy aziendale) o compromissione del redirect può far eseguire un exe arbitrario in contesto utente durante installazione silenziosa (anche via winget/self-update). Il bootstrapper Microsoft è firmato, ma Setup non verifica la firma.
- Raccomandazione: passare lo SHA256 atteso a `DownloadTemporaryFile` (aggiornandolo quando Microsoft ruota il bootstrapper) oppure verificare la firma Authenticode (publisher Microsoft) prima di `Exec`; in alternativa bundlare il bootstrapper nella release (coperto da hash/attestation).
- Stato: **verificato** nel codice Inno; semantica del parametro hash da documentazione Inno Setup (conoscenza, non riverificata sul web in questo audit).

### D9 — Import database: sostituzione integrale fidata, contenuti piantabili (XSS, prompt AI, provider, preset)
- **Severità: Medio**
- Evidenza: `AppDatabase.ImportFrom` (`AppDatabase.cs:226-261`): copia in temp, apre con SQLite nativo, unico controllo presenza tabella `app_meta` (`:237-240`), poi `BackupDatabase` sostituisce tutto. Schema (`AppDatabase.cs:39-132`): `ai_provider.data` (JSON con BaseUrl/modello/secret sigillato), `grafana_sign_in.protected_token`, `text_resource` (traduzioni built-in), `ai_prompt`, `custom_language`+`language_readme`, `custom_skin`, `app_meta` (incl. config anonymizer). Le traduzioni da DB sono usate come built-in senza validazione markup (`BuiltInText.cs:18-19`, `TextResourceRepository` preserva righe "modificate" via fingerprint `:72-83`) e diverse chiavi sono renderizzate `MarkupString` (es. `Home.razor`, `Network.razor`, `Skins.razor` snippet search_code). Upload UI max 200 MB (`ConfigData.razor:59,82-92` snippet).
- Impatto: un file `.db` "configurazione condivisa" malevolo, importato dall'utente, può: piantare XSS persistente nelle traduzioni (aggira `LanguageCatalog.Validate`/`ContainsUnsafeMarkup`, `LanguageCatalog.cs:161-192`, che vale solo per import lingua JSON), sostituire prompt di sistema AI, puntare provider AI/Grafana a endpoint attaccante (i log inviati all'AI andrebbero lì), alterare regole anonymizer. Inoltre il parser SQLite nativo processa un file non fidato (superficie DoS/corruzione; vedi D3 per la versione).
- Sfruttabilità: richiede import volontario di un DB altrui; plausibile se le config vengono condivise in team. Nessun avviso in UI risulta dal codice letto (ConfigData non verificata integralmente).
- Raccomandazione: trattare l'import come codice/config fidata: avviso esplicito, validazione post-import (markup traduzioni con la stessa allowlist, skin/lingue con i Validate esistenti, provider/preset con conferma degli endpoint), o import selettivo per tabella; firma/HMAC opzionale per backup propri.
- Stato: **verificato** nel codice DB/schema; testi UI di avviso **non verificati**.

### D10 — Permessi file dati/export non ristretti esplicitamente (Linux/macOS)
- **Severità: Basso**
- Evidenza: DB in `LocalApplicationData/TeamSystem/AlyCE Log Analyzer Data/alyce.db` (`AppDatabase.cs:162-165`), cartella creata con `Directory.CreateDirectory` senza ACL/mode (`:190-191`); nessuna occorrenza di `SetUnixFileMode`/`UnixFileMode` nel repo (search_code: 0). Export DB e log via temp con GUID (`ConfigData.razor:66`, `LogExport.cs:47`, `AppDatabase.cs:229`) senza mode restrittive.
- Impatto: su Windows le ACL per-utente di `%LOCALAPPDATA%`/temp proteggono; su Linux/macOS con umask tipica 022, DB (preset Grafana, config anonymizer con letterali sensibili salvata in chiaro in `app_meta`, `AnonymizerSettings.cs:59`; secret AI/token Grafana sigillati) ed export temporanei possono essere leggibili da altri utenti locali. L'export `.db` scaricato contiene l'intera configurazione: va trattato come segreto (secret sigillati con DPAPI/keyring non sono riutilizzabili altrove, ma il resto è in chiaro).
- Raccomandazione: su Unix impostare `0700` sulla cartella dati e `0600` su DB/temp export (`File.SetUnixFileMode`); avvisare in UI che l'export config contiene dati sensibili.
- Stato: **verificato** assenza di mode esplicite; permessi effettivi dipendono da umask/OS, non verificati runtime.

### D11 — CSV export: neutralizzazione formula solo sul primo carattere
- **Severità: Basso**
- Evidenza: `LogExport.cs:32,137-164`: prefisso `'` se il campo inizia con `= + @ \t \r`; `-` escluso deliberatamente (commento `:26-31`). Tutti i campi passano da `WriteField` (`:74-82`), quoting RFC corretto.
- Impatto: valori con spazi iniziali prima di `=`/`+`/`@` (o `-` seguito da espressione) potrebbero essere interpretati come formula da alcuni fogli di calcolo all'apertura del CSV esportato da log malevolo. Comportamento esatto Excel/LibreOffice **non verificato** in questo audit.
- Raccomandazione: controllare il primo carattere non-spazio (e valutare `-` quando seguito da cifra/parentesi) o prefissare sempre i campi che dopo trim iniziano con `=+-@\t\r`.
- Stato: codice **verificato**; sfruttabilità **non verificata**.

### D12 — ZIP anonimizzato preserva nomi entry verbatim (`../`, assoluti, duplicati)
- **Severità: Basso**
- Evidenza: `AnonymizeCommand.cs:268` `result.CreateEntry(entry.FullName, ...)` senza normalizzazione; l'app stessa non estrae ZIP su disco (lettura in streaming, `LogStore.cs` snippet `ZipFile.OpenRead`/`GetEntry`), quindi niente zip-slip interno verificato.
- Impatto: lo ZIP prodotto da un archivio malevolo conserva entry traversal: rischio solo se un tool downstream estrae senza controlli (zip-slip a valle), con l'aggravante che il file "anonimizzato" sembra bonificato.
- Raccomandazione: normalizzare/rifiutare entry con `..`, path assoluti o drive letter in riscrittura, o avvisare nel riepilogo CLI.
- Stato: **verificato** nel codice.

### D13 — Deserializzazione: JSON tipizzato senza tipi polimorfici, ma limiti impliciti
- **Severità: Info**
- Evidenza: search_code: `BinaryFormatter` 0, `TypeNameHandling` 0, `XmlSerializer` 0; `JsonSerializer.Deserialize<T>` tipizzato in 13 punti (skin/lingue/settings/AI/Grafana), con Validate a valle per skin/lingue; XML log4j con `DtdProcessing.Prohibit`, `XmlResolver=null` (snippet `Log4JXmlParser.cs`). Import con cap: skin 256 KB, README 1 MB/256 K caratteri, DB 200 MB.
- Impatto residuo: nessun `MaxDepth`/limite esplicito nei `JsonSerializerOptions` visti — si dipende dal default (64) e dalla patch runtime D3; JSON annidato in log/config può dare DoS su runtime non aggiornato.
- Raccomandazione: opzioni JSON condivise con `MaxDepth` esplicito e cap di dimensione su ogni import.
- Stato: **verificato** per le ricerche indicate.

---

## Controlli positivi verificati

- **Actions pinnate per SHA** in entrambi i workflow: checkout, setup-dotnet, attest, upload-artifact, softprops/action-gh-release (ci.yml:31,52; release.yml:22,116,279,290,497) con commento versione.
- **Permessi CI minimi**: `contents: read` (ci.yml:14-15); trigger CI `pull_request` (non `pull_request_target`, assente in entrambi i workflow), `merge_group`, `workflow_dispatch` con input booleano usato solo in `if:` (ci.yml:49) — nessuna script injection da input/titoli PR; tag release passato via `env:` e validato con regex SemVer stretta (release.yml:34-35,67-109), output di step passati via env, changelog mai eseguito.
- **Nessun secret** referenziato nei workflow (ricerca `secrets.` in release.yml: 0); solo `GITHUB_TOKEN` implicito.
- **Release**: test prima del publish (release.yml:129-130), tag deve essere antenato di main, SHA256 di installer/ZIP/archivi nelle note, attestazione SLSA su tutti gli artefatti prima della pubblicazione, `fail_on_unmatched_files: true`.
- **SQL parametrizzato**: tutte le query con input usano parametri `$nome` (AppDatabase.cs:212-213,268-279; AiDataRepository.cs passim; repository Storage snippet search_code). Le uniche concatenazioni sono clausole `where`/SQL costanti interne (AiDataRepository.cs:182,192,213-215,248-259 — valori sempre parametrizzati) e `PRAGMA user_version = {int}` da migrazioni interne validate (AppDatabase.cs:306,320-330). Nessuna SQL injection trovata. Connection string costruita con `SqliteConnectionStringBuilder` (AppDatabase.cs:153-159), niente injection via path.
- **DB**: fuori dalla cartella installazione, migrazioni transazionali con rifiuto schema più nuovo (AppDatabase.cs:288-311), export coerente `VACUUM INTO` parametrizzato, import su copia temp con GUID (originale intatto). Secret AI e token Grafana salvati sigillati (`protected_token`, `StoredAiConfig.Secret` via protector — snippet), non in chiaro.
- **Rendering log**: messaggi/logger/file mostrati come testo Blazor (encoding automatico), es. `LogDetail.razor:23,28,32`, `Live.razor` snippet `@item.Message`; nessun linkify di URL dai log trovato (search `linkify`: 0), risposte AI in `<pre>@Result</pre>` (`AiExplainPanel.razor:43`). JS interop con nomi funzione costanti e argomenti dati (clipboard/download/confirm), nessun `eval`/`innerHTML`/`document.write` (search: 0); `download.js` usa Blob+anchor con nome file generato dall'app o sanificato (`Skins.razor:328-334`, `Languages.razor:429-435`, nomi export con timestamp).
- **SafeMarkdown** (a parte D1/D2): `DisableHtml`, allowlist schemi http/https/mailto (img http/https) con decodifica entità e rimozione controlli prima del controllo (SafeMarkdown.cs:35-61), test dedicati; link esterni `target=_blank rel=noopener noreferrer` (MarkdownViewer.razor:67-69); immagini locali `docs/*.svg` con controllo anti-traversal su path normalizzato (MarkdownViewer.razor:76-80).
- **Validazione import lingua/skin**: allowlist markup stretta per traduzioni (b/strong/code/span.mono), placeholder coerenti, cap dimensioni; skin solo variabili note e colori hex (`SkinCatalog.cs:260-275`), applicazione CSS via `setProperty` solo `--*` (download.js:170-182).
- **Export log**: temp GUID `CreateNew`+`DeleteOnClose` (LogExport.cs:47-56), CSV con quoting e anti-formula (D11 a parte), JSON Lines con writer tipizzato.
- **Process.Start**: solo due punti — URL costante Microsoft per WebView2 con conferma utente (`WebView2Runtime.cs:20,65`) e installer di update con argomenti costanti (`WindowsUpdateInstaller.cs:30-31,200-206`); nessun avvio di file/URL provenienti da log (search `Launcher.OpenAsync`/`Browser.OpenAsync`: 0).
- **CLI anonymize**: pianificazione destinazioni con controlli anti-sovrascrittura/collisioni, scrittura su temp+move, `IsUnder` per output (AnonymizeCommand.cs:114-215 ca.).
- **.gitignore** copre `dist/`, bin/obj, file locali sensibili di esempio; nessun segreto evidente nei file letti (scan segreti completo fuori scope).

## Non verificato / fuori scope
- Grafo transitivo NuGet e versioni runtime nelle release pubblicate (serve restore/build, vietati dal metodo).
- Impostazioni live GitHub (ruleset effettivi, environment, visibilità repo, chi ha write), firma degli artefatti già pubblicati, comportamento runtime permessi Unix, sfruttabilità D11 nei fogli di calcolo.
- Updater in-app (verifica hash/firma del download), rete/AI/Grafana, parser log: altri scope dell'audit.

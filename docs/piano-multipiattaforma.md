# AlyCE_LogAnalyzer — Piano: app multipiattaforma (Windows / Linux / macOS)

> **Stato**: Fase A implementata e mergiata su `main` (PR #29, 27 dicembre 2026;
> patch workflow ancora da applicare, vedi §Stato). Istruzioni di installazione
> per tutte le piattaforme: README sezione *Install*, `QUICK-INFO*.md`,
> [`esecuzione-linux-macos.md`](esecuzione-linux-macos.md).
> Esecuzione su Linux/macOS, limitazioni e checklist di rilascio:
> [`esecuzione-linux-macos.md`](esecuzione-linux-macos.md).
> Questo documento nasce dall'analisi
> del 23 dicembre 2026 e descrive le strade possibili, la sequenza consigliata, le
> stime e i punti di decisione. Niente codice è stato modificato per scriverlo; le
> fasi sotto partono solo su decisione esplicita del proprietario (§Domande aperte).

Data: 23 dicembre 2026 · Base: codice su `main` letto il 23/12/2026 (`319d10b`,
dopo le PR #23–#25). Fatti verificati nei `.csproj` e nei file citati; l'host web è
stato compilato ed eseguito su Linux durante l'analisi (build pulita, 0 warning,
HTTP 200 sulla home).

---

## 0. Verdetto

**È fattibile, e la strada è già mezza percorsa.** Quasi tutto il valore dell'app —
motore di parsing, ricerca, guardrail, triage, UI Blazor — vive in
`LogAnalyzer.Core`, che è già un progetto `net10.0` puro, senza TFM Windows. La
parte Windows-specifica è confinata in tre punti ben isolati: l'host MAUI,
l'installer Inno e tre servizi dell'host desktop (dialog file, cifratura segreti,
auto-update). Esiste già un secondo host, `LogAnalyzer` (Blazor Server su
loopback), che gira su Linux così com'è. Quindi Linux e macOS non richiedono di
riscrivere l'app: richiedono di scegliere una "shell" desktop per quei sistemi e
di rifare packaging e aggiornamenti per piattaforma.

L'unico vero vicolo cieco è MAUI per Linux: **MAUI non supporta Linux** (supporta
Windows, macOS via Mac Catalyst, iOS, Android). "Aggiungo i TFM a MAUI" copre
macOS ma non Linux; per tutti e tre i sistemi con un'unica shell desktop serve
un'alternativa a MAUI, oppure accettare due shell diverse (§Strade).

In sintesi: l'app è già, di fatto, un'applicazione multipiattaforma con un host
Windows e un host web; trasformarla in app desktop per i tre sistemi è un progetto
di shell e packaging da poche settimane, non una riscrittura. Il lavoro è di host
e distribuzione, non di prodotto.

---

## 1. Stato attuale verificato

Quattro progetti:

| Progetto | TFM | Ruolo |
|---|---|---|
| `LogAnalyzer.Core` | `net10.0` (Razor Class Library) | Motore + UI Blazor + AI + Grafana + SQLite + localizzazione |
| `LogAnalyzer` | `net10.0` (Web SDK) | Host Blazor Server, bind solo loopback `127.0.0.1:5000`, UI nel browser |
| `LogAnalyzer.Maui` | `net10.0-windows10.0.19041.0` | Host desktop Windows, Blazor Hybrid in WebView2, unpackaged |
| `LogAnalyzer.Tests` | `net10.0` | xUnit, referenzia solo Core |

Dipendenze di Core (`LogAnalyzer.Core.csproj`): Radzen.Blazor, Markdig,
Microsoft.Agents.AI, Microsoft.Extensions.AI.OpenAI, OpenAI, Anthropic,
Microsoft.Data.Sqlite. **Tutte multipiattaforma**: nessuna richiede Windows. SQLite
porta i suoi binari nativi per win/linux/osx, Radzen è UI web, gli SDK AI sono
client HTTP. L'unica dipendenza Windows-only dell'intera solution è
`System.Security.Cryptography.ProtectedData` (DPAPI), e sta nel progetto MAUI,
non in Core.

### 1.1 Cosa è già multipiattaforma in Core

- **Motore completo**: `LogParser`, `LogDataset`, `LogStore`, ricerca con
  operatori/regex, guardrail di scala, load-less, triage per signature,
  correlazione cid/thread. Nessuna API Windows.
- **Live tail** (`Services/LogWatcher.cs`): polling sul file, scelto apposta per
  funzionare anche su share di rete; nessun `FileSystemWatcher`, quindi nessun
  problema di differenze tra OS.
- **Listener UDP NLogViewer** (`Services/NetworkLogListener.cs`): `UdpClient`
  standard. L'unico pezzo Windows è l'ioctl `SIO_UDP_CONNRESET`, già in try/catch
  con commento esplicito: fuori da Windows l'eccezione viene ignorata e il
  comportamento è già quello giusto. Su Linux/macOS funzionerà così com'è (da
  verificare solo il firewall: su macOS la prima apertura di una porta in ascolto
  può far comparire il prompt del firewall applicativo; su Linux dipende dalla
  distro).
- **Grafana/Loki, AI, export CSV, localizzazione**: HTTP e file, nessun legame
  con l'OS.
- **Database app** (`Services/Storage/AppDatabase.cs`, `DefaultPath`): usa
  `Environment.SpecialFolder.LocalApplicationData`, che .NET mappa correttamente
  su ogni OS (`%LOCALAPPDATA%` su Windows, `~/.local/share` su Linux,
  `~/Library/Application Support` su macOS). Il percorso risultante cambia, il
  codice no.
- **Interfacce già astratte per host**: `ILogFileDialog`
  (`Services/ILogFileDialog.cs`, con `UnsupportedLogFileDialog` per l'host web),
  `ISecretProtector` (usata da `AiSettingsStore`, `GrafanaPresetStore` e import
  legacy), `IUpdateInstaller` (`Services/Updates/IUpdateInstaller.cs`, con
  implementazione "unsupported" per l'host web). Questo è il punto chiave: il
  codice prevede già host diversi con capacità diverse. Un nuovo host deve solo
  fornire le sue tre implementazioni; `UpdateChecker` (controllo versione su
  GitHub Releases) è già multipiattaforma e condiviso.

### 1.2 Cosa è Windows-coupled, e dove

1. **Host MAUI** (`LogAnalyzer.Maui`): TFM solo Windows. Nel repo esistono ancora
   le cartelle `Platforms/MacCatalyst`, `Platforms/iOS`, `Platforms/Android` del
   template. Il codice Windows dentro l'host è già sotto `#if WINDOWS`: colori
   title bar e massimizzazione in `App.xaml.cs`, drag&drop nativo da Explorer e
   apertura file da riga di comando in `MainPage.xaml.cs`. Fuori da MAUI non
   serve nulla di tutto questo.
2. **Dialog file nativo** (`LogAnalyzer.Maui/Services/WindowsLogFileDialog.cs`):
   COM `IFileOpenDialog` via P/Invoke, serve a far partire il dialog nella
   cartella dei log. Da rifare per OS — oppure si usa il file browser interno
   `FileBrowserDialog.razor`, che già esiste in Core e lavora lato server sui
   path: quello funziona ovunque.
3. **Cifratura segreti** (`LogAnalyzer.Maui/Services/DpapiSecretProtector.cs`):
   DPAPI (`ProtectedData`) per chiave AI e token/cookie Grafana. DPAPI non esiste
   fuori da Windows. L'host web usa già l'alternativa: ASP.NET Core Data
   Protection (`LogAnalyzer/Services/DataProtectionSecretProtector.cs`). Nota
   verificata eseguendo su Linux: Data Protection su Linux/macOS salva le chiavi
   su disco **non cifrate** ("keys will not be encrypted at rest") se non gli si
   dà un key ring protetto (Keychain su macOS, libsecret/kwallet su Linux). È un
   tema di sicurezza da affrontare, non un blocco.
4. **Auto-update** (`LogAnalyzer.Maui/Services/WindowsUpdateInstaller.cs` +
   `LogAnalyzer.Core/Services/Updates/InstallLocation.cs`): scarica l'installer
   Inno da GitHub, verifica SHA256 e lo rilancia silenzioso; `InstallLocation`
   riconosce l'installazione dalla presenza di `unins000.exe`. Concettualmente
   Windows: su Linux/macOS l'aggiornamento va ripensato per canale (§C.5).
5. **Installer Inno** (`LogAnalyzer.Maui/installer/setup.iss`): per-user in
   `%LOCALAPPDATA%`, `SetupMutex`, associazione "Open with AlyCE Log Analyzer"
   nel menu contestuale dei `.log` via registro `SystemFileAssociations`,
   provisioning del runtime WebView2. Da sostituire con packaging nativo per OS
   (§C.4). Il canale Windows (Inno + winget) resta com'è: nessun cambiamento.
6. **`ResourceSampler`** (`LogAnalyzer.Core/Services/ResourceSampler.cs`): legge
   tempi CPU/batteria e nome CPU da registro e P/Invoke `kernel32`, ma è già
   protetto da `OperatingSystem.IsWindows()`: fuori da Windows restituisce valori
   vuoti/"unknown". Non rompe nulla; su Linux/macOS il report risorse sarà
   parziale finché non si aggiungono letture da `/proc` e `sysctl`/IOKit
   (§Opzionale).
7. **CI/release** (`.github/workflows/ci.yml`, `release.yml`): girano solo su
   `windows-latest`, publish `--runtime win-x64`. Da estendere a matrice
   (ubuntu/macos). I test referenziano solo Core `net10.0`, quindi gireranno anche
   su Linux/macOS, salvo i pochi test che assumono semantica di path Windows
   (già noti: `UpdateDownloadTests`).

### 1.3 Cosa resta identico

Motore di parsing e dataset in RAM, ricerca con operatori e regex, guardrail e
load-less, triage, correlazione, live tail, listener UDP, import Grafana,
funzioni AI, localizzazione, UI Blazor/Radzen, database SQLite e schema,
`UpdateChecker`, test esistenti. In pratica: **tutto ciò che l'utente vede e usa,
tranne finestra, dialog file, associazione `.log` e aggiornamento**.

---

## 2. Strade a confronto

### Strada 1 — Host web esistente su Linux/macOS (già funzionante)

`LogAnalyzer` è Blazor Server su loopback con bind forzato a `127.0.0.1`
(`LogAnalyzer/Program.cs`: rifiuta bind non-loopback perché non c'è
autenticazione). Su Linux è verificato funzionante così com'è; su macOS il
ragionamento è identico (stesso runtime .NET, nessun codice Windows nel
percorso). Si distribuisce come publish self-contained per
`linux-x64`/`osx-arm64`/`osx-x64` + launcher che avvia il server e apre il
browser di sistema.

- **Pro**: costo quasi zero; nessun rischio sul canale Windows; utenti veri su
  Linux/mac subito, e con loro i problemi reali (path, permessi, prestazioni).
- **Contro**: niente icona nel dock/taskbar come app vera; niente associazione
  `.log` (il doppio click non apre l'app — però caricamento da path e file
  browser interno funzionano, perché il server gira sulla stessa macchina e legge
  i path locali); drag&drop dal file manager nel browser via `InputFile`
  funziona ma carica il file via HTTP locale invece di passare il path (per file
  da centinaia di MB è più lento e duplica in memoria: il percorso "path diretto"
  resta migliore); dialog file nativo assente (c'è il fallback); auto-update
  assente (messaggio onesto già previsto); chiavi Data Protection non cifrate
  at-rest su Linux/macOS.

È la strada a costo minimo per "gira anche su Linux/mac": essenzialmente
packaging e documentazione. È la Fase A del piano.

### Strada 2 — Shell desktop multipiattaforma unica (Photino.Blazor)

**Photino.Blazor** è pensato esattamente per questo: Blazor Hybrid senza MAUI,
finestra nativa con WebView di sistema — WebView2 su Windows, WKWebView su
macOS, WebKitGTK su Linux. Un solo progetto host `net10.0` per i tre OS, stessa
Core, stessi componenti.

- **Pro**: esperienza desktop vera e pari sui tre OS (finestra, icona,
  associazione `.log`, drag&drop con path); un solo host desktop da mantenere se
  un giorno sostituisce anche MAUI su Windows.
- **Contro / rischio principale**: la manutenzione. Il progetto originale
  tryphotino è rallentato; esistono fork attivi (PhotinoX.Blazor / Lantern.Blazor)
  che targettano anche `net10.0` e usano WebKitGTK 4.1 su Linux. Prima di
  adottarlo serve una prova reale (spike, Fase B) con la UI Radzen e le grid
  grandi, e una valutazione della salute del fork scelto: la shell è il pezzo che
  non controlliamo. Mitigazione strutturale: gli host sono già separati, quindi
  abbandonare la shell costa un host, non l'app.

Alternative alla stessa idea, in ordine di sensatezza per questo progetto
(dettaglio in §Repository e progetti di riferimento):

- **Avalonia + BlazorWebView**: Avalonia è maturo su win/linux/mac e ha un
  controllo WebView con integrazione Blazor. Più pesante di Photino (porta un
  intero framework UI usato solo come contenitore), ma progetto più solido. Da
  verificare la maturità del BlazorWebView Avalonia con .NET 10.
- **Tauri con sidecar .NET**: shell nativa leggera, updater integrato; il backend
  sarebbe un processo .NET separato che serve l'host web su loopback e la
  finestra Tauri lo mostra — in pratica la Strada 1 con una finestra dedicata.
  Variante credibile se Photino non convince, ma due tecnologie da mantenere
  (Rust minimo + .NET) e comunicazione via HTTP locale.
- **Uno Platform**: supporta Linux/macOS/Windows e ha BlazorWebView, ma è un
  ecosistema intero da adottare per usare solo la WebView: eccessivo.
- **Electron.NET**: poco mantenuto, peso sproporzionato per un'app che ha già un
  host web leggero. Da non fare.

### Strada 3 — MAUI multi-target (Windows + Mac Catalyst) + host web per Linux

Aggiungere `net10.0-maccatalyst` al csproj MAUI; le cartelle
`Platforms/MacCatalyst` ci sono già dal template. Da rifare per macOS:
implementazioni di `ILogFileDialog` (o fallback al browser interno),
`ISecretProtector` (Keychain o Data Protection), `IUpdateInstaller` (niente
Inno: download `.dmg` o Sparkle), drag&drop e apertura file da Finder (gli
equivalenti Mac Catalyst esistono ma vanno scritti), icona/entitlements. La
WebView su macOS diventa WKWebView (WebKit) invece di WebView2 (Chromium): la UI
Blazor/Radzen va ritestata visivamente, in particolare grid grandi, drag&drop
HTML5 e localStorage.

- **Pro**: resta nell'ecosistema Microsoft/MAUI; macOS desktop vero.
- **Contro**: **Linux resta fuori** (MAUI non lo supporta) e resta esperienza
  browser; due shell da mantenere per sempre (MAUI + web), contro una sola con
  Photino. Ha senso solo se macOS è prioritario, Linux è un "nice to have" e non
  si vuole dipendere da Photino.

### Da non fare

- Multi-target MAUI sperando in Linux: non esiste.
- Riscrivere la UI in un framework nativo (Avalonia/Uno come UI, non come shell):
  butterebbe via tutta la UI Blazor/Radzen esistente.
- Electron: peso e manutenzione sproporzionati (vedi sopra).

---

## Sequenza consigliata

**Prima A (host web Linux/mac), poi B (spike) solo se c'è domanda, poi C (shell
desktop) solo se lo spike regge.** Motivi:

1. La Fase A costa giorni, non settimane, e mette l'app in mano a utenti veri su
   Linux/mac senza toccare il canale Windows che oggi funziona e ha utenti
   (Inno + winget). I problemi reali di quei sistemi emergono lì, a costo quasi
   zero, invece che a fine progetto.
2. La Fase B concentra il rischio strategico (salute di Photino/fork, WebView
   WebKit con la UI vera) in uno spike breve con criteri go/no-go espliciti,
   prima di impegnare settimane.
3. La Fase C si fa solo su evidenza: domanda reale da A + spike riuscito in B.
   Windows resta MAUI finché la shell nuova non è provata anche lì; unificare
   Windows su Photino e pensionare MAUI è una decisione successiva e separata.

Stime in giorni di lavoro effettivo, per una persona che conosce già il codice.
"Verifica" include test manuali sull'OS, che per macOS richiedono una macchina
Apple (i runner GitHub `macos-latest` coprono build e test, non l'esperienza
UI).

---

# Fase A — Linux/macOS via host web (Strada 1)

Obiettivo: app usabile su tutti e tre gli OS, esperienza "browser locale" su
Linux/mac, zero impatto su Windows.

## A.1 Publish e release a matrice

- Publish self-contained `linux-x64`, `osx-arm64`, `osx-x64` nel release workflow
  (matrice), asset aggiuntivi sulla GitHub Release accanto a installer e ZIP
  Windows. Il workflow attuale è `windows-latest` + `--runtime win-x64`: va
  esteso senza cambiare il percorso Windows esistente (tag, hash, note).
- CI: job test su `ubuntu-latest` e `macos-latest` accanto a quello Windows;
  sistemare i test con assunzioni Windows (`UpdateDownloadTests` e simili:
  skip o adattamento per-OS, senza indebolire la copertura su Windows).

## A.2 Launcher

- Script/launcher per OS che avvia il server su porta libera (gestione porta
  5000 occupata), apre il browser di sistema sull'URL loopback, e chiude pulito
  (Ctrl+C / chiusura terminale senza processi orfani).
- Messaggi d'errore onesti se il bind fallisce; nessuna apertura su interfacce
  non-loopback (il vincolo in `Program.cs` resta).

## A.3 Documentazione

- Sezione README per Linux/mac: download, avvio, limiti noti rispetto all'app
  desktop Windows (niente associazione `.log`, drag&drop via upload, niente
  auto-update), nota sulle chiavi Data Protection non cifrate at-rest e su cosa
  significa per chiave AI/token Grafana, prompt firewall macOS per il listener
  UDP.

**Stima Fase A: circa 3–5 giorni** (publish/matrice 0,5–1 g, launcher 1–2 g, CI
0,5–1 g, documentazione 0,5 g).

---

# Fase B — Spike Photino.Blazor (go/no-go)

Obiettivo: decidere su evidenza, non su carta, se una shell desktop unica regge
per questo progetto. Lo spike è usa-e-getta: non è l'host definitivo.

## B.1 Contenuto dello spike

- Host Photino minimale (fork attivo scelto e motivato: attività recente,
  target `net10.0`, WebKitGTK 4.1 su Linux) che ospita `LogAnalyzer.Core` con la
  stessa DI di `MauiProgram.cs`.
- Prova su **Linux e macOS** con la UI vera e un **dataset grande reale** (non
  gli Example-Logs): grid Explorer con decine di migliaia di righe, filtri,
  ricerca, scroll; drag&drop di un file dal file manager (path, non upload);
  localStorage (path recenti, preset Grafana, skin, lingue); rendering Radzen;
  apertura file da argv (Linux) e da Finder (macOS).
- Verifica salute del progetto/fork: commit e release recenti, issue aperte,
  compatibilità dichiarata con .NET 10, dipendenza WebKitGTK e sue versioni
  sulle distro comuni.

## B.2 Criteri go/no-go

Go solo se **tutti** veri:

1. Grid Explorer fluida su dataset grande in WKWebView e WebKitGTK, senza
   differenze di rendering che richiedano workaround in Core.
2. Drag&drop con path funzionante su entrambi gli OS; localStorage persistente
   tra riavvii.
3. Fork attivo e mantenuto in modo credibile (o piano B Avalonia/Tauri valutato
   con lo stesso spike ridotto).
4. Nessuna modifica richiesta a `LogAnalyzer.Core` oltre, al massimo, le tre
   implementazioni di interfaccia per host.

No-go → si resta alla Fase A (ed eventualmente si rivaluta la Strada 3 se macOS
conta più di Linux).

**Stima Fase B: 2–3 giorni.**

---

# Fase C — Shell desktop Linux/macOS (solo se B è go)

Obiettivo: app desktop vera su Linux e macOS; Windows resta MAUI/Inno/winget
intoccato finché la shell nuova non è provata anche lì.

## C.1 Host completo

- Progetto host Photino `net10.0`: DI come in `MauiProgram.cs` (stessi servizi,
  cambia il contenitore), finestra, icona, apertura file da argv (Linux/Windows)
  e da evento Finder (macOS), drag&drop nativo con path.
- I dati in localStorage della WebView nuova **non migrano** da quelli esistenti
  (browser o WebView2): su quel canale l'utente riparte da zero. Da documentare;
  valutare export/import impostazioni solo se emerge come problema reale.

## C.2 Servizi per OS

- `ISecretProtector`: Keychain su macOS, libsecret su Linux (DPAPI resta su
  Windows). In alternativa documentata e consapevole: Data Protection con key
  ring protetto. Obiettivo: mai chiavi AI/token in chiaro su disco senza dirlo.
- `ILogFileDialog`: dialog nativo per OS, oppure fallback definitivo al file
  browser interno (`FileBrowserDialog.razor`) se il dialog nativo costa più del
  beneficio.

## C.3 Packaging e associazione `.log`

- **Linux**: AppImage (più semplice, un file; con Photino va gestita la
  dipendenza WebKitGTK) oppure `.deb`/`.rpm` per integrazione vera (dipendenza
  dichiarata). Flatpak da valutare con cautela: sandbox e accesso ai file di log
  ovunque sul disco sono in tensione, serve permesso filesystem ampio.
  Associazione `.log` via file `.desktop` + MIME.
- **macOS**: bundle `.app` in `.dmg`, **firma con Developer ID e notarizzazione
  Apple obbligatorie** per non far bloccare Gatekeeper (account Apple Developer:
  99 USD/anno; certificati e segreti in CI). Senza notarizzazione l'utente deve
  sbloccare a mano: inaccettabile per un prodotto distribuito. Associazione file
  via `Info.plist` (document types). Architetture `osx-arm64` e `osx-x64` (o
  universal). La prima notarizzazione è il pezzo lento: metterla in conto.
- **Windows**: Inno + winget invariati. Se in futuro Photino sostituisse MAUI
  anche su Windows, drag&drop nativo WinUI e title bar colorata andrebbero
  rifatti nella shell nuova e il comportamento WebView2 riverificato: decisione
  separata, fuori da questa fase.

## C.4 Permessi e integrazione OS

- macOS TCC: l'accesso a cartelle protette (Documenti, Desktop) può essere
  negato finché l'utente non concede il permesso; l'app legge path arbitrari
  scelti dall'utente, quindi i prompt di sistema vanno gestiti e i messaggi
  d'errore devono spiegarli.
- Listener UDP: prompt firewall macOS alla prima apertura, da documentare.

## C.5 Auto-update per canale

Il modello attuale "scarico ed eseguo l'installer" non si trasporta tale e
quale. `UpdateChecker` (notifica da GitHub Releases) resta condiviso; cambia
l'applicazione dell'aggiornamento:

- **Windows**: Inno/winget, invariato.
- **macOS**: Sparkle, oppure notifica + download `.dmg` (la notifica esistente
  copre già il caso minimo).
- **Linux**: dipende dal canale — AppImageUpdate per AppImage, package manager
  per `.deb`, altrimenti notifica + download.

## C.6 Release e verifica

- Release workflow a matrice completa (win/linux/mac), hash e note per tutti gli
  asset, smoke test per OS (installazione, primo avvio, apertura `.log`,
  aggiornamento).
- `CHANGELOG.md` aggiornato solo per le voci che riguardano app/installer, come
  da regola del proprietario (22 dicembre 2026).

**Stima Fase C: circa 3–5 settimane** (host 3–5 g, segreti 2–3 g, dialog 1–3 g,
packaging 4–7 g, auto-update 2–5 g, release/smoke 2–3 g). La parte rischiosa è
concentrata nello spike (Fase B) e nel packaging macOS.

## Opzionale, indipendente

- `ResourceSampler` su Linux (`/proc/stat`, `/proc/cpuinfo`) e macOS (`sysctl`):
  1–2 giorni. Notifiche native: oggi l'app non ne usa (le notifiche sono Radzen,
  dentro la UI), quindi nessun lavoro.

---

## Riepilogo stime

| Fase | Contenuto | Stima |
|---|---|---|
| A | Host web Linux/mac: publish a matrice, launcher, CI ubuntu/macos, documentazione | 3–5 giorni |
| B | Spike Photino.Blazor con criteri go/no-go | 2–3 giorni |
| C | Shell desktop Linux/mac: host, segreti Keychain/libsecret, dialog, packaging AppImage/.deb + `.dmg` firmato/notarizzato, associazione `.log`, auto-update per canale, release a matrice | 3–5 settimane |
| — | `ResourceSampler` Linux/mac (opzionale) | 1–2 giorni |
| Alt. | Strada 3 (MAUI Mac Catalyst + web Linux) invece di B+C | 2–3 settimane, Linux resta browser |

---

## Rischi trasversali

1. **WebView diverse**: Chromium (WebView2) vs WebKit (WKWebView/WebKitGTK).
   Differenze reali in rendering CSS, prestazioni con DOM enormi (la grid
   Explorer con decine di migliaia di righe è il caso critico), drag&drop,
   `localStorage` (dove vivono path recenti, preset Grafana, skin, lingue: in
   una WebView diversa i dati esistenti non migrano). Va provato con dataset
   veri, non con gli Example-Logs. È il cuore dello spike (Fase B).
2. **Dipendenza WebKitGTK su Linux** (solo Photino): va dichiarata come
   dipendenza di sistema (`.deb`) o gestita in AppImage; sulle distro minimali
   può mancare.
3. **Salute di Photino/fork**: il rischio strategico. Mitigazioni: spike con
   verifica di attività del progetto, e architettura a host separati — abbandonare
   la shell costa un host, non l'app. Piano B: Avalonia + BlazorWebView o
   Tauri+sidecar, valutabili con lo stesso spike.
4. **Firma e notarizzazione macOS**: costo annuo account Apple Developer
   (99 USD/anno), certificati, processo in CI con segreti; senza, Gatekeeper
   blocca l'app. Su Windows l'installer oggi non è firmato Authenticode
   (SmartScreen), ma lì winget e l'abitudine degli utenti attuali lo rendono
   tollerabile; su macOS non lo è.
5. **Segreti at-rest**: DPAPI non esiste fuori Windows; Data Protection senza key
   ring protetto lascia le chiavi in chiaro su disco (verificato su Linux). Per
   chiavi API AI e token Grafana serve Keychain/libsecret, o accettare
   esplicitamente il livello inferiore documentandolo (Fase A) e chiuderlo in
   Fase C.
6. **Accesso ai file**: macOS TCC su cartelle protette; sandbox Flatpak su Linux.
   L'app legge path arbitrari scelti dall'utente: prompt e messaggi d'errore
   devono spiegarlo (§C.4).
7. **UDP e firewall**: il listener NLogViewer su macOS può far scattare il prompt
   firewall; da documentare già in Fase A.
8. **Doppio canale Windows**: sostituire MAUI con Photino anche su Windows
   espone il canale che oggi funziona (utenti, winget, auto-update collaudato) a
   regressioni di shell. La sequenza consigliata lo evita: Windows resta MAUI
   finché la shell nuova non è provata su Linux/mac, e l'eventuale unificazione è
   una decisione successiva.

---

## Repository e progetti di riferimento

Progetti considerati per la shell desktop (Strada 2) e per il confronto:

- **Photino.Blazor** (tryphotino) e fork attivi **PhotinoX.Blazor** /
  **Lantern.Blazor** — Blazor Hybrid senza MAUI, WebView di sistema
  (WebView2/WKWebView/WebKitGTK), host `net10.0` unico. Il progetto originale è
  rallentato; i fork targettano anche `net10.0` e WebKitGTK 4.1. Scelta primaria
  da validare con lo spike (Fase B), inclusa la salute del fork.
- **Avalonia** (+ controllo WebView con integrazione Blazor) — framework UI
  maturo su Windows/Linux/macOS; più pesante di Photino perché usato solo come
  contenitore, ma progetto più solido. Piano B se Photino non convince; da
  verificare la maturità del BlazorWebView con .NET 10.
- **Uno Platform** — supporta Linux/macOS/Windows e ha BlazorWebView, ma è un
  ecosistema intero da adottare per usare solo la WebView: eccessivo per questo
  progetto.
- **Tauri** — shell nativa leggera con updater integrato; qui significherebbe
  sidecar .NET che serve l'host web su loopback (Strada 1 con finestra
  dedicata). Variante credibile, due tecnologie da mantenere.
- **Electron.NET** — poco mantenuto, peso sproporzionato: scartato.
- **.NET MAUI / Mac Catalyst** (Microsoft) — la shell attuale su Windows;
  supporta macOS ma **non Linux**: è il motivo per cui la Strada 3 non copre
  tutti e tre i sistemi.
- **Sparkle** (macOS) e **AppImageUpdate** (Linux) — riferimenti per
  l'auto-update per canale in Fase C; **Inno Setup + winget** restano il canale
  Windows.

---

## Domande aperte per il proprietario

1. **Priorità**: Linux o macOS per primo? La Fase A li copre entrambi insieme,
   ma spike, packaging e verifica manuale (serve una macchina Apple per macOS)
   vanno ordinati.
2. **Account Apple Developer** (99 USD/anno): disponibile o da aprire? Senza,
   niente `.dmg` notarizzato e la Fase C su macOS si ferma alla distribuzione
   "sblocca a mano" — da decidere prima di impegnare le settimane di Fase C.
3. **Packaging Linux**: AppImage (semplice, un file) o `.deb` (integrazione e
   dipendenze dichiarate)? Flatpak sì/no, sapendo del vincolo sandbox sui path?
4. **Windows**: MAUI resta per sempre come host Windows, o l'obiettivo finale è
   un'unica shell Photino anche lì (pensionando MAUI) una volta provata su
   Linux/mac?
5. **Segreti in Fase A**: accettabile documentare Data Protection non cifrato
   at-rest su Linux/mac per la prima uscita, chiudendolo con Keychain/libsecret
   in Fase C? Oppure Keychain/libsecret già in Fase A, allungandola?
6. **Domanda reale**: esistono già utenti/richieste Linux o macOS, o è
   esplorazione? Decide se la Fase A basta o se B/C hanno un perché.

Default proposti se non diversamente indicato: Fase A subito per entrambi gli OS;
AppImage come primo packaging Linux; Windows resta MAUI; segreti documentati in A
e chiusi in C.

---

## Ordine di esecuzione suggerito (riepilogo)

1. **Fase A (3–5 giorni)**: host web self-contained per Linux/macOS accanto
   all'installer Windows, CI a matrice, documentazione con limiti noti. Utenti
   veri e problemi reali a costo quasi zero, canale Windows intoccato.
2. **Fase B (spike 2–3 giorni, solo se c'è domanda)**: Photino.Blazor (o fork
   attivo) con UI vera e dataset grande su Linux e macOS; decisione go/no-go sui
   criteri di §B.2.
3. **Fase C (3–5 settimane, solo se B è go)**: shell Photino per Linux/macOS,
   segreti Keychain/libsecret, packaging AppImage/.deb e `.dmg`
   firmato/notarizzato, associazione `.log` per OS, auto-update per canale.
   Windows resta MAUI; unificazione eventuale dopo.
4. **Opzionale**: `ResourceSampler` Linux/mac (1–2 giorni), in qualsiasi momento.

## Stato

Piano scritto il 23 dicembre 2026 su branch `docs/piano-multipiattaforma` da
`main` `319d10b`. **Fase A implementata il 23 dicembre 2026** su branch
`feature/multipiattaforma-fase-a` (basato su questo branch), con i default
proposti in §Domande aperte: entrambi gli OS insieme, segreti documentati in A e
chiusi in C, Windows resta MAUI.

Cosa contiene la Fase A sul branch:

- **A.2 Launcher**: `packaging/AlyCE-LogAnalyzer.sh` (porta loopback libera da
  5000 in su, `ALYCE_PORT` per preferirne una, apertura browser, chiusura pulita
  con Ctrl+C) e `packaging/AlyCE-LogAnalyzer.command` per il doppio click su
  macOS. La porta era già configurabile via `LogAnalyzer:BindUrl`, quindi
  nessuna modifica all'app per questo; rimosso invece il `DefaultLogFolder`
  Windows di sviluppo dall'`appsettings.json` dell'host web.
- **A.1 Packaging**: `packaging/build-web-archives.ps1` pubblica l'host web
  self-contained per `linux-x64`/`osx-arm64`/`osx-x64`, aggiunge i launcher e
  produce `AlyCE-LogAnalyzer-<versione>-<rid>.tar.gz` con `web-archives.json`
  (nome + SHA256).
- **A.1 Workflow**: patch applicata da Gianpaolo il 28 dicembre 2026 (PR #31,
  branch `ci/multipiattaforma-workflows`): CI Windows/Ubuntu verde, con fix
  collaterale `LogWatcher` su Linux (creation time non è birth time senza btime:
  duplicati nel tail). Il job macOS automatico è stato cancellato da GitHub
  senza partire (capacità runner arm64), quindi il testing macOS diventa
  **facoltativo/manuale** (`workflow_dispatch`, input `run_macos`; patch in
  `docs/ci-macos-manuale/`, da applicare in locale: il connettore non ha il
  permesso `workflows`).
- **Fix collaterale (app, con voce in CHANGELOG)**: `UpdateDownload.SafeFileName`
  ora applica entrambi i separatori di path e l'insieme di caratteri invalidi
  Windows su ogni OS; prima su Linux/macOS un nome asset `..\..\evil.exe`
  sopravviveva intatto. È il fix che rende verde la suite fuori da Windows.
- **A.3 Documentazione**: sezione README "Linux and macOS" con download, avvio e
  limiti noti (associazione `.log`, drag&drop via upload, niente auto-update,
  prompt firewall UDP su macOS).
- **Segreti nel portachiavi (anticipato dalla Fase C)**: host web su macOS usa
  il Keychain, su Linux libsecret/Secret Service (`KeyringSecretProtector` in
  Core, token di riferimento `kr1:` nel database); fallback dichiarato a Data
  Protection con warning se nessun portachiavi è raggiungibile, e migrazione
  automatica dei valori precedenti alla prima lettura. Resta da verificare su
  macOS vero e su desktop Linux con GNOME Keyring/KWallet.

Verifiche fatte: publish `linux-x64` self-contained eseguito, launcher avviato,
HTTP 200 sulla home, chiusura pulita; suite test con runner in-process su Linux
(conteggi nel report del branch). Non verificato qui: macOS (nessuna macchina
Apple; il job CI macOS manuale è il controllo quando lanciato), publish
`osx-*` eseguito su macOS, prima release vera con lo step archivi.

Punti di decisione restanti: applicare la patch workflow e aprire la PR della
Fase A; domanda reale Linux/macOS prima dello spike Fase B; account Apple
Developer e packaging Linux prima della Fase C (§Domande aperte). Aggiornare
questo file man mano che le fasi avanzano, come fatto per
`docs/archive/piano-guardrail-ricerca.md`.

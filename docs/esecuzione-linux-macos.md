# AlyCE Log Analyzer su Linux e macOS — esecuzione, limitazioni, rilascio

> **Stato**: Fase A del [piano multipiattaforma](piano-multipiattaforma.md),
> implementata e mergiata su `main` (PR #29, 27 dicembre 2026). Su Linux e macOS l'app è
> l'host web esistente (`LogAnalyzer`, Blazor Server su loopback) pubblicato
> self-contained: stessa applicazione della versione desktop Windows, servita
> su una porta locale e mostrata nel browser. Non è ancora un'app desktop
> nativa per quei sistemi (Fasi B/C del piano).
>
> Questo documento spiega come eseguirla, cosa cambia rispetto a Windows e
> quali sono i prossimi passi per arrivare a un rilascio che includa gli
> archivi Linux/macOS. Per l'installazione su tutte le piattaforme in sintesi:
> Windows = Setup `.exe` (consigliato), winget (in attesa di accettazione) o
> ZIP portable `win-x64`; Linux/macOS = archivi `.tar.gz` qui sotto. Vedi
> anche README, sezione *Install*, e `QUICK-INFO.md` / `.it.md` / `.sq.md`.

---

## 1. Esecuzione su Linux

### Requisiti

- Linux x64 a 64 bit. L'archivio è self-contained: **non serve installare
  .NET** né WebView2.
- Un browser moderno (l'interfaccia è Blazor Server: Chrome/Edge/Firefox
  recenti vanno bene).
- Nessun diritto di amministratore: tutto gira come utente corrente, nella
  cartella estratta.

### Avvio

Dalla [pagina Releases](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases)
scarica `AlyCE-LogAnalyzer-<versione>-linux-x64.tar.gz`, estrailo dove vuoi e
avvia il launcher dalla cartella estratta:

```bash
tar -xzf AlyCE-LogAnalyzer-<versione>-linux-x64.tar.gz
./AlyCE-LogAnalyzer.sh
```

Se l'estrattore ha tolto il bit eseguibile allo script (può succedere con
alcuni gestori di archivi grafici), avvialo con:

```bash
bash AlyCE-LogAnalyzer.sh
```

### Cosa fa il launcher

`AlyCE-LogAnalyzer.sh` (in `packaging/` nel repo, copiato accanto al binario
nell'archivio):

1. cerca una porta loopback libera partendo dalla **5000** e salendo (fino a
   50 tentativi); con `ALYCE_PORT=5050 ./AlyCE-LogAnalyzer.sh` si preferisce
   una porta specifica, sempre salendo se è occupata;
2. avvia il server `LogAnalyzer` legato **solo a `127.0.0.1`** su quella porta
   (variabile `LogAnalyzer__BindUrl`): l'app non ha autenticazione, per
   progetto, quindi non è mai raggiungibile dalla rete. Il server accetta
   solo richieste con host loopback e same-origin (contro DNS rebinding e
   pagine web malevole), e il launcher genera un **token di accesso casuale
   per avvio** (`ALYCE_ACCESS_TOKEN`, scambiato con un cookie alla prima
   apertura) così altri utenti/processi locali non possono usarla: apri
   l'app dal launcher, un indirizzo salvato senza token viene rifiutato;
3. aspetta che il server risponda, stampa l'indirizzo
   (`http://127.0.0.1:<porta>`) e apre il browser di sistema (`xdg-open`);
   se non c'è un opener, stampa l'indirizzo da aprire a mano;
4. resta in primo piano: **Ctrl+C** (o la chiusura del terminale) ferma il
   server in modo pulito. Chiudere solo la scheda del browser non ferma
   l'app: il server continua a girare finché il terminale è aperto.
5. Se il binario ha perso il bit eseguibile nell'archivio (gli archivi sono
   creati su Windows, vedi §4), il launcher fa `chmod +x` prima di partire.

Se il server non parte su una porta (occupata all'ultimo momento), il
launcher riprova automaticamente sulla successiva.

### Dove stanno i dati

Database dell'app (skin, lingue, preset Grafana, testi salvati) in:

```
~/.local/share/TeamSystem/AlyCE Log Analyzer Data/alyce.db
```

È la cartella `LocalApplicationData` di .NET su Linux. I dati **non** stanno
nella cartella estratta: sostituire l'archivio per aggiornare non li tocca.
Le preferenze lato browser (path recenti, preset, lingua dell'interfaccia)
vivono nel `localStorage` del browser usato: cambiando browser o profilo si
riparte da zero su quelle.

### Strumento da riga di comando (`ala`)

L'archivio contiene anche la CLI, non è un download separato: cartella `cli/`
e script `ala` nella radice. Anonimizza file, cartelle e ZIP senza
interfaccia né browser:

```bash
./ala help
./ala anonymize app.log                       # -> app.anonymized.log
./ala anonymize ./logs -r -o ./clean -c rules.json
```

Se il bit eseguibile è andato perso: `bash ala ...`. Per un comando
globale: `ln -s "$PWD/ala" ~/.local/bin/ala`. Usa lo stesso JSON
della pagina Configurazione dell'app (`-c`). Dettagli: README e QUICK-INFO.

Esempio di `rules.json` (ogni sezione è facoltativa):

```json
{
  "literals": {
    "real-app-hosts": ["app-srv.example.test"],
    "realcustomers": ["acmegroup"]
  },
  "users": ["j.doe", "a.smith"],
  "ips": { "192.0.2.50": "203.0.113.10" },
  "regex": [
    { "pattern": "(?i)\\bDOE JOHN\\b", "replacement": "ROSSI MARIO" }
  ],
  "keepEmails": "(?i)^maintainer@"
}
```

- `literals`: valori reali da nascondere, raggruppati per categoria a scelta; ognuno diventa `<categoria>-N` (sempre lo stesso). Con `--exact-literals` solo parole intere.
- `users`: nomi utente da nascondere, ognuno diventa `user-N`.
- `ips`: IPv4 reale → IPv4 mostrato al suo posto (gli altri indirizzi sono sostituiti in automatico, salvo `--keep-ips`).
- `regex`: regole personalizzate (espressioni regolari .NET, backslash raddoppiati nel JSON), applicate per prime; `$1` indica il primo gruppo.
- `keepEmails`: espressione regolare degli indirizzi e-mail da lasciare invariati; tutti gli altri sono sostituiti.

### Note Linux

- **Listener UDP (Network Live Watch)**: usa `UdpClient` standard e funziona
  così com'è; su distro con firewall attivo la porta in ascolto potrebbe
  richiedere una regola, a seconda della configurazione.
- **Aggiornamento**: manuale. L'app segnala in sidebar quando esiste una
  release più recente, ma non si aggiorna da sola: scarica il nuovo archivio,
  estrailo e sostituisci la cartella (i dati restano, vedi sopra).

---

## 2. Esecuzione su macOS

### Quale archivio

| Archivio | Per |
|---|---|
| `AlyCE-LogAnalyzer-<versione>-osx-arm64.tar.gz` | Mac con Apple Silicon (M1 e successivi) |
| `AlyCE-LogAnalyzer-<versione>-osx-x64.tar.gz` | Mac con processore Intel |

In dubbio: menu Apple → *Informazioni su questo Mac* → voce *Chip* (Apple
Silicon) o *Processore* (Intel). Requisiti come Linux: self-contained, niente
.NET da installare, un browser moderno, nessun diritto di amministratore.

### Avvio

Estrai l'archivio (doppio click nel Finder, o `tar -xzf` da Terminale), poi:

- **doppio click su `AlyCE-LogAnalyzer.command`** nella cartella estratta:
  Finder lo esegue in Terminale e delega allo stesso launcher `.sh` di Linux;
- oppure da Terminale: `./AlyCE-LogAnalyzer.sh` (con `bash
  AlyCE-LogAnalyzer.sh` se il bit eseguibile è andato perso).

Porta, `ALYCE_PORT`, apertura browser (`open`), Ctrl+C per fermare: identici
a Linux (§1).

### Gatekeeper: l'archivio non è firmato né notarizzato

In Fase A non c'è firma con Developer ID né notarizzazione Apple (sono lavoro
di Fase C, con account Apple Developer). macOS mette in quarantena i file
scaricati dal browser e può rifiutare l'avvio di binari non firmati con un
messaggio tipo "impossibile aprire perché lo sviluppatore non può essere
verificato" o "il file è danneggiato".

Sblocchi, in ordine di preferenza:

1. **Click destro (o Ctrl+click) su `AlyCE-LogAnalyzer.command` → Apri**, poi
   conferma *Apri* nella finestra di dialogo. Vale una volta per quel file.
2. Se anche così viene bloccato: *Impostazioni di sistema → Privacy e
   sicurezza*, in basso compare il blocco recente con pulsante **Apri
   comunque**.
3. Da Terminale, per rimuovere la quarantena dall'intera cartella estratta:
   `xattr -dr com.apple.quarantine <cartella-estratta>`.

È il comportamento atteso per software non notarizzato, non un difetto
dell'archivio. Chi non vuole sbloccare a mano deve aspettare la Fase C.

### Dove stanno i dati

```
~/Library/Application Support/TeamSystem/AlyCE Log Analyzer Data/alyce.db
```

Come su Linux, fuori dalla cartella estratta: l'aggiornamento manuale
(sostituisci la cartella) non tocca i dati. Preferenze browser in
`localStorage`, come sopra.

### Note macOS

- **Firewall**: la prima volta che avvii il listener UDP di Network Live
  Watch, il firewall applicativo di macOS può chiedere se consentire le
  connessioni in entrata: è il listener che apre la sua porta. Consenti se
  vuoi ricevere log via rete.
- **Permessi cartelle (TCC)**: macOS protegge Documenti, Desktop, Download e
  altre posizioni: se carichi log da lì per path, il sistema può negare
  l'accesso finché non concedi il permesso al processo (Terminale, se avvii
  da lì) in *Privacy e sicurezza → File e cartelle* / *Accesso completo al
  disco*. Se un caricamento per path fallisce con accesso negato su una
  cartella protetta, è quasi certamente questo.

---

## 3. Limitazioni rispetto alla versione desktop Windows

La funzionalità di analisi è la stessa (stesso `LogAnalyzer.Core`): parsing,
ricerca con operatori/regex, guardrail, triage, live tail, listener UDP,
import Grafana, funzioni AI, localizzazione. Cambia il contenitore:

| Aspetto | Windows desktop | Linux/macOS (Fase A) |
|---|---|---|
| Finestra | App desktop con WebView2, icona e taskbar | Scheda del browser di sistema; il server va fermato dal terminale (Ctrl+C) |
| Associazione `.log` | Doppio click / menu contestuale "Open with AlyCE Log Analyzer" | **Assente**: il doppio click su un `.log` non apre l'app |
| Caricamento file | Dialog nativo + drag&drop con path | File browser interno per path; drag&drop sulla pagina **carica il file via HTTP locale** invece di passare il path: più lento e con duplicazione in memoria per file da centinaia di MB — per i log grandi usa il caricamento per path |
| Dialog file nativo | Sì (COM, parte dalla cartella dei log) | No (`UnsupportedLogFileDialog`): file browser interno o picker del browser |
| Aggiornamento | In-app con un click, o winget | **Manuale**: l'app segnala la nuova versione in sidebar e rimanda alla pagina release; scarichi il nuovo archivio e sostituisci la cartella |
| Segreti salvati | DPAPI (per utente Windows) | Keychain su macOS, Secret Service/libsecret su Linux (GNOME Keyring, KWallet): chiave API AI e token/cookie Grafana stanno nel portachiavi del sistema, nel database dell'app resta solo un riferimento. I segreti salvati da versioni precedenti migrano nel portachiavi alla prima lettura. Se nessun portachiavi è raggiungibile (sessione headless, niente D-Bus, libsecret assente) si ripiega su ASP.NET Core Data Protection con chiavi su disco **non cifrate**, e il log del server lo dichiara con un warning |
| Report risorse | CPU/batteria/nome CPU da registro e `kernel32` | `ResourceSampler` è protetto da `OperatingSystem.IsWindows()`: fuori da Windows i valori sono vuoti/"unknown", il report è parziale |
| Distribuzione | Installer Inno per-utente, winget | Archivio `.tar.gz` da estrarre; niente AppImage/.deb/.dmg, niente firma/notarizzazione macOS, niente winget |
| Porta e sessione | Nessuna porta esposta (WebView interna) | Server su `127.0.0.1:<porta>` senza autenticazione: **non esporlo** con proxy o bind diversi, chiunque raggiunga la porta ha l'app intera. La sessione vive nel browser: ricaricare la pagina è normale, chiudere la scheda non ferma il server |

Altre differenze minori: le preferenze in `localStorage` non migrano tra
browser/canali diversi; su macOS i prompt firewall/TCC di §2; su Linux
l'apertura automatica del browser dipende da `xdg-open`.

---

## 4. Prossimi passi per eseguire un rilascio

L'help breve per gli utenti finali, inserito automaticamente nelle note di
ogni GitHub Release dal workflow di release, è il template
[`release-notes-linux-macos.md`](release-notes-linux-macos.md): scelta
archivio, verifica SHA256, estrazione/avvio, Gatekeeper, aggiornamento
manuale, disinstallazione e limiti noti. Questo documento resta la guida
completa; se cambiano launcher, nomi archivio o limitazioni, aggiorna
entrambi.

Stato di partenza: Fase A è su `main` dal merge della PR #29 (27 dicembre
2026; launcher, `packaging/build-web-archives.ps1`, documentazione, fix
`UpdateDownload.SafeFileName`). Le modifiche ai workflow **non sono ancora
applicate**: stanno in `docs/multipiattaforma-fase-a/workflows.patch` perché
il connettore GitHub non ha il permesso `workflows` (vedi il README in
quella cartella). Finché la patch non è applicata, le release non includono
gli archivi Linux/macOS e la CI non gira su Ubuntu/macOS.

Checklist in ordine; **[tu]** = passo del proprietario, **[auto]** = lo fa
GitHub Actions o uno script.

### A. Applicare la patch dei workflow (Fase A già su `main`)

1. **[tu] Applica la patch dei workflow** su un branch da `main`, dal clone locale:
   ```bash
   git checkout main && git pull
   git checkout -b ci/multipiattaforma-workflows
   git apply docs/multipiattaforma-fase-a/workflows.patch
   git add .github/workflows/ci.yml .github/workflows/release.yml
   git commit -m "ci: test on Linux/macOS; release Linux/macOS web archives"
   git push
   ```
   (In alternativa copia i file pronti in
   `docs/multipiattaforma-fase-a/workflows/` sopra `.github/workflows/`.)
   Poi rimuovi la cartella `docs/multipiattaforma-fase-a/`, ormai inutile:
   `git rm -r docs/multipiattaforma-fase-a` in un commit separato o nello
   stesso.
2. **[tu] Apri la PR** del branch workflow verso `main`.
3. **[auto] CI a matrice**: `windows-latest` e `ubuntu-latest`
   (`fail-fast: false`). Il testing macOS è **facoltativo e manuale** dal
   28 dicembre 2026: il job automatico `macos-latest` è stato cancellato da
   GitHub senza partire (capacità runner arm64), quindi gira solo su richiesta
   (patch e istruzioni in `docs/ci-macos-manuale/`, da applicare in locale
   come la patch workflow: il connettore non ha il permesso `workflows`).
   Dopo il merge su `main`: Actions → CI → Run workflow → spunta `run_macos`.
   Consigliato prima di una release o dopo modifiche a percorsi specifici
   macOS (Keychain, launcher `.command`).
4. **[tu] Se un job CI fallisce** (Windows/Ubuntu automatici, o macOS lanciato
   a mano), correggi sul branch e ripusha finché sono verdi. Windows resta il
   gate di release.
5. **[tu] Smoke test manuale** prima del merge, se hai le macchine: archivio
   estratto su Linux (launcher, caricamento per path di un log grande,
   listener UDP) e su macOS (doppio click `.command`, sblocco Gatekeeper,
   prompt firewall UDP, caricamento da cartella protetta). In alternativa
   rimanda lo smoke test macOS a dopo la prima release e dichiaralo nelle
   note.
6. **[tu] Merge della PR workflow** su `main` (decisione tua). Da quel momento
   CI Windows/Ubuntu, job macOS manuale e archivi Linux/macOS nelle release
   sono attivi.

### B. Rilasciare la versione (processo esistente, invariato)

Il dettaglio è in README, sezione *Publishing a New Release*; in sintesi:

7. **[tu] Changelog**: verifica le voci sotto `## [Unreleased]` in
   `CHANGELOG.md` (diventano le note di release). Per la Fase A la voce già
   presente è quella del fix `SafeFileName`; launcher/archivi sono
   packaging/documentazione e non hanno voci, per la regola in vigore.
8. **[tu] Bump di versione**:
   `./set-version.ps1 <versione> -WhatIf`, poi `./set-version.ps1 <versione>`
   (branch `release/v<versione>` + PR).
9. **[auto + tu] CI verde e merge della PR di bump.**
10. **[tu] Tag sul commit mergiato**:
    ```powershell
    git checkout main; git pull
    ./set-version.ps1 <versione> -Tag
    git push origin v<versione>
    ```
    Il push del tag avvia il workflow di release. Ricorda: i tag `v*` sono
    protetti da ruleset, un tag pushato non si sposta.
11. **[auto] Workflow Release**: test, publish Windows una volta, ZIP +
    installer Inno, poi il nuovo step 10b esegue
    `packaging/build-web-archives.ps1` (cross-publish self-contained
    `linux-x64`/`osx-arm64`/`osx-x64`, launcher inclusi, `.tar.gz` +
    SHA256) e crea la GitHub Release con tutti gli asset. Il percorso
    Windows/winget è invariato.

### C. Verificare e chiudere

12. **[tu] Verifica la release pubblicata**: asset presenti e coerenti —
    `AlyCE-LogAnalyzer-Setup-<versione>.exe`,
    `AlyCE-LogAnalyzer-<versione>-win-x64.zip` e i tre
    `AlyCE-LogAnalyzer-<versione>-<rid>.tar.gz`; tabella Downloads, sezione
    SHA256 e requisiti nelle note includono gli archivi e la sezione
    *Linux and macOS: install and run* (dal template
    `docs/release-notes-linux-macos.md`, con la versione sostituita); hash
    dichiarati =
    hash degli asset scaricati.
13. **[tu] Smoke test dagli archivi scaricati** (non dal publish locale):
    estrai `linux-x64` su Linux e avvia `./AlyCE-LogAnalyzer.sh` (se serve,
    `bash AlyCE-LogAnalyzer.sh`); idem `osx-arm64`/`osx-x64` su macOS con
    `.command`. Controlla versione in sidebar, caricamento di un log per
    path, chiusura pulita con Ctrl+C. È la verifica del bit eseguibile negli
    archivi creati su Windows.
14. **[tu] Winget come sempre** (solo canale Windows):
    `./setup-winget.ps1` dopo la release pubblicata (manifest, PR qui, PR su
    microsoft/winget-pkgs); `-NoSubmit` per fermarti prima della submission.
15. **[tu] Annuncio**: README e note di release già descrivono download e
    limiti Linux/macOS; se annunci altrove, dichiara che è Fase A (browser
    locale, aggiornamento manuale, macOS non notarizzato) per non creare
    aspettative da app desktop.

Dopo la prima release con gli archivi, i rilasci successivi non richiedono
passi extra: lo step 10b gira a ogni tag. Restano fuori da questo processo,
come decisioni separate: spike Photino (Fase B), shell desktop, packaging
nativo e notarizzazione (Fase C) — vedi
[`piano-multipiattaforma.md`](piano-multipiattaforma.md).

### D. Restyling logo — da fare prima della prossima release

Concept approvato dal proprietario il 28 dicembre 2026, **non ancora
attuato**: documento di log bianco con righe indaco e pallini di severità
verde (info), arancio (warning) e rosso (error); ala sul lato
**destro** del documento, che lo abbraccia dal basso coprendo pulito
l'angolo in basso a destra, divisa in **3 sfumature longitudinali**
distinte di viola lungo il profilo dell'ala (banda sinistra chiara a
ridosso del documento, centrale media, destra/esterna scura verso le
punte, con separazioni curve parallele al profilo e clippate nella
silhouette); sfondo navy con angoli
arrotondati. Anteprima vettoriale del concept:
[`assets/alyce-logo-concept-v1.svg`](assets/alyce-logo-concept-v1.svg)
(riproduzione vettoriale fedele del PNG approvato 1600×1600: silhouette
dell'ala tracciata dai pixel dell'originale, proporzioni, pallini, righe e
colori campionati dall'immagine; verificata con confronto fianco a fianco
del rendering SVG contro il PNG. Il PNG originale non è nel repo perché il
connettore GitHub accetta solo file di testo UTF-8, niente binari: per
aggiungerlo identico byte per byte dal clone locale, salvare il file
approvato come `docs/assets/alyce-logo-concept-approved.png` ed eseguire
`git add docs/assets/alyce-logo-concept-approved.png`,
`git commit -m "docs: add approved logo concept PNG"` e `git push` sul
branch `docs/logo-restyling-roadmap`.)

![Concept logo AlyCE](assets/alyce-logo-concept-v1.svg)

Sono previste **tre varianti** del logo:

- **Su sfondo navy** (concept sopra): per icona dell'app, installer e
  favicon da 32 px in su, dove serve un fondo definito e riconoscibile.
- **Su sfondo trasparente**:
  [`assets/alyce-logo-concept-v1-transparent.svg`](assets/alyce-logo-concept-v1-transparent.svg)
  — stessa ricostruzione vettoriale senza il riquadro navy, per README,
  splash e usi su sfondi vari. Il documento ha un bordo viola
  (`#8a2be1`, come in `icona_trasparente.ico`, aggiunto il 29 dicembre
  2026) così resta definito anche su fondo chiaro; verificare comunque
  il contrasto su tema chiaro e scuro all'attuazione. Sempre il
  29 dicembre 2026 l'ala di questa variante è stata ridisegnata il più
  simile possibile a quella dell'ico: ala piumata larga a strati con
  separazioni tra le piume, gradiente viola lucido e riflesso; è una
  ricostruzione vettoriale, la resa lucida dell'ico resta approssimata.
  Le varianti navy e favicon mantengono per ora l'ala stilizzata
  approvata: all'attuazione decidere se allinearle.
- **Semplificata per favicon 16×16**:
  [`assets/alyce-logo-favicon-16.svg`](assets/alyce-logo-favicon-16.svg)
  — preparata il 28 dicembre 2026 dopo la prova di leggibilità (a 16 px
  il logo completo è illeggibile: restano solo macchie bianca e viola;
  da 32 px in su si legge bene e da 48 px si distinguono i tre pallini).
  Ala viola ingrandita e dominante a destra, documento bianco senza
  righe salvo una spessa, un solo pallino rosso grande, sfondo navy a
  tutto campo. Verificata renderizzandola a 16/24/32/48/64 px: a 16 px
  documento, pallino e ala restano distinguibili. Usare questa variante
  solo per la favicon 16×16; da 32 px in su usare il logo completo.
  Alternativa in attesa di scelta:
  [`assets/alyce-logo-favicon-16-dots.svg`](assets/alyce-logo-favicon-16-dots.svg)
  — solo i tre puntini colorati, nessuna linea.

![Variante semplificata favicon 16x16](assets/alyce-logo-favicon-16.svg)

**Icone `.ico` v2 fornite dal proprietario il 28 dicembre 2026**
(`icone_ico-v2.zip`, logo con ala a destra e pallini di severità). Quattro
file `.ico` multi-risoluzione, ciascuno con 16, 32, 48, 64, 128 e 256 px:

- `icona_trasparente.ico` — sfondo trasparente;
- `icona_blu_navy_squircle.ico` — sfondo blu navy, angoli arrotondati
  (squircle), coerente con il concept approvato;
- `icona_blu_navy_circolare.ico` — sfondo blu navy circolare;
- `icona_blu_navy_quadrata.ico` — sfondo blu navy quadrato.

Destinazione suggerita nel repo: `docs/assets/icone-ico-v2/` (archivio delle
icone fornite, accanto agli SVG del concept); al momento dell'attuazione,
l'icona scelta per installer/eseguibile va copiata anche nella posizione
usata da Inno Setup/packaging. I file `.ico`/`.zip` sono binari e **non sono
committabili tramite il connettore GitHub** usato da Muse (accetta solo file
di testo UTF-8, niente binari): vanno aggiunti dal clone locale sul branch
`docs/logo-restyling-roadmap` con:

```bash
git fetch origin
git checkout docs/logo-restyling-roadmap
git pull
mkdir -p docs/assets/icone-ico-v2
unzip -o /percorso/icone_ico-v2.zip -d docs/assets/icone-ico-v2
git add docs/assets/icone-ico-v2
git commit -m "docs: add owner-provided v2 ICO logo icons"
git push
```

Passi di attuazione, da completare **prima** di taggare la prossima release
(punto 10), in un branch dedicato:

- [ ] Vettorializzare definitivamente il concept in SVG pulito e sostituire
  `LogAnalyzer.Maui/Resources/AppIcon/appicon.svg` e `appiconfg.svg`
  (foreground senza sfondo, secondo la convenzione MAUI in
  `LogAnalyzer.Maui/ICON_SETUP.md`).
- [ ] Rigenerare le favicon web (`LogAnalyzer/wwwroot/favicon.png` e
  `LogAnalyzer.Maui/wwwroot/favicon.png`) e lo splash
  (`LogAnalyzer.Maui/Resources/Splash/splash.svg`).
- [ ] Aggiornare l'icona dell'installer Inno Setup (candidata: una delle
  `.ico` v2 in `docs/assets/icone-ico-v2/`, vedi sopra) e verificare che
  installer, ZIP portable e winget mostrino la nuova icona.
- [ ] Aggiornare README (variante trasparente) e social preview del
  repository GitHub, verificando il contrasto su tema chiaro e scuro.
- [ ] Verificare la leggibilità a 16×16 e 32×32 px sulle icone definitive
  (la variante semplificata per la favicon 16×16 è già preparata, vedi
  sopra; da 32 px in su usare il logo completo).
- [ ] Solo quando il nuovo logo entra davvero in app/installer, aggiungere
  la voce in `CHANGELOG.md` (regola in vigore: changelog solo per modifiche
  ad app o installer, non per roadmap/documentazione).

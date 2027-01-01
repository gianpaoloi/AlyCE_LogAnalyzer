# AlyCE Log Analyzer — Info rapide

Leggi, filtra e segui i log applicativi strutturati su Windows, Linux e macOS. Questa pagina è inclusa anche nello ZIP portable Windows come `README.txt`.

AlyCE Log Analyzer è un progetto personale di Gianpaolo (gianpaoloi), non è un prodotto TeamSystem e non è affiliato né approvato da TeamSystem.

## Installazione

Ogni release è pubblicata nella [pagina Releases](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases) del repository. Su Windows scegli Setup, winget o ZIP portable; su Linux e macOS usa l'archivio `.tar.gz` (sezione 4).

### 1. Setup (consigliato)

1. Scarica `AlyCE-LogAnalyzer-Setup-{version}.exe` dall'ultima release.
2. Eseguilo. Non servono i diritti di amministratore.
3. Avvialo dalla voce **AlyCE Log Analyzer** del menu Start. Seleziona **Create a desktop icon** durante l'installazione se vuoi un'icona sul desktop.

Il setup:

- installa per utente, in `%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer`;
- installa il Microsoft Edge WebView2 Runtime quando manca;
- aggiunge la voce **Open with AlyCE Log Analyzer** nel menu di scelta rapida (clic destro) per i file `.log`;
- permette all'app di aggiornarsi da sola in seguito (vedi la sezione Aggiornamenti).

Per disinstallare, usa la voce **Uninstall AlyCE Log Analyzer** del menu Start.

### 2. winget (non ancora disponibile)

```
winget install gianpaoloi.AlyCELogAnalyzer
```

Questo comando funziona solo dopo che il pacchetto sarà accettato nel repository della comunità winget. Fino ad allora usa il download Setup qui sopra.

### 3. Versione portable (ZIP)

Usa la versione portable quando non puoi o non vuoi installare: un computer con restrizioni, una cartella di rete o una chiavetta USB. Non richiede diritti di amministratore e non scrive nulla nel registro.

1. Scarica `AlyCE-LogAnalyzer-{version}-win-x64.zip` dalla [pagina Releases](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases) ed estrailo dove vuoi: una cartella locale, una cartella di rete o una chiavetta USB.
2. Fai doppio clic su `Launch.bat`, oppure esegui direttamente `Application\LogAnalyzer.Maui.exe`.

Lo ZIP si estrae in questa struttura:

```
AlyCE-LogAnalyzer-{version}-win-x64/
├── Application/       l'app e il suo runtime
├── Launch.bat         la avvia da qualunque posizione la estrai
└── README.txt         questa pagina
```

Non viene installato nulla e nulla viene scritto nel registro. Il WebView2 Runtime deve essere già presente (vedi la sezione Requisiti di sistema). Lo ZIP non si aggiorna da solo: scarica il nuovo ZIP quando viene pubblicata una release.


### 4. Linux e macOS (archivio `.tar.gz`)

Su Linux e macOS l'app è la versione web self-hosted: la stessa app, eseguita come server
autonomo su una porta loopback con il browser come interfaccia. Non servono runtime .NET,
installer né diritti di amministratore.

1. Scarica l'archivio per il tuo sistema dalla [pagina Releases](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases):
   `AlyCE-LogAnalyzer-{version}-linux-x64.tar.gz` (Linux x64),
   `AlyCE-LogAnalyzer-{version}-osx-arm64.tar.gz` (macOS Apple Silicon) oppure
   `AlyCE-LogAnalyzer-{version}-osx-x64.tar.gz` (macOS Intel).
2. Estrailo dove vuoi e avvia il launcher dalla cartella estratta:
   `./AlyCE-LogAnalyzer.sh` su Linux; su macOS puoi fare doppio click su
   `AlyCE-LogAnalyzer.command` nel Finder. Se il bit eseguibile è andato perso, usa
   `bash AlyCE-LogAnalyzer.sh`.
3. Il launcher sceglie una porta loopback libera (5000 di default; imposta `ALYCE_PORT`
   per preferirne un'altra), apre il browser e ferma il server con Ctrl+C. Si lega solo a
   `127.0.0.1`, quindi non è mai raggiungibile dalla rete, e il launcher lo protegge con un
   token di accesso casuale per avvio, scambiato con un cookie: apri l'app dal launcher,
   perché un indirizzo salvato senza token viene rifiutato.

Su macOS l'archivio non è ancora firmato né notarizzato, quindi Gatekeeper può rifiutare
il primo avvio: click destro su `AlyCE-LogAnalyzer.command` → **Apri** → **Apri**, oppure
*Impostazioni di sistema → Privacy e sicurezza → Apri comunque*. Su Linux/macOS non ci
sono associazione `.log` né aggiornamento automatico: carica i file per percorso con il
file browser interno e aggiorna sostituendo la cartella estratta (i dati stanno fuori).
I segreti salvati vanno nel Keychain macOS / Secret Service Linux. Guida completa:
[`docs/esecuzione-linux-macos.md`](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/blob/main/docs/esecuzione-linux-macos.md).

### Installazione silenziosa (Windows, per l'IT)

Il pacchetto Setup accetta i parametri standard di Inno Setup:

```
AlyCE-LogAnalyzer-Setup-{version}.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-
```

Usa `/SILENT` al posto di `/VERYSILENT` per mostrare una finestra di avanzamento.

## Aggiornamenti

L'app desktop controlla se esiste una release più recente quando si avvia. Se c'è, sopra la versione nella barra laterale compare una riga **Update to v…**.

- **Installata con Setup:** clicca sulla riga, leggi le note di rilascio e premi **Scarica e installa**. L'app scarica il pacchetto Setup, verifica il suo SHA256 rispetto alla release, lo installa in modo silenzioso e si riavvia sulla nuova versione.
- **ZIP portable:** la riga porta solo alla pagina della release. Scarica il nuovo ZIP ed estrailo di nuovo.
- **Archivio Linux/macOS:** la riga porta solo alla pagina della release. Scarica il nuovo `.tar.gz`, estrailo e sostituisci la vecchia cartella; i dati stanno fuori dalla cartella estratta.

## Requisiti di sistema

**Windows**

- Windows 10 versione 17763 (1809) o successiva, oppure Windows 11. x64.
- Non serve un runtime .NET; il pacchetto è autonomo.
- Si consigliano almeno 4 GB di RAM.
- **Microsoft Edge WebView2 Runtime**: l'interfaccia dell'app gira al suo interno. È incluso in Windows 11 e nella maggior parte dei Windows 10 aggiornati. Il setup lo installa quando manca. Lo ZIP richiede che sia già presente; scaricalo dalla [pagina WebView2 di Microsoft](https://developer.microsoft.com/microsoft-edge/webview2/) (non servono i diritti di amministratore).

**Linux e macOS**

- Linux x64, oppure macOS Apple Silicon / Intel. Pacchetto autonomo: niente runtime .NET, niente WebView2, niente diritti di amministratore.
- Un browser moderno (Chrome, Edge o Firefox recenti) per l'interfaccia.
- Si consigliano almeno 4 GB di RAM.

## Avvio rapido

1. Avvia l'app dal menu Start, dall'icona sul desktop o da `Launch.bat` su Windows; su Linux/macOS avvia il launcher (sezione 4) e usa la scheda del browser che apre.
2. Carica i log in uno dei modi sotto. I modi basati su file usano il pannello **Carica file**.
3. Leggi il risultato in **Panoramica**, usa **Esplora** per ogni riga e **Triage** per errori e avvisi raggruppati.

### Modi per caricare i log

- **Percorso di cartella o di file:** scrivi un percorso di cartella (locale o `\\server\share`) e premi **Carica**. Clicca nella casella del percorso vuota per scegliere una cartella già usata.
- **Trascina o scegli:** trascina sulla zona di caricamento file `.log` o uno ZIP, oppure cliccala per sceglierli.
- **Export `.json` di Grafana:** in Grafana, usa **Download logs** nella pagina Logs per salvare un file `.json`. Trascinalo sulla zona di caricamento oppure sceglilo allo stesso modo. Viene letto come un file `.log`, e file `.log`, `.zip` e `.json` si possono caricare insieme.
- **Incolla dagli appunti:** copia delle righe da un altro programma, poi premi **Incolla** nel pannello, oppure premi Ctrl+V in qualunque punto della pagina. Le righe incollate vengono caricate come un unico log.
- **Apri con:** con l'installazione Setup, fai clic destro su un file `.log` in Esplora file e scegli **Open with AlyCE Log Analyzer**.
- **Grafana Cloud:** importa i log da una pagina Loki, con i suoi filtri e l'intervallo di tempo. La sezione Import da Grafana Cloud qui sotto spiega i passaggi.
- **File che sta ancora crescendo:** **File Live Watch** lo segue mentre vengono scritte nuove righe. La sezione delle pagine qui sotto lo descrive.
- **Eventi inviati dalla rete:** **Network Live Watch** riceve eventi NLog senza alcun file. La sezione delle pagine qui sotto mostra come configurarlo.

## Le pagine

La barra laterale raggruppa le pagine in due. **Analisi dei file** lavora sui file di log già presenti sul disco. **Monitoraggio live** lavora sugli eventi che arrivano adesso.

### Panoramica

Statistiche riassuntive, volume dei log nel tempo e grafici di ripartizione per i log caricati.

### Esplora

Ogni riga di log con filtri avanzati. Cerca nel testo del messaggio, filtra per livello, ambiente, azienda o tempo dalle intestazioni delle colonne, e aggiungi colonne facoltative da **Aggiungi colonne…**. Clicca su una riga qualunque per la voce completa, con il messaggio intero e lo stack trace.

Scegli una modalità in **Raggruppa duplicati** sopra la griglia per collassare le righe ripetute. **Messaggi simili** raggruppa le righe con stesso livello, logger e signature del messaggio, quindi messaggi che differiscono solo per numeri, id o valori tra virgolette contano come un gruppo. **Messaggio esatto** confronta il testo così com'è. **Simili, ogni logger** ignora il logger. Ogni gruppo diventa una riga sola con conteggio `xN` e prima/ultima occorrenza, e i totali mostrano righe e gruppi. Espandi un gruppo per elencare le occorrenze e aprirne una qualunque; il raggruppamento è solo visualizzazione, export e conteggi altrove usano ogni riga. Ordina i gruppi per prima apparizione o più frequenti; la scelta viene ricordata. Con il raggruppamento attivo, **CSV raggruppato** nel menu di download scrive una riga per gruppo con conteggio e prima/ultima occorrenza. Lo stesso controllo è nelle griglie File e Network Live Watch, dove collassa le ripetizioni a schermo mentre buffer e contatori conservano ogni riga.

**Viste salvate** si trovano in **Ricerca e opzioni** (apri prima **Avanzate**): scrivi un nome e premi **Salva vista** per conservare ricerca, filtri messaggio e logger, regole avanzate, selezioni livello/ambiente/azienda, logger esclusi, colonne visibili, raggruppamento duplicati e suo ordinamento. Scegli una vista e premi **Applica** per ripristinarla sulle righe già caricate, senza ricaricare i dati; **Rinomina** ed **Elimina** agiscono sulla vista scelta, e salvare con un nome esistente sostituisce quella vista. La finestra temporale non viene salvata e applicare una vista la cancella. Le viste restano nel database dell'app, sopravvivono ai riavvii e sono incluse in export/import configurazione, la cui anteprima mostra solo nomi e conteggio.

### Triage

**Analisi incidente** risponde a *cosa c'è di nuovo da quando funzionava?* Carica un dataset noto buono e premi **IMPOSTA BASELINE**: vengono tenute solo statistiche aggregate per firma (livello, logger, firma mascherata, conteggio, prima/ultima occorrenza, un campione), non le righe, quindi la memoria non raddoppia. Poi carica il dataset dell'incidente: Triage elenca **firme nuove** (errori prima), **firme scomparse** e **volume cambiato**. La chiave è livello + logger + firma, e la firma maschera numeri, id e valori quotati, così lo stesso errore con id diversi non risulta nuovo; un cambio di logger o livello appare come scomparsa più nuova.

**REPORT HTML** scarica un singolo file HTML autonomo che funziona offline, con riepilogo, confronto con la baseline se impostata e gruppi principali (fino a 100 per sezione). Le stringhe del log sono mascherate dal redattore AI e sottoposte a escaping HTML, e l'intestazione dichiara quanti valori sono stati mascherati. La redazione è best-effort, non una garanzia, e l'anonimizzazione incompleta è dichiarata con un avviso: revisiona sempre il report prima di condividerlo.

Gli stessi errori e avvisi, raggruppati per firma del messaggio. Le parti variabili di un messaggio (id, GUID, percorsi, durate) vengono normalizzate prima del raggruppamento. Clicca su una riga per vedere le occorrenze che la compongono.

### File Live Watch

Segue un file di log mentre cresce, su un percorso locale o su una condivisione UNC. Seleziona **from start** per leggere prima il contenuto esistente. Deseleziona **auto-scroll** per leggere una riga mentre il tail continua; **Show N new lines** ti riporta alle ultime.

### Network Live Watch

Riceve gli eventi di log inviati in rete dal target `NLogViewer` di NLog, senza alcun file di log.

1. Aggiungi questo al `NLog.config` dell'applicazione che invia gli eventi, poi riavviala:

   ```xml
   <target name="viewer" xsi:type="NLogViewer"
           address="udp://127.0.0.1:9999"
           includeScopeProperties="true" />
   <logger name="*" minlevel="Trace" writeTo="viewer" />
   ```

   `includeScopeProperties` riempie le colonne Machine, Company, Username e Cid. È disattivato per impostazione predefinita. Con NLog 6 il target arriva dal pacchetto `NLog.Targets.Network`; NLog 5 lo include già.
2. Nella pagina, imposta la stessa porta e premi **Avvia l'ascolto**. La pagina mostra lo snippet per quella porta, con un pulsante **Copia**.
3. Per impostazione predefinita la pagina ascolta solo su questo computer (127.0.0.1). Seleziona **all interfaces** per accettare eventi anche dagli altri computer.

Se non compare nulla, controlla che la porta coincida, che l'applicazione sia stata riavviata e il badge **N datagrams ignored**: significa che arriva qualcosa che non è un evento NLogViewer.

## Lavorare con i log

### Caricamento

- Scrivi un percorso di cartella e premi **Carica**, oppure clicca nella casella del percorso vuota per scegliere una cartella già usata. Gli ultimi 12 percorsi vengono ricordati tra una sessione e l'altra.
- **include DEBUG** è selezionato per impostazione predefinita, quindi vengono caricate anche le righe di debug. Deselezionalo per saltarle e usare molta meno memoria.
- L'avanzamento mostra la fase corrente, per esempio *parsing 7 / 31 files*, poi *sorting and computing statistics*.
- Clicca l'intestazione **Carica file** per chiudere il pannello quando hai finito.

### Filtri

- Usa le intestazioni delle colonne per filtrare per livello, logger o contenuto del messaggio.
- I filtri multipli si combinano.
- I filtri restano attivi quando cambi pagina.

### Grafico dei volumi dei log

- Il grafico sopra la griglia di Esplora mostra le voci nel tempo, impilate per livello, e riflette sempre i filtri in uso.
- La dimensione delle barre si adatta all'intervallo di tempo, indicata per esempio come *1h per bar*.
- Trascina sulle barre per filtrare la griglia su quella finestra temporale. Un singolo clic seleziona una barra. La **x** sul chip cancella la finestra.
- Clicca un livello nella legenda per filtrarlo. Passa sopra una barra per i conteggi esatti.

### Esportazione

Usa **Scarica** per esportare i risultati filtrati come CSV o come righe `.log` originali.

## File grandi e ricerca

### Protezione per file grandi (guardrail)

- Prima del caricamento, l'app stima il numero di voci e la memoria necessaria, e li confronta con la memoria disponibile per l'app.
- Se il caricamento sembra troppo grande, una finestra **Questo caricamento è molto grande** mostra la stima (voci, RAM, picco, RAM disponibile). Scegli **Annulla**, **Carica comunque** oppure **Carica meno**. Spunta **Non chiedere più in questa sessione** per saltare la finestra.
- **Carica meno** carica solo l'ultima ora, 6 ore, 24 ore, 3, 7, 14 o 30 giorni, contati a ritroso dalla voce più recente dei file (non da oggi), e se vuoi salta le righe DEBUG. La stima viene ricontrollata su ciò che resta. Se un caricamento è troppo grande per essere caricato per intero, è la strada da seguire. Il pannello indica poi quale parte è stata caricata.
- I caricamenti grandi sono progressivi: le voci lette finora sono già ricercabili mentre il resto è ancora in elaborazione, e il pannello mostra *N voci caricate finora*.
- Se annulli un caricamento, mantieni quanto letto, indicato come **risultato parziale**. Clicca **Ricarica** per rileggere gli stessi file o la stessa cartella.
- **Risorse → Questa app → Stimato** mostra, per l'ultimo caricamento, righe e memoria stimate accanto a quelle reali. La stessa riga compare sotto il riepilogo *Caricate…* nel pannello di caricamento.

### Linguaggio di query

Digita nella casella di ricerca di Esplora (anche in File e Network Live Watch):

- Le parole semplici formano una frase: `connection timeout`. Combina con `AND`, `OR`, `NOT` (maiuscolo), raggruppa con le parentesi e nega con `-termine`.
- Cerca in un campo con `campo:valore`. `level`, `env` e `company` corrispondono esattamente (aggiungi `*` per un prefisso, ad esempio `level:ERR*`). `logger`, `user`, `cid`, `thread`, `source`, `file` e `msg` corrispondono come sottostringa.
- Le espressioni regolari vanno tra barre, con flag opzionali `i m s x`: `msg:/timeout after \d+ ms/i`.
- Esempio: `level:ERROR AND (logger:Db OR logger:Jobs) NOT "cache miss"`.
- Il risultato di una ricerca su dati molto grandi si calcola in background, può essere interrotto digitando altro (la ricerca parte dopo una breve pausa) e non blocca la pagina. Gli errori di sintassi compaiono accanto alla casella.
- Una query non valida viene segnalata invece di non mostrare nulla in silenzio.

### Regole avanzate (testo o regex)

- Ogni riga di regola cerca un testo letterale, oppure un'espressione regolare se **Regex** è spuntato. Le righe di regola non usano il linguaggio di query.
- Una regex che impiega troppo tempo viene interrotta dopo 100 ms.

### Aiuto e AI per le query

- Clicca il pulsante **i** accanto a una casella di ricerca o a una regola per vedere la sintassi con esempi.
- Clicca il pulsante rosso con la scintilla, oppure **Chiedi all'AI di scrivere la query** nel popup di aiuto, per descrivere a parole ciò che vuoi. L'AI propone una query (o una regola); controllala e clicca **Usa**. Le proposte non valide vengono rifiutate. La richiesta viene prima mostrata in anteprima e resa anonima come ogni altra chiamata AI.

## Import da Grafana Cloud

Panoramica, Esplora e Triage possono caricare i log direttamente da Grafana Cloud Loki.

1. Apri nel browser la pagina dei log di Loki e copia il suo indirizzo.
2. Nella finestra di import, incolla l'indirizzo nella casella del link, oppure premi **Incolla link** per leggerlo dagli appunti. **Apri link** apre il link incollato in una nuova scheda, oppure la pagina Explore di Grafana se la casella è vuota. Premi **Carica** per riempire team, servizio, ambiente, filtri e intervallo di tempo dal link.
3. Scegli un accesso: il cookie `grafana_session` della tua sessione del browser, oppure un token di service account. Clicca **?** accanto alla casella per sapere dove trovare l'uno o l'altro.
4. Premi **Importa log**. Le righe compaiono mentre vengono scaricate, e **Annulla** conserva le righe caricate fino a quel momento.

Per ricordare l'accesso alla prossima volta, seleziona **Ricorda l'accesso su questo computer**. Il token o il cookie viene salvato cifrato: per questo account Windows nell'app desktop, oppure con le chiavi del server nell'app web. **Dimentica l'accesso** lo elimina. Tratta cookie o token come una password, e usa **Dimentica l'accesso** su un computer condiviso.

## Assistente AI (facoltativo)

L'assistente AI è disattivato finché non aggiungi un provider. Il testo dei log viene inviato via internet al provider solo quando lo chiedi, mai in background.

### Configurare un provider

1. Fai clic su **AI** nella barra superiore.
2. Premi **Aggiungi provider**, scegli il tipo e compila i suoi campi:
   - **Claude (Anthropic)** o **ChatGPT (OpenAI)**: una chiave API e un modello.
   - **Altro gateway o modello locale**: un indirizzo e un modello, più una chiave API se il server la richiede.
3. Premi **Prova connessione**. Compare un segno verde quando il provider risponde. Premi **Salva**.
4. Premi **Usa per le spiegazioni** sul provider che vuoi attivo. Puoi salvarne più d'uno e passare da uno all'altro.

La chiave API è salvata cifrata su questo computer. Una chiave non viene mai inviata a un indirizzo via `http` semplice, a meno che l'indirizzo non sia questo computer.

Ogni provider salvato mostra i token usati tramite di lui. **Azzera utilizzo** ne cancella i totali.

### Provider compatibili

- **Claude (Anthropic):** l'API di Claude. L'indirizzo è fisso. Usa una chiave API dalla Claude Console.
- **ChatGPT (OpenAI):** l'API di OpenAI. L'indirizzo è fisso. Usa una chiave API dalla piattaforma OpenAI.
- **Google Gemini (API nativa):** l'API `generateContent` di Gemini. Usala per l'endpoint di Google o per un gateway che serve Gemini in modo nativo, come Databricks AI Gateway. Inserisci l'indirizzo fino alla radice del gateway, per esempio `https://<workspace>.azuredatabricks.net/ai-gateway/gemini`; l'app aggiunge `/v1beta/models/<modello>:generateContent`. Inserisci il nome del modello come lo elenca l'endpoint, e il token o la chiave richiesti dal gateway (per Databricks, un personal access token). L'indirizzo di Google è precompilato. Per una chiave di [Google AI Studio](https://aistudio.google.com/), mantieni quell'indirizzo, inserisci un nome di modello come `gemini-2.5-flash` e incolla la chiave; l'app la invia nell'intestazione `x-goog-api-key` richiesta da Google.
- **OpenAI Responses API:** l'API `/v1/responses` di OpenAI, usata dai modelli OpenAI più recenti, e i gateway che la offrono, come Databricks AI Gateway. Inserisci l'indirizzo fino alla radice del gateway, per esempio `https://<workspace>.azuredatabricks.net/ai-gateway/mlflow`; l'app aggiunge `/v1/responses`. Inserisci il nome del modello come lo elenca l'endpoint, e il token o la chiave richiesti dal gateway. L'indirizzo di OpenAI è precompilato.
- **Altro gateway o modello locale:** qualsiasi server che offre l'API chat-completions di OpenAI (`/v1/chat/completions`). Esempi: un gateway LiteLLM, che può instradare verso Gemini, Claude e altri modelli; Ollama; LM Studio; vLLM; il server llama.cpp. Inserisci l'indirizzo del server, con o senza `/v1`, il nome del modello esattamente come lo elenca il server, e una chiave API solo se il server la richiede.

Non supportati direttamente: Azure OpenAI e altri formati che non sono né OpenAI né Gemini. Raggiungili tramite un gateway che offre un endpoint compatibile con OpenAI o con l'API nativa di Gemini. Solo i tipi Claude e ChatGPT hanno indirizzi fissi; una chiave non viene mai inviata via `http` semplice se l'indirizzo non è questo computer, quindi un gateway remoto richiede `https`.

### Dove l'AI aiuta

- **Dettaglio log** (Esplora, Live, Network): **Spiega** descrive un messaggio e la sua probabile causa. In Esplora, **Trova log correlati** elenca le voci con lo stesso CID, o lo stesso thread entro due minuti nello stesso ambiente. Queste righe correlate sono incluse nella spiegazione.
- **Triage**: **Analizza i cluster con AI** ordina i gruppi a schermo in *Correggere presto*, *Guardare più tardi* e *Probabile rumore*. Ogni cluster ha anche **Spiega** e **Bozza di segnalazione con AI**. La bozza si apre su GitHub nel browser, dove premi ancora Invia. L'app non la pubblica mai.
- **Panoramica**: **Riepiloga con AI** descrive il file caricato. Per un file di 50.000 voci o più, l'app chiede prima conferma.
- **Esplora**: scrivi una domanda con parole semplici, per esempio *errori dei pagamenti di ieri*, e **Chiedi** imposta i filtri. Con un intervallo selezionato sul grafico, **Perché è cambiato?** confronta quell'intervallo con un periodo della stessa durata che lo precede, e **Riepiloga questo intervallo** lo descrive. Un intervallo grande chiede conferma prima.
- **Live**: **Spiega i nuovi errori con AI** mette in coda ogni nuovo errore in attesa della tua approvazione. Non viene inviato nulla finché non premi **Invia** su di esso.

### Rivedi prima dell'invio

L'interruttore **Rivedi il testo prima dell'invio** è accanto ai pulsanti AI. È attivo di default: vedi il testo esatto prima che lasci il computer, a meno che tu lo disattivi per la sessione.

- **Disattivato:** la richiesta parte appena premi il pulsante. Il testo non viene mostrato, ma valori come indirizzi e-mail, indirizzi IP, password e token vengono mascherati prima che lasci il computer.
- **Attivato:** viene mostrato il testo esatto e puoi modificarlo. Invia manda ciò che è nella casella.

Ogni risposta mostra i token usati dalla sua richiesta, quando il provider li riporta.

## Configurazione

L'app conserva impostazioni e dati in un unico database SQLite:

`%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer Data\alyce.db`

Questa cartella è fuori dalla cartella del programma, quindi un aggiornamento non la rimuove. Anche la disinstallazione non la rimuove: per cancellare i dati, elimina la cartella a mano.

### Cosa viene salvato

- **AI:** i provider e le relative chiavi API (cifrate), il provider attivo, i totali di utilizzo e il registro delle risposte alla base della dashboard di utilizzo (conservati per 365 giorni, fino a 5.000 risposte; le risposte che escono dal registro vengono prima salvate in CSV, compresse in un file zip per mese, nella cartella `archive` accanto al database), e i prompt di sistema dell'AI.
- **Lingue:** le tue lingue, i relativi README e la lingua attiva.
- **Skin:** le tue skin e la skin attiva.
- **Testi dell'interfaccia:** le traduzioni integrate, copiate all'avvio. Le tue modifiche vengono mantenute.
- **Grafana:** i preset di importazione, l'ultimo link incollato, le sezioni aperte della finestra di importazione e l'accesso ricordato con il suo token (cifrato).
- **Dati dell'app:** i flag dell'importazione una tantum e la versione dello schema del database.

La versione dello schema è memorizzata nel file stesso (`user_version` di SQLite). Un file scritto da una versione più recente dell'app viene rifiutato: tieni aggiornata l'app su ogni computer che usa lo stesso file.

Non sono in questo database: il cookie di sessione di Grafana e i percorsi recenti. Il cookie è cifrato e resta nel profilo del browser, perché ogni sessione ne richiede uno nuovo. Anche i percorsi recenti restano lì, quindi nessuno dei due si sposta con il file.

### Costo dell'anonimizzatore

Selezionando **Anonimizza** durante il caricamento ogni riga viene riscritta, quindi il caricamento è più lento e usa più risorse. Misurato con BenchmarkDotNet su log da 10.000 a 1.000.000 di righe (fino a 250 MB) con un insieme tipico di regole (e-mail, IP, host, utenti, clienti). Grafici e come ripetere la misura: `docs/anonymizer-benchmarks.md`:

| | Tempo | Memoria allocata durante il caricamento | Memoria mantenuta dopo |
|---|---|---|---|
| Anonimizza disattivo | 1× | 1× | 1× |
| Anonimizza attivo | circa 1,3–2× | circa 1,3–1,7× | circa +10 % |

Le allocazioni extra sono temporanee (le recupera il garbage collector); il picco del working set cambia di poco. Il costo cresce con il numero di righe, la lunghezza dei messaggi e il numero di regole regex personalizzate; una regola che non trova nulla viene saltata rapidamente. La pagina **Risorse** mostra se l'ultimo caricamento è stato anonimizzato, accanto a durata e righe al secondo, per fare il confronto. **Anonimizza** sui log già caricati (Explorer → Avanzate) paga lo stesso costo una volta e tiene in memoria entrambe le copie delle voci fino alla fine.

### Modificare un'impostazione a mano

Alcune impostazioni non hanno ancora un editor nell'app. Ad esempio, i prompt di sistema dell'AI sono righe della tabella `ai_prompt`, una per prompt e lingua. I nomi sono `cluster`, `overview`, `spike`, `incident`, `query`, `issue`, `entry` e `triage`.

1. Chiudi completamente l'app: finché è in esecuzione, il database resta in uso.
2. Copia `alyce.db` in un luogo sicuro.
3. Apri il file con [DB Browser for SQLite](https://sqlitebrowser.org/) oppure con la riga di comando `sqlite3`.
4. Cambia il testo, per esempio:

   ```sql
   UPDATE ai_prompt SET text = 'Il tuo nuovo testo' WHERE name = 'triage' AND lang = 'en';
   ```

5. Salva, poi avvia l'app. Le modifiche vengono lette all'avvio.

Per tornare al testo integrato, elimina la riga: al successivo avvio l'app la reinserisce. Non modificare la colonna `seeded_hash`: l'app la usa per distinguere le tue modifiche dal testo integrato.

### Spostare la configurazione su una nuova installazione

1. Sul computer vecchio, chiudi l'app e copia `alyce.db`.
2. Sul nuovo computer, installa l'app e avviala una volta, poi chiudila: così viene creata la cartella. Sostituisci il nuovo `alyce.db` in `%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer Data` con la tua copia.
3. Avvia l'app. Un file di una versione precedente viene aggiornato automaticamente; uno di una versione più recente viene rifiutato.
4. Inserisci di nuovo le chiavi API e il token di Grafana. Sono cifrati per l'account Windows del computer su cui sono stati salvati, quindi non si possono leggere su un altro computer o con un altro utente. Nella pagina **AI** inserisci di nuovo la chiave di ciascun provider; nell'importazione di Grafana, accedi di nuovo.
5. La cronologia di utilizzo, i prompt dell'AI, i preset di Grafana e l'indirizzo di Grafana si spostano con il file. Il cookie di sessione di Grafana e i percorsi recenti vanno impostati di nuovo.

Nella versione web le chiavi sono protette con le chiavi del server: vale la stessa regola.

## Riga di comando: anonimizzare i file senza interfaccia

Lo strumento `ala` (progetto `LogAnalyzer.Cli`) anonimizza file di log, intere cartelle e archivi ZIP da terminale, con le stesse regole e lo stesso motore dell'opzione **Anonimizza** dell'app. Non apre nessuna finestra, quindi va bene per script e attività pianificate. Non è un download separato: è incluso in ogni pacchetto dell'app, accanto all'eseguibile dell'app, con cui condivide il runtime, e ha la stessa versione dell'app.

| Pacchetto | Dove si trova | Come eseguirlo |
|---|---|---|
| Installer Windows | `{app}\ala.exe` | il setup ha l'attività **"Aggiungi lo strumento da riga di comando al PATH"** (attiva di default; rimossa alla disinstallazione). Apri un nuovo terminale ed esegui `ala` |
| ZIP portabile Windows | `Application\ala.exe` | `ala.cmd` nella radice della cartella estratta |
| Linux / macOS `.tar.gz` | `cli/` | `./ala` nella cartella estratta (`bash ala` se il bit eseguibile è andato perso); per un comando globale: `ln -s "$PWD/ala" ~/.local/bin/ala` |
| Dai sorgenti | | `dotnet run --project LogAnalyzer.Cli -- anonymize <input> [opzioni]` |

```powershell
ala help                  # elenco dei comandi
ala anonymize --help      # opzioni di un comando
ala --version
```

Oggi l'unico comando è `anonymize`; lo strumento è organizzato a comandi (`ala <comando> ...`) così se ne potranno aggiungere altri senza cambiare il modo di invocarlo.

**Input** — file, cartelle e caratteri jolly in qualsiasi combinazione (`C:\logs\*.log`). Una cartella prende i file che corrispondono a `--include` (predefinito `*.log;*.log.*;*.txt;*.xml;*.json;*.jsonl;*.zip`); con `-r` anche le sottocartelle. Uno ZIP viene riscritto come ZIP e ogni voce corrispondente al suo interno viene anonimizzata.

**Dove va il risultato** — per impostazione predefinita l'originale non viene mai toccato:

| Opzione | Risultato |
|---|---|
| *(nessuna)* | un nuovo file accanto a ogni originale: `app.log` → `app.anonymized.log` (`--suffix` cambia l'etichetta) |
| `-o, --output <percorso>` | con un solo file in input, un nome di file; altrimenti una cartella (la struttura delle sottocartelle viene mantenuta) |
| `--in-place` | sovrascrive l'originale; con `--backup` conserva l'originale come `app.log.bak` |
| `-f, --force` | consente di sovrascrivere output già esistenti (altrimenti l'esecuzione si ferma prima di scrivere qualsiasi cosa) |

**Regole** — `-c, --config <file>` legge un file JSON nel formato della pagina Configurazione (`literals`, `users`, `ips`, `regex`, `keepEmails`); `--app-config` usa le regole salvate nell'app su questo computer, compresi i suoi interruttori "sostituisci tutto"; `--keep-ips` lascia stare gli indirizzi IP, tranne quelli elencati nelle regole; `--exact-literals` sostituisce solo i letterali elencati (l'interruttore "sostituisci tutto" per categoria della pagina Configurazione disattivato). Il file di `-c` è esattamente il JSON della pagina Configurazione (commenti e virgole finali sono accettati), quindi puoi esportarlo dall'app e riusarlo. Senza `-c` né `--app-config` vengono sostituiti solo gli indirizzi e-mail e IPv4.

La CLI lavora su righe di testo, non su campi analizzati: gli pseudonimi "sostituisci tutto" a livello di campo dell'app (ogni valore di Utente / Azienda / Ambiente) non vengono applicati; utenti e clienti elencati, e-mail, IP, letterali e regex sì.

**Altre opzioni** — `-n, --dry-run` elenca cosa verrebbe fatto senza scrivere nulla; `-q, --quiet` stampa solo gli errori; `-h, --help`.

```powershell
ala anonymize app.log                                   # -> app.anonymized.log
ala anonymize C:\logs -r -o C:\clean --app-config       # intera cartella, struttura mantenuta
ala anonymize C:\logs\*.log --in-place --backup -c rules.json
ala anonymize 2026-06-30.zip -o clean.zip -c rules.json
```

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

- `literals` — valori reali da nascondere, raggruppati per un nome di categoria a scelta. Ogni valore diventa `<categoria>-N` (`app-srv.example.test` → `real-app-hosts-1`), sempre lo stesso. Ogni occorrenza viene sostituita, senza distinguere maiuscole/minuscole e anche dentro parole più lunghe; con `--exact-literals` solo parole intere.
- `users` — nomi utente da nascondere; ognuno diventa `user-N`.
- `ips` — indirizzo IPv4 reale → indirizzo mostrato al suo posto. Gli altri indirizzi vengono sostituiti automaticamente (salvo `--keep-ips`).
- `regex` — regole personalizzate, applicate per prime. `pattern` è un'espressione regolare .NET (nel JSON raddoppia i backslash), `replacement` il nuovo testo; `$1` indica il primo gruppo.
- `keepEmails` — espressione regolare: gli indirizzi e-mail che corrispondono restano invariati, tutti gli altri vengono sostituiti.

Da sapere:

- Lo stesso valore ottiene lo stesso sostituto in tutti i file di una esecuzione, quindi i file restano correlabili tra loro.
- Ogni file viene riscritto riga per riga e messo al suo posto solo a lavoro finito; codifica (UTF-8, o UTF-16/32 con BOM) e fine riga vengono mantenute.
- Le regole si applicano a una riga alla volta, quindi un pattern non può estendersi su più righe. I file in uno ZIP non corrispondenti a `--include` vengono copiati invariati, nominati in un avviso e contati nel riepilogo. Uno ZIP annidato non viene aperto: viene copiato invariato, nominato, e fa uscire con codice `1`, come un'anonimizzazione incompleta per timeout di una regex — in entrambi i casi l'output può contenere ancora valori da nascondere.
- Codice di uscita: `0` ok, `1` qualche file è fallito, uno ZIP annidato è stato copiato o l'anonimizzazione è incompleta, `2` argomenti o regole errati (non è stato scritto nulla).

## Prestazioni

Misurate con BenchmarkDotNet su log sintetici da 1 MB a 500 MB. I tempi dipendono dalla macchina: conta l'andamento e i rapporti. Tabelle complete e come ripetere le misure: `docs/benchmarks.md`.

- Il **caricamento** cresce linearmente con il file: circa 100–130 MB/s e circa 2,6 MB di memoria temporanea per ogni MB di log. **Anonimizza** aggiunge circa il 30–75% di tempo e il 30% di allocazioni sui file grandi (500 MB: 4,6 s → 8,1 s).
- **Filtri e triage** su un log già caricato restano sotto il mezzo secondo anche a 500 MB.
- L'**esportazione** è l'altra operazione pesante (1,3–1,5 s a 500 MB) perché l'intero file viene costruito in memoria.

![Tempo di caricamento per dimensione del file](docs/benchmarks/size-load-time.svg)

![Throughput di caricamento per dimensione del file](docs/benchmarks/size-load-throughput.svg)

![Memoria allocata durante il caricamento](docs/benchmarks/size-load-allocations.svg)

![Operazioni su un log caricato, per dimensione del file](docs/benchmarks/size-ops-time.svg)

## Risoluzione dei problemi

### L'applicazione non si avvia

- Verifica di usare Windows 10 versione 17763 o successiva.
- Prova a estrarre lo ZIP in una cartella con un percorso più corto.
- Se continua a non funzionare, prova ad eseguirla come amministratore.

### "WebView2 Runtime required", oppure "Couldn't find a compatible WebView2 Runtime"

- Il Microsoft Edge WebView2 Runtime manca.
- Rispondi **Sì** al messaggio per aprire la pagina di download, oppure scaricalo dalla [pagina WebView2 di Microsoft](https://developer.microsoft.com/microsoft-edge/webview2/), nella sezione *Evergreen Standalone Installer* (x64).
- Si installa senza diritti di amministratore e senza riavvio. Rieseguire il pacchetto Setup lo installa a sua volta.
- Alcuni computer aziendali bloccano il download. Chiedi all'IT *Microsoft Edge WebView2 Runtime*, un componente standard Microsoft.

### I log non si caricano

- Verifica che i file `.log` siano di testo semplice.
- Controlla che l'applicazione possa leggere i file.
- Prova prima con un numero minore di file.

### Le prestazioni sono lente

- Chiudi le altre applicazioni per liberare memoria.
- Nascondi le colonne che non ti servono.
- Filtra su un intervallo di tempo più ristretto.

### Porta di Network Live Watch occupata

Su una porta UDP può essere in ascolto una sola copia dell'app alla volta. Se la porta è occupata, scegline un'altra oppure chiudi l'altra copia.

## Informazioni

La versione in uso è mostrata in fondo alla barra di navigazione laterale. Cliccala per copiare la versione esatta e il commit. Includila in ogni segnalazione di bug, oppure usa direttamente il link "Feedback" dell'app.

**Piattaforme di destinazione:** Windows x64, Linux x64, macOS Apple Silicon/Intel

Per problemi o richieste di funzionalità, contatta l'autore:

**Autore:** Gianpaolo Iannetta
**Segnalazioni:** https://github.com/gianpaoloi/AlyCE_LogAnalyzer/issues

**LinkedIn:** [https://www.linkedin.com/in/gianpaoloiannetta/](https://www.linkedin.com/in/gianpaoloiannetta/)

Grazie per averla usata ;)

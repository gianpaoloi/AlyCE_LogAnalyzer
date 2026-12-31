> **Archived 2026-12-31.** Implemented or superseded; kept as a historical record. See the [documentation index](../README.md).

# AlyCE_LogAnalyzer — Piano: guardrail di scala + ricerca regex/operatori

> **Stato implementazione**: A1 (guardrail di scala) + B1 (ricerca regex/operatori) +
> A2 (pubblicazione progressiva, annulla-che-tiene-il-parziale, progresso per byte) +
> B2 (scan parallelo cancellabile, debounce, conteggio timeout regex, grammatica in Live/Network)
> implementati sul branch `feature/guardrail-search`, con test e voci in `CHANGELOG.md`
> (sezione *Unreleased*). Restano A3/B3, solo su evidenza d'uso reale. Lo stato dei test
> che non passano in ambiente Linux/sandbox è documentato in fondo a questo file
> (§Stato dei test).

Data: 20 dicembre 2026 · Base: codice su `main` letto il 20/12/2026 (LogStore 981 righe,
LogDataset, LogFilter, LogEntry, LogParser, Utf8LineReader, Explorer/Live/LoadPanel,
LogStoreTests). Nessuna modifica al repository: questo è solo il piano.

---

## 0. Stato attuale verificato (e discrepanze rispetto alla review precedente)

Fatti confermati nel codice:

- **Caricamento**: `LogStore.PublishLoadAsync` → `ParseSources` (parallelo *tra* file con
  `Parallel.For`, un `LogParser` per worker perché il pool di interning non è thread-safe) →
  `MergeInTimeOrder` (merge stabile, con fast-path se i run sono disgiunti e ordinati) →
  `BuildDataset` (stats e indici facet in parallelo) → pubblicazione atomica di `_data`.
  Fino alla fine, l'utente vede il dataset precedente; se annulla, resta quello
  (`Cancelling_leaves_the_dataset_already_loaded_in_place`).
- **Grafana pubblica già in modo progressivo**: `PublishStreamedAsync` ogni
  `StreamPublishIntervalMs = 1500` ms, copiando la lista (`entries.ToList()`), riordinando
  e ricostruendo dataset+stats+indici da zero a ogni publish. È il precedente da riusare,
  ma anche il costo da non replicare alla cieca (vedi §A2).
- **Indici facet**: `LogDataset` costruisce posting list `int[]` per level/environment/company
  solo sopra `MinEntriesForIndex = 50_000`; `Candidates(filter)` sceglie la lista più corta
  tra le facet vincolate, poi `LogFilter.Matches` fa il resto. `Postings` restituisce
  `Array.Empty` per un valore assente dall'indice (corretto) e `null` se non c'è indice.
- **Ricerca**: `LogFilter.Text` è un singolo substring `IndexOf(OrdinalIgnoreCase)` su
  `Message`; `Logger` è un secondo substring separato; in Explorer c'è un *terzo* filtro
  messaggio in header applicato con `Where` sopra `Store.Query(...)`. Nessun debounce:
  `@bind-Value:after="Apply"` riesegue la query sincrona sul thread UI a ogni modifica
  del campo (in pratica a ogni blur/invio, non a ogni tasto — da verificare il comportamento
  Radzen, ma `Apply()` materializza `_chartSource` e `_filtered` con `ToList()`).
- **Progresso**: contatori file/entry, `ProgressChanged` throttled a 250 ms,
  `DatasetChanged` a fine load. `LoadProgress.razor` mostra solo testo di fase;
  `LoadPanel.razor` calcola una percentuale *per file*, non per byte.
- **Test**: `LogStoreTests` (658 righe) copre già cancellazione, stabilità dell'ordine,
  equivalenza percorso indicizzato vs scan (`The_indexed_path_agrees_with_the_scanning_path`,
  60.000 righe sintetiche), throttle degli eventi. Non esiste un file di test dedicato a
  `LogFilter` né benchmark di memoria/prestazioni; xUnit senza BenchmarkDotNet.
- **Persistenza impostazioni**: pattern esistente in due forme — `appsettings.json` letto
  a mano senza binder (`LogSettings.FromConfiguration`, sezione `LogAnalyzer:Log`) e SQLite
  applicativo (`Services/Storage/AppDatabase.cs`, già usato per AI/Grafana/lingue/skin).
  `SessionState` è solo in memoria (stato UI per sessione).

**Discrepanza importante rispetto alla review**: `EstimatedBytesPerEntry = 250` in
`LogStore` **non** è una stima di RAM per entry: è la dimensione media di una *riga sorgente*
nel corpus di esempio, usata solo per pre-dimensionare le `List<LogEntry>`
(`EstimateCapacity`, clamp 1.024–4.000.000). Non esiste oggi nessuna stima di memoria RAM.
Il corpus `Example-Logs` è ~1,08 MB di `.log` (911.847 + 167.793 byte) più uno ZIP da
9,68 MB: a 250 byte/riga sono ~4.300 entry nei `.log` — utile per calibrare il parser,
troppo piccolo per calibrare la RAM a scala (vedi §A1.3).

**Stima RAM/entry dal layout reale di `LogEntry`** (da misurare, §A1.3): oggetto con
header + `DateTime` + 9 riferimenti stringa + `int` + 2 cache lazy ≈ 112–120 byte;
`Message` in UTF-16 ≈ 26 + 2×caratteri; le stringhe internate (level/logger/env/thread,
e username/company/cid finché il pool da 20.000 non si riempie) sono condivise;
slot nella lista 8 byte; tre indici facet 12 byte/entry sopra le 50k; copie
`_chartSource`/`_filtered` in Explorer altri 8–16 byte/entry quando i filtri sono larghi.
Con messaggi medi da ~80 caratteri: **~350–600 byte RAM/entry**, cioè circa **1,4–2,4× la
dimensione del file sorgente**, prima dei picchi transitori (liste per-sorgente + lista
merge coesistono; `PublishStreamedAsync` copia la lista). Un file da 1 GB ≈ 4M entry ≈
1,4–2,4 GB di dataset a regime, con picco superiore durante il load. Questo è il numero
che il guardrail deve rendere visibile *prima* di partire.

---

## Sequenza consigliata

**Prima A (guardrail, poi pubblicazione progressiva), poi B (ricerca).** Motivi:

1. A1 (stima + avviso) è piccolo, autonomo e rimuove il failure mode peggiore (OOM
   silenzioso) senza toccare il motore.
2. A2 (pubblicazione progressiva) cambia il contratto di `LogStore` ("mai dati a metà"
   → "snapshot parziali marcati come tali"): va fatto prima di B perché B aggiunge query
   parallele cancellabili che devono sapere se il dataset è parziale, e perché la
   materializzazione dei risultati di B interagisce con gli snapshot che cambiano sotto.
3. Lavoro condiviso: un tipo `LoadEstimate`/`DatasetCompleteness`, eventi di progresso
   più ricchi e query asincrone cancellabili servono a entrambe. B riusa il pattern
   "lavoro lungo su Task.Run + cancellazione + pubblicazione atomica del risultato".

Ordine delle fasi con sforzo stimato (giornate di lavoro focalizzato, test inclusi):

| Fase | Contenuto | Sforzo |
|---|---|---|
| A1 | Stima pre-load + avviso/conferma + misura RAM reale | 1–2 gg (S/M) |
| A2 | Pubblicazione progressiva file locali + annulla-che-tiene-il-parziale | 2–4 gg (M) |
| A3 | Parsing parallelo intra-file (solo se i file singoli grandi sono reali) | 2–3 gg (M) |
| B1 | Query language: parser + AST + valutazione, compatibilità totale | 2–3 gg (M) |
| B2 | Push-down facet + scan parallelo cancellabile + UI/debounce/errori | 2–3 gg (M) |
| B3 | Regex con timeout, aiuto sintassi, ricerche salvate (opzionale) | 1–2 gg (S/M) |

Totale realistico: **2–3 settimane** a tempo pieno, oppure A1+B1 come primo rilascio
utile in ~1 settimana.

---

# Piano A — Guardrail di scala e pubblicazione progressiva

## A1. Stima pre-load e avviso (MVP)

### A1.1 Modello di stima

Nuovo file `LogAnalyzer.Core/Services/LoadEstimate.cs`:

```csharp
public sealed record LoadEstimate(
    long SourceBytes,          // somma SizeHint delle sorgenti (già nota in PublishLoadAsync)
    long EstimatedEntries,     // SourceBytes / SourceBytesPerEntry (250, rinominare la costante)
    long EstimatedRamBytes,    // EstimatedEntries * RamBytesPerEntry (misurato, §A1.3)
    long PeakRamBytes,         // EstimatedRamBytes * PeakFactor (copie transitorie, ~1.5)
    long AvailableRamBytes,    // GC.GetGCMemoryInfo().TotalAvailableMemoryBytes
    LoadRisk Risk);            // None | Warn | Confirm | Block

public enum LoadRisk { None, Warn, Confirm, Block }

public static class LoadEstimator
{
    public static LoadEstimate Estimate(long sourceBytes, long alreadyLoadedEntries,
                                        LoadGuardrailOptions options);
}
```

Decisioni:

- **Rinominare** `EstimatedBytesPerEntry` → `SourceBytesPerEntry` (è ciò che misura) e
  introdurre `RamBytesPerEntry` come costante separata e documentata con la misura che
  l'ha prodotta. Confondere le due cose è esattamente l'errore che il guardrail deve evitare.
- **Append conta**: con `append: true` il dataset esistente resta in RAM durante il load;
  la stima deve sommare `previous.Entries.Count * RamBytesPerEntry`. Idem per ZIP
  (usare `entry.Length` decompresso, già in `SizeHint`) e upload (il temp file ha
  dimensione nota dopo la copia in `EnqueueFromStreamsAsync` — la stima va fatta *dopo*
  la copia, prima del parse: è il punto in cui i byte sono noti per tutte le sorgenti).
- **Soglie relative alla RAM disponibile**, non assolute: `Warn` se
  `PeakRamBytes > 25%` di `TotalAvailableMemoryBytes`, `Confirm` se `> 40%`,
  `Block` solo se `> 80%` (oltre quel punto l'OOM è quasi certo e un crash perde anche
  il dataset precedente; ma lasciare una via d'uscita esplicita nelle opzioni, §A1.2).
  In più una soglia assoluta di entries (es. avviso sopra 2M) perché anche con RAM
  abbondante i tempi di query/UI degradano — da tarare con le misure di §A1.3.
- La stima è **volutamente conservativa** (fattore di picco incluso): un falso avviso
  costa un click, un falso "tutto ok" costa un crash.

### A1.2 UX e configurazione

- Il controllo vive in `LogStore`, non nella UI: tutti gli ingressi (cartella, path
  droppati, ZIP, upload, testo incollato, Grafana) convergono in `PublishLoadAsync` /
  `LoadFromGrafanaAsync`. Nuovo evento/stato:
  `public LoadEstimate? PendingEstimate { get; }` + `ConfirmPendingLoad()` /
  `CancelPendingLoad()`, oppure — più semplice e testabile — `PublishLoadAsync` riceve
  un `Func<LoadEstimate, Task<bool>>? confirm` iniettato dall'host. Preferisco il
  callback: niente stato pendente da gestire, e i test passano ` _ => Task.FromResult(true)`.
  Per Grafana la dimensione non è nota a priori: lì il guardrail diventa un controllo
  *durante* lo streaming (se `entries.Count` supera la soglia Confirm, fermarsi e
  chiedere se continuare con quanto scaricato — riusa `PublishStreamedAsync`).
- UI in `LoadPanel.razor`: dialog Radzen (già usato per Grafana) con numeri concreti:
  "File: 1,2 GB · ~4,8M righe stimate · RAM stimata ~2,1 GB (picco ~3,2 GB) su 16 GB
  disponibili" e tre azioni: **Carica comunque / Annulla / Carica solo gli ultimi N giorni**
  (l'ultima è un extra: richiede filtro per data in parse, rimandabile — vedi domande aperte).
  Checkbox "Non chiedere più per questa sessione" → flag in `SessionState`.
- Opzioni in `appsettings.json`, sezione `LogAnalyzer:Load`, stesso pattern manuale di
  `LogSettings.FromConfiguration` (niente binder, default sicuri, valori clampati):

```csharp
public sealed record LoadGuardrailOptions
{
    public const string Section = "LogAnalyzer:Load";
    public double WarnFraction { get; init; } = 0.25;
    public double ConfirmFraction { get; init; } = 0.40;
    public double BlockFraction { get; init; } = 0.80;
    public bool AllowOverrideBlock { get; init; } = false;
    public static LoadGuardrailOptions FromConfiguration(IConfiguration? c) { /* come LogSettings */ }
}
```

  La persistenza "non chiedere più" *tra* sessioni va in SQLite (`AppDatabase`, tabella
  chiave-valore se esiste già un meccanismo simile per skin/lingue — verificare e riusare
  quel repository invece di crearne uno nuovo). Non scrivere in `appsettings.json`:
  nella cartella di installazione può essere read-only.
- Testi in `Localization/load.json` (en/it/sq come gli altri file).

### A1.3 Misurare la RAM reale (prerequisito, mezza giornata)

Prima di fissare `RamBytesPerEntry`, misurarlo:

1. Generatore sintetico deterministico (in test o in un piccolo progetto console
   `tools/` fuori dalla solution principale): righe JSON con distribuzione realistica
   (messaggi 40–200 caratteri, ~5% con stack trace, cardinalità tenant/logger simile al
   corpus), file da 10 MB / 100 MB / 500 MB.
2. Misura: `GC.Collect(); GC.WaitForPendingFinalizers();` poi
   `GC.GetTotalMemory(forceFullCollection: true)` prima/dopo `LoadAsync`, più
   `GC.GetGCMemoryInfo().HeapSizeBytes` e working set del processo per il picco.
   Ripetere con filtri Explorer larghi (copie `_filtered`) e con triage aperto
   (cache `Signature`/`ShortMessage` popolate: è RAM che arriva *dopo* il load).
3. Calibrare anche `SourceBytesPerEntry` sul corpus reale + sintetico: se i messaggi
   reali sono più lunghi dei 250 byte/riga assunti, la stima entries è ottimistica.
4. Registrare i numeri nel commento della costante e in `LoadMetrics` (aggiungere
   `EstimatedRamBytes` vs `Entries.Count` effettivo a fine load, loggato: così ogni load
   reale diventa un punto di calibrazione gratuito).

Test A1: unit su `LoadEstimator` (soglie, append, ZIP, override), test store con
callback di conferma che rifiuta (dataset precedente intatto, `LoadError` nullo o
messaggio dedicato "Load cancelled by user" distinto dall'annullamento), test che la
stima usa `SizeHint` decompresso per ZIP.

## A2. Pubblicazione progressiva per i file locali

Obiettivo: stesso comportamento Grafana (vedi dati mentre carica, annulla e tieni il
parziale) senza pagare la ricostruzione completa a ogni publish.

### A2.1 Contratto nuovo

- `LogDataset` guadagna `bool IsPartial` e `long? ExpectedEntries` (dalla stima A1):
  la UI mostra "caricamento in corso — N righe finora (stimate ~M)" e le pagine sanno
  che i numeri cambieranno. `LogStore.IsLoading` resta il segnale principale.
- Cadenza: riusare `StreamPublishIntervalMs = 1500`, ma con una condizione in più —
  pubblicare solo se le entry sono cresciute di almeno, diciamo, il 5% o 50k dall'ultimo
  publish, per non ricostruire indici per incrementi trascurabili a fine load.
- **Annulla = tieni il parziale** (cambio di comportamento rispetto a oggi, dove annulla
  = resta il dataset precedente). Va deciso esplicitamente (domande aperte): propongo
  "annulla tiene il parziale marcato come tale, con banner e azione *Ricarica tutto*",
  perché è ciò che l'utente si aspetta dopo aver visto i dati; ma è un cambio di
  contratto da comunicare in UI e nei test esistenti
  (`Cancelling_leaves_the_dataset_already_loaded_in_place` andrà riscritto in due casi:
  annulla prima del primo publish → dataset precedente; annulla dopo → parziale).

### A2.2 Come pubblicare senza O(n²)

Il modello Grafana (copia lista + sort + rebuild stats/indici ogni 1,5 s) su un file
locale da 4M entry significa ~decine di rebuild completi: inaccettabile. Alternative,
in ordine di complessità crescente:

1. **Publish per sorgente completata** (MVP, quasi gratis): `ParseSources` già produce
   liste per file; pubblicare il merge delle sorgenti finite man mano che completano.
   Con molti file è ottimo; con un singolo file enorme non pubblica nulla fino alla fine
   (ma quel caso è A3). Costo per publish: merge incrementale — tenere i run completati
   e usare `MergeInTimeOrder` esistente; gli indici facet si ricostruiscono solo se il
   dataset parziale supera `MinEntriesForIndex`, e comunque il rebuild è O(n) con n
   crescente: limitare i publish a cadenza 1,5 s rende il costo totale ~O(n · publish),
   accettabile fino a ~1M entry, da misurare oltre.
2. **Chunk intra-sorgente**: `ParseSource` accumula in blocchi da ~100k entry e li
   consegna a un sink `Action<IReadOnlyList<LogEntry>>` invece di restituire una lista
   unica a fine file. Ogni blocco è già quasi ordinato (file append-only); il publish
   fonde i blocchi arrivati. Richiede di cambiare la firma di `ParseSource`/`ParseSources`
   e di gestire l'ordinamento: un blocco non è garantito ordinato rispetto al successivo
   se il writer interleavea — `InTimeOrder` per blocco + merge stabile esistente risolve,
   al prezzo di non poter mai "chiudere" definitivamente la testa del dataset.
   **Non** serve un ordinamento perfetto nei parziali: basta dichiararlo (le righe nuove
   possono inserirsi in mezzo; la griglia paginata lo assorbe, il grafico volumi si
   ridisegna). Il publish finale resta identico a oggi.
3. **Indici incrementali**: posting list append-only per i parziali (le posizioni
   cambiano a ogni merge, quindi gli indici andrebbero invalidati comunque). Rimandato:
   nei parziali sotto le 50k niente indici (come oggi); sopra, rebuild a cadenza
   limitata; valutare indici solo sul publish finale se le misure dicono che il rebuild
   domina. Stats: `ComputeStats` è un pass O(n) economico; in alternativa renderlo
   incrementale per blocco (contatori per level/env/logger e bucket orari sono tutti
   additivi — facile e consigliato in questa fase).

Raccomandazione: **(1) subito, (2) solo se il caso "un file enorme" è reale** (domande
aperte), stats incrementali in entrambi i casi, indici rebuild a cadenza con soglia di
crescita. In tutti i casi: il dataset parziale è uno snapshot immutabile come oggi —
niente mutazione di liste che la UI sta leggendo, il contratto che ha eliminato i
"collection was modified" non si tocca.

### A2.3 Progresso per byte

`LoadSource` ha già `SizeHint`: aggiungere contatore byte letti per sorgente
(`Utf8LineReader` espone la posizione? oggi no: aggiungere `long BytesConsumed`
aggiornato in `Fill()`), aggregare in `LogStore.BytesRead/BytesTotal` e mostrare in
`LoadPanel` una barra determinata (sostituisce la percentuale per-file, fuorviante con
file di dimensioni diverse) e in `LoadProgress` "1,2 GB / 3,4 GB · 2,1M righe".
Per ZIP, byte decompressi letti vs `entry.Length` totale: coerente.

Test A2: load multi-file con publish intermedi osservabili (DatasetChanged multipli,
`IsPartial` vero poi falso), annulla dopo primo publish tiene il parziale, annulla prima
tiene il precedente, ordine finale identico al load non progressivo (stesso input →
stessa sequenza, riusare il test di stabilità esistente), stats incrementali uguali a
`ComputeStats` completo su corpus sintetico, nessun publish più frequente della cadenza.

## A3. Parsing parallelo intra-file (fase 2, condizionale)

Fattibile con l'architettura attuale, ma non banale:

- Serve un file seekabile (path locali e temp di upload/ZIP lo sono; stream browser no,
  ma quelli vengono già copiati su temp). Si divide il file in chunk da ~16–32 MB,
  ogni worker apre il proprio `FileStream`, si posiziona all'offset, **scarta la prima
  riga parziale** (tranne chunk 0) e legge fino a includere la riga che attraversa il
  proprio confine finale. `Utf8LineReader` va esteso con un limite di byte logico
  ("fermati dopo aver consegnato la prima riga che inizia oltre X") o si passa uno
  stream limitato che però deve poter sforare di una riga: meglio il limite nel reader,
  con test dedicati (confini su `\n`, `\r\n`, BOM solo chunk 0, riga oversized a cavallo
  di chunk, ultima riga senza newline).
- Ogni worker ha il suo `LogParser` (interning per-worker: le stringhe internate si
  duplicano tra chunk — costo RAM da misurare, mitigabile condividendo il pool con
  lock solo in lettura… probabilmente non vale la pena: i valori a bassa cardinalità
  sono pochi e piccoli).
- I chunk sono run già ordinati localmente: `MergeInTimeOrder` esistente li fonde;
  con file append-only i run sono quasi disgiunti e il fast-path scatta.
- Attivazione solo sopra una soglia (es. singolo file > 256 MB e core disponibili),
  altrimenti il percorso attuale è più semplice e già veloce.
- Sinergia con A2(2): i chunk completati sono unità naturali di pubblicazione progressiva.

Da fare **solo** se esistono davvero file singoli da centinaia di MB: altrimenti è
complessità senza utente. Misurare prima il tempo di parse single-core su 500 MB
sintetici: se è < ~10 s, A3 non serve.

---

# Piano B — Ricerca con operatori booleani e regex

## B0. Principio di compatibilità

La casella di ricerca oggi contiene testo libero cercato come substring nel messaggio.
**Quel comportamento non deve cambiare per chi non usa la nuova sintassi**: una query
senza operatori, senza `campo:` e senza `/regex/` deve produrre esattamente i risultati
di oggi (incluso il caso "testo con spazi" = frase intera, non AND di parole — è il
comportamento attuale e cambiarlo in silenzio romperebbe le abitudini e le ricerche
salvate in `SessionState`/AI query che popolano `ExplorerText`).

## B1. Linguaggio di query

### B1.1 Grammatica (MVP)

```
query    := orExpr
orExpr   := andExpr (OR andExpr)*
andExpr  := unary (AND? unary)*          // giustapposizione = AND, ma vedi compatibilità
unary    := NOT unary | '-' unary | '(' orExpr ')' | term
term     := field ':' value | '"' phrase '"' | '/' regex '/' flags? | word
field    := level | env | environment | company | logger | user | username
          | cid | thread | threadid | msg | message | source | file
value    := word | '"' phrase '"' | '/' regex '/' flags?
flags    := [imsx]*                       // i = case-insensitive (default), m, s, x
```

Semantica:

- **Termine nudo** (`timeout`): substring case-insensitive su `Message` — come oggi.
- **Frase tra virgolette** (`"disk full"`): substring letterale, spazi inclusi.
- **Campo** (`logger:Payments`, `level:ERROR`, `company:ACME`, `cid:abc123`):
  substring case-insensitive sul campo, tranne `level/env/company` che sono facet:
  match esatto case-insensitive (coerente con le checkbox esistenti) — ma se il valore
  contiene `*` finale, prefisso. `logger:` resta substring (coerente con la casella
  Logger attuale); il prefisso ad albero resta `LoggerPrefix`, non entra nella query.
- **Regex** (`/timeout after \d+ ms/`, `msg:/^ERR-\d+/`): `Regex.IsMatch` sul campo
  (default `Message`), case-insensitive di default come tutto il resto, flag `i`
  ridondante ma accettato; per case-sensitive esplicito valutare `(?-i)` inline .NET.
- **Operatori**: `AND`, `OR`, `NOT` maiuscoli (minuscoli = parole cercate, per non
  rompere query esistenti che contengono "and"/"or" nel testo), `-termine` come NOT,
  parentesi. Precedenza: NOT > AND > OR.
- **Compatibilità giustapposizione**: `disk full` senza virgolette oggi cerca la frase
  "disk full". Se la giustapposizione diventasse AND, i risultati si allargherebbero in
  silenzio. Decisione MVP: **se la query non contiene nessun elemento di sintassi**
  (operatori maiuscoli, `campo:`, virgolette, `/…/`, parentesi, `-` iniziale di termine),
  viene trattata come **un unico termine-frase**, identica a oggi. Appena compare un
  elemento di sintassi, vale la grammatica completa e la giustapposizione è AND.
  È una regola da documentare nell'aiuto sintassi; alternativa più semplice ma
  regressiva: giustapposizione sempre AND e frase solo tra virgolette (domande aperte).

Esempi: `level:ERROR AND (timeout OR "connection reset") NOT logger:HealthCheck`,
`company:ACME /ERR-\d{4}/`, `-level:DEBUG "retry"`.

### B1.2 Parser e AST

Hand-rolled recursive descent, nessuna libreria: la grammatica è piccola, gli errori
devono essere *localizzati* (posizione + messaggio per la UI) e una dipendenza nuova
per 200 righe di parser non si giustifica in un progetto che evita il binder di
configurazione per non aggiungere pacchetti.

Nuovi file in `LogAnalyzer.Core/Models/Query/` (o `Services/Query/`):

```csharp
public abstract record QueryNode;
public sealed record AndNode(IReadOnlyList<QueryNode> Children) : QueryNode;
public sealed record OrNode(IReadOnlyList<QueryNode> Children) : QueryNode;
public sealed record NotNode(QueryNode Inner) : QueryNode;
public sealed record TermNode(QueryField Field, string Text, bool Exact) : QueryNode;
public sealed record RegexNode(QueryField Field, Regex Pattern) : QueryNode;

public enum QueryField { Message, Logger, Level, Environment, Company, Username, Cid, ThreadId, SourceFile }

public sealed record QueryParseResult(QueryNode? Root, string? Error, int ErrorPosition)
{
    public bool IsValid => Root is not null;
}

public static class LogQueryParser
{
    /// <summary>Parses the explorer search box. Plain text with no syntax stays one phrase term.</summary>
    public static QueryParseResult Parse(string? text);
}
```

- Il lexer gestisce: spazi, `(`/`)`, `"…"` con escape `\"`, `/…/` con escape `\/`
  (attenzione: un termine nudo che *inizia* con `/` è regex; `path/to/file` non inizia
  la query con slash ma lo contiene — il lexer deve trattare `/` come inizio regex solo
  a inizio termine e se esiste una `/` di chiusura valida, altrimenti è testo: regola
  da coprire con test, è il caso limite più insidioso per log con path Unix).
- Errori: parentesi non chiusa, campo sconosciuto (`foo:bar` → errore con elenco campi,
  non ricerca letterale silenziosa), regex invalida (messaggio da `RegexParseException`
  con posizione), query che finisce con operatore. **Mai** fallback silenzioso a
  substring: se l'utente ha scritto sintassi, un errore visibile è meglio di risultati
  sbagliati senza spiegazione.
- Limiti anti-abuso: lunghezza query max (es. 2.000 caratteri), profondità parentesi max
  (es. 32), numero termini max (es. 100).

### B1.3 Valutazione e integrazione con LogFilter

- `LogFilter` guadagna `public QueryNode? Query { get; set; }`; `Text` resta per
  compatibilità (AI query, Live) ma Explorer popola `Query` dal parser. `Matches`
  valuta: facet checkbox + range temporale + `LoggerPrefix` come oggi, **e** l'AST.
  Le checkbox e la query si compongono in AND (come oggi testo+checkbox): documentarlo,
  perché `level:ERROR` nella query con checkbox INFO selezionata dà zero risultati —
  corretto ma da rendere evidente in UI (conteggio risultati a zero con hint).
- Valutatore: `static bool QueryEvaluator.Matches(QueryNode node, LogEntry e)` con
  switch su record; per `TermNode` substring `IndexOf(OrdinalIgnoreCase)` come oggi
  (span-based dove possibile: `e.Message.AsSpan().Contains(...)` richiede
  `MemoryExtensions.Contains` con `StringComparison` — disponibile in .NET 10;
  misurare prima di cambiare, `IndexOf` su stringa è già vettorializzato).
- **Push-down facet** (il pezzo di performance che conta): prima dello scan,
  `LogDataset.Candidates` deve poter estrarre dall'AST i vincoli facet *necessari*:
  solo termini `level:/env:/company:` in posizione AND positiva (mai sotto OR/NOT).
  Implementazione: `QueryNode.ExtractFacetConstraints()` che cammina solo la spina
  AND di primo livello e restituisce set da intersecare con quelli delle checkbox;
  `Candidates(filter)` li usa come già fa per `filter.Levels` ecc. Un `level:ERROR`
  nella query su 4M entry passa così da scan completo a posting list degli ERROR.
  Sotto OR/NOT nessun push-down: correttezza prima di tutto, test di equivalenza
  scan-vs-indice esteso alle query (come `The_indexed_path_agrees_with_the_scanning_path`).

## B2. Performance e UI

### B2.1 Scan parallelo cancellabile

Oggi `Explorer.Apply()` è sincrono sul thread UI e materializza tutto. Con query più
espressive (e dataset più grandi grazie ad A) serve:

```csharp
// LogStore
public Task<List<LogEntry>> QueryAsync(LogFilter filter, CancellationToken ct);
```

- Implementazione: candidati da `Candidates(filter)` (array di posizioni o lista),
  partizionati in chunk contigui per core, `Parallel.For` con risultati per-chunk
  concatenati in ordine (l'ordine cronologico si preserva perché i chunk sono contigui
  e i candidati sono già ordinati). Cancellazione controllata ogni N entry come in
  `ParseSource` (4096). Soglia: sotto ~50k candidati resta sincrono/seriale, il
  parallelismo non paga.
- Explorer: `Apply` diventa `async`, con `CancellationTokenSource` per-query: nuova
  query annulla la precedente; risultato pubblicato solo se è ancora l'ultima richiesta
  (numero di sequenza). Debounce 250–300 ms sulla digitazione (oggi la ricerca parte
  a blur/invio: passare a ricerca mentre si scrive è un miglioramento UX ma va con il
  debounce e l'annullamento, altrimenti ogni tasto è uno scan).
- `_chartSource`/`_filtered`: restano liste materializzate (la griglia paginata e il
  grafico le vogliono), ma ora prodotte fuori dal thread UI. Valutare in seguito il
  conteggio senza materializzazione per il solo numero risultati — non in questa fase.
- Live: `LiveText` usa lo stesso parser/valutatore sul buffer (max 1.000 entry:
  nessun problema di performance, solo coerenza di sintassi). Attenzione: in Live il
  filtro si applica a entry in arrivo, quindi niente push-down, valutazione per entry.

### B2.2 Regex in sicurezza (ReDoS)

- `new Regex(pattern, RegexOptions.Compiled | IgnoreCase, matchTimeout: 100ms)` —
  il timeout per-match è obbligatorio: un pattern catastrofico su messaggi con stack
  trace bloccherebbe lo scan. `RegexMatchTimeoutException` → trattata come "non match"
  per quella entry, ma contata: se i timeout superano una soglia, la query si ferma e
  la UI mostra "regex troppo lenta, semplificala" invece di risultati parziali silenziosi.
- Valutare `RegexOptions.NonBacktracking` (.NET 7+) come default: elimina il ReDoS
  alla radice, al prezzo di non supportare backreference/lookaround. Raccomandazione:
  **NonBacktracking di default**, fallback a motore classico con timeout se il pattern
  usa costrutti non supportati (errore di compilazione intercettato), segnalando in UI
  quale motore è in uso solo in caso di errore. Da decidere (domande aperte) perché
  cambia la semantica per pattern avanzati.
- Regex compilate cachate per query (l'AST la contiene già compilata: una compilazione
  per ricerca, non per entry — ovvio ma da scrivere nel piano perché è l'errore classico).

### B2.3 UI

- Casella Explorer: stesso `RadzenTextBox`, sotto/dentro: icona aiuto con popover di
  sintassi (esempi), bordo rosso + messaggio sotto la casella se `QueryParseResult`
  invalido (con posizione), conteggio risultati già presente. Niente ricerca eseguita
  con query invalida: restano i risultati precedenti, marcati come non aggiornati.
- La casella Logger separata e il filtro messaggio in header restano (compatibilità),
  ma l'aiuto sintassi spiega che `logger:` nella query principale li sostituisce.
  Rimozione delle caselle duplicate: fase successiva, decisione UX separata.
- Ricerche salvate: se si fa, tabella SQLite in `AppDatabase` (nome + testo query),
  dropdown accanto alla casella. È S sforzo ma indipendente: non blocca B1/B2.
- Localizzazione: nuove chiavi in `Localization/explorer.json` e `live.json` (en/it/sq).

Test B: parser (grammatica, precedenza, virgolette/escape, slash nei path, campi
sconosciuti, errori con posizione, compatibilità testo libero = frase), valutatore
(tabella verità su entry sintetiche, facet esatti vs substring, regex timeout con
pattern patologico noto), equivalenza indice-vs-scan con query contenenti facet in
AND/OR/NOT (estensione del test esistente a 60k), query parallela = query seriale
stesso ordine, cancellazione query lunga, debounce/ultima-query-vince (test sul
componente se fattibile, altrimenti sulla logica estratta in un servizio).

Perf: micro-benchmark manuali (niente BenchmarkDotNet se non lo si vuole introdurre:
un test `[Fact(Skip=...)]` o progetto console in `tools/`) su dataset sintetico 1M
entry: substring attuale vs AND di due termini vs regex semplice vs regex con
push-down `level:ERROR`. Obiettivo dichiarato: query con facet selettivo < 100 ms,
scan completo parallelo < 1 s su 1M entry su macchina tipica — da verificare con le
misure, non promesso a priori.

## B3. Extra opzionali (solo se B1/B2 sono in uso reale)

- Evidenziazione dei match nella griglia (richiede di sapere *dove* ha matchato ogni
  termine: l'AST dovrebbe restituire span — cambio di interfaccia del valutatore,
  farlo solo se serve davvero).
- Indice trigrammi o SQLite FTS5 sul messaggio per substring istantanee su dataset
  enormi: è il salto successivo se lo scan parallelo non basta; costo RAM/disco da
  mettere nel guardrail A1. Non prima di aver misurato B2.
- `time:` nella query (`time:>2026-07-08`, range): il `TimeRangeFilter` grafico copre
  già il caso; aggiungerlo solo su richiesta.

---

## Rischi trasversali

- **Cambio di contratto sulla cancellazione (A2)** e **regola di compatibilità della
  giustapposizione (B1)**: sono le due decisioni che l'utente finale *vede*. Vanno
  comunicate in changelog/UI, non solo implementate.
- **Publish parziali + query in corso (A2×B2)**: una query lunga su uno snapshot che
  viene sostituito deve completare sullo snapshot vecchio (già garantito dall'immutabilità)
  e la UI deve sapere che i risultati sono di uno snapshot superato: numero di sequenza
  dataset in `LogDataset` (`long Version` incrementale) confrontato a fine query.
  Aggiungerlo in A2, usarlo in B2 — è il principale pezzo di groundwork condiviso.
- **Memoria dei parziali**: tenere dataset precedente + parziale + liste in parse
  contemporaneamente alza il picco: il `PeakFactor` di A1 deve includerlo, e in append
  il precedente non si può liberare prima del merge.
- **Localizzazione**: ogni stringa nuova va in en/it/sq; prevedere il tempo di traduzione
  (o segnaposto inglese marcato) nelle stime UI.

## Repository e progetti di riferimento

Progetti considerati durante l'analisi e la stesura di questo piano, e per cosa sono
stati usati come riferimento:

| Progetto | Riferimento per |
|---|---|
| [klogg](https://github.com/variar/klogg) | Consultazione lazy di file enormi: memory-mapping + indice sparso delle righe, il file non viene mai caricato interamente in RAM; ricerca parallela dentro il singolo file. È il modello architetturale alternativo oltre ~1 GB (§A2/A3) e il metro di paragone per lo scroll virtualizzato. |
| [lnav](https://github.com/tstack/lnav) | Indicizzazione dei log in SQLite: interrogazione su disco invece che dataset interamente in RAM; riferimento per l'eventuale spill su disco oltre soglia. |
| [Seq](https://datalust.co/seq) (Datalust, commerciale — non un repository open source) | Eventi strutturati con proprietà generiche filtrabili e raggruppamento per firma: la direzione verso cui il triage di AlyCE già punta, e il riferimento per la property bag dei campi extra. |
| [LogExpert](https://github.com/LogExperts/LogExpert) | Viewer di log con scroll continuo virtualizzato: riferimento per l'esperienza di lettura rispetto alla griglia paginata attuale. |
| [ripgrep](https://github.com/BurntSushi/ripgrep) | Chunking e ricerca parallela dentro il singolo file (confini di riga): riferimento per il parsing parallelo intra-file (§A3) e per lo scan parallelo delle query (§B2). |

Tecnologie valutate separatamente (non repository): **SQLite FTS5** e **DuckDB** come
possibili motori per indice full-text / spill su disco se lo scan in RAM non bastasse
(§B3), e `RegexOptions.NonBacktracking` di .NET per la regex immune a ReDoS (§B2.2).

## Domande aperte per il proprietario

1. **Scala reale**: quanto sono grandi i file che carichi davvero oggi, e quanto
   vorresti poter caricare? (Determina se A2(2)/A3 servono o bastano A1+A2(1).)
2. **Annulla durante il load**: tieni il parziale (proposta) o resta il comportamento
   attuale (dataset precedente intatto)?
3. **Guardrail**: avviso con conferma è sufficiente, o vuoi un blocco rigido oltre una
   soglia anche contro la tua volontà esplicita? La soglia va legata alla RAM della
   macchina o a un numero fisso di righe?
4. **"Carica solo gli ultimi N giorni"** come alternativa nel dialog di avviso: utile
   o scope creep? (Richiede scarto in parse per data: economico, ma è una feature in più.)
5. **Giustapposizione in ricerca**: testo libero = frase intera finché non compare
   sintassi (proposta, compatibile) oppure AND di parole sempre, frase solo tra virgolette?
6. **Regex**: motore `NonBacktracking` di default (niente lookaround/backreference,
   immune a ReDoS) o motore classico con timeout da 100 ms?
7. **Campi nella query**: bastano quelli elencati, o servono anche `time:` e confronti
   numerici futuri (proprietà strutturate generiche, fuori da questo piano)?
8. **Ricerche salvate**: le vuoi in B2 o rimandiamo a quando la sintassi è rodata?

## Ordine di esecuzione suggerito (riepilogo)

1. **A1** misura RAM + stima + dialog di conferma (rilascio da solo: rimuove il crash silenzioso).
2. **B1** parser/AST/valutatore con compatibilità, ancora scan seriale sincrono.
3. **A2** pubblicazione progressiva per sorgente + `IsPartial`/`Version` + progresso per byte.
4. **B2** push-down facet, query parallela cancellabile, debounce, errori in UI, regex sicura.
5. **A3 / B3** solo su evidenza d'uso reale.


---

## Stato dei test (20 dicembre 2026, branch `feature/guardrail-search`)

Come sono stati eseguiti: in questo ambiente (Linux, sandbox) `dotnet test` non è
utilizzabile — il testhost non si connette — quindi i test sono stati eseguiti con un
runner in-process fuori dal repository che scopre `Fact`/`Theory`+`InlineData` via
reflection, crea un'istanza per caso e onora `IDisposable`/`IAsyncLifetime`. Limiti del
runner: non supporta `MemberData`/`ClassData` (2 teorie, conteggiate a parte come
"unsupported", non come fallimenti) e non è un sostituto di `dotnet test` su Windows,
che resta da eseguire sulla macchina del proprietario insieme alla build MAUI
(`net10.0-windows`, non compilabile su Linux; le modifiche MAUI di A1 sono solo
registrazione DI + `appsettings.json`).

Risultati con lo stesso runner, stessa macchina:

| Codice | Passati | Falliti | Unsupported (MemberData) |
|---|---|---|---|
| `main` (`1a6d82f`) | 696 | 13 | 2 |
| A1+B1 (`467fe6b`) | 748 | 13 | 2 |
| A1+B1+A2+B2 (questo branch) | 757 | 13 | 2 |

I 13 fallimenti sono **identici** nelle tre esecuzioni (verificato per confronto
dell'elenco): nessuna regressione introdotta dal branch; +52 test da A1/B1 e +9 da
A2/B2, tutti verdi. (Una precedente esecuzione con un runner più rudimentale riportava
20 fallimenti: 7 erano artefatti di quel runner sugli `InlineData`, non test veri.)

### I 13 test che non passano qui, per categoria

**Ambientali — socket UDP vietati nella sandbox (6).** Tutti in
`NetworkLogListenerTests`, tutti con `SocketException: Permission denied` all'apertura
del socket UDP: la sandbox nega i socket, il codice non c'entra.

- `Counts_datagrams_that_carry_no_event`
- `Nothing_is_received_while_stopped`
- `Reassembles_an_event_split_across_two_datagrams`
- `Receives_an_event_sent_to_the_port`
- `Receives_several_events_batched_into_one_datagram`
- `Stopping_releases_the_port_and_the_counters_restart`

Atteso su Windows: passano (presunzione ragionevole, **non verificata** qui: su Windows
il socket UDP locale è consentito e i test sono scritti per quella piattaforma).

**Ambientali — semantica dei path Windows su Linux (5 casi, 2 teorie).** In
`UpdateDownloadTests`: la sanificazione del nome file usa le regole Windows
(separatore `\`, caratteri vietati `:*?`), che su Linux non sono speciali, quindi il
nome "sicuro" prodotto differisce dall'atteso.

- `Falls_back_to_a_name_of_its_own_when_nothing_usable_is_left` — casi `..\..` e `:*?`
- `Reduces_an_asset_name_to_a_safe_file_name` — casi `..\..\Windows\System32\evil.exe`,
  `C:\Windows\notepad.exe`, `bad:name*?.exe`

Atteso su Windows: passano (stessa presunzione non verificata: è la piattaforma per cui
le regole sono scritte).

**Timing — tail su file (2).** In `LogWatcherTests`, entrambi con conteggio finale
sbagliato (`got 4` invece di 3, `got 2` invece di 1) entro il timeout di attesa di 5 s:
il watcher ha consegnato una riga in più rispetto all'atteso in questo ambiente
(filesystem/temporizzazione diversi da Windows). Da riverificare su Windows prima di
classificarli: se fallissero anche lì sarebbero bug veri del watcher, non dell'ambiente.

- `Picks_up_appended_lines`
- `Skips_existing_content_when_not_started_from_the_start`

**Non eseguiti dal runner (2 teorie `MemberData`).** Non sono fallimenti: il runner
in-process non sa espandere `MemberData`. Vanno eseguiti con `dotnet test` su Windows.

- `LogVolumeChartTests.A_percentage_is_valid_css_whatever_the_current_culture`
- `SessionStateTests.Clearing_a_filter_leaves_an_empty_set_rather_than_null`

### Da verificare su Windows

1. `dotnet test` completo (include le 2 teorie `MemberData` e conferma le presunzioni
   su socket UDP, path Windows e timing del watcher).
2. Build e avvio MAUI (`LogAnalyzer.Maui`, TFM Windows): A2/B2 non toccano il progetto
   MAUI; A1 vi ha aggiunto solo registrazione DI e sezione `Load` in `appsettings.json`.
3. Calibrazione dei 512 B/entry del guardrail A1 su file reali (stima da layout, non
   ancora misurata: vedi §A1.3).

---

## Aggiornamento 21 dicembre 2026 (esecuzione su Windows, dopo il merge di `main`)

- `dotnet test` completo su Windows: **828 passati, 0 falliti** (include le 2 teorie
  `MemberData` e i test UDP, path Windows e `LogWatcher` che nella sandbox Linux
  fallivano: erano limiti dell'ambiente, non bug). La voce "Da verificare su Windows" n. 1 è quindi chiusa; la 2 (build/avvio MAUI) resta da fare a mano.
- **Calibrazione A1.3 eseguita** con `ScaleMeasurementTests` (manuale:
  `LOGANALYZER_MEASURE=1`, filtro `ScaleMeasurementTests`), 1M entry sintetiche
  (40–200 caratteri, ~5% con stack, 275 MB):
  - sorgente: 275 B/riga contro i 250 assunti (stima entry x0,91, cioè lievemente per eccesso);
  - RAM a regime: **424 B/entry** (458 B/entry di crescita heap a fine load, garbage incluso)
    contro i 512 assunti: la costante resta, conservativa, e il commento riporta la misura;
  - `LoadMetrics` ora porta `EstimatedEntries`/`HeapDeltaBytes` e ogni load registra
    stima vs reale (punto di calibrazione gratuito, come previsto).
- **Obiettivi di performance B2 (1M entry, macchina di sviluppo)**: substring 77 ms,
  AND di due termini 122 ms, regex 256 ms, `level:ERROR` con push-down 14 ms,
  facet+regex 50 ms: sotto gli obiettivi (<100 ms facet selettivo, <1 s scan completo).
- Explorer scarta e rilancia una query il cui risultato appartiene a uno snapshot superato
  (`QueryResult.DatasetVersion` ≠ `Store.DatasetVersion`).
- Non implementati, per scelta (opzionali nel piano): A3, B3, ricerche salvate,
  "carica solo gli ultimi N giorni".

---

## Aggiornamento 21 dicembre 2026 (fix post-release 1.2.10)

- "Carica solo gli ultimi N giorni" ("Load less") è stato implementato e rilasciato in
  1.2.10, insieme ad Advanced Filters (regole `MessageRule`) e selezione multipla logger:
  la riga "non implementati" qui sopra è superata per quella voce.
- Branch `fix/messagerule-regex-loadless-estimate`: le regex delle `MessageRule` girano
  ora su snapshot immutabili con motore NonBacktracking (fallback classico con timeout
  conteggiato, come la query language), e la stima "load less" campiona la distribuzione
  temporale (blocchi ai quarti) invece di assumere entry uniformi sullo span, con cap
  rigido sulle entry mantenute durante il parse.
- Limite noto ZIP: un'entry ZIP non è seekable (deflate sequenziale), quindi la scansione
  di stima inflaziona l'intera entry una volta per raggiungere la coda; i blocchi ai
  quarti vengono catturati durante quello stesso passaggio (memoria limitata a finestre +
  ring di coda), quindi la stima non costa una seconda inflate. Il parse vero inflaziona
  di nuovo, come prima.

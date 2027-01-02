# AlyCE Log Analyzer — Info e shpejtë

Lexo, filtro dhe ndjek logjet e strukturuara të aplikacioneve në Windows, Linux dhe macOS. Kjo faqe përfshihet edhe në ZIP-in portabël të Windows si `README.txt`.

AlyCE Log Analyzer është një projekt personal i Gianpaolo (gianpaoloi), nuk është produkt i TeamSystem dhe nuk është i lidhur apo i miratuar nga TeamSystem.

## Instalimi

Çdo version publikohet në [faqen Releases](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases) të depove. Në Windows zgjidh Setup, winget ose ZIP-in portabël; në Linux dhe macOS përdor arkivin `.tar.gz` (seksioni 4).

### 1. Setup (e rekomanduar)

1. Shkarko `AlyCE-LogAnalyzer-Setup-{version}.exe` nga versioni i fundit.
2. Ekzekutoje. Nuk nevojiten të drejta administratori.
3. Nisme nga hyrja **AlyCE Log Analyzer** në menynë Start. Zgjidh **Create a desktop icon** gjatë instalimit nëse dëshiron një ikonë në desktop.

Setup-i:

- instalon për përdoruesin, në `%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer`;
- instalon Microsoft Edge WebView2 Runtime kur mungon;
- shton hyrjen **Open with AlyCE Log Analyzer** në menynë e klikimit të djathtë për skedarët `.log`;
- lejon aplikacionin të përditësohet vetë më vonë (shih seksionin Përditësimet).

Për ta çinstaluar, përdor hyrjen **Uninstall AlyCE Log Analyzer** në menynë Start.

### 2. winget (ende jo e disponueshme)

```
winget install gianpaoloi.AlyCELogAnalyzer
```

Kjo komandë funksionon vetëm pasi paketa të pranohet në depon e komunitetit winget. Deri atëherë përdor shkarkimin Setup më sipër.

### 3. Versioni portabël (ZIP)

Përdore versionin portabël kur nuk mund ose nuk dëshiron të instalosh: një kompjuter me kufizime, një ndarje rrjeti ose një memorie USB. Nuk kërkon të drejta administratori dhe nuk shkruan asgjë në regjistër.

1. Shkarko `AlyCE-LogAnalyzer-{version}-win-x64.zip` nga [faqja Releases](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases) dhe nxirre kudo: në një dosje lokale, në një ndarje rrjeti ose në një memorie USB.
2. Kliko dy herë `Launch.bat`, ose ekzekuto drejtpërdrejt `Application\LogAnalyzer.Maui.exe`.

ZIP-i nxirret në këtë dosje:

```
AlyCE-LogAnalyzer-{version}-win-x64/
├── Application/       aplikacioni dhe runtime-i i tij
├── Launch.bat         e nis nga çdo vend ku e nxjerr
└── README.txt         kjo faqe
```

Nuk instalohet asgjë dhe nuk shkruhet asgjë në regjistër. WebView2 Runtime duhet të jetë tashmë i pranishëm (shih seksionin Kërkesat e sistemit). ZIP-i nuk përditësohet vetë: shkarko ZIP-in e ri kur publikohet një version.


### 4. Linux dhe macOS (arkivi `.tar.gz`)

Në Linux dhe macOS aplikacioni është versioni web self-hosted: i njëjti aplikacion, që
funksionon si server i pavarur në një portë loopback me shfletuesin si ndërfaqe. Nuk
nevojiten runtime .NET, instalues apo të drejta administratori.

1. Shkarko arkivin për sistemin tënd nga [faqja Releases](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/releases):
   `AlyCE-LogAnalyzer-{version}-linux-x64.tar.gz` (Linux x64),
   `AlyCE-LogAnalyzer-{version}-osx-arm64.tar.gz` (macOS Apple Silicon) ose
   `AlyCE-LogAnalyzer-{version}-osx-x64.tar.gz` (macOS Intel).
2. Nxirre kudo dhe nis launcher-in nga dosja e nxjerrë: `./AlyCE-LogAnalyzer.sh` në
   Linux; në macOS mund të klikosh dy herë `AlyCE-LogAnalyzer.command` në Finder. Nëse
   biti ekzekutues ka humbur, përdor `bash AlyCE-LogAnalyzer.sh`.
3. Launcher-i zgjedh një portë loopback të lirë (5000 si parazgjedhje; vendos
   `ALYCE_PORT` për të preferuar një tjetër), hap shfletuesin dhe e ndalon serverin me
   Ctrl+C. Lidhet vetëm me `127.0.0.1`, prandaj nuk arrihet kurrë nga rrjeti, dhe launcher-i e mbron
   me një token aksesi të rastësishëm për çdo nisje, të shkëmbyer me një cookie: hape
   aplikacionin nga launcher-i, sepse një adresë e ruajtur pa token refuzohet.

Në macOS arkivi ende nuk është i nënshkruar apo i notarizuar, prandaj Gatekeeper mund
të refuzojë nisjen e parë: kliko me të djathtën `AlyCE-LogAnalyzer.command` → **Open** →
**Open**, ose përdor *System Settings → Privacy & Security → Open Anyway*. Në
Linux/macOS nuk ka shoqërim skedarësh `.log` as përditësim automatik: ngarko skedarët me
shteg përmes shfletuesit të brendshëm të skedarëve dhe përditëso duke zëvendësuar dosjen
e nxjerrë (të dhënat jetojnë jashtë saj). Sekretet e ruajtura shkojnë në Keychain-in e
macOS / Secret Service të Linux. Udhëzuesi i plotë:
[`docs/esecuzione-linux-macos.md`](https://github.com/gianpaoloi/AlyCE_LogAnalyzer/blob/main/docs/esecuzione-linux-macos.md) (italisht).

### Instalimi në heshtje (Windows, për IT)

Paketa Setup pranon ndërprerësit standardë të Inno Setup:

```
AlyCE-LogAnalyzer-Setup-{version}.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-
```

Përdor `/SILENT` në vend të `/VERYSILENT` për të shfaqur një dritare progresi.

## Përditësimet

Aplikacioni desktop kontrollon nëse ekziston një version më i ri kur nis. Kur ka, mbi versionin në shiritin anësor shfaqet një rresht **Update to v…**.

- **I instaluar me Setup:** kliko rreshtin, lexo shënimet e versionit dhe shtyp **Shkarko dhe instalo**. Aplikacioni shkarkon paketën Setup, kontrollon SHA256-në e saj me versionin, e instalon në heshtje dhe rinisët me versionin e ri.
- **ZIP portabël:** rreshti thjesht të çon te faqja e versionit. Shkarko ZIP-in e ri dhe nxirre përsëri.
- **Arkivi Linux/macOS:** rreshti thjesht të çon te faqja e versionit. Shkarko `.tar.gz`-në e re, nxirre dhe zëvendëso dosjen e vjetër; të dhënat jetojnë jashtë dosjes së nxjerrë.

## Kërkesat e sistemit

**Windows**

- Windows 10 versioni 17763 (1809) ose më i ri, ose Windows 11. x64.
- Nuk nevojitet runtime-i .NET; paketa është e pavarur.
- Rekomandohen të paktën 4 GB RAM.
- **Microsoft Edge WebView2 Runtime**: ndërfaqja e aplikacionit funksionon brenda tij. Përfshihet në Windows 11 dhe në shumicën e Windows 10 të përditësuara. Setup-i e instalon kur mungon. ZIP-i kërkon që të jetë tashmë i pranishëm; shkarkoje nga [faqja WebView2 e Microsoft](https://developer.microsoft.com/microsoft-edge/webview2/) (nuk nevojiten të drejta administratori).

**Linux dhe macOS**

- Linux x64, ose macOS Apple Silicon / Intel. Paketa e pavarur: pa runtime .NET, pa WebView2, pa të drejta administratori.
- Një shfletues modern (Chrome, Edge ose Firefox i fundit) për ndërfaqen.
- Rekomandohen të paktën 4 GB RAM.

## Nisja e shpejtë

1. Nis aplikacionin nga menyja Start, nga ikona e desktopit ose nga `Launch.bat` në Windows; në Linux/macOS nis launcher-in (seksioni 4) dhe përdor skedën e shfletuesit që hap.
2. Ngarko logjet në një nga mënyrat më poshtë. Mënyrat me skedarë përdorin panelin **Ngarko skedarë**.
3. Lexo rezultatin te **Përmbledhje**, përdor **Eksploruesi** për çdo rresht dhe **Triazhimi** për gabimet dhe paralajmërimet e grupuara.

### Mënyrat për të ngarkuar logjet

- **Shtegu i dosjes ose i skedarit:** shkruaj një shteg dosjeje (lokal ose `\\server\share`) dhe shtyp **Ngarko**. Kliko kutinë e shtegut bosh për të zgjedhur një dosje të përdorur më parë.
- **Tërhiq dhe zgjidh:** tërhiq skedarë `.log` ose një ZIP mbi zonën e lëshimit, ose kliko zonën për t'i zgjedhur.
- **Eksport `.json` nga Grafana:** në Grafana, përdor **Download logs** në faqen Logs për të ruajtur një skedar `.json`. Tërhiqe mbi zonën e lëshimit ose zgjidhe në të njëjtën mënyrë. Lexohet si skedar `.log`, dhe skedarët `.log`, `.zip` dhe `.json` mund të ngarkohen bashkë.
- **Ngjit nga kujtesa e fragmenteve:** kopjo rreshta nga një program tjetër, pastaj shtyp **Ngjit** në panel, ose shtyp Ctrl+V në çdo pjesë të faqes. Rreshtat e ngjitur ngarkohen si një log i vetëm.
- **Hap me:** me instalimin Setup, kliko me butonin e djathtë mbi një skedar `.log` në Explorer dhe zgjidh **Open with AlyCE Log Analyzer**.
- **Grafana Cloud:** importo logjet nga një faqe Loki, me filtrat dhe intervalin kohor të saj. Seksioni Importi nga Grafana Cloud më poshtë shpjegon hapat.
- **Një skedar që ende po rritet:** **File Live Watch** e ndjek ndërsa shkruhen rreshta të rinj. Seksioni i faqeve më poshtë e përshkruan.
- **Ngjarje të dërguara nëpër rrjet:** **Network Live Watch** merr ngjarje NLog pa asnjë skedar. Seksioni i faqeve më poshtë tregon si ta konfigurosh.

## Faqet

Shiriti anësor i grupon faqet në dy. **Analiza e skedarëve** punon me skedarë logjesh që janë tashmë në disk. **Ndjekja e drejtpërdrejtë** punon me ngjarjet që po vijnë tani.

### Përmbledhje

Statistika përmbledhëse, vëllimi i logjeve në kohë dhe grafikë ndarjeje për logjet e ngarkuara.

### Eksploruesi

Çdo rresht logu me filtra të avancuar. Kërko në tekstin e mesazhit, filtro sipas nivelit, mjedisit, kompanisë ose kohës nga titujt e kolonave, dhe shto kolona opsionale nga **Shto kolona…**. Kliko çdo rresht për hyrjen e plotë, me mesazhin e plotë dhe stack trace-in.

Zgjidh një mënyrë te **Grupo dublikatat** mbi rrjetën për të palosur rreshtat e përsëritur. **Mesazhe të ngjashme** grupon rreshtat me të njëjtin nivel, logger dhe signature mesazhi, kështu që mesazhet që ndryshojnë vetëm në numra, id ose vlera të cituara numërohen si një grup. **Mesazh i saktë** krahason tekstin siç është. **Të ngjashme, çdo logger** injoron logger-in. Çdo grup bëhet një rresht me numërim `xN` dhe shfaqjen e parë/fundit, dhe totalet tregojnë rreshta dhe grupe. Zgjero një grup për të listuar shfaqjet dhe hapur cilëndo; grupimi është vetëm shfaqje, eksporti dhe numërimet gjetkë përdorin çdo rresht. Rendit grupet sipas shfaqjes së parë ose më të shpeshtave; zgjedhja mbahet mend. Kur grupimi është aktiv, **CSV i grupuar** në menynë e shkarkimit shkruan një rresht për grup me numërimin dhe shfaqjen e parë/fundit. I njëjti kontroll është në rrjetat File dhe Network Live Watch, ku palos përsëritjet në ekran ndërsa buffer-i dhe numëruesit ruajnë çdo rresht.

**Pamjet e ruajtura** janë te **Kërkimi dhe opsionet** (hap fillimisht **Të avancuara**): shkruaj një emër dhe shtyp **Ruaj pamjen** për të ruajtur kërkimin, filtrat e mesazhit dhe loggerit, rregullat e avancuara, zgjedhjet nivel/mjedis/kompani, loggerët e përjashtuar, kolonat e dukshme, grupimin e dublikatave dhe renditjen e tij. Zgjidh një pamje dhe shtyp **Zbato** për ta rikthyer mbi rreshtat e ngarkuar, pa ringarkuar të dhënat; **Riemërto** dhe **Fshi** veprojnë mbi pamjen e zgjedhur, dhe ruajtja me emër ekzistues e zëvendëson atë pamje. Intervali kohor nuk ruhet dhe zbatimi i një pamjeje e pastron. Pamjet ruhen në bazën e të dhënave të aplikacionit, mbijetojnë rinisjet dhe përfshihen në eksport/import konfigurimi, pamja paraprake e të cilit tregon vetëm emrat dhe numrin.

### Triazhimi

**Analiza e incidentit** përgjigjet *çfarë ka të re që kur funksiononte?* Ngarko një dataset të njohur të mirë dhe shtyp **VENDOS BAZËN**: mbahen vetëm statistika të grumbulluara për nënshkrim (niveli, logger, nënshkrimi i maskuar, numërimi, shfaqja e parë/fundit, një mostër), jo rreshtat, kështu memoria nuk dyfishohet. Pastaj ngarko datasetin e incidentit: Triazhimi rendit **nënshkrime të reja** (gabimet të parat), **nënshkrime të zhdukura** dhe **volum të ndryshuar**. Çelësi është niveli + logger + nënshkrimi, dhe nënshkrimi maskon numrat, id-të dhe vlerat e cituara, kështu i njëjti gabim me id të ndryshme nuk raportohet si i ri; ndryshimi i logger-it ose nivelit shfaqet si i zhdukur plus i ri.

**RAPORT HTML** shkarkon një skedar të vetëm HTML të pavarur që punon offline, me përmbledhjen, krahasimin me bazën kur është vendosur dhe grupet kryesore (deri në 100 për seksion). Vargjet e log-ut maskohen nga redaktuesi AI dhe i nënshtrohen escaping HTML, dhe koka deklaron sa vlera u maskuan. Redaktimi është best-effort, jo garanci, dhe anonimizimi i paplotë deklarohet me paralajmërim: kontrollo gjithmonë raportin para ndarjes.

Të njëjtat gabime dhe paralajmërime, të grupuara sipas nënshkrimit të mesazhit. Pjesët e ndryshueshme të një mesazhi (id, GUID, shtigje, kohëzgjatje) normalizohen përpara grupimit. Kliko një rresht për të parë ngjarjet që e përbëjnë.

### File Live Watch

Ndjek një skedar logu ndërsa rritet, në një shteg lokal ose në një ndarje UNC. Zgjidh **from start** për të lexuar fillimisht përmbajtjen ekzistuese. Hiqe zgjedhjen e **auto-scroll** për të lexuar një rresht ndërsa vazhdon ndjekja; **Show N new lines** të sjell te rreshtat më të fundit.

### Network Live Watch

Merr ngjarje logjesh të dërguara nëpër rrjet nga objektivi `NLogViewer` i NLog, pa asnjë skedar loge.

1. Shto këtë në `NLog.config` të aplikacionit dërgues, pastaj rinise atë aplikacion:

   ```xml
   <target name="viewer" xsi:type="NLogViewer"
           address="udp://127.0.0.1:9999"
           includeScopeProperties="true" />
   <logger name="*" minlevel="Trace" writeTo="viewer" />
   ```

   `includeScopeProperties` plotëson kolonat Machine, Company, Username dhe Cid. Si parazgjedhje është i çaktivizuar, ndaj mbaje `includeScopeProperties="true"` në fragment. Me NLog 6 objektivi vjen nga paketa `NLog.Targets.Network`; NLog 5 e ka të integruar.
2. Te faqja, cakto të njëjtën portë dhe shtyp **Nis dëgjimin**. Faqja shfaq fragmentin për atë portë me një buton **Kopjo**.
3. Si parazgjedhje faqja dëgjon vetëm në këtë kompjuter (127.0.0.1). Zgjidh **all interfaces** për të pranuar ngjarje edhe nga kompjuterë të tjerë.

Nëse nuk shfaqet asgjë, kontrollo që porta të përputhet, që aplikacioni të jetë rinisur, dhe shenjën **N datagrams ignored**: do të thotë se po vjen diçka që nuk është ngjarje NLogViewer.

## Punimi me logjet

### Ngarkimi

- Shkruaj një shteg dosjeje dhe shtyp **Ngarko**, ose kliko kutinë bosh të shtegut për të zgjedhur një dosje të përdorur më parë. 12 shtegjet e fundit kujtohen mes sesioneve.
- **include DEBUG** është i zgjedhur si parazgjedhje, ndaj ngarkohen edhe rreshtat e debug-ut. Hiqe zgjedhjen për t'i kapërcyer dhe për të përdorur shumë më pak memorie.
- Progresi tregon fazën aktuale, për shembull *parsing 7 / 31 files*, pastaj *sorting and computing statistics*.
- Kliko titullin **Ngarko skedarë** për ta mbyllur panelin kur të kesh mbaruar.

### Filtrimi

- Përdor titujt e kolonave për të filtruar sipas nivelit, logger-it ose përmbajtjes së mesazhit.
- Filtrat e shumëfishtë kombinohen.
- Filtrat mbeten aktivë kur ndërron faqe.

### Grafiku i vëllimit të logjeve

- Grafiku mbi rrjetën e Eksploruesit tregon hyrjet në kohë, të grumbulluara sipas nivelit, dhe gjithmonë pasqyron filtrat në përdorim.
- Madhësia e shtyllave përshtatet me intervalin kohor, p.sh. *1h per bar*.
- Tërhiq përgjatë shtyllave për të filtruar rrjetën sipas asaj dritareje kohore. Një klikim i vetëm zgjedh një shtyllë. **x**-i në çip pastron dritaren.
- Kliko një nivel në legjendë për ta filtruar. Kalo miun mbi një shtyllë për numërimet e sakta.

### Eksportimi

Përdor **Shkarko** për të eksportuar rezultatet e filtruara si CSV ose si rreshta origjinalë `.log`.

## Skedarë të mëdhenj dhe kërkimi

### Mbrojtja për skedarë të mëdhenj (guardrails)

- Para ngarkimit, aplikacioni vlerëson numrin e hyrjeve dhe memorien që do të nevojitet, dhe e krahason me memorien e disponueshme për aplikacionin.
- Nëse ngarkimi duket shumë i madh, një dritare **Ky ngarkim është shumë i madh** tregon vlerësimin (hyrje, RAM, kulmi, RAM e disponueshme). Zgjidh **Anulo**, **Ngarko gjithsesi** ose **Ngarko më pak**. Shëno **Mos pyet më gjatë këtij seanci** për ta kapërcyer dritaren.
- **Ngarko më pak** ngarkon vetëm orën e fundit, 6 orët, 24 orët, 3, 7, 14 ose 30 ditët e fundit, të numëruara prapa nga hyrja më e fundit e skedarëve (jo nga sot), dhe opsionalisht kalon rreshtat DEBUG. Vlerësimi kontrollohet përsëri për atë që mbetet. Kur një ngarkim është shumë i madh për t'u ngarkuar i plotë, kjo është rruga përpara. Paneli tregon pastaj cilën pjesë u ngarkua.
- Ngarkimet e mëdha janë progresive: hyrjet e lexuara deri tani janë tashmë të kërkueshme ndërsa pjesa tjetër po përpunohet, dhe paneli tregon *N hyrje të ngarkuara deri tani*.
- Nëse anulon një ngarkim, ruan atë që u lexua, e shënuar si **rezultat i pjesshëm**. Kliko **Ringarko** për të lexuar të njëjtët skedarë ose dosje përsëri.
- **Burimet → Ky aplikacion → I vlerësuar** tregon, për ngarkimin e fundit, rreshtat dhe memorien e vlerësuar pranë atyre reale. I njëjti rresht shfaqet nën përmbledhjen *U ngarkuan…* në panelin e ngarkimit.

### Gjuha e kërkimit (query)

Shkruaj në kutinë e kërkimit të Eksploruesit (edhe në File dhe Network Live Watch):

- Fjalët e thjeshta formojnë një frazë: `connection timeout`. Kombino me `AND`, `OR`, `NOT` (shkronja të mëdha), grupo me kllapa dhe mohoje me `-term`.
- Kërko në një fushë me `fusha:vlera`. `level`, `env` dhe `company` përputhen saktësisht (shto `*` për parashtesë, p.sh. `level:ERR*`). `logger`, `user`, `cid`, `thread`, `source`, `file` dhe `msg` përputhen si nënvarg.
- Shprehjet e rregullta shkruhen mes vijash të pjerrëta, me flamuj opsionalë `i m s x`: `msg:/timeout after \d+ ms/i`.
- Shembull: `level:ERROR AND (logger:Db OR logger:Jobs) NOT "cache miss"`.
- Kërkimi mbi të dhëna shumë të mëdha llogaritet në prapaskenë, mund të ndërpritet kur shkruan diçka tjetër (nisja bëhet pas një pauze të shkurtër) dhe nuk e bllokon faqen. Gabimet e sintaksës shfaqen pranë kutisë.
- Një kërkim i pavlefshëm raportohet në vend që të mos shfaqë asgjë në heshtje.

### Rregulla të avancuara (tekst ose regex)

- Çdo rresht rregulli kërkon tekst fjalë për fjalë, ose një shprehje të rregullt kur **Regex** është i shënuar. Rreshtat e rregullave nuk përdorin gjuhën e kërkimit.
- Një regex që zgjat shumë ndalohet pas 100 ms.

### Ndihmë dhe AI për kërkimet

- Kliko butonin **i** pranë një kutie kërkimi ose rregulli për të parë sintaksën me shembuj.
- Kliko butonin e kuq me shkëndijë, ose **Kërkoji AI të shkruajë kërkimin** në dritaren e ndihmës, për të përshkruar me fjalë atë që dëshiron. AI propozon një kërkim (ose rregull); kontrollo dhe kliko **Përdor**. Propozimet e pavlefshme refuzohen. Kërkesa shfaqet më parë si pamje paraprake dhe anonimizohet si çdo thirrje tjetër AI.

## Importi nga Grafana Cloud

Përmbledhja, Eksploruesi dhe Triazhimi mund të ngarkojnë logje drejtpërdrejt nga Grafana Cloud Loki.

1. Hap në shfletues faqen e logjeve Loki dhe kopjo adresën e saj.
2. Te dritarja e importit, ngjit adresën në kutinë e lidhjes, ose shtyp **Ngjit lidhjen** për ta lexuar nga kujtesa e fragmenteve. **Hap lidhjen** hap lidhjen e ngjitur në një skedë të re, ose faqen Explore të Grafana kur kutia është bosh. Shtyp **Ngarko** për të plotësuar ekipin, shërbimin, mjedisin, filtrat dhe intervalin kohor nga lidhja.
3. Zgjidh një hyrje: cookie-n `grafana_session` të sesionit tënd të shfletuesit, ose një token të llogarisë së shërbimit. Kliko **?** pranë kutisë për të parë ku gjenden të dyja.
4. Shtyp **Importo log-et**. Rreshtat shfaqen ndërsa shkarkohen, dhe **Anulo** ruan rreshtat e ngarkuar deri atëherë.

Për ta mbajtur mend hyrjen për herën tjetër, zgjidh **Mbaji mend hyrjen në këtë kompjuter**. Tokeni ose cookie-i ruhet i enkriptuar: për këtë llogari Windows në aplikacionin desktop, ose me çelësat e serverit në aplikacionin web. **Harro hyrjen** e heq. Trajto cookie-n ose tokenin si një fjalëkalim, dhe përdor **Harro hyrjen** në një kompjuter të përbashkët.

## Asistenti AI (opsional)

Asistenti AI është i çaktivizuar derisa të shtosh një ofrues. Teksti i logjeve dërgohet përmes internetit te ofruesi vetëm kur e kërkon ti, kurrë në sfond.

### Konfigurimi i një ofruesi

1. Kliko **AI** në shiritin e sipërm.
2. Shtyp **Shto ofrues**, zgjidh llojin dhe plotëso fushat e tij:
   - **Claude (Anthropic)** ose **ChatGPT (OpenAI)**: një çelës API dhe një model.
   - **Gateway tjetër ose model lokal**: një adresë dhe një model, plus një çelës API nëse serveri e kërkon.
3. Shtyp **Testo lidhjen**. Shfaqet një shenjë e gjelbër kur ofruesi përgjigjet. Shtyp **Ruaj**.
4. Shtyp **Përdore për shpjegimet** te ofruesi që dëshiron aktiv. Mund të ruash disa dhe të ndërrosh midis tyre.

Çelësi API ruhet i enkriptuar në këtë kompjuter. Një çelës nuk dërgohet kurrë te një adresë me `http` të thjeshtë, përveç nëse adresa është ky kompjuter.

Çdo ofrues i ruajtur tregon token-ët e përdorur përmes tij. **Rivendos përdorimin** pastron totalet e tij.

### Ofruesit e pajtueshëm

- **Claude (Anthropic):** API e Claude. Adresa është fikse. Përdor një çelës API nga Claude Console.
- **ChatGPT (OpenAI):** API e OpenAI. Adresa është fikse. Përdor një çelës API nga platforma OpenAI.
- **Google Gemini (API native):** API `generateContent` e vetë Gemini. Përdore për endpoint-in e Google ose për një gateway që shërben Gemini në mënyrë native, si Databricks AI Gateway. Shkruaj adresën deri te rrënja e gateway-it, p.sh. `https://<workspace>.azuredatabricks.net/ai-gateway/gemini`; aplikacioni shton `/v1beta/models/<modeli>:generateContent`. Shkruaj emrin e modelit siç e liston endpoint-i, dhe token-in ose çelësin që kërkon gateway-i (për Databricks, një personal access token). Adresa e Google plotësohet si parazgjedhje. Për një çelës nga [Google AI Studio](https://aistudio.google.com/), mbaje atë adresë, shkruaj një emër modeli si `gemini-2.5-flash` dhe ngjit çelësin; aplikacioni e dërgon në header-in `x-goog-api-key` që kërkon Google.
- **OpenAI Responses API:** API `/v1/responses` e OpenAI, të cilën e përdorin modelet më të reja të OpenAI, dhe gateway-et që e ofrojnë, si Databricks AI Gateway. Shkruaj adresën deri te rrënja e gateway-it, p.sh. `https://<workspace>.azuredatabricks.net/ai-gateway/mlflow`; aplikacioni shton `/v1/responses`. Shkruaj emrin e modelit siç e liston endpoint-i, dhe token-in ose çelësin që kërkon gateway-i. Adresa e OpenAI plotësohet si parazgjedhje.
- **Gateway tjetër ose model lokal:** çdo server që ofron API-n chat-completions të OpenAI (`/v1/chat/completions`). Shembuj: një gateway LiteLLM, që mund të drejtojë te Gemini, Claude dhe modele të tjera; Ollama; LM Studio; vLLM; serveri llama.cpp. Shkruaj adresën e serverit, me ose pa `/v1`, emrin e modelit saktësisht siç e liston serveri, dhe një çelës API vetëm nëse serveri e kërkon.

Jo të mbështetura drejtpërdrejt: Azure OpenAI dhe formate që nuk janë as OpenAI as Gemini. Arrije përmes një gateway-i që ofron një endpoint të pajtueshëm me OpenAI ose me API-n native të Gemini. Vetëm llojet Claude dhe ChatGPT kanë adresa fikse; një çelës nuk dërgohet kurrë përmes `http` të thjeshtë përveç nëse adresa është ky kompjuter, prandaj një gateway në distancë kërkon `https`.

### Ku ndihmon AI

- **Detajet e logut** (Eksploruesi, Live, Network): **Shpjego** përshkruan një mesazh dhe shkakun e mundshëm. Në Eksploruesi, **Gjej log-et e lidhura** liston hyrjet me të njëjtin CID, ose të njëjtin thread brenda dy minutash në të njëjtin mjedis. Këto rreshta të lidhur përfshihen në shpjegim.
- **Triazhimi**: **Analizo grupet me AI** renditi grupet në ekran në *Rregullo shpejt*, *Shiko më vonë* dhe *Ndoshta zhurmë*. Çdo grup ka edhe **Shpjego** dhe **Skicë çështjeje me AI**. Skica hapet në GitHub në shfletues, ku ende shtyp Dërgo. Aplikacioni kurrë nuk e publikon.
- **Përmbledhja**: **Përmblidh me AI** përshkruan skedarin e ngarkuar. Për një skedar me 50.000 hyrje ose më shumë, aplikacioni pyet së pari.
- **Eksploruesi**: shkruaj një pyetje me fjalë të thjeshta, p.sh. *gabime nga pagesat dje*, dhe **Pyet** vendos filtrat. Kur ke zgjedhur një interval kohe te grafiku, **Pse ndryshoi?** e krahason atë me një periudhë me të njëjtën gjatësi para tij, dhe **Përmblidh këtë interval** e përshkruan. Një interval i madh kërkon konfirmim së pari.
- **Live**: **Shpjego gabimet e reja me AI** vendos çdo gabim të ri në radhë për miratimin tënd. Asgjë nuk dërgohet derisa të shtypësh **Dërgo** mbi të.

### Shqyrto para dërgimit

Ndërrimi **Shqyrto tekstin para dërgimit** ndodhet pranë butonave AI. Është i aktivizuar si parazgjedhje: sheh tekstin e saktë para se të largohet nga kompjuteri, përveç nëse e çaktivizon për sesionin.

- **Jo i zgjedhur:** kërkesa dërgohet menjëherë pasi shtyp butonin. Teksti nuk shfaqet, por vlerat si adresat e e-mailit, adresat IP, fjalëkalimet dhe token-ët maskohen para se të largohet nga kompjuteri.
- **I zgjedhur:** teksti i saktë shfaqet dhe mund ta ndryshosh. Dërgo dërgon atë që është në kuti.

Çdo përgjigje tregon token-ët e përdorur nga kërkesa e saj, kur ofruesi i raporton.

## Konfigurimi

Aplikacioni i ruan cilësimet dhe të dhënat në një bazë të vetme SQLite:

`%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer Data\alyce.db`

Ky dosje është jashtë dosjes së programit, prandaj një përditësim nuk e heq. As çinstalimi nuk e heq: për të fshirë të dhënat, fshije vetë dosjen.

### Çfarë ruhet

- **AI:** ofruesit dhe çelësat e tyre API (të enkriptuar), ofruesi aktiv, totalet e përdorimit dhe regjistri i përgjigjeve që përdor paneli i përdorimit (mbahen 365 ditë, deri në 5.000 përgjigje; përgjigjet që dalin nga regjistri ruhen së pari si CSV, të zipuara sipas muajit, në dosjen `archive` pranë bazës së të dhënave), dhe promptet e sistemit të AI.
- **Gjuhët:** gjuhët e tua, READMEs e tyre dhe gjuha aktive.
- **Skins:** skins e tua dhe skin aktiv.
- **Grafana:** preset-et e importit, lidhja e fundit e ngjitur, seksionet e hapura të dialogut të importit, dhe hyrja e kujtuar me token-in e saj (të enkriptuar).
- **Teksti i ndërfaqes:** përkthimet e integruara, të kopjuara në fillim. Ndryshimet e tua mbahen.
- **Të dhënat e aplikacionit:** shenjat e importit një herë dhe versioni i skemës së bazës.

Versioni i skemës ruhet në vetë skedarin (`user_version` i SQLite). Një skedar i shkruar nga një version më i ri i aplikacionit refuzohet, prandaj mbaje aplikacionin të përditësuar në çdo kompjuter që përdor të njëjtin skedar.

Nuk janë në këtë bazë: cookie-t e sesionit të Grafana dhe shtegjet e fundit. Cookie-t janë të enkriptuar dhe mbahen në profilin e shfletuesit, sepse çdo sesion ka nevojë për një të ri. Shtegjet e fundit mbeten aty, kështu që asnjëri nuk lëviz me skedarin.

### Kostoja e anonimizuesit

Kur zgjedh **Anonimizo** gjatë ngarkimit, çdo rresht rishkruhet, ndaj ngarkimi është më i ngadaltë dhe përdor më shumë burime. Matur me BenchmarkDotNet mbi logje nga 10.000 deri në 1.000.000 rreshta (deri në 250 MB) me një set tipik rregullash (e-mail, IP, hoste, përdorues, klientë). Grafikët dhe si ta përsërisësh matjen: `docs/anonymizer-benchmarks.md`:

| | Koha | Memoria e alokuar gjatë ngarkimit | Memoria e mbajtur pas tij |
|---|---|---|---|
| Anonimizo joaktiv | 1× | 1× | 1× |
| Anonimizo aktiv | rreth 1,3–2× | rreth 1,3–1,7× | rreth +10 % |

Alokimet shtesë janë të përkohshme (i rikuperon garbage collector-i); maksimumi i working set ndryshon pak. Kostoja rritet me numrin e rreshtave, gjatësinë e mesazheve dhe numrin e rregullave regex të personalizuara; një rregull që nuk gjen asgjë anashkalohet shpejt. Faqja **Burimet** tregon nëse ngarkimi i fundit është anonimizuar, pranë kohëzgjatjes dhe rreshtave në sekondë, që të mund të krahasosh. **Anonimizo** mbi logjet e ngarkuara (Eksploruesi → Të avancuara) paguan të njëjtën kosto një herë dhe mban në memorie të dyja kopjet e hyrjeve deri në fund.

### Ndryshimi i një cilësimi me dorë

Disa cilësime ende nuk kanë redaktor brenda aplikacionit. Për shembull, promptet e sistemit të AI janë rreshta të tabelës `ai_prompt`, një për çdo prompt dhe gjuhë. Emrat janë `cluster`, `overview`, `spike`, `incident`, `query`, `issue`, `entry` dhe `triage`.

1. Mbylle plotësisht aplikacionin: ndërsa është i hapur, baza është në përdorim.
2. Kopjo `alyce.db` në një vend të sigurt.
3. Hap skedarin me [DB Browser for SQLite](https://sqlitebrowser.org/) ose me komandën `sqlite3`.
4. Ndrysho tekstin, për shembull:

   ```sql
   UPDATE ai_prompt SET text = 'Teksti yt i ri' WHERE name = 'triage' AND lang = 'en';
   ```

5. Ruaj, pastaj nis aplikacionin. Ndryshimet lexohen në nisje.

Për t'u kthyer te teksti i integruar, fshi rreshtin: në nisjen e radhës aplikacioni e rikthen. Mos e ndrysho kolonën `seeded_hash`: aplikacioni e përdor për të dalluar ndryshimet e tua nga teksti i integruar.

### Zhvendosja e konfigurimit në një instalim të ri

1. Në kompjuterin e vjetër, mbyll aplikacionin dhe kopjo `alyce.db`.
2. Në kompjuterin e ri, instalo aplikacionin, nisë një herë dhe mbylle, që të krijohet dosja. Pastaj zëvendëso `alyce.db` të krijuar me kopjen tënde, në `%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer Data`.
3. Nise aplikacionin. Një skedar nga një version më i vjetër përditësohet automatikisht; një nga një version më i ri refuzohet.
4. Fut sërish çelësat API dhe token-in e Grafana. Ata janë enkriptuar për llogarinë e Windows në kompjuterin ku u ruajtën, prandaj nuk lexohen në një kompjuter tjetër ose nga një përdorues tjetër. Në faqen **AI** fut çelësin e secilit ofrues; te importi i Grafana, hyr sërish.
5. Historiku i përdorimit, promptet e AI, preset-et e Grafana dhe adresa e Grafana lëvizin me skedarin. Cookie-t e sesionit të Grafana dhe shtegjet e fundit duhet të vendosen sërish.

Në versionin web, çelësat mbrohen me çelësat e vetë serverit: vlen e njëjta rregull.

## Rreshti i komandës: anonimizo skedarë pa ndërfaqe

Mjeti `ala` (projekti `LogAnalyzer.Cli`) anonimizon skedarë logjesh, dosje të plota dhe arkiva ZIP nga terminali, me të njëjtat rregulla dhe të njëjtin motor si opsioni **Anonimizo** i aplikacionit. Nuk hap asnjë dritare, ndaj përshtatet për skripte dhe detyra të planifikuara. Nuk është shkarkim i veçantë: përfshihet në çdo paketë të aplikacionit, pranë ekzekutueshmes së aplikacionit, duke ndarë runtime-in me të, dhe ka të njëjtin version me aplikacionin.

| Paketa | Ku ndodhet | Si ekzekutohet |
|---|---|---|
| Instaluesi Windows | `{app}\ala.exe` | setup-i ka detyrën **"Shto mjetin e rreshtit të komandës në PATH"** (aktive si parazgjedhje; hiqet gjatë çinstalimit). Hap një terminal të ri dhe ekzekuto `ala` |
| ZIP portabël Windows | `Application\ala.exe` | `ala.cmd` në rrënjën e dosjes së nxjerrë |
| Linux / macOS `.tar.gz` | `cli/` | `./ala` në dosjen e nxjerrë (`bash ala` nëse bit-i i ekzekutimit humbi); për komandë globale: `ln -s "$PWD/ala" ~/.local/bin/ala` |
| Nga kodi burimor | | `dotnet run --project LogAnalyzer.Cli -- anonymize <hyrjet> [opsionet]` |

```powershell
ala help                  # lista e komandave
ala anonymize --help      # opsionet e një komande
ala --version
```

Sot e vetmja komandë është `anonymize`; mjeti është i organizuar me komanda (`ala <komanda> ...`) që të shtohen të tjera pa ndryshuar mënyrën e thirrjes.

**Hyrjet** — çdo kombinim skedarësh, dosjesh dhe simbolesh zëvendësuese (`C:\logs\*.log`). Një dosje merr skedarët që përputhen me `--include` (parazgjedhja `*.log;*.log.*;*.txt;*.xml;*.json;*.jsonl;*.zip`); me `-r` edhe nëndosjet. Një ZIP rishkruhet si ZIP dhe çdo hyrje e përputhur brenda tij anonimizohet.

**Ku shkon rezultati** — si parazgjedhje origjinali nuk preket kurrë:

| Opsioni | Rezultati |
|---|---|
| *(asnjë)* | një skedar i ri pranë çdo origjinali: `app.log` → `app.anonymized.log` (`--suffix` ndryshon etiketën) |
| `-o, --output <rruga>` | me një skedar hyrës, një emër skedari; përndryshe një dosje (struktura e nëndosjeve ruhet) |
| `--in-place` | mbishkruan origjinalin; me `--backup` e ruan origjinalin si `app.log.bak` |
| `-f, --force` | lejon mbishkrimin e daljeve ekzistuese (përndryshe ekzekutimi ndalon para se të shkruajë ndonjë gjë) |

**Rregullat** — `-c, --config <skedar>` lexon një skedar JSON në formatin e faqes Konfigurimi (`literals`, `users`, `ips`, `regex`, `keepEmails`); `--app-config` përdor rregullat e ruajtura në aplikacion në këtë kompjuter, përfshirë çelësat e tij "zëvendëso të gjitha"; `--keep-ips` i lë adresat IP siç janë, përveç atyre të listuara në rregulla; `--exact-literals` zëvendëson vetëm literalet e listuara (çelësi "zëvendëso të gjitha" për kategori i faqes Konfigurimi i çaktivizuar). Skedari i `-c` është pikërisht JSON-i i faqes Konfigurimi (pranohen komente dhe presje në fund), ndaj mund ta eksportosh nga aplikacioni dhe ta ripërdorësh. Pa `-c` dhe pa `--app-config` zëvendësohen vetëm adresat e-mail dhe IPv4.

CLI punon me rreshta teksti, jo me fusha të analizuara: pseudonimet "zëvendëso të gjitha" në nivel fushe të aplikacionit (çdo vlerë Përdoruesi / Kompanie / Mjedisi) nuk zbatohen; përdoruesit dhe klientët e listuar, e-mail, IP, literalet dhe regex po.

**Opsione të tjera** — `-n, --dry-run` liston çfarë do të bëhej pa shkruar asgjë; `-q, --quiet` printon vetëm gabimet; `-h, --help`.

```powershell
ala anonymize app.log                                   # -> app.anonymized.log
ala anonymize C:\logs -r -o C:\clean --app-config       # dosje e plotë, struktura ruhet
ala anonymize C:\logs\*.log --in-place --backup -c rules.json
ala anonymize 2026-06-30.zip -o clean.zip -c rules.json
```

Shembull `rules.json` (çdo seksion është opsional):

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

- `literals` — vlera reale për t'u fshehur, të grupuara sipas një emri kategorie që zgjedh ti. Çdo vlerë bëhet `<kategoria>-N` (`app-srv.example.test` → `real-app-hosts-1`), gjithmonë e njëjta. Çdo shfaqje zëvendësohet, pa dallim shkronjash të mëdha/vogla dhe edhe brenda fjalëve më të gjata; me `--exact-literals` vetëm fjalë të plota.
- `users` — emra përdoruesish për t'u fshehur; secili bëhet `user-N`.
- `ips` — adresa IPv4 reale → adresa e shfaqur në vend të saj. Adresat e tjera zëvendësohen automatikisht (veç me `--keep-ips`).
- `regex` — rregulla të personalizuara, të zbatuara të parat. `pattern` është shprehje e rregullt .NET (në JSON dyfisho backslash-et), `replacement` teksti i ri; `$1` tregon grupin e parë.
- `keepEmails` — shprehje e rregullt: adresat e-mail që përputhen mbeten të pandryshuara, të gjitha të tjerat zëvendësohen.

Mirë është ta dish:

- E njëjta vlerë merr të njëjtin zëvendësues në të gjithë skedarët e një ekzekutimi, ndaj skedarët mbeten të lidhshëm me njëri-tjetrin.
- Çdo skedar rishkruhet rresht pas rreshti dhe vendoset në vend vetëm kur përfundon; kodimi (UTF-8, ose UTF-16/32 me BOM) dhe fundet e rreshtave ruhen.
- Rregullat zbatohen një rresht në herë, ndaj një model nuk mund të përputhet në disa rreshta. Skedarët në ZIP që `--include` nuk i përputh kopjohen të pandryshuar, emërtohen në një paralajmërim dhe numërohen në përmbledhje. Një ZIP i ndërthurur nuk hapet: kopjohet i pandryshuar, emërtohet dhe e bën ekzekutimin të dalë me kodin `1`, ashtu si një anonimizim i paplotë nga timeout-i i një regex — në të dy rastet dalja mund të përmbajë ende vlera për t'u fshehur.
- Kodi i daljes: `0` në rregull, `1` ndonjë skedar dështoi, një ZIP i ndërthurur u kopjua ose anonimizimi është i paplotë, `2` argumente ose rregulla të gabuara (nuk u shkrua asgjë).

## Performanca

Matur me BenchmarkDotNet mbi logje sintetike nga 1 MB deri në 500 MB. Kohët varen nga makina, ndaj ka rëndësi trendi dhe raportet. Tabelat e plota dhe si t'i përsërisësh matjet: `docs/benchmarks.md`.

- **Ngarkimi** rritet linearisht me skedarin: rreth 100–130 MB/s dhe rreth 2,6 MB memorie të përkohshme për çdo MB log. **Anonimizo** shton rreth 30–75% kohë dhe 30% alokime në skedarët e mëdhenj (500 MB: 4,6 s → 8,1 s).
- **Filtrat dhe triazhimi** mbi një log të ngarkuar mbeten nën gjysmë sekondë edhe në 500 MB.
- **Eksportimi** është operacioni tjetër i rëndë (1,3–1,5 s në 500 MB) sepse i gjithë skedari ndërtohet në memorie.

![Koha e ngarkimit sipas madhësisë së skedarit](docs/benchmarks/size-load-time.svg)

![Throughput i ngarkimit sipas madhësisë së skedarit](docs/benchmarks/size-load-throughput.svg)

![Memoria e alokuar gjatë ngarkimit](docs/benchmarks/size-load-allocations.svg)

![Operacionet mbi një log të ngarkuar, sipas madhësisë së skedarit](docs/benchmarks/size-ops-time.svg)

## Zgjidhja e problemeve

### Aplikacioni nuk nis

- Sigurohu që përdor Windows 10 versioni 17763 ose më të ri.
- Provo të nxjerrësh ZIP-in në një dosje me shteg më të shkurtër.
- Nëse prapë dështon, provo ta ekzekutosh si administrator.

### "WebView2 Runtime required", ose "Couldn't find a compatible WebView2 Runtime"

- Microsoft Edge WebView2 Runtime mungon.
- Përgjigju **Po** te mesazhi për të hapur faqen e shkarkimit, ose shkarkoje nga [faqja WebView2 e Microsoft](https://developer.microsoft.com/microsoft-edge/webview2/), te seksioni *Evergreen Standalone Installer* (x64).
- Instalohet pa të drejta administratori dhe pa rinisje. Ri-ekzekutimi i paketës Setup e instalon gjithashtu.
- Kompjuterët e korporatës mund ta bllokojnë shkarkimin. Kërko nga IT *Microsoft Edge WebView2 Runtime*, një komponent standard i Microsoft.

### Logjet nuk ngarkohen

- Sigurohu që skedarët `.log` janë tekst i thjeshtë.
- Kontrollo që aplikacioni mund t'i lexojë skedarët.
- Provo fillimisht me një grup më të vogël skedarësh.

### Performanca është e ngadaltë

- Mbyll aplikacionet e tjera për të liruar memorie.
- Fshih kolonat që nuk të duhen.
- Filtro në një interval kohor më të ngushtë.

### Porta e Network Live Watch është e zënë

Vetëm një kopje e aplikacionit mund të dëgjojë në një portë UDP njëkohësisht. Nëse porta është e zënë, zgjidh një tjetër ose mbyll kopjen tjetër.

## Rreth

Versioni që po përdor shfaqet në fund të shiritit anësor të navigimit. Kliko për të kopjuar versionin e saktë dhe commit-in. Përfshije në çdo raport gabimi, ose përdor drejtpërdrejt lidhjen "Feedback" të aplikacionit.

**Platformat e synuara:** Windows x64, Linux x64, macOS Apple Silicon/Intel

Për probleme ose kërkesa veçorish, kontakto autorin:

**Autori:** Gianpaolo Iannetta
**Raportime:** https://github.com/gianpaoloi/AlyCE_LogAnalyzer/issues

**LinkedIn:** [https://www.linkedin.com/in/gianpaoloiannetta/](https://www.linkedin.com/in/gianpaoloiannetta/)

Faleminderit që e përdorni ;)

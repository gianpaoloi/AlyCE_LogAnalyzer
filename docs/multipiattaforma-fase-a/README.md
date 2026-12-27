# Fase A multipiattaforma — modifiche ai workflow da applicare a mano

Le modifiche a `.github/workflows/ci.yml` e `.github/workflows/release.yml` **non
possono essere pushate dal connettore GitHub** usato per questo branch: la GitHub
App non ha il permesso `workflows` e l'API risponde
`403 Resource not accessible by integration` alla creazione del tree. Tutto il
resto della Fase A (launcher, script di packaging, fix, documentazione) è già su
`main` (merge PR #29, 27 dicembre 2026); manca solo questo passo, da fare con un
account che ha accesso in scrittura ai workflow.

## Come applicarle

Dal clone locale, su un branch da `main` aggiornato:

```bash
git checkout main && git pull
git checkout -b ci/multipiattaforma-workflows
git apply docs/multipiattaforma-fase-a/workflows.patch
git add .github/workflows/ci.yml .github/workflows/release.yml
git commit -m "ci: test on Linux/macOS; release Linux/macOS web archives"
git push
```

In alternativa, copia i file già pronti in `workflows/` sopra quelli in
`.github/workflows/` (sono identici al risultato della patch).

Dopo l'applicazione e il merge, questa cartella può essere rimossa da `main`.
Le istruzioni di installazione per gli utenti finali (Windows, Linux, macOS)
stanno in README sezione *Install*, in `QUICK-INFO.md` / `.it.md` / `.sq.md` e
in `docs/esecuzione-linux-macos.md`; l'help breve per le note di release è
`docs/release-notes-linux-macos.md`.

## Cosa cambiano

- **`ci.yml`**: il job `test` diventa una matrice `windows-latest` /
  `ubuntu-latest` / `macos-latest` (`fail-fast: false`). I test referenziano solo
  `LogAnalyzer.Core` (`net10.0`), quindi la stessa suite gira sui tre OS; Windows
  resta il gate di release.
- **`release.yml`**: nuovo step `10b` dopo la compilazione dell'installer che
  esegue `packaging/build-web-archives.ps1` (publish self-contained dell'host web
  per `linux-x64`, `osx-arm64`, `osx-x64`, launcher inclusi, archivi
  `AlyCE-LogAnalyzer-<versione>-<rid>.tar.gz` in `dist-web/` con
  `web-archives.json` nome+SHA256). Gli archivi entrano in upload-artifact, nella
  tabella Downloads e nella sezione SHA256 delle note di release, nei requisiti
  di sistema e nei file della GitHub Release. Nelle note viene inserito anche
  l'help di installazione/esecuzione Linux/macOS dal template
  `docs/release-notes-linux-macos.md` (segnaposto `{version}` sostituito con la
  versione del tag, commento iniziale escluso; template mancante = warning, non
  errore). Percorso Windows
  (installer/ZIP/winget), check tag-su-main, azioni pinnate per SHA e
  test-prima-del-publish restano invariati.

## Da verificare alla prima PR/release

- Il job `macos-latest` in CI (qui non c'è una macchina Apple): è il controllo
  che i test passino anche su macOS.
- Il primo tag di release con lo step 10b: archivi presenti sulla release,
  hash nelle note coerenti, launcher funzionante da archivio estratto su
  Linux e macOS (bit eseguibile: il launcher fa `chmod +x` sul binario; se
  l'estrattore ha tolto il bit anche allo script, avviarlo con
  `bash AlyCE-LogAnalyzer.sh`).

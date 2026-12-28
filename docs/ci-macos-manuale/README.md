# Job macOS facoltativo (manuale) — consegna patch

Il job `test (macos-latest)` della CI è stato cancellato da GitHub senza mai
partire (capacità runner arm64 satura, 28 dicembre 2026), bloccando il segnale
della PR per un motivo di infrastruttura. Decisione: testing macOS facoltativo,
eseguibile manualmente quando richiesto.

Il connettore GitHub usato dall'agente non ha il permesso `workflows`, quindi la
modifica a `.github/workflows/ci.yml` va applicata in locale da Gianpaolo con la
patch in questa cartella (`ci-macos-manuale.patch`; `ci.yml` è il file completo
risultante, per confronto).

## Cosa cambia in ci.yml

- Matrice automatica su `pull_request`/`merge_group`: solo `windows-latest` e
  `ubuntu-latest`.
- Nuovo trigger `workflow_dispatch` con input booleano `run_macos`
  (default `false`).
- Nuovo job separato `test-macos` su `macos-latest`, con gli stessi step della
  matrice, eseguito solo se
  `github.event_name == 'workflow_dispatch' && inputs.run_macos`.

## Comandi esatti (clone locale, branch ci/multipiattaforma-workflows)

```bash
git fetch origin
git checkout ci/multipiattaforma-workflows
git pull
git status
git apply docs/ci-macos-manuale/ci-macos-manuale.patch
git add .github/workflows/ci.yml
git commit -m "ci: macOS tests manual-only via workflow_dispatch"
git rm -r docs/ci-macos-manuale
git commit -m "docs: remove applied macOS-manual CI patch delivery folder"
git push
```

`git status` prima dell'apply deve essere pulito. In alternativa alla patch:
copiare `docs/ci-macos-manuale/ci.yml` sopra `.github/workflows/ci.yml`.

## Come lanciare il job macOS a mano

Dopo il merge su `main` (il pulsante compare solo quando il workflow con
`workflow_dispatch` è sul branch di default): GitHub → **Actions** → **CI** →
**Run workflow** → branch `main` → spuntare **run_macos** → **Run workflow**.
Partono anche i job Windows/Ubuntu della matrice; il job `test-macos` gira in
più. Consigliato prima di una release o dopo modifiche a percorsi specifici
macOS (Keychain, launcher `.command`, dialoghi file).

Finché la patch non è applicata e mergiata, la CI resta a tre OS e il job
macOS può di nuovo restare in coda ed essere cancellato per capacità runner.

# Repository rulesets

Versioned copies of the GitHub [rulesets](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/about-rulesets) applied to this repo. GitHub does **not** read this folder: the live rulesets (Settings → Rules → Rulesets) are what is enforced. These files are the reviewable source of truth and a recovery copy, so keep them in sync.

| File | Live ruleset (ID) | Target | What it enforces |
|---|---|---|---|
| `protect-main.json` | Protect main (29675996) | default branch | No deletion or force-push, linear history, PR required (squash/rebase, stale approvals dismissed, threads resolved), up-to-date `test` check |
| `protect-release-tags.json` | Protect release tags (29675998) | `v*` tags | No deletion, update or force-move; creating tags is still allowed so `release.yml` works |

The required check name `test` must match the job in `.github/workflows/ci.yml`. If you rename that job, update `protect-main.json` and the live ruleset.

No bypass actors are configured, so admins are bound too. To allow one, add it to `bypass_actors` in the file and the live ruleset.

## Changing a rule

1. Edit the JSON here and open a PR.
2. After merge, push it to the live ruleset (`gh` must be authenticated with admin rights):

```powershell
gh api repos/gianpaoloi/AlyCE_LogAnalyzer/rulesets --jq '.[] | {id,name}'    # find IDs
gh api -X PUT repos/gianpaoloi/AlyCE_LogAnalyzer/rulesets/<id> --input .github/rulesets/<file>.json
```

If you changed a rule in the GitHub UI instead, export it (ruleset page → ⋯ → Export ruleset) and replace the file.

## Restoring / recreating

- UI: Settings → Rules → Rulesets → New ruleset → Import a ruleset.
- CLI: `gh api repos/gianpaoloi/AlyCE_LogAnalyzer/rulesets --input .github/rulesets/<file>.json` (creates a new ruleset; the ID changes, so update the table above).

## Lock-out recovery

If a rule blocks you, set `enforcement` to `disabled` (or `evaluate`) from Settings → Rules, fix the problem, then re-enable it.

## Archive

Rulesets removed from use go to `archive/` in this folder (with a short note of why and when in the commit message), not deleted, so they can be re-imported later. Files in `archive/` are not active.

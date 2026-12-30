# Security Phase 3 — workflow patch, signing options, manual steps

The connected GitHub route used by the agent has no `workflows` permission, so the CI/release
workflow changes of Phase 3 are delivered here as a patch instead of being pushed. Everything
else of Phase 3 (packages, `global.json`, `nuget.config`, lock files, Dependabot, WebView2
bootstrapper verification) is already committed on this branch.

## Apply the workflow patch (maintainer, once)

```bash
git fetch origin
git checkout fix/sicurezza-fase-3-supply-chain
git pull
git apply docs/security-phase-3/workflows.patch
git add .github/workflows/ci.yml .github/workflows/release.yml
git commit -m "ci(security): Phase 3 locked restore, credential and toolchain pinning, conditional signing"
git push
# after the patch is applied and pushed, remove this delivery folder:
git rm -r docs/security-phase-3
git commit -m "docs: remove Phase 3 workflow patch delivery folder"
git push
```

`ci.yml` and `release.yml` in this folder are the complete modified files, for review or manual
copying if the patch does not apply. The patch was generated against this branch head and both
files parse as YAML, but **no CI/release run has proven them**: treat the first CI run after
applying (and the first release) as the verification.

What the patch changes:

- **Locked restore** in CI and release for the test and CLI projects
  (`dotnet restore --locked-mode`, then `--no-restore`). The MAUI publish restore stays unlocked
  until `LogAnalyzer.Maui/packages.lock.json` is generated on Windows (see below).
- **`persist-credentials: false`** on every checkout, so the write token is not left in
  `.git/config` for build steps; release top-level permissions drop to `contents: read`, with
  write permissions only on the release job.
- **Toolchain pins:** runner images `windows-2025` / `ubuntu-24.04` / `macos-15` instead of
  `*-latest`; SDK taken from `global.json` (10.0.405, `rollForward: latestPatch`) instead of the
  floating `10.0.x`. Actions were already pinned by SHA. Not pinnable from here: the Inno Setup
  version preinstalled on the runner image (the workflow installs pinned 6.4.3 only when missing)
  and the MAUI workload version, which follows the SDK.
- **Release environment gate:** the release job declares `environment: release` (manual setup
  below).
- **Conditional Authenticode signing** of the published executables and the installer, active
  only when repository variable `CODE_SIGNING_ENABLED` is `true`; otherwise the release stays
  unsigned and the run warns loudly.

Note on required checks: this patch does not rename any job, so the `Protect main` ruleset
required checks (`test (windows-latest)`, `test (ubuntu-latest)`) still match — the matrix values
changed, not the job name... **careful:** the check name includes the matrix value, so after this
patch the checks become `test (windows-2025)` and `test (ubuntu-24.04)`. Update the ruleset
required checks to those two names in the same sitting, or PRs will wait forever for the old
checks.

## Manual GitHub settings (maintainer)

1. **Release approval environment:** Settings → Environments → New environment → `release` →
   enable *Required reviewers* and add yourself. Until this exists GitHub auto-creates the
   environment unprotected and the gate does nothing. With reviewers set, a tag push pauses the
   release job until you approve it in the Actions run.
2. **Dependabot:** the committed `.github/dependabot.yml` takes effect on merge to `main`;
   optionally enable *Dependabot alerts* and *security updates* in Settings → Code security.
3. **MAUI lock file (Windows, once):**
   `dotnet restore LogAnalyzer.Maui/LogAnalyzer.Maui.csproj --force-evaluate`, commit the
   generated `packages.lock.json`, delete the `RestorePackagesWithLockFile` opt-out in
   `LogAnalyzer.Maui.csproj`, and only then add `--locked-mode` to the MAUI publish restore.

## Code signing: options and costs (decision: maintainer)

**Decision 2026-12-30: purchase postponed.** The permanent guide — where to buy, secret
names and scope (environment secrets on `release`), rotation/revocation and the activation
checklist — is [`docs/code-signing.md`](../code-signing.md); it survives removal of this
patch delivery folder. Summary below kept for the patch context.

Prices checked 2026-12-30 against the sources below; they move, re-verify before buying.
Since June 2023 code-signing private keys must live in hardware (USB token or cloud HSM), so a
plain `.pfx` file certificate is no longer sold. Since 2024 EV certificates no longer bypass
SmartScreen reputation, so EV is only worth it if a customer or driver signing requires it.

| Option | Cost (checked 2026-12-30) | Notes |
|---|---|---|
| Azure Artifact Signing (ex Trusted Signing), Basic | USD 9.99/month, 5,000 signatures | Cheapest and CI-friendly, no token. Eligibility: organizations in the EU/US/UK and a few other regions; **individuals only in the US/Canada** — as an individual in Italy this likely does not qualify unless signing as a company. Needs an Azure subscription and identity validation. |
| Certum OV with cloud signing | about EUR 209/year | EU vendor, cloud key storage included; individuals and companies worldwide. |
| SSL.com OV | USD 129/year + token (USD 379) or cloud eSigner (from USD 20/month) | Cheap certificate, key storage extra. |
| Sectigo / DigiCert OV | from about USD 536/year (Sectigo 5-year) / USD 696/year (DigiCert) | Established CAs, token/cloud extra. |
| EV (any CA) | roughly USD 349–972/year + storage | No SmartScreen advantage anymore; only for contractual/driver needs. |
| Apple Developer Program | USD 99/year | Only relevant if macOS distribution moves beyond unsigned archives: covers Developer ID signing + notarization. Notarization also needs a macOS build/sign step; today the archives are cross-published unsigned, so this stays documented/manual. |

Sources: Azure retail pricing and eligibility summaries, vendor price pages, and comparisons
checked 2026-12-01 to 2026-12-26 —
<https://costgoat.com/compare/code-signing>,
<https://dawloom.com/blog/code-signing-certificate-cost/>,
<https://www.postquantumfield.com/blog/code-signing-certificates-compared/>.

### Wiring a certificate into the release (when one exists)

The workflow patch already contains the signing steps for a PFX-based flow. To enable:

1. Settings → Secrets and variables → Actions → Variables: `CODE_SIGNING_ENABLED` = `true`.
2. Secrets: `CODE_SIGNING_PFX_BASE64` (base64 of the `.pfx`) and `CODE_SIGNING_PFX_PASSWORD`.
   Note: with hardware/cloud key storage there is no exportable PFX; in that case replace the
   `signtool /f` invocation with the vendor's cloud signing tool/action (pin any third-party
   action by full SHA and review it first), keeping the `verify /pa` step.
3. First signed release: confirm the warning step disappears, `signtool verify` passes in the
   log, and Windows shows the publisher name on the installer. Expect SmartScreen to still warn
   until the new signature builds reputation.

Until then releases remain unsigned: the SHA256 hashes and the SLSA provenance attestation in
the release workflow are the integrity story, and the in-app updater stays pinned to this
repository (Phase 1).

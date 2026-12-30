# Code signing: where to buy, how to manage the secrets

- **Date:** 2026-12-30. Prices and eligibility checked on this date against the sources at the
  bottom; they move, re-verify before buying.
- **Decision (2026-12-30): purchase postponed.** Signing is not required for Phase 3 to deliver
  value: lock files, Dependabot, source mapping, reduced workflow permissions, the release
  environment gate and the WebView2 bootstrapper verification stand on their own. The release
  workflow patch (`docs/security-phase-3/`) already contains a conditional signing step that
  stays inactive, with a loud warning, until the variable and secrets below exist. This document
  records where to buy and how to wire the secrets so the decision can be reopened without
  redoing the research.
- **Maintainer profile assumed:** individual developer in Italy, small distribution, winget
  channel pending, no company entity used for signing.

## What signing buys (and what it does not)

- Windows shows a verified publisher name on the installer instead of "unknown publisher", and
  the signature builds SmartScreen reputation over downloads. A brand-new certificate still
  warns at first; reputation accrues per certificate/publisher, so changing CA or publisher name
  resets much of it.
- Anyone can verify the installer really comes from the publisher and was not modified after
  signing, including copies redistributed outside GitHub. Today the integrity story is the
  SHA256 hashes and provenance attestation in the release workflow plus the in-app updater pinned
  to this repository (Phase 1); that covers the update channel, not a file passed around.
- Signing does not change code security, the NuGet supply chain, or winget acceptance (it helps
  perceived trust, it is not a winget requirement).
- Since June 2023 the private key of a publicly trusted code-signing certificate must live in
  hardware: a USB token or a cloud HSM. A plain exportable `.pfx` file is no longer sold. This
  matters for CI: token-based certificates cannot sign in GitHub Actions; cloud signing can.
- Since March 2026 a single publicly trusted code-signing certificate is valid for at most
  about 460 days, so multi-year products mean a service term with periodic reissue, not one
  long-lived certificate. Budget for an annual renewal/reissue rhythm.
- Since 2024 EV certificates no longer bypass SmartScreen reputation. EV is only worth it for
  contractual or driver-signing requirements, neither of which applies here.

## Options

| Option | Cost (checked 2026-12-30) | Eligibility / identity | Key storage and CI |
|---|---|---|---|
| **SignPath Foundation** (free OSS program) | Free | Open-source projects: OSI-approved license, public repository, automated CI builds, active maintenance, manual approval per release; acceptance is discretionary and reputation is reviewed. Certificate is issued to the Foundation, not to the maintainer name. | Cloud service; GitHub Action submits the unsigned artifact and returns it signed. Needs an API token secret. |
| **Certum Open Source Code Signing, in the cloud** | EUR 49/year (card set EUR 69; activation code EUR 25 if a cryptoCertum card is already owned) | Individuals publishing open-source software; certificate subject is prefixed "Open Source Developer" plus the verified personal name. Verify the current license/commercial-use terms against how AlyCE is distributed before buying. | SimplySign cloud HSM included; signing approved via mobile app / TOTP, usable from CI with the vendor tooling. |
| **Certum Standard (OV) Code Signing, in the cloud** | EUR 209/year; about EUR 159.50/year on a 2-year term, EUR 139.67/year on a 3-year term (reissues within the term) | Individuals and companies worldwide; verified personal or organization name, no open-source restriction. | SimplySign cloud HSM included. |
| **SSL.com OV/IV** | USD 129/year certificate **plus** key storage: YubiKey FIPS token USD 379 one-time, or eSigner cloud from USD 20/month (USD 180/year tier 1, 240 signings/year) | Individuals (IV) and organizations (OV). | Token does not work in CI; eSigner cloud API does. Realistic CI total about USD 309/year. |
| **Azure Artifact Signing** (formerly Trusted Signing), Basic | USD 9.99/month (USD 119.88/year), 5,000 signatures/month, paid Azure subscription required (no free/trial) | **Not eligible as an individual in Italy:** organizations in the US, Canada, EU, UK and a few other regions qualify; individual developers only in the US and Canada. Revisit only if signing as a company, or if Microsoft extends individual eligibility. | Microsoft cloud HSM, excellent CI integration, short-lived certificates, identity validation takes days. |
| **Sectigo / DigiCert / GlobalSign OV** | From roughly USD 529-696/year plus token/cloud | Individuals with some CAs, organizations with all. | Token or vendor cloud (e.g. DigiCert KeyLocker, extra). No advantage here over Certum/SSL.com. |
| **EV (any CA)** | Roughly USD 349-972/year plus storage; SSL.com EV eSigner from USD 900/year | Organizations; stricter validation. | Cloud or token. No SmartScreen advantage since 2024; skip. |
| **Apple Developer Program** | USD 99/year | Individual or organization. | Only relevant if macOS distribution moves beyond unsigned archives to Developer ID signing + notarization, which also needs a macOS sign/notarize step. Separate decision. |

Where to buy, when the time comes:

- SignPath Foundation: apply through the SignPath open-source program page (signpath.org);
  prepare the repository URL, license, project description and release process.
- Certum: the Certum shop (shop.certum.eu), "Open Source Code Signing" or "Standard Code
  Signing in the Cloud" product; identity documents per their code-signing verification
  instructions.
- SSL.com: the SSL.com store, OV/IV code signing certificate plus eSigner subscription if CI
  signing is wanted.
- Azure: only via a company entity; create a paid Azure subscription, an Artifact Signing
  account and a Public Trust certificate profile after identity validation.

Identity validation, all routes: government ID for an individual; for an organization also
business registration/tax records and domain control. Expect days, not minutes. The validated
legal name is what Windows shows as publisher, so decide the exact name before ordering.

## Recommendation for this project

1. **First try SignPath Foundation (free)** if the project license and distribution model meet
   the OSS conditions: zero cost, cloud CI signing, and a certificate with accrued reputation.
   Trade-offs: publisher name is the Foundation's, every release needs manual approval in
   SignPath, and acceptance is not guaranteed for a young project.
2. **Otherwise Certum Open Source in the cloud (EUR 49/year)** if its terms fit AlyCE's
   licensing, else **Certum Standard in the cloud (EUR 209/year, less on multi-year terms)**:
   EU vendor, euro pricing, cloud key storage included, individual-friendly.
3. Skip EV, skip token-only offers (useless in CI), and skip Azure until eligibility changes or
   signing moves to a company.

Triggers to reopen the postponed decision: direct-download volume grows; users report
SmartScreen friction; winget or another channel starts valuing signed installers; a company
entity becomes the publisher; Microsoft extends Artifact Signing to EU individuals.

## Secrets: names, scope, and where they live

The workflow patch already reads exactly these names; do not invent others without updating the
workflow in the same change:

| Kind | Name | Value |
|---|---|---|
| Repository **variable** | `CODE_SIGNING_ENABLED` | `true` to activate the signing steps; anything else keeps releases unsigned with a warning. A variable, not a secret: it is not sensitive and must be readable in `if:` conditions. |
| **Secret** | `CODE_SIGNING_PFX_BASE64` | Base64 of the `.pfx` file, only for a PFX-based flow (see the cloud caveat below). |
| **Secret** | `CODE_SIGNING_PFX_PASSWORD` | Password of that `.pfx`. |

Cloud caveat: with SimplySign, eSigner, SignPath or Azure there is **no exportable PFX**; the
key never leaves the vendor HSM. In that case the `signtool /f` step in the patch is replaced by
the vendor's signing tool/action (pin any third-party action by full commit SHA and review it
first), and the secrets become the vendor credentials instead, for example a SignPath API token
(`SIGNPATH_API_TOKEN`) plus organization/project/policy identifiers as variables, an eSigner
username/password/TOTP seed, or Azure service-principal/OIDC federation (prefer OIDC over a
stored client secret). Keep the `signtool verify /pa` step and the timestamping either way.

### Repository secrets vs environment secrets

- **Repository secrets** (Settings → Secrets and variables → Actions → Secrets) are readable by
  every job in every workflow of the repository, including workflows on any branch. Convenient,
  widest blast radius.
- **Environment secrets** (Settings → Environments → `release` → Environment secrets) are
  readable only by jobs that declare `environment: release`, and only after the environment's
  protection rules pass. The release job in the patch already declares `environment: release`,
  so **store the signing secrets as environment secrets on `release`**, not as repository
  secrets. On a name clash the environment value wins.
- Pair them with protection rules on the `release` environment: required reviewers (yourself),
  and deployment branch/tag rules restricted to release tags, so a workflow on an arbitrary
  branch cannot reach the signing secrets even if it names the environment.
- `CODE_SIGNING_ENABLED` can stay a repository variable; if it should also be gated, an
  environment variable of the same name works for the release job.

### How to create and rotate them

1. Generate the value locally or in the vendor console; never paste it into chat, issues, or
   commits. For a PFX flow: export the `.pfx` with a strong unique password, then base64-encode
   it (`[Convert]::ToBase64String([IO.File]::ReadAllBytes('cert.pfx'))` in PowerShell, or
   `base64 -w0 cert.pfx` on Linux/macOS) and copy the result straight into the GitHub form.
2. In GitHub: repository **Settings → Environments → `release` → Add secret**, name exactly as
   in the table, paste the value, save. GitHub encrypts secrets at rest and never shows them
   again; to change one, overwrite it with the new value.
3. Set the variable last: **Settings → Secrets and variables → Actions → Variables →
   `CODE_SIGNING_ENABLED` = `true`**, only after the secrets exist and a test signing worked.
4. Rotation: on certificate renewal/reissue, vendor credential change, suspected exposure, or
   maintainer change, create the new credential at the vendor, overwrite the GitHub secret, run
   a release or a manual test workflow, then revoke/delete the old credential at the vendor.
   Calendar the certificate expiry (max ~460 days) and the cloud subscription renewal; an
   expired certificate or lapsed cloud plan fails signing, and the conditional step must fail
   the release loudly rather than silently ship unsigned once signing is enabled.
5. Timestamping: the patch signs with `/tr http://timestamp.digicert.com /td SHA256`, so
   signatures remain valid after the certificate expires. Keep an RFC 3161 timestamp server in
   whatever replaces the step; never sign without a timestamp.
6. Revocation: if a key or token is compromised, revoke the certificate at the CA immediately,
   delete the GitHub secrets, set `CODE_SIGNING_ENABLED` back to `false`, and publish a new
   release signed with a fresh certificate; timestamped signatures made before revocation
   generally stay valid, which is why the compromise time matters.

### Never do this

- Never commit a `.pfx`, token seed, API token or password to the repository, even "temporarily"
  or base64-encoded: git history is forever and this repository is public.
- Never echo secrets in workflow logs or write them to artifacts; GitHub masks known secret
  values, but transformed copies (split, re-encoded) are not masked. Pass secrets via `env:`,
  not as command-line arguments where possible.
- Never reuse the signing password elsewhere, and never store the only copy of a credential in
  GitHub: keep the vendor account recovery and, for a PFX, an offline encrypted backup under
  maintainer control.
- Never let a third-party action touch the signing secrets unless it is pinned by full SHA and
  its code has been reviewed.

### Verifying a signature

```powershell
signtool verify /pa /v .\AlyCE-LogAnalyzer-Setup-x.y.z.exe
Get-AuthenticodeSignature .\AlyCE-LogAnalyzer-Setup-x.y.z.exe | Format-List Status, SignerCertificate, TimeStamperCertificate
```

Expect `Status: Valid`, the expected publisher name, and a timestamp countersignature. Also
open the file properties → Digital Signatures tab on a clean Windows machine and confirm the
installer shows the publisher instead of "unknown publisher". SmartScreen may still warn until
reputation accrues; that is normal for a new certificate.

## Activation checklist (when a service is bought)

1. Confirm eligibility and publisher name; complete identity validation with the vendor.
2. Create the cloud signing credential (SimplySign / eSigner / SignPath project / Azure profile)
   and test-sign a throwaway executable locally or in a manual workflow run.
3. Create/confirm the GitHub `release` environment with required reviewers and tag rules.
4. Add the signing secrets as **environment secrets** on `release` (names above, or the vendor
   equivalents if the step is replaced); keep `CODE_SIGNING_ENABLED` unset/`false` for now.
5. If the vendor is cloud-based, update the signing step in the workflow to the vendor tool,
   pinned by SHA, keeping timestamping and `verify /pa`; review that change like code.
6. Set `CODE_SIGNING_ENABLED=true`, cut a release, approve the environment gate, and confirm in
   the run log that signing and verification passed and the unsigned warning is gone.
7. Verify the published installer signature (commands above) and the publisher name in Windows;
   note the certificate expiry and renewal dates in the release calendar.
8. Update this document with the chosen vendor, publisher name and renewal date (no secrets).

## Sources (checked 2026-12-30)

- Microsoft, code signing options for Windows app developers (Azure Artifact Signing price and
  eligibility: organizations US/Canada/EU/UK, individuals US/Canada only):
  <https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options>
- Certum shop, Open Source Code Signing (EUR 25 code; cloud and set variants, "Open Source
  Developer" subject prefix, 459-day cap): <https://shop.certum.eu/open-source-code-signing-code.html>
- SSL.com, eSigner pricing (OV/IV tiers from USD 20/month, EV from USD 100/month, FIPS/cloud
  key-storage requirement, 458-day cap): <https://www.ssl.com/guide/esigner-pricing-for-code-signing/>
- Price comparisons checked December 2026 for Certum Standard cloud (EUR 209/year), SSL.com OV
  (USD 129/year + USD 379 token or eSigner), Sectigo/DigiCert/GlobalSign ranges:
  <https://costgoat.com/compare/code-signing>,
  <https://my-ssl.com/learn/code-signing-certificate-price>,
  <https://onesign.global/blog/industry-news/code-signing-certificate-prices-2026/>
- SignPath Foundation free OSS program conditions as summarized by projects applying in 2026
  (OSI license, public repo, CI builds, manual approval); confirm current terms at signpath.org
  before applying.

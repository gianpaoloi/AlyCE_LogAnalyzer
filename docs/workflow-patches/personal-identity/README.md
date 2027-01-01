# Workflow patch: personal winget identity

The connected GitHub route cannot push `.github/workflows/` changes. Apply this patch locally on `fix/identita-personale`, commit and push it, then remove this delivery folder in the same commit:

```bash
git checkout fix/identita-personale
git apply docs/workflow-patches/personal-identity/release-winget-identity.patch
git rm -r docs/workflow-patches/personal-identity
git commit -am "ci: use personal winget package identity in release notes"
git push
```

`release.yml` beside this README is the complete modified workflow file for comparison. The change is unverified in CI until applied and the next release workflow run completes.

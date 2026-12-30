## Summary

<!-- Briefly describe what this Pull Request changes and why. -->

- Related issue: <!-- #123 or N/A -->

## Verification

<!-- Describe how you tested this change. -->

## Mandatory Checklist

- [ ] **DCO 1.1 & inbound=outbound license**: Every commit includes a `Signed-off-by:` line (`git commit -s`) certifying the [Developer Certificate of Origin 1.1](https://developercertificate.org/) using a privacy-safe email (recommended: GitHub `noreply`), and my contribution is licensed under **GNU AGPL-3.0** (see [CONTRIBUTING.md](CONTRIBUTING.md)).
- [ ] **Original work & IP/privacy hygiene**: Zero `.p4k` files, zero CIG copyrighted assets, zero Microsoft font files, zero secrets (`*.local.json`, `.env`, keys, passphrases), zero `Client ID`s, and zero raw captures (`.apreplay`, `.jsonl`).
- [ ] **Agent invariants preserved**: `.NET 10 LTS` (`AllowUnsafeBlocks=false`, `TreatWarningsAsErrors=true`), zero third-party NuGet packages, zero admin/UAC rights, zero `Registry.*`, zero memory reading/hooks, strictly read-only gRPC (`TelemetryStream` & `ListTriggerableActions` only).
- [ ] **Verification script passed**: `powershell -ExecutionPolicy Bypass -File .\scripts\verify_agent.ps1 -Profile public-local` passed cleanly.

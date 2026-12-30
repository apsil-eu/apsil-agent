# Contributing to Apsil Agent

Thank you for your interest in **[Apsil Agent](https://github.com/apsil-eu/apsil-agent)** (`https://apsil.eu`).

---

## Licensing: DCO 1.1 & Inbound = Outbound (`GNU AGPL-3.0`)

Apsil Agent uses the **Developer Certificate of Origin (DCO) 1.1** together with **inbound = outbound** licensing — **no manual CLA**, **no copyright assignment**, and **no commercial dual-licensing**.

- **License**: Source code and bundled OCR inference weights (`models/ocr_mini_cnn_*.bin`) are licensed under **GNU AGPL-3.0** (see [LICENSE](LICENSE)). By submitting a Pull Request, you agree that your contribution is licensed under the same outbound **GNU AGPL-3.0** license as the repository.
- **Sign-off required (`git commit -s`)**: Every commit in your Pull Request must include a `Signed-off-by:` trailer certifying the **[Developer Certificate of Origin 1.1](https://developercertificate.org/)** — confirming that you created the contribution yourself (or have the right to submit it under the project's open-source license) and that it may be publicly redistributed with your attribution.
- **Use a privacy-safe GitHub `noreply` email**: configure Git with your GitHub `noreply` address before committing:

```bash
git config user.name "Your Handle"
git config user.email "123456+your-handle@users.noreply.github.com"
git commit -s -m "fix: concise description of your change"
```

Example commit trailer:

```text
Signed-off-by: Your Handle <123456+your-handle@users.noreply.github.com>
```

You retain copyright in your own contributions and receive attribution in Git history.

---

## Anti-IP-Contamination & Privacy Rules (Mandatory)

Pull Requests violating any of the rules below will be closed immediately:

- **Zero `.p4k` assets or game dumps**: never submit extracted game archives, game meshes, textures, audio, or copyrighted CIG assets.
- **Zero copyrighted third-party code or Microsoft font files**: bundled fonts must remain SIL OFL 1.1 only; OCR code must preserve the independent `Windows.Media.Ocr` fallback (Gate G7).
- **Zero secrets or player identifiers**: never include `*.local.json`, `.env`, private keys, gRPC passphrases, tokens, raw `.apreplay` / `.jsonl` captures, or screenshots showing a Star Citizen `Client ID` or `USER.cfg` secrets.
- **Zero references to private repositories** or non-public laboratory modules.

---

## Technical Invariants

Every change to `apsil-agent` must preserve these non-negotiable guarantees:

- **Runtime & build**: `.NET 10 LTS` (`net10.0-windows10.0.19041.0` x64), `AllowUnsafeBlocks=false`, `TreatWarningsAsErrors=true`, and **zero third-party NuGet packages**.
- **Zero elevated privileges**: zero administrator/UAC rights and zero Windows Registry writes (`Registry.*`).
- **Zero memory reading or injection**: no `OpenProcess`, `ReadProcessMemory`, `WriteProcessMemory`, `VirtualAllocEx`, `CreateRemoteThread`, `SetWindowsHookEx`, or DirectX/Vulkan hooks.
- **Strictly read-only gRPC**: allowlist restricted to `TelemetryStream` and `ListTriggerableActions` only — never call `TriggerGameAction`.
- **Passive local defaults**: `SoloHud` and `Audio` remain local, passive, and disabled by default (`Enabled = false`); `OcrShareExporter` exports OCR data only (zero gRPC bytes, zero IDs).

---

## Checks Before Opening a Pull Request

Run the full `public-local` verification gate on Windows PowerShell 5.1 (or `pwsh`):

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\verify_agent.ps1 -Profile public-local
```

This checks static source isolation, forbidden Windows APIs, clean 0-warning build, unit tests, binary symbol hygiene, and `--print-capabilities`.

---

## Security & Support

- **Security vulnerabilities**: do **not** open a public issue. Report privately to `contact@apsil.eu` (subject: `[INCIDENT-SEC]`) or via GitHub Private Vulnerability Reporting — see [SECURITY.md](SECURITY.md).
- **Questions & discussion**: join [Discord](https://discord.gg/XgQJ6UKEfp) or write to `contact@apsil.eu`.

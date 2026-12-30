# Apsil Agent

[![Apsil — Free 3D Replay & Telemetry Analyzer for Star Citizen](https://apsil.eu/assets/og-preview-1200x630.png)](https://apsil.eu/)

**Local Windows recorder and passive HUD companion for [Apsil](https://apsil.eu/) — replay Star Citizen dogfights, Star Marine breaches, and races in 3D without uploading your data.**

[Website (`apsil.eu`)](https://apsil.eu/) · [Replay Viewer (`replay.apsil.eu`)](https://replay.apsil.eu/) · [Security & Trust Center](https://apsil.eu/security.html) · [Quickstart](QUICKSTART.md) · [Discord](https://discord.gg/XgQJ6UKEfp) · [`apsil-web`](https://github.com/apsil-eu/apsil-web) · [`apsil-contracts`](https://github.com/apsil-eu/apsil-contracts)

> **Beta (`0.9.x`) Notice:** Verified against **Star Citizen `5.0.4`** using the official [`cig-oss/starcitizen-sdk`](https://github.com/cig-oss/starcitizen-sdk) (tag `sc-5.0.4`, commit `6142464d`). Apsil is a solo-maintained open-source community project with best-effort compatibility as the game updates.

---

## What It Does

Apsil Agent runs quietly alongside Star Citizen on Windows 10/11 (x64) with **zero administrator rights** and saves compact, replayable `.apreplay` flight logs directly on your machine:

- **Passive HUD capture + read-only gRPC telemetry**: reads `r_DisplayInfo = 3` coordinates with an embedded offline OCR engine (fast Mini-CNN CTC with automatic `Windows.Media.Ocr` fallback) and optionally merges ship/combat telemetry from the official read-only CIG Telemetry SDK (`TelemetryStream` & `ListTriggerableActions` only).
- **Compact local `.apreplay` recordings**: delta-compressed binary sessions (`APREPLAY` v1..v6) ready to drag-and-drop into [replay.apsil.eu](https://replay.apsil.eu/) alongside optional OBS/MP4/MKV video sync.
- **Privacy by default**: no telemetry leaves your PC. Local recordings null out `client_id`, `shard_id`, and `shard_name` by default and replace your in-game handle with a configurable local alias (`"Pilot"`). Local passphrases and optional tokens are encrypted via Windows DPAPI (`CurrentUser`).
- **Optional local passive tools (disabled by default)**:
  - **Solo HUD & Audio**: 100% local, click-through overlay (including racing bank/turn telemetry) and local PCM audio alerts (`Enabled = false` by default, zero network traffic, zero simulated game input).
  - **OCR-only share export**: voluntary post-session `.share.apreplay` export derived strictly from `r_DisplayInfo` OCR (zero gRPC bytes, zero identifiers).
  - **Dual-PC LAN / Tailscale support**: allows private LAN (RFC 1918), IPv6 ULA, link-local, and Tailscale/CGNAT (`100.64.0.0/10`) hosts with single-resolution anti-DNS-rebinding checks; blocks all public routable IPs.
- **Accessible UI**: Carbone & Amber avionics theme, Okabe-Ito colorblind mode, English / French interface, and 1-click redacted diagnostic export for bug reports.

---

## Quickstart

See **[QUICKSTART.md](QUICKSTART.md)** for full step-by-step instructions. The short version:

1. **Install [`.NET 10 Desktop Runtime (x64)`](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)** (or run `winget install Microsoft.DotNet.DesktopRuntime.10`).
2. **Download the latest `ApsilAgent_v*.zip`** (framework-dependent archive) from [GitHub Releases](https://github.com/apsil-eu/apsil-agent/releases) and verify its SHA-256 checksum.
3. **Extract the entire ZIP** into a writable folder (for example `%LOCALAPPDATA%\Programs\ApsilAgent\`) — do not run `ApsilAgent.exe` directly from inside the archive.
4. **Launch `ApsilAgent.exe`** (no admin/UAC prompt). Use the Pre-Flight drawer to enable `r_DisplayInfo = 3`, set Star Citizen to **Borderless Windowed**, and optionally enable read-only **Game Telemetry** (keep **Actions** disabled).
5. **Drag and drop** your recorded `.apreplay` file into **[https://replay.apsil.eu/](https://replay.apsil.eu/)**.

*(Winget package distribution is planned post-launch once merged into `microsoft/winget-pkgs`.)*

---

## Non-Goals

Apsil Agent intentionally refuses to cross these lines:

- **No memory reading or process injection**: zero `OpenProcess`, `ReadProcessMemory`, `WriteProcessMemory`, DLL injection, or DirectX/Vulkan hooks on `StarCitizen.exe`.
- **No automated gameplay or macros**: strictly read-only gRPC (`TelemetryStream` and `ListTriggerableActions` only); `TriggerGameAction` is never compiled or called.
- **No `.p4k` extraction**: never reads, unpacks, or redistributes game data archives.
- **No elevated privileges or system pollution**: zero admin/UAC rights, zero Windows Registry writes (`Registry.*`), zero `unsafe` blocks, zero third-party NuGet dependencies.
- **No monetization or paid tiers**: 100% free and self-funded — no ads, no sponsors, no paywalls, and no active or planned donations.
- **No 24/7 commercial SLA**: solo-maintained open-source tool (security issues affecting the SDK or users are triaged and notified within 24 hours per [SECURITY.md](SECURITY.md)).

---

## Build from Source & Verify

Requires Windows 10/11 (x64) and the **.NET 10 SDK** (`net10.0-windows10.0.19041.0`, zero external NuGet packages, `AllowUnsafeBlocks=false`, `TreatWarningsAsErrors=true`):

```powershell
# Full public-local verification gate (static audit, build, unit tests, binary scan, capabilities)
powershell -ExecutionPolicy Bypass -File .\scripts\verify_agent.ps1 -Profile public-local

# Build and package the reproducible release ZIP + SHA-256
powershell -ExecutionPolicy Bypass -File .\scripts\verify_agent.ps1 -Profile public-local -Package

# Individual commands
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Profile public-local
powershell -ExecutionPolicy Bypass -File .\run_tests.ps1 -Profile public-local
powershell -ExecutionPolicy Bypass -File .\package_release.ps1
```

Expected capability output from `ApsilAgent.exe --print-capabilities`:

```text
ApsilAgent profile=public-local extensions=0 liveRelay=False
```

---

## Related Repositories

| Repository | Purpose | License |
|---|---|---|
| [`apsil-eu/apsil-agent`](https://github.com/apsil-eu/apsil-agent) | Windows `.NET 10 LTS` local telemetry & OCR recorder | `GNU AGPL-3.0` |
| [`apsil-eu/apsil-web`](https://github.com/apsil-eu/apsil-web) | 3D/2D Replay Viewer, static landing site, optional Portal & `.NET 10` API | `GNU AGPL-3.0` (Tier 1 pack: `MIT`) |
| [`apsil-eu/apsil-contracts`](https://github.com/apsil-eu/apsil-contracts) | Binary/JSON schemas, SDK `.proto` definitions, design tokens & fonts | `MIT` + `SIL OFL 1.1` |

---

## License, Contributing & Independence

- **License**: Apsil Agent source code and bundled OCR inference weights (`models/ocr_mini_cnn_v1.bin`, `models/ocr_mini_cnn_v4.bin`) are licensed under **GNU AGPL-3.0** (see [LICENSE](LICENSE), [NOTICE.md](NOTICE.md), and [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md)). Bundled fonts (`fonts/OFL.txt`: Chakra Petch, IBM Plex Sans, IBM Plex Mono) are licensed under **SIL OFL 1.1**. No Microsoft font files are redistributed, and the `Windows.Media.Ocr` fallback operates independently without `.bin` weight files.
- **Contributing**: Contributions use **Developer Certificate of Origin (DCO 1.1, `Signed-off-by:`)** with **inbound=outbound `GNU AGPL-3.0`** licensing (no manual CLA, no commercial dual-licensing). See [CONTRIBUTING.md](CONTRIBUTING.md).
- **Independence**: Apsil (`apsil.eu`) is an independent, unofficial, **100% self-funded** community project. It is not affiliated with, endorsed by, sponsored by, or supported by Roberts Space Industries (RSI) or Cloud Imperium Games (CIG). Contact: `contact@apsil.eu`.

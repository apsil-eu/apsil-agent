# Apsil Agent — Quickstart

Get from download to your first 3D Star Citizen replay in under 5 minutes.

> **Beta (`0.9.x`) Notice:** Verified against **Star Citizen `5.0.4`** (`cig-oss/starcitizen-sdk` tag `sc-5.0.4`, commit `6142464d`). Best-effort compatibility as the game updates.

---

## 1. Requirements

- **OS**: Windows 10 or Windows 11 (64-bit, `10.0.19041.0` or newer) on a standard user account — **zero administrator/UAC rights required**.
- **Runtime**: **[.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)** (required because release archives are framework-dependent).
  - Direct download: visit [dotnet.microsoft.com/en-us/download/dotnet/10.0](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and choose **.NET Desktop Runtime → Windows x64**.
  - Or install via Winget:
    ```powershell
    winget install Microsoft.DotNet.DesktopRuntime.10
    ```
- **Safety guarantee**: zero memory reading, zero DLL injection, zero DirectX/Vulkan hooks, zero Windows Registry writes, and strictly read-only gRPC.

---

## 2. Install & Upgrade (GitHub Release ZIP)

The official Day-1 installation method is the portable/framework-dependent **GitHub Release ZIP**:

1. **Download** the latest `ApsilAgent_vX.Y.Z.zip` (and its `.sha256` file) from **[GitHub Releases](https://github.com/apsil-eu/apsil-agent/releases)**.
2. **Verify the SHA-256 checksum** in PowerShell before extracting:
   ```powershell
   Get-FileHash .\ApsilAgent_vX.Y.Z.zip -Algorithm SHA256
   ```
   Compare the output against the release's `.sha256` file or the checksum published on [apsil.eu/security.html](https://apsil.eu/security.html).
3. **Extract the entire ZIP** into a regular writable folder (for example `%LOCALAPPDATA%\Programs\ApsilAgent\` or `C:\Apps\ApsilAgent\`).
   - Do **not** launch `ApsilAgent.exe` from inside the ZIP preview window.
   - A quick offline reference (`README_START.txt`) is included inside the archive.
4. **Run `ApsilAgent.exe`**.
   - **Windows SmartScreen note**: until Authenticode code signing is enabled for this open-source build, Windows Defender SmartScreen may display *"Windows protected your PC"* on first launch. Once you have verified the official SHA-256 checksum above, click **More info → Run anyway**.
5. **To upgrade later**: close Apsil Agent and overwrite the folder with the contents of the newer `ApsilAgent_v*.zip`. Your settings and recorded replays live outside the application folder by default and are preserved automatically.

> **Winget status**: A Winget package (`Apsil.ApsilAgent`) is **planned post-launch** once submitted and merged into `microsoft/winget-pkgs`. Until then, use the GitHub Release ZIP above.

---

## 3. Storage Locations

| Mode | Configuration (`client.local.json`, etc.) | Recorded Replays (`.apreplay`) |
|---|---|---|
| **Standard (default)** | `%LOCALAPPDATA%\ApsilAgent\` | `Documents\ApsilAgent\captures\` |
| **Portable (opt-in)** | `<app folder>\config\` | `<app folder>\captures\` |

To enable **portable mode**, create an empty file named **`portable.flag`** next to `ApsilAgent.exe` before launching.

---

## 4. Configure Star Citizen

1. **Display mode**: in Star Citizen, open **Options → Graphics** and set Window Mode to **Borderless** (Borderless Windowed).
2. **Enable `r_DisplayInfo = 3`**:
   - Open Apsil Agent and click **Enable r_DisplayInfo = 3** in the Pre-Flight drawer (or **Settings**). An automatic `USER.cfg.bak` backup is created first.
   - Or manually add `r_DisplayInfo = 3` to `StarCitizen\<CHANNEL>\USER.cfg`.
3. **(Optional, strongly recommended) Read-only gRPC ship & combat telemetry**:
   - In Star Citizen, open **Options → Comms, FOIP & Head Tracking**.
   - Enable **Game Telemetry** and **Game Telemetry Debug Info**.
   - Leave **Actions** **disabled** (Apsil is strictly read-only and never invokes game actions).
   - Copy your local telemetry passphrase and paste it into Apsil Agent (encrypted locally with Windows DPAPI `CurrentUser`).

---

## 5. Watch Your Replay in 3D

1. Open **[https://replay.apsil.eu/](https://replay.apsil.eu/)** in your browser.
2. Drag and drop any recorded `.apreplay` file — or an entire 1-drop session folder containing an `.apreplay` and a local OBS `.mp4`/`.mkv` video — directly onto the page.
3. Everything runs **100% locally in your browser** (`CSP connect-src 'none'`, zero file uploads).

---

## 6. Dual-PC Setup (LAN / Tailscale) & Local Privacy

- **Allowed gRPC hosts**: loopback (`127.0.0.1`, `::1`, `localhost`), private RFC 1918 LAN (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`), IPv6 ULA (`fc00::/7`), **Tailscale / CGNAT (`100.64.0.0/10`)**, and link-local (`169.254.0.0/16`, `fe80::/10`). All public routable IP addresses are blocked, and DNS hostnames are resolved and validated once before connecting (anti-DNS-rebinding).
- **Network security**: Star Citizen's local `h2c` telemetry stream (default TCP `2942`) is **unencrypted** — use it only on a trusted private LAN or encrypted private tunnel (such as Tailscale) and **never** expose port `2942` to the public Internet.
- **Local disk privacy**: by default, `client_id`, `shard_id`, and `shard_name` are written as `null` in local `.apreplay`/`.jsonl` files, and your in-game handle is replaced with `Output.LocalPlayerAlias` (default `"Pilot"`, editable in **Settings**).
- **Optional modules**: `SoloHud` and `Audio` are local, passive, and disabled by default (`Enabled = false`). Network clock sync (SNTP / `api.apsil.eu/time`) is also disabled by default.

---

## 7. Troubleshooting & Diagnostics

- **Missing runtime**: if the app prompts for `.NET Desktop Runtime`, verify you installed the **x64 Desktop Runtime** (not the Console Runtime or x86/ARM64 build).
- **OCR not locking**: check that Star Citizen is in **Borderless Windowed** mode and `r_DisplayInfo = 3` is visible in the top-right corner.
- **Reporting a bug**: open the **Debug** tab inside Apsil Agent and click **Export diagnostic** to generate a redacted report (zero secrets, zero passphrases, zero raw captures), then open an issue on [GitHub Issues](https://github.com/apsil-eu/apsil-agent/issues) — **never paste your `Client ID`, `USER.cfg` secrets, or passphrase**.
- **Community help**: join the [Apsil Discord](https://discord.gg/XgQJ6UKEfp) or email `contact@apsil.eu`.

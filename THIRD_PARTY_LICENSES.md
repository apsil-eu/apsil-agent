# Licences tierces et inventaire / Third-Party Licenses & Inventory — Apsil Agent (`apsil.eu`)

---

## Français

Ce document inventorie les composants, polices, définitions de protocole, poids OCR et outils liés à **Apsil Agent** (`https://github.com/apsil-eu/apsil-agent`). Il complète [LICENSE](LICENSE) (**GNU AGPL-3.0** + notice `cig-oss/starcitizen-sdk`), [CONTRIBUTING.md](CONTRIBUTING.md) et [NOTICE.md](NOTICE.md).

### 1. Runtime Agent Windows (0 package NuGet externe)
- **`.NET 10 LTS`** (`net10.0-windows10.0.19041.0` x64, `AllowUnsafeBlocks=false`, `TreatWarningsAsErrors=true`), **0 package NuGet externe**.
- APIs système Windows : Win32 GDI/User32, Windows DPAPI (`crypt32.dll`), Windows Graphics Capture (`WGC`) et WinRT `Windows.Media.Ocr` (soumises au contrat EULA Windows de Microsoft).
- **Zéro asset `.p4k`** extrait de *Star Citizen*.
- Modules locaux passifs inclus en `public-local` : `OcrShareExporter` (export OCR seul), `SoloHud` (désactivé par défaut), `Audio` PCM (désactivé par défaut).

### 2. Protocole & Schémas Star Citizen (`cig-oss/starcitizen-sdk`)
- Référence officielle : tag **`sc-5.0.4`** (commit `6142464d`), `https://github.com/cig-oss/starcitizen-sdk`, resynchronisée dans `https://github.com/apsil-eu/apsil-contracts` (licence **MIT + SIL OFL 1.1**).
- Licence applicable : *Star Citizen Developer Terms and Licence* (usage gratuit et non commercial, 100 % autofinancé, zéro collecte de dons active ni prévue, non-affiliation obligatoire).
- Allowlist gRPC strictement lecture seule : `TelemetryStream` et `ListTriggerableActions` uniquement.

### 3. Polices SIL Open Font License 1.1
- Polices desktop officielles non modifiées embarquées dans `fonts/` (**6 `.ttf`** : `ChakraPetch-{SemiBold,Bold}.ttf`, `IBMPlexSans-{Regular,SemiBold}.ttf`, `IBMPlexMono-{Regular,SemiBold}.ttf`) avec notice obligatoire `fonts/OFL.txt` :
  - **Chakra Petch** : `Copyright 2018 The Chakra Petch Project Authors`
  - **IBM Plex Sans** & **IBM Plex Mono** : `Copyright © 2017-2018 IBM Corp.` (`Reserved Font Name "Plex"`)
  - Licence : **SIL Open Font License 1.1**.

### 4. Poids OCR `models/ocr_mini_cnn_*.bin` (Gate G7)
- `models/ocr_mini_cnn_v4.bin` (défaut `H=24`) et `models/ocr_mini_cnn_v1.bin` (repli `v3`).
- Licence : **GNU AGPL-3.0** (même licence que le code applicatif ; le pipeline d'entraînement hors-ligne reste privé).
- **Gate G7** : aucun fichier de police Microsoft (`.ttf` / `.otf`) n'est inclus ni redistribué ; les jeux d'entraînement internes ne sont pas redistribuables. Un moteur de repli indépendant `Windows.Media.Ocr` est disponible sans ces fichiers de poids.
- Entraînement offline (non distribué, hors dépôt public) : **PyTorch** (BSD-3-Clause), **NumPy** (BSD-3-Clause), **Pillow** (HPND / MIT-CMU), **Python 3.x** (PSF License).

### 5. Synchronisation d'horloge (opt-in)
- **SNTP (opt-in, désactivé par défaut)** : `time.cloudflare.com:123` (UDP 123 lecture seule).
- **Endpoint Apsil `GET /time` (opt-in, désactivé par défaut)** : protocole Cristian stateless sans identifiant joueur ni télémétrie.

### 6. Outils de build & QA (non distribués)
| Outil | Usage | Licence |
|---|---|---|
| **Microsoft .NET 10 SDK (`dotnet`)** | Build / tests / publish `.NET 10 LTS` | MIT / .NET Runtime EULA |
| **Windows PowerShell 5.1 / `pwsh`** | Scripts de vérification et packaging | Microsoft Windows EULA / MIT |
| **Git & GitHub CLI (`gh`)** | Gestion de versions et releases | GPL-2.0 (`git`) / MIT (`gh`) |

### 7. Contact
- Support, vie privée & incidents (24 h) : `contact@apsil.eu` (`https://apsil.eu`)

---

## English

This document inventories the components, fonts, protocol definitions, OCR weights, and tooling associated with **Apsil Agent** (`https://github.com/apsil-eu/apsil-agent`). It complements [LICENSE](LICENSE) (**GNU AGPL-3.0** + `cig-oss/starcitizen-sdk` notice), [CONTRIBUTING.md](CONTRIBUTING.md), and [NOTICE.md](NOTICE.md).

### 1. Windows Agent Runtime (0 external NuGet packages)
- **`.NET 10 LTS`** (`net10.0-windows10.0.19041.0` x64, `AllowUnsafeBlocks=false`, `TreatWarningsAsErrors=true`), **0 external NuGet packages**.
- Windows system APIs: Win32 GDI/User32, Windows DPAPI (`crypt32.dll`), Windows Graphics Capture (`WGC`), and WinRT `Windows.Media.Ocr` (subject to the Microsoft Windows EULA).
- **Zero `.p4k` assets** extracted from *Star Citizen*.
- Passive local modules included in `public-local`: `OcrShareExporter` (OCR-only export), `SoloHud` (disabled by default), and PCM `Audio` (disabled by default).

### 2. Star Citizen Protocol & Schemas (`cig-oss/starcitizen-sdk`)
- Official upstream reference: tag **`sc-5.0.4`** (commit `6142464d`), `https://github.com/cig-oss/starcitizen-sdk`, resynchronized in `https://github.com/apsil-eu/apsil-contracts` (**MIT + SIL OFL 1.1**).
- Governing license: *Star Citizen Developer Terms and Licence* (free and non-commercial use, 100% self-funded, zero active or planned donations, mandatory non-affiliation notice).
- Strictly read-only gRPC allowlist: `TelemetryStream` and `ListTriggerableActions` only.

### 3. SIL Open Font License 1.1 Fonts
- Official unmodified desktop fonts bundled in `fonts/` (**6 `.ttf`**: `ChakraPetch-{SemiBold,Bold}.ttf`, `IBMPlexSans-{Regular,SemiBold}.ttf`, `IBMPlexMono-{Regular,SemiBold}.ttf`) with mandatory `fonts/OFL.txt`:
  - **Chakra Petch**: `Copyright 2018 The Chakra Petch Project Authors`
  - **IBM Plex Sans** & **IBM Plex Mono**: `Copyright © 2017-2018 IBM Corp.` (`Reserved Font Name "Plex"`)
  - License: **SIL Open Font License 1.1**.

### 4. OCR Weights `models/ocr_mini_cnn_*.bin` (Gate G7)
- `models/ocr_mini_cnn_v4.bin` (default `H=24`) and `models/ocr_mini_cnn_v1.bin` (`v3` fallback).
- License: **GNU AGPL-3.0** (same license as the application code; the offline training pipeline remains private).
- **Gate G7**: no Microsoft font files (`.ttf` / `.otf`) are included or redistributed; internal training datasets are not redistributable. An independent `Windows.Media.Ocr` fallback engine operates without these weight files.
- Offline training dependencies (never distributed, outside public repo): **PyTorch** (BSD-3-Clause), **NumPy** (BSD-3-Clause), **Pillow** (HPND / MIT-CMU), **Python 3.x** (PSF License).

### 5. Clock Synchronization (opt-in)
- **SNTP (opt-in, off by default)**: `time.cloudflare.com:123` (read-only UDP 123).
- **Apsil `GET /time` endpoint (opt-in, off by default)**: stateless Cristian protocol with zero player IDs or telemetry.

### 6. Build & QA Tools (not distributed)
| Tool | Purpose | License |
|---|---|---|
| **Microsoft .NET 10 SDK (`dotnet`)** | `.NET 10 LTS` build / tests / publish | MIT / .NET Runtime EULA |
| **Windows PowerShell 5.1 / `pwsh`** | Verification and packaging scripts | Microsoft Windows EULA / MIT |
| **Git & GitHub CLI (`gh`)** | Version control and releases | GPL-2.0 (`git`) / MIT (`gh`) |

### 7. Contact
- Support, privacy & 24-hour incident reporting: `contact@apsil.eu` (`https://apsil.eu`)

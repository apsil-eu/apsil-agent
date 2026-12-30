# Notice de conformité, indépendance et vie privée / Compliance, Independence & Privacy Notice — Apsil Agent

---

## Français

- **Indépendance** : Apsil est un outil communautaire indépendant, gratuit et open-source (code sous **GNU AGPL-3.0**, voir [LICENSE](LICENSE) et [CONTRIBUTING.md](CONTRIBUTING.md) pour le **DCO 1.1 / *inbound=outbound* `AGPL-3.0`** ; contrats publics `apsil-contracts` sous **MIT + SIL OFL 1.1**), ni affilié, ni approuvé, ni sponsorisé, ni supporté par Roberts Space Industries (RSI) ou Cloud Imperium Games (CIG).
- **Compatibilité** : compatible avec Star Citizen 5.0+ (*Telemetry SDK* **`sc-5.0.4`**, commit `6142464d`, `https://github.com/cig-oss/starcitizen-sdk`) par lecture passive des flux autorisés sur le poste de l'utilisateur.
- **Anti-triche / sécurité locale** : zéro droit administrateur, zéro `Registry.*`, zéro `unsafe`, zéro lecture mémoire, zéro injection DLL / hook DirectX ou Vulkan, zéro extraction `.p4k`, gRPC strictement lecture seule (`TelemetryStream` et `ListTriggerableActions` uniquement).
- **Modules locaux passifs (`public-local`)** : `OcrShareExporter` (export OCR seul, 0 octet gRPC / 0 identifiant), `SoloHud` (HUD contextuel local, désactivé par défaut) et `Audio` (synthèse PCM locale, désactivée par défaut). `DebriefShare` est absent du profil `public-local` et verrouillé tant qu'aucun accord écrit RSI n'est reçu.
- **100 % autofinancé** : 100 % gratuit, zéro publicité, zéro sponsor, zéro paywall et **zéro collecte de dons active ni prévue**.
- **Poids OCR (`models/ocr_mini_cnn_*.bin`)** : distribués sous **GNU AGPL-3.0** (même licence que le code d'Apsil Agent). Notice Gate G7 : aucun fichier de police Microsoft (`.ttf` / `.otf`) n'est redistribué ; les jeux d'entraînement internes ne sont pas redistribuables ; le moteur de repli `Windows.Media.Ocr` est 100 % indépendant.
- **RGPD & vie privée (§4 et §5 Developer Terms)** : en profil `public-local`, aucune télémétrie ne quitte votre PC. Les secrets locaux (passphrase gRPC, refresh tokens optionnels) sont chiffrés via Windows DPAPI (`CurrentUser`). Droit d'effacement et notification d'incident sous **24 heures** via `contact@apsil.eu`.
- **Dépôts publics & licences tierces** : `https://github.com/apsil-eu/apsil-agent` · `https://github.com/apsil-eu/apsil-contracts` · `https://github.com/apsil-eu/apsil-web` · voir [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md).

---

## English

- **Independence**: Apsil is an independent, free, open-source community tool (source code under **GNU AGPL-3.0**, see [LICENSE](LICENSE) and [CONTRIBUTING.md](CONTRIBUTING.md) for **DCO 1.1 / *inbound=outbound* `AGPL-3.0`**; public contracts `apsil-contracts` under **MIT + SIL OFL 1.1**), not affiliated with, endorsed, sponsored, or supported by Roberts Space Industries (RSI) or Cloud Imperium Games (CIG).
- **Compatibility**: compatible with Star Citizen 5.0+ (*Telemetry SDK* **`sc-5.0.4`**, commit `6142464d`, `https://github.com/cig-oss/starcitizen-sdk`) via passive reading of authorized local streams on the user's machine.
- **Anti-cheat / local safety**: zero admin rights, zero `Registry.*`, zero `unsafe`, zero memory reading, zero DLL injection or DirectX/Vulkan hooks, zero `.p4k` extraction, strictly read-only gRPC (`TelemetryStream` and `ListTriggerableActions` only).
- **Passive local modules (`public-local`)**: `OcrShareExporter` (OCR-only export, 0 gRPC bytes / 0 IDs), `SoloHud` (local contextual HUD, disabled by default), and `Audio` (local PCM synthesis, disabled by default). `DebriefShare` is excluded from `public-local` and remains locked pending written RSI agreement.
- **100% self-funded**: 100% free, zero ads, zero sponsors, zero paywalls, and **zero active or planned donation collection**.
- **OCR weights (`models/ocr_mini_cnn_*.bin`)**: distributed under **GNU AGPL-3.0** (same license as Apsil Agent code). Gate G7 notice: no Microsoft font files (`.ttf` / `.otf`) are redistributed; internal training datasets are not redistributable; the independent `Windows.Media.Ocr` fallback operates without `.bin` files.
- **GDPR & privacy (§4 and §5 Developer Terms)**: in `public-local`, no telemetry leaves your PC. Local secrets (gRPC passphrase, optional refresh tokens) are encrypted using Windows DPAPI (`CurrentUser`). Deletion requests and **24-hour** incident notifications via `contact@apsil.eu`.
- **Public repositories & third-party licenses**: `https://github.com/apsil-eu/apsil-agent` · `https://github.com/apsil-eu/apsil-contracts` · `https://github.com/apsil-eu/apsil-web` · see [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md).

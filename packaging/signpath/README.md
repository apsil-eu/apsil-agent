# SignPath Foundation — OSS Code Signing Policy (`apsil-agent`)

Politique de signature **Authenticode** gratuite pour le miroir public open-source **`apsil-agent`** (licence **AGPL-3.0**, profil **`public-local`** uniquement).

## Prérequis SignPath Foundation
1. Dépôt public `apsil-agent` publié sous licence **GNU AGPL-3.0** (incluant les poids OCR `models/ocr_mini_cnn_*.bin`, DCO 1.1 / *inbound=outbound* `CONTRIBUTING.md` et polices `SIL OFL 1.1`) avec historique propre (zéro module `restricted/`).
2. Politique de build reproductible : seul le workflow GitHub Actions `.github/workflows/release-public.yml` déclenché sur un tag `v*` peut soumettre un artefact à signature.
3. Aucune clé privée / certificat `.pfx` stocké dans Git ou sur poste développeur : signature HSM cloud via **SignPath**.
4. Mention explicite d'indépendance vis-à-vis de RSI/CIG conservée dans `LICENSE`, `NOTICE.md` et le site `https://apsil.eu`.

## Secrets GitHub Actions requis (miroir public `apsil-agent`)
| Secret | Usage |
|---|---|
| `SIGNPATH_API_TOKEN` | Jeton API CI SignPath (périmètre `submit-signing-request`) |
| `SIGNPATH_ORG_ID` | Identifiant organisation SignPath |
| `SIGNPATH_PROJECT_SLUG` | Slug projet (`apsil-agent`) |
| `SIGNPATH_SIGNING_POLICY_SLUG` | Slug politique (`release-signing`) |

Lorsque `SIGNPATH_API_TOKEN` est absent (ex. dépôt privé / dev), `.github/workflows/release-public.yml` ignore proprement l'étape SignPath tout en vérifiant et publiant l'archive `.zip` + `.sha256`.

## SmartScreen & réputation Windows
- Chaque release signée Authenticode incrémente la réputation Microsoft Defender SmartScreen sur le certificat du projet.
- Vérifier localement la signature après publication : `Get-AuthenticodeSignature .\ApsilAgent.exe`.
- Publier systématiquement l'empreinte SHA-256 (`ApsilAgent_vX.Y.Z.zip.sha256`) dans la GitHub Release et les manifestes Winget.

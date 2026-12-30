# Politique de sécurité / Security Policy — Apsil Agent

---

## Français

- **Signalement privé** : signalez toute faille, fuite de secret ou non-conformité en privé à `contact@apsil.eu` (objet : `[INCIDENT-SEC]`). Merci de ne pas ouvrir d'issue publique pour une vulnérabilité non corrigée.
- **Délai de notification (24 h)** : procédure interne de notification d'incident auprès de RSI Support sous **24 heures** (*Developer Terms §5*) et évaluation RGPD (Art. 33/34).
- **Garanties `public-local`** :
  - Builds `.NET 10 LTS` (`net10.0-windows10.0.19041.0` x64), `AllowUnsafeBlocks=false`, `TreatWarningsAsErrors=true`, zéro NuGet externe.
  - Zéro droit administrateur, zéro `Registry.*`, zéro lecture mémoire / hook graphique, gRPC strictement lecture seule.
  - Secrets locaux chiffrés par Windows DPAPI (`CurrentUser`) et filtrés dans les logs par `SecretRedactor`.
  - Isolation compile-time et scan binaire automatisé (`ApsilAgent.exe`, `ApsilAgent.dll`, `ApsilAgent.Core.dll`) vérifiés par `scripts/verify_agent.ps1` et CI.
  - Dépôt public cible : `https://github.com/apsil-eu/apsil-agent` (export filtré sans historique privé).

---

## English

- **Private disclosure**: report any vulnerability, secret leak, or compliance issue privately to `contact@apsil.eu` (subject: `[INCIDENT-SEC]`). Please do not open a public issue for an unpatched vulnerability.
- **24-hour notification policy**: internal incident notification procedure to RSI Support within **24 hours** (*Developer Terms §5*) and GDPR assessment (Art. 33/34).
- **`public-local` guarantees**:
  - `.NET 10 LTS` builds (`net10.0-windows10.0.19041.0` x64), `AllowUnsafeBlocks=false`, `TreatWarningsAsErrors=true`, zero external NuGet packages.
  - Zero admin rights, zero `Registry.*`, zero memory reading / graphics hooks, strictly read-only gRPC.
  - Local secrets encrypted via Windows DPAPI (`CurrentUser`) and scrubbed from logs by `SecretRedactor`.
  - Compile-time isolation and automated binary symbol scan (`ApsilAgent.exe`, `ApsilAgent.dll`, `ApsilAgent.Core.dll`) enforced by `scripts/verify_agent.ps1` and CI.
  - Target public repository: `https://github.com/apsil-eu/apsil-agent` (filtered export without private history).

Apsil Agent (public-local) — Quick Start / Demarrage rapide
==========================================================

[EN]
1. Extract the entire ZIP into a regular folder (e.g. C:\Apps\ApsilAgent).
   Do NOT run ApsilAgent.exe directly from inside the ZIP archive.
2. Prerequisite: .NET 10 Desktop Runtime (x64).
   Download: https://dotnet.microsoft.com/en-us/download/dotnet/10.0
   (Choose ".NET Desktop Runtime" -> "x64".)
3. Run ApsilAgent.exe (zero admin/UAC rights required).
   If Windows SmartScreen warns about an unsigned OSS build, click
   "More info" -> "Run anyway".
4. In Star Citizen:
   - Use Borderless Windowed display mode.
   - Enable r_DisplayInfo = 3 (1 click from the Pre-Flight drawer).
   - Optional (strongly recommended): enable read-only gRPC telemetry
     under Options > Comms, FOIP & Head Tracking ("Game Telemetry" +
     "Game Telemetry Debug Info"; keep "Actions" disabled) and paste
     the passphrase in the agent.
5. Replay viewer: open https://replay.apsil.eu/ and drag-and-drop any
   .apreplay file or 1-drop session folder.
6. Troubleshooting: open the Debug tab -> "Export diagnostic" to save
   a redacted report (zero secrets, zero raw frames).

[FR]
1. Extrayez tout le ZIP dans un dossier normal (ex. C:\Apps\ApsilAgent).
   Ne lancez PAS ApsilAgent.exe directement depuis l'archive ZIP.
2. Prerequis : .NET 10 Desktop Runtime (x64).
   Telechargement : https://dotnet.microsoft.com/en-us/download/dotnet/10.0
   (Choisir ".NET Desktop Runtime" -> "x64".)
3. Lancez ApsilAgent.exe (zero droit admin/UAC requis).
   Si Windows SmartScreen affiche un avertissement (build OSS non signe),
   cliquez sur "Informations complementaires" -> "Executer quand meme".
4. Dans Star Citizen :
   - Utilisez le mode Fenetre sans bordure (Borderless Windowed).
   - Activez r_DisplayInfo = 3 (1 clic depuis le tiroir Pre-vol).
   - Optionnel (fortement recommande) : activez la telemetrie gRPC en
     lecture seule dans Options > Comms, FOIP & Head Tracking
     ("Game Telemetry" + "Game Telemetry Debug Info" ; laissez "Actions"
     desactive), puis collez la passphrase dans l'agent.
5. Viewer replay : ouvrez https://replay.apsil.eu/ et glissez-deposez un
   fichier .apreplay ou un dossier session 1-drop.
6. En cas de bug : onglet Debug -> "Exporter diagnostic" pour generer un
   rapport expurge (zero secret, zero capture brute).

Project: https://apsil.eu/ | License: GNU AGPL-3.0

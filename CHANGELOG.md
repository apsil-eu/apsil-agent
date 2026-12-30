# Changelog — Apsil Agent (`apsil-eu/apsil-agent`)

All notable public changes to **Apsil Agent** will be documented in this file starting from the public beta release.

## v0.9.0 (2026-12-30) — Initial Public Beta (`public-local`)

- Initial public beta release under **GNU AGPL-3.0** (application code and bundled OCR inference weights `models/ocr_mini_cnn_v1.bin` and `models/ocr_mini_cnn_v4.bin`; `SIL OFL 1.1` fonts; **DCO 1.1 / *inbound=outbound* `GNU AGPL-3.0`** in `CONTRIBUTING.md`, zero manual CLA).
- Security invariants: `.NET 10 LTS` Windows x64, zero external NuGet dependencies, zero admin rights / UAC, zero memory reading, zero DLL injection, zero `Registry.*` writes, strictly read-only local gRPC allowlist (`TelemetryStream` and `ListTriggerableActions`).
- Local passive modules included:
  - `OcrShareExporter`: pure-OCR local replay export (zero gRPC bytes).
  - `ObsSessionBridge`: local OBS/ShadowPlay MP4/MOV (incl. OBS 30.2+ Hybrid/Fragmented MP4) and MKV/WebM container-header duration reader + NTFS hardlink session pairing (`apsil_session/1`, zero frame decoding, zero upload).
  - `SoloHud` (disabled by default): passive local avionics overlay including Racing bank-angle / dynamic `Vmax` / `IFCS` HUD (100% RAM-only).
  - `Audio` (disabled by default): local Win32 PCM audio cues.
  - `DisplayInfo Cloak - Diag` (disabled by default): passive local diagnostic/privacy overlay (`ScreenCaptureMode.HideWindow` preserved, OBS mask PNG helper).
- Day-2 diagnostics & onboarding: rotating redacted `DiagnosticLogger`, global crash handlers, `README_START.txt` bundled in framework-dependent `.zip` release, English `README.md` / `QUICKSTART.md`, and `.github/` issue/PR templates.
- Binary capture format `.apreplay` v6 (magic `APREPLAY`).

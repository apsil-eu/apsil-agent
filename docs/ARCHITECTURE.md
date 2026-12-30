# Architecture Cible — Apsil Agent (v0.7.21)

## 1. Principes directeurs (Zéro Dette & Économie de Tokens)
1. **Un fichier = une responsabilité claire ≤ 650 LOC** (seuls les 9 fichiers historiques legacy-exemptés dans `scripts/verify_agent.ps1` sont au-dessus du seuil).
2. **Source unique de version :** `Directory.Build.props` (`<Version>`, `<AssemblyVersion>`, `<FileVersion>`, `<InformationalVersion>`, `<AllowUnsafeBlocks>false</AllowUnsafeBlocks>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `<LangVersion>latest</LangVersion>`), exposée à l'exécution via `src/Common/AppInfo.cs` (`AppInfo.Version`, `AppInfo.TagVersion`, `AppInfo.UserAgent`).
3. **Isolation compile-time stricte** entre `public-local` et `full-lab` :
   - Aucun fichier dans `src/` ne doit contenir de référence vers les modules privés hors miroir public (extensions `full-lab` exclues de `public-local` et flags `FEATURE_*`).
   - `OcrShareExporter`, `SoloHud` et `Audio` résident dans `src/` (modules locaux passifs, `SoloHud` et `Audio` désactivés par défaut en `public-local`).
4. **Invariants de sécurité non négociables** (audités par `SafetyAuditTests`, `V0713SecurityPrivacyTests`, `scripts/verify_agent.ps1` et CI) :
   - gRPC strictement lecture seule (`TelemetryStream` & `ListTriggerableActions` uniquement).
   - **Réseau double-PC durci (`GrpcHostValidator` + `H2GrpcClient`)** : autorise loopback (`127.0.0.0/8`, `::1`), RFC 1918 (`10/8`, `172.16/12`, `192.168/16`), IPv6 ULA (`fc00::/7`), Tailscale/CGNAT (`100.64.0.0/10`) et link-local (`169.254/16`, `fe80::/10`) ; bloque les IP publiques routables ; résolution DNS unique anti-rebinding ; plafond décompression `16 Mio` / ratio `50:1` ; allowlist `grpc-encoding` (`identity`/`gzip`/`deflate`) et `Content-Type: application/grpc*`.
   - **Confidentialité disque & export OCR seul** : `SessionRecorderSink` écrit `client_id = null`, `shard_id = null`, `game.shard_name = null` et `Output.LocalPlayerAlias` (défaut `"Pilot"`) sur disque tout en gardant `ShardId` en RAM pour l'auto-split. `OcrShareExporter` régénère `session_id`, replie `clock_offset_ms` dans `timestamp_utc` (`fffZ`, `clock_offset_ms = 0.0`), rebase `monotonic_ms` à `0.0`, met à zéro `ocr_latency_ms`/`ocr_confidence`, quantifie `ocr_*_ctc_conf` au pas de `0.05` et recalcule la vitesse purement à partir de `world_pos_m` OCR restauré.
   - Zéro droit admin, zéro `Registry.*`, zéro lecture mémoire / hook.
   - Zéro `unsafe` (`AllowUnsafeBlocks=false`).
   - Zéro NuGet externe (runtime `.NET 10 WindowsDesktop` + TFM `net10.0-windows10.0.19041.0` + `crypt32.dll` P/Invoke pour DPAPI).
   - Build Release reproductible (`ContinuousIntegrationBuild=true`, `PathMap`, `DebugType=none` en `public-local`, scan binaire ASCII + UTF-16LE pair/impair).
5. **Format binaire `.apreplay` v6** : magic `APREPLAY` (8 octets ASCII), section 13 `V06OcrQualityExt`.

---

## 2. Structure Projets & Solution (`.NET 10 LTS`)

```text
ApsilAgent.sln
Directory.Build.props                 # Source unique de version, x64, TreatWarningsAsErrors=true, AllowUnsafeBlocks=false
ApsilAgent.Core.csproj                # net10.0-windows10.0.19041.0, UseWindowsForms=true (zero NuGet)
ApsilAgent.App.csproj                 # WinExe, AssemblyName=ApsilAgent (public-local) | ApsilAgent-lab (full-lab)
ApsilAgent.Cli.csproj                 # Exe (ApsilCollector.exe), exclut LiveUi/
ApsilAgent.Tests.csproj               # Exe (TestRunner.exe), Profile=public-local|full-lab
```

---

## 3. Arborescence des Sources (`src/` vs `restricted/`)

```text
src/
├── Common/
│   ├── AppInfo.cs                    # Version / TagVersion / UserAgent dynamiques
│   ├── ClientConfig*.cs, ConfigStore.cs, DpapiSecretStore.cs, HotkeySpec.cs, StarCitizenUserCfgHelper.cs
│   ├── IAgentExtension.cs, ITelemetrySink.cs, Contracts/IOverlayLayerProvider.cs
│   ├── ProtoModels.cs, ProtoWireDecoder.cs, TelemetryFrameSections.cs, UnifiedTelemetryFrame.cs
│   ├── BinaryDeltaReplaySink.cs      # Magic "APREPLAY", v1..v6
│   ├── Replay/{FlightLogIndex.cs, OcrShareExporter.cs}
│   ├── ClockSyncHelper.cs, SntpClockSyncClient.cs, BackendClockSyncClient.cs, DeviceFlowAuthClient.cs
│   ├── SecretRedactor.cs, JsonUtil*.cs, UiStrings.cs
├── Telemetry/{H2GrpcClient.cs, GrpcTelemetryMonitor.cs}
├── Capture/{IScreenCaptureSource.cs, GdiRegionCaptureSource.cs, WgcWindowCaptureSource.cs}
├── Ocr/{BgraBitmapUtil.cs, MiniCnnModel.cs, MiniCnnOcrEngine*.cs, RowGridDetector.cs, ContextLayoutCache.cs, RegionAutoTracker.cs, DisplayInfo*.cs, WinRtDisplayInfoOcrEngine.cs}
├── Pipeline/{CaptureScheduler.cs, OcrWorkerPool.cs, CamDirKinematicFilter.cs, ShipLocalFilter.cs, WorldPositionFusion.cs, PhysicsOutlierFilter*.cs, CombatEventDetector.cs, AutoBookmarkDetector.cs, TelemetryFusionEngine.cs}
├── App/
│   ├── Program.cs, Theme/*, Controllers/*, Views/*, Shell/AgentShellForm.cs, Overlay/*
│   ├── SoloHud/*                     # Module local passif opt-in (public-local, Enabled=false par défaut)
│   └── Audio/*                       # Synthèse PCM locale opt-in (public-local, Enabled=false par défaut)
└── Extensions/ExtensionStub.cs       # public-local : 0 extension

# Modules privés hors miroir public (compilés uniquement avec -p:Profile=full-lab)
# - Extensions full-lab exclues de public-local (contrôle d'accès, diagnostics, partage avancé, relais réseau & UI associée)
```

---

## 4. Contrat `IOverlayLayerProvider`

```csharp
public interface IOverlayLayerProvider : IDisposable
{
    string LayerId { get; }
    int ZOrder { get; }          // 10=OcrBrackets, 20=StatusPill, 30=SoloHud, 40=RaidOverlay
    bool IsVisible { get; }
    bool IsDirty { get; }        // 0% CPU redraw quand rien ne change
    void Render(Graphics g, OverlayRenderContext ctx);
    bool HitTestDrag(Point pt, out string blockId);
}
```
`LayeredOverlayHost` maintient un unique `Form` transparent par moniteur actif, avec `ScreenCaptureMode = ScreenCaptureMode.HideWindow`, backbuffer 32-bit premultiplied ARGB poussé via `UpdateLayeredWindow`, et un `OverlayZoneRegistry` interdisant tout chevauchement par défaut entre `StatusPillLayer`, `RaidOverlayLayer` et `SoloHudLayer`.

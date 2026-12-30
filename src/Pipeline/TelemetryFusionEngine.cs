using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.Intrinsics.X86;
using System.Threading;
using Apsil.Agent.Common;
using Apsil.Agent.Extensions;
using Apsil.Agent.Capture;
using Apsil.Agent.Ocr;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Pipeline
{
    public sealed class TelemetryFusionEngine : IDisposable
    {
        public const double MaxGrpcFreshAgeMs = 1800.0;
        private const double ExtendedGrpcLossResetMs = 2000.0;
        private readonly ClientConfig _config;
        private readonly IScreenCaptureSource _captureSource;
        private readonly IOcrEngine _ocrEngine;
        private readonly IAdaptiveOcrEngine _adaptiveOcr;
        private readonly GrpcTelemetryMonitor _grpcMonitor;
        private readonly ITelemetrySink _sink;
        private readonly DiagnosticMetricsSink _metricsSink;
        private readonly CombatEventDetector _combatDetector = new CombatEventDetector();
        private readonly AutoBookmarkDetector _autoBookmarkDetector = new AutoBookmarkDetector();
        private readonly CaptureScheduler _captureScheduler = new CaptureScheduler();
        private readonly OcrWorkerPool _workerPool = new OcrWorkerPool();
        private readonly CamDirKinematicFilter _camDirFilter = new CamDirKinematicFilter();
        private readonly ShipLocalFilter _shipLocalFilter = new ShipLocalFilter();
        private readonly StaticFieldConsensus _staticConsensus = new StaticFieldConsensus();
        private readonly WorldPositionFusion _worldPosFusion;
        private readonly RegionAutoTracker _regionTracker = new RegionAutoTracker();
        private readonly PerfDiagTracker _perfDiagTracker = new PerfDiagTracker();
        private PerfDiagJsonlWriter _perfDiagWriter;
        private volatile LiveActorVitalsProbe _latestVitalsProbe;
        private IFrameDiagnosticProbe _debugProbe;

        private readonly object _lifecycleLock = new object();
        private readonly object _fusionLock = new object();

        private ManualResetEventSlim _stopEvent;
        private Stopwatch _pipelineClock;
        private string _sessionId;
        private ulong _frameSeq;
        private long _captureIndex;
        private long _lastCommittedCaptureIndex;

        private volatile bool _running;
        private volatile bool _disposed;
        private volatile string _outputFilePath;
        private volatile ClockSyncResult _clockSync;
        private int _pendingBookmarks;
        private long _captureErrors;
        private long _sinkErrors;
        private long _ocrOutOfOrderDrops;
        private volatile bool _hasLastAcceptedWorldPos;
        private volatile bool _hadRecentCamDir;
        private volatile bool _hadRecentShipZone;
        private volatile string _lastSinkError = string.Empty;
        private volatile bool _oversampleActive;
        private int _bgRecalibrateInFlight;
        private bool _prevSessionBreakActive;
        private bool _wasGrpcConnected;
        private double _grpcLostSinceMonoMs = -1.0;
        private bool _grpcLossResetDone;
        private string _lastActiveShardId;

        public TelemetryFusionEngine(
            ClientConfig config, IScreenCaptureSource captureSource, IOcrEngine ocrEngine,
            GrpcTelemetryMonitor grpcMonitor, ITelemetrySink sink, DiagnosticMetricsSink metricsSink)
            : this(config, captureSource, ocrEngine, grpcMonitor, sink, metricsSink, null)
        {
        }

        public TelemetryFusionEngine(
            ClientConfig config, IScreenCaptureSource captureSource, IOcrEngine ocrEngine,
            GrpcTelemetryMonitor grpcMonitor, ITelemetrySink sink, DiagnosticMetricsSink metricsSink, string outputFilePath)
        {
            if (captureSource == null) throw new ArgumentNullException("captureSource");
            if (ocrEngine == null) throw new ArgumentNullException("ocrEngine");

            _config = config != null ? config.Clone() : new ClientConfig();
            _config.NormalizeAndClamp();
            _captureSource = captureSource;
            _ocrEngine = ocrEngine;
            _adaptiveOcr = ocrEngine as IAdaptiveOcrEngine;
            _grpcMonitor = grpcMonitor;
            _sink = sink;
            _metricsSink = metricsSink ?? new DiagnosticMetricsSink();
            _worldPosFusion = new WorldPositionFusion(_config.Ocr.MaxSpeedMismatchRatio);
            _regionTracker.SetActiveRegion(_config.CaptureRegion);

            if (!string.IsNullOrEmpty(outputFilePath)) _outputFilePath = outputFilePath;
            else
            {
                JsonlFileSink fileSink = sink as JsonlFileSink;
                _outputFilePath = fileSink != null ? (fileSink.FilePath ?? string.Empty) : string.Empty;
            }
        }

        public bool IsRunning { get { return _running; } }
        public ClockSyncResult CurrentClockSync { get { return _clockSync; } }
        public Rectangle VirtualContentBounds { get { return _regionTracker.VirtualContentBounds; } }
        public string OutputFilePath
        {
            get { return _outputFilePath ?? string.Empty; }
            set { _outputFilePath = value ?? string.Empty; }
        }
        public CaptureRegionConfig ActiveCaptureRegion
        {
            get { return _regionTracker.ActiveRegion ?? _config.CaptureRegion.Clone(); }
        }

        public void ConfigureAutoRegion(Rectangle[] monitorBounds, Action<CaptureRegionConfig> onRegionAutoAdjusted)
        {
            _regionTracker.Configure(monitorBounds, _config.CaptureRegion, _config.Ocr != null && _config.Ocr.AutoManageRegion, onRegionAutoAdjusted);
        }

        public void SetActiveCaptureRegion(CaptureRegionConfig region) { _regionTracker.SetActiveRegion(region); }
        public void SetClockSyncResult(ClockSyncResult result) { _clockSync = result; }
        public void TriggerBookmark() { Interlocked.Increment(ref _pendingBookmarks); }

        public void RecordSinkError(Exception ex)
        {
            Interlocked.Increment(ref _sinkErrors);
            if (ex != null) _lastSinkError = SecretRedactor.SafeErrorMessage(ex, _config != null && _config.Grpc != null ? _config.Grpc.Passphrase : null);
        }

        public void Start()
        {
            if (_disposed) throw new ObjectDisposedException("TelemetryFusionEngine");
            lock (_lifecycleLock)
            {
                if (_running) return;
                _sessionId = DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                _frameSeq = 0;
                _captureIndex = 0;
                _lastCommittedCaptureIndex = 0;
                Interlocked.Exchange(ref _captureErrors, 0);
                Interlocked.Exchange(ref _sinkErrors, 0);
                Interlocked.Exchange(ref _ocrOutOfOrderDrops, 0);
                Interlocked.Exchange(ref _pendingBookmarks, 0);
                _hasLastAcceptedWorldPos = false;
                _hadRecentCamDir = false;
                _hadRecentShipZone = false;
                _oversampleActive = false;
                _lastSinkError = string.Empty;

                _workerPool.ResetCounters();
                _captureScheduler.Reset();
                _combatDetector.Reset();
                _autoBookmarkDetector.Reset();
                _regionTracker.Reset();
                _perfDiagTracker.Reset();
                _latestVitalsProbe = null;
                if (_perfDiagWriter != null) { _perfDiagWriter.Dispose(); _perfDiagWriter = null; }
                if (_config.Overlay != null && _config.Overlay.Cloak != null && _config.Overlay.Cloak.ExportDiagLog)
                {
                    string diagPath = PerfDiagJsonlWriter.ResolveDiagPath(ResolveDebugBaseDir(), _sessionId, _outputFilePath);
                    _perfDiagWriter = new PerfDiagJsonlWriter(diagPath);
                }
                if (_regionTracker.ActiveRegion == null) _regionTracker.SetActiveRegion(_config.CaptureRegion);
                lock (_fusionLock)
                {
                    ResetFusionFiltersAndCaches();
                    _prevSessionBreakActive = false;
                    _wasGrpcConnected = false;
                    _grpcLostSinceMonoMs = -1.0;
                    _grpcLossResetDone = false;
                    _lastActiveShardId = null;
                }
                MiniCnnOcrEngine startCnn = _ocrEngine as MiniCnnOcrEngine;
                if (startCnn != null) startCnn.SetGrpcVehicleContext(false);

                _debugProbe = ExtensionHost.CreateDiagnosticProbe(ExtensionRegistry.CreateExtensions(), ResolveDebugBaseDir(), _sessionId, _config);
                _pipelineClock = Stopwatch.StartNew();
                _stopEvent = new ManualResetEventSlim(false);
                _running = true;

                int baseTargetHz = CaptureScheduler.ClampTargetHz(_config.Ocr.TargetHz);
                bool isSlowEngine = string.Equals(_config.Ocr.EngineMode, "WinRtOnly", StringComparison.OrdinalIgnoreCase) ||
                                    (_ocrEngine is WinRtDisplayInfoOcrEngine) ||
                                    !Fma.IsSupported;
                _workerPool.Start(new OcrWorkerPoolOptions
                {
                    WorkerCount = _config.Ocr.WorkerCount,
                    TargetHz = baseTargetHz,
                    IsSlowEngine = isSlowEngine,
                    OcrEngine = _ocrEngine,
                    CanCaptureDebugBitmap = delegate(double ms) { return _debugProbe != null && _debugProbe.CanCaptureBitmapNow(ms, Volatile.Read(ref _pendingBookmarks) > 0); },
                    OnFrameCompleted = OnOcrFrameCompleted,
                    OnFrameDropped = delegate(string reason) { if (_metricsSink != null) _metricsSink.RecordOcrDrop(); }
                });

                _captureScheduler.Start(
                    baseTargetHz,
                    delegate() { bool os = ShouldEnableOversampling(_config, _adaptiveOcr) && baseTargetHz <= 30; _oversampleActive = os; return os; },
                    delegate() { return _pipelineClock.Elapsed.TotalMilliseconds; },
                    CaptureTick,
                    _stopEvent);
            }
        }

        public void Stop()
        {
            lock (_lifecycleLock)
            {
                if (!_running) return;
                _running = false;
                if (_stopEvent != null) { try { _stopEvent.Set(); } catch { } }
                _captureScheduler.SignalStop();
                _workerPool.SignalStop();
            }

            _captureScheduler.Join(2000);
            _workerPool.Join(3000);

            if (_debugProbe != null)
            {
                string backend = _adaptiveOcr != null ? (_adaptiveOcr.ActiveBackendName ?? "Auto") : "WinRT";
                try { _debugProbe.FlushAndWriteSummary(_outputFilePath, _config.CaptureRegion, backend, 3000); } catch { }
            }
            if (_perfDiagWriter != null) { try { _perfDiagWriter.Dispose(); } catch { } _perfDiagWriter = null; }
            if (_sink != null) { try { _sink.Flush(); } catch { } }

            lock (_lifecycleLock)
            {
                if (_stopEvent != null) { try { _stopEvent.Dispose(); } catch { } _stopEvent = null; }
            }
        }

        public PipelineSnapshot GetLiveDiagnostics()
        {
            double monoMs = _pipelineClock != null ? _pipelineClock.Elapsed.TotalMilliseconds : 0.0;
            return FusionRuntimeHelpers.BuildLiveDiagnostics(
                _running, _outputFilePath, _metricsSink, _grpcMonitor, _adaptiveOcr, _debugProbe, _clockSync,
                Interlocked.Read(ref _captureErrors), _workerPool.OcrErrors, Interlocked.Read(ref _sinkErrors),
                _workerPool.OcrQueueDrops, _workerPool.OcrEmptyDrops, _workerPool.DuplicateFrameSkips,
                _lastSinkError, _oversampleActive,
                _perfDiagTracker.GetSnapshot(monoMs),
                _latestVitalsProbe,
                _workerPool.ActiveWorkerCount,
                _workerPool.RescueWorkerActive,
                Interlocked.Read(ref _ocrOutOfOrderDrops));
        }

        private string ResolveDebugBaseDir()
        {
            if (!string.IsNullOrEmpty(_outputFilePath))
            {
                try { string dir = Path.GetDirectoryName(_outputFilePath); if (!string.IsNullOrEmpty(dir)) return dir; }
                catch { }
            }
            return _config.Output != null ? _config.Output.OutputDir : "captures";
        }

        private void CaptureTick()
        {
            long idx = Interlocked.Increment(ref _captureIndex);
            double monoMs = _pipelineClock.Elapsed.TotalMilliseconds;
            CapturedFrame frame = null;
            try { frame = _captureSource.CaptureRegion(ActiveCaptureRegion, idx, monoMs); }
            catch { Interlocked.Increment(ref _captureErrors); }
            if (frame == null) frame = new CapturedFrame(idx, DateTime.UtcNow, monoMs, null);
            _metricsSink.RecordCaptureTick();
            _workerPool.Enqueue(frame);
        }

        private void OnOcrFrameCompleted(OcrWorkResult result)
        {
            _metricsSink.RecordOcrCompletion(result.LatencyMs, result.Snapshot != null ? result.Snapshot.RawLines : null);
            _captureScheduler.RecordOcrUsability(result.Snapshot != null && result.Snapshot.HasUsableData);
            if (_running) CommitFrame(result.CaptureIndex, result.CapturedAtUtc, result.MonotonicMs, result.Snapshot, result.DebugBitmap, result.WinRtFallbackOccurred);
            else if (result.DebugBitmap != null) { try { result.DebugBitmap.Dispose(); } catch { } }
        }

        private void CommitFrame(long captureIndex, DateTime capturedAtUtc, double monotonicMs, DisplayInfoSnapshot ocrSnap, Bitmap debugBitmap, bool winRtFallbackOccurred)
        {
            Bitmap cropToDispose = debugBitmap;
            try
            {
                lock (_fusionLock)
                {
                    if (!_running) return;
                    if (captureIndex <= _lastCommittedCaptureIndex)
                    {
                        Interlocked.Increment(ref _ocrOutOfOrderDrops);
                        return;
                    }
                    _lastCommittedCaptureIndex = captureIndex;
                    ulong seq = unchecked(++_frameSeq);

                    TelemetryStreamResponse grpcResp = null;
                    DateTime grpcReceivedUtc = DateTime.MinValue;
                    ulong grpcSeq = 0;
                    bool hasGrpcSample = _grpcMonitor != null && _grpcMonitor.TryGetLatest(out grpcResp, out grpcReceivedUtc, out grpcSeq) &&
                                         _grpcMonitor.Status == GrpcConnectionStatus.Connected && grpcResp != null;
                    double? grpcAgeMs = hasGrpcSample ? (double?)Math.Max(0.0, (DateTime.UtcNow - grpcReceivedUtc).TotalMilliseconds) : null;
                    bool grpcConnected = hasGrpcSample && grpcAgeMs.HasValue && grpcAgeMs.Value <= MaxGrpcFreshAgeMs;
                    if (!grpcConnected) { grpcResp = null; grpcAgeMs = null; }
                    List<string> events = _grpcMonitor != null ? _grpcMonitor.DrainPendingEvents() : new List<string>(0);

                    bool camDirGlitchDetected, shipLocalRejected;
                    UnifiedTelemetryFrame unified = BuildUnifiedFrame(seq, capturedAtUtc, monotonicMs, ocrSnap, grpcConnected, grpcResp, grpcSeq, grpcAgeMs, events, out camDirGlitchDetected, out shipLocalRejected);
                    if (unified == null) return;

                    UpdateSchedulerAndRegion(ocrSnap, monotonicMs, unified, grpcConnected);
                    if (_debugProbe != null && _debugProbe.Enabled)
                    {
                        FusionRuntimeHelpers.EmitDebugProbe(_debugProbe, _ocrEngine, _adaptiveOcr, _grpcMonitor, unified, ocrSnap, grpcResp,
                            ref cropToDispose, winRtFallbackOccurred, camDirGlitchDetected, shipLocalRejected, _hasLastAcceptedWorldPos, _hadRecentCamDir, _hadRecentShipZone);
                    }
                    if (_sink != null) { try { _sink.OnFrame(unified); } catch (Exception ex) { RecordSinkError(ex); } }
                    if (_metricsSink != null && !object.ReferenceEquals(_sink, _metricsSink)) { try { _metricsSink.OnFrame(unified); } catch (Exception ex) { RecordSinkError(ex); } }
                }
            }
            finally { if (cropToDispose != null) { try { cropToDispose.Dispose(); } catch { } } }
        }

        private UnifiedTelemetryFrame BuildUnifiedFrame(
            ulong frameSeq, DateTime capturedAtUtc, double monotonicMs, DisplayInfoSnapshot ocr,
            bool grpcConnected, TelemetryStreamResponse grpc, ulong grpcSeq, double? grpcAgeMs, List<string> events,
            out bool camDirGlitchDetected, out bool shipLocalRejected)
        {
            camDirGlitchDetected = false;
            shipLocalRejected = false;
            UnifiedTelemetryFrame frame = new UnifiedTelemetryFrame
            {
                SchemaVersion = UnifiedTelemetryFrame.CurrentSchemaVersion,
                SessionId = _sessionId ?? string.Empty,
                FrameSeq = frameSeq,
                TimestampUtc = capturedAtUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture),
                MonotonicMs = monotonicMs,
                Events = events ?? new List<string>(0)
            };
            if (Interlocked.Exchange(ref _pendingBookmarks, 0) > 0) frame.Events.Add("USER_BOOKMARK");

            ClockSyncResult cs = _clockSync;
            if (cs != null && !string.IsNullOrEmpty(cs.Source) && !string.Equals(cs.Source, "local", StringComparison.OrdinalIgnoreCase))
            {
                frame.SourceStatus.ClockOffsetMs = Math.Round(cs.OffsetMs, 2);
                frame.SourceStatus.ClockSyncSource = cs.Source;
            }

            bool ocrOk = ocr != null && ocr.HasUsableData;
            frame.SourceStatus.OcrOk = ocrOk;
            frame.SourceStatus.OcrLatencyMs = ocr != null ? ocr.OcrLatencyMs : 0.0;
            frame.SourceStatus.OcrConfidence = ocrOk ? ocr.Confidence : 0.0;
            frame.SourceStatus.GrpcConnected = grpcConnected;

            double? grpcSpeedMps = null;
            string qtState = null;
            if (grpcConnected && grpc != null) GrpcFrameMapper.PopulateGrpcFields(frame, grpc, grpcSeq, grpcAgeMs, monotonicMs, _combatDetector, out grpcSpeedMps, out qtState);
            else { frame.SourceStatus.GrpcSeq = null; frame.SourceStatus.GrpcAgeMs = null; }

            bool isFrontendOrLoading = IsFrontendOrLoading(frame.Game);
            if (grpcConnected && grpc != null)
            {
                LiveActorVitalsProbe vitals = GrpcFrameMapper.ExtractActorVitalsProbe(grpc);
                if (vitals != null) _latestVitalsProbe = vitals;
                LivePerfDiagRaw rawDiag = GrpcFrameMapper.ExtractDebugInfo(grpc, monotonicMs, capturedAtUtc, isFrontendOrLoading);
                if (rawDiag != null && _perfDiagTracker.Update(rawDiag, out LivePerfDiagSnapshot diagSnap, out PerfDiagAnomaly diagAnom))
                {
                    _perfDiagWriter?.WriteSample(diagSnap, diagAnom);
                }
            }
            string curShard = (frame.Identity != null && !string.IsNullOrWhiteSpace(frame.Identity.ShardId))
                ? frame.Identity.ShardId.Trim()
                : null;
            bool isRealShard = !string.IsNullOrEmpty(curShard) && !string.Equals(curShard, "local_shard", StringComparison.OrdinalIgnoreCase);
            bool shardChanged = isRealShard && !string.IsNullOrEmpty(_lastActiveShardId) &&
                                !string.Equals(_lastActiveShardId, curShard, StringComparison.OrdinalIgnoreCase);
            if (isRealShard) _lastActiveShardId = curShard;

            if (grpcConnected)
            {
                _wasGrpcConnected = true;
                _grpcLostSinceMonoMs = -1.0;
                _grpcLossResetDone = false;
            }
            else if (_wasGrpcConnected && _grpcLostSinceMonoMs < 0.0)
            {
                _grpcLostSinceMonoMs = monotonicMs;
            }
            bool extendedGrpcLossEdge = _wasGrpcConnected && !grpcConnected && !_grpcLossResetDone &&
                                        _grpcLostSinceMonoMs >= 0.0 && (monotonicMs - _grpcLostSinceMonoMs) >= ExtendedGrpcLossResetMs;
            if (extendedGrpcLossEdge) _grpcLossResetDone = true;

            bool enteringBreak = isFrontendOrLoading && !_prevSessionBreakActive;
            _prevSessionBreakActive = isFrontendOrLoading;

            if (enteringBreak || extendedGrpcLossEdge || shardChanged)
            {
                ResetFusionFiltersAndCaches();
            }
            else if (isFrontendOrLoading)
            {
                _staticConsensus.ResetLocationAndPlanet();
            }

            if (ocrOk)
            {
                frame.SourceStatus.IsDuplicatePixelFrame = ocr.IsDuplicatePixelFrame ? (bool?)true : null;
                frame.SourceStatus.OcrPosCtcConf = ocr.PosCtcConf;
                frame.SourceStatus.OcrCamDirCtcConf = ocr.CamDirCtcConf;
                frame.Identity.PlayerName = _staticConsensus.StabilizePlayerName(ocr.ClientName, frame.Identity.PlayerName);
                frame.Identity.ClientId = !string.IsNullOrEmpty(ocr.ClientId) ? _shipLocalFilter.StabilizeClientId(ocr.ClientId) : _shipLocalFilter.LockedClientId;
                if (isFrontendOrLoading)
                {
                    frame.Location.CurrentLocation = null;
                    frame.Location.Planet = null;
                }
                else
                {
                    frame.Location.CurrentLocation = _staticConsensus.StabilizeCurrentLocation(ocr.CurrentLocation);
                    frame.Location.Planet = _staticConsensus.StabilizePlanet(ocr.Planet);
                }
                frame.Location.PlanetStatus = ocr.PlanetStatus;
                frame.Location.WorldFrame = string.IsNullOrEmpty(ocr.WorldFrame) ? "NONE" : ocr.WorldFrame;
                string pureOcrShipZone;
                frame.Location.ShipZone = _shipLocalFilter.StabilizeShipZone(ocr.ShipZone, null, out pureOcrShipZone);
                frame.Location.ShipZoneRaw = !string.Equals(ocr.ShipZone, frame.Location.ShipZone, StringComparison.Ordinal) ? ocr.ShipZone : null;
                if (!string.IsNullOrEmpty(frame.Location.ShipZone)) _hadRecentShipZone = true;

                _shipLocalFilter.UpdateSeatContext(frame.Actor.Locomotion, frame.Actor.SeatName, frame.Events, monotonicMs);
                Vec3 prevShipLocalPos;
                double prevShipLocalMonoMs;
                frame.Location.ShipLocalPosM = _shipLocalFilter.FilterShipLocalPos(ocr.ShipLocalPosM, frame.Location.ShipZone, frame.Actor.Locomotion, monotonicMs, out shipLocalRejected, out prevShipLocalPos, out prevShipLocalMonoMs);
                frame.Location.RadiusM = ocr.RadiusM;
                frame.Location.ElevationM = ocr.ElevationUnderCamM;
                frame.Location.AltitudeM = ocr.AltitudeM;
                frame.Location.AglM = ocr.AglM;

                if (ocr.CamDir != null)
                {
                    _hadRecentCamDir = true;
                    Vec3 priorToPush;
                    double priorMsToPush;
                    Vec3 stabilizedCamDir = _camDirFilter.Filter(ocr.CamDir, monotonicMs, out camDirGlitchDetected, out priorToPush, out priorMsToPush);
                    if (_adaptiveOcr != null && priorToPush != null) _adaptiveOcr.UpdateCamDirPrior(priorToPush, priorMsToPush, monotonicMs);
                    if (stabilizedCamDir != null) frame.Look.CamDir = stabilizedCamDir.Clone();
                    frame.SourceStatus.CamDirGlitchDetected = camDirGlitchDetected ? (bool?)true : null;
                    frame.Look.CamDirRaw = camDirGlitchDetected ? ocr.CamDir.Clone() : null;
                }
                frame.Look.FovDeg = ocr.FovDeg;
                frame.Look.FocalMm = ocr.Focal;

                if (_worldPosFusion.ApplyWorldPosition(frame, ocr, grpcConnected, grpcSpeedMps, grpcAgeMs, qtState, monotonicMs, _adaptiveOcr))
                    _hasLastAcceptedWorldPos = true;
                ShipLocalFilter.UpdateShipLocalVelocityFallback(frame, monotonicMs, shipLocalRejected, prevShipLocalPos, prevShipLocalMonoMs);
            }
            else { frame.SourceStatus.OcrOutlierRejected = false; }

            GrpcFrameMapper.ApplyRadarAltitudeFallback(frame, grpcConnected, grpc);
            _autoBookmarkDetector.ApplyToFrame(monotonicMs, frame, _config.Output != null && _config.Output.AutoBookmarkCombatEvents);
            return frame;
        }

        private static bool IsFrontendOrLoading(GameSection game)
        {
            if (game == null) return false;
            if (game.MenuOpen.HasValue && game.MenuOpen.Value) return true;
            if (!string.IsNullOrWhiteSpace(game.State))
            {
                if (game.State.IndexOf("FRONT_END", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    game.State.IndexOf("LOADING", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            if (!string.IsNullOrWhiteSpace(game.GameMode) &&
                string.Equals(game.GameMode.Trim(), "SC_Frontend", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        private void UpdateSchedulerAndRegion(DisplayInfoSnapshot ocrSnap, double monotonicMs, UnifiedTelemetryFrame unified, bool grpcConnected)
        {
            bool menuOpen = unified.Game != null && unified.Game.MenuOpen.HasValue && unified.Game.MenuOpen.Value;
            string gameState = unified.Game != null ? (unified.Game.State ?? string.Empty) : string.Empty;
            string gameMode = unified.Game != null ? (unified.Game.GameMode ?? string.Empty) : string.Empty;
            string loco = unified.Actor != null ? (unified.Actor.Locomotion ?? string.Empty) : string.Empty;
            bool inMenu = IsMenuOrFrontendState(gameState, gameMode, menuOpen);
            bool inGame = !inMenu && (string.IsNullOrEmpty(gameState) || gameState.IndexOf("IN_GAME", StringComparison.OrdinalIgnoreCase) >= 0);

            _captureScheduler.UpdateContext(
                inMenu,
                inGame && grpcConnected && (string.IsNullOrEmpty(loco) || loco.IndexOf("NONE", StringComparison.OrdinalIgnoreCase) >= 0),
                grpcConnected,
                unified.Vehicle != null ? unified.Vehicle.MasterMode : null,
                gameMode,
                unified.Movement != null ? unified.Movement.GCurrent : null,
                unified.Movement != null ? unified.Movement.GrpcSpeedMps : null,
                unified.CombatEvents != null && unified.CombatEvents.Count > 0,
                monotonicMs,
                unified.Vehicle != null ? unified.Vehicle.QtState : null);

            MiniCnnOcrEngine cnnEngine = _ocrEngine as MiniCnnOcrEngine;
            if (cnnEngine != null)
            {
                bool isSeatedInGrpcVehicle = grpcConnected &&
                    string.Equals(loco, "ACTOR_LOCOMOTION_STATE_SEATED", StringComparison.Ordinal) &&
                    unified.Vehicle != null &&
                    (!string.IsNullOrEmpty(unified.Vehicle.Name) || !string.IsNullOrEmpty(unified.Vehicle.ClassName));
                cnnEngine.SetGrpcVehicleContext(isSeatedInGrpcVehicle);
                if (!inMenu && (!string.IsNullOrEmpty(gameMode) || !string.IsNullOrEmpty(loco)))
                    cnnEngine.SetLayoutContext(gameMode, loco, !string.IsNullOrEmpty(unified.Location.Planet));
            }
            if (_config.Ocr == null || !_config.Ocr.AutoManageRegion || cnnEngine == null) return;

            bool hasTransition = false;
            if (unified.Events != null)
                for (int i = 0; i < unified.Events.Count; i++)
                    if (IsTransitionRecalibrateEvent(unified.Events[i])) { hasTransition = true; break; }

            RegionUpdateResult res = _regionTracker.UpdateFromOcrDiagnostic(ocrSnap, cnnEngine.GetGridDiagnosticSnapshot(), monotonicMs, gameState, gameMode, loco, menuOpen, hasTransition, inMenu);
            if (res.NeedsAtlasReset) cnnEngine.ResetAtlasCache();
            if (res.NeedsWinRtFallbackScan && !res.FallbackMonitor.IsEmpty && Interlocked.CompareExchange(ref _bgRecalibrateInFlight, 1, 0) == 0)
            {
                FusionRuntimeHelpers.LaunchWinRtFallback(
                    cnnEngine, _regionTracker, res, _config.Ocr.LanguageTag, _config.Ocr.EnableRowBandPacking, monotonicMs,
                    delegate() { return !_running || _disposed || _captureScheduler.InMenuOrLoading; },
                    delegate() { Interlocked.Exchange(ref _bgRecalibrateInFlight, 0); });
            }
            else if (res.NeedsMonitorScan && res.MonitorScanTargets != null &&
                     Interlocked.CompareExchange(ref _bgRecalibrateInFlight, 1, 0) == 0)
            {
                Rectangle[] targets = (Rectangle[])res.MonitorScanTargets.Clone();
                double scanMonoMs = monotonicMs;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        if (!_running || _disposed || _captureScheduler.InMenuOrLoading) return;
                        using (GdiRegionCaptureSource bgCap = new GdiRegionCaptureSource())
                        using (MiniCnnOcrEngine scratchEngine = cnnEngine.CreateIsolatedScanInstance())
                        {
                            RegionDetectionResult found = DisplayInfoRegionDetector.DetectAcrossMonitorsWithMiniCnn(targets, bgCap, scratchEngine);
                            if (!_running || _disposed || _captureScheduler.InMenuOrLoading) return;
                            if (found != null && found.Success && found.Region != null)
                            {
                                _regionTracker.ApplyMonitorScanResult(found, scanMonoMs);
                                cnnEngine.ResetAtlasCache();
                            }
                        }
                    }
                    catch { }
                    finally { Interlocked.Exchange(ref _bgRecalibrateInFlight, 0); }
                });
            }
        }

        private void ResetFusionFiltersAndCaches()
        {
            _worldPosFusion.Reset();
            _shipLocalFilter.Reset();
            _camDirFilter.Reset();
            _staticConsensus.Reset();
            _combatDetector.Reset();
            _autoBookmarkDetector.Reset();
            _hasLastAcceptedWorldPos = false;
            _hadRecentCamDir = false;
            _hadRecentShipZone = false;
            MiniCnnOcrEngine cnn = _ocrEngine as MiniCnnOcrEngine;
            if (cnn != null) cnn.ResetAtlasCache();
        }

        internal UnifiedTelemetryFrame BuildUnifiedFrameForTest(
            ulong frameSeq, DateTime capturedAtUtc, double monotonicMs, DisplayInfoSnapshot ocr,
            bool grpcConnected, TelemetryStreamResponse grpc, ulong grpcSeq, double? grpcAgeMs, List<string> events,
            out bool camDirGlitchDetected, out bool shipLocalRejected)
        {
            lock (_fusionLock)
            {
                return BuildUnifiedFrame(frameSeq, capturedAtUtc, monotonicMs, ocr, grpcConnected, grpc, grpcSeq, grpcAgeMs, events, out camDirGlitchDetected, out shipLocalRejected);
            }
        }

        internal bool HasLastAcceptedWorldPosForTest { get { return _hasLastAcceptedWorldPos; } }
        internal bool HadRecentCamDirForTest { get { return _hadRecentCamDir; } }
        internal bool HadRecentShipZoneForTest { get { return _hadRecentShipZone; } }
        internal LivePerfDiagSnapshot GetPerfDiagSnapshotForTest(double monoMs) { return _perfDiagTracker.GetSnapshot(monoMs); }
        internal LiveActorVitalsProbe LatestVitalsProbeForTest { get { return _latestVitalsProbe; } }

        // Compatibility forwarding wrappers preserved for v0.6.x tests & callers.
        public static bool ShouldEnableOversampling(ClientConfig config, IAdaptiveOcrEngine adaptiveOcr) { return false; }
        public static bool ShouldAcceptBackgroundRegion(CaptureRegionConfig current, RegionDetectionResult detected, bool currentHasBottomAnchor, bool currentMissingCamPos, out CaptureRegionConfig safeRegion)
            { return RegionAutoTracker.ShouldAcceptBackgroundRegion(current, detected, currentHasBottomAnchor, currentMissingCamPos, out safeRegion); }
        public static int ComputeEffectiveCaptureHz(int baseTargetHz, bool wantOversample, bool inMenuOrLoading, bool locomotionNoneInGame, int consecutiveEmptyOcrCount)
            { return CaptureScheduler.ComputeEffectiveCaptureHz(baseTargetHz, wantOversample, inMenuOrLoading, locomotionNoneInGame, consecutiveEmptyOcrCount); }
        public static int ComputeMaxAutoGrowWidth(int monitorWidth, double pitch) { return RegionAutoTracker.ComputeMaxAutoGrowWidth(monitorWidth, pitch); }
        public static bool IsMenuOrFrontendState(string gameState, string gameMode, bool menuOpen) { return CaptureScheduler.IsMenuOrFrontendState(gameState, gameMode, menuOpen); }
        public static bool IsTransitionRecalibrateEvent(string eventName) { return CaptureScheduler.IsTransitionRecalibrateEvent(eventName); }
        public static bool ShouldHoldPlanetFrameOnBlip(string lastPlanetFrame, double lastPlanetFrameMonoMs, double monotonicMs, string ocrWorldFrame, string ocrPlanet, double? ocrRadiusM, string qtState)
            { return WorldPositionFusion.ShouldHoldPlanetFrameOnBlip(lastPlanetFrame, lastPlanetFrameMonoMs, monotonicMs, ocrWorldFrame, ocrPlanet, ocrRadiusM, qtState); }
        public static Vec3 FilterCamDirStepForTest(Vec3 rawCamDir, double monotonicMs, ref Vec3 lastAccepted, ref double lastAcceptedMs, ref Vec3 pendingCandidate, ref int confirmCount, out bool glitchDetected)
        {
            int consecutiveRepairs = 0;
            return CamDirKinematicFilter.FilterStep(rawCamDir, monotonicMs, ref lastAccepted, ref lastAcceptedMs, ref pendingCandidate, ref confirmCount, ref consecutiveRepairs, out glitchDetected);
        }
        public static Vec3 FilterCamDirStepForTest(Vec3 rawCamDir, double monotonicMs, ref Vec3 lastAccepted, ref double lastAcceptedMs, ref Vec3 pendingCandidate, ref int confirmCount, ref int consecutiveRepairs, out bool glitchDetected)
            { return CamDirKinematicFilter.FilterStep(rawCamDir, monotonicMs, ref lastAccepted, ref lastAcceptedMs, ref pendingCandidate, ref confirmCount, ref consecutiveRepairs, out glitchDetected); }

        public void Dispose() { if (_disposed) return; _disposed = true; Stop(); }
    }
}

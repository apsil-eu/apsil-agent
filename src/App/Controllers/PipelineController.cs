using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using Apsil.Agent.Common;
using Apsil.Agent.Capture;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.App.Controllers
{
    public sealed class PipelineController : IDisposable
    {
        private readonly object _lifecycleLock = new object();
        private readonly IAgentExtension[] _extensions;
        private readonly bool _supportsProbe;

        private ClientConfig _activeConfig;
        private string _activeConfigPath = string.Empty;
        private string _lang = "en";

        private GrpcTelemetryMonitor _grpcMonitor;
        private IScreenCaptureSource _captureSource;
        private IOcrEngine _ocrEngine;
        private SessionRecorderSink _sessionRecorderSink;
        private DiagnosticMetricsSink _metricsSink;
        private InMemoryRingSink _ringSink;
        private CompositeSink _compositeSink;
        private TelemetryFusionEngine _fusionEngine;

        private volatile string _lastSavedPath = string.Empty;
        private volatile string _lastSavedNotice = string.Empty;
        private volatile string _clockSyncStatus = "Disabled (local clock)";
        private volatile string _lastDebugProbeDir = string.Empty;
        private volatile bool _disposed;

        public event Action<string> SegmentFinalized;
        public event Action<string> StatusToast;
        public event Action<CaptureRegionConfig> RegionAutoAdjusted;
        public event Action<string> ClockSyncUpdated;
        public event Action<bool> RunningStateChanged;

        public PipelineController(IAgentExtension[] extensions)
        {
            _extensions = extensions ?? new IAgentExtension[0];
            _supportsProbe = ExtensionHost.SupportsDiagnosticProbe(_extensions);
        }

        public bool IsRunning { get { TelemetryFusionEngine eng = _fusionEngine; return eng != null && eng.IsRunning; } }
        public bool SupportsDiagnosticProbe { get { return _supportsProbe; } }
        public bool IsInstantReplayMode { get { SessionRecorderSink rec = _sessionRecorderSink; return rec != null && rec.IsInstantReplayMode; } }
        public Rectangle VirtualContentBounds { get { TelemetryFusionEngine eng = _fusionEngine; return eng != null ? eng.VirtualContentBounds : Rectangle.Empty; } }
        public string ActiveOutputPath { get { SessionRecorderSink rec = _sessionRecorderSink; return rec != null ? (rec.ActiveOutputPath ?? string.Empty) : string.Empty; } }
        public string LastSavedPath { get { return _lastSavedPath ?? string.Empty; } }
        public string LastSavedNotice { get { return _lastSavedNotice ?? string.Empty; } }
        public string ClockSyncStatus { get { return _clockSyncStatus ?? string.Empty; } }
        public string LastDebugProbeDir { get { return _lastDebugProbeDir ?? string.Empty; } }

        public PipelineSnapshot CurrentSnapshot
        {
            get
            {
                TelemetryFusionEngine eng = _fusionEngine;
                if (eng != null)
                {
                    PipelineSnapshot live = eng.GetLiveDiagnostics();
                    if (live != null)
                    {
                        if (!string.IsNullOrEmpty(live.DebugProbeDir)) _lastDebugProbeDir = live.DebugProbeDir;
                        if (string.IsNullOrEmpty(live.ClockSyncSummary)) live.ClockSyncSummary = _clockSyncStatus;
                        return live;
                    }
                }
                return new PipelineSnapshot
                {
                    IsRunning = false,
                    RecordingMode = "IDLE",
                    ClockSyncSummary = _clockSyncStatus,
                    DebugProbeDir = _lastDebugProbeDir
                };
            }
        }

        public void SetLanguage(string lang)
        {
            _lang = UiStrings.NormalizeLang(lang);
            DiagnosticMetricsSink metrics = _metricsSink;
            if (metrics != null) metrics.SetLanguage(_lang);
        }

        public void Start(ClientConfig config, string configPath) { Start(config, configPath, null); }

        public void Start(ClientConfig config, string configPath, Rectangle[] monitorBounds)
        {
            if (_disposed) throw new ObjectDisposedException("PipelineController");
            if (config == null) throw new ArgumentNullException("config");

            ClientConfig cfg = config.Clone();
            cfg.NormalizeAndClamp();
            ExtensionHost.ApplyProfileCapturePolicy(cfg, ExtensionHost.AllowAdvancedCaptureModes(_extensions));
            string resolvedCfgPath = configPath ?? string.Empty;

            lock (_lifecycleLock)
            {
                if (_fusionEngine != null && _fusionEngine.IsRunning) return;
                _activeConfig = cfg;
                _activeConfigPath = resolvedCfgPath;

                try
                {
                    _grpcMonitor = new GrpcTelemetryMonitor(
                        cfg.Grpc.Host, cfg.Grpc.Port, cfg.Grpc.Passphrase, cfg.Grpc.ActionsIntervalMs);
                    _grpcMonitor.Start();

                    string outDir = ConfigStore.ResolveOutputDirectory(cfg.Output.OutputDir, resolvedCfgPath);
                    string backend = cfg.Capture != null ? cfg.Capture.Backend : "Auto";
                    _captureSource = ScreenCaptureFactory.Create(backend);
                    _ocrEngine = CreateOcrEngine(cfg, resolvedCfgPath);
                    _metricsSink = new DiagnosticMetricsSink();
                    _metricsSink.SetLanguage(_lang);
                    _ringSink = new InMemoryRingSink(64);

                    Action<Exception> onSinkError = delegate(Exception sinkEx)
                    {
                        TelemetryFusionEngine eng = _fusionEngine;
                        if (eng != null) eng.RecordSinkError(sinkEx);
                    };

                    Action<string> onSegmentFinalized = delegate(string savedPath)
                    {
                        if (string.IsNullOrEmpty(savedPath)) return;
                        _lastSavedPath = savedPath;
                        _lastSavedNotice = Path.GetFileName(savedPath);
                        SegmentFinalized?.Invoke(savedPath);
                        SessionRecorderSink rec = _sessionRecorderSink;
                        if (rec != null && rec.SplitCount > 0) StatusToast?.Invoke(UiStrings.Get(_lang, "ovl_toast_split"));
                    };

                    // SessionRecorderSink manages both binary (.apreplay) and opt-in JSONL sidecar
                    // (cfg.Output.EnableJsonlSink) to keep auto-split and instant replay consistent.
                    _sessionRecorderSink = new SessionRecorderSink(outDir, cfg.Output, cfg.Ocr.TargetHz, onSegmentFinalized, onSinkError);

                    List<ITelemetrySink> sinkList = new List<ITelemetrySink> { _sessionRecorderSink, _metricsSink, _ringSink };
                    AgentSinkContext sinkContext = new AgentSinkContext
                    {
                        Config = cfg,
                        ConfigPath = resolvedCfgPath,
                        OutputDirectory = outDir,
                        OnSinkError = onSinkError
                    };
                    ITelemetrySink[] extSinks = ExtensionHost.CreateSinks(_extensions, sinkContext);
                    for (int i = 0; i < extSinks.Length; i++)
                    {
                        if (extSinks[i] != null) sinkList.Add(extSinks[i]);
                    }
                    _compositeSink = new CompositeSink(sinkList.ToArray(), onSinkError);

                    _fusionEngine = new TelemetryFusionEngine(
                        cfg, _captureSource, _ocrEngine, _grpcMonitor, _compositeSink, _metricsSink,
                        _sessionRecorderSink.ActiveOutputPath);
                    if (monitorBounds != null && monitorBounds.Length > 0)
                    {
                        _fusionEngine.ConfigureAutoRegion(monitorBounds, OnEngineRegionAutoAdjusted);
                    }
                    _fusionEngine.Start();
                    StartClockSyncIfEnabled(cfg, _fusionEngine);
                }
                catch
                {
                    StopInternal(true);
                    throw;
                }
            }

            RunningStateChanged?.Invoke(true);
        }

        public void Stop(bool finalizeSinks)
        {
            bool wasRunning;
            lock (_lifecycleLock)
            {
                wasRunning = _fusionEngine != null || _grpcMonitor != null || _sessionRecorderSink != null;
                StopInternal(finalizeSinks);
            }
            if (wasRunning) RunningStateChanged?.Invoke(false);
        }

        public void TriggerBookmark()
        {
            TelemetryFusionEngine eng = _fusionEngine;
            if (eng == null || !eng.IsRunning) return;
            eng.TriggerBookmark();
            StatusToast?.Invoke(UiStrings.Get(_lang, "ovl_toast_bookmark"));
        }

        public void SaveInstantReplayNow()
        {
            SessionRecorderSink rec = _sessionRecorderSink;
            if (rec == null || !rec.IsInstantReplayMode) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                string saved = null;
                try { saved = rec.SaveInstantReplayNow(); } catch { }
                if (!string.IsNullOrEmpty(saved))
                {
                    _lastSavedPath = saved;
                    _lastSavedNotice = Path.GetFileName(saved);
                    SegmentFinalized?.Invoke(saved);
                    StatusToast?.Invoke(UiStrings.Get(_lang, "ovl_toast_saved"));
                }
                else
                {
                    StatusToast?.Invoke(UiStrings.Get(_lang, "ovl_toast_empty"));
                }
            });
        }

        public ShareExportResult ExportShareReplay(string inputPath, string outputPath, string displayAlias)
        {
            return Apsil.Agent.Common.OcrShareExporter.Export(inputPath, outputPath, displayAlias);
        }

        public void UpdateActiveCaptureRegion(CaptureRegionConfig region)
        {
            if (region == null) return;
            TelemetryFusionEngine eng = _fusionEngine;
            if (eng != null) eng.SetActiveCaptureRegion(region.Clone());
        }

        public bool SetDiagnosticProbeEnabled(bool enabled) { return SetDiagnosticProbeEnabled(enabled, null, 0); }

        public bool SetDiagnosticProbeEnabled(bool enabled, string tag, int maxCrops)
        {
            if (!_supportsProbe) return false;
            lock (_lifecycleLock)
            {
                if (_activeConfig != null && _activeConfig.Ocr != null)
                {
                    _activeConfig.Ocr.SaveOcrDebugCrops = enabled;
                    if (tag != null) _activeConfig.Ocr.DebugProbeTag = tag;
                    if (maxCrops > 0) _activeConfig.Ocr.DebugProbeMaxCrops = maxCrops;
                    _activeConfig.Ocr.NormalizeAndClamp();
                }
            }
            return true;
        }

        public IList<UnifiedTelemetryFrame> GetRecentFrames()
        {
            InMemoryRingSink ring = _ringSink;
            return ring != null ? ring.Snapshot() : new List<UnifiedTelemetryFrame>(0);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop(true);
        }

        private static IOcrEngine CreateOcrEngine(ClientConfig cfg, string configPath)
        {
            if (string.Equals(cfg.Ocr.EngineMode, "WinRtOnly", StringComparison.OrdinalIgnoreCase))
            {
                return new WinRtDisplayInfoOcrEngine(cfg.Ocr.LanguageTag, cfg.Ocr.EnableRowBandPacking);
            }
            string modelPath = ConfigStore.ResolveModelPath(configPath);
            return File.Exists(modelPath)
                ? (IOcrEngine)new MiniCnnOcrEngine(modelPath, cfg.Ocr.LanguageTag, cfg.Ocr.EnableRowBandPacking)
                : new WinRtDisplayInfoOcrEngine(cfg.Ocr.LanguageTag, cfg.Ocr.EnableRowBandPacking);
        }

        private void StartClockSyncIfEnabled(ClientConfig cfg, TelemetryFusionEngine activeEngine)
        {
            bool useBackend = cfg.ClockSync != null && cfg.ClockSync.EnableBackendTime;
            bool useSntp = cfg.ClockSync != null && cfg.ClockSync.EnableSntp;
            if (!useBackend && !useSntp)
            {
                _clockSyncStatus = "Disabled (local clock)";
                ClockSyncUpdated?.Invoke(_clockSyncStatus);
                return;
            }

            ClockSyncConfig syncCfg = cfg.ClockSync.Clone();

            ThreadPool.QueueUserWorkItem(delegate
            {
                ClockSyncResult res = null;
                try
                {
                    res = ClockSyncHelper.QueryWithGlobalBudget(syncCfg);
                }
                catch { }
                if (res != null && activeEngine != null && activeEngine.IsRunning) activeEngine.SetClockSyncResult(res);

                string summary = res != null
                    ? string.Format(CultureInfo.InvariantCulture, "{0}: {1:+0.0;-0.0;0.0}ms", res.Source, res.OffsetMs)
                    : "Unavailable (local clock)";
                _clockSyncStatus = summary;
                ClockSyncUpdated?.Invoke(summary);
            });
        }

        private void StopInternal(bool finalizeSinks)
        {
            if (_fusionEngine != null)
            {
                try { _fusionEngine.Stop(); } catch { }
                try { _fusionEngine.Dispose(); } catch { }
                _fusionEngine = null;
            }
            if (_grpcMonitor != null)
            {
                try { _grpcMonitor.Stop(); } catch { }
                try { _grpcMonitor.Dispose(); } catch { }
                _grpcMonitor = null;
            }
            if (finalizeSinks)
            {
                if (_compositeSink != null)
                {
                    try { _compositeSink.Flush(); } catch { }
                    try { _compositeSink.Dispose(); } catch { }
                    _compositeSink = null;
                }
                if (_sessionRecorderSink != null)
                {
                    try { _sessionRecorderSink.Dispose(); } catch { }
                    if (!string.IsNullOrEmpty(_sessionRecorderSink.LastSavedPath))
                    {
                        _lastSavedPath = _sessionRecorderSink.LastSavedPath;
                        _lastSavedNotice = Path.GetFileName(_sessionRecorderSink.LastSavedPath);
                    }
                    _sessionRecorderSink = null;
                }
                _ringSink = null;
            }
            if (_ocrEngine != null) { try { _ocrEngine.Dispose(); } catch { } _ocrEngine = null; }
            if (_captureSource != null) { try { _captureSource.Dispose(); } catch { } _captureSource = null; }
            _metricsSink = null;
        }

        private void OnEngineRegionAutoAdjusted(CaptureRegionConfig updated)
        {
            if (updated == null) return;
            RegionAutoAdjusted?.Invoke(updated.Clone());
            StatusToast?.Invoke(UiStrings.Get(_lang, "ovl_toast_region"));
        }
    }
}

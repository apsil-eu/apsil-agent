using System;
using System.Drawing;
using System.IO;
using System.Threading;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.App.Controllers
{
    public sealed class AutoRecordController : IDisposable
    {
        private readonly object _lock = new object();
        private readonly object _standbyEngineLock = new object();
        private MiniCnnOcrEngine _cachedStandbyEngine;
        private string _cachedModelPath = string.Empty;
        private string _cachedLangTag = string.Empty;
        private bool _cachedEnablePack;
        private int _standbyEngineCreateCount;
        private string _lang = "en";
        private bool _probeInFlight;
        private int _hitStreak;
        private DateTime _absentSinceUtc = DateTime.MinValue;
        private bool _startedByAutoRecord;
        private bool _manualStopSuppressed;
        private bool _lastEnabled;
        private volatile bool _disposed;

        public event Action<CaptureRegionConfig> StartRequested;
        public event Action StopRequested;
        public event Action<string> StatusToast;

        public int RequiredHitStreak { get; set; }
        public double StopAbsenceSeconds { get; set; }
        public double OutOfGameRearmSeconds { get; set; }
        public bool StartedByAutoRecord { get { lock (_lock) { return _startedByAutoRecord; } } }
        public bool ManualStopSuppressed { get { lock (_lock) { return _manualStopSuppressed; } } }
        public int HitStreak { get { lock (_lock) { return _hitStreak; } } }
        public bool IsProbeInFlight { get { lock (_lock) { return _probeInFlight; } } }
        internal int StandbyEngineCreateCount { get { lock (_standbyEngineLock) { return _standbyEngineCreateCount; } } }
        internal bool HasCachedStandbyEngine { get { lock (_standbyEngineLock) { return _cachedStandbyEngine != null; } } }

        internal MiniCnnOcrEngine GetOrCreateStandbyEngine(string modelPath, string langTag, bool enablePack)
        {
            string normPath = modelPath ?? string.Empty;
            string normLang = langTag ?? "en-US";
            lock (_standbyEngineLock)
            {
                if (_cachedStandbyEngine != null &&
                    string.Equals(_cachedModelPath, normPath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(_cachedLangTag, normLang, StringComparison.OrdinalIgnoreCase) &&
                    _cachedEnablePack == enablePack)
                {
                    return _cachedStandbyEngine;
                }
                DisposeStandbyEngineLocked();
                if (!File.Exists(normPath)) return null;
                _cachedStandbyEngine = new MiniCnnOcrEngine(normPath, normLang, enablePack);
                _cachedModelPath = normPath;
                _cachedLangTag = normLang;
                _cachedEnablePack = enablePack;
                _standbyEngineCreateCount++;
                return _cachedStandbyEngine;
            }
        }

        public void ReleaseStandbyCache()
        {
            lock (_standbyEngineLock)
            {
                DisposeStandbyEngineLocked();
            }
        }

        private void DisposeStandbyEngineLocked()
        {
            if (_cachedStandbyEngine != null)
            {
                try { _cachedStandbyEngine.Dispose(); } catch { }
                _cachedStandbyEngine = null;
            }
            _cachedModelPath = string.Empty;
            _cachedLangTag = string.Empty;
            _cachedEnablePack = false;
        }

        public AutoRecordController()
        {
            RequiredHitStreak = 2;
            StopAbsenceSeconds = 25.0;
            OutOfGameRearmSeconds = 15.0;
        }

        public void SetLanguage(string lang) { _lang = UiStrings.NormalizeLang(lang); }

        public void Reset()
        {
            lock (_lock)
            {
                _startedByAutoRecord = false; _hitStreak = 0; _absentSinceUtc = DateTime.MinValue;
                _manualStopSuppressed = false; _lastEnabled = false;
            }
        }

        public void NotifyManualToggle() { Reset(); }

        public void NotifyManualStart()
        {
            lock (_lock) { _manualStopSuppressed = false; _absentSinceUtc = DateTime.MinValue; _startedByAutoRecord = false; _hitStreak = 0; }
        }

        public void NotifyManualStop()
        {
            lock (_lock) { _manualStopSuppressed = true; _hitStreak = 0; _startedByAutoRecord = false; _absentSinceUtc = DateTime.MinValue; }
            StatusToast?.Invoke(UiStrings.Get(_lang, "auto_rec_paused_toast"));
        }

        public void Tick(PipelineSnapshot snap, bool isRunning, bool enabled) { Tick(snap, isRunning, enabled, DateTime.UtcNow); }

        public void Tick(PipelineSnapshot snap, bool isRunning, bool enabled, DateTime nowUtc)
        {
            if (_disposed) return;
            if (!enabled) { Reset(); return; }
            lock (_lock)
            {
                if (!_lastEnabled) { _manualStopSuppressed = false; _absentSinceUtc = DateTime.MinValue; }
                _lastEnabled = true;
            }
            bool inGame = IsInGameSnapshot(snap);
            if (isRunning)
            {
                bool shouldStop = false;
                lock (_lock)
                {
                    if (!_startedByAutoRecord) return;
                    if (inGame) _absentSinceUtc = DateTime.MinValue;
                    else if (_absentSinceUtc == DateTime.MinValue) _absentSinceUtc = nowUtc;
                    else if ((nowUtc - _absentSinceUtc).TotalSeconds >= StopAbsenceSeconds)
                    {
                        _startedByAutoRecord = false; _absentSinceUtc = DateTime.MinValue; shouldStop = true;
                    }
                }
                if (shouldStop) { StopRequested?.Invoke(); StatusToast?.Invoke(UiStrings.Get(_lang, "auto_record_stopped")); }
                return;
            }
            if (snap != null) HandleStandbyProbeResult(inGame, null, nowUtc);
        }

        public void ProbeStandbyAsync(ClientConfig config, string configPath, Rectangle[] monitors, bool isBlocked, Action<Action> dispatch)
        {
            if (_disposed || isBlocked || config == null) return;
            if (config.Output == null || !config.Output.AutoRecordOnInGame) { Reset(); return; }
            lock (_lock)
            {
                if (!_lastEnabled) { _manualStopSuppressed = false; _absentSinceUtc = DateTime.MinValue; }
                _lastEnabled = true;
                if (_probeInFlight) return;
                _probeInFlight = true;
            }
            string host = (config.Grpc != null && !string.IsNullOrWhiteSpace(config.Grpc.Host)) ? config.Grpc.Host.Trim() : "127.0.0.1";
            int port = config.Grpc != null ? config.Grpc.Port : 2942;
            string pass = config.Grpc != null ? (config.Grpc.Passphrase ?? string.Empty) : string.Empty;
            string modelPath = ConfigStore.ResolveModelPath(configPath);
            string langTag = (config.Ocr != null && !string.IsNullOrEmpty(config.Ocr.LanguageTag)) ? config.Ocr.LanguageTag : "en-US";
            bool enablePack = config.Ocr == null || config.Ocr.EnableRowBandPacking;
            Rectangle[] monitorCopy = monitors != null ? (Rectangle[])monitors.Clone() : new Rectangle[0];

            ThreadPool.QueueUserWorkItem(delegate
            {
                bool hit = false;
                CaptureRegionConfig detected = null;
                try
                {
                    bool grpcDefinitive = false;
                    if (!string.IsNullOrEmpty(pass))
                    {
                        GrpcTestResult grpcRes = GrpcTelemetryMonitor.TestConnection(host, port, pass, 1400);
                        if (grpcRes != null && grpcRes.Success)
                        {
                            if (grpcRes.IsInGame)
                            {
                                grpcDefinitive = true;
                                hit = true;
                            }
                            else
                            {
                                string gs = (grpcRes.GameState ?? string.Empty).ToUpperInvariant();
                                // Only treat gRPC negative as definitive when it explicitly confirms Frontend / Loading / Menu
                                if (gs.Contains("FRONT_END") || gs.Contains("LOADING") || grpcRes.MenuOpen == true)
                                {
                                    grpcDefinitive = true;
                                    hit = false;
                                }
                            }
                        }
                    }
                    Rectangle gameBounds;
                    if (!grpcDefinitive && File.Exists(modelPath) && monitorCopy.Length > 0 &&
                        WgcWindowCaptureSource.TryGetGameWindowBounds(out gameBounds))
                    {
                        using (WgcWindowCaptureSource cap = new WgcWindowCaptureSource())
                        {
                            lock (_standbyEngineLock)
                            {
                                MiniCnnOcrEngine cnn = GetOrCreateStandbyEngine(modelPath, langTag, enablePack);
                                if (cnn != null)
                                {
                                    RegionDetectionResult res = DisplayInfoRegionDetector.DetectAcrossMonitorsWithMiniCnn(monitorCopy, cap, cnn);
                                    if (res != null && res.Success && res.Region != null) { hit = true; detected = res.Region; }
                                }
                            }
                        }
                    }
                }
                catch { }
                Action finish = delegate
                {
                    lock (_lock) { _probeInFlight = false; }
                    if (!_disposed) HandleStandbyProbeResult(hit, detected, DateTime.UtcNow);
                };
                if (dispatch != null) { try { dispatch(finish); } catch { lock (_lock) { _probeInFlight = false; } } }
                else finish();
            });
        }

        public static bool IsInGameSnapshot(PipelineSnapshot snap)
        {
            if (snap == null || snap.LatestFrame == null) return false;
            UnifiedTelemetryFrame f = snap.LatestFrame;
            if (f.Game != null)
            {
                if (f.Game.MenuOpen.HasValue && f.Game.MenuOpen.Value) return false;
                if (!string.IsNullOrEmpty(f.Game.State))
                {
                    if (f.Game.State.IndexOf("FRONT_END", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        f.Game.State.IndexOf("LOADING", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return false;
                    }
                }
                if (!string.IsNullOrWhiteSpace(f.Game.GameMode) &&
                    string.Equals(f.Game.GameMode.Trim(), "SC_Frontend", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                if (!string.IsNullOrEmpty(f.Game.State) &&
                    f.Game.State.IndexOf("IN_GAME", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return (f.Location != null && f.Location.WorldPosM != null) || (f.Look != null && f.Look.CamDir != null);
        }

        public void Dispose() { _disposed = true; Reset(); ReleaseStandbyCache(); }

        public void HandleStandbyProbeResult(bool hit, CaptureRegionConfig detected, DateTime nowUtc)
        {
            bool shouldStart = false;
            int required = RequiredHitStreak < 1 ? 1 : RequiredHitStreak;
            double rearmSeconds = OutOfGameRearmSeconds < 0.0 ? 0.0 : OutOfGameRearmSeconds;
            lock (_lock)
            {
                if (_manualStopSuppressed)
                {
                    _hitStreak = 0;
                    if (hit) { _absentSinceUtc = DateTime.MinValue; return; }
                    if (_absentSinceUtc == DateTime.MinValue) _absentSinceUtc = nowUtc;
                    if ((nowUtc - _absentSinceUtc).TotalSeconds >= rearmSeconds)
                    {
                        _manualStopSuppressed = false; _absentSinceUtc = DateTime.MinValue;
                    }
                    return;
                }
                if (hit)
                {
                    _absentSinceUtc = DateTime.MinValue;
                    if (++_hitStreak >= required) { _hitStreak = 0; _startedByAutoRecord = true; shouldStart = true; }
                }
                else _hitStreak = 0;
            }
            if (shouldStart)
            {
                StartRequested?.Invoke(detected != null ? detected.Clone() : null);
                StatusToast?.Invoke(UiStrings.Get(_lang, "auto_record_started"));
            }
        }

        private string GetLocalizedOrFallback(string key, string frFallback, string enFallback)
        {
            string val = UiStrings.Get(_lang, key);
            if (!string.IsNullOrEmpty(val) && !string.Equals(val, key, StringComparison.Ordinal)) return val;
            return string.Equals(_lang, "fr", StringComparison.OrdinalIgnoreCase) ? frFallback : enFallback;
        }
    }
}

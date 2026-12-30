using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Apsil.Agent.Common
{
    public enum DiagSeverity
    {
        Nominal = 0,
        Warn = 1,
        Critical = 2
    }

    public enum PerfBottleneckKind
    {
        Unknown = 0,
        GpuBound = 1,
        CpuMain = 2,
        CpuRender = 3,
        Balanced = 4
    }

    public sealed class PerfDiagAnomaly
    {
        public string TimeLocal { get; set; }
        public string TimestampUtc { get; set; }
        public string Category { get; set; }
        public string Message { get; set; }
        public DiagSeverity Severity { get; set; }

        public PerfDiagAnomaly()
        {
            TimeLocal = string.Empty;
            TimestampUtc = string.Empty;
            Category = string.Empty;
            Message = string.Empty;
        }

        public PerfDiagAnomaly Clone() => new PerfDiagAnomaly
        {
            TimeLocal = TimeLocal,
            TimestampUtc = TimestampUtc,
            Category = Category,
            Message = Message,
            Severity = Severity
        };
    }

    /// <summary>Raw RAM-only GameFrame.Debug reading (never persisted in .apreplay).</summary>
    public sealed class LivePerfDiagRaw
    {
        public double MonotonicMs { get; set; }
        public DateTime UtcNow { get; set; }
        public bool InMenuOrLoading { get; set; }
        public double Fps { get; set; }
        public double FrameTimeMs { get; set; }
        public double MainThreadMs { get; set; }
        public double RenderThreadMs { get; set; }
        public bool HasGpuMs { get; set; }
        public double GpuMs { get; set; }
        public bool HasVram { get; set; }
        public uint VramUsedMb { get; set; }
        public uint VramBudgetMb { get; set; }
        public bool HasNetwork { get; set; }
        public double PingMs { get; set; }
        public double PacketLossPct { get; set; }
        public uint BitsPerSecondIn { get; set; }
        public uint BitsPerSecondOut { get; set; }
        public bool HasServer { get; set; }
        public double ServerFps { get; set; }
        public double ServerMinFrameMs { get; set; }
        public double ServerMaxFrameMs { get; set; }
        public uint ServerHitchCount { get; set; }
    }

    /// <summary>Evaluated RAM-only diagnostic snapshot (~1 Hz, zero write to .apreplay).</summary>
    public sealed class LivePerfDiagSnapshot
    {
        public long Revision { get; set; }
        public bool Available { get; set; }
        public double SampleMonotonicMs { get; set; }
        public string SampleUtc { get; set; }
        public double Fps { get; set; }
        public double FrameTimeMs { get; set; }
        public double MainThreadMs { get; set; }
        public double RenderThreadMs { get; set; }
        public bool HasGpuMs { get; set; }
        public double GpuMs { get; set; }
        public bool HasVram { get; set; }
        public uint VramUsedMb { get; set; }
        public uint VramBudgetMb { get; set; }
        public double VramPct { get; set; }
        public bool HasNetwork { get; set; }
        public double PingMs { get; set; }
        public double PacketLossPct { get; set; }
        public uint BitsPerSecondIn { get; set; }
        public uint BitsPerSecondOut { get; set; }
        public bool HasServer { get; set; }
        public double ServerFps { get; set; }
        public uint ServerHitchCount { get; set; }
        public uint ServerHitchDelta { get; set; }

        public PerfBottleneckKind Bottleneck { get; set; }
        public string BottleneckTag { get; set; }
        public DiagSeverity VramSeverity { get; set; }
        public DiagSeverity ServerSeverity { get; set; }
        public DiagSeverity NetSeverity { get; set; }
        public bool Pre30kAlert { get; set; }
        public double BwInZeroSec { get; set; }
        public string NetAlertTag { get; set; }
        public List<PerfDiagAnomaly> RecentAnomalies { get; set; }

        public LivePerfDiagSnapshot()
        {
            SampleUtc = string.Empty;
            BottleneckTag = string.Empty;
            NetAlertTag = string.Empty;
            RecentAnomalies = new List<PerfDiagAnomaly>();
        }

        public LivePerfDiagSnapshot Clone()
        {
            LivePerfDiagSnapshot c = (LivePerfDiagSnapshot)MemberwiseClone();
            c.RecentAnomalies = new List<PerfDiagAnomaly>(RecentAnomalies.Count);
            for (int i = 0; i < RecentAnomalies.Count; i++) c.RecentAnomalies.Add(RecentAnomalies[i].Clone());
            return c;
        }
    }

    /// <summary>Read-only RAM probe of ActorVitals &amp; live SoloHud extras (zero write to .apreplay / gel D4).</summary>
    public sealed class LiveActorVitalsProbe
    {
        public bool Available { get; set; }
        public int? IntoxicationLevel { get; set; }
        public double? HeartRate { get; set; }
        public double? OxygenCurrent { get; set; }
        public double? OxygenMax { get; set; }
        public bool? Breathable { get; set; }
        public string Locomotion { get; set; }
        public double? HungerFrac { get; set; }
        public double? ThirstFrac { get; set; }
        public uint? CrimeStat { get; set; }
        public bool? IfcsGSafeActive { get; set; }
        public bool IfcsGSafeDisabledByBoost { get; set; }
        public bool IsPuMode { get; set; }

        public string FormatDebugLine()
        {
            if (!Available) return "ActorVitals (RAM): -";
            string intox = IntoxicationLevel.HasValue ? IntoxicationLevel.Value.ToString(CultureInfo.InvariantCulture) : "-";
            string hr = HeartRate.HasValue ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} bpm", HeartRate.Value) : "-";
            string o2 = OxygenCurrent.HasValue
                ? (OxygenMax.HasValue && OxygenMax.Value > 0.0
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}/{1:0.0}", OxygenCurrent.Value, OxygenMax.Value)
                    : string.Format(CultureInfo.InvariantCulture, "{0:0.0}", OxygenCurrent.Value))
                : "-";
            string br = Breathable.HasValue ? (Breathable.Value ? "true" : "false") : "-";
            return string.Format(CultureInfo.InvariantCulture,
                "ActorVitals (RAM): intoxication_level={0} | heart_rate={1} | oxygen={2} | breathable={3}",
                intox, hr, o2, br);
        }
    }

    /// <summary>
    /// Evaluates GameDebugInfo at ~1 Hz in RAM with deterministic thresholds:
    /// GPU BOUND / CPU MAIN / CPU RENDER, VRAM >= 85% / >= 95% (VRAM FULL),
    /// Server FPS >= 20 / 10-19 / < 10 (SRV LAG) + hitches, Pre-30k (BwIn == 0 > 3.5s in-game or packet_loss > 5%).
    /// </summary>
    public sealed class PerfDiagTracker
    {
        public const double SampleIntervalMs = 950.0;
        public const double StaleTimeoutMs = 5000.0;
        public const double BwInZeroAlertSec = 3.5;
        public const double PacketLossCriticalPct = 5.0;
        public const double VramWarnPct = 85.0;
        public const double VramCriticalPct = 95.0;
        public const double ServerWarnFps = 20.0;
        public const double ServerCriticalFps = 10.0;
        public const int MaxAnomalies = 4;
        private const double AnomalyCategoryCooldownMs = 5000.0;

        private readonly object _lock = new object();
        private readonly List<PerfDiagAnomaly> _anomalies = new List<PerfDiagAnomaly>(MaxAnomalies + 1);
        private readonly Dictionary<string, double> _lastAnomalyByCatMs = new Dictionary<string, double>(StringComparer.Ordinal);

        private LivePerfDiagSnapshot _latest;
        private double _lastEvaluatedMonoMs = -1e9;
        private double _lastRawMonoMs = -1e9;
        private double _bwInZeroSinceMonoMs = -1.0;
        private uint? _prevServerHitchCount;
        private long _revision;

        public void Reset()
        {
            lock (_lock)
            {
                _anomalies.Clear();
                _lastAnomalyByCatMs.Clear();
                _latest = null;
                _lastEvaluatedMonoMs = -1e9;
                _lastRawMonoMs = -1e9;
                _bwInZeroSinceMonoMs = -1.0;
                _prevServerHitchCount = null;
            }
        }

        public bool Update(LivePerfDiagRaw raw, out LivePerfDiagSnapshot emittedSnapshot, out PerfDiagAnomaly newAnomaly)
        {
            emittedSnapshot = null;
            newAnomaly = null;
            if (raw == null) return false;

            lock (_lock)
            {
                _lastRawMonoMs = raw.MonotonicMs;

                // Continuous BwIn == 0 in-game stopwatch
                if (raw.HasNetwork && !raw.InMenuOrLoading && raw.BitsPerSecondIn == 0)
                {
                    if (_bwInZeroSinceMonoMs < 0.0) _bwInZeroSinceMonoMs = raw.MonotonicMs;
                }
                else
                {
                    _bwInZeroSinceMonoMs = -1.0;
                }
                double bwZeroSec = _bwInZeroSinceMonoMs >= 0.0 ? Math.Max(0.0, (raw.MonotonicMs - _bwInZeroSinceMonoMs) / 1000.0) : 0.0;

                bool pre30kNow = raw.HasNetwork && !raw.InMenuOrLoading &&
                                 (bwZeroSec > BwInZeroAlertSec || raw.PacketLossPct > PacketLossCriticalPct);
                bool wasPre30k = _latest != null && _latest.Pre30kAlert;

                bool intervalDue = (raw.MonotonicMs - _lastEvaluatedMonoMs) >= SampleIntervalMs;
                if (!intervalDue && !(pre30kNow && !wasPre30k)) return false;

                _lastEvaluatedMonoMs = raw.MonotonicMs;
                uint hitchDelta = 0;
                if (raw.HasServer)
                {
                    if (_prevServerHitchCount.HasValue && raw.ServerHitchCount >= _prevServerHitchCount.Value)
                        hitchDelta = raw.ServerHitchCount - _prevServerHitchCount.Value;
                    _prevServerHitchCount = raw.ServerHitchCount;
                }

                LivePerfDiagSnapshot snap = Evaluate(raw, bwZeroSec, hitchDelta);
                snap.Revision = ++_revision;

                newAnomaly = DetectAndRecordAnomalyLocked(snap, raw.UtcNow, raw.MonotonicMs);
                snap.RecentAnomalies = new List<PerfDiagAnomaly>(_anomalies.Count);
                for (int i = 0; i < _anomalies.Count; i++) snap.RecentAnomalies.Add(_anomalies[i].Clone());

                _latest = snap;
                emittedSnapshot = snap.Clone();
                return true;
            }
        }

        public LivePerfDiagSnapshot GetSnapshot(double currentMonoMs)
        {
            lock (_lock)
            {
                if (_latest == null || (currentMonoMs - _lastRawMonoMs) > StaleTimeoutMs)
                {
                    LivePerfDiagSnapshot unavail = new LivePerfDiagSnapshot { Available = false, Revision = _revision };
                    for (int i = 0; i < _anomalies.Count; i++) unavail.RecentAnomalies.Add(_anomalies[i].Clone());
                    return unavail;
                }
                return _latest.Clone();
            }
        }

        public static LivePerfDiagSnapshot Evaluate(LivePerfDiagRaw raw, double bwInZeroSec, uint hitchDelta)
        {
            LivePerfDiagSnapshot s = new LivePerfDiagSnapshot
            {
                Available = true,
                SampleMonotonicMs = raw.MonotonicMs,
                SampleUtc = (raw.UtcNow == default(DateTime) ? DateTime.UtcNow : raw.UtcNow).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                Fps = Sanitize(raw.Fps),
                FrameTimeMs = Sanitize(raw.FrameTimeMs),
                MainThreadMs = Sanitize(raw.MainThreadMs),
                RenderThreadMs = Sanitize(raw.RenderThreadMs),
                HasGpuMs = raw.HasGpuMs,
                GpuMs = raw.HasGpuMs ? Sanitize(raw.GpuMs) : 0.0,
                HasVram = raw.HasVram,
                VramUsedMb = raw.VramUsedMb,
                VramBudgetMb = raw.VramBudgetMb,
                HasNetwork = raw.HasNetwork,
                PingMs = Sanitize(raw.PingMs),
                PacketLossPct = Sanitize(raw.PacketLossPct),
                BitsPerSecondIn = raw.BitsPerSecondIn,
                BitsPerSecondOut = raw.BitsPerSecondOut,
                HasServer = raw.HasServer,
                ServerFps = Sanitize(raw.ServerFps),
                ServerHitchCount = raw.ServerHitchCount,
                ServerHitchDelta = hitchDelta,
                BwInZeroSec = Math.Round(Math.Max(0.0, bwInZeroSec), 1)
            };

            // 1. Bottleneck: max(MainThreadMs, RenderThreadMs) vs GpuMs
            double cpuMax = Math.Max(s.MainThreadMs, s.RenderThreadMs);
            if (s.HasGpuMs && s.GpuMs > 0.1)
            {
                if (s.GpuMs > cpuMax * 1.05) { s.Bottleneck = PerfBottleneckKind.GpuBound; s.BottleneckTag = "GPU BOUND"; }
                else if (s.MainThreadMs >= s.RenderThreadMs && s.MainThreadMs > 0.1) { s.Bottleneck = PerfBottleneckKind.CpuMain; s.BottleneckTag = "CPU MAIN"; }
                else if (s.RenderThreadMs > 0.1) { s.Bottleneck = PerfBottleneckKind.CpuRender; s.BottleneckTag = "CPU RENDER"; }
                else { s.Bottleneck = PerfBottleneckKind.Balanced; s.BottleneckTag = string.Empty; }
            }
            else if (cpuMax > 0.1)
            {
                if (s.MainThreadMs >= s.RenderThreadMs) { s.Bottleneck = PerfBottleneckKind.CpuMain; s.BottleneckTag = "CPU MAIN"; }
                else { s.Bottleneck = PerfBottleneckKind.CpuRender; s.BottleneckTag = "CPU RENDER"; }
            }

            // 2. VRAM saturation
            if (s.HasVram && s.VramBudgetMb > 0)
            {
                s.VramPct = Math.Round((s.VramUsedMb * 100.0) / s.VramBudgetMb, 1);
                if (s.VramPct >= VramCriticalPct) s.VramSeverity = DiagSeverity.Critical;
                else if (s.VramPct >= VramWarnPct) s.VramSeverity = DiagSeverity.Warn;
                else s.VramSeverity = DiagSeverity.Nominal;
            }

            // 3. Server health
            if (s.HasServer && s.ServerFps > 0.01)
            {
                if (s.ServerFps < ServerCriticalFps) s.ServerSeverity = DiagSeverity.Critical;
                else if (s.ServerFps < ServerWarnFps) s.ServerSeverity = DiagSeverity.Warn;
                else s.ServerSeverity = DiagSeverity.Nominal;
            }

            // 4. Pre-30k / Network alert
            if (s.HasNetwork && !raw.InMenuOrLoading)
            {
                bool bwZeroTrip = s.BitsPerSecondIn == 0 && bwInZeroSec > BwInZeroAlertSec;
                bool lossTrip = s.PacketLossPct > PacketLossCriticalPct;
                if (bwZeroTrip || lossTrip)
                {
                    s.Pre30kAlert = true;
                    s.NetSeverity = DiagSeverity.Critical;
                    s.NetAlertTag = bwZeroTrip
                        ? "30K ? \u00B7 BwIn 0"
                        : string.Format(CultureInfo.InvariantCulture, "30K ? \u00B7 LOSS {0:0}%", s.PacketLossPct);
                }
                else if (s.PingMs >= 180.0 || s.PacketLossPct >= 2.0)
                {
                    s.NetSeverity = DiagSeverity.Warn;
                }
            }
            return s;
        }

        private PerfDiagAnomaly DetectAndRecordAnomalyLocked(LivePerfDiagSnapshot s, DateTime utcNow, double monoMs)
        {
            string cat = null, msg = null;
            DiagSeverity sev = DiagSeverity.Nominal;

            if (s.Pre30kAlert)
            {
                cat = "NET";
                sev = DiagSeverity.Critical;
                msg = (s.BitsPerSecondIn == 0 && s.BwInZeroSec > BwInZeroAlertSec)
                    ? string.Format(CultureInfo.InvariantCulture, "BwIn=0 ({0:0}s) \u00B7 30K?", s.BwInZeroSec)
                    : string.Format(CultureInfo.InvariantCulture, "Loss {0:0.0}% \u00B7 30K?", s.PacketLossPct);
            }
            else if (s.VramSeverity == DiagSeverity.Critical)
            {
                cat = "VRAM";
                sev = DiagSeverity.Critical;
                msg = string.Format(CultureInfo.InvariantCulture, "{0:0}% VRAM FULL", s.VramPct);
            }
            else if (s.ServerSeverity == DiagSeverity.Critical)
            {
                cat = "SRV";
                sev = DiagSeverity.Critical;
                msg = string.Format(CultureInfo.InvariantCulture, "{0:0.0} FPS \u00B7 SRV LAG", s.ServerFps);
            }
            else if (s.ServerHitchDelta > 0)
            {
                cat = "SRV";
                sev = DiagSeverity.Warn;
                msg = string.Format(CultureInfo.InvariantCulture, "Hitch +{0} ({1:0.0} FPS)", s.ServerHitchDelta, s.ServerFps);
            }
            else if (s.VramSeverity == DiagSeverity.Warn)
            {
                cat = "VRAM";
                sev = DiagSeverity.Warn;
                msg = string.Format(CultureInfo.InvariantCulture, "{0:0}% ({1}/{2}M)", s.VramPct, s.VramUsedMb, s.VramBudgetMb);
            }
            else if (s.Fps > 0.1 && s.Fps < 30.0 && (s.MainThreadMs >= 25.0 || s.RenderThreadMs >= 25.0 || s.GpuMs >= 25.0))
            {
                if (s.Bottleneck == PerfBottleneckKind.GpuBound)
                {
                    cat = "GPU"; sev = DiagSeverity.Warn;
                    msg = string.Format(CultureInfo.InvariantCulture, "GPU {0:0.0}ms ({1:0} FPS)", s.GpuMs, s.Fps);
                }
                else
                {
                    cat = "CPU"; sev = DiagSeverity.Warn;
                    double cpuMs = Math.Max(s.MainThreadMs, s.RenderThreadMs);
                    msg = string.Format(CultureInfo.InvariantCulture, "{0} {1:0.0}ms", s.Bottleneck == PerfBottleneckKind.CpuRender ? "Render" : "Main", cpuMs);
                }
            }

            if (string.IsNullOrEmpty(cat)) return null;
            if (_lastAnomalyByCatMs.TryGetValue(cat, out double lastMs) && (monoMs - lastMs) < AnomalyCategoryCooldownMs)
                return null;

            _lastAnomalyByCatMs[cat] = monoMs;
            DateTime effUtc = utcNow == default(DateTime) ? DateTime.UtcNow : utcNow;
            PerfDiagAnomaly an = new PerfDiagAnomaly
            {
                TimeLocal = effUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                TimestampUtc = effUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                Category = cat,
                Message = msg,
                Severity = sev
            };
            _anomalies.Insert(0, an);
            while (_anomalies.Count > MaxAnomalies) _anomalies.RemoveAt(_anomalies.Count - 1);
            return an.Clone();
        }

        private static double Sanitize(double v) => (double.IsNaN(v) || double.IsInfinity(v) || v < 0.0) ? 0.0 : v;
    }

    /// <summary>
    /// Optional lightweight &lt;session&gt;.diag.jsonl writer (1 Hz or on anomaly, strictly outside .apreplay,
    /// zero identity/shard/mission/aUEC/CrimeStat fields, never read by OcrShareExporter).
    /// </summary>
    public sealed class PerfDiagJsonlWriter : IDisposable
    {
        public const long MaxFileBytes = 2L * 1024L * 1024L;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly object _lock = new object();
        private readonly string _filePath;
        private StreamWriter _writer;
        private long _bytesWritten;
        private bool _disposed;

        public string FilePath => _filePath;

        public PerfDiagJsonlWriter(string filePath)
        {
            _filePath = filePath ?? string.Empty;
        }

        public static string ResolveDiagPath(string outputDir, string sessionId, string activeReplayPath)
        {
            if (!string.IsNullOrWhiteSpace(activeReplayPath) &&
                activeReplayPath.EndsWith(".apreplay", StringComparison.OrdinalIgnoreCase))
            {
                return activeReplayPath.Substring(0, activeReplayPath.Length - ".apreplay".Length) + ".diag.jsonl";
            }
            string dir = string.IsNullOrWhiteSpace(outputDir) ? "captures" : outputDir;
            string stem = string.IsNullOrWhiteSpace(sessionId) ? "perf_diag" : sessionId;
            return Path.Combine(dir, stem + ".diag.jsonl");
        }

        public void WriteSample(LivePerfDiagSnapshot snap, PerfDiagAnomaly anomaly)
        {
            if (snap == null || !snap.Available || string.IsNullOrWhiteSpace(_filePath)) return;
            lock (_lock)
            {
                if (_disposed || _bytesWritten >= MaxFileBytes) return;
                try
                {
                    if (_writer == null)
                    {
                        string dir = Path.GetDirectoryName(_filePath);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                        _writer = new StreamWriter(new FileStream(_filePath, FileMode.Append, FileAccess.Write, FileShare.Read), Utf8NoBom);
                    }
                    Dictionary<string, object> row = new Dictionary<string, object>(18, StringComparer.Ordinal)
                    {
                        ["schema"] = "apsil_perf_diag/1",
                        ["ts_utc"] = snap.SampleUtc ?? string.Empty,
                        ["mono_ms"] = Math.Round(snap.SampleMonotonicMs, 1),
                        ["fps"] = Math.Round(snap.Fps, 1),
                        ["frame_ms"] = Math.Round(snap.FrameTimeMs, 2),
                        ["main_ms"] = Math.Round(snap.MainThreadMs, 2),
                        ["render_ms"] = Math.Round(snap.RenderThreadMs, 2),
                        ["gpu_ms"] = snap.HasGpuMs ? (object)Math.Round(snap.GpuMs, 2) : null,
                        ["bottleneck"] = snap.BottleneckTag ?? string.Empty,
                        ["vram_used_mb"] = snap.VramUsedMb,
                        ["vram_budget_mb"] = snap.VramBudgetMb,
                        ["vram_pct"] = Math.Round(snap.VramPct, 1),
                        ["srv_fps"] = Math.Round(snap.ServerFps, 1),
                        ["srv_hitch_delta"] = snap.ServerHitchDelta,
                        ["ping_ms"] = Math.Round(snap.PingMs, 1),
                        ["loss_pct"] = Math.Round(snap.PacketLossPct, 2),
                        ["bw_in_bps"] = snap.BitsPerSecondIn,
                        ["pre_30k"] = snap.Pre30kAlert
                    };
                    if (anomaly != null)
                        row["anomaly"] = "[" + anomaly.Category + "] " + anomaly.Message;
                    string line = JsonUtil.Serialize(row, 256);
                    _writer.WriteLine(line);
                    _writer.Flush();
                    _bytesWritten += line.Length + 2;
                }
                catch { }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                if (_writer != null)
                {
                    try { _writer.Flush(); _writer.Dispose(); } catch { }
                    _writer = null;
                }
            }
        }
    }
}

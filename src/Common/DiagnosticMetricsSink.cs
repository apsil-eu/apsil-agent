using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Apsil.Agent.Common
{
    public sealed class DiagnosticMetricsSink : ITelemetrySink
    {
        private const double WindowMs = 1000.0;
        private const double QualityWindowMs = 3000.0;
        private const int MaxSamples = 256;
        private const int MaxQualitySamples = 256;

        private struct LatencySample
        {
            public double TimestampMs;
            public double LatencyMs;
        }

        private struct QualitySample
        {
            public double TimestampMs;
            public bool OcrOk;
            public bool HasCamDir;
        }

        private readonly object _lock = new object();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Queue<double> _captureTicks = new Queue<double>(64);
        private readonly Queue<LatencySample> _ocrSamples = new Queue<LatencySample>(64);
        private readonly Queue<double> _fusionTicks = new Queue<double>(64);
        private readonly Queue<QualitySample> _qualitySamples = new Queue<QualitySample>(128);

        private double? _firstCaptureMs;
        private double? _firstOcrMs;
        private double? _firstFusionMs;
        private long _totalFrames;
        private long _outliersRejected;
        private long _ocrDrops;
        private bool _lastOcrOk;
        private string _lastOcrStatus = "Idle";
        private string _language = "fr";
        private UnifiedTelemetryFrame _latestFrame;
        private string[] _latestRawOcrLines = new string[0];

        public DiagnosticMetricsSink() { }

        public string Language
        {
            get { lock (_lock) { return _language; } }
        }

        public void SetLanguage(string lang)
        {
            lock (_lock) { _language = NormalizeLanguage(lang); }
        }

        private static string NormalizeLanguage(string lang)
        {
            if (!string.IsNullOrWhiteSpace(lang) && lang.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                return "en";
            }
            return "fr";
        }

        public double CaptureHz
        {
            get { lock (_lock) { double n = NowMs(); PruneTicks(_captureTicks, n); return ComputeRate(_captureTicks, _firstCaptureMs, n); } }
        }

        public double OcrHz
        {
            get { lock (_lock) { double n = NowMs(); PruneOcrSamples(n); return ComputeOcrRate(n); } }
        }

        public double FusionHz
        {
            get { lock (_lock) { double n = NowMs(); PruneTicks(_fusionTicks, n); return ComputeRate(_fusionTicks, _firstFusionMs, n); } }
        }

        public double AvgOcrLatencyMs
        {
            get { lock (_lock) { double n = NowMs(); PruneOcrSamples(n); return ComputeAvgLatency(); } }
        }

        public double P95OcrLatencyMs
        {
            get { lock (_lock) { double n = NowMs(); PruneOcrSamples(n); return ComputeP95Latency(); } }
        }

        public long TotalFrames
        {
            get { lock (_lock) { return _totalFrames; } }
        }

        public long OutliersRejected
        {
            get { lock (_lock) { return _outliersRejected; } }
        }

        public long OcrDrops
        {
            get { lock (_lock) { return _ocrDrops; } }
        }

        public void RecordOcrDrop()
        {
            lock (_lock) { _ocrDrops++; }
        }

        public void ResetDropCounter()
        {
            lock (_lock) { _ocrDrops = 0; }
        }

        public UnifiedTelemetryFrame LatestFrame
        {
            get { lock (_lock) { return _latestFrame; } }
        }

        public void RecordCaptureTick()
        {
            lock (_lock)
            {
                double nowMs = NowMs();
                if (!_firstCaptureMs.HasValue) _firstCaptureMs = nowMs;
                EnqueueBounded(_captureTicks, nowMs);
                PruneTicks(_captureTicks, nowMs);
            }
        }

        public void RecordOcrCompletion(double latencyMs)
        {
            RecordOcrCompletion(latencyMs, null);
        }

        public void RecordOcrCompletion(double latencyMs, IList<string> rawLines)
        {
            lock (_lock)
            {
                double nowMs = NowMs();
                if (!_firstOcrMs.HasValue) _firstOcrMs = nowMs;
                LatencySample sample;
                sample.TimestampMs = nowMs;
                sample.LatencyMs = (double.IsNaN(latencyMs) || double.IsInfinity(latencyMs) || latencyMs < 0.0) ? 0.0 : latencyMs;
                while (_ocrSamples.Count >= MaxSamples) _ocrSamples.Dequeue();
                _ocrSamples.Enqueue(sample);
                PruneOcrSamples(nowMs);

                if (rawLines != null && rawLines.Count > 0)
                {
                    List<string> cleaned = new List<string>(Math.Min(16, rawLines.Count));
                    for (int i = 0; i < rawLines.Count && cleaned.Count < 16; i++)
                    {
                        string l = rawLines[i];
                        if (!string.IsNullOrWhiteSpace(l)) cleaned.Add(l.Trim());
                    }
                    _latestRawOcrLines = cleaned.ToArray();
                }
            }
        }

        public void OnFrame(UnifiedTelemetryFrame frame)
        {
            if (frame == null) return;
            lock (_lock)
            {
                double nowMs = NowMs();
                if (!_firstFusionMs.HasValue) _firstFusionMs = nowMs;
                EnqueueBounded(_fusionTicks, nowMs);
                PruneTicks(_fusionTicks, nowMs);
                _totalFrames++;
                _latestFrame = frame;

                bool frameOcrOk = frame.SourceStatus != null && frame.SourceStatus.OcrOk && !frame.SourceStatus.OcrOutlierRejected;
                bool frameHasCam = frame.Look != null && frame.Look.CamDir != null;
                QualitySample qs;
                qs.TimestampMs = nowMs;
                qs.OcrOk = frameOcrOk;
                qs.HasCamDir = frameHasCam;
                while (_qualitySamples.Count >= MaxQualitySamples) _qualitySamples.Dequeue();
                _qualitySamples.Enqueue(qs);
                PruneQualitySamples(nowMs);

                if (frame.SourceStatus != null)
                {
                    if (frame.SourceStatus.OcrOutlierRejected)
                    {
                        _outliersRejected++;
                        _lastOcrOk = false;
                        _lastOcrStatus = "OutlierRejected";
                    }
                    else if (frame.SourceStatus.OcrOk)
                    {
                        _lastOcrOk = true;
                        _lastOcrStatus = "OK";
                    }
                    else
                    {
                        _lastOcrOk = false;
                        _lastOcrStatus = "NoParse";
                    }
                }
                else
                {
                    _lastOcrOk = false;
                    _lastOcrStatus = "NoStatus";
                }
            }
        }

        public PipelineSnapshot GetSnapshot(bool isRunning, string grpcStatus, double grpcHz, ulong? grpcLastSeq, string outputFilePath)
        {
            return GetSnapshot(isRunning, grpcStatus, grpcHz, grpcLastSeq, outputFilePath, null);
        }

        public PipelineSnapshot GetSnapshot(bool isRunning, string grpcStatus, double grpcHz, ulong? grpcLastSeq, string outputFilePath, string lang)
        {
            lock (_lock)
            {
                double nowMs = NowMs();
                PruneTicks(_captureTicks, nowMs);
                PruneOcrSamples(nowMs);
                PruneTicks(_fusionTicks, nowMs);
                PruneQualitySamples(nowMs);

                double ocrQualPct;
                double camDirPct;
                ComputeQualityPercents(out ocrQualPct, out camDirPct);

                PipelineSnapshot snap = new PipelineSnapshot();
                snap.IsRunning = isRunning;
                snap.CaptureHz = ComputeRate(_captureTicks, _firstCaptureMs, nowMs);
                snap.OcrHz = ComputeOcrRate(nowMs);
                snap.FusionHz = ComputeRate(_fusionTicks, _firstFusionMs, nowMs);
                snap.AvgOcrLatencyMs = ComputeAvgLatency();
                snap.P95OcrLatencyMs = ComputeP95Latency();
                snap.TotalFrames = _totalFrames;
                snap.OutliersRejected = _outliersRejected;
                snap.OcrOk = _lastOcrOk;
                snap.OcrQualityPct = ocrQualPct;
                snap.CamDirOkPct = camDirPct;
                snap.ActiveElapsedSec = (isRunning && _firstFusionMs.HasValue) ? Math.Max(0.0, (nowMs - _firstFusionMs.Value) / 1000.0) : 0.0;
                snap.LastOcrStatus = _lastOcrStatus ?? "Idle";
                snap.GrpcStatus = string.IsNullOrEmpty(grpcStatus) ? "Disconnected" : grpcStatus;
                snap.GrpcHz = (double.IsNaN(grpcHz) || double.IsInfinity(grpcHz) || grpcHz < 0.0) ? 0.0 : grpcHz;
                snap.GrpcLastSeq = grpcLastSeq;
                snap.OutputFilePath = outputFilePath ?? string.Empty;
                snap.LatestFrame = _latestFrame;
                snap.LatestRawOcrLines = new List<string>(_latestRawOcrLines);
                if (isRunning && _qualitySamples.Count >= 15)
                {
                    bool grpcConn = !string.IsNullOrEmpty(snap.GrpcStatus) &&
                                    snap.GrpcStatus.StartsWith("Connected", StringComparison.OrdinalIgnoreCase);
                    string effectiveLang = string.IsNullOrWhiteSpace(lang) ? _language : NormalizeLanguage(lang);
                    if (grpcConn && ocrQualPct < 5.0)
                    {
                        snap.OcrQualityWarning = string.Equals(effectiveLang, "en", StringComparison.Ordinal)
                            ? "r_DisplayInfo OFF (type r_DisplayInfo 3)"
                            : "r_DisplayInfo OFF (tapez r_DisplayInfo 3)";
                    }
                    else if (ocrQualPct < 75.0)
                        snap.OcrQualityWarning = "OCR LOW " + Math.Round(ocrQualPct).ToString(CultureInfo.InvariantCulture) + "%";
                    else if (camDirPct < 70.0)
                        snap.OcrQualityWarning = "CAMDIR LOW " + Math.Round(camDirPct).ToString(CultureInfo.InvariantCulture) + "%";
                }
                return snap;
            }
        }

        public void Flush() { }
        public void Dispose() { }

        private double NowMs() { return _clock.Elapsed.TotalMilliseconds; }

        private static void EnqueueBounded(Queue<double> q, double tsMs)
        {
            while (q.Count >= MaxSamples) q.Dequeue();
            q.Enqueue(tsMs);
        }

        private static void PruneTicks(Queue<double> q, double nowMs)
        {
            double cutoff = nowMs - WindowMs;
            while (q.Count > 0 && q.Peek() < cutoff) q.Dequeue();
        }

        private void PruneOcrSamples(double nowMs)
        {
            double cutoff = nowMs - WindowMs;
            while (_ocrSamples.Count > 0 && _ocrSamples.Peek().TimestampMs < cutoff) _ocrSamples.Dequeue();
        }

        private void PruneQualitySamples(double nowMs)
        {
            double cutoff = nowMs - QualityWindowMs;
            while (_qualitySamples.Count > 0 && _qualitySamples.Peek().TimestampMs < cutoff) _qualitySamples.Dequeue();
        }

        private void ComputeQualityPercents(out double ocrQualityPct, out double camDirOkPct)
        {
            int count = _qualitySamples.Count;
            if (count == 0) { ocrQualityPct = 0.0; camDirOkPct = 0.0; return; }
            int ocrOk = 0;
            int camOk = 0;
            foreach (QualitySample qs in _qualitySamples)
            {
                if (qs.OcrOk) ocrOk++;
                if (qs.HasCamDir) camOk++;
            }
            ocrQualityPct = (ocrOk * 100.0) / count;
            camDirOkPct = (camOk * 100.0) / count;
        }

        private static double ComputeRate(Queue<double> q, double? firstTsMs, double nowMs)
        {
            return ComputeRateCount(q.Count, firstTsMs, nowMs);
        }

        private double ComputeOcrRate(double nowMs)
        {
            return ComputeRateCount(_ocrSamples.Count, _firstOcrMs, nowMs);
        }

        private static double ComputeRateCount(int count, double? firstTsMs, double nowMs)
        {
            if (count == 0) return 0.0;
            if (count == 1) return 1.0;
            double spanSec = 1.0;
            if (firstTsMs.HasValue)
            {
                double elapsedMs = nowMs - firstTsMs.Value;
                if (elapsedMs < WindowMs) spanSec = Math.Max(0.1, elapsedMs / 1000.0);
            }
            return count / spanSec;
        }

        private double ComputeAvgLatency()
        {
            int count = _ocrSamples.Count;
            if (count == 0) return 0.0;
            double sum = 0.0;
            foreach (LatencySample s in _ocrSamples) sum += s.LatencyMs;
            return sum / count;
        }

        private double ComputeP95Latency()
        {
            int count = _ocrSamples.Count;
            if (count == 0) return 0.0;
            double[] arr = new double[count];
            int idx = 0;
            foreach (LatencySample s in _ocrSamples) arr[idx++] = s.LatencyMs;
            Array.Sort(arr);
            int p95Idx = (int)Math.Ceiling(0.95 * count) - 1;
            if (p95Idx < 0) p95Idx = 0;
            if (p95Idx >= count) p95Idx = count - 1;
            return arr[p95Idx];
        }
    }
}

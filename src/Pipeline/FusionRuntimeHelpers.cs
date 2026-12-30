using System;
using System.Drawing;
using System.Globalization;
using System.Threading;
using Apsil.Agent.Common;
using Apsil.Agent.Capture;
using Apsil.Agent.Ocr;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Pipeline
{
    internal static class FusionRuntimeHelpers
    {
        public static PipelineSnapshot BuildLiveDiagnostics(
            bool running,
            string outputFilePath,
            DiagnosticMetricsSink metricsSink,
            GrpcTelemetryMonitor grpcMonitor,
            IAdaptiveOcrEngine adaptiveOcr,
            IFrameDiagnosticProbe debugProbe,
            ClockSyncResult clockSync,
            long captureErrors,
            long ocrErrors,
            long sinkErrors,
            long ocrQueueDrops,
            long ocrEmptyDrops,
            long ocrDuplicateSkips,
            string lastSinkError,
            bool oversampleActive,
            LivePerfDiagSnapshot perfDiag = null,
            LiveActorVitalsProbe vitalsProbe = null,
            int ocrActiveWorkers = 1,
            bool ocrRescueWorkerActive = false,
            long ocrOutOfOrderDrops = 0)
        {
            string grpcStatus = "Disconnected";
            double grpcHz = 0.0;
            ulong? grpcLastSeq = null;
            if (grpcMonitor != null)
            {
                grpcStatus = grpcMonitor.Status.ToString();
                grpcHz = grpcMonitor.GrpcHz;
                TelemetryStreamResponse resp;
                DateTime rxUtc;
                ulong seq;
                if (grpcMonitor.TryGetLatest(out resp, out rxUtc, out seq)) grpcLastSeq = seq;
            }

            PipelineSnapshot snap = metricsSink.GetSnapshot(running, grpcStatus, grpcHz, grpcLastSeq, outputFilePath);
            snap.CaptureErrors = captureErrors;
            snap.OcrErrors = ocrErrors;
            snap.SinkErrors = sinkErrors;
            snap.OcrQueueDrops = ocrQueueDrops;
            snap.OcrEmptyDrops = ocrEmptyDrops;
            snap.OcrDuplicateSkips = ocrDuplicateSkips;
            snap.OcrOutOfOrderDrops = ocrOutOfOrderDrops;
            snap.OcrActiveWorkers = ocrActiveWorkers;
            snap.OcrRescueWorkerActive = ocrRescueWorkerActive;
            snap.LastSinkError = lastSinkError ?? string.Empty;
            snap.OversampleActive = oversampleActive;
            snap.PerfDiag = perfDiag;
            snap.VitalsProbe = vitalsProbe;
            if (adaptiveOcr != null)
            {
                snap.OcrBackend = adaptiveOcr.ActiveBackendName ?? "Auto";
                snap.OcrMeanNcc = adaptiveOcr.LastMeanNcc;
                snap.OcrAtlasHits = adaptiveOcr.AtlasHits;
                snap.OcrWinRtFallbacks = adaptiveOcr.WinRtFallbacks;
                snap.ReadinessHint = adaptiveOcr.ReadinessHint ?? "Ready";
            }
            else
            {
                snap.OcrBackend = "WinRT";
                snap.ReadinessHint = "WinRT Only";
            }
            if (debugProbe != null)
            {
                snap.DebugProbeSummary = debugProbe.GetStatusSummary();
                snap.DebugProbeDir = debugProbe.Enabled ? debugProbe.SessionDirectory : string.Empty;
            }
            if (clockSync != null && !string.IsNullOrEmpty(clockSync.Source) && !string.Equals(clockSync.Source, "local", StringComparison.OrdinalIgnoreCase))
            {
                snap.ClockSyncSummary = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} {1:+0.0;-0.0;0.0}ms (RTT {2:0.0}ms)",
                    clockSync.Source.ToUpperInvariant(),
                    clockSync.OffsetMs,
                    clockSync.RttMs);
            }
            return snap;
        }

        public static void EmitDebugProbe(
            IFrameDiagnosticProbe debugProbe,
            IOcrEngine ocrEngine,
            IAdaptiveOcrEngine adaptiveOcr,
            GrpcTelemetryMonitor grpcMonitor,
            UnifiedTelemetryFrame unified,
            DisplayInfoSnapshot ocrSnap,
            TelemetryStreamResponse grpcResp,
            ref Bitmap cropToDispose,
            bool winRtFallback,
            bool camDirGlitch,
            bool shipLocalRejected,
            bool hadRecentWorldPos,
            bool hadRecentCamDir,
            bool hadRecentShipZone)
        {
            MiniCnnOcrEngine cnnEngine = ocrEngine as MiniCnnOcrEngine;
            DiagnosticProbeFrameInput input = new DiagnosticProbeFrameInput
            {
                Frame = unified,
                OcrSnapshot = ocrSnap,
                GrpcResponse = grpcResp,
                NewUnknownFields = grpcMonitor != null ? grpcMonitor.DrainNewUnknownFields() : null,
                GridDiagnostic = cnnEngine != null ? cnnEngine.GetGridDiagnosticSnapshot() : null,
                BitmapClone = cropToDispose,
                OcrBackend = adaptiveOcr != null ? (adaptiveOcr.ActiveBackendName ?? "Auto") : "WinRT",
                MeanNcc = adaptiveOcr != null ? adaptiveOcr.LastMeanNcc : 0.0,
                WinRtFallbackOccurred = winRtFallback,
                CamDirGlitchDetected = camDirGlitch,
                ShipLocalRejected = shipLocalRejected,
                HadRecentWorldPos = hadRecentWorldPos,
                HadRecentCamDir = hadRecentCamDir,
                HadRecentShipZone = hadRecentShipZone,
                HasBookmark = unified.Events != null && unified.Events.Contains("USER_BOOKMARK")
            };
            cropToDispose = null;
            debugProbe.OnFrame(input);
        }

        public static void LaunchWinRtFallback(
            MiniCnnOcrEngine cnnEngine,
            RegionAutoTracker regionTracker,
            RegionUpdateResult res,
            string languageTag,
            bool enableRowBandPacking,
            double monotonicMs,
            Func<bool> shouldAbort,
            Action onFinished)
        {
            Rectangle monSnap = res.FallbackMonitor;
            bool hasBottom = res.CurrentHasBottomAnchor;
            bool missingCamPos = res.CurrentMissingCamPos;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (shouldAbort()) return;
                    Rectangle sw = DisplayInfoRegionDetector.ComputeSearchWindow(monSnap);
                    CaptureRegionConfig cfg = new CaptureRegionConfig { X = sw.X, Y = sw.Y, Width = sw.Width, Height = sw.Height };
                    cfg.NormalizeAndClamp();
                    using (GdiRegionCaptureSource bgCap = new GdiRegionCaptureSource())
                    using (WinRtDisplayInfoOcrEngine bgOcr = new WinRtDisplayInfoOcrEngine(languageTag, enableRowBandPacking))
                    using (CapturedFrame bgFrame = bgCap.CaptureRegion(cfg, 0, 0.0))
                    {
                        if (bgFrame == null || !bgFrame.HasImage || shouldAbort()) return;
                        RegionDetectionResult bgRes = DisplayInfoRegionDetector.DetectInBitmap(bgFrame.Image, sw.X, sw.Y, monSnap, bgOcr);
                        CaptureRegionConfig accepted;
                        if (regionTracker.ApplyBackgroundDetectionResult(bgRes, hasBottom, missingCamPos, monotonicMs, out accepted))
                            cnnEngine.ResetAtlasCache();
                    }
                }
                catch { }
                finally { onFinished(); }
            });
        }
    }
}

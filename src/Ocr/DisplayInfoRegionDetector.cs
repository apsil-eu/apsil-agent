using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text.RegularExpressions;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;

namespace Apsil.Agent.Ocr
{
    public sealed class RegionDetectionResult
    {
        public bool Success { get; set; }
        public CaptureRegionConfig Region { get; set; }
        public string Message { get; set; }
        public int MatchedAnchorCount { get; set; }
        public int DetectedLineCount { get; set; }
        public bool HasBottomPlanetBlock { get; set; }
        public List<string> DetectedLines { get; set; }

        public RegionDetectionResult()
        {
            Message = string.Empty;
            DetectedLines = new List<string>();
        }
    }

    public static partial class DisplayInfoRegionDetector
    {
        private static readonly Regex CoreTopRegex = new Regex(@"\bClient\s*:|\bCamDir\b|\bCamOir\b|\bFOV\s*:|\bZone\s*[:.]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex CoreBottomRegex = new Regex(@"Current\s+player\s+location|\bPlanet\s*[:.]|Ca(?:m|rn)P[o0]s[\s-]+Planet|\bRadius\s*[:.]|ElevationUnderCam|\bAltitude\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex LowestUsefulRegex = new Regex(@"\bRadius\s*[:.]|ElevationUnderCam|\bAltitude\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex CamPosRegex = new Regex(@"Ca(?:m|rn)P[o0]s[\s-]+Planet", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex WideCoordRegex = new Regex(@"Solar[\s_]*S[yv]st[e3]m|\bkm\b|Ca(?:m|rn)P[o0]s[\s-]+Planet|\bRadius\s*[:.]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex SupportAnchorRegex = new Regex(@"\bFPS\b|\bSession\s*:|\bShardId\s*:|UniverseTime|ServerTime|Working\s+Set|\bVRAM|\bEntities\s*:|\bComponent\s+updates|\bGame\s*:", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PuNetAnchorRegex = new Regex(@"\bShardId\s*:|Server\s+FPS|\bNet\s*:", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ExcludedBottomNoiseRegex = new Regex(@"\bEntities\s*:|\bComponent\s+updates|\bGame\s*:", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private sealed class DetectedRow
        {
            public string Text;
            public double MinX;
            public double MaxX;
            public double MinY;
            public double MaxY;
            public double MedianWordH;
            public bool IsCoreTop;
            public bool IsCoreBottom;
            public bool IsLowestUseful;
            public bool IsCamPos;
            public bool IsWideCoord;
            public bool IsExcludedBottomNoise;
            public bool IsAnchor;
        }

        public static bool IsSignificantRegionDiff(CaptureRegionConfig current, CaptureRegionConfig recommended, bool recommendedHasBottomBlock, bool currentMissingCamPos)
        {
            if (current == null || recommended == null) return false;
            if (Math.Abs(recommended.Height - current.Height) >= 24) return true;
            if (Math.Abs(recommended.Width - current.Width) >= 32) return true;
            if (Math.Abs(recommended.X - current.X) >= 24) return true;
            if (Math.Abs(recommended.Y - current.Y) >= 20) return true;
            return currentMissingCamPos && recommendedHasBottomBlock && recommended.Height > current.Height + 10;
        }

        public static string FormatRegionDiffSummary(CaptureRegionConfig current, CaptureRegionConfig recommended, bool hasBottomBlock)
        {
            if (current == null || recommended == null) return string.Empty;
            return string.Format(CultureInfo.InvariantCulture, "{0}x{1} -> {2}x{3}{4}",
                current.Width, current.Height, recommended.Width, recommended.Height, hasBottomBlock ? " (+CamPos)" : string.Empty);
        }

        public static CaptureRegionConfig ComputeAdaptiveTopRightEnvelope(Rectangle monitorBounds)
        {
            int width = Math.Min((int)Math.Round(monitorBounds.Width * 0.42, MidpointRounding.ToEven),
                                 Math.Max(560, (int)Math.Round(monitorBounds.Height * 0.74, MidpointRounding.ToEven)));
            if (width > monitorBounds.Width) width = monitorBounds.Width;
            if (width < 64) width = 64;
            int height = Math.Min((int)Math.Round(monitorBounds.Height * 0.44, MidpointRounding.ToEven),
                                  Math.Max(340, (int)Math.Round(monitorBounds.Height * 0.40, MidpointRounding.ToEven)));
            if (height > monitorBounds.Height) height = monitorBounds.Height;
            if (height < 64) height = 64;
            CaptureRegionConfig cfg = new CaptureRegionConfig { X = monitorBounds.Right - width, Y = monitorBounds.Top, Width = width, Height = height };
            cfg.NormalizeAndClamp();
            return cfg;
        }

        public static bool IsOversizedForMonitor(CaptureRegionConfig region, Rectangle monitorBounds)
        {
            if (region == null || monitorBounds.Width <= 0 || monitorBounds.Height <= 0) return false;
            return region.Width > (int)Math.Round(monitorBounds.Width * 0.50, MidpointRounding.ToEven) ||
                   region.Height > (int)Math.Round(monitorBounds.Height * 0.50, MidpointRounding.ToEven);
        }

        public static bool IsDefault1080pRegion(CaptureRegionConfig region)
        {
            if (region == null) return true;
            return region.X == 1190 && region.Y == 0 && region.Width == 730 && region.Height == 389;
        }

        public static RegionDetectionResult DetectAcrossMonitorsWithMiniCnn(Rectangle[] monitors, IScreenCaptureSource captureSource, MiniCnnOcrEngine cnnEngine)
        {
            RegionDetectionResult none = new RegionDetectionResult();
            if (monitors == null || monitors.Length == 0 || captureSource == null || cnnEngine == null)
            {
                none.Success = false;
                none.Message = "Auto-detect unavailable: missing monitor or Mini-CNN engine.";
                return none;
            }
            using (MiniCnnOcrEngine scanEngine = cnnEngine.CreateIsolatedScanInstance())
            {
                for (int i = 0; i < monitors.Length; i++)
                {
                    Rectangle mon = monitors[i];
                    CaptureRegionConfig envCfg = ComputeAdaptiveTopRightEnvelope(mon);
                    using (CapturedFrame frame = captureSource.CaptureRegion(envCfg, i + 1, 0.0))
                    {
                        if (frame == null || !frame.HasImage) continue;
                        byte[] bgra = frame.BgraBuffer;
                        if (bgra == null) { byte[] tmp = null; bgra = BgraBitmapUtil.ExtractBgra(frame.Image, ref tmp); }
                        scanEngine.ResetAtlasCache();
                        DisplayInfoSnapshot snap = scanEngine.RecognizeSnapshot(bgra, frame.Width, frame.Height, delegate() { return frame.Image; });
                        if (snap != null && snap.HasUsableData && (snap.WorldPosM != null || snap.CamDir != null || snap.ShipLocalPosM != null))
                        {
                            return new RegionDetectionResult
                            {
                                Success = true,
                                Region = envCfg,
                                HasBottomPlanetBlock = snap.WorldPosM != null || snap.RadiusM.HasValue,
                                MatchedAnchorCount = snap.RawLines != null ? snap.RawLines.Count : 0,
                                DetectedLineCount = snap.RawLines != null ? snap.RawLines.Count : 0,
                                DetectedLines = snap.RawLines ?? new List<string>(),
                                Message = string.Format(CultureInfo.InvariantCulture, "Auto-envelope OK ({0},{1} {2}x{3}) [{4}]", envCfg.X, envCfg.Y, envCfg.Width, envCfg.Height, snap.WorldFrame)
                            };
                        }
                    }
                }
            }
            none.Success = false;
            none.Message = "r_DisplayInfo not detected on any monitor. Enable r_DisplayInfo 3 in-game.";
            return none;
        }

        public static CaptureRegionConfig ComputeFallbackTopRight(Rectangle monitorBounds)
        {
            int width = Math.Min((int)(monitorBounds.Width * 0.38), (int)(monitorBounds.Height * 0.72));
            if (width < 420) width = 420;
            if (width > monitorBounds.Width) width = monitorBounds.Width;
            if (width < 64) width = 64;
            int height = (int)(monitorBounds.Height * 0.38);
            if (height < 260) height = 260;
            if (height > monitorBounds.Height) height = monitorBounds.Height;
            if (height < 64) height = 64;
            CaptureRegionConfig cfg = new CaptureRegionConfig { X = monitorBounds.Right - width, Y = monitorBounds.Top, Width = width, Height = height };
            cfg.NormalizeAndClamp();
            return cfg;
        }

        public static Rectangle ComputeSearchWindow(Rectangle monitorBounds)
        {
            int w = Math.Min((int)(monitorBounds.Width * 0.55), (int)(monitorBounds.Height * 1.05));
            if (w < 900) w = 900;
            if (w > monitorBounds.Width) w = monitorBounds.Width;
            int h = (int)(monitorBounds.Height * 0.54);
            if (h < 500) h = 500;
            if (h > monitorBounds.Height) h = monitorBounds.Height;
            return new Rectangle(monitorBounds.Right - w, monitorBounds.Top, w, h);
        }

        public static RegionDetectionResult DetectAcrossMonitors(Rectangle[] monitors, IScreenCaptureSource captureSource, WinRtDisplayInfoOcrEngine ocrEngine)
        {
            if (monitors == null || monitors.Length == 0 || captureSource == null || ocrEngine == null)
                return new RegionDetectionResult { Success = false, Message = "Auto-detect unavailable: missing monitor or OCR engine." };

            RegionDetectionResult bestFailure = null;
            for (int i = 0; i < monitors.Length; i++)
            {
                Rectangle mon = monitors[i];
                Rectangle searchWin = ComputeSearchWindow(mon);
                CaptureRegionConfig searchCfg = new CaptureRegionConfig { X = searchWin.X, Y = searchWin.Y, Width = searchWin.Width, Height = searchWin.Height };
                searchCfg.NormalizeAndClamp();
                using (CapturedFrame frame = captureSource.CaptureRegion(searchCfg, i + 1, 0.0))
                {
                    if (frame == null || frame.Image == null) continue;
                    RegionDetectionResult res = DetectInBitmap(frame.Image, searchWin.X, searchWin.Y, mon, ocrEngine);
                    if (res.Success) return res;
                    if (bestFailure == null || res.MatchedAnchorCount > bestFailure.MatchedAnchorCount) bestFailure = res;
                }
            }
            if (bestFailure != null) return bestFailure;
            return new RegionDetectionResult { Success = false, Message = "r_DisplayInfo not detected. Enable r_DisplayInfo 3 in-game." };
        }
    }
}

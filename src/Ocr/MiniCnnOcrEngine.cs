using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using Apsil.Agent.Common;

namespace Apsil.Agent.Ocr
{
    public sealed class OcrGridDiagnostic
    {
        public int RowCount { get; set; }
        public double Pitch { get; set; }
        public int ImgW { get; set; }
        public int ImgH { get; set; }
        public bool FastPathActive { get; set; }
        public int ShipZoneRowIdx { get; set; }
        public int PlanetZoneRowIdx { get; set; }
        public int SolarOrRootRowIdx { get; set; }
        public int CamPosRowIdx { get; set; }
        public int RadiusRowIdx { get; set; }
        public bool LeftEdgeClipped { get; set; }
        public bool BottomEdgeTight { get; set; }
        public int AnchorMinLeftPx { get; set; }
        public double AnchorMaxBottomY { get; set; }
        public bool HasBottomAnchor { get; set; }
        public bool HasLowestBottomAnchor { get; set; }
        public long FullScanCount { get; set; }
        public long FullScanContentionDrops { get; set; }
        public DateTime LastFullScanUtc { get; set; }

        public OcrGridDiagnostic()
        {
            ShipZoneRowIdx = -1;
            PlanetZoneRowIdx = -1;
            SolarOrRootRowIdx = -1;
            CamPosRowIdx = -1;
            RadiusRowIdx = -1;
            AnchorMinLeftPx = -1;
            LastFullScanUtc = DateTime.MinValue;
        }
    }

    /// <summary>
    /// Adaptive 30 Hz OCR engine backed by immutable MiniCnnModel (SCCNN01 v3/v4).
    /// Shares weights and row-layout cache across workers; allocates WinRT lazily only on fallback.
    /// </summary>
    public sealed partial class MiniCnnOcrEngine : IAdaptiveOcrEngine
    {
        private const double PeriodicResyncIntervalMs = 5000.0;
        private const double NoPlanetResyncIntervalMs = 1500.0;
        private const double WinRtFallbackCooldownMs = 1500.0;
        private const double SlowRadiusRefreshMs = 400.0;
        private const double SlowSolarRefreshMs = 100.0;
        private const double SlowShipZoneRefreshMs = 330.0;
        private const double SlowClientRefreshMs = 500.0;
        private const int MaxClientConsensusSamples = 5;
        private const double ShipZoneStaticMaeThreshold = 4.0;
        private const int RowSigSamples = 64;

        private sealed class SharedCnnState
        {
            public readonly MiniCnnModel Model;
            public readonly string LanguageTag;
            public readonly bool EnableRowBandPacking;
            public readonly object LayoutLock = new object();
            public readonly ContextLayoutCache LayoutCache = new ContextLayoutCache();
            public Func<DateTime> ClockOverride;

            public DateTime UtcNow()
            {
                Func<DateTime> fn = ClockOverride;
                return fn != null ? fn() : DateTime.UtcNow;
            }

            public string CurrentGameMode = string.Empty;
            public string CurrentLocomotion = string.Empty;
            public bool CurrentHasPlanetBlock;

            public int LastRowCount;
            public int LastImgW;
            public int LastImgH;
            public double LastPitch;
            public int ShipZoneRowIdx = -1;
            public int PlanetZoneRowIdx = -1;
            public int SolarOrRootRowIdx = -1;
            public int CamPosRowIdx = -1;
            public int RadiusRowIdx = -1;
            public int[] RowCropStartX;
            public int[] RowCropEndX;
            public string CachedClientLine;
            public int ClientSampleCount;
            public DateTime LastClientDecodeUtc = DateTime.MinValue;
            public string CachedLocationLine;
            public string CachedPlanetLine;
            public string CachedShipZoneLine;
            public int ShipZoneMissCount;
            public DateTime LastShipZoneDecodeUtc = DateTime.MinValue;
            public byte[] LastShipZoneRowSig;
            public string CachedSolarOrRootLine;
            public DateTime LastSolarDecodeUtc = DateTime.MinValue;
            public string CachedRadiusLine;
            public DateTime LastRadiusDecodeUtc = DateTime.MinValue;
            public DateTime LastFullScanUtc = DateTime.MinValue;
            public DateTime LastWinRtFallbackUtc = DateTime.MinValue;
            public bool LastCallUsedFastPath;
            public bool LastLeftEdgeClipped;
            public bool LastBottomEdgeTight;
            public int LastAnchorMinLeftPx = -1;
            public double LastAnchorMaxBottomY;
            public bool LastHasBottomAnchor;
            public bool LastHasLowestBottomAnchor;
            public long FullScanCount;
            public long FullScanContentionDrops;
            public int FullScanInFlight;
            public bool LastCamPosWasPhantom;
            public ulong LastCamDirRowHash;
            public double LastCamDirHashTickMs;
            public string LastCamDirRowText;
            public double LastCamDirRowProb;
            public ulong LastCamPosRowHash;
            public double LastCamPosHashTickMs;
            public string LastCamPosRowText;
            public double LastCamPosRowProb;

            public readonly object PriorLock = new object();
            public string PriorWorldFrame;
            public Vec3 PriorWorldPosM;
            public Vec3 PriorVelocityMps;
            public double PriorPosMonoMs;
            public double PriorPosNowMs;
            public double PriorPosUpdatedTickMs;
            public Vec3 PriorCamDir;
            public double PriorCamMonoMs;
            public double PriorCamNowMs;
            public double PriorCamUpdatedTickMs;
            public bool GrpcSeatedInVehicle;

            public long CnnHits;
            public long WinRtFallbacks;
            public long Top2Repairs;
            public long FastRowSkips;
            public long QuickRowShiftResyncs;
            public double LastMeanProb;

            public SharedCnnState(MiniCnnModel model, string languageTag, bool enableRowBandPacking)
            {
                Model = model;
                LanguageTag = string.IsNullOrWhiteSpace(languageTag) ? "en-US" : languageTag.Trim();
                EnableRowBandPacking = enableRowBandPacking;
            }

            public void ResetLayout()
            {
                lock (LayoutLock)
                {
                    LastImgW = 0;
                    LastImgH = 0;
                    ClientSampleCount = 0;
                    LastClientDecodeUtc = DateTime.MinValue;
                    ShipZoneMissCount = 0;
                    ClearActiveLayoutLocked();
                }
                lock (PriorLock)
                {
                    PriorWorldFrame = null;
                    PriorWorldPosM = null;
                    PriorVelocityMps = null;
                    PriorPosMonoMs = 0.0;
                    PriorPosNowMs = 0.0;
                    PriorPosUpdatedTickMs = 0.0;
                    PriorCamDir = null;
                    PriorCamMonoMs = 0.0;
                    PriorCamNowMs = 0.0;
                    PriorCamUpdatedTickMs = 0.0;
                }
            }

            public bool HasHealthyLayoutLocked()
            {
                return LastImgW > 0 && LastImgH > 0 && LastRowCount >= 2 &&
                       (CamPosRowIdx >= 0 || PlanetZoneRowIdx >= 0 || SolarOrRootRowIdx >= 0 || RadiusRowIdx >= 0);
            }

            public void SaveCurrentLayoutLocked(bool hasPlanetBlock)
            {
                if (!HasHealthyLayoutLocked()) return;
                ContextLayoutKey key = new ContextLayoutKey(LastImgW, LastImgH, CurrentGameMode, CurrentLocomotion, hasPlanetBlock);
                LayoutCache.Set(key, new ContextLayoutEntry
                {
                    ImgW = LastImgW, ImgH = LastImgH, RowCount = LastRowCount,
                    ShipZoneRowIdx = ShipZoneRowIdx, PlanetZoneRowIdx = PlanetZoneRowIdx,
                    SolarOrRootRowIdx = SolarOrRootRowIdx, CamPosRowIdx = CamPosRowIdx, RadiusRowIdx = RadiusRowIdx,
                    ClientRowIdx = 0, CamDirRowIdx = 1, RowCropStartX = RowCropStartX, RowCropEndX = RowCropEndX,
                    Pitch = LastPitch, CachedClientLine = CachedClientLine, CachedLocationLine = CachedLocationLine,
                    CachedPlanetLine = hasPlanetBlock ? CachedPlanetLine : null,
                    AnchorMinLeftPx = LastAnchorMinLeftPx, AnchorMaxBottomY = LastAnchorMaxBottomY,
                    HasBottomAnchor = LastHasBottomAnchor, HasLowestBottomAnchor = LastHasLowestBottomAnchor,
                    LastUpdatedMs = Environment.TickCount64
                });
            }

            public void ApplyLayoutEntryLocked(ContextLayoutEntry entry)
            {
                LastRowCount = entry.RowCount; LastImgW = entry.ImgW; LastImgH = entry.ImgH; LastPitch = entry.Pitch;
                ShipZoneRowIdx = entry.ShipZoneRowIdx; PlanetZoneRowIdx = entry.PlanetZoneRowIdx;
                SolarOrRootRowIdx = entry.SolarOrRootRowIdx; CamPosRowIdx = entry.CamPosRowIdx; RadiusRowIdx = entry.RadiusRowIdx;
                RowCropStartX = entry.RowCropStartX != null ? (int[])entry.RowCropStartX.Clone() : null;
                RowCropEndX = entry.RowCropEndX != null ? (int[])entry.RowCropEndX.Clone() : null;
                CachedClientLine = entry.CachedClientLine; CachedLocationLine = entry.CachedLocationLine; CachedPlanetLine = entry.CachedPlanetLine;
                CachedShipZoneLine = null; LastShipZoneDecodeUtc = DateTime.MinValue; LastShipZoneRowSig = null;
                CachedSolarOrRootLine = null; LastSolarDecodeUtc = DateTime.MinValue;
                CachedRadiusLine = null; LastRadiusDecodeUtc = DateTime.MinValue;
                LastAnchorMinLeftPx = entry.AnchorMinLeftPx; LastAnchorMaxBottomY = entry.AnchorMaxBottomY;
                LastHasBottomAnchor = entry.HasBottomAnchor; LastHasLowestBottomAnchor = entry.HasLowestBottomAnchor;
                LastLeftEdgeClipped = false; LastBottomEdgeTight = false; LastFullScanUtc = UtcNow();
            }

            public void ClearActiveLayoutLocked()
            {
                LastRowCount = 0; LastPitch = 0.0;
                ShipZoneRowIdx = -1; PlanetZoneRowIdx = -1; SolarOrRootRowIdx = -1; CamPosRowIdx = -1; RadiusRowIdx = -1;
                RowCropStartX = null; RowCropEndX = null;
                CachedClientLine = null; CachedLocationLine = null; CachedPlanetLine = null;
                CachedShipZoneLine = null; LastShipZoneDecodeUtc = DateTime.MinValue; LastShipZoneRowSig = null;
                CachedSolarOrRootLine = null; LastSolarDecodeUtc = DateTime.MinValue;
                CachedRadiusLine = null; LastRadiusDecodeUtc = DateTime.MinValue;
                LastLeftEdgeClipped = false; LastBottomEdgeTight = false; LastAnchorMinLeftPx = -1;
                LastAnchorMaxBottomY = 0.0; LastHasBottomAnchor = false; LastHasLowestBottomAnchor = false;
                LastFullScanUtc = DateTime.MinValue;
                LastCamPosWasPhantom = false;
                LastCamDirRowHash = 0UL; LastCamDirHashTickMs = 0.0; LastCamDirRowText = null; LastCamDirRowProb = 0.0;
                LastCamPosRowHash = 0UL; LastCamPosHashTickMs = 0.0; LastCamPosRowText = null; LastCamPosRowProb = 0.0;
            }
        }

        private readonly SharedCnnState _shared;
        internal Func<DateTime> ClockOverride { get { return _shared.ClockOverride; } set { _shared.ClockOverride = value; } }
        private byte[] _extractBuf;
        private readonly RowGridBuffers _gridBuf = new RowGridBuffers();
        private readonly MiniCnnWorkspace _ws = new MiniCnnWorkspace();
        private readonly byte[] _rowSigScratch = new byte[RowSigSamples];
        private readonly List<string> _linesBuf = new List<string>(16);
        private readonly DisplayInfoParseContext _parseCtxScratch = new DisplayInfoParseContext();
        private bool[] _decodedMask = new bool[32];
        private string[] _decodedTexts = new string[32];
        private int[] _decodedCrops = new int[32];
        private int[] _decodedCropEnds = new int[32];
        private int[] _decodedFirstCharT = new int[32];
        private int[] _decodedLastCharT = new int[32];
        private string[] _decodedAlts = new string[32];
        private double[] _decodedProbs = new double[32];
        private WinRtDisplayInfoOcrEngine _winRtFallback;
        private volatile bool _disposed;
        private int _lastOutT;

        public MiniCnnOcrEngine(string modelPath, string languageTag, bool enableRowBandPacking)
            : this(new SharedCnnState(MiniCnnModel.Load(modelPath), languageTag, enableRowBandPacking)) { }

        private MiniCnnOcrEngine(SharedCnnState shared) { _shared = shared; }

        public MiniCnnModel Model { get { return _shared.Model; } }
        public int ModelVersion { get { return _shared.Model != null ? _shared.Model.Version : 0; } }
        public string ActiveBackendName { get { return "MiniCNN"; } }
        public bool IsFastAtlasActive { get { return true; } }
        public double LastMeanNcc { get { return Volatile.Read(ref _shared.LastMeanProb); } }
        public long AtlasHits { get { return Interlocked.Read(ref _shared.CnnHits); } }
        public long WinRtFallbacks { get { return Interlocked.Read(ref _shared.WinRtFallbacks); } }
        public long Top2Repairs { get { return Interlocked.Read(ref _shared.Top2Repairs); } }
        public long FastRowSkips { get { return Interlocked.Read(ref _shared.FastRowSkips); } }
        public long QuickRowShiftResyncs { get { return Interlocked.Read(ref _shared.QuickRowShiftResyncs); } }
        public string ReadinessHint
        {
            get
            {
                int v = ModelVersion;
                return v > 0
                    ? ("Ready (Mini-CNN v" + v.ToString(CultureInfo.InvariantCulture) + ")")
                    : "Ready (Mini-CNN)";
            }
        }
        public ContextLayoutCache LayoutCache { get { return _shared.LayoutCache; } }

        private void EnsureRowScratch(int nRows)
        {
            if (_decodedMask.Length < nRows)
            {
                int cap = Math.Max(nRows, _decodedMask.Length * 2);
                _decodedMask = new bool[cap]; _decodedTexts = new string[cap]; _decodedCrops = new int[cap];
                _decodedCropEnds = new int[cap]; _decodedFirstCharT = new int[cap]; _decodedLastCharT = new int[cap];
                _decodedAlts = new string[cap]; _decodedProbs = new double[cap];
            }
            Array.Clear(_decodedMask, 0, nRows); Array.Clear(_decodedTexts, 0, nRows); Array.Clear(_decodedCrops, 0, nRows);
            Array.Clear(_decodedCropEnds, 0, nRows); Array.Clear(_decodedFirstCharT, 0, nRows);
            Array.Clear(_decodedLastCharT, 0, nRows); Array.Clear(_decodedAlts, 0, nRows);
            for (int pi = 0; pi < nRows; pi++) _decodedProbs[pi] = -1.0;
        }

        public static double ComputeRowLuminanceSignatureAndMae(byte[] bgra, int imgW, int imgH, double centerY, int cropStartX, int cropEndX, byte[] prevSig, byte[] curSig)
        {
            if (curSig == null || curSig.Length < RowSigSamples || bgra == null || imgW <= 0 || imgH <= 0) return 255.0;
            int y = (int)Math.Round(centerY, MidpointRounding.ToEven);
            if (y < 0) y = 0; else if (y >= imgH) y = imgH - 1;
            int sx = cropStartX < 0 ? 0 : (cropStartX >= imgW ? imgW - 1 : cropStartX);
            int ex = (cropEndX > sx && cropEndX <= imgW) ? cropEndX : imgW;
            int span = Math.Max(1, ex - sx);
            int rowBase = y * imgW * 4;
            bool hasPrev = (prevSig != null && prevSig.Length >= RowSigSamples);
            int diffSum = 0;
            for (int i = 0; i < RowSigSamples; i++)
            {
                int x = sx + (i * span) / RowSigSamples;
                if (x >= imgW) x = imgW - 1;
                int off = rowBase + x * 4;
                byte lum = (byte)((bgra[off] * 29 + bgra[off + 1] * 150 + bgra[off + 2] * 77) >> 8);
                curSig[i] = lum;
                if (hasPrev) { int d = lum - prevSig[i]; diffSum += (d < 0) ? -d : d; }
            }
            return hasPrev ? (diffSum / (double)RowSigSamples) : 255.0;
        }

        public OcrGridDiagnostic GetGridDiagnosticSnapshot()
        {
            lock (_shared.LayoutLock)
            {
                return new OcrGridDiagnostic
                {
                    RowCount = _shared.LastRowCount, Pitch = _shared.LastPitch, ImgW = _shared.LastImgW, ImgH = _shared.LastImgH,
                    FastPathActive = _shared.LastCallUsedFastPath, ShipZoneRowIdx = _shared.ShipZoneRowIdx,
                    PlanetZoneRowIdx = _shared.PlanetZoneRowIdx, SolarOrRootRowIdx = _shared.SolarOrRootRowIdx,
                    CamPosRowIdx = _shared.CamPosRowIdx, RadiusRowIdx = _shared.RadiusRowIdx,
                    LeftEdgeClipped = _shared.LastLeftEdgeClipped, BottomEdgeTight = _shared.LastBottomEdgeTight,
                    AnchorMinLeftPx = _shared.LastAnchorMinLeftPx, AnchorMaxBottomY = _shared.LastAnchorMaxBottomY,
                    HasBottomAnchor = _shared.LastHasBottomAnchor, HasLowestBottomAnchor = _shared.LastHasLowestBottomAnchor,
                    FullScanCount = _shared.FullScanCount, FullScanContentionDrops = Interlocked.Read(ref _shared.FullScanContentionDrops), LastFullScanUtc = _shared.LastFullScanUtc
                };
            }
        }

        public long FullScanContentionDrops { get { return Interlocked.Read(ref _shared.FullScanContentionDrops); } }

        public IOcrEngine CreateWorkerInstance()
        {
            if (_disposed) throw new ObjectDisposedException("MiniCnnOcrEngine");
            return new MiniCnnOcrEngine(_shared);
        }

        public MiniCnnOcrEngine CreateIsolatedScanInstance()
        {
            if (_disposed) throw new ObjectDisposedException("MiniCnnOcrEngine");
            return new MiniCnnOcrEngine(new SharedCnnState(_shared.Model, _shared.LanguageTag, _shared.EnableRowBandPacking));
        }

        public void UpdatePhysicalPrior(string worldFrame, Vec3 lastWorldPosM, Vec3 lastVelocityMps, double lastMonotonicMs, Vec3 lastSolarPosM, double nowMonotonicMs)
        {
            lock (_shared.PriorLock)
            {
                _shared.PriorWorldFrame = worldFrame;
                _shared.PriorWorldPosM = lastWorldPosM != null ? lastWorldPosM.Clone() : null;
                _shared.PriorVelocityMps = lastVelocityMps != null ? lastVelocityMps.Clone() : null;
                _shared.PriorPosMonoMs = lastMonotonicMs;
                _shared.PriorPosNowMs = nowMonotonicMs;
                _shared.PriorPosUpdatedTickMs = Environment.TickCount64;
            }
        }

        public void UpdateCamDirPrior(Vec3 lastCamDir, double lastMonotonicMs, double nowMonotonicMs)
        {
            lock (_shared.PriorLock)
            {
                _shared.PriorCamDir = lastCamDir != null ? lastCamDir.Clone() : null;
                _shared.PriorCamMonoMs = lastMonotonicMs;
                _shared.PriorCamNowMs = nowMonotonicMs;
                _shared.PriorCamUpdatedTickMs = Environment.TickCount64;
            }
        }

        public void SetGrpcVehicleContext(bool seatedInVehicle)
        {
            lock (_shared.PriorLock) { _shared.GrpcSeatedInVehicle = seatedInVehicle; }
        }

        private DisplayInfoParseContext BuildParseContext()
        {
            DisplayInfoParseContext ctx = _parseCtxScratch;
            ctx.ExpectedCamDir = null; ctx.ExpectedWorldPosM = null; ctx.MaxWorldStepM = 0.0; ctx.IsSeatedInGrpcVehicle = false;
            double nowTick = Environment.TickCount64;
            lock (_shared.PriorLock)
            {
                ctx.IsSeatedInGrpcVehicle = _shared.GrpcSeatedInVehicle;
                bool camFresh = _shared.PriorCamDir != null && (_shared.PriorCamUpdatedTickMs <= 0.0 || (nowTick - _shared.PriorCamUpdatedTickMs) <= 2000.0);
                if (camFresh) ctx.ExpectedCamDir = _shared.PriorCamDir.Clone();
                bool posFresh = _shared.PriorWorldPosM != null && (_shared.PriorPosUpdatedTickMs <= 0.0 || (nowTick - _shared.PriorPosUpdatedTickMs) <= 2000.0);
                if (posFresh)
                {
                    double dt = Math.Max(0.0, Math.Min(0.5, (_shared.PriorPosNowMs - _shared.PriorPosMonoMs) / 1000.0));
                    Vec3 p = _shared.PriorWorldPosM, v = _shared.PriorVelocityMps;
                    ctx.ExpectedWorldPosM = new Vec3(p.X + (v != null ? v.X * dt : 0.0), p.Y + (v != null ? v.Y * dt : 0.0), p.Z + (v != null ? v.Z * dt : 0.0));
                    double spd = v != null ? Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z) : 500.0;
                    ctx.MaxWorldStepM = Math.Max(25.0, spd * Math.Max(0.05, dt + 0.06) * 2.0 + 35.0);
                }
            }
            return ctx;
        }

        public void ResetAtlasCache() { _shared.ResetLayout(); }
        public void ClearLayoutCache() { _shared.LayoutCache.InvalidateAll(); }

        public bool SetLayoutContext(string gameMode, string locomotion)
        {
            string normMode = ContextLayoutKey.NormalizeToken(gameMode);
            string normLoco = ContextLayoutKey.NormalizeToken(locomotion);
            lock (_shared.LayoutLock)
            {
                bool same = StringComparer.OrdinalIgnoreCase.Equals(_shared.CurrentGameMode, normMode) &&
                            StringComparer.OrdinalIgnoreCase.Equals(_shared.CurrentLocomotion, normLoco);
                if (same && _shared.HasHealthyLayoutLocked()) return true;
                _shared.SaveCurrentLayoutLocked(_shared.CurrentHasPlanetBlock);
                _shared.CurrentGameMode = normMode;
                _shared.CurrentLocomotion = normLoco;
                if (_shared.LastImgW > 0 && _shared.LastImgH > 0)
                {
                    ContextLayoutEntry eTrue, eFalse;
                    bool hasTrue = _shared.LayoutCache.TryGet(new ContextLayoutKey(_shared.LastImgW, _shared.LastImgH, normMode, normLoco, true), out eTrue);
                    bool hasFalse = _shared.LayoutCache.TryGet(new ContextLayoutKey(_shared.LastImgW, _shared.LastImgH, normMode, normLoco, false), out eFalse);
                    if (hasTrue || hasFalse)
                    {
                        bool pickTrue = hasTrue && (!hasFalse || eTrue.LastUpdatedMs >= eFalse.LastUpdatedMs);
                        _shared.CurrentHasPlanetBlock = pickTrue;
                        _shared.ApplyLayoutEntryLocked(pickTrue ? eTrue : eFalse);
                        return true;
                    }
                }
                if (!same) _shared.ClearActiveLayoutLocked();
                return false;
            }
        }

        public bool SetLayoutContext(string gameMode, string locomotion, bool hasPlanetBlock)
        {
            string normMode = ContextLayoutKey.NormalizeToken(gameMode);
            string normLoco = ContextLayoutKey.NormalizeToken(locomotion);
            lock (_shared.LayoutLock)
            {
                bool same = StringComparer.OrdinalIgnoreCase.Equals(_shared.CurrentGameMode, normMode) &&
                            StringComparer.OrdinalIgnoreCase.Equals(_shared.CurrentLocomotion, normLoco) &&
                            _shared.CurrentHasPlanetBlock == hasPlanetBlock;
                if (same && _shared.HasHealthyLayoutLocked()) return true;
                _shared.SaveCurrentLayoutLocked(_shared.CurrentHasPlanetBlock);
                _shared.CurrentGameMode = normMode;
                _shared.CurrentLocomotion = normLoco;
                _shared.CurrentHasPlanetBlock = hasPlanetBlock;
                if (_shared.LastImgW > 0 && _shared.LastImgH > 0)
                {
                    ContextLayoutEntry entry;
                    if (_shared.LayoutCache.TryGet(new ContextLayoutKey(_shared.LastImgW, _shared.LastImgH, normMode, normLoco, hasPlanetBlock), out entry))
                    {
                        _shared.ApplyLayoutEntryLocked(entry);
                        return true;
                    }
                }
                if (!same) _shared.ClearActiveLayoutLocked();
                return false;
            }
        }
    }
}

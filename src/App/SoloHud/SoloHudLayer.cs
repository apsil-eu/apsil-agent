using System;
using System.Collections.Generic;
using System.Drawing;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    /// <summary>
    /// Opt-in contextual Solo HUD rendered inside LayeredOverlayHost (4K-native EffectiveScale * BlockScale).
    /// Supports homothetic resize handle / Ctrl+Wheel zoom (0.75x..1.50x) and normalized 0..1 screen anchors.
    /// Delegates all vector drawing to AvionicsHudDraw (shared with SoloHudConfigView live preview).
    /// </summary>
    public sealed class SoloHudLayer : IOverlayLayerProvider, IOverlayInteractiveLayer
    {
        public const string DragBlockSoloHud = "solo-hud";
        private const int GPeakWindowMs = 5000;
        private const int LensHysteresisMs = 600;

        private readonly Queue<GPeakSample> _gHistory = new Queue<GPeakSample>(64);
        private readonly SoloHudGTolTracker _gTolTracker = new SoloHudGTolTracker();
        private readonly SoloHudFpsEvaTracker _fpsEvaTracker = new SoloHudFpsEvaTracker();
        private readonly SoloHudRacingTracker _racingTracker = new SoloHudRacingTracker();
        private readonly SoloHudBankTracker _bankTracker = new SoloHudBankTracker();
        private readonly Font _externalMonoFont;
        private Font _cachedHero, _cachedMono, _cachedSmall;
        private StringFormat _cachedFmt;
        private int _cachedFontKey;
        private readonly string _configPath;
        private SoloHudConfig _config;
        private bool _isDirty = true, _colorblind, _layoutUnlocked, _allowPreviewOnUnlock, _disposed;
        private string _lang = "fr";
        private SoloHudLens _lastLens = SoloHudLens.Hidden;
        private SoloHudLens _pendingLens = SoloHudLens.Hidden;
        private long _pendingLensSinceTickMs;
        private Rectangle _lastBoundsLocal = Rectangle.Empty;
        private double? _prevAglM;
        private long _prevAglTickMs;
        private ulong _lastTrackedFrameSeq = ulong.MaxValue;
        private double _lastTrackedMonoMs = -1.0;

        private struct GPeakSample { public long TickMs; public double GAbs; }

        public SoloHudLayer() : this(null, null, null) { }
        public SoloHudLayer(SoloHudConfig config, Font externalMonoFont = null) : this(config, externalMonoFont, null) { }
        public SoloHudLayer(SoloHudConfig config, Font externalMonoFont, string configPath)
        {
            _externalMonoFont = externalMonoFont;
            _configPath = string.IsNullOrWhiteSpace(configPath) ? SoloHudConfig.DefaultPath : configPath;
            _config = config != null ? config.Clone() : new SoloHudConfig();
            _config.NormalizeAndClamp();
        }

        public event Action<SoloHudConfig> LayoutCommitted;

        public string LayerId => OverlayZoneRegistry.ZoneContextualHud;
        public int ZOrder => 30;
        public bool IsVisible => !_disposed && _config != null && (_config.Enabled || _config.PreviewMode || (_layoutUnlocked && _allowPreviewOnUnlock));
        public bool IsDirty => _isDirty;
        public bool ColorblindMode { get => _colorblind; set { if (_colorblind != value) { _colorblind = value; _isDirty = true; } } }
        public string Language { get => _lang; set { string v = string.IsNullOrEmpty(value) ? "fr" : value; if (_lang != v) { _lang = v; _isDirty = true; } } }
        public bool LayoutUnlocked { get => _layoutUnlocked; set { if (_layoutUnlocked != value) { _layoutUnlocked = value; _isDirty = true; } } }
        public bool AllowPreviewOnUnlock { get => _allowPreviewOnUnlock; set { if (_allowPreviewOnUnlock != value) { _allowPreviewOnUnlock = value; _isDirty = true; } } }
        public SoloHudLens LastResolvedLens => _lastLens;
        public Rectangle LastBoundsLocal => _lastBoundsLocal;
        public bool LastTerrainAlert { get; private set; }
        public LiveGTolSnapshot LastGTol => _gTolTracker.Latest;
        public LiveFpsEvaSnapshot LastFpsEva => _fpsEvaTracker.Latest;
        public LiveRacingSnapshot LastRacing => _racingTracker.Latest;
        public LiveRacingBankSnapshot LastRacingBank => _bankTracker.Latest;
        public SoloHudConfig CurrentConfig => _config.Clone();

        public void TriggerFormationLap()
        {
            _racingTracker.TriggerFormationLap();
            _isDirty = true;
        }

        public void ResetLiveTrackers()
        {
            _gTolTracker.Reset();
            _fpsEvaTracker.Reset();
            _racingTracker.Reset();
            _bankTracker.Reset();
            _lastTrackedFrameSeq = ulong.MaxValue;
            _lastTrackedMonoMs = -1.0;
            _isDirty = true;
        }

        public SoloHudLiveState TickLiveTrackers(UnifiedTelemetryFrame frame, LiveActorVitalsProbe vitalsProbe)
        {
            if (frame == null)
            {
                return new SoloHudLiveState { GTol = _gTolTracker.Latest, FpsEva = _fpsEvaTracker.Latest, Racing = _racingTracker.Latest, RacingBank = _bankTracker.Latest };
            }
            if (frame.FrameSeq != _lastTrackedFrameSeq || Math.Abs(frame.MonotonicMs - _lastTrackedMonoMs) > 0.5)
            {
                _lastTrackedFrameSeq = frame.FrameSeq;
                _lastTrackedMonoMs = frame.MonotonicMs;
                double nowSec = frame.MonotonicMs > 0.0 ? (frame.MonotonicMs / 1000.0) : (Environment.TickCount64 / 1000.0);
                _gTolTracker.Update(frame, vitalsProbe, _config != null ? _config.ArmorProfile : SoloHudArmorProfile.FlightSuit, nowSec);
                _fpsEvaTracker.Update(frame, vitalsProbe, nowSec);
                SoloHudLens resolved = SoloHudContextResolver.Resolve(frame, MapPresetToLensMode(_config.PresetMode, _config.LensMode));
                if (resolved == SoloHudLens.Racing)
                {
                    _racingTracker.Update(frame, nowSec);
                    _bankTracker.Update(frame, nowSec);
                }
            }
            return new SoloHudLiveState { GTol = _gTolTracker.Latest, FpsEva = _fpsEvaTracker.Latest, Racing = _racingTracker.Latest, RacingBank = _bankTracker.Latest };
        }

        public void ApplyConfig(SoloHudConfig config)
        {
            _config = config != null ? config.Clone() : new SoloHudConfig();
            _config.NormalizeAndClamp();
            _isDirty = true;
        }

        public void MarkDirty() => _isDirty = true;

        public bool HitTestResize(Point localPt, out string blockId)
        {
            if (!_disposed && IsVisible && _layoutUnlocked && !_lastBoundsLocal.IsEmpty)
            {
                Rectangle grip = new Rectangle(_lastBoundsLocal.Right - 16, _lastBoundsLocal.Bottom - 16, 16, 16);
                if (grip.Contains(localPt)) { blockId = DragBlockSoloHud; return true; }
            }
            blockId = null;
            return false;
        }

        public bool HitTestDrag(Point pt, out string blockId)
        {
            if (!_disposed && IsVisible && _layoutUnlocked && !_lastBoundsLocal.IsEmpty && _lastBoundsLocal.Contains(pt))
            { blockId = DragBlockSoloHud; return true; }
            blockId = null;
            return false;
        }

        public void OnBlockDragged(string blockId, Point deltaScreenPx, Rectangle activeScreenBounds)
        {
            if (!string.Equals(blockId, DragBlockSoloHud, StringComparison.OrdinalIgnoreCase)) return;
            Rectangle wa = activeScreenBounds.Width > 0 && activeScreenBounds.Height > 0 ? activeScreenBounds : new Rectangle(0, 0, 1920, 1080);
            int w = Math.Max(120, _lastBoundsLocal.Width);
            int h = Math.Max(36, _lastBoundsLocal.Height);
            int curLeft = ResolveAnchoredLeft(wa, w);
            int curTop = ResolveAnchoredTop(wa, h);
            int newLeft = Clamp(curLeft + deltaScreenPx.X, wa.Left, Math.Max(wa.Left, wa.Right - w));
            int newTop = Clamp(curTop + deltaScreenPx.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - h));
            bool anchorRight = (newLeft + w * 0.5) >= (wa.Left + wa.Width * 0.5);
            bool anchorBottom = (newTop + h * 0.5) >= (wa.Top + wa.Height * 0.5);
            _config.AnchorNormX = Math.Max(0.0, Math.Min(1.0, ((anchorRight ? (newLeft + w) : newLeft) - wa.Left) / (double)Math.Max(1, wa.Width)));
            _config.AnchorNormY = Math.Max(0.0, Math.Min(1.0, ((anchorBottom ? (newTop + h) : newTop) - wa.Top) / (double)Math.Max(1, wa.Height)));
            try
            {
                System.Windows.Forms.Screen scr = System.Windows.Forms.Screen.FromPoint(new Point(wa.Left + wa.Width / 2, wa.Top + wa.Height / 2));
                if (scr != null && !string.IsNullOrWhiteSpace(scr.DeviceName)) _config.AnchorMonitor = scr.DeviceName;
            }
            catch { }
            _config.NormalizeAndClamp();
            _isDirty = true;
        }

        private int ResolveAnchoredLeft(Rectangle wa, int w)
        {
            if (!_config.AnchorNormX.HasValue)
                return wa.Left + Math.Max(20, (wa.Width - w) / 2) + _config.OffsetX;
            double nx = _config.AnchorNormX.Value;
            int px = wa.Left + (int)Math.Round(nx * wa.Width);
            return nx >= 0.5 ? (px - w) : px;
        }

        private int ResolveAnchoredTop(Rectangle wa, int h)
        {
            if (!_config.AnchorNormY.HasValue)
                return wa.Bottom - h - 24 + _config.OffsetY;
            double ny = _config.AnchorNormY.Value;
            int py = wa.Top + (int)Math.Round(ny * wa.Height);
            return ny >= 0.5 ? (py - h) : py;
        }

        public void OnBlockZoomed(string blockId, double scaleDelta, Rectangle activeScreenBounds)
        {
            if (!string.Equals(blockId, DragBlockSoloHud, StringComparison.OrdinalIgnoreCase)) return;
            _config.BlockScale = _config.BlockScale + scaleDelta;
            _config.NormalizeAndClamp();
            _isDirty = true;
        }

        public void OnInteractionEnded(string blockId, bool commit)
        {
            if (commit)
            {
                try { SoloHudConfig.Save(_configPath, _config); } catch { }
                LayoutCommitted?.Invoke(_config.Clone());
            }
        }

        public void ResetLayout()
        {
            _config.AnchorNormX = null;
            _config.AnchorNormY = null;
            _config.AnchorMonitor = string.Empty;
            _config.OffsetX = 0;
            _config.OffsetY = 0;
            _config.BlockScale = SoloHudConfig.DefaultBlockScale;
            try { SoloHudConfig.Save(_configPath, _config); } catch { }
            LayoutCommitted?.Invoke(_config.Clone());
            _isDirty = true;
        }

        public void Render(Graphics g, OverlayRenderContext ctx)
        {
            if (_disposed || g == null || ctx == null) return;
            bool allowUnlockPreview = _layoutUnlocked && _allowPreviewOnUnlock;
            bool unlocked = _layoutUnlocked;
            bool preview = _config.PreviewMode;
            if (!_config.Enabled && !preview && !allowUnlockPreview) { ClearBounds(ctx); return; }

            SoloHudLensMode effMode = MapPresetToLensMode(_config.PresetMode, _config.LensMode);
            SoloHudLens rawLens = preview
                ? SoloHudContextResolver.ResolvePreviewLens(effMode)
                : SoloHudContextResolver.Resolve(ctx.Frame, effMode);
            SoloHudLens lens = rawLens;
            if (!preview && effMode == SoloHudLensMode.Auto)
            {
                if (rawLens == SoloHudLens.Hidden || _lastLens == SoloHudLens.Hidden)
                {
                    _pendingLens = rawLens;
                    _pendingLensSinceTickMs = 0;
                    lens = rawLens;
                }
                else if (rawLens != _lastLens)
                {
                    long nowTick = Environment.TickCount64;
                    if (_pendingLens != rawLens)
                    {
                        _pendingLens = rawLens;
                        _pendingLensSinceTickMs = nowTick;
                        lens = _lastLens;
                    }
                    else if (nowTick - _pendingLensSinceTickMs < LensHysteresisMs)
                    {
                        lens = _lastLens;
                    }
                    else
                    {
                        _pendingLensSinceTickMs = 0;
                        lens = rawLens;
                    }
                }
                else
                {
                    _pendingLens = rawLens;
                    _pendingLensSinceTickMs = 0;
                }
            }
            if (lens == SoloHudLens.Hidden)
            {
                if (!allowUnlockPreview) { ClearBounds(ctx); return; }
                preview = true;
                lens = SoloHudContextResolver.ResolvePreviewLens(effMode);
            }

            UnifiedTelemetryFrame frame = preview ? SoloHudContextResolver.BuildPreviewFrame(lens) : ctx.Frame;
            _lastLens = lens;
            bool cb = _colorblind || ctx.ColorblindMode;
            string lang = !string.IsNullOrEmpty(ctx.Language) ? ctx.Language : _lang;

            float baseScale = ctx.AutoScaleOnly > 0.1f ? ctx.AutoScaleOnly : (ctx.EffectiveScale > 0.1f ? ctx.EffectiveScale : 1.0f);
            float effScale = baseScale * (float)_config.BlockScale;
            Size desired = AvionicsHudDraw.GetScaledSize(lens, _config, effScale);

            Rectangle localScreen = ctx.ToLocal(ctx.ScreenBounds);
            if (localScreen.Width <= 0 || localScreen.Height <= 0)
                localScreen = new Rectangle(0, 0, Math.Max(1, ctx.FrameSize.Width), Math.Max(1, ctx.FrameSize.Height));
            Rectangle screenArea = ctx.ScreenBounds.Width > 0 && ctx.ScreenBounds.Height > 0
                ? ctx.ScreenBounds
                : new Rectangle(0, 0, Math.Max(1, ctx.FrameSize.Width), Math.Max(1, ctx.FrameSize.Height));

            Rectangle prefScreen;
            bool hasManualAnchor = _config.AnchorNormX.HasValue && _config.AnchorNormY.HasValue;
            if (hasManualAnchor)
            {
                int px = ResolveAnchoredLeft(screenArea, desired.Width);
                int py = ResolveAnchoredTop(screenArea, desired.Height);
                prefScreen = new Rectangle(px, py, desired.Width, desired.Height);
            }
            else
            {
                Rectangle defScreen = ctx.Zones != null
                    ? ctx.Zones.GetDefaultBounds(LayerId, screenArea, desired)
                    : new Rectangle(screenArea.Left + Math.Max(20, (screenArea.Width - desired.Width) / 2), screenArea.Bottom - desired.Height - 24, desired.Width, desired.Height);
                prefScreen = new Rectangle(defScreen.X + _config.OffsetX, defScreen.Y + _config.OffsetY, desired.Width, desired.Height);
            }

            Rectangle reserved = (ctx.Zones != null && !hasManualAnchor) ? ctx.Zones.ReserveZone(LayerId, prefScreen, screenArea) : prefScreen;
            Rectangle card = ctx.ToLocal(reserved);
            int pad = Math.Max(6, (int)Math.Round(8 * baseScale));
            int maxW = Math.Max(64, localScreen.Width - pad * 2);
            int maxH = Math.Max(28, localScreen.Height - pad * 2);
            int cw = Math.Min(desired.Width, maxW);
            int ch = Math.Min(desired.Height, maxH);
            card = new Rectangle(
                Clamp(card.X, localScreen.Left + pad, Math.Max(localScreen.Left + pad, localScreen.Right - cw - pad)),
                Clamp(card.Y, localScreen.Top + pad, Math.Max(localScreen.Top + pad, localScreen.Bottom - ch - pad)),
                cw, ch);

            double gPeak = UpdateGPeak(frame?.Movement?.GCurrent ?? 0.0);
            bool terrainAlert = UpdateTerrainAlert(frame);
            LastTerrainAlert = terrainAlert;

            SoloHudLiveState liveState = preview
                ? SoloHudLiveState.BuildPreview(lens, _config)
                : TickLiveTrackers(frame, ctx.Snapshot?.VitalsProbe);

            EnsureCachedFonts(effScale);
            AvionicsHudDraw.RenderCardCached(g, card, lens, _config, frame, gPeak, terrainAlert, cb, lang, effScale, unlocked, preview, liveState, _cachedHero, _cachedMono, _cachedSmall, _cachedFmt);
            _lastBoundsLocal = card;
            _isDirty = false;
        }

        private void EnsureCachedFonts(float effScale)
        {
            int key = (int)Math.Round(Math.Max(0.5f, effScale) * 100f);
            if (_cachedHero != null && _cachedFmt != null && _cachedFontKey == key) return;
            DisposeCachedFonts();
            _cachedHero = Overlay.StatusPillLayer.CreatePixelMonoFontForScale(_externalMonoFont, 16.5f, effScale);
            _cachedMono = Overlay.StatusPillLayer.CreatePixelMonoFontForScale(_externalMonoFont, 12.0f, effScale);
            _cachedSmall = Overlay.StatusPillLayer.CreatePixelMonoFontForScale(_externalMonoFont, 10.5f, effScale);
            _cachedFmt = AvionicsHudDraw.CreateHudStringFormat();
            _cachedFontKey = key;
        }

        private void DisposeCachedFonts()
        {
            _cachedHero?.Dispose(); _cachedHero = null;
            _cachedMono?.Dispose(); _cachedMono = null;
            _cachedSmall?.Dispose(); _cachedSmall = null;
            _cachedFmt?.Dispose(); _cachedFmt = null;
            _cachedFontKey = 0;
        }

        private static SoloHudLensMode MapPresetToLensMode(SoloHudPresetMode preset, SoloHudLensMode fallback)
        {
            if (preset == SoloHudPresetMode.Dogfight) return SoloHudLensMode.Dogfight;
            if (preset == SoloHudPresetMode.Racing) return SoloHudLensMode.Racing;
            if (preset == SoloHudPresetMode.NavApproach) return SoloHudLensMode.NavQuantum;
            if (preset == SoloHudPresetMode.FpsEva) return SoloHudLensMode.FpsEva;
            return fallback;
        }

        private void ClearBounds(OverlayRenderContext ctx)
        {
            _lastLens = SoloHudLens.Hidden;
            _lastBoundsLocal = Rectangle.Empty;
            LastTerrainAlert = false;
            ctx.Zones?.Release(LayerId);
            _isDirty = false;
        }

        private double UpdateGPeak(double gCur)
        {
            long now = Environment.TickCount64;
            _gHistory.Enqueue(new GPeakSample { TickMs = now, GAbs = Math.Abs(gCur) });
            while (_gHistory.Count > 0 && now - _gHistory.Peek().TickMs > GPeakWindowMs) _gHistory.Dequeue();
            double peak = 0.0;
            foreach (GPeakSample s in _gHistory) if (s.GAbs > peak) peak = s.GAbs;
            return peak;
        }

        private bool UpdateTerrainAlert(UnifiedTelemetryFrame f)
        {
            double? agl = f?.Location?.AglM;
            double? vsi = f?.Movement?.VerticalSpeedMps;
            long now = Environment.TickCount64;
            bool alert = false;
            if (_prevAglM.HasValue && _prevAglTickMs > 0 && now > _prevAglTickMs)
            {
                double dt = (now - _prevAglTickMs) / 1000.0;
                alert = EvaluateTerrainAlert(agl, _prevAglM, dt, vsi);
            }
            if (agl.HasValue) { _prevAglM = agl; _prevAglTickMs = now; }
            return alert;
        }

        internal static bool EvaluateTerrainAlert(double? aglM, double? prevAglM, double dtSec, double? vsiMps)
        {
            if (!aglM.HasValue || !prevAglM.HasValue || dtSec <= 0.01 || dtSec > 5.0) return false;
            if (aglM.Value >= 600.0) return false;
            double closingRate = (prevAglM.Value - aglM.Value) / dtSec;
            double vsiAbs = Math.Abs(vsiMps ?? 0.0);
            return closingRate > Math.Max(12.0, vsiAbs + 8.0);
        }

        private static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);

        public void Dispose()
        {
            _disposed = true;
            DisposeCachedFonts();
        }
    }
}

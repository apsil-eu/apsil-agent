using System;
using System.Drawing;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;

namespace Apsil.Agent.Ocr
{
    public sealed class RegionUpdateResult
    {
        public bool RegionChanged { get; set; }
        public CaptureRegionConfig NewRegion { get; set; }
        public bool NeedsAtlasReset { get; set; }
        public bool NeedsMonitorScan { get; set; }
        public Rectangle[] MonitorScanTargets { get; set; }
        public bool NeedsWinRtFallbackScan { get; set; }
        public Rectangle FallbackMonitor { get; set; }
        public bool CurrentHasBottomAnchor { get; set; }
        public bool CurrentMissingCamPos { get; set; }
        public Rectangle VirtualContentBounds { get; set; }
    }

    /// <summary>
    /// Maintains a stable top-right capture envelope (~38% W x 44% H) per monitor without
    /// destructive shrinking on LEAVE_SEAT or top-only OCR frames. Tracks the tight virtual
    /// r_DisplayInfo content box for overlay brackets without resizing the DIBSection.
    /// </summary>
    public sealed class RegionAutoTracker
    {
        private const double AdjustCooldownMs = 3000.0;
        private const double TransitionSettleMs = 1200.0;
        private const double MonitorLossThresholdMs = 2500.0;
        private const double MonitorScanCooldownMs = 3000.0;

        private readonly object _lock = new object();
        private bool _autoManageRegion;
        private CaptureRegionConfig _activeRegion;
        private Rectangle[] _monitorBounds;
        private Action<CaptureRegionConfig> _onRegionAutoAdjusted;
        private Rectangle _virtualContentBounds = Rectangle.Empty;

        private double _lastRegionAdjustMonoMs = -10000.0;
        private double _lastOcrUsableMonoMs;
        private double _lastMonitorScanMonoMs = -10000.0;
        private double _autoRecalibrateAtMonoMs = -1.0;
        private bool _autoRecalibrateResetDone;
        private bool _autoRecalibrateNeedsFallback;
        private int _leftClipStreak;
        private int _bottomTightStreak;
        private bool _prevMenuOpen;
        private string _prevAutoGameState = string.Empty;
        private string _prevAutoGameMode = string.Empty;
        private string _prevAutoLocomotion = string.Empty;

        public CaptureRegionConfig ActiveRegion { get { lock (_lock) { return _activeRegion != null ? _activeRegion.Clone() : null; } } }
        /// <summary>Tight screen-space box around decoded r_DisplayInfo text inside the fixed envelope.</summary>
        public Rectangle VirtualContentBounds { get { lock (_lock) { return _virtualContentBounds; } } }
        public bool HasVirtualContentBounds { get { lock (_lock) { return !_virtualContentBounds.IsEmpty; } } }
        public bool HasMonitorBounds { get { lock (_lock) { return _monitorBounds != null && _monitorBounds.Length > 0; } } }

        public static CaptureRegionConfig ComputeStableTopRightEnvelope(Rectangle monitorBounds)
        {
            int monW = Math.Max(64, monitorBounds.Width);
            int monH = Math.Max(64, monitorBounds.Height);
            int maxAspectW = Math.Max(560, (int)Math.Round(monH * 0.72, MidpointRounding.ToEven));
            int width = Math.Clamp(Math.Min((int)Math.Round(monW * 0.38, MidpointRounding.ToEven), maxAspectW), 64, monW);
            int height = Math.Clamp((int)Math.Round(monH * 0.44, MidpointRounding.ToEven), 64, monH);
            CaptureRegionConfig cfg = new CaptureRegionConfig { X = monitorBounds.Right - width, Y = monitorBounds.Top, Width = width, Height = height };
            cfg.NormalizeAndClamp();
            return cfg;
        }

        public static int ComputeMaxAutoGrowWidth(int monitorWidth, double pitch)
        {
            int monCap = Math.Max(64, (int)Math.Round(monitorWidth * 0.48, MidpointRounding.ToEven));
            double safePitch = pitch >= 8.0 ? pitch : 14.0;
            int pitchCap = Math.Max(660, (int)Math.Round(safePitch * 54.0, MidpointRounding.ToEven));
            return Math.Min(monCap, pitchCap);
        }

        public static int ComputeMaxAutoGrowWidth(Rectangle monitorBounds, double pitch)
        {
            int monW = Math.Max(64, monitorBounds.Width);
            int monH = Math.Max(64, monitorBounds.Height);
            int monCap = Math.Max(64, (int)Math.Round(monW * 0.48, MidpointRounding.ToEven));
            int aspectCap = Math.Max(760, (int)Math.Round(monH * 0.86, MidpointRounding.ToEven));
            double safePitch = pitch >= 8.0 ? pitch : 14.0;
            int pitchCap = Math.Max(760, (int)Math.Round(safePitch * 62.0, MidpointRounding.ToEven));
            return Math.Min(monCap, Math.Min(aspectCap, pitchCap));
        }

        public static bool IsMenuOrFrontendState(string gameState, string gameMode, bool menuOpen)
        {
            if (menuOpen) return true;
            if (!string.IsNullOrEmpty(gameState) &&
                (gameState.IndexOf("MAIN_MENU", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 gameState.IndexOf("FRONT_END", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 gameState.IndexOf("FRONTEND", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 gameState.IndexOf("LOADING", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }
            return !string.IsNullOrEmpty(gameMode) &&
                   gameMode.IndexOf("Frontend", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsTransitionRecalibrateEvent(string eventName)
        {
            if (string.IsNullOrEmpty(eventName)) return false;
            return eventName.IndexOf("RESPAWN", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   eventName.IndexOf("ENTER_SEAT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   eventName.IndexOf("LEAVE_SEAT", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool ShouldAcceptBackgroundRegion(CaptureRegionConfig current, RegionDetectionResult detected, bool currentHasBottomAnchor, bool currentMissingCamPos, out CaptureRegionConfig safeRegion)
        {
            safeRegion = null;
            if (detected == null || !detected.Success || detected.Region == null) return false;
            if (!detected.HasBottomPlanetBlock && currentHasBottomAnchor) return false;
            CaptureRegionConfig cand = detected.Region.Clone();
            if (current != null)
            {
                if (cand.Height < current.Height) cand.Height = current.Height;
                if (cand.Width < current.Width)
                {
                    int right = Math.Max(cand.X + cand.Width, current.X + current.Width);
                    cand.Width = current.Width;
                    int minLeft = Math.Min(cand.X, current.X);
                    cand.X = Math.Max(minLeft, right - cand.Width);
                }
                cand.NormalizeAndClamp();
            }
            if (!DisplayInfoRegionDetector.IsSignificantRegionDiff(current, cand, detected.HasBottomPlanetBlock, currentMissingCamPos)) return false;
            safeRegion = cand;
            return true;
        }

        public static Rectangle ComputeVirtualContentBounds(CaptureRegionConfig activeRegion, OcrGridDiagnostic diag)
        {
            if (activeRegion == null || diag == null || diag.ImgW <= 0 || diag.ImgH <= 0 || diag.AnchorMaxBottomY <= 16.0) return Rectangle.Empty;
            double pitch = diag.Pitch >= 8.0 ? diag.Pitch : 14.0;
            int padLeft = (int)Math.Round(pitch * 1.0, MidpointRounding.ToEven);
            int padRight = (int)Math.Round(pitch * 0.6, MidpointRounding.ToEven);
            int padTop = (int)Math.Round(pitch * 0.35, MidpointRounding.ToEven);
            int padBottom = (int)Math.Round(pitch * 1.0, MidpointRounding.ToEven);
            int localLeft = diag.AnchorMinLeftPx >= 0 ? Math.Max(0, diag.AnchorMinLeftPx - padLeft) : 0;
            int localRight = Math.Min(activeRegion.Width, Math.Max(localLeft + 64, diag.ImgW < activeRegion.Width ? diag.ImgW + padRight : diag.ImgW));
            int localTop = Math.Max(0, padTop / 2);
            int localBottom = Math.Min(activeRegion.Height, Math.Max(localTop + 24, (int)Math.Ceiling(diag.AnchorMaxBottomY) + padBottom));
            int w = localRight - localLeft, h = localBottom - localTop;
            return (w > 0 && h > 0) ? new Rectangle(activeRegion.X + localLeft, activeRegion.Y + localTop, w, h) : Rectangle.Empty;
        }

        public void Configure(Rectangle[] monitorBounds, CaptureRegionConfig initialRegion, bool autoManageRegion, Action<CaptureRegionConfig> onRegionAutoAdjusted)
        {
            CaptureRegionConfig notifyCopy = null;
            lock (_lock)
            {
                _autoManageRegion = autoManageRegion;
                _monitorBounds = monitorBounds != null ? (Rectangle[])monitorBounds.Clone() : null;
                _onRegionAutoAdjusted = onRegionAutoAdjusted;

                CaptureRegionConfig cur = _activeRegion ?? initialRegion;
                if (autoManageRegion && _monitorBounds != null && _monitorBounds.Length > 0)
                {
                    Rectangle targetMon = Rectangle.Empty;
                    bool onAny = cur != null && TryFindContainingMonitorLocked(cur, out targetMon);
                    if (!onAny) targetMon = _monitorBounds[0];

                    bool isDef1080 = DisplayInfoRegionDetector.IsDefault1080pRegion(cur);
                    bool oversized = DisplayInfoRegionDetector.IsOversizedForMonitor(cur, targetMon);
                    if (isDef1080)
                    {
                        Rectangle chosenTarget = _monitorBounds[0];
                        if (_monitorBounds.Length > 1)
                        {
                            Rectangle gameBounds;
                            bool hasGameBounds = WgcWindowCaptureSource.TryGetGameWindowBounds(out gameBounds);
                            Rectangle[] ordered = WgcWindowCaptureSource.PrioritizeMonitorsForGameWindow(_monitorBounds, gameBounds, hasGameBounds);
                            if (ordered != null && ordered.Length > 0) chosenTarget = ordered[0];
                        }
                        _activeRegion = ComputeStableTopRightEnvelope(chosenTarget);
                        notifyCopy = _activeRegion.Clone();
                    }
                    else if (!onAny || oversized)
                    {
                        _activeRegion = ComputeStableTopRightEnvelope(targetMon);
                        notifyCopy = _activeRegion.Clone();
                    }
                    else if (_activeRegion == null && cur != null)
                    {
                        _activeRegion = cur.Clone();
                        _activeRegion.NormalizeAndClamp();
                    }
                }
                else if (_activeRegion == null && cur != null)
                {
                    _activeRegion = cur.Clone();
                    _activeRegion.NormalizeAndClamp();
                }
            }
            if (notifyCopy != null) NotifyAdjusted(notifyCopy);
        }

        public void SetActiveRegion(CaptureRegionConfig region)
        {
            if (region == null) return;
            lock (_lock)
            {
                _activeRegion = region.Clone();
                _activeRegion.NormalizeAndClamp();
                _virtualContentBounds = Rectangle.Empty;
            }
        }

        public void NotifyTransition(double monotonicMs, bool hasTransitionEvent, bool enteredInGame, bool modeChanged, bool closedMenu, bool locomotionChanged, OcrGridDiagnostic currentDiag, bool usable)
        {
            lock (_lock)
            {
                if (!hasTransitionEvent && !enteredInGame && !modeChanged && !closedMenu && !locomotionChanged) return;
                _autoRecalibrateAtMonoMs = monotonicMs + TransitionSettleMs;
                _autoRecalibrateResetDone = false;
                _autoRecalibrateNeedsFallback = !usable && (enteredInGame || modeChanged || closedMenu) &&
                                                (currentDiag == null || !currentDiag.HasBottomAnchor || currentDiag.LeftEdgeClipped);
                _leftClipStreak = 0;
                _bottomTightStreak = 0;
            }
        }

        public RegionUpdateResult UpdateFromOcrDiagnostic(DisplayInfoSnapshot ocrSnap, OcrGridDiagnostic diag, double monotonicMs, string gameState, string gameMode, string locomotion, bool menuOpen, bool hasTransitionEvent, bool inMenuOrLoading)
        {
            RegionUpdateResult res = new RegionUpdateResult();
            bool usable = ocrSnap != null && ocrSnap.HasUsableData &&
                          (ocrSnap.WorldPosM != null || ocrSnap.CamDir != null || ocrSnap.ShipLocalPosM != null);
            bool isInGame = !inMenuOrLoading &&
                            (string.IsNullOrEmpty(gameState) || gameState.IndexOf("IN_GAME", StringComparison.OrdinalIgnoreCase) >= 0);

            CaptureRegionConfig notifyCopy = null;
            lock (_lock)
            {
                res.VirtualContentBounds = _virtualContentBounds;
                if (!_autoManageRegion || _activeRegion == null || _monitorBounds == null || _monitorBounds.Length == 0) return res;

                bool enteredInGame = isInGame && !string.IsNullOrEmpty(_prevAutoGameState) &&
                                     _prevAutoGameState.IndexOf("IN_GAME", StringComparison.OrdinalIgnoreCase) < 0;
                bool modeChanged = isInGame && !string.IsNullOrEmpty(gameMode) && !string.IsNullOrEmpty(_prevAutoGameMode) &&
                                   !string.Equals(gameMode, _prevAutoGameMode, StringComparison.OrdinalIgnoreCase);
                bool closedMenu = !menuOpen && _prevMenuOpen;
                bool locoChanged = !string.IsNullOrEmpty(locomotion) && !string.IsNullOrEmpty(_prevAutoLocomotion) &&
                                   !string.Equals(locomotion, _prevAutoLocomotion, StringComparison.OrdinalIgnoreCase);

                _prevMenuOpen = menuOpen;
                if (!string.IsNullOrEmpty(gameState)) _prevAutoGameState = gameState;
                if (!string.IsNullOrEmpty(gameMode)) _prevAutoGameMode = gameMode;
                if (!string.IsNullOrEmpty(locomotion)) _prevAutoLocomotion = locomotion;

                if (isInGame && (enteredInGame || modeChanged || closedMenu || hasTransitionEvent || locoChanged))
                {
                    _autoRecalibrateAtMonoMs = monotonicMs + TransitionSettleMs;
                    _autoRecalibrateResetDone = false;
                    _autoRecalibrateNeedsFallback = !usable && (enteredInGame || modeChanged || closedMenu) &&
                                                    (diag == null || !diag.HasBottomAnchor || diag.LeftEdgeClipped);
                    _leftClipStreak = 0;
                    _bottomTightStreak = 0;
                }
                if (inMenuOrLoading) { _leftClipStreak = 0; _bottomTightStreak = 0; return res; }

                bool recalibrateDue = _autoRecalibrateAtMonoMs > 0.0 && monotonicMs >= _autoRecalibrateAtMonoMs;
                if (recalibrateDue && !_autoRecalibrateResetDone)
                {
                    _autoRecalibrateResetDone = true;
                    _autoRecalibrateAtMonoMs = -1.0;
                    if (!usable && _autoRecalibrateNeedsFallback)
                    {
                        _autoRecalibrateNeedsFallback = false;
                        res.NeedsWinRtFallbackScan = true;
                        res.CurrentHasBottomAnchor = diag != null && diag.HasBottomAnchor;
                        res.CurrentMissingCamPos = ocrSnap == null || ocrSnap.WorldPosM == null;
                        res.FallbackMonitor = FindContainingMonitorLocked(_activeRegion);
                    }
                }

                if (usable)
                {
                    _lastOcrUsableMonoMs = monotonicMs;
                    if (diag != null && diag.ImgW == _activeRegion.Width && diag.ImgH == _activeRegion.Height)
                    {
                        Rectangle vBounds = ComputeVirtualContentBounds(_activeRegion, diag);
                        if (!vBounds.IsEmpty) _virtualContentBounds = vBounds;
                    }
                    res.VirtualContentBounds = _virtualContentBounds;
                    if (diag != null) notifyCopy = TryEmergencyExpandLocked(ocrSnap, diag, locomotion, monotonicMs, recalibrateDue, res);
                }
                else
                {
                    _leftClipStreak = 0;
                    _bottomTightStreak = 0;
                    if (_monitorBounds.Length > 1 &&
                        (monotonicMs - _lastOcrUsableMonoMs) >= MonitorLossThresholdMs &&
                        (monotonicMs - _lastMonitorScanMonoMs) >= MonitorScanCooldownMs)
                    {
                        _lastMonitorScanMonoMs = monotonicMs;
                        res.NeedsMonitorScan = true;
                        res.MonitorScanTargets = (Rectangle[])_monitorBounds.Clone();
                    }
                }
            }

            if (notifyCopy != null) NotifyAdjusted(notifyCopy);
            return res;
        }

        private CaptureRegionConfig TryEmergencyExpandLocked(DisplayInfoSnapshot ocrSnap, OcrGridDiagnostic diag, string locomotion, double monotonicMs, bool recalibrateDue, RegionUpdateResult res)
        {
            Rectangle mon = FindContainingMonitorLocked(_activeRegion);
            double pitch = diag.Pitch >= 8.0 ? diag.Pitch : 14.0;
            int maxAutoGrowW = ComputeMaxAutoGrowWidth(mon, pitch);
            int maxH = Math.Max(64, (int)Math.Round(mon.Height * 0.48, MidpointRounding.ToEven));
            bool cooldownReady = (monotonicMs - _lastRegionAdjustMonoMs) >= AdjustCooldownMs || recalibrateDue;

            if (diag.LeftEdgeClipped && cooldownReady)
            {
                _leftClipStreak++;
                int needed = _activeRegion.Width >= Math.Max(620, (int)Math.Round(pitch * 48.0, MidpointRounding.ToEven)) ? 3 : 2;
                if (_leftClipStreak >= needed && _activeRegion.Width < maxAutoGrowW)
                {
                    _leftClipStreak = 0;
                    int grow = Math.Max(48, (int)Math.Round(pitch * 4.5, MidpointRounding.ToEven));
                    int actualGrow = Math.Min(maxAutoGrowW, _activeRegion.Width + grow) - _activeRegion.Width;
                    if (actualGrow > 0)
                    {
                        int newX = Math.Max(mon.Left, _activeRegion.X - actualGrow);
                        _activeRegion.Width = Math.Min(mon.Right - newX, _activeRegion.Width + (_activeRegion.X - newX));
                        _activeRegion.X = newX;
                        return CommitExpansionLocked(monotonicMs, res);
                    }
                }
            }
            else { _leftClipStreak = 0; }

            bool onFoot = !string.IsNullOrEmpty(locomotion) && locomotion.IndexOf("ON_FOOT", StringComparison.OrdinalIgnoreCase) >= 0;
            bool missingBottom = (!onFoot && ocrSnap != null && !string.IsNullOrEmpty(ocrSnap.Planet) &&
                                  !ocrSnap.RadiusM.HasValue && ocrSnap.WorldPosM == null) ||
                                 (!diag.HasBottomAnchor && diag.FullScanCount > 0 && _activeRegion.Height < maxH);

            if ((diag.BottomEdgeTight || missingBottom) && cooldownReady)
            {
                _bottomTightStreak++;
                if (_bottomTightStreak >= 3)
                {
                    _bottomTightStreak = 0;
                    int maxAllowedBottom = mon.Top + maxH;
                    if (_activeRegion.Y + _activeRegion.Height < maxAllowedBottom)
                    {
                        int grow = Math.Max(48, (int)Math.Round(pitch * 4.5, MidpointRounding.ToEven));
                        int newH = Math.Min(maxAllowedBottom - _activeRegion.Y, _activeRegion.Height + grow);
                        if (newH > _activeRegion.Height)
                        {
                            _activeRegion.Height = newH;
                            return CommitExpansionLocked(monotonicMs, res);
                        }
                    }
                }
            }
            else { _bottomTightStreak = 0; }
            return null;
        }

        private CaptureRegionConfig CommitExpansionLocked(double monotonicMs, RegionUpdateResult res)
        {
            _activeRegion.NormalizeAndClamp();
            _lastRegionAdjustMonoMs = monotonicMs;
            CaptureRegionConfig copy = _activeRegion.Clone();
            res.RegionChanged = true;
            res.NewRegion = copy.Clone();
            res.NeedsAtlasReset = true;
            return copy;
        }

        public bool ApplyBackgroundDetectionResult(RegionDetectionResult detected, bool currentHasBottomAnchor, bool currentMissingCamPos, double monotonicMs, out CaptureRegionConfig acceptedRegion)
        {
            acceptedRegion = null;
            CaptureRegionConfig notifyCopy = null;
            lock (_lock)
            {
                if (_activeRegion == null) return false;
                CaptureRegionConfig safeReg;
                if (!ShouldAcceptBackgroundRegion(_activeRegion, detected, currentHasBottomAnchor, currentMissingCamPos, out safeReg)) return false;
                if (_monitorBounds != null && _monitorBounds.Length > 0)
                {
                    Rectangle mon = FindContainingMonitorLocked(safeReg);
                    if (safeReg.Width > mon.Width) safeReg.Width = mon.Width;
                    if (safeReg.Height > mon.Height) safeReg.Height = mon.Height;
                    if (safeReg.X < mon.Left) safeReg.X = mon.Left;
                    else if (safeReg.X + safeReg.Width > mon.Right) safeReg.X = mon.Right - safeReg.Width;
                    if (safeReg.Y < mon.Top) safeReg.Y = mon.Top;
                    else if (safeReg.Y + safeReg.Height > mon.Bottom) safeReg.Y = mon.Bottom - safeReg.Height;
                    safeReg.NormalizeAndClamp();
                }
                _activeRegion = safeReg.Clone();
                _autoRecalibrateAtMonoMs = -1.0;
                _lastRegionAdjustMonoMs = monotonicMs;
                acceptedRegion = safeReg.Clone();
                notifyCopy = safeReg.Clone();
            }
            NotifyAdjusted(notifyCopy);
            return true;
        }

        public void ApplyMonitorScanResult(RegionDetectionResult detected, double monotonicMs)
        {
            if (detected == null || !detected.Success || detected.Region == null) return;
            CaptureRegionConfig notifyCopy = null;
            lock (_lock)
            {
                _activeRegion = detected.Region.Clone();
                _activeRegion.NormalizeAndClamp();
                _virtualContentBounds = Rectangle.Empty;
                _lastOcrUsableMonoMs = monotonicMs;
                _lastRegionAdjustMonoMs = monotonicMs;
                notifyCopy = _activeRegion.Clone();
            }
            NotifyAdjusted(notifyCopy);
        }

        public void Reset()
        {
            lock (_lock)
            {
                _virtualContentBounds = Rectangle.Empty;
                _lastRegionAdjustMonoMs = -10000.0;
                _lastOcrUsableMonoMs = 0.0;
                _lastMonitorScanMonoMs = -10000.0;
                _autoRecalibrateAtMonoMs = -1.0;
                _autoRecalibrateResetDone = _autoRecalibrateNeedsFallback = _prevMenuOpen = false;
                _leftClipStreak = _bottomTightStreak = 0;
                _prevAutoGameState = _prevAutoGameMode = _prevAutoLocomotion = string.Empty;
            }
        }

        private bool TryFindContainingMonitorLocked(CaptureRegionConfig region, out Rectangle monitor)
        {
            Point center = new Point(region.X + region.Width / 2, region.Y + region.Height / 2);
            for (int i = 0; i < _monitorBounds.Length; i++)
                if (_monitorBounds[i].Contains(center)) { monitor = _monitorBounds[i]; return true; }
            monitor = Rectangle.Empty;
            return false;
        }

        private Rectangle FindContainingMonitorLocked(CaptureRegionConfig region)
        {
            Rectangle mon;
            return TryFindContainingMonitorLocked(region, out mon) ? mon : _monitorBounds[0];
        }

        private void NotifyAdjusted(CaptureRegionConfig region)
        {
            Action<CaptureRegionConfig> cb;
            lock (_lock) { cb = _onRegionAutoAdjusted; }
            if (cb != null && region != null) { try { cb(region); } catch { } }
        }
    }
}

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Apsil.Agent.Common;
using Microsoft.Win32;

namespace Apsil.Agent.App.Overlay
{
    public sealed partial class LayeredOverlayHost
    {
        private string ComputeStatusVisualKey(PipelineSnapshot s)
        {
            int elapsedSec = s.IsRunning ? Math.Max(0, (int)Math.Floor(s.ActiveElapsedSec)) : 0;
            bool detailed = _overlayConfig != null && _overlayConfig.DetailedHud;
            string frameKey = string.Empty;
            if (HasVisibleFrameConsumerLayer())
            {
                UnifiedTelemetryFrame f = s.LatestFrame;
                if (f != null)
                {
                    frameKey = RuntimeHelpers.GetHashCode(f).ToString(CultureInfo.InvariantCulture) + ":" +
                               f.FrameSeq.ToString(CultureInfo.InvariantCulture) + ":" +
                               ((long)Math.Floor(f.MonotonicMs)).ToString(CultureInfo.InvariantCulture);
                }
            }

            string diagKey = (s.PerfDiag != null)
                ? ((s.PerfDiag.Available ? "1:" : "0:") + s.PerfDiag.Revision.ToString(CultureInfo.InvariantCulture))
                : "0:0";

            if (detailed)
            {
                return string.Concat(
                    s.IsRunning ? "1" : "0", "|",
                    s.RecordingMode ?? string.Empty, "|",
                    elapsedSec.ToString(CultureInfo.InvariantCulture), "|",
                    s.GrpcStatus ?? string.Empty, "|",
                    s.OcrQualityWarning ?? string.Empty, "|",
                    s.ToastMessage ?? string.Empty, "|",
                    s.OcrBackend ?? string.Empty, "|",
                    Math.Round(s.GrpcHz).ToString(CultureInfo.InvariantCulture), "|",
                    Math.Round(s.OcrHz).ToString(CultureInfo.InvariantCulture), "|",
                    Math.Round(s.AvgOcrLatencyMs, 1).ToString(CultureInfo.InvariantCulture), "|",
                    frameKey, "|", diagKey);
            }

            return string.Concat(
                s.IsRunning ? "1" : "0", "|",
                s.RecordingMode ?? string.Empty, "|",
                elapsedSec.ToString(CultureInfo.InvariantCulture), "|",
                s.GrpcStatus ?? string.Empty, "|",
                s.OcrQualityWarning ?? string.Empty, "|",
                s.ToastMessage ?? string.Empty, "|",
                s.OcrBackend ?? string.Empty, "|",
                frameKey, "|", diagKey);
        }

        private bool HasVisibleFrameConsumerLayer()
        {
            for (int i = 0; i < _layers.Count; i++)
            {
                IOverlayLayerProvider l = _layers[i];
                if (l == null || !l.IsVisible) continue;
                string id = l.LayerId ?? string.Empty;
                if (!string.Equals(id, OverlayZoneRegistry.ZoneOcrBrackets, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(id, OverlayZoneRegistry.ZoneStatusPill, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private OverlayRenderContext BuildRenderContext()
        {
            PipelineSnapshot snap = _snapshot ?? new PipelineSnapshot();
            Rectangle activeMonitor = GetActiveMonitorWorkingArea();
            Rectangle effectiveOcr = !_virtualOcrBounds.IsEmpty
                ? _virtualOcrBounds
                : new Rectangle(_region.X, _region.Y, Math.Max(64, _region.Width), Math.Max(64, _region.Height));
            string toast = !string.IsNullOrEmpty(_toastOverride) ? _toastOverride : (snap.ToastMessage ?? string.Empty);
            bool ocrLow = !string.IsNullOrEmpty(snap.OcrQualityWarning);
            float autoScale = OverlayRenderContext.ComputeAutoScale(activeMonitor);
            float userOverlayScale = (float)(_overlayConfig != null && _overlayConfig.GlobalScale > 0.1 ? _overlayConfig.GlobalScale : 1.0);
            float effectiveScale = autoScale * userOverlayScale;

            DisplayInfoCloakConfig cloakCfg = (_overlayConfig != null && _overlayConfig.Cloak != null) ? _overlayConfig.Cloak.Clone() : new DisplayInfoCloakConfig();
            bool hasDefaultHudPos = _overlayConfig == null || ((_overlayConfig.HudX == -1 && _overlayConfig.HudY == -1) || (_overlayConfig.HudX == 24 && _overlayConfig.HudY == 24));
            bool dockTopRight = (_overlayConfig == null || _overlayConfig.DockStatusPillTopRight) && hasDefaultHudPos;

            OverlayRenderContext rc = new OverlayRenderContext
            {
                ScreenBounds = activeMonitor, HostOrigin = _hostBounds.Location, FrameSize = _hostBounds.Size,
                Snapshot = snap, Frame = snap.LatestFrame, ColorblindMode = _colorblindMode, Language = _language,
                LayoutUnlocked = _layoutUnlocked || !_clickThrough, AdjustingRegion = !_clickThrough && !_soloUnlockModeOnly, ClickThrough = _clickThrough,
                VirtualOcrBounds = effectiveOcr, CaptureRegion = _region.Clone(), OverlayOpacity = _overlayOpacity,
                ShowOcrBrackets = !_soloUnlockModeOnly && _overlayConfig != null && (_overlayConfig.ShowCaptureGuide || !_clickThrough || ocrLow),
                ShowCaptureGuide = !_soloUnlockModeOnly && _overlayConfig != null && _overlayConfig.ShowCaptureGuide,
                DetailedHud = _overlayConfig != null && _overlayConfig.DetailedHud,
                ShowOcrQualityAlert = _overlayConfig == null || _overlayConfig.ShowOcrQualityAlert,
                ToastMessage = toast, IsOcrQualityLow = ocrLow,
                HudAnchorLocal = ComputeHudAnchorLocal(activeMonitor), Zones = _zones,
                EffectiveScale = effectiveScale, AutoScaleOnly = autoScale,
                CloakConfig = cloakCfg,
                DockStatusPillTopRight = dockTopRight
            };
            rc.CloakCoversTopRight = DisplayInfoCloakLayer.ShouldRenderForContext(rc, cloakCfg);
            return rc;
        }

        private Screen ResolveTargetScreen()
        {
            Screen[] all = Screen.AllScreens;
            if (all != null && all.Length > 0 && !string.IsNullOrWhiteSpace(_overrideTargetMonitor))
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (string.Equals(all[i].DeviceName, _overrideTargetMonitor, StringComparison.OrdinalIgnoreCase))
                        return all[i];
                }
            }
            if (all != null && all.Length > 0 && _overlayConfig != null && !string.IsNullOrWhiteSpace(_overlayConfig.HudMonitor))
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (string.Equals(all[i].DeviceName, _overlayConfig.HudMonitor, StringComparison.OrdinalIgnoreCase))
                        return all[i];
                }
            }
            Point center = _region != null
                ? new Point(_region.X + _region.Width / 2, _region.Y + _region.Height / 2)
                : Point.Empty;
            Screen byPoint = Screen.FromPoint(center);
            if (byPoint != null) return byPoint;
            return Screen.PrimaryScreen;
        }

        private Rectangle GetActiveMonitorWorkingArea()
        {
            Screen target = ResolveTargetScreen();
            return target != null ? target.WorkingArea : _hostBounds;
        }

        private Point ComputeHudAnchorLocal(Rectangle activeMonitor)
        {
            int hudX = _overlayConfig != null ? _overlayConfig.HudX : -1;
            int hudY = _overlayConfig != null ? _overlayConfig.HudY : -1;
            if ((hudX == -1 && hudY == -1) || (hudX == 24 && hudY == 24))
            {
                Rectangle def = _zones.GetDefaultBounds(OverlayZoneRegistry.ZoneStatusPill, activeMonitor);
                return new Point(def.X - _hostBounds.Left, def.Y - _hostBounds.Top);
            }
            return new Point(hudX - _hostBounds.Left, hudY - _hostBounds.Top);
        }

        private void SyncBoundsToTargetMonitor()
        {
            Screen target = ResolveTargetScreen();
            Rectangle bounds = target != null ? target.Bounds : SystemInformation.PrimaryMonitorSize.IsEmpty
                ? new Rectangle(0, 0, 1920, 1080)
                : new Rectangle(Point.Empty, SystemInformation.PrimaryMonitorSize);
            if (bounds.Width <= 0 || bounds.Height <= 0) bounds = new Rectangle(0, 0, 1920, 1080);
            if (_hostBounds == bounds) return;
            _hostBounds = bounds;
            Bounds = _hostBounds;
            ReleaseBackbuffer();
            _internalDirty = true;
        }

        private bool EnsureBackbuffer(int width, int height)
        {
            if (width <= 0 || height <= 0) return false;
            if (_backbufferBitmap != null && _backbufferGraphics != null &&
                _backbufferSize.Width == width && _backbufferSize.Height == height) return true;

            ReleaseBackbuffer();
            if (!Win32LayeredInterop.CreatePremultipliedDib(width, height, out _memDc, out _hBitmap, out _hOldBitmap, out _ppvBits))
                return false;

            _backbufferBitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, _ppvBits);
            float dpi = Math.Max(96f, IsHandleCreated ? DeviceDpi : 96f);
            _backbufferBitmap.SetResolution(dpi, dpi);
            _backbufferGraphics = Graphics.FromImage(_backbufferBitmap);
            _backbufferGraphics.PageUnit = GraphicsUnit.Pixel;
            _backbufferSize = new Size(width, height);
            return true;
        }

        private void ReleaseBackbuffer()
        {
            _backbufferGraphics?.Dispose(); _backbufferGraphics = null;
            _backbufferBitmap?.Dispose(); _backbufferBitmap = null;
            Win32LayeredInterop.DestroyDib(ref _memDc, ref _hBitmap, ref _hOldBitmap);
            _ppvBits = IntPtr.Zero; _backbufferSize = Size.Empty;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (_clickThrough || e.Button != MouseButtons.Left) return;
            string hit = HitTestInteractiveResize(e.Location, out string layerId, out IOverlayInteractiveLayer inter);
            bool isResize = !string.IsNullOrEmpty(hit);
            if (!isResize) hit = HitTestLayers(e.Location, out layerId, out inter);
            if (string.IsNullOrEmpty(hit)) return;
            _activeDragBlock = hit; _activeDragLayerId = layerId;
            _activeInteractiveLayer = inter; _activeIsResize = isResize;
            _dragStartMouse = Control.MousePosition; _dragLastMouse = _dragStartMouse;
            _dragStartRegion = _region.Clone();
            _dragMovedRegion = false; _dragMovedHud = false;
            Point localHud = ComputeHudAnchorLocal(GetActiveMonitorWorkingArea());
            _dragStartHud = new Point(localHud.X + _hostBounds.Left, localHud.Y + _hostBounds.Top);
            _dragStartZone = _zones.TryGetZone(layerId, out Rectangle z) ? z : new Rectangle(_dragStartHud, new Size(240, 28));
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_clickThrough) return;
            if (!string.IsNullOrEmpty(_activeDragBlock)) { HandleActiveDrag(Control.MousePosition); return; }
            string resizeHit = HitTestInteractiveResize(e.Location, out _, out _);
            if (!string.IsNullOrEmpty(resizeHit)) { Cursor = Cursors.SizeNWSE; return; }
            string hit = HitTestLayers(e.Location, out _, out _);
            Cursor = string.Equals(hit, DragBlockOcrResize, StringComparison.OrdinalIgnoreCase)
                ? Cursors.SizeNWSE : (!string.IsNullOrEmpty(hit) ? Cursors.SizeAll : Cursors.Default);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_clickThrough || (ModifierKeys & Keys.Control) == 0 || e.Delta == 0) return;
            string hit = HitTestLayers(e.Location, out _, out IOverlayInteractiveLayer inter);
            if (inter == null || string.IsNullOrEmpty(hit)) return;
            Rectangle wa = GetActiveMonitorWorkingArea();
            inter.OnBlockZoomed(hit, e.Delta > 0 ? 0.05 : -0.05, wa);
            inter.OnInteractionEnded(hit, true);
            _internalDirty = true;
        }

        private string HitTestInteractiveResize(Point localPt, out string layerId, out IOverlayInteractiveLayer interactive)
        {
            for (int i = _layers.Count - 1; i >= 0; i--)
            {
                IOverlayLayerProvider layer = _layers[i];
                if (layer == null || !layer.IsVisible) continue;
                if (!string.IsNullOrEmpty(_onlyLayerId) && !string.Equals(layer.LayerId, _onlyLayerId, StringComparison.OrdinalIgnoreCase)) continue;
                if (_soloUnlockModeOnly && !string.Equals(layer.LayerId, OverlayZoneRegistry.ZoneContextualHud, StringComparison.OrdinalIgnoreCase)) continue;
                if (layer is IOverlayInteractiveLayer il &&
                    il.HitTestResize(localPt, out string blockId) && !string.IsNullOrEmpty(blockId))
                { layerId = layer.LayerId; interactive = il; return blockId; }
            }
            layerId = null; interactive = null;
            return null;
        }

        private string HitTestLayers(Point localPt, out string layerId, out IOverlayInteractiveLayer interactive)
        {
            for (int i = _layers.Count - 1; i >= 0; i--)
            {
                IOverlayLayerProvider layer = _layers[i];
                if (layer == null || !layer.IsVisible) continue;
                if (!string.IsNullOrEmpty(_onlyLayerId) && !string.Equals(layer.LayerId, _onlyLayerId, StringComparison.OrdinalIgnoreCase)) continue;
                if (_soloUnlockModeOnly && !string.Equals(layer.LayerId, OverlayZoneRegistry.ZoneContextualHud, StringComparison.OrdinalIgnoreCase)) continue;
                if (layer.HitTestDrag(localPt, out string blockId) && !string.IsNullOrEmpty(blockId))
                { layerId = layer.LayerId; interactive = layer as IOverlayInteractiveLayer; return blockId; }
            }
            layerId = null; interactive = null;
            return null;
        }

        private void HandleActiveDrag(Point mouseScreen)
        {
            int dx = mouseScreen.X - _dragStartMouse.X, dy = mouseScreen.Y - _dragStartMouse.Y;
            int stepX = mouseScreen.X - _dragLastMouse.X, stepY = mouseScreen.Y - _dragLastMouse.Y;
            _dragLastMouse = mouseScreen;
            Screen target = Screen.FromPoint(mouseScreen);
            Rectangle wa = target != null ? target.WorkingArea : _hostBounds;

            if (_activeInteractiveLayer != null)
            {
                if (_activeIsResize)
                {
                    double scaleDelta = ((stepX + stepY) * 0.5) / 220.0;
                    if (Math.Abs(scaleDelta) > 0.0001)
                    { _activeInteractiveLayer.OnBlockZoomed(_activeDragBlock, scaleDelta, wa); _internalDirty = true; }
                }
                else if (stepX != 0 || stepY != 0)
                { _activeInteractiveLayer.OnBlockDragged(_activeDragBlock, new Point(stepX, stepY), wa); _internalDirty = true; }
                return;
            }

            if (string.Equals(_activeDragBlock, DragBlockOcrMove, StringComparison.OrdinalIgnoreCase))
            {
                CaptureRegionConfig next = _dragStartRegion.Clone();
                next.X = ClampSnap(_dragStartRegion.X + dx, next.Width, wa.Left, wa.Right);
                next.Y = ClampSnap(_dragStartRegion.Y + dy, next.Height, wa.Top, wa.Bottom);
                next.NormalizeAndClamp(); ApplyDraggedRegion(next);
            }
            else if (string.Equals(_activeDragBlock, DragBlockOcrResize, StringComparison.OrdinalIgnoreCase))
            {
                CaptureRegionConfig next = _dragStartRegion.Clone();
                next.Width = Math.Max(64, Math.Min(wa.Right - next.X, _dragStartRegion.Width + dx));
                next.Height = Math.Max(64, Math.Min(wa.Bottom - next.Y, _dragStartRegion.Height + dy));
                if (Math.Abs(next.X + next.Width - wa.Right) <= SnapThresholdPx) next.Width = Math.Max(64, wa.Right - next.X);
                if (Math.Abs(next.Y + next.Height - wa.Bottom) <= SnapThresholdPx) next.Height = Math.Max(64, wa.Bottom - next.Y);
                next.NormalizeAndClamp(); ApplyDraggedRegion(next);
            }
            else if (string.Equals(_activeDragBlock, DragBlockStatusPill, StringComparison.OrdinalIgnoreCase))
            {
                int w = _dragStartZone.Width > 0 ? _dragStartZone.Width : 240, h = _dragStartZone.Height > 0 ? _dragStartZone.Height : 28;
                int nx = ClampSnap(_dragStartHud.X + dx, w, wa.Left, wa.Right), ny = ClampSnap(_dragStartHud.Y + dy, h, wa.Top, wa.Bottom);
                if (_overlayConfig.HudX != nx || _overlayConfig.HudY != ny)
                {
                    _overlayConfig.HudX = nx; _overlayConfig.HudY = ny;
                    if (target != null && !string.IsNullOrWhiteSpace(target.DeviceName)) _overlayConfig.HudMonitor = target.DeviceName;
                    _dragMovedHud = true; _internalDirty = true;
                }
            }
            else if (!string.IsNullOrEmpty(_activeDragLayerId))
            {
                int w = Math.Max(24, _dragStartZone.Width), h = Math.Max(20, _dragStartZone.Height);
                int nx = ClampSnap(_dragStartZone.X + dx, w, wa.Left, wa.Right), ny = ClampSnap(_dragStartZone.Y + dy, h, wa.Top, wa.Bottom);
                _zones.ReserveZone(_activeDragLayerId, new Rectangle(nx, ny, w, h), wa);
                _dragMovedHud = true; _internalDirty = true;
            }
        }

        private void ApplyDraggedRegion(CaptureRegionConfig next)
        {
            if (_region.X == next.X && _region.Y == next.Y && _region.Width == next.Width && _region.Height == next.Height) return;
            _region = next; _dragMovedRegion = true; _internalDirty = true;
        }

        private static int ClampSnap(int pos, int size, int minEdge, int maxEdge)
        {
            int max = Math.Max(minEdge, maxEdge - size);
            int snapped = Math.Abs(pos - minEdge) <= SnapThresholdPx ? minEdge : (Math.Abs(pos + size - maxEdge) <= SnapThresholdPx ? max : pos);
            return snapped < minEdge ? minEdge : (snapped > max ? max : snapped);
        }

        private void TrySubscribeDisplayEvents() { if (_displayEventSubscribed) return; try { SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged; _displayEventSubscribed = true; } catch { } }
        private void TryUnsubscribeDisplayEvents() { if (!_displayEventSubscribed) return; try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { } _displayEventSubscribed = false; }
        protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); SyncBoundsToTargetMonitor(); ReleaseBackbuffer(); _internalDirty = true; }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (string.IsNullOrEmpty(_activeDragBlock)) return;
            IOverlayInteractiveLayer inter = _activeInteractiveLayer;
            string endedBlock = _activeDragBlock;
            bool fireRegion = _dragMovedRegion, fireHud = _dragMovedHud;
            _activeDragBlock = null; _activeDragLayerId = null; _activeInteractiveLayer = null; _activeIsResize = false;
            _dragMovedRegion = false; _dragMovedHud = false; Capture = false;
            if (inter != null) { inter.OnInteractionEnded(endedBlock, true); _internalDirty = true; }
            if (fireRegion) RegionChanged?.Invoke(_region.Clone());
            if (fireHud)
            {
                SyncBoundsToTargetMonitor();
                HudPositionChanged?.Invoke(_overlayConfig.HudX, _overlayConfig.HudY);
                if (!string.IsNullOrEmpty(_overlayConfig.HudMonitor)) HudMonitorChanged?.Invoke(_overlayConfig.HudMonitor);
            }
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action(() => { if (!IsDisposed) { SyncBoundsToTargetMonitor(); ReleaseBackbuffer(); _internalDirty = true; } })); } catch { }
        }
    }
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;
using Apsil.Agent.Common;
using Microsoft.Win32;

namespace Apsil.Agent.App.Overlay
{
    public sealed partial class LayeredOverlayHost : Form
    {
        public const string DragBlockOcrMove = "ocr-move";
        public const string DragBlockOcrResize = "ocr-resize";
        public const string DragBlockStatusPill = "status-pill";
        private const int RenderTimerIntervalMs = 50; // 20 Hz max dirty-driven loop
        private const int SnapThresholdPx = 12;

        private readonly List<IOverlayLayerProvider> _layers = new List<IOverlayLayerProvider>();
        private readonly OverlayZoneRegistry _zones = new OverlayZoneRegistry();
        private readonly System.Windows.Forms.Timer _renderTimer;

        private CaptureRegionConfig _region;
        private OverlayConfig _overlayConfig;
        private PipelineSnapshot _snapshot;
        private string _lastStatusKey = string.Empty;
        private Rectangle _virtualOcrBounds = Rectangle.Empty;
        private Rectangle _hostBounds;
        private bool _clickThrough;
        private bool _colorblindMode;
        private string _language = "en";
        private bool _layoutUnlocked;
        private double _overlayOpacity = 1.0;
        private string _toastOverride = string.Empty;
        private long _toastExpireTickMs;
        private bool _internalDirty = true;
        private bool _displayEventSubscribed;
        private long _renderCount;
        private long _pushFailureCount;
        private string _lastPushError = string.Empty;

        private IntPtr _memDc;
        private IntPtr _hBitmap;
        private IntPtr _hOldBitmap;
        private IntPtr _ppvBits;
        private Bitmap _backbufferBitmap;
        private Graphics _backbufferGraphics;
        private Size _backbufferSize;

        private string _activeDragBlock, _activeDragLayerId;
        private IOverlayInteractiveLayer _activeInteractiveLayer;
        private bool _activeIsResize;
        private Rectangle _dragStartZone;
        private Point _dragStartMouse, _dragLastMouse, _dragStartHud;
        private CaptureRegionConfig _dragStartRegion;
        private bool _dragMovedRegion, _dragMovedHud;
        private string _overrideTargetMonitor = string.Empty;
        private string _onlyLayerId = string.Empty;
        private bool _soloUnlockModeOnly;

        public new event Action<CaptureRegionConfig> RegionChanged;
        public event Action<int, int> HudPositionChanged;
        public event Action<string> HudMonitorChanged;
        public event Action UnlockCancelled;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<PipelineSnapshot> LiveSnapshotProvider { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<Rectangle> VirtualOcrBoundsProvider { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Action<PipelineSnapshot> OnLiveFrameTick { get; set; }

        public LayeredOverlayHost(ClientConfig initialConfig)
        {
            DpiAwarenessHelper.EnsurePerMonitorV2();
            ClientConfig cfg = initialConfig != null ? initialConfig.Clone() : new ClientConfig();
            cfg.NormalizeAndClamp();

            _region = cfg.CaptureRegion.Clone();
            _overlayConfig = cfg.Overlay.Clone();
            _clickThrough = _overlayConfig.ClickThrough;
            _colorblindMode = cfg.Ui != null && cfg.Ui.ColorblindMode;
            _language = cfg.Ui != null ? UiStrings.NormalizeLang(cfg.Ui.Language) : "en";
            _snapshot = new PipelineSnapshot();

            // Per-pixel alpha compositor via UpdateLayeredWindow (no color-keying).
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = false;

            SyncBoundsToTargetMonitor();
            TrySubscribeDisplayEvents();

            _renderTimer = new System.Windows.Forms.Timer { Interval = RenderTimerIntervalMs };
            _renderTimer.Tick += OnRenderTimerTick;
            _renderTimer.Start();
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool ClickThrough => _clickThrough;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public long RenderCount => _renderCount;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public long PushFailureCount => _pushFailureCount;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string LastPushError => _lastPushError ?? string.Empty;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string CurrentHudMonitor => _overlayConfig != null ? (_overlayConfig.HudMonitor ?? string.Empty) : string.Empty;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public Rectangle HostBounds => _hostBounds;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public IReadOnlyList<IOverlayLayerProvider> Layers => _layers;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public OverlayZoneRegistry Zones => _zones;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public Rectangle VirtualOcrBounds => _virtualOcrBounds;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public double OverlayOpacity
        {
            get => _overlayOpacity;
            set { double c = Math.Max(0.1, Math.Min(1.0, value)); if (Math.Abs(c - _overlayOpacity) > 0.001) { _overlayOpacity = c; _internalDirty = true; } }
        }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool LayoutUnlocked { get => _layoutUnlocked; set { if (_layoutUnlocked != value) { _layoutUnlocked = value; _internalDirty = true; } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool SoloUnlockModeOnly { get => _soloUnlockModeOnly; set { if (_soloUnlockModeOnly != value) { _soloUnlockModeOnly = value; _internalDirty = true; } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string OnlyLayerId { get => _onlyLayerId ?? string.Empty; set { string v = value ?? string.Empty; if (!string.Equals(_onlyLayerId, v, StringComparison.OrdinalIgnoreCase)) { _onlyLayerId = v; _internalDirty = true; } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string OverrideTargetMonitor
        {
            get => _overrideTargetMonitor ?? string.Empty;
            set { string v = value ?? string.Empty; if (!string.Equals(_overrideTargetMonitor, v, StringComparison.OrdinalIgnoreCase)) { _overrideTargetMonitor = v; SyncBoundsToTargetMonitor(); _internalDirty = true; } }
        }

        private static bool IsOptInStandaloneLayer(string layerId)
        {
            if (string.IsNullOrEmpty(layerId)) return false;
            return string.Equals(layerId, OverlayZoneRegistry.ZoneContextualHud, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(layerId, OverlayZoneRegistry.ZoneDisplayInfoCloak, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(layerId, OverlayZoneRegistry.ZoneTacticalOverlay, StringComparison.OrdinalIgnoreCase);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!_clickThrough && keyData == Keys.Escape)
            {
                UnlockCancelled?.Invoke();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Win32LayeredInterop.WS_EX_LAYERED | Win32LayeredInterop.WS_EX_TOPMOST | Win32LayeredInterop.WS_EX_TOOLWINDOW;
                if (_clickThrough) cp.ExStyle |= Win32LayeredInterop.WS_EX_TRANSPARENT | Win32LayeredInterop.WS_EX_NOACTIVATE;
                else cp.ExStyle &= ~(Win32LayeredInterop.WS_EX_TRANSPARENT | Win32LayeredInterop.WS_EX_NOACTIVATE);
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            FormScreenCaptureMode = ScreenCaptureMode.HideWindow;
            SyncBoundsToTargetMonitor();
            Win32LayeredInterop.SetClickThrough(Handle, _clickThrough);
            _internalDirty = true;
        }

        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) _internalDirty = true; }

        public void RegisterLayer(IOverlayLayerProvider layer)
        {
            if (layer == null) return;
            int idx = _layers.FindIndex(l => string.Equals(l.LayerId, layer.LayerId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _layers[idx] = layer; else _layers.Add(layer);
            SortLayers();
            _internalDirty = true;
        }

        public bool UnregisterLayer(string layerId)
        {
            if (string.IsNullOrEmpty(layerId)) return false;
            int idx = _layers.FindIndex(l => string.Equals(l.LayerId, layerId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return false;
            _zones.Release(layerId);
            _layers.RemoveAt(idx);
            _internalDirty = true;
            return true;
        }

        private void SortLayers() => _layers.Sort((a, b) =>
        {
            int cmp = a.ZOrder.CompareTo(b.ZOrder);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.LayerId ?? string.Empty, b.LayerId ?? string.Empty);
        });

        public void MarkDirty() => _internalDirty = true;

        public void UpdateUiPreferences(bool colorblindMode, string language)
        {
            string normLang = UiStrings.NormalizeLang(language);
            if (_colorblindMode == colorblindMode && string.Equals(_language, normLang, StringComparison.Ordinal)) return;
            _colorblindMode = colorblindMode;
            _language = normLang;
            _internalDirty = true;
        }

        public void SetClickThrough(bool clickThrough)
        {
            bool changed = (_clickThrough != clickThrough);
            _clickThrough = clickThrough;
            _overlayConfig.ClickThrough = clickThrough;
            if (clickThrough) { _activeDragBlock = null; _activeDragLayerId = null; _dragMovedRegion = false; _dragMovedHud = false; Cursor = Cursors.Default; }
            if (IsHandleCreated && !IsDisposed) Win32LayeredInterop.SetClickThrough(Handle, clickThrough);
            if (changed) _internalDirty = true;
        }

        public void ResetPositions()
        {
            _overlayConfig.HudX = -1;
            _overlayConfig.HudY = -1;
            _overlayConfig.HudMonitor = string.Empty;
            _zones.Clear();
            for (int i = 0; i < _layers.Count; i++)
                if (_layers[i] is IOverlayInteractiveLayer inter) inter.ResetLayout();
            SyncBoundsToTargetMonitor();
            _internalDirty = true;
        }

        public void UpdateRegion(CaptureRegionConfig region)
        {
            if (region == null) return;
            CaptureRegionConfig cloned = region.Clone();
            cloned.NormalizeAndClamp();
            if (_region != null && _region.X == cloned.X && _region.Y == cloned.Y &&
                _region.Width == cloned.Width && _region.Height == cloned.Height) return;
            _region = cloned;
            SyncBoundsToTargetMonitor();
            _internalDirty = true;
        }

        public void SetVirtualOcrBounds(Rectangle bounds) { if (_virtualOcrBounds != bounds) { _virtualOcrBounds = bounds; _internalDirty = true; } }

        public void UpdateStatus(PipelineSnapshot snapshot)
        {
            PipelineSnapshot next = snapshot ?? new PipelineSnapshot();
            string key = ComputeStatusVisualKey(next);
            _snapshot = next;
            if (!string.Equals(key, _lastStatusKey, StringComparison.Ordinal))
            {
                _lastStatusKey = key;
                _internalDirty = true;
            }
        }

        public void ForceRenderNow() { _internalDirty = true; if (!IsDisposed && IsHandleCreated) RenderCompositeFrame(); }

        private void OnRenderTimerTick(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated || !Visible) return;
            if (LiveSnapshotProvider != null)
            {
                try
                {
                    PipelineSnapshot live = LiveSnapshotProvider();
                    if (live != null)
                    {
                        if (VirtualOcrBoundsProvider != null) SetVirtualOcrBounds(VirtualOcrBoundsProvider());
                        UpdateStatus(live);
                        OnLiveFrameTick?.Invoke(live);
                    }
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(_toastOverride) && Environment.TickCount64 >= _toastExpireTickMs)
            {
                _toastOverride = string.Empty;
                _toastExpireTickMs = 0;
                _internalDirty = true;
            }
            if (!_internalDirty && !AnyVisibleLayerDirty()) return;
            RenderCompositeFrame();
        }

        private bool AnyVisibleLayerDirty() { foreach (IOverlayLayerProvider l in _layers) if (l != null && l.IsVisible && l.IsDirty) return true; return false; }

        public void UpdateOverlayConfig(OverlayConfig config)
        {
            if (config == null) return;
            bool wasDetailed = _overlayConfig != null && _overlayConfig.DetailedHud;
            _overlayConfig = config.Clone();
            _overlayConfig.NormalizeAndClamp();
            if (_clickThrough != _overlayConfig.ClickThrough) SetClickThrough(_overlayConfig.ClickThrough);
            if (wasDetailed != _overlayConfig.DetailedHud) _lastStatusKey = string.Empty;
            SyncBoundsToTargetMonitor();
            _internalDirty = true;
        }

        public void ShowToast(string message, int durationMs = 3000)
        {
            _toastOverride = message ?? string.Empty;
            _toastExpireTickMs = string.IsNullOrEmpty(_toastOverride) ? 0 : Environment.TickCount64 + Math.Max(250, durationMs);
            _internalDirty = true;
        }

        private void RenderCompositeFrame()
        {
            if (!EnsureBackbuffer(_hostBounds.Width, _hostBounds.Height)) return;
            Graphics g = _backbufferGraphics;
            g.PageUnit = GraphicsUnit.Pixel; g.Clear(Color.Transparent);
            g.CompositingMode = CompositingMode.SourceOver; g.CompositingQuality = CompositingQuality.HighQuality;
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.None;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.TextContrast = 0;

            bool masterOn = _overlayConfig == null || _overlayConfig.Enabled;
            OverlayRenderContext ctx = BuildRenderContext();
            for (int i = 0; i < _layers.Count; i++)
            {
                IOverlayLayerProvider layer = _layers[i];
                if (layer == null || !layer.IsVisible) continue;
                if (!string.IsNullOrEmpty(_onlyLayerId) && !string.Equals(layer.LayerId, _onlyLayerId, StringComparison.OrdinalIgnoreCase)) continue;
                if (_soloUnlockModeOnly && string.Equals(layer.LayerId, OverlayZoneRegistry.ZoneOcrBrackets, StringComparison.OrdinalIgnoreCase)) continue;
                if (!masterOn && !IsOptInStandaloneLayer(layer.LayerId)) continue;
                layer.Render(_backbufferGraphics, ctx);
            }

            byte alpha = (byte)Math.Max(0, Math.Min(255, Math.Round(_overlayOpacity * 255.0)));
            bool pushed = Win32LayeredInterop.PushLayeredFrame(
                Handle, _memDc, _hostBounds.Left, _hostBounds.Top, _backbufferSize.Width, _backbufferSize.Height, alpha);
            if (!pushed)
            {
                int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                _pushFailureCount++;
                _lastPushError = "UpdateLayeredWindow failed (win32=" + err + ") at " + _hostBounds;
                System.Diagnostics.Trace.WriteLine("[LayeredOverlayHost] " + _lastPushError);
            }
            _internalDirty = false;
            _renderCount++;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                TryUnsubscribeDisplayEvents();
                _renderTimer.Stop(); _renderTimer.Dispose();
                for (int i = 0; i < _layers.Count; i++) { try { _layers[i]?.Dispose(); } catch { } }
                _layers.Clear();
                ReleaseBackbuffer();
            }
            base.Dispose(disposing);
        }
    }
}

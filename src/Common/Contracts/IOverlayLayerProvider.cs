using System;
using System.Collections.Generic;
using System.Drawing;
using Apsil.Agent.Common;

namespace Apsil.Agent.Common
{
    public interface IOverlayLayerProvider : IDisposable
    {
        string LayerId { get; }
        int ZOrder { get; }
        bool IsVisible { get; }
        bool IsDirty { get; }
        void Render(Graphics g, OverlayRenderContext ctx);
        bool HitTestDrag(Point pt, out string blockId);
    }

    public interface IOverlayInteractiveLayer
    {
        bool HitTestResize(Point localPt, out string blockId);
        void OnBlockDragged(string blockId, Point deltaScreenPx, Rectangle activeScreenBounds);
        void OnBlockZoomed(string blockId, double scaleDelta, Rectangle activeScreenBounds);
        void OnInteractionEnded(string blockId, bool commit);
        void ResetLayout();
    }

    public sealed class OverlayRenderContext
    {
        public Rectangle ScreenBounds { get; set; }
        public Point HostOrigin { get; set; }
        public Size FrameSize { get; set; }
        public PipelineSnapshot Snapshot { get; set; }
        public UnifiedTelemetryFrame Frame { get; set; }
        public bool ColorblindMode { get; set; }
        public string Language { get; set; }
        public bool LayoutUnlocked { get; set; }
        public bool AdjustingRegion { get; set; }
        public bool ClickThrough { get; set; }
        public Rectangle VirtualOcrBounds { get; set; }
        public CaptureRegionConfig CaptureRegion { get; set; }
        public double OverlayOpacity { get; set; }
        public bool ShowOcrBrackets { get; set; }
        public bool ShowCaptureGuide { get; set; }
        public bool DetailedHud { get; set; }
        public bool ShowOcrQualityAlert { get; set; }
        public string ToastMessage { get; set; }
        public bool IsOcrQualityLow { get; set; }
        public Point HudAnchorLocal { get; set; }
        public OverlayZoneRegistry Zones { get; set; }
        public float EffectiveScale { get; set; }
        public float AutoScaleOnly { get; set; }
        public DisplayInfoCloakConfig CloakConfig { get; set; }
        public bool DockStatusPillTopRight { get; set; }
        public bool CloakCoversTopRight { get; set; }

        public OverlayRenderContext()
        {
            Language = "en";
            OverlayOpacity = 1.0;
            ClickThrough = true;
            ToastMessage = string.Empty;
            EffectiveScale = 1.0f;
        }

        public static float ComputeAutoScale(Rectangle screenBounds)
        {
            int h = screenBounds.Height > 0 ? screenBounds.Height : 1080;
            float s = h / 1080f;
            if (s < 0.85f) s = 0.85f;
            if (s > 2.25f) s = 2.25f;
            return s;
        }

        public int Sc(int basePx)
        {
            float eff = EffectiveScale > 0.1f ? EffectiveScale : 1.0f;
            if (basePx == 0) return 0;
            int scaled = (int)Math.Round(basePx * eff);
            return basePx > 0 ? Math.Max(1, scaled) : Math.Min(-1, scaled);
        }

        public float Scf(float basePx)
        {
            float eff = EffectiveScale > 0.1f ? EffectiveScale : 1.0f;
            if (Math.Abs(basePx) < 0.0001f) return 0f;
            float scaled = basePx * eff;
            return basePx > 0f ? Math.Max(0.5f, scaled) : Math.Min(-0.5f, scaled);
        }

        public Point ToLocal(Point screenPoint)
        {
            return new Point(screenPoint.X - HostOrigin.X, screenPoint.Y - HostOrigin.Y);
        }

        public Rectangle ToLocal(Rectangle screenRect)
        {
            return new Rectangle(screenRect.X - HostOrigin.X, screenRect.Y - HostOrigin.Y, screenRect.Width, screenRect.Height);
        }

        public Point ToScreen(Point localPoint)
        {
            return new Point(localPoint.X + HostOrigin.X, localPoint.Y + HostOrigin.Y);
        }
    }

    public sealed class AgentOverlayContext
    {
        public ClientConfig Config { get; set; }
        public bool ColorblindMode { get; set; }
        public string Language { get; set; }
        public OverlayZoneRegistry Zones { get; set; }
        public Font MonoBoldFont { get; set; }
        public Action<bool> SetOverlayUnlocked { get; set; }
        public Action SyncOverlayVisibility { get; set; }
        public Action RequestStartLocalCapture { get; set; }
        public Action<Action> BindToggleOverlayHotkey { get; set; }
        public Action<Action> BindQuickPingHotkey { get; set; }

        public AgentOverlayContext() { Language = "en"; }
    }

    public sealed class OverlayZoneRegistry
    {
        // Generic semantic zone identifiers (zero Lab-specific symbol names in src/).
        public const string ZoneOcrBrackets = "ocr-brackets";
        public const string ZoneDisplayInfoCloak = "displayinfo-cloak";
        public const string ZoneStatusPill = "status-pill";
        public const string ZoneContextualHud = "solo-hud";
        public const string ZoneTacticalOverlay = "raid-overlay";

        private readonly object _sync = new object();
        private readonly Dictionary<string, Rectangle> _claimed =
            new Dictionary<string, Rectangle>(StringComparer.OrdinalIgnoreCase);

        public void Clear()
        {
            lock (_sync) { _claimed.Clear(); }
        }

        public void Release(string layerId)
        {
            if (string.IsNullOrEmpty(layerId)) return;
            lock (_sync) { _claimed.Remove(layerId); }
        }

        public bool TryGetZone(string layerId, out Rectangle bounds)
        {
            if (string.IsNullOrEmpty(layerId)) { bounds = Rectangle.Empty; return false; }
            lock (_sync) { return _claimed.TryGetValue(layerId, out bounds); }
        }

        public Rectangle GetDefaultBounds(string layerId, Rectangle activeWorkingArea)
        {
            return GetDefaultBounds(layerId, activeWorkingArea, Size.Empty);
        }

        public Rectangle GetDefaultBounds(string layerId, Rectangle activeWorkingArea, Size desiredSize)
        {
            Rectangle wa = (activeWorkingArea.Width > 0 && activeWorkingArea.Height > 0)
                ? activeWorkingArea
                : new Rectangle(0, 0, 1920, 1080);

            if (string.Equals(layerId, ZoneStatusPill, StringComparison.OrdinalIgnoreCase))
            {
                int w = desiredSize.Width > 0 ? desiredSize.Width : 340;
                int h = desiredSize.Height > 0 ? desiredSize.Height : 28;
                return ClampToArea(new Rectangle(wa.Left + 20, wa.Top + 14, w, h), wa);
            }
            if (string.Equals(layerId, ZoneOcrBrackets, StringComparison.OrdinalIgnoreCase))
            {
                int w = desiredSize.Width > 0 ? desiredSize.Width : 400;
                int h = desiredSize.Height > 0 ? desiredSize.Height : 240;
                return ClampToArea(new Rectangle(wa.Right - w - 16, wa.Top + 14, w, h), wa);
            }
            if (string.Equals(layerId, ZoneTacticalOverlay, StringComparison.OrdinalIgnoreCase))
            {
                int w = desiredSize.Width > 0 ? desiredSize.Width : 280;
                int h = desiredSize.Height > 0 ? desiredSize.Height : 320;
                int topY = wa.Top + Math.Max(270, wa.Height / 4);
                return ClampToArea(new Rectangle(wa.Right - w - 16, topY, w, h), wa);
            }
            if (string.Equals(layerId, ZoneContextualHud, StringComparison.OrdinalIgnoreCase))
            {
                int w = desiredSize.Width > 0 ? desiredSize.Width : 460;
                int h = desiredSize.Height > 0 ? desiredSize.Height : 130;
                int x = wa.Left + Math.Max(20, (wa.Width - w) / 2);
                return ClampToArea(new Rectangle(x, wa.Bottom - h - 24, w, h), wa);
            }
            int fbW = desiredSize.Width > 0 ? desiredSize.Width : 260;
            int fbH = desiredSize.Height > 0 ? desiredSize.Height : 48;
            return ClampToArea(new Rectangle(wa.Left + 20, wa.Top + 56, fbW, fbH), wa);
        }

        public bool TryClaim(string layerId, Rectangle bounds)
        {
            if (string.IsNullOrEmpty(layerId) || bounds.IsEmpty) return false;
            lock (_sync)
            {
                foreach (KeyValuePair<string, Rectangle> kv in _claimed)
                {
                    if (!string.Equals(kv.Key, layerId, StringComparison.OrdinalIgnoreCase) && kv.Value.IntersectsWith(bounds))
                        return false;
                }
                _claimed[layerId] = bounds;
                return true;
            }
        }

        public Rectangle ReserveZone(string layerId, Rectangle preferredBounds, Rectangle safeArea)
        {
            if (string.IsNullOrEmpty(layerId)) return preferredBounds;
            Rectangle area = (safeArea.Width > 0 && safeArea.Height > 0) ? safeArea : new Rectangle(0, 0, 1920, 1080);
            Rectangle candidate = ClampToArea(preferredBounds, area);
            lock (_sync)
            {
                const int pad = 8;
                for (int attempt = 0; attempt < 16; attempt++)
                {
                    Rectangle blocker = Rectangle.Empty;
                    bool conflict = false;
                    foreach (KeyValuePair<string, Rectangle> kv in _claimed)
                    {
                        if (!string.Equals(kv.Key, layerId, StringComparison.OrdinalIgnoreCase) && kv.Value.IntersectsWith(candidate))
                        {
                            blocker = kv.Value;
                            conflict = true;
                            break;
                        }
                    }
                    if (!conflict) { _claimed[layerId] = candidate; return candidate; }
                    if (blocker.Bottom + pad + candidate.Height <= area.Bottom)
                        candidate = new Rectangle(candidate.X, blocker.Bottom + pad, candidate.Width, candidate.Height);
                    else if (blocker.Top - candidate.Height - pad >= area.Top)
                        candidate = new Rectangle(candidate.X, blocker.Top - candidate.Height - pad, candidate.Width, candidate.Height);
                    else if (blocker.Right + pad + candidate.Width <= area.Right)
                        candidate = new Rectangle(blocker.Right + pad, ClampY(candidate.Y, candidate.Height, area), candidate.Width, candidate.Height);
                    else break;
                }
                candidate = ClampToArea(candidate, area);
                _claimed[layerId] = candidate;
                return candidate;
            }
        }

        private static Rectangle ClampToArea(Rectangle rect, Rectangle area)
        {
            int w = Math.Max(1, Math.Min(rect.Width, area.Width));
            int h = Math.Max(1, Math.Min(rect.Height, area.Height));
            return new Rectangle(Math.Max(area.Left, Math.Min(rect.X, area.Right - w)), ClampY(rect.Y, h, area), w, h);
        }

        private static int ClampY(int y, int height, Rectangle area)
        {
            return Math.Max(area.Top, Math.Min(y, area.Bottom - height));
        }
    }
}

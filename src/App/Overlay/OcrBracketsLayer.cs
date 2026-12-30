using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using Apsil.Agent.Common;
using Apsil.Agent.App.Theme;

namespace Apsil.Agent.App.Overlay
{
    /// <summary>
    /// Discreet 14px corner brackets around VirtualOcrBounds (or full interactive
    /// frame with coordinates and bottom-right resize handle during calibration).
    /// Hidden outside calibration / OCR alert unless ShowOcrBrackets is enabled.
    /// </summary>
    public sealed class OcrBracketsLayer : IOverlayLayerProvider
    {
        private const int CornerLength = 14, ResizeHandleSize = 14, PillHeight = 20, BorderHitTolerance = 10;
        private const float BaseFontPx = 11.0f;

        private readonly Font _externalFont;
        private Font _pixelFont;
        private int _pixelFontDpi;
        private bool _isDirty = true, _isVisible = true, _disposed, _lastRenderedAdjusting;
        private Rectangle _lastTargetRectLocal = Rectangle.Empty, _lastPillRectLocal = Rectangle.Empty, _lastHandleRectLocal = Rectangle.Empty;

        public OcrBracketsLayer() : this(null) { }
        public OcrBracketsLayer(Font externalFont) { _externalFont = externalFont; }

        public string LayerId => OverlayZoneRegistry.ZoneOcrBrackets;
        public int ZOrder => 10;
        public bool IsVisible { get => _isVisible && !_disposed; set { if (_isVisible != value) { _isVisible = value; _isDirty = true; } } }
        public bool IsDirty => _isDirty;
        public Rectangle LastTargetRectLocal => _lastTargetRectLocal;
        public Rectangle LastPillRectLocal => _lastPillRectLocal;
        public Rectangle LastHandleRectLocal => _lastHandleRectLocal;

        public void MarkDirty() => _isDirty = true;

        public void Render(Graphics g, OverlayRenderContext ctx)
        {
            if (_disposed || g == null || ctx == null) return;

            bool adjusting = ctx.AdjustingRegion;
            bool shouldDraw = adjusting || ctx.ShowOcrBrackets || ctx.IsOcrQualityLow;
            if (!shouldDraw)
            {
                _lastTargetRectLocal = Rectangle.Empty;
                _lastPillRectLocal = Rectangle.Empty;
                _lastHandleRectLocal = Rectangle.Empty;
                _lastRenderedAdjusting = false;
                if (ctx.Zones != null) ctx.Zones.Release(LayerId);
                _isDirty = false;
                return;
            }

            Rectangle screenRect = ResolveTargetScreenRect(ctx);
            Rectangle localRect = ctx.ToLocal(screenRect);
            if (ctx.Zones != null) ctx.Zones.ReserveZone(LayerId, screenRect, ctx.ScreenBounds);

            bool cb = ctx.ColorblindMode;
            Color accent = ApsilPalette.AccentColor(cb);
            Color stroke = adjusting
                ? accent
                : (ctx.IsOcrQualityLow
                    ? ApsilPalette.WarnColor(cb)
                    : Color.FromArgb(190, ApsilPalette.OkColor(cb)));

            if (adjusting)
            {
                RenderCalibrationFrame(g, ctx, screenRect, localRect, stroke, accent);
            }
            else
            {
                RenderCornerBrackets(g, localRect, stroke);
                _lastPillRectLocal = Rectangle.Empty;
                _lastHandleRectLocal = Rectangle.Empty;
            }

            _lastTargetRectLocal = localRect;
            _lastRenderedAdjusting = adjusting;
            _isDirty = false;
        }

        public bool HitTestDrag(Point pt, out string blockId)
        {
            if (!_disposed && _isVisible && !_lastTargetRectLocal.IsEmpty && _lastRenderedAdjusting)
            {
                if (!_lastHandleRectLocal.IsEmpty)
                {
                    Rectangle expandedHandle = Rectangle.Inflate(_lastHandleRectLocal, 4, 4);
                    if (expandedHandle.Contains(pt))
                    {
                        blockId = LayeredOverlayHost.DragBlockOcrResize;
                        return true;
                    }
                }
                if ((!_lastPillRectLocal.IsEmpty && _lastPillRectLocal.Contains(pt)) ||
                    IsNearBorder(pt, _lastTargetRectLocal, BorderHitTolerance))
                {
                    blockId = LayeredOverlayHost.DragBlockOcrMove;
                    return true;
                }
            }
            blockId = null;
            return false;
        }

        private static Rectangle ResolveTargetScreenRect(OverlayRenderContext ctx)
        {
            if (!ctx.VirtualOcrBounds.IsEmpty && ctx.VirtualOcrBounds.Width >= 16 && ctx.VirtualOcrBounds.Height >= 16)
            {
                return ctx.VirtualOcrBounds;
            }
            CaptureRegionConfig reg = ctx.CaptureRegion;
            if (reg != null)
            {
                return new Rectangle(reg.X, reg.Y, Math.Max(64, reg.Width), Math.Max(64, reg.Height));
            }
            return new Rectangle(1190, 0, 730, 389);
        }

        private static void RenderCornerBrackets(Graphics g, Rectangle r, Color stroke)
        {
            int arm = Math.Min(CornerLength, Math.Min(r.Width, r.Height) / 3);
            if (arm < 4) arm = 4;

            using (Pen pen = new Pen(stroke, 1.5f))
            {
                pen.StartCap = LineCap.Square;
                pen.EndCap = LineCap.Square;

                // Top-left
                g.DrawLine(pen, r.Left, r.Top, r.Left + arm, r.Top);
                g.DrawLine(pen, r.Left, r.Top, r.Left, r.Top + arm);
                // Top-right
                g.DrawLine(pen, r.Right - arm, r.Top, r.Right, r.Top);
                g.DrawLine(pen, r.Right, r.Top, r.Right, r.Top + arm);
                // Bottom-left
                g.DrawLine(pen, r.Left, r.Bottom - arm, r.Left, r.Bottom);
                g.DrawLine(pen, r.Left, r.Bottom, r.Left + arm, r.Bottom);
                // Bottom-right
                g.DrawLine(pen, r.Right - arm, r.Bottom, r.Right, r.Bottom);
                g.DrawLine(pen, r.Right, r.Bottom - arm, r.Right, r.Bottom);
            }
        }

        private void RenderCalibrationFrame(
            Graphics g,
            OverlayRenderContext ctx,
            Rectangle screenRect,
            Rectangle localRect,
            Color stroke,
            Color accent)
        {
            g.PageUnit = GraphicsUnit.Pixel;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.TextContrast = 0;

            using (SolidBrush tint = new SolidBrush(Color.FromArgb(24, stroke.R, stroke.G, stroke.B)))
            using (Pen framePen = new Pen(stroke, 1.5f))
            {
                g.FillRectangle(tint, localRect);
                g.DrawRectangle(framePen, localRect);
            }

            RenderCornerBrackets(g, Rectangle.Inflate(localRect, 1, 1), accent);

            string lang = UiStrings.NormalizeLang(ctx.Language);
            string label = string.Format(
                CultureInfo.InvariantCulture,
                "OCR {0} ({1}, {2}, {3}\u00D7{4})",
                UiStrings.Get(lang, "ovl_adjust"),
                screenRect.X, screenRect.Y, screenRect.Width, screenRect.Height);

            Font font = EnsurePixelFont(g.DpiY);
            Rectangle pillRect;
            using (StringFormat fmt = StatusPillLayer.CreateTypographicFormat())
            {
                SizeF ts = g.MeasureString(label, font, int.MaxValue, fmt);
                int pillW = Math.Max(180, (int)Math.Ceiling(ts.Width) + 14);
                int pillH = Math.Max(PillHeight, (int)Math.Ceiling(ts.Height) + 6);
                int pillX = (int)Math.Round((double)localRect.Left);
                int pillY = (int)Math.Round((double)(localRect.Top - pillH - 4));
                if (pillY < 2) pillY = localRect.Bottom + 4;
                int maxRight = Math.Max(pillW + 4, ctx.FrameSize.Width - 4);
                if (pillX + pillW > maxRight) pillX = Math.Max(4, maxRight - pillW);
                pillRect = new Rectangle(pillX, pillY, pillW, pillH);

                using (SolidBrush pillBg = new SolidBrush(Color.FromArgb(0xDC, 0x0B, 0x0D, 0x11)))
                using (Pen pillBorder = new Pen(stroke, 1.0f))
                using (SolidBrush textBrush = new SolidBrush(ApsilPalette.TextPrimary))
                {
                    g.FillRectangle(pillBg, pillRect);
                    g.DrawRectangle(pillBorder, pillRect);
                    g.DrawString(label, font, textBrush, new RectangleF(pillRect.X + 7, pillRect.Y, pillRect.Width - 10, pillRect.Height), fmt);
                }
            }

            Rectangle handleRect = new Rectangle(
                localRect.Right - (ResizeHandleSize / 2),
                localRect.Bottom - (ResizeHandleSize / 2),
                ResizeHandleSize,
                ResizeHandleSize);

            using (SolidBrush handleFill = new SolidBrush(accent))
            using (Pen handleBorder = new Pen(ApsilPalette.BgCanvas, 1.5f))
            {
                g.FillRectangle(handleFill, handleRect);
                g.DrawRectangle(handleBorder, handleRect);
            }

            _lastPillRectLocal = pillRect;
            _lastHandleRectLocal = handleRect;
        }

        private static bool IsNearBorder(Point pt, Rectangle rect, int tolerance)
        {
            Rectangle outer = Rectangle.Inflate(rect, tolerance, tolerance);
            if (!outer.Contains(pt)) return false;
            Rectangle inner = Rectangle.Inflate(rect, -tolerance, -tolerance);
            return !inner.Contains(pt);
        }

        private Font EnsurePixelFont(float dpiY)
        {
            int dpi = (int)Math.Round(dpiY > 1f ? dpiY : 96f);
            if (_pixelFont != null && _pixelFontDpi == dpi) return _pixelFont;
            _pixelFont?.Dispose();
            _pixelFont = StatusPillLayer.CreatePixelMonoFont(_externalFont, BaseFontPx, dpi);
            _pixelFontDpi = dpi;
            return _pixelFont;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _pixelFont?.Dispose();
            _pixelFont = null;
        }
    }
}

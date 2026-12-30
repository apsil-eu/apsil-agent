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
    /// Ultra-thin semi-transparent status pill anchored top-left above the ship MFD.
    /// Zero GDI leaks: owned font is disposed in Dispose(), per-frame pens/brushes are scoped.
    /// </summary>
    public sealed class StatusPillLayer : IOverlayLayerProvider
    {
        private const int PadX = 10, PadY = 4, DotSize = 6, DotGap = 6, CornerRadius = 6, PillMinHeight = 22;
        private const float BaseFontPx = 12.0f;

        private readonly Font _externalFont;
        private Font _pixelFont;
        private int _pixelFontScaleKey;
        private bool _isDirty = true, _isVisible = true, _disposed;
        private Rectangle _lastBoundsLocal = Rectangle.Empty;
        private string _lastText = string.Empty;

        public StatusPillLayer() : this(null) { }
        public StatusPillLayer(Font externalFont) { _externalFont = externalFont; }

        public string LayerId => OverlayZoneRegistry.ZoneStatusPill;
        public int ZOrder => 20;
        public bool IsVisible { get => _isVisible && !_disposed; set { if (_isVisible != value) { _isVisible = value; _isDirty = true; } } }
        public bool IsDirty => _isDirty;
        public Rectangle LastBoundsLocal => _lastBoundsLocal;
        public string LastText => _lastText;

        public void MarkDirty() => _isDirty = true;

        public void Render(Graphics g, OverlayRenderContext ctx)
        {
            if (_disposed || g == null || ctx == null) return;
            if (ctx.DockStatusPillTopRight && ctx.CloakCoversTopRight && !ctx.AdjustingRegion && !ctx.LayoutUnlocked)
            {
                _lastBoundsLocal = Rectangle.Empty;
                _isDirty = false;
                return;
            }

            PipelineSnapshot snap = ctx.Snapshot ?? new PipelineSnapshot();
            string lang = UiStrings.NormalizeLang(ctx.Language);
            string text = FormatText(snap, ctx, lang);
            bool cb = ctx.ColorblindMode;

            g.PageUnit = GraphicsUnit.Pixel;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.TextContrast = 0;
            float eff = ctx.EffectiveScale > 0.1f ? ctx.EffectiveScale : 1.0f;
            int padX = ctx.Sc(PadX), padY = ctx.Sc(PadY), dotSize = ctx.Sc(DotSize), dotGap = ctx.Sc(DotGap);
            int cornerRadius = ctx.DockStatusPillTopRight ? ctx.Sc(3) : ctx.Sc(CornerRadius);
            int minH = ctx.Sc(PillMinHeight), edgePad = ctx.DockStatusPillTopRight ? 0 : ctx.Sc(4);
            Font font = EnsurePixelFont(eff);

            using (StringFormat fmt = CreateTypographicFormat())
            {
                SizeF textSize = g.MeasureString(text, font, int.MaxValue, fmt);
                int boxW = dotSize + dotGap + (int)Math.Ceiling(textSize.Width) + (padX * 2);
                int boxH = Math.Max(minH, (int)Math.Ceiling(textSize.Height) + (padY * 2));

                Rectangle localScreen = ctx.ToLocal(ctx.ScreenBounds);
                if (localScreen.Width <= 0 || localScreen.Height <= 0)
                    localScreen = new Rectangle(0, 0, Math.Max(1, ctx.FrameSize.Width), Math.Max(1, ctx.FrameSize.Height));

                int x, y;
                if (ctx.DockStatusPillTopRight)
                {
                    // Dock flush top-right over r_DisplayInfo Client: <name> Id: line (margin 0)
                    int rightEdge = localScreen.Right;
                    int topEdge = localScreen.Top;
                    if (!ctx.VirtualOcrBounds.IsEmpty && ctx.VirtualOcrBounds.Width >= 64)
                    {
                        Rectangle ocrLocal = ctx.ToLocal(ctx.VirtualOcrBounds);
                        if (ocrLocal.Right > localScreen.Left + 64 && ocrLocal.Right <= localScreen.Right) rightEdge = ocrLocal.Right;
                        if (ocrLocal.Top >= localScreen.Top && ocrLocal.Top < localScreen.Top + ctx.Sc(40)) topEdge = ocrLocal.Top;
                    }
                    int minTopRightW = ctx.Sc(330);
                    if (boxW < minTopRightW) boxW = Math.Min(localScreen.Width, minTopRightW);
                    x = Clamp(rightEdge - boxW, localScreen.Left, Math.Max(localScreen.Left, localScreen.Right - boxW));
                    y = Clamp(topEdge, localScreen.Top, Math.Max(localScreen.Top, localScreen.Bottom - boxH));
                }
                else
                {
                    Point anchor = ctx.HudAnchorLocal;
                    if (anchor.IsEmpty && ctx.Zones != null)
                    {
                        Rectangle def = ctx.Zones.GetDefaultBounds(LayerId, ctx.ScreenBounds, new Size(boxW, boxH));
                        anchor = ctx.ToLocal(def.Location);
                    }
                    x = Clamp((int)Math.Round((double)anchor.X), localScreen.Left + edgePad, Math.Max(localScreen.Left + edgePad, localScreen.Right - boxW - edgePad));
                    y = Clamp((int)Math.Round((double)anchor.Y), localScreen.Top + edgePad, Math.Max(localScreen.Top + edgePad, localScreen.Bottom - boxH - edgePad));
                }
                Rectangle pillLocal = new Rectangle(x, y, boxW, boxH);

                if (ctx.Zones != null && !ctx.DockStatusPillTopRight)
                    ctx.Zones.ReserveZone(LayerId, new Rectangle(ctx.ToScreen(pillLocal.Location), pillLocal.Size), ctx.ScreenBounds);

                Color stateColor = ResolveStateColor(snap, ctx, cb);
                byte bgAlpha = ctx.DockStatusPillTopRight ? (byte)0xF2 : (byte)0xCC;
                using (GraphicsPath path = CreateRoundedRect(pillLocal, cornerRadius))
                using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(bgAlpha, 0x0B, 0x0D, 0x11)))
                using (Pen borderPen = new Pen(stateColor, Math.Max(1.0f, ctx.Scf(1.0f))))
                using (SolidBrush dotBrush = new SolidBrush(stateColor))
                using (SolidBrush textBrush = new SolidBrush(ApsilPalette.TextPrimary))
                {
                    g.FillPath(bgBrush, path); g.DrawPath(borderPen, path);
                    g.FillEllipse(dotBrush, pillLocal.X + padX, pillLocal.Y + ((pillLocal.Height - dotSize) / 2), dotSize, dotSize);
                    RectangleF textRect = new RectangleF(pillLocal.X + padX + dotSize + dotGap, pillLocal.Y, Math.Max(1, pillLocal.Width - (padX * 2) - dotSize - dotGap), pillLocal.Height);
                    g.DrawString(text, font, textBrush, textRect, fmt);
                }
                _lastBoundsLocal = pillLocal; _lastText = text; _isDirty = false;
            }
        }

        public bool HitTestDrag(Point pt, out string blockId)
        {
            if (!_disposed && _isVisible && !_lastBoundsLocal.IsEmpty && _lastBoundsLocal.Contains(pt))
            {
                blockId = LayeredOverlayHost.DragBlockStatusPill;
                return true;
            }
            blockId = null;
            return false;
        }

        public static string FormatText(PipelineSnapshot snap, OverlayRenderContext ctx, string lang)
        {
            PipelineSnapshot s = snap ?? new PipelineSnapshot();
            string mode = string.IsNullOrEmpty(s.RecordingMode)
                ? (s.IsRunning ? UiStrings.Get(lang, "ovl_rec") : UiStrings.Get(lang, "ovl_idle"))
                : s.RecordingMode;

            string elapsed = s.IsRunning && s.ActiveElapsedSec >= 0.0
                ? " " + FormatDuration(s.ActiveElapsedSec)
                : string.Empty;

            string line;
            if (ctx != null && ctx.DetailedHud)
            {
                string grpcPart = string.Equals(s.GrpcStatus, "Connected", StringComparison.OrdinalIgnoreCase)
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0}Hz gRPC", s.GrpcHz)
                    : (string.IsNullOrEmpty(s.GrpcStatus) ? "gRPC off" : "gRPC " + s.GrpcStatus);

                string backendTag = string.Empty;
                if (s.IsRunning && !string.IsNullOrEmpty(s.OcrBackend))
                {
                    if (string.Equals(s.OcrBackend, "MiniCNN", StringComparison.OrdinalIgnoreCase)) backendTag = " [CNN]";
                    else if (string.Equals(s.OcrBackend, "WinRT", StringComparison.OrdinalIgnoreCase)) backendTag = " [WRT]";
                }

                line = string.Format(
                    CultureInfo.InvariantCulture,
                    "APSIL {0}{1} \u00B7 {2} \u00B7 {3:0}Hz OCR \u00B7 {4:0.0}ms{5}",
                    mode,
                    elapsed,
                    grpcPart,
                    s.OcrHz,
                    s.AvgOcrLatencyMs,
                    backendTag);
            }
            else
            {
                line = "APSIL " + mode + elapsed;
                if (s.IsRunning && string.Equals(s.GrpcStatus, "AuthError", StringComparison.OrdinalIgnoreCase))
                {
                    line += " \u00B7 gRPC Auth";
                }
            }

            if (ctx != null && ctx.ShowOcrQualityAlert && !string.IsNullOrEmpty(s.OcrQualityWarning))
                line += " [! " + s.OcrQualityWarning + "]";
            if (ctx != null && !string.IsNullOrEmpty(ctx.ToastMessage))
                line += " \u00B7 " + ctx.ToastMessage;
            if (ctx != null && ctx.AdjustingRegion)
                line += " [" + UiStrings.Get(lang, "ovl_adjust") + "]";
            return line;
        }

        private static Color ResolveStateColor(PipelineSnapshot snap, OverlayRenderContext ctx, bool cb)
        {
            if (ctx != null && !string.IsNullOrEmpty(ctx.ToastMessage)) return ApsilPalette.AccentBrightColor(cb);
            if (ctx != null && ctx.ShowOcrQualityAlert && snap != null && !string.IsNullOrEmpty(snap.OcrQualityWarning)) return ApsilPalette.WarnColor(cb);
            if (snap != null && snap.IsRunning) return ApsilPalette.ErrColor(cb);
            if (ctx != null && ctx.AdjustingRegion) return ApsilPalette.AccentColor(cb);
            return ApsilPalette.OkColor(cb);
        }

        private static string FormatDuration(double totalSeconds)
        {
            int sec = Math.Max(0, (int)Math.Floor(totalSeconds));
            int hours = sec / 3600;
            int mins = (sec % 3600) / 60;
            int rem = sec % 60;
            return hours > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", hours, mins, rem)
                : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", mins, rem);
        }

        private static GraphicsPath CreateRoundedRect(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure(); return path;
        }

        private Font EnsurePixelFont(float effectiveScale)
        {
            float eff = effectiveScale > 0.1f ? effectiveScale : 1.0f;
            int key = (int)Math.Round(eff * 100f);
            if (_pixelFont != null && _pixelFontScaleKey == key) return _pixelFont;
            _pixelFont?.Dispose();
            _pixelFont = CreatePixelMonoFontForScale(_externalFont, BaseFontPx, eff);
            _pixelFontScaleKey = key;
            return _pixelFont;
        }

        internal static StringFormat CreateTypographicFormat()
        {
            StringFormat fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
            fmt.LineAlignment = StringAlignment.Center; fmt.Alignment = StringAlignment.Near;
            fmt.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            return fmt;
        }

        internal static Font CreatePixelMonoFontForScale(Font externalFont, float basePx, float effectiveScale)
        {
            float px = (float)Math.Max(9.0, Math.Round(basePx * (effectiveScale > 0.1f ? effectiveScale : 1.0f)));
            return CreatePixelMonoFontExact(externalFont, px);
        }

        internal static Font CreatePixelMonoFont(Font externalFont, float basePx, float dpiY)
        {
            float px = (float)Math.Max(9.0, Math.Round(basePx * (dpiY > 1f ? Math.Max(1.0f, dpiY / 96.0f) : 1.0f)));
            return CreatePixelMonoFontExact(externalFont, px);
        }

        private static Font CreatePixelMonoFontExact(Font externalFont, float px)
        {
            if (externalFont != null && externalFont.FontFamily != null)
            {
                string fn = externalFont.FontFamily.Name ?? string.Empty;
                FontStyle style = (string.Equals(fn, "Consolas", StringComparison.OrdinalIgnoreCase) || (fn.IndexOf("SemiBold", StringComparison.OrdinalIgnoreCase) < 0 && externalFont.FontFamily.IsStyleAvailable(FontStyle.Bold))) ? FontStyle.Bold : externalFont.Style;
                try { return new Font(externalFont.FontFamily, px, style, GraphicsUnit.Pixel); } catch { }
            }
            try { Font probe = new Font("IBM Plex Mono", px, FontStyle.Bold, GraphicsUnit.Pixel); if (probe.Name.IndexOf("IBM Plex Mono", StringComparison.OrdinalIgnoreCase) >= 0) return probe; probe.Dispose(); } catch { }
            return new Font("Consolas", px, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        private static int Clamp(int value, int min, int max) => value < min ? min : (value > max ? max : value);
        public void Dispose() { if (_disposed) return; _disposed = true; _pixelFont?.Dispose(); _pixelFont = null; }
    }
}

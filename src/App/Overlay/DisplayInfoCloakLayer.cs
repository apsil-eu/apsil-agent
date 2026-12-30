using System;
using System.Drawing;
using System.Drawing.Text;
using System.Globalization;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Overlay
{
    /// <summary>
    /// DisplayInfo Cloak - Diag V1 layer inside LayeredOverlayHost (opt-in, Enabled = false by default).
    /// Covers VirtualOcrBounds (+ configurable margin) with a Dark Cockpit avionics panel for the player's
    /// eyes while LayeredOverlayHost preserves ScreenCaptureMode.HideWindow so OCR reads r_DisplayInfo cleanly.
    /// Zero ClientId / ShardId / WorldPos ever displayed on the Cloak.
    /// </summary>
    public sealed class DisplayInfoCloakLayer : IOverlayLayerProvider
    {
        private const float BaseTitlePx = 12.5f;
        private const float BaseBodyPx = 13.0f;
        private const float BaseSmallPx = 11.5f;

        private readonly Font _externalFont;
        private DisplayInfoCloakConfig _config;
        private Font _titleFont, _bodyFont, _smallFont;
        private int _fontScaleKey;
        private bool _isDirty = true, _disposed;
        private Rectangle _lastBoundsLocal = Rectangle.Empty;

        public DisplayInfoCloakLayer(DisplayInfoCloakConfig initialConfig = null, Font externalFont = null)
        {
            _externalFont = externalFont;
            _config = initialConfig != null ? initialConfig.Clone() : new DisplayInfoCloakConfig();
            _config.NormalizeAndClamp();
        }

        public string LayerId => OverlayZoneRegistry.ZoneDisplayInfoCloak;
        public int ZOrder => 15;
        public bool IsVisible => !_disposed && _config != null && _config.Enabled;
        public bool IsDirty => _isDirty;
        public Rectangle LastBoundsLocal => _lastBoundsLocal;
        public DisplayInfoCloakConfig CurrentConfig => _config.Clone();

        public void ApplyConfig(DisplayInfoCloakConfig cfg)
        {
            _config = cfg != null ? cfg.Clone() : new DisplayInfoCloakConfig();
            _config.NormalizeAndClamp();
            _isDirty = true;
        }

        public void MarkDirty() => _isDirty = true;

        public bool HitTestDrag(Point pt, out string blockId)
        {
            // Cloak tracks VirtualOcrBounds directly (adjusted via OcrBracketsLayer).
            blockId = null;
            return false;
        }

        public static bool IsMenuOrLoadingFrame(UnifiedTelemetryFrame frame)
        {
            if (frame == null || frame.Game == null) return false;
            if (frame.Game.MenuOpen == true) return true;
            string st = (frame.Game.State ?? string.Empty).Trim().ToUpperInvariant();
            if (st.Length == 0) return false;
            return st.Contains("MENU") || st.Contains("LOADING") || st.Contains("FRONTEND") || st.Contains("DISCONNECTED");
        }

        public static bool ShouldRenderForContext(OverlayRenderContext ctx, DisplayInfoCloakConfig fallbackCfg = null)
        {
            if (ctx == null) return false;
            DisplayInfoCloakConfig effCfg = ctx.CloakConfig ?? fallbackCfg;
            if (effCfg == null || !effCfg.Enabled) return false;
            if (effCfg.HideInMenu && IsMenuOrLoadingFrame(ctx.Frame)) return false;
            return true;
        }

        public void Render(Graphics g, OverlayRenderContext ctx)
        {
            if (_disposed || g == null || ctx == null) return;
            DisplayInfoCloakConfig effCfg = ctx.CloakConfig ?? _config;
            if (effCfg == null || !effCfg.Enabled || (effCfg.HideInMenu && IsMenuOrLoadingFrame(ctx.Frame)))
            {
                _lastBoundsLocal = Rectangle.Empty;
                _isDirty = false;
                return;
            }

            Rectangle screenRect = ObsMaskExporter.ResolveEffectiveCloakBounds(ctx.VirtualOcrBounds, ctx.CaptureRegion, effCfg.MarginPx);
            Rectangle localRect = ctx.ToLocal(screenRect);
            Rectangle hostBounds = new Rectangle(0, 0, Math.Max(1, ctx.FrameSize.Width), Math.Max(1, ctx.FrameSize.Height));
            localRect = Rectangle.Intersect(localRect, hostBounds);
            if (localRect.Width < 32 || localRect.Height < 24)
            {
                _lastBoundsLocal = Rectangle.Empty;
                _isDirty = false;
                return;
            }

            g.PageUnit = GraphicsUnit.Pixel;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.TextContrast = 0;

            float eff = ctx.EffectiveScale > 0.1f ? ctx.EffectiveScale : 1.0f;
            EnsureFonts(eff);

            bool cb = ctx.ColorblindMode;
            string lang = UiStrings.NormalizeLang(ctx.Language);
            PipelineSnapshot snap = ctx.Snapshot ?? new PipelineSnapshot();
            LivePerfDiagSnapshot diag = snap.PerfDiag;
            bool hasDiag = diag != null && diag.Available;

            // Compact coverage (default): keep top-right strip tight (3-5 lines) instead of blanking all 28 lines
            if (!effCfg.IsFullCoverage)
            {
                localRect = ComputeCompactCardBounds(localRect, ctx, effCfg, diag, hasDiag);
            }

            DiagSeverity topSev = ResolveOverallSeverity(diag);
            Color borderCol = topSev == DiagSeverity.Critical
                ? ApsilPalette.ErrColor(cb)
                : (topSev == DiagSeverity.Warn ? ApsilPalette.WarnColor(cb) : ApsilPalette.BorderStrong);

            int alpha = Math.Max(191, Math.Min(255, (int)Math.Round(effCfg.Opacity * 255.0)));
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(alpha, 0x09, 0x0C, 0x10)))
            using (Pen bd = new Pen(borderCol, topSev == DiagSeverity.Critical ? 1.5f : 1.0f))
            {
                g.FillRectangle(bg, localRect);
                g.DrawRectangle(bd, localRect.X, localRect.Y, localRect.Width - 1, localRect.Height - 1);
            }

            int padX = Math.Max(8, ctx.Sc(10));
            int padY = Math.Max(5, ctx.Sc(6));
            int curY = localRect.Y + padY;
            int contentW = Math.Max(20, localRect.Width - padX * 2);
            int maxY = localRect.Bottom - padY;

            using (StringFormat fmt = CreateReadableFormat())
            {
                // Header row (REC/IDLE + OCR/gRPC status + Mode pill — ZERO ClientId / Shard / Pos)
                int hdrH = Math.Max(18, ctx.Sc(20));
                string recTxt = snap.IsRunning
                    ? ("REC " + FormatDuration(snap.ActiveElapsedSec))
                    : UiStrings.Get(lang, "ovl_idle");
                string ocrTxt = snap.IsRunning
                    ? string.Format(CultureInfo.InvariantCulture, " \u00B7 OCR {0:0}%", snap.OcrQualityPct)
                    : string.Empty;
                string toastPart = !string.IsNullOrEmpty(ctx.ToastMessage) ? (" \u00B7 " + ctx.ToastMessage) : string.Empty;
                string modeTag = effCfg.IsDiagMode ? "DIAG" : "COMPACT";

                Color dotCol = snap.IsRunning ? ApsilPalette.ErrColor(cb) : ApsilPalette.OkColor(cb);
                int dotSz = Math.Max(6, ctx.Sc(7));
                using (SolidBrush dotBr = new SolidBrush(dotCol))
                    g.FillEllipse(dotBr, localRect.X + padX, curY + (hdrH - dotSz) / 2, dotSz, dotSz);
                DrawLine(g, "APSIL \u00B7 " + recTxt + ocrTxt + toastPart, _titleFont, ApsilPalette.TextPrimary,
                    new RectangleF(localRect.X + padX + dotSz + ctx.Sc(7), curY, Math.Max(40, contentW - dotSz - ctx.Sc(76)), hdrH), fmt);
                DrawPill(g, modeTag, _smallFont, ApsilPalette.TextMuted, localRect.Right - padX, curY + 1, hdrH - 2, fmt);
                curY += hdrH + ctx.Sc(4);

                using (Pen div = new Pen(ApsilPalette.Border, 1f))
                    g.DrawLine(div, localRect.X + padX, curY, localRect.Right - padX, curY);
                curY += ctx.Sc(5);

                if (!hasDiag)
                {
                    int rowH = Math.Max(18, ctx.Sc(20));
                    DrawLine(g, UiStrings.Get(lang, "cloak_diag_unavailable"), _bodyFont, ApsilPalette.TextSecondary,
                        new RectangleF(localRect.X + padX, curY, contentW, rowH), fmt);
                    curY += rowH + ctx.Sc(2);
                    if (curY + rowH <= maxY)
                    {
                        DrawLine(g, UiStrings.Get(lang, "cloak_diag_enable_hint"), _smallFont, ApsilPalette.TextMuted,
                            new RectangleF(localRect.X + padX, curY, contentW, rowH), fmt);
                    }
                }
                else if (!effCfg.IsDiagMode)
                {
                    RenderCompactBody(g, ctx, diag, localRect.X + padX, curY, contentW, maxY, cb, fmt);
                }
                else
                {
                    RenderDiagBody(g, ctx, effCfg, diag, localRect.X + padX, curY, contentW, maxY, cb, lang, fmt);
                }
            }

            _lastBoundsLocal = localRect;
            _isDirty = false;
        }

        private static Rectangle ComputeCompactCardBounds(
            Rectangle fullLocal, OverlayRenderContext ctx, DisplayInfoCloakConfig cfg,
            LivePerfDiagSnapshot diag, bool hasDiag)
        {
            int padY = Math.Max(5, ctx.Sc(6));
            int hdrH = Math.Max(18, ctx.Sc(20));
            int rowH = Math.Max(18, ctx.Sc(20));
            int gap = Math.Max(3, ctx.Sc(4));
            int desiredH = padY * 2 + hdrH + ctx.Sc(9);

            if (!hasDiag)
            {
                desiredH += rowH;
            }
            else if (!cfg.IsDiagMode)
            {
                desiredH += rowH;
                if (!string.IsNullOrEmpty(BuildPrimaryAlertText(diag))) desiredH += rowH + gap;
            }
            else
            {
                int rows = 3; // Frame/Bottleneck, VRAM+SRV, NET
                if (!string.IsNullOrEmpty(BuildPrimaryAlertText(diag))) rows++;
                desiredH += rows * (rowH + gap);
                if (cfg.ShowAnomalyLog)
                {
                    int logLines = (diag != null && diag.RecentAnomalies != null && diag.RecentAnomalies.Count > 0)
                        ? Math.Min(3, diag.RecentAnomalies.Count)
                        : 1;
                    desiredH += ctx.Sc(6) + logLines * (Math.Max(15, ctx.Sc(17)) + 1);
                }
            }

            int maxPrefW = cfg.IsDiagMode ? ctx.Sc(490) : ctx.Sc(430);
            int w = Math.Max(Math.Min(fullLocal.Width, ctx.Sc(320)), Math.Min(fullLocal.Width, maxPrefW));
            int h = Math.Max(ctx.Sc(46), Math.Min(fullLocal.Height, desiredH));
            int x = fullLocal.Right - w;
            return new Rectangle(x, fullLocal.Y, w, h);
        }

        private static StringFormat CreateReadableFormat()
        {
            StringFormat fmt = new StringFormat(StringFormatFlags.NoWrap);
            fmt.LineAlignment = StringAlignment.Center;
            fmt.Alignment = StringAlignment.Near;
            fmt.Trimming = StringTrimming.EllipsisCharacter;
            return fmt;
        }

        private void RenderCompactBody(
            Graphics g, OverlayRenderContext ctx, LivePerfDiagSnapshot d,
            int x, int y, int w, int maxY, bool cb, StringFormat fmt)
        {
            int rowH = Math.Max(18, ctx.Sc(20));
            string summary = string.Format(CultureInfo.InvariantCulture,
                "FPS {0:0}  \u00B7  SRV {1:0}  \u00B7  PING {2:0}ms  \u00B7  VRAM {3:0}%",
                d.Fps, d.ServerFps, d.PingMs, d.VramPct);
            DrawLine(g, summary, _bodyFont, ApsilPalette.TextPrimary, new RectangleF(x, y, w, rowH), fmt);
            y += rowH + ctx.Sc(4);

            // Dark Cockpit: only show alert strip when an anomaly is active
            string alert = BuildPrimaryAlertText(d);
            if (!string.IsNullOrEmpty(alert) && y + rowH <= maxY)
            {
                Color col = (d.Pre30kAlert || d.VramSeverity == DiagSeverity.Critical || d.ServerSeverity == DiagSeverity.Critical)
                    ? ApsilPalette.ErrColor(cb)
                    : ApsilPalette.WarnColor(cb);
                DrawAlertBanner(g, alert, _titleFont, col, new Rectangle(x, y, w, rowH), fmt);
            }
        }

        private void RenderDiagBody(
            Graphics g, OverlayRenderContext ctx, DisplayInfoCloakConfig cfg, LivePerfDiagSnapshot d,
            int x, int y, int w, int maxY, bool cb, string lang, StringFormat fmt)
        {
            int rowH = Math.Max(18, ctx.Sc(20));
            int gap = Math.Max(3, ctx.Sc(4));

            // 1. Priority Alert Banner (Pre-30k / VRAM FULL / SRV LAG)
            string alert = BuildPrimaryAlertText(d);
            if (!string.IsNullOrEmpty(alert) && y + rowH <= maxY)
            {
                Color col = (d.Pre30kAlert || d.VramSeverity == DiagSeverity.Critical || d.ServerSeverity == DiagSeverity.Critical)
                    ? ApsilPalette.ErrColor(cb)
                    : ApsilPalette.WarnColor(cb);
                DrawAlertBanner(g, "\u26A0 " + alert, _titleFont, col, new Rectangle(x, y, w, rowH), fmt);
                y += rowH + gap;
            }

            // 2. Frame & Bottleneck
            if (y + rowH <= maxY)
            {
                string gpuPart = d.HasGpuMs ? string.Format(CultureInfo.InvariantCulture, " G {0:0.0}", d.GpuMs) : string.Empty;
                string frameLine = string.Format(CultureInfo.InvariantCulture,
                    "FPS {0:0} ({1:0.0}ms) \u00B7 M {2:0.0} R {3:0.0}{4}",
                    d.Fps, d.FrameTimeMs, d.MainThreadMs, d.RenderThreadMs, gpuPart);
                DrawLine(g, frameLine, _bodyFont, ApsilPalette.TextPrimary, new RectangleF(x, y, Math.Max(40, w - ctx.Sc(88)), rowH), fmt);
                if (!string.IsNullOrEmpty(d.BottleneckTag))
                {
                    Color bCol = d.Bottleneck == PerfBottleneckKind.GpuBound ? ApsilPalette.InfoColor(cb) : ApsilPalette.AccentBrightColor(cb);
                    DrawPill(g, d.BottleneckTag, _smallFont, bCol, x + w, y + 1, rowH - 2, fmt);
                }
                y += rowH + gap;
            }

            // 3. VRAM + Server health
            if (y + rowH <= maxY)
            {
                Color vramCol = SeverityColor(d.VramSeverity, cb, ApsilPalette.TextSecondary);
                string vramTag = d.VramSeverity == DiagSeverity.Critical ? " VRAM FULL" : string.Empty;
                string vramTxt = d.HasVram && d.VramBudgetMb > 0
                    ? string.Format(CultureInfo.InvariantCulture, "VRAM {0:0.1}/{1:0.1}G ({2:0}%){3}", d.VramUsedMb / 1024.0, d.VramBudgetMb / 1024.0, d.VramPct, vramTag)
                    : "VRAM -";
                int halfW = w / 2;
                DrawLine(g, vramTxt, _bodyFont, vramCol, new RectangleF(x, y, halfW - 4, rowH), fmt);

                Color srvCol = d.HasServer ? SeverityColor(d.ServerSeverity, cb, ApsilPalette.OkColor(cb)) : ApsilPalette.TextMuted;
                string srvTag = d.ServerSeverity == DiagSeverity.Critical ? " SRV LAG" : string.Empty;
                string hitchPart = d.ServerHitchDelta > 0 ? (" H+" + d.ServerHitchDelta.ToString(CultureInfo.InvariantCulture)) : string.Empty;
                string srvTxt = d.HasServer
                    ? string.Format(CultureInfo.InvariantCulture, "SRV {0:0.0}{1}{2}", d.ServerFps, srvTag, hitchPart)
                    : "SRV -";
                DrawLine(g, srvTxt, _bodyFont, srvCol, new RectangleF(x + halfW, y, w - halfW, rowH), fmt);
                y += rowH + gap;
            }

            // 4. Network & Pre-30k
            if (y + rowH <= maxY)
            {
                Color netCol = SeverityColor(d.NetSeverity, cb, ApsilPalette.TextSecondary);
                double kbpsIn = d.BitsPerSecondIn / 1000.0;
                string netTxt = d.HasNetwork
                    ? string.Format(CultureInfo.InvariantCulture, "NET {0:0}ms \u00B7 loss {1:0.0}% \u00B7 in {2:0}kb/s", d.PingMs, d.PacketLossPct, kbpsIn)
                    : "NET -";
                if (d.Pre30kAlert && !string.IsNullOrEmpty(d.NetAlertTag)) netTxt = d.NetAlertTag + "  (" + netTxt + ")";
                DrawLine(g, netTxt, _bodyFont, netCol, new RectangleF(x, y, w, rowH), fmt);
                y += rowH + gap;
            }

            // 5. Mini-log of last 3-4 timestamped anomalies
            if (cfg.ShowAnomalyLog && y + rowH <= maxY)
            {
                using (Pen div = new Pen(ApsilPalette.Border, 1f))
                    g.DrawLine(div, x, y, x + w, y);
                y += ctx.Sc(4);

                int logH = Math.Max(15, ctx.Sc(17));
                if (d.RecentAnomalies == null || d.RecentAnomalies.Count == 0)
                {
                    DrawLine(g, UiStrings.Get(lang, "cloak_no_anomalies"), _smallFont, ApsilPalette.TextMuted, new RectangleF(x, y, w, logH), fmt);
                }
                else
                {
                    int maxRows = Math.Min(4, d.RecentAnomalies.Count);
                    for (int i = 0; i < maxRows && (y + logH) <= maxY; i++)
                    {
                        PerfDiagAnomaly a = d.RecentAnomalies[i];
                        Color c = SeverityColor(a.Severity, cb, ApsilPalette.TextSecondary);
                        string ln = string.Format(CultureInfo.InvariantCulture, "{0} [{1}] {2}", a.TimeLocal, a.Category, a.Message);
                        DrawLine(g, ln, _smallFont, c, new RectangleF(x, y, w, logH), fmt);
                        y += logH + 1;
                    }
                }
            }
        }

        public static string BuildPrimaryAlertText(LivePerfDiagSnapshot d)
        {
            if (d == null || !d.Available) return string.Empty;
            if (d.Pre30kAlert) return string.IsNullOrEmpty(d.NetAlertTag) ? "30K ? \u00B7 BwIn 0" : d.NetAlertTag;
            if (d.VramSeverity == DiagSeverity.Critical) return string.Format(CultureInfo.InvariantCulture, "VRAM FULL ({0:0}%)", d.VramPct);
            if (d.ServerSeverity == DiagSeverity.Critical) return string.Format(CultureInfo.InvariantCulture, "SRV LAG ({0:0.0} FPS)", d.ServerFps);
            if (d.VramSeverity == DiagSeverity.Warn) return string.Format(CultureInfo.InvariantCulture, "VRAM {0:0}%", d.VramPct);
            if (d.ServerSeverity == DiagSeverity.Warn) return string.Format(CultureInfo.InvariantCulture, "SRV {0:0.0} FPS", d.ServerFps);
            return string.Empty;
        }

        private static DiagSeverity ResolveOverallSeverity(LivePerfDiagSnapshot d)
        {
            if (d == null || !d.Available) return DiagSeverity.Nominal;
            DiagSeverity max = d.NetSeverity;
            if (d.VramSeverity > max) max = d.VramSeverity;
            if (d.ServerSeverity > max) max = d.ServerSeverity;
            return max;
        }

        private static Color SeverityColor(DiagSeverity sev, bool cb, Color nominal)
        {
            if (sev == DiagSeverity.Critical) return ApsilPalette.ErrColor(cb);
            if (sev == DiagSeverity.Warn) return ApsilPalette.WarnColor(cb);
            return nominal;
        }

        private static void DrawLine(Graphics g, string text, Font font, Color color, RectangleF rect, StringFormat fmt)
        {
            using (SolidBrush br = new SolidBrush(color))
                g.DrawString(text ?? string.Empty, font, br, rect, fmt);
        }

        private static void DrawAlertBanner(Graphics g, string text, Font font, Color col, Rectangle rc, StringFormat fmt)
        {
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(60, col.R, col.G, col.B)))
            using (Pen bd = new Pen(col, 1f))
            using (SolidBrush fg = new SolidBrush(col))
            {
                g.FillRectangle(bg, rc);
                g.DrawRectangle(bd, rc.X, rc.Y, rc.Width - 1, rc.Height - 1);
                g.DrawString(text, font, fg, new RectangleF(rc.X + 6, rc.Y, Math.Max(10, rc.Width - 10), rc.Height), fmt);
            }
        }

        private static void DrawPill(Graphics g, string text, Font font, Color col, int rightX, int y, int h, StringFormat fmt)
        {
            SizeF sz = g.MeasureString(text, font, int.MaxValue, fmt);
            int pw = (int)Math.Ceiling(sz.Width) + 10;
            Rectangle rc = new Rectangle(rightX - pw, y, pw, h);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(40, col.R, col.G, col.B)))
            using (Pen bd = new Pen(col, 1f))
            using (SolidBrush fg = new SolidBrush(col))
            {
                g.FillRectangle(bg, rc);
                g.DrawRectangle(bd, rc.X, rc.Y, rc.Width - 1, rc.Height - 1);
                g.DrawString(text, font, fg, new RectangleF(rc.X + 5, rc.Y, pw - 8, h), fmt);
            }
        }

        private static string FormatDuration(double sec)
        {
            int s = Math.Max(0, (int)Math.Floor(sec));
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", s / 60, s % 60);
        }

        private void EnsureFonts(float effectiveScale)
        {
            float eff = effectiveScale > 0.1f ? effectiveScale : 1.0f;
            int key = (int)Math.Round(eff * 100f);
            if (_titleFont != null && _fontScaleKey == key) return;
            _titleFont?.Dispose(); _bodyFont?.Dispose(); _smallFont?.Dispose();
            _titleFont = StatusPillLayer.CreatePixelMonoFontForScale(_externalFont, BaseTitlePx, eff);
            _bodyFont = StatusPillLayer.CreatePixelMonoFontForScale(_externalFont, BaseBodyPx, eff);
            _smallFont = StatusPillLayer.CreatePixelMonoFontForScale(_externalFont, BaseSmallPx, eff);
            _fontScaleKey = key;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _titleFont?.Dispose(); _titleFont = null;
            _bodyFont?.Dispose(); _bodyFont = null;
            _smallFont?.Dispose(); _smallFont = null;
        }
    }
}

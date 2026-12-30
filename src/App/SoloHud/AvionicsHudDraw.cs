using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    /// <summary>
    /// Shared 4K-native vector avionics renderer for Solo HUD (Wing Compact / Minimal V3).
    /// Zero CIG assets. 45-degree chamfered panels, Dark Cockpit annunciators, dissociated
    /// background/text alpha with crisp 1px drop shadows, and cached-font 20 Hz rendering.
    /// </summary>
    public static partial class AvionicsHudDraw
    {
        public static Size GetScaledSize(SoloHudLens lens, SoloHudConfig cfg, float eff)
        {
            float s = Math.Max(0.5f, eff);
            SoloHudPresetMode preset = cfg != null ? cfg.PresetMode : SoloHudPresetMode.Auto;
            bool showBank = cfg == null || cfg.ShowRacingBank;
            Size b;
            if (preset == SoloHudPresetMode.Minimal)
                b = (lens == SoloHudLens.Racing) ? (showBank ? new Size(428, 38) : new Size(348, 38)) : new Size(340, 38);
            else if (lens == SoloHudLens.Dogfight) b = new Size(368, 122);
            else if (lens == SoloHudLens.Racing) b = showBank ? new Size(448, 126) : new Size(366, 126);
            else if (lens == SoloHudLens.NavQuantum) b = new Size(360, 118);
            else b = new Size(348, 86);
            return new Size(Math.Max(120, (int)Math.Round(b.Width * s)), Math.Max(28, (int)Math.Round(b.Height * s)));
        }

        public static StringFormat CreateHudStringFormat()
        {
            StringFormat fmt = new StringFormat(StringFormatFlags.NoWrap);
            fmt.LineAlignment = StringAlignment.Center;
            fmt.Alignment = StringAlignment.Near;
            fmt.Trimming = StringTrimming.EllipsisCharacter;
            return fmt;
        }

        public static void RenderCard(
            Graphics g, Rectangle card, SoloHudLens lens, SoloHudConfig cfg,
            UnifiedTelemetryFrame frame, double gPeak, bool terrainAlert,
            bool cb, string lang, float eff, bool unlocked, bool previewBadge)
        {
            RenderCard(g, card, lens, cfg, frame, gPeak, terrainAlert, cb, lang, eff, unlocked, previewBadge, null);
        }

        public static void RenderCard(
            Graphics g, Rectangle card, SoloHudLens lens, SoloHudConfig cfg,
            UnifiedTelemetryFrame frame, double gPeak, bool terrainAlert,
            bool cb, string lang, float eff, bool unlocked, bool previewBadge,
            SoloHudLiveState liveState)
        {
            float s = Math.Max(0.5f, eff);
            using (Font fHero = StatusPillLayer.CreatePixelMonoFontForScale(null, 16.5f, s))
            using (Font fMono = StatusPillLayer.CreatePixelMonoFontForScale(null, 12.0f, s))
            using (Font fSmall = StatusPillLayer.CreatePixelMonoFontForScale(null, 10.5f, s))
            using (StringFormat fmt = CreateHudStringFormat())
            {
                RenderCardCached(g, card, lens, cfg, frame, gPeak, terrainAlert, cb, lang, eff, unlocked, previewBadge, liveState, fHero, fMono, fSmall, fmt);
            }
        }

        public static void RenderCardCached(
            Graphics g, Rectangle card, SoloHudLens lens, SoloHudConfig cfg,
            UnifiedTelemetryFrame frame, double gPeak, bool terrainAlert,
            bool cb, string lang, float eff, bool unlocked, bool previewBadge,
            SoloHudLiveState liveState,
            Font fHero, Font fMono, Font fSmall, StringFormat fmt)
        {
            if (g == null || card.Width < 40 || card.Height < 20 || fHero == null || fMono == null || fSmall == null || fmt == null) return;
            float s = Math.Max(0.5f, eff);
            double bgOp = cfg != null ? Math.Max(SoloHudConfig.MinOpacity, Math.Min(SoloHudConfig.MaxOpacity, cfg.Opacity)) : 0.85;
            double txtOp = cfg != null ? Math.Max(SoloHudConfig.MinTextOpacity, Math.Min(SoloHudConfig.MaxTextOpacity, cfg.TextOpacity)) : 0.96;
            bool isMinimal = cfg != null && cfg.PresetMode == SoloHudPresetMode.Minimal;

            g.PageUnit = GraphicsUnit.Pixel;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.TextContrast = 0;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int chamfer = Sc(isMinimal ? 6 : 10, s);
            Color borderColor = unlocked ? ApsilPalette.AccentBrightColor(cb) : WithAlpha(ApsilPalette.BorderStrong, Math.Max(0.45, bgOp));
            Color bgCol = Color.FromArgb(Clamp((int)Math.Round(220 * bgOp), 0, 255), ApsilPalette.BgCanvas.R, ApsilPalette.BgCanvas.G, ApsilPalette.BgCanvas.B);

            using (GraphicsPath path = ChamferRect(card, chamfer))
            using (SolidBrush bg = new SolidBrush(bgCol))
            using (Pen pen = new Pen(borderColor, Math.Max(1.0f, (unlocked ? 1.5f : 1.0f) * s)))
            {
                g.FillPath(bg, path);
                g.DrawPath(pen, path);

                if (isMinimal)
                {
                    RenderMinimal(g, card, lens, cfg, frame, liveState, fMono, fSmall, cb, txtOp, bgOp, s, fmt);
                }
                else if (lens == SoloHudLens.FpsEva)
                {
                    RenderFpsStripV3(g, card, frame, cfg, liveState, fHero, fMono, fSmall, cb, lang, bgOp, txtOp, s, fmt, previewBadge);
                }
                else
                {
                    DrawHeader(g, card, lens, frame, previewBadge, lang, fSmall, cb, bgOp, txtOp, s, fmt);
                    int hdrH = Sc(20, s);
                    Rectangle body = new Rectangle(card.X + Sc(10, s), card.Y + hdrH + Sc(3, s), Math.Max(10, card.Width - Sc(20, s)), Math.Max(10, card.Height - hdrH - Sc(6, s)));
                    if (lens == SoloHudLens.Dogfight) RenderDogfight(g, body, frame, cfg, liveState, gPeak, fHero, fMono, fSmall, cb, bgOp, txtOp, s, fmt);
                    else if (lens == SoloHudLens.Racing) RenderRacing(g, body, frame, cfg, liveState, gPeak, fHero, fMono, fSmall, cb, lang, bgOp, txtOp, s, fmt);
                    else RenderNavApproach(g, body, frame, cfg, liveState, terrainAlert, fMono, fSmall, cb, bgOp, txtOp, s, fmt);
                }

                if (unlocked)
                {
                    int gsz = Sc(10, s);
                    using (Pen gp = new Pen(ApsilPalette.AccentBrightColor(cb), Math.Max(1.2f, 1.4f * s)))
                    {
                        g.DrawLine(gp, card.Right - gsz, card.Bottom - Sc(2, s), card.Right - Sc(2, s), card.Bottom - gsz);
                        g.DrawLine(gp, card.Right - Sc(6, s), card.Bottom - Sc(2, s), card.Right - Sc(2, s), card.Bottom - Sc(6, s));
                    }
                }
            }
        }

        private static void DrawHeader(Graphics g, Rectangle card, SoloHudLens lens, UnifiedTelemetryFrame f, bool preview, string lang, Font fSmall, bool cb, double bgOp, double txtOp, float s, StringFormat fmt)
        {
            string title = lens == SoloHudLens.Dogfight ? SoloHudContextResolver.ResolveModeBadge(f)
                : (lens == SoloHudLens.Racing ? (lang == "fr" ? "COURSE" : "RACING")
                : (lens == SoloHudLens.NavQuantum ? "NAV \u00B7 AGL" : "FPS \u00B7 EVA"));
            using (SolidBrush acc = new SolidBrush(WithAlpha(ApsilPalette.AccentBrightColor(cb), txtOp)))
                g.FillRectangle(acc, card.X + Sc(10, s), card.Y + Sc(6, s), Math.Max(2, Sc(3, s)), Sc(9, s));
            DrawText(g, title, fSmall, WithAlpha(ApsilPalette.TextPrimary, txtOp), card.X + Sc(17, s), card.Y + Sc(3, s), Math.Max(Sc(40, s), card.Width - Sc(preview ? 88 : 26, s)), Sc(15, s), fmt, false);
            if (preview)
                DrawPill(g, new Rectangle(card.Right - Sc(68, s), card.Y + Sc(3, s), Sc(58, s), Sc(14, s)), "PREVIEW", fSmall, ApsilPalette.WarnColor(cb), bgOp, txtOp, s, fmt, true);
            using (Pen sep = new Pen(WithAlpha(ApsilPalette.Border, Math.Max(0.4, bgOp)), Math.Max(1f, s * 0.7f)))
                g.DrawLine(sep, card.X + Sc(8, s), card.Y + Sc(20, s), card.Right - Sc(8, s), card.Y + Sc(20, s));
        }

        private static void RenderMinimal(Graphics g, Rectangle card, SoloHudLens lens, SoloHudConfig cfg, UnifiedTelemetryFrame f, SoloHudLiveState live, Font fMono, Font fSmall, bool cb, double txtOp, double bgOp, float s, StringFormat fmt)
        {
            if (lens == SoloHudLens.Racing)
            {
                RenderMinimalRacing(g, card, cfg, f, live, fMono, fSmall, cb, txtOp, bgOp, s, fmt);
                return;
            }
            VehicleSection v = f?.Vehicle ?? new VehicleSection();
            MovementSection m = f?.Movement ?? new MovementSection();
            CombatSection c = f?.Combat ?? new CombatSection();
            double spd = m.OcrSpeedMps ?? m.GrpcSpeedMps ?? 0.0;
            string line;
            if (lens == SoloHudLens.NavQuantum)
            {
                string aglPart = f?.Location?.AglM.HasValue == true ? string.Format(CultureInfo.InvariantCulture, "AGL {0:0}m", f.Location.AglM.Value) : "AGL --";
                string qtPart = string.IsNullOrWhiteSpace(v.QtState) ? "QT STBY" : v.QtState.Trim().ToUpperInvariant();
                line = string.Format(CultureInfo.InvariantCulture, "{0} \u00B7 {1}", aglPart, qtPart);
            }
            else if (lens == SoloHudLens.FpsEva)
            {
                double hp = NormalizeFrac(f?.Actor?.Health) ?? 1.0;
                double o2 = NormalizeFrac(f?.Actor?.Oxygen) ?? 1.0;
                string env = f?.Actor?.Breathable == true ? "ATMO" : "VAC";
                line = string.Format(CultureInfo.InvariantCulture, "HP {0:0}% \u00B7 O\u2082 {1:0}% \u00B7 {2}", hp * 100, o2 * 100, env);
            }
            else
            {
                double hull = NormalizeFrac(v.Health) ?? 1.0;
                double shld = NormalizeFrac(v.ShieldLevel) ?? 1.0;
                line = string.Format(CultureInfo.InvariantCulture, "S{0:0}% \u00B7 H{1:0}% \u00B7 {2:0} m/s", shld * 100, hull * 100, spd);
            }
            DrawText(g, line, fMono, WithAlpha(ApsilPalette.TextPrimary, txtOp), card.X + Sc(10, s), card.Y + Sc(4, s), card.Width - Sc(84, s), card.Height - Sc(8, s), fmt, false);
            bool anyAlert = IsAnnActive(c.AnnMisl) || IsAnnActive(c.AnnHit) || IsAnnActive(c.AnnShld);
            if (anyAlert)
                DrawPill(g, new Rectangle(card.Right - Sc(66, s), card.Y + Sc(9, s), Sc(54, s), Sc(20, s)), IsAnnActive(c.AnnMisl) ? "MISL" : (IsAnnActive(c.AnnHit) ? "HIT" : "SHLD"), fSmall, ApsilPalette.ErrColor(cb), bgOp, txtOp, s, fmt, true);
        }

        private static void RenderDogfight(Graphics g, Rectangle b, UnifiedTelemetryFrame f, SoloHudConfig cfg, SoloHudLiveState live, double gPeak, Font fHero, Font fMono, Font fSmall, bool cb, double bgOp, double txtOp, float s, StringFormat fmt)
        {
            VehicleSection v = f?.Vehicle ?? new VehicleSection();
            MovementSection m = f?.Movement ?? new MovementSection();
            CombatSection c = f?.Combat ?? new CombatSection();
            bool showGTol = (cfg == null || cfg.ShowGTolGauge) && live?.GTol != null;
            int gTolH = showGTol ? Sc(19, s) : 0;
            Rectangle mainB = showGTol ? new Rectangle(b.X, b.Y, b.Width, Math.Max(40, b.Height - gTolH - Sc(5, s))) : b;

            int outerR = Math.Min(Sc(32, s), (mainB.Height - Sc(6, s)) / 2);
            int innerR = Math.Max(Sc(15, s), outerR - Sc(8, s));
            int cx = mainB.X + outerR + Sc(4, s);
            int cy = mainB.Y + mainB.Height / 2;

            int faceLayout = DrawShieldRing(g, cx, cy, outerR, v, cb, bgOp, s);
            double hull = NormalizeFrac(v.Health) ?? 1.0;
            DrawSingleRing(g, cx, cy, innerR, hull, LevelColor(hull, cb), bgOp, Math.Max(2.2f, 3.2f * s));
            DrawText(g, Pct(hull), fSmall, WithAlpha(LevelColor(hull, cb), txtOp), cx - innerR, cy - Sc(8, s), innerR * 2, Sc(16, s), fmt, true);

            // Legend (no duplicate HULL % beside the ring) + Boost bar
            int lx = cx + outerR + Sc(10, s);
            double shldAvg = NormalizeFrac(v.ShieldLevel) ?? ComputeAvgFaces(v);
            string shldLbl = faceLayout == 4 ? "SHLD 4Q" : (faceLayout == 2 ? "SHLD 2F" : "SHLD " + Pct(shldAvg));
            DrawText(g, shldLbl, fSmall, WithAlpha(ApsilPalette.ShieldColor(cb), txtOp), lx, mainB.Y + Sc(5, s), Sc(72, s), Sc(15, s), fmt, false);

            double boost = NormalizeFrac(m.BoostReserves) ?? 0.0;
            Color bCol = boost < 0.25 ? ApsilPalette.ErrColor(cb) : (m.BoostEngaged == true ? ApsilPalette.AccentBrightColor(cb) : ApsilPalette.InfoColor(cb));
            DrawText(g, "BST " + Pct(boost), fSmall, WithAlpha(bCol, txtOp), lx, mainB.Y + Sc(25, s), Sc(72, s), Sc(14, s), fmt, false);
            DrawHBar(g, new Rectangle(lx, mainB.Y + Sc(42, s), Sc(68, s), Math.Max(5, Sc(8, s))), boost, bCol, bgOp);

            // Speed + G / PK
            int rx = lx + Sc(78, s);
            int rw = Math.Max(60, mainB.Right - rx);
            double gCur = m.GCurrent ?? 0.0;
            double spd = m.OcrSpeedMps ?? m.GrpcSpeedMps ?? 0.0;
            Color gCol = Math.Abs(gCur) >= 8.0 ? ApsilPalette.ErrColor(cb) : (Math.Abs(gCur) >= 5.0 ? ApsilPalette.WarnColor(cb) : ApsilPalette.TextPrimary);
            DrawText(g, string.Format(CultureInfo.InvariantCulture, "{0:0.0}G", gCur), fHero, WithAlpha(gCol, txtOp), rx, mainB.Y + Sc(1, s), Sc(74, s), Sc(22, s), fmt, false);
            DrawText(g, string.Format(CultureInfo.InvariantCulture, "PK {0:0.0}G", gPeak), fSmall, WithAlpha(ApsilPalette.TextSecondary, txtOp), rx, mainB.Y + Sc(24, s), Sc(74, s), Sc(14, s), fmt, false);
            DrawText(g, string.Format(CultureInfo.InvariantCulture, "{0:0} m/s", spd), fMono, WithAlpha(ApsilPalette.TextPrimary, txtOp), rx + Sc(76, s), mainB.Y + Sc(5, s), Math.Max(24, rw - Sc(76, s)), Sc(18, s), fmt, false);
            string cm = string.Format(CultureInfo.InvariantCulture, "DEC {0}  NOI {1}",
                c.DecoyCount.HasValue ? c.DecoyCount.Value.ToString(CultureInfo.InvariantCulture) : "--",
                c.NoiseCount.HasValue ? c.NoiseCount.Value.ToString(CultureInfo.InvariantCulture) : "--");
            DrawText(g, cm, fSmall, WithAlpha(ApsilPalette.TextSecondary, txtOp), rx + Sc(76, s), mainB.Y + Sc(24, s), Math.Max(24, rw - Sc(76, s)), Sc(14, s), fmt, false);

            // 4 wider Dark Cockpit annunciator pills (WPN removed)
            int py = mainB.Bottom - Sc(21, s);
            int gap = Sc(5, s);
            int pw = Math.Max(Sc(34, s), (rw - gap * 3) / 4);
            DrawAnn(g, new Rectangle(rx, py, pw, Sc(19, s)), "MISL", c.AnnMisl, fSmall, cb, bgOp, txtOp, s, fmt);
            DrawAnn(g, new Rectangle(rx + (pw + gap), py, pw, Sc(19, s)), "HIT", c.AnnHit, fSmall, cb, bgOp, txtOp, s, fmt);
            DrawAnn(g, new Rectangle(rx + (pw + gap) * 2, py, pw, Sc(19, s)), "PROX", c.AnnProx, fSmall, cb, bgOp, txtOp, s, fmt);
            DrawAnn(g, new Rectangle(rx + (pw + gap) * 3, py, pw, Sc(19, s)), "SHLD", c.AnnShld, fSmall, cb, bgOp, txtOp, s, fmt);

            if (showGTol)
                DrawGTolStrip(g, new Rectangle(b.X, b.Bottom - gTolH, b.Width, gTolH), live.GTol, cb, bgOp, txtOp, s, fSmall, fmt);
        }

        private static void RenderNavApproach(Graphics g, Rectangle b, UnifiedTelemetryFrame f, SoloHudConfig cfg, SoloHudLiveState live, bool terrainAlert, Font fMono, Font fSmall, bool cb, double bgOp, double txtOp, float s, StringFormat fmt)
        {
            VehicleSection v = f?.Vehicle ?? new VehicleSection();
            MovementSection m = f?.Movement ?? new MovementSection();
            LocationSection l = f?.Location ?? new LocationSection();

            int rx = b.X + Sc(2, s), rw = Sc(20, s), rh = Math.Max(36, b.Height - Sc(8, s));
            Rectangle tape = new Rectangle(rx, b.Y + Sc(4, s), rw, rh);
            using (SolidBrush tbg = new SolidBrush(WithAlpha(ApsilPalette.Surface2, bgOp))) g.FillRectangle(tbg, tape);
            using (Pen tbd = new Pen(WithAlpha(ApsilPalette.BorderStrong, bgOp), 1f)) g.DrawRectangle(tbd, tape);

            bool hasAgl = l.AglM.HasValue;
            double agl = hasAgl ? l.AglM.Value : 1500.0;
            double aglFrac = Math.Max(0.0, Math.Min(1.0, agl / 1500.0));
            int groundY = tape.Bottom - (int)Math.Round(tape.Height * aglFrac);
            Color aglCol = !hasAgl ? ApsilPalette.TextMuted : (terrainAlert ? ApsilPalette.ErrColor(cb) : (agl < 150 ? ApsilPalette.WarnColor(cb) : ApsilPalette.OkColor(cb)));
            if (hasAgl)
                using (Pen gl = new Pen(WithAlpha(aglCol, txtOp), Math.Max(2f, 2.2f * s))) g.DrawLine(gl, tape.Left, groundY, tape.Right, groundY);
            double vsi = m.VerticalSpeedMps ?? 0.0;
            int vsiY = Clamp(tape.Top + tape.Height / 2 - (int)Math.Round(vsi * (tape.Height / 80.0)), tape.Top + 4, tape.Bottom - 4);
            using (SolidBrush vb = new SolidBrush(WithAlpha(vsi < -15.0 ? ApsilPalette.WarnColor(cb) : ApsilPalette.InfoColor(cb), txtOp)))
                g.FillPolygon(vb, new Point[] { new Point(tape.Right + Sc(2, s), vsiY), new Point(tape.Right + Sc(8, s), vsiY - Sc(4, s)), new Point(tape.Right + Sc(8, s), vsiY + Sc(4, s)) });

            int tx = tape.Right + Sc(14, s);
            int tw = Math.Max(60, b.Right - tx);
            string rawQt = string.IsNullOrWhiteSpace(v.QtState) ? string.Empty : v.QtState.Trim().ToUpperInvariant();
            bool qtStandby = string.IsNullOrEmpty(rawQt) || rawQt.Contains("STANDBY") || rawQt.Contains("IDLE") || rawQt.Contains("OFF");
            string qtHeader = qtStandby
                ? (!string.IsNullOrWhiteSpace(v.QtDestination) ? ("DEST " + v.QtDestination.Trim()) : "QT STANDBY")
                : rawQt;
            DrawText(g, qtHeader, fMono, WithAlpha(qtStandby ? ApsilPalette.TextSecondary : ApsilPalette.InfoColor(cb), txtOp), tx, b.Y + Sc(2, s), tw - Sc(terrainAlert ? 82 : 4, s), Sc(17, s), fmt, false);
            if (terrainAlert)
                DrawPill(g, new Rectangle(b.Right - Sc(76, s), b.Y + Sc(2, s), Sc(74, s), Sc(17, s)), "\u25B2 TERRAIN", fSmall, ApsilPalette.ErrColor(cb), bgOp, txtOp, s, fmt, true);

            int curY = b.Y + Sc(23, s);
            if (!qtStandby)
            {
                DrawHBar(g, new Rectangle(tx, curY, tw, Sc(6, s)), ParsePctFrac(v.QtState), ApsilPalette.InfoColor(cb), bgOp);
                curY += Sc(10, s);
            }

            string aglTxt = hasAgl ? string.Format(CultureInfo.InvariantCulture, "AGL\u25BE {0:0}m", l.AglM.Value) : "AGL\u25BE --";
            string vsiTxt = string.Format(CultureInfo.InvariantCulture, "VSI {0}{1:0.0}m/s", vsi >= 0 ? "+" : "", vsi);
            DrawText(g, aglTxt, fMono, WithAlpha(aglCol, txtOp), tx, curY, Sc(122, s), Sc(18, s), fmt, false);
            DrawText(g, vsiTxt, fMono, WithAlpha(ApsilPalette.TextSecondary, txtOp), tx + Sc(128, s), curY, Math.Max(40, tw - Sc(128, s)), Sc(18, s), fmt, false);
            curY += Sc(22, s);

            if ((cfg == null || cfg.ShowGTolGauge) && live?.GTol != null && live.GTol.ShouldShowInNav)
                DrawGTolStrip(g, new Rectangle(tx, curY, tw, Sc(17, s)), live.GTol, cb, bgOp, txtOp, s, fSmall, fmt);

            int py = b.Bottom - Sc(22, s);
            bool gear = string.Equals(m.Gear, "DOWN", StringComparison.OrdinalIgnoreCase);
            bool vtol = string.Equals(m.Vtol, "ON", StringComparison.OrdinalIgnoreCase);
            bool cpld = m.IfcsCoupled ?? true;
            DrawPill(g, new Rectangle(tx, py, Sc(64, s), Sc(19, s)), gear ? "GEAR DN" : "GEAR UP", fSmall, gear ? ApsilPalette.WarnColor(cb) : ApsilPalette.TextMuted, bgOp, txtOp, s, fmt, gear);
            DrawPill(g, new Rectangle(tx + Sc(70, s), py, Sc(52, s), Sc(19, s)), "VTOL", fSmall, vtol ? ApsilPalette.OkColor(cb) : ApsilPalette.TextMuted, bgOp, txtOp, s, fmt, vtol);
            DrawPill(g, new Rectangle(tx + Sc(128, s), py, Sc(54, s), Sc(19, s)), cpld ? "CPLD" : "DECPL", fSmall, cpld ? ApsilPalette.InfoColor(cb) : ApsilPalette.WarnColor(cb), bgOp, txtOp, s, fmt, !cpld);
        }

        private static int DrawShieldRing(Graphics g, int cx, int cy, int r, VehicleSection v, bool cb, double op, float s)
        {
            float penW = Math.Max(2.5f, 3.6f * s);
            int count = (v.ShieldFaces != null && v.ShieldFaces.Count > 0) ? v.ShieldFaces.Count : 1;
            if (count >= 4)
            {
                const float gap = 14f, sweep = 90f - gap;
                float[] starts = { -90f - sweep / 2f, 0f - sweep / 2f, 90f - sweep / 2f, 180f - sweep / 2f };
                for (int i = 0; i < 4; i++)
                    DrawArcSegment(g, cx, cy, r, starts[i], sweep, NormalizeFrac(v.ShieldFaces[i]) ?? 1.0, cb, op, penW);
                return 4;
            }
            if (count == 2)
            {
                const float gap = 14f, sweep = 180f - gap;
                DrawArcSegment(g, cx, cy, r, -180f + gap / 2f, sweep, NormalizeFrac(v.ShieldFaces[0]) ?? 1.0, cb, op, penW);
                DrawArcSegment(g, cx, cy, r, 0f + gap / 2f, sweep, NormalizeFrac(v.ShieldFaces[1]) ?? 1.0, cb, op, penW);
                return 2;
            }
            double bubble = count == 1 && v.ShieldFaces != null && v.ShieldFaces.Count == 1
                ? (NormalizeFrac(v.ShieldFaces[0]) ?? (NormalizeFrac(v.ShieldLevel) ?? 1.0))
                : (NormalizeFrac(v.ShieldLevel) ?? 1.0);
            DrawSingleRing(g, cx, cy, r, bubble, ApsilPalette.ShieldColor(cb), op, penW);
            return 1;
        }

        private static void DrawArcSegment(Graphics g, int cx, int cy, int r, float startDeg, float sweepDeg, double frac, bool cb, double op, float penW)
        {
            Rectangle rect = new Rectangle(cx - r, cy - r, r * 2, r * 2);
            using (Pen bg = new Pen(WithAlpha(ApsilPalette.Surface2, Math.Max(0.4, op)), penW)) g.DrawArc(bg, rect, startDeg, sweepDeg);
            float fill = Math.Min(359.5f, (float)(sweepDeg * Math.Max(0.0, Math.Min(1.0, frac))));
            if (fill > 0.5f)
            {
                Color c = frac < 0.25 ? ApsilPalette.ErrColor(cb) : (frac < 0.55 ? ApsilPalette.WarnColor(cb) : ApsilPalette.ShieldColor(cb));
                using (Pen fg = new Pen(WithAlpha(c, Math.Max(0.6, op)), penW)) g.DrawArc(fg, rect, startDeg, fill);
            }
        }

        private static void DrawSingleRing(Graphics g, int cx, int cy, int r, double frac, Color col, double op, float penW)
        {
            Rectangle rect = new Rectangle(cx - r, cy - r, r * 2, r * 2);
            using (Pen bg = new Pen(WithAlpha(ApsilPalette.Surface2, Math.Max(0.4, op)), penW)) g.DrawArc(bg, rect, -90f, 359.5f);
            float fill = Math.Min(359.5f, (float)(359.5 * Math.Max(0.0, Math.Min(1.0, frac))));
            if (fill > 0.5f) using (Pen fg = new Pen(WithAlpha(col, Math.Max(0.6, op)), penW)) g.DrawArc(fg, rect, -90f, fill);
        }

        private static void DrawAnn(Graphics g, Rectangle r, string code, string state, Font f, bool cb, double bgOp, double txtOp, float s, StringFormat fmt)
        {
            bool active = IsAnnActive(state);
            string u = (state ?? string.Empty).ToUpperInvariant();
            Color col = !active ? ApsilPalette.TextMuted : (u.Contains("CRIT") || u.Contains("MAJ") || u.Contains("HIGH") ? ApsilPalette.ErrColor(cb) : ApsilPalette.WarnColor(cb));
            DrawPill(g, r, code, f, col, active ? bgOp : (bgOp * 0.30), active ? txtOp : (txtOp * 0.42), s, fmt, active);
        }

        private static void DrawPill(Graphics g, Rectangle r, string text, Font f, Color color, double bgOp, double txtOp, float s, StringFormat fmt, bool active)
        {
            using (GraphicsPath p = ChamferRect(r, Sc(3, s)))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(Clamp((int)Math.Round((active ? 76 : 24) * bgOp), 0, 255), color.R, color.G, color.B)))
            using (Pen pen = new Pen(WithAlpha(color, bgOp * (active ? 0.95 : 0.45)), 1f))
            { g.FillPath(bg, p); g.DrawPath(pen, p); }
            DrawText(g, text, f, WithAlpha(active ? ApsilPalette.TextPrimary : ApsilPalette.TextMuted, txtOp), r.X, r.Y, r.Width, r.Height, fmt, true);
        }

        private static void DrawHBar(Graphics g, Rectangle r, double frac, Color col, double op)
        {
            double f = Math.Max(0.0, Math.Min(1.0, frac));
            using (SolidBrush bg = new SolidBrush(WithAlpha(ApsilPalette.Surface2, Math.Max(0.45, op)))) g.FillRectangle(bg, r);
            int w = (int)Math.Round(r.Width * f);
            if (w > 0) using (SolidBrush fg = new SolidBrush(WithAlpha(col, Math.Max(0.65, op)))) g.FillRectangle(fg, r.X, r.Y, w, r.Height);
            using (Pen p = new Pen(WithAlpha(ApsilPalette.Border, Math.Max(0.45, op)), 1f)) g.DrawRectangle(p, r);
        }

        private static GraphicsPath ChamferRect(Rectangle r, int c)
        {
            int ch = Math.Max(0, Math.Min(c, Math.Min(r.Width, r.Height) / 3));
            GraphicsPath p = new GraphicsPath();
            p.AddPolygon(new Point[]
            {
                new Point(r.Left + ch, r.Top), new Point(r.Right - ch, r.Top),
                new Point(r.Right, r.Top + ch), new Point(r.Right, r.Bottom - ch),
                new Point(r.Right - ch, r.Bottom), new Point(r.Left + ch, r.Bottom),
                new Point(r.Left, r.Bottom - ch), new Point(r.Left, r.Top + ch)
            });
            return p;
        }

        private static void DrawText(Graphics g, string text, Font f, Color col, int x, int y, int w, int h, StringFormat fmt, bool center)
        {
            fmt.Alignment = center ? StringAlignment.Center : StringAlignment.Near;
            RectangleF rect = new RectangleF(x, y, Math.Max(1, w), Math.Max(1, h));
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(Clamp((int)Math.Round(col.A * 0.72), 0, 210), 0, 0, 0)))
                g.DrawString(text ?? string.Empty, f, sh, new RectangleF(rect.X + 1f, rect.Y + 1f, rect.Width, rect.Height), fmt);
            using (SolidBrush br = new SolidBrush(col))
                g.DrawString(text ?? string.Empty, f, br, rect, fmt);
        }

        private static double? ComputeDriftDeg(UnifiedTelemetryFrame f)
        {
            if (f?.Movement?.OcrVelocityMps == null) return null;
            double vx = f.Movement.OcrVelocityMps.X, vy = f.Movement.OcrVelocityMps.Y;
            if (Math.Sqrt(vx * vx + vy * vy) < 5.0) return null;
            double velDeg = Math.Atan2(vx, vy) * (180.0 / Math.PI);
            double? nose = (f.Look?.CamDir != null) ? (double?)f.Look.CamDir.Z : f.Movement.HeadingDeg;
            if (!nose.HasValue) return null;
            double diff = Math.Abs(velDeg - nose.Value) % 360.0;
            return diff > 180.0 ? 360.0 - diff : diff;
        }

        private static double ComputeAvgFaces(VehicleSection v)
        {
            if (v.ShieldFaces == null || v.ShieldFaces.Count == 0) return 1.0;
            double sum = 0.0; int n = 0;
            for (int i = 0; i < v.ShieldFaces.Count; i++) { double? d = NormalizeFrac(v.ShieldFaces[i]); if (d.HasValue) { sum += d.Value; n++; } }
            return n > 0 ? sum / n : 1.0;
        }

        private static bool IsAnnActive(string state)
        {
            string u = (state ?? string.Empty).Trim().ToUpperInvariant();
            return !string.IsNullOrEmpty(u) && u != "OFF" && u != "NONE" && u != "OK" && u != "0" && u != "FALSE";
        }

        private static double ParsePctFrac(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return 0.0;
            int idx = raw.IndexOf('%');
            if (idx > 0)
            {
                int start = idx - 1;
                while (start >= 0 && (char.IsDigit(raw[start]) || raw[start] == '.')) start--;
                if (double.TryParse(raw.Substring(start + 1, idx - start - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
                    return Math.Max(0.0, Math.Min(1.0, pct / 100.0));
            }
            string u = raw.ToUpperInvariant();
            if (u.Contains("READY") || u.Contains("ENGAG") || u.Contains("TRAVEL")) return 1.0;
            if (u.Contains("CALIBR")) return 0.5;
            if (u.Contains("SPOOL")) return 0.25;
            return 0.0;
        }

        private static double? NormalizeFrac(double? raw)
        {
            if (!raw.HasValue || double.IsNaN(raw.Value) || double.IsInfinity(raw.Value)) return null;
            double v = raw.Value > 1.001 ? raw.Value / 100.0 : raw.Value;
            return Math.Max(0.0, Math.Min(1.0, v));
        }

        private static Color LevelColor(double f, bool cb) => f < 0.25 ? ApsilPalette.ErrColor(cb) : (f < 0.55 ? ApsilPalette.WarnColor(cb) : ApsilPalette.OkColor(cb));
        private static Color WithAlpha(Color c, double op) => Color.FromArgb(Clamp((int)Math.Round(255 * op), 0, 255), c.R, c.G, c.B);
        private static string Pct(double f) => string.Format(CultureInfo.InvariantCulture, "{0:0}%", f * 100.0);
        private static int Sc(int px, float s) => px == 0 ? 0 : (px > 0 ? Math.Max(1, (int)Math.Round(px * s)) : Math.Min(-1, (int)Math.Round(px * s)));
        private static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
    }
}

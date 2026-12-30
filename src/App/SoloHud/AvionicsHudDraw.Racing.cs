using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    public static partial class AvionicsHudDraw
    {
        private static Color ResolveBankColor(double? bankDeg, bool cb)
        {
            if (!bankDeg.HasValue) return ApsilPalette.TextMuted;
            double abs = Math.Abs(bankDeg.Value);
            if (abs > 90.0) return ApsilPalette.ErrColor(cb);
            if (abs >= 60.0) return ApsilPalette.AccentBrightColor(cb);
            if (abs >= 15.0) return ApsilPalette.InfoColor(cb);
            return ApsilPalette.TextSecondary;
        }

        private static Color ResolveSpeedCue(double accelMps2, bool boostEngaged, bool cb, out string chevron)
        {
            if (boostEngaged)
            {
                chevron = "\u25B2";
                return ApsilPalette.AccentBrightColor(cb);
            }
            if (accelMps2 > 8.0)
            {
                chevron = "\u25B2";
                return ApsilPalette.OkColor(cb);
            }
            if (accelMps2 < -12.0)
            {
                chevron = "\u25BC";
                return ApsilPalette.ErrColor(cb);
            }
            chevron = string.Empty;
            return ApsilPalette.InfoColor(cb);
        }

        private static LiveRacingBankSnapshot BuildFallbackRacingBank(UnifiedTelemetryFrame f)
        {
            MovementSection m = f != null && f.Movement != null ? f.Movement : new MovementSection();
            double spd = m.GrpcSpeedMps ?? m.OcrSpeedMps ?? 0.0;
            bool grpcOnline = f == null || f.SourceStatus == null || f.SourceStatus.GrpcConnected;
            return new LiveRacingBankSnapshot
            {
                BankDeg = null,
                SpeedMps = spd,
                SessionVmaxMps = spd,
                SpeedBarMaxMps = Math.Max(SoloHudBankTracker.MinSpeedBarMaxMps, 1.05 * spd),
                SpeedAccelMps2 = 0.0,
                BoostEngaged = m.BoostEngaged == true,
                IfcsCoupled = grpcOnline ? m.IfcsCoupled : (bool?)null
            };
        }

        private static void RenderRacing(
            Graphics g, Rectangle b, UnifiedTelemetryFrame f, SoloHudConfig cfg, SoloHudLiveState live, double gPeak,
            Font fHero, Font fMono, Font fSmall, bool cb, string lang, double bgOp, double txtOp, float s, StringFormat fmt)
        {
            MovementSection m = f != null && f.Movement != null ? f.Movement : new MovementSection();
            LiveRacingBankSnapshot bk = (live != null && live.RacingBank != null) ? live.RacingBank : BuildFallbackRacingBank(f);
            LiveRacingSnapshot rc = live != null ? live.Racing : null;
            bool showBank = cfg == null || cfg.ShowRacingBank;
            bool showDelta = cfg == null || cfg.ShowRacingDelta;
            double speed = bk.SpeedMps > 0.0 ? bk.SpeedMps : (m.GrpcSpeedMps ?? m.OcrSpeedMps ?? 0.0);
            double gCur = m.GCurrent ?? 0.0;
            double boost = NormalizeFrac(m.BoostReserves) ?? 0.0;
            double? drift = ComputeDriftDeg(f);

            int curX = b.X;

            // Col 1: Lateral Bank Dial (74 px + separator)
            if (showBank)
            {
                int dialW = Sc(74, s);
                Rectangle dialRect = new Rectangle(curX, b.Y, dialW, b.Height);
                DrawRacingBankDial(g, dialRect, bk, cb, bgOp, txtOp, s, fSmall, fmt);
                int sepX = dialRect.Right + Sc(4, s);
                using (Pen sep = new Pen(WithAlpha(ApsilPalette.Border, Math.Max(0.45, bgOp)), Math.Max(1f, s * 0.7f)))
                {
                    g.DrawLine(sep, sepX, b.Y + Sc(4, s), sepX, b.Bottom - Sc(4, s));
                }
                curX = sepX + Sc(6, s);
            }

            // Col 2: Dynamic Hero Speed + Vmax Auto-Scaled Bar (98 px + separator)
            int spdW = Sc(98, s);
            Rectangle spdRect = new Rectangle(curX, b.Y, spdW, b.Height);
            DrawRacingSpeedColumn(g, spdRect, speed, bk, cb, bgOp, txtOp, s, fHero, fSmall, fmt);
            int spdSepX = spdRect.Right + Sc(5, s);
            using (Pen sep = new Pen(WithAlpha(ApsilPalette.Border, Math.Max(0.45, bgOp)), Math.Max(1f, s * 0.7f)))
            {
                g.DrawLine(sep, spdSepX, b.Y + Sc(4, s), spdSepX, b.Bottom - Sc(4, s));
            }
            curX = spdSepX + Sc(6, s);

            // Col 3: Right Racing Telemetry (4 clean rows)
            int rw = Math.Max(Sc(120, s), b.Right - curX);
            Rectangle rCol = new Rectangle(curX, b.Y, rw, b.Height);

            // Row 1: Δt / FORMATION (fHero) + L{n}·S{s} chrono
            if (showDelta && rc != null)
            {
                string heroTxt;
                Color heroCol;
                if (rc.IsFormationLap) { heroTxt = "FORMATION"; heroCol = ApsilPalette.InfoColor(cb); }
                else if (rc.CurrentLapInvalid) { heroTxt = "INV"; heroCol = ApsilPalette.ErrColor(cb); }
                else if (rc.LiveDeltaSec.HasValue)
                {
                    double dv = rc.LiveDeltaSec.Value;
                    heroTxt = string.Format(CultureInfo.InvariantCulture, "\u0394 {0:+0.00;-0.00;0.00}s", dv);
                    heroCol = dv <= 0.0 ? ApsilPalette.OkColor(cb) : ApsilPalette.ErrColor(cb);
                }
                else { heroTxt = FormatLapSec(rc.CurrentLapSec); heroCol = ApsilPalette.TextPrimary; }
                int heroW = Math.Min(Sc(124, s), rw - Sc(60, s));
                DrawText(g, heroTxt, fHero, WithAlpha(heroCol, txtOp), rCol.X, rCol.Y + Sc(1, s), heroW, Sc(23, s), fmt, false);
                string metaTxt = string.Format(CultureInfo.InvariantCulture, "L{0}\u00B7S{1} {2}", rc.LapNumber, rc.ActiveSector, FormatLapSec(rc.CurrentLapSec));
                DrawText(g, metaTxt, fMono, WithAlpha(ApsilPalette.TextSecondary, txtOp), rCol.X + heroW + Sc(4, s), rCol.Y + Sc(3, s), Math.Max(Sc(36, s), rCol.Right - (rCol.X + heroW + Sc(4, s))), Sc(19, s), fmt, false);
            }
            else
            {
                string raceLbl = lang == "fr" ? "COURSE" : "RACING";
                DrawText(g, raceLbl, fHero, WithAlpha(ApsilPalette.TextSecondary, txtOp), rCol.X, rCol.Y + Sc(1, s), Math.Min(Sc(124, s), rw), Sc(23, s), fmt, false);
            }

            // Row 2: G/PK + Best Lap + Drift pill
            int r2Y = rCol.Y + Sc(27, s);
            int drfW = Sc(66, s);
            DrawText(g, string.Format(CultureInfo.InvariantCulture, "{0:0.0}G PK {1:0.0}", gCur, gPeak), fSmall,
                WithAlpha(Math.Abs(gCur) >= 8.0 ? ApsilPalette.ErrColor(cb) : ApsilPalette.AccentBrightColor(cb), txtOp),
                rCol.X, r2Y, Sc(88, s), Sc(18, s), fmt, false);
            if (rc != null && showDelta)
            {
                string bestPart = rc.BestLapSec.HasValue ? ("BST " + FormatLapSec(rc.BestLapSec.Value)) : "BST --";
                int bstX = rCol.X + Sc(90, s);
                int bstW = Math.Max(Sc(30, s), rCol.Right - drfW - Sc(4, s) - bstX);
                DrawText(g, bestPart, fSmall, WithAlpha(ApsilPalette.TextSecondary, txtOp), bstX, r2Y, bstW, Sc(18, s), fmt, false);
            }
            string dTxt = drift.HasValue ? string.Format(CultureInfo.InvariantCulture, "DRF {0:0}\u00B0", drift.Value) : "DRF --";
            DrawPill(g, new Rectangle(rCol.Right - drfW, r2Y, drfW, Sc(18, s)), dTxt, fSmall,
                drift.HasValue && drift.Value > 25.0 ? ApsilPalette.WarnColor(cb) : ApsilPalette.InfoColor(cb),
                bgOp, txtOp, s, fmt, true);

            // Row 3: Bipolar G-TOL strip
            if ((cfg == null || cfg.ShowGTolGauge) && live != null && live.GTol != null)
            {
                DrawGTolStrip(g, new Rectangle(rCol.X, rCol.Y + Sc(50, s), rCol.Width, Sc(19, s)), live.GTol, cb, bgOp, txtOp, s, fSmall, fmt);
            }

            // Row 4: Boost % bar + permanent IFCS pill ([CPLD] / [DECPL] / [IFCS --])
            int r4Y = rCol.Bottom - Sc(20, s);
            int r4H = Sc(19, s);
            int ifcsW = Sc(56, s);
            int bstLblW = Sc(58, s);
            int bstBarX = rCol.X + bstLblW + Sc(2, s);
            int bstBarW = Math.Max(Sc(30, s), rCol.Right - ifcsW - Sc(8, s) - bstBarX);
            Color bstCol = boost < 0.25 ? ApsilPalette.ErrColor(cb) : (bk.BoostEngaged ? ApsilPalette.AccentBrightColor(cb) : ApsilPalette.AccentColor(cb));
            DrawText(g, "BST " + Pct(boost), fSmall, WithAlpha(boost < 0.25 ? ApsilPalette.ErrColor(cb) : ApsilPalette.TextSecondary, txtOp),
                rCol.X, r4Y, bstLblW, r4H, fmt, false);
            DrawHBar(g, new Rectangle(bstBarX, r4Y + Sc(5, s), bstBarW, Math.Max(5, Sc(9, s))), boost, bstCol, bgOp);
            DrawIfcsPill(g, new Rectangle(rCol.Right - ifcsW, r4Y, ifcsW, r4H), bk.IfcsCoupled, cb, bgOp, txtOp, s, fSmall, fmt);
        }

        private static void DrawRacingBankDial(
            Graphics g, Rectangle r, LiveRacingBankSnapshot bk, bool cb, double bgOp, double txtOp, float s, Font fSmall, StringFormat fmt)
        {
            int cx = r.X + r.Width / 2;
            int cy = r.Y + Sc(39, s);
            int rad = Math.Max(Sc(16, s), Math.Min(Sc(28, s), (r.Width / 2) - Sc(9, s)));
            Rectangle arcRect = new Rectangle(cx - rad, cy - rad, rad * 2, rad * 2);

            // Upper semicircle track (-180..0 in GDI+ coordinates)
            using (Pen trackPen = new Pen(WithAlpha(ApsilPalette.Surface2, Math.Max(0.50, bgOp)), Math.Max(2.5f, 3.2f * s)))
            {
                g.DrawArc(trackPen, arcRect, -180f, 180f);
            }

            // Fixed dashed horizon line
            using (Pen hPen = new Pen(WithAlpha(ApsilPalette.BorderStrong, Math.Max(0.55, bgOp)), Math.Max(1f, 1.1f * s)))
            {
                hPen.DashStyle = DashStyle.Dash;
                g.DrawLine(hPen, cx - rad + Sc(3, s), cy, cx + rad - Sc(3, s), cy);
            }

            // Graduations at ±30°, ±45°, ±60°, ±90°
            int[] tickDegs = { -90, -60, -45, -30, 30, 45, 60, 90 };
            using (Pen tPen = new Pen(WithAlpha(ApsilPalette.TextMuted, txtOp * 0.80), Math.Max(1f, 1.0f * s)))
            {
                for (int i = 0; i < tickDegs.Length; i++)
                {
                    int td = tickDegs[i];
                    double angRad = (-90.0 + td) * (Math.PI / 180.0);
                    float rIn = rad - (Math.Abs(td) == 45 || Math.Abs(td) == 90 ? Sc(5, s) : Sc(3, s));
                    float rOut = rad + Sc(2, s);
                    g.DrawLine(tPen,
                        cx + (float)(Math.Cos(angRad) * rIn), cy + (float)(Math.Sin(angRad) * rIn),
                        cx + (float)(Math.Cos(angRad) * rOut), cy + (float)(Math.Sin(angRad) * rOut));
                }
            }

            // Fixed 0° top reference triangle
            using (SolidBrush zeroBr = new SolidBrush(WithAlpha(ApsilPalette.TextPrimary, txtOp * 0.90)))
            {
                int th = Math.Max(3, Sc(4, s));
                g.FillPolygon(zeroBr, new Point[]
                {
                    new Point(cx, cy - rad - Sc(1, s)),
                    new Point(cx - th, cy - rad - Sc(1, s) - th),
                    new Point(cx + th, cy - rad - Sc(1, s) - th)
                });
            }

            Color bankCol = ResolveBankColor(bk.BankDeg, cb);
            // Dynamic arc fill from 0° to clamped ±90°
            if (bk.BankDeg.HasValue && Math.Abs(bk.BankDeg.Value) >= 1.0)
            {
                float sweep = (float)Math.Max(-90.0, Math.Min(90.0, bk.BankDeg.Value));
                using (Pen fillPen = new Pen(WithAlpha(bankCol, Math.Max(0.75, bgOp)), Math.Max(2.8f, 3.6f * s)))
                {
                    g.DrawArc(fillPen, arcRect, -90f, sweep);
                }
            }

            // 2 s sliding peak marker on arc
            if (bk.PeakSignedBankDeg.HasValue && Math.Abs(bk.PeakSignedBankDeg.Value) >= 5.0)
            {
                double pkClamped = Math.Max(-90.0, Math.Min(90.0, bk.PeakSignedBankDeg.Value));
                double pkRad = (-90.0 + pkClamped) * (Math.PI / 180.0);
                Color pkCol = ResolveBankColor(bk.PeakSignedBankDeg, cb);
                float px = cx + (float)(Math.Cos(pkRad) * rad);
                float py = cy + (float)(Math.Sin(pkRad) * rad);
                float pr = Math.Max(2.2f, 2.6f * s);
                using (SolidBrush pkBr = new SolidBrush(WithAlpha(pkCol, txtOp)))
                {
                    g.FillEllipse(pkBr, px - pr, py - pr, pr * 2f, pr * 2f);
                }
            }

            // Rotating wing silhouette with dorsal fin (shows upright vs inverted clearly)
            float wingAngle = bk.BankDeg.HasValue ? (float)bk.BankDeg.Value : 0f;
            DrawWingSilhouette(g, cx, cy, rad * 0.62f, wingAngle, WithAlpha(bk.BankDeg.HasValue ? bankCol : ApsilPalette.TextMuted, bk.BankDeg.HasValue ? txtOp : txtOp * 0.55), s);

            // Bottom numeric readout / INV pill / BNK --
            Rectangle lblRect = new Rectangle(r.X + Sc(2, s), r.Bottom - Sc(20, s), Math.Max(Sc(40, s), r.Width - Sc(4, s)), Sc(18, s));
            if (!bk.BankDeg.HasValue)
            {
                DrawText(g, "BNK --", fSmall, WithAlpha(ApsilPalette.TextMuted, txtOp * 0.85), lblRect.X, lblRect.Y, lblRect.Width, lblRect.Height, fmt, true);
            }
            else if (bk.IsInverted)
            {
                int invW = Math.Min(Sc(44, s), lblRect.Width);
                DrawPill(g, new Rectangle(cx - invW / 2, lblRect.Y, invW, lblRect.Height), "INV", fSmall, ApsilPalette.ErrColor(cb), bgOp, txtOp, s, fmt, true);
            }
            else
            {
                string txt = string.Format(CultureInfo.InvariantCulture, "{0:+0;-0;0}\u00B0", Math.Round(bk.BankDeg.Value));
                DrawText(g, txt, fSmall, WithAlpha(bankCol, txtOp), lblRect.X, lblRect.Y, lblRect.Width, lblRect.Height, fmt, true);
            }
        }

        private static void DrawWingSilhouette(Graphics g, float cx, float cy, float halfSpan, float angleDeg, Color col, float s)
        {
            GraphicsState st = g.Save();
            try
            {
                g.TranslateTransform(cx, cy);
                g.RotateTransform(angleDeg);
                float penW = Math.Max(1.8f, 2.2f * s);
                float finH = Math.Max(4.5f, halfSpan * 0.44f);
                float tipDip = Math.Max(2.0f, halfSpan * 0.18f);
                using (Pen wp = new Pen(col, penW))
                {
                    wp.StartCap = LineCap.Round;
                    wp.EndCap = LineCap.Round;
                    g.DrawLine(wp, -halfSpan, 0f, -halfSpan * 0.24f, 0f);
                    g.DrawLine(wp, halfSpan * 0.24f, 0f, halfSpan, 0f);
                    g.DrawLine(wp, -halfSpan, 0f, -halfSpan, tipDip);
                    g.DrawLine(wp, halfSpan, 0f, halfSpan, tipDip);
                    // Dorsal fin pointing toward ship-up (inverts cleanly past ±90°)
                    g.DrawLine(wp, 0f, -Math.Max(2f, penW * 0.8f), 0f, -finH);
                }
                float cr = Math.Max(2.2f, 2.6f * s);
                using (SolidBrush br = new SolidBrush(col))
                {
                    g.FillEllipse(br, -cr, -cr, cr * 2f, cr * 2f);
                }
            }
            finally
            {
                g.Restore(st);
            }
        }

        private static void DrawRacingSpeedColumn(
            Graphics g, Rectangle r, double speed, LiveRacingBankSnapshot bk,
            bool cb, double bgOp, double txtOp, float s, Font fHero, Font fSmall, StringFormat fmt)
        {
            Color spdCol = ResolveSpeedCue(bk.SpeedAccelMps2, bk.BoostEngaged, cb, out string chevron);
            int numY = r.Y + Sc(10, s);
            int numH = Sc(24, s);

            string numTxt = string.Format(CultureInfo.InvariantCulture, "{0:0}", Math.Max(0.0, speed));
            int numW = Sc(50, s);
            DrawText(g, numTxt, fHero, WithAlpha(ApsilPalette.TextPrimary, txtOp), r.X, numY, numW, numH, fmt, false);
            DrawText(g, "m/s", fSmall, WithAlpha(ApsilPalette.TextSecondary, txtOp), r.X + numW, numY + Sc(3, s), Sc(28, s), Sc(18, s), fmt, false);
            if (!string.IsNullOrEmpty(chevron))
            {
                DrawText(g, chevron, fSmall, WithAlpha(spdCol, txtOp), r.Right - Sc(18, s), numY + Sc(2, s), Sc(18, s), Sc(19, s), fmt, true);
            }

            // Dynamic auto-scaled speed bar with vertical Vmax tick
            double barMax = Math.Max(SoloHudBankTracker.MinSpeedBarMaxMps, bk.SpeedBarMaxMps);
            Rectangle barRect = new Rectangle(r.X, r.Y + Sc(41, s), r.Width, Math.Max(6, Sc(10, s)));
            DrawHBar(g, barRect, speed / barMax, spdCol, bgOp);

            if (bk.SessionVmaxMps > 20.0)
            {
                double vmxFrac = Math.Max(0.0, Math.Min(1.0, bk.SessionVmaxMps / barMax));
                int tx = barRect.Left + (int)Math.Round(barRect.Width * vmxFrac);
                using (Pen tp = new Pen(WithAlpha(ApsilPalette.TextPrimary, txtOp * 0.90), Math.Max(1.4f, 1.6f * s)))
                {
                    g.DrawLine(tp, tx, barRect.Top - Sc(2, s), tx, barRect.Bottom + Sc(2, s));
                }
            }

            string vmxTxt = bk.SessionVmaxMps > 1.0
                ? string.Format(CultureInfo.InvariantCulture, "VMX {0:0}", bk.SessionVmaxMps)
                : "VMX --";
            DrawText(g, vmxTxt, fSmall, WithAlpha(ApsilPalette.TextMuted, txtOp), r.X, r.Y + Sc(55, s), r.Width, Sc(16, s), fmt, false);

            // Subtle compact state caption below Vmax
            string cueTxt = bk.BoostEngaged ? "BOOST" : (bk.SpeedAccelMps2 > 8.0 ? "ACCEL" : (bk.SpeedAccelMps2 < -12.0 ? "BRAKE" : "CRUISE"));
            Color cueCol = (bk.BoostEngaged || bk.SpeedAccelMps2 > 8.0 || bk.SpeedAccelMps2 < -12.0) ? spdCol : ApsilPalette.TextMuted;
            DrawText(g, cueTxt, fSmall, WithAlpha(cueCol, txtOp * (cueCol == ApsilPalette.TextMuted ? 0.80 : 0.95)), r.X, r.Bottom - Sc(20, s), r.Width, Sc(18, s), fmt, false);
        }

        private static void DrawIfcsPill(Graphics g, Rectangle r, bool? ifcsCoupled, bool cb, double bgOp, double txtOp, float s, Font fSmall, StringFormat fmt)
        {
            if (ifcsCoupled == true)
            {
                DrawPill(g, r, "CPLD", fSmall, ApsilPalette.InfoColor(cb), bgOp, txtOp, s, fmt, true);
            }
            else if (ifcsCoupled == false)
            {
                DrawPill(g, r, "DECPL", fSmall, ApsilPalette.AccentBrightColor(cb), bgOp, txtOp, s, fmt, true);
            }
            else
            {
                DrawPill(g, r, "IFCS --", fSmall, ApsilPalette.TextMuted, bgOp * 0.45, txtOp * 0.65, s, fmt, false);
            }
        }

        private static void RenderMinimalRacing(
            Graphics g, Rectangle card, SoloHudConfig cfg, UnifiedTelemetryFrame f, SoloHudLiveState live,
            Font fMono, Font fSmall, bool cb, double txtOp, double bgOp, float s, StringFormat fmt)
        {
            MovementSection m = f != null && f.Movement != null ? f.Movement : new MovementSection();
            LiveRacingBankSnapshot bk = (live != null && live.RacingBank != null) ? live.RacingBank : BuildFallbackRacingBank(f);
            LiveRacingSnapshot rc = live != null ? live.Racing : null;
            bool showBank = cfg == null || cfg.ShowRacingBank;
            bool showDelta = cfg == null || cfg.ShowRacingDelta;

            double spd = bk.SpeedMps > 0.0 ? bk.SpeedMps : (m.GrpcSpeedMps ?? m.OcrSpeedMps ?? 0.0);
            double boost = NormalizeFrac(m.BoostReserves) ?? 0.0;
            int y = card.Y + Sc(4, s);
            int h = Math.Max(Sc(18, s), card.Height - Sc(8, s));
            int cy = card.Y + card.Height / 2;
            int x = card.X + Sc(10, s);
            int dotW = Sc(10, s);

            // 1. Bank wing icon + angle / INV / BNK -- (left, aligned with Option A+)
            if (showBank)
            {
                Color bCol = ResolveBankColor(bk.BankDeg, cb);
                float wingAngle = bk.BankDeg.HasValue ? (float)bk.BankDeg.Value : 0f;
                DrawWingSilhouette(g, x + Sc(12, s), cy + Sc(1, s), Sc(9, s), wingAngle,
                    WithAlpha(bk.BankDeg.HasValue ? bCol : ApsilPalette.TextMuted, bk.BankDeg.HasValue ? txtOp : txtOp * 0.55), s);
                int txtX = x + Sc(26, s);
                if (!bk.BankDeg.HasValue)
                {
                    DrawText(g, "BNK --", fSmall, WithAlpha(ApsilPalette.TextMuted, txtOp * 0.85), txtX, y, Sc(54, s), h, fmt, false);
                }
                else if (bk.IsInverted)
                {
                    DrawPill(g, new Rectangle(txtX, card.Y + Sc(9, s), Sc(44, s), Sc(20, s)), "INV", fSmall, ApsilPalette.ErrColor(cb), bgOp, txtOp, s, fmt, true);
                }
                else
                {
                    string bTxt = string.Format(CultureInfo.InvariantCulture, "{0:+0;-0;0}\u00B0", Math.Round(bk.BankDeg.Value));
                    DrawText(g, bTxt, fMono, WithAlpha(bCol, txtOp), txtX, y, Sc(52, s), h, fmt, false);
                }
                x += Sc(80, s);
                DrawText(g, "\u00B7", fSmall, WithAlpha(ApsilPalette.TextMuted, txtOp * 0.70), x, y, dotW, h, fmt, true);
                x += dotW;
            }

            // 2. Speed + acceleration chevron
            Color spdCol = ResolveSpeedCue(bk.SpeedAccelMps2, bk.BoostEngaged, cb, out string chevron);
            string spdTxt = string.Format(CultureInfo.InvariantCulture, "{0:0} m/s", Math.Max(0.0, spd));
            DrawText(g, spdTxt, fMono, WithAlpha(ApsilPalette.TextPrimary, txtOp), x, y, Sc(76, s), h, fmt, false);
            if (!string.IsNullOrEmpty(chevron))
            {
                DrawText(g, chevron, fSmall, WithAlpha(spdCol, txtOp), x + Sc(74, s), y, Sc(16, s), h, fmt, true);
            }
            x += Sc(92, s);
            DrawText(g, "\u00B7", fSmall, WithAlpha(ApsilPalette.TextMuted, txtOp * 0.70), x, y, dotW, h, fmt, true);
            x += dotW;

            // 3. Boost reserve %
            Color bstCol = boost < 0.25 ? ApsilPalette.ErrColor(cb) : (bk.BoostEngaged ? ApsilPalette.AccentBrightColor(cb) : ApsilPalette.InfoColor(cb));
            DrawText(g, "BST " + Pct(boost), fSmall, WithAlpha(bstCol, txtOp), x, y, Sc(64, s), h, fmt, false);
            x += Sc(64, s);
            DrawText(g, "\u00B7", fSmall, WithAlpha(ApsilPalette.TextMuted, txtOp * 0.70), x, y, dotW, h, fmt, true);
            x += dotW;

            // 4. Permanent IFCS pill
            int ifcsW = Sc(54, s);
            DrawIfcsPill(g, new Rectangle(x, card.Y + Sc(9, s), ifcsW, Sc(20, s)), bk.IfcsCoupled, cb, bgOp, txtOp, s, fSmall, fmt);
            x += ifcsW;
            DrawText(g, "\u00B7", fSmall, WithAlpha(ApsilPalette.TextMuted, txtOp * 0.70), x, y, dotW, h, fmt, true);
            x += dotW;

            // 5. Delta / FORM (right)
            string dPart;
            Color dCol;
            if (showDelta && rc != null)
            {
                if (rc.IsFormationLap) { dPart = "FORM"; dCol = ApsilPalette.InfoColor(cb); }
                else if (rc.CurrentLapInvalid) { dPart = "INV"; dCol = ApsilPalette.ErrColor(cb); }
                else if (rc.LiveDeltaSec.HasValue)
                {
                    dPart = string.Format(CultureInfo.InvariantCulture, "\u0394 {0:+0.00;-0.00;0.00}s", rc.LiveDeltaSec.Value);
                    dCol = rc.LiveDeltaSec.Value <= 0.0 ? ApsilPalette.OkColor(cb) : ApsilPalette.ErrColor(cb);
                }
                else { dPart = "L" + rc.LapNumber.ToString(CultureInfo.InvariantCulture); dCol = ApsilPalette.TextPrimary; }
            }
            else
            {
                dPart = "RACE";
                dCol = ApsilPalette.TextSecondary;
            }
            int dW = Math.Max(Sc(40, s), card.Right - Sc(10, s) - x);
            DrawText(g, dPart, fMono, WithAlpha(dCol, txtOp), x, y, dW, h, fmt, false);
        }
    }
}

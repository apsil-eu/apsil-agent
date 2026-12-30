using System;
using System.Drawing;
using System.Globalization;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    public sealed class SoloHudLiveState
    {
        public LiveGTolSnapshot GTol { get; set; }
        public LiveFpsEvaSnapshot FpsEva { get; set; }
        public LiveRacingSnapshot Racing { get; set; }
        public LiveRacingBankSnapshot RacingBank { get; set; }

        public static SoloHudLiveState BuildPreview(SoloHudLens lens, SoloHudConfig cfg)
        {
            return BuildPreview(lens, cfg, false, false, false, false);
        }

        public static SoloHudLiveState BuildPreview(SoloHudLens lens, SoloHudConfig cfg, bool previewEva, bool previewFormation, bool previewTerrain)
        {
            return BuildPreview(lens, cfg, previewEva, previewFormation, previewTerrain, false);
        }

        public static SoloHudLiveState BuildPreview(SoloHudLens lens, SoloHudConfig cfg, bool previewEva, bool previewFormation, bool previewTerrain, bool previewInverted)
        {
            SoloHudArmorProfile prof = cfg != null ? cfg.ArmorProfile : SoloHudArmorProfile.FlightSuit;
            SoloHudLiveState st = new SoloHudLiveState
            {
                GTol = new LiveGTolSnapshot
                {
                    RawG = lens == SoloHudLens.Racing ? 9.2 : 6.4,
                    SignedG = lens == SoloHudLens.Racing ? 9.2 : 6.4,
                    Stress = lens == SoloHudLens.Racing ? 0.64 : 0.48,
                    Severity = lens == SoloHudLens.Racing ? 0.64 : 0.48,
                    State = GTolVisionState.Tunnel,
                    ArmorProfile = prof,
                    ArmorMultiplier = SoloHudConfig.GetArmorGTolMultiplier(prof),
                    GSafeActive = false,
                    ShouldShowInNav = previewTerrain
                },
                FpsEva = new LiveFpsEvaSnapshot
                {
                    IsEva = previewEva,
                    IsOnFoot = !previewEva,
                    IsPuMode = true,
                    HealthFrac = 0.78,
                    OxygenFrac = previewEva ? 0.42 : 0.64,
                    Breathable = !previewEva,
                    ArmisticeZone = false,
                    GravityG = previewEva ? 0.0 : 1.0,
                    GroundSpeedMps = 5.2,
                    HasGroundSpeed = true,
                    EvaSpeedMps = previewEva ? 14.2 : 5.2,
                    HeartRateBpm = 128.0,
                    HeartRateSlopeBpmPerSec = 4.2,
                    StaminaFrac = 0.38,
                    EffortState = FpsEffortState.Sway,
                    SprintSecondsLeft = 9.8,
                    BdlLevel = 2,
                    BdlResurgeraHint = false,
                    LowThirstAlert = false,
                    LowHungerAlert = false,
                    CrimeStat = 0
                },
                Racing = new LiveRacingSnapshot
                {
                    IsFormationLap = previewFormation,
                    HasReference = !previewFormation,
                    LapNumber = previewFormation ? 0 : 3,
                    ValidCompletedLaps = previewFormation ? 0 : 2,
                    CurrentLapSec = 38.4,
                    LastLapSec = 62.41,
                    BestLapSec = previewFormation ? (double?)null : 61.85,
                    TheoreticalBestSec = previewFormation ? (double?)null : 61.12,
                    LiveDeltaSec = previewFormation ? (double?)null : -0.42,
                    ActiveSector = 2
                },
                RacingBank = new LiveRacingBankSnapshot
                {
                    BankDeg = previewInverted ? 124.0 : 48.0,
                    RawBankDeg = previewInverted ? 124.0 : 48.0,
                    PeakSignedBankDeg = previewInverted ? 124.0 : 64.0,
                    PeakAbsBankDeg = previewInverted ? 124.0 : 64.0,
                    IsInverted = previewInverted,
                    SpeedMps = 418.0,
                    SessionVmaxMps = 432.0,
                    SpeedBarMaxMps = Math.Max(SoloHudBankTracker.MinSpeedBarMaxMps, 1.05 * 432.0),
                    SpeedAccelMps2 = 18.5,
                    BoostEngaged = true,
                    IfcsCoupled = false
                }
            };
            return st;
        }
    }

    public static partial class AvionicsHudDraw
    {
        private static Color StaminaGoldColor(bool cb) => cb ? Color.FromArgb(0xE6, 0x9F, 0x00) : Color.FromArgb(0xFB, 0xBF, 0x24);

        private static void DrawGTolStrip(
            Graphics g, Rectangle r, LiveGTolSnapshot gt, bool cb, double bgOp, double txtOp, float s, Font fSmall, StringFormat fmt)
        {
            if (gt == null || r.Width < 60 || r.Height < 12) return;
            int gSafeW = gt.GSafeActive.HasValue ? Sc(64, s) : 0;
            int lblW = Sc(46, s);
            int stateW = Sc(58, s);
            int barX = r.X + lblW;
            int barW = Math.Max(Sc(40, s), r.Width - lblW - stateW - gSafeW - Sc(10, s));

            Color stressCol = ResolveGTolColor(gt, cb);
            string lbl = gt.State == GTolVisionState.Redout ? "G-RED" : "G-TOL";
            DrawText(g, lbl, fSmall, WithAlpha(gt.State == GTolVisionState.Nominal ? ApsilPalette.TextSecondary : stressCol, txtOp),
                r.X, r.Y, lblW, r.Height, fmt, false);

            // True bipolar center-zero G-TOL gauge (left magenta/red for -G, right amber/red for +G)
            Rectangle barRect = new Rectangle(barX, r.Y + Math.Max(2, (r.Height - Sc(8, s)) / 2), barW, Math.Max(5, Sc(8, s)));
            using (SolidBrush bg = new SolidBrush(WithAlpha(ApsilPalette.Surface2, Math.Max(0.45, bgOp)))) g.FillRectangle(bg, barRect);
            int midX = barRect.Left + barRect.Width / 2;
            double mag = Math.Max(0.0, Math.Min(1.0, Math.Max(Math.Abs(gt.Stress), gt.Severity * 0.85)));
            int halfW = (int)Math.Round((barRect.Width * 0.5) * mag);
            bool negativeG = gt.SignedG < -0.1 || gt.State == GTolVisionState.Redout;
            if (halfW > 0)
            {
                Color fillCol = negativeG ? (cb ? Color.FromArgb(0xCC, 0x79, 0xA7) : ApsilPalette.ErrColor(false)) : stressCol;
                Rectangle fillRect = negativeG
                    ? new Rectangle(midX - halfW, barRect.Y, halfW, barRect.Height)
                    : new Rectangle(midX, barRect.Y, halfW, barRect.Height);
                using (SolidBrush fg = new SolidBrush(WithAlpha(fillCol, Math.Max(0.7, bgOp)))) g.FillRectangle(fg, fillRect);
            }
            using (Pen midPen = new Pen(WithAlpha(ApsilPalette.TextSecondary, txtOp * 0.85), 1f))
                g.DrawLine(midPen, midX, barRect.Top, midX, barRect.Bottom);
            using (Pen bd = new Pen(WithAlpha(ApsilPalette.Border, Math.Max(0.45, bgOp)), 1f))
                g.DrawRectangle(bd, barRect);

            string stTxt = gt.State == GTolVisionState.Gloc ? "G-LOC"
                : (gt.State == GTolVisionState.Redout ? "REDOUT"
                : (gt.State == GTolVisionState.Tunnel ? "TUNNEL" : string.Format(CultureInfo.InvariantCulture, "{0:+0.0;-0.0;0.0}G", gt.SignedG)));
            DrawText(g, stTxt, fSmall, WithAlpha(gt.State == GTolVisionState.Nominal ? ApsilPalette.TextMuted : stressCol, txtOp),
                barRect.Right + Sc(5, s), r.Y, stateW, r.Height, fmt, false);

            if (gSafeW > 0)
            {
                bool gOn = gt.GSafeActive == true && !gt.GSafeDisabledByBoost;
                string gsTxt = gt.GSafeDisabledByBoost ? "GSF BST" : (gOn ? "G-SAFE" : "GSF OFF");
                Color gsCol = gOn ? ApsilPalette.OkColor(cb) : ApsilPalette.WarnColor(cb);
                DrawPill(g, new Rectangle(r.Right - gSafeW, r.Y, gSafeW, r.Height), gsTxt, fSmall, gsCol, bgOp, txtOp, s, fmt, !gOn);
            }
        }

        private static Color ResolveGTolColor(LiveGTolSnapshot gt, bool cb)
        {
            if (gt.State == GTolVisionState.Gloc || gt.State == GTolVisionState.Redout) return ApsilPalette.ErrColor(cb);
            if (gt.State == GTolVisionState.Tunnel || Math.Abs(gt.Stress) >= 0.35) return ApsilPalette.WarnColor(cb);
            return ApsilPalette.InfoColor(cb);
        }

        private static void RenderFpsStripV3(
            Graphics g, Rectangle card, UnifiedTelemetryFrame f, SoloHudConfig cfg, SoloHudLiveState live,
            Font fHero, Font fMono, Font fSmall, bool cb, string lang, double bgOp, double txtOp, float s, StringFormat fmt, bool previewBadge)
        {
            LiveFpsEvaSnapshot st = live?.FpsEva ?? BuildFallbackFpsSnapshot(f);
            bool showSpeed = cfg == null || cfg.ShowFpsGroundSpeed;
            int pad = Sc(10, s);
            int topOffset = previewBadge ? Sc(18, s) : Sc(5, s);
            if (previewBadge)
            {
                DrawText(g, "FPS \u00B7 EVA", fSmall, WithAlpha(ApsilPalette.TextSecondary, txtOp), card.X + pad, card.Y + Sc(2, s), Sc(80, s), Sc(14, s), fmt, false);
                DrawPill(g, new Rectangle(card.Right - Sc(68, s), card.Y + Sc(2, s), Sc(58, s), Sc(14, s)), "PREVIEW", fSmall, ApsilPalette.WarnColor(cb), bgOp, txtOp, s, fmt, true);
            }

            int row1Y = card.Y + topOffset;
            int row1H = Sc(22, s);
            int row2Y = row1Y + row1H + Sc(3, s);
            int row2H = Sc(18, s);
            int row3Y = card.Bottom - Sc(22, s);

            int cx = card.X + pad;
            Color hpCol = LevelColor(st.HealthFrac, cb);
            int hpTxtW = Sc(92, s);
            int o2TxtW = Sc(66, s);
            int hpBarX = cx + hpTxtW + Sc(2, s);
            int hpBarW = Math.Max(Sc(48, s), card.Right - pad - o2TxtW - Sc(8, s) - hpBarX);
            DrawText(g, "HP " + Pct(st.HealthFrac), fHero, WithAlpha(hpCol, txtOp), cx, row1Y, hpTxtW, row1H, fmt, false);
            DrawHBar(g, new Rectangle(hpBarX, row1Y + Sc(5, s), hpBarW, Sc(11, s)), st.HealthFrac, hpCol, bgOp);
            Color o2Col = (st.NoHelmetO2Alert || st.OxygenFrac < 0.25) ? ApsilPalette.ErrColor(cb) : ApsilPalette.InfoColor(cb);
            DrawText(g, "O\u2082 " + Pct(st.OxygenFrac), fMono, WithAlpha(o2Col, txtOp), card.Right - pad - o2TxtW, row1Y + Sc(2, s), o2TxtW, Sc(18, s), fmt, false);

            // Row 2: EVA O2 bar + EVA speed + G OR Ground Stamina bar + m/s
            if (st.IsEva)
            {
                DrawText(g, "O\u2082", fSmall, WithAlpha(o2Col, txtOp), cx, row2Y, Sc(22, s), row2H, fmt, false);
                DrawHBar(g, new Rectangle(cx + Sc(24, s), row2Y + Sc(4, s), Sc(108, s), Sc(9, s)), st.OxygenFrac, o2Col, bgOp);
                string evaSpdTxt = string.Format(CultureInfo.InvariantCulture, "EVA {0:0.0} m/s", st.EvaSpeedMps);
                DrawText(g, evaSpdTxt, fMono, WithAlpha(ApsilPalette.InfoColor(cb), txtOp), cx + Sc(140, s), row2Y, Sc(118, s), row2H, fmt, false);
                string gTxt = string.Format(CultureInfo.InvariantCulture, "{0:0.00}G", st.GravityG ?? 0.0);
                DrawText(g, gTxt, fMono, WithAlpha(ApsilPalette.TextSecondary, txtOp), card.Right - pad - Sc(58, s), row2Y, Sc(58, s), row2H, fmt, false);
            }
            else
            {
                Color stamCol = st.EffortState == FpsEffortState.Exhaust ? ApsilPalette.ErrColor(cb) : StaminaGoldColor(cb);
                DrawLightningBolt(g, cx, row2Y + Sc(2, s), Sc(10, s), Sc(14, s), WithAlpha(stamCol, txtOp));
                int spdW = showSpeed ? Sc(78, s) : 0;
                int sBarX = cx + Sc(15, s);
                int sBarW = Math.Max(Sc(60, s), card.Right - pad - spdW - Sc(8, s) - sBarX);
                DrawHBar(g, new Rectangle(sBarX, row2Y + Sc(4, s), sBarW, Sc(9, s)), st.StaminaFrac, stamCol, bgOp);
                if (showSpeed)
                {
                    string spdTxt = string.Format(CultureInfo.InvariantCulture, "{0:0.0} m/s", st.GroundSpeedMps);
                    Color spdCol = st.GroundSpeedMps >= 4.5 ? ApsilPalette.AccentBrightColor(cb) : ApsilPalette.TextPrimary;
                    DrawText(g, spdTxt, fMono, WithAlpha(spdCol, txtOp), card.Right - pad - spdW, row2Y, spdW, row2H, fmt, false);
                }
            }

            // Row 3: Priority alerts + Dark Cockpit ATMO/VAC + PU-only ARM/NO ARM
            int rx = card.Right - pad;
            if (st.IsPuMode)
            {
                int armW = Sc(58, s);
                bool arm = st.ArmisticeZone == true;
                rx -= armW;
                DrawPill(g, new Rectangle(rx, row3Y, armW, Sc(18, s)), arm ? "ARM" : "NO ARM", fSmall, arm ? ApsilPalette.OkColor(cb) : ApsilPalette.WarnColor(cb), bgOp, txtOp, s, fmt, !arm);
                rx -= Sc(5, s);
            }
            int atmoW = Sc(46, s);
            rx -= atmoW;
            // Dark Cockpit ATMO: dim muted when breathable, lit warn when VAC
            DrawPill(g, new Rectangle(rx, row3Y, atmoW, Sc(18, s)), st.Breathable ? "ATMO" : "VAC", fSmall,
                st.Breathable ? ApsilPalette.TextMuted : ApsilPalette.WarnColor(cb),
                st.Breathable ? (bgOp * 0.35) : bgOp,
                st.Breathable ? (txtOp * 0.45) : txtOp, s, fmt, !st.Breathable);

            int bx = card.X + pad;
            int maxX = rx - Sc(5, s);
            if (st.NoHelmetO2Alert)
                bx = TryDrawBadge(g, bx, row3Y, maxX, Sc(104, s), Sc(18, s), "NO HELMET / O\u2082", fSmall, ApsilPalette.ErrColor(cb), bgOp, txtOp, s, fmt, true);
            if (st.BleedAlert)
                bx = TryDrawBadge(g, bx, row3Y, maxX, Sc(50, s), Sc(18, s), "BLEED", fSmall, ApsilPalette.ErrColor(cb), bgOp, txtOp, s, fmt, true);
            if (!st.IsEva && st.EffortState != FpsEffortState.Ok)
            {
                string effTxt = st.EffortState == FpsEffortState.Exhaust
                    ? (st.SprintSecondsLeft.HasValue && st.SprintSecondsLeft.Value > 0.1 ? string.Format(CultureInfo.InvariantCulture, "EXH {0:0}s", st.SprintSecondsLeft.Value) : "EXHAUST")
                    : (st.SprintSecondsLeft.HasValue && st.SprintSecondsLeft.Value <= 15.0 ? string.Format(CultureInfo.InvariantCulture, "SWAY {0:0}s", st.SprintSecondsLeft.Value) : "SWAY");
                Color effCol = st.EffortState == FpsEffortState.Exhaust ? ApsilPalette.ErrColor(cb) : StaminaGoldColor(cb);
                bx = TryDrawBadge(g, bx, row3Y, maxX, Sc(72, s), Sc(18, s), effTxt, fSmall, effCol, bgOp, txtOp, s, fmt, true);
            }
            if (st.IsPuMode && st.BdlLevel > 0)
            {
                string bdlTxt = st.BdlLevel >= 3 ? "BDL 3 RESURG" : (st.BdlDroppingFast ? string.Format(CultureInfo.InvariantCulture, "BDL {0}\u2193", st.BdlLevel) : string.Format(CultureInfo.InvariantCulture, "BDL {0}", st.BdlLevel));
                Color bdlCol = st.BdlDroppingFast ? ApsilPalette.InfoColor(cb) : (st.BdlLevel >= 3 ? ApsilPalette.ErrColor(cb) : (st.BdlLevel == 2 ? ApsilPalette.WarnColor(cb) : StaminaGoldColor(cb)));
                bx = TryDrawBadge(g, bx, row3Y, maxX, st.BdlLevel >= 3 ? Sc(88, s) : Sc(50, s), Sc(18, s), bdlTxt, fSmall, bdlCol, bgOp, txtOp, s, fmt, true);
            }
            if (st.IsPuMode && st.LowThirstAlert)
                bx = TryDrawBadge(g, bx, row3Y, maxX, Sc(46, s), Sc(18, s), "H\u2082O!", fSmall, ApsilPalette.WarnColor(cb), bgOp, txtOp, s, fmt, true);
            if (st.IsPuMode && st.LowHungerAlert)
                bx = TryDrawBadge(g, bx, row3Y, maxX, Sc(50, s), Sc(18, s), "FOOD!", fSmall, ApsilPalette.WarnColor(cb), bgOp, txtOp, s, fmt, true);
            if (st.IsPuMode && st.CrimeStat > 0)
                bx = TryDrawBadge(g, bx, row3Y, maxX, Sc(42, s), Sc(18, s), "CS " + st.CrimeStat.ToString(CultureInfo.InvariantCulture), fSmall, ApsilPalette.ErrColor(cb), bgOp, txtOp, s, fmt, true);
        }

        private static int TryDrawBadge(
            Graphics g, int x, int y, int maxX, int w, int h, string text, Font f, Color col, double bgOp, double txtOp, float s, StringFormat fmt, bool active)
        {
            if (x + w > maxX) return x;
            DrawPill(g, new Rectangle(x, y, w, h), text, f, col, bgOp, txtOp, s, fmt, active);
            return x + w + Sc(4, s);
        }

        private static void DrawLightningBolt(Graphics g, int x, int y, int w, int h, Color col)
        {
            PointF[] pts =
            {
                new PointF(x + w * 0.62f, y),
                new PointF(x + w * 0.10f, y + h * 0.56f),
                new PointF(x + w * 0.48f, y + h * 0.56f),
                new PointF(x + w * 0.34f, y + h),
                new PointF(x + w * 0.90f, y + h * 0.42f),
                new PointF(x + w * 0.52f, y + h * 0.42f)
            };
            using (SolidBrush br = new SolidBrush(col)) g.FillPolygon(br, pts);
        }

        private static LiveFpsEvaSnapshot BuildFallbackFpsSnapshot(UnifiedTelemetryFrame f)
        {
            ActorSection a = f?.Actor ?? new ActorSection();
            LocationSection l = f?.Location ?? new LocationSection();
            string loco = (a.Locomotion ?? string.Empty).ToUpperInvariant();
            string gm = (f?.Game?.GameMode ?? string.Empty).ToUpperInvariant();
            bool isEva = loco.Contains("EVA") || loco.Contains("ZERO_G");
            bool isPu = string.IsNullOrEmpty(gm) || gm.Contains("PU") || gm.Contains("SC_DEFAULT");
            double hr = a.HeartRate ?? SoloHudFpsEvaTracker.BpmRest;
            return new LiveFpsEvaSnapshot
            {
                IsEva = isEva,
                IsOnFoot = !isEva,
                IsPuMode = isPu,
                HealthFrac = NormalizeFrac(a.HealthMax.HasValue && a.HealthMax.Value > 0 && a.Health.HasValue ? a.Health.Value / a.HealthMax.Value : a.Health) ?? 1.0,
                OxygenFrac = NormalizeFrac(a.Oxygen) ?? 1.0,
                Breathable = a.Breathable == true,
                ArmisticeZone = l.ArmisticeZone,
                GravityG = a.Gravity,
                GroundSpeedMps = f?.Movement?.OcrSpeedMps ?? 0.0,
                EvaSpeedMps = f?.Movement?.OcrSpeedMps ?? 0.0,
                HeartRateBpm = hr,
                StaminaFrac = Math.Max(0.0, Math.Min(1.0, (SoloHudFpsEvaTracker.BpmMax - hr) / (SoloHudFpsEvaTracker.BpmMax - SoloHudFpsEvaTracker.BpmRest))),
                EffortState = hr >= SoloHudFpsEvaTracker.BpmExhaust ? FpsEffortState.Exhaust : (hr >= SoloHudFpsEvaTracker.BpmSway ? FpsEffortState.Sway : FpsEffortState.Ok)
            };
        }

        private static string FormatLapSec(double sec)
        {
            if (sec < 0.0 || double.IsNaN(sec) || double.IsInfinity(sec)) return "--";
            int mins = (int)Math.Floor(sec / 60.0);
            double rem = sec - mins * 60.0;
            return mins > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00.0}", mins, rem)
                : string.Format(CultureInfo.InvariantCulture, "{0:0.0}s", rem);
        }
    }
}

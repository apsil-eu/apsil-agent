using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using Apsil.Agent.App.SoloHud;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.Tests
{
    /// <summary>
    /// Unit, geometry, D4-isolation, and headless GDI+ smoke tests for Lot 3 HUD Solo Racing (§21 Option A+).
    /// Verifies aviation bank sign, inverted flight, circular ±180° smoothing, gimbal pole guard,
    /// spherical-planet online 6x6 theta(SS-&gt;PF) fit + HeadingDeg warm-start, 500 ms stale CamDir fallback,
    /// 2 s peak tracking, dynamic Vmax/accel/IFCS cues, Minimal V3 dimensions, and SoloHudConfigView smoke.
    /// </summary>
    public static class V0723SoloHudRacingBankTests
    {
        private const double DegToRad = Math.PI / 180.0;
        private const double RadToDeg = 180.0 / Math.PI;

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V0723.BankTracker_FlatSignConventionInvertedAndGimbalGuard", TestFlatSignConventionInvertedAndGimbalGuard);
            ctx.Run("V0723.BankTracker_SphericalPlanetOnlineThetaFitAndHeadingWarmStart", TestSphericalPlanetOnlineThetaFitAndHeadingWarmStart);
            ctx.Run("V0723.BankTracker_StaleCamDirTimeoutUnitFallbackAnd2sPeak", TestStaleCamDirTimeoutUnitFallbackAnd2sPeak);
            ctx.Run("V0723.BankTracker_SpeedDynamicsVmaxAutoScaleIfcsAndD4Freeze", TestSpeedDynamicsVmaxAutoScaleIfcsAndD4Freeze);
            ctx.Run("V0723.SoloHudConfigRenderAndConfigViewSmoke", TestSoloHudConfigRenderAndConfigViewSmoke);
        }

        private static void TestFlatSignConventionInvertedAndGimbalGuard()
        {
            SoloHudBankTracker tr = new SoloHudBankTracker();

            LiveRacingBankSnapshot s0 = tr.Update(MakeFlatFrame(1, 0.0, 0.0, 0.0, 0.0), 0.0);
            AssertNear(0.0, s0.BankDeg, 0.1, "Level (0,0,0) -> 0 deg");
            AssertTrue(!s0.IsInverted && !s0.IsSphericalPlanet, "Flat level not inverted / not spherical");

            tr.Reset();
            LiveRacingBankSnapshot sRight = tr.Update(MakeFlatFrame(1, 0.0, 45.0, 0.0, 0.0), 0.0);
            AssertNear(45.0, sRight.BankDeg, 0.1, "Right wing down (0,+45,0) -> +45 deg");

            tr.Reset();
            LiveRacingBankSnapshot sLeft = tr.Update(MakeFlatFrame(1, 0.0, -45.0, 0.0, 0.0), 0.0);
            AssertNear(-45.0, sLeft.BankDeg, 0.1, "Left wing down (0,-45,0) -> -45 deg");

            tr.Reset();
            LiveRacingBankSnapshot sPitch = tr.Update(MakeFlatFrame(1, 30.0, 0.0, 0.0, 0.0), 0.0);
            AssertNear(0.0, sPitch.BankDeg, 0.1, "Pure pitch (30,0,0) -> 0 deg");

            // In CryEngine Ang3 M = Rz(z)*Ry(y)*Rx(x), combined pitch 25° + roll +45° yields atan2(sin45, cos45*cos25) = 47.81°
            tr.Reset();
            double expectedCombined = Math.Atan2(Math.Sin(45.0 * DegToRad), Math.Cos(45.0 * DegToRad) * Math.Cos(25.0 * DegToRad)) * RadToDeg;
            LiveRacingBankSnapshot sCombo = tr.Update(MakeFlatFrame(1, 25.0, 45.0, 30.0, 0.0), 0.0);
            AssertNear(expectedCombined, sCombo.BankDeg, 0.15, "Combined pitch+roll (25,+45,30) matches exact horizon bank angle");

            // Inverted flight: (180, +60, 180) -> +120° inverted
            tr.Reset();
            LiveRacingBankSnapshot sInv = tr.Update(MakeFlatFrame(1, 180.0, 60.0, 180.0, 0.0), 0.0);
            AssertNear(120.0, sInv.BankDeg, 0.2, "Inverted flight (180,+60,180) -> +120 deg");
            AssertTrue(sInv.IsInverted, "IsInverted == true past 90 deg");

            // Circular smoothing across ±180° (stays near ±180°, never passes through 0°)
            tr.Reset();
            tr.Update(MakeFlatFrame(1, 180.0, 5.0, 180.0, 0.0), 0.0); // +175°
            double t = 0.0;
            for (int i = 1; i <= 15; i++)
            {
                t += 0.04;
                LiveRacingBankSnapshot sWrap = tr.Update(MakeFlatFrame((ulong)(i + 1), 180.0, -5.0, 180.0, t), t); // -175°
                AssertTrue(sWrap.BankDeg.HasValue && Math.Abs(sWrap.BankDeg.Value) > 165.0,
                    "Circular smoothing across ±180 must never cross 0, got " + sWrap.BankDeg);
            }

            // Gimbal pole guard (nose straight up pitch = +88°, roll = 0°) holds prior smoothed bank without jumping
            tr.Reset();
            tr.Update(MakeFlatFrame(1, 0.0, 40.0, 0.0, 0.0), 0.0);
            LiveRacingBankSnapshot sPole = tr.Update(MakeFlatFrame(2, 88.0, 0.0, 120.0, 0.05), 0.05);
            AssertTrue(sPole.IsNearGimbalPole, "Gimbal pole guard activates at pitch +88 deg");
            AssertNear(40.0, sPole.BankDeg, 0.5, "Gimbal pole holds prior smoothed bank");
        }

        private static void TestSphericalPlanetOnlineThetaFitAndHeadingWarmStart()
        {
            const double planetR = 337000.0;
            const double trueThetaDeg = 115.0; // SS -> PF
            const double invRad = -trueThetaDeg * DegToRad; // PF -> SS
            double cInv = Math.Cos(invRad), sInv = Math.Sin(invRad);

            // Mid-latitude point on spherical planet (|WorldPosM| > 100 km)
            Vec3 p0 = new Vec3(planetR * 0.60, planetR * 0.50, planetR * 0.6245);
            double p0Norm = Math.Sqrt(p0.X * p0.X + p0.Y * p0.Y + p0.Z * p0.Z);
            double uxL = p0.X / p0Norm, uyL = p0.Y / p0Norm, uzL = p0.Z / p0Norm;

            // Local ENU tangent vectors
            Vec3 east = Normalize(Cross(new Vec3(0, 0, 1), new Vec3(uxL, uyL, uzL)));
            Vec3 north = Normalize(Cross(new Vec3(uxL, uyL, uzL), east));

            // 1) HeadingDeg warm-start converges on frame 1 before any curved trajectory
            SoloHudBankTracker trWarm = new SoloHudBankTracker();
            Vec3 f0Pf = Normalize(new Vec3(east.X * 0.8 + north.X * 0.6, east.Y * 0.8 + north.Y * 0.6, east.Z * 0.8 + north.Z * 0.6));
            double hdg0 = (Math.Atan2(Dot(f0Pf, east), Dot(f0Pf, north)) * RadToDeg + 360.0) % 360.0;
            Vec3 cam0 = BuildCamDirForBank(f0Pf, new Vec3(uxL, uyL, uzL), 45.0, trueThetaDeg);
            UnifiedTelemetryFrame fWarm = MakeSphericalFrame(1, 0.0, p0, new Vec3(2.1e9, -1.4e9, 8.2e6), cam0, hdg0, 320.0, "OOC_Stanton_4b_Clio");
            LiveRacingBankSnapshot sWarm = trWarm.Update(fWarm, 0.0);
            AssertTrue(sWarm.IsSphericalPlanet && sWarm.HasHeadingSeed, "Warm-start marks spherical + heading seed");
            AssertNear(45.0, sWarm.BankDeg, 2.5, "HeadingDeg warm-start yields ~+45 deg bank on frame 1");

            // 2) Full online 6x6 geometric fit with planetary rotation surface drift (160, -90 m/s) in SOLAR_SYSTEM
            SoloHudBankTracker trFit = new SoloHudBankTracker();
            LiveRacingBankSnapshot sLast = null;
            Vec3 sOrigin = new Vec3(2.1e9, -1.4e9, 8.2e6);
            for (int i = 0; i <= 50; i++)
            {
                double t = i * 0.25; // 12.5 s curved run
                double ang = t * 0.14;
                double dEast = 850.0 * Math.Sin(ang);
                double dNorth = 850.0 * (1.0 - Math.Cos(ang));
                Vec3 wp = new Vec3(
                    p0.X + dEast * east.X + dNorth * north.X,
                    p0.Y + dEast * east.Y + dNorth * north.Y,
                    p0.Z + dEast * east.Z + dNorth * north.Z);
                double dpx = wp.X - p0.X, dpy = wp.Y - p0.Y, dpz = wp.Z - p0.Z;
                Vec3 sp = new Vec3(
                    sOrigin.X + (cInv * dpx - sInv * dpy) + 160.0 * t,
                    sOrigin.Y + (sInv * dpx + cInv * dpy) - 90.0 * t,
                    sOrigin.Z + dpz);

                Vec3 fPf = Normalize(new Vec3(
                    Math.Cos(ang) * east.X + Math.Sin(ang) * north.X,
                    Math.Cos(ang) * east.Y + Math.Sin(ang) * north.Y,
                    Math.Cos(ang) * east.Z + Math.Sin(ang) * north.Z));
                double wLen = Math.Sqrt(wp.X * wp.X + wp.Y * wp.Y + wp.Z * wp.Z);
                Vec3 uCur = new Vec3(wp.X / wLen, wp.Y / wLen, wp.Z / wLen);
                double targetBank = i >= 35 ? -30.0 : 45.0;
                Vec3 cam = BuildCamDirForBank(fPf, uCur, targetBank, trueThetaDeg);
                sLast = trFit.Update(MakeSphericalFrame((ulong)(i + 1), t, wp, sp, cam, null, 340.0, "OOC_Stanton_4b_Clio"), t);
                if (i == 30)
                {
                    AssertTrue(sLast.HasThetaLock, "6x6 geometric solver locks on curved rotating-planet trajectory");
                    AssertTrue(Math.Abs(Wrap180(sLast.ThetaSStoPFDeg - trueThetaDeg)) < 1.5,
                        "Fitted thetaSStoPFDeg within 1.5° of +115°, got " + sLast.ThetaSStoPFDeg);
                    AssertNear(45.0, sLast.BankDeg, 2.0, "Right bank converges to +45 deg on rotating planet");
                }
            }
            AssertNear(-30.0, sLast.BankDeg, 2.0, "Left bank converges to -30 deg on rotating planet");

            // 3) Planet change / >50 km teleport resets fit cleanly
            Vec3 farP = new Vec3(p0.X + 80000.0, p0.Y, p0.Z);
            LiveRacingBankSnapshot sReset = trFit.Update(MakeSphericalFrame(99, 13.0, farP, sOrigin, new Vec3(0, 0, 0), null, 300.0, "OOC_Stanton_2c_Yela"), 13.0);
            AssertTrue(!sReset.HasThetaLock && !sReset.HasHeadingSeed, "Planet change / teleport resets yaw fit");
        }

        private static void TestStaleCamDirTimeoutUnitFallbackAnd2sPeak()
        {
            SoloHudBankTracker tr = new SoloHudBankTracker();
            tr.Update(MakeFlatFrame(1, 0.0, 65.0, 0.0, 0.0), 0.0);

            // Roll back to level at t = 0.05..0.55; 2 s peak must retain +65° excursion
            LiveRacingBankSnapshot sPeak = null;
            for (int i = 1; i <= 10; i++)
            {
                double t = i * 0.05;
                sPeak = tr.Update(MakeFlatFrame((ulong)(i + 1), 0.0, 0.0, 0.0, t), t);
            }
            AssertTrue(sPeak.PeakSignedBankDeg.HasValue && sPeak.PeakSignedBankDeg.Value > 55.0,
                "2 s sliding peak retains +65° excursion, got " + sPeak.PeakSignedBankDeg);

            // After > 2.0 s at level, peak settles back near 0°
            LiveRacingBankSnapshot sExpired = null;
            for (int i = 11; i <= 50; i++)
            {
                double t = i * 0.05;
                sExpired = tr.Update(MakeFlatFrame((ulong)(i + 1), 0.0, 0.0, 0.0, t), t);
            }
            AssertTrue(sExpired.PeakAbsBankDeg.HasValue && sExpired.PeakAbsBankDeg.Value < 10.0,
                "Expired 2 s peak settles back near 0°, got " + sExpired.PeakAbsBankDeg);

            // Stale / missing CamDir for > 0.50 s degrades to BNK -- (null) and clears peak
            for (int i = 1; i <= 12; i++)
            {
                double t = 2.5 + i * 0.05;
                UnifiedTelemetryFrame noCam = MakeFlatFrame((ulong)(60 + i), 0.0, 0.0, 0.0, t);
                noCam.Look.CamDir = null;
                noCam.SourceStatus.OcrOk = false;
                sExpired = tr.Update(noCam, t);
            }
            AssertTrue(!sExpired.BankDeg.HasValue && !sExpired.PeakSignedBankDeg.HasValue, "Missing CamDir > 500 ms degrades to BNK -- and clears peak");

            // Unit-vector forward-only CamDir degrades to null (no roll info)
            tr.Reset();
            UnifiedTelemetryFrame fUnit = MakeFlatFrame(1, 0.0, 0.0, 0.0, 0.0);
            fUnit.Look.CamDir = new Vec3(0.0, 1.0, 0.0);
            LiveRacingBankSnapshot sUnit = tr.Update(fUnit, 0.0);
            AssertTrue(!sUnit.BankDeg.HasValue, "Unit-vector CamDir yields BankDeg == null");
        }

        private static void TestSpeedDynamicsVmaxAutoScaleIfcsAndD4Freeze()
        {
            SoloHudBankTracker tr = new SoloHudBankTracker();
            LiveRacingBankSnapshot s = null;

            // Accelerate 100 -> 400 m/s in 1.0 s (+30 m/s per 0.1 s step -> ~+300 clamped, use 20 m/s per 0.1 s -> +200 m/s² < 250 cap)
            for (int i = 0; i <= 15; i++)
            {
                double t = i * 0.1;
                double spd = 100.0 + i * 20.0;
                UnifiedTelemetryFrame f = MakeFlatFrame((ulong)(i + 1), 0.0, 10.0, 0.0, t);
                f.Movement.GrpcSpeedMps = spd;
                f.Movement.BoostEngaged = true;
                f.Movement.IfcsCoupled = false;
                s = tr.Update(f, t);
            }
            AssertNear(400.0, s.SessionVmaxMps, 0.1, "SessionVmax tracks 400 m/s");
            AssertNear(420.0, s.SpeedBarMaxMps, 0.5, "SpeedBarMax == 1.05 * 400 == 420 m/s");
            AssertTrue(s.SpeedAccelMps2 > 8.0 && s.BoostEngaged && s.IfcsCoupled == false, "Acceleration, BoostEngaged and DECPL propagated");

            // Hard braking -> negative accel < -12 m/s²
            for (int i = 1; i <= 10; i++)
            {
                double t = 1.5 + i * 0.1;
                UnifiedTelemetryFrame f = MakeFlatFrame((ulong)(30 + i), 0.0, 10.0, 0.0, t);
                f.Movement.GrpcSpeedMps = Math.Max(0.0, 400.0 - i * 18.0);
                f.Movement.BoostEngaged = false;
                f.Movement.IfcsCoupled = true;
                s = tr.Update(f, t);
            }
            AssertTrue(s.SpeedAccelMps2 < -12.0 && !s.BoostEngaged && s.IfcsCoupled == true, "Braking < -12 m/s² and CPLD propagated");

            // Reject QT & outlier (> 1800 m/s) from Vmax
            UnifiedTelemetryFrame fQt = MakeFlatFrame(50, 0.0, 0.0, 0.0, 2.6);
            fQt.Vehicle.QtState = "TRAVELING";
            fQt.Movement.GrpcSpeedMps = 1200.0;
            AssertNear(400.0, tr.Update(fQt, 2.6).SessionVmaxMps, 0.1, "QT ignored for Vmax");

            UnifiedTelemetryFrame fOut = MakeFlatFrame(51, 0.0, 0.0, 0.0, 2.7);
            fOut.Movement.GrpcSpeedMps = 2200.0;
            AssertNear(400.0, tr.Update(fOut, 2.7).SessionVmaxMps, 0.1, "Outlier > 1800 m/s ignored for Vmax");

            // gRPC offline yields IfcsCoupled == null
            UnifiedTelemetryFrame fOff = MakeFlatFrame(52, 0.0, 0.0, 0.0, 2.8);
            fOff.SourceStatus.GrpcConnected = false;
            fOff.Movement.IfcsCoupled = true;
            AssertTrue(!tr.Update(fOff, 2.8).IfcsCoupled.HasValue, "Offline gRPC yields IFCS -- (null)");

            // Vehicle class change resets SessionVmaxMps
            UnifiedTelemetryFrame fNewShip = MakeFlatFrame(53, 0.0, 0.0, 0.0, 2.9);
            fNewShip.Vehicle.ClassName = "ORIG_m50";
            fNewShip.Movement.GrpcSpeedMps = 210.0;
            LiveRacingBankSnapshot sShip = tr.Update(fNewShip, 2.9);
            AssertNear(210.0, sShip.SessionVmaxMps, 0.1, "Ship class change resets SessionVmaxMps");
            AssertNear(350.0, sShip.SpeedBarMaxMps, 0.1, "SpeedBarMax floor is 350 m/s");

            // D4 freeze: zero bank/vmax/accel fields written to UnifiedTelemetryFrame
            string json = fNewShip.ToJsonLine();
            AssertTrue(json.IndexOf("bank", StringComparison.OrdinalIgnoreCase) < 0 &&
                       json.IndexOf("vmax", StringComparison.OrdinalIgnoreCase) < 0 &&
                       json.IndexOf("speed_accel", StringComparison.OrdinalIgnoreCase) < 0,
                "D4 freeze: zero Racing bank/vmax/accel bytes written to .apreplay JSON");
        }

        private static void TestSoloHudConfigRenderAndConfigViewSmoke()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0723_cfg_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            try
            {
                string cfgPath = Path.Combine(tmp, "solo_hud.local.json");
                SoloHudConfig def = new SoloHudConfig();
                AssertTrue(def.ShowRacingBank, "ShowRacingBank defaults to true");

                // Legacy JSON without show_racing_bank defaults to true
                File.WriteAllText(cfgPath, "{\"enabled\":true,\"show_racing_delta\":true}");
                AssertTrue(SoloHudConfig.LoadOrDefault(cfgPath).ShowRacingBank, "Legacy JSON keeps ShowRacingBank == true");

                // Round-trip false
                def.Enabled = true;
                def.ShowRacingBank = false;
                SoloHudConfig.Save(cfgPath, def);
                AssertTrue(!SoloHudConfig.LoadOrDefault(cfgPath).ShowRacingBank, "ShowRacingBank=false round-trips");

                // Exact §21 dimensions
                SoloHudConfig onCfg = new SoloHudConfig { ShowRacingBank = true, PresetMode = SoloHudPresetMode.Auto };
                SoloHudConfig offCfg = new SoloHudConfig { ShowRacingBank = false, PresetMode = SoloHudPresetMode.Auto };
                AssertEqual(new Size(448, 126), AvionicsHudDraw.GetScaledSize(SoloHudLens.Racing, onCfg, 1.0f), "Racing WingCompact with bank == 448x126");
                AssertEqual(new Size(366, 126), AvionicsHudDraw.GetScaledSize(SoloHudLens.Racing, offCfg, 1.0f), "Racing WingCompact without bank == 366x126");
                onCfg.PresetMode = SoloHudPresetMode.Minimal;
                offCfg.PresetMode = SoloHudPresetMode.Minimal;
                AssertEqual(new Size(428, 38), AvionicsHudDraw.GetScaledSize(SoloHudLens.Racing, onCfg, 1.0f), "Racing Minimal V3 with bank == 428x38");
                AssertEqual(new Size(348, 38), AvionicsHudDraw.GetScaledSize(SoloHudLens.Racing, offCfg, 1.0f), "Racing Minimal V3 without bank == 348x38");
                AssertEqual(new Size(340, 38), AvionicsHudDraw.GetScaledSize(SoloHudLens.Dogfight, onCfg, 1.0f), "Non-Racing Minimal stays 340x38");

                // Headless GDI+ render smoke (96 DPI enforced for HiDPI stability)
                using (Bitmap bmp = new Bitmap(520, 220, PixelFormat.Format32bppArgb))
                {
                    bmp.SetResolution(96f, 96f);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        UnifiedTelemetryFrame rf = SoloHudContextResolver.BuildPreviewFrame(SoloHudLens.Racing);
                        bool[] cbModes = { false, true };
                        string[] langs = { "fr", "en" };
                        bool[] invModes = { false, true };
                        bool[] bankFlags = { true, false };
                        foreach (bool cb in cbModes)
                        foreach (string lang in langs)
                        foreach (bool inv in invModes)
                        foreach (bool showBank in bankFlags)
                        {
                            SoloHudConfig rc = new SoloHudConfig { Enabled = true, ShowRacingBank = showBank, ShowRacingDelta = true, PresetMode = SoloHudPresetMode.Auto };
                            SoloHudLiveState ls = SoloHudLiveState.BuildPreview(SoloHudLens.Racing, rc, false, false, false, inv);
                            Size ws = AvionicsHudDraw.GetScaledSize(SoloHudLens.Racing, rc, 1.0f);
                            AvionicsHudDraw.RenderCard(g, new Rectangle(10, 10, ws.Width, ws.Height), SoloHudLens.Racing, rc, rf, 9.2, false, cb, lang, 1.0f, true, true, ls);

                            // Exercise BNK -- and IFCS -- degradation
                            ls.RacingBank.BankDeg = null;
                            ls.RacingBank.IfcsCoupled = null;
                            ls.RacingBank.PeakSignedBankDeg = null;
                            rc.ShowRacingDelta = false;
                            AvionicsHudDraw.RenderCard(g, new Rectangle(10, 10, ws.Width, ws.Height), SoloHudLens.Racing, rc, rf, 5.0, false, cb, lang, 1.0f, false, false, ls);

                            // Minimal V3 Racing (normal / INV / BNK --)
                            rc.PresetMode = SoloHudPresetMode.Minimal;
                            rc.ShowRacingDelta = true;
                            ls = SoloHudLiveState.BuildPreview(SoloHudLens.Racing, rc, false, false, false, inv);
                            Size ms = AvionicsHudDraw.GetScaledSize(SoloHudLens.Racing, rc, 1.0f);
                            AvionicsHudDraw.RenderCard(g, new Rectangle(10, 150, ms.Width, ms.Height), SoloHudLens.Racing, rc, rf, 9.2, false, cb, lang, 1.0f, false, false, ls);
                        }
                    }
                }

                // SoloHudConfigView paint smoke (FR/EN + colorblind)
                using (ApsilFonts fonts = new ApsilFonts())
                using (SoloHudConfigView view = new SoloHudConfigView(new SoloHudConfig { Enabled = true, ShowRacingBank = true }, "fr", false, cfgPath, null, null, null, fonts))
                {
                    view.Size = new Size(960, 640);
                    using (Bitmap vbmp = new Bitmap(view.Width, view.Height))
                    {
                        vbmp.SetResolution(96f, 96f);
                        view.DrawToBitmap(vbmp, new Rectangle(Point.Empty, view.Size));
                    }
                    view.Language = "en";
                    view.ColorblindMode = true;
                    using (Bitmap vbmp = new Bitmap(view.Width, view.Height))
                    {
                        vbmp.SetResolution(96f, 96f);
                        view.DrawToBitmap(vbmp, new Rectangle(Point.Empty, view.Size));
                    }
                }
            }
            finally { TryDeleteDir(tmp); }
        }

        private static Vec3 BuildCamDirForBank(Vec3 fPf, Vec3 uLoc, double bankDeg, double thetaSStoPFDeg)
        {
            Vec3 r0 = Normalize(Cross(fPf, uLoc));
            Vec3 u0 = Normalize(Cross(r0, fPf));
            double bRad = bankDeg * DegToRad;
            double cb = Math.Cos(bRad), sb = Math.Sin(bRad);
            Vec3 rPf = new Vec3(cb * r0.X - sb * u0.X, cb * r0.Y - sb * u0.Y, cb * r0.Z - sb * u0.Z);
            Vec3 uPf = new Vec3(sb * r0.X + cb * u0.X, sb * r0.Y + cb * u0.Y, sb * r0.Z + cb * u0.Z);

            double inv = -thetaSStoPFDeg * DegToRad;
            Vec3 rSs = RotZ(rPf, inv);
            Vec3 fSs = RotZ(fPf, inv);
            Vec3 uSs = RotZ(uPf, inv);

            double sy = Math.Max(-1.0, Math.Min(1.0, -rSs.Z));
            double yRad = Math.Asin(sy);
            double cy = Math.Cos(yRad);
            double xRad, zRad;
            if (Math.Abs(cy) > 1e-4)
            {
                xRad = Math.Atan2(fSs.Z, uSs.Z);
                zRad = Math.Atan2(rSs.Y, rSs.X);
            }
            else
            {
                xRad = 0.0;
                zRad = Math.Atan2(-fSs.X, fSs.Y);
            }
            return new Vec3(xRad * RadToDeg, yRad * RadToDeg, zRad * RadToDeg);
        }

        private static Vec3 RotZ(Vec3 v, double rad)
        {
            double c = Math.Cos(rad), s = Math.Sin(rad);
            return new Vec3(c * v.X - s * v.Y, s * v.X + c * v.Y, v.Z);
        }

        private static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        private static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        private static Vec3 Normalize(Vec3 v)
        {
            double l = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            return new Vec3(v.X / l, v.Y / l, v.Z / l);
        }

        private static UnifiedTelemetryFrame MakeFlatFrame(ulong seq, double pitch, double roll, double yaw, double sec)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame { FrameSeq = seq, MonotonicMs = sec * 1000.0 };
            f.SourceStatus.OcrOk = true;
            f.SourceStatus.GrpcConnected = true;
            f.Game.State = "IN_GAME";
            f.Game.GameMode = "EA_ClassicRace";
            f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
            f.Vehicle.ClassName = "MISC_Razor_EX";
            f.Location.WorldFrame = "PLANET_FIXED";
            f.Location.WorldPosM = new Vec3(1200.0, -450.0, 80.0);
            f.Look.CamDir = new Vec3(pitch, roll, yaw);
            return f;
        }

        private static UnifiedTelemetryFrame MakeSphericalFrame(ulong seq, double sec, Vec3 wp, Vec3 sp, Vec3 camDir, double? hdgDeg, double spd, string planet)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame { FrameSeq = seq, MonotonicMs = sec * 1000.0 };
            f.SourceStatus.OcrOk = true;
            f.SourceStatus.GrpcConnected = true;
            f.Game.State = "IN_GAME";
            f.Game.GameMode = "EA_ClassicRace";
            f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
            f.Vehicle.ClassName = "MISC_Razor_EX";
            f.Location.Planet = planet;
            f.Location.WorldFrame = "PLANET_FIXED";
            f.Location.WorldPosM = wp;
            f.Location.SolarPosM = sp;
            f.Look.CamDir = camDir;
            f.Movement.HeadingDeg = hdgDeg;
            f.Movement.GrpcSpeedMps = spd;
            return f;
        }

        private static double Wrap180(double deg)
        {
            double v = (deg + 180.0) % 360.0;
            if (v < 0.0) v += 360.0;
            return v - 180.0;
        }

        private static void TryDeleteDir(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { } }
        private static void AssertTrue(bool cond, string msg) { if (!cond) throw new Exception("Assertion failed: " + msg); }
        private static void AssertNear(double exp, double? act, double tol, string msg)
        {
            if (!act.HasValue || Math.Abs(act.Value - exp) > tol)
                throw new Exception(msg + " (expected=" + exp + " ±" + tol + ", actual=" + (act.HasValue ? act.Value.ToString("0.000") : "null") + ")");
        }
        private static void AssertEqual<T>(T exp, T act, string msg)
        {
            if (!EqualityComparer<T>.Default.Equals(exp, act))
                throw new Exception(msg + " (expected=" + exp + ", actual=" + act + ")");
        }
    }
}

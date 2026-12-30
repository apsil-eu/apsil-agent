using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Apsil.Agent.App;
using Apsil.Agent.App.Audio;
using Apsil.Agent.App.Controllers;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.App.SoloHud;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;
using Apsil.Agent.Pipeline;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    /// <summary>
    /// Automated unit, math, rendering, audio, D4 isolation and WinForms smoke tests
    /// for Agent Wave 3 (SoloHud G-TOL, FPS/EVA + Ground Speed, Racing FORMATION LAP)
    /// and post-v0.7.14 terrain micro-patch (Bookmarks +Shift, Cloak Compact/HideInMenu,
    /// StatusPill top-right dock, OBS TopBanner preset, Race SolarSystem spawn filter).
    /// </summary>
    public static class V0715Wave3SoloHudTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V0715.MicroPatchHotkeysCloakObsAndRaceSolarFilter", TestMicroPatchHotkeysCloakObsAndRaceSolarFilter);
            ctx.Run("V0715.SoloHudGTolTrackerAndArmorProfiles", TestSoloHudGTolTrackerAndArmorProfiles);
            ctx.Run("V0715.SoloHudFpsEvaGroundSpeedStaminaSafetyAndBdl", TestSoloHudFpsEvaGroundSpeedStaminaSafetyAndBdl);
            ctx.Run("V0715.SoloHudRacingFormationLapDeltaAndRetroactiveReeval", TestSoloHudRacingFormationLapDeltaAndRetroactiveReeval);
            ctx.Run("V0715.AudioV3CuesAvionicsDrawAndConfigViewSmoke", TestAudioV3CuesAvionicsDrawAndConfigViewSmoke);
        }

        private static void TestMicroPatchHotkeysCloakObsAndRaceSolarFilter()
        {
            // 1. HotkeyController: Bookmark +Shift & FormationLap (+Shift) dispatch without false conflicts
            using (HotkeyController hk = new HotkeyController())
            {
                int bmCount = 0, formCount = 0;
                hk.BookmarkRequested += delegate { bmCount++; };
                hk.FormationLapRequested += delegate { formCount++; };

                Message mBm = new Message { Msg = Win32OverlayInterop.WM_HOTKEY, WParam = new IntPtr(HotkeyController.HotkeyIdBookmark) };
                Message mBmShift = new Message { Msg = Win32OverlayInterop.WM_HOTKEY, WParam = new IntPtr(HotkeyController.HotkeyIdBookmarkShift) };
                Message mForm = new Message { Msg = Win32OverlayInterop.WM_HOTKEY, WParam = new IntPtr(HotkeyController.HotkeyIdFormationLap) };
                Message mFormShift = new Message { Msg = Win32OverlayInterop.WM_HOTKEY, WParam = new IntPtr(HotkeyController.HotkeyIdFormationLapShift) };

                AssertTrue(hk.HandleMessage(ref mBm) && hk.HandleMessage(ref mBmShift), "Bookmark & +Shift handled");
                AssertTrue(hk.HandleMessage(ref mForm) && hk.HandleMessage(ref mFormShift), "FormationLap & +Shift handled");
                AssertEqual(2, bmCount, "Bookmark triggered for exact and +Shift hotkey");
                AssertEqual(2, formCount, "FormationLap triggered for exact and +Shift hotkey");

                HotkeyConfig dup = new HotkeyConfig { StartStop = "Ctrl+Alt+F9", Bookmark = "Ctrl+Alt+F11", FormationLap = "Ctrl+Alt+F11" };
                List<string> issues = HotkeyController.ValidateBindings(dup, false);
                AssertTrue(issues.Count > 0, "Duplicate Bookmark/FormationLap detected");
            }

            // 2. Cloak config defaults (MarginPx=0, Coverage=Compact, HideInMenu=true) + JSON round-trip
            DisplayInfoCloakConfig ck = new DisplayInfoCloakConfig();
            AssertEqual(0, ck.MarginPx, "Default Cloak MarginPx == 0");
            AssertTrue(!ck.IsFullCoverage && ck.HideInMenu, "Default Coverage=Compact & HideInMenu=true");
            ck.Coverage = DisplayInfoCloakConfig.CoverageFull;
            ck.HideInMenu = false;
            DisplayInfoCloakConfig ckRt = DisplayInfoCloakConfig.FromJsonObject(ck.ToJsonObject());
            AssertTrue(ckRt.IsFullCoverage && !ckRt.HideInMenu, "Cloak Coverage & HideInMenu round-trip");

            // 3. Cloak Compact vs Full height + HideInMenu + StatusPill top-right dock + OBS TopBanner preset
            Rectangle ocrRect = new Rectangle(1190, 0, 730, 389);
            Rectangle topBanner = ObsMaskExporter.ResolveTopBannerObsBounds(ocrRect, null, 0);
            AssertEqual(ocrRect.X, topBanner.X, "TopBanner X aligned with OCR");
            AssertEqual(0, topBanner.Y, "TopBanner Y == 0");
            AssertEqual(ocrRect.Width, topBanner.Width, "TopBanner Width aligned with OCR");
            AssertTrue(topBanner.Height >= 108 && topBanner.Height < ocrRect.Height, "TopBanner height strictly compact");

            using (Bitmap bmp = new Bitmap(1920, 1080))
            using (Graphics g = Graphics.FromImage(bmp))
            using (DisplayInfoCloakLayer cloak = new DisplayInfoCloakLayer(new DisplayInfoCloakConfig { Enabled = true, Mode = DisplayInfoCloakConfig.ModeCompact }))
            using (StatusPillLayer pill = new StatusPillLayer())
            {
                OverlayRenderContext ctx = new OverlayRenderContext
                {
                    ScreenBounds = new Rectangle(0, 0, 1920, 1080),
                    FrameSize = new Size(1920, 1080),
                    VirtualOcrBounds = ocrRect,
                    CloakConfig = new DisplayInfoCloakConfig { Enabled = true, Mode = DisplayInfoCloakConfig.ModeCompact, Coverage = DisplayInfoCloakConfig.CoverageCompact, HideInMenu = true },
                    DockStatusPillTopRight = true,
                    Language = "fr",
                    Snapshot = new PipelineSnapshot { IsRunning = true }
                };

                // Compact Cloak does not blank all 389px of 1080p screen
                cloak.Render(g, ctx);
                AssertTrue(!cloak.LastBoundsLocal.IsEmpty && cloak.LastBoundsLocal.Height < 140 && cloak.LastBoundsLocal.Right == ocrRect.Right,
                    "Compact Cloak stays tight at top-right, got " + cloak.LastBoundsLocal);

                // Full coverage covers entire VirtualOcrBounds
                ctx.CloakConfig.Coverage = DisplayInfoCloakConfig.CoverageFull;
                cloak.Render(g, ctx);
                AssertEqual(ocrRect.Height, cloak.LastBoundsLocal.Height, "Full Cloak covers entire VirtualOcrBounds height");

                // HideInMenu hides Cloak when Game.MenuOpen == true
                ctx.Frame = new UnifiedTelemetryFrame();
                ctx.Frame.Game.MenuOpen = true;
                ctx.Frame.Game.State = "MAIN_MENU";
                cloak.Render(g, ctx);
                AssertTrue(cloak.LastBoundsLocal.IsEmpty, "Cloak hidden in main menu when HideInMenu=true");

                // StatusPill docks flush top-right over Client: line when Cloak not covering
                ctx.CloakCoversTopRight = false;
                pill.Render(g, ctx);
                AssertTrue(!pill.LastBoundsLocal.IsEmpty && pill.LastBoundsLocal.Right == 1920 && pill.LastBoundsLocal.Top == 0,
                    "StatusPill docked flush top-right over r_DisplayInfo handle, got " + pill.LastBoundsLocal);

                // StatusPill yields cleanly when Cloak covers top-right
                ctx.CloakCoversTopRight = true;
                pill.Render(g, ctx);
                AssertTrue(pill.LastBoundsLocal.IsEmpty, "StatusPill yields when Cloak covers top-right");
            }

            // 4. FlightLogIndex Race estimator ignores initial SolarSystem (2.2e10m) spawn frames
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0715_race_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            try
            {
                string replayPath = Path.Combine(tmp, "clio_solar_spawn.apreplay");
                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(replayPath, 32, true))
                {
                    DateTime t0 = new DateTime(2026, 12, 27, 20, 0, 0, DateTimeKind.Utc);
                    ulong seq = 1;
                    // 3 initial SolarSystem spawn frames (> 1e7 m)
                    for (int s = 0; s < 3; s++)
                    {
                        UnifiedTelemetryFrame sf = MakeRaceFrame(seq++, s * 100.0, t0, 2.24e10, 3.70e10, -13000.0, 0.0);
                        sink.OnFrame(sf);
                    }
                    // 2 clean circular laps (radius 250 m, circumference ~1570 m, 30 s per lap) in PlanetFixed
                    const double rad = 250.0;
                    const double cx = -328000.0, cy = -78000.0, cz = -14000.0;
                    for (int k = 0; k <= 140; k++)
                    {
                        double sec = 1.0 + k * 0.5;
                        double angle = (k * 0.5 / 30.0) * (2.0 * Math.PI);
                        double x = cx + rad * Math.Cos(angle);
                        double y = cy + rad * Math.Sin(angle);
                        sink.OnFrame(MakeRaceFrame(seq++, sec * 1000.0, t0, x, y, cz, 52.0));
                    }
                    sink.Flush();
                }

                FlightLogEntry raceEntry = FlightLogIndex.IndexReplayFile(replayPath);
                AssertTrue(raceEntry != null, "Race entry indexed");
                AssertTrue(raceEntry.RaceLapCount >= 2, "Race lap estimator ignores SolarSystem spawn & detects >= 2 laps, got " + raceEntry.RaceLapCount);
                AssertTrue(raceEntry.RaceBestLapSec.HasValue && Math.Abs(raceEntry.RaceBestLapSec.Value - 30.0) < 2.0,
                    "Estimated best lap near 30s, got " + raceEntry.RaceBestLapSec);
            }
            finally { TryDeleteDir(tmp); }
        }

        private static void TestSoloHudGTolTrackerAndArmorProfiles()
        {
            SoloHudGTolTracker trFlight = new SoloHudGTolTracker();
            SoloHudGTolTracker trLight = new SoloHudGTolTracker();
            SoloHudGTolTracker trHeavy = new SoloHudGTolTracker();
            LiveActorVitalsProbe extras = new LiveActorVitalsProbe { IfcsGSafeActive = false, IfcsGSafeDisabledByBoost = true };

            // Sustained +9.0G: verify mid-accumulation ordering at 1.2s (before saturation), Heavy G-LOC, and 4.5s G-LOC hold on stick release
            LiveGTolSnapshot sF = null, sL = null, sH = null;
            for (int i = 0; i < 90; i++)
            {
                double t = i * 0.05;
                UnifiedTelemetryFrame f = MakeShipFrame((ulong)(i + 1), t * 1000.0, 9.0, 240.0);
                sF = trFlight.Update(f, extras, SoloHudArmorProfile.FlightSuit, t);
                sL = trLight.Update(f, extras, SoloHudArmorProfile.LightMedium, t);
                sH = trHeavy.Update(f, extras, SoloHudArmorProfile.Heavy, t);
                if (i == 24)
                {
                    AssertTrue(sH.Stress > sL.Stress && sL.Stress > sF.Stress,
                        "Armor profile ordering at 1.2s: Heavy (" + sH.Stress + ") > LightMedium (" + sL.Stress + ") > FlightSuit (" + sF.Stress + ")");
                }
            }
            AssertTrue(sH.State == GTolVisionState.Gloc && sH.AudioAlertTriggered, "Heavy armor hits G-LOC + audio alert");
            // Release stick to 1.0G for 1.5s: G-LOC blackout hold must keep State == Gloc instead of snapping to clean
            LiveGTolSnapshot sHold = null;
            for (int j = 0; j < 30; j++)
            {
                double t = 4.5 + (j + 1) * 0.05;
                sHold = trHeavy.Update(MakeShipFrame((ulong)(100 + j), t * 1000.0, 1.0, 120.0), extras, SoloHudArmorProfile.Heavy, t);
            }
            AssertTrue(sHold != null && sHold.State == GTolVisionState.Gloc, "G-LOC blackout recovery hold persists while unconscious");
            AssertTrue(sF.GSafeActive == false && sF.GSafeDisabledByBoost, "G-SAFE RAM flags propagated");

            // Negative -5.5G -> Redout
            SoloHudGTolTracker trNeg = new SoloHudGTolTracker();
            LiveGTolSnapshot sNeg = null;
            for (int i = 0; i < 60; i++)
            {
                double t = i * 0.05;
                UnifiedTelemetryFrame f = MakeShipFrame((ulong)(i + 1), t * 1000.0, -5.5, 210.0);
                sNeg = trNeg.Update(f, extras, SoloHudArmorProfile.FlightSuit, t);
            }
            AssertTrue(sNeg.Stress <= -0.70 && sNeg.State == GTolVisionState.Redout && sNeg.AudioAlertTriggered,
                "Sustained -G drives Redout + audio alert");

            // Dark Cockpit in Nav: nominal 1.0G stays hidden, 6.0G shows
            SoloHudGTolTracker trNav = new SoloHudGTolTracker();
            LiveGTolSnapshot navCalm = trNav.Update(MakeShipFrame(1, 100.0, 1.0, 150.0), null, SoloHudArmorProfile.FlightSuit, 0.1);
            AssertTrue(!navCalm.ShouldShowInNav, "Dark Cockpit hides G-TOL at 1.0G in Nav");
            LiveGTolSnapshot navPull = trNav.Update(MakeShipFrame(2, 200.0, 6.0, 220.0), null, SoloHudArmorProfile.FlightSuit, 0.2);
            AssertTrue(navPull.ShouldShowInNav, "G-TOL surfaces at 6.0G in Nav");

            // Seat-up vector sanity (Ang3)
            AssertTrue(SoloHudGTolTracker.TryComputeSeatUpVector(new Vec3(0, 0, 0), out double ux, out double uy, out double uz) &&
                       Math.Abs(ux) < 1e-6 && Math.Abs(uy) < 1e-6 && Math.Abs(uz - 1.0) < 1e-6,
                "Ang3 (0,0,0) up vector == (0,0,1)");
        }

        private static void TestSoloHudFpsEvaGroundSpeedStaminaSafetyAndBdl()
        {
            // 1. Real-time ground speed (m/s) + Heavy armor sprint (+4.2 BPM/s -> cutoff at 170 BPM)
            SoloHudFpsEvaTracker trHeavy = new SoloHudFpsEvaTracker();
            LiveFpsEvaSnapshot st = null;
            for (int i = 0; i <= 250; i++)
            {
                double t = i * 0.1;
                double hr = Math.Min(170.0, 60.0 + 4.2 * t);
                UnifiedTelemetryFrame f = MakeFpsFrame((ulong)(i + 1), t * 1000.0, "SC_Default", "ACTOR_LOCOMOTION_STATE_ON_FOOT", 100.0, 1.0, true, hr, 5.2 * t, 0.0, 0.0);
                LiveActorVitalsProbe extras = new LiveActorVitalsProbe { Available = true, IsPuMode = true, HeartRate = hr, IntoxicationLevel = 2, ThirstFrac = 0.20, HungerFrac = 0.80, CrimeStat = 2 };
                st = trHeavy.Update(f, extras, t);
            }
            AssertTrue(st.HasGroundSpeed && Math.Abs(st.GroundSpeedMps - 5.2) < 0.45, "Heavy sprint ground speed ~5.2 m/s, got " + st.GroundSpeedMps);
            AssertEqual(FpsEffortState.Exhaust, st.EffortState, "Heavy sprint reaches EXHAUST at ~165-170 BPM");
            AssertTrue(st.EffortAudioAlert, "Exhaust audio alert fires in ON_FOOT");
            AssertEqual(2, st.BdlLevel, "PU BDL level == 2");
            AssertEqual(2, st.BdlAudioLevel, "PU BDL audio level == 2");
            AssertTrue(st.LowThirstAlert && !st.LowHungerAlert && st.CrimeStat == 2u, "PU-only RAM reminders (H2O<25%, CS 2)");

            // 2. Light/flight suit sprint (+1.05 BPM/s, 7.2 m/s) -> predictive sprint time adapts automatically
            SoloHudFpsEvaTracker trLight = new SoloHudFpsEvaTracker();
            for (int i = 0; i <= 150; i++)
            {
                double t = i * 0.1;
                double hr = 140.0 + 1.05 * t;
                UnifiedTelemetryFrame f = MakeFpsFrame((ulong)(i + 1), t * 1000.0, "SC_Default", "ACTOR_LOCOMOTION_STATE_ON_FOOT", 100.0, 1.0, true, hr, 7.2 * t, 0.0, 0.0);
                st = trLight.Update(f, new LiveActorVitalsProbe { Available = true, IsPuMode = true, HeartRate = hr }, t);
            }
            AssertTrue(Math.Abs(st.GroundSpeedMps - 7.2) < 0.45, "Light sprint ground speed ~7.2 m/s, got " + st.GroundSpeedMps);
            AssertTrue(st.SprintSecondsLeft.HasValue && st.SprintSecondsLeft.Value > 8.0 && st.SprintSecondsLeft.Value < 20.0,
                "Auto-calibrated sprint countdown ~13.5s, got " + st.SprintSecondsLeft);

            // 3. NO HELMET / O2 + BLEED + BDL Resurgera hint (3 -> 2 drop)
            SoloHudFpsEvaTracker trSafe = new SoloHudFpsEvaTracker();
            LiveFpsEvaSnapshot stSafe = null;
            for (int i = 0; i <= 30; i++)
            {
                double t = i * 0.1;
                double o2 = Math.Max(0.1, 1.0 - 0.05 * t);
                double hp = Math.Max(10.0, 100.0 - 2.0 * t);
                int intox = i < 20 ? 3 : 2;
                UnifiedTelemetryFrame f = MakeFpsFrame((ulong)(i + 1), t * 1000.0, "SC_Default", "ACTOR_LOCOMOTION_STATE_ON_FOOT", hp, o2, false, 70.0, 0.0, 0.0, 0.0);
                stSafe = trSafe.Update(f, new LiveActorVitalsProbe { Available = true, IsPuMode = true, IntoxicationLevel = intox, Breathable = false }, t);
            }
            AssertTrue(stSafe.NoHelmetO2Alert, "NO HELMET / O2 detected in non-breathable vacuum with dropping O2");
            AssertTrue(stSafe.BleedAlert, "BLEED detected on continuous HP drop over >= 2s");
            AssertTrue(stSafe.BdlDroppingFast && stSafe.BdlResurgeraHint, "BDL drop 3->2 sets Resurgera/descent hint");

            // 4. Arena Commander / Star Marine strictly disables BDL, H2O, FOOD, CrimeStat + EVA separates from sprint
            SoloHudFpsEvaTracker trAc = new SoloHudFpsEvaTracker();
            UnifiedTelemetryFrame acEva = MakeFpsFrame(1, 1000.0, "EA_FPSGunGame", "ACTOR_LOCOMOTION_STATE_EVA", 100.0, 0.8, false, 168.0, 0.0, 0.0, 0.0);
            acEva.Actor.Gravity = 0.0;
            acEva.Movement.OcrSpeedMps = 9.4;
            LiveFpsEvaSnapshot stAc = trAc.Update(acEva, new LiveActorVitalsProbe { Available = true, IsPuMode = false, IntoxicationLevel = 3, ThirstFrac = 0.10, HungerFrac = 0.10, CrimeStat = 5 }, 1.0);
            AssertTrue(stAc.IsEva && !stAc.EffortAudioAlert, "EVA suppresses ON_FOOT sprint exhaust alert");
            AssertEqual(0, stAc.BdlLevel, "BDL strictly inactive in AC/Star Marine");
            AssertEqual(0, stAc.BdlAudioLevel, "BDL audio strictly inactive in AC/Star Marine");
            AssertTrue(!stAc.LowThirstAlert && !stAc.LowHungerAlert && stAc.CrimeStat == 0u, "PU reminders strictly inactive in AC");

            // 5. D4 Freeze check: GrpcFrameMapper keeps CrimeStat/Hunger/Thirst/Intoxication/GSafe strictly RAM-only (0 bytes in .apreplay)
            TelemetryStreamResponse grpc = new TelemetryStreamResponse
            {
                Game = new GameFrame { GameMode = "SC_Default", State = GameState.InGame },
                Actor = new ActorFrame
                {
                    State = new ActorState { CrimeStat = 4, Locomotion = ActorLocomotionState.OnFoot },
                    Vitals = new ActorVitals { IntoxicationLevel = 3, HeartRate = 122f, Hunger = new Gauge { Current = 0.2f, Max = 1f }, Thirst = new Gauge { Current = 0.15f, Max = 1f } },
                    Environment = new ActorEnvironment { BreathableAtmosphere = true }
                },
                Vehicle = new VehicleFrame
                {
                    State = new VehicleState { Flight = new VehicleFlight { Settings = new VehicleFlightSettings { IfcsGSafe = new Availability { Active = true }, IfcsGSafeDisabledByBoost = true } } }
                }
            };
            LiveActorVitalsProbe probe = GrpcFrameMapper.ExtractActorVitalsProbe(grpc);
            AssertTrue(probe != null && probe.IsPuMode && probe.CrimeStat == 4u && probe.IntoxicationLevel == 3 && probe.IfcsGSafeActive == true && probe.IfcsGSafeDisabledByBoost,
                "RAM probe captures PU vitals, CrimeStat & G-SAFE");
            UnifiedTelemetryFrame mapped = new UnifiedTelemetryFrame();
            GrpcFrameMapper.PopulateGrpcFields(mapped, grpc, 1, 5.0, 1000.0, null, out _, out _);
            string json = mapped.ToJsonLine();
            AssertTrue(json.IndexOf("crime_stat", StringComparison.OrdinalIgnoreCase) < 0 &&
                       json.IndexOf("intoxication", StringComparison.OrdinalIgnoreCase) < 0 &&
                       json.IndexOf("hunger", StringComparison.OrdinalIgnoreCase) < 0 &&
                       json.IndexOf("thirst", StringComparison.OrdinalIgnoreCase) < 0,
                "D4 freeze: CrimeStat/Intoxication/Hunger/Thirst NEVER written to UnifiedTelemetryFrame/.apreplay");
        }

        private static void TestSoloHudRacingFormationLapDeltaAndRetroactiveReeval()
        {
            SoloHudRacingTracker tr = new SoloHudRacingTracker();
            const double rad = 250.0;
            const double cx = -328000.0, cy = -78000.0, cz = -14000.0;
            double t = 0.0;
            double phaseRad = 0.0;
            ulong seq = 1;

            // Lap 1 (Formation Lap): 40s circle (+ small past-gate margin so S/F plane is crossed cleanly)
            AssertTrue(tr.Latest.IsFormationLap, "Starts in FORMATION LAP by default");
            SimulateCircleLap(tr, ref seq, ref t, ref phaseRad, cx, cy, cz, rad, 40.0, 0.0, false, true);
            AssertTrue(!tr.Latest.IsFormationLap && tr.Latest.HasReference, "Formation lap completes and locks reference");
            AssertTrue(tr.Latest.BestLapSec.HasValue && Math.Abs(tr.Latest.BestLapSec.Value - 40.0) < 1.5, "Lap 1 sets initial best ~40s");

            // Lap 2: Faster 34s lap -> negative LiveDeltaSec mid-lap, updates BestLapSec
            double? midDelta = SimulateCircleLap(tr, ref seq, ref t, ref phaseRad, cx, cy, cz, rad, 34.0, 0.0, false, false);
            AssertTrue(midDelta.HasValue && midDelta.Value < -1.0, "Faster lap yields negative LiveDeltaSec, got " + midDelta);
            AssertTrue(tr.Latest.BestLapSec.HasValue && Math.Abs(tr.Latest.BestLapSec.Value - 34.0) < 1.5, "Lap 2 becomes new BestLap ~34s");
            AssertTrue(tr.Latest.TheoreticalBestSec.HasValue && tr.Latest.TheoreticalBestSec.Value <= tr.Latest.BestLapSec.Value + 0.5,
                "TheoreticalBest computed");

            // Lap 3: Invalidated by >150m lateral deviation -> never overwrites BestLapSec
            SimulateCircleLap(tr, ref seq, ref t, ref phaseRad, cx, cy, cz, rad, 28.0, 220.0, false, false);
            AssertTrue(tr.Latest.LastLapInvalid, "Off-track (>150m) lap invalidated");
            AssertTrue(tr.Latest.BestLapSec.HasValue && Math.Abs(tr.Latest.BestLapSec.Value - 34.0) < 1.5, "Invalid lap does not pollute BestLap");

            // Re-trigger FORMATION LAP via hotkey -> completes 38s reference, retroactively keeps earlier valid 34s best lap!
            tr.TriggerFormationLap();
            AssertTrue(tr.Latest.IsFormationLap, "TriggerFormationLap re-enters FORMATION LAP");
            SimulateCircleLap(tr, ref seq, ref t, ref phaseRad, cx, cy, cz, rad, 38.0, 0.0, false, true);
            AssertTrue(!tr.Latest.IsFormationLap && tr.Latest.HasReference, "New formation lap closes");
            AssertTrue(tr.Latest.BestLapSec.HasValue && Math.Abs(tr.Latest.BestLapSec.Value - 34.0) < 1.5,
                "Retroactive re-evaluation preserves faster valid 34s lap from earlier in session, got " + tr.Latest.BestLapSec);
        }

        private static void TestAudioV3CuesAvionicsDrawAndConfigViewSmoke()
        {
            // 1. All 11 PCM cues produce valid non-empty RIFF/WAVE buffers
            foreach (AvionicAlertKind kind in Enum.GetValues(typeof(AvionicAlertKind)))
            {
                byte[] wav = AvionicPcmSynthesizer.BuildWavBytes(kind, 0.7);
                AssertTrue(wav != null && wav.Length > AvionicPcmSynthesizer.WavHeaderBytes + 200, "Valid WAV for " + kind);
                AssertEqual((byte)'R', wav[0], "RIFF header R");
                AssertEqual((byte)'W', wav[8], "WAVE header W");
            }

            // 2. AudioAlertController priorities, ON_FOOT gating & Bookmark confirmation
            List<AvionicAlertKind> played = new List<AvionicAlertKind>();
            AudioAlertConfig acfg = new AudioAlertConfig { Enabled = true, VolumePct = 60 };
            using (AudioAlertController ctrl = new AudioAlertController(acfg, null, delegate(AvionicAlertKind k, byte[] _) { played.Add(k); }))
            {
                AssertTrue(ctrl.TriggerBookmarkConfirm(1000), "Bookmark confirm chime plays");
                AssertTrue(!ctrl.TriggerBookmarkConfirm(1100), "Bookmark confirm respects 350ms cooldown");

                UnifiedTelemetryFrame fFoot = MakeFpsFrame(1, 2000, "SC_Default", "ACTOR_LOCOMOTION_STATE_ON_FOOT", 100, 0.9, false, 165, 0, 0, 0);
                // NoHelmetO2 beats everything else
                AssertEqual(AvionicAlertKind.NoHelmetO2, ctrl.EvaluateFrame(fFoot, true, true, true, true, 3, 2000), "NoHelmetO2 top priority");
                // Next tick: G-TOL fires when terrain=false and missile=false
                AssertEqual(AvionicAlertKind.GTolWarning, ctrl.EvaluateFrame(fFoot, false, true, true, false, 3, 2200), "GTolWarning fires");
                // Next tick: BDL >= 2 fires before FpsExhaust
                AssertEqual(AvionicAlertKind.BdlWarning, ctrl.EvaluateFrame(fFoot, false, false, true, false, 2, 2400), "BdlWarning fires at BDL 2");
                // Next tick: FpsExhaust fires in ON_FOOT
                AssertEqual(AvionicAlertKind.FpsExhaust, ctrl.EvaluateFrame(fFoot, false, false, true, false, 0, 2600), "FpsExhaust fires in ON_FOOT");

                // FpsExhaust suppressed when SEATED
                UnifiedTelemetryFrame fSeat = MakeShipFrame(2, 20000, 1.0, 100.0);
                AssertTrue(ctrl.EvaluateFrame(fSeat, false, false, true, false, 0, 20000) == null, "FpsExhaust suppressed when SEATED");
            }

            // 3. AvionicsHudDraw renders all 4 lenses (WingCompact + SquareLegacy) with live V3 state & zero exceptions
            SoloHudConfig scfg = new SoloHudConfig { Enabled = true, ArmorProfile = SoloHudArmorProfile.Heavy, ShowGTolGauge = true, ShowFpsGroundSpeed = true, ShowRacingDelta = true };
            using (Bitmap bmp = new Bitmap(600, 320))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                foreach (SoloHudFormat fmt in new SoloHudFormat[] { SoloHudFormat.WingCompact, SoloHudFormat.SquareLegacy })
                {
                    scfg.Format = fmt;
                    foreach (SoloHudLens lens in new SoloHudLens[] { SoloHudLens.Dogfight, SoloHudLens.Racing, SoloHudLens.NavQuantum, SoloHudLens.FpsEva })
                    {
                        UnifiedTelemetryFrame pf = SoloHudContextResolver.BuildPreviewFrame(lens);
                        SoloHudLiveState live = SoloHudLiveState.BuildPreview(lens, scfg);
                        live.GTol.ShouldShowInNav = true;
                        Size sz = AvionicsHudDraw.GetScaledSize(lens, scfg, 1.0f);
                        AvionicsHudDraw.RenderCard(g, new Rectangle(10, 10, sz.Width, sz.Height), lens, scfg, pf, 7.5, lens == SoloHudLens.NavQuantum, false, "fr", 1.0f, true, true, live);
                    }
                }
            }

            // 4. SoloHudConfigView & SoloHudConfig round-trip + headless paint smoke (FR & EN)
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0715_cfg_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            try
            {
                string cfgPath = Path.Combine(tmp, "solo_hud.local.json");
                string audPath = Path.Combine(tmp, "audio_alerts.local.json");
                SoloHudConfig.Save(cfgPath, scfg);
                SoloHudConfig loaded = SoloHudConfig.LoadOrDefault(cfgPath);
                AssertEqual(SoloHudArmorProfile.Heavy, loaded.ArmorProfile, "ArmorProfile round-trip");
                AssertTrue(loaded.ShowGTolGauge && loaded.ShowFpsGroundSpeed && loaded.ShowRacingDelta, "V3 display flags round-trip");

                using (ApsilFonts fonts = new ApsilFonts())
                using (SoloHudConfigView view = new SoloHudConfigView(loaded, "fr", false, cfgPath, acfg, null, audPath, fonts))
                {
                    view.Size = new Size(920, 620);
                    using (Bitmap bmp = new Bitmap(view.Width, view.Height))
                        view.DrawToBitmap(bmp, new Rectangle(Point.Empty, view.Size));
                    view.Language = "en";
                    view.ColorblindMode = true;
                    using (Bitmap bmp = new Bitmap(view.Width, view.Height))
                        view.DrawToBitmap(bmp, new Rectangle(Point.Empty, view.Size));
                }
            }
            finally { TryDeleteDir(tmp); }
        }

        private static double? SimulateCircleLap(
            SoloHudRacingTracker tr, ref ulong seq, ref double t, ref double phaseRad,
            double cx, double cy, double cz, double rad, double lapDurSec, double radialOffsetM, bool injectDead, bool armingLap)
        {
            const int steps = 80;
            int totalSteps = armingLap ? (steps + 2) : steps;
            double dt = lapDurSec / steps;
            double dAng = (2.0 * Math.PI) / steps;
            double? midDelta = null;
            DateTime t0 = new DateTime(2026, 12, 27, 20, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < totalSteps; i++)
            {
                double frac = (double)i / steps;
                double rEff = rad + (radialOffsetM > 0.0 && frac > 0.25 && frac < 0.75 ? radialOffsetM : 0.0);
                double x = cx + rEff * Math.Cos(phaseRad);
                double y = cy + rEff * Math.Sin(phaseRad);
                UnifiedTelemetryFrame f = MakeRaceFrame(seq++, t * 1000.0, t0, x, y, cz, (2.0 * Math.PI * rEff) / lapDurSec);
                if (injectDead && i == steps / 2) f.Events.Add("GAME_EVENT_TYPE_ACTOR_DEAD");
                LiveRacingSnapshot s = tr.Update(f, t);
                if (i == steps / 2) midDelta = s.LiveDeltaSec;
                phaseRad += dAng;
                t += dt;
            }
            return midDelta;
        }

        private static UnifiedTelemetryFrame MakeRaceFrame(ulong seq, double monoMs, DateTime t0, double x, double y, double z, double spd)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
            {
                FrameSeq = seq,
                MonotonicMs = monoMs,
                TimestampUtc = t0.AddMilliseconds(monoMs).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture)
            };
            f.SourceStatus.OcrOk = true;
            f.SourceStatus.GrpcConnected = true;
            f.Game.State = "IN_GAME";
            f.Game.GameMode = "EA_ClassicRace";
            f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
            f.Vehicle.ClassName = "AEGS_Gladius";
            f.Location.Planet = "OOC_Stanton_4b_Clio";
            f.Location.WorldFrame = "PLANET_FIXED";
            f.Location.WorldPosM = new Vec3(x, y, z);
            f.Movement.GrpcSpeedMps = spd;
            return f;
        }

        private static UnifiedTelemetryFrame MakeShipFrame(ulong seq, double monoMs, double gCur, double spd)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame { FrameSeq = seq, MonotonicMs = monoMs };
            f.SourceStatus.OcrOk = false;
            f.SourceStatus.GrpcConnected = true;
            f.Game.State = "IN_GAME";
            f.Game.GameMode = "EA_FreeFlight";
            f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
            f.Vehicle.ClassName = "ORIG_m50";
            f.Movement.GCurrent = gCur;
            f.Movement.GrpcSpeedMps = spd;
            return f;
        }

        private static UnifiedTelemetryFrame MakeFpsFrame(
            ulong seq, double monoMs, string gameMode, string loco,
            double hp, double o2, bool breathable, double hr, double x, double y, double z)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame { FrameSeq = seq, MonotonicMs = monoMs };
            f.SourceStatus.OcrOk = true;
            f.SourceStatus.GrpcConnected = true;
            f.Game.State = "IN_GAME";
            f.Game.GameMode = gameMode;
            f.Actor.Locomotion = loco;
            f.Actor.Health = hp;
            f.Actor.HealthMax = 100.0;
            f.Actor.Oxygen = o2;
            f.Actor.Breathable = breathable;
            f.Actor.HeartRate = hr;
            f.Actor.Gravity = 1.0;
            f.Location.WorldPosM = new Vec3(x, y, z);
            f.Location.ArmisticeZone = false;
            return f;
        }

        private static void TryDeleteDir(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { } }
        private static void AssertTrue(bool cond, string msg) { if (!cond) throw new Exception("Assertion failed: " + msg); }
        private static void AssertEqual<T>(T exp, T act, string msg)
        {
            if (!EqualityComparer<T>.Default.Equals(exp, act))
                throw new Exception(msg + " (expected=" + exp + ", actual=" + act + ")");
        }
    }
}

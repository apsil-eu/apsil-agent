using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using Apsil.Agent.App.Controllers;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public static class V070PipelineAndRegionTests
    {
        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("ASSERT TRUE FAILED: " + msg);
        }

        private static void AssertEqual(int expected, int actual, string msg)
        {
            if (expected != actual)
            {
                throw new InvalidOperationException("ASSERT EQUAL FAILED: " + msg + " expected=" + expected + " actual=" + actual);
            }
        }

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V070.AdaptiveScheduler20HzCruiseAnd30HzBurst", delegate()
            {
                // Menu & empty OCR backoff take precedence over burst/cruise
                AssertEqual(2, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, true, false, 0, true, "SCM", "EA_ClassicRace", 5.0, 600.0, 100.0),
                    "Menu must stay at 2 Hz even during SCM/Race/combat");
                AssertEqual(4, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 3, true, "SCM", "PU", 0.0, 10.0, 10000.0),
                    "3 consecutive empty OCR frames must back off to 4 Hz");
                AssertEqual(4, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, true, 1, true, "NAV", "PU", 0.0, 10.0, null),
                    "locomotion==NONE with 1 empty frame must back off to 4 Hz");

                // Calm cruise with gRPC connected: NAV/QT -> 10 Hz, other non-SCM cruise -> 20 Hz
                AssertEqual(10, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "NAV", "SC_Default", 1.0, 120.0, null),
                    "Calm NAV flight with gRPC connected should run at 10 Hz");
                AssertEqual(10, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "NAV", "SC_Default", 2.4, 300.0, 5000.0),
                    "Boundary G=2.4, speed=300, combat=5000ms in NAV must remain at 10 Hz");
                AssertEqual(10, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "QUANTUM", "SC_Default", 1.0, 150000.0, null),
                    "QUANTUM cruise with gRPC connected must remain at 10 Hz even at high speed");
                AssertEqual(10, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "MASTER_MODE_FLT", "SC_Default", 0.5, 500.0, null),
                    "FLT mode cruise with gRPC connected must remain at 10 Hz");
                AssertEqual(20, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "", "SC_Default", 1.0, 120.0, null),
                    "Non-SCM non-NAV calm cruise with gRPC connected should run at 20 Hz");
                AssertEqual(20, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "", "SC_Default", 2.4, 300.0, 5000.0),
                    "Boundary G=2.4, speed=300, combat=5000ms outside NAV/QT must remain at 20 Hz");
                AssertEqual(15, CaptureScheduler.ComputeEffectiveCaptureHz(15, false, false, false, 0, true, "", "SC_Default", 0.5, 50.0, null),
                    "User target Hz < 20 must not be raised");
                AssertEqual(8, CaptureScheduler.ComputeEffectiveCaptureHz(8, false, false, false, 0, true, "NAV", "SC_Default", 0.5, 50.0, null),
                    "User target Hz < 10 in NAV must not be raised");

                // Burst triggers -> 30 Hz (or baseTargetHz)
                AssertEqual(30, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, false, "NAV", "SC_Default", 0.0, 0.0, null),
                    "OCR-only mode (gRPC disconnected) must burst at TargetHz (30 Hz)");
                AssertEqual(30, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "SCM", "SC_Default", 0.5, 50.0, null),
                    "MasterMode SCM must burst at 30 Hz");
                AssertEqual(30, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "MASTER_MODE_SCM", "SC_Default", 0.5, 50.0, null),
                    "Enum MASTER_MODE_SCM must burst at 30 Hz");

                string[] burstModes = new string[]
                {
                    "EA_ClassicRace",
                    "EA_Elimination",
                    "EA_BattleRoyale",
                    "EA_SquadronBattle",
                    "EA_FreeFlight"
                };
                for (int i = 0; i < burstModes.Length; i++)
                {
                    AssertEqual(30, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "NAV", burstModes[i], 0.5, 50.0, null),
                        "High-tempo mode " + burstModes[i] + " must burst at 30 Hz");
                }

                AssertEqual(30, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "NAV", "SC_Default", 2.5, 50.0, null),
                    "GCurrent >= 2.5 must burst at 30 Hz");
                AssertEqual(10, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "NAV", "SC_Default", 1.0, 300.1, null),
                    "Speed > 300 m/s in NAV must NOT burst above 10 Hz");
                AssertEqual(30, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "", "SC_Default", 1.0, 300.1, null),
                    "Speed > 300 m/s outside NAV/QT must burst at 30 Hz");
                AssertEqual(30, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "NAV", "SC_Default", 1.0, 50.0, 4999.0),
                    "Recent combat (< 5 s) must burst at 30 Hz");

                // Stateful CaptureScheduler transitions
                CaptureScheduler sched = new CaptureScheduler();
                sched.UpdateContext(false, false, true, "NAV", "SC_Default", 0.8, 120.0, false, 1000.0);
                AssertEqual(10, sched.GetEffectiveHz(30, false, 1000.0), "Stateful calm NAV cruise -> 10 Hz");
                sched.UpdateContext(false, false, true, "NAV", "SC_Default", 0.8, 120.0, true, 2000.0);
                AssertEqual(30, sched.GetEffectiveHz(30, false, 6500.0), "Combat event active at +4.5 s -> 30 Hz");
                AssertEqual(10, sched.GetEffectiveHz(30, false, 7001.0), "Combat window expired at +5.001 s in NAV -> 10 Hz");
                sched.RecordOcrUsability(false);
                sched.RecordOcrUsability(false);
                sched.RecordOcrUsability(false);
                AssertEqual(4, sched.GetEffectiveHz(30, false, 7100.0), "3 empty OCR frames -> 4 Hz");
                sched.RecordOcrUsability(true);
                AssertEqual(10, sched.GetEffectiveHz(30, false, 7200.0), "Usable OCR resets backoff to 10 Hz in NAV");
            });

            ctx.Run("V070.ContextLayoutCacheSeatedOnFootCycle", delegate()
            {
                ContextLayoutCache cache = new ContextLayoutCache();
                ContextLayoutKey seatedKey = new ContextLayoutKey(730, 475, "SC_Default", "ACTOR_LOCOMOTION_STATE_SEATED", true);
                ContextLayoutKey onFootKey = new ContextLayoutKey(730, 475, "SC_Default", "ACTOR_LOCOMOTION_STATE_ON_FOOT", false);

                ContextLayoutEntry seatedEntry = new ContextLayoutEntry
                {
                    ImgW = 730,
                    ImgH = 475,
                    RowCount = 12,
                    ClientRowIdx = 0,
                    CamDirRowIdx = 1,
                    ShipZoneRowIdx = 2,
                    PlanetZoneRowIdx = 3,
                    SolarOrRootRowIdx = 4,
                    CamPosRowIdx = 8,
                    RadiusRowIdx = 9,
                    Pitch = 14.0,
                    RowCropStartX = new int[] { 12, 14, 18 },
                    RowCropEndX = new int[] { 620, 610, 640 },
                    HasBottomAnchor = true,
                    HasLowestBottomAnchor = true,
                    AnchorMinLeftPx = 12,
                    AnchorMaxBottomY = 340.0,
                    LastUpdatedMs = 1000L
                };
                ContextLayoutEntry onFootEntry = new ContextLayoutEntry
                {
                    ImgW = 730,
                    ImgH = 475,
                    RowCount = 9,
                    ClientRowIdx = 0,
                    CamDirRowIdx = 1,
                    ShipZoneRowIdx = -1,
                    PlanetZoneRowIdx = -1,
                    SolarOrRootRowIdx = 2,
                    CamPosRowIdx = 6,
                    RadiusRowIdx = -1,
                    Pitch = 14.0,
                    HasBottomAnchor = false,
                    LastUpdatedMs = 2000L
                };

                cache.Set(seatedKey, seatedEntry);
                cache.Set(onFootKey, onFootEntry);
                AssertEqual(2, cache.Count, "Both SEATED and ON_FOOT layouts cached");

                // Case-insensitive lookup + clone isolation
                ContextLayoutKey seatedLookup = new ContextLayoutKey(730, 475, " sc_default ", "actor_locomotion_state_seated", true);
                ContextLayoutEntry restoredSeated;
                AssertTrue(cache.TryGet(seatedLookup, out restoredSeated), "SEATED entry must be restored instantly");
                AssertEqual(2, restoredSeated.ShipZoneRowIdx, "SEATED ShipZoneRowIdx preserved");
                AssertEqual(3, restoredSeated.PlanetZoneRowIdx, "SEATED PlanetZoneRowIdx preserved");
                AssertEqual(8, restoredSeated.CamPosRowIdx, "SEATED CamPosRowIdx preserved");
                AssertEqual(9, restoredSeated.RadiusRowIdx, "SEATED RadiusRowIdx preserved");
                AssertEqual(12, restoredSeated.RowCropStartX[0], "RowCropStartX preserved");

                // Transition to ON_FOOT and back to SEATED without losing row indices
                ContextLayoutEntry restoredFoot;
                AssertTrue(cache.TryGet(onFootKey, out restoredFoot), "ON_FOOT entry must be restored instantly");
                AssertEqual(-1, restoredFoot.ShipZoneRowIdx, "ON_FOOT has no ship zone row");
                AssertEqual(6, restoredFoot.CamPosRowIdx, "ON_FOOT CamPosRowIdx preserved");

                ContextLayoutEntry restoredSeatedAgain;
                AssertTrue(cache.TryGet(seatedKey, out restoredSeatedAgain), "Second SEATED restore must succeed with 0 frame loss");
                AssertEqual(8, restoredSeatedAgain.CamPosRowIdx, "Second SEATED CamPosRowIdx unchanged");
                AssertEqual(640, restoredSeatedAgain.RowCropEndX[2], "Second SEATED RowCropEndX unchanged");

                // Verify MiniCnnOcrEngine preserves LayoutCache across ResetAtlasCache()
                string modelPath = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v4.bin");
                if (File.Exists(modelPath))
                {
                    using (MiniCnnOcrEngine cnn = new MiniCnnOcrEngine(modelPath, "en-US", true))
                    {
                        AssertTrue(cnn != null, "MiniCnnOcrEngine must load");
                        cnn.LayoutCache.Set(seatedKey, seatedEntry);
                        cnn.ResetAtlasCache();
                        AssertEqual(1, cnn.LayoutCache.Count, "ResetAtlasCache must preserve ContextLayoutCache entries");
                    }
                }
            });

            ctx.Run("V070.RegionAutoTrackerStableEnvelopeAndVirtualBounds", delegate()
            {
                Rectangle mon1080 = new Rectangle(0, 0, 1920, 1080);
                Rectangle mon2 = new Rectangle(1920, 0, 1920, 1080);
                CaptureRegionConfig env = RegionAutoTracker.ComputeStableTopRightEnvelope(mon1080);
                AssertEqual(1920, env.X + env.Width, "Envelope anchored to right edge of monitor");
                AssertEqual(0, env.Y, "Envelope anchored to top edge of monitor");
                AssertTrue(env.Width >= 700 && env.Width <= 780, "1080p envelope width ~38% W, got " + env.Width);
                AssertTrue(env.Height >= 450 && env.Height <= 500, "1080p envelope height ~44% H, got " + env.Height);

                RegionAutoTracker tracker = new RegionAutoTracker();
                int adjustedEvents = 0;
                tracker.Configure(new Rectangle[] { mon1080, mon2 }, env, true, delegate(CaptureRegionConfig r) { adjustedEvents++; });
                int origW = tracker.ActiveRegion.Width;
                int origH = tracker.ActiveRegion.Height;

                // Full usable diagnostic updates VirtualContentBounds WITHOUT shrinking physical envelope
                DisplayInfoSnapshot fullSnap = new DisplayInfoSnapshot
                {
                    WorldPosM = new Vec3(100, 200, 300),
                    CamDir = new Vec3(10, 20, 30),
                    Planet = "OOC_Stanton_2a_Cellin",
                    RadiusM = 260000.0
                };
                OcrGridDiagnostic fullDiag = new OcrGridDiagnostic
                {
                    ImgW = origW,
                    ImgH = origH,
                    Pitch = 14.0,
                    AnchorMinLeftPx = 180,
                    AnchorMaxBottomY = 320.0,
                    HasBottomAnchor = true,
                    HasLowestBottomAnchor = true,
                    FullScanCount = 1
                };
                RegionUpdateResult r1 = tracker.UpdateFromOcrDiagnostic(fullSnap, fullDiag, 5000.0, "GAME_STATE_IN_GAME", "SC_Default", "ACTOR_LOCOMOTION_STATE_SEATED", false, false, false);
                AssertTrue(!r1.RegionChanged, "Normal frame must NOT resize physical DIB envelope");
                AssertEqual(origW, tracker.ActiveRegion.Width, "Physical width unchanged");
                AssertEqual(origH, tracker.ActiveRegion.Height, "Physical height unchanged");
                AssertTrue(tracker.HasVirtualContentBounds && !r1.VirtualContentBounds.IsEmpty, "VirtualContentBounds must be computed");
                AssertTrue(r1.VirtualContentBounds.Width < origW, "VirtualContentBounds width tightly fits content inside envelope");
                AssertTrue(r1.VirtualContentBounds.Height < origH, "VirtualContentBounds height tightly fits content inside envelope");

                // LEAVE_SEAT transition + top-only OCR frames must NEVER destructively shrink envelope
                OcrGridDiagnostic topOnlyDiag = new OcrGridDiagnostic
                {
                    ImgW = origW,
                    ImgH = origH,
                    Pitch = 14.0,
                    AnchorMinLeftPx = 240,
                    AnchorMaxBottomY = 220.0,
                    HasBottomAnchor = false,
                    FullScanCount = 2
                };
                DisplayInfoSnapshot topOnlySnap = new DisplayInfoSnapshot { CamDir = new Vec3(1, 2, 3) };
                RegionUpdateResult rLeave = tracker.UpdateFromOcrDiagnostic(topOnlySnap, topOnlyDiag, 6000.0, "GAME_STATE_IN_GAME", "SC_Default", "ACTOR_LOCOMOTION_STATE_ON_FOOT", false, true, false);
                RegionUpdateResult rAfter = tracker.UpdateFromOcrDiagnostic(topOnlySnap, topOnlyDiag, 10000.0, "GAME_STATE_IN_GAME", "SC_Default", "ACTOR_LOCOMOTION_STATE_ON_FOOT", false, false, false);
                AssertTrue(!rLeave.RegionChanged && !rAfter.RegionChanged, "LEAVE_SEAT / top-only must NEVER shrink envelope");
                AssertEqual(origW, tracker.ActiveRegion.Width, "Width preserved after LEAVE_SEAT");
                AssertEqual(origH, tracker.ActiveRegion.Height, "Height preserved after LEAVE_SEAT");
                AssertEqual(0, adjustedEvents, "Zero unnecessary resize callbacks");

                // Multi-monitor loss > 2.5 s requests monitor scan
                DisplayInfoSnapshot emptySnap = new DisplayInfoSnapshot();
                RegionUpdateResult rLoss = tracker.UpdateFromOcrDiagnostic(emptySnap, topOnlyDiag, 13000.0, "GAME_STATE_IN_GAME", "SC_Default", "ACTOR_LOCOMOTION_STATE_ON_FOOT", false, false, false);
                AssertTrue(rLoss.NeedsMonitorScan && rLoss.MonitorScanTargets != null && rLoss.MonitorScanTargets.Length == 2,
                    "Multi-monitor OCR loss > 2.5 s must trigger monitor scan");
            });

            ctx.Run("V070.GrpcTestResultExtractsInGameState", delegate()
            {
                const string pass = "test-ingame-pass";
                using (MockH2Server inGameServer = new MockH2Server(pass, delegate(int idx)
                {
                    TelemetryStreamResponse r = new TelemetryStreamResponse();
                    r.Header = new FrameHeader { Sequence = (ulong)(idx + 1) };
                    r.Game = new GameFrame { State = GameState.InGame, MenuOpen = false };
                    return r;
                }, null, 20))
                {
                    GrpcTestResult res = GrpcTelemetryMonitor.TestConnection("127.0.0.1", inGameServer.Port, pass, 3000);
                    AssertTrue(res.Success, "InGame server connection must succeed");
                    AssertTrue(res.GameState == "GAME_STATE_IN_GAME", "Expected GAME_STATE_IN_GAME, got " + res.GameState);
                    AssertTrue(res.MenuOpen.HasValue && !res.MenuOpen.Value, "Expected MenuOpen=false");
                    AssertTrue(res.IsInGame, "Expected IsInGame=true when IN_GAME and MenuOpen=false");
                }

                using (MockH2Server menuServer = new MockH2Server(pass, delegate(int idx)
                {
                    TelemetryStreamResponse r = new TelemetryStreamResponse();
                    r.Header = new FrameHeader { Sequence = (ulong)(idx + 1) };
                    r.Game = new GameFrame { State = GameState.InGame, MenuOpen = true };
                    return r;
                }, null, 20))
                {
                    GrpcTestResult res = GrpcTelemetryMonitor.TestConnection("127.0.0.1", menuServer.Port, pass, 3000);
                    AssertTrue(res.Success, "MenuOpen server connection must succeed");
                    AssertTrue(res.GameState == "GAME_STATE_IN_GAME", "Expected GAME_STATE_IN_GAME with menu open");
                    AssertTrue(res.MenuOpen.HasValue && res.MenuOpen.Value, "Expected MenuOpen=true");
                    AssertTrue(!res.IsInGame, "Expected IsInGame=false when MenuOpen=true");
                }

                using (MockH2Server frontEndServer = new MockH2Server(pass, delegate(int idx)
                {
                    TelemetryStreamResponse r = new TelemetryStreamResponse();
                    r.Header = new FrameHeader { Sequence = (ulong)(idx + 1) };
                    r.Game = new GameFrame { State = GameState.FrontEnd, MenuOpen = true };
                    return r;
                }, null, 20))
                {
                    GrpcTestResult res = GrpcTelemetryMonitor.TestConnection("127.0.0.1", frontEndServer.Port, pass, 3000);
                    AssertTrue(res.Success, "FrontEnd server connection must succeed");
                    AssertTrue(res.GameState == "GAME_STATE_FRONT_END", "Expected GAME_STATE_FRONT_END");
                    AssertTrue(!res.IsInGame, "Expected IsInGame=false in FrontEnd");
                }
            });

            ctx.Run("V070.AutoRecordManualStopSuppressionAndRearm", delegate()
            {
                DateTime t0 = new DateTime(2026, 12, 24, 18, 0, 0, DateTimeKind.Utc);
                using (AutoRecordController ctrl = new AutoRecordController())
                {
                    ctrl.SetLanguage("en");
                    ctrl.RequiredHitStreak = 2;
                    ctrl.OutOfGameRearmSeconds = 15.0;

                    int startCount = 0;
                    string lastToast = string.Empty;
                    ctrl.StartRequested += delegate(CaptureRegionConfig _) { startCount++; };
                    ctrl.StatusToast += delegate(string msg) { lastToast = msg ?? string.Empty; };

                    PipelineSnapshot inGameSnap = new PipelineSnapshot
                    {
                        LatestFrame = new UnifiedTelemetryFrame
                        {
                            Game = new GameSection { State = "GAME_STATE_IN_GAME", MenuOpen = false }
                        }
                    };
                    PipelineSnapshot menuSnap = new PipelineSnapshot
                    {
                        LatestFrame = new UnifiedTelemetryFrame
                        {
                            Game = new GameSection { State = "GAME_STATE_FRONT_END", MenuOpen = true }
                        }
                    };

                    // 1) Normal auto-start after 2 consecutive hits
                    ctrl.Tick(inGameSnap, false, true, t0);
                    AssertEqual(0, startCount, "First hit should not start");
                    ctrl.Tick(inGameSnap, false, true, t0.AddSeconds(1));
                    AssertEqual(1, startCount, "Second hit should auto-start");
                    AssertTrue(ctrl.StartedByAutoRecord, "StartedByAutoRecord must be true");

                    // 2) Manual stop suppresses restart even on repeated IN_GAME hits
                    ctrl.NotifyManualStop();
                    AssertTrue(ctrl.ManualStopSuppressed, "ManualStopSuppressed must be true after NotifyManualStop");
                    AssertTrue(!ctrl.StartedByAutoRecord, "StartedByAutoRecord must be false after NotifyManualStop");
                    AssertTrue(!string.IsNullOrEmpty(lastToast), "Manual stop must emit StatusToast");

                    ctrl.HandleStandbyProbeResult(true, null, t0.AddSeconds(2));
                    ctrl.HandleStandbyProbeResult(true, null, t0.AddSeconds(3));
                    ctrl.HandleStandbyProbeResult(true, null, t0.AddSeconds(4));
                    AssertEqual(1, startCount, "Manual stop must suppress auto-restart while IN_GAME");

                    // 3) Brief out-of-game (< 15 s) then back IN_GAME must NOT rearm
                    ctrl.HandleStandbyProbeResult(false, null, t0.AddSeconds(5));
                    ctrl.HandleStandbyProbeResult(false, null, t0.AddSeconds(19)); // 14 s elapsed
                    AssertTrue(ctrl.ManualStopSuppressed, "Must remain suppressed before 15 s out-of-game");
                    ctrl.HandleStandbyProbeResult(true, null, t0.AddSeconds(19.5)); // resets absence timer
                    ctrl.HandleStandbyProbeResult(false, null, t0.AddSeconds(20));
                    ctrl.HandleStandbyProbeResult(false, null, t0.AddSeconds(34)); // 14 s elapsed again
                    AssertTrue(ctrl.ManualStopSuppressed, "Absence timer reset by IN_GAME hit");

                    // 4) Sustained out-of-game (>= 15 s) rearms auto-record
                    ctrl.HandleStandbyProbeResult(false, null, t0.AddSeconds(35)); // 15 s elapsed
                    AssertTrue(!ctrl.ManualStopSuppressed, "Must rearm after >= 15 s out-of-game");
                    ctrl.Tick(inGameSnap, false, true, t0.AddSeconds(36));
                    ctrl.Tick(inGameSnap, false, true, t0.AddSeconds(37));
                    AssertEqual(2, startCount, "Should auto-start again after out-of-game rearm");

                    // 5) NotifyManualStart rearms suppression immediately
                    ctrl.NotifyManualStop();
                    AssertTrue(ctrl.ManualStopSuppressed, "Suppressed again");
                    ctrl.NotifyManualStart();
                    AssertTrue(!ctrl.ManualStopSuppressed, "NotifyManualStart must clear ManualStopSuppressed");
                    ctrl.Tick(inGameSnap, false, true, t0.AddSeconds(38));
                    ctrl.Tick(inGameSnap, false, true, t0.AddSeconds(39));
                    AssertEqual(3, startCount, "Should auto-start after NotifyManualStart rearm");

                    // 6) Toggle AutoRecordOnInGame false -> true rearms suppression
                    ctrl.NotifyManualStop();
                    AssertTrue(ctrl.ManualStopSuppressed, "Suppressed before toggle");
                    ctrl.Tick(menuSnap, false, false, t0.AddSeconds(40));
                    AssertTrue(!ctrl.ManualStopSuppressed, "Disabling AutoRecordOnInGame clears suppression");
                    ctrl.Tick(inGameSnap, false, true, t0.AddSeconds(41));
                    ctrl.Tick(inGameSnap, false, true, t0.AddSeconds(42));
                    AssertEqual(4, startCount, "Should auto-start after toggle off/on");
                }
            });

            ctx.Run("V070.AutoBookmarkDetectorOptInTriggersAndCooldown", delegate()
            {
                ClientConfig defCfg = new ClientConfig();
                AssertTrue(!defCfg.Output.AutoBookmarkCombatEvents, "AutoBookmarkCombatEvents must default to false");
                defCfg.Output.AutoBookmarkCombatEvents = true;
                ClientConfig rtCfg = ClientConfig.FromJsonObject(defCfg.ToJsonObject());
                AssertTrue(rtCfg.Output.AutoBookmarkCombatEvents, "AutoBookmarkCombatEvents must persist in JSON");

                AutoBookmarkDetector det = new AutoBookmarkDetector();
                UnifiedTelemetryFrame disabledFrame = new UnifiedTelemetryFrame();
                disabledFrame.CombatEvents.Add("MISSILE_INCOMING");
                disabledFrame.Movement.GCurrent = 12.0;
                disabledFrame.Events.Add("GAME_EVENT_TYPE_ACTOR_DEAD");
                det.ApplyToFrame(1000.0, disabledFrame, false);
                AssertEqual(1, disabledFrame.Events.Count, "Disabled AutoBookmark must not inject markers");

                // Initial shield < 0.25 without prior >= 0.25 must not trigger LOW_SHIELD
                UnifiedTelemetryFrame f0 = new UnifiedTelemetryFrame();
                f0.Vehicle.ShieldLevel = 0.15;
                det.ApplyToFrame(0.0, f0, true);
                AssertEqual(0, f0.Events.Count, "Initial low shield without transition must not trigger");

                // Recover to 0.40, then trigger all 4 categories
                UnifiedTelemetryFrame f1 = new UnifiedTelemetryFrame();
                f1.Vehicle.ShieldLevel = 0.40;
                f1.Movement.GCurrent = 7.9;
                det.ApplyToFrame(500.0, f1, true);
                AssertEqual(0, f1.Events.Count, "7.9 G and 0.40 shield must not trigger");

                UnifiedTelemetryFrame f2 = new UnifiedTelemetryFrame();
                f2.CombatEvents.Add("MISSILE_INCOMING");
                f2.Vehicle.ShieldLevel = 0.20;
                f2.Movement.GCurrent = 8.0;
                f2.Events.Add("GAME_EVENT_TYPE_ACTOR_DOWNED");
                det.ApplyToFrame(1000.0, f2, true);
                AssertTrue(f2.Events.Contains("AUTO_BOOKMARK:MISSILE_INCOMING"), "Expected MISSILE_INCOMING bookmark");
                AssertTrue(f2.Events.Contains("AUTO_BOOKMARK:LOW_SHIELD"), "Expected LOW_SHIELD bookmark");
                AssertTrue(f2.Events.Contains("AUTO_BOOKMARK:HIGH_G"), "Expected HIGH_G bookmark");
                AssertTrue(f2.Events.Contains("AUTO_BOOKMARK:ACTOR_DOWNED"), "Expected ACTOR_DOWNED bookmark");

                // ACTOR_DEAD is independent from ACTOR_DOWNED; others suppressed inside 10 s cooldown
                UnifiedTelemetryFrame f3 = new UnifiedTelemetryFrame();
                f3.CombatEvents.Add("MISSILE_INCOMING");
                f3.Vehicle.ShieldLevel = 0.50;
                f3.Movement.GCurrent = 9.5;
                f3.Events.Add("GAME_EVENT_TYPE_ACTOR_DEAD");
                det.ApplyToFrame(6000.0, f3, true);
                AssertTrue(!f3.Events.Contains("AUTO_BOOKMARK:MISSILE_INCOMING"), "MISSILE_INCOMING must be debounced at +5s");
                AssertTrue(!f3.Events.Contains("AUTO_BOOKMARK:HIGH_G"), "HIGH_G must be debounced at +5s");
                AssertTrue(f3.Events.Contains("AUTO_BOOKMARK:ACTOR_DEAD"), "ACTOR_DEAD must fire independently");

                // Shield drop inside 10 s cooldown suppressed
                UnifiedTelemetryFrame f4 = new UnifiedTelemetryFrame();
                f4.Vehicle.ShieldLevel = 0.10;
                det.ApplyToFrame(9000.0, f4, true);
                AssertTrue(!f4.Events.Contains("AUTO_BOOKMARK:LOW_SHIELD"), "LOW_SHIELD must be debounced at +8s");

                // At +10 s cooldown expired: MISSILE_INCOMING and LOW_SHIELD fire again (after recovery)
                UnifiedTelemetryFrame f5 = new UnifiedTelemetryFrame();
                f5.Vehicle.ShieldLevel = 0.30;
                det.ApplyToFrame(10500.0, f5, true);
                UnifiedTelemetryFrame f6 = new UnifiedTelemetryFrame();
                f6.CombatEvents.Add("MISSILE_INCOMING");
                f6.Vehicle.ShieldLevel = 0.24;
                det.ApplyToFrame(11000.0, f6, true);
                AssertTrue(f6.Events.Contains("AUTO_BOOKMARK:MISSILE_INCOMING"), "MISSILE_INCOMING fires after 10s");
                AssertTrue(f6.Events.Contains("AUTO_BOOKMARK:LOW_SHIELD"), "LOW_SHIELD fires after 10s");
            });

            ctx.Run("V070a.DisplayInfoParserRejectsNoisyFpsZonesAndInvalidLocations", delegate()
            {
                string[] badLocs = new string[]
                {
                    "Current player location: INVALI0D-1OCATION IDr",
                    "Current player location: INVALIU LOCATION ID",
                    "Current player location: INyVALID L0CAriUN ID",
                    "Current player location: NVALID LOCATION ID"
                };
                for (int i = 0; i < badLocs.Length; i++)
                {
                    DisplayInfoSnapshot s = DisplayInfoParser.ParseLines(new string[] { badLocs[i] });
                    AssertTrue(string.IsNullOrEmpty(s.CurrentLocation), "Should reject invalid location: " + badLocs[i] + " got=" + s.CurrentLocation);
                }

                string[] rootNoise = new string[]
                {
                    "Zone: -oot Pos: 12.50m 4.20m 1.10m",
                    "Zone: ARoot Pos: 12.50m 4.20m 1.10m"
                };
                for (int i = 0; i < rootNoise.Length; i++)
                {
                    DisplayInfoSnapshot s = DisplayInfoParser.ParseLines(new string[] { rootNoise[i] });
                    AssertTrue(string.IsNullOrEmpty(s.ShipZone), "Root noise must not become ShipZone: " + rootNoise[i] + " got=" + s.ShipZone);
                }

                DisplayInfoSnapshot sol = DisplayInfoParser.ParseLines(new string[] { "Zone: 4 mSolarSystem Pos: 12.50m 4.20m 1.10m" });
                AssertTrue(string.IsNullOrEmpty(sol.ShipZone), "4 mSolarSystem must not become ShipZone, got=" + sol.ShipZone);
                AssertTrue(sol.SolarPosM != null, "4 mSolarSystem must parse as SolarPosM");

                DisplayInfoSnapshot gib = DisplayInfoParser.ParseLines(new string[] { "Zone: r.POQm Pos: 12.50m 4.20m 1.10m" });
                AssertTrue(string.IsNullOrEmpty(gib.ShipZone), "r.POQm must not become ShipZone, got=" + gib.ShipZone);
            });

            ctx.Run("V070b.RoiPixelHasherSimdDuplicateAndTimeout", delegate()
            {
                byte[] bufA = new byte[64 * 16 * 4];
                for (int i = 0; i < bufA.Length; i++) bufA[i] = (byte)((i * 37) & 0xFF);
                byte[] bufB = (byte[])bufA.Clone();
                ulong hA = RoiPixelHasher.ComputeHash64(bufA, 64, 16);
                ulong hB = RoiPixelHasher.ComputeHash64(bufB, 64, 16);
                AssertTrue(hA != 0UL && hA == hB, "Identical ROI buffers must produce identical 64-bit hash");

                // Single-byte change (e.g. UniverseTime / FPS pixel on stationary player) must invalidate duplicate hash
                bufB[bufB.Length - 1] ^= 0x01;
                ulong hC = RoiPixelHasher.ComputeHash64(bufB, 64, 16);
                AssertTrue(hC != hA, "Single-byte pixel change must alter ROI hash");

                // Different dimensions with same byte array length must produce distinct hashes
                ulong hD = RoiPixelHasher.ComputeHash64(bufA, 32, 32);
                AssertTrue(hD != hA, "Dimension change must alter ROI hash");

                // Duplicate snapshot clone preserves baseline and marks IsDuplicatePixelFrame
                DisplayInfoSnapshot orig = new DisplayInfoSnapshot { WorldFrame = "PLANET_FIXED", WorldPosM = new Vec3(10, 20, 30), CamDir = new Vec3(1, 2, 3) };
                DisplayInfoSnapshot dup = orig.CloneSnapshot(true);
                AssertTrue(dup.IsDuplicatePixelFrame && dup.WorldPosM.X == 10 && dup.CamDir.Z == 3, "CloneSnapshot must mark duplicate and copy fields");
                AssertTrue(!orig.IsDuplicatePixelFrame, "Original snapshot must remain non-duplicate");
                AssertTrue(OcrWorkerPool.DuplicatePixelTimeoutMs == 400.0, "Duplicate timeout must be 400 ms");
            });

            ctx.Run("V070b.CamDirCtcModulo360SignRecoveryAndDynamicThreshold", delegate()
            {
                // Modulo-360° wrap distance: +179 vs -179 is 2 deg, never a false flip!
                double wrapDist = CamDirCtcRescue.WrapDeltaDeg360(179.0, -179.0);
                AssertTrue(Math.Abs(wrapDist - 2.0) < 0.001, "Expected 2 deg wrap distance, got " + wrapDist);
                AssertTrue(!CamDirCtcRescue.IsSuspiciousCamDir(new Vec3(-179.0, 2.0, 0.0), new Vec3(179.0, 2.0, 0.0), 0.05),
                    "+179 -> -179 must not trigger glitch retry");

                // Dynamic angular threshold: max(35, 300 * dt)
                AssertTrue(Math.Abs(CamDirCtcRescue.ComputeDynamicGlitchThresholdDeg(0.033) - 35.0) < 0.01, "At 30 Hz threshold=35 deg");
                AssertTrue(Math.Abs(CamDirCtcRescue.ComputeDynamicGlitchThresholdDeg(0.20) - 60.0) < 0.01, "At dt=0.20s threshold=60 deg");

                // Near-zero {0,0,0} spike while airborne is suspicious
                AssertTrue(CamDirCtcRescue.IsSuspiciousCamDir(new Vec3(0, 0, 0), new Vec3(114, 30, 121), 0.05),
                    "Airborne {0,0,0} spike must be flagged suspicious");

                // CTC weak-minus logit recovery: '+52 4 11' with prior '(-56, 4, 11)' and weak '-' logit recovers -52
                string modelPath = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v4.bin");
                if (File.Exists(modelPath))
                {
                    MiniCnnModel model = MiniCnnModel.Load(modelPath);
                    int outT = 20;
                    float[] logits = new float[model.NumClasses * outT];
                    int minusIdx = model.Chars.IndexOf('-') + 1;
                    // Put a weak '-' token beaten narrowly by blank at t=4
                    for (int t = 0; t < outT; t++) logits[t] = 5.0f;
                    logits[minusIdx * outT + 4] = 2.0f;
                    Vec3 recovered = CamDirCtcRescue.TryRecoverSignFromCtc(
                        "CamDir: 52 4 11", null, logits, outT, model, new Vec3(-56, 4, 11), 0.05, null);
                    AssertTrue(recovered != null && Math.Abs(recovered.X - (-52.0)) < 0.01,
                        "Expected dropped minus recovery to -52, got " + (recovered != null ? recovered.X.ToString() : "null"));
                }
            });

            ctx.Run("V070b.StaticFieldConsensusVotesGreg94220AndClio", delegate()
            {
                StaticFieldConsensus sc = new StaticFieldConsensus();
                string[] names = new string[] { "dreg34220", "Greg34220", "Greg94220", "dreg94220", "Greg94220" };
                string finalName = null;
                for (int i = 0; i < names.Length; i++) finalName = sc.StabilizePlayerName(names[i], null);
                AssertTrue(finalName == "Greg94220", "Expected majority consensus Greg94220, got " + finalName);

                // gRPC authoritative name always overrides OCR votes
                string grpcWin = sc.StabilizePlayerName("dreg34220", "Greg94220");
                AssertTrue(grpcWin == "Greg94220", "gRPC player name must win immediately");

                // Planet consensus cleans 00C/O0C noise and switches after 3 consecutive distinct planet readings
                string p1 = sc.StabilizePlanet("00C_Stanton_4b_Clio");
                p1 = sc.StabilizePlanet("OOC_Stanton_4b_Clio");
                p1 = sc.StabilizePlanet("O0C_Stanton_4b_Clio");
                p1 = sc.StabilizePlanet("OOC_Stanton_4b_Clio");
                p1 = sc.StabilizePlanet("OOC_Stanton_4b_Clio");
                AssertTrue(p1 == "OOC_Stanton_4b_Clio", "Expected Clio consensus OOC_Stanton_4b_Clio, got " + p1);
                string pTransient = sc.StabilizePlanet("OOC_Stanton_4a_Calliope");
                AssertTrue(pTransient == "OOC_Stanton_4b_Clio", "Single transient planet must not switch");
                sc.StabilizePlanet("OOC_Stanton_4a_Calliope");
                string pSwitched = sc.StabilizePlanet("OOC_Stanton_4a_Calliope");
                AssertTrue(pSwitched == "OOC_Stanton_4a_Calliope", "3 consecutive readings must switch planet");
            });

            ctx.Run("V070c.RowGridDetectorBrightSnowHdrAndUltrawide1600pShadow1", delegate()
            {
                string[] lines = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: -93 22 92 FOV: 71 Focal: 3.00 FStop: 64.0",
                    "Zone: AEGS_Gladius_200000140808 Pos: -0.01m 8.26m 0.31m",
                    "Zone: OOC_Stanton_4b_Clio Pos: -328.1102km -77.4730km -14.4272km",
                    "Zone: SolarSystem_200000000580 Pos: 22476400.1103km 37090942.6014km -14.4272km",
                    "Zone: Root Pos: 22476400.1103km 37090942.6014km -14.4272km",
                    "Current player location : Stanton4b",
                    "Planet:OOC_Stanton_4b_Clio (Load Complete)",
                    "CamPos Planet Zone: -328110.176853 -77472.972549 -14427.170282",
                    "Radius: 337170.000000 ElevationUnderCam: 227.906250 Altitude 43.189163"
                };

                // Washed HDR shadow on bright snow: black alpha=72 over RGB(232,236,240) -> sv ~ 166 (> 145)
                using (Bitmap bmpSnow = RenderBenchBitmap(730, 320, 8.5f, 14, 1, lines, Color.FromArgb(255, 232, 236, 240), false, 72))
                {
                    byte[] bgra = null;
                    bgra = BgraBitmapUtil.ExtractBgra(bmpSnow, ref bgra);
                    RowGridResult g = RowGridDetector.Detect(bgra, bmpSnow.Width, bmpSnow.Height, new RowGridBuffers(), 0.0);
                    AssertTrue(g.Centers.Length >= 8, "Washed-shadow HDR snow must detect >= 8 rows, got " + g.Centers.Length);
                    AssertTrue(Math.Abs(g.Pitch - 14.0) <= 2.0, "Snow HDR pitch ~14, got " + g.Pitch);
                }

                // Split-horizon (dark sky top, bright washed-shadow snow bottom)
                using (Bitmap bmpSplit = RenderBenchBitmap(730, 320, 8.5f, 14, 1, lines, Color.FromArgb(255, 230, 235, 240), true, 75))
                {
                    byte[] bgra = null;
                    bgra = BgraBitmapUtil.ExtractBgra(bmpSplit, ref bgra);
                    RowGridResult g = RowGridDetector.Detect(bgra, bmpSplit.Width, bmpSplit.Height, new RowGridBuffers(), 0.0);
                    AssertTrue(g.Centers.Length >= 8, "Split-horizon snow must detect >= 8 rows, got " + g.Centers.Length);
                }

                // 3840x1600 ultrawide ROI (width >= 1150) with shadowD=1 AND shadowD=2 must both detect clean pitch ~20
                using (Bitmap bmpUw1 = RenderBenchBitmap(1152, 704, 12.5f, 20, 1, lines, Color.FromArgb(255, 16, 22, 30), false, 255))
                using (Bitmap bmpUw2 = RenderBenchBitmap(1152, 704, 12.5f, 20, 2, lines, Color.FromArgb(255, 16, 22, 30), false, 255))
                {
                    byte[] b1 = null, b2 = null;
                    b1 = BgraBitmapUtil.ExtractBgra(bmpUw1, ref b1);
                    b2 = BgraBitmapUtil.ExtractBgra(bmpUw2, ref b2);
                    RowGridResult g1 = RowGridDetector.Detect(b1, bmpUw1.Width, bmpUw1.Height, new RowGridBuffers(), 0.0);
                    RowGridResult g2 = RowGridDetector.Detect(b2, bmpUw2.Width, bmpUw2.Height, new RowGridBuffers(), 0.0);
                    AssertTrue(g1.Centers.Length >= 8 && Math.Abs(g1.Pitch - 20.0) <= 2.0, "UW3840x1600 shadowD=1 pitch ~20, got " + g1.Pitch);
                    AssertTrue(g2.Centers.Length >= 8 && Math.Abs(g2.Pitch - 20.0) <= 2.0, "UW3840x1600 shadowD=2 pitch ~20, got " + g2.Pitch);
                }
            });

            ctx.Run("V070c.RegionAutoTrackerUltrawideGrowNegativeMultiMonitorAndGameWindowPriority", delegate()
            {
                // 2D auto-grow cap must exceed initial envelope in 1440p, 3440x1440, and 5120x1440
                Rectangle[] mons = new Rectangle[]
                {
                    new Rectangle(0, 0, 2560, 1440),
                    new Rectangle(0, 0, 3440, 1440),
                    new Rectangle(0, 0, 5120, 1440)
                };
                for (int i = 0; i < mons.Length; i++)
                {
                    CaptureRegionConfig env = RegionAutoTracker.ComputeStableTopRightEnvelope(mons[i]);
                    int cap = RegionAutoTracker.ComputeMaxAutoGrowWidth(mons[i], 18.0);
                    AssertTrue(cap > env.Width, "Auto-grow cap (" + cap + ") must exceed envelope (" + env.Width + ") on " + mons[i].Width + "x" + mons[i].Height);
                }

                // Legacy 2-arg overload preserved identically
                AssertEqual(702, RegionAutoTracker.ComputeMaxAutoGrowWidth(1920, 13.0), "Legacy 2-arg cap 1080p");

                // Negative-X left monitor must NOT clamp X to 0
                CaptureRegionConfig leftCur = new CaptureRegionConfig { X = -1000, Y = 0, Width = 800, Height = 400 };
                RegionDetectionResult leftDet = new RegionDetectionResult
                {
                    Success = true,
                    HasBottomPlanetBlock = true,
                    Region = new CaptureRegionConfig { X = -920, Y = 0, Width = 720, Height = 440 }
                };
                CaptureRegionConfig safeLeft;
                AssertTrue(RegionAutoTracker.ShouldAcceptBackgroundRegion(leftCur, leftDet, true, false, out safeLeft), "Negative-X BG update accepted");
                AssertTrue(safeLeft.X < 0 && safeLeft.X == -1000, "Negative-X must stay on left monitor (got " + safeLeft.X + ")");

                // Default 730x389 promoted to stable 1080p envelope (730x475)
                RegionAutoTracker tracker = new RegionAutoTracker();
                CaptureRegionConfig promoted = null;
                tracker.Configure(new Rectangle[] { new Rectangle(0, 0, 1920, 1080) }, new CaptureRegionConfig(), true, delegate(CaptureRegionConfig r) { promoted = r; });
                AssertTrue(promoted != null && promoted.Height >= 450, "Default 730x389 must promote to stable ~730x475 envelope on 1080p");

                // PrioritizeMonitorsForGameWindow: 16:9 windowed game centered on 32:9 ultrawide + secondary monitor
                Rectangle secMon = new Rectangle(-1920, 0, 1920, 1080);
                Rectangle uwMon = new Rectangle(0, 0, 5120, 1440);
                Rectangle win16x9 = new Rectangle(1280, 0, 2560, 1440);
                Rectangle[] prioritized = WgcWindowCaptureSource.PrioritizeMonitorsForGameWindow(new Rectangle[] { secMon, uwMon }, win16x9, true);
                AssertEqual(3, prioritized.Length, "Windowed game inserts gameBounds before containing monitor");
                AssertTrue(prioritized[0] == win16x9 && prioritized[1] == uwMon, "Windowed gameBounds first, containing monitor second");

                // WGC ROI border tolerance clamping
                int cx, cy;
                AssertTrue(WgcWindowCaptureSource.TryClampRoiToSurface(-4, -2, 600, 400, 1920, 1080, out cx, out cy) && cx == 0 && cy == 0, "Minor negative DWM overhang clamped to 0,0");
                AssertTrue(WgcWindowCaptureSource.TryClampRoiToSurface(1326, 0, 600, 400, 1920, 1080, out cx, out cy) && cx == 1320 && cy == 0, "Minor right overhang clamped inside surface");
                AssertTrue(!WgcWindowCaptureSource.TryClampRoiToSurface(1400, 0, 600, 400, 1920, 1080, out cx, out cy), "Large overhang rejected for GDI fallback");
            });

            ctx.Run("V070c.DecodeFullTargetRows22RowsAndQuickRowShiftProbe", delegate()
            {
                string modelPath = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v4.bin");
                if (!File.Exists(modelPath)) return;

                string[] acLines = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: -93 22 92 FOV: 71 Focal: 3.00 FStop: 64.0",
                    "Zone: AEGS_Gladius_200000140808 Pos: -0.01m 8.26m 0.31m",
                    "Zone: OOC_Stanton_4b_Clio Pos: -328.1102km -77.4730km -14.4272km",
                    "Zone: SolarSystem_200000000580 Pos: 22476400.1103km 37090942.6014km -14.4272km",
                    "Zone: Root Pos: 22476400.1103km 37090942.6014km -14.4272km",
                    "FPS 115.3 [73..125], - 8.7ms [8.5ms]",
                    "Phys: 0.0ms Stall: 0.0ms Event: 0.0ms",
                    "RL: entities: 60479, tick: 0.06ms, MTSync: 0.47ms",
                    "Working Set (OS): 10.36 GiB Committed (OS): 19.72 GiB",
                    "Render: MT: 8.6ms RT: 6.6ms GPU: 8.1ms",
                    "Graphics Renderer : Vulkan (FSR AA)",
                    "Current player location : Stanton4b",
                    "Planet:OOC_Stanton_4b_Clio (Load Complete)",
                    "CamPos Planet Zone: -328110.176853 -77472.972549 -14427.170282",
                    "Radius: 337170.000000 ElevationUnderCam: 227.906250 Altitude 43.189163"
                };

                // 22-row height (680x310 @ pitch 14): CamPos sits at row 14 (was inside 16..24 dead zone!)
                using (Bitmap bmpAc = RenderBenchBitmap(680, 310, 8.5f, 14, 1, acLines, Color.FromArgb(255, 16, 22, 30), false, 255))
                using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                {
                    byte[] bgra = null;
                    bgra = BgraBitmapUtil.ExtractBgra(bmpAc, ref bgra);
                    DisplayInfoSnapshot snap = engine.RecognizeSnapshot(bgra, bmpAc.Width, bmpAc.Height, null);
                    AssertTrue(snap != null && snap.WorldFrame == "PLANET_FIXED" && snap.WorldPosM != null, "22-row AC box must find CamPos Planet Zone");
                    AssertTrue(Math.Abs(snap.WorldPosM.X - (-328110.18)) < 2.0, "22-row AC CamPos.X accuracy");
                }

                // 4 Zone: -> 3 Zone: -> 4 Zone: transition must trigger QuickRowShiftResyncs with 0 extra FullScans
                List<string> ac3 = new List<string>(acLines);
                ac3.RemoveAt(2);
                using (Bitmap b4 = RenderBenchBitmap(730, 475, 8.5f, 14, 1, acLines, Color.FromArgb(255, 16, 22, 30), false, 255))
                using (Bitmap b3 = RenderBenchBitmap(730, 475, 8.5f, 14, 1, ac3.ToArray(), Color.FromArgb(255, 16, 22, 30), false, 255))
                using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                {
                    byte[] bgra4 = null, bgra3 = null;
                    bgra4 = BgraBitmapUtil.ExtractBgra(b4, ref bgra4);
                    bgra3 = BgraBitmapUtil.ExtractBgra(b3, ref bgra3);
                    engine.RecognizeSnapshot(bgra4, b4.Width, b4.Height, null);
                    long fs0 = engine.GetGridDiagnosticSnapshot().FullScanCount;
                    DisplayInfoSnapshot s3 = engine.RecognizeSnapshot(bgra3, b3.Width, b3.Height, null);
                    DisplayInfoSnapshot s4 = engine.RecognizeSnapshot(bgra4, b4.Width, b4.Height, null);
                    long fsDelta = engine.GetGridDiagnosticSnapshot().FullScanCount - fs0;
                    AssertTrue(s3.WorldFrame == "PLANET_FIXED" && s4.WorldFrame == "PLANET_FIXED", "Shifted frames keep PLANET_FIXED");
                    AssertEqual(0, (int)fsDelta, "Quick +/-1 shift must avoid full-scan");
                    AssertTrue(engine.QuickRowShiftResyncs >= 2, "Expected >= 2 QuickRowShiftResyncs, got " + engine.QuickRowShiftResyncs);
                }
            });

            ctx.Run("V070c.CtcNumericRescueMultiWeakPositionsAndPercentileBoost", delegate()
            {
                string modelPath = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v4.bin");
                if (!File.Exists(modelPath)) return;

                MiniCnnModel model = MiniCnnModel.Load(modelPath);
                string primary = "CamPos Planet Zone: 100.000000 200.000000 300.000000";
                // Valid CTC alignment: emit each char at t=2*i and <blank> (class 0) at t=2*i+1
                int outT = primary.Length * 2;
                float[] logits = new float[model.NumClasses * outT];
                for (int i = 0; i < primary.Length; i++)
                {
                    int ci = model.Chars.IndexOf(primary[i]) + 1;
                    logits[ci * outT + (i * 2)] = 8.0f;
                    logits[i * 2 + 1] = 8.0f; // blank separator
                }
                // Put two tight numeric Top-2 confusions: '1'->'4' at x[0] and '2'->'5' at y[0],
                // plus a distracting weak char inside the header ("Planet") that must be ignored!
                int posP = primary.IndexOf('P') * 2;
                logits[(model.Chars.IndexOf('R') + 1) * outT + posP] = 7.9f;
                int posX1 = primary.IndexOf("100") * 2;
                logits[(model.Chars.IndexOf('4') + 1) * outT + posX1] = 7.0f;
                int posY2 = primary.IndexOf("200") * 2;
                logits[(model.Chars.IndexOf('5') + 1) * outT + posY2] = 7.1f;

                DisplayInfoParseContext pctx = new DisplayInfoParseContext
                {
                    ExpectedWorldPosM = new Vec3(400.0, 500.0, 300.0),
                    MaxWorldStepM = 10.0
                };
                string rescued = CtcNumericRescue.TryRescueCoordLine(primary, logits, outT, model, pctx, true);
                AssertTrue(rescued != null && rescued.Contains("400.000000 500.000000 300.000000"),
                    "Expected multi-edit numeric rescue to 400 500 300, got '" + (rescued ?? "null") + "'");

                // Percentile p2/p98 stretch must trigger despite one isolated black outlier pixel
                int w = 200, h = 16;
                byte[] bgra = new byte[w * h * 4];
                for (int i = 0; i < w * h; i++)
                {
                    bgra[i * 4] = 190;
                    bgra[i * 4 + 1] = 190;
                    bgra[i * 4 + 2] = 190;
                    bgra[i * 4 + 3] = 255;
                }
                bgra[0] = 0; bgra[1] = 0; bgra[2] = 0; // isolated black pixel
                bgra[(w * h - 1) * 4] = 255; bgra[(w * h - 1) * 4 + 1] = 255; bgra[(w * h - 1) * 4 + 2] = 255;
                MiniCnnWorkspace ws = new MiniCnnWorkspace();
                int dstW = model.ExtractAndResizeStripRgbEnhanced(bgra, w, h, 8.0, 16, 0, w, true, ws);
                AssertTrue(dstW >= 16 && ws.InputChw[dstW / 2] < 0.15f,
                    "Percentile p2/p98 boost must stretch washed background despite isolated outlier pixels, got " + ws.InputChw[dstW / 2]);
            });

            ctx.Run("V070c.HighTempoFpsModesAndCamDirFlickThreshold", delegate()
            {
                string[] modes = new string[] { "EA_FPSGunGame", "StarMarine", "EA_PirateSwarm", "EA_VanduulSwarm", "EA_Control", "EA_TankRoyale" };
                for (int i = 0; i < modes.Length; i++)
                {
                    AssertEqual(30, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "NAV", modes[i], 0.5, 5.0, null),
                        "High-tempo mode " + modes[i] + " must burst at 30 Hz");
                }

                // 85-deg mouse flick over dt=200ms must be accepted immediately without freezing
                Vec3 last = new Vec3(0.0, 0.0, 0.0);
                double lastMs = 1000.0;
                Vec3 pending = null;
                int confirms = 0;
                int repairs = 0;
                bool glitch;
                Vec3 outDir = CamDirKinematicFilter.FilterStep(new Vec3(85.0, 0.0, 0.0), 1200.0, ref last, ref lastMs, ref pending, ref confirms, ref repairs, out glitch);
                AssertTrue(!glitch && Math.Abs(outDir.X - 85.0) < 0.01, "85-deg flick at dt=200ms must be accepted, got " + outDir.X);
            });

            ctx.Run("V070d.CtcNumericRescueLetterToDigitAndShipLocal", delegate()
            {
                string modelPath = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v4.bin");
                if (!File.Exists(modelPath)) return;
                MiniCnnModel model = MiniCnnModel.Load(modelPath);

                // 1) Letter-to-digit rescue inside CamPos ('S' -> '3') + missing '-'
                string camLine = "CamPos Planet Zone: 172S20.277767 159226.060390 179168.120878";
                int outT = camLine.Length * 2;
                float[] logits = new float[model.NumClasses * outT];
                for (int i = 0; i < camLine.Length; i++)
                {
                    int ci = model.Chars.IndexOf(camLine[i]) + 1;
                    logits[ci * outT + (i * 2)] = 8.0f;
                    logits[i * 2 + 1] = 8.0f;
                }
                int posS = camLine.IndexOf('S') * 2;
                logits[(model.Chars.IndexOf('3') + 1) * outT + posS] = 5.5f; // margin 2.5 < 4.0
                int blankBefore172 = camLine.IndexOf("172") * 2 - 1;
                logits[blankBefore172] = 6.0f;
                logits[(model.Chars.IndexOf('-') + 1) * outT + blankBefore172] = 2.5f; // margin 3.5 < 4.2 (with prior)
                DisplayInfoParseContext pctx = new DisplayInfoParseContext
                {
                    ExpectedWorldPosM = new Vec3(-172320.0, 159226.0, 179168.0),
                    MaxWorldStepM = 50.0
                };
                string rescued = CtcNumericRescue.TryRescueCoordLine(camLine, logits, outT, model, pctx, true);
                AssertTrue(rescued != null && rescued.Contains("-172320.277767"),
                    "Expected letter-to-digit + minus rescue, got '" + (rescued ?? "null") + "'");

                // 2) ShipLocal rescue ('0.0im' -> '0.01m')
                string shipLine = "Zone: ANVL_Hornet_F7A_Mk2_200000213292 Pos: 0.0im 5.16m 0.44m";
                int sOutT = shipLine.Length * 2;
                float[] sLogits = new float[model.NumClasses * sOutT];
                for (int i = 0; i < shipLine.Length; i++)
                {
                    int ci = model.Chars.IndexOf(shipLine[i]) + 1;
                    sLogits[ci * sOutT + (i * 2)] = 8.0f;
                    sLogits[i * 2 + 1] = 8.0f;
                }
                int posI = shipLine.IndexOf("0.0i") * 2 + 6;
                sLogits[(model.Chars.IndexOf('1') + 1) * sOutT + posI] = 5.0f; // margin 3.0 < 4.0
                string sRescued = CtcNumericRescue.TryRescueShipLocalLine(shipLine, sLogits, sOutT, model, pctx);
                AssertTrue(sRescued != null && sRescued.Contains("0.01m"),
                    "Expected ShipLocal '0.0im' -> '0.01m' rescue, got '" + (sRescued ?? "null") + "'");
            });

            ctx.Run("V070d.NoisyShipPrefixAndSeatedGrpcBypass", delegate()
            {
                AssertTrue(!DisplayInfoParser.IsNonShipLocalContainer("ANNVL_HOrnet F7A_Mk2_ 200000213292"), "ANNVL_HOrnet must be accepted as ship");
                AssertTrue(!DisplayInfoParser.IsNonShipLocalContainer("AEG5_Gladius 200000218507"), "AEG5_Gladius must be accepted as ship");
                AssertTrue(!DisplayInfoParser.IsNonShipLocalContainer("t_AEG5_0ladius 200000218507", true), "Seated gRPC vehicle bypasses space+entityId guard");
                AssertTrue(DisplayInfoParser.IsNonShipLocalContainer("t_AEG5_0ladius 200000218507", false), "Without seated gRPC vehicle, noisy prefix+space+entityId stays guarded");
                AssertTrue(DisplayInfoParser.IsNonShipLocalContainer("Hangar_LargeFront_Rest_Nyx 1008735624331", true), "Explicit Hangar stays non-ship even when seated");
                AssertTrue(DisplayInfoParser.IsNonShipLocalContainer("TransitCarriage_LevskiSmall 1018114298342", true), "Explicit TransitCarriage stays non-ship even when seated");
                AssertTrue(DisplayInfoParser.IsNonShipLocalContainer("drlct_habs_sm_Occu_02_a-007", true), "Explicit derelict hab stays non-ship even when seated");
            });

            ctx.Run("V070d.StaticFieldConsensusLevenshteinAndLocation", delegate()
            {
                StaticFieldConsensus sc = new StaticFieldConsensus();
                sc.StabilizePlanet("OOC_Stanton_2b_Daymar");
                sc.StabilizePlanet("OOC_Stanton_2b_Daymar");
                sc.StabilizePlanet("OOC_Stanton_2b_Daymar");
                sc.StabilizePlanet("OOC_Stanton_2b_Daymar");
                string kept = sc.StabilizePlanet("0O0C_Stanton_2b_Daymar"); // insertion dist=2 (would have been >4 under Hamming)
                AssertTrue(kept == "OOC_Stanton_2b_Daymar", "Insertion noise must stay in Daymar cluster, got " + kept);
                kept = sc.StabilizePlanet("O0OC_Stanton_2b_Daymar");
                kept = sc.StabilizePlanet("0O0C_Stanton_2b_Daymar");
                AssertTrue(kept == "OOC_Stanton_2b_Daymar", "3 insertion-noise frames must not wipe 4 clean Daymar votes, got " + kept);

                sc.StabilizeCurrentLocation("Ellis3");
                sc.StabilizeCurrentLocation("Ellis3");
                AssertTrue(sc.StabilizeCurrentLocation("Elli53") == "Ellis3", "Single noisy Ellis3 reading must keep Ellis3");
                AssertTrue(sc.StabilizeCurrentLocation("Stanton2b") == "Ellis3", "Single other location must not switch");
                AssertTrue(sc.StabilizeCurrentLocation("Stanton2b") == "Ellis3", "Second other location must not switch");
                AssertTrue(sc.StabilizeCurrentLocation("Stanton2b") == "Stanton2b", "3 consecutive readings must switch location");
            });

            ctx.Run("V071a.MiniCnnV4BinaryLoadAndForwardShape", delegate()
            {
                const int numClasses = 70;
                const string chars = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz-.:_()";
                int[] wLens = new int[] { 648, 10368, 432, 2304, 27648, 480, 9216, 480, 9216, 480, 9216, numClasses * 96 };
                int[] bLens = new int[] { 24, 48, 48, 48, 96, 96, 96, 96, 96, 96, 96, numClasses };
                string tmpBin = Path.Combine(Path.GetTempPath(), "apsil_test_v4_" + Guid.NewGuid().ToString("N") + ".bin");
                try
                {
                    using (FileStream fs = File.Create(tmpBin))
                    using (BinaryWriter bw = new BinaryWriter(fs, System.Text.Encoding.ASCII))
                    {
                        bw.Write(System.Text.Encoding.ASCII.GetBytes("SCCNN01\0"));
                        bw.Write((uint)4);           // version=4
                        bw.Write((uint)24);          // dstH=24
                        bw.Write((uint)numClasses);
                        bw.Write((uint)3);           // 3 dilated blocks
                        bw.Write((uint)chars.Length);
                        bw.Write(System.Text.Encoding.ASCII.GetBytes(chars));
                        bw.Write((uint)12);          // 12 folded layers
                        for (int i = 0; i < 12; i++)
                        {
                            bw.Write((uint)wLens[i]);
                            bw.Write((uint)bLens[i]);
                            for (int j = 0; j < wLens[i]; j++) bw.Write(((j % 11) - 5) * 0.002f);
                            for (int j = 0; j < bLens[i]; j++) bw.Write(0.01f);
                        }
                    }

                    MiniCnnModel m4 = MiniCnnModel.Load(tmpBin);
                    AssertEqual(4, m4.Version, "v4 header Version");
                    AssertEqual(24, m4.DstHeight, "v4 header DstHeight");
                    AssertEqual(3, m4.NumDilatedBlocks, "v4 header NumDilatedBlocks");

                    MiniCnnWorkspace ws = new MiniCnnWorkspace();
                    int w = 240, h = 64;
                    byte[] bgra = new byte[w * h * 4];
                    for (int i = 0; i < bgra.Length; i += 4)
                    {
                        bgra[i] = (byte)(i & 255);
                        bgra[i + 1] = (byte)((i * 3) & 255);
                        bgra[i + 2] = (byte)((i * 5) & 255);
                        bgra[i + 3] = 255;
                    }

                    // Test both bilinear path (stripH=18) and area-downscale path (stripH=32)
                    int[] stripHeights = new int[] { 18, 32 };
                    for (int s = 0; s < stripHeights.Length; s++)
                    {
                        int dstW = m4.ExtractAndResizeStripRgb(bgra, w, h, 32.0, stripHeights[s], ws);
                        AssertTrue((dstW & 1) == 0 && dstW >= 16, "v4 dstW even and >= 16");
                        int outT;
                        m4.Forward(ws.InputChw, dstW, ws, out outT);
                        AssertEqual(dstW >> 1, outT, "v4 outT == dstW/2");
                        int logitsCount = numClasses * outT;
                        for (int k = 0; k < logitsCount; k++)
                        {
                            float v = ws.Logits[k];
                            AssertTrue(!float.IsNaN(v) && !float.IsInfinity(v), "v4 logits must be finite");
                        }
                    }
                }
                finally
                {
                    if (File.Exists(tmpBin)) File.Delete(tmpBin);
                }
            });

            ctx.Run("V071b.ResolveModelPathPrefersV4WithV1Fallback", delegate()
            {
                string tmpRoot = Path.Combine(Path.GetTempPath(), "apsil_model_res_" + Guid.NewGuid().ToString("N"));
                string cfgDir = Path.Combine(tmpRoot, "config");
                string mdlDir = Path.Combine(tmpRoot, "models");
                Directory.CreateDirectory(cfgDir);
                Directory.CreateDirectory(mdlDir);
                try
                {
                    string cfgFile = Path.Combine(cfgDir, "client.local.json");
                    File.WriteAllText(cfgFile, "{}", new System.Text.UTF8Encoding(false));
                    string v1File = Path.Combine(mdlDir, "ocr_mini_cnn_v1.bin");
                    string v4File = Path.Combine(mdlDir, "ocr_mini_cnn_v4.bin");

                    File.WriteAllBytes(v1File, new byte[] { 1, 2, 3, 4 });
                    AssertTrue(string.Equals(Path.GetFullPath(v1File), Path.GetFullPath(ConfigStore.ResolveModelPath(cfgFile)), StringComparison.OrdinalIgnoreCase),
                        "Fallback to v1.bin when v4.bin is absent");

                    File.WriteAllBytes(v4File, new byte[] { 5, 6, 7, 8 });
                    AssertTrue(string.Equals(Path.GetFullPath(v4File), Path.GetFullPath(ConfigStore.ResolveModelPath(cfgFile)), StringComparison.OrdinalIgnoreCase),
                        "Prefer v4.bin when both v4.bin and v1.bin are present");
                }
                finally
                {
                    try { Directory.Delete(tmpRoot, true); } catch { }
                }
            });

            ctx.Run("V071c.StaticFieldConsensusNearMoonSwitchAndReset", delegate()
            {
                StaticFieldConsensus sc = new StaticFieldConsensus();
                sc.StabilizePlayerName(null, "skollatine");
                for (int i = 0; i < 20; i++) sc.StabilizeCurrentLocation("Stanton2b");
                AssertTrue(sc.StabilizeCurrentLocation("Stanton2b") == "Stanton2b", "Daymar location locked");

                // 5 readings of Stanton4b must NOT switch yet (threshold = 6)
                for (int i = 0; i < 5; i++)
                {
                    AssertTrue(sc.StabilizeCurrentLocation("Stanton4b") == "Stanton2b", "Stanton4b held before 6 consecutive readings");
                }
                // 6th consecutive exact reading switches cleanly!
                AssertTrue(sc.StabilizeCurrentLocation("Stanton4b") == "Stanton4b", "6th consecutive Stanton4b must switch consensus");

                // ResetLocationAndPlanet clears planet/location but keeps gRPC player name
                sc.StabilizePlanet("OOC_Stanton_4b_Clio");
                sc.ResetLocationAndPlanet();
                AssertTrue(sc.StabilizePlayerName("noisy", null) == "skollatine", "Locked gRPC player name preserved across ResetLocationAndPlanet");
                AssertTrue(sc.StabilizeCurrentLocation("Stanton2b") == "Stanton2b", "Location accepts immediately after reset");
                AssertTrue(sc.StabilizePlanet("OOC_Stanton_2b_Daymar") == "OOC_Stanton_2b_Daymar", "Planet accepts immediately after reset");
            });

            ctx.Run("V071c.SessionRecorderNoFileBeforeGameAndSplitsFrontendLobby", delegate()
            {
                string tmpPre = Path.Combine(Path.GetTempPath(), "apsil_pregame_" + Guid.NewGuid().ToString("N"));
                string tmpSplit = Path.Combine(Path.GetTempPath(), "apsil_split_fe_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmpPre);
                Directory.CreateDirectory(tmpSplit);
                try
                {
                    OutputConfig oc = new OutputConfig
                    {
                        EnableBinaryReplaySink = true,
                        EnableJsonlSink = false,
                        SmartFileNaming = true,
                        AutoSplitOnMainMenu = true
                    };
                    // 1) Pre-game NONE / FRONT_END / LOADING creates ZERO files even on Dispose
                    using (SessionRecorderSink rec = new SessionRecorderSink(tmpPre, oc, 30, null, null))
                    {
                        for (int i = 0; i < 20; i++)
                        {
                            rec.OnFrame(new UnifiedTelemetryFrame { FrameSeq = (ulong)(i + 1), MonotonicMs = i * 200.0, Location = new LocationSection { WorldFrame = "NONE" } });
                        }
                        for (int i = 0; i < 15; i++)
                        {
                            rec.OnFrame(new UnifiedTelemetryFrame
                            {
                                FrameSeq = (ulong)(30 + i),
                                MonotonicMs = 5000.0 + i * 500.0,
                                Game = new GameSection { State = "GAME_STATE_FRONT_END", GameMode = "SC_Frontend", MenuOpen = false },
                                Location = new LocationSection { WorldFrame = "SOLAR_SYSTEM", Planet = "OOC_Stanton_2b_Daymar" }
                            });
                        }
                        for (int i = 0; i < 10; i++)
                        {
                            rec.OnFrame(new UnifiedTelemetryFrame
                            {
                                FrameSeq = (ulong)(60 + i),
                                MonotonicMs = 15000.0 + i * 500.0,
                                Game = new GameSection { State = "GAME_STATE_LOADING", GameMode = "EA_ClassicRace", MenuOpen = false },
                                Location = new LocationSection { WorldFrame = "NONE" }
                            });
                        }
                    }
                    AssertEqual(0, Directory.GetFiles(tmpPre).Length, "No file created before game starts or during frontend/loading");

                    // 2) Daymar IN_GAME -> 4s SC_Frontend lobby (with stale planet + SOLAR_SYSTEM) -> Clio IN_GAME => 2 clean files!
                    List<string> saved = new List<string>();
                    using (SessionRecorderSink rec = new SessionRecorderSink(tmpSplit, oc, 30, delegate(string p) { saved.Add(p); }, null))
                    {
                        for (int i = 0; i < 15; i++)
                        {
                            rec.OnFrame(new UnifiedTelemetryFrame
                            {
                                FrameSeq = (ulong)(i + 1),
                                MonotonicMs = i * 33.0,
                                Identity = new IdentitySection { PlayerName = "skollatine" },
                                Game = new GameSection { State = "GAME_STATE_IN_GAME", GameMode = "EA_ClassicRace", MenuOpen = false },
                                Location = new LocationSection { WorldFrame = "PLANET_FIXED", Planet = "OOC_Stanton_2b_Daymar", WorldPosM = new Vec3(-171000, 159000, 180000) }
                            });
                        }
                        for (int i = 0; i < 10; i++)
                        {
                            rec.OnFrame(new UnifiedTelemetryFrame
                            {
                                FrameSeq = (ulong)(30 + i),
                                MonotonicMs = 1000.0 + i * 500.0,
                                Identity = new IdentitySection { PlayerName = "skollatine" },
                                Game = new GameSection { State = "GAME_STATE_FRONT_END", GameMode = "SC_Frontend", MenuOpen = false },
                                Location = new LocationSection { WorldFrame = "SOLAR_SYSTEM", Planet = "OOC_Stanton_2b_Daymar" }
                            });
                        }
                        for (int i = 0; i < 15; i++)
                        {
                            rec.OnFrame(new UnifiedTelemetryFrame
                            {
                                FrameSeq = (ulong)(60 + i),
                                MonotonicMs = 7000.0 + i * 33.0,
                                Identity = new IdentitySection { PlayerName = "skollatine" },
                                Game = new GameSection { State = "GAME_STATE_IN_GAME", GameMode = "EA_ClassicRace", MenuOpen = false },
                                Location = new LocationSection { WorldFrame = "PLANET_FIXED", Planet = "OOC_Stanton_4b_Clio", WorldPosM = new Vec3(-328000, -77000, -14000) }
                            });
                        }
                    }
                    AssertEqual(2, saved.Count, "Expected exactly 2 split files (Daymar and Clio), got " + saved.Count);
                    AssertTrue(Path.GetFileName(saved[0]).IndexOf("AC_ClassicRace", StringComparison.OrdinalIgnoreCase) >= 0, "Segment 1 is AC_ClassicRace");
                    AssertTrue(Path.GetFileName(saved[1]).IndexOf("AC_ClassicRace", StringComparison.OrdinalIgnoreCase) >= 0, "Segment 2 is AC_ClassicRace");
                }
                finally
                {
                    try { Directory.Delete(tmpPre, true); } catch { }
                    try { Directory.Delete(tmpSplit, true); } catch { }
                }
            });

            ctx.Run("V071c.AutoRecordRejectsFrontendAndLoadingSnapshots", delegate()
            {
                PipelineSnapshot fe = new PipelineSnapshot
                {
                    LatestFrame = new UnifiedTelemetryFrame
                    {
                        Game = new GameSection { State = "GAME_STATE_FRONT_END", GameMode = "SC_Frontend", MenuOpen = false },
                        Location = new LocationSection { WorldPosM = new Vec3(1, 2, 3) },
                        Look = new LookSection { CamDir = new Vec3(1, 2, 3) }
                    }
                };
                AssertTrue(!AutoRecordController.IsInGameSnapshot(fe), "FRONT_END snapshot must not trigger AutoRecord even with WorldPosM/CamDir");

                PipelineSnapshot ld = new PipelineSnapshot
                {
                    LatestFrame = new UnifiedTelemetryFrame
                    {
                        Game = new GameSection { State = "GAME_STATE_LOADING", GameMode = "EA_ClassicRace", MenuOpen = false },
                        Location = new LocationSection { WorldPosM = new Vec3(1, 2, 3) }
                    }
                };
                AssertTrue(!AutoRecordController.IsInGameSnapshot(ld), "LOADING snapshot must not trigger AutoRecord");

                PipelineSnapshot ig = new PipelineSnapshot
                {
                    LatestFrame = new UnifiedTelemetryFrame
                    {
                        Game = new GameSection { State = "GAME_STATE_IN_GAME", GameMode = "EA_ClassicRace", MenuOpen = false }
                    }
                };
                AssertTrue(AutoRecordController.IsInGameSnapshot(ig), "IN_GAME snapshot must trigger AutoRecord");
            });
        }

        private static Bitmap RenderBenchBitmap(int width, int height, float fontPt, int pitch, int shadowD, string[] lines, Color bgColor, bool splitHorizonSnow, int shadowAlpha)
        {
            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            bmp.SetResolution(96f, 96f);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                if (splitHorizonSnow)
                {
                    g.Clear(Color.FromArgb(255, 16, 22, 30));
                    int splitY = (int)(lines.Length * pitch * 0.5);
                    using (SolidBrush snow = new SolidBrush(bgColor)) g.FillRectangle(snow, 0, splitY, width, height - splitY);
                }
                else g.Clear(bgColor);

                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (Font font = new Font("Consolas", fontPt, FontStyle.Regular, GraphicsUnit.Point))
                using (SolidBrush fg = new SolidBrush(Color.FromArgb(255, 248, 250, 252)))
                using (SolidBrush sh = new SolidBrush(Color.FromArgb(shadowAlpha, 0, 0, 0)))
                using (StringFormat fmt = new StringFormat(StringFormatFlags.NoWrap))
                {
                    fmt.Alignment = StringAlignment.Far;
                    fmt.LineAlignment = StringAlignment.Center;
                    int rightPad = Math.Max(4, shadowD * 4);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        float top = 6.0f + i * pitch;
                        g.DrawString(lines[i], font, sh, new RectangleF(0.0f, top + shadowD, width - rightPad + shadowD, pitch), fmt);
                        g.DrawString(lines[i], font, fg, new RectangleF(0.0f, top, width - rightPad, pitch), fmt);
                    }
                }
            }
            return bmp;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public static class V0712LotCEngineTests
    {
        private sealed class BlockingOcrEngine : IOcrEngine
        {
            public readonly ManualResetEventSlim Entered = new ManualResetEventSlim(false);
            public readonly ManualResetEventSlim Release = new ManualResetEventSlim(false);
            public IList<string> RecognizeLines(Bitmap regionBitmap)
            {
                Entered.Set();
                Release.Wait(2000);
                return new List<string>(0);
            }
            public IOcrEngine CreateWorkerInstance() { return this; }
            public void Dispose() { }
        }

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V0712.Eng021InstantReplayFiltersMenuAndLoading", TestEng021InstantReplayFilter);
            ctx.Run("V0712.Eng022DpiHelperAndWindowMatcher", TestEng022DpiAndWindowMatcher);
            ctx.Run("V0712.Eng023OcrDropCountersAndMetrics", TestEng023OcrDropCounters);
            ctx.Run("V0712.Eng024Lines7To9FallbackAndModelVersion", delegate() { TestEng024FallbackAndVersion(repoRoot); });
            ctx.Run("V0712.Eng025EvaFallAndAreSamePlanet", TestEng025EvaFallAndPlanets);
            ctx.Run("V0712.Eng026SeatNameBlipAndMissileDebounce", TestEng026SeatBlipAndMissileDebounce);
            ctx.Run("V0712.Eng027ClockSyncBudgetAndNtpValidation", TestEng027ClockSyncAndNtp);
            ctx.Run("V0712.Eng028GrpcHostValidatorAndH2Guards", TestEng028GrpcHostAndH2);
            ctx.Run("V0712.Eng029WinRtUpscaleBufferReuse", TestEng029WinRtUpscaleReuse);
            ctx.Run("V0712.Eng030PrefixGunrushAndNavQtBurst", TestEng030PrefixGunrushAndNavQt);
        }

        private static void TestEng021InstantReplayFilter()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0712_ir_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                OutputConfig oc = new OutputConfig
                {
                    EnableBinaryReplaySink = true,
                    EnableJsonlSink = false,
                    InstantReplayMode = true,
                    InstantReplaySeconds = 30
                };
                using (SessionRecorderSink rec = new SessionRecorderSink(tmp, oc, 10, null, null))
                {
                    rec.OnFrame(MakeGameFrame(1, 100.0, "GAME_STATE_FRONT_END", "SC_Frontend", false, "ROOT"));
                    rec.OnFrame(MakeGameFrame(2, 200.0, "GAME_STATE_LOADING", "SC_Default", false, "NONE"));
                    rec.OnFrame(MakeGameFrame(3, 300.0, "GAME_STATE_IN_GAME", "SC_Frontend", false, "PLANET_FIXED"));
                    rec.OnFrame(MakeGameFrame(4, 400.0, "GAME_STATE_IN_GAME", "SC_Default", true, "PLANET_FIXED"));
                    rec.OnFrame(MakeGameFrame(5, 500.0, "MAIN_MENU", "", false, "NONE"));
                    AssertEqual(0, rec.BufferedFrameCount, "Menu/frontend/loading frames excluded from Instant Replay");

                    rec.OnFrame(MakeGameFrame(6, 600.0, "GAME_STATE_IN_GAME", "SC_Default", false, "PLANET_FIXED"));
                    rec.OnFrame(MakeGameFrame(7, 700.0, "GAME_STATE_IN_GAME", "EA_FreeFlight", false, "SOLAR_SYSTEM"));
                    AssertEqual(2, rec.BufferedFrameCount, "Active gameplay frames buffered in Instant Replay");
                }
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static UnifiedTelemetryFrame MakeGameFrame(ulong seq, double monoMs, string state, string mode, bool menuOpen, string wf)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
            {
                SessionId = "s-ir",
                FrameSeq = seq,
                MonotonicMs = monoMs,
                TimestampUtc = "2026-12-27T10:00:00.0000000Z"
            };
            f.Game.State = state;
            f.Game.GameMode = mode;
            f.Game.MenuOpen = menuOpen;
            f.Location.WorldFrame = wf;
            return f;
        }

        private static void TestEng022DpiAndWindowMatcher()
        {
            DpiAwarenessHelper.EnsurePerMonitorV2();
            AssertTrue(DpiAwarenessHelper.IsInitialized, "DpiAwarenessHelper marked initialized");
            AssertTrue(!string.IsNullOrEmpty(DpiAwarenessHelper.AppliedContext) &&
                       !string.Equals(DpiAwarenessHelper.AppliedContext, "Uninitialized", StringComparison.Ordinal),
                "DpiAwarenessHelper reports applied context");

            AssertTrue(StarCitizenWindowMatcher.IsStarCitizenWindowCandidate("CryENGINE", "Star Citizen", "StarCitizen"), "Real SC CryENGINE window accepted");
            AssertTrue(StarCitizenWindowMatcher.IsStarCitizenWindowCandidate("CryENGINE", "Star Citizen (LIVE)", "StarCitizen"), "Real SC titled window accepted");
            AssertTrue(!StarCitizenWindowMatcher.IsStarCitizenWindowCandidate("Chrome_WidgetWin_1", "Star Citizen - Google Chrome", "chrome"), "Chrome window rejected");
            AssertTrue(!StarCitizenWindowMatcher.IsStarCitizenWindowCandidate("Chrome_WidgetWin_1", "Star Citizen Wiki", "msedge"), "Edge window rejected");
            AssertTrue(!StarCitizenWindowMatcher.IsStarCitizenWindowCandidate("MozillaWindowClass", "Star Citizen", "firefox"), "Firefox window rejected");
            AssertTrue(!StarCitizenWindowMatcher.IsStarCitizenWindowCandidate("CabinetWClass", "Star Citizen", "explorer"), "Explorer window rejected");
            AssertTrue(!StarCitizenWindowMatcher.IsStarCitizenWindowCandidate("CryENGINE", "OtherGame", "OtherEngine"), "Non-StarCitizen CryENGINE rejected");
            AssertTrue(!StarCitizenWindowMatcher.IsStarCitizenWindowCandidate("CustomClass", "Star Citizen Notes", "notepad"), "Notepad rejected");
            AssertTrue(!StarCitizenWindowMatcher.IsStarCitizenWindowCandidate("CustomClass", "Star Citizen", null), "Unknown process without CryENGINE rejected");
            AssertTrue(!StarCitizenWindowMatcher.IsStarCitizenWindowCandidate("CryENGINE", "Other Editor", null), "Unknown process with CryENGINE but non-SC title rejected");
            AssertTrue(StarCitizenWindowMatcher.IsStarCitizenWindowCandidate("CryENGINE", "Star Citizen", null), "Unknown process fallback accepts exact CryENGINE + Star Citizen");
        }

        private static void TestEng023OcrDropCounters()
        {
            DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();
            OcrWorkerPool pool = new OcrWorkerPool();
            using (BlockingOcrEngine blocker = new BlockingOcrEngine())
            {
                pool.Start(new OcrWorkerPoolOptions
                {
                    WorkerCount = 1,
                    OcrEngine = blocker,
                    OnFrameDropped = delegate(string reason) { metrics.RecordOcrDrop(); }
                });

                try
                {
                    byte[] px = new byte[32 * 32 * 4];
                    pool.Enqueue(new CapturedFrame(1, DateTime.UtcNow, 10.0, px, 32, 32, null));
                    AssertTrue(blocker.Entered.Wait(1500), "Worker entered blocking RecognizeLines");

                    // Fill MaxOcrQueueDepth (4) + overflow 3 more frames -> 3 queue drops.
                    for (int i = 0; i < OcrWorkerPool.MaxOcrQueueDepth + 3; i++)
                    {
                        pool.Enqueue(new CapturedFrame(2 + i, DateTime.UtcNow, 20.0 + i, px, 32, 32, null));
                    }
                    AssertEqual(3L, pool.OcrQueueDrops, "Queue overflow drops counted");
                }
                finally
                {
                    blocker.Release.Set();
                }

                // Wait briefly for worker to drain, then enqueue 1 empty frame (no image) -> counted as empty drop.
                SpinWait.SpinUntil(delegate() { return pool.QueueCount == 0; }, 1500);
                pool.Enqueue(new CapturedFrame(99, DateTime.UtcNow, 99.0, null));
                SpinWait.SpinUntil(delegate() { return pool.OcrEmptyDrops >= 1L; }, 1500);
                pool.SignalStop();
                pool.Join(2000);
            }

            // Enqueue while stopped -> stopped drop.
            pool.Enqueue(new CapturedFrame(100, DateTime.UtcNow, 100.0, null));
            AssertTrue(pool.OcrStoppedDrops >= 1L, "Stopped drop counted");
            AssertTrue(pool.OcrEmptyDrops >= 1L, "Empty frame drop counted");
            AssertTrue(metrics.OcrDrops >= 5L, "OnFrameDropped callback incremented DiagnosticMetricsSink.OcrDrops");
            AssertEqual(pool.OcrQueueDrops + pool.OcrEmptyDrops + pool.OcrStoppedDrops, pool.OcrDroppedFrames, "OcrDroppedFrames sums all drop kinds");

            PipelineSnapshot snap = new PipelineSnapshot { OcrQueueDrops = 3, OcrEmptyDrops = 1 };
            AssertEqual(4L, snap.OcrDroppedFrames, "PipelineSnapshot.OcrDroppedFrames sums queue+empty");
            AssertEqual(0L, snap.OcrOutOfOrderDrops, "OcrOutOfOrderDrops defaults to 0");
        }

        private static void TestEng024FallbackAndVersion(string repoRoot)
        {
            AssertTrue(!MiniCnnOcrEngine.ShouldScanMiddleFallbackRows(12, -1, -1, -1, -1, false), "Rows < 16 already scanned");
            AssertTrue(!MiniCnnOcrEngine.ShouldScanMiddleFallbackRows(20, -1, -1, -1, -1, true), "sawNoPlanet skips 7..9 fallback");
            AssertTrue(!MiniCnnOcrEngine.ShouldScanMiddleFallbackRows(20, 14, 15, 4, 3, false), "Complete anchors skip 7..9 fallback");
            AssertTrue(MiniCnnOcrEngine.ShouldScanMiddleFallbackRows(20, -1, -1, 4, 3, false), "Missing CamPos+Radius triggers 7..9 fallback");
            AssertTrue(MiniCnnOcrEngine.ShouldScanMiddleFallbackRows(20, 14, 15, -1, -1, false), "Missing Zone anchors triggers 7..9 fallback");

            string modelPath = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v4.bin");
            if (File.Exists(modelPath))
            {
                using (MiniCnnOcrEngine eng = new MiniCnnOcrEngine(modelPath, "en-US", true))
                {
                    AssertEqual(eng.Model.Version, eng.ModelVersion, "ModelVersion matches Model.Version");
                    AssertTrue(eng.ModelVersion >= 3, "ModelVersion >= 3");
                    AssertEqual("Ready (Mini-CNN v" + eng.ModelVersion + ")", eng.ReadinessHint, "ReadinessHint uses real Model.Version");
                }
            }
        }

        private static void TestEng025EvaFallAndPlanets()
        {
            AssertTrue(WorldPositionFusion.IsOnFootOrEvaOutsideShip(true, null, "ACTOR_LOCOMOTION_STATE_ON_FOOT", null, null), "On-foot outside ship");
            AssertTrue(WorldPositionFusion.IsOnFootOrEvaOutsideShip(true, null, "ACTOR_LOCOMOTION_STATE_EVA", null, null), "EVA outside ship");
            AssertTrue(WorldPositionFusion.IsOnFootOrEvaOutsideShip(true, null, "ACTOR_LOCOMOTION_STATE_ZERO_G", null, null), "Zero-G outside ship");
            AssertTrue(WorldPositionFusion.IsOnFootOrEvaOutsideShip(true, null, "ACTOR_LOCOMOTION_STATE_FALLING", null, null), "Falling outside ship");
            AssertTrue(!WorldPositionFusion.IsOnFootOrEvaOutsideShip(true, null, "ACTOR_LOCOMOTION_STATE_SEATED", null, null), "Seated rejected");
            AssertTrue(!WorldPositionFusion.IsOnFootOrEvaOutsideShip(true, null, "ACTOR_LOCOMOTION_STATE_ON_FOOT", "AEGS_Gladius_123456", null), "Inside ship zone rejected");
            AssertTrue(!WorldPositionFusion.IsOnFootOrEvaOutsideShip(true, 10.0, "ACTOR_LOCOMOTION_STATE_ON_FOOT", null, null), "With gRPC speed rejected");
            AssertTrue(!WorldPositionFusion.IsOnFootOrEvaOutsideShip(false, null, "ACTOR_LOCOMOTION_STATE_EVA", null, null), "Without gRPC rejected");

            double? maxSpd, g;
            WorldPositionFusion.ComputeOutsideShipGates(true, "ACTOR_LOCOMOTION_STATE_ON_FOOT", 3.0, null, out maxSpd, out g);
            AssertEqual(15.0, maxSpd.Value, "Normal walk keeps 15 m/s gate");
            WorldPositionFusion.ComputeOutsideShipGates(true, "ACTOR_LOCOMOTION_STATE_ON_FOOT", -35.0, null, out maxSpd, out g);
            AssertTrue(maxSpd.HasValue && maxSpd.Value >= 45.0, "Freefall > 15 m/s lifts speed gate");
            WorldPositionFusion.ComputeOutsideShipGates(true, "ACTOR_LOCOMOTION_STATE_ON_FOOT", null, 28.0, out maxSpd, out g);
            AssertTrue(maxSpd.HasValue && maxSpd.Value >= 35.0, "Altitude drop > 15 m/s lifts speed gate");
            WorldPositionFusion.ComputeOutsideShipGates(true, "ACTOR_LOCOMOTION_STATE_EVA", 10.0, null, out maxSpd, out g);
            AssertTrue(maxSpd.HasValue && maxSpd.Value >= 40.0, "EVA lifts speed gate");

            AssertTrue(PhysicsOutlierFilter.AreSamePlanet("Stanton2b", "Stanton2b"), "Same moon matches");
            AssertTrue(!PhysicsOutlierFilter.AreSamePlanet("Stanton2", "Stanton2b"), "Planet vs moon rejected");
            AssertTrue(!PhysicsOutlierFilter.AreSamePlanet("Stanton2b", "Stanton2a"), "Different moons rejected");
            AssertTrue(!PhysicsOutlierFilter.AreSamePlanet("Pyro4a", "Pyro4b"), "Pyro moons rejected");
            AssertTrue(PhysicsOutlierFilter.AreSamePlanet("Stanton/Stanton2/Stanton2b", "Stanton2b"), "Hierarchy leaf matches moon");
            AssertTrue(!PhysicsOutlierFilter.AreSamePlanet("Stanton/Stanton2/Stanton2b", "Stanton/Stanton2/Stanton2c"), "Hierarchy different moons rejected");
            AssertTrue(PhysicsOutlierFilter.AreSamePlanet("Daymar", "Daymr"), "Minor OCR typo still tolerated");
            AssertTrue(!PhysicsOutlierFilter.AreSamePlanet("Daymar", "Cellin"), "Different named moons rejected");
        }

        private static void TestEng026SeatBlipAndMissileDebounce()
        {
            CombatEventDetector det = new CombatEventDetector();
            double t = 1000.0;
            for (int i = 0; i < 6; i++)
            {
                det.Detect(t, MakeCombatFrame("AEGS_Gladius", "PilotSeat", 1.0, "NOM"), null);
                t += 50.0;
            }
            // Brief SeatName blip to empty -> must NOT trigger warm-up reset, so hull drop fires HIT_HULL.
            List<string> evBlip = det.Detect(t, MakeCombatFrame("AEGS_Gladius", "", 0.90, "NOM"), null);
            AssertTrue(evBlip.Contains("HIT_HULL"), "SeatName blip must not reset baseline / suppress HIT_HULL");

            // Missile lock flicker debounced at 1000 ms, while escalation to MISSILE_INCOMING fires immediately.
            t += 200.0;
            AssertTrue(det.Detect(t, MakeCombatFrame("AEGS_Gladius", "PilotSeat", 0.90, "MIN"), null).Contains("MISSILE_LOCK"), "First MISSILE_LOCK fires");
            t += 100.0;
            det.Detect(t, MakeCombatFrame("AEGS_Gladius", "PilotSeat", 0.90, "NOM"), null);
            t += 100.0;
            AssertTrue(!det.Detect(t, MakeCombatFrame("AEGS_Gladius", "PilotSeat", 0.90, "MIN"), null).Contains("MISSILE_LOCK"), "Repeated MISSILE_LOCK debounced < 1000 ms");
            t += 100.0;
            AssertTrue(det.Detect(t, MakeCombatFrame("AEGS_Gladius", "PilotSeat", 0.90, "MAJ_F"), null).Contains("MISSILE_INCOMING"), "Escalation to MISSILE_INCOMING fires immediately");
            t += 100.0;
            det.Detect(t, MakeCombatFrame("AEGS_Gladius", "PilotSeat", 0.90, "MAJ"), null);
            t += 100.0;
            AssertTrue(!det.Detect(t, MakeCombatFrame("AEGS_Gladius", "PilotSeat", 0.90, "MAJ_F"), null).Contains("MISSILE_INCOMING"), "Repeated MISSILE_INCOMING debounced < 1000 ms");
            t += 1100.0;
            det.Detect(t, MakeCombatFrame("AEGS_Gladius", "PilotSeat", 0.90, "NOM"), null);
            t += 50.0;
            AssertTrue(det.Detect(t, MakeCombatFrame("AEGS_Gladius", "PilotSeat", 0.90, "MIN"), null).Contains("MISSILE_LOCK"), "MISSILE_LOCK fires again after >= 1000 ms");
        }

        private static UnifiedTelemetryFrame MakeCombatFrame(string shipClass, string seat, double hull, string annMisl)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame();
            f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
            f.Actor.SeatName = seat;
            f.Vehicle.ClassName = shipClass;
            f.Vehicle.Health = hull;
            f.Combat.AnnMisl = annMisl;
            return f;
        }

        private static void TestEng027ClockSyncAndNtp()
        {
            AssertEqual(3000, ClockSyncHelper.GlobalBudgetMs, "GlobalBudgetMs == 3000");

            DateTime t1 = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
            byte[] req = SntpClockSyncClient.BuildRequestPacket(t1);
            byte[] goodResp = new byte[48];
            goodResp[0] = 0x24; // VN=4, Mode=4 (Server)
            goodResp[1] = 2;    // Stratum 2
            Buffer.BlockCopy(req, 40, goodResp, 24, 8);
            SntpClockSyncClient.WriteNtpTimestamp(goodResp, 32, t1.AddMilliseconds(5));
            SntpClockSyncClient.WriteNtpTimestamp(goodResp, 40, t1.AddMilliseconds(6));

            ClockSyncResult parsed;
            AssertTrue(SntpClockSyncClient.TryParseResponsePacket(goodResp, req, t1, t1.AddMilliseconds(12), out parsed), "Matching Originate accepted");

            byte[] badResp = (byte[])goodResp.Clone();
            badResp[24] ^= 0xFF;
            AssertTrue(!SntpClockSyncClient.TryParseResponsePacket(badResp, req, t1, t1.AddMilliseconds(12), out parsed), "Mismatched Originate rejected");

            IPEndPoint expected = new IPEndPoint(IPAddress.Loopback, 123);
            AssertTrue(SntpClockSyncClient.IsExpectedSourceEndpoint(new IPEndPoint(IPAddress.Loopback, 123), expected), "Matching IP+port accepted");
            AssertTrue(SntpClockSyncClient.IsExpectedSourceEndpoint(new IPEndPoint(IPAddress.Loopback.MapToIPv6(), 123), expected), "IPv4-mapped IPv6 accepted");
            AssertTrue(!SntpClockSyncClient.IsExpectedSourceEndpoint(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 123), expected), "Wrong IP rejected");
            AssertTrue(!SntpClockSyncClient.IsExpectedSourceEndpoint(new IPEndPoint(IPAddress.Loopback, 124), expected), "Wrong port rejected");

            // Loopback UDP SNTP round-trip with strict Originate echo + source IP check.
            using (UdpClient srv = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                int srvPort = ((IPEndPoint)srv.Client.LocalEndPoint).Port;
                Thread srvThread = new Thread(delegate()
                {
                    try
                    {
                        IPEndPoint cli = new IPEndPoint(IPAddress.Any, 0);
                        byte[] incoming = srv.Receive(ref cli);
                        byte[] reply = new byte[48];
                        reply[0] = 0x24;
                        reply[1] = 2;
                        Buffer.BlockCopy(incoming, 40, reply, 24, 8);
                        DateTime now = DateTime.UtcNow;
                        SntpClockSyncClient.WriteNtpTimestamp(reply, 32, now);
                        SntpClockSyncClient.WriteNtpTimestamp(reply, 40, now);
                        srv.Send(reply, reply.Length, cli);
                    }
                    catch { }
                });
                srvThread.IsBackground = true;
                srvThread.Start();

                ClockSyncResult ok = SntpClockSyncClient.Query("127.0.0.1", srvPort, 800, 1, 1500);
                AssertTrue(ok != null && ok.Source == "sntp", "Loopback SNTP verified response accepted");
                srvThread.Join(1000);
            }

            // Global budget respected when unreachable.
            ClockSyncConfig cfg = new ClockSyncConfig
            {
                EnableBackendTime = false,
                EnableSntp = true,
                SntpHost = "127.0.0.1",
                SntpPort = 1,
                SntpTimeoutMs = 5000
            };
            Stopwatch sw = Stopwatch.StartNew();
            ClockSyncHelper.QueryWithGlobalBudget(cfg, 600);
            sw.Stop();
            AssertTrue(sw.ElapsedMilliseconds < 2500, "QueryWithGlobalBudget bounded under 3s (got " + sw.ElapsedMilliseconds + " ms)");
        }

        private static void TestEng028GrpcHostAndH2()
        {
            string[] validHosts = new string[] { "127.0.0.1", "localhost", "::1", "[::1]", "192.168.1.42", "10.0.0.5", "gaming-pc.local" };
            for (int i = 0; i < validHosts.Length; i++)
            {
                AssertTrue(GrpcHostValidator.IsValidHost(validHosts[i]), "Valid host rejected: " + validHosts[i]);
            }

            string[] badHosts = new string[]
            {
                "", "   ", "http://127.0.0.1", "https://192.168.1.2", "127.0.0.1:2942",
                "user@127.0.0.1", "127.0.0.1/path", "127.0.0.1?q=1", "bad host",
                "0.0.0.0", "::", "*", "fe80::1%eth0", "[::1", "-bad.host"
            };
            for (int i = 0; i < badHosts.Length; i++)
            {
                AssertTrue(!GrpcHostValidator.IsValidHost(badHosts[i]), "Invalid host accepted: " + badHosts[i]);
                bool threw = false;
                try { using (H2GrpcClient c = new H2GrpcClient(badHosts[i], 2942, "")) { } }
                catch (ArgumentException) { threw = true; }
                AssertTrue(threw, "H2GrpcClient rejected invalid host: " + badHosts[i]);
            }

            GrpcConfig gcfg = new GrpcConfig { Host = "http://192.168.1.10" };
            gcfg.NormalizeAndClamp();
            AssertEqual("127.0.0.1", gcfg.Host, "Invalid GrpcConfig.Host normalized to 127.0.0.1");

            gcfg.Host = "192.168.1.42";
            gcfg.NormalizeAndClamp();
            AssertEqual("192.168.1.42", gcfg.Host, "Dual-PC LAN host preserved (D-FUNC-11)");

            GrpcTestResult badRes = GrpcTelemetryMonitor.TestConnection("http://evil.invalid", 2942, "", 200);
            AssertTrue(!badRes.Success && badRes.Status == GrpcConnectionStatus.Error, "TestConnection rejects malformed host cleanly");
        }

        private static void TestEng029WinRtUpscaleReuse()
        {
            WinRtDisplayInfoOcrEngine.AdaptiveContrastBuffers bufs = new WinRtDisplayInfoOcrEngine.AdaptiveContrastBuffers();
            try
            {
                byte[] src = new byte[64 * 32 * 4];
                byte[] first = WinRtDisplayInfoOcrEngine.UpscaleBgraReusable(src, 64, 32, 96, 48, bufs);
                AssertEqual(1, bufs.UpscaleAllocations, "First upscale allocates buffer once");
                for (int i = 0; i < 4; i++)
                {
                    byte[] next = WinRtDisplayInfoOcrEngine.UpscaleBgraReusable(src, 64, 32, 96, 48, bufs);
                    AssertTrue(ReferenceEquals(first, next), "Repeated same-size upscale reuses buffer");
                }
                AssertEqual(1, bufs.UpscaleAllocations, "Zero reallocations across 5 same-size upscales");

                byte[] src2 = new byte[80 * 40 * 4];
                byte[] resized = WinRtDisplayInfoOcrEngine.UpscaleBgraReusable(src2, 80, 40, 120, 60, bufs);
                AssertEqual(120 * 60 * 4, resized.Length, "Resized upscale returns exact new buffer size");
                AssertEqual(2, bufs.UpscaleAllocations, "Dimension change triggers single reallocation");
            }
            finally
            {
                bufs.DisposeGdiResources();
            }
        }

        private static void TestEng030PrefixGunrushAndNavQt()
        {
            AssertTrue(CaptureScheduler.IsHighTempoGameMode("EA_GunRush"), "EA_GunRush recognized as high-tempo");
            AssertTrue(CaptureScheduler.IsHighTempoGameMode("GUNRUSH"), "GUNRUSH recognized as high-tempo");
            AssertEqual(30, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "SCM", "EA_GunRush", 1.0, 20.0, null, null), "GunRush bursts to 30 Hz");

            AssertTrue(CaptureScheduler.IsQuantumActiveState("QUANTUM_TRAVEL_STATE_TRAVELING"), "QT traveling detected");
            AssertEqual(10, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, null, "SC_Default", 1.0, 50000000.0, null, "QUANTUM_TRAVEL_STATE_TRAVELING"), "QT active stays 10 Hz even with null masterMode");
            AssertEqual(10, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "NAV", "SC_Default", double.NaN, double.PositiveInfinity, null, null), "NaN/Infinity G/speed ignored in NAV");

            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0712_pref_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                using (BinaryDeltaReplaySink sink = BinaryDeltaReplaySink.CreateTimestamped(tmp, null, 10, false))
                {
                    AssertTrue(Path.GetFileName(sink.FilePath).StartsWith("apsil_replay_", StringComparison.Ordinal),
                        "Default BinaryDeltaReplaySink prefix is apsil_replay_");
                }
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("Assertion failed: " + msg);
        }

        private static void AssertEqual<T>(T expected, T actual, string msg)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException(msg + ": expected=" + expected + " actual=" + actual);
            }
        }
    }
}

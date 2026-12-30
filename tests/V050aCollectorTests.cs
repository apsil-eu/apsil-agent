using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public static class V050aCollectorTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V050a.PhantomDistantPlanetIgnoredForStationContainer", TestPhantomDistantPlanetIgnoredForStationContainer);
            ctx.Run("V050a.MultiContainerZoneTaxonomyAndGluedPos", TestMultiContainerZoneTaxonomyAndGluedPos);
            ctx.Run("V050a.GluedZeroRollCamDirRecoveryAndAmbiguityGuard", TestGluedZeroRollCamDirRecoveryAndAmbiguityGuard);
            ctx.Run("V050a.SeatedShipLocalPoisonRecoveryPreservesF4Guard", TestSeatedShipLocalPoisonRecoveryPreservesF4Guard);
            ctx.Run("V050a.AutoDetectPuLeftMarginBounds", TestAutoDetectPuLeftMarginBounds);
            ctx.Run("V050a.LocalArenaPedestrianOutlierAndNoisyRootSolar", TestLocalArenaPedestrianOutlierAndNoisyRootSolar);
        }

        private static void TestPhantomDistantPlanetIgnoredForStationContainer()
        {
            // Real Levski (PU_Station2) frame: nyx1 CamPos is 53.3M km away while keeger_segment_social_001 is stable
            string[] lines = new string[]
            {
                "Client: skollatine Id: 204100509301",
                "CamDir: -23 -21 -25 FOV: 71 Focal: 3.00 FStop: 64.0",
                "Zone: Hangar_LargeFront_Rest_Nyx_1008735624331 Pos: 2.52m -217.01m 6.28m",
                "Zone: keeger_segment_social_001 Pos: 21.2092km -22.5698km 22.8687km",
                "Zone: SolarSystem_995497765616 Pos: -45804303.7357km -14351319.4350km 29.6314km",
                "Zone: Root Pos: -45804303.7357km -14351319.4350km 29.6314km",
                "Planet:nyx1 (working) (Load Complete)",
                "CamPos Planet Zone: -1657316185.302475 -53303236872.705658 29631.424490",
                "Radius: 1000000.000000 ElevationUnderCam: -1597.437500 Altitude 53327998976.000000"
            };

            DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines);
            AssertTrue(DisplayInfoParser.IsPhantomDistantPlanet(new Vec3(-1657316185, -53303236872, 29631), 53327998976.0, 1000000.0), "Levski nyx1 detected as phantom");
            AssertTrue(DisplayInfoParser.IsPhantomDistantPlanet(new Vec3(-1657316185, -53303236872, 29631), null, null), "Levski nyx1 detected as phantom even without Radius line");
            AssertTrue(!DisplayInfoParser.IsPhantomDistantPlanet(new Vec3(9676.9, -418450.8, 200095.0), 203405.0, 260000.0), "Cellin orbit NOT phantom");
            AssertTrue(!DisplayInfoParser.IsPhantomDistantPlanet(new Vec3(9676.9, -418450.8, 200095.0), null, null), "Cellin orbit without Radius NOT phantom");
            AssertEqual("PLANET_COARSE", snap.WorldFrame, "Falls back to station PLANET_COARSE instead of rotating nyx1");
            AssertClose(21209.2, snap.WorldPosM.X, 1.0, "Station X in meters");
            AssertClose(-22569.8, snap.WorldPosM.Y, 1.0, "Station Y in meters");
            AssertEqual("Hangar_LargeFront_Rest_Nyx_1008735624331", snap.LocalContainerZone, "Hangar routed to LocalContainerZone");
            AssertTrue(snap.ShipZone == null, "Hangar must NOT masquerade as ShipZone");

            // Same Levski frame when bottom Radius line is clipped or skipped in fast-path
            string[] linesNoRadius = new string[]
            {
                "Zone: keeger_segment_social_001 Pos: 21.2092km -22.5698km 22.8687km",
                "Zone: SolarSystem_995497765616 Pos: -45804303.7357km -14351319.4350km 29.6314km",
                "CamPos Planet Zone: -1657316185.302475 -53303236872.705658 29631.424490"
            };
            DisplayInfoSnapshot snapNoRadius = DisplayInfoParser.ParseLines(linesNoRadius);
            AssertEqual("PLANET_COARSE", snapNoRadius.WorldFrame, "Phantom nyx1 rejected even without Radius line");
        }

        private static void TestMultiContainerZoneTaxonomyAndGluedPos()
        {
            string[] lines = new string[]
            {
                "Zone: ANVL_C8R_Pisces_1017263610372 Pos: -0.01m 3.91m 0.91m",
                "Zone: Hangar_LargeFront_Rest_Nyx_1008735624331 Pos: 1.28m -90.41m 15.55m",
                "Zone: TransitCarriage_LevskiSmall_1018114298342 Pos: 0.10m -2.83m 1.72m",
                "Zone: rs_int_layout_keeger_01 Pos: -27.30m -73.50m 1.00m",
                "Zone: OOC_Stanton_2a_Cel_lenPos: 11.6932km -419.8833km 200.0233km",
                "Zone: Root Pos: -18988030.4930km -2708985.9050km 200.0233km"
            };

            DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines);
            AssertEqual("ANVL_C8R_Pisces_1017263610372", snap.ShipZone, "Innermost ship preserved");
            AssertClose(3.91, snap.ShipLocalPosM.Y, 0.01, "Ship local Y preserved");
            AssertEqual("Hangar_LargeFront_Rest_Nyx_1008735624331", snap.LocalContainerZone, "Outer hangar stored separately");
            AssertTrue(DisplayInfoParser.IsNonShipLocalContainer("Han0ar_LargeFront_Rest_NyX_1008735624331"), "Noisy Hangar matched");
            AssertTrue(DisplayInfoParser.IsNonShipLocalContainer("ran5itCarriage_Levsk15mall_1018114298342"), "Noisy TransitCarriage matched");
            AssertTrue(DisplayInfoParser.IsNonShipLocalContainer("rS_1nt_layout_keeqer_01"), "Noisy rs_int_layout matched");
            AssertTrue(DisplayInfoParser.IsNonShipLocalContainer("drlct_habs_sm_Occu_02_a-007"), "Derelict hab matched");
            AssertTrue(DisplayInfoParser.IsNonShipLocalContainer("drlcthaps_sm_Occu_02_a-007"), "Noisy derelict hab matched");
            AssertTrue(DisplayInfoParser.IsNonShipLocalContainer("Drlct_Stmnt_006_BloodShotRidge_RastarLE"), "BloodShotRidge Rastar settlement matched");
            AssertTrue(DisplayInfoParser.IsNonShipLocalContainer("Orlct_Stmnt_006_BloodSnotRidge_RastarLE"), "Noisy BloodShotRidge settlement matched");
            AssertTrue(!DisplayInfoParser.IsNonShipLocalContainer("DRAK_Cutlass_Black_Exec_Stealth_1008498305127"), "Cutlass is a ship");
            AssertTrue(!DisplayInfoParser.IsNonShipLocalContainer("ANVL_C8R_Pisces_1017263610372"), "C8R Pisces is a ship");

            DisplayInfoSnapshot derelictSnap = DisplayInfoParser.ParseLines(new string[]
            {
                "Zone: drlct_habs_sm_Occu_02_a-007 Pos: 3.46m 0.05m 2.24m",
                "Zone: Drlct_Stmnt_006_BloodShotRidge_RastarLE Pos: 18.2m -4.1m 1.5m",
                "Zone: Stanton4 Pos: 733.9469km -674.6452km 101.8552km",
                "Zone: Root Pos: 22462984.3769km 37185314.3844km 101.8552km"
            });
            AssertTrue(derelictSnap.ShipZone == null, "Derelict building must NOT become ShipZone");
            AssertTrue(derelictSnap.ShipLocalPosM == null, "Derelict building must NOT populate ShipLocalPosM");
            AssertEqual("drlct_habs_sm_Occu_02_a-007", derelictSnap.LocalContainerZone, "Derelict hab routed to LocalContainerZone");
            AssertTrue(snap.PlanetCoarsePosM != null, "Glued Cel_lenPos: parsed as PlanetCoarsePosM");
            AssertClose(11693.2, snap.PlanetCoarsePosM.X, 1.0, "Glued Pos X");
            AssertEqual("PLANET_COARSE", snap.WorldFrame, "Glued Pos prevents falling back to orbital Root");
        }

        private static void TestGluedZeroRollCamDirRecoveryAndAmbiguityGuard()
        {
            DisplayInfoSnapshot s1 = DisplayInfoParser.ParseLines(new string[] { "CamD1r-60-81 FOV1 Focal:3.00 F5top: 64.0" });
            AssertTrue(s1.CamDir != null, "-60-81 recovered");
            AssertClose(-6.0, s1.CamDir.X, 0.01, "-60-81 pitch");
            AssertClose(0.0, s1.CamDir.Y, 0.01, "-60-81 roll=0");
            AssertClose(-81.0, s1.CamDir.Z, 0.01, "-60-81 yaw");

            DisplayInfoSnapshot s2 = DisplayInfoParser.ParseLines(new string[] { "CamDir:-50-11 FOV71 Focal:3.00 FStop:64.0" });
            AssertTrue(s2.CamDir != null, "-50-11 recovered");
            AssertClose(-5.0, s2.CamDir.X, 0.01, "-50-11 pitch");
            AssertClose(0.0, s2.CamDir.Y, 0.01, "-50-11 roll=0");
            AssertClose(-11.0, s2.CamDir.Z, 0.01, "-50-11 yaw");
            AssertTrue(s2.FovDeg.HasValue && Math.Abs(s2.FovDeg.Value - 71.0) < 0.01, "FOV 71 preserved");

            // Ambiguous non-zero-roll pair must STILL be rejected
            DisplayInfoSnapshot amb = DisplayInfoParser.ParseLines(new string[] { "CamDir: 513 -82 FOV: 71" });
            AssertTrue(amb.CamDir == null, "Ambiguous 513 -82 must remain rejected");
        }

        private static void TestSeatedShipLocalPoisonRecoveryPreservesF4Guard()
        {
            // Verify Cutlass Black single-frame poison (9.10 m) recovers after 5 consistent frames at real seat (0.0, 12.09, 0.20)
            using (MockH2Server server = new MockH2Server(delegate(MockH2Connection conn)
            {
                conn.Handshake(true);
                MockH2Frame hdr1 = conn.ReadFrame();
                while (hdr1.Type == 0x04 || hdr1.Type == 0x08) hdr1 = conn.ReadFrame();
                conn.ReadToStreamEnd(hdr1.StreamId);
                conn.SendFrame(0x01, 0x04, hdr1.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[] {
                    new KeyValuePair<string, string>(":status", "200"),
                    new KeyValuePair<string, string>("content-type", "application/grpc")
                }));
                conn.SendFrame(0x00, 0x00, hdr1.StreamId, MockH2Server.FrameGrpc(ProtoWireDecoder.EncodeListTriggerableActionsResponse(new ListTriggerableActionsResponse())));
                conn.SendFrame(0x01, 0x05, hdr1.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[] {
                    new KeyValuePair<string, string>("grpc-status", "0")
                }));
                MockH2Frame hdr2 = conn.ReadFrame();
                while (hdr2.Type == 0x04 || hdr2.Type == 0x08) hdr2 = conn.ReadFrame();
                conn.ReadToStreamEnd(hdr2.StreamId);
                conn.SendFrame(0x01, 0x04, hdr2.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[] {
                    new KeyValuePair<string, string>(":status", "200"),
                    new KeyValuePair<string, string>("content-type", "application/grpc")
                }));
                for (int i = 0; i < 30; i++)
                {
                    TelemetryStreamResponse msg = new TelemetryStreamResponse();
                    msg.Header = new FrameHeader(); msg.Header.Sequence = (ulong)(i + 1);
                    msg.Actor = new ActorFrame(); msg.Actor.State = new ActorState();
                    msg.Actor.State.Locomotion = ActorLocomotionState.Seated;
                    msg.Actor.State.SeatName = "DRAK_Cutlass_Seat_Pilot_100";
                    conn.SendFrame(0x00, 0x00, hdr2.StreamId, MockH2Server.FrameGrpc(ProtoWireDecoder.EncodeTelemetryStreamResponse(msg)));
                    Thread.Sleep(25);
                }
            }))
            {
                ClientConfig cfg = new ClientConfig();
                cfg.Ocr.TargetHz = 30;
                cfg.Ocr.WorkerCount = 1;
                cfg.Grpc.Host = "127.0.0.1";
                cfg.Grpc.Port = server.Port;
                cfg.Grpc.Passphrase = "v050-seat";
                InMemoryRingSink ring = new InMemoryRingSink(64);
                DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();
                using (GrpcTelemetryMonitor grpc = new GrpcTelemetryMonitor("127.0.0.1", server.Port, "v050-seat", 5000))
                using (FakeSeqCapture cap = new FakeSeqCapture())
                using (ScriptedOcrEngine ocr = new ScriptedOcrEngine())
                using (TelemetryFusionEngine engine = new TelemetryFusionEngine(cfg, cap, ocr, grpc, ring, metrics))
                {
                    grpc.Start();
                    DateTime d = DateTime.UtcNow.AddSeconds(2);
                    while (grpc.Status != GrpcConnectionStatus.Connected && DateTime.UtcNow < d) Thread.Sleep(10);
                    engine.Start();
                    Thread.Sleep(600);
                    engine.Stop();
                }

                IList<UnifiedTelemetryFrame> frames = ring.Snapshot();
                AssertTrue(frames.Count >= 10, "Captured >= 10 frames, got " + frames.Count);
                UnifiedTelemetryFrame last = frames[frames.Count - 1];
                AssertTrue(last.Location != null && last.Location.ShipLocalPosM != null, "Last frame has ShipLocalPosM");
                AssertClose(0.0, last.Location.ShipLocalPosM.X, 0.05, "Recovered from 9.10m poison to real X=0.0");
                AssertClose(12.09, last.Location.ShipLocalPosM.Y, 0.05, "Recovered to real Y=12.09");
            }
        }

        private static void TestAutoDetectPuLeftMarginBounds()
        {
            string[] lines = new string[]
            {
                "Client: skollatine Id: 204100509301",
                "CamDir: -23 -21 -25 FOV: 71 Focal: 3.00 FStop: 64.0",
                "Zone: Hangar_LargeFront_Rest_Nyx_1008735624331 Pos: 2.52m -217.01m 6.28m",
                "Zone: SolarSystem_995497765616 Pos: -45804303.7357km -14351319.4350km 29.6314km",
                "Zone: Root Pos: -45804303.7357km -14351319.4350km 29.6314km",
                "Planet: nyx1 (Load Complete)",
                "CamPos Planet Zone: -1657316185.302475 -53303236872.705658 29631.424490",
                "Radius: 1000000.000000 ElevationUnderCam: -1597.437500 Altitude 53327998976.000000"
            };
            Rectangle mon = new Rectangle(0, 0, 1920, 1080);
            Rectangle sw = DisplayInfoRegionDetector.ComputeSearchWindow(mon);
            using (WinRtDisplayInfoOcrEngine ocr = new WinRtDisplayInfoOcrEngine("en-US", true))
            using (Bitmap bmp = new Bitmap(sw.Width, sw.Height))
            {
                bmp.SetResolution(96f, 96f);
                using (Graphics g = Graphics.FromImage(bmp))
                using (Font f = new Font("Consolas", 10.0f, FontStyle.Regular, GraphicsUnit.Point))
                {
                    g.Clear(Color.Black);
                    float y = 6.0f;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        SizeF sz = g.MeasureString(lines[i], f);
                        g.DrawString(lines[i], f, Brushes.White, sw.Width - sz.Width - 6.0f, y);
                        y += sz.Height + 2.0f;
                    }
                }
                RegionDetectionResult res = DisplayInfoRegionDetector.DetectInBitmap(bmp, sw.X, sw.Y, mon, ocr);
                AssertTrue(res.Success, "PU auto-detect succeeded: " + res.Message);
                AssertTrue(res.Region.Width >= 600, "PU left margin keeps >= 600 px width at 1080p, got " + res.Region.Width);
            }
        }

        private static void TestLocalArenaPedestrianOutlierAndNoisyRootSolar()
        {
            // Noisy Root / SolarSystem OCR rows must not leak into ShipZone
            string[] noisyZones = new string[]
            {
                "Zone: SoplarSystem_200000000001 Pos: -356.89m 26.95m 30.83m",
                "Zone: Poot Pos: -356.89m 26.95m 30.83m"
            };
            DisplayInfoSnapshot nz = DisplayInfoParser.ParseLines(noisyZones);
            AssertTrue(nz.ShipZone == null, "Noisy SoplarSystem/Poot must not leak into ShipZone");
            AssertTrue(nz.SolarPosM != null, "Noisy SoplarSystem/Poot parsed as SolarPosM");

            foreach (string rootVariant in new string[] { "Poot", "RoGt", "RooI", "Koot", "Roct", "Rodt", "FOOt", "Ropt" })
            {
                DisplayInfoSnapshot rs = DisplayInfoParser.ParseLines(new string[] { "Zone: " + rootVariant + " Pos: -350.0m 20.0m 30.0m" });
                AssertTrue(rs.ShipZone == null, "Root variant '" + rootVariant + "' must not become ShipZone");
                AssertEqual("ROOT", rs.WorldFrame, "Root variant '" + rootVariant + "' classified as ROOT");
            }
            DisplayInfoSnapshot sp = DisplayInfoParser.ParseLines(new string[] { "Zone: Splariystem 200000000001 Pos: -350.0m 20.0m 30.0m" });
            AssertTrue(sp.ShipZone == null, "Splariystem must not become ShipZone");
            AssertEqual("SOLAR_SYSTEM", sp.WorldFrame, "Splariystem classified as SOLAR_SYSTEM");

            // Meter-scale AC Elimination ROOT arena (|pos| ~ 350 m, pedestrian 15 m/s, 2.5 G)
            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.35);
            bool rej;
            Vec3 stab, vel;
            double? spd;
            filter.Apply("ROOT", new Vec3(-356.89, 26.95, 30.83), null, 1000.0, 15.0, 20.0, null, 2.5, out rej, out stab, out vel, out spd);
            AssertTrue(!rej, "Initial arena baseline accepted");

            // 9 consecutive 30 m single-axis digit glitches must all be rejected WITHOUT resync
            for (int k = 1; k <= 9; k++)
            {
                filter.Apply("ROOT", new Vec3(-356.89, 26.95, 0.83), null, 1000.0 + k * 33.3, 15.0, 20.0, null, 2.5, out rej, out stab, out vel, out spd);
                AssertTrue(rej, "30 m glitch #" + k + " rejected");
                AssertClose(30.83, stab.Z, 0.01, "Baseline Z held at 30.83 on glitch #" + k);
            }

            // 9 m and 6 m single-axis glitches at 30 Hz (dt = 0.033 s) rejected
            PhysicsOutlierFilter freshFilter = new PhysicsOutlierFilter(1.35);
            freshFilter.Apply("ROOT", new Vec3(-356.89, 26.95, 30.83), null, 1000.0, 15.0, 20.0, null, 2.5, out rej, out stab, out vel, out spd);
            AssertTrue(!rej, "Fresh arena baseline accepted");
            freshFilter.Apply("ROOT", new Vec3(-356.89, 26.95, 39.84), null, 1033.3, 15.0, 20.0, null, 2.5, out rej, out stab, out vel, out spd);
            AssertTrue(rej, "9 m Z glitch rejected");
            freshFilter.Apply("ROOT", new Vec3(-356.89, 20.95, 30.83), null, 1066.6, 15.0, 20.0, null, 2.5, out rej, out stab, out vel, out spd);
            AssertTrue(rej, "6 m Y glitch rejected");

            // Meter-scale Z sign-flip (+30.83 -> -30.83) repaired cleanly
            freshFilter.Apply("ROOT", new Vec3(-356.89, 26.95, -30.83), null, 1100.0, 15.0, 20.0, null, 2.5, out rej, out stab, out vel, out spd);
            AssertTrue(!rej, "Arena Z sign-flip repaired without rejection");
            AssertClose(30.83, stab.Z, 0.01, "Repaired Z stays +30.83");

            // Rotating-planet SOLAR_SYSTEM (|pos| ~ 2.2e10 m) still accepts 400 m/s planetary rotation
            PhysicsOutlierFilter solarFilter = new PhysicsOutlierFilter(1.35);
            solarFilter.Apply("SOLAR_SYSTEM", new Vec3(22462984000.0, 37185314000.0, 100000.0), null, 1000.0, 15.0, 20.0, null, 2.5, out rej, out stab, out vel, out spd);
            AssertTrue(!rej, "Solar orbital baseline accepted");
            solarFilter.Apply("SOLAR_SYSTEM", new Vec3(22462984013.3, 37185314000.0, 100000.0), null, 1033.3, 15.0, 20.0, null, 2.5, out rej, out stab, out vel, out spd);
            AssertTrue(!rej, "Solar orbital 400 m/s planetary motion still accepted");
        }

        private sealed class FakeSeqCapture : Apsil.Agent.Capture.IScreenCaptureSource
        {
            public Apsil.Agent.Capture.CapturedFrame CaptureRegion(CaptureRegionConfig region, long captureIndex, double monotonicMs)
            {
                return new Apsil.Agent.Capture.CapturedFrame(captureIndex, DateTime.UtcNow, monotonicMs, new Bitmap(32, 16));
            }
            public void Dispose() { }
        }

        private sealed class ScriptedOcrEngine : IOcrEngine
        {
            private int _n;
            public IList<string> RecognizeLines(Bitmap regionBitmap)
            {
                int idx = Interlocked.Increment(ref _n);
                string pos = (idx == 1)
                    ? "Zone: DRAK_Cutlass_Black_Exec_Stealth_100 Pos: 9.10m 12.08m -1.20m"
                    : "Zone: DRAK_Cutlass_Black_Exec_Stealth_100 Pos: 0.00m 12.09m 0.20m";
                return new string[] { pos };
            }
            public IOcrEngine CreateWorkerInstance() { return this; }
            public void Dispose() { }
        }

        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("Assertion failed: " + msg);
        }

        private static void AssertEqual(string exp, string act, string label)
        {
            if (!string.Equals(exp, act, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(label + ": expected='" + (exp ?? "<null>") + "' actual='" + (act ?? "<null>") + "'");
            }
        }

        private static void AssertClose(double exp, double act, double tol, string label)
        {
            if (Math.Abs(exp - act) > tol)
            {
                throw new InvalidOperationException(label + ": expected=" + exp + " actual=" + act);
            }
        }
    }
}

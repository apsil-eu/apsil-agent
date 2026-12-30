using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public static class FusionAndPipelineTests
    {
        private static readonly System.Text.UTF8Encoding Utf8 = new System.Text.UTF8Encoding(false);

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("Pipeline.PhysicsOutlierFilterRules", TestPhysicsOutlierFilter);
            ctx.Run("Pipeline.AuthRecoveryEventDeduplicationAndDegradedEmission", TestAuthRecoveryEventsAndDegraded);
            ctx.Run("Pipeline.Sustained30HzCadenceBenchmark", delegate()
            {
                TestSustained30HzBenchmark(repoRoot);
            });
            ctx.Run("Pipeline.StrictMonotonicSinkOrderUnderTwoWorkers", TestStrictMonotonicSinkOrderUnderTwoWorkers);
            ctx.Run("Pipeline.V011OutlierSignFlipSpeedAndShipLocal", TestV011OutlierSignFlipSpeedAndShipLocal);
            ctx.Run("Pipeline.V012PlanetaryRotationAglFltMaxAndSeatedSpeed", TestV012PlanetaryRotationAglFltMaxAndSeatedSpeed);
            ctx.Run("Pipeline.V021SignFlipRepairNoResyncAndDynamicGate", TestV021SignFlipRepairNoResyncAndDynamicGate);
            ctx.Run("Pipeline.V021SolarAndShipLocalFiltering", TestV021SolarAndShipLocalFiltering);
            ctx.Run("Pipeline.TargetHzPacingAndClamping", TestTargetHzPacingAndClamping);
            ctx.Run("Pipeline.V022FuzzyPlanetMonoDigitGlitchAndSeatedF4Camera", TestV022FuzzyPlanetMonoDigitGlitchAndSeatedF4Camera);
            ctx.Run("Pipeline.V023PlanetBaselinePersistsAcrossSolarFallbackAndSeatedShipLocal35m", TestV023PlanetBaselinePersistsAcrossSolarFallbackAndSeatedShipLocal35m);
            ctx.Run("Pipeline.V023hMonoAxisSignAndPrefixDropNeverResyncs", TestV023hMonoAxisSignAndPrefixDropNeverResyncs);
            ctx.Run("Pipeline.V024CombatEventDetectorDecoyNoiseHitsAndSpawnGuard", TestV024CombatEventDetectorDecoyNoiseHitsAndSpawnGuard);
            ctx.Run("Pipeline.V025bRejectedOutlierPreservesWorldPosRawM", TestV025bRejectedOutlierPreservesWorldPosRawM);
            ctx.Run("Pipeline.V030ClockSyncCristianAndOptionalJsonSerialization", TestV030ClockSyncCristianAndOptionalJsonSerialization);
            ctx.Run("Pipeline.V030MultiAxisDigitGlitchDoesNotPoisonBaseline", TestV030MultiAxisDigitGlitchDoesNotPoisonBaseline);
            ctx.Run("Pipeline.QtDiscreteBurstAndPassiveCrewQt", TestQtDiscreteBurstAndPassiveCrewQt);
            ctx.Run("Capture.GdiRegionCaptureSourceSmoke", TestGdiRegionCaptureSmoke);
        }

        private static void TestPhysicsOutlierFilter()
        {
            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5, 5);

            DisplayInfoSnapshot b0 = MakePlanetSnap("stanton4", "PLANET_FIXED", 1000.0, 2000.0, 3000.0);
            bool rej;
            Vec3 pos;
            Vec3 vel;
            double? spd;

            filter.Apply(b0, 100.0, 150.0, 20.0, "QUANTUM_TRAVEL_STATE_IDLE", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Initial baseline not rejected");
            AssertClose(1000.0, pos.X, 0.001, "Baseline X");

            // Normal step: 150 m/s * 0.033s = 4.95 m
            DisplayInfoSnapshot b1 = MakePlanetSnap("stanton4", "PLANET_FIXED", 1004.95, 2000.0, 3000.0);
            filter.Apply(b1, 133.0, 150.0, 20.0, "QUANTUM_TRAVEL_STATE_IDLE", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Normal step accepted");
            AssertClose(1004.95, pos.X, 0.001, "Normal step X");
            AssertTrue(spd.HasValue && Math.Abs(spd.Value - 150.0) < 5.0, "Normal step speed ~150 m/s");
            AssertTrue(vel != null && vel.X > 140.0, "Normal step velocity X");

            // Abrupt OCR spike: 500 km jump in 33 ms at 150 m/s non-QT -> rejected & position held stable
            DisplayInfoSnapshot spike = MakePlanetSnap("stanton4", "PLANET_FIXED", 501004.95, 2000.0, 3000.0);
            filter.Apply(spike, 166.0, 150.0, 20.0, "QUANTUM_TRAVEL_STATE_IDLE", out rej, out pos, out vel, out spd);
            AssertTrue(rej, "500 km spike must be rejected");
            AssertClose(1004.95, pos.X, 0.001, "Held position on outlier");
            AssertTrue(!spd.HasValue && vel == null, "OcrSpeedMps and OcrVelocityMps cleared on outlier");

            // Quantum Travel allows huge jump without rejection
            DisplayInfoSnapshot qtJump = MakePlanetSnap("stanton4", "PLANET_FIXED", 801004.95, 2000.0, 3000.0);
            filter.Apply(qtJump, 199.0, 150.0, 20.0, "QUANTUM_TRAVEL_STATE_TRAVELING", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "QT travel jump accepted");
            AssertClose(801004.95, pos.X, 0.001, "QT position accepted");

            // Frame transition resets baseline cleanly
            DisplayInfoSnapshot solar = MakePlanetSnap("stanton4", "SOLAR_SYSTEM", 9000000.0, 0.0, 0.0);
            filter.Apply(solar, 232.0, 150.0, 20.0, "QUANTUM_TRAVEL_STATE_IDLE", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Frame transition resets baseline without rejection");
            AssertClose(9000000.0, pos.X, 0.001, "SolarSystem X");

            // Planet transition resets baseline cleanly
            DisplayInfoSnapshot hurston = MakePlanetSnap("stanton1", "SOLAR_SYSTEM", 1000000.0, 0.0, 0.0);
            filter.Apply(hurston, 265.0, 150.0, 20.0, "QUANTUM_TRAVEL_STATE_IDLE", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Planet transition resets baseline without rejection");

            // N=5 consecutive rejections resync cleanly on the 6th sample at new location
            for (int k = 1; k <= 5; k++)
            {
                DisplayInfoSnapshot relocated = MakePlanetSnap("stanton1", "SOLAR_SYSTEM", 2500000.0 + k * 1.0, 0.0, 0.0);
                filter.Apply(relocated, 265.0 + k * 33.0, 100.0, 20.0, "QUANTUM_TRAVEL_STATE_IDLE", out rej, out pos, out vel, out spd);
                AssertTrue(rej, "Consecutive rejection " + k + "/5");
            }
            DisplayInfoSnapshot resync = MakePlanetSnap("stanton1", "SOLAR_SYSTEM", 2500006.0, 0.0, 0.0);
            filter.Apply(resync, 265.0 + 6 * 33.0, 100.0, 20.0, "QUANTUM_TRAVEL_STATE_IDLE", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "6th sample after N=5 rejections must resync");
            AssertClose(2500006.0, pos.X, 0.001, "Resynced position X");
        }

        private static void TestAuthRecoveryEventsAndDegraded()
        {
            const string validPass = "test-passphrase-123";
            int connectionAttempts = 0;
            ManualResetEventSlim serverRelease = new ManualResetEventSlim(false);

            try
            {
            using (MockH2Server server = new MockH2Server(delegate(MockH2Connection conn)
            {
                int attempt = Interlocked.Increment(ref connectionAttempts);
                conn.Handshake(true);
                MockH2Frame hdr1 = conn.ReadFrame();
                while (hdr1.Type == 0x04 || hdr1.Type == 0x08) hdr1 = conn.ReadFrame();
                conn.ReadToStreamEnd(hdr1.StreamId);

                if (attempt == 1)
                {
                    // Force auth failure grpc-status=16 on first attempt to verify reconnect recovery
                    byte[] trailersOnly = MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                    {
                        new KeyValuePair<string, string>(":status", "200"),
                        new KeyValuePair<string, string>("content-type", "application/grpc"),
                        new KeyValuePair<string, string>("grpc-status", "16"),
                        new KeyValuePair<string, string>("grpc-message", "Simulated%20transient%20auth%20error")
                    });
                    conn.SendFrame(0x01, 0x05, hdr1.StreamId, trailersOnly);
                    return;
                }

                // Attempt 2+: validate Bearer header and serve ListTriggerableActions + 20 Hz TelemetryStream
                List<KeyValuePair<string, string>> reqH = MockH2Server.DecodeClientHeaders(hdr1.Payload);
                string auth = MockH2Server.FindHeader(reqH, "authorization");
                if (!string.Equals(auth, "Bearer " + validPass, StringComparison.Ordinal))
                {
                    byte[] fail = MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                    {
                        new KeyValuePair<string, string>(":status", "200"),
                        new KeyValuePair<string, string>("content-type", "application/grpc"),
                        new KeyValuePair<string, string>("grpc-status", "16")
                    });
                    conn.SendFrame(0x01, 0x05, hdr1.StreamId, fail);
                    return;
                }

                // Handle ListTriggerableActions
                ListTriggerableActionsResponse ar = new ListTriggerableActionsResponse();
                TriggerableAction act = new TriggerableAction();
                act.ActionName = "v_lights";
                act.Category = "lights";
                ar.Actions.Add(act);
                conn.SendFrame(0x01, 0x04, hdr1.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>(":status", "200"),
                    new KeyValuePair<string, string>("content-type", "application/grpc")
                }));
                conn.SendFrame(0x00, 0x00, hdr1.StreamId, MockH2Server.FrameGrpc(ProtoWireDecoder.EncodeListTriggerableActionsResponse(ar)));
                conn.SendFrame(0x01, 0x05, hdr1.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>("grpc-status", "0")
                }));

                // Read TelemetryStream request
                MockH2Frame hdr2 = conn.ReadFrame();
                while (hdr2.Type == 0x04 || hdr2.Type == 0x08) hdr2 = conn.ReadFrame();
                conn.ReadToStreamEnd(hdr2.StreamId);

                conn.SendFrame(0x01, 0x04, hdr2.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>(":status", "200"),
                    new KeyValuePair<string, string>("content-type", "application/grpc")
                }));

                for (int i = 0; i < 15; i++)
                {
                    TelemetryStreamResponse msg = new TelemetryStreamResponse();
                    msg.Header = new FrameHeader();
                    msg.Header.Sequence = (ulong)(i + 1);
                    msg.Header.GameTimeUnixMs = 1797783869000L + i * 50L;
                    msg.Game = new GameFrame();
                    msg.Game.State = GameState.InGame;
                    msg.Game.Debug = new GameDebugInfo();
                    msg.Game.Debug.UniverseTimeUnixMs = 32245525614829L + i * 50L;
                    msg.Game.Debug.HasShardId = true;
                    msg.Game.Debug.ShardId = "pub_mock";

                    msg.Actor = new ActorFrame();
                    msg.Actor.State = new ActorState();
                    msg.Actor.State.PlayerName = "skollatine";
                    msg.Actor.State.Locomotion = ActorLocomotionState.Seated;
                    msg.Actor.State.CrewRole = ActorCrewRole.Pilot;
                    msg.Actor.State.SeatName = "PilotSeat";
                    msg.Actor.State.HasOperatorMode = true;
                    msg.Actor.State.OperatorMode = ActorOperatorMode.Combat;
                    msg.Actor.Vitals = new ActorVitals();
                    msg.Actor.Vitals.Health = new Gauge();
                    msg.Actor.Vitals.Health.Current = 97.5f;

                    msg.Vehicle = new VehicleFrame();
                    msg.Vehicle.State = new VehicleState();
                    msg.Vehicle.State.Name = "F7A Hornet Mk II";
                    msg.Vehicle.State.ClassName = "ANVL_Hornet_F7A_Mk2";
                    msg.Vehicle.State.Type = VehicleType.Spaceship;
                    msg.Vehicle.State.MasterMode = new VehicleMasterModeState();
                    msg.Vehicle.State.MasterMode.Mode = VehicleMasterMode.Scm;
                    msg.Vehicle.State.Flight = new VehicleFlight();
                    msg.Vehicle.State.Flight.Instruments = new VehicleFlightInstruments();
                    msg.Vehicle.State.Flight.Instruments.Speed = 142.0f;

                    if (i == 2)
                    {
                        msg.Events = new EventsFrame();
                        GameEvent ev1 = new GameEvent();
                        ev1.Type = GameEventType.ActorEnterSeat;
                        msg.Events.Events.Add(ev1);
                    }
                    else if (i == 5)
                    {
                        msg.Events = new EventsFrame();
                        GameEvent ev2 = new GameEvent();
                        ev2.Type = GameEventType.ActorDowned;
                        msg.Events.Events.Add(ev2);
                    }

                    conn.SendFrame(0x00, 0x00, hdr2.StreamId, MockH2Server.FrameGrpc(ProtoWireDecoder.EncodeTelemetryStreamResponse(msg)));
                    Thread.Sleep(45);
                }

                // Keep stream open until test harness signals stop (bounded safety timeout)
                serverRelease.Wait(8000);
            }))
            {
                ClientConfig cfg = new ClientConfig();
                cfg.Grpc.Host = "127.0.0.1";
                cfg.Grpc.Port = server.Port;
                cfg.Grpc.Passphrase = validPass;
                cfg.Ocr.TargetHz = 30;
                cfg.Ocr.WorkerCount = 2;

                string[] sampleLines = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: 92 4 -35 FOV: 71",
                    "Zone: ANVL_Hornet_F7A_Mk2_200000303986 Pos: 0.00m 5.06m 0.47m",
                    "Planet:stanton4 (Load Complete)",
                    "CamPos Planet Zone: -811597.543805 578733.512772 -103952.351270",
                    "Radius: 1000000.000000 ElevationUnderCam: 682.500000 Altitude 1529.624878"
                };

                using (Bitmap validBmp = OcrAndParserTests.RenderDisplayInfoBitmap(780, 220, 14.0f, sampleLines))
                using (Bitmap blankBmp = new Bitmap(128, 64, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(blankBmp)) { g.Clear(Color.Black); }

                    int toggleCounter = 0;
                    Func<long, Bitmap> frameSelector = delegate(long idx)
                    {
                        int c = Interlocked.Increment(ref toggleCounter);
                        // Inject occasional blank OCR frame to verify degraded emission (OcrOk=false)
                        if (c >= 12 && c <= 14)
                        {
                            return (Bitmap)blankBmp.Clone();
                        }
                        return (Bitmap)validBmp.Clone();
                    };

                    InMemoryRingSink ring = new InMemoryRingSink(256);
                    DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();

                    using (SyntheticCaptureSource cap = new SyntheticCaptureSource(frameSelector))
                    using (WinRtDisplayInfoOcrEngine ocr = new WinRtDisplayInfoOcrEngine("en-US", true))
                    using (GrpcTelemetryMonitor grpc = new GrpcTelemetryMonitor("127.0.0.1", server.Port, validPass, 5000))
                    using (TelemetryFusionEngine engine = new TelemetryFusionEngine(cfg, cap, ocr, grpc, ring, metrics))
                    {
                        grpc.AuthBackoffInitialMs = 250;
                        // Warm up WinRT OCR
                        ocr.RecognizeLines(validBmp);

                        engine.Start();
                        grpc.Start();

                        // Poll until reconnect + degraded OCR + both deduplicated events are observed (avoids slow-CI wall-clock flakes)
                        bool isCi = string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
                        DateTime deadline = DateTime.UtcNow.AddMilliseconds(isCi ? 7000 : 2500);
                        while (DateTime.UtcNow < deadline)
                        {
                            IList<UnifiedTelemetryFrame> snap = ring.Snapshot();
                            if (snap.Count >= 18)
                            {
                                bool hasDisc = false;
                                bool hasCoupled = false;
                                bool hasBlank = false;
                                int eEnter = 0;
                                int eDown = 0;
                                for (int k = 0; k < snap.Count; k++)
                                {
                                    UnifiedTelemetryFrame sf = snap[k];
                                    if (!sf.SourceStatus.GrpcConnected) hasDisc = true;
                                    if (sf.SourceStatus.GrpcConnected && sf.SourceStatus.OcrOk) hasCoupled = true;
                                    if (!sf.SourceStatus.OcrOk) hasBlank = true;
                                    if (sf.Events != null)
                                    {
                                        for (int ei = 0; ei < sf.Events.Count; ei++)
                                        {
                                            if (sf.Events[ei] == "GAME_EVENT_TYPE_ACTOR_ENTER_SEAT") eEnter++;
                                            if (sf.Events[ei] == "GAME_EVENT_TYPE_ACTOR_DOWNED") eDown++;
                                        }
                                    }
                                }
                                if (hasDisc && hasCoupled && hasBlank && eEnter >= 1 && eDown >= 1)
                                {
                                    // Brief settle window to confirm deduplication does not re-emit events
                                    Thread.Sleep(250);
                                    break;
                                }
                            }
                            Thread.Sleep(50);
                        }

                        serverRelease.Set();
                        engine.Stop();
                        grpc.Stop();
                    }

                    IList<UnifiedTelemetryFrame> frames = ring.Snapshot();
                    AssertTrue(frames.Count >= 18, "Expected >= 18 emitted frames, got " + frames.Count);

                    bool sawDisconnectedBeforeRecovery = false;
                    bool sawCoupledFrame = false;
                    bool sawBlankOcrDegraded = false;
                    int enterSeatCount = 0;
                    int downedCount = 0;

                    for (int i = 0; i < frames.Count; i++)
                    {
                        UnifiedTelemetryFrame f = frames[i];
                        if (!f.SourceStatus.GrpcConnected)
                        {
                            sawDisconnectedBeforeRecovery = true;
                            AssertTrue(!f.SourceStatus.GrpcSeq.HasValue && !f.SourceStatus.GrpcAgeMs.HasValue,
                                "Disconnected frame must have null GrpcSeq/GrpcAgeMs");
                        }
                        if (f.SourceStatus.GrpcConnected && f.SourceStatus.OcrOk)
                        {
                            sawCoupledFrame = true;
                            AssertEqual("PLANET_FIXED", f.Location.WorldFrame, "Coupled WorldFrame");
                            AssertEqual("stanton4", f.Location.Planet, "Coupled Planet");
                            AssertTrue(f.Look.CamDir != null && f.Look.FovDeg.HasValue, "Coupled Look");
                            AssertEqual("F7A Hornet Mk II", f.Vehicle.Name, "Coupled Vehicle.Name");
                            AssertEqual("ACTOR_LOCOMOTION_STATE_SEATED", f.Actor.Locomotion, "Coupled Actor.Locomotion");
                            AssertTrue(f.Movement.GrpcSpeedMps.HasValue && Math.Abs(f.Movement.GrpcSpeedMps.Value - 142.0) < 0.1,
                                "Coupled GrpcSpeedMps");
                            AssertTrue(f.SourceStatus.GrpcAgeMs.HasValue && f.SourceStatus.GrpcAgeMs.Value >= 0.0,
                                "Coupled GrpcAgeMs >= 0");
                            AssertTrue(f.UniverseTimeUnixMs.HasValue && f.UniverseTimeUnixMs.Value > 0,
                                "Coupled UniverseTimeUnixMs");
                        }
                        if (!f.SourceStatus.OcrOk)
                        {
                            sawBlankOcrDegraded = true;
                            AssertTrue(f.SourceStatus.OcrConfidence == 0.0, "Degraded OCR confidence == 0");
                        }
                        if (f.Events != null)
                        {
                            for (int e = 0; e < f.Events.Count; e++)
                            {
                                if (f.Events[e] == "GAME_EVENT_TYPE_ACTOR_ENTER_SEAT") enterSeatCount++;
                                if (f.Events[e] == "GAME_EVENT_TYPE_ACTOR_DOWNED") downedCount++;
                            }
                        }
                    }

                    AssertTrue(sawDisconnectedBeforeRecovery, "Expected initial degraded frames while gRPC reconnecting");
                    AssertTrue(sawCoupledFrame, "Expected coupled OCR+gRPC frames after reconnect");
                    AssertTrue(sawBlankOcrDegraded, "Expected degraded frame when OCR fails");
                    AssertEqual(1, enterSeatCount, "ActorEnterSeat emitted exactly once");
                    AssertEqual(1, downedCount, "ActorDowned emitted exactly once");
                }
            }
            }
            finally
            {
                serverRelease.Set();
                serverRelease.Dispose();
            }
        }

        private static void TestSustained30HzBenchmark(string repoRoot)
        {
            bool isCi = string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
            int minFrames = isCi ? 15 : 85;
            string tempJsonl = Path.Combine(Path.GetTempPath(), "apsil_bench_30hz_" + Guid.NewGuid().ToString("N") + ".jsonl");

            try
            {
                using (MockH2Server server = new MockH2Server("bench-pass", null, null, 50))
                using (Bitmap sampleBmp = SyntheticTestFixtures.CreateDisplayInfoBitmap())
                using (WinRtDisplayInfoOcrEngine ocr = new WinRtDisplayInfoOcrEngine("en-US", true))
                {
                    // Warm up WinRT OCR before timing the 3.0s sustained cadence window
                    IList<string> warm = ocr.RecognizeLines(sampleBmp);
                    if (warm == null || warm.Count == 0)
                    {
                        throw new InvalidOperationException("Warm-up OCR failed.");
                    }

                    ClientConfig cfg = new ClientConfig();
                    cfg.Grpc.Host = "127.0.0.1";
                    cfg.Grpc.Port = server.Port;
                    cfg.Grpc.Passphrase = "bench-pass";
                    cfg.Ocr.TargetHz = 30;
                    cfg.Ocr.WorkerCount = 2;
                    cfg.Ocr.EnableRowBandPacking = true;

                    DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();
                    List<Exception> sinkErrors = new List<Exception>();

                    using (SyntheticCaptureSource cap = new SyntheticCaptureSource(delegate(long idx) { return (Bitmap)sampleBmp.Clone(); }))
                    using (GrpcTelemetryMonitor grpc = new GrpcTelemetryMonitor("127.0.0.1", server.Port, "bench-pass", 5000))
                    using (JsonlFileSink fileSink = new JsonlFileSink(tempJsonl, true))
                    using (CompositeSink composite = new CompositeSink(new ITelemetrySink[] { fileSink }, delegate(Exception ex)
                    {
                        lock (sinkErrors) { sinkErrors.Add(ex); }
                    }))
                    using (TelemetryFusionEngine engine = new TelemetryFusionEngine(cfg, cap, ocr, grpc, composite, metrics, tempJsonl))
                    {
                        grpc.Start();
                        DateTime waitConn = DateTime.UtcNow.AddMilliseconds(2000);
                        while (grpc.Status != GrpcConnectionStatus.Connected && DateTime.UtcNow < waitConn)
                        {
                            Thread.Sleep(20);
                        }

                        Stopwatch sw = Stopwatch.StartNew();
                        engine.Start();
                        Thread.Sleep(3050);
                        engine.Stop();
                        sw.Stop();
                        grpc.Stop();

                        long emitted = metrics.TotalFrames;
                        double elapsedSec = sw.Elapsed.TotalSeconds;
                        Console.WriteLine("    [Benchmark] 30 Hz sustained: " + emitted + " frames in " +
                                          elapsedSec.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                                          " s (" + (emitted / elapsedSec).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                                          " Hz), avg OCR " + metrics.AvgOcrLatencyMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                                          " ms, threshold >= " + minFrames + ", ci=" + isCi);

                        if (sinkErrors.Count > 0)
                        {
                            throw new InvalidOperationException("Sink error during benchmark: " + sinkErrors[0].Message);
                        }
                        if (emitted < minFrames)
                        {
                            throw new InvalidOperationException("Sustained cadence below threshold: expected >= " + minFrames + " frames in 3s, got " + emitted);
                        }
                    }
                }

                string[] lines = File.ReadAllLines(tempJsonl, Utf8);
                if (lines.Length < minFrames)
                {
                    throw new InvalidOperationException("JSONL file line count < " + minFrames + ": " + lines.Length);
                }

                ulong prevSeq = 0;
                double prevMono = -1.0;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue;
                    Dictionary<string, object> obj = JsonUtil.ParseObject(lines[i]);
                    ulong seq;
                    double mono;
                    if (!JsonUtil.TryGetULong(obj["frame_seq"], out seq) || seq <= prevSeq)
                    {
                        throw new InvalidOperationException("Non-monotonic frame_seq at line " + i);
                    }
                    if (!JsonUtil.TryGetDouble(obj["monotonic_ms"], out mono) || mono <= prevMono)
                    {
                        throw new InvalidOperationException("Non-monotonic monotonic_ms at line " + i);
                    }
                    prevSeq = seq;
                    prevMono = mono;
                }
            }
            finally
            {
                try { if (File.Exists(tempJsonl)) File.Delete(tempJsonl); } catch { }
            }
        }

        private static void TestStrictMonotonicSinkOrderUnderTwoWorkers()
        {
            for (int cycle = 0; cycle < 3; cycle++)
            {
                string tempJsonl = Path.Combine(Path.GetTempPath(), "sc_order_test_" + Guid.NewGuid().ToString("N") + ".jsonl");
                try
                {
                    ClientConfig cfg = new ClientConfig();
                    cfg.Ocr.TargetHz = 30;
                    cfg.Ocr.WorkerCount = 2;

                    InMemoryRingSink ring = new InMemoryRingSink(256);
                    DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();

                    using (Bitmap bmp = new Bitmap(120, 40, PixelFormat.Format32bppArgb))
                    using (SyntheticCaptureSource cap = new SyntheticCaptureSource(delegate(long idx) { return (Bitmap)bmp.Clone(); }))
                    using (StaggeredOcrEngine ocr = new StaggeredOcrEngine())
                    using (JsonlFileSink fileSink = new JsonlFileSink(tempJsonl, true))
                    using (DelayFirstWriteSink delayWrapper = new DelayFirstWriteSink(fileSink, 18))
                    using (CompositeSink composite = new CompositeSink(delayWrapper, ring))
                    using (TelemetryFusionEngine engine = new TelemetryFusionEngine(cfg, cap, ocr, null, composite, metrics, tempJsonl))
                    {
                        engine.Start();
                        Thread.Sleep(550);
                        engine.Stop();
                    }

                    string[] lines = File.ReadAllLines(tempJsonl, Utf8);
                    AssertTrue(lines.Length >= 8, "Cycle " + cycle + " emitted >= 8 lines, got " + lines.Length);

                    double prevMono = -1.0;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        Dictionary<string, object> obj = JsonUtil.ParseObject(lines[i]);
                        ulong seq;
                        double mono;
                        AssertTrue(JsonUtil.TryGetULong(obj["frame_seq"], out seq), "frame_seq present at line " + i);
                        AssertEqual((ulong)(i + 1), seq, "Strict sequential frame_seq at line " + i + " (cycle " + cycle + ")");
                        AssertTrue(JsonUtil.TryGetDouble(obj["monotonic_ms"], out mono), "monotonic_ms present at line " + i);
                        if (mono < prevMono)
                        {
                            throw new InvalidOperationException("Non-monotonic monotonic_ms at line " + i + ": " + mono + " < " + prevMono);
                        }
                        prevMono = mono;
                    }

                    IList<UnifiedTelemetryFrame> snap = ring.Snapshot();
                    AssertEqual(lines.Length, snap.Count, "Ring count matches JSONL count");
                    for (int i = 0; i < snap.Count; i++)
                    {
                        AssertEqual((ulong)(i + 1), snap[i].FrameSeq, "Ring sequential frame_seq at " + i);
                    }
                }
                finally
                {
                    try { if (File.Exists(tempJsonl)) File.Delete(tempJsonl); } catch { }
                }
            }
        }

        private sealed class StaggeredOcrEngine : IOcrEngine
        {
            private int _workerSeq;
            private readonly int _workerId;
            private int _callCount;

            public StaggeredOcrEngine()
                : this(0)
            {
            }

            private StaggeredOcrEngine(int workerId)
            {
                _workerId = workerId;
            }

            public IOcrEngine CreateWorkerInstance()
            {
                int id = Interlocked.Increment(ref _workerSeq);
                return new StaggeredOcrEngine(id);
            }

            public IList<string> RecognizeLines(Bitmap regionBitmap)
            {
                int n = Interlocked.Increment(ref _callCount);
                // Stagger completion timing across the 2 workers so out-of-order races would trigger if unguarded
                if (_workerId == 1 && n == 1)
                {
                    Thread.Sleep(20);
                }
                else if ((_workerId + n) % 2 == 0)
                {
                    Thread.Sleep(8);
                }
                return new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: 92 4 -35 FOV: 71",
                    "Planet:stanton4 (Load Complete)",
                    "CamPos Planet Zone: -811597.54 578733.51 -103952.35"
                };
            }

            public void Dispose()
            {
            }
        }

        private sealed class DelayFirstWriteSink : ITelemetrySink
        {
            private readonly ITelemetrySink _inner;
            private readonly int _delayMs;
            private int _first;

            public DelayFirstWriteSink(ITelemetrySink inner, int delayMs)
            {
                _inner = inner;
                _delayMs = delayMs;
            }

            public void OnFrame(UnifiedTelemetryFrame frame)
            {
                if (Interlocked.CompareExchange(ref _first, 1, 0) == 0 && _delayMs > 0)
                {
                    Thread.Sleep(_delayMs);
                }
                _inner.OnFrame(frame);
            }

            public void Flush()
            {
                _inner.Flush();
            }

            public void Dispose()
            {
            }
        }

        private static void TestV011OutlierSignFlipSpeedAndShipLocal()
        {
            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5, 5);
            bool rej;
            Vec3 pos;
            Vec3 vel;
            double? spd;

            // 1) Reproduce frame 339 -> 341 -> 342 Y-axis sign flip across PLANET_COARSE -> SOLAR_SYSTEM (V0.2.1 auto-repaired)
            DisplayInfoSnapshot f339 = MakePlanetSnap(null, "PLANET_COARSE", 20243760318.0, 33468394586.2, -17085695.2);
            filter.Apply(f339, 1000.0, 34.8, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "f339 baseline accepted");

            DisplayInfoSnapshot f341 = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243760320.9, -33468394588.2, -17085699.2);
            filter.Apply(f341, 1200.0, 38.4, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "f341 Y sign flip must be automatically repaired even on frame switch");
            AssertClose(33468394588.2, pos.Y, 0.1, "f341 repairs Y to positive");

            DisplayInfoSnapshot f342 = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243760323.0, 33468394590.0, -17085701.0);
            filter.Apply(f342, 1400.0, 40.5, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "f342 true positive Y accepted");
            AssertClose(33468394590.0, pos.Y, 0.1, "f342 Y updated");

            // 2) On-foot 10 km digit flip (grpcSpeedMps == null) rejected (no 300,000 m/s spike)
            filter.Reset();
            DisplayInfoSnapshot foot0 = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243760308.0, 33468394581.8, -17085687.1);
            filter.Apply(foot0, 1000.0, null, null, null, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "foot0 baseline accepted");

            DisplayInfoSnapshot footGlitch = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243750308.0, 33468394581.8, -17085687.1);
            filter.Apply(footGlitch, 1066.0, null, null, null, out rej, out pos, out vel, out spd);
            AssertTrue(rej, "On-foot 10 km digit flip must be rejected");
            AssertTrue(!spd.HasValue, "No speed spike emitted on digit flip");

            // 3) Flight spike at dt = 2.0s with grpcSpeedMps = 183.0 m/s -> 11 km jump rejected
            filter.Reset();
            DisplayInfoSnapshot fly0 = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243760000.0, 33468394581.8, -17085687.1);
            filter.Apply(fly0, 1000.0, 183.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "fly0 baseline accepted");

            DisplayInfoSnapshot flySpike = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243771000.0, 33468394581.8, -17085687.1);
            filter.Apply(flySpike, 3000.0, 183.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(rej, "Flight 11 km jump at dt=2s must be rejected");

            // 4) SOLAR_SYSTEM <-> ROOT compatibility does not blindly accept a 50 km jump
            filter.Reset();
            DisplayInfoSnapshot s0 = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243760000.0, 33468394581.8, -17085687.1);
            filter.Apply(s0, 1000.0, 100.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "s0 baseline accepted");

            DisplayInfoSnapshot rJump = MakePlanetSnap(null, "ROOT", 20243810000.0, 33468394581.8, -17085687.1);
            filter.Apply(rJump, 1066.0, 100.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(rej, "SOLAR_SYSTEM -> ROOT 50 km jump must be rejected");

            // 5) Ship-local velocity fallback + ClientId/ShipZone stabilization in TelemetryFusionEngine
            ClientConfig cfg = new ClientConfig();
            cfg.Ocr.TargetHz = 30;
            cfg.Ocr.WorkerCount = 1;
            InMemoryRingSink ring = new InMemoryRingSink(64);
            DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();

            using (Bitmap bmp = new Bitmap(64, 32, PixelFormat.Format32bppArgb))
            using (SyntheticCaptureSource cap = new SyntheticCaptureSource(delegate(long idx) { return (Bitmap)bmp.Clone(); }))
            using (ShipWalkOcrEngine ocr = new ShipWalkOcrEngine())
            using (TelemetryFusionEngine engine = new TelemetryFusionEngine(cfg, cap, ocr, null, ring, metrics))
            {
                engine.Start();
                Thread.Sleep(350);
                engine.Stop();
            }

            IList<UnifiedTelemetryFrame> frames = ring.Snapshot();
            AssertTrue(frames.Count >= 5, "Expected >= 5 ship-walk frames, got " + frames.Count);

            bool sawShipWalkSpeed = false;
            bool sawClientIdStabilized = false;
            bool sawShipZoneStabilized = false;
            for (int i = 0; i < frames.Count; i++)
            {
                UnifiedTelemetryFrame f = frames[i];
                if (f.Location.WorldFrame == "NONE" && f.Movement.OcrSpeedMps.HasValue &&
                    f.Movement.OcrSpeedMps.Value > 0.5 && f.Movement.OcrSpeedMps.Value < 10.0)
                {
                    sawShipWalkSpeed = true;
                }
                if (i >= 4 && f.Identity.ClientId == "204100509301")
                {
                    sawClientIdStabilized = true;
                }
                if (i >= 2 && f.Location.ShipZone == "RSI Apollo_Triage 200000009684")
                {
                    sawShipZoneStabilized = true;
                }
            }
            AssertTrue(sawShipWalkSpeed, "Expected walking speed computed from ShipLocalPosM when world_pos_m is NONE");
            AssertTrue(sawClientIdStabilized, "Expected ClientId stabilized to majority 204100509301");
            AssertTrue(sawShipZoneStabilized, "Expected ShipZone stabilized to clean ASCII name");
        }

        private sealed class ShipWalkOcrEngine : IOcrEngine
        {
            private int _step;

            public IOcrEngine CreateWorkerInstance()
            {
                return this;
            }

            public IList<string> RecognizeLines(Bitmap regionBitmap)
            {
                int k = Interlocked.Increment(ref _step);
                double yPos = 23.00 - (k * 0.08);
                string clientId = (k == 5) ? "204106589401" : "204100509301";
                string shipZone = (k == 4) ? "RSI A\u00F8olto Triaae 200000009684" : "RSI Apollo_Triage 200000009684";
                return new string[]
                {
                    "Client: skollatine Id: " + clientId,
                    "CamDir: 35 10 138 FOV: 71",
                    "Zone: " + shipZone + " Pos: -1.45m " + yPos.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "m -0.55m"
                };
            }

            public void Dispose()
            {
            }
        }

        private static void TestV012PlanetaryRotationAglFltMaxAndSeatedSpeed()
        {
            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5, 5);
            bool rej;
            Vec3 pos;
            Vec3 vel;
            double? spd;

            // 1) PLANET_COARSE -> PLANET_FIXED shares same planet origin -> continuous speed, no baseline reset
            DisplayInfoSnapshot pc = MakePlanetSnap("OOC_Stanton_2a", "PLANET_COARSE", 16451.9, -418603.7, 197000.4);
            filter.Apply(pc, 1000.0, 200.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "PLANET_COARSE baseline accepted");

            DisplayInfoSnapshot pf = MakePlanetSnap("OOC_Stanton_2a", "PLANET_FIXED", 16451.9, -418583.7, 197000.4);
            filter.Apply(pf, 1100.0, 200.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "PLANET_COARSE -> PLANET_FIXED accepted without reset");
            AssertTrue(spd.HasValue && spd.Value > 150.0 && spd.Value < 250.0, "Continuous speed preserved across PLANET_COARSE -> PLANET_FIXED");

            // 2) Stationary ship (grpcSpeed=0) in SOLAR_SYSTEM drifting at 250 m/s (planetary rotation) accepted
            filter.Reset();
            DisplayInfoSnapshot sol0 = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243760000.0, 33468394000.0, -17085687.0);
            filter.Apply(sol0, 1000.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "SOLAR_SYSTEM baseline accepted");

            DisplayInfoSnapshot sol1 = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243760025.0, 33468394000.0, -17085687.0);
            filter.Apply(sol1, 1100.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "SOLAR_SYSTEM 250 m/s planetary rotation drift accepted at grpcSpeed=0");
            AssertTrue(spd.HasValue && Math.Abs(spd.Value - 250.0) < 5.0, "SOLAR_SYSTEM drift speed ~250 m/s");

            // 3) Mock gRPC with RadarAltitude = float.MaxValue + SEATED + GrpcSpeed = 400 m/s
            const string pass = "v012-test-pass";
            using (MockH2Server server = new MockH2Server(delegate(MockH2Connection conn)
            {
                conn.Handshake(true);
                MockH2Frame hdr1 = conn.ReadFrame();
                while (hdr1.Type == 0x04 || hdr1.Type == 0x08) hdr1 = conn.ReadFrame();
                conn.ReadToStreamEnd(hdr1.StreamId);

                ListTriggerableActionsResponse ar = new ListTriggerableActionsResponse();
                conn.SendFrame(0x01, 0x04, hdr1.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>(":status", "200"),
                    new KeyValuePair<string, string>("content-type", "application/grpc")
                }));
                conn.SendFrame(0x00, 0x00, hdr1.StreamId, MockH2Server.FrameGrpc(ProtoWireDecoder.EncodeListTriggerableActionsResponse(ar)));
                conn.SendFrame(0x01, 0x05, hdr1.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>("grpc-status", "0")
                }));

                MockH2Frame hdr2 = conn.ReadFrame();
                while (hdr2.Type == 0x04 || hdr2.Type == 0x08) hdr2 = conn.ReadFrame();
                conn.ReadToStreamEnd(hdr2.StreamId);
                conn.SendFrame(0x01, 0x04, hdr2.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>(":status", "200"),
                    new KeyValuePair<string, string>("content-type", "application/grpc")
                }));

                for (int i = 0; i < 20; i++)
                {
                    TelemetryStreamResponse msg = new TelemetryStreamResponse();
                    msg.Header = new FrameHeader();
                    msg.Header.Sequence = (ulong)(i + 1);
                    msg.Header.GameTimeUnixMs = 1797797056000L + i * 50L;
                    msg.Actor = new ActorFrame();
                    msg.Actor.State = new ActorState();
                    msg.Actor.State.Locomotion = ActorLocomotionState.Seated;
                    msg.Actor.State.CrewRole = ActorCrewRole.Pilot;
                    msg.Vehicle = new VehicleFrame();
                    msg.Vehicle.State = new VehicleState();
                    msg.Vehicle.State.Name = "Aegis Vanguard Hoplite";
                    msg.Vehicle.State.ClassName = "AEGS_Vanguard_Hoplite";
                    msg.Vehicle.State.Flight = new VehicleFlight();
                    msg.Vehicle.State.Flight.Instruments = new VehicleFlightInstruments();
                    msg.Vehicle.State.Flight.Instruments.Speed = 400.0f;
                    msg.Vehicle.State.Flight.Instruments.RadarAltitude = float.MaxValue;
                    conn.SendFrame(0x00, 0x00, hdr2.StreamId, MockH2Server.FrameGrpc(ProtoWireDecoder.EncodeTelemetryStreamResponse(msg)));
                    Thread.Sleep(40);
                }
            }))
            {
                ClientConfig cfg = new ClientConfig();
                cfg.Grpc.Host = "127.0.0.1";
                cfg.Grpc.Port = server.Port;
                cfg.Grpc.Passphrase = pass;
                cfg.Ocr.TargetHz = 30;
                cfg.Ocr.WorkerCount = 1;

                InMemoryRingSink ring = new InMemoryRingSink(64);
                DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();

                using (Bitmap bmp = new Bitmap(64, 32, PixelFormat.Format32bppArgb))
                using (SyntheticCaptureSource cap = new SyntheticCaptureSource(delegate(long idx) { return (Bitmap)bmp.Clone(); }))
                using (SeatedNoWorldOcrEngine ocr = new SeatedNoWorldOcrEngine())
                using (GrpcTelemetryMonitor grpc = new GrpcTelemetryMonitor("127.0.0.1", server.Port, pass, 5000))
                using (TelemetryFusionEngine engine = new TelemetryFusionEngine(cfg, cap, ocr, grpc, ring, metrics))
                {
                    grpc.Start();
                    DateTime deadline = DateTime.UtcNow.AddMilliseconds(2000);
                    while (grpc.Status != GrpcConnectionStatus.Connected && DateTime.UtcNow < deadline)
                    {
                        Thread.Sleep(20);
                    }
                    engine.Start();
                    Thread.Sleep(350);
                    engine.Stop();
                    grpc.Stop();
                }

                IList<UnifiedTelemetryFrame> frames = ring.Snapshot();
                AssertTrue(frames.Count >= 5, "Expected >= 5 seated frames, got " + frames.Count);

                bool sawConnectedSeated = false;
                for (int i = 0; i < frames.Count; i++)
                {
                    UnifiedTelemetryFrame f = frames[i];
                    if (f.SourceStatus.GrpcConnected)
                    {
                        sawConnectedSeated = true;
                        AssertTrue(!f.Location.AglM.HasValue, "FLT_MAX RadarAltitude must be filtered to null");
                        AssertTrue(f.Location.WorldFrame == "NONE", "Test OCR has no world pos");
                        AssertTrue(!f.Movement.OcrSpeedMps.HasValue, "SEATED ship-local fallback must NOT emit fake 0.0 m/s speed");
                    }
                }
                AssertTrue(sawConnectedSeated, "Expected connected seated frames");
            }
        }

        private sealed class SeatedNoWorldOcrEngine : IOcrEngine
        {
            public IOcrEngine CreateWorkerInstance()
            {
                return this;
            }

            public IList<string> RecognizeLines(Bitmap regionBitmap)
            {
                return new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: 10 5 90 FOV: 71",
                    "Zone: AEGS Vanguard Hoplite 200000439287 Pos: 0.01m 13.32m 0.88m"
                };
            }

            public void Dispose()
            {
            }
        }

        private static void TestGdiRegionCaptureSmoke()
        {
            CaptureRegionConfig region = new CaptureRegionConfig();
            region.X = 0;
            region.Y = 0;
            region.Width = 320;
            region.Height = 200;

            using (GdiRegionCaptureSource src = new GdiRegionCaptureSource())
            {
                for (int i = 1; i <= 10; i++)
                {
                    using (CapturedFrame frame = src.CaptureRegion(region, i, i * 33.3))
                    {
                        AssertTrue(frame != null && frame.Image != null, "CapturedFrame.Image non-null");
                        AssertEqual(320, frame.Image.Width, "Captured width");
                        AssertEqual(200, frame.Image.Height, "Captured height");
                    }
                }
            }
        }

        private static void TestV021SignFlipRepairNoResyncAndDynamicGate()
        {
            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5, 5);
            bool rej;
            Vec3 pos;
            Vec3 vel;
            double? spd;

            // 1) 12 consecutive mono-axis Z sign-flip frames (seq 166..170 + 181..239 pattern) repaired without resync
            DisplayInfoSnapshot b0 = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243751669.9, 33468394665.6, -17085274.2);
            filter.Apply(b0, 1000.0, 45.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Initial SOLAR_SYSTEM baseline accepted");

            for (int k = 1; k <= 12; k++)
            {
                double expectedZ = -17085274.2 - k * 2.5;
                DisplayInfoSnapshot flipped = MakePlanetSnap(null, "SOLAR_SYSTEM",
                    20243751669.9 + k * 1.5, 33468394665.6 + k * 1.0, -expectedZ);
                filter.Apply(flipped, 1000.0 + k * 33.3, 45.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
                AssertTrue(!rej, "Consecutive mono-axis sign-flip frame " + k + " must be auto-repaired");
                AssertTrue(pos != null && pos.Z < 0.0, "Repaired Z stays negative at frame " + k);
                AssertClose(expectedZ, pos.Z, 0.1, "Repaired Z magnitude at frame " + k);
            }

            // Gap + another flipped Z frame still repairs and keeps negative Z baseline
            DisplayInfoSnapshot afterGapFlip = MakePlanetSnap(null, "SOLAR_SYSTEM",
                20243751700.0, 33468394690.0, 17085320.0);
            filter.Apply(afterGapFlip, 1900.0, 45.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Post-gap mono-axis sign flip repaired");
            AssertClose(-17085320.0, pos.Z, 0.1, "Post-gap Z stays negative");

            // Unrepairable mono-axis sign-flip (X jumps 1500 m < 5000 m delta gate, so TryRepairSignFlip triggers yet residual step fails speed gate) repeated 8 times must NEVER trigger baseline resync
            for (int r = 1; r <= 8; r++)
            {
                DisplayInfoSnapshot badFlipJump = MakePlanetSnap(null, "SOLAR_SYSTEM",
                    20243753200.0 + r * 2.0, 33468394690.0, 17085322.0);
                filter.Apply(badFlipJump, 1900.0 + r * 33.3, 45.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
                AssertTrue(rej, "Unrepairable sign-flip + jump " + r + "/8 rejected");
                AssertTrue(pos != null && pos.Z < 0.0, "Held baseline keeps negative Z without resyncing to +Z");
            }

            // 9th normal frame near original baseline must still be accepted cleanly (proving baseline never resynced)
            DisplayInfoSnapshot normalContinue = MakePlanetSnap(null, "SOLAR_SYSTEM",
                20243751702.0, 33468394692.0, -17085322.0);
            filter.Apply(normalContinue, 2200.0, 45.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Normal frame after 8 unrepairable sign-flip rejections still matches original baseline");
            AssertClose(-17085322.0, pos.Z, 0.1, "Original negative Z preserved");

            // Explicit Gate-2 regression: >= 6 consecutive samples combining Z sign flip (+17085000) with simultaneous 50002 m (>= 5000 m) X jump
            filter.Reset();
            DisplayInfoSnapshot sfBase = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243751700.0, 33468394690.0, -17085000.0);
            filter.Apply(sfBase, 1000.0, 45.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Sign-flip + 50 km jump baseline accepted");

            for (int r = 1; r <= 7; r++)
            {
                DisplayInfoSnapshot badFlipJump = MakePlanetSnap(null, "SOLAR_SYSTEM",
                    20243751700.0 + 50002.0 + r * 2.0, 33468394690.0, 17085000.0);
                filter.Apply(badFlipJump, 1000.0 + r * 33.3, 45.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
                AssertTrue(rej, "Sign-flip + 50002 m X jump " + r + "/7 must be rejected");
                AssertTrue(pos != null && pos.Z < 0.0, "Held position keeps negative -17085000 Z at " + r + "/7");
            }

            DisplayInfoSnapshot postBadFlipNormal = MakePlanetSnap(null, "SOLAR_SYSTEM",
                20243751704.0, 33468394692.0, -17085000.0);
            filter.Apply(postBadFlipNormal, 1300.0, 45.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Subsequent normal -17085000 sample accepted without baseline resync onto flipped +17085000");
            AssertClose(-17085000.0, pos.Z, 0.1, "Z remains -17085000 after 7 badFlipJump rejections");

            // 2) Out-of-scale > 1e12 m in SOLAR_SYSTEM and ROOT rejected immediately without baseline resync
            for (int s = 1; s <= 6; s++)
            {
                DisplayInfoSnapshot hugeSolar = MakePlanetSnap(null, "SOLAR_SYSTEM",
                    20243751702.0, 3.346839315006E+15 + s * 100.0, -17085322.0);
                filter.Apply(hugeSolar, 2200.0 + s * 33.3, 45.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
                AssertTrue(rej, "Out-of-scale >1e12 SOLAR_SYSTEM frame " + s + "/6 must be rejected");
                AssertTrue(pos != null && Math.Abs(pos.Y) < 1e12, "Out-of-scale >1e12 never enters stabilized position");
            }

            DisplayInfoSnapshot hugeRoot = MakePlanetSnap(null, "ROOT", 3.34e14, 0.0, 0.0);
            filter.Apply(hugeRoot, 2500.0, 45.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(rej, "Out-of-scale >1e12 ROOT frame must be rejected");
            AssertTrue(pos != null && Math.Abs(pos.X) < 1e12, "ROOT out-of-scale holds clean baseline");

            // Fresh filter must also reject > 1e12 on frame 1 (never adopt > 1e12 as initial baseline)
            PhysicsOutlierFilter freshFilter = new PhysicsOutlierFilter(1.5, 5);
            DisplayInfoSnapshot frame1Huge = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243760000.0, 3.346839315006E+15, -17085687.0);
            freshFilter.Apply(frame1Huge, 100.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(rej, "Frame 1 >1e12 must be rejected");
            AssertTrue(pos == null || Math.Abs(pos.Y) < 1e12, "Frame 1 >1e12 never adopted as baseline");

            // 3) Dynamic gate scaling with grpc_speed_mps + g_current and SOLAR_SYSTEM planetary rotation margin
            filter.Reset();
            DisplayInfoSnapshot pf0 = MakePlanetSnap("stanton4", "PLANET_FIXED", 0.0, 0.0, 0.0);
            filter.Apply(pf0, 1000.0, 50.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 0.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "PLANET_FIXED baseline accepted");

            // At dt=1.0s, grpcSpeed=50 m/s:
            // gCurrent=0.0 (clamped gEff=1.0) -> maxStep = (50*1.5+25)*1 + 0.5*(9.81+20)*1 + 5 = 119.9 m -> 150 m rejected
            DisplayInfoSnapshot pfLowG = MakePlanetSnap("stanton4", "PLANET_FIXED", 150.0, 0.0, 0.0);
            filter.Apply(pfLowG, 2000.0, 50.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 0.0, out rej, out pos, out vel, out spd);
            AssertTrue(rej, "150 m step in 1s at 50 m/s and 0 G must be rejected by dynamic gate");

            // At dt=1.0s, grpcSpeed=50 m/s, high-G maneuver gCurrent=12.0 -> maxStep = 100 + 0.5*(12*9.81+20) + 5 = 173.86 m -> 150 m accepted
            DisplayInfoSnapshot pfHighG = MakePlanetSnap("stanton4", "PLANET_FIXED", 150.0, 0.0, 0.0);
            filter.Apply(pfHighG, 2000.0, 50.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 12.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "150 m step in 1s at 50 m/s and 12 G must be accepted by dynamic gate");

            // SOLAR_SYSTEM planetary rotation margin (~550 m/s) at grpcSpeed=0
            filter.Reset();
            DisplayInfoSnapshot ss0 = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243760000.0, 33468394000.0, -17085687.0);
            filter.Apply(ss0, 1000.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "SOLAR_SYSTEM baseline accepted");

            DisplayInfoSnapshot ssRot = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243760450.0, 33468394000.0, -17085687.0);
            filter.Apply(ssRot, 2000.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "SOLAR_SYSTEM 450 m/s planetary rotation drift accepted at grpcSpeed=0");

            DisplayInfoSnapshot ssSpike = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243762950.0, 33468394000.0, -17085687.0);
            filter.Apply(ssSpike, 3000.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(rej, "SOLAR_SYSTEM 2500 m/s jump at grpcSpeed=0 must be rejected");
        }

        private static void TestV021SolarAndShipLocalFiltering()
        {
            const string pass = "v021-solar-ship-pass";
            using (MockH2Server server = new MockH2Server(pass, null, null, 30))
            {
                ClientConfig cfg = new ClientConfig();
                cfg.Grpc.Host = "127.0.0.1";
                cfg.Grpc.Port = server.Port;
                cfg.Grpc.Passphrase = pass;
                cfg.Ocr.TargetHz = 30;
                cfg.Ocr.WorkerCount = 1;

                InMemoryRingSink ring = new InMemoryRingSink(64);
                DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();

                using (Bitmap bmp = new Bitmap(64, 32, PixelFormat.Format32bppArgb))
                using (SyntheticCaptureSource cap = new SyntheticCaptureSource(delegate(long idx) { return (Bitmap)bmp.Clone(); }))
                using (V021SolarAndShipLocalOcrEngine ocr = new V021SolarAndShipLocalOcrEngine())
                using (GrpcTelemetryMonitor grpc = new GrpcTelemetryMonitor("127.0.0.1", server.Port, pass, 5000))
                using (TelemetryFusionEngine engine = new TelemetryFusionEngine(cfg, cap, ocr, grpc, ring, metrics))
                {
                    grpc.Start();
                    DateTime connDeadline = DateTime.UtcNow.AddMilliseconds(2000);
                    while (grpc.Status != GrpcConnectionStatus.Connected && DateTime.UtcNow < connDeadline)
                    {
                        Thread.Sleep(20);
                    }

                    engine.Start();
                    DateTime frameDeadline = DateTime.UtcNow.AddMilliseconds(2500);
                    while (ring.Snapshot().Count < 16 && DateTime.UtcNow < frameDeadline)
                    {
                        Thread.Sleep(20);
                    }
                    engine.Stop();
                    grpc.Stop();
                }

                IList<UnifiedTelemetryFrame> frames = ring.Snapshot();
                AssertTrue(frames.Count >= 16, "Expected >= 16 scripted frames, got " + frames.Count);

                // Frame indices are 0-based corresponding to script steps 1..15
                UnifiedTelemetryFrame fScale = frames[3]; // step 4: solar_pos_m 3.34e15 m
                AssertTrue(!fScale.SourceStatus.OcrOutlierRejected, "Step 4: solar spike must NOT mark PLANET_FIXED world_pos_m as ocr_outlier_rejected");
                AssertTrue(fScale.Location.SolarPosM != null && Math.Abs(fScale.Location.SolarPosM.Y) < 1e12,
                    "Step 4: 3.34e15 m solar spike filtered out (got Y=" + (fScale.Location.SolarPosM != null ? fScale.Location.SolarPosM.Y.ToString() : "null") + ")");

                UnifiedTelemetryFrame fJump = frames[4]; // step 5: solar_pos_m 20.2M km jump (20243528.2 m)
                AssertTrue(!fJump.SourceStatus.OcrOutlierRejected, "Step 5: solar jump must NOT mark PLANET_FIXED world_pos_m as ocr_outlier_rejected");
                AssertTrue(fJump.Location.SolarPosM != null && fJump.Location.SolarPosM.X > 20000000000.0,
                    "Step 5: 20.2M km solar jump rejected and held near 20.24e9 m");

                UnifiedTelemetryFrame fSolarFlip = frames[5]; // step 6: solar_pos_m Z sign flip (+17085600 m)
                AssertTrue(!fSolarFlip.SourceStatus.OcrOutlierRejected, "Step 6: solar sign flip repaired cleanly");
                AssertTrue(fSolarFlip.Location.SolarPosM != null && fSolarFlip.Location.SolarPosM.Z < -17000000.0,
                    "Step 6: solar_pos_m Z sign flip auto-repaired to negative");

                UnifiedTelemetryFrame fShipFlip = frames[6]; // step 7: ship_local_pos_m Y sign flip (-24.63 m)
                AssertTrue(!fShipFlip.SourceStatus.OcrOutlierRejected, "Step 7: ship_local sign flip must NOT mark world_pos_m as ocr_outlier_rejected");
                AssertTrue(fShipFlip.Location.ShipLocalPosM != null, "Step 7: ShipLocalPosM present");
                AssertClose(24.63, fShipFlip.Location.ShipLocalPosM.Y, 0.1, "Step 7: ship_local Y sign flip repaired to +24.63 m");

                UnifiedTelemetryFrame fShipSpike75 = frames[7]; // step 8: ship_local_pos_m 75.00 m spike
                AssertTrue(!fShipSpike75.SourceStatus.OcrOutlierRejected, "Step 8: ship_local 75 m spike must NOT mark world_pos_m as ocr_outlier_rejected");
                AssertTrue(fShipSpike75.Location.ShipLocalPosM != null && fShipSpike75.Location.ShipLocalPosM.Y < 30.0,
                    "Step 8: ship_local 75.00 m spike rejected/held near 24.63 m");

                UnifiedTelemetryFrame fShipSpike10 = frames[8]; // step 9: ship_local_pos_m -10.54 m X spike
                AssertTrue(fShipSpike10.Location.ShipLocalPosM != null && fShipSpike10.Location.ShipLocalPosM.X > 0.0,
                    "Step 9: ship_local -10.54 m X spike rejected/held near 1.50 m");

                UnifiedTelemetryFrame fCabinMove = frames[9]; // step 10: normal cabin move (1.75, 24.40, 0.55)
                AssertTrue(fCabinMove.Location.ShipLocalPosM != null, "Step 10: normal cabin move present");
                AssertClose(1.75, fCabinMove.Location.ShipLocalPosM.X, 0.05, "Step 10: normal cabin X");
                AssertClose(24.40, fCabinMove.Location.ShipLocalPosM.Y, 0.05, "Step 10: normal cabin Y");

                UnifiedTelemetryFrame fEntityChangePending = frames[10]; // step 11: 1st frame of new entity RSI_Polaris_300000999888 holds pending
                AssertTrue(fEntityChangePending.Location.ShipLocalPosM != null, "Step 11: ShipLocalPosM present");
                AssertClose(24.40, fEntityChangePending.Location.ShipLocalPosM.Y, 0.1, "Step 11: single frame of new entity stays pending");

                UnifiedTelemetryFrame fEntityChange = frames[11]; // step 12: 2nd coherent frame of RSI_Polaris_300000999888 transitions cleanly
                AssertTrue(fEntityChange.Location.ShipLocalPosM != null, "Step 12: entity change accepted on 2nd coherent frame");
                AssertClose(150.10, fEntityChange.Location.ShipLocalPosM.Y, 0.1, "Step 12: new ship entity Y accepted on 2nd coherent frame");

                UnifiedTelemetryFrame fShipScale = frames[12]; // step 13: > 500 m (-3921.18 m) rejected
                AssertTrue(fShipScale.Location.ShipLocalPosM != null && Math.Abs(fShipScale.Location.ShipLocalPosM.X) < 500.0,
                    "Step 13: > 500 m ship_local spike rejected and held");

                UnifiedTelemetryFrame fBackToPlanet = frames[15]; // step 16: back to PLANET_FIXED after SOLAR_SYSTEM sync
                AssertEqual("PLANET_FIXED", fBackToPlanet.Location.WorldFrame, "Step 16: returned to PLANET_FIXED");
                AssertTrue(fBackToPlanet.Location.SolarPosM != null, "Step 16: SolarPosM present");
                AssertClose(20243760330.0, fBackToPlanet.Location.SolarPosM.X, 1.0, "Step 16: synced solar filter accepts updated SolarPosM");
            }

            // Explicit Gate-2 regression: 212849.jsonl seq 727 (grpcVehicleClassName = null)
            // Corrupted entity ID "RSI Apollo Triage 208080858575" + spike, truncated "RSI Aøollo" (entityId==null) + spike,
            // and 2-frame coherent transition onto genuinely new entity "AEGS_Gladius_200000099999"
            ClientConfig cfgSeq727 = new ClientConfig();
            cfgSeq727.Ocr.TargetHz = 30;
            cfgSeq727.Ocr.WorkerCount = 1;
            InMemoryRingSink ringSeq727 = new InMemoryRingSink(32);
            DiagnosticMetricsSink metricsSeq727 = new DiagnosticMetricsSink();
            using (Bitmap bmp727 = new Bitmap(64, 32, PixelFormat.Format32bppArgb))
            using (SyntheticCaptureSource cap727 = new SyntheticCaptureSource(delegate(long idx) { return (Bitmap)bmp727.Clone(); }))
            using (Seq727ShipEntityIdNoiseOcrEngine ocr727 = new Seq727ShipEntityIdNoiseOcrEngine())
            using (TelemetryFusionEngine engine727 = new TelemetryFusionEngine(cfgSeq727, cap727, ocr727, null, ringSeq727, metricsSeq727))
            {
                engine727.Start();
                DateTime dl727 = DateTime.UtcNow.AddMilliseconds(1500);
                while (ringSeq727.Snapshot().Count < 7 && DateTime.UtcNow < dl727)
                {
                    Thread.Sleep(20);
                }
                engine727.Stop();
            }

            IList<UnifiedTelemetryFrame> f727 = ringSeq727.Snapshot();
            AssertTrue(f727.Count >= 7, "Expected >= 7 seq-727 regression frames, got " + f727.Count);

            // Step 3 (index 2): corrupted entity ID "208080858575" + (8.64, -5.84, -8.88) spike rejected, baseline (-1.45, 23.07, -0.55) preserved
            AssertTrue(f727[2].Location.ShipLocalPosM != null, "seq727 corrupted entity frame has held ShipLocalPosM");
            AssertClose(-1.45, f727[2].Location.ShipLocalPosM.X, 0.05, "seq727 corrupted entity spike rejected (X held)");
            AssertClose(23.07, f727[2].Location.ShipLocalPosM.Y, 0.05, "seq727 corrupted entity spike rejected (Y held)");
            AssertClose(-0.55, f727[2].Location.ShipLocalPosM.Z, 0.05, "seq727 corrupted entity spike rejected (Z held)");

            // Step 4 (index 3): truncated entityId == null ("RSI Aøollo") + (8.64, -5.84, -8.88) spike rejected, baseline preserved
            AssertTrue(f727[3].Location.ShipLocalPosM != null, "seq727 truncated entityId==null frame has held ShipLocalPosM");
            AssertClose(-1.45, f727[3].Location.ShipLocalPosM.X, 0.05, "seq727 truncated entityId==null spike rejected (X held)");
            AssertClose(23.07, f727[3].Location.ShipLocalPosM.Y, 0.05, "seq727 truncated entityId==null spike rejected (Y held)");

            // Step 5 (index 4): valid continuation on RSI_Apollo_Triage_200000058575 accepted
            AssertClose(-1.40, f727[4].Location.ShipLocalPosM.X, 0.05, "seq727 valid Apollo continuation X");
            AssertClose(23.00, f727[4].Location.ShipLocalPosM.Y, 0.05, "seq727 valid Apollo continuation Y");

            // Step 6 (index 5): 1st frame of genuinely new entity AEGS_Gladius_200000099999 stays pending (baseline preserved)
            AssertClose(23.00, f727[5].Location.ShipLocalPosM.Y, 0.05, "New entity frame 1 held pending before confirmation");

            // Step 7 (index 6): 2nd coherent frame of AEGS_Gladius_200000099999 transitions cleanly
            AssertClose(0.15, f727[6].Location.ShipLocalPosM.X, 0.05, "New entity frame 2 transitioned cleanly (X)");
            AssertClose(4.25, f727[6].Location.ShipLocalPosM.Y, 0.05, "New entity frame 2 transitioned cleanly (Y)");
            AssertClose(1.10, f727[6].Location.ShipLocalPosM.Z, 0.05, "New entity frame 2 transitioned cleanly (Z)");

            // Fresh engine where frame 1 has ship_local_pos_m > 500 m must reject on frame 1 (never adopt > 500 m as baseline)
            ClientConfig cfg2 = new ClientConfig();
            cfg2.Ocr.TargetHz = 30;
            cfg2.Ocr.WorkerCount = 1;
            InMemoryRingSink ring2 = new InMemoryRingSink(16);
            DiagnosticMetricsSink metrics2 = new DiagnosticMetricsSink();
            using (Bitmap bmp2 = new Bitmap(64, 32, PixelFormat.Format32bppArgb))
            using (SyntheticCaptureSource cap2 = new SyntheticCaptureSource(delegate(long idx) { return (Bitmap)bmp2.Clone(); }))
            using (OutOfScaleShipLocalFrame1Ocr ocr2 = new OutOfScaleShipLocalFrame1Ocr())
            using (TelemetryFusionEngine engine2 = new TelemetryFusionEngine(cfg2, cap2, ocr2, null, ring2, metrics2))
            {
                engine2.Start();
                DateTime dl = DateTime.UtcNow.AddMilliseconds(1000);
                while (ring2.Snapshot().Count < 2 && DateTime.UtcNow < dl)
                {
                    Thread.Sleep(20);
                }
                engine2.Stop();
            }

            IList<UnifiedTelemetryFrame> f2 = ring2.Snapshot();
            AssertTrue(f2.Count >= 1, "Fresh engine emitted >= 1 frame");
            AssertTrue(f2[0].Location.ShipLocalPosM == null ||
                       Math.Max(Math.Abs(f2[0].Location.ShipLocalPosM.X), Math.Max(Math.Abs(f2[0].Location.ShipLocalPosM.Y), Math.Abs(f2[0].Location.ShipLocalPosM.Z))) <= 500.0,
                "Frame 1 ship_local_pos_m > 500 m must never be adopted");
        }

        private sealed class V021SolarAndShipLocalOcrEngine : IOcrEngine
        {
            private int _step;

            public IOcrEngine CreateWorkerInstance()
            {
                return this;
            }

            public IList<string> RecognizeLines(Bitmap regionBitmap)
            {
                int k = Interlocked.Increment(ref _step);
                string planetLine = "CamPos Planet Zone: -811597.54 578733.51 -103952.35";
                string solarLine = "Zone: SolarSystem_2000000001574 Pos: 20243760.3000km 33468394.5000km -17085.6000km";
                string shipLine = "Zone: ANVL_Hornet_200000303986 Pos: 1.50m 24.63m 0.50m";

                if (k == 4)
                {
                    solarLine = "Zone: SolarSystem_2000000001574 Pos: 20243760.3000km 3346839315006.0000km -17085.6000km";
                }
                else if (k == 5)
                {
                    solarLine = "Zone: SolarSystem_2000000001574 Pos: 20243.5282km 33468394.5000km -17085.6000km";
                }
                else if (k == 6)
                {
                    solarLine = "Zone: SolarSystem_2000000001574 Pos: 20243760.3000km 33468394.5000km 17085.6000km";
                }
                else if (k == 7)
                {
                    shipLine = "Zone: ANVL_Hornet_200000303986 Pos: 1.50m -24.63m 0.50m";
                }
                else if (k == 8)
                {
                    shipLine = "Zone: ANVL_Hornet_200000303986 Pos: 1.50m 75.00m 0.50m";
                }
                else if (k == 9)
                {
                    shipLine = "Zone: ANVL_Hornet_200000303986 Pos: -10.54m 24.63m 0.50m";
                }
                else if (k == 10)
                {
                    shipLine = "Zone: ANVL_Hornet_200000303986 Pos: 1.75m 24.40m 0.55m";
                }
                else if (k == 11)
                {
                    shipLine = "Zone: RSI_Polaris_300000999888 Pos: -2.00m 150.00m 8.00m";
                }
                else if (k == 12)
                {
                    shipLine = "Zone: RSI_Polaris_300000999888 Pos: -2.05m 150.10m 8.00m";
                }
                else if (k == 13)
                {
                    shipLine = "Zone: RSI_Polaris_300000999888 Pos: -3921.18m 120.50m -15.20m";
                }
                else if (k == 14)
                {
                    planetLine = null;
                    solarLine = "Zone: SolarSystem_2000000001574 Pos: 20243760.3100km 33468394.5000km -17085.6000km";
                }
                else if (k == 15)
                {
                    planetLine = null;
                    solarLine = "Zone: SolarSystem_2000000001574 Pos: 20243760.3200km 33468394.5000km -17085.6000km";
                }
                else if (k >= 16)
                {
                    solarLine = "Zone: SolarSystem_2000000001574 Pos: 20243760.3300km 33468394.5000km -17085.6000km";
                }

                List<string> lines = new List<string>(6);
                lines.Add("Client: skollatine Id: 204100509301");
                lines.Add("CamDir: 92 4 -35 FOV: 71");
                lines.Add(shipLine);
                lines.Add(solarLine);
                if (planetLine != null)
                {
                    lines.Add("Planet:stanton4 (Load Complete)");
                    lines.Add(planetLine);
                }
                return lines;
            }

            public void Dispose()
            {
            }
        }

        private sealed class Seq727ShipEntityIdNoiseOcrEngine : IOcrEngine
        {
            private int _step;

            public IOcrEngine CreateWorkerInstance()
            {
                return this;
            }

            public IList<string> RecognizeLines(Bitmap regionBitmap)
            {
                int k = Interlocked.Increment(ref _step);
                string shipLine;
                if (k <= 2)
                {
                    shipLine = "Zone: RSI_Apollo_Triage_200000058575 Pos: -1.45m 23.07m -0.55m";
                }
                else if (k == 3)
                {
                    shipLine = "Zone: RSI Apollo Triage 208080858575 Pos: 8.64m -5.84m -8.88m";
                }
                else if (k == 4)
                {
                    shipLine = "Zone: RSI A\u00F8ollo Pos: 8.64m -5.84m -8.88m";
                }
                else if (k == 5)
                {
                    shipLine = "Zone: RSI_Apollo_Triage_200000058575 Pos: -1.40m 23.00m -0.55m";
                }
                else if (k == 6)
                {
                    shipLine = "Zone: AEGS_Gladius_200000099999 Pos: 0.10m 4.20m 1.10m";
                }
                else
                {
                    shipLine = "Zone: AEGS_Gladius_200000099999 Pos: 0.15m 4.25m 1.10m";
                }

                return new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    shipLine
                };
            }

            public void Dispose()
            {
            }
        }

        private sealed class OutOfScaleShipLocalFrame1Ocr : IOcrEngine
        {
            public IOcrEngine CreateWorkerInstance()
            {
                return this;
            }

            public IList<string> RecognizeLines(Bitmap regionBitmap)
            {
                return new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "Zone: ANVL_Hornet_200000303986 Pos: -3921.18m 120.50m -15.20m"
                };
            }

            public void Dispose()
            {
            }
        }

        private static void TestTargetHzPacingAndClamping()
        {
            ClientConfig clampCfg = new ClientConfig();
            AssertEqual(30, clampCfg.Ocr.TargetHz, "Default TargetHz == 30");
            clampCfg.Ocr.TargetHz = 0;
            clampCfg.NormalizeAndClamp();
            AssertEqual(1, clampCfg.Ocr.TargetHz, "TargetHz 0 clamps to 1");
            clampCfg.Ocr.TargetHz = 99;
            clampCfg.NormalizeAndClamp();
            AssertEqual(60, clampCfg.Ocr.TargetHz, "TargetHz 99 clamps to 60");

            int count15 = RunPacingWindow(15, 1050);
            int count30 = RunPacingWindow(30, 1050);

            AssertTrue(count15 >= 11 && count15 <= 20,
                "TargetHz=15 should emit ~15 frames in 1050 ms, got " + count15);
            AssertTrue(count30 >= 25,
                "TargetHz=30 should emit >= 25 frames in 1050 ms, got " + count30);
            AssertTrue(count30 >= count15 + 8,
                "TargetHz=30 (" + count30 + ") must be distinctly higher than TargetHz=15 (" + count15 + ")");
        }

        private static int RunPacingWindow(int targetHz, int durationMs)
        {
            ClientConfig cfg = new ClientConfig();
            cfg.Ocr.TargetHz = targetHz;
            cfg.Ocr.WorkerCount = 1;

            InMemoryRingSink ring = new InMemoryRingSink(256);
            DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();

            using (Bitmap bmp = new Bitmap(64, 32, PixelFormat.Format32bppArgb))
            using (SyntheticCaptureSource cap = new SyntheticCaptureSource(delegate(long idx) { return (Bitmap)bmp.Clone(); }))
            using (SeatedNoWorldOcrEngine ocr = new SeatedNoWorldOcrEngine())
            using (TelemetryFusionEngine engine = new TelemetryFusionEngine(cfg, cap, ocr, null, ring, metrics))
            {
                engine.Start();
                Thread.Sleep(durationMs);
                engine.Stop();
            }

            return ring.Snapshot().Count;
        }

        private static DisplayInfoSnapshot MakePlanetSnap(string planet, string frame, double x, double y, double z)
        {
            DisplayInfoSnapshot s = new DisplayInfoSnapshot();
            s.Planet = planet;
            s.WorldFrame = frame;
            s.WorldPosM = new Vec3(x, y, z);
            return s;
        }

        private sealed class SyntheticCaptureSource : IScreenCaptureSource
        {
            private readonly Func<long, Bitmap> _bitmapFactory;
            private bool _disposed;

            public SyntheticCaptureSource(Func<long, Bitmap> bitmapFactory)
            {
                _bitmapFactory = bitmapFactory;
            }

            public CapturedFrame CaptureRegion(CaptureRegionConfig region, long captureIndex, double monotonicMs)
            {
                if (_disposed) throw new ObjectDisposedException("SyntheticCaptureSource");
                Bitmap bmp = _bitmapFactory(captureIndex);
                return new CapturedFrame(captureIndex, DateTime.UtcNow, monotonicMs, bmp);
            }

            public void Dispose()
            {
                _disposed = true;
            }
        }

        private static void TestV022FuzzyPlanetMonoDigitGlitchAndSeatedF4Camera()
        {
            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5, 5);
            bool rej;
            Vec3 pos;
            Vec3 vel;
            double? spd;

            // 1) Fuzzy planet OCR noise (generic: underscores, dropped letters, suffix) must NOT reset baseline
            DisplayInfoSnapshot p0 = MakePlanetSnap("OOC_Stanton_2_a_Cellin", "PLANET_FIXED", 9363.7, -418114.2, 199777.5);
            filter.Apply(p0, 1000.0, 148.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 5.6, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "p0 baseline accepted");

            // 8 consecutive 8->3 (-418114 -> -413116, +5000 m) glitches with noisy planet names must ALL be rejected without resync
            string[] noisyNames = new string[]
            {
                "OOC_Stanton_2a_Cellin",
                "OOC_Stanton_2_a_Cell_in",
                "OOC_Stanton_2a_Cellin",
                "OOC_S_tanton_2_a_Cellin",
                "OOC_Stanton_2a_Cellin",
                "OOC_Stanton_2_a_Cell_in",
                "OOC_Stanton_2a_Cellin",
                "OOC_Stanton_2a"
            };
            for (int i = 0; i < noisyNames.Length; i++)
            {
                DisplayInfoSnapshot glitch = MakePlanetSnap(noisyNames[i], "PLANET_FIXED", 9363.7 - (i + 1) * 4.5, -413116.0 - i * 1.5, 199777.0);
                filter.Apply(glitch, 1033.0 + i * 33.0, 148.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 5.6, out rej, out pos, out vel, out spd);
                AssertTrue(rej, "8->3 mono-axis glitch #" + (i + 1) + " must be rejected even with noisy planet '" + noisyNames[i] + "'");
                AssertClose(-418114.2, pos.Y, 0.1, "Baseline Y held intact at glitch #" + (i + 1));
            }

            // 9th true frame returns to -418144 and is accepted immediately
            DisplayInfoSnapshot pTrue = MakePlanetSnap("OOC_Stanton_2_a_Cellin", "PLANET_FIXED", 9325.0, -418130.0, 199772.0);
            filter.Apply(pTrue, 1300.0, 148.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 5.6, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "True frame after 8 mono-axis glitches must be accepted immediately");
            AssertClose(-418130.0, pos.Y, 0.1, "True Y accepted");

            // Distinct planet/moon index MUST still reset baseline cleanly (environment-agnostic)
            DisplayInfoSnapshot otherMoon = MakePlanetSnap("OOC_Stanton_2_b_Daymar", "PLANET_FIXED", 50000.0, -100000.0, 20000.0);
            filter.Apply(otherMoon, 1333.0, 148.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Distinct body index (2a vs 2b) resets baseline");
            AssertClose(50000.0, pos.X, 0.1, "New body X accepted");

            // Distinct system body (pyro1 vs pyro4) also resets baseline cleanly
            DisplayInfoSnapshot pyro1 = MakePlanetSnap("OOC_Pyro_1", "PLANET_FIXED", 10000.0, 20000.0, 30000.0);
            filter.Apply(pyro1, 1400.0, 100.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Pyro_1 resets baseline");
            DisplayInfoSnapshot pyro4 = MakePlanetSnap("OOC_Pyro_4", "PLANET_FIXED", -40000.0, 80000.0, -10000.0);
            filter.Apply(pyro4, 1433.0, 100.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Pyro_4 resets baseline (distinct digit index)");

            // 2) Seated F4 external camera spike (95m jump in SHIP_LOCAL while SEATED) must never resync
            const string pass = "v022-f4-pass";
            using (MockH2Server server = new MockH2Server(delegate(MockH2Connection conn)
            {
                conn.Handshake(true);
                MockH2Frame hdr1 = conn.ReadFrame();
                while (hdr1.Type == 0x04 || hdr1.Type == 0x08) hdr1 = conn.ReadFrame();
                conn.ReadToStreamEnd(hdr1.StreamId);

                ListTriggerableActionsResponse ar = new ListTriggerableActionsResponse();
                conn.SendFrame(0x01, 0x04, hdr1.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>(":status", "200"),
                    new KeyValuePair<string, string>("content-type", "application/grpc")
                }));
                conn.SendFrame(0x00, 0x00, hdr1.StreamId, MockH2Server.FrameGrpc(ProtoWireDecoder.EncodeListTriggerableActionsResponse(ar)));
                conn.SendFrame(0x01, 0x05, hdr1.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>("grpc-status", "0")
                }));

                MockH2Frame hdr2 = conn.ReadFrame();
                while (hdr2.Type == 0x04 || hdr2.Type == 0x08) hdr2 = conn.ReadFrame();
                conn.ReadToStreamEnd(hdr2.StreamId);
                conn.SendFrame(0x01, 0x04, hdr2.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>(":status", "200"),
                    new KeyValuePair<string, string>("content-type", "application/grpc")
                }));

                for (int i = 0; i < 30; i++)
                {
                    TelemetryStreamResponse msg = new TelemetryStreamResponse();
                    msg.Header = new FrameHeader();
                    msg.Header.Sequence = (ulong)(i + 1);
                    msg.Header.GameTimeUnixMs = 1797797056000L + i * 50L;
                    msg.Actor = new ActorFrame();
                    msg.Actor.State = new ActorState();
                    msg.Actor.State.Locomotion = ActorLocomotionState.Seated;
                    msg.Actor.State.CrewRole = ActorCrewRole.Pilot;
                    msg.Vehicle = new VehicleFrame();
                    msg.Vehicle.State = new VehicleState();
                    msg.Vehicle.State.Name = "Test Ship";
                    msg.Vehicle.State.ClassName = "TEST_Ship";
                    conn.SendFrame(0x00, 0x00, hdr2.StreamId, MockH2Server.FrameGrpc(ProtoWireDecoder.EncodeTelemetryStreamResponse(msg)));
                    Thread.Sleep(35);
                }
            }))
            {
                ClientConfig cfg = new ClientConfig();
                cfg.Grpc.Host = "127.0.0.1";
                cfg.Grpc.Port = server.Port;
                cfg.Grpc.Passphrase = pass;
                cfg.Ocr.TargetHz = 30;
                cfg.Ocr.WorkerCount = 1;

                InMemoryRingSink ring = new InMemoryRingSink(64);
                DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();

                using (Bitmap bmp = new Bitmap(64, 32, PixelFormat.Format32bppArgb))
                using (SyntheticCaptureSource cap = new SyntheticCaptureSource(delegate(long idx) { return (Bitmap)bmp.Clone(); }))
                using (SeatedF4OcrEngine ocr = new SeatedF4OcrEngine())
                using (GrpcTelemetryMonitor grpc = new GrpcTelemetryMonitor("127.0.0.1", server.Port, pass, 5000))
                using (TelemetryFusionEngine engine = new TelemetryFusionEngine(cfg, cap, ocr, grpc, ring, metrics))
                {
                    grpc.Start();
                    DateTime deadline = DateTime.UtcNow.AddMilliseconds(2000);
                    while (grpc.Status != GrpcConnectionStatus.Connected && DateTime.UtcNow < deadline)
                    {
                        Thread.Sleep(20);
                    }
                    engine.Start();
                    Thread.Sleep(600);
                    engine.Stop();
                    grpc.Stop();
                }

                IList<UnifiedTelemetryFrame> frames = ring.Snapshot();
                AssertTrue(frames.Count >= 12, "Expected >= 12 seated F4 frames, got " + frames.Count);
                for (int i = 0; i < frames.Count; i++)
                {
                    if (frames[i].Location.ShipLocalPosM != null)
                    {
                        AssertClose(24.63, frames[i].Location.ShipLocalPosM.Y, 0.2,
                            "SEATED F4 external camera jump must never resync ShipLocalPosM (frame " + i + ")");
                    }
                }
            }
        }

        private sealed class SeatedF4OcrEngine : IOcrEngine
        {
            private int _step;

            public IOcrEngine CreateWorkerInstance()
            {
                return this;
            }

            public IList<string> RecognizeLines(Bitmap regionBitmap)
            {
                int k = Interlocked.Increment(ref _step);
                if (k >= 4 && k <= 13)
                {
                    return new string[]
                    {
                        "Client: skollatine Id: 204100509301",
                        "Zone: TEST_Ship_200000123456 Pos: 0.00m -67.79m 21.82m"
                    };
                }
                return new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "Zone: TEST_Ship_200000123456 Pos: -1.50m 24.63m -0.54m"
                };
            }

            public void Dispose()
            {
            }
        }

        private static void TestV023PlanetBaselinePersistsAcrossSolarFallbackAndSeatedShipLocal35m()
        {
            const string pass = "v023-persist-pass";
            using (MockH2Server server = new MockH2Server(delegate(MockH2Connection conn)
            {
                conn.Handshake(true);
                MockH2Frame hdr1 = conn.ReadFrame();
                while (hdr1.Type == 0x04 || hdr1.Type == 0x08) hdr1 = conn.ReadFrame();
                conn.ReadToStreamEnd(hdr1.StreamId);

                ListTriggerableActionsResponse ar = new ListTriggerableActionsResponse();
                conn.SendFrame(0x01, 0x04, hdr1.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>(":status", "200"),
                    new KeyValuePair<string, string>("content-type", "application/grpc")
                }));
                conn.SendFrame(0x00, 0x00, hdr1.StreamId, MockH2Server.FrameGrpc(ProtoWireDecoder.EncodeListTriggerableActionsResponse(ar)));
                conn.SendFrame(0x01, 0x05, hdr1.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>("grpc-status", "0")
                }));

                MockH2Frame hdr2 = conn.ReadFrame();
                while (hdr2.Type == 0x04 || hdr2.Type == 0x08) hdr2 = conn.ReadFrame();
                conn.ReadToStreamEnd(hdr2.StreamId);
                conn.SendFrame(0x01, 0x04, hdr2.StreamId, MockH2Server.EncodePlainHeaders(new KeyValuePair<string, string>[]
                {
                    new KeyValuePair<string, string>(":status", "200"),
                    new KeyValuePair<string, string>("content-type", "application/grpc")
                }));

                for (int i = 0; i < 20; i++)
                {
                    TelemetryStreamResponse msg = new TelemetryStreamResponse();
                    msg.Header = new FrameHeader();
                    msg.Header.Sequence = (ulong)(i + 1);
                    msg.Actor = new ActorFrame();
                    msg.Actor.State = new ActorState();
                    msg.Actor.State.Locomotion = ActorLocomotionState.Seated;
                    msg.Actor.State.Location = new ActorLocation();
                    LocationName l1 = new LocationName(); l1.Id = "StarA";
                    LocationName l2 = new LocationName(); l2.Id = "Planet2";
                    LocationName l3 = new LocationName(); l3.Id = "Moon2a";
                    msg.Actor.State.Location.Hierarchy.Add(l1);
                    msg.Actor.State.Location.Hierarchy.Add(l2);
                    msg.Actor.State.Location.Hierarchy.Add(l3);
                    msg.Vehicle = new VehicleFrame();
                    msg.Vehicle.State = new VehicleState();
                    msg.Vehicle.State.Flight = new VehicleFlight();
                    msg.Vehicle.State.Flight.Instruments = new VehicleFlightInstruments();
                    msg.Vehicle.State.Flight.Instruments.Speed = 50.0f;
                    conn.SendFrame(0x00, 0x00, hdr2.StreamId, MockH2Server.FrameGrpc(ProtoWireDecoder.EncodeTelemetryStreamResponse(msg)));
                    Thread.Sleep(40);
                }
            }))
            {
                ClientConfig cfg = new ClientConfig();
                cfg.Grpc.Host = "127.0.0.1";
                cfg.Grpc.Port = server.Port;
                cfg.Grpc.Passphrase = pass;
                cfg.Ocr.TargetHz = 30;
                cfg.Ocr.WorkerCount = 1;

                InMemoryRingSink ring = new InMemoryRingSink(32);
                DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();
                using (Bitmap bmp = new Bitmap(64, 32, PixelFormat.Format32bppArgb))
                using (SyntheticCaptureSource cap = new SyntheticCaptureSource(delegate(long idx) { return (Bitmap)bmp.Clone(); }))
                using (V023BaselineAndSeatedOcr ocr = new V023BaselineAndSeatedOcr())
                using (GrpcTelemetryMonitor grpc = new GrpcTelemetryMonitor("127.0.0.1", server.Port, pass, 5000))
                using (TelemetryFusionEngine engine = new TelemetryFusionEngine(cfg, cap, ocr, grpc, ring, metrics))
                {
                    grpc.Start();
                    DateTime wc = DateTime.UtcNow.AddMilliseconds(1500);
                    while (grpc.Status != GrpcConnectionStatus.Connected && DateTime.UtcNow < wc)
                    {
                        Thread.Sleep(15);
                    }
                    engine.Start();
                    DateTime dl = DateTime.UtcNow.AddMilliseconds(1500);
                    while (ring.Snapshot().Count < 10 && DateTime.UtcNow < dl)
                    {
                        Thread.Sleep(20);
                    }
                    engine.Stop();
                    grpc.Stop();
                }

                IList<UnifiedTelemetryFrame> frames = ring.Snapshot();
                AssertTrue(frames.Count >= 10, "Expected >= 10 V0.2.3 regression frames, got " + frames.Count);

                // Step 3 (index 2): corrupted ÷10 PLANET_FIXED right after 1-frame SOLAR_SYSTEM fallback must be REJECTED
                AssertTrue(frames[2].SourceStatus.OcrOutlierRejected,
                    "PLANET_FIXED ÷10 glitch after 1-frame SOLAR_SYSTEM fallback must be rejected");
                AssertTrue(frames[2].Location.WorldPosM != null && Math.Abs(frames[2].Location.WorldPosM.Y + 420754.7) < 5.0,
                    "Planet baseline Y=-420754.7 must be preserved across SOLAR_SYSTEM fallback");

                // Steps 4..9 (indices 3..8): SEATED SHIP_LOCAL +6 m jump (0, 9.99, 0.24 -> 0, 9.99, 6.24) must stay rejected with no resync
                for (int i = 3; i < 10; i++)
                {
                    AssertTrue(frames[i].Location.ShipLocalPosM != null, "ShipLocalPosM present at index " + i);
                    AssertTrue(frames[i].Location.ShipLocalPosM.Z < 2.0,
                        "SEATED SHIP_LOCAL +6 m spike must be rejected without resync at index " + i +
                        " (got Z=" + frames[i].Location.ShipLocalPosM.Z + ")");
                }
            }
        }

        private sealed class V023BaselineAndSeatedOcr : IOcrEngine
        {
            private int _step;

            public IOcrEngine CreateWorkerInstance()
            {
                return this;
            }

            public IList<string> RecognizeLines(Bitmap regionBitmap)
            {
                int k = Interlocked.Increment(ref _step);
                if (k == 1)
                {
                    return new string[]
                    {
                        "Client: skollatine Id: 204100509301",
                        "Zone: TEST_Ship_200000123456 Pos: 0.00m 9.99m 0.24m",
                        "Planet:moon2a (Load Complete)",
                        "CamPos Planet Zone: 9833.9 -420754.7 199555.6"
                    };
                }
                if (k == 2)
                {
                    // 1-frame fallback to SOLAR_SYSTEM (CamPos missing)
                    return new string[]
                    {
                        "Client: skollatine Id: 204100509301",
                        "Zone: SolarSystem_2000000000001 Pos: -18987190.2546km -2709008.1349km 199.5551km",
                        "Zone: TEST_Ship_200000123456 Pos: 0.00m 9.99m 0.24m"
                    };
                }
                if (k == 3)
                {
                    // Corrupted ÷10 PLANET_FIXED right after SOLAR_SYSTEM fallback
                    return new string[]
                    {
                        "Client: skollatine Id: 204100509301",
                        "Zone: TEST_Ship_200000123456 Pos: 0.00m 9.99m 0.24m",
                        "Planet:moon2a (Load Complete)",
                        "CamPos Planet Zone: 9822.1 -42075.7 199554.6"
                    };
                }
                // Steps 4..10: SEATED SHIP_LOCAL +6 m Z spike (sustained past normal resync threshold)
                return new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "Zone: TEST_Ship_200000123456 Pos: 0.00m 9.99m 6.24m",
                    "Planet:moon2a (Load Complete)",
                    "CamPos Planet Zone: 9833.9 -420754.7 199555.6"
                };
            }

            public void Dispose()
            {
            }
        }

        private static void TestV023hMonoAxisSignAndPrefixDropNeverResyncs()
        {
            // Case 1: PLANET_FIXED combined sign + leading digit drop (-418521.5 -> +18521.5 and +818521.5)
            // and multi-digit leading prefix drop (-418386.0 -> -8386.0)
            double[] planetBaseYs = new double[] { -418521.5, -418521.5, -418386.0 };
            double[] planetGlitchYs = new double[] { 18521.5, 818521.5, -8386.0 };
            for (int c = 0; c < planetGlitchYs.Length; c++)
            {
                PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5, 5);
                bool rej;
                Vec3 pos;
                Vec3 vel;
                double? spd;

                DisplayInfoSnapshot baseSnap = MakePlanetSnap("moon2a", "PLANET_FIXED", 14991.3, planetBaseYs[c], 199500.1);
                filter.Apply(baseSnap, 100.0, 120.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
                AssertTrue(!rej, "Initial planet baseline accepted (case " + c + ")");

                for (int k = 1; k <= 15; k++)
                {
                    DisplayInfoSnapshot gSnap = MakePlanetSnap("moon2a", "PLANET_FIXED", 14991.3 + k * 0.5, planetGlitchYs[c], 199500.1);
                    filter.Apply(gSnap, 100.0 + k * 40.0, 120.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
                    AssertTrue(rej, "Planet glitch y=" + planetGlitchYs[c] + " must stay rejected at step " + k);
                    AssertClose(planetBaseYs[c], pos.Y, 0.001, "Planet baseline Y preserved at step " + k);
                }
            }

            // Case 2: SOLAR_SYSTEM multi-digit leading prefix drop (-2708737540.0 -> -8737540.0)
            {
                PhysicsOutlierFilter solarFilter = new PhysicsOutlierFilter(1.5, 5);
                bool rej;
                Vec3 pos;
                Vec3 vel;
                double? spd;

                DisplayInfoSnapshot baseSolar = MakePlanetSnap("moon2a", "SOLAR_SYSTEM", -18987294164.6, -2708737540.0, 200000.2);
                solarFilter.Apply(baseSolar, 100.0, 120.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
                AssertTrue(!rej, "Initial solar baseline accepted");

                for (int k = 1; k <= 15; k++)
                {
                    DisplayInfoSnapshot gSolar = MakePlanetSnap("moon2a", "SOLAR_SYSTEM", -18987294164.6 - k * 2.0, -8737540.0, 200000.2);
                    solarFilter.Apply(gSolar, 100.0 + k * 40.0, 120.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
                    AssertTrue(rej, "Solar prefix drop must stay rejected at step " + k);
                    AssertClose(-2708737540.0, pos.Y, 0.001, "Solar baseline Y preserved at step " + k);
                }
            }
        }

        private static void TestV024CombatEventDetectorDecoyNoiseHitsAndSpawnGuard()
        {
            CombatEventDetector det = new CombatEventDetector();
            List<string> empty = new List<string>(0);

            // Warm-up: spawn init DECOY 0->96 and shield reset 1.00->0.00 with shld=MAJ must NOT emit false events
            for (int i = 0; i < 6; i++)
            {
                UnifiedTelemetryFrame f = MakeCombatFrame(
                    i == 0 ? 0 : 96,
                    i == 0 ? 0 : 10,
                    i == 0 ? 1.0 : 0.0,
                    1.0,
                    "NOM", "NOM", "NOM", "NOM", i <= 1 ? "MAJ" : "NOM",
                    "ACTOR_OPERATOR_MODE_COMBAT");
                IList<string> nat = (i == 0)
                    ? (IList<string>)new List<string> { "GAME_EVENT_TYPE_ACTOR_ENTER_SEAT" }
                    : empty;
                List<string> ev = det.Detect(100.0 + i * 50.0, f, nat);
                AssertEqual(0, ev.Count, "No false positive during spawn/warm-up step " + i + " (got " + string.Join(",", ev.ToArray()) + ")");
            }

            // Hornet burst drop: DECOY 96->94 -> DECOY_LAUNCHED:2
            {
                UnifiedTelemetryFrame f = MakeCombatFrame(94, 10, 1.0, 1.0, "NOM", "NOM", "NOM", "NOM", "NOM", "ACTOR_OPERATOR_MODE_COMBAT");
                List<string> ev = det.Detect(500.0, f, empty);
                AssertTrue(ev.Contains("DECOY_LAUNCHED:2"), "Expected DECOY_LAUNCHED:2");
            }

            // Noise drop: 10->9 -> NOISE_LAUNCHED:1
            {
                UnifiedTelemetryFrame f = MakeCombatFrame(94, 9, 1.0, 1.0, "NOM", "NOM", "NOM", "NOM", "NOM", "ACTOR_OPERATOR_MODE_COMBAT");
                List<string> ev = det.Detect(600.0, f, empty);
                AssertTrue(ev.Contains("NOISE_LAUNCHED:1"), "Expected NOISE_LAUNCHED:1");
            }

            // Missile lock (MAJ) then incoming (MAJ_F) + operator mode switch to MISSILE
            {
                UnifiedTelemetryFrame f = MakeCombatFrame(94, 9, 1.0, 1.0, "NOM", "MAJ", "MAJ", "NOM", "NOM", "ACTOR_OPERATOR_MODE_MISSILE");
                List<string> ev = det.Detect(800.0, f, empty);
                AssertTrue(ev.Contains("MISSILE_LOCK"), "Expected MISSILE_LOCK");
                AssertTrue(ev.Contains("RADAR_LOCK"), "Expected RADAR_LOCK");
                AssertTrue(ev.Contains("OP_MODE_MISSILE"), "Expected OP_MODE_MISSILE");
            }
            {
                UnifiedTelemetryFrame f = MakeCombatFrame(94, 9, 1.0, 1.0, "NOM", "MAJ_F", "MAJ", "NOM", "NOM", "ACTOR_OPERATOR_MODE_MISSILE");
                List<string> ev = det.Detect(900.0, f, empty);
                AssertTrue(ev.Contains("MISSILE_INCOMING"), "Expected MISSILE_INCOMING");
            }

            // Shield hit (debounced within 250ms) and Hull hit
            {
                UnifiedTelemetryFrame f = MakeCombatFrame(94, 9, 0.90, 0.95, "MAJ_F", "MAJ_F", "MAJ", "MAJ", "NOM", "ACTOR_OPERATOR_MODE_COMBAT");
                List<string> ev = det.Detect(1000.0, f, empty);
                AssertTrue(ev.Contains("HIT_SHIELD"), "Expected HIT_SHIELD");
                AssertTrue(ev.Contains("HIT_HULL"), "Expected HIT_HULL");
                AssertTrue(ev.Contains("PROXIMITY_ALERT"), "Expected PROXIMITY_ALERT");
                AssertTrue(ev.Contains("OP_MODE_COMBAT"), "Expected OP_MODE_COMBAT");
            }
            {
                // Immediate next frame (50ms later) must be debounced on HIT_SHIELD and HIT_HULL
                UnifiedTelemetryFrame f = MakeCombatFrame(94, 9, 0.80, 0.90, "MAJ_F", "MAJ_F", "MAJ", "MAJ", "NOM", "ACTOR_OPERATOR_MODE_COMBAT");
                List<string> ev = det.Detect(1050.0, f, empty);
                AssertTrue(!ev.Contains("HIT_SHIELD"), "HIT_SHIELD should be debounced at +50ms");
                AssertTrue(!ev.Contains("HIT_HULL"), "HIT_HULL should be debounced at +50ms");
            }
        }

        private sealed class V025bOutlierRawPosOcr : IOcrEngine
        {
            private int _seq;

            public IOcrEngine CreateWorkerInstance()
            {
                return this;
            }

            public IList<string> RecognizeLines(Bitmap regionBitmap)
            {
                int k = Interlocked.Increment(ref _seq);
                if (k == 1 || k == 2)
                {
                    return new string[]
                    {
                        "Client: skollatine Id: 204100509301",
                        "Planet: OOC_Stanton_2a_Cellin (Load Complete)",
                        "CamPos Planet Zone: " + (1000.0 + k * 5.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " 2000.0 3000.0"
                    };
                }
                if (k == 3)
                {
                    return new string[]
                    {
                        "Client: skollatine Id: 204100509301",
                        "Planet: OOC_Stanton_2a_Cellin (Load Complete)",
                        "CamPos Planet Zone: 501000.0 -2500.0 3000.0"
                    };
                }
                return new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "Planet: OOC_Stanton_2a_Cellin (Load Complete)",
                    "CamPos Planet Zone: " + (1015.0 + k * 2.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " 2000.0 3000.0"
                };
            }

            public void Dispose()
            {
            }
        }

        private static void TestV025bRejectedOutlierPreservesWorldPosRawM()
        {
            ClientConfig cfg = new ClientConfig();
            cfg.Ocr.TargetHz = 30;
            cfg.Ocr.WorkerCount = 1;

            InMemoryRingSink ring = new InMemoryRingSink(20);
            DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();
            using (SyntheticCaptureSource cap = new SyntheticCaptureSource(delegate(long idx)
            {
                return new Bitmap(8, 8);
            }))
            {
                V025bOutlierRawPosOcr stubOcr = new V025bOutlierRawPosOcr();

                using (TelemetryFusionEngine engine = new TelemetryFusionEngine(cfg, cap, stubOcr, null, ring, metrics))
                {
                    engine.Start();
                    DateTime deadline = DateTime.UtcNow.AddSeconds(3);
                    while (ring.Count < 4 && DateTime.UtcNow < deadline)
                    {
                        Thread.Sleep(25);
                    }
                    engine.Stop();
                }
            }

            IList<UnifiedTelemetryFrame> frames = ring.Snapshot();
            AssertTrue(frames.Count >= 4, "Expected at least 4 fused frames, got " + frames.Count);

            bool sawAcceptedWithoutRaw = false;
            bool sawRejectedWithRaw = false;
            for (int i = 0; i < frames.Count; i++)
            {
                UnifiedTelemetryFrame f = frames[i];
                if (f.SourceStatus.OcrOutlierRejected)
                {
                    sawRejectedWithRaw = true;
                    AssertTrue(f.Location.WorldPosRawM != null, "Rejected frame must preserve WorldPosRawM");
                    AssertClose(501000.0, f.Location.WorldPosRawM.X, 0.1, "WorldPosRawM.X");
                    AssertClose(-2500.0, f.Location.WorldPosRawM.Y, 0.1, "WorldPosRawM.Y");
                    AssertClose(3000.0, f.Location.WorldPosRawM.Z, 0.1, "WorldPosRawM.Z");
                    AssertTrue(f.Location.WorldPosM == null || f.Location.WorldPosM.X < 2000.0, "Stabilized WorldPosM must not jump to spike");
                }
                else if (f.SourceStatus.OcrOk)
                {
                    sawAcceptedWithoutRaw = true;
                    AssertTrue(f.Location.WorldPosRawM == null, "Accepted frame must keep WorldPosRawM == null");
                }
            }
            AssertTrue(sawAcceptedWithoutRaw, "Expected accepted frame with WorldPosRawM == null");
            AssertTrue(sawRejectedWithRaw, "Expected rejected outlier frame with WorldPosRawM populated");
        }

        private static void TestV030MultiAxisDigitGlitchDoesNotPoisonBaseline()
        {
            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5, 5);
            bool rej;
            Vec3 pos;
            Vec3 vel;
            double? spd;

            // Adralaxx F1269 baseline
            DisplayInfoSnapshot baseSnap = MakePlanetSnap(null, "ROOT", 20243749848.5, 33468394862.2, -17085237.6);
            filter.Apply(baseSnap, 1000.0, 215.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Baseline ROOT accepted");

            // 6 consecutive frames with simultaneous 8->3 digit glitch on Y (-5e6 m) and Z (+5e4 m)
            for (int k = 1; k <= 6; k++)
            {
                DisplayInfoSnapshot glitch = MakePlanetSnap(null, "ROOT",
                    20243749848.5 - k * 1.5,
                    33463394862.2 + k * 0.5,
                    -17035237.6 + k * 7.0);
                filter.Apply(glitch, 1000.0 + k * 33.0, 215.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
                AssertTrue(rej, "Multi-axis 8->3 digit glitch frame " + k + " must be rejected");
                AssertClose(-17085237.6, pos.Z, 0.01, "Baseline Z must stay unpoisoned on glitch frame " + k);
            }

            // Single-axis Z glitch (+50km) still rejected
            DisplayInfoSnapshot zOnly = MakePlanetSnap(null, "ROOT", 20243749838.4, 33468394866.3, -17035136.7);
            filter.Apply(zOnly, 1230.0, 212.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(rej, "Single-axis Z +50km glitch must be rejected");

            // True frame returns cleanly and is accepted
            DisplayInfoSnapshot truth = MakePlanetSnap(null, "ROOT", 20243749836.4, 33468394867.0, -17085178.1);
            filter.Apply(truth, 1263.0, 212.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "True frame after multi-axis digit glitch must be accepted without resync poisoning");
            AssertClose(-17085178.1, pos.Z, 0.01, "Accepted true Z");

            // Genuine multi-axis teleport / respawn (non-power-of-10 deltas like Marauder F68->F69) STILL resyncs after 5 rejections
            filter.Reset();
            DisplayInfoSnapshot tpBase = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243756354.7, 33468397466.8, -17087623.7);
            filter.Apply(tpBase, 1000.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "TP baseline accepted");

            for (int r = 1; r <= 5; r++)
            {
                DisplayInfoSnapshot tp = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243751887.4, 33468394828.9, -17085004.5);
                filter.Apply(tp, 1000.0 + r * 33.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
                AssertTrue(rej, "TP rejection " + r + "/5");
            }
            DisplayInfoSnapshot tpConfirm = MakePlanetSnap(null, "SOLAR_SYSTEM", 20243751887.5, 33468394828.9, -17085004.4);
            filter.Apply(tpConfirm, 1200.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Genuine respawn/teleport must resync on frame 6");
            AssertClose(20243751887.5, pos.X, 0.01, "Resynced teleport X");

            // Combined multi-axis k=4 (-10,000m on Y) + k=2 (-500m on Z) OCR glitch must NOT resync baseline over 6 frames
            PhysicsOutlierFilter arrowFilter = new PhysicsOutlierFilter(1.5, 5);
            DisplayInfoSnapshot aBase = MakePlanetSnap("ObjectContainer_001", "PLANET_FIXED", 1033410.5, 60134.6, 225901.1);
            arrowFilter.Apply(aBase, 100.0, 239.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Arrow baseline accepted");

            for (int f = 1; f <= 6; f++)
            {
                DisplayInfoSnapshot aGlitch = MakePlanetSnap(
                    f % 2 == 0 ? "Ob_ectContainer-081" : "ObjectContainer_001",
                    "PLANET_FIXED",
                    1033393.1,
                    50115.7,
                    225367.4);
                arrowFilter.Apply(aGlitch, 100.0 + f * 33.3, 239.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
                AssertTrue(rej, "Combined k=4 + k=2 glitch + ObjectContainer_081 typo must be rejected at frame " + f);
                AssertClose(60134.6, pos.Y, 0.1, "Baseline Y must stay intact at frame " + f);
            }

            // Distinct moon indices (stanton2a vs stanton2b) must still reset baseline cleanly
            PhysicsOutlierFilter moonFilter = new PhysicsOutlierFilter(1.5, 5);
            moonFilter.Apply(MakePlanetSnap("OOC_Stanton_2a_Cellin", "PLANET_FIXED", 100000.0, 200000.0, 300000.0), 100.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            moonFilter.Apply(MakePlanetSnap("OOC_Stanton_2b_Daymar", "PLANET_FIXED", -500000.0, 400000.0, 100000.0), 133.3, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_OFF", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Distinct moon stanton2a vs stanton2b must still reset baseline");
            AssertClose(-500000.0, pos.X, 0.1, "Reset moon X");
        }

        private static void TestV030ClockSyncCristianAndOptionalJsonSerialization()
        {
            ClockSyncResult s1 = ClockSyncHelper.ComputeCristianSample(100.0, 260.0, 262.0, 150.0, "backend");
            ClockSyncResult s2 = ClockSyncHelper.ComputeCristianSample(200.0, 342.0, 344.0, 214.0, "backend");
            ClockSyncResult s3 = ClockSyncHelper.ComputeCristianSample(300.0, 480.0, 482.0, 390.0, "backend");

            AssertClose(48.0, s1.RttMs, 0.001, "Sample 1 RTT");
            AssertClose(136.0, s1.OffsetMs, 0.001, "Sample 1 Offset");
            AssertClose(12.0, s2.RttMs, 0.001, "Sample 2 RTT");
            AssertClose(136.0, s2.OffsetMs, 0.001, "Sample 2 Offset");

            ClockSyncResult best = ClockSyncHelper.SelectBestSample(new ClockSyncResult[] { s1, s2, s3 });
            AssertTrue(best != null, "Best sample must not be null");
            AssertClose(12.0, best.RttMs, 0.001, "Best sample must be lowest RTT");
            AssertEqual("backend", best.Source, "Best sample source");

            DateTime anchor = new DateTime(2026, 12, 21, 20, 0, 0, DateTimeKind.Utc);
            DateTime t0 = ClockSyncHelper.ComputeSyncedTimestampUtc(anchor, 100.0, best.OffsetMs);
            DateTime t1 = ClockSyncHelper.ComputeSyncedTimestampUtc(anchor, 150.0, best.OffsetMs);
            AssertClose(50.0, (t1 - t0).TotalMilliseconds, 0.001, "Synced UTC monotonic step");
            AssertEqual(DateTimeKind.Utc, t0.Kind, "Synced UTC kind");

            // Optional fields omitted when unset
            SourceStatusSection srcEmpty = new SourceStatusSection();
            Dictionary<string, object> dEmpty = srcEmpty.ToJsonObject();
            AssertTrue(!dEmpty.ContainsKey("clock_offset_ms"), "clock_offset_ms omitted when null");
            AssertTrue(!dEmpty.ContainsKey("clock_sync_source"), "clock_sync_source omitted when empty");

            // Optional fields serialized when set
            SourceStatusSection srcSet = new SourceStatusSection();
            srcSet.ClockOffsetMs = -42.5;
            srcSet.ClockSyncSource = "backend";
            Dictionary<string, object> dSet = srcSet.ToJsonObject();
            AssertTrue(dSet.ContainsKey("clock_offset_ms"), "clock_offset_ms serialized when set");
            AssertClose(-42.5, Convert.ToDouble(dSet["clock_offset_ms"]), 0.001, "clock_offset_ms value");
            AssertEqual("backend", Convert.ToString(dSet["clock_sync_source"]), "clock_sync_source value");
        }

        private static void TestQtDiscreteBurstAndPassiveCrewQt()
        {
            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5, 5);
            bool rej; Vec3 pos; Vec3 vel; double? spd;

            // 1. Active QT: 3 identical frames at t=0, 33, 66 ms then 42 Mm discrete burst at t=116 ms (effectiveDt=116 ms)
            for (int k = 0; k < 3; k++)
            {
                filter.Apply(MakePlanetSnap(null, "SOLAR_SYSTEM", 1000000.0, 2000000.0, 0.0),
                    k * 33.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_TRAVELING", out rej, out pos, out vel, out spd);
                AssertTrue(!rej, "QT static frame " + k + " accepted");
            }
            filter.Apply(MakePlanetSnap(null, "SOLAR_SYSTEM", 43000000.0, 2000000.0, 0.0),
                116.0, 0.0, 20.0, "QUANTUM_TRAVEL_STATE_TRAVELING", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "QT 42 Mm discrete burst after 3 identical frames must be accepted");
            AssertClose(43000000.0, pos.X, 0.1, "QT burst X");
            AssertTrue(spd.HasValue && spd.Value > 300000000.0 && spd.Value < 400000000.0,
                "QT burst speed uses effectiveDt (~362 Mm/s), got " + (spd.HasValue ? spd.Value.ToString("F0") : "null"));

            // 2. Passive crew QT (qtState null/empty in SOLAR_SYSTEM): frame 1 >500 km held pending, coherent frame 2 confirms, collinear step accepted
            filter.Reset();
            filter.Apply(MakePlanetSnap(null, "SOLAR_SYSTEM", 1000000.0, 0.0, 0.0),
                1000.0, null, null, "", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Crew QT baseline accepted");
            filter.Apply(MakePlanetSnap(null, "SOLAR_SYSTEM", 2200000.0, 0.0, 0.0),
                1050.0, null, null, "", out rej, out pos, out vel, out spd);
            AssertTrue(rej, "Passive crew QT frame 1 (>500 km) held pending for 2-frame confirmation");
            AssertClose(1000000.0, pos.X, 0.1, "Pending frame 1 must not poison baseline");
            filter.Apply(MakePlanetSnap(null, "SOLAR_SYSTEM", 2400000.0, 0.0, 0.0),
                1100.0, null, null, "", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Passive crew QT coherent frame 2 accepted");
            AssertClose(2400000.0, pos.X, 0.1, "Confirmed QT frame 2 X");
            filter.Apply(MakePlanetSnap(null, "SOLAR_SYSTEM", 2600000.0, 0.0, 0.0),
                1150.0, null, null, "", out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Passive crew QT collinear 200 km step accepted");
        }

        private static UnifiedTelemetryFrame MakeCombatFrame(
            int decoy, int noise, double shieldFace0, double hull,
            string annHit, string annMisl, string annRadr, string annProx, string annShld,
            string opMode)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame();
            f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
            f.Actor.CrewRole = "ACTOR_CREW_ROLE_PILOT";
            f.Actor.SeatName = "PilotSeat_1";
            f.Actor.OperatorMode = opMode;
            f.Vehicle.ClassName = "ANVL_Hornet_F7A_Mk2";
            f.Vehicle.Health = hull;
            f.Vehicle.ShieldLevel = shieldFace0;
            f.Vehicle.ShieldFaces.Add(shieldFace0);
            f.Combat.DecoyCount = decoy;
            f.Combat.NoiseCount = noise;
            f.Combat.AnnHit = annHit;
            f.Combat.AnnMisl = annMisl;
            f.Combat.AnnRadr = annRadr;
            f.Combat.AnnProx = annProx;
            f.Combat.AnnShld = annShld;
            return f;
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

        private static void AssertClose(double expected, double actual, double tol, string msg)
        {
            if (Math.Abs(expected - actual) > tol)
            {
                throw new InvalidOperationException(msg + ": expected=" + expected + " actual=" + actual);
            }
        }
    }
}

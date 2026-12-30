using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Apsil.Agent.Common;

namespace Apsil.Agent.Tests
{
    public static class OutputAndSinkTests
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static void RunAll(TestRunnerContext ctx)
        {
            ctx.Run("Output.SchemaV01AndLocaleSafety", TestSchemaV01AndLocaleSafety);
            ctx.Run("Sinks.CompositeFanOutIsolationFlushDispose", TestCompositeSinkFanOutAndIsolation);
            ctx.Run("Sinks.BinaryDeltaReplayRoundTripCompressionAndResilience", TestBinaryDeltaReplayRoundTripCompressionAndResilience);
            ctx.Run("Sinks.BinaryDeltaReplayV2AndV1BackwardCompat", TestBinaryDeltaReplayV2AndV1BackwardCompat);
            ctx.Run("Sinks.BinaryDeltaReplayV5ClockExtAndV4BackwardCompat", TestBinaryDeltaReplayV5ClockExtAndV4BackwardCompat);
            ctx.Run("Sinks.BinaryDeltaReplayV6OcrQualityExtAndV5BackwardCompat", TestBinaryDeltaReplayV6OcrQualityExtAndV5BackwardCompat);
            ctx.Run("Sinks.BinaryReplayConfigAndNoPerFrameFlush", TestBinaryReplayConfigAndNoPerFrameFlush);
        }

        private static void TestSchemaV01AndLocaleSafety()
        {
            CultureInfo prev = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

                UnifiedTelemetryFrame f = new UnifiedTelemetryFrame();
                f.SchemaVersion = UnifiedTelemetryFrame.CurrentSchemaVersion;
                f.SessionId = "20261220T190000Z-abcd1234";
                f.FrameSeq = 42UL;
                f.TimestampUtc = new DateTime(2026, 12, 20, 19, 0, 0, 123, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
                f.MonotonicMs = 123.456;
                f.GrpcGameTimeUnixMs = 1797783869000L;
                f.UniverseTimeUnixMs = 32245525614829L;

                f.SourceStatus.OcrOk = true;
                f.SourceStatus.OcrLatencyMs = 21.5;
                f.SourceStatus.OcrConfidence = 1.0;
                f.SourceStatus.OcrOutlierRejected = false;
                f.SourceStatus.GrpcConnected = true;
                f.SourceStatus.GrpcSeq = 88UL;
                f.SourceStatus.GrpcAgeMs = 12.25;

                f.Identity.PlayerName = "skollatine";
                f.Identity.ClientId = "204100509301";
                f.Identity.ShardId = "pub_us_1";

                f.Location.CurrentLocation = "Stanton4";
                f.Location.Planet = "stanton4";
                f.Location.PlanetStatus = "Load Complete";
                f.Location.Hierarchy.Add("Stanton");
                f.Location.ArmisticeZone = false;
                f.Location.WorldFrame = "PLANET_FIXED";
                f.Location.WorldPosM = new Vec3(-811597.543805, 578733.512772, -103952.351270);
                f.Location.SolarPosM = new Vec3(20243760300.0, 33468394580.0, -17085687.0);
                f.Location.ShipZone = "ANVL_Hornet_F7A_Mk2_200000303986";
                f.Location.ShipLocalPosM = new Vec3(0.0, 5.06, 0.47);
                f.Location.RadiusM = 1000000.0;
                f.Location.ElevationM = 682.5;
                f.Location.AltitudeM = 1529.624878;
                f.Location.AglM = 847.124878;

                f.Movement.OcrSpeedMps = 150.25;
                f.Movement.OcrVelocityMps = new Vec3(100.0, 112.0, double.NaN);
                f.Movement.GrpcSpeedMps = 150.5;
                f.Movement.VerticalSpeedMps = -1.25;
                f.Movement.HeadingDeg = 90.0;
                f.Movement.GCurrent = 1.2;
                f.Movement.BoostEngaged = true;
                f.Movement.BoostReserves = 0.85;
                f.Movement.IfcsCoupled = true;
                f.Movement.IsLanded = false;
                f.Movement.Gear = "VEHICLE_COMPONENT_DEPLOYMENT_STATE_RETRACTED";
                f.Movement.Vtol = "VEHICLE_COMPONENT_DEPLOYMENT_STATE_RETRACTED";

                f.Look.CamDir = new Vec3(92.0, 4.0, -35.0);
                f.Look.FovDeg = 71.0;

                f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                f.Actor.CrewRole = "ACTOR_CREW_ROLE_PILOT";
                f.Actor.SeatName = "PilotSeat";
                f.Actor.OperatorMode = "ACTOR_OPERATOR_MODE_FLIGHT";
                f.Actor.Health = 100.0;
                f.Actor.HeartRate = 65.5;
                f.Actor.ExternalTempC = 21.0;
                f.Actor.Breathable = true;

                f.Vehicle.Name = "F7A Hornet Mk II";
                f.Vehicle.ClassName = "ANVL_Hornet_F7A_Mk2";
                f.Vehicle.Type = "VEHICLE_TYPE_SPACESHIP";
                f.Vehicle.MasterMode = "VEHICLE_MASTER_MODE_SCM";
                f.Vehicle.Health = 0.99;
                f.Vehicle.ShieldLevel = 0.95;
                f.Vehicle.ShieldFaces.Add(1.0);
                f.Vehicle.ShieldFaces.Add(0.9);
                f.Vehicle.Gunfire = 0.0;
                f.Vehicle.QtState = "QUANTUM_TRAVEL_STATE_IDLE";
                f.Vehicle.QtDestination = "Crusader";

                f.Events.Add("GAME_EVENT_TYPE_ACTOR_ENTER_SEAT");

                string line = f.ToJsonLine();
                if (line.IndexOf("123,456", StringComparison.Ordinal) >= 0 ||
                    line.IndexOf("150,25", StringComparison.Ordinal) >= 0 ||
                    line.IndexOf("NaN", StringComparison.Ordinal) >= 0)
                {
                    throw new InvalidOperationException("fr-FR comma or NaN leaked into UnifiedTelemetryFrame JSON: " + line);
                }

                Dictionary<string, object> root = JsonUtil.ParseObject(line);
                string[] requiredTop = new string[]
                {
                    "schema_version", "session_id", "frame_seq", "timestamp_utc", "monotonic_ms",
                    "grpc_game_time_unix_ms", "universe_time_unix_ms", "source_status", "identity",
                    "location", "movement", "look", "actor", "vehicle", "combat", "events", "combat_events"
                };
                for (int i = 0; i < requiredTop.Length; i++)
                {
                    AssertTrue(root.ContainsKey(requiredTop[i]), "Missing top-level key: " + requiredTop[i]);
                }

                AssertEqual("0.4", (string)root["schema_version"], "schema_version");
                string ts = (string)root["timestamp_utc"];
                AssertTrue(ts.EndsWith("Z", StringComparison.Ordinal), "timestamp_utc ends with Z");
                DateTime parsedTs;
                AssertTrue(DateTime.TryParseExact(ts, "yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out parsedTs),
                    "timestamp_utc ISO-8601 UTC format");

                Dictionary<string, object> srcStatus = (Dictionary<string, object>)root["source_status"];
                AssertKeys(srcStatus, new string[] { "ocr_ok", "ocr_latency_ms", "ocr_confidence", "ocr_outlier_rejected", "grpc_connected", "grpc_seq", "grpc_age_ms" });

                Dictionary<string, object> identity = (Dictionary<string, object>)root["identity"];
                AssertKeys(identity, new string[] { "player_name", "client_id", "shard_id" });

                Dictionary<string, object> location = (Dictionary<string, object>)root["location"];
                AssertKeys(location, new string[] { "current_location", "planet", "planet_status", "hierarchy", "armistice_zone", "world_frame", "world_pos_m", "solar_pos_m", "ship_zone", "ship_local_pos_m", "radius_m", "elevation_m", "altitude_m", "agl_m" });
                AssertTrue(!location.ContainsKey("world_pos_raw_m"), "world_pos_raw_m omitted when null");

                // Verify world_pos_raw_m is emitted when present
                f.Location.WorldPosRawM = new Vec3(12345.5, -67890.25, 42.0);
                Dictionary<string, object> rootRaw = JsonUtil.ParseObject(f.ToJsonLine());
                Dictionary<string, object> locRaw = (Dictionary<string, object>)rootRaw["location"];
                AssertTrue(locRaw.ContainsKey("world_pos_raw_m"), "world_pos_raw_m emitted when non-null");
                Dictionary<string, object> rawVec = (Dictionary<string, object>)locRaw["world_pos_raw_m"];
                AssertEqual(12345.5, Convert.ToDouble(rawVec["x"], CultureInfo.InvariantCulture), "world_pos_raw_m.x");

                Dictionary<string, object> movement = (Dictionary<string, object>)root["movement"];
                AssertKeys(movement, new string[] { "ocr_speed_mps", "ocr_velocity_mps", "grpc_speed_mps", "vertical_speed_mps", "heading_deg", "g_current", "boost_engaged", "boost_reserves", "ifcs_coupled", "is_landed", "gear", "vtol" });
                Dictionary<string, object> ocrVel = (Dictionary<string, object>)movement["ocr_velocity_mps"];
                AssertTrue(ocrVel["z"] == null, "NaN component serialized as null");

                Dictionary<string, object> look = (Dictionary<string, object>)root["look"];
                AssertKeys(look, new string[] { "cam_dir", "fov_deg" });

                Dictionary<string, object> actor = (Dictionary<string, object>)root["actor"];
                AssertKeys(actor, new string[] { "locomotion", "crew_role", "seat_name", "operator_mode", "health", "heart_rate", "external_temp_c", "breathable" });

                Dictionary<string, object> vehicle = (Dictionary<string, object>)root["vehicle"];
                AssertKeys(vehicle, new string[] { "name", "class_name", "type", "master_mode", "health", "shield_level", "shield_faces", "gunfire", "qt_state", "qt_destination" });

                // Verify VehicleSection.ShieldFaces = null serializes as [] (empty array, never null)
                VehicleSection nullFacesVehicle = new VehicleSection();
                nullFacesVehicle.ShieldFaces = null;
                string nullFacesJson = JsonUtil.Serialize(nullFacesVehicle.ToJsonObject());
                Dictionary<string, object> parsedNullFaces = JsonUtil.ParseObject(nullFacesJson);
                List<object> facesArr = parsedNullFaces["shield_faces"] as List<object>;
                AssertTrue(facesArr != null && facesArr.Count == 0, "VehicleSection with ShieldFaces=null must serialize shield_faces as empty array []");
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prev;
            }
        }

        private static void TestCompositeSinkFanOutAndIsolation()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "sc_sink_test_" + Guid.NewGuid().ToString("N"));
            try
            {
                JsonlFileSink fileSink = JsonlFileSink.CreateTimestamped(tempDir, "test_unified", true);
                InMemoryRingSink ringSink = new InMemoryRingSink(3);
                DiagnosticMetricsSink metricsSink = new DiagnosticMetricsSink();
                ThrowingSink badSink = new ThrowingSink();
                List<Exception> capturedErrors = new List<Exception>();

                using (CompositeSink composite = new CompositeSink(
                    new ITelemetrySink[] { badSink, fileSink, ringSink, metricsSink },
                    delegate(Exception ex) { capturedErrors.Add(ex); }))
                {
                    for (int i = 1; i <= 5; i++)
                    {
                        UnifiedTelemetryFrame frame = new UnifiedTelemetryFrame();
                        frame.SessionId = "test-session";
                        frame.FrameSeq = (ulong)i;
                        frame.TimestampUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
                        frame.MonotonicMs = i * 33.33;
                        frame.SourceStatus.OcrOk = (i % 2 == 1);
                        frame.SourceStatus.OcrOutlierRejected = (i == 4);
                        composite.OnFrame(frame);
                    }
                    composite.Flush();

                    // Verify fileSink flushed immediately while open
                    string sharedContent;
                    using (FileStream fs = new FileStream(fileSink.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (StreamReader sr = new StreamReader(fs, Utf8))
                    {
                        sharedContent = sr.ReadToEnd();
                    }
                    string[] writtenLines = sharedContent.Trim().Split('\n');
                    AssertEqual(5, writtenLines.Length, "JsonlFileSink flushed 5 lines");
                }

                // Dispose called on all children (badSink threw on OnFrame/Flush/Dispose without crashing composite)
                AssertTrue(badSink.DisposedCalled, "ThrowingSink.Dispose called");
                AssertTrue(capturedErrors.Count >= 7, "CompositeSink isolated exceptions across OnFrame/Flush/Dispose");

                AssertEqual(3, ringSink.Count, "InMemoryRingSink bounded capacity=3");
                IList<UnifiedTelemetryFrame> snap = ringSink.Snapshot();
                AssertEqual(3UL, snap[0].FrameSeq, "Ring[0] seq");
                AssertEqual(4UL, snap[1].FrameSeq, "Ring[1] seq");
                AssertEqual(5UL, snap[2].FrameSeq, "Ring[2] seq");

                AssertEqual(5L, metricsSink.TotalFrames, "Metrics TotalFrames");
                AssertEqual(1L, metricsSink.OutliersRejected, "Metrics OutliersRejected");
                AssertTrue(metricsSink.LatestFrame != null && metricsSink.LatestFrame.FrameSeq == 5UL, "Metrics LatestFrame");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void TestBinaryDeltaReplayRoundTripCompressionAndResilience()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "apsil_apreplay_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            CultureInfo prevCulture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

                const int frameCount = 180;
                List<UnifiedTelemetryFrame> expected = BuildRealisticReplaySequence(frameCount);

                string apreplayPath = Path.Combine(tempDir, "replay_180.apreplay");
                string jsonlPath = Path.Combine(tempDir, "replay_180.jsonl");

                using (JsonlFileSink jsonSink = new JsonlFileSink(jsonlPath, false))
                using (BinaryDeltaReplaySink binSink = new BinaryDeltaReplaySink(apreplayPath, BinaryDeltaReplaySink.DefaultKeyframeInterval, true))
                {
                    AssertEqual(BinaryDeltaReplaySink.DefaultKeyframeInterval, binSink.KeyframeInterval, "Default KeyframeInterval");
                    AssertEqual(apreplayPath, binSink.FilePath, "BinaryDeltaReplaySink FilePath");

                    binSink.OnFrame(null);
                    for (int i = 0; i < frameCount; i++)
                    {
                        jsonSink.OnFrame(expected[i]);
                        binSink.OnFrame(expected[i]);
                        if (i == 34)
                        {
                            binSink.Flush();
                            AssertEqual(35L, binSink.FramesWritten, "FramesWritten after mid-stream Flush at 35");
                        }
                    }
                    binSink.OnFrame(null);
                    AssertEqual((long)frameCount, binSink.FramesWritten, "FramesWritten before Dispose");
                }

                // Post-dispose calls must be ignored safely
                using (BinaryDeltaReplaySink postDispose = new BinaryDeltaReplaySink(Path.Combine(tempDir, "post_dispose.apreplay"), 60, true))
                {
                    postDispose.OnFrame(expected[0]);
                    postDispose.Dispose();
                    postDispose.OnFrame(expected[1]);
                    postDispose.Flush();
                }

                long jsonlBytes = new FileInfo(jsonlPath).Length;
                long apreplayBytes = new FileInfo(apreplayPath).Length;
                AssertTrue(jsonlBytes > 0 && apreplayBytes > 0, "Non-empty .jsonl and .apreplay outputs");
                double ratio = (double)apreplayBytes / (double)jsonlBytes;
                Console.WriteLine("    [BinarySink] 180 frames: .apreplay=" + apreplayBytes + " B vs .jsonl=" + jsonlBytes +
                                  " B (" + (ratio * 100.0).ToString("F1", CultureInfo.InvariantCulture) + "%)");
                AssertTrue(ratio <= 0.25,
                    "Expected .apreplay size <= 25% of .jsonl, got " +
                    (ratio * 100.0).ToString("F2", CultureInfo.InvariantCulture) + "% (" +
                    apreplayBytes + " / " + jsonlBytes + " bytes)");

                // Read back under fr-FR and InvariantCulture and verify exact ToJsonLine() equality
                IList<UnifiedTelemetryFrame> decodedFr = BinaryDeltaReplayReader.ReadAll(apreplayPath);
                AssertEqual(frameCount, decodedFr.Count, "Decoded frame count (fr-FR)");
                for (int i = 0; i < frameCount; i++)
                {
                    string expJson = expected[i].ToJsonLine();
                    string actJson = decodedFr[i].ToJsonLine();
                    if (!string.Equals(expJson, actJson, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException("Frame " + i + " ToJsonLine mismatch (fr-FR):\nExpected: " + expJson + "\nActual:   " + actJson);
                    }
                }

                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                IList<UnifiedTelemetryFrame> decodedInv = BinaryDeltaReplayReader.ReadAll(apreplayPath);
                AssertEqual(frameCount, decodedInv.Count, "Decoded frame count (Invariant)");
                for (int i = 0; i < frameCount; i++)
                {
                    string expJson = expected[i].ToJsonLine();
                    string actJson = decodedInv[i].ToJsonLine();
                    if (!string.Equals(expJson, actJson, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException("Frame " + i + " ToJsonLine mismatch (Invariant)");
                    }
                }

                // Uncompressed (compress=false) + CreateTimestamped check
                string rawPath = Path.Combine(tempDir, "replay_raw.apreplay");
                using (BinaryDeltaReplaySink rawSink = new BinaryDeltaReplaySink(rawPath, 30, false))
                {
                    for (int i = 0; i < 75; i++)
                    {
                        rawSink.OnFrame(expected[i]);
                    }
                }
                IList<UnifiedTelemetryFrame> rawDecoded = BinaryDeltaReplayReader.ReadAll(rawPath);
                AssertEqual(75, rawDecoded.Count, "Uncompressed 75-frame count");
                for (int i = 0; i < 75; i++)
                {
                    AssertEqual(expected[i].ToJsonLine(), rawDecoded[i].ToJsonLine(), "Uncompressed frame " + i);
                }

                string tsFilePath;
                using (BinaryDeltaReplaySink tsSink = BinaryDeltaReplaySink.CreateTimestamped(tempDir, "unit_replay", 60, true))
                {
                    tsFilePath = tsSink.FilePath;
                    AssertTrue(tsFilePath.EndsWith(".apreplay", StringComparison.OrdinalIgnoreCase), "CreateTimestamped produces .apreplay");
                    tsSink.OnFrame(expected[0]);
                    tsSink.OnFrame(expected[1]);
                }
                IList<UnifiedTelemetryFrame> tsDecoded = BinaryDeltaReplayReader.ReadAll(tsFilePath);
                AssertEqual(2, tsDecoded.Count, "CreateTimestamped decoded count");
                AssertEqual(expected[1].ToJsonLine(), tsDecoded[1].ToJsonLine(), "CreateTimestamped frame 1");

                // Truncated-tail crash safety: 2 full 60-frame chunks + 10-frame chunk -> truncate last 5 bytes -> recovers 120 intact frames
                string crashPath = Path.Combine(tempDir, "crash_130.apreplay");
                using (BinaryDeltaReplaySink crashSink = new BinaryDeltaReplaySink(crashPath, 60, true))
                {
                    for (int i = 0; i < 130; i++)
                    {
                        crashSink.OnFrame(expected[i]);
                    }
                }
                byte[] fullBytes = File.ReadAllBytes(crashPath);
                AssertTrue(fullBytes.Length > 32, "Crash test source file valid");

                string truncatedPath = Path.Combine(tempDir, "crash_truncated.apreplay");
                byte[] truncatedBytes = new byte[fullBytes.Length - 5];
                Buffer.BlockCopy(fullBytes, 0, truncatedBytes, 0, truncatedBytes.Length);
                File.WriteAllBytes(truncatedPath, truncatedBytes);

                IList<UnifiedTelemetryFrame> recoveredTruncated = BinaryDeltaReplayReader.ReadAll(truncatedPath);
                AssertEqual(120, recoveredTruncated.Count, "Truncated trailing chunk recovers 120 intact prefix frames");
                for (int i = 0; i < 120; i++)
                {
                    AssertEqual(expected[i].ToJsonLine(), recoveredTruncated[i].ToJsonLine(), "Recovered truncated frame " + i);
                }

                // Trailing garbage bytes after a complete 120-frame file must also recover 120 frames cleanly
                string clean120Path = Path.Combine(tempDir, "clean_120.apreplay");
                using (BinaryDeltaReplaySink cleanSink = new BinaryDeltaReplaySink(clean120Path, 60, true))
                {
                    for (int i = 0; i < 120; i++)
                    {
                        cleanSink.OnFrame(expected[i]);
                    }
                }
                byte[] cleanBytes = File.ReadAllBytes(clean120Path);
                byte[] withGarbage = new byte[cleanBytes.Length + 11];
                Buffer.BlockCopy(cleanBytes, 0, withGarbage, 0, cleanBytes.Length);
                byte[] badMagic = Encoding.ASCII.GetBytes("BADTAIL1234");
                Buffer.BlockCopy(badMagic, 0, withGarbage, cleanBytes.Length, badMagic.Length);
                string garbagePath = Path.Combine(tempDir, "crash_garbage.apreplay");
                File.WriteAllBytes(garbagePath, withGarbage);

                IList<UnifiedTelemetryFrame> recoveredGarbage = BinaryDeltaReplayReader.ReadAll(garbagePath);
                AssertEqual(120, recoveredGarbage.Count, "Trailing garbage recovers 120 intact frames");
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prevCulture;
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void TestBinaryReplayConfigAndNoPerFrameFlush()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "apsil_apreplay_cfg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                // 1) Default & Config round-trip (CamelCase and snake_case)
                ClientConfig def = new ClientConfig();
                AssertTrue(def.Output.EnableBinaryReplaySink, "EnableBinaryReplaySink default true (V0.3.4)");
                AssertTrue(!def.Output.EnableJsonlSink, "EnableJsonlSink default false (V0.3.4)");
                AssertTrue(def.Output.FlushEveryFrame, "FlushEveryFrame default true");

                ClientConfig bothOff = new ClientConfig();
                bothOff.Output.EnableBinaryReplaySink = false;
                bothOff.Output.EnableJsonlSink = false;
                bothOff.NormalizeAndClamp();
                AssertTrue(bothOff.Output.EnableBinaryReplaySink, "At-least-one-sink invariant restores EnableBinaryReplaySink");

                def.Output.EnableBinaryReplaySink = true;
                ClientConfig cloned = def.Clone();
                AssertTrue(cloned.Output.EnableBinaryReplaySink, "Clone preserves EnableBinaryReplaySink=true");

                string cfgPath = Path.Combine(tempDir, "client.local.json");
                ConfigStore.Save(cfgPath, def);
                ClientConfig reloaded = ConfigStore.LoadOrDefault(cfgPath);
                AssertTrue(reloaded.Output.EnableBinaryReplaySink, "ConfigStore Save/Load preserves EnableBinaryReplaySink=true");

                Dictionary<string, object> snakeObj = JsonUtil.ParseObject("{\"Output\":{\"output_dir\":\"captures\",\"file_prefix\":\"u\",\"flush_every_frame\":true,\"enable_binary_replay_sink\":true}}");
                ClientConfig fromSnake = ClientConfig.FromJsonObject(snakeObj);
                AssertTrue(fromSnake.Output.EnableBinaryReplaySink, "FromJsonObject supports enable_binary_replay_sink");

                // 2) Verify FlushEveryFrame=true does not force 1-frame chunks in BinaryDeltaReplaySink
                List<UnifiedTelemetryFrame> frames = BuildRealisticReplaySequence(120);
                string jsonlPath = Path.Combine(tempDir, "coupled.jsonl");
                string apreplayPath = Path.Combine(tempDir, "coupled.apreplay");

                using (JsonlFileSink jsonSink = new JsonlFileSink(jsonlPath, true))
                using (BinaryDeltaReplaySink binSink = new BinaryDeltaReplaySink(apreplayPath, 60, true))
                using (CompositeSink composite = new CompositeSink(jsonSink, binSink))
                {
                    // Write 15 frames without calling Flush(): BinaryDeltaReplaySink must buffer in memory (0 chunks written yet)
                    for (int i = 0; i < 15; i++)
                    {
                        composite.OnFrame(frames[i]);
                    }
                    long sizeBeforeFlush = new FileInfo(apreplayPath).Length;
                    AssertEqual(16L, sizeBeforeFlush, "BinaryDeltaReplaySink buffers frames before KeyframeInterval/Flush (header=16 bytes)");

                    // Write remaining up to 120 without intermediate Flush() calls
                    for (int i = 15; i < 120; i++)
                    {
                        composite.OnFrame(frames[i]);
                    }
                }

                // Inspect chunk count in .apreplay header/framing: must be exactly 2 chunks of 60 frames, NOT 120 chunks
                List<int> chunkFrameCounts = ReadApreplayChunkFrameCounts(apreplayPath);
                AssertEqual(2, chunkFrameCounts.Count, "120 frames with KeyframeInterval=60 produces 2 chunks even when FlushEveryFrame=true");
                AssertEqual(60, chunkFrameCounts[0], "Chunk 0 frame count == 60");
                AssertEqual(60, chunkFrameCounts[1], "Chunk 1 frame count == 60");

                IList<UnifiedTelemetryFrame> readBack = BinaryDeltaReplayReader.ReadAll(apreplayPath);
                AssertEqual(120, readBack.Count, "ReadAll recovers all 120 frames");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static List<int> ReadApreplayChunkFrameCounts(string filePath)
        {
            List<int> counts = new List<int>();
            using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (BinaryReader br = new BinaryReader(fs, Encoding.ASCII))
            {
                byte[] magic = br.ReadBytes(8);
                AssertEqual("APREPLAY", Encoding.ASCII.GetString(magic), "Header magic");
                ushort version = br.ReadUInt16();
                AssertEqual((ushort)6, version, "Header version");
                br.ReadUInt16(); // flags
                br.ReadUInt32(); // keyframe interval

                while (fs.Position < fs.Length)
                {
                    uint chunkMagic = br.ReadUInt32();
                    AssertEqual(0x4B4E4843u, chunkMagic, "Chunk magic CHNK");
                    br.ReadByte(); // chunk flags
                    ushort frameCount = br.ReadUInt16();
                    br.ReadUInt32(); // uncompressed bytes
                    uint storedBytes = br.ReadUInt32();
                    counts.Add((int)frameCount);
                    fs.Seek(storedBytes, SeekOrigin.Current);
                }
            }
            return counts;
        }

        private static List<UnifiedTelemetryFrame> BuildRealisticReplaySequence(int count)
        {
            List<UnifiedTelemetryFrame> list = new List<UnifiedTelemetryFrame>(count);
            DateTime baseUtc = new DateTime(2026, 12, 20, 20, 0, 0, DateTimeKind.Utc);

            for (int i = 0; i < count; i++)
            {
                UnifiedTelemetryFrame f = new UnifiedTelemetryFrame();
                f.SchemaVersion = UnifiedTelemetryFrame.CurrentSchemaVersion;
                f.SessionId = "20261220T200000Z-replay01";
                f.FrameSeq = (ulong)(i + 1);

                // Exercise both exact ISO-8601 UTC tick-delta path and raw string fallback path
                if (i == 17)
                {
                    f.TimestampUtc = "2026-12-20T20:00:00Z";
                }
                else if (i == 18)
                {
                    f.TimestampUtc = string.Empty;
                }
                else
                {
                    f.TimestampUtc = baseUtc.AddMilliseconds(i * 33.3333).ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
                }

                f.MonotonicMs = 10.0 + i * 33.3333;

                // Nullable long timestamps with null transitions + post-null numeric continuity
                bool nullTime = (i >= 20 && i <= 23) || (i == 65);
                f.GrpcGameTimeUnixMs = nullTime ? (long?)null : (1797797056000L + i * 50L);
                f.UniverseTimeUnixMs = nullTime ? (long?)null : (32245604735000L + i * 50L);

                // Null entire sections on frames 70 and 71, then restore on frame 72
                if (i == 70 || i == 71)
                {
                    f.SourceStatus = null;
                    f.Identity = null;
                    f.Location = null;
                    f.Movement = null;
                    f.Look = null;
                    f.Actor = null;
                    f.Vehicle = null;
                    f.Events = (i == 70) ? new List<string> { "GAME_EVENT_TYPE_ACTOR_DOWNED", "GAME_EVENT_TYPE_ACTOR_DEAD" } : new List<string>();
                    list.Add(f);
                    continue;
                }

                f.SourceStatus.OcrOk = (i % 15 != 14);
                f.SourceStatus.OcrLatencyMs = 22.4 + (i % 7) * 0.35;
                f.SourceStatus.OcrConfidence = f.SourceStatus.OcrOk ? 1.0 : 0.0;
                f.SourceStatus.OcrOutlierRejected = (i == 44);
                f.SourceStatus.GrpcConnected = (i < 50 || i > 54);
                f.SourceStatus.GrpcSeq = f.SourceStatus.GrpcConnected ? (ulong?)(100UL + (ulong)i) : (ulong?)null;
                f.SourceStatus.GrpcAgeMs = f.SourceStatus.GrpcConnected ? (double?)(5.0 + (i % 5) * 3.2) : (double?)null;

                f.Identity.PlayerName = "skollatine";
                f.Identity.ClientId = (i == 52) ? null : "204100509301";
                f.Identity.ShardId = "pub_euw1b_sc_alpha_500";

                bool noneGap = (i >= 80 && i <= 84);
                f.Location.CurrentLocation = noneGap ? null : (i < 90 ? "Stanton4" : "Crusader");
                f.Location.Planet = noneGap ? null : (i < 90 ? "stanton4" : "stanton2");
                f.Location.PlanetStatus = noneGap ? null : "Load Complete";
                f.Location.Hierarchy = new List<string> { "Stanton", f.Location.Planet ?? "Space" };
                f.Location.ArmisticeZone = (i % 30 < 5) ? (bool?)true : (i == 82 ? (bool?)null : (bool?)false);

                if (noneGap)
                {
                    f.Location.WorldFrame = "NONE";
                    f.Location.WorldPosM = null;
                    f.Location.SolarPosM = null;
                    f.Location.ShipZone = null;
                    f.Location.ShipLocalPosM = null;
                    f.Location.RadiusM = null;
                    f.Location.ElevationM = null;
                    f.Location.AltitudeM = null;
                    f.Location.AglM = null;
                }
                else if (i >= 90 && i < 120)
                {
                    f.Location.WorldFrame = "SOLAR_SYSTEM";
                    f.Location.WorldPosM = new Vec3(20243760300.0 + i * 25.0, 33468394580.0 - i * 12.5, -17085687.0 + i * 2.0);
                    f.Location.SolarPosM = f.Location.WorldPosM.Clone();
                    f.Location.ShipZone = "ANVL_Hornet_F7A_Mk2_200000303986";
                    f.Location.ShipLocalPosM = new Vec3(0.0, 5.06 + (i % 4) * 0.01, 0.47);
                    f.Location.RadiusM = null;
                    f.Location.ElevationM = null;
                    f.Location.AltitudeM = null;
                    f.Location.AglM = (i == 95) ? (double?)double.NaN : (double?)null;
                }
                else
                {
                    f.Location.WorldFrame = "PLANET_FIXED";
                    f.Location.WorldPosM = new Vec3(-811597.543805 + i * 4.5, 578733.512772 + i * 2.1, -103952.351270 + i * 0.4);
                    f.Location.SolarPosM = new Vec3(20243760300.0 + i * 4.5, 33468394580.0 + i * 2.1, -17085687.0 + i * 0.4);
                    f.Location.ShipZone = (i >= 10 && i <= 15) ? null : "ANVL_Hornet_F7A_Mk2_200000303986";
                    f.Location.ShipLocalPosM = (i >= 10 && i <= 15) ? null : new Vec3(0.0, 5.06, 0.47 + (i % 3) * 0.25);
                    f.Location.RadiusM = 1000000.0;
                    f.Location.ElevationM = 682.5;
                    f.Location.AltitudeM = 1529.625 + i * 1.5;
                    f.Location.AglM = (i == 12) ? (double?)double.NaN : (double?)(f.Location.AltitudeM.Value - f.Location.ElevationM.Value);
                }

                f.Movement.OcrSpeedMps = noneGap ? (double?)null : (double?)(140.0 + i * 0.5);
                f.Movement.OcrVelocityMps = (i == 25) ? new Vec3(10.0, double.NaN, -5.0) : (noneGap ? null : new Vec3(135.0, 63.0, 12.0));
                f.Movement.GrpcSpeedMps = f.SourceStatus.GrpcConnected ? (double?)(141.2 + i * 0.5) : (double?)null;
                f.Movement.VerticalSpeedMps = f.SourceStatus.GrpcConnected ? (double?)(-1.5 + (i % 5) * 0.4) : (double?)null;
                f.Movement.HeadingDeg = (i * 7.5) % 360.0;
                f.Movement.GCurrent = 1.0 + (i % 6) * 0.35;
                f.Movement.BoostEngaged = (i % 20 == 0) ? (bool?)null : (bool?)(i % 10 < 3);
                f.Movement.BoostReserves = (i % 20 == 0) ? (double?)null : (double?)(1.0 - (i % 10) * 0.05);
                f.Movement.IfcsCoupled = (i == 33) ? (bool?)null : (bool?)true;
                f.Movement.IsLanded = (i < 5);
                f.Movement.Gear = (i < 5) ? "VEHICLE_COMPONENT_DEPLOYMENT_STATE_DEPLOYED" : "VEHICLE_COMPONENT_DEPLOYMENT_STATE_RETRACTED";
                f.Movement.Vtol = "VEHICLE_COMPONENT_DEPLOYMENT_STATE_RETRACTED";

                f.Look.CamDir = (i == 40) ? null : new Vec3((92.0 + i) % 180.0, 4.0, -35.0 + (i % 20));
                f.Look.FovDeg = (i == 41) ? (double?)double.NaN : (double?)71.0;

                f.Actor.Locomotion = (i < 3) ? "ACTOR_LOCOMOTION_STATE_ON_FOOT" : "ACTOR_LOCOMOTION_STATE_SEATED";
                f.Actor.CrewRole = (i < 3) ? "ACTOR_CREW_ROLE_UNSPECIFIED" : "ACTOR_CREW_ROLE_PILOT";
                f.Actor.SeatName = (i < 3) ? null : "PilotSeat";
                f.Actor.OperatorMode = (i >= 90 && i < 120) ? "ACTOR_OPERATOR_MODE_QUANTUM_NAVIGATION" : "ACTOR_OPERATOR_MODE_FLIGHT";
                f.Actor.Health = 100.0 - (i % 10) * 0.5;
                f.Actor.HeartRate = 62.0 + (i % 8) * 1.5;
                f.Actor.ExternalTempC = (i == 55) ? (double?)null : (double?)21.5;
                f.Actor.Breathable = (i == 55) ? (bool?)null : (bool?)true;

                f.Vehicle.Name = "F7A Hornet Mk II";
                f.Vehicle.ClassName = "ANVL_Hornet_F7A_Mk2";
                f.Vehicle.Type = "VEHICLE_TYPE_SPACESHIP";
                f.Vehicle.MasterMode = (i >= 90 && i < 120) ? "VEHICLE_MASTER_MODE_NAVIGATION" : "VEHICLE_MASTER_MODE_SCM";
                f.Vehicle.Health = 0.99 - (i % 5) * 0.01;
                f.Vehicle.ShieldLevel = 0.95 - (i % 4) * 0.05;
                if (i % 15 == 0)
                {
                    f.Vehicle.ShieldFaces = null; // tests [] normalization
                }
                else if (i == 26)
                {
                    f.Vehicle.ShieldFaces = new List<double> { 1.0, double.NaN, 0.5, 0.0 };
                }
                else if (i % 5 == 0)
                {
                    f.Vehicle.ShieldFaces = new List<double> { 0.8 };
                }
                else
                {
                    f.Vehicle.ShieldFaces = new List<double> { 1.0, 0.9, 0.85, 0.7 };
                }
                f.Vehicle.Gunfire = (i % 12 == 0) ? 1.0 : 0.0;
                f.Vehicle.QtState = (i >= 90 && i < 120) ? "QUANTUM_TRAVEL_STATE_TRAVELING" : "QUANTUM_TRAVEL_STATE_IDLE";
                f.Vehicle.QtDestination = (i >= 90 && i < 120) ? "Crusader" : null;

                if (i == 3)
                {
                    f.Events.Add("GAME_EVENT_TYPE_ACTOR_ENTER_SEAT");
                }
                else if (i == 105)
                {
                    f.Events.Add("GAME_EVENT_TYPE_ACTOR_LEAVE_SEAT");
                }
                else if (i == 130)
                {
                    f.Events.Add("GAME_EVENT_TYPE_ACTOR_RESPAWN");
                }

                list.Add(f);
            }

            return list;
        }

        private sealed class ThrowingSink : ITelemetrySink
        {
            public bool DisposedCalled;

            public void OnFrame(UnifiedTelemetryFrame frame)
            {
                throw new InvalidOperationException("Simulated sink OnFrame failure");
            }

            public void Flush()
            {
                throw new IOException("Simulated sink Flush failure");
            }

            public void Dispose()
            {
                DisposedCalled = true;
                throw new IOException("Simulated sink Dispose failure");
            }
        }

        private static void TestBinaryDeltaReplayV2AndV1BackwardCompat()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_v2_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string v2Path = Path.Combine(tmpDir, "test_v2.apreplay");
                List<UnifiedTelemetryFrame> src = BuildRealisticReplaySequence(12);
                for (int i = 0; i < src.Count; i++)
                {
                    src[i].Combat.DecoyCount = 96 - (i >= 4 ? 2 : 0);
                    src[i].Combat.NoiseCount = 10 - (i >= 6 ? 2 : 0);
                    src[i].Combat.AnnHit = (i >= 7 && i <= 8) ? "MAJ_F" : "NOM";
                    src[i].Combat.AnnMisl = (i == 5) ? "MAJ" : ((i == 6) ? "MAJ_F" : "NOM");
                    src[i].Combat.AnnRadr = (i >= 3) ? "MAJ" : "NOM";
                    src[i].Combat.AnnProx = (i == 9) ? "MAJ" : "NOM";
                    src[i].Combat.AnnShld = "NOM";
                    src[i].Combat.AnnWpn = "MIN";
                    src[i].Combat.AnnThr = "NOM";
                    src[i].Combat.MasterModeSpooled = true;
                    src[i].Combat.WeaponsTotal = 6;
                    src[i].Combat.WeaponsPowered = 6;
                    src[i].Combat.WeaponsReady = (i == 8) ? 0 : 6;
                    src[i].Combat.WeaponPreset = "MAIN";
                    if (i == 4) src[i].CombatEvents.Add("DECOY_LAUNCHED:2");
                    if (i == 6)
                    {
                        src[i].CombatEvents.Add("NOISE_LAUNCHED:2");
                        src[i].CombatEvents.Add("MISSILE_INCOMING");
                    }
                    if (i == 5)
                    {
                        src[i].SourceStatus.OcrOutlierRejected = true;
                        src[i].Location.WorldPosRawM = new Vec3(999999.25, -888888.5, 123.75);
                    }
                    if (i == 7) src[i].CombatEvents.Add("HIT_SHIELD");
                }

                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(v2Path, 6, true))
                {
                    for (int i = 0; i < src.Count; i++)
                    {
                        sink.OnFrame(src[i]);
                    }
                    sink.Flush();
                }

                // Verify file header reports version 6
                byte[] hdr = new byte[16];
                using (FileStream fs = new FileStream(v2Path, FileMode.Open, FileAccess.Read))
                {
                    AssertEqual(16, fs.Read(hdr, 0, 16), "Header length");
                }
                AssertEqual((ushort)6, BinaryCodec.ReadUInt16LE(hdr, 8), "v6 header version");

                IList<UnifiedTelemetryFrame> dec = BinaryDeltaReplayReader.ReadAll(v2Path);
                AssertEqual(src.Count, dec.Count, "v3 decoded count");
                for (int i = 0; i < src.Count; i++)
                {
                    AssertEqual(src[i].Combat.DecoyCount, dec[i].Combat.DecoyCount, "DecoyCount@" + i);
                    AssertEqual(src[i].Combat.NoiseCount, dec[i].Combat.NoiseCount, "NoiseCount@" + i);
                    AssertEqual(src[i].Combat.AnnHit, dec[i].Combat.AnnHit, "AnnHit@" + i);
                    AssertEqual(src[i].Combat.AnnMisl, dec[i].Combat.AnnMisl, "AnnMisl@" + i);
                    AssertEqual(src[i].Combat.WeaponsTotal, dec[i].Combat.WeaponsTotal, "WeaponsTotal@" + i);
                    AssertEqual(src[i].Combat.WeaponsReady, dec[i].Combat.WeaponsReady, "WeaponsReady@" + i);
                    AssertEqual(src[i].Combat.WeaponPreset, dec[i].Combat.WeaponPreset, "WeaponPreset@" + i);
                    AssertEqual(src[i].Combat.MasterModeSpooled, dec[i].Combat.MasterModeSpooled, "Spooled@" + i);
                    if (i == 5)
                    {
                        AssertTrue(dec[i].Location.WorldPosRawM != null, "WorldPosRawM present@5");
                        AssertEqual(999999.25, dec[i].Location.WorldPosRawM.X, "WorldPosRawM.X@5");
                        AssertEqual(-888888.5, dec[i].Location.WorldPosRawM.Y, "WorldPosRawM.Y@5");
                        AssertEqual(123.75, dec[i].Location.WorldPosRawM.Z, "WorldPosRawM.Z@5");
                    }
                    else
                    {
                        AssertTrue(dec[i].Location.WorldPosRawM == null, "WorldPosRawM null@" + i);
                    }
                    AssertEqual(src[i].CombatEvents.Count, dec[i].CombatEvents.Count, "CombatEvents count@" + i);
                    for (int k = 0; k < src[i].CombatEvents.Count; k++)
                    {
                        AssertEqual(src[i].CombatEvents[k], dec[i].CombatEvents[k], "CombatEvents[" + k + "]@" + i);
                    }
                }

                // Synthesize minimal v1, v2 and v3 header streams (verify backward compatibility)
                for (ushort legacyVer = 1; legacyVer <= 3; legacyVer++)
                {
                    string legacyPath = Path.Combine(tmpDir, "test_v" + legacyVer + ".apreplay");
                    byte[] legacyFrame;
                    using (MemoryStream fm = new MemoryStream())
                    using (BinaryWriter fw = new BinaryWriter(fm, BinaryCodec.Utf8NoBom))
                    {
                        fw.Write(BinaryDeltaReplaySink.FrameKindKeyframe);
                        fw.Write((ushort)(1 << 0)); // root section only
                        fw.Write((byte)(1 << 2));   // FrameSeq only
                        fw.Write((byte)14);         // zigzag(7) = 14
                        fw.Flush();
                        legacyFrame = fm.ToArray();
                    }
                    using (FileStream fs = new FileStream(legacyPath, FileMode.Create, FileAccess.Write))
                    {
                        byte[] h = new byte[16];
                        Buffer.BlockCopy(BinaryDeltaReplaySink.FileMagic, 0, h, 0, 8);
                        BinaryCodec.WriteUInt16LE(h, 8, legacyVer);
                        BinaryCodec.WriteUInt16LE(h, 10, 0);
                        BinaryCodec.WriteUInt32LE(h, 12, 60);
                        fs.Write(h, 0, 16);

                        byte[] ch = new byte[15];
                        BinaryCodec.WriteUInt32LE(ch, 0, BinaryDeltaReplaySink.ChunkMagic);
                        ch[4] = 0; // uncompressed
                        BinaryCodec.WriteUInt16LE(ch, 5, 1);
                        BinaryCodec.WriteUInt32LE(ch, 7, (uint)legacyFrame.Length);
                        BinaryCodec.WriteUInt32LE(ch, 11, (uint)legacyFrame.Length);
                        fs.Write(ch, 0, 15);
                        fs.Write(legacyFrame, 0, legacyFrame.Length);
                    }

                    IList<UnifiedTelemetryFrame> decLegacy = BinaryDeltaReplayReader.ReadAll(legacyPath);
                    AssertEqual(1, decLegacy.Count, "v" + legacyVer + " decoded count");
                    AssertEqual(7UL, decLegacy[0].FrameSeq, "v" + legacyVer + " frame_seq");
                    AssertEqual(0, decLegacy[0].CombatEvents.Count, "v" + legacyVer + " CombatEvents empty");
                    AssertTrue(decLegacy[0].Combat != null && !decLegacy[0].Combat.DecoyCount.HasValue, "v" + legacyVer + " Combat default");
                    AssertTrue(decLegacy[0].Location != null && decLegacy[0].Location.WorldPosRawM == null, "v" + legacyVer + " WorldPosRawM null");
                }
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private static void TestBinaryDeltaReplayV5ClockExtAndV4BackwardCompat()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_v5_clock_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string v5Path = Path.Combine(tmpDir, "test_v5.apreplay");
                List<UnifiedTelemetryFrame> src = BuildRealisticReplaySequence(14);
                string[] sources = new string[]
                {
                    null, "none", "local", "sntp", "sntp", "backend", "live_ws",
                    "live_ws", null, "live_ws", "backend", "backend", "local", "live_ws"
                };
                double?[] offsets = new double?[]
                {
                    null, 0.0, 0.5, -12.75, -12.75, 42.125, -3.5,
                    null, null, 18.25, 18.25, -0.125, 0.0, 7.875
                };
                for (int i = 0; i < src.Count; i++)
                {
                    src[i].SourceStatus.ClockOffsetMs = offsets[i];
                    src[i].SourceStatus.ClockSyncSource = sources[i];
                }
                src[8].SourceStatus = null;

                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(v5Path, 5, true))
                {
                    for (int i = 0; i < src.Count; i++)
                    {
                        sink.OnFrame(src[i]);
                    }
                    sink.Flush();
                }

                byte[] hdr = new byte[16];
                using (FileStream fs = new FileStream(v5Path, FileMode.Open, FileAccess.Read))
                {
                    AssertEqual(16, fs.Read(hdr, 0, 16), "v5 header length");
                }
                AssertEqual((ushort)6, BinaryCodec.ReadUInt16LE(hdr, 8), "v6 header version");

                IList<UnifiedTelemetryFrame> dec = BinaryDeltaReplayReader.ReadAll(v5Path);
                AssertEqual(src.Count, dec.Count, "v5 decoded count");
                for (int i = 0; i < src.Count; i++)
                {
                    if (i == 8)
                    {
                        AssertTrue(dec[i].SourceStatus == null, "SourceStatus null@8");
                    }
                    else
                    {
                        AssertTrue(dec[i].SourceStatus != null, "SourceStatus non-null@" + i);
                        AssertEqual(offsets[i], dec[i].SourceStatus.ClockOffsetMs, "ClockOffsetMs@" + i);
                        AssertEqual(sources[i], dec[i].SourceStatus.ClockSyncSource, "ClockSyncSource@" + i);
                    }
                }

                string v4Path = Path.Combine(tmpDir, "test_v4.apreplay");
                byte[] v4Frame;
                using (MemoryStream fm = new MemoryStream())
                using (BinaryWriter fw = new BinaryWriter(fm, BinaryCodec.Utf8NoBom))
                {
                    fw.Write(BinaryDeltaReplaySink.FrameKindKeyframe);
                    fw.Write((ushort)((1 << 0) | (1 << 1)));
                    fw.Write((byte)(1 << 2));
                    fw.Write((byte)20);
                    fw.Write((byte)1);
                    fw.Write((byte)(1 << 0));
                    fw.Write((byte)1);
                    fw.Flush();
                    v4Frame = fm.ToArray();
                }
                using (FileStream fs = new FileStream(v4Path, FileMode.Create, FileAccess.Write))
                {
                    byte[] h = new byte[16];
                    Buffer.BlockCopy(BinaryDeltaReplaySink.FileMagic, 0, h, 0, 8);
                    BinaryCodec.WriteUInt16LE(h, 8, BinaryDeltaReplaySink.FormatVersionV4);
                    BinaryCodec.WriteUInt16LE(h, 10, 0);
                    BinaryCodec.WriteUInt32LE(h, 12, 60);
                    fs.Write(h, 0, 16);

                    byte[] ch = new byte[15];
                    BinaryCodec.WriteUInt32LE(ch, 0, BinaryDeltaReplaySink.ChunkMagic);
                    ch[4] = 0;
                    BinaryCodec.WriteUInt16LE(ch, 5, 1);
                    BinaryCodec.WriteUInt32LE(ch, 7, (uint)v4Frame.Length);
                    BinaryCodec.WriteUInt32LE(ch, 11, (uint)v4Frame.Length);
                    fs.Write(ch, 0, 15);
                    fs.Write(v4Frame, 0, v4Frame.Length);
                }

                IList<UnifiedTelemetryFrame> decV4 = BinaryDeltaReplayReader.ReadAll(v4Path);
                AssertEqual(1, decV4.Count, "v4 decoded count");
                AssertEqual(10UL, decV4[0].FrameSeq, "v4 frame_seq");
                AssertTrue(decV4[0].SourceStatus != null && decV4[0].SourceStatus.OcrOk, "v4 OcrOk");
                AssertTrue(!decV4[0].SourceStatus.ClockOffsetMs.HasValue, "v4 ClockOffsetMs null");
                AssertTrue(decV4[0].SourceStatus.ClockSyncSource == null, "v4 ClockSyncSource null");
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private static void TestBinaryDeltaReplayV6OcrQualityExtAndV5BackwardCompat()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_v6_ocrq_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string v6Path = Path.Combine(tmpDir, "test_v6.apreplay");
                List<UnifiedTelemetryFrame> src = BuildRealisticReplaySequence(12);
                bool?[] dups = new bool?[] { null, true, false, null, true, true, null, false, null, null, true, false };
                double?[] posConfs = new double?[] { 0.985, 0.985, 0.412, null, 0.873, 0.873, 0.991, null, null, 0.654, 0.654, 0.95 };
                double?[] camConfs = new double?[] { 0.972, 0.972, null, 0.338, 0.81, 0.81, 0.945, null, null, 0.72, 0.72, 0.99 };
                bool?[] glitches = new bool?[] { null, null, null, true, true, null, false, null, null, true, null, null };
                Vec3[] rawCams = new Vec3[]
                {
                    null, null, null, new Vec3(18.5, -2.25, 44.0), new Vec3(22.0, -3.5, 48.75), null,
                    null, null, null, new Vec3(-120.0, 10.5, 175.0), null, null
                };
                double?[] focals = new double?[] { 24.0, 24.0, 35.5, null, 50.0, 50.0, null, null, null, 18.25, 18.25, 24.0 };

                for (int i = 0; i < src.Count; i++)
                {
                    src[i].SourceStatus.IsDuplicatePixelFrame = dups[i];
                    src[i].SourceStatus.OcrPosCtcConf = posConfs[i];
                    src[i].SourceStatus.OcrCamDirCtcConf = camConfs[i];
                    src[i].SourceStatus.CamDirGlitchDetected = glitches[i];
                    src[i].Look.CamDirRaw = rawCams[i];
                    src[i].Look.FocalMm = focals[i];
                }
                src[7].SourceStatus = null;
                src[8].Look = null;

                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(v6Path, 5, true))
                {
                    for (int i = 0; i < src.Count; i++)
                    {
                        sink.OnFrame(src[i]);
                    }
                    sink.Flush();
                }

                byte[] hdr = new byte[16];
                using (FileStream fs = new FileStream(v6Path, FileMode.Open, FileAccess.Read))
                {
                    AssertEqual(16, fs.Read(hdr, 0, 16), "v6 header length");
                }
                AssertEqual((ushort)6, BinaryCodec.ReadUInt16LE(hdr, 8), "v6 header version");

                IList<UnifiedTelemetryFrame> dec = BinaryDeltaReplayReader.ReadAll(v6Path);
                AssertEqual(src.Count, dec.Count, "v6 decoded count");
                for (int i = 0; i < src.Count; i++)
                {
                    if (i == 7)
                    {
                        AssertTrue(dec[i].SourceStatus == null, "v6 SourceStatus null@7");
                    }
                    else
                    {
                        AssertTrue(dec[i].SourceStatus != null, "v6 SourceStatus non-null@" + i);
                        AssertEqual(dups[i], dec[i].SourceStatus.IsDuplicatePixelFrame, "IsDuplicatePixelFrame@" + i);
                        AssertEqual(posConfs[i], dec[i].SourceStatus.OcrPosCtcConf, "OcrPosCtcConf@" + i);
                        AssertEqual(camConfs[i], dec[i].SourceStatus.OcrCamDirCtcConf, "OcrCamDirCtcConf@" + i);
                        AssertEqual(glitches[i], dec[i].SourceStatus.CamDirGlitchDetected, "CamDirGlitchDetected@" + i);
                    }
                    if (i == 8)
                    {
                        AssertTrue(dec[i].Look == null, "v6 Look null@8");
                    }
                    else
                    {
                        AssertTrue(dec[i].Look != null, "v6 Look non-null@" + i);
                        if (rawCams[i] == null)
                        {
                            AssertTrue(dec[i].Look.CamDirRaw == null, "CamDirRaw null@" + i);
                        }
                        else
                        {
                            AssertTrue(dec[i].Look.CamDirRaw != null, "CamDirRaw non-null@" + i);
                            AssertEqual(rawCams[i].X, dec[i].Look.CamDirRaw.X, "CamDirRaw.X@" + i);
                            AssertEqual(rawCams[i].Y, dec[i].Look.CamDirRaw.Y, "CamDirRaw.Y@" + i);
                            AssertEqual(rawCams[i].Z, dec[i].Look.CamDirRaw.Z, "CamDirRaw.Z@" + i);
                        }
                        AssertEqual(focals[i], dec[i].Look.FocalMm, "FocalMm@" + i);
                    }
                }

                // Synthesize minimal v5 frame and ensure backward-compatible read yields null for all 6 v6 fields
                string v5Path = Path.Combine(tmpDir, "test_v5_legacy.apreplay");
                byte[] v5Frame;
                using (MemoryStream fm = new MemoryStream())
                using (BinaryWriter fw = new BinaryWriter(fm, BinaryCodec.Utf8NoBom))
                {
                    fw.Write(BinaryDeltaReplaySink.FrameKindKeyframe);
                    fw.Write((ushort)((1 << 0) | (1 << 1)));
                    fw.Write((byte)(1 << 2));
                    fw.Write((byte)22); // zigzag(11)
                    fw.Write((byte)1);
                    fw.Write((byte)(1 << 0));
                    fw.Write((byte)1);
                    fw.Flush();
                    v5Frame = fm.ToArray();
                }
                using (FileStream fs = new FileStream(v5Path, FileMode.Create, FileAccess.Write))
                {
                    byte[] h = new byte[16];
                    Buffer.BlockCopy(BinaryDeltaReplaySink.FileMagic, 0, h, 0, 8);
                    BinaryCodec.WriteUInt16LE(h, 8, BinaryDeltaReplaySink.FormatVersionV5);
                    BinaryCodec.WriteUInt16LE(h, 10, 0);
                    BinaryCodec.WriteUInt32LE(h, 12, 60);
                    fs.Write(h, 0, 16);

                    byte[] ch = new byte[15];
                    BinaryCodec.WriteUInt32LE(ch, 0, BinaryDeltaReplaySink.ChunkMagic);
                    ch[4] = 0;
                    BinaryCodec.WriteUInt16LE(ch, 5, 1);
                    BinaryCodec.WriteUInt32LE(ch, 7, (uint)v5Frame.Length);
                    BinaryCodec.WriteUInt32LE(ch, 11, (uint)v5Frame.Length);
                    fs.Write(ch, 0, 15);
                    fs.Write(v5Frame, 0, v5Frame.Length);
                }

                IList<UnifiedTelemetryFrame> decV5 = BinaryDeltaReplayReader.ReadAll(v5Path);
                AssertEqual(1, decV5.Count, "v5 legacy decoded count");
                AssertEqual(11UL, decV5[0].FrameSeq, "v5 legacy frame_seq");
                AssertTrue(!decV5[0].SourceStatus.IsDuplicatePixelFrame.HasValue, "v5 IsDuplicatePixelFrame null");
                AssertTrue(!decV5[0].SourceStatus.OcrPosCtcConf.HasValue, "v5 OcrPosCtcConf null");
                AssertTrue(!decV5[0].SourceStatus.OcrCamDirCtcConf.HasValue, "v5 OcrCamDirCtcConf null");
                AssertTrue(!decV5[0].SourceStatus.CamDirGlitchDetected.HasValue, "v5 CamDirGlitchDetected null");
                AssertTrue(decV5[0].Look.CamDirRaw == null, "v5 CamDirRaw null");
                AssertTrue(!decV5[0].Look.FocalMm.HasValue, "v5 FocalMm null");
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private static void AssertKeys(Dictionary<string, object> dict, string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                AssertTrue(dict.ContainsKey(keys[i]), "Missing key: " + keys[i]);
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

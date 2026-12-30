using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Telemetry;
#if BUILD_FULL_LAB
using Apsil.Agent.Extensions;
#endif

namespace Apsil.Agent.Tests
{
    public static class V042DebugProbeTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V042.SchemaV04AndApreplayV4RoundTripAndCompat", TestSchemaV04AndApreplayV4RoundTripAndCompat);
            ctx.Run("V042.RawZoneStackAndNestedContainers", TestRawZoneStackAndNestedContainers);
#if BUILD_FULL_LAB
            ctx.Run("V042.DebugProbeQuotasTransitionsBookmarksAndSummary", TestDebugProbeQuotasTransitionsBookmarksAndSummary);
            ctx.Run("Lab.AccessGateRoleAndScopeEvaluation", TestLabAccessGateEvaluation);
#endif
            ctx.Run("OcrShareExporter.StripsGrpcAndRestoresRawPos", TestOcrShareExporterStripsGrpc);
            ctx.Run("V042.UnknownProtobufFieldCaptureAndDeduplication", TestUnknownProtobufFieldCaptureAndDeduplication);
            ctx.Run("V042.ConfigDebugProbePersistence", TestConfigDebugProbePersistence);
        }

        private static void TestSchemaV04AndApreplayV4RoundTripAndCompat()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "apsil_v042_apreplay_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                // 1) Frame with all V0.4 optional fields populated
                UnifiedTelemetryFrame f1 = new UnifiedTelemetryFrame();
                f1.SessionId = "v042-test";
                f1.FrameSeq = 1UL;
                f1.TimestampUtc = "2026-12-22T22:00:00.0000000Z";
                f1.MonotonicMs = 100.0;
                f1.Game.State = "GAME_STATE_IN_GAME";
                f1.Game.GameMode = "EA_Elimination";
                f1.Game.MenuOpen = false;
                f1.Game.ShardName = "eu1b_test";
                f1.Location.Jurisdiction = "Crusader Security";
                f1.Location.WorldFrame = "PLANET_FIXED";
                f1.Location.WorldPosM = new Vec3(10.0, 20.0, 30.0);
                f1.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_ON_FOOT";
                f1.Actor.Health = 92.5;
                f1.Actor.HealthMax = 100.0;
                f1.Actor.Oxygen = 98.0;
                f1.Actor.Gravity = 1.0;
                f1.Actor.Pressure = 1.0;
                f1.Vehicle.DoorsOpen = "DOOR_OPEN_STATE_OPENED";
                f1.Vehicle.GravityGenerators = true;
                f1.Vehicle.LifeSupport = true;

                // 2) Delta frame switching to zero-G EVA / depressurized
                UnifiedTelemetryFrame f2 = BinaryCodec.CloneFrame(f1);
                f2.FrameSeq = 2UL;
                f2.TimestampUtc = "2026-12-22T22:00:00.0333333Z";
                f2.MonotonicMs = 133.3333;
                f2.Game.GameMode = "SC_Default";
                f2.Game.MenuOpen = true;
                f2.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_EVA";
                f2.Actor.Gravity = 0.0;
                f2.Actor.Pressure = 0.0;
                f2.Actor.Oxygen = 95.5;
                f2.Vehicle.DoorsOpen = "DOOR_OPEN_STATE_CLOSED";
                f2.Vehicle.GravityGenerators = false;
                f2.Vehicle.LifeSupport = false;

                // 3) Frame with NO V0.4 optional fields (verify JSON omission matches ToJsonLine <-> ToJsonObject)
                UnifiedTelemetryFrame fEmpty = new UnifiedTelemetryFrame();
                fEmpty.SessionId = "v042-empty";
                fEmpty.FrameSeq = 3UL;
                fEmpty.TimestampUtc = "2026-12-22T22:00:00.0666666Z";
                fEmpty.MonotonicMs = 166.6666;
                string emptyLine = fEmpty.ToJsonLine();
                Dictionary<string, object> emptyObj = JsonUtil.ParseObject(emptyLine);
                Dictionary<string, object> emptyFromDict = JsonUtil.ParseObject(JsonUtil.Serialize(fEmpty.ToJsonObject()));
                AssertTrue(!emptyObj.ContainsKey("game"), "Empty GameSection omitted from JSONL");
                AssertTrue(!emptyFromDict.ContainsKey("game"), "Empty GameSection omitted from ToJsonObject");
                AssertEqual("0.4", (string)emptyObj["schema_version"], "schema_version=0.4");

                // Verify direct ToJsonLine matches ToJsonObject for populated f1
                Dictionary<string, object> popLine = JsonUtil.ParseObject(f1.ToJsonLine());
                Dictionary<string, object> popDict = JsonUtil.ParseObject(JsonUtil.Serialize(f1.ToJsonObject()));
                AssertEqual(JsonUtil.Serialize(popLine), JsonUtil.Serialize(popDict), "ToJsonLine == ToJsonObject for populated V0.4 frame");

                string path = Path.Combine(tempDir, "v4.apreplay");
                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(path, 60, true))
                {
                    sink.OnFrame(f1);
                    sink.OnFrame(f2);
                    sink.OnFrame(fEmpty);
                    sink.Flush();
                }

                IList<UnifiedTelemetryFrame> read = BinaryDeltaReplayReader.ReadAll(path);
                AssertEqual(3, read.Count, "Read 3 v4 frames");

                AssertEqual("GAME_STATE_IN_GAME", read[0].Game.State, "f1.Game.State");
                AssertEqual("EA_Elimination", read[0].Game.GameMode, "f1.Game.GameMode");
                AssertTrue(read[0].Game.MenuOpen.HasValue && !read[0].Game.MenuOpen.Value, "f1.Game.MenuOpen");
                AssertEqual("eu1b_test", read[0].Game.ShardName, "f1.Game.ShardName");
                AssertEqual("Crusader Security", read[0].Location.Jurisdiction, "f1.Location.Jurisdiction");
                AssertClose(1.0, read[0].Actor.Gravity.Value, 1e-6, "f1.Actor.Gravity");
                AssertClose(1.0, read[0].Actor.Pressure.Value, 1e-6, "f1.Actor.Pressure");
                AssertClose(98.0, read[0].Actor.Oxygen.Value, 1e-6, "f1.Actor.Oxygen");
                AssertClose(100.0, read[0].Actor.HealthMax.Value, 1e-6, "f1.Actor.HealthMax");
                AssertEqual("DOOR_OPEN_STATE_OPENED", read[0].Vehicle.DoorsOpen, "f1.Vehicle.DoorsOpen");
                AssertTrue(read[0].Vehicle.GravityGenerators.Value, "f1.Vehicle.GravityGenerators");
                AssertTrue(read[0].Vehicle.LifeSupport.Value, "f1.Vehicle.LifeSupport");

                AssertEqual("SC_Default", read[1].Game.GameMode, "f2.Game.GameMode");
                AssertTrue(read[1].Game.MenuOpen.Value, "f2.Game.MenuOpen");
                AssertClose(0.0, read[1].Actor.Gravity.Value, 1e-6, "f2.Actor.Gravity");
                AssertClose(0.0, read[1].Actor.Pressure.Value, 1e-6, "f2.Actor.Pressure");
                AssertClose(95.5, read[1].Actor.Oxygen.Value, 1e-6, "f2.Actor.Oxygen");
                AssertEqual("DOOR_OPEN_STATE_CLOSED", read[1].Vehicle.DoorsOpen, "f2.Vehicle.DoorsOpen");
                AssertTrue(!read[1].Vehicle.GravityGenerators.Value, "f2.Vehicle.GravityGenerators");
                AssertTrue(!read[1].Vehicle.LifeSupport.Value, "f2.Vehicle.LifeSupport");

                AssertTrue(read[2].Game == null || !read[2].Game.HasAnyData, "fEmpty.Game cleared cleanly across delta");
                AssertTrue(!read[2].Actor.Gravity.HasValue, "fEmpty.Actor.Gravity null");
                AssertTrue(!read[2].Vehicle.GravityGenerators.HasValue, "fEmpty.Vehicle.GravityGenerators null");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void TestRawZoneStackAndNestedContainers()
        {
            string[] lines = new string[]
            {
                "Client: skollatine Id: 204100509301",
                "CamDir: 10 20 -30 FOV: 71 Focal: 3.00 FStop: 64.0",
                "Zone: DRAK_Marauder_200000468037 Pos: 1.25m 3.50m 0.80m",
                "Zone: Hangar_Medium_01 Pos: 12.00m -8.00m 2.00m",
                "Zone: OOC_Stanton_2a_Cellin Pos: 9676.90m -418.4509km 200.0951km",
                "Zone: SolarSystem_200000000001 Pos: -18987221.5104km -2709162.6305km 200.0951km",
                "Zone: Root Pos: -18987221.5104km -2709162.6305km 200.0951km",
                "Planet: OOC_Stanton_2a_Cellin (Load Complete)",
                "CamPos Planet Zone: 9676.901597 -418450.879080 200095.064397",
                "Radius: 260000.000000 ElevationUnderCam: 526.906250 Altitude: 203405.000000"
            };

            DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines);
            AssertTrue(snap.AllZones != null && snap.AllZones.Count == 5, "Expected 5 RawZoneObservation entries, got " + (snap.AllZones != null ? snap.AllZones.Count : 0));
            AssertEqual("DRAK_Marauder_200000468037", snap.AllZones[0].ZoneName, "Zone[0] name");
            AssertTrue(!snap.AllZones[0].IsKm, "Zone[0] is meters");
            AssertEqual("Hangar_Medium_01", snap.AllZones[1].ZoneName, "Zone[1] hangar preserved");
            AssertTrue(!snap.AllZones[1].IsKm, "Zone[1] is meters");
            AssertClose(12.0, snap.AllZones[1].PosM.X, 1e-4, "Zone[1].PosM.X");
            AssertEqual("OOC_Stanton_2a_Cellin", snap.AllZones[2].ZoneName, "Zone[2] planet");
            AssertTrue(snap.AllZones[2].IsKm, "Zone[2] mixed km");
            AssertClose(-418450.9, snap.AllZones[2].PosM.Y, 1.0, "Zone[2].PosM.Y km->m");
            AssertEqual("Root", snap.AllZones[4].ZoneName, "Zone[4] Root");
        }

#if BUILD_FULL_LAB
        private static void TestDebugProbeQuotasTransitionsBookmarksAndSummary()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "sc_v042_probe_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                DebugProbeRecorder probe = new DebugProbeRecorder(tempDir, "20261222T220000Z-test1234", "PU_Ship Test", true, 30);
                AssertTrue(probe.SessionDirectory.IndexOf("debug_probe_PU_Ship_Test_", StringComparison.Ordinal) >= 0, "Tag included in folder name");

                // 1) Initial transition (game_mode = EA_Elimination, ON_FOOT)
                UnifiedTelemetryFrame f1 = MakeProbeFrame(1, 0.0, "EA_Elimination", "ACTOR_LOCOMOTION_STATE_ON_FOOT", null, 1.0, 1.0, true, new Vec3(0, 0, 1));
                DisplayInfoSnapshot o1 = MakeProbeOcr(new Vec3(1, 2, 3), new Vec3(0, 0, 1), null, "Arena_Zone_01");
                DiagnosticProbeFrameInput i1 = new DiagnosticProbeFrameInput();
                i1.Frame = f1;
                i1.OcrSnapshot = o1;
                i1.BitmapClone = new Bitmap(32, 16);
                i1.OcrBackend = "MiniCNN";
                i1.MeanNcc = 0.91;
                probe.OnFrame(i1);

                // 2) Anomaly: camdir_missing (after cooldown)
                UnifiedTelemetryFrame f2 = MakeProbeFrame(2, 1500.0, "EA_Elimination", "ACTOR_LOCOMOTION_STATE_ON_FOOT", null, 1.0, 1.0, true, null);
                DisplayInfoSnapshot o2 = MakeProbeOcr(new Vec3(2, 2, 3), null, null, "Arena_Zone_01");
                DiagnosticProbeFrameInput i2 = new DiagnosticProbeFrameInput();
                i2.Frame = f2;
                i2.OcrSnapshot = o2;
                i2.BitmapClone = new Bitmap(32, 16);
                i2.OcrBackend = "MiniCNN";
                i2.HadRecentWorldPos = true;
                i2.HadRecentCamDir = true;
                probe.OnFrame(i2);

                // 3) Bookmark bypasses cooldown immediately (+ unknown proto field)
                UnifiedTelemetryFrame f3 = MakeProbeFrame(3, 1510.0, "EA_Elimination", "ACTOR_LOCOMOTION_STATE_ON_FOOT", null, 1.0, 1.0, true, new Vec3(5, 0, 1));
                f3.Events.Add("USER_BOOKMARK");
                UnknownFieldObservation unk = new UnknownFieldObservation();
                unk.MessageName = "ActorState";
                unk.FieldNumber = 42;
                unk.WireType = 0;
                DiagnosticProbeFrameInput i3 = new DiagnosticProbeFrameInput();
                i3.Frame = f3;
                i3.OcrSnapshot = MakeProbeOcr(new Vec3(3, 2, 3), new Vec3(5, 0, 1), null, "Arena_Zone_01");
                i3.NewUnknownFields = new List<UnknownFieldObservation> { unk };
                i3.BitmapClone = new Bitmap(32, 16);
                i3.OcrBackend = "MiniCNN";
                i3.HasBookmark = true;
                probe.OnFrame(i3);

                // 4) Healthy sample (no anomaly, same env, should record once)
                UnifiedTelemetryFrame f4 = MakeProbeFrame(4, 2000.0, "EA_Elimination", "ACTOR_LOCOMOTION_STATE_ON_FOOT", null, 1.0, 1.0, true, new Vec3(6, 0, 1));
                DiagnosticProbeFrameInput i4 = new DiagnosticProbeFrameInput();
                i4.Frame = f4;
                i4.OcrSnapshot = MakeProbeOcr(new Vec3(4, 2, 3), new Vec3(6, 0, 1), null, "Arena_Zone_01");
                i4.BitmapClone = new Bitmap(32, 16);
                i4.OcrBackend = "MiniCNN";
                probe.OnFrame(i4);

                // 5) Transition into ship interior + gravity 0 -> transition crop + raw_zones update
                UnifiedTelemetryFrame f5 = MakeProbeFrame(5, 2500.0, "SC_Default", "ACTOR_LOCOMOTION_STATE_EVA", "DRAK_Marauder_100", 0.0, 0.0, true, new Vec3(10, 0, 2));
                f5.Location.ShipLocalPosM = new Vec3(0.0, 4.0, 1.0);
                DiagnosticProbeFrameInput i5 = new DiagnosticProbeFrameInput();
                i5.Frame = f5;
                i5.OcrSnapshot = MakeProbeOcr(new Vec3(5, 2, 3), new Vec3(10, 0, 2), new Vec3(0.0, 4.0, 1.0), "DRAK_Marauder_100");
                i5.BitmapClone = new Bitmap(32, 16);
                i5.OcrBackend = "MiniCNN";
                probe.OnFrame(i5);

                CaptureRegionConfig reg = new CaptureRegionConfig();
                probe.FlushAndWriteSummary("test_replay.apreplay", reg, "MiniCNN", 3000);

                AssertTrue(File.Exists(Path.Combine(probe.SessionDirectory, "manifest.jsonl")), "manifest.jsonl written");
                AssertTrue(File.Exists(Path.Combine(probe.SessionDirectory, "grpc_context_trace.jsonl")), "grpc_context_trace.jsonl written");
                AssertTrue(File.Exists(Path.Combine(probe.SessionDirectory, "raw_zones_trace.jsonl")), "raw_zones_trace.jsonl written");
                string summaryPath = Path.Combine(probe.SessionDirectory, "session_summary.json");
                AssertTrue(File.Exists(summaryPath), "session_summary.json written");

                string summaryText = File.ReadAllText(summaryPath, new UTF8Encoding(false));
                Dictionary<string, object> summary = JsonUtil.ParseObject(summaryText);
                AssertEqual("apsil_debug_probe_summary/1", (string)summary["schema"], "summary schema");
                AssertEqual(5, Convert.ToInt32(summary["total_frames"], CultureInfo.InvariantCulture), "summary total_frames");
                AssertEqual(2, Convert.ToInt32(summary["transitions"], CultureInfo.InvariantCulture), "summary transitions");
                AssertEqual(1, Convert.ToInt32(summary["bookmarks"], CultureInfo.InvariantCulture), "summary bookmarks");

                Dictionary<string, object> crops = (Dictionary<string, object>)summary["crops"];
                AssertEqual(5, Convert.ToInt32(crops["total"], CultureInfo.InvariantCulture), "crops total (2T + 1B + 1A + 1H)");
                AssertEqual(2, Convert.ToInt32(crops["transitions"], CultureInfo.InvariantCulture), "crops transitions");
                AssertEqual(1, Convert.ToInt32(crops["bookmarks"], CultureInfo.InvariantCulture), "crops bookmarks");
                AssertEqual(1, Convert.ToInt32(crops["anomalies"], CultureInfo.InvariantCulture), "crops anomalies");
                AssertEqual(1, Convert.ToInt32(crops["healthy"], CultureInfo.InvariantCulture), "crops healthy");

                List<object> unks = (List<object>)summary["unknown_proto_fields"];
                AssertEqual(1, unks.Count, "1 unknown proto field in summary");

                string status = probe.GetStatusSummary();
                AssertTrue(status.IndexOf("5/30", StringComparison.Ordinal) >= 0, "status summary count: " + status);
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void TestLabAccessGateEvaluation()
        {
            AssertTrue(!LabAccessGate.EvaluateIdentity(null).Authorized, "null denied");

            AccountIdentityResult userId = new AccountIdentityResult();
            userId.Success = true;
            userId.Role = "user";
            userId.Scope = "device:pair profile:read";
            AssertTrue(!LabAccessGate.EvaluateIdentity(userId).Authorized, "user denied");

            AccountIdentityResult noScope = new AccountIdentityResult();
            noScope.Success = true;
            noScope.Role = "tester";
            noScope.Scope = "device:pair profile:read";
            AssertTrue(!LabAccessGate.EvaluateIdentity(noScope).Authorized, "tester without lab:access denied");

            AccountIdentityResult revoked = new AccountIdentityResult();
            revoked.Revoked = true;
            revoked.Role = "admin";
            revoked.Scope = "device:pair profile:read lab:access admin:users";
            ExtensionAccessStatus revSt = LabAccessGate.EvaluateIdentity(revoked);
            AssertTrue(!revSt.Authorized && revSt.NeedsPairing, "revoked denied and needs pairing");

            AccountIdentityResult testerOk = new AccountIdentityResult();
            testerOk.Success = true;
            testerOk.Role = "tester";
            testerOk.DisplayName = "PilotTester";
            testerOk.Scope = "device:pair profile:read lab:access";
            AssertTrue(LabAccessGate.EvaluateIdentity(testerOk).Authorized, "tester with lab:access allowed");

            AccountIdentityResult adminOk = new AccountIdentityResult();
            adminOk.Success = true;
            adminOk.Role = "admin";
            adminOk.DisplayName = "PilotAdmin";
            adminOk.Scope = "device:pair profile:read lab:access admin:users";
            AssertTrue(LabAccessGate.EvaluateIdentity(adminOk).Authorized, "admin with lab:access allowed");
        }
#endif

        private static void TestOcrShareExporterStripsGrpc()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "apsil_share_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string srcPath = Path.Combine(tempDir, "source.apreplay");
                string dstPath = Path.Combine(tempDir, "source.share.apreplay");

                UnifiedTelemetryFrame f = MakeProbeFrame(1, 100.0, "SC_Default", "SEATED", "ANVL_Arrow_1", 1.0, 1.0, true, new Vec3(0, 1, 0));
                f.Identity.PlayerName = "RealGameHandle";
                f.Identity.ClientId = "secret-cid-999";
                f.Identity.ShardId = "eu1b_private";
                f.SourceStatus.GrpcConnected = true;
                f.SourceStatus.GrpcSeq = 42UL;
                f.SourceStatus.OcrOutlierRejected = true;
                f.SourceStatus.ClockOffsetMs = -12.5;
                f.SourceStatus.ClockSyncSource = "backend";
                f.Location.WorldPosM = new Vec3(100, 200, 300);
                f.Location.WorldPosRawM = new Vec3(111, 222, 333);
                f.Location.AltitudeM = 500.0;
                f.Location.ElevationM = 120.0;
                f.Location.AglM = 999.0; // gRPC radar value should be recomputed from altitude - elevation
                f.Movement.OcrSpeedMps = 45.0;
                f.Movement.GrpcSpeedMps = 50.0;
                f.Vehicle.Health = 0.8;
                f.Vehicle.ShieldLevel = 0.5;
                f.Events.Add("GAME_EVENT_TYPE_ACTOR_DEAD");

                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(srcPath, 60, true))
                {
                    sink.OnFrame(f);
                    sink.Flush();
                }

                UnifiedTelemetryFrame strippedMem = Apsil.Agent.Common.OcrShareExporter.StripToOcrOnly(f, "RedactedAlias");
                AssertClose(0.0, strippedMem.SourceStatus.ClockOffsetMs.Value, 1e-6, "ClockOffsetMs folded to 0.0 in StripToOcrOnly");
                AssertEqual("synced", strippedMem.SourceStatus.ClockSyncSource, "ClockSyncSource normalized to synced in StripToOcrOnly");

                ShareExportResult res = Apsil.Agent.Common.OcrShareExporter.Export(srcPath, dstPath, "RedactedAlias");
                AssertTrue(res.Success && res.FrameCount == 1, "Export succeeded");

                IList<UnifiedTelemetryFrame> outFrames = BinaryDeltaReplayReader.ReadAll(dstPath);
                AssertEqual(1, outFrames.Count, "1 exported frame");
                UnifiedTelemetryFrame o = outFrames[0];
                AssertEqual("RedactedAlias", o.Identity.PlayerName, "Alias replaced");
                AssertTrue(string.IsNullOrEmpty(o.Identity.ClientId), "ClientId stripped");
                AssertTrue(string.IsNullOrEmpty(o.Identity.ShardId), "ShardId stripped");
                AssertTrue(!o.SourceStatus.GrpcConnected && !o.SourceStatus.GrpcSeq.HasValue, "Grpc status stripped");
                AssertTrue(!o.SourceStatus.OcrOutlierRejected, "Outlier flag cleared");
                AssertClose(111.0, o.Location.WorldPosM.X, 1e-6, "Raw OCR pos restored on rejected frame");
                AssertTrue(o.Location.WorldPosRawM == null, "WorldPosRawM cleared");
                AssertClose(380.0, o.Location.AglM.Value, 1e-6, "AGL recomputed from OCR alt-elev");
                AssertTrue(!o.Movement.GrpcSpeedMps.HasValue, "GrpcSpeedMps stripped");
                AssertTrue(!o.Movement.OcrSpeedMps.HasValue, "Single-frame export clears pre-export OcrSpeedMps");
                AssertTrue(!o.Vehicle.Health.HasValue && !o.Actor.Health.HasValue, "Vehicle/Actor HP stripped");
                AssertTrue(o.Events == null || o.Events.Count == 0, "Events stripped");
                AssertTrue(o.Game == null || !o.Game.HasAnyData, "Game section stripped");

                // Verify suffix deduplication
                string dupName = Apsil.Agent.Common.OcrShareExporter.NormalizeShareOutputPath(
                    Path.Combine(tempDir, "race.share.apreplay.share.apreplay.share.apreplay"), srcPath);
                AssertEqual(Path.Combine(tempDir, "race.share.apreplay"), dupName, "Share suffix deduplicated");
                string fromNull = Apsil.Agent.Common.OcrShareExporter.NormalizeShareOutputPath(null,
                    Path.Combine(tempDir, "secret_handle_race.share.apreplay"));
                string fromNullLeaf = Path.GetFileName(fromNull);
                AssertTrue(System.Text.RegularExpressions.Regex.IsMatch(fromNullLeaf,
                               "^apsil_share_(Bravo|Charlie|Echo|Foxtrot|Kilo|Lima|Oscar|Romeo|Sierra|Tango|Victor|Zulu)-[0-9A-F]{2}_.*\\.share\\.apreplay$") &&
                           fromNullLeaf.IndexOf("secret_handle", StringComparison.OrdinalIgnoreCase) < 0,
                    "Default null outputPath yields neutral filename: " + fromNullLeaf);

                // Verify OCR-only transient ship_zone gap bridging (<= 2500 ms same zone/frame/loc)
                List<UnifiedTelemetryFrame> seq = new List<UnifiedTelemetryFrame>();
                UnifiedTelemetryFrame g0 = MakeProbeFrame(1, 1000.0, "EA_ClassicRace", "", "AEGS_Gladius_2000001", 1, 1, false, new Vec3(0, 1, 0));
                g0.Location.WorldFrame = "PLANET_FIXED"; g0.Location.CurrentLocation = "Yela";
                UnifiedTelemetryFrame g1 = MakeProbeFrame(2, 1500.0, "EA_ClassicRace", "", null, 1, 1, false, new Vec3(0, 1, 0));
                g1.Location.WorldFrame = "PLANET_FIXED"; g1.Location.CurrentLocation = "Yela"; g1.Location.ShipZone = null;
                UnifiedTelemetryFrame g2 = MakeProbeFrame(3, 2200.0, "EA_ClassicRace", "", "AEGS_Gladius_2000001", 1, 1, false, new Vec3(0, 1, 0));
                g2.Location.WorldFrame = "PLANET_FIXED"; g2.Location.CurrentLocation = "Yela";
                UnifiedTelemetryFrame g3 = MakeProbeFrame(4, 3000.0, "EA_ClassicRace", "", null, 1, 1, false, new Vec3(0, 1, 0));
                g3.Location.WorldFrame = "PLANET_FIXED"; g3.Location.CurrentLocation = "Yela"; g3.Location.ShipZone = null;
                UnifiedTelemetryFrame g4 = MakeProbeFrame(5, 6000.0, "EA_ClassicRace", "", "AEGS_Gladius_2000001", 1, 1, false, new Vec3(0, 1, 0));
                g4.Location.WorldFrame = "PLANET_FIXED"; g4.Location.CurrentLocation = "Yela";
                seq.Add(g0); seq.Add(g1); seq.Add(g2); seq.Add(g3); seq.Add(g4);
                int bridged = Apsil.Agent.Common.OcrShareExporter.BridgeTransientShipZoneGaps(seq);
                AssertEqual(1, bridged, "Only <=2500ms ship_zone gap bridged");
                AssertEqual("AEGS_Gladius_2000001", seq[1].Location.ShipZone, "Short gap bridged");
                AssertTrue(seq[3].Location.ShipZone == null, "Long gap (>2500ms) kept null");

                // Verify inner exception details surfaced without leaking secrets
                Exception wrapped = new InvalidOperationException("The SSL connection could not be established", new IOException("TLS reset token=supersecret"));
                string safeMsg = SecretRedactor.SafeErrorMessage(wrapped, "supersecret");
                AssertTrue(safeMsg.IndexOf("TLS reset", StringComparison.Ordinal) >= 0 && safeMsg.IndexOf("supersecret", StringComparison.Ordinal) < 0, "SafeErrorMessage surfaces inner detail redacted");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void TestUnknownProtobufFieldCaptureAndDeduplication()
        {
            using (GrpcTelemetryMonitor mon = new GrpcTelemetryMonitor("127.0.0.1", 2942, "", 5000))
            {
                UnknownFieldObservation a = new UnknownFieldObservation();
                a.MessageName = "ActorState";
                a.FieldNumber = 99;
                a.WireType = 2;

                UnknownFieldObservation aDup = new UnknownFieldObservation();
                aDup.MessageName = "ActorState";
                aDup.FieldNumber = 99;
                aDup.WireType = 2;

                UnknownFieldObservation b = new UnknownFieldObservation();
                b.MessageName = "GameFrame";
                b.FieldNumber = 7;
                b.WireType = 0;

                mon.RecordUnknownFields(new List<UnknownFieldObservation> { a, aDup, b });
                List<UnknownFieldObservation> drained1 = mon.DrainNewUnknownFields();
                AssertEqual(2, drained1.Count, "Deduplicated unknown fields count");
                AssertEqual(0, mon.DrainNewUnknownFields().Count, "Second drain empty");
                AssertEqual(2, mon.GetAllUnknownFieldsSnapshot().Count, "Snapshot preserves all seen unknown fields");
            }
        }

        private static void TestConfigDebugProbePersistence()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "sc_v042_cfg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string cfgPath = Path.Combine(tempDir, "client.local.json");
                ClientConfig cfg = new ClientConfig();
                cfg.Ocr.SaveOcrDebugCrops = true;
                cfg.Ocr.DebugProbeTag = "AC GunRush #1!";
                cfg.Ocr.DebugProbeMaxCrops = 5000;
                cfg.NormalizeAndClamp();
                AssertEqual("AC_GunRush_1", cfg.Ocr.DebugProbeTag, "Tag sanitized");
                AssertEqual(1000, cfg.Ocr.DebugProbeMaxCrops, "MaxCrops clamped to 1000");

                ConfigStore.Save(cfgPath, cfg);
                ClientConfig loaded = ConfigStore.LoadOrDefault(cfgPath);
                AssertTrue(loaded.Ocr.SaveOcrDebugCrops, "SaveOcrDebugCrops persisted");
                AssertEqual("AC_GunRush_1", loaded.Ocr.DebugProbeTag, "DebugProbeTag persisted");
                AssertEqual(1000, loaded.Ocr.DebugProbeMaxCrops, "DebugProbeMaxCrops persisted");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static UnifiedTelemetryFrame MakeProbeFrame(
            ulong seq,
            double monoMs,
            string gameMode,
            string loco,
            string shipZone,
            double grav,
            double press,
            bool ocrOk,
            Vec3 camDir)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame();
            f.SessionId = "probe-sess";
            f.FrameSeq = seq;
            f.TimestampUtc = "2026-12-22T22:00:00.0000000Z";
            f.MonotonicMs = monoMs;
            f.SourceStatus.OcrOk = ocrOk;
            f.SourceStatus.OcrLatencyMs = 24.0;
            f.Game.State = "GAME_STATE_IN_GAME";
            f.Game.GameMode = gameMode;
            f.Game.MenuOpen = false;
            f.Actor.Locomotion = loco;
            f.Actor.Gravity = grav;
            f.Actor.Pressure = press;
            f.Location.WorldFrame = "PLANET_FIXED";
            f.Location.WorldPosM = new Vec3(10.0, 20.0, 30.0);
            f.Location.ShipZone = shipZone;
            f.Look.CamDir = camDir;
            return f;
        }

        private static DisplayInfoSnapshot MakeProbeOcr(Vec3 worldPos, Vec3 camDir, Vec3 shipLocal, string zoneName)
        {
            DisplayInfoSnapshot o = new DisplayInfoSnapshot();
            o.WorldFrame = worldPos != null ? "PLANET_FIXED" : "NONE";
            o.WorldPosM = worldPos;
            o.CamDir = camDir;
            o.ShipLocalPosM = shipLocal;
            o.ShipZone = shipLocal != null ? zoneName : null;
            if (!string.IsNullOrEmpty(zoneName))
            {
                RawZoneObservation z = new RawZoneObservation();
                z.ZoneName = zoneName;
                z.IsKm = false;
                z.UnitX = "m";
                z.UnitY = "m";
                z.UnitZ = "m";
                z.PosM = shipLocal != null ? shipLocal.Clone() : new Vec3(0, 0, 0);
                z.RawLine = "Zone: " + zoneName + " Pos: 0.00m 0.00m 0.00m";
                o.AllZones.Add(z);
            }
            return o;
        }

        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("Assertion failed: " + msg);
        }

        private static void AssertEqual(string expected, string actual, string label)
        {
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(label + " mismatch: expected='" + (expected ?? "<null>") + "' actual='" + (actual ?? "<null>") + "'");
            }
        }

        private static void AssertEqual(int expected, int actual, string label)
        {
            if (expected != actual)
            {
                throw new InvalidOperationException(label + " mismatch: expected=" + expected + " actual=" + actual);
            }
        }

        private static void AssertClose(double expected, double actual, double tol, string label)
        {
            if (Math.Abs(expected - actual) > tol)
            {
                throw new InvalidOperationException(label + " mismatch: expected=" + expected + " actual=" + actual + " tol=" + tol);
            }
        }
    }
}

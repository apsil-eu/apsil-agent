using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Apsil.Agent.App.SoloHud;
using Apsil.Agent.Common;

namespace Apsil.Agent.Tests
{
    public static class V0716Wave2ObsBridgeTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V0716.OutputConfig_ObsVideoFolder_RoundTrip", TestObsVideoFolderConfigRoundTrip);
            ctx.Run("V0716.ObsSessionBridge_ParseTimestampAndMatchOffset", TestObsTimestampAndMatch);
            ctx.Run("V0716.ObsSessionBridge_CreateSessionFolder_LightweightZeroAbsPath", TestCreateSessionFolder);
            ctx.Run("V0716.ObsSessionBridge_SanitizeBasename_BlocksTraversalAndWinPaths", TestSanitizeBasename);
            ctx.Run("V0717.ObsSessionBridge_ReuseFolderAndMultiClipSamePov", TestReuseFolderAndMultiClip);
            ctx.Run("V0717.FlightLog_OcrOnlyGunrushAndShortCleanNaming", TestOcrOnlyGunrushAndShortNaming);
            ctx.Run("V0717.SoloHudRacing_SpawnTeleportAndOffCircuitAutoClosure", TestRacingSpawnTeleportAndSelfIntersection);
            ctx.Run("V0718.FlightLog_OcrLocationJitterDebounceAndIndexRevReindex", TestOcrJitterAndIndexRevReindex);
            ctx.Run("V0719.ObsSessionBridge_MvhdDuration_ReplayBuffer_ShadowPlayDvr_AndPresynced", TestMvhdReplayBufferAndShadowPlayDvr);
            ctx.Run("V0721.ObsSessionBridge_LongRecording45MinOverlapAndFrSyncStrings", TestLongRecordingOverlapAndFrStrings);
        }

        private static void TestObsVideoFolderConfigRoundTrip()
        {
            ClientConfig cfg = new ClientConfig();
            Assert(string.IsNullOrEmpty(cfg.Output.ObsVideoFolder), "ObsVideoFolder must default to empty");
            cfg.Output.ObsVideoFolder = "  D:\\OBS\\Recordings  ";
            cfg.NormalizeAndClamp();
            Assert(cfg.Output.ObsVideoFolder == "D:\\OBS\\Recordings", "NormalizeAndClamp should trim ObsVideoFolder");

            ClientConfig cloned = cfg.Clone();
            Assert(cloned.Output.ObsVideoFolder == "D:\\OBS\\Recordings", "Clone should copy ObsVideoFolder");

            string json = JsonUtil.Serialize(cfg.ToJsonObject());
            IDictionary<string, object> parsed = JsonUtil.ParseObject(json);
            ClientConfig roundTrip = ClientConfig.FromJsonObject(parsed);
            Assert(roundTrip.Output.ObsVideoFolder == "D:\\OBS\\Recordings", "JSON round-trip should preserve ObsVideoFolder");
        }

        private static void TestObsTimestampAndMatch()
        {
            DateTime parsedUtc;
            Assert(ObsSessionBridge.TryParseObsTimestampUtc("2026-12-27 14-32-00.mp4", out parsedUtc), "Must parse OBS timestamp");
            DateTime expectedLocal = new DateTime(2026, 12, 27, 14, 32, 0, DateTimeKind.Local);
            Assert(Math.Abs((parsedUtc - expectedLocal.ToUniversalTime()).TotalSeconds) < 1.0, "Parsed UTC must match local OBS stamp");
            Assert(!ObsSessionBridge.TryParseObsTimestampUtc("random_clip.mp4", out parsedUtc), "Non-timestamp filename must return false");

            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0716_match_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                DateTime sessionStartUtc = expectedLocal.ToUniversalTime().AddSeconds(12);
                DateTime sessionEndUtc = sessionStartUtc.AddSeconds(180);
                string vidPath = Path.Combine(tmp, "2026-12-27 14-32-00.mp4");
                File.WriteAllBytes(vidPath, new byte[2048]);
                File.SetLastWriteTimeUtc(vidPath, sessionEndUtc.AddSeconds(2));

                string unrelatedPath = Path.Combine(tmp, "2026-12-26 10-00-00.mp4");
                File.WriteAllBytes(unrelatedPath, new byte[1024]);
                File.SetLastWriteTimeUtc(unrelatedPath, expectedLocal.ToUniversalTime().AddDays(-1));

                FlightLogEntry entry = new FlightLogEntry
                {
                    SessionId = "s1",
                    FileName = "PU_Test.apreplay",
                    RecordedUtc = sessionStartUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    EndUtc = sessionEndUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    DurationSec = 180.0
                };

                ObsVideoMatch match = ObsSessionBridge.FindMatchingVideo(entry, tmp);
                Assert(match != null, "Expected OBS video match");
                Assert(match.FileName == "2026-12-27 14-32-00.mp4", "Unexpected matched file: " + match.FileName);
                Assert(match.SizeBytes == 2048, "Expected exact file size 2048");
                Assert(Math.Abs(match.EstimatedOffsetMs - 12000) <= 500, "Expected ~+12000ms offset, got " + match.EstimatedOffsetMs);
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestCreateSessionFolder()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0716_folder_" + Guid.NewGuid().ToString("N"));
            string capDir = Path.Combine(tmp, "captures");
            string obsDir = Path.Combine(tmp, "obs");
            string sessionsDir = Path.Combine(tmp, "sessions");
            Directory.CreateDirectory(capDir);
            Directory.CreateDirectory(obsDir);
            try
            {
                DateTime obsLocal = new DateTime(2026, 12, 27, 15, 0, 0, DateTimeKind.Local);
                DateTime startUtc = obsLocal.ToUniversalTime().AddSeconds(5);
                DateTime endUtc = startUtc.AddSeconds(90);

                string replayPath = Path.Combine(capDir, "AC_Duel_150005.apreplay");
                File.WriteAllBytes(replayPath, new byte[] { (byte)'A', (byte)'P', (byte)'R', (byte)'E', (byte)'P', (byte)'L', (byte)'A', (byte)'Y' });

                string videoPath = Path.Combine(obsDir, "2026-12-27 15-00-00.mp4");
                File.WriteAllBytes(videoPath, new byte[4096]);
                File.SetLastWriteTimeUtc(videoPath, endUtc.AddSeconds(3));

                FlightLogEntry entry = new FlightLogEntry
                {
                    SessionId = "ac_duel_1",
                    FilePath = replayPath,
                    FileName = "AC_Duel_150005.apreplay",
                    CustomTitle = "Yela Duel",
                    RecordedUtc = startUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    EndUtc = endUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    DurationSec = 90.0
                };

                SessionFolderBuildResult res = ObsSessionBridge.CreateSessionFolder(entry, obsDir, sessionsDir, "Bravo-4A");
                Assert(res.Success, "CreateSessionFolder failed: " + res.Error);
                Assert(Directory.Exists(res.FolderPath), "Session folder must exist");
                Assert(File.Exists(res.ManifestPath), "Manifest file must exist");
                Assert(File.Exists(Path.Combine(res.FolderPath, "AC_Duel_150005.apreplay")), "Replay copy must exist");
                Assert(File.Exists(Path.Combine(res.FolderPath, "2026-12-27 15-00-00.mp4")), "Video copy must exist");
                Assert(res.VideoOffsetMs.HasValue && Math.Abs(res.VideoOffsetMs.Value - 5000) <= 500, "Expected ~+5000ms offset");

                string json = File.ReadAllText(res.ManifestPath);
                Assert(json.IndexOf("\"apsil_session/1\"", StringComparison.Ordinal) >= 0, "Missing schema apsil_session/1");
                Assert(json.IndexOf("embeddedDeflateB64", StringComparison.Ordinal) < 0, "Lightweight Folder Project must NOT embed data");
                Assert(json.IndexOf(":\\\\", StringComparison.Ordinal) < 0 && json.IndexOf("C:\\", StringComparison.OrdinalIgnoreCase) < 0, "Manifest must contain ZERO Windows absolute paths");
                Assert(json.IndexOf("crime_stat", StringComparison.OrdinalIgnoreCase) < 0 && json.IndexOf("client_id", StringComparison.OrdinalIgnoreCase) < 0, "Manifest must respect D4 & privacy freeze");
                Assert(json.IndexOf("\"2026-12-27 15-00-00.mp4\"", StringComparison.Ordinal) >= 0, "Manifest must include relative video filename");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestSanitizeBasename()
        {
            string s1 = ObsSessionBridge.SanitizeBasename("C:\\Users\\alice\\Videos\\2026-12-27 14-00-00.mp4");
            Assert(s1 == "2026-12-27 14-00-00.mp4", "Expected basename only, got " + s1);
            string s2 = ObsSessionBridge.SanitizeBasename("..\\..\\secret:bad*.mp4");
            Assert(s2.IndexOf("..", StringComparison.Ordinal) < 0 && s2.IndexOf(':') < 0 && s2.IndexOf('*') < 0, "SanitizeBasename must strip traversal and invalid chars: " + s2);
        }

        private static void TestReuseFolderAndMultiClip()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0717_reuse_" + Guid.NewGuid().ToString("N"));
            string capDir = Path.Combine(tmp, "captures");
            string obsDir = Path.Combine(tmp, "obs");
            string sessionsDir = Path.Combine(tmp, "sessions");
            Directory.CreateDirectory(capDir);
            Directory.CreateDirectory(obsDir);
            try
            {
                DateTime obsLocal1 = new DateTime(2026, 12, 27, 16, 0, 0, DateTimeKind.Local);
                DateTime obsLocal2 = obsLocal1.AddSeconds(65);
                DateTime startUtc = obsLocal1.ToUniversalTime().AddSeconds(4);
                DateTime endUtc = startUtc.AddSeconds(140);

                string replayPath = Path.Combine(capDir, "PU_Split_160004.apreplay");
                File.WriteAllBytes(replayPath, new byte[] { (byte)'A', (byte)'P', (byte)'R', (byte)'E', (byte)'P', (byte)'L', (byte)'A', (byte)'Y', 1, 2, 3 });

                string v1 = Path.Combine(obsDir, "2026-12-27 16-00-00.mp4");
                string v2 = Path.Combine(obsDir, "2026-12-27 16-01-05.mp4");
                File.WriteAllBytes(v1, new byte[2048]);
                File.WriteAllBytes(v2, new byte[3072]);
                File.SetLastWriteTimeUtc(v1, startUtc.AddSeconds(60));
                File.SetLastWriteTimeUtc(v2, endUtc.AddSeconds(5));

                FlightLogEntry entry = new FlightLogEntry
                {
                    SessionId = "split_1",
                    FilePath = replayPath,
                    FileName = "PU_Split_160004.apreplay",
                    CustomTitle = "Split POV Test",
                    RecordedUtc = startUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    EndUtc = endUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    DurationSec = 140.0
                };

                SessionFolderBuildResult first = ObsSessionBridge.CreateSessionFolder(entry, obsDir, sessionsDir, "Alpha-1A");
                Assert(first.Success && !first.ReusedExisting, "First call must create new folder");
                Assert(first.VideoCount == 2, "Must include both overlapping OBS clips, got " + first.VideoCount);
                string manifestJson = File.ReadAllText(first.ManifestPath);
                Assert(manifestJson.Contains("2026-12-27 16-00-00.mp4") && manifestJson.Contains("2026-12-27 16-01-05.mp4"), "Both clips must be serialized in manifest");

                // Second call on same replay + videos must reuse existing folder without duplicating
                SessionFolderBuildResult second = ObsSessionBridge.CreateSessionFolder(entry, obsDir, sessionsDir, "Alpha-1A");
                Assert(second.Success && second.ReusedExisting, "Second call must reuse existing folder");
                Assert(string.Equals(first.FolderPath, second.FolderPath, StringComparison.OrdinalIgnoreCase), "FolderPath must match exactly");
                Assert(Directory.GetDirectories(sessionsDir).Length == 1, "Zero duplicate folders created");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestOcrOnlyGunrushAndShortNaming()
        {
            Assert(FlightLogIndex.NormalizeLocationDisplayName("Race TimeTrial Stanton3 XGRCluDTrack") == "XGR Club Track", "XGR Club Track OCR concordance");
            Assert(FlightLogIndex.NormalizeLocationDisplayName("Ell153") == "Ellis 3", "Ellis 3 OCR concordance");
            Assert(FlightLogIndex.NormalizeLocationDisplayName("OOC_Stanton_3_ArcCorD") == "ArcCorp", "ArcCorp OCR concordance");
            Assert(FlightLogIndex.NormalizeLocationDisplayName("INVAL1ID LOCATION ID") == string.Empty, "Invalid OCR location stripped");
            Assert(FlightLogIndex.BuildShortSessionTitle("RACE", "Elli53", "Razor", "fallback") == "Ellis 3 \u00B7 Razor", "Short title format");

            // OCR-only Gunrush (no gRPC GameMode, no planet, no ships, INVALID LOCATION ID, on-foot speeds) -> FPS (not PU)
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0717_gunrush_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string fp = Path.Combine(tmp, "Zulu-35_20261227_223453.apreplay");
                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(fp, 32, true))
                {
                    DateTime t0 = new DateTime(2026, 12, 27, 22, 34, 53, DateTimeKind.Utc);
                    for (int i = 0; i < 40; i++)
                    {
                        UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
                        {
                            SessionId = "ocr-gunrush",
                            FrameSeq = (ulong)(i + 1),
                            TimestampUtc = t0.AddMilliseconds(i * 250).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                            MonotonicMs = i * 250.0
                        };
                        f.SourceStatus.OcrOk = true;
                        f.Location.CurrentLocation = "INVAL1ID LOCATION ID";
                        f.Location.WorldFrame = "PLANET_FIXED";
                        f.Location.WorldPosM = new Vec3(i * 1.2, 5.0, 2.0);
                        f.Movement.OcrSpeedMps = 4.5;
                        sink.OnFrame(f);
                    }
                    sink.Flush();
                }
                FlightLogEntry e = FlightLogIndex.IndexReplayFile(fp);
                Assert(e != null, "Gunrush entry indexed");
                Assert(e.Mode == "FPS", "OCR-only Gunrush must classify as FPS instead of PU, got " + e.Mode);
                Assert(e.Title == "FPS / Gun Rush", "Clean default title for OCR-only Gunrush, got " + e.Title);
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestRacingSpawnTeleportAndSelfIntersection()
        {
            SoloHudRacingTracker tr = new SoloHudRacingTracker();
            double t = 0.0;
            ulong seq = 1;

            // 1. Spawn pad at (-318944, -682782, 660620), then teleport 1800m onto off-circuit approach lane
            for (int i = 0; i < 4; i++)
            {
                t += 0.25;
                tr.Update(MakePosFrame(seq++, t, -318944, -682782, 660620, 0.0), t);
            }
            // Teleport jump onto approach lane 450m away from the actual circular circuit
            double cx = -320000.0, cy = -684000.0, cz = 658860.0, rad = 260.0;
            for (int i = 0; i < 16; i++)
            {
                t += 0.25;
                double frac = i / 15.0;
                double x = (cx + rad + 450.0) - frac * 450.0;
                tr.Update(MakePosFrame(seq++, t, x, cy, cz, 120.0), t);
            }
            Assert(tr.Latest.IsFormationLap && !tr.Latest.CurrentLapInvalid, "Spawn teleport must NOT invalidate early formation lap");

            // 2. Fly 1 full circle + slightly past loop closure (32s) -> self-intersection closes formation lap even though spawn was 450m off-circuit!
            for (int k = 1; k <= 140; k++)
            {
                t += 0.25;
                double ang = (k * 0.25 / 32.0) * (2.0 * Math.PI);
                double x = cx + rad * Math.Cos(ang);
                double y = cy + rad * Math.Sin(ang);
                tr.Update(MakePosFrame(seq++, t, x, y, cz, 52.0), t);
            }
            Assert(!tr.Latest.IsFormationLap && tr.Latest.HasReference, "Off-circuit spawn must auto-close formation lap via self-intersection");
            Assert(tr.Latest.BestLapSec.HasValue && Math.Abs(tr.Latest.BestLapSec.Value - 32.0) < 2.5, "Auto-closed formation lap duration ~32s, got " + tr.Latest.BestLapSec);
        }

        private static void TestOcrJitterAndIndexRevReindex()
        {
            // 1. Fuzzy OCR homoglyph + Levenshtein comparison
            Assert(FlightLogIndex.AreFuzzySameLocation("Ellis3", "Elis3"), "Ellis3 == Elis3");
            Assert(FlightLogIndex.AreFuzzySameLocation("Ellis3", "Elli53"), "Ellis3 == Elli53");
            Assert(FlightLogIndex.AreFuzzySameLocation("Ellis3", "Ell153"), "Ellis3 == Ell153");
            Assert(FlightLogIndex.AreFuzzySameLocation("MicroTech", "Micr0Tech"), "MicroTech == Micr0Tech");
            Assert(!FlightLogIndex.AreFuzzySameLocation("Orison", "MicroTech"), "Orison != MicroTech");

            // 2. Oscillating raw OCR location variants emit ZERO false [LOC] milestones
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0718_loc_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string fp = Path.Combine(tmp, "race_jitter.apreplay");
                string[] jitter = { "Ellis3", "Elis3", "Elli53", "Ell153" };
                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(fp, 32, true))
                {
                    DateTime t0 = new DateTime(2026, 12, 28, 0, 47, 0, DateTimeKind.Utc);
                    for (int i = 0; i < 40; i++)
                    {
                        UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
                        {
                            SessionId = "sess-jitter",
                            FrameSeq = (ulong)(i + 1),
                            TimestampUtc = t0.AddSeconds(i * 2).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                            MonotonicMs = i * 2000.0
                        };
                        f.SourceStatus.OcrOk = true;
                        f.Game.GameMode = "AC_ClassicRace";
                        f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                        f.Vehicle.ClassName = "MISC_Razor";
                        f.Location.CurrentLocation = jitter[i % jitter.Length];
                        sink.OnFrame(f);
                    }
                    sink.Flush();
                }

                FlightLogEntry indexed = FlightLogIndex.IndexReplayFile(fp);
                Assert(indexed != null, "Jitter replay indexed");
                Assert(indexed.Events.FindAll(ev => ev.Detail.StartsWith("MILESTONE|loc|", StringComparison.Ordinal)).Count == 0,
                    "Expected 0 false [LOC] milestones for Ellis3 OCR jitter");

                // 3. Existing apsil_flightlog/3 without index_rev (0 < CurrentIndexRevision) auto-reindexes & preserves user metadata
                long sz = new FileInfo(fp).Length;
                string staleV3 = "{\"schema\":\"apsil_flightlog/3\",\"entries\":[{\"session_id\":\"sess-jitter\",\"file_name\":\"race_jitter.apreplay\",\"file_path\":\"" +
                    fp.Replace("\\", "\\\\") + "\",\"size_bytes\":" + sz +
                    ",\"is_favorite\":true,\"custom_title\":\"Mon Chrono\",\"note\":\"Note gardée\",\"events\":[{\"rel_sec\":5,\"kind\":\"transition\",\"label\":\"Elis3\",\"detail\":\"MILESTONE|loc|Ellis3|Elis3\"}]}]}";
                File.WriteAllText(FlightLogIndex.GetIndexPath(tmp), staleV3, new System.Text.UTF8Encoding(false));

                FlightLogIndex loaded = FlightLogIndex.LoadOrEmpty(tmp);
                Assert(loaded.LoadedSchemaVersion == 3 && loaded.LoadedIndexRevision == 0, "Loaded schema=3, index_rev=0");
                Assert(loaded.SyncDirectory(tmp), "SyncDirectory must reindex when index_rev < CurrentIndexRevision");
                Assert(loaded.LoadedIndexRevision == FlightLogIndex.CurrentIndexRevision, "index_rev updated after SyncDirectory");
                FlightLogEntry e = loaded.Entries[0];
                Assert(e.IsFavorite && e.CustomTitle == "Mon Chrono" && e.Note == "Note gardée", "User metadata preserved across index_rev reindex");
                Assert(e.Events.FindAll(ev => ev.Detail.StartsWith("MILESTONE|loc|", StringComparison.Ordinal)).Count == 0,
                    "Stale noisy [LOC] milestone cleared by reindex");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static byte[] BuildSyntheticMp4(double durationSec, DateTime? creationUtc)
        {
            uint timescale = 1000u;
            uint duration = (uint)Math.Round(durationSec * timescale);
            ulong createSec = 0UL;
            if (creationUtc.HasValue)
            {
                DateTime u = creationUtc.Value.Kind == DateTimeKind.Utc ? creationUtc.Value : creationUtc.Value.ToUniversalTime();
                createSec = (ulong)(u - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds + 2082844800UL;
            }
            byte[] buf = new byte[24 + 8 + 116];
            WriteBE32(buf, 0, 24u);
            buf[4] = (byte)'f'; buf[5] = (byte)'t'; buf[6] = (byte)'y'; buf[7] = (byte)'p';
            buf[8] = (byte)'i'; buf[9] = (byte)'s'; buf[10] = (byte)'o'; buf[11] = (byte)'m';
            WriteBE32(buf, 24, 124u);
            buf[28] = (byte)'m'; buf[29] = (byte)'o'; buf[30] = (byte)'o'; buf[31] = (byte)'v';
            WriteBE32(buf, 32, 116u);
            buf[36] = (byte)'m'; buf[37] = (byte)'v'; buf[38] = (byte)'h'; buf[39] = (byte)'d';
            buf[40] = 0; // version 0
            WriteBE32(buf, 44, (uint)createSec);
            WriteBE32(buf, 48, (uint)createSec);
            WriteBE32(buf, 52, timescale);
            WriteBE32(buf, 56, duration);
            return buf;
        }

        private static void WriteBE32(byte[] buf, int off, uint val)
        {
            buf[off] = (byte)((val >> 24) & 0xFF);
            buf[off + 1] = (byte)((val >> 16) & 0xFF);
            buf[off + 2] = (byte)((val >> 8) & 0xFF);
            buf[off + 3] = (byte)(val & 0xFF);
        }

        private static void TestMvhdReplayBufferAndShadowPlayDvr()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0719_mvhd_" + Guid.NewGuid().ToString("N"));
            string capDir = Path.Combine(tmp, "captures");
            string obsDir = Path.Combine(tmp, "obs");
            string sessionsDir = Path.Combine(tmp, "sessions");
            Directory.CreateDirectory(capDir);
            Directory.CreateDirectory(obsDir);
            try
            {
                DateTime endLocal = new DateTime(2026, 12, 27, 14, 35, 0, DateTimeKind.Local);
                DateTime endUtc = endLocal.ToUniversalTime();
                DateTime videoStartUtc = endUtc.AddSeconds(-120);
                DateTime sessionStartUtc = videoStartUtc.AddSeconds(10); // +10000ms offset expected!
                DateTime sessionEndUtc = sessionStartUtc.AddSeconds(90);

                // 1. OBS Replay Buffer (end-timestamp - 120s)
                byte[] mp4 = BuildSyntheticMp4(120.0, videoStartUtc);
                string rbPath = Path.Combine(obsDir, "Replay 2026-12-27 14-35-00.mp4");
                File.WriteAllBytes(rbPath, mp4);
                File.SetLastWriteTimeUtc(rbPath, endUtc);

                VideoContainerMeta meta = VideoContainerHeaderReader.TryRead(rbPath);
                Assert(meta != null && meta.DurationSec.HasValue && Math.Abs(meta.DurationSec.Value - 120.0) < 0.01, "Expected 120.0s mvhd duration");
                Assert(meta.CreationTimeUtc.HasValue && Math.Abs((meta.CreationTimeUtc.Value - videoStartUtc).TotalSeconds) < 1.5, "Expected mvhd creation_time ~videoStartUtc");

                FlightLogEntry entry = new FlightLogEntry
                {
                    SessionId = "s_rb",
                    FileName = "PU_Test.apreplay",
                    RecordedUtc = sessionStartUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    EndUtc = sessionEndUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    DurationSec = 90.0
                };

                List<ObsVideoMatch> rbMatches = ObsSessionBridge.FindMatchingVideos(entry, obsDir);
                Assert(rbMatches.Count == 1, "Expected 1 Replay Buffer match");
                Assert(rbMatches[0].MatchSource == "obs_replay_buffer", "Expected obs_replay_buffer source, got " + rbMatches[0].MatchSource);
                Assert(Math.Abs(rbMatches[0].EstimatedOffsetMs - 10000) <= 500, "Expected ~+10000ms for Replay Buffer, got " + rbMatches[0].EstimatedOffsetMs);
                Assert(rbMatches[0].SyncStatus == "presynced", "Expected presynced status");

                // 2. ShadowPlay DVR (.DVR = end-timestamp - 120s)
                File.Delete(rbPath);
                string dvrPath = Path.Combine(obsDir, "Star Citizen 2026.12.27 - 14.35.00.05.DVR.mp4");
                File.WriteAllBytes(dvrPath, mp4);
                File.SetLastWriteTimeUtc(dvrPath, endUtc);
                List<ObsVideoMatch> dvrMatches = ObsSessionBridge.FindMatchingVideos(entry, obsDir);
                Assert(dvrMatches.Count == 1 && dvrMatches[0].MatchSource == "shadowplay_dvr", "Expected shadowplay_dvr match");
                Assert(Math.Abs(dvrMatches[0].EstimatedOffsetMs - 10000) <= 500, "Expected ~+10000ms for ShadowPlay DVR, got " + dvrMatches[0].EstimatedOffsetMs);

                // 3. Renamed clip with zero creation_time -> uses LastWriteTimeUtc - 120s (never blind 0 ms!)
                File.Delete(dvrPath);
                byte[] mp4NoTime = BuildSyntheticMp4(120.0, null);
                string renPath = Path.Combine(obsDir, "clip_custom.mp4");
                File.WriteAllBytes(renPath, mp4NoTime);
                File.SetLastWriteTimeUtc(renPath, endUtc);
                List<ObsVideoMatch> renMatches = ObsSessionBridge.FindMatchingVideos(entry, obsDir);
                Assert(renMatches.Count == 1 && renMatches[0].MatchSource == "mtime", "Expected mtime match");
                Assert(Math.Abs(renMatches[0].EstimatedOffsetMs - 10000) <= 500, "Expected ~+10000ms from mtime-durationSec, got " + renMatches[0].EstimatedOffsetMs);
                Assert(renMatches[0].DurationSec.HasValue && Math.Abs(renMatches[0].DurationSec.Value - 120.0) < 0.01, "Expected DurationSec 120");

                // 4. CreateSessionFolder serializes syncStatus="presynced" and durationSec=120 with zero absolute paths
                string replayPath = Path.Combine(capDir, "PU_Test.apreplay");
                File.WriteAllBytes(replayPath, new byte[] { (byte)'A', (byte)'P', (byte)'R', (byte)'E', (byte)'P', (byte)'L', (byte)'A', (byte)'Y' });
                entry.FilePath = replayPath;
                SessionFolderBuildResult built = ObsSessionBridge.CreateSessionFolder(entry, obsDir, sessionsDir, "Alpha-1A");
                Assert(built.Success, "CreateSessionFolder failed: " + built.Error);
                string manifestJson = File.ReadAllText(built.ManifestPath);
                Assert(manifestJson.Contains("\"syncStatus\":\"presynced\""), "Manifest must mark Agent pre-sync as presynced: " + manifestJson);
                Assert(manifestJson.Contains("\"durationSec\":120"), "Manifest must include durationSec=120: " + manifestJson);
                Assert(manifestJson.IndexOf(":\\\\", StringComparison.Ordinal) < 0, "Zero absolute Windows paths in manifest");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestLongRecordingOverlapAndFrStrings()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0721_long_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                DateTime videoStartLocal = new DateTime(2026, 12, 28, 0, 38, 0, DateTimeKind.Local);
                DateTime videoStartUtc = videoStartLocal.ToUniversalTime();
                DateTime videoEndUtc = videoStartUtc.AddSeconds(2700.0); // 45 min OBS recording
                DateTime sessionStartUtc = videoStartUtc.AddSeconds(2280.0); // starts at min 38
                DateTime sessionEndUtc = sessionStartUtc.AddSeconds(300.0);

                byte[] mp4 = BuildSyntheticMp4(2700.0, videoStartUtc);
                string vp = Path.Combine(tmp, "2026-12-28 00-38-00.mp4");
                File.WriteAllBytes(vp, mp4);
                File.SetLastWriteTimeUtc(vp, videoEndUtc);

                FlightLogEntry entry = new FlightLogEntry
                {
                    SessionId = "s_long",
                    FileName = "PU_Long.apreplay",
                    RecordedUtc = sessionStartUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    EndUtc = sessionEndUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    DurationSec = 300.0
                };

                List<ObsVideoMatch> matches = ObsSessionBridge.FindMatchingVideos(entry, tmp);
                Assert(matches.Count == 1, "Expected 1 match for 45-min recording overlapping replay");
                Assert(matches[0].MatchSource == "obs_filename", "Expected obs_filename, got " + matches[0].MatchSource);
                Assert(Math.Abs(matches[0].EstimatedOffsetMs - 2280000) <= 500, "Expected ~+2280000ms offset, got " + matches[0].EstimatedOffsetMs);

                // Non-overlapping older 45-min recording ending 5 min before replay must be rejected
                DateTime oldStartLocal = videoStartLocal.AddSeconds(-3600.0);
                string oldName = oldStartLocal.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + ".mp4";
                string oldPath = Path.Combine(tmp, oldName);
                File.WriteAllBytes(oldPath, BuildSyntheticMp4(2700.0, oldStartLocal.ToUniversalTime()));
                File.SetLastWriteTimeUtc(oldPath, oldStartLocal.ToUniversalTime().AddSeconds(2700.0));
                List<ObsVideoMatch> filtered = ObsSessionBridge.FindMatchingVideos(entry, tmp);
                Assert(filtered.Count == 1 && filtered[0].FileName == "2026-12-28 00-38-00.mp4", "Non-overlapping recording must be excluded");

                // FR wording check: no "pré-cal" left in Replay OBS strings
                Assert(UiStrings.Get("fr", "replays_obs_video_tip").Contains("pré-sync"), "FR tip must use pré-sync");
                Assert(UiStrings.Get("fr", "replays_create_session_tip").Contains("pré-sync"), "FR create tip must use pré-sync");
                Assert(UiStrings.Get("fr", "replays_session_created_with_vid").Contains("pré-sync"), "FR created msg must use pré-sync");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static UnifiedTelemetryFrame MakePosFrame(ulong seq, double sec, double x, double y, double z, double spd)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame { FrameSeq = seq, MonotonicMs = sec * 1000.0 };
            f.Location.WorldFrame = "PLANET_FIXED";
            f.Location.WorldPosM = new Vec3(x, y, z);
            f.Movement.GrpcSpeedMps = spd;
            f.SourceStatus.OcrOk = true;
            return f;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException(msg);
        }
    }
}

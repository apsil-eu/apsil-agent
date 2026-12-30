using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public static class V0711LotB1EngineTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private sealed class NullCaptureSource : IScreenCaptureSource
        {
            public string ActiveBackend { get { return "Null"; } }
            public CapturedFrame CaptureRegion(CaptureRegionConfig region, long captureIndex, double monotonicMs)
            {
                return new CapturedFrame(captureIndex, DateTime.UtcNow, monotonicMs, null);
            }
            public void Dispose() { }
        }

        private sealed class NullOcrEngine : IOcrEngine
        {
            public IList<string> RecognizeLines(Bitmap regionBitmap) { return new List<string>(0); }
            public IOcrEngine CreateWorkerInstance() { return this; }
            public void Dispose() { }
        }

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V0711.AppPathsStandardPortableAndMigration", TestAppPathsAndConfigStore);
            ctx.Run("V0711.ConfigCorruptBackupAndUndecryptableDpapiPreserved", TestEng003SecretsAndCorruptBackup);
            ctx.Run("V0711.DiagnosticMetricsLanguageAndDisplayInfo3", TestEng005MetricsLanguage);
            ctx.Run("V0711.MiniCnnIsolatedScanInstance", delegate() { TestEng006IsolatedScan(repoRoot); });
            ctx.Run("V0711.FlightLogBookmarksAndCorruptRejection", TestEng008AndEng009FlightLog);
            ctx.Run("V0711.FusionSessionBreakAndShardReset", TestEng011AndEng012FusionReset);
            ctx.Run("V0711.BinaryReplayBadTicksAndMidStreamResync", TestEng016ReplayResyncAndTicks);
            ctx.Run("V0711.PhysicsOutlierIsolated500KmGlitchRejected", TestEng014IsolatedGlitchRejected);
            ctx.Run("V0711.RegionAutoTrackerSecondaryMonitorX1920", TestEng015SecondaryMonitorX);
            ctx.Run("V0711.NavQtSchedulerNoSpeedBurst", TestDFunc11NavQtScheduler);
            ctx.Run("V0711.DFunc04ShareExportParityE2E", TestDFunc04ShareExportParityE2E);
        }

        private static void TestAppPathsAndConfigStore()
        {
            string root = Path.Combine(Path.GetTempPath(), "apsil_v0711_paths_" + Guid.NewGuid().ToString("N"));
            string appDir = Path.Combine(root, "app");
            string localRoot = Path.Combine(root, "localappdata");
            string docsRoot = Path.Combine(root, "documents");
            string legacyCfg = Path.Combine(appDir, "config");
            string legacyCap = Path.Combine(appDir, "captures");
            Directory.CreateDirectory(legacyCfg);
            Directory.CreateDirectory(legacyCap);
            Directory.CreateDirectory(localRoot);
            Directory.CreateDirectory(docsRoot);
            try
            {
                // Standard installed mode (no portable.flag, no ApsilAgent.sln/.git)
                AssertTrue(!AppPaths.IsPortableMode(appDir), "Standard mode must not be portable");
                string expCfgDir = Path.GetFullPath(Path.Combine(localRoot, "ApsilAgent"));
                string expCapDir = Path.GetFullPath(Path.Combine(docsRoot, "ApsilAgent", "captures"));
                AssertEqual(expCfgDir, AppPaths.GetConfigDirectory(appDir, localRoot), "Installed config dir");
                AssertEqual(expCapDir, AppPaths.GetDefaultCapturesDirectory(appDir, docsRoot), "Installed captures dir");
                AssertEqual(Path.Combine(expCfgDir, "solo_hud.local.json"), AppPaths.GetConfigFilePath("solo_hud.local.json", appDir, localRoot), "Installed GetConfigFilePath");

                // Seed legacy config & captures files
                File.WriteAllText(Path.Combine(legacyCfg, "client.example.json"), "{\"Ocr\":{\"TargetHz\":18}}", Utf8NoBom);
                File.WriteAllText(Path.Combine(legacyCfg, "client.local.json"), "{\"Ocr\":{\"TargetHz\":22}}", Utf8NoBom);
                File.WriteAllText(Path.Combine(legacyCfg, "solo_hud.local.json"), "{\"Enabled\":true}", Utf8NoBom);
                File.WriteAllText(Path.Combine(legacyCfg, "audio_alerts.local.json"), "{\"Enabled\":false}", Utf8NoBom);
                File.WriteAllText(Path.Combine(legacyCfg, "debrief_key.local.json"), "{\"k\":1}", Utf8NoBom);
                File.WriteAllText(Path.Combine(legacyCfg, "live_layout.local.json"), "{\"x\":5}", Utf8NoBom);
                File.WriteAllBytes(Path.Combine(legacyCap, "old.apreplay"), new byte[] { 1, 2, 3 });
                File.WriteAllText(Path.Combine(legacyCap, "old.jsonl"), "{}\n", Utf8NoBom);
                File.WriteAllText(Path.Combine(legacyCap, "flightlog.index.json"), "{}", Utf8NoBom);
                File.WriteAllText(Path.Combine(legacyCap, "ignore.txt"), "nope", Utf8NoBom);

#if BUILD_FULL_LAB
                Apsil.Agent.Extensions.ExtensionRegistry.CreateExtensions();
#endif
                bool firstRun = AppPaths.EnsureLegacyDataMigratedOnce(appDir, localRoot, docsRoot);
                AssertTrue(firstRun, "First migration run returns true");
                AssertTrue(File.Exists(Path.Combine(expCfgDir, AppPaths.MigrationMarkerFileName)), "Migration marker created");
                AssertTrue(File.Exists(Path.Combine(expCfgDir, "client.local.json")), "client.local.json migrated");
                AssertTrue(File.Exists(Path.Combine(expCfgDir, "solo_hud.local.json")), "solo_hud.local.json migrated");
                AssertTrue(File.Exists(Path.Combine(expCfgDir, "audio_alerts.local.json")), "audio_alerts.local.json migrated");
#if BUILD_FULL_LAB
                AssertTrue(File.Exists(Path.Combine(expCfgDir, "debrief_key.local.json")), "debrief_key.local.json migrated");
                AssertTrue(File.Exists(Path.Combine(expCfgDir, "live_layout.local.json")), "live_layout.local.json migrated");
#else
                AssertTrue(!File.Exists(Path.Combine(expCfgDir, "debrief_key.local.json")), "debrief_key.local.json NOT referenced/migrated in public-local");
                AssertTrue(!File.Exists(Path.Combine(expCfgDir, "live_layout.local.json")), "live_layout.local.json NOT referenced/migrated in public-local");
#endif
                AssertTrue(File.Exists(Path.Combine(expCapDir, "old.apreplay")), "old.apreplay migrated");
                AssertTrue(File.Exists(Path.Combine(expCapDir, "old.jsonl")), "old.jsonl migrated");
                AssertTrue(File.Exists(Path.Combine(expCapDir, "flightlog.index.json")), "flightlog.index.json migrated");
                AssertTrue(!File.Exists(Path.Combine(expCapDir, "ignore.txt")), "ignore.txt must not be migrated");

                // Modify target and verify second migration call is a no-op (non-overwrite)
                File.WriteAllText(Path.Combine(expCfgDir, "client.local.json"), "{\"Ocr\":{\"TargetHz\":44}}", Utf8NoBom);
                bool secondRun = AppPaths.EnsureLegacyDataMigratedOnce(appDir, localRoot, docsRoot);
                AssertTrue(!secondRun, "Second migration call skipped via marker");
                AssertTrue(File.ReadAllText(Path.Combine(expCfgDir, "client.local.json"), Utf8NoBom).Contains("44"), "Existing migrated config not overwritten");

                // ConfigStore installed-mode wiring (no real %LOCALAPPDATA% / Documents touched)
                string resolvedInstalled = ConfigStore.ResolveConfigPathForTest(null, appDir, localRoot, docsRoot);
                AssertEqual(Path.Combine(expCfgDir, "client.local.json"), resolvedInstalled, "ConfigStore resolves installed client.local.json");
                AssertEqual(expCapDir, ConfigStore.ResolveOutputDirectoryForTest("captures", resolvedInstalled, appDir, localRoot, docsRoot), "ConfigStore resolves installed captures under Documents");
                AssertEqual(expCapDir, ConfigStore.ResolveOutputDirectoryForTest("captures", null, appDir, localRoot, docsRoot), "ConfigStore resolves null configPath captures under Documents");

                // Fallback to <appDir>\config\client.example.json when target client.local.json absent
                File.Delete(Path.Combine(expCfgDir, "client.local.json"));
                ClientConfig fallbackCfg = ConfigStore.LoadOrDefaultForTest(resolvedInstalled, appDir, localRoot);
                AssertEqual(18, fallbackCfg.Ocr.TargetHz, "LoadOrDefault falls back to appDir client.example.json");
                AssertTrue(!File.Exists(Path.Combine(expCfgDir, "client.local.json")), "LoadOrDefault must not create client.local.json");

                // Portable mode via portable.flag
                File.WriteAllText(Path.Combine(appDir, AppPaths.PortableFlagFileName), "", Utf8NoBom);
                AssertTrue(AppPaths.IsPortableMode(appDir), "portable.flag enables portable mode");
                AssertEqual(Path.GetFullPath(legacyCfg), AppPaths.GetConfigDirectory(appDir, localRoot), "Portable config dir");
                AssertEqual(Path.GetFullPath(legacyCap), AppPaths.GetDefaultCapturesDirectory(appDir, docsRoot), "Portable captures dir");
                AssertEqual(Path.Combine(Path.GetFullPath(legacyCfg), "client.local.json"), ConfigStore.ResolveConfigPathForTest(null, appDir, localRoot, docsRoot), "ConfigStore portable resolve");
                AssertEqual(Path.GetFullPath(legacyCap), ConfigStore.ResolveOutputDirectoryForTest("captures", null, appDir, localRoot, docsRoot), "ConfigStore portable captures resolve");
            }
            finally
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
        }

        private static void TestEng003SecretsAndCorruptBackup()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "apsil_v0711_sec_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string plain;
                AssertTrue(DpapiSecretStore.TryUnprotect("", out plain) && plain == "", "Empty TryUnprotect returns true");
                AssertTrue(!DpapiSecretStore.TryUnprotect("dpapi:!!!not-base64!!!", out plain), "Bad base64 TryUnprotect returns false");
                AssertTrue(!DpapiSecretStore.TryUnprotect("dpapi:AQIDBA==", out plain), "Invalid DPAPI payload TryUnprotect returns false");

                // Undecryptable dpapi: blobs preserved across Load -> Clone -> Save
                string badPassBlob = "dpapi:AQIDBAUGBwgJCgsMDQ4P";
                string badTokBlob = "dpapi:ERITFBUWFxgZGhscHR4f";
                string cfgPath = Path.Combine(tempDir, "client.local.json");
                string rawJson = "{\"Grpc\":{\"Host\":\"127.0.0.1\",\"Port\":2942,\"Passphrase\":\"" + badPassBlob + "\",\"RefreshToken\":\"" + badTokBlob + "\"},\"Account\":{\"RefreshToken\":\"" + badTokBlob + "\"}}";
                File.WriteAllText(cfgPath, rawJson, Utf8NoBom);

                ClientConfig loaded = ConfigStore.LoadOrDefault(cfgPath);
                AssertEqual("", loaded.Grpc.Passphrase, "Undecryptable passphrase stays empty in memory");
                AssertEqual("", loaded.Grpc.RefreshToken, "Undecryptable grpc token stays empty in memory");
                AssertEqual("", loaded.Account.RefreshToken, "Undecryptable account token stays empty in memory");
                AssertTrue(loaded.Grpc.HasUndecryptableSecrets, "Grpc.HasUndecryptableSecrets == true");
                AssertTrue(loaded.Account.HasUndecryptableSecrets, "Account.HasUndecryptableSecrets == true");

                ClientConfig cloned = loaded.Clone();
                AssertTrue(cloned.Grpc.HasUndecryptableSecrets, "Clone preserves Grpc undecryptable blob");
                AssertTrue(cloned.Account.HasUndecryptableSecrets, "Clone preserves Account undecryptable blob");
                ConfigStore.Save(cfgPath, cloned);

                string savedText = File.ReadAllText(cfgPath, Utf8NoBom);
                AssertTrue(savedText.Contains(badPassBlob), "Saved JSON preserves undecryptable Grpc.Passphrase blob");
                AssertTrue(savedText.Contains(badTokBlob), "Saved JSON preserves undecryptable RefreshToken blob");

                // Setting a new non-empty secret clears preserved blob and writes protected value
                cloned.Grpc.Passphrase = "new-real-pass";
                cloned.Grpc.RefreshToken = "new-real-grpc-tok";
                cloned.Account.RefreshToken = "new-real-acct-tok";
                AssertTrue(!cloned.Grpc.HasUndecryptableSecrets, "Setting new Grpc secrets clears HasUndecryptableSecrets");
                AssertTrue(!cloned.Account.HasUndecryptableSecrets, "Setting new Account secret clears HasUndecryptableSecrets");
                ConfigStore.Save(cfgPath, cloned);
                ClientConfig reloaded = ConfigStore.LoadOrDefault(cfgPath);
                AssertEqual("new-real-pass", reloaded.Grpc.Passphrase, "New passphrase round-trips");
                AssertEqual("new-real-acct-tok", reloaded.Account.RefreshToken, "New account token round-trips");

                // Corrupt JSON creates .corrupt.bak
                string corruptPath = Path.Combine(tempDir, "corrupt.local.json");
                File.WriteAllText(corruptPath, "{not valid json", Utf8NoBom);
                ClientConfig def = ConfigStore.LoadOrDefault(corruptPath);
                AssertTrue(def != null && def.Ocr != null, "Corrupt config returns defaults");
                AssertTrue(File.Exists(corruptPath + ".corrupt.bak"), ".corrupt.bak created on FormatException");
                AssertEqual("{not valid json", File.ReadAllText(corruptPath + ".corrupt.bak", Utf8NoBom), ".corrupt.bak preserves raw corrupt content");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void TestEng005MetricsLanguage()
        {
            DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();
            for (int i = 0; i < 20; i++)
            {
                UnifiedTelemetryFrame f = new UnifiedTelemetryFrame();
                f.SourceStatus = new SourceStatusSection { OcrOk = false, GrpcConnected = true };
                f.Look = new LookSection();
                metrics.OnFrame(f);
            }
            PipelineSnapshot frDefault = metrics.GetSnapshot(true, "Connected", 20.0, 1UL, "");
            AssertEqual("r_DisplayInfo OFF (tapez r_DisplayInfo 3)", frDefault.OcrQualityWarning, "FR default warning points to r_DisplayInfo 3");
            PipelineSnapshot enOverride = metrics.GetSnapshot(true, "Connected", 20.0, 1UL, "", "en");
            AssertEqual("r_DisplayInfo OFF (type r_DisplayInfo 3)", enOverride.OcrQualityWarning, "EN override warning points to r_DisplayInfo 3");
            metrics.SetLanguage("en");
            AssertEqual("en", metrics.Language, "SetLanguage normalizes to en");
            PipelineSnapshot enSnap = metrics.GetSnapshot(true, "Connected", 20.0, 1UL, "");
            AssertEqual("r_DisplayInfo OFF (type r_DisplayInfo 3)", enSnap.OcrQualityWarning, "SetLanguage(en) emits EN warning");
            metrics.SetLanguage("fr-FR");
            AssertEqual("fr", metrics.Language, "SetLanguage normalizes fr-FR to fr");
        }

        private static void TestEng006IsolatedScan(string repoRoot)
        {
            string modelPath = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v4.bin");
            if (!File.Exists(modelPath)) return;
            using (MiniCnnOcrEngine live = new MiniCnnOcrEngine(modelPath, "en-US", true))
            using (MiniCnnOcrEngine scan = live.CreateIsolatedScanInstance())
            {
                AssertTrue(ReferenceEquals(live.Model, scan.Model), "Isolated scan shares immutable weights");
                AssertTrue(!ReferenceEquals(live.LayoutCache, scan.LayoutCache), "Isolated scan has independent LayoutCache");
                ContextLayoutKey key = new ContextLayoutKey(730, 400, "SC_Default", "SEATED", true);
                live.LayoutCache.Set(key, new ContextLayoutEntry { ImgW = 730, ImgH = 400, RowCount = 24 });
                scan.ResetAtlasCache();
                scan.ClearLayoutCache();
                ContextLayoutEntry found;
                AssertTrue(live.LayoutCache.TryGet(key, out found), "Resetting isolated scan cache must not affect live engine");
            }
        }

        private static void TestEng008AndEng009FlightLog()
        {
            string dir = Path.Combine(Path.GetTempPath(), "apsil_v0711_fl_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string replayPath = Path.Combine(dir, "bm_session.apreplay");
                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(replayPath, 10, true))
                {
                    UnifiedTelemetryFrame f1 = new UnifiedTelemetryFrame { SessionId = "s_bm", FrameSeq = 1, MonotonicMs = 1000.0, TimestampUtc = "2026-06-01T12:00:00.0000000Z" };
                    f1.Events.Add("USER_BOOKMARK");
                    f1.CombatEvents.Add("USER_BOOKMARK"); // duplicate on same frame should be deduplicated
                    sink.OnFrame(f1);

                    UnifiedTelemetryFrame f2 = new UnifiedTelemetryFrame { SessionId = "s_bm", FrameSeq = 2, MonotonicMs = 3500.0, TimestampUtc = "2026-06-01T12:00:02.5000000Z" };
                    f2.Events.Add("AUTO_BOOKMARK:MISSILE_LOCK");
                    sink.OnFrame(f2);
                }

                FlightLogEntry entry = FlightLogIndex.IndexReplayFile(replayPath);
                AssertTrue(entry != null && entry.FrameCount == 2, "Valid replay indexed via streaming reader");
                int bmCount = 0;
                bool hasUser = false, hasAuto = false;
                for (int i = 0; i < entry.Events.Count; i++)
                {
                    FlightLogEvent ev = entry.Events[i];
                    if (ev.Kind == "bookmark")
                    {
                        bmCount++;
                        if (ev.Detail == "USER_BOOKMARK") hasUser = true;
                        if (ev.Detail == "AUTO_BOOKMARK:MISSILE_LOCK") hasAuto = true;
                    }
                }
                AssertEqual(2, bmCount, "USER_BOOKMARK + AUTO_BOOKMARK indexed without duplicate");
                AssertTrue(hasUser && hasAuto, "Both bookmark kinds present");

                // Corrupt and empty replays must return null and not be cached
                string badPath = Path.Combine(dir, "corrupt.apreplay");
                File.WriteAllText(badPath, "NOT_A_VALID_APREPLAY_FILE_12345", Utf8NoBom);
                AssertTrue(FlightLogIndex.IndexReplayFile(badPath) == null, "Corrupt replay returns null");

                string emptyPath = Path.Combine(dir, "empty.apreplay");
                using (BinaryDeltaReplaySink emptySink = new BinaryDeltaReplaySink(emptyPath, 10, true)) { }
                AssertTrue(FlightLogIndex.IndexReplayFile(emptyPath) == null, "Empty 0-frame replay returns null");

                FlightLogIndex idx = new FlightLogIndex();
                idx.SyncDirectory(dir);
                AssertEqual(1, idx.Entries.Count, "Only valid replay cached in flightlog.index.json");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestEng011AndEng012FusionReset()
        {
            AssertEqual(1800.0, TelemetryFusionEngine.MaxGrpcFreshAgeMs, "MaxGrpcFreshAgeMs == 1800");
            using (NullCaptureSource cap = new NullCaptureSource())
            using (NullOcrEngine ocr = new NullOcrEngine())
            using (TelemetryFusionEngine engine = new TelemetryFusionEngine(new ClientConfig(), cap, ocr, null, null, null))
            {
                bool glitch, shipRej;
                DisplayInfoSnapshot snap = new DisplayInfoSnapshot
                {
                    WorldFrame = "PLANET_FIXED",
                    WorldPosM = new Vec3(1000.0, 2000.0, 3000.0),
                    Planet = "Daymar",
                    CurrentLocation = "Brio's Breaker Yard",
                    ShipZone = "AEGS_Gladius_123",
                    CamDir = new Vec3(10.0, 20.0, 0.0)
                };
                TelemetryStreamResponse grpcA = new TelemetryStreamResponse { Game = new GameFrame { State = GameState.InGame, Debug = new GameDebugInfo { HasShardId = true, ShardId = "shard_A" } } };
                engine.BuildUnifiedFrameForTest(1, DateTime.UtcNow, 1000.0, snap, true, grpcA, 1UL, 10.0, new List<string>(), out glitch, out shipRej);
                AssertTrue(engine.HasLastAcceptedWorldPosForTest && engine.HadRecentCamDirForTest && engine.HadRecentShipZoneForTest, "State populated before break");

                // Shard change resets filters & flags
                TelemetryStreamResponse grpcB = new TelemetryStreamResponse { Game = new GameFrame { State = GameState.InGame, Debug = new GameDebugInfo { HasShardId = true, ShardId = "shard_B" } } };
                engine.BuildUnifiedFrameForTest(2, DateTime.UtcNow, 1100.0, new DisplayInfoSnapshot(), true, grpcB, 2UL, 10.0, new List<string>(), out glitch, out shipRej);
                AssertTrue(!engine.HasLastAcceptedWorldPosForTest && !engine.HadRecentCamDirForTest && !engine.HadRecentShipZoneForTest, "ShardId change resets fusion state");

                // Repopulate then enter loading screen -> resets state
                engine.BuildUnifiedFrameForTest(3, DateTime.UtcNow, 1200.0, snap, true, grpcB, 3UL, 10.0, new List<string>(), out glitch, out shipRej);
                AssertTrue(engine.HasLastAcceptedWorldPosForTest, "State repopulated");
                TelemetryStreamResponse grpcLoading = new TelemetryStreamResponse { Game = new GameFrame { State = GameState.Loading, Debug = new GameDebugInfo { HasShardId = true, ShardId = "shard_B" } } };
                engine.BuildUnifiedFrameForTest(4, DateTime.UtcNow, 1300.0, new DisplayInfoSnapshot(), true, grpcLoading, 4UL, 10.0, new List<string>(), out glitch, out shipRej);
                AssertTrue(!engine.HasLastAcceptedWorldPosForTest && !engine.HadRecentCamDirForTest && !engine.HadRecentShipZoneForTest, "Loading entry resets fusion state");
            }
        }

        private static void TestEng016ReplayResyncAndTicks()
        {
            string dir = Path.Combine(Path.GetTempPath(), "apsil_v0711_resync_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string chunk1Path = Path.Combine(dir, "c1.apreplay");
                string chunk2Path = Path.Combine(dir, "c2.apreplay");
                using (BinaryDeltaReplaySink s1 = new BinaryDeltaReplaySink(chunk1Path, 2, false))
                {
                    s1.OnFrame(new UnifiedTelemetryFrame { SessionId = "s", FrameSeq = 1, MonotonicMs = 100.0, TimestampUtc = "2026-06-01T12:00:00.0000000Z" });
                    s1.OnFrame(new UnifiedTelemetryFrame { SessionId = "s", FrameSeq = 2, MonotonicMs = 200.0, TimestampUtc = "2026-06-01T12:00:00.1000000Z" });
                }
                using (BinaryDeltaReplaySink s2 = new BinaryDeltaReplaySink(chunk2Path, 2, false))
                {
                    s2.OnFrame(new UnifiedTelemetryFrame { SessionId = "s", FrameSeq = 3, MonotonicMs = 300.0, TimestampUtc = "2026-06-01T12:00:00.2000000Z" });
                    s2.OnFrame(new UnifiedTelemetryFrame { SessionId = "s", FrameSeq = 4, MonotonicMs = 400.0, TimestampUtc = "2026-06-01T12:00:00.3000000Z" });
                }

                // Splice chunk1 + corrupt mid-stream junk (>= 15 bytes) + chunk2 payload
                byte[] b1 = File.ReadAllBytes(chunk1Path);
                byte[] b2 = File.ReadAllBytes(chunk2Path);
                byte[] junk = Encoding.ASCII.GetBytes("CORRUPT_MIDSTREAM_GARBAGE_BYTES!!");
                string combined = Path.Combine(dir, "mid_corrupt.apreplay");
                using (MemoryStream ms = new MemoryStream())
                {
                    ms.Write(b1, 0, b1.Length);
                    ms.Write(junk, 0, junk.Length);
                    ms.Write(b2, 16, b2.Length - 16);
                    File.WriteAllBytes(combined, ms.ToArray());
                }

                ReplayReadResult res = BinaryDeltaReplayReader.ReadAllWithDiagnostics(combined);
                AssertEqual(4, res.Frames.Count, "Mid-stream resync recovers both valid chunks");
                AssertEqual(1, res.CorruptChunkCount, "Mid-stream resync counts 1 corrupt chunk");
                AssertEqual(1UL, res.Frames[0].FrameSeq, "Chunk 1 frame 1 intact");
                AssertEqual(4UL, res.Frames[3].FrameSeq, "Chunk 2 frame 4 intact");

                // Out-of-range DateTime ticks throw InvalidDataException
                string badTickPath = Path.Combine(dir, "bad_ticks.apreplay");
                using (MemoryStream ms = new MemoryStream())
                {
                    ms.Write(b1, 0, 16); // header
                    using (MemoryStream raw = new MemoryStream())
                    using (BinaryWriter rw = new BinaryWriter(raw, Utf8NoBom, true))
                    {
                        rw.Write(BinaryDeltaReplaySink.FrameKindKeyframe);
                        rw.Write((ushort)1); // section 0 (Root)
                        rw.Write((byte)(1 << 3)); // TimestampUtc
                        rw.Write((byte)0x01); // exact ISO ticks mode
                        // Write negative ZigZag varint (-1 -> encoded 1)
                        rw.Write((byte)0x01);
                        rw.Flush();
                        byte[] rawBytes = raw.ToArray();
                        byte[] ch = new byte[15];
                        BinaryCodec.WriteUInt32LE(ch, 0, BinaryDeltaReplaySink.ChunkMagic);
                        ch[4] = 0;
                        BinaryCodec.WriteUInt16LE(ch, 5, 1);
                        BinaryCodec.WriteUInt32LE(ch, 7, (uint)rawBytes.Length);
                        BinaryCodec.WriteUInt32LE(ch, 11, (uint)rawBytes.Length);
                        ms.Write(ch, 0, 15);
                        ms.Write(rawBytes, 0, rawBytes.Length);
                    }
                    ms.Position = 0;
                    bool threw = false;
                    try
                    {
                        foreach (UnifiedTelemetryFrame f in BinaryDeltaReplayReader.ReadFrames(ms)) { }
                    }
                    catch (InvalidDataException)
                    {
                        threw = true;
                    }
                    AssertTrue(threw, "Negative DateTime ticks must throw InvalidDataException");
                }
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestEng014IsolatedGlitchRejected()
        {
            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5, 5);
            bool rej; Vec3 pos; Vec3 vel; double? spd;
            filter.Apply("SOLAR_SYSTEM", new Vec3(1000000.0, 0.0, 0.0), null, 1000.0, null, null, "", null, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Baseline accepted");
            filter.Apply("SOLAR_SYSTEM", new Vec3(3000000.0, 0.0, 0.0), null, 1050.0, null, null, "", null, out rej, out pos, out vel, out spd);
            AssertTrue(rej, "Isolated >500 km glitch rejected");
            AssertTrue(Math.Abs(pos.X - 1000000.0) < 0.1, "Baseline untouched after glitch");
            filter.Apply("SOLAR_SYSTEM", new Vec3(1000010.0, 0.0, 0.0), null, 1100.0, null, null, "", null, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Return to normal position accepted cleanly");
            AssertTrue(Math.Abs(pos.X - 1000010.0) < 0.1, "Post-glitch normal X preserved");
        }

        private static void TestEng015SecondaryMonitorX()
        {
            CaptureRegionConfig current = new CaptureRegionConfig { X = 3110, Y = 0, Width = 730, Height = 389 };
            RegionDetectionResult detected = new RegionDetectionResult
            {
                Success = true,
                HasBottomPlanetBlock = true,
                Region = new CaptureRegionConfig { X = 3200, Y = 0, Width = 640, Height = 440 }
            };
            CaptureRegionConfig safe;
            bool accepted = RegionAutoTracker.ShouldAcceptBackgroundRegion(current, detected, false, true, out safe);
            AssertTrue(accepted && safe != null, "Secondary monitor candidate accepted");
            AssertTrue(safe.X >= 3110, "Secondary monitor X must not be clamped toward 0, got " + safe.X);
        }

        private static void TestDFunc11NavQtScheduler()
        {
            AssertTrue(CaptureScheduler.IsNavOrQtMasterMode("NAV"), "NAV detected");
            AssertTrue(CaptureScheduler.IsNavOrQtMasterMode("MASTER_MODE_NAV_FLT"), "NAV_FLT detected");
            AssertTrue(CaptureScheduler.IsNavOrQtMasterMode("QUANTUM_MODE"), "QUANTUM detected");
            AssertTrue(CaptureScheduler.IsNavOrQtMasterMode("QT"), "QT detected");
            AssertTrue(!CaptureScheduler.IsNavOrQtMasterMode("SCM"), "SCM is not NAV/QT");
            AssertEqual(10, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "NAV", "SC_Default", 1.0, 950.0, null), "NAV speed 950 m/s stays 10 Hz");
            AssertEqual(30, CaptureScheduler.ComputeEffectiveCaptureHz(30, false, false, false, 0, true, "SCM", "SC_Default", 1.0, 50.0, null), "SCM bursts to 30 Hz");
        }

        private static void TestDFunc04ShareExportParityE2E()
        {
            string dir = Path.Combine(Path.GetTempPath(), "apsil_v0711_dfunc04_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string fullPath = Path.Combine(dir, "local_full.apreplay");
                string sharePath = Path.Combine(dir, "local_full.share.apreplay");

                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(fullPath, 10, true))
                {
                    for (int i = 0; i < 4; i++)
                    {
                        UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
                        {
                            SchemaVersion = UnifiedTelemetryFrame.CurrentSchemaVersion,
                            SessionId = "dfunc04-e2e",
                            FrameSeq = (ulong)(i + 1),
                            TimestampUtc = "2026-06-01T14:00:0" + i + ".0000000Z",
                            MonotonicMs = 1000.0 + i * 500.0,
                            GrpcGameTimeUnixMs = 1780000000000L + i * 500,
                            UniverseTimeUnixMs = 1780000001000L + i * 500
                        };
                        f.SourceStatus.OcrOk = true;
                        f.SourceStatus.OcrConfidence = 0.96;
                        f.SourceStatus.OcrOutlierRejected = (i == 1);
                        f.SourceStatus.GrpcConnected = true;
                        f.SourceStatus.GrpcSeq = (ulong)(100 + i);
                        f.SourceStatus.GrpcAgeMs = 12.0;
                        f.SourceStatus.ClockOffsetMs = -17.25;
                        f.SourceStatus.ClockSyncSource = "sntp";

                        f.Identity.PlayerName = "RealSecretHandle";
                        f.Identity.ClientId = "secret-client-id-42";
                        f.Identity.ShardId = "pub_eu_shard_99";

                        f.Location.WorldFrame = "PLANET_FIXED";
                        f.Location.CurrentLocation = "Lorville";
                        f.Location.Planet = "Hurston";
                        f.Location.WorldPosM = (i == 1) ? new Vec3(999.0, 999.0, 999.0) : new Vec3(12000.0 + i, 34000.0, 56000.0);
                        f.Location.WorldPosRawM = (i == 1) ? new Vec3(12001.5, 34000.5, 56000.5) : null;
                        f.Location.AltitudeM = 420.0 + i;
                        f.Location.ElevationM = 120.0;
                        f.Location.AglM = 9999.0; // gRPC radar contamination
                        f.Location.ShipZone = (i == 1) ? null : "AEGS_AVGR_1234";
                        f.Location.Jurisdiction = "Hurston Dynamics";

                        f.Look.CamDir = new Vec3(45.0 + i, -12.0, 0.0);
                        f.Look.FovDeg = 86.0;

                        f.Movement.OcrSpeedMps = 42.0;
                        f.Movement.GrpcSpeedMps = 43.0;
                        f.Vehicle.ClassName = "AEGS_Avenger_Titan";
                        f.Game.ShardName = "secret_shard_name";
                        f.CombatEvents.Add("HIT_DETECTED");
                        sink.OnFrame(f);
                    }
                }

                ShareExportResult exp = OcrShareExporter.Export(fullPath, sharePath, "PilotAlias");
                AssertTrue(exp.Success, "OcrShareExporter succeeded: " + exp.Error);

                IList<UnifiedTelemetryFrame> full = BinaryDeltaReplayReader.ReadAll(fullPath);
                IList<UnifiedTelemetryFrame> shared = BinaryDeltaReplayReader.ReadAll(exp.OutputPath);
                AssertEqual(full.Count, shared.Count, "Frame count parity");

                for (int i = 0; i < shared.Count; i++)
                {
                    UnifiedTelemetryFrame a = full[i];
                    UnifiedTelemetryFrame b = shared[i];

                    // Spatial parity: raw OCR restored, AGL = Altitude - Elevation
                    Vec3 expectedPos = a.Location.WorldPosRawM ?? a.Location.WorldPosM;
                    AssertTrue(Math.Abs(b.Location.WorldPosM.X - expectedPos.X) < 0.0001 &&
                               Math.Abs(b.Location.WorldPosM.Y - expectedPos.Y) < 0.0001 &&
                               Math.Abs(b.Location.WorldPosM.Z - expectedPos.Z) < 0.0001, "Spatial parity frame " + i);
                    AssertTrue(b.Location.WorldPosRawM == null, "WorldPosRawM cleared");
                    AssertTrue(b.Location.AglM.HasValue && Math.Abs(b.Location.AglM.Value - (a.Location.AltitudeM.Value - a.Location.ElevationM.Value)) < 0.0001, "AGL recomputed from OCR only");

                    // Temporal parity (folded to 1ms UTC with ClockOffsetMs=-17.25 applied, MonotonicMs rebased to 0)
                    DateTime expectedFoldedUtc = DateTime.Parse(a.TimestampUtc, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal).AddMilliseconds(-17.25);
                    AssertEqual(expectedFoldedUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture), b.TimestampUtc, "Folded TimestampUtc parity");
                    AssertTrue(Math.Abs((a.MonotonicMs - full[0].MonotonicMs) - b.MonotonicMs) < 0.2, "Rebased MonotonicMs parity");
                    AssertEqual((double?)0.0, b.SourceStatus.ClockOffsetMs, "ClockOffsetMs folded to 0.0");
                    AssertEqual("synced", b.SourceStatus.ClockSyncSource, "ClockSyncSource normalized to synced");
                    AssertTrue(!string.Equals(a.SessionId, b.SessionId, StringComparison.Ordinal), "Fresh random SessionId applied");
                    AssertTrue(!b.GrpcGameTimeUnixMs.HasValue && !b.UniverseTimeUnixMs.HasValue, "gRPC/Universe timestamps stripped");

                    // Contextual parity
                    AssertEqual(a.Location.WorldFrame, b.Location.WorldFrame, "WorldFrame parity");
                    AssertEqual(a.Location.CurrentLocation, b.Location.CurrentLocation, "CurrentLocation parity");
                    AssertEqual(a.Location.Planet, b.Location.Planet, "Planet parity");
                    AssertTrue(Math.Abs(b.Look.CamDir.X - a.Look.CamDir.X) < 0.0001, "CamDir parity");

                    // Ship parity (raw OCR ShipZone, short gap bridged on frame 1)
                    AssertEqual("AEGS_AVGR_1234", b.Location.ShipZone, "Raw OCR ShipZone kept and gap bridged on frame " + i);
                    AssertTrue(b.Location.ShipZoneRaw == null, "ShipZoneRaw cleared");

                    // Zero gRPC fields / IDs, alias applied
                    AssertEqual("PilotAlias", b.Identity.PlayerName, "Display alias applied");
                    AssertTrue(b.Identity.ClientId == null && b.Identity.ShardId == null, "ClientId/ShardId stripped");
                    AssertTrue(!b.SourceStatus.GrpcConnected && !b.SourceStatus.GrpcSeq.HasValue && !b.SourceStatus.GrpcAgeMs.HasValue, "gRPC source status stripped");
                    AssertTrue(b.Movement == null || !b.Movement.GrpcSpeedMps.HasValue, "GrpcSpeedMps stripped");
                    AssertTrue(b.Vehicle == null || string.IsNullOrEmpty(b.Vehicle.ClassName), "Vehicle gRPC class stripped");
                    AssertTrue(b.Game == null || string.IsNullOrEmpty(b.Game.ShardName), "Game shard stripped");
                    AssertTrue(b.Location.Jurisdiction == null, "Jurisdiction stripped");
                    AssertTrue(b.CombatEvents == null || b.CombatEvents.Count == 0, "CombatEvents stripped");
                }

                // Also verify in-memory StripToOcrOnly restores ShipZoneRaw when present
                UnifiedTelemetryFrame rawFrame = new UnifiedTelemetryFrame();
                rawFrame.Location.ShipZone = "CONTAMINATED_GRPC_SHIP";
                rawFrame.Location.ShipZoneRaw = "AEGS_AVGR_1234";
                UnifiedTelemetryFrame strippedMem = OcrShareExporter.StripToOcrOnly(rawFrame, "PilotAlias");
                AssertEqual("AEGS_AVGR_1234", strippedMem.Location.ShipZone, "StripToOcrOnly restores ShipZoneRaw");
                AssertTrue(strippedMem.Location.ShipZoneRaw == null, "StripToOcrOnly clears ShipZoneRaw");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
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

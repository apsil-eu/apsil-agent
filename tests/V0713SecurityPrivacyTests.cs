using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using Apsil.Agent.Common;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public static class V0713SecurityPrivacyTests
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V0713.GrpcHostValidatorDualPcLanTailscaleAndBlockPublic", TestGrpcHostValidator);
            ctx.Run("V0713.H2GrpcClientEncodingRatioAndSizeGuards", TestH2GrpcDecompressGuards);
            ctx.Run("V0713.AppPathsTraversalIsolationAndMigrationSafety", delegate { TestAppPaths(repoRoot); });
            ctx.Run("V0713.ProcessLauncherAllowlistAndUncBlock", TestProcessLauncher);
            ctx.Run("V0713.SecretRedactorAndDpapiValidation", TestSecretRedactorAndDpapi);
            ctx.Run("V0713.SntpAndBackendClockBounds", TestClockSyncBounds);
            ctx.Run("V0713.DeviceFlowPortalUrlValidation", TestDeviceFlowPortalUrls);
            ctx.Run("V0713.UserCfgBackupPreservationAndEol", TestUserCfgHardening);
            ctx.Run("V0713.LocalDiskPrivacyOcrShareAndDebugMasking", TestDiskPrivacyAndOcrShare);
        }

        private static void TestGrpcHostValidator()
        {
            string[] allowed = new string[]
            {
                "127.0.0.1", "127.0.0.42", "::1", "[::1]",
                "10.0.0.5", "172.16.5.2", "172.31.255.1", "192.168.1.42",
                "100.64.0.12", "100.127.255.1", "169.254.10.2",
                "fc00::1", "fd12::1", "fe80::1",
                "localhost", "gaming-pc.local"
            };
            for (int i = 0; i < allowed.Length; i++)
            {
                AssertTrue(GrpcHostValidator.IsValidHost(allowed[i]), "Allowed host rejected: " + allowed[i]);
            }

            string[] blocked = new string[]
            {
                "8.8.8.8", "1.1.1.1", "::ffff:8.8.8.8",
                "100.63.255.255", "100.128.0.1",
                "192.0.2.1", "198.51.100.1", "203.0.113.1",
                "224.0.0.1", "255.255.255.255", "0.0.0.1",
                "2001:4860:4860::8888", "2001:db8::1", "ff02::1"
            };
            for (int i = 0; i < blocked.Length; i++)
            {
                AssertTrue(!GrpcHostValidator.IsValidHost(blocked[i]), "Disallowed public/special IP accepted: " + blocked[i]);
            }

            AssertTrue(GrpcHostValidator.IsLoopbackAddress("127.0.0.1"), "127.0.0.1 is loopback");
            AssertTrue(GrpcHostValidator.IsLoopbackAddress("localhost"), "localhost is loopback");
            AssertTrue(GrpcHostValidator.IsLoopbackAddress("[::1]"), "[::1] is loopback");
            AssertTrue(GrpcHostValidator.IsLoopbackAddress("::ffff:127.0.0.1"), "::ffff:127.0.0.1 is loopback");
            AssertTrue(!GrpcHostValidator.IsLoopbackAddress("192.168.1.42"), "LAN IP is not loopback");
            AssertTrue(!GrpcHostValidator.IsLoopbackAddress("100.64.0.12"), "Tailscale IP is not loopback");
            AssertTrue(!GrpcHostValidator.IsAllowedLanOrLoopbackAddress(IPAddress.Parse("8.8.8.8")), "8.8.8.8 blocked");
            AssertTrue(GrpcHostValidator.IsAllowedLanOrLoopbackAddress(IPAddress.Parse("100.64.0.12")), "Tailscale allowed");

            string san = GrpcHostValidator.SanitizeHeaderMessage("ok\u0007\r\n\u202Eevil", 1024);
            AssertEqual("okevil", san, "SanitizeHeaderMessage strips control and bidi chars");
        }

        private static void TestH2GrpcDecompressGuards()
        {
            byte[] small = Utf8.GetBytes("ok-identity");
            byte[] idOut = H2GrpcClient.DecompressGrpcPayload(small, 0, small.Length, "identity");
            AssertEqual("ok-identity", Utf8.GetString(idOut), "identity encoding passthrough");

            foreach (string badEnc in new string[] { "br", "lz4", "zstd" })
            {
                bool threw = false;
                try { H2GrpcClient.DecompressGrpcPayload(small, 0, small.Length, badEnc); }
                catch (InvalidDataException) { threw = true; }
                AssertTrue(threw, "Unsupported grpc-encoding must throw InvalidDataException: " + badEnc);
            }

            // Ratio bomb well below 16 MiB (2 MiB zeros compresses to ~2 KiB -> ratio ~1000:1 > 50:1)
            byte[] zeros = new byte[2 * 1024 * 1024];
            byte[] gzBomb;
            using (MemoryStream ms = new MemoryStream())
            {
                using (GZipStream gz = new GZipStream(ms, CompressionMode.Compress, true))
                {
                    gz.Write(zeros, 0, zeros.Length);
                }
                gzBomb = ms.ToArray();
            }
            bool ratioRejected = false;
            try { H2GrpcClient.DecompressGrpcPayload(gzBomb, 0, gzBomb.Length, "gzip"); }
            catch (InvalidDataException) { ratioRejected = true; }
            AssertTrue(ratioRejected, "Compression ratio bomb >50:1 must be rejected even under 16 MiB");
        }

        private static void TestAppPaths(string repoRoot)
        {
            string appPathsSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Common", "AppPaths.cs"), Utf8);
            AssertTrue(appPathsSrc.IndexOf("debrief" + "_key", StringComparison.OrdinalIgnoreCase) < 0,
                "AppPaths.cs must not hardcode private key filename");
            AssertTrue(appPathsSrc.IndexOf("live" + "_layout", StringComparison.OrdinalIgnoreCase) < 0,
                "AppPaths.cs must not hardcode private layout filename");

            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0713_paths_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string[] badNames = new string[] { "../evil.json", "..\\evil.json", "sub/a.json", "sub\\a.json", "C:a.json", "..", "" };
                for (int i = 0; i < badNames.Length; i++)
                {
                    bool threw = false;
                    try { AppPaths.GetConfigFilePath(badNames[i], tmp, tmp); }
                    catch (ArgumentException) { threw = true; }
                    AssertTrue(threw, "GetConfigFilePath must reject traversal name: " + badNames[i]);
                }

                // Partial migration completes even when client.local.json already exists in target
                string appDir = Path.Combine(tmp, "app");
                string localRoot = Path.Combine(tmp, "local");
                string docsRoot = Path.Combine(tmp, "docs");
                Directory.CreateDirectory(Path.Combine(appDir, "config"));
                Directory.CreateDirectory(Path.Combine(localRoot, AppPaths.AppFolderName));
                File.WriteAllText(Path.Combine(localRoot, AppPaths.AppFolderName, "client.local.json"), "{}", Utf8);
                File.WriteAllText(Path.Combine(appDir, "config", "solo_hud.local.json"), "{\"x\":1}", Utf8);
                bool migrated = AppPaths.EnsureLegacyDataMigratedOnce(appDir, localRoot, docsRoot);
                AssertTrue(migrated, "Migration should succeed without short-circuiting on client.local.json");
                AssertTrue(File.Exists(Path.Combine(localRoot, AppPaths.AppFolderName, "solo_hud.local.json")),
                    "solo_hud.local.json must be migrated even when client.local.json already existed");
                AssertTrue(File.Exists(Path.Combine(localRoot, AppPaths.AppFolderName, AppPaths.MigrationMarkerFileName)),
                    "Migration marker written on clean completion");
            }
            finally { TryDelete(tmp); }
        }

        private static Assembly LoadAppAssembly()
        {
#if BUILD_FULL_LAB
            string name = "ApsilAgent-lab.dll";
#else
            string name = "ApsilAgent.dll";
#endif
            return Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, name));
        }

        private static void TestProcessLauncher()
        {
            Assembly appAsm = LoadAppAssembly();
            Type launcher = appAsm.GetType("Apsil.Agent.App.ProcessLauncher", true);
            MethodInfo openShell = launcher.GetMethod("TryOpenShell", BindingFlags.Public | BindingFlags.Static);
            MethodInfo reveal = launcher.GetMethod("TryRevealInExplorer", BindingFlags.Public | BindingFlags.Static);

            Func<ProcessStartInfo, bool> okStub = delegate(ProcessStartInfo psi) { return true; };

            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0713_launch_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string badExe = Path.Combine(tmp, "evil.exe");
                string badPs1 = Path.Combine(tmp, "evil.ps1");
                string goodHtml = Path.Combine(tmp, "viewer.html");
                File.WriteAllText(badExe, "x", Utf8);
                File.WriteAllText(badPs1, "x", Utf8);
                File.WriteAllText(goodHtml, "<html></html>", Utf8);

                string[] blockedTargets = new string[]
                {
                    "http://apsil.eu",
                    "file:///C:/Windows/System32/cmd.exe",
                    "ms-msdt:/id PCWDiagnostic",
                    "javascript:alert(1)",
                    @"\\server\share\file.txt",
                    badExe,
                    badPs1
                };
                for (int i = 0; i < blockedTargets.Length; i++)
                {
                    object[] args = new object[] { blockedTargets[i], "en", null, okStub };
                    bool ok = (bool)openShell.Invoke(null, args);
                    AssertTrue(!ok, "ProcessLauncher must block target: " + blockedTargets[i]);
                }

                object[] okHttps = new object[] { "https://apsil.eu/", "en", null, okStub };
                AssertTrue((bool)openShell.Invoke(null, okHttps), "ProcessLauncher must allow https://apsil.eu/");

                object[] okHtml = new object[] { goodHtml, "en", null, okStub };
                AssertTrue((bool)openShell.Invoke(null, okHtml), "ProcessLauncher must allow local .html");

                ProcessStartInfo captured = null;
                Func<ProcessStartInfo, bool> capStub = delegate(ProcessStartInfo psi) { captured = psi; return true; };
                object[] revArgs = new object[] { goodHtml, "fr", null, capStub };
                AssertTrue((bool)reveal.Invoke(null, revArgs), "TryRevealInExplorer succeeded");
                AssertTrue(captured != null && string.IsNullOrEmpty(captured.Arguments) &&
                           captured.ArgumentList.Count == 1 &&
                           captured.ArgumentList[0] == "/select," + Path.GetFullPath(goodHtml),
                    "TryRevealInExplorer must pass /select,<fullPath> via ArgumentList");
            }
            finally { TryDelete(tmp); }
        }

        private static void TestSecretRedactorAndDpapi()
        {
            string sample = "Passphrase=correct horse battery staple; code=auth_code_99&user_code=ABCD-EFGH " +
                            "{\"refreshToken\":\"rt1\",\"accessToken\":\"at2\",\"id_token\":\"it3\",\"clientSecret\":\"cs4\",\"deviceCode\":\"dc5\"} " +
                            "dpapi:AQAAANCMnd8BFdERjHoAwE/Cl+sBAAAA== passphrase%3Durlencodedsecret&";
            string red = SecretRedactor.Redact(sample, (string)null);
            string[] forbidden = new string[]
            {
                "correct horse battery staple", "auth_code_99", "ABCD-EFGH",
                "rt1", "at2", "it3", "cs4", "dc5",
                "AQAAANCMnd8BFdERjHoAwE", "urlencodedsecret"
            };
            for (int i = 0; i < forbidden.Length; i++)
            {
                AssertTrue(red.IndexOf(forbidden[i], StringComparison.Ordinal) < 0,
                    "SecretRedactor leaked: " + forbidden[i] + " in: " + red);
            }

            string fakeDpapi = "dpapi:not-valid-base64!!!";
            string protectedFake = DpapiSecretStore.Protect(fakeDpapi);
            AssertTrue(!string.Equals(protectedFake, fakeDpapi, StringComparison.Ordinal),
                "Malformed dpapi: input must be DPAPI-encrypted rather than passed through");
            AssertTrue(DpapiSecretStore.IsProtected(protectedFake), "Re-protected blob has dpapi: prefix");
            AssertEqual(fakeDpapi, DpapiSecretStore.Unprotect(protectedFake), "Round-trip recovers original text");
        }

        private static void TestClockSyncBounds()
        {
            DateTime t1 = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
            byte[] req1 = SntpClockSyncClient.BuildRequestPacket(t1);
            byte[] req2 = SntpClockSyncClient.BuildRequestPacket(t1);
            bool anyDiff = false;
            for (int i = 44; i < 48; i++)
            {
                if (req1[i] != req2[i]) { anyDiff = true; break; }
            }
            AssertTrue(anyDiff, "SNTP request fraction bits must include CSPRNG nonce");

            byte[] resp = new byte[48];
            resp[0] = 0x24; // LI=0, VN=4, Mode=4
            resp[1] = 2;
            Buffer.BlockCopy(req1, 40, resp, 24, 8);
            SntpClockSyncClient.WriteNtpTimestamp(resp, 32, t1.AddMilliseconds(5));
            SntpClockSyncClient.WriteNtpTimestamp(resp, 40, t1.AddMilliseconds(6));
            ClockSyncResult parsed;

            byte[] liAlarm = (byte[])resp.Clone();
            liAlarm[0] = 0xE4; // LI=3 alarm
            AssertTrue(!SntpClockSyncClient.TryParseResponsePacket(liAlarm, req1, t1, t1.AddMilliseconds(10), out parsed),
                "SNTP LI==3 must be rejected");

            byte[] kod = (byte[])resp.Clone();
            kod[1] = 0;
            AssertTrue(!SntpClockSyncClient.TryParseResponsePacket(kod, req1, t1, t1.AddMilliseconds(10), out parsed),
                "SNTP stratum==0 must be rejected");

            byte[] stratum16 = (byte[])resp.Clone();
            stratum16[1] = 16;
            AssertTrue(!SntpClockSyncClient.TryParseResponsePacket(stratum16, req1, t1, t1.AddMilliseconds(10), out parsed),
                "SNTP stratum==16 must be rejected");

            AssertTrue(!SntpClockSyncClient.TryParseResponsePacket(resp, req1, t1, t1.AddMilliseconds(-50), out parsed),
                "SNTP negative RTT must be rejected");

            byte[] hugeOffset = (byte[])resp.Clone();
            SntpClockSyncClient.WriteNtpTimestamp(hugeOffset, 32, t1.AddHours(26));
            SntpClockSyncClient.WriteNtpTimestamp(hugeOffset, 40, t1.AddHours(26));
            AssertTrue(!SntpClockSyncClient.TryParseResponsePacket(hugeOffset, req1, t1, t1.AddMilliseconds(10), out parsed),
                "SNTP offset >24h must be rejected");

            // Backend clock sync requires explicit protocol=cristian-v1
            long sMs = (long)(t1 - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            AssertTrue(!BackendClockSyncClient.TryParseTimeResponse("{\"server_utc_ms\":" + sMs + "}", t1, t1.AddMilliseconds(20), out parsed),
                "BackendClockSyncClient must reject missing protocol field");
            AssertTrue(BackendClockSyncClient.TryParseTimeResponse(
                "{\"server_utc_ms\":" + sMs + ",\"protocol\":\"cristian-v1\"}", t1, t1.AddMilliseconds(20), out parsed),
                "BackendClockSyncClient accepts explicit cristian-v1");
        }

        private static void TestDeviceFlowPortalUrls()
        {
            string spoofJson = "{\"device_code\":\"dc1\",\"user_code\":\"ABCD-1234\",\"verification_uri\":\"https://evil.example/phish\",\"verification_uri_complete\":\"https://evil.example/phish?c=1\",\"expires_in\":600,\"interval\":5}";
            DeviceCodeStartResult res;
            AssertTrue(DeviceFlowAuthClient.TryParseDeviceStartJson(spoofJson, out res), "Valid device start JSON parses");
            AssertEqual(DeviceFlowAuthClient.DefaultPortalBaseUrl + "/device", res.VerificationUri, "Spoofed verification_uri falls back to portal.apsil.eu");
            AssertEqual(string.Empty, res.VerificationUriComplete, "Spoofed verification_uri_complete cleared");

            string goodJson = "{\"device_code\":\"dc1\",\"user_code\":\"ABCD-1234\",\"verification_uri\":\"https://portal.apsil.eu/device\",\"verification_uri_complete\":\"https://portal.apsil.eu/device?user_code=ABCD-1234\",\"expires_in\":600,\"interval\":5}";
            AssertTrue(DeviceFlowAuthClient.TryParseDeviceStartJson(goodJson, out res), "Trusted portal URLs parse");
            AssertEqual("https://portal.apsil.eu/device", res.VerificationUri, "Trusted verification_uri kept");
            AssertEqual("https://portal.apsil.eu/device?user_code=ABCD-1234", res.VerificationUriComplete, "Trusted verification_uri_complete kept");
        }

        private static void TestUserCfgHardening()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0713_ucfg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string cfgPath = Path.Combine(tmp, "USER.cfg");
                string bakPath = cfgPath + ".bak";
                File.WriteAllText(cfgPath, "sys_spec = 4\nr_DisplayInfo = 1\n", Utf8);

                StarCitizenUserCfgHelper.ApplyDisplayInfoLevel(tmp, 2);
                AssertTrue(File.Exists(bakPath), "Original USER.cfg.bak created");
                string firstBak = File.ReadAllText(bakPath, Utf8);
                AssertTrue(firstBak.Contains("r_DisplayInfo = 1", StringComparison.Ordinal), "First backup holds original content");
                string afterFirst = File.ReadAllText(cfgPath, Utf8);
                AssertTrue(afterFirst.IndexOf("\r\n", StringComparison.Ordinal) < 0 && afterFirst.Contains("\n", StringComparison.Ordinal),
                    "LF-only EOL preserved");

                StarCitizenUserCfgHelper.ApplyDisplayInfoLevel(tmp, 3);
                AssertEqual(firstBak, File.ReadAllText(bakPath, Utf8), "Second run must NOT overwrite original USER.cfg.bak");
            }
            finally { TryDelete(tmp); }
        }

        private static void TestDiskPrivacyAndOcrShare()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0713_priv_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                OutputConfig oc = new OutputConfig
                {
                    EnableBinaryReplaySink = true,
                    EnableJsonlSink = true,
                    SmartFileNaming = true,
                    AutoSplitOnMainMenu = true
                };
                System.Text.RegularExpressions.Regex callsignRx = new System.Text.RegularExpressions.Regex(
                    "^(Bravo|Charlie|Echo|Foxtrot|Kilo|Lima|Oscar|Romeo|Sierra|Tango|Victor|Zulu)-[0-9A-F]{2}$",
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                AssertTrue(callsignRx.IsMatch(oc.LocalPlayerAlias), "Default LocalPlayerAlias must match NATO-2HEX: " + oc.LocalPlayerAlias);
                HashSet<string> samples = new HashSet<string>(StringComparer.Ordinal);
                for (int si = 0; si < 16; si++)
                {
                    string g = OutputConfig.GenerateTacticalCallsign();
                    AssertTrue(callsignRx.IsMatch(g), "Generated callsign format invalid: " + g);
                    samples.Add(g);
                }
                AssertTrue(samples.Count >= 4, "Generated callsigns must vary across draws");

                OutputConfig upgradedPilot = OutputConfig.FromJsonObject(new Dictionary<string, object>(StringComparer.Ordinal) { { "LocalPlayerAlias", "Pilot" } });
                AssertTrue(callsignRx.IsMatch(upgradedPilot.LocalPlayerAlias), "Legacy 'Pilot' alias must upgrade to NATO-2HEX");
                OutputConfig upgradedEmpty = OutputConfig.FromJsonObject(new Dictionary<string, object>(StringComparer.Ordinal) { { "LocalPlayerAlias", "" } });
                AssertTrue(callsignRx.IsMatch(upgradedEmpty.LocalPlayerAlias), "Empty alias must generate NATO-2HEX");
                OutputConfig customKept = OutputConfig.FromJsonObject(new Dictionary<string, object>(StringComparer.Ordinal) { { "LocalPlayerAlias", "Skol-1" } });
                AssertEqual("Skol-1", customKept.LocalPlayerAlias, "Custom alias must be preserved");

                string rejNorm, rejErr;
                AssertTrue(!GrpcHostValidator.TryValidateHost("8.8.8.8", out rejNorm, out rejErr) && !string.IsNullOrWhiteSpace(rejErr),
                    "Public IP 8.8.8.8 must be explicitly rejected with error");

                string srcPath = null;
                using (SessionRecorderSink rec = new SessionRecorderSink(tmp, oc, 10, delegate(string p) { srcPath = p; }, null))
                {
                    for (int i = 0; i < 3; i++)
                    {
                        UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
                        {
                            SessionId = "orig-sess-xyz",
                            FrameSeq = (ulong)(i + 1),
                            TimestampUtc = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc).AddMilliseconds(i * 500).ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture),
                            MonotonicMs = 1000.0 + i * 500.0
                        };
                        f.SourceStatus.OcrOk = true;
                        f.SourceStatus.OcrLatencyMs = 21.5;
                        f.SourceStatus.OcrConfidence = 0.97;
                        f.SourceStatus.ClockOffsetMs = 12.0;
                        f.SourceStatus.ClockSyncSource = "backend";
                        f.SourceStatus.OcrPosCtcConf = 0.93;
                        f.Identity.PlayerName = "VeryPrivateRsiHandle";
                        f.Identity.ClientId = "999888777";
                        f.Identity.ShardId = "pub_eu_shard_42";
                        f.Game.ShardName = "EU1B_PRIVATE";
                        f.Location.WorldFrame = "PLANET_FIXED";
                        f.Location.WorldPosM = new Vec3(i * 50.0, 0.0, 0.0);
                        f.Movement.OcrSpeedMps = 999.0; // stale pre-export value
                        rec.OnFrame(f);
                    }
                }

                AssertTrue(!string.IsNullOrEmpty(srcPath) && File.Exists(srcPath), "Recorded replay exists");
                AssertTrue(Path.GetFileName(srcPath).IndexOf("VeryPrivateRsiHandle", StringComparison.OrdinalIgnoreCase) < 0,
                    "Smart filename must never leak raw RSI handle");

                IList<UnifiedTelemetryFrame> diskFrames = BinaryDeltaReplayReader.ReadAll(srcPath);
                AssertEqual(3, diskFrames.Count, "3 frames written to .apreplay");
                AssertEqual(oc.LocalPlayerAlias, diskFrames[0].Identity.PlayerName, "Disk PlayerName matches generated LocalPlayerAlias");
                AssertTrue(diskFrames[0].Identity.ClientId == null && diskFrames[0].Identity.ShardId == null, "Disk ClientId/ShardId are null");
                AssertTrue(diskFrames[0].Game == null || diskFrames[0].Game.ShardName == null, "Disk Game.ShardName is null");

                string[] jsonls = Directory.GetFiles(tmp, "*.jsonl");
                AssertTrue(jsonls.Length == 1, "JSONL file written");
                string jsonlRaw = File.ReadAllText(jsonls[0], Utf8);
                AssertTrue(jsonlRaw.IndexOf("VeryPrivateRsiHandle", StringComparison.Ordinal) < 0, "JSONL must not leak RSI handle");
                AssertTrue(jsonlRaw.IndexOf("999888777", StringComparison.Ordinal) < 0, "JSONL must not leak client_id");
                AssertTrue(jsonlRaw.IndexOf("pub_eu_shard_42", StringComparison.Ordinal) < 0, "JSONL must not leak shard_id");
                AssertTrue(jsonlRaw.IndexOf("EU1B_PRIVATE", StringComparison.Ordinal) < 0, "JSONL must not leak shard_name");

                // Export with omitted outputPath -> neutral filename + pure-OCR velocity re-derivation
                ShareExportResult exp = OcrShareExporter.Export(srcPath, null, "ShareWing");
                AssertTrue(exp.Success, "Neutral OcrShareExporter.Export failed: " + exp.Error);
                AssertTrue(Path.GetFileName(exp.OutputPath).StartsWith("apsil_share_ShareWing_", StringComparison.Ordinal),
                    "Neutral share output filename mismatch: " + Path.GetFileName(exp.OutputPath));

                IList<UnifiedTelemetryFrame> shared = BinaryDeltaReplayReader.ReadAll(exp.OutputPath);
                AssertEqual(3, shared.Count, "3 shared frames");
                AssertTrue(!shared[0].Movement.OcrSpeedMps.HasValue, "Frame 0 has no pure-OCR velocity");
                AssertTrue(shared[1].Movement.OcrSpeedMps.HasValue && Math.Abs(shared[1].Movement.OcrSpeedMps.Value - 100.0) < 0.5,
                    "Frame 1 velocity re-derived strictly from OCR WorldPosM (50m / 0.5s = 100 m/s)");
                AssertEqual(0.0, shared[0].MonotonicMs, "MonotonicMs rebased to 0.0");
                AssertEqual(0.0, shared[0].SourceStatus.OcrLatencyMs, "OcrLatencyMs zeroed");
                AssertEqual(0.0, shared[0].SourceStatus.OcrConfidence, "OcrConfidence zeroed");
                AssertEqual((double?)0.95, shared[0].SourceStatus.OcrPosCtcConf, "CTC conf 0.93 quantized to 0.95");
                AssertEqual("2026-12-27T12:00:00.012Z", shared[0].TimestampUtc, "Timestamp folded with +12ms offset to 1ms precision");
                AssertEqual((double?)0.0, shared[0].SourceStatus.ClockOffsetMs, "ClockOffsetMs folded to 0.0");
                AssertEqual("synced", shared[0].SourceStatus.ClockSyncSource, "ClockSyncSource normalized to synced");

                // DebugView preview masking
                Assembly appAsm = LoadAppAssembly();
                Type dbgType = appAsm.GetType("Apsil.Agent.App.Views.DebugView", true);
                MethodInfo maskFn = dbgType.GetMethod("MaskSensitiveOcrPreviewLine", BindingFlags.Public | BindingFlags.Static);
                string masked = (string)maskFn.Invoke(null, new object[] { "Client: SecretRsiPilot Id: 204100509301" });
                AssertTrue(masked.IndexOf("SecretRsiPilot", StringComparison.Ordinal) < 0 &&
                           masked.IndexOf("204100509301", StringComparison.Ordinal) < 0 &&
                           masked.Contains("[MASKED]", StringComparison.Ordinal),
                    "DebugView must mask Client: and Id: values, got: " + masked);
            }
            finally { TryDelete(tmp); }
        }

        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("Assertion failed: " + msg);
        }

        private static void AssertEqual<T>(T expected, T actual, string msg)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException(msg + ": expected=" + expected + " actual=" + actual);
        }

        private static void TryDelete(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }
}

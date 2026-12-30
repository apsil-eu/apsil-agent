using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Apsil.Agent.Common;

namespace Apsil.Agent.Tests
{
    public static class V0722Lot2BHardeningTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V0722.VideoHeader.StreamingMoovOver8MiB", TestStreamingMoovOver8MiB);
            ctx.Run("V0722.VideoHeader.FragmentedMp4MehdAndSidx", TestFragmentedMp4MehdAndSidx);
            ctx.Run("V0722.VideoHeader.MkvInfoPast128KiBAndSeekHead", TestMkvInfoPast128KiBAndSeekHead);
            ctx.Run("V0722.ObsBridge.SourceFormatApreplayHardlinkAndWidenedWindow", TestObsBridgeApreplayHardlinkAndWindow);
            ctx.Run("V0722.JsonUtil.MaxDepth64RejectsDepth100", TestJsonMaxDepth);
            ctx.Run("V0722.UserCfg.LauncherLogTailReadOver8MiB", TestLauncherLogTailRead);
            ctx.Run("V0722.DiagnosticLogger.RotationAndRedaction", TestDiagnosticLoggerRotationAndRedaction);
        }

        private static void WriteBE32(byte[] buf, int off, uint val)
        {
            buf[off] = (byte)((val >> 24) & 0xFF);
            buf[off + 1] = (byte)((val >> 16) & 0xFF);
            buf[off + 2] = (byte)((val >> 8) & 0xFF);
            buf[off + 3] = (byte)(val & 0xFF);
        }

        private static void WriteBE16(byte[] buf, int off, ushort val)
        {
            buf[off] = (byte)((val >> 8) & 0xFF);
            buf[off + 1] = (byte)(val & 0xFF);
        }

        private static void WriteAscii(byte[] buf, int off, string tag)
        {
            for (int i = 0; i < 4; i++) buf[off + i] = (byte)tag[i];
        }

        private static byte[] MakeBox(string type, byte[] payload)
        {
            int total = 8 + (payload != null ? payload.Length : 0);
            byte[] b = new byte[total];
            WriteBE32(b, 0, (uint)total);
            WriteAscii(b, 4, type);
            if (payload != null && payload.Length > 0) Buffer.BlockCopy(payload, 0, b, 8, payload.Length);
            return b;
        }

        private static byte[] Concat(params byte[][] parts)
        {
            int total = 0;
            for (int i = 0; i < parts.Length; i++) total += parts[i].Length;
            byte[] outBuf = new byte[total];
            int off = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                Buffer.BlockCopy(parts[i], 0, outBuf, off, parts[i].Length);
                off += parts[i].Length;
            }
            return outBuf;
        }

        private static byte[] MakeMvhdV0(uint timescale, uint duration)
        {
            byte[] p = new byte[108];
            p[0] = 0; // version 0
            WriteBE32(p, 12, timescale);
            WriteBE32(p, 16, duration);
            return MakeBox("mvhd", p);
        }

        private static void TestStreamingMoovOver8MiB()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0722_moov_" + Guid.NewGuid().ToString("N") + ".mp4");
            try
            {
                byte[] ftyp = MakeBox("ftyp", Encoding.ASCII.GetBytes("isom\0\0\0\0isom"));
                int padSize = (8 * 1024 * 1024) + (512 * 1024); // 8.5 MiB inside moov
                byte[] freeHdr = new byte[8];
                WriteBE32(freeHdr, 0, (uint)(8 + padSize));
                WriteAscii(freeHdr, 4, "free");
                byte[] mvhd = MakeMvhdV0(1000u, 187500u);
                byte[] moovHdr = new byte[8];
                WriteBE32(moovHdr, 0, (uint)(8 + 8 + padSize + mvhd.Length));
                WriteAscii(moovHdr, 4, "moov");

                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                {
                    fs.Write(ftyp, 0, ftyp.Length);
                    fs.Write(moovHdr, 0, moovHdr.Length);
                    fs.Write(freeHdr, 0, freeHdr.Length);
                    fs.Seek(padSize, SeekOrigin.Current);
                    fs.Write(mvhd, 0, mvhd.Length);
                }

                VideoContainerMeta meta = VideoContainerHeaderReader.TryRead(tmp);
                Assert(meta != null && meta.DurationSec.HasValue, "Streaming moov > 8 MiB must succeed");
                Assert(Math.Abs(meta.DurationSec.Value - 187.5) < 0.01, "Expected 187.5s, got " + meta.DurationSec.Value);
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        private static void TestFragmentedMp4MehdAndSidx()
        {
            string tmpMehd = Path.Combine(Path.GetTempPath(), "apsil_v0722_mehd_" + Guid.NewGuid().ToString("N") + ".mp4");
            string tmpSidx = Path.Combine(Path.GetTempPath(), "apsil_v0722_sidx_" + Guid.NewGuid().ToString("N") + ".mp4");
            try
            {
                byte[] ftyp = MakeBox("ftyp", Encoding.ASCII.GetBytes("iso5\0\0\0\0iso5"));
                byte[] mvhdZero = MakeMvhdV0(1000u, 0u);
                byte[] mehdPayload = new byte[8];
                mehdPayload[0] = 0; // v0
                WriteBE32(mehdPayload, 4, 245000u); // 245.0s
                byte[] mvex = MakeBox("mvex", MakeBox("mehd", mehdPayload));
                File.WriteAllBytes(tmpMehd, Concat(ftyp, MakeBox("moov", Concat(mvhdZero, mvex))));

                VideoContainerMeta mehdMeta = VideoContainerHeaderReader.TryRead(tmpMehd);
                Assert(mehdMeta != null && mehdMeta.DurationSec.HasValue, "mehd duration must be detected when mvhd.duration == 0");
                Assert(Math.Abs(mehdMeta.DurationSec.Value - 245.0) < 0.01, "Expected 245.0s from mehd, got " + mehdMeta.DurationSec.Value);

                // sidx fallback (mvhd.duration == 0 and no mehd)
                byte[] sidxPayload = new byte[24 + 24]; // header (24) + 2 entries (24)
                sidxPayload[0] = 0; // v0
                WriteBE32(sidxPayload, 8, 90000u); // timescale
                WriteBE16(sidxPayload, 22, 2); // refCount = 2
                WriteBE32(sidxPayload, 24 + 4, 90000u * 60u); // 60s
                WriteBE32(sidxPayload, 24 + 12 + 4, 90000u * 35u); // 35s
                byte[] sidx = MakeBox("sidx", sidxPayload);
                File.WriteAllBytes(tmpSidx, Concat(ftyp, MakeBox("moov", mvhdZero), sidx));

                VideoContainerMeta sidxMeta = VideoContainerHeaderReader.TryRead(tmpSidx);
                Assert(sidxMeta != null && sidxMeta.DurationSec.HasValue, "sidx duration must be detected when mvhd/mehd absent");
                Assert(Math.Abs(sidxMeta.DurationSec.Value - 95.0) < 0.01, "Expected 95.0s from sidx, got " + sidxMeta.DurationSec.Value);
            }
            finally
            {
                try { File.Delete(tmpMehd); } catch { }
                try { File.Delete(tmpSidx); } catch { }
            }
        }

        private static byte[] MakeEbmlSize4(ulong size)
        {
            return new byte[]
            {
                (byte)(0x10 | ((size >> 24) & 0x0F)),
                (byte)((size >> 16) & 0xFF),
                (byte)((size >> 8) & 0xFF),
                (byte)(size & 0xFF)
            };
        }

        private static byte[] MakeEbmlEl(byte[] id, byte[] payload)
        {
            return Concat(id, MakeEbmlSize4((ulong)payload.Length), payload);
        }

        private static byte[] MakeMkvInfoPayload(double durationMs, DateTime dateUtc)
        {
            byte[] tcScaleVal = new byte[] { 0x0F, 0x42, 0x40 }; // 1,000,000 ns
            byte[] durVal = BitConverter.GetBytes(durationMs);
            if (BitConverter.IsLittleEndian) Array.Reverse(durVal);
            DateTime mkvEpoch = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            long ns = (long)((dateUtc - mkvEpoch).TotalMilliseconds * 1000000.0);
            byte[] dateVal = BitConverter.GetBytes(ns);
            if (BitConverter.IsLittleEndian) Array.Reverse(dateVal);

            return Concat(
                MakeEbmlEl(new byte[] { 0x2A, 0xD7, 0xB1 }, tcScaleVal),
                MakeEbmlEl(new byte[] { 0x44, 0x89 }, durVal),
                MakeEbmlEl(new byte[] { 0x44, 0x61 }, dateVal));
        }

        private static void TestMkvInfoPast128KiBAndSeekHead()
        {
            string tmpVoid = Path.Combine(Path.GetTempPath(), "apsil_v0722_mkv_void_" + Guid.NewGuid().ToString("N") + ".mkv");
            string tmpSeek = Path.Combine(Path.GetTempPath(), "apsil_v0722_mkv_seek_" + Guid.NewGuid().ToString("N") + ".mkv");
            try
            {
                byte[] ebmlHdr = MakeEbmlEl(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }, new byte[] { 0x42, 0x86, 0x81, 0x01 });
                DateTime targetUtc = new DateTime(2026, 12, 28, 12, 30, 0, DateTimeKind.Utc);
                byte[] infoEl = MakeEbmlEl(new byte[] { 0x15, 0x49, 0xA9, 0x66 }, MakeMkvInfoPayload(142500.0, targetUtc));

                // 1. Info placed after 200 KiB Void (> 128 KiB old buffer)
                byte[] voidEl = MakeEbmlEl(new byte[] { 0xEC }, new byte[200 * 1024]);
                byte[] seg1 = MakeEbmlEl(new byte[] { 0x18, 0x53, 0x80, 0x67 }, Concat(voidEl, infoEl));
                File.WriteAllBytes(tmpVoid, Concat(ebmlHdr, seg1));

                VideoContainerMeta meta1 = VideoContainerHeaderReader.TryRead(tmpVoid);
                Assert(meta1 != null && meta1.DurationSec.HasValue, "MKV Info past 128 KiB must be parsed");
                Assert(Math.Abs(meta1.DurationSec.Value - 142.5) < 0.01, "Expected 142.5s, got " + meta1.DurationSec.Value);
                Assert(meta1.CreationTimeUtc.HasValue && Math.Abs((meta1.CreationTimeUtc.Value - targetUtc).TotalSeconds) < 1.0, "MKV DateUTC mismatch");

                // 2. SeekHead pointing to Info placed AFTER Cluster
                byte[] clusterEl = MakeEbmlEl(new byte[] { 0x1F, 0x43, 0xB6, 0x75 }, new byte[64]);
                // SeekHead total size is constant because we encode SeekPosition with fixed 4-byte uint.
                byte[] dummySeekEntry = MakeEbmlEl(
                    new byte[] { 0x4D, 0xBB },
                    Concat(
                        MakeEbmlEl(new byte[] { 0x53, 0xAB }, new byte[] { 0x15, 0x49, 0xA9, 0x66 }),
                        MakeEbmlEl(new byte[] { 0x53, 0xAC }, new byte[4])));
                byte[] dummySeekHead = MakeEbmlEl(new byte[] { 0x11, 0x4D, 0x9B, 0x74 }, dummySeekEntry);
                uint infoRelPos = (uint)(dummySeekHead.Length + clusterEl.Length);
                byte[] posBytes = new byte[4];
                WriteBE32(posBytes, 0, infoRelPos);
                byte[] seekEntry = MakeEbmlEl(
                    new byte[] { 0x4D, 0xBB },
                    Concat(
                        MakeEbmlEl(new byte[] { 0x53, 0xAB }, new byte[] { 0x15, 0x49, 0xA9, 0x66 }),
                        MakeEbmlEl(new byte[] { 0x53, 0xAC }, posBytes)));
                byte[] seekHead = MakeEbmlEl(new byte[] { 0x11, 0x4D, 0x9B, 0x74 }, seekEntry);
                byte[] seg2 = MakeEbmlEl(new byte[] { 0x18, 0x53, 0x80, 0x67 }, Concat(seekHead, clusterEl, infoEl));
                File.WriteAllBytes(tmpSeek, Concat(ebmlHdr, seg2));

                VideoContainerMeta meta2 = VideoContainerHeaderReader.TryRead(tmpSeek);
                Assert(meta2 != null && meta2.DurationSec.HasValue, "MKV Info via SeekHead after Cluster must be parsed");
                Assert(Math.Abs(meta2.DurationSec.Value - 142.5) < 0.01, "Expected 142.5s via SeekHead, got " + meta2.DurationSec.Value);
            }
            finally
            {
                try { File.Delete(tmpVoid); } catch { }
                try { File.Delete(tmpSeek); } catch { }
            }
        }

        private static void TestObsBridgeApreplayHardlinkAndWindow()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0722_obs_" + Guid.NewGuid().ToString("N"));
            string capDir = Path.Combine(tmp, "captures");
            string obsDir = Path.Combine(tmp, "obs");
            string sessionsDir = Path.Combine(tmp, "sessions");
            Directory.CreateDirectory(capDir);
            Directory.CreateDirectory(obsDir);
            try
            {
                DateTime obsLocal = new DateTime(2026, 12, 28, 18, 0, 0, DateTimeKind.Local);
                DateTime fnUtc = obsLocal.ToUniversalTime();
                // Simulate 10s remux/flush delay between filename stamp and (mtime - duration)
                DateTime realStartUtc = fnUtc.AddSeconds(10.0);
                double videoDurSec = 120.0;
                DateTime sessionStartUtc = realStartUtc.AddSeconds(5.0);
                DateTime sessionEndUtc = sessionStartUtc.AddSeconds(60.0);

                byte[] ftyp = MakeBox("ftyp", Encoding.ASCII.GetBytes("isom\0\0\0\0isom"));
                byte[] mp4 = Concat(ftyp, MakeBox("moov", MakeMvhdV0(1000u, (uint)(videoDurSec * 1000.0))));
                string vidPath = Path.Combine(obsDir, "2026-12-28 18-00-00.mp4");
                File.WriteAllBytes(vidPath, mp4);
                File.SetLastWriteTimeUtc(vidPath, realStartUtc.AddSeconds(videoDurSec));

                string replayPath = Path.Combine(capDir, "Race_Test.apreplay");
                File.WriteAllBytes(replayPath, Encoding.ASCII.GetBytes("APREPLAYTEST"));

                FlightLogEntry entry = new FlightLogEntry
                {
                    SessionId = "s_v0722",
                    FilePath = replayPath,
                    FileName = "Race_Test.apreplay",
                    RecordedUtc = sessionStartUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    EndUtc = sessionEndUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    DurationSec = 60.0
                };

                List<ObsVideoMatch> matches = ObsSessionBridge.FindMatchingVideos(entry, obsDir);
                Assert(matches.Count == 1, "Expected 1 match with widened +10s window");
                Assert(Math.Abs(matches[0].EstimatedOffsetMs - 5000) <= 500, "Expected ~+5000ms using widened mtime-duration window, got " + matches[0].EstimatedOffsetMs);

                SessionFolderBuildResult built = ObsSessionBridge.CreateSessionFolder(entry, obsDir, sessionsDir, "Delta-2B");
                Assert(built.Success, "CreateSessionFolder failed: " + built.Error);
                string manifestJson = File.ReadAllText(built.ManifestPath);
                Assert(manifestJson.Contains("\"sourceFormat\":\"apreplay\""), "Manifest must emit sourceFormat=apreplay: " + manifestJson);
                if (ObsSessionBridge.CanHardLinkBetween(vidPath, sessionsDir))
                {
                    Assert(built.HardLinkedVideoCount == 1 && built.CopiedVideoBytes == 0, "Expected instant NTFS hardlink with 0 copied bytes");
                }
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestJsonMaxDepth()
        {
            StringBuilder deep100 = new StringBuilder();
            for (int i = 0; i < 100; i++) deep100.Append("{\"a\":");
            deep100.Append('1');
            for (int i = 0; i < 100; i++) deep100.Append('}');

            bool threw = false;
            try { JsonUtil.ParseObject(deep100.ToString()); }
            catch (FormatException) { threw = true; }
            Assert(threw, "JSON depth 100 must throw FormatException");

            StringBuilder deep32 = new StringBuilder();
            for (int i = 0; i < 32; i++) deep32.Append("{\"a\":");
            deep32.Append('1');
            for (int i = 0; i < 32; i++) deep32.Append('}');
            IDictionary<string, object> ok = JsonUtil.ParseObject(deep32.ToString());
            Assert(ok != null && ok.ContainsKey("a"), "JSON depth 32 must parse cleanly");
        }

        private static void TestLauncherLogTailRead()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0722_log_" + Guid.NewGuid().ToString("N"));
            string fakeLive = Path.Combine(tmp, "StarCitizen", "LIVE");
            string logPath = Path.Combine(tmp, "log.log");
            Directory.CreateDirectory(fakeLive);
            try
            {
                byte[] filler = new byte[9 * 1024 * 1024];
                for (int i = 0; i < filler.Length; i++) filler[i] = (byte)(i % 100 == 99 ? '\n' : 'x');
                string tail = "\n[INFO] Launch path: " + fakeLive + "\n";
                using (FileStream fs = new FileStream(logPath, FileMode.Create, FileAccess.Write))
                {
                    fs.Write(filler, 0, filler.Length);
                    byte[] tb = Encoding.UTF8.GetBytes(tail);
                    fs.Write(tb, 0, tb.Length);
                }

                List<string> hits = new List<string>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                StarCitizenUserCfgHelper.ReadLauncherLogChannels(logPath, hits, seen);
                Assert(hits.Count == 1 && string.Equals(hits[0], fakeLive, StringComparison.OrdinalIgnoreCase),
                    "Tail-read > 8 MiB must recover LIVE directory at EOF");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestDiagnosticLoggerRotationAndRedaction()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0722_diag_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            string prevDir = DiagnosticLogger.GetLogDirectory();
            DiagnosticLogger.ConfigureDirectory(tmp);
            try
            {
                string secretPass = "SuperSecretGrpcPass_9876";
                string secretTok = "SecretRefreshToken_XYZ";
                string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

                DiagnosticLogger.Info("Test", "Pass=" + secretPass + " Bearer abc123tok Path=" + userProf + "\\foo", secretPass);
                string logPath = DiagnosticLogger.GetLogFilePath();
                string content = File.ReadAllText(logPath, Encoding.UTF8);
                Assert(!content.Contains(secretPass), "agent.log must redact passphrase");
                Assert(!content.Contains("abc123tok"), "agent.log must redact Bearer token");
                if (!string.IsNullOrEmpty(userProf) && userProf.Length >= 4)
                {
                    Assert(!content.Contains(userProf), "agent.log must mask UserProfile path");
                }

                // Write enough lines to trigger 1 MiB rotation
                string pad = new string('A', 20000);
                for (int i = 0; i < 60; i++)
                {
                    DiagnosticLogger.Info("Rot", "line=" + i + " " + pad);
                }
                string backupPath = Path.Combine(tmp, DiagnosticLogger.BackupLogFileName);
                Assert(File.Exists(backupPath), "Expected rotated agent.log.1 after >1 MiB");

                ClientConfig cfg = new ClientConfig();
                cfg.Grpc.Passphrase = secretPass;
                cfg.Account.RefreshToken = secretTok;
                cfg.Output.LocalPlayerAlias = "HiddenCallsign-7Z";
                string bundle = DiagnosticLogger.BuildDiagnosticBundleText(cfg, new PipelineSnapshot { IsRunning = false }, "profile=public-local");
                Assert(!bundle.Contains(secretPass) && !bundle.Contains(secretTok) && !bundle.Contains("HiddenCallsign-7Z"),
                    "Diagnostic bundle must redact secrets and callsign");
                if (!string.IsNullOrEmpty(userProf) && userProf.Length >= 4)
                {
                    Assert(!bundle.Contains(userProf), "Diagnostic bundle must mask UserProfile path");
                }
            }
            finally
            {
                DiagnosticLogger.ConfigureDirectory(null);
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException(msg);
        }
    }
}

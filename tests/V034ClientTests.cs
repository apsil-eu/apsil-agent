using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;

namespace Apsil.Agent.Tests
{
    public static class V034ClientTests
    {
        public static void RunAll(TestRunnerContext ctx)
        {
            ctx.Run("Output.DirectToJsonLineMatchesToJsonObject", TestDirectToJsonLineParity);
            ctx.Run("ClockSync.SntpPacketRoundTripAndLocalUdpQuery", TestSntpRoundTripAndLocalUdp);
            ctx.Run("Config.V034OptionsHotkeysAndSntpPersistence", TestConfigV034Persistence);
            ctx.Run("Sinks.SmartFileNamingAndRenameOnClose", TestSmartFileNamingAndRename);
            ctx.Run("Sinks.InstantReplayRingBufferSaveOnDemand", TestInstantReplayRingBuffer);
            ctx.Run("Sinks.AutoSplitOnMainMenuArmedOnlyAfterGameplay", TestAutoSplitMenuBehavior);
            ctx.Run("Pipeline.BookmarkInjectionAndOverlayQualityMetrics", TestBookmarkAndQualityMetrics);
            ctx.Run("Capture.GdiPooledCaptureMultiResolutionReuse", TestGdiPooledCaptureReuse);
            ctx.Run("PuNorm.NoSplitInQtOrJumpPointAndOcrGuards", TestPuNormalizationAndOcrGuards);
        }

        private static void TestDirectToJsonLineParity()
        {
            CultureInfo prev = Thread.CurrentThread.CurrentCulture;
            try
            {
                string[] cultures = new string[] { "fr-FR", "en-US" };
                for (int c = 0; c < cultures.Length; c++)
                {
                    Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(cultures[c]);

                    UnifiedTelemetryFrame full = new UnifiedTelemetryFrame();
                    full.SessionId = "s-v034";
                    full.FrameSeq = 42UL;
                    full.TimestampUtc = "2026-12-22T02:00:00.1234567Z";
                    full.MonotonicMs = 1234.5;
                    full.GrpcGameTimeUnixMs = 1797900000000L;
                    full.UniverseTimeUnixMs = 32245700000000L;
                    full.SourceStatus.OcrOk = true;
                    full.SourceStatus.OcrLatencyMs = 12.25;
                    full.SourceStatus.OcrConfidence = 0.98;
                    full.SourceStatus.OcrOutlierRejected = true;
                    full.SourceStatus.GrpcConnected = true;
                    full.SourceStatus.GrpcSeq = 99UL;
                    full.SourceStatus.GrpcAgeMs = 15.75;
                    full.SourceStatus.ClockOffsetMs = -42.5;
                    full.SourceStatus.ClockSyncSource = "sntp";
                    full.SourceStatus.IsDuplicatePixelFrame = true;
                    full.SourceStatus.OcrPosCtcConf = 0.942;
                    full.SourceStatus.OcrCamDirCtcConf = 0.815;
                    full.SourceStatus.CamDirGlitchDetected = true;
                    full.Identity.PlayerName = "Ace\"Pilot\\1";
                    full.Identity.ClientId = "cid-1";
                    full.Identity.ShardId = "eu-shard-1";
                    full.Location.CurrentLocation = "Yela";
                    full.Location.Planet = "00C_Stanton2b_Yela";
                    full.Location.PlanetStatus = "Load Complete";
                    full.Location.Hierarchy = new List<string> { "Stanton", "Crusader", "Yela" };
                    full.Location.ArmisticeZone = false;
                    full.Location.WorldFrame = "PLANET_FIXED";
                    full.Location.WorldPosM = new Vec3(10.25, -20.5, 30.75);
                    full.Location.WorldPosRawM = new Vec3(99999.0, -88888.0, 1.0);
                    full.Location.SolarPosM = new Vec3(1e9, -2e9, 3e8);
                    full.Location.ShipZone = "ANVL_Arrow_123";
                    full.Location.ShipLocalPosM = new Vec3(0.5, -1.25, 2.0);
                    full.Location.RadiusM = 313000.0;
                    full.Location.ElevationM = 12.3;
                    full.Location.AltitudeM = 500.4;
                    full.Location.AglM = double.NaN;
                    full.Movement.OcrSpeedMps = 200.5;
                    full.Movement.OcrVelocityMps = new Vec3(100.0, 150.0, -25.0);
                    full.Movement.GrpcSpeedMps = 201.0;
                    full.Movement.VerticalSpeedMps = -5.2;
                    full.Movement.HeadingDeg = 180.25;
                    full.Movement.GCurrent = 4.5;
                    full.Movement.BoostEngaged = true;
                    full.Movement.BoostReserves = 0.65;
                    full.Movement.IfcsCoupled = false;
                    full.Movement.IsLanded = false;
                    full.Movement.Gear = "RETRACTED";
                    full.Movement.Vtol = null;
                    full.Look.CamDir = new Vec3(-12.5, 45.0, 120.25);
                    full.Look.FovDeg = 75.0;
                    full.Look.CamDirRaw = new Vec3(-18.25, 42.0, 125.5);
                    full.Look.FocalMm = 24.5;
                    full.Actor.Locomotion = "SEATED";
                    full.Actor.CrewRole = "PILOT";
                    full.Actor.SeatName = "PilotSeat";
                    full.Actor.OperatorMode = "COMBAT";
                    full.Actor.Health = 100.0;
                    full.Actor.HeartRate = 84.0;
                    full.Actor.ExternalTempC = -55.0;
                    full.Actor.Breathable = true;
                    full.Vehicle.Name = "Anvil Arrow";
                    full.Vehicle.ClassName = "ANVL_Arrow";
                    full.Vehicle.Type = "SPACESHIP";
                    full.Vehicle.MasterMode = "SCM";
                    full.Vehicle.Health = 0.85;
                    full.Vehicle.ShieldLevel = 0.72;
                    full.Vehicle.ShieldFaces = new List<double> { 0.72, double.PositiveInfinity };
                    full.Vehicle.Gunfire = 0.0;
                    full.Vehicle.QtState = "OFF";
                    full.Vehicle.QtDestination = null;
                    full.Combat.DecoyCount = 48;
                    full.Combat.NoiseCount = 5;
                    full.Combat.AnnHit = "NOM";
                    full.Combat.MasterModeSpooled = true;
                    full.Combat.WeaponsTotal = 4;
                    full.Combat.WeaponsPowered = 4;
                    full.Combat.WeaponsReady = 3;
                    full.Combat.WeaponPreset = "MAIN";
                    full.Events = new List<string> { "USER_BOOKMARK", "GAME_EVENT_TYPE_ACTOR_ENTER_SEAT" };
                    full.CombatEvents = new List<string> { "DECOY_LAUNCHED:2", "HIT_SHIELD" };

                    string expected = JsonUtil.Serialize(full.ToJsonObject(), 2048);
                    string actual = full.ToJsonLine();
                    AssertEqual(expected, actual, "Full frame ToJsonLine parity (" + cultures[c] + ")");

                    UnifiedTelemetryFrame sparse = new UnifiedTelemetryFrame();
                    sparse.SourceStatus = null;
                    sparse.Identity = null;
                    sparse.Location = null;
                    sparse.Movement = null;
                    sparse.Look = null;
                    sparse.Actor = null;
                    sparse.Vehicle = null;
                    sparse.Combat = null;
                    sparse.Events = null;
                    sparse.CombatEvents = null;
                    AssertEqual(JsonUtil.Serialize(sparse.ToJsonObject(), 2048), sparse.ToJsonLine(), "Sparse null-section parity (" + cultures[c] + ")");
                }
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prev;
            }
        }

        private static void TestSntpRoundTripAndLocalUdp()
        {
            DateTime t1 = new DateTime(2026, 12, 22, 2, 0, 0, DateTimeKind.Utc);
            byte[] req = SntpClockSyncClient.BuildRequestPacket(t1);
            AssertEqual(48, req.Length, "SNTP request size 48 bytes");
            AssertEqual((byte)0x23, req[0], "SNTP request header VN=4 Mode=3");

            // Synthetic server response shifted by +500ms
            byte[] resp = new byte[48];
            resp[0] = 0x24; // VN=4 Mode=4 (Server)
            resp[1] = 2;    // Stratum 2
            SntpClockSyncClient.WriteNtpTimestamp(resp, 32, t1.AddMilliseconds(510));
            SntpClockSyncClient.WriteNtpTimestamp(resp, 40, t1.AddMilliseconds(512));
            ClockSyncResult parsed;
            AssertTrue(SntpClockSyncClient.TryParseResponsePacket(resp, t1, t1.AddMilliseconds(22), out parsed), "Valid SNTP response parsed");
            AssertEqual("sntp", parsed.Source, "SNTP source tag");
            AssertTrue(Math.Abs(parsed.OffsetMs - 500.0) < 0.5, "SNTP offset ~500ms, got " + parsed.OffsetMs);

            // Live local loopback UDP mock SNTP server
            using (UdpClient mockServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                int port = ((IPEndPoint)mockServer.Client.LocalEndPoint).Port;
                volatile_bool stop = new volatile_bool();
                Thread serverThread = new Thread(delegate()
                {
                    mockServer.Client.ReceiveTimeout = 200;
                    while (!stop.Value)
                    {
                        try
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] pkt = mockServer.Receive(ref remote);
                            if (pkt != null && pkt.Length >= 48)
                            {
                                DateTime srvNow = DateTime.UtcNow.AddMilliseconds(250);
                                byte[] reply = new byte[48];
                                reply[0] = 0x24;
                                reply[1] = 2;
                                // Echo Originate Timestamp (RFC 4330)
                                Buffer.BlockCopy(pkt, 40, reply, 24, 8);
                                SntpClockSyncClient.WriteNtpTimestamp(reply, 32, srvNow);
                                SntpClockSyncClient.WriteNtpTimestamp(reply, 40, srvNow);
                                mockServer.Send(reply, reply.Length, remote);
                            }
                        }
                        catch (SocketException) { }
                        catch (ObjectDisposedException) { break; }
                    }
                });
                serverThread.IsBackground = true;
                serverThread.Start();
                try
                {
                    ClockSyncResult live = SntpClockSyncClient.Query("127.0.0.1", port, 500, 2);
                    AssertTrue(live != null, "Local UDP SNTP query succeeded");
                    AssertEqual("sntp", live.Source, "Live SNTP source");
                    AssertTrue(Math.Abs(live.OffsetMs - 250.0) < 50.0, "Local SNTP offset ~250ms, got " + live.OffsetMs);
                }
                finally
                {
                    stop.Value = true;
                    try { mockServer.Close(); } catch { }
                    try { serverThread.Join(1000); } catch { }
                }
            }

            // Invalid response rejected
            byte[] bad = new byte[48];
            bad[0] = 0x23; // client mode, not server
            ClockSyncResult ignored;
            AssertTrue(!SntpClockSyncClient.TryParseResponsePacket(bad, t1, t1.AddMilliseconds(5), out ignored), "Non-server SNTP packet rejected");
        }

        private sealed class volatile_bool
        {
            public volatile bool Value;
        }

        private static void TestConfigV034Persistence()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sc_v034_cfg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                HotkeyBinding hb;
                AssertTrue(HotkeySpec.TryParse("control+shift+f12", out hb), "Parse control+shift+f12");
                AssertEqual("Ctrl+Shift+F12", hb.DisplayText, "Canonical hotkey format");
                AssertTrue(HotkeySpec.TryParse("None", out hb) && hb.IsEmpty, "Parse None hotkey");

                ClientConfig cfg = new ClientConfig();
                AssertEqual("time.cloudflare.com", cfg.ClockSync.SntpHost, "Default SNTP host");
                AssertTrue(!cfg.ClockSync.EnableSntp, "Default SNTP disabled (opt-in)");
                AssertTrue(cfg.Output.SmartFileNaming, "Default SmartFileNaming true");
                AssertTrue(cfg.Output.AutoSplitOnMainMenu, "Default AutoSplitOnMainMenu true");

                cfg.Output.InstantReplayMode = true;
                cfg.Output.InstantReplaySeconds = 9999; // clamps to 600
                cfg.Output.AutoSplitOnMainMenu = false;
                cfg.ClockSync.SntpHost = "pool.ntp.org";
                cfg.ClockSync.SntpPort = 0; // clamps to 1
                cfg.ClockSync.SntpTimeoutMs = 99999; // clamps to 5000
                cfg.Hotkeys.StartStop = "alt+shift+r";
                cfg.Hotkeys.SaveInstantReplay = "None";
                cfg.Hotkeys.Bookmark = "ctrl+f8";
                cfg.Overlay.MinimizeToTray = true;
                cfg.Overlay.ShowOcrQualityAlert = false;

                string path = Path.Combine(tmp, "client.local.json");
                ConfigStore.Save(path, cfg);
                ClientConfig reloaded = ConfigStore.LoadOrDefault(path);

                AssertTrue(reloaded.Output.InstantReplayMode, "InstantReplayMode persisted");
                AssertEqual(600, reloaded.Output.InstantReplaySeconds, "InstantReplaySeconds clamped <= 600");
                AssertTrue(!reloaded.Output.AutoSplitOnMainMenu, "AutoSplitOnMainMenu false persisted");
                AssertEqual("pool.ntp.org", reloaded.ClockSync.SntpHost, "SntpHost persisted");
                AssertEqual(1, reloaded.ClockSync.SntpPort, "SntpPort clamped >= 1");
                AssertEqual(5000, reloaded.ClockSync.SntpTimeoutMs, "SntpTimeoutMs clamped <= 5000");
                AssertEqual("Alt+Shift+R", reloaded.Hotkeys.StartStop, "StartStop normalized");
                AssertEqual("None", reloaded.Hotkeys.SaveInstantReplay, "SaveInstantReplay None");
                AssertEqual("Ctrl+F8", reloaded.Hotkeys.Bookmark, "Bookmark normalized");
                AssertTrue(reloaded.Overlay.MinimizeToTray, "MinimizeToTray persisted");
                AssertTrue(!reloaded.Overlay.ShowOcrQualityAlert, "ShowOcrQualityAlert persisted");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestSmartFileNamingAndRename()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sc_v034_name_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                OutputConfig oc = new OutputConfig();
                oc.EnableBinaryReplaySink = true;
                oc.EnableJsonlSink = false;
                oc.SmartFileNaming = true;
                oc.LocalPlayerAlias = "Ace Pilot";
                string finalized = null;

                using (SessionRecorderSink rec = new SessionRecorderSink(tmp, oc, 30, delegate(string p) { finalized = p; }, null))
                {
                    rec.OnFrame(MakeFrame(1, 0, "ROOT", null, null));
                    rec.OnFrame(MakeFrame(2, 100, "PLANET_FIXED", "SecretRsiHandle", "ANVL_Arrow"));
                    rec.OnFrame(MakeFrame(3, 200, "PLANET_FIXED", "SecretRsiHandle", "ANVL_Arrow"));
                }

                AssertTrue(!string.IsNullOrEmpty(finalized) && File.Exists(finalized), "Finalized smart file exists");
                string fname = Path.GetFileName(finalized);
                AssertTrue(fname.StartsWith("Ace_Pilot_ANVL_Arrow_", StringComparison.Ordinal) && fname.EndsWith(".apreplay", StringComparison.Ordinal),
                    "Unexpected smart filename: " + fname);
                IList<UnifiedTelemetryFrame> dec = BinaryDeltaReplayReader.ReadAll(finalized);
                AssertEqual(3, dec.Count, "Smart renamed .apreplay readable with 3 frames");
                AssertEqual("Ace Pilot", dec[1].Identity.PlayerName, "Disk PlayerName uses LocalPlayerAlias, never raw RSI handle");
                AssertTrue(dec[1].Identity.ClientId == null && dec[1].Identity.ShardId == null, "Disk ClientId/ShardId stripped");

                // Context/mode naming: AC_FreeFlight
                string acFinal = null;
                using (SessionRecorderSink rec = new SessionRecorderSink(tmp, oc, 30, delegate(string p) { acFinal = p; }, null))
                {
                    UnifiedTelemetryFrame f1 = MakeFrame(1, 100, "PLANET_FIXED", "Ace Pilot", "AEGS_Gladius");
                    f1.Game = new GameSection { GameMode = "EA_FreeFlight" };
                    UnifiedTelemetryFrame f2 = MakeFrame(2, 200, "PLANET_FIXED", "Ace Pilot", "ANVL_Liberator");
                    f2.Game = new GameSection { GameMode = "EA_FreeFlight" };
                    rec.OnFrame(f1);
                    rec.OnFrame(f2);
                }
                AssertTrue(Path.GetFileName(acFinal).StartsWith("Ace_Pilot_AC_FreeFlight_", StringComparison.Ordinal),
                    "Expected AC_FreeFlight filename, got: " + Path.GetFileName(acFinal));

                // Context/mode naming: PU_Stanton
                string puFinal = null;
                using (SessionRecorderSink rec = new SessionRecorderSink(tmp, oc, 30, delegate(string p) { puFinal = p; }, null))
                {
                    UnifiedTelemetryFrame f1 = MakeFrame(1, 100, "PLANET_FIXED", "Ace Pilot", "ANVL_Arrow");
                    f1.Game = new GameSection { GameMode = "SC_Default" };
                    f1.Location.Hierarchy.Add("StantonStar");
                    f1.Location.Hierarchy.Add("Stanton4");
                    rec.OnFrame(f1);
                }
                AssertTrue(Path.GetFileName(puFinal).StartsWith("Ace_Pilot_PU_Stanton_", StringComparison.Ordinal),
                    "Expected PU_Stanton filename, got: " + Path.GetFileName(puFinal));
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestInstantReplayRingBuffer()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sc_v034_ir_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                OutputConfig oc = new OutputConfig();
                oc.EnableBinaryReplaySink = true;
                oc.EnableJsonlSink = false;
                oc.SmartFileNaming = true;
                oc.LocalPlayerAlias = "Maverick";
                oc.InstantReplayMode = true;
                oc.InstantReplaySeconds = 30;

                using (SessionRecorderSink rec = new SessionRecorderSink(tmp, oc, 10, null, null))
                {
                    for (int i = 0; i < 20; i++)
                    {
                        rec.OnFrame(MakeFrame((ulong)(i + 1), i * 100.0, "SOLAR_SYSTEM", "SecretIrHandle", "AEGS_Gladius"));
                    }
                    AssertEqual(0, Directory.GetFiles(tmp).Length, "Zero files written while buffering Instant Replay");
                    AssertEqual(20, rec.BufferedFrameCount, "20 frames buffered in RAM");

                    string saved = rec.SaveInstantReplayNow();
                    AssertTrue(!string.IsNullOrEmpty(saved) && File.Exists(saved), "Instant Replay saved on demand");
                    string fname = Path.GetFileName(saved);
                    AssertTrue(fname.IndexOf("_IR_", StringComparison.Ordinal) >= 0 && fname.StartsWith("Maverick_AEGS_Gladius_", StringComparison.Ordinal),
                        "Unexpected IR filename: " + fname);
                    AssertEqual(20, BinaryDeltaReplayReader.ReadAll(saved).Count, "Saved IR contains all 20 frames");
                }
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestAutoSplitMenuBehavior()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sc_v034_split_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                OutputConfig oc = new OutputConfig();
                oc.EnableBinaryReplaySink = true;
                oc.EnableJsonlSink = false;
                oc.SmartFileNaming = true;
                oc.LocalPlayerAlias = "PilotA";
                oc.AutoSplitOnMainMenu = true;
                List<string> savedFiles = new List<string>();

                using (SessionRecorderSink rec = new SessionRecorderSink(tmp, oc, 30, delegate(string p) { savedFiles.Add(p); }, null))
                {
                    // Start in menu for 5 seconds -> MUST NOT split!
                    for (int i = 0; i < 10; i++)
                    {
                        rec.OnFrame(MakeFrame((ulong)(i + 1), i * 600.0, "ROOT", "PilotA", null));
                    }
                    AssertEqual(0, rec.SplitCount, "No split when starting in main menu");
                    AssertTrue(!rec.ArmedForMenuSplit, "Not armed before gameplay");

                    // Enter gameplay for 12 frames -> arms splitter
                    for (int i = 0; i < 12; i++)
                    {
                        rec.OnFrame(MakeFrame((ulong)(20 + i), 6000.0 + i * 100.0, "PLANET_FIXED", "PilotA", "ANVL_Arrow"));
                    }
                    AssertTrue(rec.ArmedForMenuSplit, "Armed after gameplay frames");

                    // Return to menu for 4 seconds -> triggers 1 split!
                    for (int i = 0; i < 5; i++)
                    {
                        rec.OnFrame(MakeFrame((ulong)(40 + i), 8000.0 + i * 1000.0, "ROOT", "PilotA", null));
                    }
                    AssertEqual(1, rec.SplitCount, "Auto-split triggered once on sustained menu return");
                    AssertEqual(1, savedFiles.Count, "First segment saved");
                    // Additional idle menu frames must not create empty files
                    rec.OnFrame(MakeFrame(99, 20000.0, "ROOT", "PilotA", null));
                    AssertEqual(1, Directory.GetFiles(tmp).Length, "No empty menu file opened after split");

                    // Resume in EA_FreeFlight -> switch to EA_Elimination (10 frames confirms split)
                    for (int i = 0; i < 12; i++)
                    {
                        UnifiedTelemetryFrame ff = MakeFrame((ulong)(100 + i), 21000.0 + i * 100.0, "PLANET_FIXED", "PilotA", "AEGS_Gladius");
                        ff.Game = new GameSection { GameMode = "EA_FreeFlight", MenuOpen = false };
                        rec.OnFrame(ff);
                    }
                    for (int i = 0; i < 10; i++)
                    {
                        UnifiedTelemetryFrame el = MakeFrame((ulong)(120 + i), 23000.0 + i * 100.0, "PLANET_FIXED", "PilotA", "ANVL_Arrow");
                        el.Game = new GameSection { GameMode = "EA_Elimination", MenuOpen = false };
                        rec.OnFrame(el);
                    }
                    AssertEqual(2, rec.SplitCount, "Auto-split triggered on Game.GameMode transition");
                    AssertTrue(Path.GetFileName(savedFiles[1]).StartsWith("PilotA_AC_FreeFlight_", StringComparison.Ordinal),
                        "Expected second saved file AC_FreeFlight, got: " + Path.GetFileName(savedFiles[1]));

                    // Trigger menu split via Game.MenuOpen = true even when WorldFrame != ROOT
                    for (int i = 0; i < 12; i++)
                    {
                        UnifiedTelemetryFrame el = MakeFrame((ulong)(140 + i), 25000.0 + i * 100.0, "PLANET_FIXED", "PilotA", "ANVL_Arrow");
                        el.Game = new GameSection { GameMode = "EA_Elimination", MenuOpen = false };
                        rec.OnFrame(el);
                    }
                    for (int i = 0; i < 5; i++)
                    {
                        UnifiedTelemetryFrame mo = MakeFrame((ulong)(160 + i), 27000.0 + i * 1000.0, "PLANET_FIXED", "PilotA", "ANVL_Arrow");
                        mo.Game = new GameSection { GameMode = "EA_Elimination", MenuOpen = true };
                        rec.OnFrame(mo);
                    }
                    AssertEqual(3, rec.SplitCount, "Auto-split triggered on Game.MenuOpen=true");
                    AssertTrue(Path.GetFileName(savedFiles[2]).StartsWith("PilotA_AC_Elimination_", StringComparison.Ordinal),
                        "Expected third saved file AC_Elimination, got: " + Path.GetFileName(savedFiles[2]));

                    // Trigger auto-split on sustained ShardId change (v0.6.1c)
                    for (int i = 0; i < 12; i++)
                    {
                        UnifiedTelemetryFrame s1 = MakeFrame((ulong)(200 + i), 32000.0 + i * 100.0, "PLANET_COARSE", "PilotA", null);
                        s1.Identity.ShardId = "pub_euw1b_alpha_001";
                        s1.Game = new GameSection { GameMode = "EA_FPSGunGame", MenuOpen = false };
                        rec.OnFrame(s1);
                    }
                    for (int i = 0; i < 10; i++)
                    {
                        UnifiedTelemetryFrame s2 = MakeFrame((ulong)(220 + i), 34000.0 + i * 100.0, "PLANET_COARSE", "PilotA", null);
                        s2.Identity.ShardId = "pub_use1b_alpha_002";
                        s2.Game = new GameSection { GameMode = "EA_FPSGunGame", MenuOpen = false };
                        rec.OnFrame(s2);
                    }
                    AssertEqual(4, rec.SplitCount, "Auto-split triggered on sustained ShardId change");
                }
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestBookmarkAndQualityMetrics()
        {
            DiagnosticMetricsSink metrics = new DiagnosticMetricsSink();
            for (int i = 0; i < 20; i++)
            {
                UnifiedTelemetryFrame f = MakeFrame((ulong)(i + 1), i * 50.0, "SOLAR_SYSTEM", "Ace", "ANVL_Arrow");
                f.SourceStatus.OcrOk = (i < 10); // 50% OCR OK
                f.Look.CamDir = (i < 8) ? new Vec3(0, 0, 10) : null; // 40% CamDir OK
                metrics.OnFrame(f);
            }
            PipelineSnapshot snap = metrics.GetSnapshot(true, "Connected", 20.0, 1UL, "");
            AssertTrue(Math.Abs(snap.OcrQualityPct - 50.0) < 0.5, "OcrQualityPct ~50%, got " + snap.OcrQualityPct);
            AssertTrue(Math.Abs(snap.CamDirOkPct - 40.0) < 0.5, "CamDirOkPct ~40%, got " + snap.CamDirOkPct);
            AssertTrue(snap.OcrQualityWarning.IndexOf("OCR LOW", StringComparison.Ordinal) >= 0, "Warning emitted: " + snap.OcrQualityWarning);

            // Verify TriggerBookmark injects USER_BOOKMARK into emitted frame
            ClientConfig cfg = new ClientConfig();
            cfg.Ocr.WorkerCount = 1;
            cfg.Ocr.TargetHz = 30;
            InMemoryRingSink ring = new InMemoryRingSink(32);
            FakeCapture cap = new FakeCapture();
            FakeOcr ocr = new FakeOcr();
            using (TelemetryFusionEngine eng = new TelemetryFusionEngine(cfg, cap, ocr, null, ring, metrics))
            {
                eng.Start();
                eng.TriggerBookmark();
                Thread.Sleep(250);
                eng.Stop();
            }
            bool sawBookmark = false;
            IList<UnifiedTelemetryFrame> emitted = ring.Snapshot();
            for (int i = 0; i < emitted.Count; i++)
            {
                if (emitted[i].Events != null && emitted[i].Events.Contains("USER_BOOKMARK"))
                {
                    sawBookmark = true;
                    break;
                }
            }
            AssertTrue(sawBookmark, "USER_BOOKMARK injected into telemetry frame");
        }

        private static void TestGdiPooledCaptureReuse()
        {
            using (GdiRegionCaptureSource src = new GdiRegionCaptureSource())
            {
                CaptureRegionConfig r1 = new CaptureRegionConfig(); r1.X = 0; r1.Y = 0; r1.Width = 128; r1.Height = 96;
                CaptureRegionConfig r2 = new CaptureRegionConfig(); r2.X = 0; r2.Y = 0; r2.Width = 200; r2.Height = 120;
                using (CapturedFrame f1 = src.CaptureRegion(r1, 1, 0.0))
                using (CapturedFrame f2 = src.CaptureRegion(r2, 2, 33.3))
                using (CapturedFrame f3 = src.CaptureRegion(r1, 3, 66.6))
                {
                    AssertEqual(128, f1.Image.Width, "f1 width");
                    AssertEqual(96, f1.Image.Height, "f1 height");
                    AssertEqual(PixelFormat.Format32bppArgb, f1.Image.PixelFormat, "f1 format");
                    AssertEqual(200, f2.Image.Width, "f2 width");
                    AssertEqual(120, f2.Image.Height, "f2 height");
                    AssertEqual(128, f3.Image.Width, "f3 width");
                    AssertEqual(96, f3.Image.Height, "f3 height");
                }
            }
        }

        private sealed class FakeCapture : IScreenCaptureSource
        {
            public CapturedFrame CaptureRegion(CaptureRegionConfig region, long captureIndex, double monotonicMs)
            {
                return new CapturedFrame(captureIndex, DateTime.UtcNow, monotonicMs, new Bitmap(64, 64, PixelFormat.Format32bppArgb));
            }
            public void Dispose() { }
        }

        private sealed class FakeOcr : IOcrEngine
        {
            public IOcrEngine CreateWorkerInstance() { return new FakeOcr(); }
            public IList<string> RecognizeLines(Bitmap image)
            {
                return new string[] { "Client: Ace Id: 1", "CamDir: 0 0 10 FOV: 70", "Zone: SolarSystem_1 Pos: 10m 20m 30m" };
            }
            public void Dispose() { }
        }

        private static UnifiedTelemetryFrame MakeFrame(ulong seq, double monoMs, string worldFrame, string player, string shipClass)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame();
            f.FrameSeq = seq;
            f.TimestampUtc = new DateTime(2026, 12, 22, 2, 0, 0, DateTimeKind.Utc).AddMilliseconds(monoMs).ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
            f.MonotonicMs = monoMs;
            f.SourceStatus.OcrOk = true;
            f.Identity.PlayerName = player;
            f.Location.WorldFrame = worldFrame;
            if (!string.Equals(worldFrame, "ROOT", StringComparison.Ordinal))
            {
                f.Location.WorldPosM = new Vec3(monoMs, 0.0, 0.0);
            }
            if (!string.IsNullOrEmpty(shipClass))
            {
                f.Vehicle.ClassName = shipClass;
                f.Vehicle.Name = shipClass;
            }
            return f;
        }

        private static void TestPuNormalizationAndOcrGuards()
        {
            // 1. SessionRecorderSink: no split on ROOT while IN_GAME and no split on PU_Nyx -> PU_Stanton
            string tmp = Path.Combine(Path.GetTempPath(), "sc_v061d_pu_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                OutputConfig oc = new OutputConfig();
                oc.EnableBinaryReplaySink = true;
                oc.EnableJsonlSink = false;
                oc.SmartFileNaming = true;
                oc.LocalPlayerAlias = "PilotA";
                oc.AutoSplitOnMainMenu = true;
                List<string> savedFiles = new List<string>();

                using (SessionRecorderSink rec = new SessionRecorderSink(tmp, oc, 30, delegate(string p) { savedFiles.Add(p); }, null))
                {
                    for (int i = 0; i < 12; i++)
                    {
                        UnifiedTelemetryFrame f = MakeFrame((ulong)(i + 1), i * 100.0, "PLANET_COARSE", "PilotPU", "DRAK_Cutlass");
                        f.Identity.ShardId = "pub_euw1b_13459838_250";
                        f.Game = new GameSection { State = "GAME_STATE_IN_GAME", GameMode = "SC_Default", MenuOpen = false };
                        f.Location.Hierarchy.Add("NyxSolarSystem");
                        rec.OnFrame(f);
                    }
                    AssertTrue(rec.ArmedForMenuSplit, "PU splitter armed after gameplay frames");

                    // ROOT during Quantum Travel while GAME_STATE_IN_GAME must NOT split
                    for (int i = 0; i < 8; i++)
                    {
                        UnifiedTelemetryFrame qt = MakeFrame((ulong)(20 + i), 2000.0 + i * 1000.0, "ROOT", "PilotPU", "DRAK_Cutlass");
                        qt.Identity.ShardId = "pub_euw1b_13459838_250";
                        qt.Game = new GameSection { State = "GAME_STATE_IN_GAME", GameMode = "SC_Default", MenuOpen = false };
                        qt.Location.Hierarchy.Add("NyxSolarSystem");
                        rec.OnFrame(qt);
                    }
                    AssertEqual(0, rec.SplitCount, "No split on ROOT during PU Quantum Travel");

                    // PU_Nyx -> PU_Stanton Jump Point transition on same shard must NOT split
                    for (int i = 0; i < 15; i++)
                    {
                        UnifiedTelemetryFrame st = MakeFrame((ulong)(40 + i), 11000.0 + i * 100.0, "PLANET_COARSE", "PilotPU", "DRAK_Cutlass");
                        st.Identity.ShardId = "pub_euw1b_13459838_250";
                        st.Game = new GameSection { State = "GAME_STATE_IN_GAME", GameMode = "SC_Default", MenuOpen = false };
                        st.Location.Hierarchy.Add("StantonSolarSystem");
                        rec.OnFrame(st);
                    }
                    AssertEqual(0, rec.SplitCount, "No split across PU_Nyx -> PU_Stanton jump point");
                }
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }

            // 2. DisplayInfoParser: CamPos at 34,000,000 km with no other zone -> routed to SOLAR_SYSTEM, never PLANET_FIXED
            string[] solarLeakLines = new string[]
            {
                "Client: skollatine Id: 12345",
                "CamPos Planet Zone: -5586239997.000000 34322235193.000000 13882708432.000000"
            };
            DisplayInfoSnapshot leakSnap = DisplayInfoParser.ParseLines(solarLeakLines);
            AssertEqual("SOLAR_SYSTEM", leakSnap.WorldFrame, "Distant CamPos must be routed to SOLAR_SYSTEM");
            AssertTrue(leakSnap.SolarPosM != null && leakSnap.SolarPosM.Y > 3e10, "SolarPosM preserved for distant CamPos");

            // 3. DisplayInfoParser: noisy station container -> LocalContainerZone, ShipZone == null
            string[] stationLines = new string[]
            {
                "Client: skollatine Id: 12345",
                "Zone: lea0QeT LaTrgerFFOnt_Mest _N1yX_ 1008735024331 Pos: 12.0m -4.0m 2.5m"
            };
            DisplayInfoSnapshot stSnap = DisplayInfoParser.ParseLines(stationLines);
            AssertTrue(string.IsNullOrEmpty(stSnap.ShipZone), "Noisy station container must not populate ShipZone: " + stSnap.ShipZone);
            AssertTrue(!string.IsNullOrEmpty(stSnap.LocalContainerZone), "Noisy station container must populate LocalContainerZone");

            // 4. DisplayInfoParser: real ship prefix stays valid
            AssertTrue(!DisplayInfoParser.IsNonShipLocalContainer("DRAK_Cutlass_Black_Exec_Stealth_1022235020190"), "Real ship must not be treated as station container");
            AssertTrue(DisplayInfoParser.IsPhantomDistantPlanet(new Vec3(20000000.0, 0.0, 0.0), null, null), ">15,000 km must be flagged phantom");

            // 5. PhysicsOutlierFilter: repairs sign-flip in QT and rejects digit-drop in QT
            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5, 5);
            bool rej;
            Vec3 pos;
            Vec3 vel;
            double? spd;
            filter.Apply("SOLAR_SYSTEM", new Vec3(-45804303370.0, -14351319252.0, 29632.0), null, 1000.0, 376.0, 20.0, "QUANTUM_TRAVEL_STATE_TRAVELING", null, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "QT baseline accepted");

            filter.Apply("SOLAR_SYSTEM", new Vec3(45804300000.0, -14351316000.0, 29630.0), null, 1100.0, 376.0, 20.0, "QUANTUM_TRAVEL_STATE_TRAVELING", null, out rej, out pos, out vel, out spd);
            AssertTrue(!rej && pos.X < -4e10, "QT sign-flip must be repaired to negative X, got " + (pos != null ? pos.X.ToString() : "null"));

            filter.Apply("SOLAR_SYSTEM", new Vec3(-455618311.0, -14417763120.0, 28093.0), null, 1200.0, 376.0, 20.0, "QUANTUM_TRAVEL_STATE_TRAVELING", null, out rej, out pos, out vel, out spd);
            AssertTrue(rej, "QT digit-drop (~45M km in 100ms) must be rejected");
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

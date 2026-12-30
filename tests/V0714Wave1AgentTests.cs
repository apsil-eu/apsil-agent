using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.App.Theme;
using Apsil.Agent.App.Views;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;

namespace Apsil.Agent.Tests
{
    public static class V0714Wave1AgentTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V0714.Lot1A.RaceNoFalseCombatEpisodesAndLapEstimation", TestRaceAndCombatEpisodes);
            ctx.Run("V0714.Lot1A.FlightLogV3MigrationShipsDeathsMilestonesAndMetadata", TestFlightLogV3MigrationAndMilestones);
            ctx.Run("V0714.Lot1A.ReplaysViewTopBarDragDropMultiSelectAndInlineEdit", TestReplaysViewLot1AUx);
            ctx.Run("V0714.Lot1B.GameDebugInfoThresholdsAnomaliesAndDiagJsonlIsolation", TestPerfDiagAndIsolation);
            ctx.Run("V0714.Lot1B.CloakLayerObsMaskPngHideWindowAndDebugVitalsProbe", TestCloakObsMaskAndViews);
        }

        private static void TestRaceAndCombatEpisodes()
        {
            // 1. CombatEventDetector suppresses PROXIMITY_ALERT & RADAR_LOCK in RACE modes
            CombatEventDetector det = new CombatEventDetector();
            List<string> empty = new List<string>(0);
            for (int i = 0; i < 8; i++)
            {
                UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
                {
                    MonotonicMs = i * 200.0,
                    Game = new GameSection { GameMode = "AC_ClassicRace" },
                    Actor = new ActorSection { Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED", SeatName = "Pilot" },
                    Vehicle = new VehicleSection { ClassName = "MISC_Razor_EX", Health = 1.0 },
                    Combat = new CombatSection { AnnRadr = i >= 6 ? "MAJ" : "NOM", AnnProx = i >= 6 ? "MAJ" : "NOM" }
                };
                List<string> evs = det.Detect(f.MonotonicMs, f, empty);
                AssertTrue(!evs.Contains("PROXIMITY_ALERT"), "PROXIMITY_ALERT suppressed in RACE");
                AssertTrue(!evs.Contains("RADAR_LOCK"), "RADAR_LOCK suppressed in RACE");
            }

            // 2. FlightLogIndex ignores isolated PROXIMITY/RADAR_LOCK even in legacy .apreplay and estimates laps
            string tmp = CreateTempDir("apsil_v0714_race_");
            try
            {
                string racePath = Path.Combine(tmp, "race_murray.apreplay");
                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(racePath, 20, true))
                {
                    // 3 circular laps (radius 300m, ~1885m circumference, ~20s/lap -> 60s total at 2 Hz = 121 frames)
                    for (int i = 0; i <= 120; i++)
                    {
                        double tSec = i * 0.5;
                        double angle = (tSec / 20.0) * (2.0 * Math.PI);
                        UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
                        {
                            SessionId = "sess-race-clean",
                            FrameSeq = (ulong)(i + 1),
                            TimestampUtc = new DateTime(2026, 12, 27, 14, 0, 0, DateTimeKind.Utc).AddSeconds(tSec).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                            MonotonicMs = tSec * 1000.0
                        };
                        f.SourceStatus.OcrOk = true;
                        f.Game.GameMode = "AC_ClassicRace";
                        f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                        f.Vehicle.ClassName = "MISC_Razor_EX";
                        f.Location.WorldFrame = "PLANET_FIXED";
                        f.Location.WorldPosM = new Vec3(300.0 * Math.Cos(angle), 300.0 * Math.Sin(angle), 50.0);
                        f.Movement.GrpcSpeedMps = 94.2;
                        // Spam 150 PROXIMITY_ALERT / RADAR_LOCK events that must NOT trigger HasCombat or starve bookmarks
                        f.CombatEvents.Add("PROXIMITY_ALERT");
                        f.CombatEvents.Add("RADAR_LOCK");
                        f.CombatEvents.Add("OP_MODE_COMBAT");
                        if (i == 60) f.Events.Add("USER_BOOKMARK");
                        sink.OnFrame(f);
                    }
                    sink.Flush();
                }

                FlightLogEntry raceEntry = FlightLogIndex.IndexReplayFile(racePath);
                AssertTrue(raceEntry != null, "Race entry indexed");
                AssertEqual("RACE", raceEntry.Mode, "Race mode");
                AssertTrue(!raceEntry.HasCombat, "RACE session with only PROXIMITY/RADAR_LOCK must have HasCombat=false");
                AssertTrue(raceEntry.Events.Exists(ev => ev.Kind == "bookmark" && ev.IsManualBookmark), "Manual bookmark not starved by PROXIMITY spam");
                AssertTrue(raceEntry.Events.TrueForAll(ev => ev.Kind != "combat"), "Zero combat events emitted for isolated PROXIMITY/RADAR_LOCK");
                AssertTrue(raceEntry.RaceLapCount >= 2, "Expected >= 2 laps detected on 3-lap synthetic circuit, got " + raceEntry.RaceLapCount);
                AssertTrue(raceEntry.RaceBestLapSec.HasValue && Math.Abs(raceEntry.RaceBestLapSec.Value - 20.0) < 1.5,
                    "Expected best lap ~20s, got " + raceEntry.RaceBestLapSec);

                // 3. Combat episode grouping (30s sliding window)
                string combatPath = Path.Combine(tmp, "duel_episodes.apreplay");
                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(combatPath, 20, true))
                {
                    double[] times = { 0, 10, 14, 22, 30, 80, 85, 92 };
                    for (int i = 0; i < times.Length; i++)
                    {
                        UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
                        {
                            SessionId = "sess-episodes",
                            FrameSeq = (ulong)(i + 1),
                            TimestampUtc = new DateTime(2026, 12, 27, 15, 0, 0, DateTimeKind.Utc).AddSeconds(times[i]).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                            MonotonicMs = times[i] * 1000.0
                        };
                        f.Game.GameMode = "SC_Default";
                        f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                        f.Vehicle.ClassName = "DRAK_Cutlass_Black";
                        if (i >= 1 && i <= 4)
                        {
                            f.CombatEvents.Add(i == 2 ? "HIT_HULL" : "HIT_SHIELD");
                            if (i == 3) f.CombatEvents.Add("MISSILE_INCOMING");
                        }
                        if (i >= 5) f.CombatEvents.Add("HIT_SHIELD");
                        sink.OnFrame(f);
                    }
                    sink.Flush();
                }

                FlightLogEntry epEntry = FlightLogIndex.IndexReplayFile(combatPath);
                AssertTrue(epEntry != null && epEntry.HasCombat, "Combat episodes entry has HasCombat=true");
                List<FlightLogEvent> combatEvs = epEntry.Events.FindAll(ev => ev.Kind == "combat");
                AssertEqual(2, combatEvs.Count, "Expected exactly 2 grouped combat episodes (10-30s and 80-92s)");
                AssertTrue(combatEvs[0].EndRelSec.HasValue && Math.Abs(combatEvs[0].EndRelSec.Value - 30.0) < 0.2, "First episode end=30s");
                AssertTrue(combatEvs[1].RelSec >= 79.9 && combatEvs[1].EndRelSec.HasValue && Math.Abs(combatEvs[1].EndRelSec.Value - 92.0) < 0.2, "Second episode 80-92s");
            }
            finally { TryDelete(tmp); }
        }

        private static void TestFlightLogV3MigrationAndMilestones()
        {
            AssertEqual("Cutlass Black", FlightLogIndex.CleanShipDisplayName("DRAK_Cutlass_Black"), "Ship cleaner DRAK_Cutlass_Black");
            AssertEqual("Gladius", FlightLogIndex.CleanShipDisplayName("AEGS_Gladius_987654"), "Ship cleaner trailing ID");
            AssertEqual("F7A Hornet MkII", FlightLogIndex.CleanShipDisplayName("ANVL_F7A_Hornet_MkII"), "Ship cleaner ANVL");

            string tmp = CreateTempDir("apsil_v0714_v3_");
            try
            {
                string replayPath = Path.Combine(tmp, "pu_milestones.apreplay");
                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(replayPath, 10, true))
                {
                    for (int sec = 0; sec <= 40; sec++)
                    {
                        UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
                        {
                            SessionId = "sess-pu-v3",
                            FrameSeq = (ulong)(sec + 1),
                            TimestampUtc = new DateTime(2026, 12, 27, 16, 0, 0, DateTimeKind.Utc).AddSeconds(sec).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                            MonotonicMs = sec * 1000.0
                        };
                        f.SourceStatus.OcrOk = true;
                        f.Game.GameMode = "SC_Default";
                        f.Location.CurrentLocation = sec < 20 ? "Orison" : "MicroTech";
                        if (sec < 26)
                        {
                            f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                            f.Vehicle.ClassName = sec < 15 ? "DRAK_Cutlass_Black" : "AEGS_Gladius_12345";
                            // Brief 1s bounce at sec==3 must NOT emit takeoff; sustained airborne sec 6..18 DOES emit Takeoff; landed 20..25 DOES emit Landing
                            if (sec == 3) f.Movement.IsLanded = false;
                            else if (sec < 6) f.Movement.IsLanded = true;
                            else if (sec < 20) f.Movement.IsLanded = false;
                            else f.Movement.IsLanded = true;
                            if (sec >= 12 && sec <= 14)
                            {
                                f.Vehicle.QtState = "QUANTUM_TRAVEL_STATE_TRAVELING";
                                f.Vehicle.QtDestination = "MicroTech";
                            }
                        }
                        else if (sec < 33)
                        {
                            f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_ON_FOOT";
                        }
                        else
                        {
                            f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_EVA";
                        }
                        if (sec == 16) f.Events.Add("USER_BOOKMARK");
                        if (sec == 28) f.Events.Add("GAME_EVENT_TYPE_ACTOR_DOWNED");
                        if (sec == 29) f.Events.Add("GAME_EVENT_TYPE_ACTOR_DEAD"); // within 5s -> upgrades downed to dead without double counting
                        if (sec == 38) f.Events.Add("GAME_EVENT_TYPE_ACTOR_DEAD"); // second distinct death
                        sink.OnFrame(f);
                    }
                    sink.Flush();
                }

                byte[] hashBefore = ComputeSha256(replayPath);

                // Seed v2 index with IsFavorite=true -> verify automatic v2->v3 migration preserves favorite
                string v2Json = "{\"schema\":\"apsil_flightlog/2\",\"entries\":[{\"session_id\":\"sess-pu-v3\",\"file_name\":\"pu_milestones.apreplay\",\"file_path\":\"" +
                    replayPath.Replace("\\", "\\\\") + "\",\"size_bytes\":" + new FileInfo(replayPath).Length + ",\"is_favorite\":true}]}";
                File.WriteAllText(FlightLogIndex.GetIndexPath(tmp), v2Json, Utf8NoBom);

                FlightLogIndex idx = FlightLogIndex.LoadOrEmpty(tmp);
                AssertEqual(2, idx.LoadedSchemaVersion, "Loaded v2 schema");
                AssertTrue(idx.SyncDirectory(tmp), "v2->v3 SyncDirectory must report changed");
                AssertEqual(3, idx.LoadedSchemaVersion, "Upgraded to v3");
                AssertEqual(1, idx.Entries.Count, "1 entry indexed");

                FlightLogEntry e = idx.Entries[0];
                AssertTrue(e.IsFavorite, "v2->v3 migration preserved IsFavorite");
                AssertEqual(2, e.ShipsUsed.Count, "2 deduplicated ships");
                AssertEqual("Cutlass Black", e.ShipsUsed[0], "Cleaned ship 0");
                AssertEqual("Gladius", e.ShipsUsed[1], "Cleaned ship 1");
                AssertEqual(2, e.DeathCount, "Debounced DeathCount == 2");
                AssertTrue(!string.IsNullOrEmpty(e.EndUtc), "EndUtc populated");
                AssertTrue(e.Events.Exists(ev => ev.Detail == "MILESTONE|takeoff"), "Takeoff milestone emitted");
                AssertTrue(e.Events.Exists(ev => ev.Detail == "MILESTONE|landing"), "Landing milestone emitted");
                AssertTrue(e.Events.Exists(ev => ev.Detail == "MILESTONE|qt|MicroTech"), "QT milestone emitted");
                AssertTrue(e.Events.Exists(ev => ev.Detail.StartsWith("MILESTONE|on_foot", StringComparison.Ordinal)), "On-foot milestone emitted");
                AssertTrue(e.Events.Exists(ev => ev.Detail.StartsWith("MILESTONE|eva", StringComparison.Ordinal)), "EVA milestone emitted");
                AssertTrue(e.Events.FindAll(ev => ev.Detail == "MILESTONE|takeoff").Count == 1, "1s IsLanded bounce ignored");

                // Searchable by cleaned ship name & custom metadata persisted outside .apreplay
                AssertEqual(1, idx.Query("cutlass black", "ALL", false, false, "recent").Count, "Cleaned ship searchable");
                AssertTrue(idx.UpdateEntryMetadata("sess-pu-v3", "Op MicroTech", "Bon vol de calibration", tmp), "Metadata updated");

                FlightLogIndex reloaded = FlightLogIndex.LoadOrEmpty(tmp);
                AssertEqual("Op MicroTech", reloaded.Entries[0].CustomTitle, "CustomTitle persisted");
                AssertEqual("Bon vol de calibration", reloaded.Entries[0].Note, "Note persisted");
                AssertEqual(1, reloaded.Query("calibration", "ALL", false, false, "recent").Count, "Note searchable");

                // .apreplay file strictly untouched byte-for-byte
                byte[] hashAfter = ComputeSha256(replayPath);
                AssertEqual(Convert.ToHexString(hashBefore), Convert.ToHexString(hashAfter), ".apreplay untouched by metadata edits");

                // D4 freeze: zero mission/aUEC/crime_stat
                string rawIndex = File.ReadAllText(FlightLogIndex.GetIndexPath(tmp), Utf8NoBom);
                AssertTrue(rawIndex.Contains("apsil_flightlog/3", StringComparison.Ordinal), "Schema v3 written");
                AssertTrue(rawIndex.IndexOf("crime_stat", StringComparison.OrdinalIgnoreCase) < 0 &&
                           rawIndex.IndexOf("uec_balance", StringComparison.OrdinalIgnoreCase) < 0 &&
                           rawIndex.IndexOf("tracked_contract", StringComparison.OrdinalIgnoreCase) < 0,
                    "D4 freeze respected in flightlog.index.json v3");
            }
            finally { TryDelete(tmp); }
        }

        private static void TestReplaysViewLot1AUx()
        {
            string tmp = CreateTempDir("apsil_v0714_rv_");
            try
            {
                string f1 = Path.Combine(tmp, "a.apreplay");
                string f2 = Path.Combine(tmp, "b.apreplay");
                File.WriteAllText(f1, "stub1", Utf8NoBom);
                File.WriteAllText(f2, "stub2", Utf8NoBom);

                FlightLogIndex idx = new FlightLogIndex();
                idx.Entries.Add(new FlightLogEntry
                {
                    SessionId = "s1", FileName = "a.apreplay", FilePath = f1,
                    RecordedUtc = "2026-12-27T14:32:00Z", EndUtc = "2026-12-27T14:52:50Z",
                    Mode = "PU", Title = "Daymar", ShipCode = "DRAK_Cutlass_Black",
                    ShipsUsed = new List<string> { "Cutlass Black" },
                    DurationSec = 1250, SizeBytes = 3 * 1024 * 1024, OcrPct = 99.1, DeathCount = 1, HasCombat = true,
                    Events = new List<FlightLogEvent>
                    {
                        new FlightLogEvent { RelSec = 60, EndRelSec = 95, Kind = "combat", Label = "Ship combat", Detail = "EPISODE|ship|35|1|2|1|0|2|0" },
                        new FlightLogEvent { RelSec = 110, Kind = "death", Label = "ACTOR_DEAD", Detail = "GAME_EVENT_TYPE_ACTOR_DEAD" },
                        new FlightLogEvent { RelSec = 200, Kind = "bookmark", Label = "BOOKMARK", Detail = "USER_BOOKMARK", IsManualBookmark = true }
                    }
                });
                idx.Entries.Add(new FlightLogEntry
                {
                    SessionId = "s2", FileName = "b.apreplay", FilePath = f2,
                    RecordedUtc = "2026-12-27T13:00:00Z", EndUtc = "2026-12-27T13:04:00Z",
                    Mode = "RACE", Title = "Snake Pit", ShipCode = "MISC_Razor_EX",
                    ShipsUsed = new List<string> { "Razor EX" },
                    DurationSec = 240, SizeBytes = 1024 * 1024, OcrPct = 98.5, RaceLapCount = 3, RaceBestLapSec = 74.2
                });

                using (ApsilFonts fonts = new ApsilFonts())
                using (ReplaysView rv = new ReplaysView(fonts, "fr", false, false))
                {
                    rv.Size = new Size(920, 560);
                    rv.SetIndex(idx);

                    // Top bar explicit compact height (no phantom vertical spacing)
                    AssertTrue(rv.TopBarHeightPx > 40 && rv.TopBarHeightPx <= 96,
                        "Expected compact TopBarHeightPx <= 96, got " + rv.TopBarHeightPx);

                    // Global Refresh, Folder & Delete live inside _topBar (outside detail pane); _pillIndexBadge, _btnShare, _btnViewer, _btnEditMeta removed
                    Panel topBar = (Panel)typeof(ReplaysView).GetField("_topBar", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(rv);
                    Panel detailContent = (Panel)typeof(ReplaysView).GetField("_detailContent", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(rv);
                    Control btnRef = (Control)typeof(ReplaysView).GetField("_btnRefresh", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(rv);
                    Control btnFld = (Control)typeof(ReplaysView).GetField("_btnFolder", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(rv);
                    Control btnDel = (Control)typeof(ReplaysView).GetField("_btnDelete", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(rv);
                    DarkButton btnSession = (DarkButton)typeof(ReplaysView).GetField("_btnCreateSessionFolder", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(rv);
                    AssertTrue(topBar.Contains(btnRef) && topBar.Contains(btnFld) && topBar.Contains(btnDel), "Refresh, Folder and Delete must be in global topBar");
                    AssertTrue(!detailContent.Contains(btnDel), "Delete must NOT live in detail pane");
                    AssertTrue(btnSession.Variant == DarkButtonVariant.Primary, "1-Drop Session Folder button must be Primary Amber");
                    AssertTrue(typeof(ReplaysView).GetField("_pillIndexBadge", BindingFlags.NonPublic | BindingFlags.Instance) == null,
                        "Technical _pillIndexBadge must be removed from ReplaysView search bar");
                    AssertTrue(typeof(ReplaysView).GetField("_btnShare", BindingFlags.NonPublic | BindingFlags.Instance) == null &&
                               typeof(ReplaysView).GetField("_btnViewer", BindingFlags.NonPublic | BindingFlags.Instance) == null &&
                               typeof(ReplaysView).GetField("_btnEditMeta", BindingFlags.NonPublic | BindingFlags.Instance) == null,
                        "_btnShare, _btnViewer, _btnEditMeta must be removed from ReplaysView");

                    // OBS video detail line displays matched filename and offset
                    string obsDir = Path.Combine(tmp, "obs_match");
                    Directory.CreateDirectory(obsDir);
                    DateTime obsLocal = new DateTime(2026, 12, 27, 14, 31, 50, DateTimeKind.Utc).ToLocalTime();
                    string vidFile = obsLocal.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + ".mp4";
                    string vidPath = Path.Combine(obsDir, vidFile);
                    File.WriteAllBytes(vidPath, new byte[1024]);
                    File.SetLastWriteTimeUtc(vidPath, new DateTime(2026, 12, 27, 14, 53, 0, DateTimeKind.Utc));
                    rv.SetObsVideoFolder(obsDir);
                    rv.CreateControl();
                    IntPtr unusedHandle = rv.Handle;
                    GC.KeepAlive(unusedHandle);
                    rv.SelectRowsForTest(1);
                    Label lblObs = (Label)typeof(ReplaysView).GetField("_lblDetailObs", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(rv);
                    long obsDeadline = Environment.TickCount64 + 2500L;
                    while (!lblObs.Visible && Environment.TickCount64 < obsDeadline)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(10);
                    }
                    AssertTrue(lblObs.Visible && lblObs.Text.Contains(vidFile, StringComparison.Ordinal) && lblObs.Text.Contains("ms", StringComparison.Ordinal),
                        "Expected _lblDetailObs visible with filename and offset, got Visible=" + lblObs.Visible + " Text='" + lblObs.Text + "'");

                    // Multi-select + DragDrop file list + Batch delete event
                    rv.SelectRowsForTest(1, 2); // row 0 is date group header, rows 1 & 2 are entries
                    IReadOnlyList<string> selPaths = rv.GetSelectedFilePaths();
                    AssertEqual(2, selPaths.Count, "Multi-select returns 2 file paths");

                    string[] dragPaths = rv.CollectDragFilePathsForTest(1);
                    AssertEqual(2, dragPaths.Length, "FileDrop drag-out collects all selected existing files");

                    // Inline custom title & note edit
                    string editedId = null, editedTitle = null, editedNote = null;
                    rv.EntryMetadataChanged += delegate(string sid, string t, string n) { editedId = sid; editedTitle = t; editedNote = n; };
                    rv.SetMetadataEditForTest("Sortie Daymar", "Test multi-vaisseaux");
                    AssertTrue(!string.IsNullOrEmpty(editedId) && editedTitle == "Sortie Daymar" && editedNote == "Test multi-vaisseaux",
                        "Inline title/note edit raises EntryMetadataChanged");

                    // Paint smoke test (FR & EN + colorblind)
                    using (Bitmap bmp = new Bitmap(rv.Width, rv.Height))
                        rv.DrawToBitmap(bmp, new Rectangle(Point.Empty, rv.Size));
                    rv.ApplyLocale("en", true);
                    using (Bitmap bmp = new Bitmap(rv.Width, rv.Height))
                        rv.DrawToBitmap(bmp, new Rectangle(Point.Empty, rv.Size));
                }
            }
            finally { TryDelete(tmp); }
        }

        private static void TestPerfDiagAndIsolation()
        {
            // 1. Thresholds: GPU BOUND / CPU MAIN / CPU RENDER, VRAM 85%/95%, SRV 20/10, Pre-30k BwIn==0 > 3.5s & packet_loss > 5%
            PerfDiagTracker tracker = new PerfDiagTracker();
            DateTime t0 = new DateTime(2026, 12, 27, 17, 0, 0, DateTimeKind.Utc);
            LivePerfDiagSnapshot snap;
            PerfDiagAnomaly anom;

            // Sample 1: GPU BOUND + nominal VRAM + nominal SRV
            bool emitted = tracker.Update(new LivePerfDiagRaw
            {
                MonotonicMs = 1000.0, UtcNow = t0, InMenuOrLoading = false,
                Fps = 60, FrameTimeMs = 16.6, MainThreadMs = 10.0, RenderThreadMs = 9.0, HasGpuMs = true, GpuMs = 16.2,
                HasVram = true, VramUsedMb = 6000, VramBudgetMb = 8000,
                HasServer = true, ServerFps = 24.0, ServerHitchCount = 1,
                HasNetwork = true, PingMs = 35, PacketLossPct = 0.0, BitsPerSecondIn = 120000
            }, out snap, out anom);
            AssertTrue(emitted && snap != null && snap.Available, "1st PerfDiag emitted");
            AssertEqual(PerfBottleneckKind.GpuBound, snap.Bottleneck, "GPU BOUND detected");
            AssertEqual("GPU BOUND", snap.BottleneckTag, "GPU BOUND tag");
            AssertEqual(DiagSeverity.Nominal, snap.VramSeverity, "75% VRAM nominal");
            AssertEqual(DiagSeverity.Nominal, snap.ServerSeverity, "24 FPS server nominal");
            AssertTrue(!snap.Pre30kAlert, "Nominal net has no pre-30k");

            // Sample 2: CPU MAIN + VRAM Warn (88%) + SRV Warn (14 FPS) + hitch delta
            emitted = tracker.Update(new LivePerfDiagRaw
            {
                MonotonicMs = 2000.0, UtcNow = t0.AddSeconds(1), InMenuOrLoading = false,
                Fps = 48, FrameTimeMs = 20.8, MainThreadMs = 19.5, RenderThreadMs = 12.0, HasGpuMs = true, GpuMs = 14.0,
                HasVram = true, VramUsedMb = 7040, VramBudgetMb = 8000,
                HasServer = true, ServerFps = 14.0, ServerHitchCount = 3,
                HasNetwork = true, PingMs = 45, PacketLossPct = 0.5, BitsPerSecondIn = 90000
            }, out snap, out anom);
            AssertTrue(emitted && snap != null, "2nd PerfDiag emitted");
            AssertEqual(PerfBottleneckKind.CpuMain, snap.Bottleneck, "CPU MAIN detected");
            AssertEqual(DiagSeverity.Warn, snap.VramSeverity, "88% VRAM Warn");
            AssertEqual(DiagSeverity.Warn, snap.ServerSeverity, "14 FPS SRV Warn");
            AssertEqual(2u, snap.ServerHitchDelta, "Hitch delta == 2");

            // Sample 3: CPU RENDER + VRAM FULL (96%) + SRV LAG (8 FPS) + BwIn==0 starts
            emitted = tracker.Update(new LivePerfDiagRaw
            {
                MonotonicMs = 3000.0, UtcNow = t0.AddSeconds(2), InMenuOrLoading = false,
                Fps = 35, FrameTimeMs = 28.5, MainThreadMs = 14.0, RenderThreadMs = 24.0, HasGpuMs = true, GpuMs = 16.0,
                HasVram = true, VramUsedMb = 7680, VramBudgetMb = 8000,
                HasServer = true, ServerFps = 8.0, ServerHitchCount = 3,
                HasNetwork = true, PingMs = 60, PacketLossPct = 0.0, BitsPerSecondIn = 0
            }, out snap, out anom);
            AssertTrue(emitted && snap != null, "3rd PerfDiag emitted");
            AssertEqual(PerfBottleneckKind.CpuRender, snap.Bottleneck, "CPU RENDER detected");
            AssertEqual(DiagSeverity.Critical, snap.VramSeverity, "96% VRAM Critical");
            AssertEqual(DiagSeverity.Critical, snap.ServerSeverity, "8 FPS SRV Critical");
            AssertTrue(!snap.Pre30kAlert, "BwIn==0 at 0s must not yet fire pre-30k");

            // Sample 4: 4.0s later with BwIn==0 continuously -> trips Pre-30k immediately
            emitted = tracker.Update(new LivePerfDiagRaw
            {
                MonotonicMs = 7000.0, UtcNow = t0.AddSeconds(6), InMenuOrLoading = false,
                Fps = 55, FrameTimeMs = 18.0, MainThreadMs = 12.0, RenderThreadMs = 11.0, HasGpuMs = true, GpuMs = 16.0,
                HasVram = true, VramUsedMb = 5000, VramBudgetMb = 8000,
                HasServer = true, ServerFps = 22.0, ServerHitchCount = 3,
                HasNetwork = true, PingMs = 60, PacketLossPct = 0.0, BitsPerSecondIn = 0
            }, out snap, out anom);
            AssertTrue(emitted && snap != null && snap.Pre30kAlert, "BwIn==0 for 4.0s in-game must fire Pre30kAlert");
            AssertTrue(snap.NetAlertTag.Contains("30K ?", StringComparison.Ordinal) && snap.NetAlertTag.Contains("BwIn 0", StringComparison.Ordinal),
                "NetAlertTag expected '30K ? · BwIn 0', got: " + snap.NetAlertTag);
            AssertTrue(snap.RecentAnomalies.Count >= 2 && snap.RecentAnomalies.Count <= PerfDiagTracker.MaxAnomalies,
                "Anomaly mini-log bounded and populated");

            // Packet loss > 5% also fires Pre30kAlert; Menu suppresses Pre30kAlert
            LivePerfDiagSnapshot lossSnap = PerfDiagTracker.Evaluate(new LivePerfDiagRaw
            {
                MonotonicMs = 8000.0, UtcNow = t0, InMenuOrLoading = false,
                HasNetwork = true, BitsPerSecondIn = 50000, PacketLossPct = 6.5
            }, 0.0, 0);
            AssertTrue(lossSnap.Pre30kAlert, "PacketLoss > 5% triggers Pre30kAlert");

            LivePerfDiagSnapshot menuSnap = PerfDiagTracker.Evaluate(new LivePerfDiagRaw
            {
                MonotonicMs = 8000.0, UtcNow = t0, InMenuOrLoading = true,
                HasNetwork = true, BitsPerSecondIn = 0, PacketLossPct = 0.0
            }, 10.0, 0);
            AssertTrue(!menuSnap.Pre30kAlert, "InMenuOrLoading suppresses Pre30kAlert");

            // Stale timeout > 5s yields Available=false fallback
            LivePerfDiagSnapshot stale = tracker.GetSnapshot(20000.0);
            AssertTrue(!stale.Available, "Stale > 5s returns Available=false fallback");

            // 2. TelemetryFusionEngine RAM wiring + 0 write in .apreplay + .diag.jsonl isolated from OcrShareExporter
            string tmp = CreateTempDir("apsil_v0714_diag_");
            try
            {
                string replayPath = Path.Combine(tmp, "session_diag_test.apreplay");
                string diagPath = PerfDiagJsonlWriter.ResolveDiagPath(tmp, "s1", replayPath);
                AssertTrue(diagPath.EndsWith(".diag.jsonl", StringComparison.OrdinalIgnoreCase), "Diag sidecar uses .diag.jsonl");

                using (PerfDiagJsonlWriter dw = new PerfDiagJsonlWriter(diagPath))
                    dw.WriteSample(snap, anom);
                AssertTrue(File.Exists(diagPath), "diag.jsonl written");
                string diagRaw = File.ReadAllText(diagPath, Utf8NoBom);
                AssertTrue(diagRaw.Contains("apsil_perf_diag/1", StringComparison.Ordinal) &&
                           diagRaw.IndexOf("client_id", StringComparison.OrdinalIgnoreCase) < 0 &&
                           diagRaw.IndexOf("shard_id", StringComparison.OrdinalIgnoreCase) < 0 &&
                           diagRaw.IndexOf("crime_stat", StringComparison.OrdinalIgnoreCase) < 0,
                    "diag.jsonl contains schema and zero identity/D4 leaks");

                using (NullCap cap = new NullCap())
                using (NullOcr ocr = new NullOcr())
                using (TelemetryFusionEngine engine = new TelemetryFusionEngine(new ClientConfig(), cap, ocr, null, null, null))
                {
                    TelemetryStreamResponse grpc = new TelemetryStreamResponse
                    {
                        Header = new FrameHeader { Sequence = 10, GameTimeUnixMs = 1700000000000L },
                        Game = new GameFrame
                        {
                            State = GameState.InGame,
                            GameMode = "SC_Default",
                            Debug = new GameDebugInfo
                            {
                                Fps = 72f, FrameTimeMs = 13.8f, MainThreadMs = 11.2f, RenderThreadMs = 8.4f, HasGpuMs = true, GpuMs = 13.4f,
                                Vram = new VideoMemory { UsedMb = 5500, BudgetMb = 8000 },
                                Server = new ServerPerformance { Fps = 26f, HitchCount = 0 },
                                Network = new NetworkStats { PingMs = 28f, PacketLossPercent = 0f, BitsPerSecondIn = 150000 }
                            }
                        },
                        Actor = new ActorFrame
                        {
                            State = new ActorState { Locomotion = ActorLocomotionState.OnFoot },
                            Vitals = new ActorVitals { IntoxicationLevel = 2, HeartRate = 112.5f, Oxygen = new Gauge { Current = 88f, Max = 100f } },
                            Environment = new ActorEnvironment { BreathableAtmosphere = false }
                        }
                    };
                    bool gFlag, sRej;
                    UnifiedTelemetryFrame unified = engine.BuildUnifiedFrameForTest(
                        1, t0, 1000.0, new DisplayInfoSnapshot { WorldFrame = "PLANET_FIXED", WorldPosM = new Vec3(10, 20, 30) },
                        true, grpc, 10UL, 5.0, new List<string>(), out gFlag, out sRej);

                    // RAM probes populated
                    LivePerfDiagSnapshot ramDiag = engine.GetPerfDiagSnapshotForTest(1000.0);
                    LiveActorVitalsProbe ramVitals = engine.LatestVitalsProbeForTest;
                    AssertTrue(ramDiag != null && ramDiag.Available && Math.Abs(ramDiag.Fps - 72.0) < 0.1, "PerfDiag wired in RAM");
                    AssertTrue(ramVitals != null && ramVitals.Available && ramVitals.IntoxicationLevel == 2 && ramVitals.Breathable == false,
                        "ActorVitals probe wired in RAM");

                    // ZERO write into .apreplay / JSONL serialization
                    string frameJson = unified.ToJsonLine();
                    AssertTrue(frameJson.IndexOf("intoxication_level", StringComparison.OrdinalIgnoreCase) < 0 &&
                               frameJson.IndexOf("vram", StringComparison.OrdinalIgnoreCase) < 0 &&
                               frameJson.IndexOf("bits_per_second_in", StringComparison.OrdinalIgnoreCase) < 0 &&
                               frameJson.IndexOf("main_thread_ms", StringComparison.OrdinalIgnoreCase) < 0,
                        "GameDebugInfo and intoxication_level must NEVER be serialized into .apreplay");

                    using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(replayPath, 10, true))
                    {
                        sink.OnFrame(unified);
                        sink.Flush();
                    }

                    // OcrShareExporter strictly ignores .diag.jsonl and leaks 0 gRPC/diag bytes
                    string sharePath = Path.Combine(tmp, "session_diag_test.share.apreplay");
                    ShareExportResult ex = OcrShareExporter.Export(replayPath, sharePath, "Echo-4F");
                    AssertTrue(ex.Success && File.Exists(sharePath), "OcrShareExporter succeeded with diag.jsonl present");
                    IList<UnifiedTelemetryFrame> sharedFrames = BinaryDeltaReplayReader.ReadAll(sharePath);
                    AssertEqual(1, sharedFrames.Count, "1 shared frame");
                    string sharedJson = sharedFrames[0].ToJsonLine();
                    AssertTrue(sharedJson.IndexOf("apsil_perf_diag", StringComparison.OrdinalIgnoreCase) < 0 &&
                               sharedJson.IndexOf("intoxication", StringComparison.OrdinalIgnoreCase) < 0,
                        "OcrShareExporter strictly isolated from .diag.jsonl");
                }
            }
            finally { TryDelete(tmp); }
        }

        private static void TestCloakObsMaskAndViews()
        {
            // 1. Default Cloak config is opt-in (Enabled = false) and round-trips in OverlayConfig
            OverlayConfig ov = new OverlayConfig();
            AssertTrue(ov.Cloak != null && !ov.Cloak.Enabled, "DisplayInfo Cloak must be disabled by default (opt-in)");
            ov.Cloak.Enabled = true;
            ov.Cloak.Mode = DisplayInfoCloakConfig.ModeDiag;
            ov.Cloak.MarginPx = 8;
            ov.Cloak.ExportDiagLog = true;
            OverlayConfig round = OverlayConfig.FromJsonObject(ov.ToJsonObject());
            AssertTrue(round.Cloak.Enabled && round.Cloak.IsDiagMode && round.Cloak.MarginPx == 8 && round.Cloak.ExportDiagLog,
                "OverlayConfig.Cloak JSON round-trip");

            // 2. OBS mask bounds, coordinates, and opaque PNG generation
            Rectangle ocrRect = new Rectangle(1190, 0, 730, 389);
            Rectangle eff = ObsMaskExporter.ResolveEffectiveCloakBounds(ocrRect, null, 4);
            AssertEqual(new Rectangle(1186, 0, 738, 393), eff, "Effective OBS bounds with 4px margin clamped cleanly at Y=0");
            AssertEqual("X=1186, Y=0, L=738, H=393", ObsMaskExporter.FormatObsCoordinates(eff, "fr"), "FR OBS coords");
            AssertEqual("X=1186, Y=0, W=738, H=393", ObsMaskExporter.FormatObsCoordinates(eff, "en"), "EN OBS coords");

            string tmp = CreateTempDir("apsil_v0714_png_");
            try
            {
                string pngPath = Path.Combine(tmp, ObsMaskExporter.SuggestPngFileName(eff));
                ObsMaskExporter.ExportOpaqueMaskPng(eff, pngPath, false);
                AssertTrue(File.Exists(pngPath), "OBS PNG mask created");
                byte[] header = File.ReadAllBytes(pngPath);
                AssertTrue(header.Length > 64 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47,
                    "Valid PNG signature");
                using (Bitmap loaded = new Bitmap(pngPath))
                {
                    AssertEqual(eff.Width, loaded.Width, "PNG mask exact width");
                    AssertEqual(eff.Height, loaded.Height, "PNG mask exact height");
                    AssertEqual((byte)255, loaded.GetPixel(0, 0).A, "PNG top-left opaque");
                    AssertEqual((byte)255, loaded.GetPixel(loaded.Width / 2, loaded.Height / 2).A, "PNG center opaque");
                    AssertEqual((byte)255, loaded.GetPixel(loaded.Width - 1, loaded.Height - 1).A, "PNG bottom-right opaque");
                }
            }
            finally { TryDelete(tmp); }

            // 3. DisplayInfoCloakLayer rendering (Compact, Diag, Fallback) + ARB-05 Option 1 HideWindow strictly preserved
            ClientConfig hostCfg = new ClientConfig();
            hostCfg.Overlay.Enabled = true;
            hostCfg.Overlay.Cloak.Enabled = true;
            hostCfg.Overlay.Cloak.Mode = DisplayInfoCloakConfig.ModeDiag;
            using (LayeredOverlayHost host = new LayeredOverlayHost(hostCfg))
            using (DisplayInfoCloakLayer cloak = new DisplayInfoCloakLayer(hostCfg.Overlay.Cloak))
            {
                host.RegisterLayer(cloak);
                host.Show();
                AssertEqual(ScreenCaptureMode.HideWindow, host.FormScreenCaptureMode, "ARB-05 Option 1: HideWindow strictly preserved");

                // Render Fallback ("Diag indisponible"), Compact, and Diag modes onto offscreen bitmap
                Size[] sizes = { new Size(1920, 1080), new Size(3840, 2160) };
                LivePerfDiagSnapshot diagSnap = PerfDiagTracker.Evaluate(new LivePerfDiagRaw
                {
                    MonotonicMs = 5000, UtcNow = DateTime.UtcNow, InMenuOrLoading = false,
                    Fps = 54, FrameTimeMs = 18.5, MainThreadMs = 12, RenderThreadMs = 10, HasGpuMs = true, GpuMs = 18.1,
                    HasVram = true, VramUsedMb = 7700, VramBudgetMb = 8000,
                    HasServer = true, ServerFps = 9.2, ServerHitchCount = 4,
                    HasNetwork = true, PingMs = 42, PacketLossPct = 0, BitsPerSecondIn = 0
                }, 4.5, 2);
                diagSnap.RecentAnomalies.Add(new PerfDiagAnomaly { TimeLocal = "17:01:02", Category = "NET", Message = "BwIn=0 (4s) · 30K?", Severity = DiagSeverity.Critical });

                for (int si = 0; si < sizes.Length; si++)
                {
                    using (Bitmap bmp = new Bitmap(sizes[si].Width, sizes[si].Height))
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        OverlayRenderContext ctx = new OverlayRenderContext
                        {
                            ScreenBounds = new Rectangle(Point.Empty, sizes[si]),
                            FrameSize = sizes[si],
                            VirtualOcrBounds = ocrRect,
                            CloakConfig = hostCfg.Overlay.Cloak,
                            Language = "fr",
                            Snapshot = new PipelineSnapshot { IsRunning = true, PerfDiag = null }
                        };
                        cloak.Render(g, ctx);
                        AssertTrue(!cloak.LastBoundsLocal.IsEmpty, "Fallback cloak rendered");

                        ctx.Snapshot.PerfDiag = diagSnap;
                        cloak.Render(g, ctx);
                        AssertTrue(!cloak.LastBoundsLocal.IsEmpty, "Diag cloak rendered");

                        ctx.CloakConfig = new DisplayInfoCloakConfig { Enabled = true, Mode = DisplayInfoCloakConfig.ModeCompact };
                        cloak.Render(g, ctx);
                        AssertTrue(!cloak.LastBoundsLocal.IsEmpty, "Compact cloak rendered");
                    }
                }
                host.Hide();
                host.Close();
            }

            // 4. Headless WinForms smoke on SettingsView (Cloak card + OBS warning) & DebugView (ActorVitals RAM probe)
            Assembly appAsm = LoadAppAssembly();
            Type fontsType = appAsm.GetType("Apsil.Agent.App.Theme.ApsilFonts", true);
            Type settingsType = appAsm.GetType("Apsil.Agent.App.Views.SettingsView", true);
            Type debugType = appAsm.GetType("Apsil.Agent.App.Views.DebugView", true);
            Type cfgType = GetCommonType(appAsm, "Apsil.Agent.Common.ClientConfig");
            Type snapType = GetCommonType(appAsm, "Apsil.Agent.Common.PipelineSnapshot");
            Type vitalsType = GetCommonType(appAsm, "Apsil.Agent.Common.LiveActorVitalsProbe");
            using (IDisposable fonts = (IDisposable)Activator.CreateInstance(fontsType))
            {
                using (Control sv = (Control)Activator.CreateInstance(settingsType, new object[] { fonts, "fr", false, false }))
                {
                    sv.Size = new Size(920, 680);
                    object c = Activator.CreateInstance(cfgType);
                    object ck = GetProp(GetProp(c, "Overlay"), "Cloak");
                    SetProp(ck, "Enabled", true);
                    SetProp(ck, "Mode", "Diag");
                    SetProp(ck, "MarginPx", 6);
                    settingsType.GetMethod("ApplyConfig").Invoke(sv, new object[] { c });
                    Label obsWarn = (Label)settingsType.GetField("_lblCloakObsWarn", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(sv);
                    AssertTrue(obsWarn != null && obsWarn.Text.Contains("OBS", StringComparison.OrdinalIgnoreCase) &&
                               obsWarn.Text.Contains("Game Capture", StringComparison.OrdinalIgnoreCase),
                        "SettingsView must display explicit ARB-05 Option 1 OBS Game Capture warning");
                    object back = Activator.CreateInstance(cfgType);
                    settingsType.GetMethod("ReadConfigInto").Invoke(sv, new object[] { back });
                    object backCk = GetProp(GetProp(back, "Overlay"), "Cloak");
                    AssertTrue((bool)GetProp(backCk, "Enabled") && (bool)GetProp(backCk, "IsDiagMode") && (int)GetProp(backCk, "MarginPx") == 6,
                        "SettingsView Cloak config read-back");
                }

                using (Control dbg = (Control)Activator.CreateInstance(debugType, new object[] { fonts, false, "fr", false }))
                {
                    dbg.Size = new Size(800, 600);
                    object snap = Activator.CreateInstance(snapType);
                    object vitals = Activator.CreateInstance(vitalsType);
                    SetProp(vitals, "Available", true);
                    SetProp(vitals, "IntoxicationLevel", (int?)2);
                    SetProp(vitals, "HeartRate", (double?)112.5);
                    SetProp(vitals, "OxygenCurrent", (double?)88.0);
                    SetProp(vitals, "OxygenMax", (double?)100.0);
                    SetProp(vitals, "Breathable", (bool?)false);
                    SetProp(snap, "PerfDiag", null);
                    SetProp(snap, "VitalsProbe", vitals);
                    debugType.GetMethod("UpdateSnapshot").Invoke(dbg, new object[] { snap });
                    Label lblDiag = (Label)debugType.GetField("_lblPerfDiag", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(dbg);
                    Label lblVitals = (Label)debugType.GetField("_lblVitalsProbe", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(dbg);
                    AssertTrue(lblDiag.Text.Contains("Diag indisponible", StringComparison.Ordinal), "DebugView shows Diag indisponible fallback");
                    AssertTrue(lblVitals.Text.Contains("intoxication_level=2", StringComparison.Ordinal) &&
                               lblVitals.Text.Contains("heart_rate=112.5 bpm", StringComparison.Ordinal) &&
                               lblVitals.Text.Contains("oxygen=88.0/100.0", StringComparison.Ordinal) &&
                               lblVitals.Text.Contains("breathable=false", StringComparison.Ordinal),
                        "DebugView displays read-only RAM ActorVitals line, got: " + lblVitals.Text);
                }
            }
        }

        private sealed class NullCap : IScreenCaptureSource
        {
            public string BackendName => "Null";
            public CapturedFrame CaptureRegion(CaptureRegionConfig region, long captureIndex, double monotonicMs) => null;
            public void Dispose() { }
        }

        private sealed class NullOcr : IOcrEngine
        {
            public IOcrEngine CreateWorkerInstance() => this;
            public IList<string> RecognizeLines(Bitmap regionBitmap) => new string[0];
            public void Dispose() { }
        }

        private static Type GetCommonType(Assembly appAsm, string fullName)
        {
            Type t = appAsm.GetType(fullName, false);
            return t != null ? t : typeof(ClientConfig).Assembly.GetType(fullName, true);
        }

        private static object GetProp(object obj, string name) => obj.GetType().GetProperty(name).GetValue(obj, null);
        private static void SetProp(object obj, string name, object val) => obj.GetType().GetProperty(name).SetValue(obj, val, null);

        private static Assembly LoadAppAssembly()
        {
#if BUILD_FULL_LAB
            string dllName = "ApsilAgent-lab.dll";
#else
            string dllName = "ApsilAgent.dll";
#endif
            return Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, dllName));
        }

        private static byte[] ComputeSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
                return sha.ComputeHash(fs);
        }

        private static string CreateTempDir(string prefix)
        {
            string d = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        private static void TryDelete(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
        private static void AssertTrue(bool cond, string msg) { if (!cond) throw new InvalidOperationException("Assertion failed: " + msg); }
        private static void AssertEqual<T>(T exp, T act, string msg) { if (!EqualityComparer<T>.Default.Equals(exp, act)) throw new InvalidOperationException(msg + ": expected=" + exp + " actual=" + act); }
    }
}

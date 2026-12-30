using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using Apsil.Agent.Common;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.App.Theme;
using Apsil.Agent.App.Views;
using Apsil.Agent.App.SoloHud;

namespace Apsil.Agent.Tests
{
    public static class V074W2aTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V074.PreFlightRack5LedStateMachineAndRisingEdgeSweep", TestPreFlightRack);
            ctx.Run("V074.FlightLogIndexOutOfApreplayScanQueryFavoriteAndNoPrivateFields", TestFlightLogIndex);
            ctx.Run("V074.SparkbarControlPinLayoutAndSelection", TestSparkbarControl);
            ctx.Run("V074.SoloHudWingCompact4KShieldLayoutsAndTerrainAlert", TestSoloHudWingCompact4K);
        }

        private static void TestPreFlightRack()
        {
            using (ApsilFonts fonts = new ApsilFonts())
            using (PreFlightRackControl rack = new PreFlightRackControl(fonts, "fr", false))
            {
                rack.Size = new Size(860, 180);
                rack.Visible = true;
                int fired = 0;
                rack.AllSystemsGoReached += delegate { fired++; };

                // 0 -> 2/3 mandatory (with opt-in pills Go): must NOT fire
                rack.SetIndicatorsForTest(new PreFlightLedState[] {
                    PreFlightLedState.Go, PreFlightLedState.Go, PreFlightLedState.Warn, PreFlightLedState.Go, PreFlightLedState.Go
                });
                if (rack.ReadyCount != 2 || rack.IsAllSystemsGo || fired != 0)
                    throw new InvalidOperationException("Expected 2/3 without AllSystemsGo event.");

                // 2 -> 3/3 mandatory (even with opt-in pills Off): rising edge fires ONCE and starts sweep
                rack.SetIndicatorsForTest(new PreFlightLedState[] {
                    PreFlightLedState.Go, PreFlightLedState.Go, PreFlightLedState.Go, PreFlightLedState.Off, PreFlightLedState.Off
                });
                if (rack.ReadyCount != 3 || !rack.IsAllSystemsGo || fired != 1)
                    throw new InvalidOperationException("Expected 3/3 solo rising edge to fire once with opt-in pills Off.");
                if (!rack.IsSweepActive)
                    throw new InvalidOperationException("Expected sweep animation to be active on rising edge.");

                // Staying 3/3: must NOT re-fire
                rack.SetIndicatorsForTest(new PreFlightLedState[] {
                    PreFlightLedState.Go, PreFlightLedState.Go, PreFlightLedState.Go, PreFlightLedState.Go, PreFlightLedState.Off
                });
                if (fired != 1) throw new InvalidOperationException("AllSystemsGoReached must not re-fire while already 3/3.");

                // Complete sweep -> stops timer cleanly (0% CPU idle)
                rack.AdvanceSweepForTest(1.0);
                if (rack.IsSweepActive) throw new InvalidOperationException("Sweep must stop at progress 1.0.");

                // Drop to 2/3 then back to 3/3 -> fires second time
                rack.SetIndicatorsForTest(new PreFlightLedState[] {
                    PreFlightLedState.Go, PreFlightLedState.Warn, PreFlightLedState.Go
                });
                if (rack.ReadyCount != 2 || rack.IsAllSystemsGo)
                    throw new InvalidOperationException("Expected 2/3 after drop.");
                rack.SetIndicatorsForTest(new PreFlightLedState[] {
                    PreFlightLedState.Go, PreFlightLedState.Go, PreFlightLedState.Go
                });
                if (fired != 2) throw new InvalidOperationException("Expected second rising edge fire.");
                rack.AdvanceSweepForTest(1.0);

                // Capture running state locks drawer edit controls
                rack.SetRunningState(true);
                if (rack.AreEditControlsEnabled)
                    throw new InvalidOperationException("Expected drawer edit controls disabled during capture.");
                rack.SetRunningState(false);
                if (!rack.AreEditControlsEnabled)
                    throw new InvalidOperationException("Expected drawer edit controls re-enabled after capture.");

                // Offscreen paint check (zero exceptions)
                using (Bitmap bmp = new Bitmap(rack.Width, rack.Height))
                    rack.DrawToBitmap(bmp, new Rectangle(Point.Empty, rack.Size));
            }
        }

        private static void TestFlightLogIndex()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_flightlog_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string replayPath = Path.Combine(tmpDir, "session_alpha.apreplay");
                string sharePath = Path.Combine(tmpDir, "session_alpha.share.apreplay");

                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(replayPath, 10, true))
                {
                    for (int i = 0; i < 8; i++)
                    {
                        UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
                        {
                            SessionId = "sess-alpha",
                            FrameSeq = (ulong)(i + 1),
                            TimestampUtc = "2026-12-26T01:00:0" + i + "Z",
                            MonotonicMs = i * 1000.0
                        };
                        f.SourceStatus.OcrOk = (i != 2);
                        f.Game.GameMode = "PU";
                        f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                        f.Vehicle.ClassName = "AEGS_Gladius";
                        f.Location.CurrentLocation = i < 3 ? "Daymar" : "Port Olisar";
                        if (i == 1) f.CombatEvents.Add("MISSILE_INCOMING");
                        if (i == 4) f.CombatEvents.Add("BOOKMARK:manual");
                        sink.OnFrame(f);
                    }
                    sink.Flush();
                }

                // Sync directory indexes replay (and skips share output)
                FlightLogIndex idx = FlightLogIndex.LoadOrEmpty(tmpDir);
                bool changed = idx.SyncDirectory(tmpDir);
                if (!changed || idx.Entries.Count != 1)
                    throw new InvalidOperationException("Expected 1 indexed replay, got " + idx.Entries.Count);

                FlightLogEntry e = idx.Entries[0];
                if (e.Mode != "PU" || !e.HasCombat || e.ShipCode != "AEGS_Gladius" || e.Events.Count < 3)
                    throw new InvalidOperationException("Unexpected indexed metadata: mode=" + e.Mode + " combat=" + e.HasCombat + " events=" + e.Events.Count);

                // Toggle favorite persists outside .apreplay
                bool fav = idx.ToggleFavorite("sess-alpha", tmpDir);
                if (!fav) throw new InvalidOperationException("Favorite toggle expected true.");
                FlightLogIndex reloaded = FlightLogIndex.LoadOrEmpty(tmpDir);
                if (!reloaded.Entries[0].IsFavorite) throw new InvalidOperationException("Favorite flag must persist.");

                // D4 freeze: zero private mission/aUEC tokens written to flightlog.index.json
                string rawJson = File.ReadAllText(FlightLogIndex.GetIndexPath(tmpDir), Encoding.UTF8);
                if (rawJson.IndexOf("tracked_contract", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rawJson.IndexOf("uec_balance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rawJson.IndexOf("crime_stat", StringComparison.OrdinalIgnoreCase) >= 0)
                    throw new InvalidOperationException("Private mission/aUEC/crime_stat fields must NOT appear in flightlog.index.json.");

                // OcrShareExporter strictly ignores flightlog.index.json
                ShareExportResult ex = OcrShareExporter.Export(replayPath, sharePath, "PilotTest");
                if (!ex.Success || !File.Exists(sharePath))
                    throw new InvalidOperationException("OcrShareExporter failed: " + ex.Error);
                reloaded.SyncDirectory(tmpDir);
                if (reloaded.Entries.Count != 1)
                    throw new InvalidOperationException("SyncDirectory must ignore .share.apreplay files.");

                // 500-entry query benchmark
                for (int i = 0; i < 500; i++)
                {
                    reloaded.Entries.Add(new FlightLogEntry
                    {
                        SessionId = "bench-" + i,
                        Title = i % 2 == 0 ? "Daymar Duel" : "Hurston Cargo",
                        Mode = i % 3 == 0 ? "AC" : (i % 3 == 1 ? "PU" : "FPS"),
                        ShipCode = i % 2 == 0 ? "F7A_Mk2" : "C2_Hercules",
                        HasCombat = (i % 4 == 0),
                        IsFavorite = (i % 10 == 0),
                        RecordedUtc = "2026-12-20T00:00:00Z",
                        DurationSec = i * 2.0,
                        SizeBytes = i * 1024L
                    });
                }
                Stopwatch sw = Stopwatch.StartNew();
                List<FlightLogEntry> q = reloaded.Query("daymar", "ALL", true, false, "duration");
                sw.Stop();
                if (q.Count == 0 || sw.ElapsedMilliseconds > 250)
                    throw new InvalidOperationException("500-entry query unexpected count=" + q.Count + " ms=" + sw.ElapsedMilliseconds);

                // v0.7.8a: RACE classification, INVALID LOCATION ID fallback, and v1->v2 auto-reindex preserving IsFavorite
                string racePath = Path.Combine(tmpDir, "session_race.apreplay");
                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(racePath, 10, true))
                {
                    for (int i = 0; i < 4; i++)
                    {
                        UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
                        {
                            SessionId = "sess-race",
                            FrameSeq = (ulong)(i + 1),
                            TimestampUtc = "2026-12-26T02:00:0" + i + "Z",
                            MonotonicMs = i * 1000.0
                        };
                        f.Game.GameMode = "AC_ClassicRace";
                        f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                        f.Vehicle.ClassName = "MISC_Razor_EX";
                        f.Location.CurrentLocation = "INVALID LOCATION ID";
                        f.Location.Planet = "Stanton2";
                        sink.OnFrame(f);
                    }
                    sink.Flush();
                }

                // Write legacy v1 index marking sess-race as favorite and wrongly typed AC
                string v1Json = "{\"schema\":\"apsil_flightlog/1\",\"entries\":[{\"session_id\":\"sess-race\",\"file_name\":\"session_race.apreplay\",\"file_path\":\"" +
                    racePath.Replace("\\", "\\\\") + "\",\"size_bytes\":" + new FileInfo(racePath).Length +
                    ",\"mode\":\"AC\",\"title\":\"INVALID LOCATION ID\",\"is_favorite\":true}]}";
                File.WriteAllText(FlightLogIndex.GetIndexPath(tmpDir), v1Json, Encoding.UTF8);

                FlightLogIndex upgraded = FlightLogIndex.LoadOrEmpty(tmpDir);
                bool upChanged = upgraded.SyncDirectory(tmpDir);
                if (!upChanged) throw new InvalidOperationException("Expected v1->v2 SyncDirectory upgrade to report changed=true.");
                List<FlightLogEntry> races = upgraded.Query(string.Empty, "RACE", false, false, "recent");
                if (races.Count != 1 || races[0].SessionId != "sess-race")
                    throw new InvalidOperationException("Expected AC_ClassicRace to index under Mode=RACE.");
                if (!races[0].IsFavorite)
                    throw new InvalidOperationException("Expected v1->v2 reindex to preserve IsFavorite=true.");
                if (string.Equals(races[0].Title, "INVALID LOCATION ID", StringComparison.OrdinalIgnoreCase) ||
                    races[0].Title.IndexOf("Stanton", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new InvalidOperationException("Expected INVALID LOCATION ID fallback to normalized Stanton title, got '" + races[0].Title + "'.");
                string v3Raw = File.ReadAllText(FlightLogIndex.GetIndexPath(tmpDir), Encoding.UTF8);
                if (v3Raw.IndexOf("apsil_flightlog/3", StringComparison.Ordinal) < 0)
                    throw new InvalidOperationException("Expected upgraded index schema apsil_flightlog/3.");

                // ReplaysView row height & offscreen paint smoke
                using (ApsilFonts fonts = new ApsilFonts())
                using (ReplaysView rv = new ReplaysView(fonts, "fr", false, false))
                {
                    rv.Size = new Size(920, 560);
                    rv.SetIndex(upgraded);
                    if (rv.RowHeightPx < 50)
                        throw new InvalidOperationException("Expected ReplaysView RowHeightPx >= 50, got " + rv.RowHeightPx);
                    using (Bitmap bmp = new Bitmap(rv.Width, rv.Height))
                        rv.DrawToBitmap(bmp, new Rectangle(Point.Empty, rv.Size));
                }
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private static void TestSparkbarControl()
        {
            using (ApsilFonts fonts = new ApsilFonts())
            using (SparkbarControl sb = new SparkbarControl())
            {
                sb.SetFonts(fonts);
                sb.Size = new Size(420, 48);
                sb.SetData(120.0, new List<SparkbarPin>
                {
                    new SparkbarPin { EventIndex = 0, RelSec = 10.0, Kind = "transition", Label = "Daymar" },
                    new SparkbarPin { EventIndex = 1, RelSec = 60.0, Kind = "combat", Label = "MISL" },
                    new SparkbarPin { EventIndex = 2, RelSec = 110.0, Kind = "bookmark", Label = "BM" }
                });
                sb.KindFilter = "combat";
                if (sb.VisiblePinCount != 1) throw new InvalidOperationException("Expected 1 visible pin under combat filter.");
                sb.KindFilter = "all";
                if (sb.VisiblePinCount != 3) throw new InvalidOperationException("Expected 3 visible pins under all filter.");

                int hitMid = sb.HitTestPin(new Point(sb.Width / 2, 18));
                if (hitMid != 1) throw new InvalidOperationException("Expected middle combat pin hit (index 1), got " + hitMid);

                using (Bitmap bmp = new Bitmap(sb.Width, sb.Height))
                    sb.DrawToBitmap(bmp, new Rectangle(Point.Empty, sb.Size));
            }
        }

        private static void TestSoloHudWingCompact4K()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_w2a_solo_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string cfgPath = Path.Combine(tmpDir, "solo_hud.local.json");
                SoloHudConfig cfg = new SoloHudConfig
                {
                    Enabled = true, PreviewMode = true, Format = SoloHudFormat.WingCompact,
                    PresetMode = SoloHudPresetMode.Auto, BlockScale = 1.0, AnchorNormX = 0.4, AnchorNormY = 0.85
                };
                SoloHudConfig.Save(cfgPath, cfg);
                SoloHudConfig loaded = SoloHudConfig.LoadOrDefault(cfgPath);
                if (loaded.Format != SoloHudFormat.WingCompact || Math.Abs(loaded.AnchorNormX.Value - 0.4) > 0.001)
                    throw new InvalidOperationException("SoloHudConfig 4K anchor/format persistence failed.");

                // Terrain alert evaluation
                if (!SoloHudLayer.EvaluateTerrainAlert(180.0, 260.0, 1.0, -20.0))
                    throw new InvalidOperationException("Expected ▲ TERRAIN alert on rapid under-hull closing below 600m.");
                if (SoloHudLayer.EvaluateTerrainAlert(900.0, 1100.0, 1.0, -20.0))
                    throw new InvalidOperationException("Must NOT fire terrain alert above 600m.");

                // Multi-resolution / 4K render across 1/2/4 shield faces + block zoom bounds
                Size[] screens = { new Size(1920, 1080), new Size(2560, 1440), new Size(3440, 1440), new Size(3840, 2160) };
                double[] blockScales = { 0.75, 1.0, 1.5 };
                int[] faceCounts = { 1, 2, 4 };

                using (SoloHudLayer layer = new SoloHudLayer(loaded, null, cfgPath))
                {
                    // Check resize/zoom clamping via IOverlayInteractiveLayer
                    layer.OnBlockZoomed(SoloHudLayer.DragBlockSoloHud, -1.0, new Rectangle(0, 0, 1920, 1080));
                    if (Math.Abs(layer.CurrentConfig.BlockScale - 0.75) > 0.001) throw new InvalidOperationException("BlockScale min clamp failed.");
                    layer.OnBlockZoomed(SoloHudLayer.DragBlockSoloHud, 2.0, new Rectangle(0, 0, 1920, 1080));
                    if (Math.Abs(layer.CurrentConfig.BlockScale - 1.50) > 0.001) throw new InvalidOperationException("BlockScale max clamp failed.");

                    for (int si = 0; si < screens.Length; si++)
                    {
                        Size sz = screens[si];
                        Rectangle area = new Rectangle(Point.Empty, sz);
                        float autoS = OverlayRenderContext.ComputeAutoScale(area);
                        using (Bitmap bmp = new Bitmap(sz.Width, sz.Height))
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            for (int bi = 0; bi < blockScales.Length; bi++)
                            {
                                SoloHudConfig c = loaded.Clone();
                                c.BlockScale = blockScales[bi];
                                c.PreviewMode = false;
                                c.Enabled = true;
                                layer.ApplyConfig(c);

                                for (int fi = 0; fi < faceCounts.Length; fi++)
                                {
                                    UnifiedTelemetryFrame f = SoloHudContextResolver.BuildPreviewFrame(SoloHudLens.Dogfight);
                                    f.Vehicle.ShieldFaces.Clear();
                                    for (int k = 0; k < faceCounts[fi]; k++) f.Vehicle.ShieldFaces.Add(0.75 - k * 0.12);

                                    OverlayRenderContext rctx = new OverlayRenderContext
                                    {
                                        ScreenBounds = area, HostOrigin = Point.Empty, FrameSize = sz,
                                        EffectiveScale = autoS, Frame = f, Language = "fr", Zones = new OverlayZoneRegistry()
                                    };
                                    layer.Render(g, rctx);
                                    Rectangle lb = layer.LastBoundsLocal;
                                    if (lb.IsEmpty || lb.Left < 0 || lb.Top < 0 || lb.Right > sz.Width || lb.Bottom > sz.Height)
                                        throw new InvalidOperationException("SoloHud out of bounds at " + sz + " bScale=" + blockScales[bi] + " bounds=" + lb);
                                }
                            }
                        }
                    }

                    // v0.7.8a: SquareLegacy & WingCompact across all 4 lenses at 1080p and 4K
                    SoloHudFormat[] formats = { SoloHudFormat.SquareLegacy, SoloHudFormat.WingCompact };
                    SoloHudLens[] lenses = { SoloHudLens.Dogfight, SoloHudLens.Racing, SoloHudLens.NavQuantum, SoloHudLens.FpsEva };
                    Size[] resSet = { new Size(1920, 1080), new Size(3840, 2160) };
                    for (int fi = 0; fi < formats.Length; fi++)
                    {
                        for (int li = 0; li < lenses.Length; li++)
                        {
                            SoloHudConfig fc = loaded.Clone();
                            fc.Format = formats[fi];
                            fc.PreviewMode = false;
                            fc.Enabled = true;
                            fc.BlockScale = 1.0;
                            layer.ApplyConfig(fc);
                            UnifiedTelemetryFrame lf = SoloHudContextResolver.BuildPreviewFrame(lenses[li]);
                            for (int ri = 0; ri < resSet.Length; ri++)
                            {
                                Size rsz = resSet[ri];
                                Rectangle rarea = new Rectangle(Point.Empty, rsz);
                                using (Bitmap bmp = new Bitmap(rsz.Width, rsz.Height))
                                using (Graphics g = Graphics.FromImage(bmp))
                                {
                                    layer.Render(g, new OverlayRenderContext
                                    {
                                        ScreenBounds = rarea, HostOrigin = Point.Empty, FrameSize = rsz,
                                        EffectiveScale = OverlayRenderContext.ComputeAutoScale(rarea), Frame = lf, Language = "fr", Zones = new OverlayZoneRegistry()
                                    });
                                    Rectangle lb = layer.LastBoundsLocal;
                                    if (lb.IsEmpty || lb.Left < 0 || lb.Top < 0 || lb.Right > rsz.Width || lb.Bottom > rsz.Height)
                                        throw new InvalidOperationException("SoloHud " + formats[fi] + "/" + lenses[li] + " out of bounds at " + rsz + ": " + lb);
                                }
                            }
                        }
                    }

                    // v0.7.11 (UX-013): unlocking overlay from CaptureView (AllowPreviewOnUnlock=false) keeps disabled SoloHud hidden;
                    // unlocking from SoloHudConfigView (AllowPreviewOnUnlock=true) shows draggable preview card.
                    SoloHudConfig offCfg = new SoloHudConfig { Enabled = false, PreviewMode = false, Format = SoloHudFormat.SquareLegacy };
                    layer.ApplyConfig(offCfg);
                    layer.LayoutUnlocked = false;
                    layer.AllowPreviewOnUnlock = false;
                    if (layer.IsVisible) throw new InvalidOperationException("Expected hidden layer when disabled and locked.");
                    layer.LayoutUnlocked = true;
                    if (layer.IsVisible) throw new InvalidOperationException("Expected disabled SoloHud to stay hidden on overlay unlock when AllowPreviewOnUnlock=false.");
                    using (Bitmap bmp = new Bitmap(1920, 1080))
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        layer.Render(g, new OverlayRenderContext
                        {
                            ScreenBounds = new Rectangle(0, 0, 1920, 1080), HostOrigin = Point.Empty, FrameSize = new Size(1920, 1080),
                            EffectiveScale = 1.0f, Frame = null, LayoutUnlocked = true, Language = "fr", Zones = new OverlayZoneRegistry()
                        });
                        if (!layer.LastBoundsLocal.IsEmpty)
                            throw new InvalidOperationException("Expected empty bounds when unlocked from CaptureView with SoloHud OFF.");
                    }
                    layer.AllowPreviewOnUnlock = true;
                    if (!layer.IsVisible) throw new InvalidOperationException("Expected visible preview card when LayoutUnlocked=true and AllowPreviewOnUnlock=true.");
                    using (Bitmap bmp = new Bitmap(1920, 1080))
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        layer.Render(g, new OverlayRenderContext
                        {
                            ScreenBounds = new Rectangle(0, 0, 1920, 1080), HostOrigin = Point.Empty, FrameSize = new Size(1920, 1080),
                            EffectiveScale = 1.0f, Frame = null, LayoutUnlocked = true, Language = "fr", Zones = new OverlayZoneRegistry()
                        });
                        if (layer.LastBoundsLocal.IsEmpty)
                            throw new InvalidOperationException("Expected non-empty bounds for unlocked SoloHud preview card.");
                    }
                    layer.AllowPreviewOnUnlock = false;
                    layer.LayoutUnlocked = false;

                    // Embedded UserControl smoke test + move HUD / layout sync API
                    using (SoloHudConfigView view = new SoloHudConfigView(loaded, "fr", true, cfgPath))
                    {
                        view.Size = new Size(760, 480);
                        view.SetMoveHud(true);
                        if (!view.IsMoveHudActive) throw new InvalidOperationException("Expected IsMoveHudActive=true after SetMoveHud(true).");
                        view.SetMoveHud(false);
                        if (view.IsMoveHudActive) throw new InvalidOperationException("Expected IsMoveHudActive=false after SetMoveHud(false).");
                        SoloHudConfig synced = loaded.Clone();
                        synced.AnchorNormX = 0.25;
                        synced.AnchorNormY = 0.72;
                        synced.BlockScale = 1.2;
                        view.SyncLayoutFromLayer(synced);
                        SoloHudConfig vc = view.CurrentConfig;
                        if (Math.Abs(vc.AnchorNormX.Value - 0.25) > 0.001 || Math.Abs(vc.BlockScale - 1.2) > 0.001)
                            throw new InvalidOperationException("SyncLayoutFromLayer did not propagate anchor/scale.");
                        using (Bitmap bmp = new Bitmap(view.Width, view.Height))
                            view.DrawToBitmap(bmp, new Rectangle(Point.Empty, view.Size));
                    }
                }
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }
    }
}

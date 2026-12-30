using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public static class V062OcrAndUxTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            string modelPath = Path.Combine(Path.Combine(repoRoot, "models"), "ocr_mini_cnn_v4.bin");

            ctx.Run("V062.ZeroBitmapBgraFastPathAndRightCrop", delegate()
            {
                if (!File.Exists(modelPath))
                {
                    throw new FileNotFoundException("Missing Mini-CNN binary.", modelPath);
                }
                using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                using (Bitmap bmp = SyntheticTestFixtures.CreateDisplayInfoBitmap())
                {
                    byte[] bgra = null;
                    bgra = BgraBitmapUtil.ExtractBgra(bmp, ref bgra);
                    int bitmapFallbackCalls = 0;
                    Func<Bitmap> lazyProv = delegate()
                    {
                        bitmapFallbackCalls++;
                        return BgraBitmapUtil.CreateBitmapFromBgra(bgra, bmp.Width, bmp.Height);
                    };

                    // Cold full-scan via BGRA buffer
                    DisplayInfoSnapshot s1 = engine.RecognizeSnapshot(bgra, bmp.Width, bmp.Height, lazyProv);
                    AssertTrue(s1 != null && s1.WorldPosM != null, "Cold BGRA snapshot WorldPosM != null");
                    AssertEqual("PLANET_FIXED", s1.WorldFrame, "Cold BGRA WorldFrame");
                    AssertNear(-811597.543805, s1.WorldPosM.X, 1.0, "Cold BGRA X");
                    AssertEqual(0, bitmapFallbackCalls, "Cold BGRA must NOT allocate fallback Bitmap");

                    // Steady-state fast-path via BGRA buffer (exercises right-side dynamic RowCropEndX)
                    for (int i = 0; i < 3; i++)
                    {
                        DisplayInfoSnapshot sn = engine.RecognizeSnapshot(bgra, bmp.Width, bmp.Height, lazyProv);
                        AssertTrue(sn != null && sn.WorldPosM != null, "Fast BGRA snapshot " + i + " WorldPosM != null");
                        AssertEqual("PLANET_FIXED", sn.WorldFrame, "Fast BGRA " + i + " WorldFrame");
                        AssertNear(-811597.543805, sn.WorldPosM.X, 1.0, "Fast BGRA " + i + " X");
                    }
                    AssertEqual(0, bitmapFallbackCalls, "Fast BGRA must NOT allocate fallback Bitmap");
                    AssertEqual(0L, engine.WinRtFallbacks, "Zero WinRT fallbacks on clean BGRA frames");
                }
            });

            ctx.Run("V062.GluedCamDirTemporalPriorDisambiguation", delegate()
            {
                // Ambiguous glued CamDir "-1234 5" -> candidates (-12, 34, 5) vs (-123, 4, 5)
                // Without prior, parser must stay conservative or pick cleanly.
                DisplayInfoParseContext priorA = new DisplayInfoParseContext();
                priorA.ExpectedCamDir = new Vec3(-12.0, 33.0, 5.0);
                DisplayInfoSnapshot snapA = DisplayInfoParser.ParseLines(
                    new string[] { "CamDir: -1234 5 FOV: 71 Focal: 3.00 FStop: 64.0" },
                    priorA);
                AssertTrue(snapA.CamDir != null, "Prior A CamDir != null");
                AssertNear(-12.0, snapA.CamDir.X, 0.01, "Prior A picks -12");
                AssertNear(34.0, snapA.CamDir.Y, 0.01, "Prior A picks 34");
                AssertNear(5.0, snapA.CamDir.Z, 0.01, "Prior A picks 5");

                DisplayInfoParseContext priorB = new DisplayInfoParseContext();
                priorB.ExpectedCamDir = new Vec3(-122.0, 4.0, 5.0);
                DisplayInfoSnapshot snapB = DisplayInfoParser.ParseLines(
                    new string[] { "CamDir: -1234 5 FOV: 71 Focal: 3.00 FStop: 64.0" },
                    priorB);
                AssertTrue(snapB.CamDir != null, "Prior B CamDir != null");
                AssertNear(-123.0, snapB.CamDir.X, 0.01, "Prior B picks -123");
                AssertNear(4.0, snapB.CamDir.Y, 0.01, "Prior B picks 4");
                AssertNear(5.0, snapB.CamDir.Z, 0.01, "Prior B picks 5");

                // Another classic glued pair: "29130" with prior pointing at (29, 130)
                DisplayInfoParseContext priorC = new DisplayInfoParseContext();
                priorC.ExpectedCamDir = new Vec3(24.0, 28.0, 129.0);
                DisplayInfoSnapshot snapC = DisplayInfoParser.ParseLines(
                    new string[] { "CamDir: 23 29130 FOV: 71" },
                    priorC);
                AssertTrue(snapC.CamDir != null, "Prior C CamDir != null");
                AssertNear(23.0, snapC.CamDir.X, 0.01, "Prior C X");
                AssertNear(29.0, snapC.CamDir.Y, 0.01, "Prior C Y");
                AssertNear(130.0, snapC.CamDir.Z, 0.01, "Prior C Z");
            });

            ctx.Run("V062.Sub100KmPlanetarySignFlipAndSingleAxisRepair", delegate()
            {
                PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5);
                bool rej;
                Vec3 pos, vel;
                double? spd;

                // Seed sub-100 km planet position (e.g. near Pole / Station at 12 km radius)
                filter.Apply("PLANET_FIXED", new Vec3(12000.0, -4500.0, 8200.0), "Daymar", 0.0, 50.0, 20.0, null, 1.0,
                    out rej, out pos, out vel, out spd);
                AssertTrue(!rej, "Baseline sub-100km accepted");

                // Build steady velocity over 2 frames (+3.3m per 33ms on X)
                filter.Apply("PLANET_FIXED", new Vec3(12003.3, -4500.0, 8200.0), "Daymar", 33.0, 100.0, 20.0, null, 1.0,
                    out rej, out pos, out vel, out spd);
                filter.Apply("PLANET_FIXED", new Vec3(12006.6, -4500.0, 8200.0), "Daymar", 66.0, 100.0, 20.0, null, 1.0,
                    out rej, out pos, out vel, out spd);
                AssertTrue(!rej, "Velocity baseline accepted");

                // Sub-100 km sign flip on Y (-4500 -> +4500) must be repaired!
                filter.Apply("PLANET_FIXED", new Vec3(12009.9, 4500.0, 8200.0), "Daymar", 99.0, 100.0, 20.0, null, 1.0,
                    out rej, out pos, out vel, out spd);
                AssertTrue(!rej, "Sub-100km sign flip repaired instead of rejected");
                AssertNear(-4500.0, pos.Y, 0.5, "Sign flip Y restored to -4500");
                AssertNear(12009.9, pos.X, 0.5, "Sign flip kept X");

                // Single-axis digit glitch on Z (8200 -> 18200, X/Y advancing normally) is rejected by Apply,
                // then kinematically repaired by TryRepairSingleAxisKinematic after same-frame alternate rescue fails.
                filter.Apply("PLANET_FIXED", new Vec3(12013.2, -4500.0, 18200.0), "Daymar", 132.0, 100.0, 20.0, null, 1.0,
                    out rej, out pos, out vel, out spd);
                AssertTrue(rej, "Single-axis glitch initially flagged by Apply so alternate rescue runs first");
                bool kinOk = filter.TryRepairSingleAxisKinematic(
                    "PLANET_FIXED",
                    new Vec3(12013.2, -4500.0, 18200.0),
                    "Daymar",
                    132.0,
                    100.0,
                    20.0,
                    null,
                    1.0,
                    out pos,
                    out vel,
                    out spd);
                AssertTrue(kinOk, "Single-axis glitch repaired kinematically");
                AssertNear(12013.2, pos.X, 0.5, "Kinematic repair kept X");
                AssertNear(-4500.0, pos.Y, 0.5, "Kinematic repair kept Y");
                AssertNear(8200.0, pos.Z, 1.5, "Kinematic repair replaced Z with predicted value");
            });

            ctx.Run("V062.AdaptiveEnvelopeAndUserCfgHelper", delegate()
            {
                // Adaptive envelopes across 1080p, 1440p, 4K, and 3440x1440 ultrawide
                Rectangle[] monitors = new Rectangle[]
                {
                    new Rectangle(0, 0, 1920, 1080),
                    new Rectangle(0, 0, 2560, 1440),
                    new Rectangle(0, 0, 3840, 2160),
                    new Rectangle(0, 0, 3440, 1440)
                };
                for (int i = 0; i < monitors.Length; i++)
                {
                    Rectangle m = monitors[i];
                    CaptureRegionConfig env = DisplayInfoRegionDetector.ComputeAdaptiveTopRightEnvelope(m);
                    AssertTrue(env.Width >= 520 && env.Width <= m.Width, "Envelope width valid for " + m.Width + "x" + m.Height);
                    AssertTrue(env.Height >= 340 && env.Height <= m.Height, "Envelope height valid for " + m.Width + "x" + m.Height);
                    AssertEqual(m.Right, env.X + env.Width, "Envelope right-aligned for " + m.Width + "x" + m.Height);
                    AssertEqual(m.Top, env.Y, "Envelope top-aligned for " + m.Width + "x" + m.Height);
                }

                // Ultrawide envelope must be strictly wider than default 1080p box (730 px) and bounded <= 46%
                CaptureRegionConfig uwEnv = DisplayInfoRegionDetector.ComputeAdaptiveTopRightEnvelope(new Rectangle(0, 0, 3440, 1440));
                AssertTrue(uwEnv.Width > 900 && uwEnv.Width <= 1500, "Ultrawide envelope balanced width: " + uwEnv.Width);
                AssertTrue(!DisplayInfoRegionDetector.IsOversizedForMonitor(uwEnv, new Rectangle(0, 0, 3440, 1440)), "Adaptive envelope not oversized");
                AssertTrue(DisplayInfoRegionDetector.IsDefault1080pRegion(new CaptureRegionConfig()), "Default region recognized as 1080p default");

                // Config round-trip for new v0.6.2 fields
                ClientConfig cfg = new ClientConfig();
                AssertTrue(cfg.Ocr.AutoManageRegion, "AutoManageRegion defaults true");
                AssertTrue(!cfg.Output.AutoRecordOnInGame, "AutoRecordOnInGame defaults false");
                cfg.Ocr.AutoManageRegion = false;
                cfg.Output.AutoRecordOnInGame = true;
                ClientConfig rt = ClientConfig.FromJsonObject(JsonUtil.ParseObject(JsonUtil.Serialize(cfg.ToJsonObject())));
                AssertTrue(!rt.Ocr.AutoManageRegion, "AutoManageRegion round-trip false");
                AssertTrue(rt.Output.AutoRecordOnInGame, "AutoRecordOnInGame round-trip true");

                // StarCitizenUserCfgHelper idempotent write/update in temp folder
                string tempDir = Path.Combine(Path.GetTempPath(), "apsil_v062_usercfg_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                try
                {
                    UserCfgInspection i0 = StarCitizenUserCfgHelper.InspectUserCfg(tempDir);
                    AssertEqual(UserCfgStatusKind.MissingFile, i0.Status, "Initially MissingFile");

                    // Seed custom user lines + low r_DisplayInfo + duplicate line
                    string cfgPath = Path.Combine(tempDir, "USER.cfg");
                    File.WriteAllLines(cfgPath, new string[]
                    {
                        "Con_Restricted = 0",
                        "r_DisplayInfo = 1",
                        "r_VSync = 0",
                        "r_DisplayInfo = 0"
                    });
                    UserCfgInspection i1 = StarCitizenUserCfgHelper.InspectUserCfg(tempDir);
                    AssertEqual(UserCfgStatusKind.ConfiguredLow, i1.Status, "Low r_DisplayInfo detected");

                    UserCfgInspection i2 = StarCitizenUserCfgHelper.ApplyDisplayInfoLevel(tempDir, 3);
                    AssertEqual(UserCfgStatusKind.ConfiguredOk, i2.Status, "After apply ConfiguredOk");
                    AssertTrue(i2.DisplayInfoLevel.HasValue && i2.DisplayInfoLevel.Value == 3, "Level == 3");

                    // Idempotent re-apply keeps custom lines and deduplicates r_DisplayInfo
                    UserCfgInspection i3 = StarCitizenUserCfgHelper.ApplyDisplayInfoLevel(tempDir, 3);
                    AssertEqual(UserCfgStatusKind.ConfiguredOk, i3.Status, "Idempotent ConfiguredOk");
                    string[] lines = File.ReadAllLines(cfgPath);
                    int diCount = 0;
                    bool keptCon = false;
                    bool keptVsync = false;
                    for (int k = 0; k < lines.Length; k++)
                    {
                        string l = lines[k].Trim();
                        if (l.StartsWith("r_DisplayInfo", StringComparison.OrdinalIgnoreCase)) diCount++;
                        if (l == "Con_Restricted = 0") keptCon = true;
                        if (l == "r_VSync = 0") keptVsync = true;
                    }
                    AssertEqual(1, diCount, "Exactly 1 r_DisplayInfo line after dedupe");
                    AssertTrue(keptCon && keptVsync, "Existing user lines preserved");
                }
                finally
                {
                    try { Directory.Delete(tempDir, true); } catch { }
                }
            });

            ctx.Run("V063.ContactMenuLeftTextIgnoredByAutoDetect", delegate()
            {
                // Render r_DisplayInfo on the right + a fake Contacts / Friends menu aligned on the exact same Y rows on the left
                Rectangle mon = new Rectangle(0, 0, 1920, 1080);
                Rectangle searchWin = DisplayInfoRegionDetector.ComputeSearchWindow(mon);
                using (Bitmap bmp = new Bitmap(searchWin.Width, searchWin.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    bmp.SetResolution(96f, 96f);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.FromArgb(255, 14, 18, 26));
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        using (Font font = new Font("Consolas", 9.0f, FontStyle.Regular, GraphicsUnit.Point))
                        using (SolidBrush fg = new SolidBrush(Color.FromArgb(255, 238, 244, 248)))
                        using (SolidBrush sh = new SolidBrush(Color.FromArgb(255, 0, 0, 0)))
                        using (StringFormat rightFmt = new StringFormat(StringFormatFlags.NoWrap))
                        {
                            rightFmt.Alignment = StringAlignment.Far;
                            string[] di = new string[]
                            {
                                "Client: skollatine Id: 204100509301",
                                "CamDir: 12 4 -90 FOV: 71 Focal: 3.00 FStop: 64.0",
                                "Zone: ANVL_Arrow_200000026128 Pos: 0.00m 5.50m 0.54m",
                                "Zone: OOC_Stanton_2a_Cellin Pos: 9.6769km -418.4509km 200.0951km",
                                "Zone: SolarSystem_2000000000001 Pos: -18987221.5104km -2709162.6305km 200.0951km",
                                "Zone: Root Pos: -18987221.5104km -2709162.6305km 200.0951km",
                                "FPS 120.0 [90..140], - 8.3ms [8.0ms]",
                                "Current player location : Stanton2",
                                "Planet:OOC_Stanton_2a_Cellin (Load Complete)",
                                "CamPos Planet Zone: 9676.901597 -418450.879080 200095.064397",
                                "Radius: 260000.000000 ElevationUnderCam: 1200.000000 Altitude 450.000000"
                            };
                            string[] contacts = new string[]
                            {
                                "CONTACTS ONLINE (14)",
                                "Friend_Alpha - In Menu",
                                "Friend_Beta - Stanton",
                                "Friend_Gamma - Arena Commander",
                                "Friend_Delta - Pyro",
                                "Friend_Epsilon - In Hangar",
                                "PARTY INVITES (2)",
                                "Org_Wingman - Online",
                                "Org_Lead - In Game",
                                "PENDING REQUESTS",
                                "Add Contact..."
                            };
                            for (int i = 0; i < di.Length; i++)
                            {
                                float y = 8.0f + i * 15.0f;
                                // Left-side Contacts UI at x=20 on the exact same Y rows
                                g.DrawString(contacts[i], font, fg, 20.0f, y);
                                // Right-aligned r_DisplayInfo block
                                RectangleF rcSh = new RectangleF(0, y + 1.0f, searchWin.Width - 6.0f, 15.0f);
                                RectangleF rcFg = new RectangleF(0, y, searchWin.Width - 7.0f, 15.0f);
                                g.DrawString(di[i], font, sh, rcSh, rightFmt);
                                g.DrawString(di[i], font, fg, rcFg, rightFmt);
                            }
                        }
                    }

                    using (WinRtDisplayInfoOcrEngine winRt = new WinRtDisplayInfoOcrEngine("en-US", true))
                    {
                        RegionDetectionResult res = DisplayInfoRegionDetector.DetectInBitmap(bmp, searchWin.X, searchWin.Y, mon, winRt);
                        AssertTrue(res != null && res.Success && res.Region != null, "AutoDetect succeeded despite left Contacts panel");
                        AssertTrue(res.Region.X > searchWin.X + 180, "Detected X ignored Contacts menu on left: X=" + res.Region.X + " searchX=" + searchWin.X);
                        AssertTrue(res.Region.Width <= (int)(mon.Width * 0.46), "Detected Width bounded <= 46%: W=" + res.Region.Width);
                        AssertTrue(res.Region.Height <= 260, "Detected Height tight around r_DisplayInfo: H=" + res.Region.Height);
                    }
                }
            });

            ctx.Run("V063.TallBoxFindsCamPosAndReportsTightBounds", delegate()
            {
                if (!File.Exists(modelPath))
                {
                    throw new FileNotFoundException("Missing Mini-CNN binary.", modelPath);
                }
                // Simulate the v0.6.2 oversized box (960x720, ~54 comb rows) with r_DisplayInfo in the top ~240px and empty/noise below
                string[] lines = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: 12 4 -90 FOV: 71 Focal: 3.00 FStop: 64.0",
                    "Zone: ANVL_Arrow_200000026128 Pos: 0.00m 5.50m 0.54m",
                    "Zone: planet Pos: 199.5000km 642.2000km 743.1000km",
                    "Zone: SolarSystem_2000000000001 Pos: 199.5000km 642.2000km 743.1000km",
                    "Zone: Root Pos: 199.5000km 642.2000km 743.1000km",
                    "FPS 120.0 [90..140], - 8.3ms [8.0ms]",
                    "Phys: 0.0ms Stall: 0.0ms Event: 0.0ms",
                    "RL: entities: 3500, tick: 0.12ms, MTSync: 0.15ms",
                    "Working Set (OS): 11.00 GiB Committed (OS): 18.00 GiB",
                    "Render: MT: 6.0ms RT: 4.0ms GPU: 5.0ms",
                    "Graphics Renderer : Vulkan (FSR AA)",
                    "VRAM(MB): 7000 / 23748",
                    "Current player location : Stanton1",
                    "Planet:planet (Load Complete)",
                    "CamPos Planet Zone: 199500.123456 642200.234567 743100.345678",
                    "Radius: 1000000.000000 ElevationUnderCam: 2050.000000 Altitude 120.000000"
                };

                const int pitch = 13;
                const int imgW = 960;
                const int imgH = 720;
                using (Bitmap bmp = new Bitmap(imgW, imgH, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    bmp.SetResolution(96f, 96f);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.FromArgb(255, 16, 22, 30));
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        using (Font font = new Font("Consolas", 8.5f, FontStyle.Regular, GraphicsUnit.Point))
                        using (SolidBrush fg = new SolidBrush(Color.FromArgb(255, 240, 244, 248)))
                        using (SolidBrush sh = new SolidBrush(Color.FromArgb(255, 0, 0, 0)))
                        using (StringFormat fmt = new StringFormat(StringFormatFlags.NoWrap))
                        {
                            fmt.Alignment = StringAlignment.Far;
                            fmt.LineAlignment = StringAlignment.Center;
                            for (int i = 0; i < lines.Length; i++)
                            {
                                float cy = 6.0f + i * pitch + pitch * 0.5f;
                                g.DrawString(lines[i], font, sh, new RectangleF(4.0f, cy - pitch * 0.5f + 1.0f, imgW - 8.0f, pitch), fmt);
                                g.DrawString(lines[i], font, fg, new RectangleF(4.0f, cy - pitch * 0.5f, imgW - 9.0f, pitch), fmt);
                            }
                        }
                    }

                    using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                    {
                        byte[] bgra = null;
                        bgra = BgraBitmapUtil.ExtractBgra(bmp, ref bgra);
                        DisplayInfoSnapshot snap = engine.RecognizeSnapshot(bgra, imgW, imgH, null);
                        AssertEqual("PLANET_FIXED", snap.WorldFrame, "Tall box MUST still find CamPos Planet Zone");
                        AssertTrue(snap.WorldPosM != null, "Tall box WorldPosM != null");
                        AssertNear(199500.123456, snap.WorldPosM.X, 2.0, "Tall box CamPos X");

                        OcrGridDiagnostic gd = engine.GetGridDiagnosticSnapshot();
                        AssertTrue(!gd.BottomEdgeTight, "Tall box with Radius at y~225 MUST NOT report BottomEdgeTight=true");
                        AssertTrue(!gd.LeftEdgeClipped, "Tall box right-aligned text MUST NOT report LeftEdgeClipped=true");
                        AssertTrue(gd.HasBottomAnchor, "Tall box HasBottomAnchor=true");
                        AssertTrue(gd.AnchorMaxBottomY > 180.0 && gd.AnchorMaxBottomY < 300.0,
                            "AnchorMaxBottomY should reflect real r_DisplayInfo bottom (~230px), got " + gd.AnchorMaxBottomY.ToString("F1", CultureInfo.InvariantCulture));
                        AssertTrue(gd.AnchorMinLeftPx > 250,
                            "AnchorMinLeftPx should reveal excess left margin (>250px), got " + gd.AnchorMinLeftPx);
                    }
                }
            });

            ctx.Run("V063.OversizedConfigAutoResetAndShrinkGuard", delegate()
            {
                Rectangle mon1080 = new Rectangle(0, 0, 1920, 1080);
                CaptureRegionConfig bloated = new CaptureRegionConfig();
                bloated.X = 650;
                bloated.Y = 0;
                bloated.Width = 1270;
                bloated.Height = 756; // 70% height from v0.6.2 runaway grow
                AssertTrue(DisplayInfoRegionDetector.IsOversizedForMonitor(bloated, mon1080), "Bloated 70% region flagged oversized");

                ClientConfig cfg = new ClientConfig();
                cfg.CaptureRegion = bloated;
                cfg.Ocr.AutoManageRegion = true;
                using (GdiRegionCaptureSource dummyCap = new GdiRegionCaptureSource())
                using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                using (DiagnosticMetricsSink metrics = new DiagnosticMetricsSink())
                using (TelemetryFusionEngine fusion = new TelemetryFusionEngine(cfg, dummyCap, engine, null, metrics, metrics))
                {
                    CaptureRegionConfig adjusted = null;
                    fusion.ConfigureAutoRegion(new Rectangle[] { mon1080 }, delegate(CaptureRegionConfig r) { adjusted = r; });
                    AssertTrue(adjusted != null, "ConfigureAutoRegion MUST reset bloated >50% saved region");
                    AssertTrue(adjusted.Width <= (int)(mon1080.Width * 0.44), "Reset width <= 44%: " + adjusted.Width);
                    AssertTrue(adjusted.Height <= (int)(mon1080.Height * 0.45), "Reset height <= 45%: " + adjusted.Height);
                }
            });

            ctx.Run("V063a.FrontendStateFreezesAutoResizeAndGrpcRespawnEventsMatch", delegate()
            {
                AssertTrue(TelemetryFusionEngine.IsMenuOrFrontendState("GAME_STATE_FRONT_END", "SC_Frontend", false),
                    "GAME_STATE_FRONT_END must freeze auto-resize");
                AssertTrue(TelemetryFusionEngine.IsMenuOrFrontendState("GAME_STATE_LOADING", "EA_FreeFlight", false),
                    "GAME_STATE_LOADING must freeze auto-resize");
                AssertTrue(TelemetryFusionEngine.IsMenuOrFrontendState("GAME_STATE_IN_GAME", "SC_Frontend", false),
                    "SC_Frontend game mode must freeze auto-resize");
                AssertTrue(TelemetryFusionEngine.IsMenuOrFrontendState("GAME_STATE_IN_GAME", "EA_FreeFlight", true),
                    "MenuOpen=true must freeze auto-resize");
                AssertTrue(!TelemetryFusionEngine.IsMenuOrFrontendState("GAME_STATE_IN_GAME", "EA_FreeFlight", false),
                    "IN_GAME FreeFlight must NOT be treated as menu/frontend");
                AssertTrue(!TelemetryFusionEngine.IsMenuOrFrontendState("GAME_STATE_IN_GAME", "EA_ClassicRace", false),
                    "IN_GAME ClassicRace must NOT be treated as menu/frontend");

                AssertTrue(TelemetryFusionEngine.IsTransitionRecalibrateEvent("GAME_EVENT_TYPE_ACTOR_RESPAWN"),
                    "gRPC ACTOR_RESPAWN event must trigger recalibration");
                AssertTrue(TelemetryFusionEngine.IsTransitionRecalibrateEvent("GAME_EVENT_TYPE_ACTOR_ENTER_SEAT"),
                    "gRPC ACTOR_ENTER_SEAT event must trigger recalibration");
                AssertTrue(TelemetryFusionEngine.IsTransitionRecalibrateEvent("GAME_EVENT_TYPE_ACTOR_LEAVE_SEAT"),
                    "gRPC ACTOR_LEAVE_SEAT event must trigger recalibration");
                AssertTrue(!TelemetryFusionEngine.IsTransitionRecalibrateEvent("COMBAT_EVENT_SHIELD_HIT"),
                    "Combat hit must NOT trigger recalibration");
            });

            ctx.Run("V063a.TruncatedLeftAnchorFlagsLeftEdgeClipped", delegate()
            {
                // Unit check on truncated prefixes seen in Screenshot 3 (466x309)
                AssertTrue(MiniCnnOcrEngine.IsTruncatedLeftAnchorRowText("Pos: -19023404.9289km -2613480.8266km 1920.23m"),
                    "Truncated Zone: Pos: km line must flag LeftEdgeClipped");
                AssertTrue(MiniCnnOcrEngine.IsTruncatedLeftAnchorRowText("ElevationUnderCam: 484.000000 Altitude 396329.281250"),
                    "Truncated Radius: ElevationUnderCam line must flag LeftEdgeClipped");
                AssertTrue(MiniCnnOcrEngine.IsTruncatedLeftAnchorRowText("Planet Zone: -488129.989735 515325.445247 1920.231019"),
                    "Truncated CamPos Planet Zone line must flag LeftEdgeClipped");
                AssertTrue(!MiniCnnOcrEngine.IsTruncatedLeftAnchorRowText("Radius: 313000.000000 ElevationUnderCam: 484.000000 Altitude 396329.281250"),
                    "Complete Radius line must NOT flag truncated left");
                AssertTrue(!MiniCnnOcrEngine.IsTruncatedLeftAnchorRowText("Zone: Root Pos: -19023404.9289km -2613480.8266km 1920.23m"),
                    "Complete Zone line must NOT flag truncated left");
                AssertTrue(!MiniCnnOcrEngine.IsTruncatedLeftAnchorRowText("CamPos Planet Zone: -488129.989735 515325.445247 1920.231019"),
                    "Complete CamPos line must NOT flag truncated left");

                // End-to-end check on narrow 466x309 bitmap clipping left edge of r_DisplayInfo
                if (!File.Exists(modelPath))
                {
                    throw new FileNotFoundException("Missing Mini-CNN binary.", modelPath);
                }
                string[] clippedLines = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: -3 0 9 FOV: 71 Focal: 3.00 FStop: 64.0",
                    "Zone: ANVL_Arrow_200000314640 Pos: 0.00m 5.50m 0.54m",
                    "Zone: stanton2c Pos: -488.1300km 515.3254km 1920.23m",
                    "Pos: -19023404.9289km -2613480.8266km 1920.23m",
                    "Zone: Root Pos: -19023404.9289km -2613480.8266km 1920.23m",
                    "Current player location : Stanton2c",
                    "Planet:stanton2c (Load Complete)",
                    "CamPos Planet Zone: -488129.989735 515325.445247 1920.231019",
                    "ElevationUnderCam: 484.000000 Altitude 396329.281250"
                };
                using (Bitmap bmp = new Bitmap(466, 309, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    bmp.SetResolution(96f, 96f);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.FromArgb(255, 16, 22, 30));
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        using (Font font = new Font("Consolas", 8.5f, FontStyle.Regular, GraphicsUnit.Point))
                        using (SolidBrush fg = new SolidBrush(Color.FromArgb(255, 240, 244, 248)))
                        using (SolidBrush sh = new SolidBrush(Color.FromArgb(255, 0, 0, 0)))
                        using (StringFormat fmt = new StringFormat(StringFormatFlags.NoWrap))
                        {
                            fmt.Alignment = StringAlignment.Far;
                            fmt.LineAlignment = StringAlignment.Center;
                            for (int i = 0; i < clippedLines.Length; i++)
                            {
                                float cy = 8.0f + i * 14.0f + 7.0f;
                                g.DrawString(clippedLines[i], font, sh, new RectangleF(0.0f, cy - 7.0f + 1.0f, 462.0f, 14.0f), fmt);
                                g.DrawString(clippedLines[i], font, fg, new RectangleF(0.0f, cy - 7.0f, 461.0f, 14.0f), fmt);
                            }
                        }
                    }
                    using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                    {
                        byte[] bgra = null;
                        bgra = BgraBitmapUtil.ExtractBgra(bmp, ref bgra);
                        engine.RecognizeSnapshot(bgra, bmp.Width, bmp.Height, null);
                        OcrGridDiagnostic gd = engine.GetGridDiagnosticSnapshot();
                        AssertTrue(gd.LeftEdgeClipped, "Narrow 466x309 clipped image MUST set LeftEdgeClipped=true");
                    }
                }
            });

            ctx.Run("V063a.ClassicRaceCamDirRecoveredWhenFovStriken", delegate()
            {
                // Race HUD "LAP 2 / 4" strikes out FOV / Focal / FStop
                DisplayInfoSnapshot s1 = DisplayInfoParser.ParseLines(new string[]
                {
                    "CamDir: -69 -68 167 ___ 71"
                });
                AssertTrue(s1.CamDir != null, "CamDir recovered without FOV token");
                AssertNear(-69.0, s1.CamDir.X, 0.01, "s1 X");
                AssertNear(-68.0, s1.CamDir.Y, 0.01, "s1 Y");
                AssertNear(167.0, s1.CamDir.Z, 0.01, "s1 Z");

                DisplayInfoSnapshot s2 = DisplayInfoParser.ParseLines(new string[]
                {
                    "CamDir: -93 22 92"
                });
                AssertTrue(s2.CamDir != null, "CamDir recovered when line truncated after angles");
                AssertNear(-93.0, s2.CamDir.X, 0.01, "s2 X");
                AssertNear(22.0, s2.CamDir.Y, 0.01, "s2 Y");
                AssertNear(92.0, s2.CamDir.Z, 0.01, "s2 Z");

                DisplayInfoParseContext prior = new DisplayInfoParseContext();
                prior.ExpectedCamDir = new Vec3(-68.0, -67.0, 166.0);
                DisplayInfoSnapshot s3 = DisplayInfoParser.ParseLines(new string[]
                {
                    "CamDir: -69-68 167"
                }, prior);
                AssertTrue(s3.CamDir != null, "Glued CamDir without FOV recovered with prior");
                AssertNear(-69.0, s3.CamDir.X, 0.01, "s3 X");
                AssertNear(-68.0, s3.CamDir.Y, 0.01, "s3 Y");
                AssertNear(167.0, s3.CamDir.Z, 0.01, "s3 Z");

                // Ambiguous 2-token line without prior MUST remain null
                DisplayInfoSnapshot amb = DisplayInfoParser.ParseLines(new string[]
                {
                    "CamDir: 513-82"
                });
                AssertTrue(amb.CamDir == null, "Ambiguous CamDir without prior MUST remain null");
            });

            ctx.Run("V063a.FastPathCamPosFailureFallsBackToPlanetCoarseAndAntiBlipGuard", delegate()
            {
                if (!File.Exists(modelPath))
                {
                    throw new FileNotFoundException("Missing Mini-CNN binary.", modelPath);
                }

                string[] frame1Lines = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: -93 22 92 FOV: 71 Focal: 3.00 FStop: 64.0",
                    "Zone: AEGS_Gladius_200000140808 Pos: -0.01m 8.26m 0.31m",
                    "Zone: OOC_Stanton_4b_Clio Pos: -328.1102km -77.4730km -14.4272km",
                    "Zone: SolarSystem_200000000580 Pos: 22476400.1103km 37090942.6014km -14.4272km",
                    "Zone: Root Pos: 22476400.1103km 37090942.6014km -14.4272km",
                    "FPS 115.3 [73..125], - 8.7ms [8.5ms]",
                    "Phys: 0.0ms Stall: 0.0ms Event: 0.0ms",
                    "RL: entities: 60479, tick: 0.06ms, MTSync: 0.47ms",
                    "Working Set (OS): 10.36 GiB Committed (OS): 19.72 GiB",
                    "Render: MT: 8.6ms RT: 6.6ms GPU: 8.1ms",
                    "Graphics Renderer : Vulkan (FSR AA)",
                    "VRAM(MB): 8502 / 23748",
                    "Current player location : Stanton4b",
                    "Planet:OOC_Stanton_4b_Clio (Load Complete)",
                    "CamPos Planet Zone: -328110.176853 -77472.972549 -14427.170282",
                    "Radius: 337170.000000 ElevationUnderCam: 227.906250 Altitude 43.189163"
                };
                string[] frame2Lines = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: -93 22 92 FOV: 71 Focal: 3.00 FStop: 64.0",
                    "Zone: AEGS_Gladius_200000140808 Pos: -0.01m 8.26m 0.31m",
                    "Zone: OOC_Stanton_4b_Clio Pos: -328.1102km -77.4730km -14.4272km",
                    "Zone: SolarSystem_200000000580 Pos: 22476400.1103km 37090942.6014km -14.4272km",
                    "Zone: Root Pos: 22476400.1103km 37090942.6014km -14.4272km",
                    "FPS 115.3 [73..125], - 8.7ms [8.5ms]",
                    "Phys: 0.0ms Stall: 0.0ms Event: 0.0ms",
                    "RL: entities: 60479, tick: 0.06ms, MTSync: 0.47ms",
                    "Working Set (OS): 10.36 GiB Committed (OS): 19.72 GiB",
                    "Render: MT: 8.6ms RT: 6.6ms GPU: 8.1ms",
                    "Graphics Renderer : Vulkan (FSR AA)",
                    "VRAM(MB): 8502 / 23748",
                    "Current player location : Stanton4b",
                    "Planet:OOC_Stanton_4b_Clio (Load Complete)",
                    "CamPos Planet Zone: ###### ###### ######",
                    "Radius: 337170.000000 ElevationUnderCam: 227.906250 Altitude 43.189163"
                };

                using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                {
                    byte[] bgra = null;
                    using (Bitmap bmp1 = RenderDisplayInfoBlock(frame1Lines, 646, 361))
                    {
                        bgra = BgraBitmapUtil.ExtractBgra(bmp1, ref bgra);
                        DisplayInfoSnapshot s1 = engine.RecognizeSnapshot(bgra, bmp1.Width, bmp1.Height, null);
                        AssertEqual("PLANET_FIXED", s1.WorldFrame, "Frame 1 must lock PLANET_FIXED");
                        AssertTrue(s1.WorldPosM != null, "Frame 1 WorldPosM != null");
                        AssertNear(-328110.18, s1.WorldPosM.X, 2.0, "Frame 1 CamPos X");
                        AssertNear(-77472.97, s1.WorldPosM.Y, 2.0, "Frame 1 CamPos Y");
                        AssertNear(-14427.17, s1.WorldPosM.Z, 2.0, "Frame 1 CamPos Z");
                    }

                    using (Bitmap bmp2 = RenderDisplayInfoBlock(frame2Lines, 646, 361))
                    {
                        bgra = BgraBitmapUtil.ExtractBgra(bmp2, ref bgra);
                        DisplayInfoSnapshot s2 = engine.RecognizeSnapshot(bgra, bmp2.Width, bmp2.Height, null);
                        AssertEqual("PLANET_COARSE", s2.WorldFrame, "Frame 2 fast-path CamPos failure must fall back to PLANET_COARSE (not ROOT/SOLAR_SYSTEM)");
                        AssertTrue(s2.WorldPosM != null, "Frame 2 WorldPosM != null");
                        AssertNear(-328110.2, s2.WorldPosM.X, 5.0, "Frame 2 PlanetCoarse X");
                    }
                }

                // Part B: TelemetryFusionEngine anti-blip guard
                AssertTrue(TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 1000.0, 1100.0, "ROOT", "OOC_Stanton_4b_Clio", 337170.0, "QT_IDLE"),
                    "Should hold PLANET_FIXED on 100ms ROOT blip with planet+radius");
                AssertTrue(TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_COARSE", 1000.0, 1450.0, "SOLAR_SYSTEM", "OOC_Stanton_4b_Clio", 337170.0, null),
                    "Should hold PLANET_COARSE at 450ms boundary on SOLAR_SYSTEM blip");
                AssertTrue(!TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 1000.0, 1451.0, "ROOT", "OOC_Stanton_4b_Clio", 337170.0, "QT_IDLE"),
                    "Must NOT hold after 450ms");
                AssertTrue(TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 1000.0, 1100.0, "ROOT", "OOC_Stanton_4b_Clio", null, "QT_IDLE"),
                    "v0.6.5: Should hold without RadiusM when Planet remains valid");
                AssertTrue(!TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 1000.0, 1100.0, "ROOT", "OOC_Stanton_4b_Clio", 500.0, "QT_IDLE"),
                    "Must NOT hold when RadiusM <= 1000");
                AssertTrue(!TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 1000.0, 1100.0, "ROOT", "No Current Planet", 337170.0, "QT_IDLE"),
                    "Must NOT hold when Planet is 'No Current Planet'");
                AssertTrue(!TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 1000.0, 1100.0, "ROOT", null, 337170.0, "QT_IDLE"),
                    "Must NOT hold without Planet");
                AssertTrue(!TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 1000.0, 1100.0, "ROOT", "OOC_Stanton_4b_Clio", 337170.0, "QUANTUM_TRAVEL_ACTIVE"),
                    "Must NOT hold during QUANTUM_TRAVEL_ACTIVE");
                AssertTrue(!TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 1000.0, 1100.0, "PLANET_FIXED", "OOC_Stanton_4b_Clio", 337170.0, "QT_IDLE"),
                    "Must NOT hold when OCR frame is already PLANET_FIXED");
            });

            ctx.Run("V065.RowRateSplittingAndFrameDiffSkipStaticRows", delegate()
            {
                if (!File.Exists(modelPath))
                {
                    throw new FileNotFoundException("Missing Mini-CNN binary.", modelPath);
                }

                string[] linesA = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: -93 22 92 FOV: 71 Focal: 3.00 FStop: 64.0",
                    "Zone: AEGS_Gladius_200000140808 Pos: -0.01m 8.26m 0.31m",
                    "Zone: OOC_Stanton_4b_Clio Pos: -328.1102km -77.4730km -14.4272km",
                    "Zone: SolarSystem_200000000580 Pos: 22476400.1103km 37090942.6014km -14.4272km",
                    "Zone: Root Pos: 22476400.1103km 37090942.6014km -14.4272km",
                    "FPS 115.3 [73..125], - 8.7ms [8.5ms]",
                    "Phys: 0.0ms Stall: 0.0ms Event: 0.0ms",
                    "RL: entities: 60479, tick: 0.06ms, MTSync: 0.47ms",
                    "Working Set (OS): 10.36 GiB Committed (OS): 19.72 GiB",
                    "Render: MT: 8.6ms RT: 6.6ms GPU: 8.1ms",
                    "Graphics Renderer : Vulkan (FSR AA)",
                    "VRAM(MB): 8502 / 23748",
                    "Current player location : Stanton4b",
                    "Planet:OOC_Stanton_4b_Clio (Load Complete)",
                    "CamPos Planet Zone: -328110.176853 -77472.972549 -14427.170282",
                    "Radius: 337170.000000 ElevationUnderCam: 227.906250 Altitude 43.189163"
                };
                string[] linesB = (string[])linesA.Clone();
                linesB[2] = "Zone: AEGS_Gladius_200000140808 Pos: 4.50m 12.10m 1.80m";

                using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                {
                    byte[] bgra = null;
                    using (Bitmap bmpA = RenderDisplayInfoBlock(linesA, 646, 361))
                    {
                        bgra = BgraBitmapUtil.ExtractBgra(bmpA, ref bgra);
                        // Frame 1: full scan seeds row caches
                        DisplayInfoSnapshot s1 = engine.RecognizeSnapshot(bgra, bmpA.Width, bmpA.Height, null);
                        AssertEqual("PLANET_FIXED", s1.WorldFrame, "s1 WorldFrame");
                        AssertTrue(s1.ShipLocalPosM != null, "s1 ShipLocalPosM != null");

                        // Frame 2: identical bitmap MUST skip static rows via rate splitting + FrameDiff
                        DisplayInfoSnapshot s2 = engine.RecognizeSnapshot(bgra, bmpA.Width, bmpA.Height, null);
                        AssertTrue(engine.FastRowSkips >= 2, "Expected >= 2 skipped static rows on identical fast-path frame, got " + engine.FastRowSkips);
                        AssertTrue(s2.WorldPosM != null && s2.CamDir != null && s2.RadiusM.HasValue && s2.SolarPosM != null,
                            "All telemetry fields preserved while skipping static rows");
                    }

                    using (Bitmap bmpB = RenderDisplayInfoBlock(linesB, 646, 361))
                    {
                        bgra = BgraBitmapUtil.ExtractBgra(bmpB, ref bgra);
                        // Frame 3: ship local row pixel change MUST bust luminance FrameDiff and refresh immediately
                        DisplayInfoSnapshot s3 = engine.RecognizeSnapshot(bgra, bmpB.Width, bmpB.Height, null);
                        AssertTrue(s3.ShipLocalPosM != null, "s3 ShipLocalPosM != null");
                        AssertNear(4.50, s3.ShipLocalPosM.X, 0.25, "s3 ShipLocal X refreshed immediately on pixel change");
                        AssertNear(12.10, s3.ShipLocalPosM.Y, 0.25, "s3 ShipLocal Y refreshed immediately on pixel change");
                    }
                }
            });

            ctx.Run("V065.AdaptiveCaptureHzMenuAndEmptyOcrBackoff", delegate()
            {
                AssertEqual(2, TelemetryFusionEngine.ComputeEffectiveCaptureHz(30, false, true, false, 0),
                    "Menu/Frontend must throttle to 2 Hz");
                AssertEqual(1, TelemetryFusionEngine.ComputeEffectiveCaptureHz(1, false, true, false, 0),
                    "Menu/Frontend must not raise baseTargetHz=1");
                AssertEqual(4, TelemetryFusionEngine.ComputeEffectiveCaptureHz(30, false, false, false, 3),
                    "3 consecutive empty OCR frames must back off to 4 Hz");
                AssertEqual(4, TelemetryFusionEngine.ComputeEffectiveCaptureHz(30, false, false, true, 1),
                    "locomotion==NONE with 1 empty frame must back off to 4 Hz");
                AssertEqual(30, TelemetryFusionEngine.ComputeEffectiveCaptureHz(30, false, false, true, 0),
                    "locomotion==NONE with usable OCR stays at full Hz");
                AssertEqual(30, TelemetryFusionEngine.ComputeEffectiveCaptureHz(30, false, false, false, 2),
                    "2 transient empty frames in gameplay keep full Hz");
                AssertEqual(60, TelemetryFusionEngine.ComputeEffectiveCaptureHz(30, true, false, false, 0),
                    "Oversampling doubles Hz up to 60 in normal gameplay");
            });

            ctx.Run("V065.AntiBlipWithoutRadiusAndAutoGrowPitchCap", delegate()
            {
                AssertTrue(TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 5000.0, 5400.0, "ROOT", "OOC_Stanton_2a_Cellin", null, null),
                    "400ms ROOT blip with valid Planet and null RadiusM must hold");
                AssertTrue(!TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 5000.0, 5460.0, "ROOT", "OOC_Stanton_2a_Cellin", null, null),
                    "460ms blip must NOT hold");
                AssertTrue(!TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 5000.0, 5100.0, "SOLAR_SYSTEM", "No Current Planet", null, null),
                    "'No Current Planet' must NOT hold");
                AssertTrue(!TelemetryFusionEngine.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 5000.0, 5100.0, "ROOT", "OOC_Stanton_2a_Cellin", 500.0, null),
                    "Radius <= 1000 must NOT hold");

                int cap1080 = TelemetryFusionEngine.ComputeMaxAutoGrowWidth(1920, 13.0);
                int cap1440 = TelemetryFusionEngine.ComputeMaxAutoGrowWidth(2560, 16.0);
                int cap4k = TelemetryFusionEngine.ComputeMaxAutoGrowWidth(3840, 24.0);
                AssertEqual(702, cap1080, "1080p pitch=13 auto-grow cap");
                AssertEqual(864, cap1440, "1440p pitch=16 auto-grow cap");
                AssertEqual(1296, cap4k, "4K pitch=24 auto-grow cap");
            });

            ctx.Run("V065a.TopOnlyAutoDetectNeverShrinksTo275AndBgGuardBlocksShrink", delegate()
            {
                string[] topOnlyPuLines = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: -7 0 -23 FOV: 71 Focal: 3.00 FStop: 64.0",
                    "Zone: OOC_Stanton_2a_Cellin Pos: 13.7481km -418.7390km 199.5654km",
                    "Zone: SolarSystem_200000000001 Pos: -18987219.4462km -2708860.9207km 199.5654km",
                    "Zone: Root Pos: -18987219.4462km -2708860.9207km 199.5654km",
                    "FPS 215.5 [137..248], - 4.7ms [4.6ms]",
                    "Session: 04ae36c3-21b8-7547-9494-56a049d89b62",
                    "ShardId: pub_euw1b_sc_alpha_500_13459838_glow_270",
                    "Server FPS 30.0 [30.0..30.0] - 33.3ms [33.3..33.3], Hitches: 0",
                    "Net: ping 20.5ms, loss 0.0% BwIn 1.951Mbps, BwOut 500.798kbps"
                };

                Rectangle mon1080 = new Rectangle(0, 0, 1920, 1080);
                Rectangle sw1080 = DisplayInfoRegionDetector.ComputeSearchWindow(mon1080);
                using (WinRtDisplayInfoOcrEngine engine = new WinRtDisplayInfoOcrEngine("en-US", true))
                using (Bitmap topBmp = RenderDisplayInfoBlock(topOnlyPuLines, sw1080.Width, sw1080.Height))
                {
                    RegionDetectionResult topRes = DisplayInfoRegionDetector.DetectInBitmap(
                        topBmp, sw1080.X, sw1080.Y, mon1080, engine);
                    AssertTrue(topRes.Success, "Top-only PU auto-detect must succeed: " + topRes.Message);
                    AssertTrue(!topRes.HasBottomPlanetBlock, "Top-only PU should report HasBottomPlanetBlock=false");
                    AssertTrue(topRes.Region.Height >= 350, "Top-only PU must reserve full height >= 350px on 1080p, got " + topRes.Region.Height);
                }

                CaptureRegionConfig curFull = new CaptureRegionConfig();
                curFull.X = 1274;
                curFull.Y = 0;
                curFull.Width = 646;
                curFull.Height = 361;

                RegionDetectionResult badTopOnly = new RegionDetectionResult();
                badTopOnly.Success = true;
                badTopOnly.HasBottomPlanetBlock = false;
                badTopOnly.Region = new CaptureRegionConfig();
                badTopOnly.Region.X = 1297;
                badTopOnly.Region.Y = 0;
                badTopOnly.Region.Width = 623;
                badTopOnly.Region.Height = 275;

                CaptureRegionConfig safeReg;
                bool acceptWithAnchor = TelemetryFusionEngine.ShouldAcceptBackgroundRegion(curFull, badTopOnly, true, false, out safeReg);
                AssertTrue(!acceptWithAnchor, "BG guard must reject top-only WinRT result when current box already has bottom anchor");

                bool acceptWithoutAnchor = TelemetryFusionEngine.ShouldAcceptBackgroundRegion(curFull, badTopOnly, false, false, out safeReg);
                AssertTrue(!acceptWithoutAnchor || safeReg.Height >= curFull.Height,
                    "BG guard must never shrink height on a top-only detection even without bottom anchor");
                AssertTrue(!acceptWithoutAnchor || safeReg.Width >= curFull.Width,
                    "BG guard must never shrink width on a top-only detection even without bottom anchor");
            });

            ctx.Run("V065a.RaceHudBarAndOnFootGluedCamDirParsing", delegate()
            {
                // 1. Underscore separator + FDUI
                DisplayInfoSnapshot s1 = DisplayInfoParser.ParseLines(new string[] { "CamDir:_65 -0 2_FDUI_71" });
                AssertTrue(s1.CamDir != null, "s1 CamDir parsed");
                AssertNear(65.0, s1.CamDir.X, 0.01, "s1 X");
                AssertNear(0.0, s1.CamDir.Y, 0.01, "s1 Y");
                AssertNear(2.0, s1.CamDir.Z, 0.01, "s1 Z");

                // 2. Glued 3-digit pair with prior
                DisplayInfoParseContext ctx2 = new DisplayInfoParseContext();
                ctx2.ExpectedCamDir = new Vec3(-70.0, 9.0, 12.0);
                DisplayInfoSnapshot s2 = DisplayInfoParser.ParseLines(new string[] { "CamDir: -71 913_ FDU: 71" }, ctx2);
                AssertTrue(s2.CamDir != null, "s2 CamDir parsed");
                AssertNear(-71.0, s2.CamDir.X, 0.01, "s2 X");
                AssertNear(9.0, s2.CamDir.Y, 0.01, "s2 Y");
                AssertNear(13.0, s2.CamDir.Z, 0.01, "s2 Z");

                // 3. Glued 5-digit negative pair (-13104 -> -13, 104)
                DisplayInfoParseContext ctx3 = new DisplayInfoParseContext();
                ctx3.ExpectedCamDir = new Vec3(98.0, -12.0, 103.0);
                DisplayInfoSnapshot s3 = DisplayInfoParser.ParseLines(new string[] { "CamDir:_98 -13104_FDUI 71" }, ctx3);
                AssertTrue(s3.CamDir != null, "s3 CamDir parsed");
                AssertNear(98.0, s3.CamDir.X, 0.01, "s3 X");
                AssertNear(-13.0, s3.CamDir.Y, 0.01, "s3 Y");
                AssertNear(104.0, s3.CamDir.Z, 0.01, "s3 Z");

                // 4. Race bar 'C' replacing minus (-2C10 -> -2, -10)
                DisplayInfoSnapshot s4 = DisplayInfoParser.ParseLines(new string[] { "CamDir: 65 -2C10_FDVI" });
                AssertTrue(s4.CamDir != null, "s4 CamDir parsed");
                AssertNear(65.0, s4.CamDir.X, 0.01, "s4 X");
                AssertNear(-2.0, s4.CamDir.Y, 0.01, "s4 Y");
                AssertNear(-10.0, s4.CamDir.Z, 0.01, "s4 Z");

                // 5. Underscore between y and z
                DisplayInfoSnapshot s5 = DisplayInfoParser.ParseLines(new string[] { "CamDir:119 2_109_FDU:71" });
                AssertTrue(s5.CamDir != null, "s5 CamDir parsed");
                AssertNear(119.0, s5.CamDir.X, 0.01, "s5 X");
                AssertNear(2.0, s5.CamDir.Y, 0.01, "s5 Y");
                AssertNear(109.0, s5.CamDir.Z, 0.01, "s5 Z");

                // 6. Glyph confusion S->5
                DisplayInfoSnapshot s6 = DisplayInfoParser.ParseLines(new string[] { "CamDir: 4 S6 73 FOV: 63" });
                AssertTrue(s6.CamDir != null, "s6 CamDir parsed");
                AssertNear(4.0, s6.CamDir.X, 0.01, "s6 X");
                AssertNear(56.0, s6.CamDir.Y, 0.01, "s6 Y");
                AssertNear(73.0, s6.CamDir.Z, 0.01, "s6 Z");

                // 7. On-foot zero-roll glued pitch+0 with space before yaw
                DisplayInfoSnapshot s7 = DisplayInfoParser.ParseLines(new string[] { "CamDir:-70 -23 FOV: 71" });
                AssertTrue(s7.CamDir != null, "s7 CamDir parsed");
                AssertNear(-7.0, s7.CamDir.X, 0.01, "s7 X");
                AssertNear(0.0, s7.CamDir.Y, 0.01, "s7 Y");
                AssertNear(-23.0, s7.CamDir.Z, 0.01, "s7 Z");

                DisplayInfoSnapshot s8 = DisplayInfoParser.ParseLines(new string[] { "CamDir:-80 17 FOV: 71" });
                AssertTrue(s8.CamDir != null, "s8 CamDir parsed");
                AssertNear(-8.0, s8.CamDir.X, 0.01, "s8 X");
                AssertNear(0.0, s8.CamDir.Y, 0.01, "s8 Y");
                AssertNear(17.0, s8.CamDir.Z, 0.01, "s8 Z");

                // 8. Fully glued single token with prior
                DisplayInfoParseContext ctx9 = new DisplayInfoParseContext();
                ctx9.ExpectedCamDir = new Vec3(-8.0, 0.0, 17.0);
                DisplayInfoSnapshot s9 = DisplayInfoParser.ParseLines(new string[] { "CamDir:-8017 FOV: 71" }, ctx9);
                AssertTrue(s9.CamDir != null, "s9 CamDir parsed");
                AssertNear(-8.0, s9.CamDir.X, 0.01, "s9 X");
                AssertNear(0.0, s9.CamDir.Y, 0.01, "s9 Y");
                AssertNear(17.0, s9.CamDir.Z, 0.01, "s9 Z");

                // Negative control: noise without CamDir must return null
                DisplayInfoSnapshot sNeg = DisplayInfoParser.ParseLines(new string[] { "FPS 215.5 [137..248], - 4.7ms [4.6ms]", "ShardId: pub_euw1b_sc_alpha_500" });
                AssertTrue(sNeg.CamDir == null, "Noise without CamDir must NOT parse CamDir");

                // v0.6.5a regression 1: "Focal4 8-00" must never match as a CamDir header
                DisplayInfoSnapshot sFocal = DisplayInfoParser.ParseLines(new string[] { "CamDir:C10711103_FODKs71 Focal4 8-00trStog: 64.0" });
                AssertTrue(sFocal.CamDir == null, "Focal4 8-00 must NOT match as CamDir [4, 8, 0]");

                // v0.6.5a regression 2: out-of-range single split must be rejected when far from temporal prior
                DisplayInfoParseContext ctxBad = new DisplayInfoParseContext();
                ctxBad.ExpectedCamDir = new Vec3(-93.0, 13.0, 92.0);
                DisplayInfoSnapshot sBadSplit = DisplayInfoParser.ParseLines(new string[] { "CamDir: -93 -902 CDVI._66 FIocal4 800 rStop: 64.0" }, ctxBad);
                AssertTrue(sBadSplit.CamDir == null, "Divergent split [-93, -90, 2] vs prior [-93, 13, 92] must be rejected");
            });
        }

        private static Bitmap RenderDisplayInfoBlock(string[] lines, int width, int height)
        {
            Bitmap bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            bmp.SetResolution(96f, 96f);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(255, 16, 22, 30));
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (Font font = new Font("Consolas", 8.5f, FontStyle.Regular, GraphicsUnit.Point))
                using (SolidBrush fg = new SolidBrush(Color.FromArgb(255, 240, 244, 248)))
                using (SolidBrush sh = new SolidBrush(Color.FromArgb(255, 0, 0, 0)))
                using (StringFormat fmt = new StringFormat(StringFormatFlags.NoWrap))
                {
                    fmt.Alignment = StringAlignment.Far;
                    fmt.LineAlignment = StringAlignment.Center;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        float cy = 8.0f + i * 14.0f + 7.0f;
                        g.DrawString(lines[i], font, sh, new RectangleF(0.0f, cy - 7.0f + 1.0f, width - 4.0f, 14.0f), fmt);
                        g.DrawString(lines[i], font, fg, new RectangleF(0.0f, cy - 7.0f, width - 5.0f, 14.0f), fmt);
                    }
                }
            }
            return bmp;
        }

        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("Assertion failed: " + msg);
        }

        private static void AssertEqual<T>(T expected, T actual, string label)
        {
            if (!object.Equals(expected, actual))
            {
                throw new InvalidOperationException(label + ": expected '" + expected + "', got '" + actual + "'");
            }
        }

        private static void AssertNear(double expected, double actual, double tol, string label)
        {
            if (Math.Abs(expected - actual) > tol)
            {
                throw new InvalidOperationException(
                    label + ": expected " + expected.ToString("F4", CultureInfo.InvariantCulture) +
                    " +/- " + tol.ToString("F4", CultureInfo.InvariantCulture) +
                    " got " + actual.ToString("F4", CultureInfo.InvariantCulture));
            }
        }
    }
}

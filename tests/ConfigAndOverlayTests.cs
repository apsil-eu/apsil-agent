using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Apsil.Agent.Common;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.Capture;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public static class ConfigAndOverlayTests
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_LAYERED = 0x00080000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        public static void RunAll(TestRunnerContext ctx)
        {
            ctx.Run("Config.SaveLoadRoundTripClampingAndExampleProtection", TestConfigRoundTripAndClamping);
            ctx.Run("Config.TargetHzPersistenceAndClamping", TestTargetHzPersistenceAndClamping);
            ctx.Run("Config.ResolveOutputDirectoryFromConfigRoot", TestResolveOutputDirectoryFromConfigRoot);
            ctx.Run("Config.ResolveRootFromNestedBinProfile", TestResolveRootFromNestedBinProfile);
            ctx.Run("Capture.FactoryAndWgcFallback", TestCaptureFactoryAndWgcFallback);
            ctx.Run("Overlay.LayeredHostStylesHideWindowAndClickThrough", TestLayeredOverlayHostStyles);
            ctx.Run("Overlay.LayeredHostDirtyDrivenRenderCount", TestLayeredOverlayHostDirtyDrivenRender);
            ctx.Run("Overlay.ZoneRegistryStatusPillAndOcrBrackets", TestOverlayZonesAndLayers);
            ctx.Run("Telemetry.TestConnectionSuccessAndAuthError", TestGrpcTestConnection);
        }

        private static void TestConfigRoundTripAndClamping()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "sc_cfg_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string examplePath = Path.Combine(tempDir, "client.example.json");
                string localPath = Path.Combine(tempDir, "client.local.json");
                string originalExample = "{\"CaptureRegion\":{\"X\":10,\"Y\":20,\"Width\":100,\"Height\":100},\"Grpc\":{\"Host\":\"127.0.0.1\",\"Port\":2942,\"Passphrase\":\"<YOUR_PASSPHRASE_FROM_SC_OPTIONS>\"}}";
                File.WriteAllText(examplePath, originalExample, new UTF8Encoding(false));

                // Saving to client.example.json must redirect to client.local.json and NEVER overwrite client.example.json
                ClientConfig cfg = new ClientConfig();
                cfg.CaptureRegion.X = -1920;
                cfg.CaptureRegion.Y = -480;
                cfg.CaptureRegion.Width = 12;   // clamps to 64
                cfg.CaptureRegion.Height = -10; // clamps to 64
                cfg.Grpc.Host = " 127.0.0.1 ";
                cfg.Grpc.Port = 99999;          // clamps to 65535
                cfg.Grpc.Passphrase = "my-secret-pass";
                cfg.Grpc.ReadOnly = false;      // forced true
                cfg.Ocr.TargetHz = 120;         // clamps to 60
                cfg.Ocr.WorkerCount = 9;        // clamps to 4

                ConfigStore.Save(examplePath, cfg);

                string afterExample = File.ReadAllText(examplePath, new UTF8Encoding(false));
                AssertEqual(originalExample, afterExample, "client.example.json must never be overwritten");
                AssertTrue(File.Exists(localPath), "Redirected save created client.local.json");

                ClientConfig loaded = ConfigStore.LoadOrDefault(localPath);
                AssertEqual(-1920, loaded.CaptureRegion.X, "Signed negative X preserved");
                AssertEqual(-480, loaded.CaptureRegion.Y, "Signed negative Y preserved");
                AssertEqual(64, loaded.CaptureRegion.Width, "Width clamped >= 64");
                AssertEqual(64, loaded.CaptureRegion.Height, "Height clamped >= 64");
                AssertEqual("127.0.0.1", loaded.Grpc.Host, "Host trimmed");
                AssertEqual(65535, loaded.Grpc.Port, "Port clamped <= 65535");
                AssertEqual("my-secret-pass", loaded.Grpc.Passphrase, "Passphrase round-trip");
                AssertTrue(loaded.Grpc.ReadOnly, "Grpc.ReadOnly enforced true");
                AssertEqual(60, loaded.Ocr.TargetHz, "TargetHz clamped <= 60");
                AssertEqual(4, loaded.Ocr.WorkerCount, "WorkerCount clamped <= 4");

                // Low boundary clamping
                cfg.Grpc.Port = 0;
                cfg.Ocr.TargetHz = 0;
                cfg.Ocr.WorkerCount = 0;
                cfg.NormalizeAndClamp();
                AssertEqual(1, cfg.Grpc.Port, "Port clamped >= 1");
                AssertEqual(1, cfg.Ocr.TargetHz, "TargetHz clamped >= 1");
                AssertEqual(1, cfg.Ocr.WorkerCount, "WorkerCount clamped >= 1");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void TestResolveOutputDirectoryFromConfigRoot()
        {
            string expectedFromConfig = Path.GetFullPath(@"C:\proj\captures");
            string actualFromConfig = ConfigStore.ResolveOutputDirectory("captures", @"C:\proj\config\client.local.json");
            AssertEqual(expectedFromConfig, actualFromConfig, "Relative captures/ resolved from repo root above config/");

            string expectedAbs = Path.GetFullPath(@"D:\custom_replays\sc");
            string actualAbs = ConfigStore.ResolveOutputDirectory(@"D:\custom_replays\sc", @"C:\proj\config\client.local.json");
            AssertEqual(expectedAbs, actualAbs, "Absolute output directory preserved verbatim");
        }

        private static void TestTargetHzPersistenceAndClamping()
        {
            ClientConfig def = new ClientConfig();
            AssertEqual(30, def.Ocr.TargetHz, "Default Ocr.TargetHz == 30");
            AssertTrue(!def.ClockSync.EnableSntp, "Default ClockSync.EnableSntp == false (opt-in)");
            AssertTrue(!def.Overlay.ShowCaptureGuide, "Default Overlay.ShowCaptureGuide == false");
            AssertTrue(def.Overlay.MinimizeToTray, "Default Overlay.MinimizeToTray == true");
            AssertTrue(!def.Overlay.DetailedHud, "Default Overlay.DetailedHud == false");
            AssertEqual("apsil_session", def.Output.FilePrefix, "Default Output.FilePrefix == apsil_session");
            AssertEqual("Auto", def.Capture.Backend, "Default Capture.Backend == Auto");
            def.Capture.Backend = "wgc";
            def.NormalizeAndClamp();
            ClientConfig capRound = ClientConfig.FromJsonObject(JsonUtil.ParseObject(JsonUtil.SerializePretty(def.ToJsonObject())));
            AssertEqual("Wgc", capRound.Capture.Backend, "Capture.Backend Wgc round-trip");
            def.Capture.Backend = "gdi";
            def.NormalizeAndClamp();
            AssertEqual("Gdi", def.Capture.Backend, "Capture.Backend Gdi normalization");
            def.Capture.Backend = "unknown_backend";
            def.NormalizeAndClamp();
            AssertEqual("Auto", def.Capture.Backend, "Capture.Backend fallback to Auto");
            def.Ui.Language = "fr";
            def.Ui.ColorblindMode = true;
            def.NormalizeAndClamp();
            ClientConfig uiRound = ClientConfig.FromJsonObject(JsonUtil.ParseObject(JsonUtil.SerializePretty(def.ToJsonObject())));
            AssertEqual("fr", uiRound.Ui.Language, "Ui.Language round-trip");
            AssertTrue(uiRound.Ui.ColorblindMode, "Ui.ColorblindMode round-trip");

            string tempDir = Path.Combine(Path.GetTempPath(), "sc_hz_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string localPath = Path.Combine(tempDir, "client.local.json");
                string examplePath = Path.Combine(tempDir, "client.example.json");
                string origExample = "{\"Ocr\":{\"TargetHz\":30}}";
                File.WriteAllText(examplePath, origExample, new UTF8Encoding(false));

                // 1) Persist TargetHz = 15 to client.local.json and reload
                ClientConfig cfg15 = new ClientConfig();
                cfg15.Ocr.TargetHz = 15;
                ConfigStore.Save(localPath, cfg15);
                ClientConfig loaded15 = ConfigStore.LoadOrDefault(localPath);
                AssertEqual(15, loaded15.Ocr.TargetHz, "TargetHz=15 persisted in client.local.json");

                // 2) Snake-case target_hz in JSON loads cleanly
                File.WriteAllText(localPath, "{\"Ocr\":{\"target_hz\":45}}", new UTF8Encoding(false));
                ClientConfig loaded45 = ConfigStore.LoadOrDefault(localPath);
                AssertEqual(45, loaded45.Ocr.TargetHz, "Snake-case target_hz=45 loaded");

                // 3) Clamping bounds 1..60
                int[] rawValues = new int[] { -10, 0, 1, 30, 60, 61, 240 };
                int[] expectedValues = new int[] { 1, 1, 1, 30, 60, 60, 60 };
                for (int i = 0; i < rawValues.Length; i++)
                {
                    ClientConfig c = new ClientConfig();
                    c.Ocr.TargetHz = rawValues[i];
                    c.NormalizeAndClamp();
                    AssertEqual(expectedValues[i], c.Ocr.TargetHz, "Clamp TargetHz " + rawValues[i]);
                }

                // 4) Redirected save from client.example.json persists TargetHz=20 to client.local.json
                ClientConfig cfg20 = new ClientConfig();
                cfg20.Ocr.TargetHz = 20;
                ConfigStore.Save(examplePath, cfg20);
                AssertEqual(origExample, File.ReadAllText(examplePath, new UTF8Encoding(false)), "client.example.json untouched");
                ClientConfig reloaded20 = ConfigStore.LoadOrDefault(localPath);
                AssertEqual(20, reloaded20.Ocr.TargetHz, "TargetHz=20 persisted via redirected save");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void TestCaptureFactoryAndWgcFallback()
        {
            using (IScreenCaptureSource gdi = ScreenCaptureFactory.Create("Gdi"))
            {
                AssertTrue(gdi is GdiRegionCaptureSource, "Factory 'Gdi' returns GdiRegionCaptureSource");
            }
            using (IScreenCaptureSource auto = ScreenCaptureFactory.Create("Auto"))
            {
                AssertTrue(auto is WgcWindowCaptureSource, "Factory 'Auto' returns WgcWindowCaptureSource");
                CaptureRegionConfig region = new CaptureRegionConfig();
                region.X = 0;
                region.Y = 0;
                region.Width = 64;
                region.Height = 64;
                using (CapturedFrame frame = auto.CaptureRegion(region, 1L, 10.0))
                {
                    AssertTrue(frame != null && frame.HasImage, "Wgc/Auto capture returns valid frame (WGC or GDI fallback)");
                    AssertEqual(64, frame.Width, "Captured frame width");
                    AssertEqual(64, frame.Height, "Captured frame height");
                }
            }
            using (IScreenCaptureSource wgc = ScreenCaptureFactory.Create("wgc"))
            {
                AssertTrue(wgc is WgcWindowCaptureSource, "Factory 'wgc' (case-insensitive) returns WgcWindowCaptureSource");
            }
            using (IScreenCaptureSource unknown = ScreenCaptureFactory.Create("invalid"))
            {
                AssertTrue(unknown is WgcWindowCaptureSource, "Factory unknown backend falls back to Auto (WgcWindowCaptureSource)");
            }
        }

        private static void TestLayeredOverlayHostStyles()
        {
            ClientConfig cfg = new ClientConfig();
            cfg.CaptureRegion.X = 100;
            cfg.CaptureRegion.Y = 50;
            cfg.CaptureRegion.Width = 400;
            cfg.CaptureRegion.Height = 250;
            cfg.Overlay.Enabled = true;
            cfg.Overlay.ClickThrough = true;
            cfg.Overlay.ShowCaptureGuide = true;

            using (LayeredOverlayHost host = new LayeredOverlayHost(cfg))
            {
                host.RegisterLayer(new OcrBracketsLayer());
                host.RegisterLayer(new StatusPillLayer());
                host.Show();
                Application.DoEvents();

                AssertTrue(host.IsHandleCreated, "LayeredOverlayHost handle created");
                AssertTrue(host.ClickThrough, "Initial ClickThrough == true");
                AssertEqual(Color.Empty, host.TransparencyKey, "TransparencyKey must be Color.Empty (no color key)");
                AssertEqual(ScreenCaptureMode.HideWindow, host.FormScreenCaptureMode, "FormScreenCaptureMode must be HideWindow");

                int exStyle = GetWindowLong(host.Handle, GWL_EXSTYLE);
                AssertTrue((exStyle & WS_EX_LAYERED) != 0, "WS_EX_LAYERED set");
                AssertTrue((exStyle & WS_EX_TRANSPARENT) != 0, "WS_EX_TRANSPARENT set when ClickThrough=true");
                AssertTrue((exStyle & WS_EX_TOPMOST) != 0, "WS_EX_TOPMOST set");
                AssertTrue((exStyle & WS_EX_TOOLWINDOW) != 0, "WS_EX_TOOLWINDOW set");

                // Toggle interactive adjust mode (ClickThrough = false)
                host.SetClickThrough(false);
                Application.DoEvents();
                AssertTrue(!host.ClickThrough, "ClickThrough == false after SetClickThrough(false)");
                int interactiveExStyle = GetWindowLong(host.Handle, GWL_EXSTYLE);
                AssertTrue((interactiveExStyle & WS_EX_TRANSPARENT) == 0, "WS_EX_TRANSPARENT cleared when ClickThrough=false");
                AssertTrue((interactiveExStyle & WS_EX_LAYERED) != 0, "WS_EX_LAYERED remains set");

                // Restore ClickThrough = true
                host.SetClickThrough(true);
                Application.DoEvents();
                AssertTrue(host.ClickThrough, "ClickThrough == true after SetClickThrough(true)");
                int restoredExStyle = GetWindowLong(host.Handle, GWL_EXSTYLE);
                AssertTrue((restoredExStyle & WS_EX_TRANSPARENT) != 0, "WS_EX_TRANSPARENT restored");

                host.Hide();
                host.Close();
            }
        }

        private static void TestLayeredOverlayHostDirtyDrivenRender()
        {
            ClientConfig cfg = new ClientConfig();
            cfg.Overlay.Enabled = true;
            cfg.Overlay.ClickThrough = true;
            cfg.Overlay.ShowCaptureGuide = false;

            using (LayeredOverlayHost host = new LayeredOverlayHost(cfg))
            {
                OcrBracketsLayer brackets = new OcrBracketsLayer();
                StatusPillLayer pill = new StatusPillLayer();
                host.RegisterLayer(brackets);
                host.RegisterLayer(pill);
                AssertEqual(2, host.Layers.Count, "Two layers registered");
                AssertEqual(OverlayZoneRegistry.ZoneOcrBrackets, host.Layers[0].LayerId, "ZOrder 10 (ocr-brackets) first");
                AssertEqual(OverlayZoneRegistry.ZoneStatusPill, host.Layers[1].LayerId, "ZOrder 20 (status-pill) second");

                host.Show();
                host.ForceRenderNow();
                long baseCount = host.RenderCount;
                AssertTrue(baseCount >= 1, "Initial ForceRenderNow rendered at least 1 frame");
                AssertTrue(!brackets.IsDirty, "OcrBracketsLayer dirty cleared after render");
                AssertTrue(!pill.IsDirty, "StatusPillLayer dirty cleared after render");

                // Wait past 50ms timer interval with no mutations -> 0 redundant renders
                System.Threading.Thread.Sleep(110);
                Application.DoEvents();
                AssertEqual(baseCount, host.RenderCount, "Dirty-driven loop performs 0 redraws when clean");

                // Mutation triggers next render
                host.SetVirtualOcrBounds(new Rectangle(1200, 12, 680, 260));
                host.UpdateUiPreferences(true, "fr");
                host.ShowToast("REPLAY SAUVÉ", 1500);
                PipelineSnapshot snap = new PipelineSnapshot
                {
                    IsRunning = true,
                    RecordingMode = "REC",
                    ActiveElapsedSec = 252.0,
                    CaptureHz = 30.0,
                    OcrHz = 30.0,
                    AvgOcrLatencyMs = 2.6,
                    OcrBackend = "MiniCNN",
                    GrpcStatus = "Connected",
                    GrpcHz = 20.0
                };
                host.UpdateStatus(snap);
                host.ForceRenderNow();
                AssertEqual(baseCount + 1, host.RenderCount, "Single ForceRenderNow increments RenderCount by 1");
                AssertTrue(pill.LastText.Contains("04:12", StringComparison.Ordinal), "Discreet pill shows REC 04:12");
                AssertTrue(pill.LastText.Contains("REPLAY SAUVÉ", StringComparison.Ordinal), "Pill includes temporary toast");

                host.Hide();
                host.Close();
            }
        }

        private static void TestOverlayZonesAndLayers()
        {
            // 1) OverlayZoneRegistry anti-collision on 1920x1080
            OverlayZoneRegistry zones = new OverlayZoneRegistry();
            Rectangle wa = new Rectangle(0, 0, 1920, 1080);
            Rectangle pillDef = zones.GetDefaultBounds(OverlayZoneRegistry.ZoneStatusPill, wa);
            Rectangle ocrDef = zones.GetDefaultBounds(OverlayZoneRegistry.ZoneOcrBrackets, wa);
            Rectangle tacticalDef = zones.GetDefaultBounds(OverlayZoneRegistry.ZoneTacticalOverlay, wa);
            Rectangle ctxHudDef = zones.GetDefaultBounds(OverlayZoneRegistry.ZoneContextualHud, wa);

            AssertTrue(!pillDef.IntersectsWith(ocrDef), "StatusPill and OcrBrackets must not collide");
            AssertTrue(!pillDef.IntersectsWith(tacticalDef), "StatusPill and TacticalOverlay must not collide");
            AssertTrue(!ocrDef.IntersectsWith(tacticalDef), "OcrBrackets and TacticalOverlay must not collide");
            AssertTrue(!ctxHudDef.IntersectsWith(tacticalDef), "ContextualHud and TacticalOverlay must not collide");

            AssertTrue(zones.TryClaim("zone-a", new Rectangle(20, 20, 200, 40)), "First TryClaim succeeds");
            AssertTrue(!zones.TryClaim("zone-b", new Rectangle(40, 30, 100, 40)), "Overlapping TryClaim rejected");
            Rectangle shifted = zones.ReserveZone("zone-b", new Rectangle(40, 30, 100, 40), wa);
            AssertTrue(!shifted.IntersectsWith(new Rectangle(20, 20, 200, 40)), "ReserveZone shifts conflicting rect");
            zones.Release("zone-a");
            AssertTrue(zones.TryClaim("zone-a", new Rectangle(20, 20, 200, 40)), "TryClaim succeeds after Release");

            // 2) StatusPillLayer discreet & detailed formatting + HitTestDrag
            using (Bitmap bmp = new Bitmap(1920, 1080))
            using (Graphics g = Graphics.FromImage(bmp))
            using (StatusPillLayer pill = new StatusPillLayer())
            using (OcrBracketsLayer brackets = new OcrBracketsLayer())
            {
                OverlayRenderContext ctx = new OverlayRenderContext
                {
                    ScreenBounds = wa,
                    HostOrigin = Point.Empty,
                    FrameSize = wa.Size,
                    Language = "fr",
                    ColorblindMode = true,
                    DetailedHud = false,
                    ShowOcrBrackets = false,
                    AdjustingRegion = false,
                    ShowOcrQualityAlert = true,
                    VirtualOcrBounds = new Rectangle(1200, 14, 680, 240),
                    Zones = new OverlayZoneRegistry(),
                    Snapshot = new PipelineSnapshot
                    {
                        IsRunning = true,
                        RecordingMode = "REC",
                        ActiveElapsedSec = 252.0,
                        GrpcStatus = "Connected",
                        GrpcHz = 20.0,
                        OcrHz = 30.0,
                        AvgOcrLatencyMs = 2.6,
                        OcrBackend = "MiniCNN",
                        OcrQualityWarning = "Low OCR"
                    }
                };

                pill.Render(g, ctx);
                AssertTrue(!pill.LastBoundsLocal.IsEmpty, "StatusPill rendered bounds");
                AssertTrue(pill.LastText.Contains("APSIL REC 04:12", StringComparison.Ordinal), "Discreet pill format");
                AssertTrue(pill.LastText.Contains("Low OCR", StringComparison.Ordinal), "OCR warning shown");
                string blockId;
                AssertTrue(pill.HitTestDrag(new Point(pill.LastBoundsLocal.X + 10, pill.LastBoundsLocal.Y + 10), out blockId), "Pill hit test true inside");
                AssertEqual(LayeredOverlayHost.DragBlockStatusPill, blockId, "Pill drag block id");
                AssertTrue(!pill.HitTestDrag(new Point(1000, 900), out blockId), "Pill hit test false outside");

                ctx.DetailedHud = true;
                pill.Render(g, ctx);
                AssertTrue(pill.LastText.Contains("20Hz gRPC", StringComparison.Ordinal), "Detailed pill gRPC Hz");
                AssertTrue(pill.LastText.Contains("30Hz OCR", StringComparison.Ordinal), "Detailed pill OCR Hz");
                AssertTrue(pill.LastText.Contains("2.6ms", StringComparison.Ordinal), "Detailed pill latency");

                // 3) OcrBracketsLayer hidden outside calibration when !ShowOcrBrackets
                brackets.Render(g, ctx);
                AssertTrue(brackets.LastTargetRectLocal.IsEmpty, "Brackets hidden when !ShowOcrBrackets && !AdjustingRegion");

                // 4) Discreet corner brackets mode
                ctx.ShowOcrBrackets = true;
                brackets.Render(g, ctx);
                AssertEqual(ctx.VirtualOcrBounds, brackets.LastTargetRectLocal, "Brackets frame VirtualOcrBounds");
                AssertTrue(brackets.LastHandleRectLocal.IsEmpty, "No resize handle outside calibration");

                // 5) Calibration adjust mode: full frame + handle + move vs resize hit testing
                ctx.AdjustingRegion = true;
                brackets.Render(g, ctx);
                AssertTrue(!brackets.LastHandleRectLocal.IsEmpty, "Resize handle present in adjust mode");
                AssertTrue(!brackets.LastPillRectLocal.IsEmpty, "Coord pill present in adjust mode");
                Point handleCenter = new Point(brackets.LastHandleRectLocal.X + 7, brackets.LastHandleRectLocal.Y + 7);
                AssertTrue(brackets.HitTestDrag(handleCenter, out blockId), "Resize handle hit");
                AssertEqual(LayeredOverlayHost.DragBlockOcrResize, blockId, "Resize block id");
                Point topBorder = new Point(brackets.LastTargetRectLocal.Left + 80, brackets.LastTargetRectLocal.Top);
                AssertTrue(brackets.HitTestDrag(topBorder, out blockId), "Top border hit");
                AssertEqual(LayeredOverlayHost.DragBlockOcrMove, blockId, "Move block id");
                AssertTrue(!brackets.HitTestDrag(new Point(100, 900), out blockId), "Outside hit false");
            }
        }

        private static void TestResolveRootFromNestedBinProfile()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "sc_nested_bin_test_" + Guid.NewGuid().ToString("N"));
            string nestedBin = Path.Combine(tempRoot, "bin", "public-local");
            string cfgDir = Path.Combine(tempRoot, "config");
            string modelDir = Path.Combine(tempRoot, "models");
            Directory.CreateDirectory(nestedBin);
            Directory.CreateDirectory(cfgDir);
            Directory.CreateDirectory(modelDir);
            try
            {
                string localCfg = Path.Combine(cfgDir, "client.local.json");
                string modelFile = Path.Combine(modelDir, "ocr_mini_cnn_v1.bin");
                File.WriteAllText(localCfg, "{}", new UTF8Encoding(false));
                File.WriteAllBytes(modelFile, new byte[] { 1, 2, 3, 4 });

                string resolvedCfg = ConfigStore.ResolveConfigPath(nestedBin);
                AssertEqual(Path.GetFullPath(localCfg), Path.GetFullPath(resolvedCfg), "ResolveConfigPath from bin/public-local");

                string resolvedModel = ConfigStore.ResolveModelPath(resolvedCfg);
                AssertEqual(Path.GetFullPath(modelFile), Path.GetFullPath(resolvedModel), "ResolveModelPath from nested config root");

                string resolvedCaptures = ConfigStore.ResolveOutputDirectory("captures", resolvedCfg);
                AssertEqual(Path.GetFullPath(Path.Combine(tempRoot, "captures")), Path.GetFullPath(resolvedCaptures), "ResolveOutputDirectory from nested config root");

                string resolvedNoCfg = ConfigStore.ResolveOutputDirectory("captures", null);
                AssertTrue(!string.IsNullOrEmpty(resolvedNoCfg), "ResolveOutputDirectory fallback non-empty");

                // Also verify resolution from bin/public-local when NO client.local.json / client.example.json exists yet
                // and only models/ + config/ + fonts/ exist at the repo root.
                File.Delete(localCfg);
                string fontsDir = Path.Combine(tempRoot, "fonts");
                Directory.CreateDirectory(fontsDir);

                string resolvedWithoutLocal = ConfigStore.ResolveConfigPath(nestedBin);
                AssertEqual(Path.GetFullPath(localCfg), Path.GetFullPath(resolvedWithoutLocal), "ResolveConfigPath prefers root with models/config/fonts even without client.local.json");

                string resolvedModelWithoutLocal = ConfigStore.ResolveModelPath(resolvedWithoutLocal);
                AssertEqual(Path.GetFullPath(modelFile), Path.GetFullPath(resolvedModelWithoutLocal), "ResolveModelPath resolves model from root without client.local.json");

                string resolvedCapturesWithoutLocal = ConfigStore.ResolveOutputDirectory("captures", resolvedWithoutLocal);
                AssertEqual(Path.GetFullPath(Path.Combine(tempRoot, "captures")), Path.GetFullPath(resolvedCapturesWithoutLocal), "ResolveOutputDirectory resolves captures from root without client.local.json");

                // Even when config/ itself is absent and only models/ exists
                Directory.Delete(cfgDir, true);
                string resolvedModelsOnly = ConfigStore.ResolveConfigPath(nestedBin);
                AssertEqual(Path.GetFullPath(localCfg), Path.GetFullPath(resolvedModelsOnly), "ResolveConfigPath prefers root with models/ when config/ does not exist yet");

                // Even when only fonts/ exists (3rd parent level)
                Directory.Delete(modelDir, true);
                string nestedDeep = Path.Combine(tempRoot, "a", "b", "c");
                Directory.CreateDirectory(nestedDeep);
                string resolvedFontsOnly = ConfigStore.ResolveConfigPath(nestedDeep);
                AssertEqual(Path.GetFullPath(localCfg), Path.GetFullPath(resolvedFontsOnly), "ResolveConfigPath walks 3 parent levels to root with fonts/");
                // Parasitic config/models inside bin/public-local must NEVER hijack repo root resolution
                Directory.CreateDirectory(cfgDir);
                Directory.CreateDirectory(modelDir);
                File.WriteAllText(localCfg, "{\"Ocr\":{\"TargetHz\":30}}", new UTF8Encoding(false));
                File.WriteAllBytes(modelFile, new byte[] { 1, 2, 3, 4 });
                string slnFile = Path.Combine(tempRoot, "ApsilAgent.sln");
                File.WriteAllText(slnFile, "", new UTF8Encoding(false));

                string parasiticCfgDir = Path.Combine(nestedBin, "config");
                string parasiticModelDir = Path.Combine(nestedBin, "models");
                Directory.CreateDirectory(parasiticCfgDir);
                Directory.CreateDirectory(parasiticModelDir);
                string parasiticExample = Path.Combine(parasiticCfgDir, "client.example.json");
                string parasiticLocal = Path.Combine(parasiticCfgDir, "client.local.json");
                File.WriteAllText(parasiticExample, "{\"Ocr\":{\"TargetHz\":1}}", new UTF8Encoding(false));
                File.WriteAllText(parasiticLocal, "{\"Ocr\":{\"TargetHz\":1}}", new UTF8Encoding(false));
                File.WriteAllBytes(Path.Combine(parasiticModelDir, "ocr_mini_cnn_v1.bin"), new byte[] { 9, 9 });

                AssertEqual(Path.GetFullPath(localCfg), Path.GetFullPath(ConfigStore.ResolveConfigPath(nestedBin)),
                    "ResolveConfigPath ignores parasitic bin/public-local config (with .sln)");
                AssertEqual(Path.GetFullPath(localCfg), Path.GetFullPath(ConfigStore.ResolveLocalSavePath(parasiticLocal)),
                    "ResolveLocalSavePath redirects parasitic bin local config to repo root");
                AssertEqual(Path.GetFullPath(localCfg), Path.GetFullPath(ConfigStore.ResolveLocalSavePath(parasiticExample)),
                    "ResolveLocalSavePath redirects parasitic bin example config to repo root");
                AssertEqual(Path.GetFullPath(modelFile), Path.GetFullPath(ConfigStore.ResolveModelPath(parasiticLocal)),
                    "ResolveModelPath ignores parasitic bin model and points to repo root");
                AssertEqual(Path.GetFullPath(Path.Combine(tempRoot, "captures")),
                    Path.GetFullPath(ConfigStore.ResolveOutputDirectory("captures", parasiticLocal)),
                    "ResolveOutputDirectory ignores parasitic bin config and points to repo root");

                // Same guarantee when repo root has config/ + models/ without ApsilAgent.sln and no repo client.local.json yet
                File.Delete(slnFile);
                File.Delete(localCfg);
                AssertEqual(Path.GetFullPath(localCfg), Path.GetFullPath(ConfigStore.ResolveConfigPath(nestedBin)),
                    "ResolveConfigPath ignores parasitic bin/public-local when repo has config/+models/ without local file");

                // Packaged release outside \bin\ keeps its own directory as root
                string pkgRoot = Path.Combine(tempRoot, "release_pkg");
                string pkgCfgDir = Path.Combine(pkgRoot, "config");
                string pkgModelDir = Path.Combine(pkgRoot, "models");
                Directory.CreateDirectory(pkgCfgDir);
                Directory.CreateDirectory(pkgModelDir);
                string pkgLocal = Path.Combine(pkgCfgDir, "client.local.json");
                string pkgModel = Path.Combine(pkgModelDir, "ocr_mini_cnn_v1.bin");
                File.WriteAllText(pkgLocal, "{}", new UTF8Encoding(false));
                File.WriteAllBytes(pkgModel, new byte[] { 5, 6 });
                AssertEqual(Path.GetFullPath(pkgLocal), Path.GetFullPath(ConfigStore.ResolveConfigPath(pkgRoot)),
                    "Packaged release outside bin keeps own config root");
                AssertEqual(Path.GetFullPath(pkgLocal), Path.GetFullPath(ConfigStore.ResolveLocalSavePath(pkgLocal)),
                    "Packaged release outside bin keeps own local save path");
                AssertEqual(Path.GetFullPath(pkgModel), Path.GetFullPath(ConfigStore.ResolveModelPath(pkgLocal)),
                    "Packaged release outside bin keeps own model path");
                AssertEqual(Path.GetFullPath(Path.Combine(pkgRoot, "captures")),
                    Path.GetFullPath(ConfigStore.ResolveOutputDirectory("captures", pkgLocal)),
                    "Packaged release outside bin keeps own captures dir");
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }

        private static void TestGrpcTestConnection()
        {
            const string pass = "valid-test-pass";
            using (MockH2Server server = new MockH2Server(pass, null, null, 30))
            {
                // 1) Valid passphrase
                GrpcTestResult ok = GrpcTelemetryMonitor.TestConnection("127.0.0.1", server.Port, pass, 3000);
                AssertTrue(ok.Success, "TestConnection success expected: " + ok.Message);
                AssertEqual(GrpcConnectionStatus.Connected, ok.Status, "TestConnection status Connected");
                AssertTrue(ok.ActionCount > 0, "TestConnection ActionCount > 0");
                AssertTrue(ok.SampleSequence.HasValue && ok.SampleSequence.Value >= 1UL, "TestConnection SampleSequence");

                // 2) Wrong passphrase -> AuthError (grpc-status=16)
                GrpcTestResult bad = GrpcTelemetryMonitor.TestConnection("127.0.0.1", server.Port, "wrong-pass", 3000);
                AssertTrue(!bad.Success, "TestConnection must fail on wrong passphrase");
                AssertEqual(GrpcConnectionStatus.AuthError, bad.Status, "TestConnection status AuthError");

                // Verify server received only read-only RPCs
                List<string> rpcs = server.GetReceivedRpcPaths();
                AssertTrue(rpcs.Count >= 2, "Server received RPCs");
                for (int i = 0; i < rpcs.Count; i++)
                {
                    if (rpcs[i] != H2GrpcClient.ListTriggerableActionsRpcPath &&
                        rpcs[i] != H2GrpcClient.TelemetryStreamRpcPath)
                    {
                        throw new InvalidOperationException("Unexpected RPC path received by mock server: " + rpcs[i]);
                    }
                }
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

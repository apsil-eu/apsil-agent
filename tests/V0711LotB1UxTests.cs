using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Apsil.Agent.App.Audio;
using Apsil.Agent.App.Controllers;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.App.SoloHud;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.Tests
{
    public static class V0711LotB1UxTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V0711.Ux.AppPathsWiringSoloHudAndAudioConfig", TestAppPathsWiring);
            ctx.Run("V0711.Ux.ClientExampleAndQuickstartDefaults", delegate { TestExampleAndQuickstart(repoRoot); });
            ctx.Run("V0711.Ux.UserCfgSharedLogActiveChannelAtomicBackup", TestUserCfgEnhancements);
            ctx.Run("V0711.Ux.AudioThreadSafePreviewAndStandaloneGpws", TestAudioThreadSafetyAndGpws);
            ctx.Run("V0711.Ux.OverlayDiffingMonitorPersistenceAndFailureTracking", TestOverlayDiffAndMonitors);
            ctx.Run("V0711.Ux.HotkeyModifierAndConflictValidation", TestHotkeyValidation);
            ctx.Run("V0711.Ux.AutoRecordStandbyEngineCache", delegate { TestAutoRecordEngineCache(repoRoot); });
            ctx.Run("V0711.Ux.SoloHudViewSharedFontsAndAutoSave", TestSoloHudViewSharedFontsAndAutoSave);
        }

        private static void TestAppPathsWiring()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0711_ux_paths_" + Guid.NewGuid().ToString("N"));
            string appDir = Path.Combine(tmp, "installed_app");
            string localRoot = Path.Combine(tmp, "LocalAppData");
            string docsRoot = Path.Combine(tmp, "Documents");
            string portableDir = Path.Combine(tmp, "portable_app");
            Directory.CreateDirectory(appDir);
            Directory.CreateDirectory(localRoot);
            Directory.CreateDirectory(docsRoot);
            Directory.CreateDirectory(portableDir);
            try
            {
                string expCfgDir = Path.Combine(localRoot, AppPaths.AppFolderName);
                AssertEqual(Path.GetFullPath(Path.Combine(expCfgDir, "solo_hud.local.json")),
                    SoloHudConfig.ResolveDefaultPath(appDir, localRoot, docsRoot), "SoloHudConfig installed path");
                AssertEqual(Path.GetFullPath(Path.Combine(expCfgDir, "audio_alerts.local.json")),
                    AudioAlertConfig.ResolveDefaultPath(appDir, localRoot, docsRoot), "AudioAlertConfig installed path");

                File.WriteAllText(Path.Combine(portableDir, AppPaths.PortableFlagFileName), string.Empty, Utf8NoBom);
                AssertEqual(Path.GetFullPath(Path.Combine(portableDir, "config", "solo_hud.local.json")),
                    SoloHudConfig.ResolveDefaultPath(portableDir, localRoot, docsRoot), "SoloHudConfig portable path");
                AssertEqual(Path.GetFullPath(Path.Combine(portableDir, "config", "audio_alerts.local.json")),
                    AudioAlertConfig.ResolveDefaultPath(portableDir, localRoot, docsRoot), "AudioAlertConfig portable path");
            }
            finally { TryDelete(tmp); }
        }

        private static void TestExampleAndQuickstart(string repoRoot)
        {
            string exPath = Path.Combine(repoRoot, "config", "client.example.json");
            Dictionary<string, object> obj = JsonUtil.ParseObject(File.ReadAllText(exPath, Utf8NoBom));
            Dictionary<string, object> grpc = (Dictionary<string, object>)obj["Grpc"];
            Dictionary<string, object> output = (Dictionary<string, object>)obj["Output"];
            Dictionary<string, object> ui = (Dictionary<string, object>)obj["Ui"];
            AssertEqual(string.Empty, grpc["Passphrase"] as string, "client.example.json Passphrase must be empty");
            AssertEqual(string.Empty, ui["Language"] as string, "client.example.json Language must be empty (OS auto-detect)");
            AssertTrue(JsonUtil.TryGetBool(output["AutoSplitOnMainMenu"], out bool split) && split, "AutoSplitOnMainMenu must be true");

            string qsPath = Path.Combine(repoRoot, "QUICKSTART.md");
            AssertTrue(File.Exists(qsPath), "QUICKSTART.md must exist at repo root");
            string qs = File.ReadAllText(qsPath, Utf8NoBom);
            AssertTrue(qs.Contains("ApsilAgent_vX.Y.Z.zip", StringComparison.Ordinal), "QUICKSTART mentions Day-1 GitHub Release ZIP install");
            AssertTrue(qs.Contains("winget install Microsoft.DotNet.DesktopRuntime.10", StringComparison.Ordinal), "QUICKSTART mentions .NET 10 runtime winget install");
            AssertTrue(qs.Contains("Apsil.ApsilAgent", StringComparison.Ordinal), "QUICKSTART documents planned post-launch Winget package");
            AssertTrue(qs.Contains("portable.flag", StringComparison.Ordinal), "QUICKSTART mentions portable.flag");
            AssertTrue(qs.Contains("r_DisplayInfo = 3", StringComparison.Ordinal), "QUICKSTART mentions r_DisplayInfo = 3");
            AssertTrue(qs.Contains("https://replay.apsil.eu/", StringComparison.Ordinal), "QUICKSTART mentions replay viewer URL");
            AssertTrue(qs.Contains("%LOCALAPPDATA%\\ApsilAgent\\", StringComparison.Ordinal), "QUICKSTART mentions %LOCALAPPDATA%");
            AssertTrue(qs.Contains("Documents\\ApsilAgent\\captures\\", StringComparison.Ordinal), "QUICKSTART mentions Documents captures");
        }

        private static void TestUserCfgEnhancements()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0711_usercfg_" + Guid.NewGuid().ToString("N"));
            string scRoot = Path.Combine(tmp, "StarCitizen");
            string liveDir = Path.Combine(scRoot, "LIVE");
            string ptuDir = Path.Combine(scRoot, "PTU");
            Directory.CreateDirectory(liveDir);
            Directory.CreateDirectory(ptuDir);
            string logPath = Path.Combine(tmp, "log.log");
            try
            {
                string logContent =
                    "Launched " + liveDir + "\\Bin64\\StarCitizen.exe\r\n" +
                    "Active session " + ptuDir + "\\Bin64\\StarCitizen.exe\r\n";
                File.WriteAllText(logPath, logContent, Utf8NoBom);

                // Hold log.log open with ReadWrite sharing (simulating running RSI Launcher)
                using (FileStream hold = new FileStream(logPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
                {
                    string[] found = StarCitizenUserCfgHelper.FindCandidateChannelDirectories(new string[] { scRoot }, logPath);
                    AssertTrue(found.Length >= 2, "Expected both PTU and LIVE discovered");
                    AssertEqual(Path.GetFullPath(ptuDir), Path.GetFullPath(found[0]), "Most recent active PTU channel must precede LIVE");
                }

                // Atomic write + USER.cfg.bak backup + no leftover .tmp
                string cfgPath = Path.Combine(ptuDir, "USER.cfg");
                string bakPath = cfgPath + ".bak";
                File.WriteAllText(cfgPath, "sys_spec = 4\r\nr_DisplayInfo = 1\r\n", Utf8NoBom);
                UserCfgInspection ins = StarCitizenUserCfgHelper.ApplyDisplayInfoLevel(ptuDir, 3);
                AssertEqual(UserCfgStatusKind.ConfiguredOk, ins.Status, "ApplyDisplayInfoLevel should yield ConfiguredOk");
                AssertTrue(File.Exists(bakPath), "USER.cfg.bak backup must be created");
                AssertTrue(File.ReadAllText(bakPath, Utf8NoBom).Contains("r_DisplayInfo = 1", StringComparison.Ordinal), "Backup keeps previous content");
                AssertEqual(0, Directory.GetFiles(ptuDir, "*.tmp").Length, "No leftover .tmp files allowed");

                string frDeny = StarCitizenUserCfgHelper.FormatAccessDeniedMessage("fr", cfgPath);
                string enDeny = StarCitizenUserCfgHelper.FormatAccessDeniedMessage("en", cfgPath);
                AssertTrue(frDeny.Contains("r_DisplayInfo = 3", StringComparison.Ordinal), "FR access-denied message mentions manual copy");
                AssertTrue(enDeny.Contains("r_DisplayInfo = 3", StringComparison.Ordinal), "EN access-denied message mentions manual copy");
            }
            finally { TryDelete(tmp); }
        }

        private static void TestAudioThreadSafetyAndGpws()
        {
            int playedCount = 0;
            object countLock = new object();
            AudioAlertConfig cfg = new AudioAlertConfig { Enabled = true, VolumePct = 40 };
            using (AudioAlertController ctrl = new AudioAlertController(cfg, null, delegate(AvionicAlertKind k, byte[] w)
            {
                lock (countLock) { playedCount++; }
            }))
            {
                // Standalone GPWS terrain alert independent of SoloHudLayer
                UnifiedTelemetryFrame f1 = new UnifiedTelemetryFrame { Location = new LocationSection { AglM = 300.0 }, Movement = new MovementSection { VerticalSpeedMps = -20.0 } };
                UnifiedTelemetryFrame f2 = new UnifiedTelemetryFrame { Location = new LocationSection { AglM = 200.0 }, Movement = new MovementSection { VerticalSpeedMps = -20.0 } };
                AssertTrue(!ctrl.EvaluateFrame(f1, 1000).HasValue, "First AGL sample should not trigger GPWS");
                AssertEqual((AvionicAlertKind?)AvionicAlertKind.TerrainPullUp, ctrl.EvaluateFrame(f2, 2000), "Rapid descent below 600m must trigger standalone GPWS");

                // Concurrent PreviewAlert calls must remain thread-safe
                Task[] workers = new Task[4];
                for (int i = 0; i < workers.Length; i++)
                {
                    AvionicAlertKind kind = (AvionicAlertKind)(i % 6);
                    workers[i] = Task.Run(delegate
                    {
                        for (int k = 0; k < 5; k++) ctrl.PreviewAlert(kind);
                    });
                }
                Task.WaitAll(workers);
                AssertTrue(playedCount >= 21, "Expected standalone GPWS + 20 concurrent previews, got " + playedCount);
            }
        }

        private static void TestOverlayDiffAndMonitors()
        {
            // Monitor persistence round-trip on OverlayConfig & SoloHudConfig
            OverlayConfig ov = new OverlayConfig { HudX = 1950, HudY = 40, HudMonitor = @"\\.\DISPLAY2" };
            OverlayConfig ovRound = OverlayConfig.FromJsonObject(ov.ToJsonObject());
            AssertEqual(@"\\.\DISPLAY2", ovRound.HudMonitor, "OverlayConfig.HudMonitor round-trip");

            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0711_ovl_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string soloPath = Path.Combine(tmp, "solo_hud.local.json");
                SoloHudConfig sc = new SoloHudConfig { Enabled = false, AnchorMonitor = @"\\.\DISPLAY2", AnchorNormX = 0.2, AnchorNormY = 0.8 };
                SoloHudConfig.Save(soloPath, sc);
                SoloHudConfig scRound = SoloHudConfig.LoadOrDefault(soloPath);
                AssertEqual(@"\\.\DISPLAY2", scRound.AnchorMonitor, "SoloHudConfig.AnchorMonitor round-trip");
            }
            finally { TryDelete(tmp); }

            // LayeredOverlayHost diffing & monitor-bounded surface
            ClientConfig cfg = new ClientConfig();
            cfg.Overlay.Enabled = true;
            cfg.Overlay.ClickThrough = true;
            using (LayeredOverlayHost host = new LayeredOverlayHost(cfg))
            {
                host.RegisterLayer(new OcrBracketsLayer());
                host.RegisterLayer(new StatusPillLayer());
                host.Show();
                host.ForceRenderNow();
                AssertEqual(0L, host.PushFailureCount, "Clean PushLayeredFrame should have 0 failures");
                AssertTrue(host.HostBounds.Width > 0 && host.HostBounds.Height > 0, "HostBounds valid");

                PipelineSnapshot s1 = new PipelineSnapshot { IsRunning = true, RecordingMode = "REC", ActiveElapsedSec = 10.1, GrpcStatus = "Connected", OcrHz = 29.1 };
                host.UpdateStatus(s1);
                System.Threading.Thread.Sleep(90);
                Application.DoEvents();
                long c1 = host.RenderCount;

                // Identical displayed content (elapsed rounds to same int, DetailedHud=false so Hz ignored) -> 0 redundant redraws
                PipelineSnapshot s2 = new PipelineSnapshot { IsRunning = true, RecordingMode = "REC", ActiveElapsedSec = 10.8, GrpcStatus = "Connected", OcrHz = 31.4 };
                host.UpdateStatus(s2);
                System.Threading.Thread.Sleep(110);
                Application.DoEvents();
                AssertEqual(c1, host.RenderCount, "Unchanged displayed status must not trigger redundant redraws");

                // Visible change (elapsed second ticks 10 -> 11) -> triggers redraw
                PipelineSnapshot s3 = new PipelineSnapshot { IsRunning = true, RecordingMode = "REC", ActiveElapsedSec = 11.2, GrpcStatus = "Connected", OcrHz = 31.4 };
                host.UpdateStatus(s3);
                System.Threading.Thread.Sleep(110);
                Application.DoEvents();
                AssertTrue(host.RenderCount > c1, "Displayed status change must trigger redraw");

                host.Hide();
                host.Close();
            }
        }

        private static void TestHotkeyValidation()
        {
            AssertTrue(!HotkeySpec.HasRequiredModifier(0u), "Zero modifier must fail");
            AssertTrue(HotkeySpec.HasRequiredModifier(HotkeySpec.MOD_CONTROL), "Ctrl modifier allowed");
            AssertTrue(HotkeySpec.HasRequiredModifier(HotkeySpec.MOD_ALT), "Alt modifier allowed");
            AssertTrue(HotkeySpec.HasRequiredModifier(HotkeySpec.MOD_SHIFT), "Shift modifier allowed");

            HotkeyBinding b;
            AssertTrue(HotkeySpec.IsAllowedGlobalBinding("None", out b) && b.IsEmpty, "None allowed");
            AssertTrue(!HotkeySpec.IsAllowedGlobalBinding("F9", out b), "Bare F9 must be forbidden");
            AssertTrue(HotkeySpec.IsAllowedGlobalBinding("Ctrl+Alt+F9", out b), "Ctrl+Alt+F9 allowed");

            HotkeyConfig bad = new HotkeyConfig { StartStop = "F9", SaveInstantReplay = "Ctrl+Alt+F10", Bookmark = "Ctrl+Alt+F10" };
            List<string> issues = HotkeyController.ValidateBindings(bad, true);
            AssertTrue(issues.Count >= 2, "Expected both bare key and duplicate conflicts detected, got " + issues.Count);

            HotkeyConfig good = new HotkeyConfig { StartStop = "Ctrl+Alt+F9", SaveInstantReplay = "None", Bookmark = "Ctrl+Alt+F11" };
            AssertEqual(0, HotkeyController.ValidateBindings(good, true).Count, "Valid distinct hotkeys produce 0 conflicts");
        }

        private static void TestAutoRecordEngineCache(string repoRoot)
        {
            string modelPath = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v4.bin");
            if (!File.Exists(modelPath)) modelPath = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v1.bin");
            AssertTrue(File.Exists(modelPath), "Mini-CNN model required for cache test");

            using (AutoRecordController ctrl = new AutoRecordController())
            {
                var e1 = ctrl.GetOrCreateStandbyEngine(modelPath, "en-US", true);
                var e2 = ctrl.GetOrCreateStandbyEngine(modelPath, "en-US", true);
                AssertTrue(e1 != null && ReferenceEquals(e1, e2), "Standby engine must be reused for same key");
                AssertEqual(1, ctrl.StandbyEngineCreateCount, "Expected exactly 1 engine load");
                AssertTrue(ctrl.HasCachedStandbyEngine, "Cache flag must be true");

                ctrl.ReleaseStandbyCache();
                AssertTrue(!ctrl.HasCachedStandbyEngine, "ReleaseStandbyCache must clear cached engine");

                var e3 = ctrl.GetOrCreateStandbyEngine(modelPath, "en-US", true);
                AssertTrue(e3 != null && !ReferenceEquals(e1, e3), "New engine created after cache release");
                AssertEqual(2, ctrl.StandbyEngineCreateCount, "Create count increments after release");
            }
        }

        private static void TestSoloHudViewSharedFontsAndAutoSave()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0711_soloview_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string soloPath = Path.Combine(tmp, "solo_hud.local.json");
                string audioPath = Path.Combine(tmp, "audio_alerts.local.json");
                using (ApsilFonts shared = new ApsilFonts())
                {
                    using (SoloHudConfigView view = new SoloHudConfigView(new SoloHudConfig(), "fr", false, soloPath, new AudioAlertConfig(), null, audioPath, shared))
                    {
                        view.Size = new Size(760, 480);
                    }
                    // Shared font instance must remain usable after view disposal
                    float sz = shared.Body.Size;
                    AssertTrue(sz > 0f, "Shared ApsilFonts must NOT be disposed by SoloHudConfigView");
                }
            }
            finally { TryDelete(tmp); }
        }

        private static void TryDelete(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
        private static void AssertTrue(bool cond, string msg) { if (!cond) throw new InvalidOperationException("Assertion failed: " + msg); }
        private static void AssertEqual<T>(T exp, T act, string msg) { if (!EqualityComparer<T>.Default.Equals(exp, act)) throw new InvalidOperationException(msg + ": expected=" + exp + " actual=" + act); }
    }
}

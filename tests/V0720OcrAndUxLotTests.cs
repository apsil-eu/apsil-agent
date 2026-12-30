using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.App.SoloHud;
using Apsil.Agent.App.Theme;
using Apsil.Agent.App.Views;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;

namespace Apsil.Agent.Tests
{
    public static class V0720OcrAndUxLotTests
    {
        private sealed class BlockingStubOcrEngine : IOcrEngine
        {
            private readonly int _sleepMs;
            public int Calls;
            public BlockingStubOcrEngine(int sleepMs) { _sleepMs = sleepMs; }
            public string EngineName => "StubOcr";
            public IOcrEngine CreateWorkerInstance() => this;
            public IList<string> RecognizeLines(Bitmap image)
            {
                Interlocked.Increment(ref Calls);
                if (_sleepMs > 0) Thread.Sleep(_sleepMs);
                return new string[0];
            }
            public void Dispose() { }
        }

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V0720.Ocr.DefaultWorkerCountAndElasticRescue", TestOcrDefaultsAndElasticRescue);
            ctx.Run("V0720.Ocr.RowStripHashAndFastSoftmax", () => TestRowStripHashAndFastSoftmax(repoRoot));
            ctx.Run("V0720.Pipeline.BlipHoldSignFlipAndConsensus", () => TestBlipHoldSignFlipAndConsensus(repoRoot));
            ctx.Run("V0720.Settings.StreamerLeftColAndTargetHzCapAndHotkeys", TestSettingsAndHotkeys);
            ctx.Run("V0720.SoloHud.ResolverPresetsHysteresisAndPaint", TestSoloHudImprovements);
        }

        private static void TestOcrDefaultsAndElasticRescue()
        {
            ClientConfig cfg = new ClientConfig();
            AssertEqual(1, cfg.Ocr.WorkerCount, "OcrConfig.WorkerCount default must be 1");

            // Check threshold formula via reflection (internal static)
            MethodInfo threshMi = typeof(OcrWorkerPool).GetMethod("ComputeRescueLatencyThresholdMs", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            AssertTrue(threshMi != null, "ComputeRescueLatencyThresholdMs exists");
            double t30 = (double)threshMi.Invoke(null, new object[] { 30 });
            AssertTrue(t30 >= 28.0 && t30 <= 29.0, "30Hz rescue threshold expected ~28.3ms, got " + t30);
            double t60 = (double)threshMi.Invoke(null, new object[] { 60 });
            AssertEqual(22.0, t60, "60Hz rescue threshold clamped at 22ms");

            // Test queue cap 3 & elastic 2nd rescue worker escalation on drop bursts
            using (BlockingStubOcrEngine stub = new BlockingStubOcrEngine(120))
            {
                OcrWorkerPool pool = new OcrWorkerPool();
                pool.Start(new OcrWorkerPoolOptions
                {
                    WorkerCount = 1,
                    TargetHz = 30,
                    IsSlowEngine = false,
                    OcrEngine = stub
                });
                try
                {
                    AssertEqual(1, pool.ActiveWorkerCount, "Initial active workers == 1");
                    for (int i = 0; i < 12; i++)
                    {
                        byte[] buf = new byte[16 * 16 * 4];
                        buf[0] = (byte)(i + 1);
                        pool.Enqueue(new CapturedFrame(i + 1, DateTime.UtcNow, i * 5.0, buf, 16, 16, null));
                    }
                    Thread.Sleep(250);
                    AssertTrue(pool.OcrQueueDrops >= 3, "Expected >=3 queue drops on burst with single slow worker, got " + pool.OcrQueueDrops);
                    AssertTrue(pool.RescueWorkerActive, "Rescue worker must activate after drop burst");
                    AssertEqual(2, pool.ActiveWorkerCount, "ActiveWorkerCount hard-capped at 2 with rescue active");
                }
                finally
                {
                    pool.SignalStop();
                    pool.Join(2000);
                }
            }
        }

        private static void TestRowStripHashAndFastSoftmax(string repoRoot)
        {
            int w = 64, h = 40;
            byte[] bgra = new byte[w * h * 4];
            for (int i = 0; i < bgra.Length; i += 4) { bgra[i] = 120; bgra[i + 1] = 130; bgra[i + 2] = 140; bgra[i + 3] = 255; }
            ulong h1 = RoiPixelHasher.ComputeRowStripHash64(bgra, w, h, 20.0, 10, 0, w);
            ulong h2 = RoiPixelHasher.ComputeRowStripHash64(bgra, w, h, 20.0, 10, 0, w);
            AssertEqual(h1, h2, "Same row strip produces identical hash");
            bgra[2 * w * 4] = 200; // outside centerY=20 stripH=10 (rows 15..25)
            ulong hOutside = RoiPixelHasher.ComputeRowStripHash64(bgra, w, h, 20.0, 10, 0, w);
            AssertEqual(h1, hOutside, "Edit outside strip does not change row hash");
            bgra[20 * w * 4 + 12] = 250; // inside strip
            ulong hInside = RoiPixelHasher.ComputeRowStripHash64(bgra, w, h, 20.0, 10, 0, w);
            AssertTrue(h1 != hInside, "Edit inside strip changes row hash");

            // Check CtcDecodeWithTop2 fast-path matches high-confidence softmax closely
            string modelPath = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v4.bin");
            if (!File.Exists(modelPath)) modelPath = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v1.bin");
            if (File.Exists(modelPath))
            {
                MiniCnnModel model = MiniCnnModel.Load(modelPath);
                int outT = 6;
                float[] logits = new float[model.NumClasses * outT];
                for (int i = 0; i < logits.Length; i++) logits[i] = -5.0f;
                int charA = model.Chars.IndexOf('1') + 1;
                AssertTrue(charA > 0, "Model alphabet contains '1'");
                logits[0 * outT + 0] = 10.0f;
                logits[charA * outT + 1] = 10.0f; // margin 15 > 6 -> fast path
                logits[0 * outT + 2] = 10.0f;
                logits[charA * outT + 3] = 10.0f;
                logits[0 * outT + 4] = 10.0f;
                logits[0 * outT + 5] = 10.0f;
                MiniCnnWorkspace ws = new MiniCnnWorkspace();
                ws.EnsureForInputWidth(128, model.DstHeight, model.NumClasses);
                double meanP; int firstT, lastT; string alt;
                string decoded = model.CtcDecodeWithTop2(logits, outT, ws, out meanP, out firstT, out lastT, out alt);
                AssertEqual("11", decoded, "CtcDecodeWithTop2 decoded text");
                AssertTrue(meanP > 0.99 && meanP <= 1.0, "Fast-path meanCharProb near 0.998, got " + meanP);
            }
        }

        private static void TestBlipHoldSignFlipAndConsensus(string repoRoot)
        {
            // WorldPositionFusion.ShouldHoldPlanetFrameOnBlip: OFF holds, TRAVELING / TRAVEL_ACTIVE release
            AssertTrue(WorldPositionFusion.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 100.0, 200.0, "SOLAR_SYSTEM", "Stanton2a", 50000.0, "OFF"),
                "QT=OFF must hold planet frame on blip");
            AssertTrue(WorldPositionFusion.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 100.0, 200.0, "SOLAR_SYSTEM", "Stanton2a", 50000.0, "QUANTUM_TRAVEL_STATE_OFF"),
                "QUANTUM_TRAVEL_STATE_OFF must hold planet frame on blip");
            AssertTrue(!WorldPositionFusion.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 100.0, 200.0, "SOLAR_SYSTEM", "Stanton2a", 50000.0, "TRAVELING"),
                "QT=TRAVELING must release planet frame");
            AssertTrue(!WorldPositionFusion.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 100.0, 200.0, "SOLAR_SYSTEM", "Stanton2a", 50000.0, "QUANTUM_TRAVEL_STATE_TRAVELING"),
                "QUANTUM_TRAVEL_STATE_TRAVELING must release planet frame");
            AssertTrue(!WorldPositionFusion.ShouldHoldPlanetFrameOnBlip("PLANET_FIXED", 100.0, 200.0, "SOLAR_SYSTEM", "Stanton2a", 50000.0, "QUANTUM_TRAVEL_ACTIVE"),
                "QUANTUM_TRAVEL_ACTIVE must release planet frame");

            // PhysicsOutlierFilter 2-axis sign flip repair + 20-frame anti-baseline-poisoning
            MethodInfo signFlipMi = typeof(PhysicsOutlierFilter).GetMethod("TryRepairSignFlip", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            AssertTrue(signFlipMi != null, "TryRepairSignFlip exists");
            object[] sfArgs = new object[] { new Vec3(5000.0, 6000.0, 100.0), new Vec3(-5001.0, -6001.0, 100.5), 100.0, 25.0, false, null };
            bool repaired2 = (bool)signFlipMi.Invoke(null, sfArgs);
            AssertTrue(repaired2 && (bool)sfArgs[4], "2-axis sign flip repaired");
            Vec3 repVec = (Vec3)sfArgs[5];
            AssertTrue(repVec != null && repVec.X > 0 && repVec.Y > 0, "Repaired vector restores positive signs");

            PhysicsOutlierFilter filter = new PhysicsOutlierFilter();
            bool rej; Vec3 stab, vel; double? spd;
            filter.Apply("PLANET_FIXED", new Vec3(5000.0, 6000.0, 100.0), "Stanton2a", 1000.0, 0.0, 10.0, "OFF", 1.0, out rej, out stab, out vel, out spd);
            Vec3 flippedPos = new Vec3(-5000.0, 6000.0, 100.0);
            for (int i = 1; i <= 19; i++)
            {
                filter.Apply("PLANET_FIXED", flippedPos, "Stanton2a", 1000.0 + i * 50.0, 0.0, 10.0, "OFF", 1.0, out rej, out stab, out vel, out spd);
                AssertTrue(stab != null && stab.X > 0, "Frame " + i + " sign-flip repaired to positive X");
            }
            filter.Apply("PLANET_FIXED", flippedPos, "Stanton2a", 2000.0, 0.0, 10.0, "OFF", 1.0, out rej, out stab, out vel, out spd);
            AssertTrue(stab != null && stab.X < 0, "20th consecutive consistent sign-flip resets baseline (anti-poisoning)");

            // CtcNumericRescue allows '-' insertion right after 'm'
            string rescSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Ocr", "CtcNumericRescue.cs"));
            AssertTrue(rescSrc.Contains("prevChar == 'm'"), "CtcNumericRescue allows '-' after 'm'");

            // StaticFieldConsensus homoglyph + Levenshtein clustering
            StaticFieldConsensus cons = new StaticFieldConsensus();
            cons.StabilizePlanet("Ell153");
            cons.StabilizePlanet("E11153");
            cons.StabilizePlanet("EII153");
            cons.StabilizePlanet("Cellin");
            string p1 = cons.StabilizePlanet("E1I153");
            AssertTrue(!string.IsNullOrEmpty(p1), "StaticFieldConsensus returns clustered majority");
            cons.Reset();
            cons.StabilizePlayerName("Alpha01", null);
            cons.StabilizePlayerName("A1phaO1", null);
            cons.StabilizePlayerName("Alpha01", null);
            string nm = cons.StabilizePlayerName("AlphaO1", null);
            AssertEqual("Alpha01", nm, "Homoglyph cluster preserves highest-count exact spelling");
        }

        private static void TestSettingsAndHotkeys()
        {
            // HotkeyConfig 3 new fields round-trip
            HotkeyConfig hk = new HotkeyConfig
            {
                ToggleSoloHud = "Ctrl+Alt+S",
                ToggleExtOverlay = "Ctrl+Alt+L",
                QuickExtPing = "Ctrl+Alt+P"
            };
            HotkeyConfig hk2 = HotkeyConfig.FromJsonObject(hk.ToJsonObject());
            AssertEqual("Ctrl+Alt+S", hk2.ToggleSoloHud, "ToggleSoloHud round-trip");
            AssertEqual("Ctrl+Alt+L", hk2.ToggleExtOverlay, "ToggleExtOverlay round-trip");
            AssertEqual("Ctrl+Alt+P", hk2.QuickExtPing, "QuickExtPing round-trip");

            using (ApsilFonts fonts = new ApsilFonts())
            using (SettingsView view = new SettingsView(fonts, "fr", false, true))
            {
                FieldInfo numHzFi = typeof(SettingsView).GetField("_numTargetHz", BindingFlags.Instance | BindingFlags.NonPublic);
                NumericUpDown numHz = numHzFi?.GetValue(view) as NumericUpDown;
                AssertTrue(numHz != null && numHz.Maximum == 30, "SettingsView _numTargetHz.Maximum must be 30");

                FieldInfo leftColFi = typeof(SettingsView).GetField("_leftCol", BindingFlags.Instance | BindingFlags.NonPublic);
                Control leftCol = leftColFi?.GetValue(view) as Control;
                AssertTrue(leftCol != null && leftCol.Controls.Count >= 2, "SettingsView _leftCol contains main card + Streamer OBS card");
            }
        }

        private static void TestSoloHudImprovements()
        {
            // Menu hides even on manual override
            UnifiedTelemetryFrame menuFrame = new UnifiedTelemetryFrame();
            menuFrame.Game.MenuOpen = true;
            AssertEqual(SoloHudLens.Hidden, SoloHudContextResolver.Resolve(menuFrame, SoloHudLensMode.Dogfight),
                "MenuOpen must force SoloHudLens.Hidden even with manual override");

            UnifiedTelemetryFrame gf = new UnifiedTelemetryFrame();
            gf.Game.State = "IN_GAME";
            gf.Game.GameMode = "EA_Elimination";
            gf.Actor.Locomotion = "ON_FOOT";
            AssertEqual(SoloHudLens.FpsEva, SoloHudContextResolver.Resolve(gf, SoloHudLensMode.Auto),
                "ELIMINATION on foot resolves to FpsEva");
            gf.Game.GameMode = "EA_GunRush";
            AssertEqual(SoloHudLens.FpsEva, SoloHudContextResolver.Resolve(gf, SoloHudLensMode.Auto),
                "GUNRUSH on foot resolves to FpsEva");

            // SoloHudPositionPreset + TextOpacity round-trip
            SoloHudConfig cfg = new SoloHudConfig();
            cfg.ApplyPositionPreset(SoloHudPositionPreset.BottomRightMfd);
            cfg.TextOpacity = 0.72;
            AssertEqual(SoloHudPositionPreset.BottomRightMfd, cfg.DetectPositionPreset(), "DetectPositionPreset BottomRightMfd");
            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0720_solohud_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                SoloHudConfig.Save(tmp, cfg);
                SoloHudConfig loaded = SoloHudConfig.LoadOrDefault(tmp);
                AssertTrue(Math.Abs(loaded.TextOpacity - 0.72) < 0.01, "TextOpacity round-trip");
                AssertEqual(SoloHudPositionPreset.BottomRightMfd, loaded.DetectPositionPreset(), "Preset round-trip");
            }
            finally { try { File.Delete(tmp); } catch { } }

            // AvionicsHudDraw paint smoke across all lenses + Minimal V3
            using (Bitmap bmp = new Bitmap(600, 300, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                SoloHudLens[] lenses = { SoloHudLens.Dogfight, SoloHudLens.Racing, SoloHudLens.NavQuantum, SoloHudLens.FpsEva };
                foreach (SoloHudLens lens in lenses)
                {
                    SoloHudConfig c = new SoloHudConfig { Enabled = true, PresetMode = SoloHudPresetMode.Auto, TextOpacity = 0.90 };
                    SoloHudLiveState st = SoloHudLiveState.BuildPreview(lens, c, true, true, true);
                    Size sz = AvionicsHudDraw.GetScaledSize(lens, c, 1.0f);
                    AvionicsHudDraw.RenderCard(g, new Rectangle(10, 10, sz.Width, sz.Height), lens, c, SoloHudContextResolver.BuildPreviewFrame(lens), 6.4, true, false, "fr", 1.0f, true, true, st);
                    c.PresetMode = SoloHudPresetMode.Minimal;
                    Size msz = AvionicsHudDraw.GetScaledSize(lens, c, 1.0f);
                    AvionicsHudDraw.RenderCard(g, new Rectangle(10, 150, msz.Width, msz.Height), lens, c, SoloHudContextResolver.BuildPreviewFrame(lens), 6.4, true, true, "en", 1.0f, false, false, st);
                }
            }

            // SoloHudLayer 600ms hysteresis (instant Hidden) + nearest-edge anchoring
            cfg.Enabled = true;
            using (SoloHudLayer layer = new SoloHudLayer(cfg))
            using (Bitmap bmp = new Bitmap(1920, 1080, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                OverlayRenderContext ctx = new OverlayRenderContext
                {
                    Frame = SoloHudContextResolver.BuildPreviewFrame(SoloHudLens.Dogfight),
                    ScreenBounds = new Rectangle(0, 0, 1920, 1080),
                    FrameSize = new Size(1920, 1080),
                    EffectiveScale = 1.0f,
                    AutoScaleOnly = 1.0f,
                    Language = "fr"
                };
                layer.Render(g, ctx);
                AssertEqual(SoloHudLens.Dogfight, layer.LastResolvedLens, "Initial lens Dogfight");
                AssertTrue(layer.LastBoundsLocal.Right > 1700, "BottomRightMfd right-edge anchored");
                ctx.Frame = SoloHudContextResolver.BuildPreviewFrame(SoloHudLens.FpsEva);
                layer.Render(g, ctx);
                AssertEqual(SoloHudLens.Dogfight, layer.LastResolvedLens, "Hysteresis holds Dogfight before 600ms");
                ctx.Frame.Game.MenuOpen = true;
                layer.Render(g, ctx);
                AssertEqual(SoloHudLens.Hidden, layer.LastResolvedLens, "MenuOpen hides instantly bypassing hysteresis");
            }

            // Headless SoloHudConfigView paint smoke (DarkSlider / DarkCheckChip)
            using (ApsilFonts fonts = new ApsilFonts())
            using (SoloHudConfigView view = new SoloHudConfigView(cfg, "fr", false, tmp, null, null, null, fonts))
            {
                view.Size = new Size(1024, 700);
                using (Bitmap bmp = new Bitmap(1024, 700))
                    view.DrawToBitmap(bmp, new Rectangle(0, 0, 1024, 700));
            }
        }

        private static void AssertTrue(bool cond, string msg) { if (!cond) throw new Exception(msg); }
        private static void AssertEqual<T>(T expected, T actual, string msg)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(msg + " (expected=" + expected + ", actual=" + actual + ")");
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;

namespace Apsil.Agent.Tests
{
    public static class MiniCnnOcrTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            string modelPath = Path.Combine(Path.Combine(repoRoot, "models"), "ocr_mini_cnn_v4.bin");
            string legacyModelPath = Path.Combine(Path.Combine(repoRoot, "models"), "ocr_mini_cnn_v1.bin");
            string envGoldenDir = Environment.GetEnvironmentVariable("APSIL_OCR_GOLDEN_DIR");
            string goldenPath = !string.IsNullOrWhiteSpace(envGoldenDir)
                ? Path.Combine(envGoldenDir, "golden_parity_v4.json")
                : string.Empty;

            ctx.Run("MiniCnn.ModelLoadAndSchema", delegate()
            {
                if (!File.Exists(modelPath))
                {
                    throw new FileNotFoundException("Missing exported Mini-CNN v4 binary.", modelPath);
                }
                MiniCnnModel model = MiniCnnModel.Load(modelPath);
                AssertEqual(4, model.Version, "v4 Version");
                AssertEqual(24, model.DstHeight, "v4 DstHeight");
                AssertEqual(70, model.NumClasses, "v4 NumClasses");
                AssertEqual(3, model.NumDilatedBlocks, "v4 NumDilatedBlocks");
                AssertEqual(69, model.Chars.Length, "v4 Chars.Length");
                AssertTrue(model.Chars.IndexOf('0') >= 0 && model.Chars.IndexOf('9') >= 0, "v4 Alphabet digits");
                AssertTrue(model.Chars.IndexOf('(') >= 0 && model.Chars.IndexOf(')') >= 0, "v4 Alphabet parens");

                if (File.Exists(legacyModelPath))
                {
                    MiniCnnModel legacy = MiniCnnModel.Load(legacyModelPath);
                    AssertEqual(3, legacy.Version, "v3 fallback Version");
                    AssertEqual(16, legacy.DstHeight, "v3 fallback DstHeight");
                    AssertEqual(70, legacy.NumClasses, "v3 fallback NumClasses");
                    AssertEqual(2, legacy.NumDilatedBlocks, "v3 fallback NumDilatedBlocks");
                    AssertEqual(69, legacy.Chars.Length, "v3 fallback Chars.Length");
                }
            });

            ctx.Run("MiniCnn.PerFieldCtcConfidencePopulated", delegate()
            {
                if (!File.Exists(modelPath))
                {
                    throw new FileNotFoundException("Missing exported Mini-CNN binary.", modelPath);
                }
                using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                using (Bitmap bmp = SyntheticTestFixtures.CreateDisplayInfoBitmap())
                {
                    byte[] bgraBuf = null;
                    byte[] bgra = BgraBitmapUtil.ExtractBgra(bmp, ref bgraBuf);
                    DisplayInfoSnapshot snap = engine.RecognizeSnapshot(bgra, bmp.Width, bmp.Height, delegate() { return bmp; });
                    AssertTrue(snap != null && snap.HasUsableData, "Snapshot usable");
                    AssertTrue(snap.PosCtcConf.HasValue && snap.PosCtcConf.Value > 0.0 && snap.PosCtcConf.Value <= 1.0,
                        "PosCtcConf in (0, 1], got " + (snap.PosCtcConf.HasValue ? snap.PosCtcConf.Value.ToString(CultureInfo.InvariantCulture) : "null"));
                    AssertTrue(snap.CamDirCtcConf.HasValue && snap.CamDirCtcConf.Value > 0.0 && snap.CamDirCtcConf.Value <= 1.0,
                        "CamDirCtcConf in (0, 1], got " + (snap.CamDirCtcConf.HasValue ? snap.CamDirCtcConf.Value.ToString(CultureInfo.InvariantCulture) : "null"));
                }
            });

            ctx.Run("MiniCnn.BitExactPythonLogitParity", delegate()
            {
                if (!File.Exists(goldenPath))
                {
                    Console.WriteLine("    [Skip] golden_parity_v4.json not present locally (gitignored).");
                    return;
                }
                MiniCnnModel model = MiniCnnModel.Load(modelPath);
                MiniCnnWorkspace ws = new MiniCnnWorkspace();
                string json = File.ReadAllText(goldenPath, Encoding.UTF8);
                List<object> samples = JsonUtil.Parse(json) as List<object>;
                AssertTrue(samples != null && samples.Count >= 5, "Expected >= 5 golden parity samples");

                double globalMaxDelta = 0.0;
                for (int i = 0; i < samples.Count; i++)
                {
                    Dictionary<string, object> s = samples[i] as Dictionary<string, object>;
                    AssertTrue(s != null, "Golden sample object");
                    int w = Convert.ToInt32(s["w"], CultureInfo.InvariantCulture);
                    int outC = Convert.ToInt32(s["out_c"], CultureInfo.InvariantCulture);
                    int outTExpected = Convert.ToInt32(s["out_t"], CultureInfo.InvariantCulture);
                    string expectedDecoded = Convert.ToString(s["decoded"], CultureInfo.InvariantCulture);
                    string inputB64 = Convert.ToString(s["input_b64"], CultureInfo.InvariantCulture);
                    string logitsB64 = Convert.ToString(s["logits_b64"], CultureInfo.InvariantCulture);

                    byte[] inBytes = Convert.FromBase64String(inputB64);
                    float[] inFloats = new float[inBytes.Length / 4];
                    Buffer.BlockCopy(inBytes, 0, inFloats, 0, inBytes.Length);

                    byte[] expBytes = Convert.FromBase64String(logitsB64);
                    float[] expLogits = new float[expBytes.Length / 4];
                    Buffer.BlockCopy(expBytes, 0, expLogits, 0, expBytes.Length);

                    int outT;
                    float[] actualLogits = model.ForwardToArray(inFloats, w, ws, out outT);
                    AssertEqual(outTExpected, outT, "outT sample " + i);
                    AssertEqual(outC * outTExpected, actualLogits.Length, "logits length sample " + i);

                    double maxDelta = 0.0;
                    for (int k = 0; k < actualLogits.Length; k++)
                    {
                        double d = Math.Abs((double)actualLogits[k] - (double)expLogits[k]);
                        if (d > maxDelta) maxDelta = d;
                    }
                    if (maxDelta > globalMaxDelta) globalMaxDelta = maxDelta;
                    AssertTrue(maxDelta < 1e-4, "Sample " + i + " max |delta|=" + maxDelta.ToString("E3", CultureInfo.InvariantCulture));

                    double prob;
                    string actualDecoded = model.CtcGreedyDecode(actualLogits, outT, ws.TextBuf, out prob);
                    AssertEqual(expectedDecoded, actualDecoded, "Decoded text sample " + i);
                }
                Console.WriteLine("    [Parity] Python<->C# max |delta| = " + globalMaxDelta.ToString("E2", CultureInfo.InvariantCulture) + " across " + samples.Count + " samples");
            });

            ctx.Run("MiniCnn.RowGridDetectorAccuracy", delegate()
            {
                using (Bitmap bmp = SyntheticTestFixtures.CreateDisplayInfoBitmap())
                {
                    byte[] bgra = null;
                    RowGridBuffers rbuf = new RowGridBuffers();
                    bgra = BgraBitmapUtil.ExtractBgra(bmp, ref bgra);
                    RowGridResult grid = RowGridDetector.Detect(bgra, bmp.Width, bmp.Height, rbuf);
                    AssertTrue(grid.Pitch >= 10.0 && grid.Pitch <= 28.0, "Synthetic pitch=" + grid.Pitch.ToString("F2", CultureInfo.InvariantCulture));
                    AssertTrue(grid.Centers.Length >= 6, "Synthetic rows=" + grid.Centers.Length);
                    AssertTrue(grid.StripHeight >= 13 && grid.StripHeight <= 30, "StripHeight=" + grid.StripHeight);
                }
            });

            ctx.Run("MiniCnn.SampleSyntheticEndToEnd", delegate()
            {
                using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                using (Bitmap bmp = SyntheticTestFixtures.CreateDisplayInfoBitmap())
                {
                    IList<string> lines = engine.RecognizeLines(bmp);
                    DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines);
                    AssertEqual("PLANET_FIXED", snap.WorldFrame, "WorldFrame");
                    AssertTrue(snap.WorldPosM != null, "WorldPosM != null");
                    AssertNear(-811597.543805, snap.WorldPosM.X, 1.0, "WorldPosM.X");
                    AssertNear(578733.512772, snap.WorldPosM.Y, 1.0, "WorldPosM.Y");
                    AssertNear(-103952.351270, snap.WorldPosM.Z, 1.0, "WorldPosM.Z");
                    AssertTrue(snap.ShipLocalPosM != null, "ShipLocalPosM != null");
                    AssertNear(0.0, snap.ShipLocalPosM.X, 0.1, "ShipLocalPosM.X");
                    AssertNear(5.06, snap.ShipLocalPosM.Y, 0.1, "ShipLocalPosM.Y");
                    AssertNear(0.47, snap.ShipLocalPosM.Z, 0.1, "ShipLocalPosM.Z");
                    AssertTrue(!string.IsNullOrEmpty(snap.Planet) &&
                               string.Equals(snap.Planet, "stanton4", StringComparison.OrdinalIgnoreCase),
                               "Planet=" + (snap.Planet ?? "null"));
                    AssertTrue(!string.IsNullOrEmpty(snap.CurrentLocation) &&
                               string.Equals(snap.CurrentLocation, "Stanton4", StringComparison.OrdinalIgnoreCase),
                               "CurrentLocation=" + (snap.CurrentLocation ?? "null"));

                    // Verify 2nd consecutive call matches
                    IList<string> fastLines = engine.RecognizeLines(bmp);
                    DisplayInfoSnapshot fastSnap = DisplayInfoParser.ParseLines(fastLines);
                    AssertEqual("PLANET_FIXED", fastSnap.WorldFrame, "FastPath WorldFrame");
                    AssertTrue(fastSnap.WorldPosM != null, "FastPath WorldPosM != null");
                    AssertNear(-811597.543805, fastSnap.WorldPosM.X, 1.0, "FastPath WorldPosM.X");
                    AssertNear(578733.512772, fastSnap.WorldPosM.Y, 1.0, "FastPath WorldPosM.Y");
                    AssertNear(-103952.351270, fastSnap.WorldPosM.Z, 1.0, "FastPath WorldPosM.Z");
                }
            });

            ctx.Run("MiniCnn.SingleThreadLatencyBenchmark", delegate()
            {
                using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                using (Bitmap bmp = SyntheticTestFixtures.CreateDisplayInfoBitmap())
                {
                    engine.RecognizeLines(bmp);
                    OcrGridDiagnostic warmDiag = engine.GetGridDiagnosticSnapshot();
                    long baseFullScans = warmDiag.FullScanCount;
                    long baseFallbacks = engine.WinRtFallbacks;
                    const int runs = 10;
                    double[] times = new double[runs];
                    long[] allocs = new long[runs];
                    Stopwatch sw = new Stopwatch();
                    for (int i = 0; i < runs; i++)
                    {
                        long a0 = GC.GetAllocatedBytesForCurrentThread();
                        sw.Restart();
                        IList<string> lines = engine.RecognizeLines(bmp);
                        sw.Stop();
                        times[i] = sw.Elapsed.TotalMilliseconds;
                        allocs[i] = GC.GetAllocatedBytesForCurrentThread() - a0;
                        AssertTrue(lines != null && lines.Count >= 4, "Fast-path lines");
                    }
                    OcrGridDiagnostic endDiag = engine.GetGridDiagnosticSnapshot();
                    long resyncs = endDiag.FullScanCount - baseFullScans;
                    long fbDelta = engine.WinRtFallbacks - baseFallbacks;
                    double sum = 0.0;
                    for (int i = 0; i < runs; i++) sum += times[i];
                    double avg = sum / runs;
                    Array.Sort(times);
                    double p95 = times[Math.Min(runs - 1, (int)Math.Ceiling(runs * 0.95) - 1)];
                    Console.WriteLine(
                        "    [Bench] MiniCNN 1-thread steady-state: avg=" +
                        avg.ToString("F2", CultureInfo.InvariantCulture) + " ms | p95=" +
                        p95.ToString("F2", CultureInfo.InvariantCulture) + " ms | resyncs=" +
                        resyncs + " | fb=" + fbDelta + " | alloc0=" +
                        (allocs[0] / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + "KB");
                    AssertEqual(0L, resyncs, "Unexpected resyncs during steady-state benchmark");
                    AssertEqual(0L, fbDelta, "Unexpected WinRT fallbacks during steady-state benchmark");
                    AssertTrue(avg <= 35.0, "Single-thread avg latency too high: " + avg.ToString("F2", CultureInfo.InvariantCulture) + " ms");
                }
            });

            ctx.Run("MiniCnn.WorkerThreadSafety", delegate()
            {
                using (MiniCnnOcrEngine master = new MiniCnnOcrEngine(modelPath, "en-US", true))
                {
                    byte[] imgBytes = SyntheticTestFixtures.CreateDisplayInfoPngBytes();
                    int failures = 0;
                    string firstError = null;
                    Thread[] threads = new Thread[3];
                    for (int t = 0; t < threads.Length; t++)
                    {
                        threads[t] = new Thread(delegate()
                        {
                            try
                            {
                                using (IOcrEngine worker = master.CreateWorkerInstance())
                                using (MemoryStream ms = new MemoryStream(imgBytes, false))
                                using (Bitmap bmp = new Bitmap(ms))
                                {
                                    for (int k = 0; k < 3; k++)
                                    {
                                        IList<string> lines = worker.RecognizeLines(bmp);
                                        DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines);
                                        if (snap.WorldPosM == null)
                                        {
                                            throw new InvalidOperationException("Worker returned null WorldPosM.");
                                        }
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                Interlocked.Increment(ref failures);
                                if (firstError == null) firstError = ex.Message;
                            }
                        });
                        threads[t].Start();
                    }
                    for (int t = 0; t < threads.Length; t++)
                    {
                        threads[t].Join();
                    }
                    AssertEqual(0, failures, "Worker failures: " + (firstError ?? string.Empty));
                    AssertEqual(9L, master.AtlasHits, "Total worker hits");
                }
            });

            ctx.Run("MiniCnn.ConfigEngineModeRoundTrip", delegate()
            {
                string[] modes = new string[] { "Auto", "MiniCnn", "WinRtOnly" };
                for (int i = 0; i < modes.Length; i++)
                {
                    ClientConfig cfg = new ClientConfig();
                    cfg.Ocr.EngineMode = modes[i];
                    string json = JsonUtil.Serialize(cfg.ToJsonObject());
                    ClientConfig parsed = ClientConfig.FromJsonObject(JsonUtil.ParseObject(json));
                    AssertEqual(modes[i], parsed.Ocr.EngineMode, "Round-trip " + modes[i]);
                }

                ClientConfig legacyAtlas = new ClientConfig();
                legacyAtlas.Ocr.EngineMode = "Atlas";
                legacyAtlas.NormalizeAndClamp();
                AssertEqual("Auto", legacyAtlas.Ocr.EngineMode, "Legacy Atlas -> Auto");

                ClientConfig alias = new ClientConfig();
                alias.Ocr.EngineMode = "cnn";
                alias.NormalizeAndClamp();
                AssertEqual("MiniCnn", alias.Ocr.EngineMode, "Alias cnn -> MiniCnn");

                string resolved = ConfigStore.ResolveModelPath(Path.Combine(Path.Combine(repoRoot, "config"), "client.example.json"));
                AssertTrue(File.Exists(resolved), "ResolveModelPath exists: " + resolved);
                AssertEqual("ocr_mini_cnn_v4.bin", Path.GetFileName(resolved), "ResolveModelPath default must be v4");
            });

            ctx.Run("MiniCnn.CamDirMirrorLockBreaksCleanly", delegate()
            {
                Vec3 last = null;
                double lastMs = 0.0;
                Vec3 pending = null;
                int confirms = 0;
                int repairs = 0;
                bool glitch;

                // Seed mirror baseline at +106
                Vec3 f0 = TelemetryFusionEngine.FilterCamDirStepForTest(new Vec3(106, -21, -26), 0.0, ref last, ref lastMs, ref pending, ref confirms, ref repairs, out glitch);
                AssertTrue(!glitch && Math.Abs(f0.X - 106.0) < 0.001, "Initial CamDir +106");

                // First 2 negative-sign frames may be repaired to +106/+104
                Vec3 r1 = TelemetryFusionEngine.FilterCamDirStepForTest(new Vec3(-106, -21, -26), 33.0, ref last, ref lastMs, ref pending, ref confirms, ref repairs, out glitch);
                AssertTrue(glitch && Math.Abs(r1.X - 106.0) < 0.001 && repairs == 1, "1st repair allowed");
                Vec3 r2 = TelemetryFusionEngine.FilterCamDirStepForTest(new Vec3(-104, -20, -26), 66.0, ref last, ref lastMs, ref pending, ref confirms, ref repairs, out glitch);
                AssertTrue(glitch && Math.Abs(r2.X - 104.0) < 0.001 && repairs == 2, "2nd repair allowed");

                // Next 3 consistent negative-sign frames (-102, -100, -98) MUST break out of mirror lock
                Vec3 b1 = TelemetryFusionEngine.FilterCamDirStepForTest(new Vec3(-102, -20, -25), 99.0, ref last, ref lastMs, ref pending, ref confirms, ref repairs, out glitch);
                AssertTrue(Math.Abs(b1.X - 104.0) < 0.001 && confirms == 1, "Hold on 1st post-cap frame");
                Vec3 b2 = TelemetryFusionEngine.FilterCamDirStepForTest(new Vec3(-100, -19, -25), 132.0, ref last, ref lastMs, ref pending, ref confirms, ref repairs, out glitch);
                AssertTrue(Math.Abs(b2.X - 104.0) < 0.001 && confirms == 2, "Hold on 2nd post-cap frame");
                Vec3 b3 = TelemetryFusionEngine.FilterCamDirStepForTest(new Vec3(-98, -19, -24), 165.0, ref last, ref lastMs, ref pending, ref confirms, ref repairs, out glitch);
                AssertNear(-98.0, b3.X, 0.001, "Mirror lock broken on 3rd consistent frame");
                AssertEqual(0, repairs, "Consecutive repairs reset after resync");
            });

            ctx.Run("MiniCnn.CamPosParserNoiseAndRootCrossCheck", delegate()
            {
                // Glued 6-decimal coordinates
                DisplayInfoSnapshot s1 = DisplayInfoParser.ParseLines(new string[]
                {
                    "CamPos Planet Zone: 197191.739246642276.879474 743902.750152"
                });
                AssertEqual("PLANET_FIXED", s1.WorldFrame, "Glued CamPos frame");
                AssertTrue(s1.WorldPosM != null, "Glued CamPos WorldPosM != null");
                AssertNear(197191.739246, s1.WorldPosM.X, 0.001, "Glued X");
                AssertNear(642276.879474, s1.WorldPosM.Y, 0.001, "Glued Y");
                AssertNear(743902.750152, s1.WorldPosM.Z, 0.001, "Glued Z");

                // Decimal read as space + noisy micrometer letter + CaNmPos header
                DisplayInfoSnapshot s2 = DisplayInfoParser.ParseLines(new string[]
                {
                    "CaNmPos Planet Zone: 199514.220700 642183 713828 743188.8i3204"
                });
                AssertEqual("PLANET_FIXED", s2.WorldFrame, "Noisy CamPos frame");
                AssertTrue(s2.WorldPosM != null, "Noisy CamPos WorldPosM != null");
                AssertNear(199514.220700, s2.WorldPosM.X, 0.001, "Noisy X");
                AssertNear(642183.713828, s2.WorldPosM.Y, 0.001, "Noisy Y");
                AssertNear(743188.813204, s2.WorldPosM.Z, 0.001, "Noisy Z");

                // crop_002105 regression: healthy CamPos MUST NOT be overwritten by glitched Zone: Root
                DisplayInfoSnapshot s3 = DisplayInfoParser.ParseLines(new string[]
                {
                    "Zone: Root Pos: 199.8411km 649.9164km 743.7208km",
                    "CamPos Planet Zone: 199841.089485 640916.359131 743720.763657"
                });
                AssertEqual("PLANET_FIXED", s3.WorldFrame, "Pristine CamPos frame");
                AssertNear(199841.089485, s3.WorldPosM.X, 0.001, "Pristine CamPos X kept");
                AssertNear(640916.359131, s3.WorldPosM.Y, 0.001, "Pristine CamPos Y NOT overwritten by glitched Root");
                AssertNear(743720.763657, s3.WorldPosM.Z, 0.001, "Pristine CamPos Z kept");

                // 3-way same-frame zone consensus: glitched Zone: planet repaired from agreeing SolarSystem + Root (crop_002170/2240)
                DisplayInfoSnapshot s3way = DisplayInfoParser.ParseLines(new string[]
                {
                    "Zone: planet Pos: 199.8395km 649.9149km 743.7205km",
                    "Zone: SolarSystem_200000000001 Pos: 199.8395km 640.9149km 743.7205km",
                    "Zone: Root Pos: 199.8395km 640.9149km 743.7205km"
                });
                AssertEqual("PLANET_COARSE", s3way.WorldFrame, "3-way consensus frame");
                AssertNear(199839.5, s3way.WorldPosM.X, 0.1, "3-way consensus X");
                AssertNear(640914.9, s3way.WorldPosM.Y, 0.1, "3-way consensus Y repaired from Solar+Root");
                AssertNear(743720.5, s3way.WorldPosM.Z, 0.1, "3-way consensus Z");

                // Distant SolarSystem frame (Cellin-like) must NOT alter planetCoarsePos or CamPos
                DisplayInfoSnapshot s4 = DisplayInfoParser.ParseLines(new string[]
                {
                    "Zone: OOC_Stanton_2a_Cellin Pos: 9.6769km -418.4509km 200.0951km",
                    "Zone: SolarSystem_2000000000001 Pos: -18987221.5104km -2709162.6305km 200.0951km",
                    "Zone: Root Pos: -18987221.5104km -2709162.6305km 200.0951km",
                    "CamPos Planet Zone: 9676.901597 -418450.879080 200095.064397"
                });
                AssertEqual("PLANET_FIXED", s4.WorldFrame, "Distant SolarSystem frame");
                AssertNear(9676.901597, s4.WorldPosM.X, 0.001, "Distant SolarSystem CamPos X untouched");
                AssertNear(-418450.879080, s4.WorldPosM.Y, 0.001, "Distant SolarSystem CamPos Y untouched");
                AssertNear(200095.064397, s4.WorldPosM.Z, 0.001, "Distant SolarSystem CamPos Z untouched");
                AssertTrue(s4.PlanetCoarsePosM != null, "Distant SolarSystem PlanetCoarsePosM != null");
                AssertNear(9676.9, s4.PlanetCoarsePosM.X, 0.5, "Distant SolarSystem PlanetCoarse X untouched");
                AssertNear(-418450.9, s4.PlanetCoarsePosM.Y, 0.5, "Distant SolarSystem PlanetCoarse Y untouched");
            });

            ctx.Run("MiniCnn.TransitionsAndMultiEnvironment", delegate()
            {
                using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                {
                    // (a) Planet in-ship -> On-foot (ship zone removed, rows shift up by 1)
                    string[] planetShip = new string[]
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
                        "Radius: 1000000.000000 ElevationUnderCam: 2050.000000 Altitude 120.000000",
                        "Component updates: 5000, Events handled: 100"
                    };
                    string[] planetOnFoot = new string[]
                    {
                        "Client: skollatine Id: 204100509301",
                        "CamDir: 15 2 -88 FOV: 71 Focal: 3.00 FStop: 64.0",
                        "Zone: planet Pos: 199.5100km 642.2050km 743.1020km",
                        "Zone: SolarSystem_2000000000001 Pos: 199.5100km 642.2050km 743.1020km",
                        "Zone: Root Pos: 199.5100km 642.2050km 743.1020km",
                        "FPS 120.0 [90..140], - 8.3ms [8.0ms]",
                        "Phys: 0.0ms Stall: 0.0ms Event: 0.0ms",
                        "RL: entities: 3500, tick: 0.12ms, MTSync: 0.15ms",
                        "Working Set (OS): 11.00 GiB Committed (OS): 18.00 GiB",
                        "Render: MT: 6.0ms RT: 4.0ms GPU: 5.0ms",
                        "Graphics Renderer : Vulkan (FSR AA)",
                        "VRAM(MB): 7000 / 23748",
                        "Current player location : Stanton1",
                        "Planet:planet (Load Complete)",
                        "CamPos Planet Zone: 199510.123456 642205.234567 743102.345678",
                        "Radius: 1000000.000000 ElevationUnderCam: 2050.000000 Altitude 1.800000",
                        "Component updates: 5000, Events handled: 100"
                    };
                    string[] deepSpace = new string[]
                    {
                        "Client: skollatine Id: 204100509301",
                        "CamDir: 25 -10 120 FOV: 71 Focal: 3.00 FStop: 64.0",
                        "Zone: ANVL_Arrow_200000026128 Pos: 0.00m 5.50m 0.54m",
                        "Zone: SolarSystem_2000000000001 Pos: 12000.5000km -5000.2500km 300.1250km",
                        "Zone: Root Pos: 12000.5000km -5000.2500km 300.1250km",
                        "FPS 160.0 [120..180], - 6.2ms [6.0ms]",
                        "Phys: 0.0ms Stall: 0.0ms Event: 0.0ms",
                        "RL: entities: 2000, tick: 0.08ms, MTSync: 0.12ms",
                        "Working Set (OS): 10.00 GiB Committed (OS): 16.00 GiB",
                        "Render: MT: 5.0ms RT: 3.0ms GPU: 4.0ms",
                        "Graphics Renderer : Vulkan (FSR AA)",
                        "VRAM(MB): 6500 / 23748",
                        "Current player location : INVALID LOCATION ID",
                        "No Current Planet",
                        "Component updates: 3000, Events handled: 50"
                    };
                    string[] nested5Zones = new string[]
                    {
                        "Client: skollatine Id: 204100509301",
                        "CamDir: 0 5 10 FOV: 71 Focal: 3.00 FStop: 64.0",
                        "Zone: ANVL_Arrow_200000026128 Pos: 0.00m 5.50m 0.54m",
                        "Zone: RSI_Polaris_200000099999 Pos: 1.50m -2.00m 0.80m",
                        "Zone: OOC_Stanton_2a_Cellin Pos: 100.0000km 200.0000km 300.0000km",
                        "Zone: SolarSystem_2000000000001 Pos: 400.0000km 500.0000km 600.0000km",
                        "Zone: Root Pos: 400.0000km 500.0000km 600.0000km",
                        "FPS 100.0 [80..120], - 10.0ms [9.5ms]",
                        "Phys: 0.0ms Stall: 0.0ms Event: 0.0ms",
                        "RL: entities: 4000, tick: 0.15ms, MTSync: 0.20ms",
                        "Working Set (OS): 12.00 GiB Committed (OS): 19.00 GiB",
                        "Render: MT: 7.0ms RT: 5.0ms GPU: 6.0ms",
                        "Graphics Renderer : Vulkan (FSR AA)",
                        "VRAM(MB): 8000 / 23748",
                        "Current player location : INVALID LOCATION ID",
                        "No Current Planet",
                        "Component updates: 4500, Events handled: 80"
                    };

                    using (Bitmap bmpShip = RenderSyntheticDisplayInfo(planetShip))
                    using (Bitmap bmpFoot = RenderSyntheticDisplayInfo(planetOnFoot))
                    using (Bitmap bmpSpace = RenderSyntheticDisplayInfo(deepSpace))
                    using (Bitmap bmpNested = RenderSyntheticDisplayInfo(nested5Zones))
                    {
                        DisplayInfoSnapshot sShip = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmpShip));
                        AssertEqual("PLANET_FIXED", sShip.WorldFrame, "In-ship planet frame");
                        AssertNear(199500.123456, sShip.WorldPosM.X, 2.0, "In-ship CamPos X");

                        // On-foot transition: 1 row removed -> must immediately recover CamPos on frame 1 and stay fast on frame 2
                        DisplayInfoSnapshot sFoot1 = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmpFoot));
                        AssertEqual("PLANET_FIXED", sFoot1.WorldFrame, "On-foot transition frame 1");
                        AssertNear(199510.123456, sFoot1.WorldPosM.X, 2.0, "On-foot CamPos X frame 1");
                        DisplayInfoSnapshot sFoot2 = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmpFoot));
                        AssertEqual("PLANET_FIXED", sFoot2.WorldFrame, "On-foot fast-path frame 2");
                        AssertNear(199510.123456, sFoot2.WorldPosM.X, 2.0, "On-foot CamPos X frame 2");

                        // Deep space transition: No Current Planet -> CachedPlanet cleared, full-scan returns SOLAR_SYSTEM/ROOT, fast-path returns ROOT
                        DisplayInfoSnapshot sSpace1 = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmpSpace));
                        AssertTrue(sSpace1.WorldFrame == "SOLAR_SYSTEM" || sSpace1.WorldFrame == "ROOT",
                            "Deep space frame 1 expected SOLAR_SYSTEM or ROOT, got '" + sSpace1.WorldFrame + "'");
                        AssertTrue(string.IsNullOrEmpty(sSpace1.Planet), "Deep space cleared planet (got '" + (sSpace1.Planet ?? "") + "')");
                        DisplayInfoSnapshot sSpace2 = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmpSpace));
                        AssertEqual("ROOT", sSpace2.WorldFrame, "Deep space fast-path frame 2");
                        AssertTrue(string.IsNullOrEmpty(sSpace2.Planet), "Deep space fast-path planet still cleared");
                        AssertNear(12000500.0, sSpace2.WorldPosM.X, 500.0, "Deep space Root X");

                        // 5 nested Zone: rows (rows 2..6) -> row 6 Zone: Root MUST be discovered
                        DisplayInfoSnapshot sNested = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmpNested));
                        AssertTrue(sNested.SolarPosM != null, "5-zone nested SolarPosM != null");
                        AssertNear(400000.0, sNested.SolarPosM.X, 500.0, "5-zone nested Root X");
                    }
                }
            });

            ctx.Run("MiniCnn.OnFootWithoutCamPosFastPath", delegate()
            {
                string[] onFootNoCamPos = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: -4 34 112 FOV: 71 Focal: 3.00 FStop: 64.0",
                    "Zone: planet Pos: 199.8395km 640.9149km 743.7205km",
                    "Zone: SolarSystem_200000000001 Pos: 199.8395km 640.9149km 743.7205km",
                    "Zone: Root Pos: 199.8395km 640.9149km 743.7205km",
                    "FPS 110.0 [85..130], - 9.1ms [8.5ms]",
                    "Phys: 0.0ms Stall: 0.0ms Event: 0.0ms",
                    "RL: entities: 3500, tick: 0.12ms, MTSync: 0.15ms",
                    "Working Set (OS): 11.00 GiB Committed (OS): 18.00 GiB",
                    "Render: MT: 6.0ms RT: 4.0ms GPU: 5.0ms",
                    "Graphics Renderer : Vulkan (FSR AA)",
                    "VRAM(MB): 9800 / 23748",
                    "Current player location : Stanton1",
                    "Planet:planet (Load Complete)",
                    "Radius: 1000000.000000 ElevationUnderCam: 1908.437500 Altitude 3.660642",
                    "Component updates: 5000, Events handled: 100"
                };
                string[] backInShip = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: 12 4 -90 FOV: 71 Focal: 3.00 FStop: 64.0",
                    "Zone: ANVL_Arrow_200000050518 Pos: 0.00m 5.50m 0.54m",
                    "Zone: planet Pos: 199.8400km 640.9150km 743.7210km",
                    "Zone: SolarSystem_200000000001 Pos: 199.8400km 640.9150km 743.7210km",
                    "Zone: Root Pos: 199.8400km 640.9150km 743.7210km",
                    "FPS 120.0 [90..140], - 8.3ms [8.0ms]",
                    "Phys: 0.0ms Stall: 0.0ms Event: 0.0ms",
                    "RL: entities: 3500, tick: 0.12ms, MTSync: 0.15ms",
                    "Working Set (OS): 11.00 GiB Committed (OS): 18.00 GiB",
                    "Render: MT: 6.0ms RT: 4.0ms GPU: 5.0ms",
                    "Graphics Renderer : Vulkan (FSR AA)",
                    "VRAM(MB): 9800 / 23748",
                    "Current player location : Stanton1",
                    "Planet:planet (Load Complete)",
                    "CamPos Planet Zone: 199840.123456 640915.234567 743721.345678",
                    "Radius: 1000000.000000 ElevationUnderCam: 1908.437500 Altitude 4.500000",
                    "Component updates: 5000, Events handled: 100"
                };

                using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
                using (Bitmap bmpFoot = RenderSyntheticDisplayInfo(onFootNoCamPos))
                using (Bitmap bmpShip = RenderSyntheticDisplayInfo(backInShip))
                {
                    DisplayInfoSnapshot s0 = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmpFoot));
                    AssertEqual(0L, engine.WinRtFallbacks, "ON_FOOT full-scan WinRtFallbacks");
                    AssertEqual("PLANET_COARSE", s0.WorldFrame, "ON_FOOT full-scan WorldFrame");
                    AssertTrue(!string.IsNullOrEmpty(s0.Planet) && s0.Planet.IndexOf("planet", StringComparison.OrdinalIgnoreCase) >= 0,
                        "ON_FOOT full-scan Planet=" + (s0.Planet ?? "null"));
                    AssertNear(199839.5, s0.WorldPosM.X, 1.0, "ON_FOOT full-scan X");

                    // 5 consecutive fast-path frames MUST stay fast (no self-heal thrashing)
                    Stopwatch sw = new Stopwatch();
                    double totalMs = 0.0;
                    for (int k = 0; k < 5; k++)
                    {
                        sw.Restart();
                        DisplayInfoSnapshot sk = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmpFoot));
                        sw.Stop();
                        totalMs += sw.Elapsed.TotalMilliseconds;
                        AssertEqual("PLANET_COARSE", sk.WorldFrame, "ON_FOOT fast-path " + k + " WorldFrame");
                        AssertTrue(!string.IsNullOrEmpty(sk.Planet) && sk.Planet.IndexOf("planet", StringComparison.OrdinalIgnoreCase) >= 0,
                            "ON_FOOT fast-path " + k + " Planet=" + (sk.Planet ?? "null"));
                        AssertNear(199839.5, sk.WorldPosM.X, 1.0, "ON_FOOT fast-path " + k + " X");
                    }
                    double avgMs = totalMs / 5.0;
                    Console.WriteLine("    [Bench] ON_FOOT fast-path (no CamPos): avg=" + avgMs.ToString("F2", CultureInfo.InvariantCulture) + " ms");
                    AssertTrue(avgMs <= 50.0, "ON_FOOT fast-path avg latency too high: " + avgMs.ToString("F2", CultureInfo.InvariantCulture) + " ms");
                    AssertEqual(0L, engine.WinRtFallbacks, "ON_FOOT fast-path WinRtFallbacks");

                    // Re-entering ship MUST immediately recover PLANET_FIXED
                    DisplayInfoSnapshot sBack = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmpShip));
                    AssertEqual("PLANET_FIXED", sBack.WorldFrame, "Back in ship WorldFrame");
                    AssertNear(199840.123456, sBack.WorldPosM.X, 2.0, "Back in ship CamPos X");
                }
            });

            ctx.Run("MiniCnn.GluedCamDirAndFovRecovery", delegate()
            {
                AssertGluedCamDir("CamDir: -48 39 -132FOV:71Focal:3.00 FStop:_64.0", -48, 39, -132, 71);
                AssertGluedCamDir("CamDir: -40 -31-60_F0V71Focal:3.00 FStop:04.0", -40, -31, -60, 71);
                AssertGluedCamDir("CamDir: -24 3348 FOVI_71 FOca14.3.00 FStop:64.0", -24, 33, 48, 71);
                AssertGluedCamDir("CamDir:23 29130 FOV:71Focal:3.00 FSton_64.0", 23, 29, 130, 71);
                AssertGluedCamDir("CamDir: -2738 44 FOV: 71 Focal: 3.00 FStop: 64.0", -27, 38, 44, 71);
                AssertGluedCamDir("CamDir: -29 3742 FOV: 71 Focal: 3.00 FStop: 64.0", -29, 37, 42, 71);

                // Ambiguous 2-token line must NOT fabricate CamDir, while FOV is recovered
                DisplayInfoSnapshot amb = DisplayInfoParser.ParseLines(new string[]
                {
                    "CamDir: 513-82_FOV71 Focal:3.00 FStop: 04.0"
                });
                AssertTrue(amb.CamDir == null, "Ambiguous CamDir must remain null");
                AssertTrue(amb.FovDeg.HasValue && Math.Abs(amb.FovDeg.Value - 71.0) < 0.01, "Ambiguous line FOV=71");
            });

            ctx.Run("MiniCnn.TemporalPerAxisRepairAndOnFootCoarseRescue", delegate()
            {
                PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5);
                bool rejected;
                Vec3 outPos, outVel;
                double? outSpd;

                // Seed baseline near crop_000633
                filter.Apply("PLANET_FIXED", new Vec3(199564.0, 642873.0, 743088.0), "Stanton1", 0.0, 12.0, 20.0, null, 1.0,
                    out rejected, out outPos, out outVel, out outSpd);
                AssertTrue(!rejected, "Baseline seeded");

                // crop_000633: CamPos.Y glitched (662873 vs 642873), Root.X glitched (193564 vs 199564) -> hybrid keeps CamPos.X/Z + Root.Y
                Vec3 primaryBad = new Vec3(199564.1211, 662873.4012, 743088.636);
                Vec3 rootPartial = new Vec3(193564.1, 642873.4, 743088.6);
                filter.Apply("PLANET_FIXED", primaryBad, "Stanton1", 33.3, 12.0, 20.0, null, 1.0,
                    out rejected, out outPos, out outVel, out outSpd);
                AssertTrue(rejected, "Glitched CamPos rejected initially");
                bool repaired = filter.TryRepairAxesFromAlternate("PLANET_FIXED", primaryBad, rootPartial, "Stanton1", 33.3, 12.0, 20.0, null, 1.0,
                    out outPos, out outVel, out outSpd);
                AssertTrue(repaired, "TryRepairAxesFromAlternate repaired crop_000633");
                AssertNear(199564.1211, outPos.X, 0.001, "Hybrid X kept from CamPos");
                AssertNear(642873.4, outPos.Y, 0.001, "Hybrid Y repaired from Root");
                AssertNear(743088.636, outPos.Z, 0.001, "Hybrid Z kept from CamPos");

                // Distant Cellin SolarSystem must NOT be accepted for axis repair
                Vec3 badPrimary2 = new Vec3(199564.1, 662873.4, 743088.6);
                Vec3 distantSolar = new Vec3(-18987221510.0, -2709162630.0, 200095.0);
                bool distantRepaired = filter.TryRepairAxesFromAlternate("PLANET_FIXED", badPrimary2, distantSolar, "Stanton1", 66.6, 12.0, 20.0, null, 1.0,
                    out outPos, out outVel, out outSpd);
                AssertTrue(!distantRepaired, "Distant SolarSystem rejected for axis repair");

                // ON_FOOT PLANET_COARSE glitch (crop_002288) rescued by whole-vector SolarPosM
                PhysicsOutlierFilter footFilter = new PhysicsOutlierFilter(1.5);
                footFilter.Apply("PLANET_COARSE", new Vec3(199819.7, 640929.0, 743713.1), "Stanton1", 0.0, 15.0, 20.0, null, 2.5,
                    out rejected, out outPos, out outVel, out outSpd);
                Vec3 badCoarse = new Vec3(90818.9, 640929.5, 743713.0);
                Vec3 goodSolar = new Vec3(199818.9, 640929.5, 743713.0);
                footFilter.Apply("PLANET_COARSE", badCoarse, "Stanton1", 33.3, 15.0, 20.0, null, 2.5,
                    out rejected, out outPos, out outVel, out outSpd);
                AssertTrue(rejected, "Glitched PLANET_COARSE rejected");
                bool rescued = footFilter.TryAcceptAlternate("PLANET_COARSE", goodSolar, "Stanton1", 33.3, 15.0, 20.0, null, 2.5,
                    out outPos, out outVel, out outSpd);
                AssertTrue(rescued, "ON_FOOT PLANET_COARSE rescued by SolarPosM");
                AssertNear(199818.9, outPos.X, 0.01, "Rescued X");
                AssertNear(640929.5, outPos.Y, 0.01, "Rescued Y");
            });

            ctx.Run("MiniCnn.OversamplingDisabledForMiniCnn", delegate()
            {
                ClientConfig cfg = new ClientConfig();
                cfg.Ocr.TargetHz = 30;
                using (MiniCnnOcrEngine cnn = new MiniCnnOcrEngine(modelPath, "en-US", true))
                {
                    AssertTrue(!TelemetryFusionEngine.ShouldEnableOversampling(cfg, cnn),
                        "Oversampling MUST be disabled when MiniCNN backend is active");
                }
                using (AtlasStubForOversample atlas = new AtlasStubForOversample())
                {
                    AssertTrue(!TelemetryFusionEngine.ShouldEnableOversampling(cfg, atlas),
                        "Oversampling MUST remain disabled after Auto-Atlas purge (Gate G6)");
                }
            });
        }

        private sealed class AtlasStubForOversample : IAdaptiveOcrEngine
        {
            public string ActiveBackendName { get { return "Atlas"; } }
            public bool IsFastAtlasActive { get { return true; } }
            public double LastMeanNcc { get { return 0.95; } }
            public long AtlasHits { get { return 1; } }
            public long WinRtFallbacks { get { return 0; } }
            public string ReadinessHint { get { return "Ready"; } }
            public IOcrEngine CreateWorkerInstance() { return this; }
            public void UpdatePhysicalPrior(string wf, Vec3 lp, Vec3 lv, double lms, Vec3 sp, double nms) { }
            public void UpdateCamDirPrior(Vec3 c, double lms, double nms) { }
            public void ResetAtlasCache() { }
            public IList<string> RecognizeLines(Bitmap regionBitmap) { return new List<string>(0); }
            public DisplayInfoSnapshot RecognizeSnapshot(byte[] bgra, int width, int height, Func<Bitmap> lazyBitmapProvider) { return new DisplayInfoSnapshot(); }
            public void Dispose() { }
        }

        private static void AssertGluedCamDir(string line, double expX, double expY, double expZ, double expFov)
        {
            DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(new string[] { line });
            AssertTrue(snap.CamDir != null, "CamDir != null for '" + line + "'");
            AssertNear(expX, snap.CamDir.X, 0.01, "CamDir.X for '" + line + "'");
            AssertNear(expY, snap.CamDir.Y, 0.01, "CamDir.Y for '" + line + "'");
            AssertNear(expZ, snap.CamDir.Z, 0.01, "CamDir.Z for '" + line + "'");
            AssertTrue(snap.FovDeg.HasValue && Math.Abs(snap.FovDeg.Value - expFov) < 0.01,
                "FovDeg=" + expFov + " for '" + line + "' (got " + (snap.FovDeg.HasValue ? snap.FovDeg.Value.ToString(CultureInfo.InvariantCulture) : "null") + ")");
        }

        private static Bitmap RenderSyntheticDisplayInfo(string[] lines)
        {
            const int pitch = 13;
            const int padTop = 6;
            const int padBot = 6;
            const int imgW = 580;
            int imgH = padTop + lines.Length * pitch + padBot;
            Bitmap bmp = new Bitmap(imgW, imgH, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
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
                        float cy = padTop + i * pitch + pitch * 0.5f;
                        RectangleF rcSh = new RectangleF(4.0f, cy - pitch * 0.5f + 1.0f, imgW - 8.0f, pitch);
                        RectangleF rcFg = new RectangleF(4.0f, cy - pitch * 0.5f, imgW - 9.0f, pitch);
                        g.DrawString(lines[i], font, sh, rcSh, fmt);
                        g.DrawString(lines[i], font, fg, rcFg, fmt);
                    }
                }
            }
            return bmp;
        }

        private static void VerifyDebugCrop(
            string modelPath,
            string cropPath,
            double expX, double expY, double expZ,
            double expShipX, double expShipY, double expShipZ,
            bool checkCamDir, double expCdX, double expCdY, double expCdZ)
        {
            if (!File.Exists(cropPath))
            {
                Console.WriteLine("    [Skip] Missing crop: " + cropPath);
                return;
            }
            string name = Path.GetFileName(cropPath);
            using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
            using (Bitmap bmp = new Bitmap(cropPath))
            {
                IList<string> lines = engine.RecognizeLines(bmp);
                DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines);
                AssertEqual(0L, engine.WinRtFallbacks, name + " WinRtFallbacks");
                AssertEqual("PLANET_FIXED", snap.WorldFrame, name + " WorldFrame");
                AssertTrue(snap.WorldPosM != null, name + " WorldPosM != null");
                AssertNear(expX, snap.WorldPosM.X, 1.0, name + " WorldPosM.X");
                AssertNear(expY, snap.WorldPosM.Y, 1.0, name + " WorldPosM.Y");
                AssertNear(expZ, snap.WorldPosM.Z, 1.0, name + " WorldPosM.Z");
                AssertTrue(snap.ShipLocalPosM != null, name + " ShipLocalPosM != null");
                AssertNear(expShipX, snap.ShipLocalPosM.X, 0.05, name + " ShipLocalPosM.X");
                AssertNear(expShipY, snap.ShipLocalPosM.Y, 0.05, name + " ShipLocalPosM.Y");
                AssertNear(expShipZ, snap.ShipLocalPosM.Z, 0.05, name + " ShipLocalPosM.Z");
                if (checkCamDir)
                {
                    AssertTrue(snap.CamDir != null, name + " CamDir != null");
                    AssertNear(expCdX, snap.CamDir.X, 0.5, name + " CamDir.X");
                    AssertNear(expCdY, snap.CamDir.Y, 0.5, name + " CamDir.Y");
                    AssertNear(expCdZ, snap.CamDir.Z, 0.5, name + " CamDir.Z");
                }
            }
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException("Assertion failed: " + message);
            }
        }

        private static void AssertEqual<T>(T expected, T actual, string label)
        {
            if (!object.Equals(expected, actual))
            {
                throw new InvalidOperationException(label + ": expected '" + expected + "' but got '" + actual + "'");
            }
        }

        private static void AssertNear(double expected, double actual, double tol, string label)
        {
            if (Math.Abs(expected - actual) > tol)
            {
                throw new InvalidOperationException(
                    label + ": expected " + expected.ToString("F6", CultureInfo.InvariantCulture) +
                    " +/- " + tol.ToString("F4", CultureInfo.InvariantCulture) +
                    " but got " + actual.ToString("F6", CultureInfo.InvariantCulture));
            }
        }
    }
}

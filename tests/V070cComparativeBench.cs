using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;

namespace Apsil.Agent.Tests
{
    public static class V070cComparativeBench
    {
        private static readonly string[] FullPuLines = new string[]
        {
            "Client: skollatine Id: 204100509301",
            "CamDir: -93 22 92 FOV: 71 Focal: 3.00 FStop: 64.0",
            "Zone: AEGS_Gladius_200000140808 Pos: -0.01m 8.26m 0.31m",
            "Zone: OOC_Stanton_4b_Clio Pos: -328.1102km -77.4730km -14.4272km",
            "Zone: SolarSystem_200000000580 Pos: 22476400.1103km 37090942.6014km -14.4272km",
            "Zone: Root Pos: 22476400.1103km 37090942.6014km -14.4272km",
            "FPS 115.3 [73..125], - 8.7ms [8.5ms]",
            "Session: 04ae36c3-21b8-7547-9494-56a049d89b62",
            "ShardId: pub_euw1b_sc_alpha_500_13459838_glow_270",
            "Server FPS 30.0 [30.0..30.0] - 33.3ms [33.3..33.3], Hitches: 0",
            "Net: ping 20.5ms, loss 0.0% BwIn 1.951Mbps, BwOut 500.798kbps",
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

        private static readonly string[] AcLines = new string[]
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
            "Current player location : Stanton4b",
            "Planet:OOC_Stanton_4b_Clio (Load Complete)",
            "CamPos Planet Zone: -328110.176853 -77472.972549 -14427.170282",
            "Radius: 337170.000000 ElevationUnderCam: 227.906250 Altitude 43.189163"
        };

        private static readonly double ExpPosX = -328110.176853;
        private static readonly double ExpPosY = -77472.972549;
        private static readonly double ExpPosZ = -14427.170282;

        public static int Run(string repoRoot, string outputJsonPath)
        {
            return Run(repoRoot, outputJsonPath, null, null);
        }

        public static int Run(string repoRoot, string outputJsonPath, string modelPathOverride, string goldenPathOverride)
        {
            string modelPath;
            if (!string.IsNullOrEmpty(modelPathOverride))
            {
                modelPath = Path.GetFullPath(modelPathOverride);
            }
            else
            {
                string v4Default = Path.Combine(repoRoot, "models", "ocr_mini_cnn_v4.bin");
                modelPath = File.Exists(v4Default) ? v4Default : Path.Combine(repoRoot, "models", "ocr_mini_cnn_v1.bin");
            }
            if (!File.Exists(modelPath))
            {
                Console.WriteLine("[Bench] Missing model: " + modelPath);
                return 1;
            }

            MiniCnnModel hdr = MiniCnnModel.Load(modelPath);
            Console.WriteLine("==================================================================");
            Console.WriteLine(" Apsil OCR Comparative Benchmark (SCCNN01 v" + hdr.Version + ", H=" + hdr.DstHeight + ", dilated=" + hdr.NumDilatedBlocks + ")");
            Console.WriteLine(" Model : " + modelPath + " (" + new FileInfo(modelPath).Length + " bytes)");
            Console.WriteLine("==================================================================");

            Dictionary<string, object> report = new Dictionary<string, object>(StringComparer.Ordinal);
            report["timestamp_utc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            report["model_bytes"] = new FileInfo(modelPath).Length;
            report["model_version"] = hdr.Version;
            report["model_dst_h"] = hdr.DstHeight;

            // Golden parity check (explicit override or APSIL_OCR_GOLDEN_DIR env var)
            string envGoldenDir = Environment.GetEnvironmentVariable("APSIL_OCR_GOLDEN_DIR");
            string defaultGoldenName = (hdr.Version == 4) ? "golden_parity_v4.json" : "golden_parity.json";
            string goldenPath = !string.IsNullOrEmpty(goldenPathOverride)
                ? Path.GetFullPath(goldenPathOverride)
                : (!string.IsNullOrWhiteSpace(envGoldenDir)
                    ? Path.Combine(envGoldenDir, defaultGoldenName)
                    : string.Empty);
            double goldenMaxDelta = RunGoldenParity(modelPath, goldenPath);
            report["golden_max_delta"] = goldenMaxDelta;

            // Suite 1: CPU Micro-benchmarks
            Console.WriteLine("\n--- Suite 1: CPU Micro-Benchmarks ---");
            Dictionary<string, object> s1 = new Dictionary<string, object>(StringComparer.Ordinal);
            s1["Forward_W320"] = BenchForward(modelPath, 320, 200);
            s1["Forward_W480"] = BenchForward(modelPath, 480, 200);

            s1["RowGrid_1080p"] = BenchRowGrid(modelPath, "1080p", 730, 475, 8.5f, 14, 1, 150);
            s1["RowGrid_1440p"] = BenchRowGrid(modelPath, "1440p", 973, 634, 11.0f, 18, 1, 150);
            s1["RowGrid_UW3440x1440"] = BenchRowGrid(modelPath, "UW3440x1440", 1037, 634, 11.0f, 18, 1, 150);
            s1["RowGrid_UW3840x1600"] = BenchRowGrid(modelPath, "UW3840x1600", 1152, 704, 12.5f, 20, 1, 150);

            s1["Engine_1080p"] = BenchEngine(modelPath, "1080p", 730, 475, 8.5f, 14, 1, 40);
            s1["Engine_1440p"] = BenchEngine(modelPath, "1440p", 973, 634, 11.0f, 18, 1, 40);
            s1["Engine_UW3440x1440"] = BenchEngine(modelPath, "UW3440x1440", 1037, 634, 11.0f, 18, 1, 40);
            s1["Engine_UW3840x1600"] = BenchEngine(modelPath, "UW3840x1600", 1152, 704, 12.5f, 20, 1, 40);

            s1["Transition_ZoneShift_1080p"] = BenchZoneShiftTransition(modelPath, "1080p", 730, 475, 8.5f, 14, 1, 20);
            s1["Transition_ZoneShift_1440p"] = BenchZoneShiftTransition(modelPath, "1440p", 973, 634, 11.0f, 18, 1, 20);
            report["suite1_cpu"] = s1;

            // Suite 2: Synthetic Multi-Resolution & Extreme Scenarios
            Console.WriteLine("\n--- Suite 2: Synthetic Multi-Res / Snow-HDR / AC-22-Row ---");
            List<object> s2 = new List<object>();
            s2.Add(EvalSynthetic(modelPath, "1080p_Normal", 730, 475, 8.5f, 14, 1, FullPuLines, BgMode.Dark, 255));
            s2.Add(EvalSynthetic(modelPath, "1080p_SnowHdr", 730, 475, 8.5f, 14, 1, FullPuLines, BgMode.SnowHdr, 130));
            s2.Add(EvalSynthetic(modelPath, "1080p_SplitHorizonSnow", 730, 475, 8.5f, 14, 1, FullPuLines, BgMode.SplitHorizon, 135));
            s2.Add(EvalSynthetic(modelPath, "1080p_Ac22Rows", 680, 310, 8.5f, 14, 1, AcLines, BgMode.Dark, 255));
            s2.Add(EvalSynthetic(modelPath, "1440p_Shadow1", 973, 634, 11.0f, 18, 1, FullPuLines, BgMode.Dark, 255));
            s2.Add(EvalSynthetic(modelPath, "1440p_Shadow2", 973, 634, 11.0f, 18, 2, FullPuLines, BgMode.Dark, 255));
            s2.Add(EvalSynthetic(modelPath, "1440p_SnowHdr", 973, 634, 11.0f, 18, 1, FullPuLines, BgMode.SnowHdr, 135));
            s2.Add(EvalSynthetic(modelPath, "1440p_Ac22Rows", 900, 400, 11.0f, 18, 1, AcLines, BgMode.Dark, 255));
            s2.Add(EvalSynthetic(modelPath, "UW3440x1440_Shadow1", 1037, 634, 11.0f, 18, 1, FullPuLines, BgMode.Dark, 255));
            s2.Add(EvalSynthetic(modelPath, "UW3440x1440_Shadow2", 1037, 634, 11.0f, 18, 2, FullPuLines, BgMode.Dark, 255));
            s2.Add(EvalSynthetic(modelPath, "UW3440x1440_SnowHdr", 1037, 634, 11.0f, 18, 1, FullPuLines, BgMode.SnowHdr, 135));
            s2.Add(EvalSynthetic(modelPath, "UW3840x1600_Shadow1", 1152, 704, 12.5f, 20, 1, FullPuLines, BgMode.Dark, 255));
            s2.Add(EvalSynthetic(modelPath, "UW3840x1600_Shadow2", 1152, 704, 12.5f, 20, 2, FullPuLines, BgMode.Dark, 255));
            s2.Add(EvalSynthetic(modelPath, "UHD4K_Shadow2", 1459, 950, 16.0f, 26, 2, FullPuLines, BgMode.Dark, 255));
            report["suite2_synthetic"] = s2;

            // Suite 3: Real Game Crops (pure Mini-CNN, lazyBitmapProvider = null)
            Console.WriteLine("\n--- Suite 3: Real Game Crops (Pure Mini-CNN, Zero WinRT) ---");
            Dictionary<string, object> s3 = new Dictionary<string, object>(StringComparer.Ordinal);

            string valListPath = !string.IsNullOrWhiteSpace(envGoldenDir)
                ? Path.Combine(envGoldenDir, "val_full_crops.txt")
                : string.Empty;
            if (!string.IsNullOrEmpty(valListPath) && File.Exists(valListPath))
            {
                string[] lines = File.ReadAllLines(valListPath, Encoding.UTF8);
                List<string> paths = new List<string>(lines.Length);
                for (int i = 0; i < lines.Length; i++)
                {
                    string p = lines[i].Trim();
                    if (!string.IsNullOrEmpty(p) && File.Exists(p)) paths.Add(p);
                }
                s3["val_full_crops"] = EvalRealCropSet(modelPath, "val_full_crops", paths, false);
            }
            else
            {
                Console.WriteLine("  [Skip] val_full_crops.txt not found: " + valListPath);
            }

            string raceDir = Path.Combine(repoRoot, "captures", "debug_probe_20261224T121853Z-90284269", "crops");
            if (Directory.Exists(raceDir))
            {
                string[] files = Directory.GetFiles(raceDir, "*.png");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                s3["race_121853"] = EvalRealCropSet(modelPath, "race_121853", new List<string>(files), true);
            }
            else
            {
                Console.WriteLine("  [Skip] race_121853 not found: " + raceDir);
            }

            string ffDir = Path.Combine(repoRoot, "captures", "debug_probe_20261224T122614Z-6921b1bd", "crops");
            if (Directory.Exists(ffDir))
            {
                string[] files = Directory.GetFiles(ffDir, "*.png");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                s3["freeflight_122614"] = EvalRealCropSet(modelPath, "freeflight_122614", new List<string>(files), true);
            }
            else
            {
                Console.WriteLine("  [Skip] freeflight_122614 not found: " + ffDir);
            }

            string race005423Dir = Path.Combine(repoRoot, "captures", "debug_probe_20261225T005423Z-555314b4", "crops");
            if (Directory.Exists(race005423Dir))
            {
                string[] files = Directory.GetFiles(race005423Dir, "*.png");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                s3["race_005423"] = EvalRealCropSet(modelPath, "race_005423", new List<string>(files), true);
            }
            else
            {
                Console.WriteLine("  [Skip] race_005423 not found: " + race005423Dir);
            }

            report["suite3_real"] = s3;

            if (!string.IsNullOrEmpty(outputJsonPath))
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(outputJsonPath));
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(outputJsonPath, JsonUtil.SerializePretty(report), new UTF8Encoding(false));
                Console.WriteLine("\n[Bench] Wrote report -> " + outputJsonPath);
            }
            return 0;
        }

        private static double RunGoldenParity(string modelPath, string goldenPath)
        {
            if (!File.Exists(goldenPath))
            {
                Console.WriteLine("[Parity] [Skip] golden_parity.json not found: " + goldenPath);
                return -1.0;
            }
            MiniCnnModel model = MiniCnnModel.Load(modelPath);
            MiniCnnWorkspace ws = new MiniCnnWorkspace();
            List<object> samples = JsonUtil.Parse(File.ReadAllText(goldenPath, Encoding.UTF8)) as List<object>;
            if (samples == null || samples.Count == 0) return -1.0;

            double maxDelta = 0.0;
            int exactDecoded = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                Dictionary<string, object> s = samples[i] as Dictionary<string, object>;
                int w = Convert.ToInt32(s["w"], CultureInfo.InvariantCulture);
                int outC = Convert.ToInt32(s["out_c"], CultureInfo.InvariantCulture);
                int outTExp = Convert.ToInt32(s["out_t"], CultureInfo.InvariantCulture);
                string expectedDecoded = Convert.ToString(s["decoded"], CultureInfo.InvariantCulture);
                byte[] inBytes = Convert.FromBase64String(Convert.ToString(s["input_b64"], CultureInfo.InvariantCulture));
                float[] inFloats = new float[inBytes.Length / 4];
                Buffer.BlockCopy(inBytes, 0, inFloats, 0, inBytes.Length);
                byte[] expBytes = Convert.FromBase64String(Convert.ToString(s["logits_b64"], CultureInfo.InvariantCulture));
                float[] expLogits = new float[expBytes.Length / 4];
                Buffer.BlockCopy(expBytes, 0, expLogits, 0, expBytes.Length);

                int outT;
                float[] actual = model.ForwardToArray(inFloats, w, ws, out outT);
                for (int k = 0; k < Math.Min(expLogits.Length, actual.Length); k++)
                {
                    double d = Math.Abs((double)actual[k] - (double)expLogits[k]);
                    if (d > maxDelta) maxDelta = d;
                }
                double prob;
                string decoded = model.CtcGreedyDecode(actual, outT, ws.TextBuf, out prob);
                if (decoded == expectedDecoded) exactDecoded++;
            }
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "[Parity] golden_parity.json: max|delta|={0:E2} decoded={1}/{2}",
                maxDelta, exactDecoded, samples.Count));
            return maxDelta;
        }

        private static Dictionary<string, object> BenchForward(string modelPath, int width, int iters)
        {
            MiniCnnModel model = MiniCnnModel.Load(modelPath);
            MiniCnnWorkspace ws = new MiniCnnWorkspace();
            float[] inp = new float[3 * model.DstHeight * width];
            for (int i = 0; i < inp.Length; i++) inp[i] = ((i * 17) & 255) / 255.0f;

            int outT;
            for (int i = 0; i < 15; i++) model.Forward(inp, width, ws, out outT);

            double[] times = new double[iters];
            Stopwatch sw = new Stopwatch();
            for (int i = 0; i < iters; i++)
            {
                sw.Restart();
                model.Forward(inp, width, ws, out outT);
                sw.Stop();
                times[i] = sw.Elapsed.TotalMilliseconds;
            }
            return SummarizeTiming("Forward_W" + width, times);
        }

        private static Dictionary<string, object> BenchRowGrid(string modelPath, string label, int w, int h, float fontPt, int pitch, int shadowD, int iters)
        {
            using (Bitmap bmp = RenderScenario(w, h, fontPt, pitch, shadowD, FullPuLines, BgMode.Dark, 255))
            {
                byte[] bgra = null;
                bgra = BgraBitmapUtil.ExtractBgra(bmp, ref bgra);
                RowGridBuffers rbuf = new RowGridBuffers();
                RowGridResult warm = RowGridDetector.Detect(bgra, w, h, rbuf, 0.0);
                double detectedPitch = warm.Pitch;
                for (int i = 0; i < 10; i++) RowGridDetector.Detect(bgra, w, h, rbuf, detectedPitch);

                double[] coldTimes = new double[iters];
                double[] warmTimes = new double[iters];
                Stopwatch sw = new Stopwatch();
                for (int i = 0; i < iters; i++)
                {
                    sw.Restart();
                    RowGridDetector.Detect(bgra, w, h, rbuf, 0.0);
                    sw.Stop();
                    coldTimes[i] = sw.Elapsed.TotalMilliseconds;
                }
                for (int i = 0; i < iters; i++)
                {
                    sw.Restart();
                    RowGridDetector.Detect(bgra, w, h, rbuf, detectedPitch);
                    sw.Stop();
                    warmTimes[i] = sw.Elapsed.TotalMilliseconds;
                }
                Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.Ordinal);
                d["cold"] = SummarizeTiming("RowGrid_Cold_" + label, coldTimes);
                d["warm"] = SummarizeTiming("RowGrid_Warm_" + label, warmTimes);
                d["detected_pitch"] = Math.Round(detectedPitch, 2);
                d["rows"] = warm.Centers.Length;
                return d;
            }
        }

        private static Dictionary<string, object> BenchEngine(string modelPath, string label, int w, int h, float fontPt, int pitch, int shadowD, int iters)
        {
            using (Bitmap bmp = RenderScenario(w, h, fontPt, pitch, shadowD, FullPuLines, BgMode.Dark, 255))
            using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
            {
                byte[] bgra = null;
                bgra = BgraBitmapUtil.ExtractBgra(bmp, ref bgra);

                // Warm-up
                engine.RecognizeSnapshot(bgra, w, h, null);
                engine.RecognizeSnapshot(bgra, w, h, null);

                double[] fullTimes = new double[iters];
                double[] fastTimes = new double[iters];
                Stopwatch sw = new Stopwatch();
                for (int i = 0; i < iters; i++)
                {
                    engine.ResetAtlasCache();
                    sw.Restart();
                    engine.RecognizeSnapshot(bgra, w, h, null);
                    sw.Stop();
                    fullTimes[i] = sw.Elapsed.TotalMilliseconds;
                }
                // Prime fast-path
                engine.RecognizeSnapshot(bgra, w, h, null);
                for (int i = 0; i < iters; i++)
                {
                    sw.Restart();
                    engine.RecognizeSnapshot(bgra, w, h, null);
                    sw.Stop();
                    fastTimes[i] = sw.Elapsed.TotalMilliseconds;
                }
                Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.Ordinal);
                d["full_scan"] = SummarizeTiming("FullScan_" + label, fullTimes);
                d["fast_path"] = SummarizeTiming("FastPath_" + label, fastTimes);
                return d;
            }
        }

        private static Dictionary<string, object> BenchZoneShiftTransition(string modelPath, string label, int w, int h, float fontPt, int pitch, int shadowD, int cycles)
        {
            List<string> lines3 = new List<string>(FullPuLines);
            lines3.RemoveAt(2); // drop ship Zone: row -> shifts CamPos up by 1
            string[] arr3 = lines3.ToArray();

            using (Bitmap bmp4 = RenderScenario(w, h, fontPt, pitch, shadowD, FullPuLines, BgMode.Dark, 255))
            using (Bitmap bmp3 = RenderScenario(w, h, fontPt, pitch, shadowD, arr3, BgMode.Dark, 255))
            using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
            {
                byte[] bgra4 = null;
                byte[] bgra3 = null;
                bgra4 = BgraBitmapUtil.ExtractBgra(bmp4, ref bgra4);
                bgra3 = BgraBitmapUtil.ExtractBgra(bmp3, ref bgra3);

                // Warm up
                engine.RecognizeSnapshot(bgra4, w, h, null);
                engine.RecognizeSnapshot(bgra3, w, h, null);
                engine.ResetAtlasCache();
                engine.RecognizeSnapshot(bgra4, w, h, null);

                double[] shiftTimes = new double[cycles * 2];
                int okCount = 0;
                int idx = 0;
                Stopwatch sw = new Stopwatch();
                long fsBefore = engine.GetGridDiagnosticSnapshot().FullScanCount;
                for (int c = 0; c < cycles; c++)
                {
                    sw.Restart();
                    DisplayInfoSnapshot s3 = engine.RecognizeSnapshot(bgra3, w, h, null);
                    sw.Stop();
                    shiftTimes[idx++] = sw.Elapsed.TotalMilliseconds;
                    if (s3 != null && s3.WorldFrame == "PLANET_FIXED") okCount++;

                    sw.Restart();
                    DisplayInfoSnapshot s4 = engine.RecognizeSnapshot(bgra4, w, h, null);
                    sw.Stop();
                    shiftTimes[idx++] = sw.Elapsed.TotalMilliseconds;
                    if (s4 != null && s4.WorldFrame == "PLANET_FIXED") okCount++;
                }
                long fsDelta = engine.GetGridDiagnosticSnapshot().FullScanCount - fsBefore;
                Dictionary<string, object> d = SummarizeTiming("ZoneShift_" + label, shiftTimes);
                d["ok"] = okCount;
                d["total"] = cycles * 2;
                d["full_scans"] = fsDelta;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "    -> ok={0}/{1} fullScans={2}", okCount, cycles * 2, fsDelta));
                return d;
            }
        }

        private enum BgMode { Dark, SnowHdr, SplitHorizon }

        private static Dictionary<string, object> EvalSynthetic(
            string modelPath,
            string name,
            int w,
            int h,
            float fontPt,
            int pitch,
            int shadowD,
            string[] lines,
            BgMode bgMode,
            int shadowAlpha)
        {
            using (Bitmap bmp = RenderScenario(w, h, fontPt, pitch, shadowD, lines, bgMode, shadowAlpha))
            using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
            {
                byte[] bgra = null;
                bgra = BgraBitmapUtil.ExtractBgra(bmp, ref bgra);
                RowGridBuffers rbuf = new RowGridBuffers();
                RowGridResult grid = RowGridDetector.Detect(bgra, w, h, rbuf, 0.0);
                bool gridOk = grid.Centers.Length >= 8 && Math.Abs(grid.Pitch - pitch) <= 2.5;

                Stopwatch sw = Stopwatch.StartNew();
                DisplayInfoSnapshot snap = engine.RecognizeSnapshot(bgra, w, h, null);
                sw.Stop();

                bool isPf = snap != null && snap.WorldFrame == "PLANET_FIXED" && snap.WorldPosM != null;
                double posErr = isPf
                    ? Math.Sqrt(
                        Math.Pow(snap.WorldPosM.X - ExpPosX, 2) +
                        Math.Pow(snap.WorldPosM.Y - ExpPosY, 2) +
                        Math.Pow(snap.WorldPosM.Z - ExpPosZ, 2))
                    : 999999.0;
                bool posOk = isPf && posErr < 5.0;
                bool camOk = snap != null && snap.CamDir != null &&
                             Math.Abs(snap.CamDir.X - (-93.0)) <= 1.0 &&
                             Math.Abs(snap.CamDir.Y - 22.0) <= 1.0 &&
                             Math.Abs(snap.CamDir.Z - 92.0) <= 1.0;

                Console.WriteLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "  {0,-24} | grid={1} (rows={2,2} p={3,4:F1}) | PF={4} posErr={5,7:F2}m | cam={6} | {7,5:F1}ms",
                    name,
                    gridOk ? "OK " : "BAD",
                    grid.Centers.Length,
                    grid.Pitch,
                    isPf ? "OK " : "BAD",
                    posErr > 99999 ? 99999.0 : posErr,
                    camOk ? "OK " : "BAD",
                    sw.Elapsed.TotalMilliseconds));

                Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.Ordinal);
                d["name"] = name;
                d["grid_ok"] = gridOk;
                d["rows"] = grid.Centers.Length;
                d["pitch"] = Math.Round(grid.Pitch, 2);
                d["pf_ok"] = isPf;
                d["pos_ok"] = posOk;
                d["pos_err_m"] = Math.Round(posErr, 3);
                d["cam_ok"] = camOk;
                d["ms"] = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
                return d;
            }
        }

        private static Dictionary<string, object> EvalRealCropSet(string modelPath, string label, List<string> paths, bool sequentialWithPrior)
        {
            int count = 0;
            int gridOk = 0;
            int worldPosOk = 0;
            int planetFixedOk = 0;
            int camDirOk = 0;
            int shipLocalOk = 0;
            int planetOk = 0;
            int locOk = 0;
            List<double> times = new List<double>(paths.Count);
            RowGridBuffers rbuf = new RowGridBuffers();
            Stopwatch sw = new Stopwatch();
            Stopwatch totalSw = Stopwatch.StartNew();

            using (MiniCnnOcrEngine engine = new MiniCnnOcrEngine(modelPath, "en-US", true))
            {
                byte[] bgra = null;
                double mono = 0.0;
                DateTime simBaseUtc = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);
                engine.ClockOverride = delegate() { return simBaseUtc.AddMilliseconds(mono); };
                Vec3 lastCam = null;
                double lastCamMs = 0.0;
                Vec3 lastPos = null;
                double lastPosMs = 0.0;
                string lastFrame = null;

                for (int i = 0; i < paths.Count; i++)
                {
                    mono += 33.3;
                    using (Bitmap bmp = new Bitmap(paths[i]))
                    {
                        bgra = BgraBitmapUtil.ExtractBgra(bmp, ref bgra);
                        RowGridResult g = RowGridDetector.Detect(bgra, bmp.Width, bmp.Height, rbuf, 0.0);
                        if (g.Centers.Length >= 2) gridOk++;

                        if (!sequentialWithPrior)
                        {
                            engine.ResetAtlasCache();
                        }
                        sw.Restart();
                        DisplayInfoSnapshot snap = engine.RecognizeSnapshot(bgra, bmp.Width, bmp.Height, null);
                        sw.Stop();
                        times.Add(sw.Elapsed.TotalMilliseconds);
                        count++;

                        if (snap != null)
                        {
                            if (snap.WorldPosM != null)
                            {
                                worldPosOk++;
                                if (sequentialWithPrior)
                                {
                                    lastPos = snap.WorldPosM.Clone();
                                    lastPosMs = mono;
                                    lastFrame = snap.WorldFrame;
                                    engine.UpdatePhysicalPrior(lastFrame, lastPos, null, lastPosMs, snap.SolarPosM, mono);
                                }
                            }
                            if (snap.WorldFrame == "PLANET_FIXED") planetFixedOk++;
                            if (snap.CamDir != null)
                            {
                                camDirOk++;
                                if (sequentialWithPrior)
                                {
                                    lastCam = snap.CamDir.Clone();
                                    lastCamMs = mono;
                                    engine.UpdateCamDirPrior(lastCam, lastCamMs, mono);
                                }
                            }
                            if (snap.ShipLocalPosM != null) shipLocalOk++;
                            if (!string.IsNullOrEmpty(snap.Planet)) planetOk++;
                            if (!string.IsNullOrEmpty(snap.CurrentLocation)) locOk++;
                        }
                    }
                }
            }
            totalSw.Stop();

            double avg = 0.0;
            double p95 = 0.0;
            if (times.Count > 0)
            {
                double sum = 0.0;
                for (int i = 0; i < times.Count; i++) sum += times[i];
                avg = sum / times.Count;
                times.Sort();
                p95 = times[Math.Min(times.Count - 1, (int)Math.Ceiling(times.Count * 0.95) - 1)];
            }

            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "  {0,-18} | n={1,3} | grid={2:F1}% wp={3:F1}% pf={4:F1}% cam={5:F1}% sl={6:F1}% pl={7:F1}% loc={8:F1}% | avg={9:F2}ms p95={10:F2}ms tot={11:F0}ms",
                label, count,
                Pct(gridOk, count), Pct(worldPosOk, count), Pct(planetFixedOk, count),
                Pct(camDirOk, count), Pct(shipLocalOk, count), Pct(planetOk, count), Pct(locOk, count),
                avg, p95, totalSw.Elapsed.TotalMilliseconds));

            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.Ordinal);
            d["count"] = count;
            d["grid_ok"] = gridOk;
            d["world_pos_ok"] = worldPosOk;
            d["planet_fixed_ok"] = planetFixedOk;
            d["cam_dir_ok"] = camDirOk;
            d["ship_local_ok"] = shipLocalOk;
            d["planet_ok"] = planetOk;
            d["loc_ok"] = locOk;
            d["avg_ms"] = Math.Round(avg, 3);
            d["p95_ms"] = Math.Round(p95, 3);
            d["total_ms"] = Math.Round(totalSw.Elapsed.TotalMilliseconds, 1);
            return d;
        }

        private static double Pct(int num, int den)
        {
            return den > 0 ? (100.0 * num / den) : 0.0;
        }

        private static Dictionary<string, object> SummarizeTiming(string label, double[] times)
        {
            double sum = 0.0;
            for (int i = 0; i < times.Length; i++) sum += times[i];
            double avg = times.Length > 0 ? sum / times.Length : 0.0;
            double[] sorted = (double[])times.Clone();
            Array.Sort(sorted);
            double p95 = sorted.Length > 0 ? sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(sorted.Length * 0.95) - 1)] : 0.0;
            double min = sorted.Length > 0 ? sorted[0] : 0.0;

            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "  {0,-28} | avg={1,6:F3} ms | p95={2,6:F3} ms | min={3,6:F3} ms",
                label, avg, p95, min));

            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.Ordinal);
            d["avg_ms"] = Math.Round(avg, 4);
            d["p95_ms"] = Math.Round(p95, 4);
            d["min_ms"] = Math.Round(min, 4);
            d["iters"] = times.Length;
            return d;
        }

        private static Bitmap RenderScenario(
            int width,
            int height,
            float fontPt,
            int pitch,
            int shadowD,
            string[] lines,
            BgMode bgMode,
            int shadowAlpha)
        {
            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            bmp.SetResolution(96f, 96f);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                if (bgMode == BgMode.SnowHdr)
                {
                    g.Clear(Color.FromArgb(255, 232, 236, 240));
                }
                else if (bgMode == BgMode.SplitHorizon)
                {
                    g.Clear(Color.FromArgb(255, 16, 22, 30));
                    int splitY = (int)(lines.Length * pitch * 0.5);
                    using (SolidBrush snow = new SolidBrush(Color.FromArgb(255, 230, 235, 240)))
                    {
                        g.FillRectangle(snow, 0, splitY, width, height - splitY);
                    }
                }
                else
                {
                    g.Clear(Color.FromArgb(255, 16, 22, 30));
                }

                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (Font font = new Font("Consolas", fontPt, FontStyle.Regular, GraphicsUnit.Point))
                using (SolidBrush fg = new SolidBrush(Color.FromArgb(255, 248, 250, 252)))
                using (SolidBrush sh = new SolidBrush(Color.FromArgb(shadowAlpha, 0, 0, 0)))
                using (StringFormat fmt = new StringFormat(StringFormatFlags.NoWrap))
                {
                    fmt.Alignment = StringAlignment.Far;
                    fmt.LineAlignment = StringAlignment.Center;
                    int rightPad = Math.Max(4, shadowD * 4);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        float top = 6.0f + i * pitch;
                        RectangleF rcSh = new RectangleF(0.0f, top + shadowD, width - rightPad + shadowD, pitch);
                        RectangleF rcFg = new RectangleF(0.0f, top, width - rightPad, pitch);
                        g.DrawString(lines[i], font, sh, rcSh, fmt);
                        g.DrawString(lines[i], font, fg, rcFg, fmt);
                    }
                }
            }
            return bmp;
        }
    }
}

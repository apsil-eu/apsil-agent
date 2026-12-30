using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public sealed class TestRunnerContext
    {
        private readonly List<string> _failures = new List<string>();
        private readonly string _filter;
        public int Passed { get; private set; }
        public int Failed { get; private set; }

        public TestRunnerContext()
            : this(null)
        {
        }

        public TestRunnerContext(string filter)
        {
            _filter = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
        }

        public void Run(string name, Action test)
        {
            if (_filter != null && name.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return;
            }
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                test();
                sw.Stop();
                Passed++;
                Console.WriteLine("  [PASS] " + name + " (" + sw.ElapsedMilliseconds + " ms)");
            }
            catch (Exception ex)
            {
                sw.Stop();
                Failed++;
                string msg = ex.Message;
                _failures.Add(name + ": " + msg);
                Console.WriteLine("  [FAIL] " + name + " (" + sw.ElapsedMilliseconds + " ms) -> " + msg);
            }
        }

        public IList<string> Failures
        {
            get { return _failures; }
        }
    }

    public static class TestMain
    {
        [STAThread]
        public static int Main(string[] args)
        {
            // Must be called first before any Form/Graphics initialization
            Win32DpiHelper.EnsureDpiAwareness();

            string repoRoot = ResolveRepoRoot(args);
            string filter = ResolveFlagValue(args, "--filter");
            bool liveSmoke = HasFlag(args, "--live-smoke");
            if (HasFlag(args, "--bench-ab"))
            {
                string areaArg = ResolveFlagValue(args, "--area-min-h");
                int areaMinH;
                if (!string.IsNullOrEmpty(areaArg) && int.TryParse(areaArg, out areaMinH))
                {
                    MiniCnnModel.AreaDownscaleMinSrcH = areaMinH;
                    Console.WriteLine("[Bench] Override MiniCnnModel.AreaDownscaleMinSrcH = " + areaMinH);
                }
                string benchOut = ResolveFlagValue(args, "--bench-ab");
                string modelOverride = ResolveFlagValue(args, "--model");
                string goldenOverride = ResolveFlagValue(args, "--golden");
                return V070cComparativeBench.Run(repoRoot, benchOut, modelOverride, goldenOverride);
            }

            Console.WriteLine("==================================================================");
            Console.WriteLine(" Apsil Agent " + AppInfo.TagVersion + " Automated Test Suite");
            Console.WriteLine(" RepoRoot : " + repoRoot);
            Console.WriteLine(" LiveSmoke: " + (liveSmoke ? "ON" : "OFF"));
            if (!string.IsNullOrEmpty(filter))
            {
                Console.WriteLine(" Filter   : " + filter);
            }
            Console.WriteLine("==================================================================");

            TestRunnerContext ctx = new TestRunnerContext(filter);

            SafetyAuditTests.RunAll(ctx, repoRoot);
            ProtoCodecTests.RunAll(ctx);
            OcrAndParserTests.RunAll(ctx, repoRoot);
            OutputAndSinkTests.RunAll(ctx);
            ConfigAndOverlayTests.RunAll(ctx);
            FusionAndPipelineTests.RunAll(ctx, repoRoot);
            V034ClientTests.RunAll(ctx);
            BackendClockSyncTests.RunAll(ctx);
            DeviceFlowAuthTests.RunAll(ctx);
            V040OcrAtlasTests.RunAll(ctx, repoRoot);
            MiniCnnOcrTests.RunAll(ctx, repoRoot);
            V042DebugProbeTests.RunAll(ctx, repoRoot);
            V050aCollectorTests.RunAll(ctx, repoRoot);
            V062OcrAndUxTests.RunAll(ctx, repoRoot);
            V070PipelineAndRegionTests.RunAll(ctx, repoRoot);
            V073CoreAndScaleTests.RunAll(ctx, repoRoot);
            V074W2aTests.RunAll(ctx, repoRoot);
            V075W2bTests.RunAll(ctx, repoRoot);
            V076W3DebriefShareTests.RunAll(ctx, repoRoot);
            V077W4SoloAndAudioTests.RunAll(ctx, repoRoot);
            V078W5ArchitectureTests.RunAll(ctx, repoRoot);
            V0711LotB1EngineTests.RunAll(ctx, repoRoot);
            V0711LotB1UxTests.RunAll(ctx, repoRoot);
            V0712LotCEngineTests.RunAll(ctx, repoRoot);
            V0712LotCUxTests.RunAll(ctx, repoRoot);
            V0713SecurityPrivacyTests.RunAll(ctx, repoRoot);
            V0714Wave1AgentTests.RunAll(ctx, repoRoot);
            V0715Wave3SoloHudTests.RunAll(ctx, repoRoot);
            V0716Wave2ObsBridgeTests.RunAll(ctx, repoRoot);
            V0720OcrAndUxLotTests.RunAll(ctx, repoRoot);
            V0722Lot2BHardeningTests.RunAll(ctx, repoRoot);
            V0723SoloHudRacingBankTests.RunAll(ctx, repoRoot);
#if BUILD_FULL_LAB
            LiveLabTests.RunAll(ctx, repoRoot);
#endif

            if (liveSmoke)
            {
                ctx.Run("LiveSmoke.LocalStarCitizenCheck", delegate()
                {
                    RunLiveSmokeCheck(repoRoot);
                });
            }

            Console.WriteLine("------------------------------------------------------------------");
            Console.WriteLine(" Summary: Passed=" + ctx.Passed + " Failed=" + ctx.Failed);
            if (ctx.Failed > 0)
            {
                Console.WriteLine(" Failures:");
                for (int i = 0; i < ctx.Failures.Count; i++)
                {
                    Console.WriteLine("   - " + ctx.Failures[i]);
                }
                Console.WriteLine("==================================================================");
                return 1;
            }
            Console.WriteLine("==================================================================");
            return 0;
        }

        private static void RunLiveSmokeCheck(string repoRoot)
        {
            string cfgPath = ConfigStore.ResolveConfigPath(repoRoot);
            ClientConfig cfg = ConfigStore.LoadOrDefault(cfgPath);
            Console.WriteLine("    [LiveSmoke] Config: " + cfgPath);

            GrpcTestResult res = GrpcTelemetryMonitor.TestConnection(
                cfg.Grpc.Host,
                cfg.Grpc.Port,
                cfg.Grpc.Passphrase,
                3000);
            Console.WriteLine("    [LiveSmoke] gRPC: " + res.Status + " (" + res.Message + ")");

            using (GdiRegionCaptureSource cap = new GdiRegionCaptureSource())
            using (WinRtDisplayInfoOcrEngine ocr = new WinRtDisplayInfoOcrEngine(cfg.Ocr.LanguageTag, cfg.Ocr.EnableRowBandPacking))
            using (CapturedFrame frame = cap.CaptureRegion(cfg.CaptureRegion, 1, 0.0))
            {
                IList<string> lines = ocr.RecognizeLines(frame.Image);
                DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines);
                Console.WriteLine("    [LiveSmoke] OCR lines=" + (lines != null ? lines.Count : 0) +
                                  " WorldFrame=" + snap.WorldFrame +
                                  " Planet=" + (snap.Planet ?? "null"));
            }
        }

        private static string ResolveRepoRoot(string[] args)
        {
            if (args != null)
            {
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], "--repo-root", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(args[i + 1]))
                    {
                        return Path.GetFullPath(args[i + 1]);
                    }
                }
            }

            string dir = Environment.CurrentDirectory;
            for (int depth = 0; depth < 4; depth++)
            {
                if (Directory.Exists(Path.Combine(dir, "src")) && Directory.Exists(Path.Combine(dir, "tests")))
                {
                    return dir;
                }
                DirectoryInfo parent = Directory.GetParent(dir);
                if (parent == null) break;
                dir = parent.FullName;
            }
            string baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrWhiteSpace(baseDir))
            {
                dir = baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                for (int depth = 0; depth < 6; depth++)
                {
                    if (Directory.Exists(Path.Combine(dir, "src")) && Directory.Exists(Path.Combine(dir, "tests")))
                    {
                        return dir;
                    }
                    DirectoryInfo parent = Directory.GetParent(dir);
                    if (parent == null) break;
                    dir = parent.FullName;
                }
            }
            return Environment.CurrentDirectory;
        }

        private static string ResolveFlagValue(string[] args, string flag)
        {
            if (args != null)
            {
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(args[i + 1]))
                    {
                        return args[i + 1];
                    }
                }
            }
            return null;
        }

        private static bool HasFlag(string[] args, string flag)
        {
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}

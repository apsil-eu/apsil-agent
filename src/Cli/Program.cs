using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Extensions;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Cli
{
    public static partial class Program
    {
        private const int ExitOk = 0;
        private const int ExitRuntimeError = 1;
        private const int ExitUsageError = 2;
        private const int ExitLabAccessDenied = 3;

        public static int Main(string[] args)
        {
            CliOptions opts;
            string parseError;
            if (!TryParseArgs(args, out opts, out parseError))
            {
                Console.Error.WriteLine("Argument error: " + parseError);
                Console.Error.WriteLine("Run 'ApsilCollector.exe --help' for usage.");
                return ExitUsageError;
            }

            if (opts.ShowHelp)
            {
                PrintUsage();
                return ExitOk;
            }
            if (opts.ShowVersion)
            {
                Console.WriteLine("ApsilCollector " + AppInfo.TagVersion);
                return ExitOk;
            }
            if (opts.PrintCapabilities)
            {
                Console.WriteLine(ExtensionRegistry.GetCapabilitiesLine());
                return ExitOk;
            }

            try
            {
                if (opts.CheckBackendTime)
                {
                    string timeUrl = !string.IsNullOrWhiteSpace(opts.BackendTimeUrl)
                        ? opts.BackendTimeUrl
                        : BackendClockSyncClient.DefaultTimeUrl;
                    ClockSyncResult res = BackendClockSyncClient.Query(timeUrl, 3000, 3);
                    if (res != null)
                    {
                        Console.WriteLine(string.Format(
                            CultureInfo.InvariantCulture,
                            "BackendTime OK source={0} offset={1:+0.0;-0.0;0.0}ms rtt={2:0.0}ms url={3}",
                            res.Source, res.OffsetMs, res.RttMs, timeUrl));
                        return ExitOk;
                    }
                    Console.Error.WriteLine("BackendTime FAIL url=" + timeUrl);
                    return ExitRuntimeError;
                }
                if (opts.PairDevice) return RunPairDeviceCli(opts.ConfigPath, opts.ApiUrlOverride);
                if (opts.CheckAccount) return RunCheckAccountCli(opts.ConfigPath, opts.ApiUrlOverride);

                DpiAwarenessHelper.EnsurePerMonitorV2();
                return RunCaptureCli(opts);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Fatal error: " + SecretRedactor.SafeErrorMessage(ex));
                return ExitRuntimeError;
            }
        }

        private static int RunCaptureCli(CliOptions opts)
        {
            string resolvedConfigPath = !string.IsNullOrWhiteSpace(opts.ConfigPath)
                ? opts.ConfigPath
                : ConfigStore.ResolveConfigPath();
            ClientConfig config = ConfigStore.LoadOrDefault(resolvedConfigPath);
            if (opts.Host != null) config.Grpc.Host = opts.Host;
            if (opts.Port.HasValue) config.Grpc.Port = opts.Port.Value;
            if (opts.Passphrase != null) config.Grpc.Passphrase = opts.Passphrase;
            if (opts.Region != null) config.CaptureRegion = opts.Region;
            if (opts.OutDir != null) config.Output.OutputDir = opts.OutDir;
            if (opts.TargetHz.HasValue) config.Ocr.TargetHz = opts.TargetHz.Value;
            if (opts.BinaryReplay) config.Output.EnableBinaryReplaySink = true;
            if (opts.Jsonl) config.Output.EnableJsonlSink = true;
            if (opts.NoJsonl) config.Output.EnableJsonlSink = false;
            if (opts.NoSmartName) config.Output.SmartFileNaming = false;
            if (opts.AutoSplitMenu) config.Output.AutoSplitOnMainMenu = true;
            if (opts.InstantReplaySec.HasValue)
            {
                config.Output.InstantReplayMode = true;
                config.Output.InstantReplaySeconds = opts.InstantReplaySec.Value;
            }
            if (opts.SntpHost != null) config.ClockSync.SntpHost = opts.SntpHost;
            if (opts.NoSntp) config.ClockSync.EnableSntp = false;
            if (opts.OcrMode != null) config.Ocr.EngineMode = opts.OcrMode;
            if (opts.DebugProbe) config.Ocr.SaveOcrDebugCrops = true;
            if (opts.ProbeTag != null) config.Ocr.DebugProbeTag = opts.ProbeTag;
            if (opts.ProbeMaxCrops.HasValue) config.Ocr.DebugProbeMaxCrops = opts.ProbeMaxCrops.Value;
            config.Grpc.ReadOnly = true;
            config.NormalizeAndClamp();

            IAgentExtension[] earlyExtensions = ExtensionRegistry.CreateExtensions();
            if (ExtensionHost.RequiresAuthorizedAccess(earlyExtensions))
            {
                string savePath = ConfigStore.ResolveLocalSavePath(resolvedConfigPath);
                ExtensionAccessStatus gate = ExtensionHost.VerifyAccess(
                    earlyExtensions,
                    config,
                    delegate() { try { ConfigStore.Save(savePath, config); } catch { } });
                if (gate == null || !gate.Authorized)
                {
                    Console.Error.WriteLine("LAB ACCESS LOCKED: " + (gate != null ? gate.Message : "Lab authorization denied."));
                    Console.Error.WriteLine("Pair an authorized tester/admin account with: ApsilCollector.exe --pair-device");
                    return ExitLabAccessDenied;
                }
                Console.WriteLine("Lab Access OK: role=" + gate.Role + " user=" + gate.DisplayName);
            }
            if (opts.DebugProbe && !ExtensionHost.SupportsDiagnosticProbe(earlyExtensions))
                Console.WriteLine("Note: --debug-probe is only available in the authenticated full-lab build.");

            Console.WriteLine("Apsil Agent Collector " + AppInfo.TagVersion + " (Strict Read-Only gRPC + Mini-CNN SIMD OCR)");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "Config: {0}", resolvedConfigPath));
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "Region: X={0}, Y={1}, Width={2}, Height={3} | TargetHz={4} | gRPC={5}:{6} (ReadOnly=true)",
                config.CaptureRegion.X, config.CaptureRegion.Y, config.CaptureRegion.Width, config.CaptureRegion.Height,
                config.Ocr.TargetHz, config.Grpc.Host, config.Grpc.Port));

            using (ManualResetEventSlim stopSignal = new ManualResetEventSlim(false))
            {
                ConsoleCancelEventHandler cancelHandler = delegate(object sender, ConsoleCancelEventArgs e)
                {
                    e.Cancel = true;
                    try { stopSignal.Set(); } catch { }
                };
                Console.CancelKeyPress += cancelHandler;

                GrpcTelemetryMonitor grpcMonitor = null;
                IScreenCaptureSource captureSource = null;
                IOcrEngine ocrEngine = null;
                SessionRecorderSink recorderSink = null;
                DiagnosticMetricsSink metricsSink = null;
                CompositeSink compositeSink = null;
                TelemetryFusionEngine fusionEngine = null;

                try
                {
                    grpcMonitor = new GrpcTelemetryMonitor(config.Grpc.Host, config.Grpc.Port, config.Grpc.Passphrase, config.Grpc.ActionsIntervalMs);
                    grpcMonitor.Start();

                    string resolvedOutputDir = ConfigStore.ResolveOutputDirectory(config.Output.OutputDir, resolvedConfigPath);
                    captureSource = ScreenCaptureFactory.Create(config.Capture != null ? config.Capture.Backend : "Auto");
                    if (string.Equals(config.Ocr.EngineMode, "WinRtOnly", StringComparison.OrdinalIgnoreCase))
                        ocrEngine = new WinRtDisplayInfoOcrEngine(config.Ocr.LanguageTag, config.Ocr.EnableRowBandPacking);
                    else
                    {
                        string modelPath = ConfigStore.ResolveModelPath(resolvedConfigPath);
                        if (System.IO.File.Exists(modelPath))
                            ocrEngine = new MiniCnnOcrEngine(modelPath, config.Ocr.LanguageTag, config.Ocr.EnableRowBandPacking);
                        else
                        {
                            Console.WriteLine("Mini-CNN model not found (" + modelPath + "); falling back to Windows.Media.Ocr.");
                            ocrEngine = new WinRtDisplayInfoOcrEngine(config.Ocr.LanguageTag, config.Ocr.EnableRowBandPacking);
                        }
                    }

                    metricsSink = new DiagnosticMetricsSink();
                    Action<Exception> onSinkError = delegate(Exception sinkEx)
                    {
                        TelemetryFusionEngine eng = fusionEngine;
                        if (eng != null) eng.RecordSinkError(sinkEx);
                    };
                    recorderSink = new SessionRecorderSink(
                        resolvedOutputDir,
                        config.Output,
                        config.Ocr.TargetHz,
                        delegate(string finalizedPath) { Console.WriteLine("Saved: " + finalizedPath); },
                        onSinkError);

                    List<ITelemetrySink> sinkList = new List<ITelemetrySink> { recorderSink, metricsSink };
                    AgentSinkContext sinkContext = new AgentSinkContext
                    {
                        Config = config,
                        ConfigPath = resolvedConfigPath,
                        OutputDirectory = resolvedOutputDir,
                        OnSinkError = onSinkError
                    };
                    ITelemetrySink[] extensionSinks = ExtensionHost.CreateSinks(earlyExtensions, sinkContext);
                    for (int esi = 0; esi < extensionSinks.Length; esi++) sinkList.Add(extensionSinks[esi]);
                    compositeSink = new CompositeSink(sinkList.ToArray(), onSinkError);

                    fusionEngine = new TelemetryFusionEngine(
                        config, captureSource, ocrEngine, grpcMonitor, compositeSink, metricsSink, recorderSink.ActiveOutputPath);
                    Console.WriteLine("Output: " + recorderSink.ActiveOutputPath);
                    Console.WriteLine("Capturing... Press Ctrl+C to stop.");
                    fusionEngine.Start();

                    if (config.ClockSync.EnableBackendTime || config.ClockSync.EnableSntp)
                    {
                        TelemetryFusionEngine activeEngine = fusionEngine;
                        ClockSyncConfig syncCfg = config.ClockSync.Clone();
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            ClockSyncResult cs = ClockSyncHelper.QueryWithGlobalBudget(syncCfg);
                            if (cs != null && activeEngine.IsRunning)
                            {
                                activeEngine.SetClockSyncResult(cs);
                                Console.WriteLine(string.Format(
                                    CultureInfo.InvariantCulture,
                                    "ClockSync synced ({0}): offset {1:+0.0;-0.0;0.0} ms, RTT {2:0.0} ms",
                                    cs.Source, cs.OffsetMs, cs.RttMs));
                            }
                        });
                    }

                    Stopwatch runWatch = Stopwatch.StartNew();
                    while (!stopSignal.IsSet)
                    {
                        if (opts.DurationSec.HasValue && runWatch.Elapsed.TotalSeconds >= opts.DurationSec.Value) break;
                        int waitMs = 1000;
                        if (opts.DurationSec.HasValue)
                        {
                            double remMs = (opts.DurationSec.Value - runWatch.Elapsed.TotalSeconds) * 1000.0;
                            if (remMs <= 0.0) break;
                            if (remMs < waitMs) waitMs = Math.Max(10, (int)remMs);
                        }
                        if (stopSignal.Wait(waitMs)) break;
                        PrintLiveLine(fusionEngine.GetLiveDiagnostics(), runWatch.Elapsed.TotalSeconds);
                    }

                    fusionEngine.Stop();
                    compositeSink.Flush();
                    PipelineSnapshot finalSnap = fusionEngine.GetLiveDiagnostics();
                    Console.WriteLine();
                    Console.WriteLine("=== Capture Summary ===");
                    Console.WriteLine("Output File:       " + finalSnap.OutputFilePath);
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "Elapsed:           {0:0.00} s", runWatch.Elapsed.TotalSeconds));
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "Frames Emitted:    {0} (Outliers Rejected: {1})", finalSnap.TotalFrames, finalSnap.OutliersRejected));
                    if (finalSnap.SinkErrors > 0)
                        Console.Error.WriteLine(string.Format(CultureInfo.InvariantCulture, "WARNING: Sink Errors: {0} (Last: {1})", finalSnap.SinkErrors, string.IsNullOrEmpty(finalSnap.LastSinkError) ? "unknown" : finalSnap.LastSinkError));
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "Final Rates:       CAP {0:0.0} Hz | OCR {1:0.0} Hz ({2:0.0} ms avg) | FUS {3:0.0} Hz", finalSnap.CaptureHz, finalSnap.OcrHz, finalSnap.AvgOcrLatencyMs, finalSnap.FusionHz));
                    Console.WriteLine("Final gRPC Status: " + finalSnap.GrpcStatus);
                    return ExitOk;
                }
                finally
                {
                    Console.CancelKeyPress -= cancelHandler;
                    if (fusionEngine != null) { try { fusionEngine.Stop(); } catch { } try { fusionEngine.Dispose(); } catch { } }
                    if (grpcMonitor != null) { try { grpcMonitor.Stop(); } catch { } try { grpcMonitor.Dispose(); } catch { } }
                    if (compositeSink != null) { try { compositeSink.Flush(); } catch { } try { compositeSink.Dispose(); } catch { } }
                    if (recorderSink != null) { try { recorderSink.Dispose(); } catch { } }
                    if (ocrEngine != null) { try { ocrEngine.Dispose(); } catch { } }
                    if (captureSource != null) { try { captureSource.Dispose(); } catch { } }
                }
            }
        }

        private static void PrintLiveLine(PipelineSnapshot snap, double elapsedSec)
        {
            string locText = "-";
            if (snap.LatestFrame != null && snap.LatestFrame.Location != null)
            {
                LocationSection loc = snap.LatestFrame.Location;
                if (!string.IsNullOrEmpty(loc.Planet)) locText = loc.Planet + "/" + (string.IsNullOrEmpty(loc.WorldFrame) ? "NONE" : loc.WorldFrame);
                else if (!string.IsNullOrEmpty(loc.CurrentLocation)) locText = loc.CurrentLocation;
            }
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "[{0,6:0.0}s] CAP {1:0.0}Hz | OCR {2:0.0}Hz ({3:0.0}ms {4}/{5}) | gRPC {6} ({7:0.0}Hz) | FUS {8:0.0}Hz | Frames={9} | Outliers={10} | Drops={11} | Loc={12}",
                elapsedSec, snap.CaptureHz, snap.OcrHz, snap.AvgOcrLatencyMs, snap.LastOcrStatus ?? "Idle", snap.OcrBackend ?? "WinRT",
                snap.GrpcStatus ?? "Disconnected", snap.GrpcHz, snap.FusionHz, snap.TotalFrames, snap.OutliersRejected, snap.OcrDroppedFrames, locText));
        }
    }
}

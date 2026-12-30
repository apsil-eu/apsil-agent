using System;
using System.Globalization;
using System.Threading;
using Apsil.Agent.Common;

namespace Apsil.Agent.Cli
{
    public static partial class Program
    {
        private sealed class CliOptions
        {
            public bool ShowHelp;
            public bool ShowVersion;
            public bool PrintCapabilities;
            public bool CheckBackendTime;
            public string BackendTimeUrl;
            public bool PairDevice;
            public bool CheckAccount;
            public string ApiUrlOverride;
            public string ConfigPath;
            public string Host;
            public int? Port;
            public string Passphrase;
            public CaptureRegionConfig Region;
            public string OutDir;
            public double? DurationSec;
            public int? TargetHz;
            public bool BinaryReplay;
            public bool Jsonl;
            public bool NoJsonl;
            public bool NoSmartName;
            public bool AutoSplitMenu;
            public int? InstantReplaySec;
            public string SntpHost;
            public bool NoSntp;
            public string OcrMode;
            public bool DebugProbe;
            public string ProbeTag;
            public int? ProbeMaxCrops;
        }

        private static bool TryParseArgs(string[] args, out CliOptions opts, out string error)
        {
            opts = new CliOptions();
            error = null;
            if (args == null) return true;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.IsNullOrEmpty(arg)) continue;
                if (string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "/?", StringComparison.OrdinalIgnoreCase))
                {
                    opts.ShowHelp = true;
                    return true;
                }
                if (string.Equals(arg, "--version", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "-v", StringComparison.OrdinalIgnoreCase))
                {
                    opts.ShowVersion = true;
                }
                else if (string.Equals(arg, "--print-capabilities", StringComparison.OrdinalIgnoreCase)) opts.PrintCapabilities = true;
                else if (string.Equals(arg, "--check-backend-time", StringComparison.OrdinalIgnoreCase)) opts.CheckBackendTime = true;
                else if (string.Equals(arg, "--backend-time-url", StringComparison.OrdinalIgnoreCase)) { if (!TryNextValue(args, ref i, arg, out opts.BackendTimeUrl, out error)) return false; }
                else if (string.Equals(arg, "--pair-device", StringComparison.OrdinalIgnoreCase)) opts.PairDevice = true;
                else if (string.Equals(arg, "--check-account", StringComparison.OrdinalIgnoreCase)) opts.CheckAccount = true;
                else if (string.Equals(arg, "--api-url", StringComparison.OrdinalIgnoreCase)) { if (!TryNextValue(args, ref i, arg, out opts.ApiUrlOverride, out error)) return false; }
                else if (string.Equals(arg, "--config", StringComparison.OrdinalIgnoreCase)) { if (!TryNextValue(args, ref i, arg, out opts.ConfigPath, out error)) return false; }
                else if (string.Equals(arg, "--host", StringComparison.OrdinalIgnoreCase)) { if (!TryNextValue(args, ref i, arg, out opts.Host, out error)) return false; }
                else if (string.Equals(arg, "--port", StringComparison.OrdinalIgnoreCase))
                {
                    string val; int p;
                    if (!TryNextValue(args, ref i, arg, out val, out error)) return false;
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out p) || p < 1 || p > 65535) { error = "Invalid --port value (expected 1..65535)."; return false; }
                    opts.Port = p;
                }
                else if (string.Equals(arg, "--passphrase", StringComparison.OrdinalIgnoreCase)) { if (!TryNextValue(args, ref i, arg, out opts.Passphrase, out error)) return false; }
                else if (string.Equals(arg, "--region", StringComparison.OrdinalIgnoreCase))
                {
                    string val; CaptureRegionConfig parsedRegion;
                    if (!TryNextValue(args, ref i, arg, out val, out error)) return false;
                    if (!TryParseRegion(val, out parsedRegion)) { error = "Invalid --region value (expected x,y,w,h with w>=64, h>=64)."; return false; }
                    opts.Region = parsedRegion;
                }
                else if (string.Equals(arg, "--out-dir", StringComparison.OrdinalIgnoreCase)) { if (!TryNextValue(args, ref i, arg, out opts.OutDir, out error)) return false; }
                else if (string.Equals(arg, "--duration-sec", StringComparison.OrdinalIgnoreCase))
                {
                    string val; double d;
                    if (!TryNextValue(args, ref i, arg, out val, out error)) return false;
                    if (!double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out d) || d <= 0.0 || double.IsNaN(d) || double.IsInfinity(d)) { error = "Invalid --duration-sec value (expected > 0)."; return false; }
                    opts.DurationSec = d;
                }
                else if (string.Equals(arg, "--target-hz", StringComparison.OrdinalIgnoreCase))
                {
                    string val; int hz;
                    if (!TryNextValue(args, ref i, arg, out val, out error)) return false;
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out hz) || hz < 1 || hz > 60) { error = "Invalid --target-hz value (expected 1..60)."; return false; }
                    opts.TargetHz = hz;
                }
                else if (string.Equals(arg, "--binary-replay", StringComparison.OrdinalIgnoreCase)) opts.BinaryReplay = true;
                else if (string.Equals(arg, "--jsonl", StringComparison.OrdinalIgnoreCase)) opts.Jsonl = true;
                else if (string.Equals(arg, "--no-jsonl", StringComparison.OrdinalIgnoreCase)) opts.NoJsonl = true;
                else if (string.Equals(arg, "--no-smart-name", StringComparison.OrdinalIgnoreCase)) opts.NoSmartName = true;
                else if (string.Equals(arg, "--auto-split-menu", StringComparison.OrdinalIgnoreCase)) opts.AutoSplitMenu = true;
                else if (string.Equals(arg, "--instant-replay", StringComparison.OrdinalIgnoreCase))
                {
                    string val; int sec;
                    if (!TryNextValue(args, ref i, arg, out val, out error)) return false;
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out sec) || sec < 30 || sec > 600) { error = "Invalid --instant-replay value (expected 30..600)."; return false; }
                    opts.InstantReplaySec = sec;
                }
                else if (string.Equals(arg, "--sntp-host", StringComparison.OrdinalIgnoreCase)) { if (!TryNextValue(args, ref i, arg, out opts.SntpHost, out error)) return false; }
                else if (string.Equals(arg, "--no-sntp", StringComparison.OrdinalIgnoreCase)) opts.NoSntp = true;
                else if (string.Equals(arg, "--ocr-mode", StringComparison.OrdinalIgnoreCase))
                {
                    string val;
                    if (!TryNextValue(args, ref i, arg, out val, out error)) return false;
                    if (string.Equals(val, "winrt", StringComparison.OrdinalIgnoreCase) || string.Equals(val, "winrtonly", StringComparison.OrdinalIgnoreCase)) opts.OcrMode = "WinRtOnly";
                    else if (string.Equals(val, "cnn", StringComparison.OrdinalIgnoreCase) || string.Equals(val, "minicnn", StringComparison.OrdinalIgnoreCase)) opts.OcrMode = "MiniCnn";
                    else if (string.Equals(val, "auto", StringComparison.OrdinalIgnoreCase)) opts.OcrMode = "Auto";
                    else { error = "Invalid --ocr-mode value (expected auto|cnn|winrt)."; return false; }
                }
                else if (string.Equals(arg, "--debug-probe", StringComparison.OrdinalIgnoreCase)) opts.DebugProbe = true;
                else if (string.Equals(arg, "--probe-tag", StringComparison.OrdinalIgnoreCase)) { if (!TryNextValue(args, ref i, arg, out opts.ProbeTag, out error)) return false; }
                else if (string.Equals(arg, "--probe-max-crops", StringComparison.OrdinalIgnoreCase))
                {
                    string val; int mc;
                    if (!TryNextValue(args, ref i, arg, out val, out error)) return false;
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out mc) || mc < 20 || mc > 1000) { error = "Invalid --probe-max-crops value (expected 20..1000)."; return false; }
                    opts.ProbeMaxCrops = mc;
                }
                else
                {
                    error = "Unknown option: " + arg;
                    return false;
                }
            }

            if (opts.Jsonl && opts.NoJsonl)
            {
                error = "Cannot combine --jsonl and --no-jsonl.";
                return false;
            }

            int modeCount = (opts.CheckBackendTime ? 1 : 0) + (opts.PairDevice ? 1 : 0) + (opts.CheckAccount ? 1 : 0) +
                            (opts.ShowVersion ? 1 : 0) + (opts.PrintCapabilities ? 1 : 0);
            if (modeCount > 1)
            {
                error = "Specify only one standalone command flag (--version, --print-capabilities, --check-backend-time, --pair-device, or --check-account).";
                return false;
            }
            return true;
        }

        private static bool TryNextValue(string[] args, ref int index, string optionName, out string value, out string error)
        {
            if (index + 1 >= args.Length || string.IsNullOrEmpty(args[index + 1]))
            {
                value = null;
                error = "Missing value for " + optionName;
                return false;
            }
            index++;
            value = args[index];
            error = null;
            return true;
        }

        private static bool TryParseRegion(string raw, out CaptureRegionConfig region)
        {
            region = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string[] parts = raw.Split(',');
            if (parts.Length != 4) return false;
            int x, y, w, h;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out x)) return false;
            if (!int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out y)) return false;
            if (!int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out w)) return false;
            if (!int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) return false;
            if (w < 64 || h < 64) return false;
            CaptureRegionConfig cfg = new CaptureRegionConfig { X = x, Y = y, Width = w, Height = h };
            cfg.NormalizeAndClamp();
            region = cfg;
            return true;
        }

        private static int RunPairDeviceCli(string configPathArg, string apiUrlOverride)
        {
            string resolvedCfg = !string.IsNullOrWhiteSpace(configPathArg) ? configPathArg : ConfigStore.ResolveConfigPath();
            ClientConfig cfg = ConfigStore.LoadOrDefault(resolvedCfg);
            if (cfg.Account == null) cfg.Account = new AccountConfig();
            string apiUrl = !string.IsNullOrWhiteSpace(apiUrlOverride) ? apiUrlOverride.Trim().TrimEnd('/') : cfg.Account.ApiBaseUrl;

            Console.WriteLine("Apsil Account Device Flow (RFC 8628)");
            Console.WriteLine("API: " + apiUrl);

            DeviceCodeStartResult start = DeviceFlowAuthClient.StartDeviceAuthorization(apiUrl, 5000);
            if (!start.Success) { Console.Error.WriteLine("PairDevice START FAIL: " + SecretRedactor.Redact(start.ErrorDescription ?? start.Error ?? "unknown")); return ExitRuntimeError; }

            Console.WriteLine("User Code:        " + start.UserCode);
            Console.WriteLine("Verification URL: " + start.VerificationUriComplete);
            Console.WriteLine("Expires in:       " + start.ExpiresIn.ToString(CultureInfo.InvariantCulture) + "s (polling every " + start.IntervalSeconds.ToString(CultureInfo.InvariantCulture) + "s)");
            Console.WriteLine("Waiting for approval on portal.apsil.eu... Press Ctrl+C to cancel.");

            using (ManualResetEventSlim cancelSignal = new ManualResetEventSlim(false))
            {
                ConsoleCancelEventHandler handler = delegate(object sender, ConsoleCancelEventArgs e)
                {
                    e.Cancel = true;
                    try { cancelSignal.Set(); } catch { }
                };
                Console.CancelKeyPress += handler;
                try
                {
                    int intervalSec = Math.Max(1, start.IntervalSeconds);
                    DateTime expiresUtc = DateTime.UtcNow.AddSeconds(start.ExpiresIn);
                    while (DateTime.UtcNow < expiresUtc)
                    {
                        if (cancelSignal.Wait(intervalSec * 1000)) { Console.Error.WriteLine("PairDevice CANCELLED."); return ExitRuntimeError; }
                        DeviceTokenResult tok = DeviceFlowAuthClient.PollDeviceTokenOnce(apiUrl, start.DeviceCode, 5000);
                        if (tok.Success)
                        {
                            cfg.Account.ApiBaseUrl = apiUrl;
                            cfg.Account.RefreshToken = tok.RefreshToken;
                            cfg.Account.DeviceId = tok.DeviceId ?? string.Empty;
                            cfg.Account.DisplayName = tok.DisplayName ?? string.Empty;
                            string savePath = ConfigStore.ResolveLocalSavePath(resolvedCfg);
                            ConfigStore.Save(savePath, cfg);
                            Console.WriteLine("PairDevice OK display_name=" + cfg.Account.DisplayName + " device_id=" + cfg.Account.DeviceId);
                            Console.WriteLine("Refresh token stored encrypted via Windows DPAPI in " + savePath);
                            return ExitOk;
                        }
                        if (tok.SlowDown)
                        {
                            intervalSec = Math.Min(30, intervalSec + 5);
                            Console.WriteLine("  slow_down -> polling every " + intervalSec.ToString(CultureInfo.InvariantCulture) + "s");
                        }
                        else if (!tok.Pending)
                        {
                            Console.Error.WriteLine("PairDevice FAIL: " + SecretRedactor.Redact(tok.ErrorDescription ?? tok.Error ?? "unknown"));
                            return ExitRuntimeError;
                        }
                    }
                    Console.Error.WriteLine("PairDevice FAIL: expired_token");
                    return ExitRuntimeError;
                }
                finally { Console.CancelKeyPress -= handler; }
            }
        }

        private static int RunCheckAccountCli(string configPathArg, string apiUrlOverride)
        {
            string resolvedCfg = !string.IsNullOrWhiteSpace(configPathArg) ? configPathArg : ConfigStore.ResolveConfigPath();
            ClientConfig cfg = ConfigStore.LoadOrDefault(resolvedCfg);
            if (cfg.Account == null || string.IsNullOrEmpty(cfg.Account.RefreshToken))
            {
                Console.Error.WriteLine("Account NOT LINKED (no refresh token stored in DPAPI config).");
                return ExitRuntimeError;
            }
            string apiUrl = !string.IsNullOrWhiteSpace(apiUrlOverride) ? apiUrlOverride.Trim().TrimEnd('/') : cfg.Account.ApiBaseUrl;
            string savePath = ConfigStore.ResolveLocalSavePath(resolvedCfg);

            DeviceTokenResult rot = DeviceFlowAuthClient.RefreshAccessToken(apiUrl, cfg.Account.RefreshToken, 5000);
            if (!rot.Success)
            {
                if (rot.InvalidGrant)
                {
                    cfg.Account.RefreshToken = string.Empty; cfg.Account.DeviceId = string.Empty;
                    cfg.Account.DisplayName = string.Empty; cfg.Grpc.RefreshToken = string.Empty;
                    ConfigStore.Save(savePath, cfg);
                    Console.Error.WriteLine("Account REVOKED/INVALID_GRANT: local refresh token cleared.");
                }
                else Console.Error.WriteLine("Account REFRESH FAIL: " + SecretRedactor.Redact(rot.ErrorDescription ?? rot.Error ?? "unknown"));
                return ExitRuntimeError;
            }

            cfg.Account.ApiBaseUrl = apiUrl;
            cfg.Account.RefreshToken = rot.RefreshToken;
            if (!string.IsNullOrEmpty(rot.DeviceId)) cfg.Account.DeviceId = rot.DeviceId;
            if (!string.IsNullOrEmpty(rot.DisplayName)) cfg.Account.DisplayName = rot.DisplayName;
            ConfigStore.Save(savePath, cfg);

            AccountIdentityResult id = DeviceFlowAuthClient.GetIdentity(apiUrl, rot.AccessToken, 5000);
            if (id.Revoked)
            {
                cfg.Account.RefreshToken = string.Empty; cfg.Account.DeviceId = string.Empty;
                cfg.Account.DisplayName = string.Empty; cfg.Grpc.RefreshToken = string.Empty;
                ConfigStore.Save(savePath, cfg);
                Console.Error.WriteLine("Account REVOKED on /me: local refresh token cleared.");
                return ExitRuntimeError;
            }
            if (!id.Success) { Console.Error.WriteLine("Account /me FAIL (rotated token saved): " + SecretRedactor.Redact(id.Error ?? "unknown")); return ExitRuntimeError; }

            cfg.Account.DeviceId = id.DeviceId ?? cfg.Account.DeviceId;
            cfg.Account.DisplayName = id.DisplayName ?? cfg.Account.DisplayName;
            ConfigStore.Save(savePath, cfg);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "Account OK display_name={0} device_id={1} scope={2} (DPAPI rotated)", id.DisplayName, id.DeviceId, id.Scope));
            return ExitOk;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("ApsilCollector " + AppInfo.TagVersion);
            Console.WriteLine("Usage: ApsilCollector.exe [options]");
            Console.WriteLine("Exit codes: 0 = ok, 1 = runtime error, 2 = invalid usage/args, 3 = lab access denied");
            Console.WriteLine("Options:");
            Console.WriteLine("  -h, --help             Show this help and exit 0");
            Console.WriteLine("  -v, --version          Print version (" + AppInfo.TagVersion + ") and exit 0");
            Console.WriteLine("  --print-capabilities   Print build profile capabilities and exit 0");
            Console.WriteLine("  --check-backend-time   Probe https://api.apsil.eu/time (Cristian Tier 1) and exit");
            Console.WriteLine("  --backend-time-url <u> Override URL for --check-backend-time (allowlist only)");
            Console.WriteLine("  --pair-device          Pair this PC with Apsil account via RFC 8628 Device Flow");
            Console.WriteLine("  --check-account        Refresh DPAPI token (rotation) and verify GET /me");
            Console.WriteLine("  --api-url <url>        Override API base URL (allowlist only)");
            Console.WriteLine("  --config <path>        Path to JSON config file (default: %LOCALAPPDATA%\\ApsilAgent\\client.local.json)");
            Console.WriteLine("  --host <host>          gRPC server host (default: 127.0.0.1)");
            Console.WriteLine("  --port <port>          gRPC server port (default: 2942)");
            Console.WriteLine("  --passphrase <pass>    gRPC Bearer passphrase (never logged, DPAPI encrypted on save)");
            Console.WriteLine("  --region <x,y,w,h>     VirtualScreen capture region (signed x,y; w,h >= 64)");
            Console.WriteLine("  --out-dir <dir>        Output directory for replay files");
            Console.WriteLine("  --duration-sec <sec>   Optional capture duration in seconds (else run until Ctrl+C)");
            Console.WriteLine("  --target-hz <hz>       Target capture rate 1..60 (default: 30)");
            Console.WriteLine("  --binary-replay        Enable compressed .apreplay v6 output (default: ON)");
            Console.WriteLine("  --jsonl                Also write verbose .jsonl debug output (default: OFF)");
            Console.WriteLine("  --no-jsonl             Disable .jsonl output");
            Console.WriteLine("  --no-smart-name        Disable <Player>_<Ship>_timestamp renaming on close");
            Console.WriteLine("  --auto-split-menu      Auto-split on return to main menu after gameplay");
            Console.WriteLine("  --instant-replay <sec> Buffer 30..600s in RAM instead of writing continuously");
            Console.WriteLine("  --sntp-host <host>     Opt-in read-only SNTP host for log offset (default: time.cloudflare.com)");
            Console.WriteLine("  --no-sntp              Disable SNTP clock offset sync");
            Console.WriteLine("  --ocr-mode <auto|cnn|winrt> OCR engine mode (default: auto Mini-CNN SIMD + WinRT fallback)");
            Console.WriteLine("  --debug-probe          Enable campaign debug probe (full-lab build only)");
            Console.WriteLine("  --probe-tag <tag>      Optional tag suffix for debug probe folder");
            Console.WriteLine("  --probe-max-crops <n>  Max debug probe crops 20..1000 (default: 300)");
        }
    }
}

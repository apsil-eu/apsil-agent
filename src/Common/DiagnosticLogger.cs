using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Apsil.Agent.Common
{
    /// <summary>
    /// Thread-safe, zero-NuGet Day-2 diagnostic logger with 1 MiB rotation (agent.log / agent.log.1)
    /// and unconditional SecretRedactor + %USERPROFILE% masking.
    /// </summary>
    public static class DiagnosticLogger
    {
        public const long MaxLogFileBytes = 1024L * 1024L;
        public const string LogFileName = "agent.log";
        public const string BackupLogFileName = "agent.log.1";

        private static readonly object LockObj = new object();
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static string _overrideDir;

        public static void ConfigureDirectory(string directoryPath)
        {
            lock (LockObj)
            {
                _overrideDir = string.IsNullOrWhiteSpace(directoryPath) ? null : directoryPath.Trim();
            }
        }

        public static string GetLogDirectory()
        {
            lock (LockObj)
            {
                if (!string.IsNullOrEmpty(_overrideDir)) return _overrideDir;
            }
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(localAppData))
            {
                localAppData = Path.GetTempPath();
            }
            return Path.Combine(localAppData, "ApsilAgent", "logs");
        }

        public static string GetLogFilePath()
        {
            return Path.Combine(GetLogDirectory(), LogFileName);
        }

        public static void Info(string area, string message, params string[] secrets)
        {
            Write("INFO", area, message, null, secrets);
        }

        public static void Warn(string area, string message, params string[] secrets)
        {
            Write("WARN", area, message, null, secrets);
        }

        public static void Error(string area, string message, Exception ex, params string[] secrets)
        {
            Write("ERROR", area, message, ex, secrets);
        }

        public static string SanitizeText(string raw, params string[] secrets)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string s = SecretRedactor.Redact(raw, secrets);
            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(userProfile) && userProfile.Length >= 4)
                {
                    s = ReplaceOrdinalIgnoreCase(s, userProfile, "%USERPROFILE%");
                    string fwd = userProfile.Replace('\\', '/');
                    if (!string.Equals(fwd, userProfile, StringComparison.Ordinal))
                    {
                        s = ReplaceOrdinalIgnoreCase(s, fwd, "%USERPROFILE%");
                    }
                }
            }
            catch
            {
            }
            return s;
        }

        private static void Write(string level, string area, string message, Exception ex, string[] secrets)
        {
            try
            {
                StringBuilder sb = new StringBuilder(256);
                sb.Append(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
                sb.Append(" [").Append(level).Append("] [").Append(string.IsNullOrWhiteSpace(area) ? "App" : area.Trim()).Append("] ");
                sb.Append(SanitizeText(message ?? string.Empty, secrets));
                if (ex != null)
                {
                    sb.Append(" | ").Append(ex.GetType().FullName).Append(": ");
                    sb.Append(SanitizeText(ex.Message ?? string.Empty, secrets));
                    string stack = ex.StackTrace;
                    if (!string.IsNullOrEmpty(stack))
                    {
                        sb.AppendLine();
                        sb.Append(SanitizeText(stack, secrets));
                    }
                }
                sb.AppendLine();
                byte[] bytes = Utf8NoBom.GetBytes(sb.ToString());

                lock (LockObj)
                {
                    string dir = GetLogDirectory();
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    string logPath = Path.Combine(dir, LogFileName);
                    string backupPath = Path.Combine(dir, BackupLogFileName);

                    if (File.Exists(logPath))
                    {
                        long curLen = new FileInfo(logPath).Length;
                        if (curLen + bytes.Length > MaxLogFileBytes)
                        {
                            try
                            {
                                if (File.Exists(backupPath)) File.Delete(backupPath);
                                File.Move(logPath, backupPath);
                            }
                            catch
                            {
                            }
                        }
                    }

                    using (FileStream fs = new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush();
                    }
                }
            }
            catch
            {
                // Diagnostic logging must never crash the agent.
            }
        }

        public static string ReadTail(int maxChars = 65536)
        {
            if (maxChars <= 0) return string.Empty;
            lock (LockObj)
            {
                try
                {
                    string path = GetLogFilePath();
                    if (!File.Exists(path)) return "(empty)";
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        long maxBytes = Math.Min(fs.Length, (long)maxChars * 2L);
                        if (fs.Length > maxBytes) fs.Seek(-maxBytes, SeekOrigin.End);
                        using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                        {
                            string text = sr.ReadToEnd();
                            if (text.Length > maxChars)
                            {
                                text = text.Substring(text.Length - maxChars);
                            }
                            return SanitizeText(text);
                        }
                    }
                }
                catch (Exception ex)
                {
                    return "(unreadable: " + SanitizeText(ex.Message) + ")";
                }
            }
        }

        public static string BuildDiagnosticBundleText(ClientConfig cfg, PipelineSnapshot snap, string capabilitiesLine)
        {
            string[] secrets = CollectSecrets(cfg);
            StringBuilder sb = new StringBuilder(4096);
            sb.AppendLine("=== Apsil Agent Diagnostic Bundle ===");
            sb.AppendLine("GeneratedUtc: " + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            sb.AppendLine("Version: " + AppInfo.TagVersion);
            sb.AppendLine("Capabilities: " + (capabilitiesLine ?? "unknown"));
            sb.AppendLine("OS: " + SanitizeText(RuntimeInformation.OSDescription, secrets));
            sb.AppendLine("Framework: " + RuntimeInformation.FrameworkDescription);
            sb.AppendLine("Architecture: " + RuntimeInformation.ProcessArchitecture);
            sb.AppendLine("LogFile: " + SanitizeText(GetLogFilePath(), secrets));
            sb.AppendLine();

            if (cfg != null)
            {
                sb.AppendLine("--- Config Summary (Redacted) ---");
                sb.AppendLine("CaptureBackend: " + (cfg.Capture != null ? cfg.Capture.Backend : "-"));
                if (cfg.CaptureRegion != null)
                {
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "CaptureRegion: X={0} Y={1} W={2} H={3}",
                        cfg.CaptureRegion.X, cfg.CaptureRegion.Y, cfg.CaptureRegion.Width, cfg.CaptureRegion.Height));
                }
                if (cfg.Ocr != null)
                {
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Ocr: TargetHz={0} Engine={1} Workers={2} Lang={3} AutoRegion={4}",
                        cfg.Ocr.TargetHz, cfg.Ocr.EngineMode, cfg.Ocr.WorkerCount, cfg.Ocr.LanguageTag, cfg.Ocr.AutoManageRegion));
                }
                if (cfg.Grpc != null)
                {
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Grpc: Host={0} Port={1} PassphraseConfigured={2}",
                        cfg.Grpc.Host, cfg.Grpc.Port, !string.IsNullOrEmpty(cfg.Grpc.Passphrase)));
                }
                if (cfg.Output != null)
                {
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Output: InstantReplay={0} ({1}s) AutoRecord={2} JsonlDebug={3}",
                        cfg.Output.InstantReplayMode, cfg.Output.InstantReplaySeconds, cfg.Output.AutoRecordOnInGame, cfg.Output.EnableJsonlSink));
                }
                sb.AppendLine();
            }

            if (snap != null)
            {
                sb.AppendLine("--- Live Pipeline Snapshot ---");
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Running={0} CaptureHz={1:0.0} FusionHz={2:0.0} OcrHz={3:0.0} AvgOcrMs={4:0.0} P95OcrMs={5:0.0}",
                    snap.IsRunning, snap.CaptureHz, snap.FusionHz, snap.OcrHz, snap.AvgOcrLatencyMs, snap.P95OcrLatencyMs));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "OcrBackend={0} Workers={1} Rescue={2} Fallbacks={3} QueueDrops={4} EmptyDrops={5} OutOfOrderDrops={6}",
                    snap.OcrBackend, snap.OcrActiveWorkers, snap.OcrRescueWorkerActive, snap.OcrWinRtFallbacks, snap.OcrQueueDrops, snap.OcrEmptyDrops, snap.OcrOutOfOrderDrops));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "GrpcStatus={0} GrpcHz={1:0.0} Frames={2} Outliers={3} CaptureErr={4} OcrErr={5} SinkErr={6}",
                    snap.GrpcStatus, snap.GrpcHz, snap.TotalFrames, snap.OutliersRejected, snap.CaptureErrors, snap.OcrErrors, snap.SinkErrors));
                if (!string.IsNullOrEmpty(snap.LastSinkError))
                {
                    sb.AppendLine("LastSinkError: " + SanitizeText(snap.LastSinkError, secrets));
                }
                sb.AppendLine();
            }

            sb.AppendLine("--- Recent Log Tail (agent.log) ---");
            sb.AppendLine(SanitizeText(ReadTail(65536), secrets));

            return SanitizeText(sb.ToString(), secrets);
        }

        private static string[] CollectSecrets(ClientConfig cfg)
        {
            if (cfg == null) return Array.Empty<string>();
            string pass = cfg.Grpc != null ? cfg.Grpc.Passphrase : null;
            string refresh = cfg.Account != null ? cfg.Account.RefreshToken : null;
            string alias = cfg.Output != null ? cfg.Output.LocalPlayerAlias : null;
            return new string[] { pass, refresh, alias };
        }

        private static string ReplaceOrdinalIgnoreCase(string input, string oldValue, string newValue)
        {
            int idx = input.IndexOf(oldValue, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return input;
            StringBuilder sb = new StringBuilder(input.Length);
            int cur = 0;
            while (idx >= 0)
            {
                sb.Append(input, cur, idx - cur);
                sb.Append(newValue);
                cur = idx + oldValue.Length;
                idx = input.IndexOf(oldValue, cur, StringComparison.OrdinalIgnoreCase);
            }
            sb.Append(input, cur, input.Length - cur);
            return sb.ToString();
        }
    }
}

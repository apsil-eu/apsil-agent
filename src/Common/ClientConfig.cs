using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;

namespace Apsil.Agent.Common
{
    public sealed class OutputConfig
    {
        private static readonly string[] TacticalNatoWords = new string[]
        {
            "Bravo", "Charlie", "Echo", "Foxtrot", "Kilo", "Lima",
            "Oscar", "Romeo", "Sierra", "Tango", "Victor", "Zulu"
        };

        public string OutputDir { get; set; }
        public string ObsVideoFolder { get; set; }
        public string FilePrefix { get; set; }
        public string LocalPlayerAlias { get; set; }
        public bool FlushEveryFrame { get; set; }
        public bool EnableBinaryReplaySink { get; set; }
        public bool EnableJsonlSink { get; set; }
        public bool SmartFileNaming { get; set; }
        public bool InstantReplayMode { get; set; }
        public int InstantReplaySeconds { get; set; }
        public bool AutoSplitOnMainMenu { get; set; }
        public bool AutoRecordOnInGame { get; set; }
        public bool AutoBookmarkCombatEvents { get; set; }

        public OutputConfig()
        {
            OutputDir = "captures";
            ObsVideoFolder = string.Empty;
            FilePrefix = "apsil_session";
            LocalPlayerAlias = GenerateTacticalCallsign();
            FlushEveryFrame = true;
            EnableBinaryReplaySink = true;
            EnableJsonlSink = false;
            SmartFileNaming = true;
            InstantReplayMode = false;
            InstantReplaySeconds = 180;
            AutoSplitOnMainMenu = true;
            AutoRecordOnInGame = false;
            AutoBookmarkCombatEvents = false;
        }

        public static string GenerateTacticalCallsign()
        {
            int wordIdx = RandomNumberGenerator.GetInt32(TacticalNatoWords.Length);
            int hexVal = RandomNumberGenerator.GetInt32(256);
            return TacticalNatoWords[wordIdx] + "-" + hexVal.ToString("X2", CultureInfo.InvariantCulture);
        }

        public static bool IsLegacyDefaultAlias(string raw)
        {
            return string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "Pilot", StringComparison.OrdinalIgnoreCase);
        }

        public static string SanitizePlayerAlias(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return GenerateTacticalCallsign();
            string trimmed = raw.Trim();
            char[] buf = new char[Math.Min(32, trimmed.Length)];
            int len = 0;
            for (int i = 0; i < trimmed.Length && len < 32; i++)
            {
                char c = trimmed[i];
                if (c < 0x20 || c == 0x7F || c == '\u200E' || c == '\u200F' ||
                    (c >= '\u202A' && c <= '\u202E') || (c >= '\u2066' && c <= '\u2069'))
                    continue;
                buf[len++] = c;
            }
            string clean = new string(buf, 0, len).Trim();
            return string.IsNullOrEmpty(clean) ? GenerateTacticalCallsign() : clean;
        }

        public void NormalizeAndClamp()
        {
            if (string.IsNullOrWhiteSpace(OutputDir)) OutputDir = "captures";
            else OutputDir = OutputDir.Trim();
            ObsVideoFolder = string.IsNullOrWhiteSpace(ObsVideoFolder) ? string.Empty : ObsVideoFolder.Trim();
            if (string.IsNullOrWhiteSpace(FilePrefix)) FilePrefix = "apsil_session";
            else FilePrefix = FilePrefix.Trim();
            LocalPlayerAlias = IsLegacyDefaultAlias(LocalPlayerAlias) ? GenerateTacticalCallsign() : SanitizePlayerAlias(LocalPlayerAlias);
            if (InstantReplaySeconds < 30) InstantReplaySeconds = 30;
            else if (InstantReplaySeconds > 600) InstantReplaySeconds = 600;
            if (!EnableBinaryReplaySink && !EnableJsonlSink) EnableBinaryReplaySink = true;
        }

        public OutputConfig Clone()
        {
            OutputConfig c = new OutputConfig();
            c.OutputDir = OutputDir;
            c.ObsVideoFolder = ObsVideoFolder;
            c.FilePrefix = FilePrefix;
            c.LocalPlayerAlias = LocalPlayerAlias;
            c.FlushEveryFrame = FlushEveryFrame;
            c.EnableBinaryReplaySink = EnableBinaryReplaySink;
            c.EnableJsonlSink = EnableJsonlSink;
            c.SmartFileNaming = SmartFileNaming;
            c.InstantReplayMode = InstantReplayMode;
            c.InstantReplaySeconds = InstantReplaySeconds;
            c.AutoSplitOnMainMenu = AutoSplitOnMainMenu;
            c.AutoRecordOnInGame = AutoRecordOnInGame;
            c.AutoBookmarkCombatEvents = AutoBookmarkCombatEvents;
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(13, StringComparer.Ordinal);
            d["OutputDir"] = OutputDir ?? "captures";
            d["ObsVideoFolder"] = ObsVideoFolder ?? string.Empty;
            d["FilePrefix"] = FilePrefix ?? "apsil_session";
            d["LocalPlayerAlias"] = SanitizePlayerAlias(LocalPlayerAlias);
            d["FlushEveryFrame"] = FlushEveryFrame;
            d["EnableBinaryReplaySink"] = EnableBinaryReplaySink;
            d["EnableJsonlSink"] = EnableJsonlSink;
            d["SmartFileNaming"] = SmartFileNaming;
            d["InstantReplayMode"] = InstantReplayMode;
            d["InstantReplaySeconds"] = InstantReplaySeconds;
            d["AutoSplitOnMainMenu"] = AutoSplitOnMainMenu;
            d["AutoRecordOnInGame"] = AutoRecordOnInGame;
            d["AutoBookmarkCombatEvents"] = AutoBookmarkCombatEvents;
            return d;
        }

        public static OutputConfig FromJsonObject(IDictionary<string, object> obj)
        {
            OutputConfig c = new OutputConfig();
            if (obj == null) return c;
            string sv;
            bool bv;
            int iv;
            if (ConfigJsonHelper.TryGetString(obj, "OutputDir", out sv) || ConfigJsonHelper.TryGetString(obj, "output_dir", out sv)) c.OutputDir = sv;
            if (ConfigJsonHelper.TryGetString(obj, "ObsVideoFolder", out sv) || ConfigJsonHelper.TryGetString(obj, "obs_video_folder", out sv)) c.ObsVideoFolder = sv;
            if (ConfigJsonHelper.TryGetString(obj, "FilePrefix", out sv) || ConfigJsonHelper.TryGetString(obj, "file_prefix", out sv)) c.FilePrefix = sv;
            if (ConfigJsonHelper.TryGetString(obj, "LocalPlayerAlias", out sv) || ConfigJsonHelper.TryGetString(obj, "local_player_alias", out sv))
                c.LocalPlayerAlias = IsLegacyDefaultAlias(sv) ? GenerateTacticalCallsign() : sv;
            else
                c.LocalPlayerAlias = GenerateTacticalCallsign();
            if (ConfigJsonHelper.TryGetBool(obj, "FlushEveryFrame", out bv) || ConfigJsonHelper.TryGetBool(obj, "flush_every_frame", out bv)) c.FlushEveryFrame = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "EnableBinaryReplaySink", out bv) || ConfigJsonHelper.TryGetBool(obj, "enable_binary_replay_sink", out bv)) c.EnableBinaryReplaySink = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "EnableJsonlSink", out bv) || ConfigJsonHelper.TryGetBool(obj, "enable_jsonl_sink", out bv)) c.EnableJsonlSink = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "SmartFileNaming", out bv) || ConfigJsonHelper.TryGetBool(obj, "smart_file_naming", out bv)) c.SmartFileNaming = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "InstantReplayMode", out bv) || ConfigJsonHelper.TryGetBool(obj, "instant_replay_mode", out bv)) c.InstantReplayMode = bv;
            if (ConfigJsonHelper.TryGetInt(obj, "InstantReplaySeconds", out iv) || ConfigJsonHelper.TryGetInt(obj, "instant_replay_seconds", out iv)) c.InstantReplaySeconds = iv;
            if (ConfigJsonHelper.TryGetBool(obj, "AutoSplitOnMainMenu", out bv) || ConfigJsonHelper.TryGetBool(obj, "auto_split_on_main_menu", out bv)) c.AutoSplitOnMainMenu = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "AutoRecordOnInGame", out bv) || ConfigJsonHelper.TryGetBool(obj, "auto_record_on_in_game", out bv)) c.AutoRecordOnInGame = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "AutoBookmarkCombatEvents", out bv) || ConfigJsonHelper.TryGetBool(obj, "auto_bookmark_combat_events", out bv)) c.AutoBookmarkCombatEvents = bv;
            c.NormalizeAndClamp();
            return c;
        }
    }

    public sealed class ClockSyncConfig
    {
        public bool EnableBackendTime { get; set; }
        public string BackendTimeUrl { get; set; }
        public int BackendTimeoutMs { get; set; }
        public bool EnableSntp { get; set; }
        public string SntpHost { get; set; }
        public int SntpPort { get; set; }
        public int SntpTimeoutMs { get; set; }

        public ClockSyncConfig()
        {
            EnableBackendTime = false;
            BackendTimeUrl = BackendClockSyncClient.DefaultTimeUrl;
            BackendTimeoutMs = 1500;
            EnableSntp = false;
            SntpHost = "time.cloudflare.com";
            SntpPort = 123;
            SntpTimeoutMs = 1500;
        }

        public void NormalizeAndClamp()
        {
            if (string.IsNullOrWhiteSpace(BackendTimeUrl)) BackendTimeUrl = BackendClockSyncClient.DefaultTimeUrl;
            else BackendTimeUrl = BackendTimeUrl.Trim();
            if (BackendTimeoutMs < 200) BackendTimeoutMs = 200;
            else if (BackendTimeoutMs > 5000) BackendTimeoutMs = 5000;
            if (string.IsNullOrWhiteSpace(SntpHost)) SntpHost = "time.cloudflare.com";
            else SntpHost = SntpHost.Trim();
            if (SntpPort < 1) SntpPort = 1;
            else if (SntpPort > 65535) SntpPort = 65535;
            if (SntpTimeoutMs < 200) SntpTimeoutMs = 200;
            else if (SntpTimeoutMs > 5000) SntpTimeoutMs = 5000;
        }

        public ClockSyncConfig Clone()
        {
            ClockSyncConfig c = new ClockSyncConfig();
            c.EnableBackendTime = EnableBackendTime;
            c.BackendTimeUrl = BackendTimeUrl;
            c.BackendTimeoutMs = BackendTimeoutMs;
            c.EnableSntp = EnableSntp;
            c.SntpHost = SntpHost;
            c.SntpPort = SntpPort;
            c.SntpTimeoutMs = SntpTimeoutMs;
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(7, StringComparer.Ordinal);
            d["EnableBackendTime"] = EnableBackendTime;
            d["BackendTimeUrl"] = BackendTimeUrl ?? BackendClockSyncClient.DefaultTimeUrl;
            d["BackendTimeoutMs"] = BackendTimeoutMs;
            d["EnableSntp"] = EnableSntp;
            d["SntpHost"] = SntpHost ?? "time.cloudflare.com";
            d["SntpPort"] = SntpPort;
            d["SntpTimeoutMs"] = SntpTimeoutMs;
            return d;
        }

        public static ClockSyncConfig FromJsonObject(IDictionary<string, object> obj)
        {
            ClockSyncConfig c = new ClockSyncConfig();
            if (obj == null) return c;
            bool bv;
            string sv;
            int iv;
            if (ConfigJsonHelper.TryGetBool(obj, "EnableBackendTime", out bv) || ConfigJsonHelper.TryGetBool(obj, "enable_backend_time", out bv)) c.EnableBackendTime = bv;
            if (ConfigJsonHelper.TryGetString(obj, "BackendTimeUrl", out sv) || ConfigJsonHelper.TryGetString(obj, "backend_time_url", out sv)) c.BackendTimeUrl = sv;
            if (ConfigJsonHelper.TryGetInt(obj, "BackendTimeoutMs", out iv) || ConfigJsonHelper.TryGetInt(obj, "backend_timeout_ms", out iv)) c.BackendTimeoutMs = iv;
            if (ConfigJsonHelper.TryGetBool(obj, "EnableSntp", out bv) || ConfigJsonHelper.TryGetBool(obj, "enable_sntp", out bv)) c.EnableSntp = bv;
            if (ConfigJsonHelper.TryGetString(obj, "SntpHost", out sv) || ConfigJsonHelper.TryGetString(obj, "sntp_host", out sv)) c.SntpHost = sv;
            if (ConfigJsonHelper.TryGetInt(obj, "SntpPort", out iv) || ConfigJsonHelper.TryGetInt(obj, "sntp_port", out iv)) c.SntpPort = iv;
            if (ConfigJsonHelper.TryGetInt(obj, "SntpTimeoutMs", out iv) || ConfigJsonHelper.TryGetInt(obj, "sntp_timeout_ms", out iv)) c.SntpTimeoutMs = iv;
            c.NormalizeAndClamp();
            return c;
        }
    }

    public sealed class UiConfig
    {
        public string Language { get; set; }
        public bool ColorblindMode { get; set; }
        public double UiScale { get; set; }

        public UiConfig()
        {
            string sys = string.Empty;
            try { sys = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName; } catch { }
            Language = string.Equals(sys, "fr", StringComparison.OrdinalIgnoreCase) ? "fr" : "en";
            ColorblindMode = false;
            UiScale = 0.0;
        }

        public void NormalizeAndClamp()
        {
            if (string.Equals(Language, "fr", StringComparison.OrdinalIgnoreCase)) Language = "fr";
            else if (string.Equals(Language, "en", StringComparison.OrdinalIgnoreCase)) Language = "en";
            else
            {
                string sys = string.Empty;
                try { sys = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName; } catch { }
                Language = string.Equals(sys, "fr", StringComparison.OrdinalIgnoreCase) ? "fr" : "en";
            }
            if (double.IsNaN(UiScale) || double.IsInfinity(UiScale) || UiScale <= 0.01) UiScale = 0.0;
            else if (UiScale < 0.90) UiScale = 0.90;
            else if (UiScale > 1.30) UiScale = 1.30;
        }

        public UiConfig Clone()
        {
            UiConfig c = new UiConfig();
            c.Language = Language;
            c.ColorblindMode = ColorblindMode;
            c.UiScale = UiScale;
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(3, StringComparer.Ordinal);
            d["Language"] = Language ?? "en";
            d["ColorblindMode"] = ColorblindMode;
            d["UiScale"] = UiScale;
            return d;
        }

        public static UiConfig FromJsonObject(IDictionary<string, object> obj)
        {
            UiConfig c = new UiConfig();
            if (obj == null) return c;
            string sv;
            bool bv;
            double dv;
            if (ConfigJsonHelper.TryGetString(obj, "Language", out sv) || ConfigJsonHelper.TryGetString(obj, "language", out sv)) c.Language = sv;
            if (ConfigJsonHelper.TryGetBool(obj, "ColorblindMode", out bv) || ConfigJsonHelper.TryGetBool(obj, "colorblind_mode", out bv)) c.ColorblindMode = bv;
            if (ConfigJsonHelper.TryGetDouble(obj, "UiScale", out dv) || ConfigJsonHelper.TryGetDouble(obj, "ui_scale", out dv)) c.UiScale = dv;
            c.NormalizeAndClamp();
            return c;
        }
    }

    public sealed class ClientConfig
    {
        public CaptureConfig Capture { get; set; }
        public CaptureRegionConfig CaptureRegion { get; set; }
        public GrpcConfig Grpc { get; set; }
        public OcrConfig Ocr { get; set; }
        public OverlayConfig Overlay { get; set; }
        public OutputConfig Output { get; set; }
        public ClockSyncConfig ClockSync { get; set; }
        public HotkeyConfig Hotkeys { get; set; }
        public AccountConfig Account { get; set; }
        public UiConfig Ui { get; set; }

        public ClientConfig()
        {
            Capture = new CaptureConfig();
            CaptureRegion = new CaptureRegionConfig();
            Grpc = new GrpcConfig();
            Ocr = new OcrConfig();
            Overlay = new OverlayConfig();
            Output = new OutputConfig();
            ClockSync = new ClockSyncConfig();
            Hotkeys = new HotkeyConfig();
            Account = new AccountConfig();
            Ui = new UiConfig();
        }

        public void NormalizeAndClamp()
        {
            if (Capture == null) Capture = new CaptureConfig();
            if (CaptureRegion == null) CaptureRegion = new CaptureRegionConfig();
            if (Grpc == null) Grpc = new GrpcConfig();
            if (Ocr == null) Ocr = new OcrConfig();
            if (Overlay == null) Overlay = new OverlayConfig();
            if (Output == null) Output = new OutputConfig();
            if (ClockSync == null) ClockSync = new ClockSyncConfig();
            if (Hotkeys == null) Hotkeys = new HotkeyConfig();
            if (Account == null) Account = new AccountConfig();
            if (Ui == null) Ui = new UiConfig();

            Capture.NormalizeAndClamp();
            CaptureRegion.NormalizeAndClamp();
            Grpc.NormalizeAndClamp();
            Ocr.NormalizeAndClamp();
            Overlay.NormalizeAndClamp();
            Output.NormalizeAndClamp();
            ClockSync.NormalizeAndClamp();
            Hotkeys.NormalizeAndClamp();
            Account.NormalizeAndClamp();
            Ui.NormalizeAndClamp();

            if (string.IsNullOrEmpty(Account.RefreshToken) && !string.IsNullOrEmpty(Grpc.RefreshToken))
            {
                Account.RefreshToken = Grpc.RefreshToken;
            }
        }

        public ClientConfig Clone()
        {
            NormalizeAndClamp();
            ClientConfig c = new ClientConfig();
            c.Capture = Capture.Clone();
            c.CaptureRegion = CaptureRegion.Clone();
            c.Grpc = Grpc.Clone();
            c.Ocr = Ocr.Clone();
            c.Overlay = Overlay.Clone();
            c.Output = Output.Clone();
            c.ClockSync = ClockSync.Clone();
            c.Hotkeys = Hotkeys.Clone();
            c.Account = Account.Clone();
            c.Ui = Ui.Clone();
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            NormalizeAndClamp();
            Dictionary<string, object> d = new Dictionary<string, object>(10, StringComparer.Ordinal);
            d["Capture"] = Capture.ToJsonObject();
            d["CaptureRegion"] = CaptureRegion.ToJsonObject();
            d["Grpc"] = Grpc.ToJsonObject();
            d["Ocr"] = Ocr.ToJsonObject();
            d["Overlay"] = Overlay.ToJsonObject();
            d["Output"] = Output.ToJsonObject();
            d["ClockSync"] = ClockSync.ToJsonObject();
            d["Hotkeys"] = Hotkeys.ToJsonObject();
            d["Account"] = Account.ToJsonObject();
            d["Ui"] = Ui.ToJsonObject();
            return d;
        }

        public static ClientConfig FromJsonObject(IDictionary<string, object> obj)
        {
            ClientConfig c = new ClientConfig();
            if (obj == null)
            {
                c.NormalizeAndClamp();
                return c;
            }
            IDictionary<string, object> sub;
            if (ConfigJsonHelper.TryGetObject(obj, "Capture", out sub) || ConfigJsonHelper.TryGetObject(obj, "capture", out sub)) c.Capture = CaptureConfig.FromJsonObject(sub);
            if (ConfigJsonHelper.TryGetObject(obj, "CaptureRegion", out sub) || ConfigJsonHelper.TryGetObject(obj, "capture_region", out sub)) c.CaptureRegion = CaptureRegionConfig.FromJsonObject(sub);
            if (ConfigJsonHelper.TryGetObject(obj, "Grpc", out sub)) c.Grpc = GrpcConfig.FromJsonObject(sub);
            if (ConfigJsonHelper.TryGetObject(obj, "Ocr", out sub)) c.Ocr = OcrConfig.FromJsonObject(sub);
            if (ConfigJsonHelper.TryGetObject(obj, "Overlay", out sub)) c.Overlay = OverlayConfig.FromJsonObject(sub);
            if (ConfigJsonHelper.TryGetObject(obj, "Output", out sub)) c.Output = OutputConfig.FromJsonObject(sub);
            if (ConfigJsonHelper.TryGetObject(obj, "ClockSync", out sub) || ConfigJsonHelper.TryGetObject(obj, "clock_sync", out sub)) c.ClockSync = ClockSyncConfig.FromJsonObject(sub);
            if (ConfigJsonHelper.TryGetObject(obj, "Hotkeys", out sub) || ConfigJsonHelper.TryGetObject(obj, "hotkeys", out sub)) c.Hotkeys = HotkeyConfig.FromJsonObject(sub);
            if (ConfigJsonHelper.TryGetObject(obj, "Account", out sub) || ConfigJsonHelper.TryGetObject(obj, "account", out sub)) c.Account = AccountConfig.FromJsonObject(sub);
            if (ConfigJsonHelper.TryGetObject(obj, "Ui", out sub) || ConfigJsonHelper.TryGetObject(obj, "ui", out sub)) c.Ui = UiConfig.FromJsonObject(sub);
            c.NormalizeAndClamp();
            return c;
        }
    }
}

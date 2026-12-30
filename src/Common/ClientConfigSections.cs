using System;
using System.Collections.Generic;

namespace Apsil.Agent.Common
{
    public sealed class CaptureConfig
    {
        public string Backend { get; set; }

        public CaptureConfig()
        {
            Backend = "Auto";
        }

        public static string NormalizeBackend(string raw)
        {
            if (string.Equals(raw, "Gdi", StringComparison.OrdinalIgnoreCase)) return "Gdi";
            if (string.Equals(raw, "Wgc", StringComparison.OrdinalIgnoreCase)) return "Wgc";
            return "Auto";
        }

        public void NormalizeAndClamp()
        {
            Backend = NormalizeBackend(Backend);
        }

        public CaptureConfig Clone()
        {
            CaptureConfig c = new CaptureConfig();
            c.Backend = Backend;
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(1, StringComparer.Ordinal);
            d["Backend"] = Backend ?? "Auto";
            return d;
        }

        public static CaptureConfig FromJsonObject(IDictionary<string, object> obj)
        {
            CaptureConfig c = new CaptureConfig();
            if (obj == null) return c;
            string sv;
            if (ConfigJsonHelper.TryGetString(obj, "Backend", out sv) ||
                ConfigJsonHelper.TryGetString(obj, "backend", out sv))
            {
                c.Backend = sv;
            }
            c.NormalizeAndClamp();
            return c;
        }
    }

    public sealed class CaptureRegionConfig
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }

        public CaptureRegionConfig()
        {
            X = 1190;
            Y = 0;
            Width = 730;
            Height = 389;
        }

        public void NormalizeAndClamp()
        {
            if (Width < 64) Width = 64;
            if (Height < 64) Height = 64;
        }

        public CaptureRegionConfig Clone()
        {
            CaptureRegionConfig c = new CaptureRegionConfig();
            c.X = X;
            c.Y = Y;
            c.Width = Width;
            c.Height = Height;
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(4, StringComparer.Ordinal);
            d["X"] = X;
            d["Y"] = Y;
            d["Width"] = Width;
            d["Height"] = Height;
            return d;
        }

        public static CaptureRegionConfig FromJsonObject(IDictionary<string, object> obj)
        {
            CaptureRegionConfig c = new CaptureRegionConfig();
            if (obj == null) return c;
            int iv;
            if (ConfigJsonHelper.TryGetInt(obj, "X", out iv)) c.X = iv;
            if (ConfigJsonHelper.TryGetInt(obj, "Y", out iv)) c.Y = iv;
            if (ConfigJsonHelper.TryGetInt(obj, "Width", out iv)) c.Width = iv;
            if (ConfigJsonHelper.TryGetInt(obj, "Height", out iv)) c.Height = iv;
            c.NormalizeAndClamp();
            return c;
        }
    }

    public sealed class GrpcConfig
    {
        private string _passphrase = string.Empty;
        private string _refreshToken = string.Empty;
        private string _rawProtectedPassphrase = string.Empty;
        private string _rawProtectedRefreshToken = string.Empty;

        public string Host { get; set; }
        public int Port { get; set; }

        public string Passphrase
        {
            get { return _passphrase; }
            set
            {
                _passphrase = value ?? string.Empty;
                if (!string.IsNullOrEmpty(_passphrase)) _rawProtectedPassphrase = string.Empty;
            }
        }

        public string RefreshToken
        {
            get { return _refreshToken; }
            set
            {
                _refreshToken = value ?? string.Empty;
                if (!string.IsNullOrEmpty(_refreshToken)) _rawProtectedRefreshToken = string.Empty;
            }
        }

        public bool HasUndecryptableSecrets
        {
            get { return !string.IsNullOrEmpty(_rawProtectedPassphrase) || !string.IsNullOrEmpty(_rawProtectedRefreshToken); }
        }

        public bool ReadOnly { get; set; }
        public int ActionsIntervalMs { get; set; }

        public GrpcConfig()
        {
            Host = "127.0.0.1";
            Port = 2942;
            _passphrase = string.Empty;
            _refreshToken = string.Empty;
            _rawProtectedPassphrase = string.Empty;
            _rawProtectedRefreshToken = string.Empty;
            ReadOnly = true;
            ActionsIntervalMs = 5000;
        }

        public void NormalizeAndClamp()
        {
            string validatedHost;
            string hostErr;
            if (!GrpcHostValidator.TryValidateHost(Host, out validatedHost, out hostErr)) Host = "127.0.0.1";
            else Host = validatedHost;
            if (Port < 1) Port = 1;
            if (Port > 65535) Port = 65535;
            if (_passphrase == null) _passphrase = string.Empty;
            if (_refreshToken == null) _refreshToken = string.Empty;
            ReadOnly = true;
            if (ActionsIntervalMs < 500) ActionsIntervalMs = 500;
        }

        public GrpcConfig Clone()
        {
            GrpcConfig c = new GrpcConfig();
            c.Host = Host;
            c.Port = Port;
            c._passphrase = _passphrase;
            c._refreshToken = _refreshToken;
            c._rawProtectedPassphrase = _rawProtectedPassphrase;
            c._rawProtectedRefreshToken = _rawProtectedRefreshToken;
            c.ReadOnly = true;
            c.ActionsIntervalMs = ActionsIntervalMs;
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(6, StringComparer.Ordinal);
            d["Host"] = Host ?? "127.0.0.1";
            d["Port"] = Port;
            if (!string.IsNullOrEmpty(_passphrase))
            {
                d["Passphrase"] = DpapiSecretStore.Protect(_passphrase);
            }
            else if (!string.IsNullOrEmpty(_rawProtectedPassphrase))
            {
                d["Passphrase"] = _rawProtectedPassphrase;
            }
            else
            {
                d["Passphrase"] = string.Empty;
            }
            if (!string.IsNullOrEmpty(_refreshToken))
            {
                d["RefreshToken"] = DpapiSecretStore.Protect(_refreshToken);
            }
            else if (!string.IsNullOrEmpty(_rawProtectedRefreshToken))
            {
                d["RefreshToken"] = _rawProtectedRefreshToken;
            }
            d["ReadOnly"] = true;
            d["ActionsIntervalMs"] = ActionsIntervalMs;
            return d;
        }

        public static GrpcConfig FromJsonObject(IDictionary<string, object> obj)
        {
            GrpcConfig c = new GrpcConfig();
            if (obj == null) return c;
            string sv;
            int iv;
            if (ConfigJsonHelper.TryGetString(obj, "Host", out sv)) c.Host = sv;
            if (ConfigJsonHelper.TryGetInt(obj, "Port", out iv)) c.Port = iv;
            if (ConfigJsonHelper.TryGetString(obj, "Passphrase", out sv))
            {
                string plain;
                if (DpapiSecretStore.TryUnprotect(sv, out plain))
                {
                    c.Passphrase = plain;
                }
                else
                {
                    c._passphrase = string.Empty;
                    c._rawProtectedPassphrase = sv;
                }
            }
            if (ConfigJsonHelper.TryGetString(obj, "RefreshToken", out sv))
            {
                string plain;
                if (DpapiSecretStore.TryUnprotect(sv, out plain))
                {
                    c.RefreshToken = plain;
                }
                else
                {
                    c._refreshToken = string.Empty;
                    c._rawProtectedRefreshToken = sv;
                }
            }
            if (ConfigJsonHelper.TryGetInt(obj, "ActionsIntervalMs", out iv) ||
                ConfigJsonHelper.TryGetInt(obj, "actions_interval_ms", out iv))
            {
                c.ActionsIntervalMs = iv;
            }
            c.NormalizeAndClamp();
            return c;
        }
    }

    public sealed class OcrConfig
    {
        public int TargetHz { get; set; }
        public string LanguageTag { get; set; }
        public int WorkerCount { get; set; }
        public double MaxSpeedMismatchRatio { get; set; }
        public bool EnableRowBandPacking { get; set; }
        public string EngineMode { get; set; }
        public bool AutoManageRegion { get; set; }
        public bool SaveOcrDebugCrops { get; set; }
        public string DebugProbeTag { get; set; }
        public int DebugProbeMaxCrops { get; set; }

        public OcrConfig()
        {
            TargetHz = 30;
            LanguageTag = "en-US";
            WorkerCount = 1;
            MaxSpeedMismatchRatio = 1.5;
            EnableRowBandPacking = true;
            EngineMode = "Auto";
            AutoManageRegion = true;
            SaveOcrDebugCrops = false;
            DebugProbeTag = string.Empty;
            DebugProbeMaxCrops = 300;
        }

        public void NormalizeAndClamp()
        {
            if (TargetHz < 1) TargetHz = 1;
            if (TargetHz > 60) TargetHz = 60;
            if (string.IsNullOrWhiteSpace(LanguageTag)) LanguageTag = "en-US";
            else LanguageTag = LanguageTag.Trim();
            if (WorkerCount < 1) WorkerCount = 1;
            if (WorkerCount > 4) WorkerCount = 4;
            if (double.IsNaN(MaxSpeedMismatchRatio) || double.IsInfinity(MaxSpeedMismatchRatio)) MaxSpeedMismatchRatio = 1.5;
            else if (MaxSpeedMismatchRatio < 1.05) MaxSpeedMismatchRatio = 1.05;
            if (string.Equals(EngineMode, "WinRtOnly", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(EngineMode, "WinRt", StringComparison.OrdinalIgnoreCase))
            {
                EngineMode = "WinRtOnly";
            }
            else if (string.Equals(EngineMode, "MiniCnn", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(EngineMode, "Cnn", StringComparison.OrdinalIgnoreCase))
            {
                EngineMode = "MiniCnn";
            }
            else
            {
                EngineMode = "Auto";
            }
            DebugProbeTag = SanitizeProbeTag(DebugProbeTag);
            if (DebugProbeMaxCrops < 20) DebugProbeMaxCrops = 20;
            else if (DebugProbeMaxCrops > 1000) DebugProbeMaxCrops = 1000;
        }

        public static string SanitizeProbeTag(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string trimmed = raw.Trim();
            char[] buf = new char[Math.Min(32, trimmed.Length)];
            int len = 0;
            for (int i = 0; i < trimmed.Length && len < 32; i++)
            {
                char c = trimmed[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                    buf[len++] = c;
                else if (c == ' ' || c == '.')
                    buf[len++] = '_';
            }
            return new string(buf, 0, len).Trim('_');
        }

        public OcrConfig Clone()
        {
            OcrConfig c = new OcrConfig();
            c.TargetHz = TargetHz;
            c.LanguageTag = LanguageTag;
            c.WorkerCount = WorkerCount;
            c.MaxSpeedMismatchRatio = MaxSpeedMismatchRatio;
            c.EnableRowBandPacking = EnableRowBandPacking;
            c.EngineMode = EngineMode;
            c.AutoManageRegion = AutoManageRegion;
            c.SaveOcrDebugCrops = SaveOcrDebugCrops;
            c.DebugProbeTag = DebugProbeTag;
            c.DebugProbeMaxCrops = DebugProbeMaxCrops;
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(10, StringComparer.Ordinal);
            d["TargetHz"] = TargetHz;
            d["LanguageTag"] = LanguageTag ?? "en-US";
            d["WorkerCount"] = WorkerCount;
            d["MaxSpeedMismatchRatio"] = MaxSpeedMismatchRatio;
            d["EnableRowBandPacking"] = EnableRowBandPacking;
            d["EngineMode"] = EngineMode ?? "Auto";
            d["AutoManageRegion"] = AutoManageRegion;
            d["SaveOcrDebugCrops"] = SaveOcrDebugCrops;
            d["DebugProbeTag"] = DebugProbeTag ?? string.Empty;
            d["DebugProbeMaxCrops"] = DebugProbeMaxCrops;
            return d;
        }

        public static OcrConfig FromJsonObject(IDictionary<string, object> obj)
        {
            OcrConfig c = new OcrConfig();
            if (obj == null) return c;
            int iv;
            string sv;
            double dv;
            bool bv;
            if (ConfigJsonHelper.TryGetInt(obj, "TargetHz", out iv) || ConfigJsonHelper.TryGetInt(obj, "target_hz", out iv)) c.TargetHz = iv;
            if (ConfigJsonHelper.TryGetString(obj, "LanguageTag", out sv) || ConfigJsonHelper.TryGetString(obj, "language_tag", out sv)) c.LanguageTag = sv;
            if (ConfigJsonHelper.TryGetInt(obj, "WorkerCount", out iv) || ConfigJsonHelper.TryGetInt(obj, "worker_count", out iv)) c.WorkerCount = iv;
            if (ConfigJsonHelper.TryGetDouble(obj, "MaxSpeedMismatchRatio", out dv) || ConfigJsonHelper.TryGetDouble(obj, "max_speed_mismatch_ratio", out dv)) c.MaxSpeedMismatchRatio = dv;
            if (ConfigJsonHelper.TryGetBool(obj, "EnableRowBandPacking", out bv) || ConfigJsonHelper.TryGetBool(obj, "enable_row_band_packing", out bv)) c.EnableRowBandPacking = bv;
            if (ConfigJsonHelper.TryGetString(obj, "EngineMode", out sv) || ConfigJsonHelper.TryGetString(obj, "engine_mode", out sv)) c.EngineMode = sv;
            if (ConfigJsonHelper.TryGetBool(obj, "AutoManageRegion", out bv) || ConfigJsonHelper.TryGetBool(obj, "auto_manage_region", out bv)) c.AutoManageRegion = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "SaveOcrDebugCrops", out bv) || ConfigJsonHelper.TryGetBool(obj, "save_ocr_debug_crops", out bv)) c.SaveOcrDebugCrops = bv;
            if (ConfigJsonHelper.TryGetString(obj, "DebugProbeTag", out sv) || ConfigJsonHelper.TryGetString(obj, "debug_probe_tag", out sv)) c.DebugProbeTag = sv;
            if (ConfigJsonHelper.TryGetInt(obj, "DebugProbeMaxCrops", out iv) || ConfigJsonHelper.TryGetInt(obj, "debug_probe_max_crops", out iv)) c.DebugProbeMaxCrops = iv;
            c.NormalizeAndClamp();
            return c;
        }
    }

    public sealed class OverlayConfig
    {
        public bool Enabled { get; set; }
        public bool ClickThrough { get; set; }
        public bool ShowCaptureGuide { get; set; }
        public int HudX { get; set; }
        public int HudY { get; set; }
        public string HudMonitor { get; set; }
        public bool MinimizeToTray { get; set; }
        public bool MinimizeOnRecord { get; set; }
        public bool ShowOcrQualityAlert { get; set; }
        public bool DetailedHud { get; set; }
        public bool DockStatusPillTopRight { get; set; }
        public double GlobalScale { get; set; }
        public DisplayInfoCloakConfig Cloak { get; set; }

        public OverlayConfig()
        {
            Enabled = true;
            ClickThrough = true;
            ShowCaptureGuide = false;
            HudX = 24;
            HudY = 24;
            HudMonitor = string.Empty;
            MinimizeToTray = true;
            MinimizeOnRecord = false;
            ShowOcrQualityAlert = true;
            DetailedHud = false;
            DockStatusPillTopRight = true;
            GlobalScale = 1.0;
            Cloak = new DisplayInfoCloakConfig();
        }

        public void NormalizeAndClamp()
        {
            HudMonitor = string.IsNullOrWhiteSpace(HudMonitor) ? string.Empty : HudMonitor.Trim();
            if (double.IsNaN(GlobalScale) || double.IsInfinity(GlobalScale) || GlobalScale <= 0.01) GlobalScale = 1.0;
            else if (GlobalScale < 0.75) GlobalScale = 0.75;
            else if (GlobalScale > 1.60) GlobalScale = 1.60;
            if (Cloak == null) Cloak = new DisplayInfoCloakConfig();
            Cloak.NormalizeAndClamp();
        }

        public OverlayConfig Clone()
        {
            OverlayConfig c = new OverlayConfig();
            c.Enabled = Enabled;
            c.ClickThrough = ClickThrough;
            c.ShowCaptureGuide = ShowCaptureGuide;
            c.HudX = HudX;
            c.HudY = HudY;
            c.HudMonitor = HudMonitor ?? string.Empty;
            c.MinimizeToTray = MinimizeToTray;
            c.MinimizeOnRecord = MinimizeOnRecord;
            c.ShowOcrQualityAlert = ShowOcrQualityAlert;
            c.DetailedHud = DetailedHud;
            c.DockStatusPillTopRight = DockStatusPillTopRight;
            c.GlobalScale = GlobalScale;
            c.Cloak = Cloak != null ? Cloak.Clone() : new DisplayInfoCloakConfig();
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(13, StringComparer.Ordinal);
            d["Enabled"] = Enabled;
            d["ClickThrough"] = ClickThrough;
            d["ShowCaptureGuide"] = ShowCaptureGuide;
            d["HudX"] = HudX;
            d["HudY"] = HudY;
            d["HudMonitor"] = HudMonitor ?? string.Empty;
            d["MinimizeToTray"] = MinimizeToTray;
            d["MinimizeOnRecord"] = MinimizeOnRecord;
            d["ShowOcrQualityAlert"] = ShowOcrQualityAlert;
            d["DetailedHud"] = DetailedHud;
            d["DockStatusPillTopRight"] = DockStatusPillTopRight;
            d["GlobalScale"] = GlobalScale;
            d["Cloak"] = (Cloak ?? new DisplayInfoCloakConfig()).ToJsonObject();
            return d;
        }

        public static OverlayConfig FromJsonObject(IDictionary<string, object> obj)
        {
            OverlayConfig c = new OverlayConfig();
            if (obj == null) return c;
            bool bv;
            int iv;
            double dv;
            string sv;
            IDictionary<string, object> sub;
            if (ConfigJsonHelper.TryGetBool(obj, "Enabled", out bv)) c.Enabled = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "ClickThrough", out bv) || ConfigJsonHelper.TryGetBool(obj, "click_through", out bv)) c.ClickThrough = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "ShowCaptureGuide", out bv) || ConfigJsonHelper.TryGetBool(obj, "show_capture_guide", out bv)) c.ShowCaptureGuide = bv;
            if (ConfigJsonHelper.TryGetInt(obj, "HudX", out iv) || ConfigJsonHelper.TryGetInt(obj, "hud_x", out iv)) c.HudX = iv;
            if (ConfigJsonHelper.TryGetInt(obj, "HudY", out iv) || ConfigJsonHelper.TryGetInt(obj, "hud_y", out iv)) c.HudY = iv;
            if (ConfigJsonHelper.TryGetString(obj, "HudMonitor", out sv) || ConfigJsonHelper.TryGetString(obj, "hud_monitor", out sv)) c.HudMonitor = sv;
            if (ConfigJsonHelper.TryGetBool(obj, "MinimizeToTray", out bv) || ConfigJsonHelper.TryGetBool(obj, "minimize_to_tray", out bv)) c.MinimizeToTray = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "MinimizeOnRecord", out bv) || ConfigJsonHelper.TryGetBool(obj, "minimize_on_record", out bv)) c.MinimizeOnRecord = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "ShowOcrQualityAlert", out bv) || ConfigJsonHelper.TryGetBool(obj, "show_ocr_quality_alert", out bv)) c.ShowOcrQualityAlert = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "DetailedHud", out bv) || ConfigJsonHelper.TryGetBool(obj, "detailed_hud", out bv)) c.DetailedHud = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "DockStatusPillTopRight", out bv) || ConfigJsonHelper.TryGetBool(obj, "dock_status_pill_top_right", out bv)) c.DockStatusPillTopRight = bv;
            if (ConfigJsonHelper.TryGetDouble(obj, "GlobalScale", out dv) || ConfigJsonHelper.TryGetDouble(obj, "global_scale", out dv)) c.GlobalScale = dv;
            if (ConfigJsonHelper.TryGetObject(obj, "Cloak", out sub) || ConfigJsonHelper.TryGetObject(obj, "cloak", out sub)) c.Cloak = DisplayInfoCloakConfig.FromJsonObject(sub);
            c.NormalizeAndClamp();
            return c;
        }
    }

    public sealed class HotkeyConfig
    {
        public string StartStop { get; set; }
        public string SaveInstantReplay { get; set; }
        public string Bookmark { get; set; }
        public string FormationLap { get; set; }
        public string ToggleSoloHud { get; set; }
        public string ToggleExtOverlay { get; set; }
        public string QuickExtPing { get; set; }

        public HotkeyConfig()
        {
            StartStop = "Ctrl+Alt+F9";
            SaveInstantReplay = "Ctrl+Alt+F10";
            Bookmark = "Ctrl+Alt+F11";
            FormationLap = "Ctrl+Alt+F12";
            ToggleSoloHud = "None";
            ToggleExtOverlay = "None";
            QuickExtPing = "None";
        }

        public void NormalizeAndClamp()
        {
            StartStop = HotkeySpec.NormalizeText(StartStop);
            SaveInstantReplay = HotkeySpec.NormalizeText(SaveInstantReplay);
            Bookmark = HotkeySpec.NormalizeText(Bookmark);
            FormationLap = HotkeySpec.NormalizeText(FormationLap);
            ToggleSoloHud = HotkeySpec.NormalizeText(ToggleSoloHud);
            ToggleExtOverlay = HotkeySpec.NormalizeText(ToggleExtOverlay);
            QuickExtPing = HotkeySpec.NormalizeText(QuickExtPing);
        }

        public HotkeyConfig Clone()
        {
            HotkeyConfig c = new HotkeyConfig();
            c.StartStop = StartStop;
            c.SaveInstantReplay = SaveInstantReplay;
            c.Bookmark = Bookmark;
            c.FormationLap = FormationLap;
            c.ToggleSoloHud = ToggleSoloHud;
            c.ToggleExtOverlay = ToggleExtOverlay;
            c.QuickExtPing = QuickExtPing;
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(7, StringComparer.Ordinal);
            d["StartStop"] = StartStop ?? "None";
            d["SaveInstantReplay"] = SaveInstantReplay ?? "None";
            d["Bookmark"] = Bookmark ?? "None";
            d["FormationLap"] = FormationLap ?? "None";
            d["ToggleSoloHud"] = ToggleSoloHud ?? "None";
            d["ToggleExtOverlay"] = ToggleExtOverlay ?? "None";
            d["QuickExtPing"] = QuickExtPing ?? "None";
            return d;
        }

        public static HotkeyConfig FromJsonObject(IDictionary<string, object> obj)
        {
            HotkeyConfig c = new HotkeyConfig();
            if (obj == null) return c;
            string sv;
            if (ConfigJsonHelper.TryGetString(obj, "StartStop", out sv) || ConfigJsonHelper.TryGetString(obj, "start_stop", out sv)) c.StartStop = sv;
            if (ConfigJsonHelper.TryGetString(obj, "SaveInstantReplay", out sv) || ConfigJsonHelper.TryGetString(obj, "save_instant_replay", out sv)) c.SaveInstantReplay = sv;
            if (ConfigJsonHelper.TryGetString(obj, "Bookmark", out sv) || ConfigJsonHelper.TryGetString(obj, "bookmark", out sv)) c.Bookmark = sv;
            if (ConfigJsonHelper.TryGetString(obj, "FormationLap", out sv) || ConfigJsonHelper.TryGetString(obj, "formation_lap", out sv)) c.FormationLap = sv;
            if (ConfigJsonHelper.TryGetString(obj, "ToggleSoloHud", out sv) || ConfigJsonHelper.TryGetString(obj, "toggle_solo_hud", out sv)) c.ToggleSoloHud = sv;
            if (ConfigJsonHelper.TryGetString(obj, "ToggleExtOverlay", out sv) || ConfigJsonHelper.TryGetString(obj, "toggle_ext_overlay", out sv)) c.ToggleExtOverlay = sv;
            if (ConfigJsonHelper.TryGetString(obj, "QuickExtPing", out sv) || ConfigJsonHelper.TryGetString(obj, "quick_ext_ping", out sv)) c.QuickExtPing = sv;
            c.NormalizeAndClamp();
            return c;
        }
    }
}

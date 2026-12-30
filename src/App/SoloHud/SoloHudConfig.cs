using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    public enum SoloHudLensMode
    {
        Auto = 0,
        Dogfight = 1,
        Racing = 2,
        NavQuantum = 3,
        FpsEva = 4
    }

    public enum SoloHudFormat
    {
        WingCompact = 0,
        SquareLegacy = 1
    }

    public enum SoloHudPresetMode
    {
        Auto = 0,
        Dogfight = 1,
        Racing = 2,
        NavApproach = 3,
        FpsEva = 4,
        Minimal = 5
    }

    public enum SoloHudArmorProfile
    {
        FlightSuit = 0,
        LightMedium = 1,
        Heavy = 2
    }

    public enum SoloHudPositionPreset
    {
        Custom = 0,
        BottomLeftMfd = 1,
        BottomRightMfd = 2,
        TopCenter = 3,
        BottomCenter = 4
    }

    /// <summary>
    /// Persistent local configuration for the Opt-in contextual Solo HUD.
    /// Opt-in and disabled by default (Enabled = false).
    /// Supports 4K normalized anchors (0.0..1.0) and homothetic block scaling (0.75x..1.50x).
    /// Stored in config/solo_hud.local.json via ConfigStore.ResolveConfigPath().
    /// </summary>
    public sealed class SoloHudConfig
    {
        public const double MinOpacity = 0.2;
        public const double MaxOpacity = 1.0;
        public const double DefaultOpacity = 0.85;
        public const double MinTextOpacity = 0.40;
        public const double MaxTextOpacity = 1.0;
        public const double DefaultTextOpacity = 0.96;
        public const double MinBlockScale = 0.75;
        public const double MaxBlockScale = 1.50;
        public const double DefaultBlockScale = 1.0;
        public const int MaxOffsetPx = 900;

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public bool Enabled { get; set; }
        public double Opacity { get; set; }
        public double TextOpacity { get; set; }
        public SoloHudLensMode LensMode { get; set; }
        public SoloHudFormat Format { get; set; }
        public SoloHudPresetMode PresetMode { get; set; }
        public bool PreviewMode { get; set; }
        public int OffsetX { get; set; }
        public int OffsetY { get; set; }
        public double BlockScale { get; set; }
        public double? AnchorNormX { get; set; }
        public double? AnchorNormY { get; set; }
        public string AnchorMonitor { get; set; }
        public SoloHudArmorProfile ArmorProfile { get; set; }
        public bool ShowGTolGauge { get; set; }
        public bool ShowFpsGroundSpeed { get; set; }
        public bool ShowRacingDelta { get; set; }
        public bool ShowRacingBank { get; set; }

        public SoloHudConfig()
        {
            Enabled = false;
            Opacity = DefaultOpacity;
            TextOpacity = DefaultTextOpacity;
            LensMode = SoloHudLensMode.Auto;
            Format = SoloHudFormat.WingCompact;
            PresetMode = SoloHudPresetMode.Auto;
            PreviewMode = false;
            OffsetX = 0;
            OffsetY = 0;
            BlockScale = DefaultBlockScale;
            AnchorNormX = null;
            AnchorNormY = null;
            AnchorMonitor = string.Empty;
            ArmorProfile = SoloHudArmorProfile.FlightSuit;
            ShowGTolGauge = true;
            ShowFpsGroundSpeed = true;
            ShowRacingDelta = true;
            ShowRacingBank = true;
        }

        public static double GetArmorGTolMultiplier(SoloHudArmorProfile profile)
        {
            if (profile == SoloHudArmorProfile.Heavy) return 0.70;
            if (profile == SoloHudArmorProfile.LightMedium) return 0.85;
            return 1.0;
        }

        public void ApplyPositionPreset(SoloHudPositionPreset preset)
        {
            OffsetX = 0;
            OffsetY = 0;
            switch (preset)
            {
                case SoloHudPositionPreset.BottomLeftMfd:
                    AnchorNormX = 0.02; AnchorNormY = 0.96; break;
                case SoloHudPositionPreset.BottomRightMfd:
                    AnchorNormX = 0.98; AnchorNormY = 0.96; break;
                case SoloHudPositionPreset.TopCenter:
                    AnchorNormX = 0.50; AnchorNormY = 0.04; break;
                case SoloHudPositionPreset.BottomCenter:
                    AnchorNormX = null; AnchorNormY = null; break;
            }
        }

        public SoloHudPositionPreset DetectPositionPreset()
        {
            if (!AnchorNormX.HasValue || !AnchorNormY.HasValue) return SoloHudPositionPreset.BottomCenter;
            double x = AnchorNormX.Value, y = AnchorNormY.Value;
            if (Math.Abs(x - 0.02) < 0.02 && Math.Abs(y - 0.96) < 0.03) return SoloHudPositionPreset.BottomLeftMfd;
            if (Math.Abs(x - 0.98) < 0.02 && Math.Abs(y - 0.96) < 0.03) return SoloHudPositionPreset.BottomRightMfd;
            if (Math.Abs(x - 0.50) < 0.04 && Math.Abs(y - 0.04) < 0.03) return SoloHudPositionPreset.TopCenter;
            return SoloHudPositionPreset.Custom;
        }

        public static string DefaultPath
        {
            get
            {
                try
                {
                    string cfgPath = ConfigStore.ResolveConfigPath();
                    string dir = Path.GetDirectoryName(cfgPath ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(dir)) return Path.GetFullPath(Path.Combine(dir, "solo_hud.local.json"));
                }
                catch { }
                return AppPaths.GetConfigFilePath("solo_hud.local.json");
            }
        }

        internal static string ResolveDefaultPath(string appBaseDir, string localAppDataRoot, string documentsRoot = null)
        {
            try
            {
                string dir = Path.GetDirectoryName(ConfigStore.ResolveConfigPathForTest(null, appBaseDir, localAppDataRoot, documentsRoot) ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(dir)) return Path.GetFullPath(Path.Combine(dir, "solo_hud.local.json"));
            }
            catch { }
            return AppPaths.GetConfigFilePath("solo_hud.local.json", appBaseDir, localAppDataRoot);
        }

        public void NormalizeAndClamp()
        {
            if (double.IsNaN(Opacity) || double.IsInfinity(Opacity)) Opacity = DefaultOpacity;
            Opacity = Math.Max(MinOpacity, Math.Min(MaxOpacity, Opacity));

            if (double.IsNaN(TextOpacity) || double.IsInfinity(TextOpacity)) TextOpacity = DefaultTextOpacity;
            TextOpacity = Math.Max(MinTextOpacity, Math.Min(MaxTextOpacity, TextOpacity));

            if (double.IsNaN(BlockScale) || double.IsInfinity(BlockScale)) BlockScale = DefaultBlockScale;
            BlockScale = Math.Max(MinBlockScale, Math.Min(MaxBlockScale, BlockScale));

            if (!Enum.IsDefined(typeof(SoloHudLensMode), LensMode)) LensMode = SoloHudLensMode.Auto;
            if (!Enum.IsDefined(typeof(SoloHudFormat), Format)) Format = SoloHudFormat.WingCompact;
            if (!Enum.IsDefined(typeof(SoloHudPresetMode), PresetMode)) PresetMode = SoloHudPresetMode.Auto;
            if (!Enum.IsDefined(typeof(SoloHudArmorProfile), ArmorProfile)) ArmorProfile = SoloHudArmorProfile.FlightSuit;

            OffsetX = Math.Max(-MaxOffsetPx, Math.Min(MaxOffsetPx, OffsetX));
            OffsetY = Math.Max(-MaxOffsetPx, Math.Min(MaxOffsetPx, OffsetY));

            if (AnchorNormX.HasValue)
            {
                if (double.IsNaN(AnchorNormX.Value) || double.IsInfinity(AnchorNormX.Value)) AnchorNormX = null;
                else AnchorNormX = Math.Max(0.0, Math.Min(1.0, AnchorNormX.Value));
            }
            if (AnchorNormY.HasValue)
            {
                if (double.IsNaN(AnchorNormY.Value) || double.IsInfinity(AnchorNormY.Value)) AnchorNormY = null;
                else AnchorNormY = Math.Max(0.0, Math.Min(1.0, AnchorNormY.Value));
            }
            AnchorMonitor = string.IsNullOrWhiteSpace(AnchorMonitor) ? string.Empty : AnchorMonitor.Trim();
        }

        public SoloHudConfig Clone()
        {
            SoloHudConfig copy = new SoloHudConfig
            {
                Enabled = Enabled,
                Opacity = Opacity,
                TextOpacity = TextOpacity,
                LensMode = LensMode,
                Format = Format,
                PresetMode = PresetMode,
                PreviewMode = PreviewMode,
                OffsetX = OffsetX,
                OffsetY = OffsetY,
                BlockScale = BlockScale,
                AnchorNormX = AnchorNormX,
                AnchorNormY = AnchorNormY,
                AnchorMonitor = AnchorMonitor ?? string.Empty,
                ArmorProfile = ArmorProfile,
                ShowGTolGauge = ShowGTolGauge,
                ShowFpsGroundSpeed = ShowFpsGroundSpeed,
                ShowRacingDelta = ShowRacingDelta,
                ShowRacingBank = ShowRacingBank
            };
            copy.NormalizeAndClamp();
            return copy;
        }

        public static SoloHudConfig LoadOrDefault(string path = null)
        {
            SoloHudConfig cfg = new SoloHudConfig();
            try
            {
                string effective = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
                if (!File.Exists(effective)) return cfg;
                string raw = File.ReadAllText(effective, Utf8NoBom);
                if (string.IsNullOrWhiteSpace(raw)) return cfg;
                Dictionary<string, object> obj = JsonUtil.ParseObject(raw);
                if (obj == null) return cfg;

                cfg.Enabled = ReadBool(obj, "enabled", cfg.Enabled);
                cfg.Opacity = ReadDouble(obj, "opacity", cfg.Opacity);
                cfg.TextOpacity = ReadDouble(obj, "text_opacity", cfg.TextOpacity);
                cfg.LensMode = ReadEnum(obj, "lens_mode", cfg.LensMode);
                cfg.Format = ReadEnum(obj, "format", cfg.Format);
                cfg.PresetMode = ReadEnum(obj, "preset_mode", cfg.PresetMode);
                cfg.PreviewMode = ReadBool(obj, "preview_mode", cfg.PreviewMode);
                cfg.OffsetX = ReadInt(obj, "offset_x", cfg.OffsetX);
                cfg.OffsetY = ReadInt(obj, "offset_y", cfg.OffsetY);
                cfg.BlockScale = ReadDouble(obj, "block_scale", cfg.BlockScale);
                if (obj.TryGetValue("anchor_norm_x", out object nx) && nx != null && JsonUtil.TryGetDouble(nx, out double dx)) cfg.AnchorNormX = dx;
                if (obj.TryGetValue("anchor_norm_y", out object ny) && ny != null && JsonUtil.TryGetDouble(ny, out double dy)) cfg.AnchorNormY = dy;
                if (obj.TryGetValue("anchor_monitor", out object am) && am is string ams) cfg.AnchorMonitor = ams;
                cfg.ArmorProfile = ReadEnum(obj, "armor_profile", cfg.ArmorProfile);
                cfg.ShowGTolGauge = ReadBool(obj, "show_gtol_gauge", cfg.ShowGTolGauge);
                cfg.ShowFpsGroundSpeed = ReadBool(obj, "show_fps_ground_speed", cfg.ShowFpsGroundSpeed);
                cfg.ShowRacingDelta = ReadBool(obj, "show_racing_delta", cfg.ShowRacingDelta);
                cfg.ShowRacingBank = ReadBool(obj, "show_racing_bank", cfg.ShowRacingBank);
            }
            catch { }
            cfg.NormalizeAndClamp();
            return cfg;
        }

        public static void Save(string path, SoloHudConfig config)
        {
            if (config == null) return;
            SoloHudConfig n = config.Clone();
            n.NormalizeAndClamp();

            string effective = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
            string dir = Path.GetDirectoryName(effective);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            Dictionary<string, object> obj = new Dictionary<string, object>(18, StringComparer.Ordinal)
            {
                ["enabled"] = n.Enabled,
                ["opacity"] = Math.Round(n.Opacity, 3),
                ["text_opacity"] = Math.Round(n.TextOpacity, 3),
                ["lens_mode"] = n.LensMode.ToString(),
                ["format"] = n.Format.ToString(),
                ["preset_mode"] = n.PresetMode.ToString(),
                ["preview_mode"] = n.PreviewMode,
                ["offset_x"] = n.OffsetX,
                ["offset_y"] = n.OffsetY,
                ["block_scale"] = Math.Round(n.BlockScale, 3),
                ["anchor_norm_x"] = n.AnchorNormX.HasValue ? (object)Math.Round(n.AnchorNormX.Value, 4) : null,
                ["anchor_norm_y"] = n.AnchorNormY.HasValue ? (object)Math.Round(n.AnchorNormY.Value, 4) : null,
                ["anchor_monitor"] = n.AnchorMonitor ?? string.Empty,
                ["armor_profile"] = n.ArmorProfile.ToString(),
                ["show_gtol_gauge"] = n.ShowGTolGauge,
                ["show_fps_ground_speed"] = n.ShowFpsGroundSpeed,
                ["show_racing_delta"] = n.ShowRacingDelta,
                ["show_racing_bank"] = n.ShowRacingBank
            };
            File.WriteAllText(effective, JsonUtil.SerializePretty(obj), Utf8NoBom);
        }

        private static bool ReadBool(Dictionary<string, object> obj, string key, bool def) =>
            obj.TryGetValue(key, out object raw) && JsonUtil.TryGetBool(raw, out bool b) ? b : def;

        private static int ReadInt(Dictionary<string, object> obj, string key, int def) =>
            obj.TryGetValue(key, out object raw) && JsonUtil.TryGetLong(raw, out long v) ? (int)v : def;

        private static double ReadDouble(Dictionary<string, object> obj, string key, double def) =>
            obj.TryGetValue(key, out object raw) && JsonUtil.TryGetDouble(raw, out double v) ? v : def;

        private static TEnum ReadEnum<TEnum>(Dictionary<string, object> obj, string key, TEnum def) where TEnum : struct
        {
            if (!obj.TryGetValue(key, out object raw) || raw == null) return def;
            string s = raw as string;
            if (!string.IsNullOrWhiteSpace(s) && Enum.TryParse(s.Trim(), true, out TEnum parsed) && Enum.IsDefined(typeof(TEnum), parsed)) return parsed;
            if (JsonUtil.TryGetLong(raw, out long num) && Enum.IsDefined(typeof(TEnum), (int)num)) return (TEnum)(object)(int)num;
            return def;
        }
    }
}

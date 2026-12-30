using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Audio
{
    /// <summary>
    /// Persistent local configuration for optional avionic PCM audio cues ("Bitching Betty", D8).
    /// Strictly disabled by default (Enabled = false). Stored in config/audio_alerts.local.json.
    /// </summary>
    public sealed class AudioAlertConfig
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public bool Enabled { get; set; }
        public int VolumePct { get; set; } = 55;
        public bool EnableAllSystemsGo { get; set; } = true;
        public bool EnableMissile { get; set; } = true;
        public bool EnableShieldLow { get; set; } = true;
        public bool EnableHullHit { get; set; } = true;
        public bool EnableTerrain { get; set; } = true;
        public bool EnableLowOxygen { get; set; } = true;
        public bool EnableBookmarkConfirm { get; set; } = true;
        public bool EnableGTol { get; set; } = true;
        public bool EnableFpsExhaust { get; set; } = true;
        public bool EnableBdl { get; set; } = true;

        public static string DefaultPath
        {
            get
            {
                try
                {
                    string dir = Path.GetDirectoryName(ConfigStore.ResolveConfigPath() ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(dir)) return Path.GetFullPath(Path.Combine(dir, "audio_alerts.local.json"));
                }
                catch { }
                return AppPaths.GetConfigFilePath("audio_alerts.local.json");
            }
        }

        internal static string ResolveDefaultPath(string appBaseDir, string localAppDataRoot, string documentsRoot = null)
        {
            try
            {
                string dir = Path.GetDirectoryName(ConfigStore.ResolveConfigPathForTest(null, appBaseDir, localAppDataRoot, documentsRoot) ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(dir)) return Path.GetFullPath(Path.Combine(dir, "audio_alerts.local.json"));
            }
            catch { }
            return AppPaths.GetConfigFilePath("audio_alerts.local.json", appBaseDir, localAppDataRoot);
        }

        public void NormalizeAndClamp()
        {
            if (VolumePct < 0) VolumePct = 0;
            if (VolumePct > 100) VolumePct = 100;
        }

        public AudioAlertConfig Clone()
        {
            return new AudioAlertConfig
            {
                Enabled = Enabled,
                VolumePct = VolumePct,
                EnableAllSystemsGo = EnableAllSystemsGo,
                EnableMissile = EnableMissile,
                EnableShieldLow = EnableShieldLow,
                EnableHullHit = EnableHullHit,
                EnableTerrain = EnableTerrain,
                EnableLowOxygen = EnableLowOxygen,
                EnableBookmarkConfirm = EnableBookmarkConfirm,
                EnableGTol = EnableGTol,
                EnableFpsExhaust = EnableFpsExhaust,
                EnableBdl = EnableBdl
            };
        }

        public static AudioAlertConfig LoadOrDefault(string path = null)
        {
            AudioAlertConfig cfg = new AudioAlertConfig();
            try
            {
                string p = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
                if (!File.Exists(p)) return cfg;
                Dictionary<string, object> o = JsonUtil.ParseObject(File.ReadAllText(p, Utf8NoBom));
                if (o == null) return cfg;
                cfg.Enabled = GetBool(o, "enabled", false);
                cfg.VolumePct = GetInt(o, "volume_pct", 55);
                cfg.EnableAllSystemsGo = GetBool(o, "enable_all_systems_go", true);
                cfg.EnableMissile = GetBool(o, "enable_missile", true);
                cfg.EnableShieldLow = GetBool(o, "enable_shield_low", true);
                cfg.EnableHullHit = GetBool(o, "enable_hull_hit", true);
                cfg.EnableTerrain = GetBool(o, "enable_terrain", true);
                cfg.EnableLowOxygen = GetBool(o, "enable_low_oxygen", true);
                cfg.EnableBookmarkConfirm = GetBool(o, "enable_bookmark_confirm", true);
                cfg.EnableGTol = GetBool(o, "enable_gtol", true);
                cfg.EnableFpsExhaust = GetBool(o, "enable_fps_exhaust", true);
                cfg.EnableBdl = GetBool(o, "enable_bdl", true);
                cfg.NormalizeAndClamp();
            }
            catch { }
            return cfg;
        }

        public static void Save(string path, AudioAlertConfig cfg)
        {
            if (cfg == null) return;
            cfg.NormalizeAndClamp();
            string p = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
            string dir = Path.GetDirectoryName(p);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            Dictionary<string, object> o = new Dictionary<string, object>(12, StringComparer.Ordinal)
            {
                ["enabled"] = cfg.Enabled,
                ["volume_pct"] = cfg.VolumePct,
                ["enable_all_systems_go"] = cfg.EnableAllSystemsGo,
                ["enable_missile"] = cfg.EnableMissile,
                ["enable_shield_low"] = cfg.EnableShieldLow,
                ["enable_hull_hit"] = cfg.EnableHullHit,
                ["enable_terrain"] = cfg.EnableTerrain,
                ["enable_low_oxygen"] = cfg.EnableLowOxygen,
                ["enable_bookmark_confirm"] = cfg.EnableBookmarkConfirm,
                ["enable_gtol"] = cfg.EnableGTol,
                ["enable_fps_exhaust"] = cfg.EnableFpsExhaust,
                ["enable_bdl"] = cfg.EnableBdl
            };
            File.WriteAllText(p, JsonUtil.Serialize(o), Utf8NoBom);
        }

        private static bool GetBool(Dictionary<string, object> o, string k, bool def) =>
            o.TryGetValue(k, out object r) && JsonUtil.TryGetBool(r, out bool b) ? b : def;

        private static int GetInt(Dictionary<string, object> o, string k, int def) =>
            o.TryGetValue(k, out object r) && JsonUtil.TryGetLong(r, out long v) ? (int)v : def;
    }

    /// <summary>
    /// Evaluates telemetry &amp; pre-flight events against priority-ordered cooldown gates
    /// and plays synthesized PCM WAV cues asynchronously via Win32 PlaySound (zero unsafe code).
    /// </summary>
    public sealed class AudioAlertController : IDisposable
    {
        private const uint SndAsync = 0x0001;
        private const uint SndNoDefault = 0x0002;
        private const uint SndMemory = 0x0004;

        private static readonly long[] CooldownMs =
        {
            3000,  // AllSystemsGo
            3000,  // MissileIncoming
            6000,  // ShieldCritical
            2500,  // HullHit
            4000,  // TerrainPullUp
            10000, // LowOxygen
            350,   // BookmarkConfirm
            3500,  // GTolWarning
            9000,  // FpsExhaust (ON_FOOT only)
            3500,  // NoHelmetO2
            12000  // BdlWarning (halved at BDL 3)
        };

        [DllImport("winmm.dll", SetLastError = false)]
        private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

        private readonly object _sync = new object();
        private readonly string _configPath;
        private readonly Action<AvionicAlertKind, byte[]> _playbackSink;
        private readonly long[] _lastPlayedMs = new long[11];
        private readonly bool[] _everPlayed = new bool[11];
        private AudioAlertConfig _config;
        private GCHandle _pinnedWav;
        private bool _hasPinned, _disposed;
        private double? _prevAglM;
        private long _prevAglTickMs;

        public AudioAlertConfig Config
        {
            get { lock (_sync) return _config.Clone(); }
        }

        public AudioAlertController(AudioAlertConfig config = null, string configPath = null, Action<AvionicAlertKind, byte[]> playbackSink = null)
        {
            _configPath = string.IsNullOrWhiteSpace(configPath) ? AudioAlertConfig.DefaultPath : configPath;
            _config = config != null ? config.Clone() : AudioAlertConfig.LoadOrDefault(_configPath);
            _config.NormalizeAndClamp();
            _playbackSink = playbackSink;
        }

        public void ApplyConfig(AudioAlertConfig config)
        {
            lock (_sync)
            {
                _config = config != null ? config.Clone() : new AudioAlertConfig();
                _config.NormalizeAndClamp();
            }
        }

        public bool TriggerPreFlightAllSystemsGo(long nowTickMs)
        {
            lock (_sync)
            {
                if (_disposed || !_config.Enabled || !_config.EnableAllSystemsGo) return false;
                return TryDispatchLocked(AvionicAlertKind.AllSystemsGo, nowTickMs);
            }
        }

        public bool TriggerBookmarkConfirm(long nowTickMs)
        {
            lock (_sync)
            {
                if (_disposed || !_config.Enabled || !_config.EnableBookmarkConfirm) return false;
                return TryDispatchLocked(AvionicAlertKind.BookmarkConfirm, nowTickMs);
            }
        }

        public AvionicAlertKind? EvaluateFrame(UnifiedTelemetryFrame frame, long nowTickMs)
        {
            return EvaluateFrame(frame, false, false, false, false, 0, nowTickMs);
        }

        public AvionicAlertKind? EvaluateFrame(UnifiedTelemetryFrame frame, bool terrainAlert, long nowTickMs)
        {
            return EvaluateFrame(frame, terrainAlert, false, false, false, 0, nowTickMs);
        }

        public AvionicAlertKind? EvaluateFrame(
            UnifiedTelemetryFrame frame,
            bool terrainAlert,
            bool gTolAlert,
            bool fpsExhaustAlert,
            bool noHelmetAlert,
            int bdlLevelPuOnly,
            long nowTickMs)
        {
            lock (_sync)
            {
                if (_disposed || !_config.Enabled || frame == null) return null;
                bool effectiveTerrain = terrainAlert || UpdateTerrainAlertLocked(frame, nowTickMs);

                // Strict priority order: NoHelmetO2 > Missile > Terrain > G-TOL > HullHit > ShieldCritical > BDL >= 2 (PU) > FpsExhaust (ON_FOOT) > LowOxygen
                if (_config.EnableLowOxygen && noHelmetAlert)
                {
                    if (TryDispatchLocked(AvionicAlertKind.NoHelmetO2, nowTickMs)) return AvionicAlertKind.NoHelmetO2;
                }
                if (_config.EnableMissile && IsMissileActive(frame))
                {
                    if (TryDispatchLocked(AvionicAlertKind.MissileIncoming, nowTickMs)) return AvionicAlertKind.MissileIncoming;
                }
                if (_config.EnableTerrain && effectiveTerrain)
                {
                    if (TryDispatchLocked(AvionicAlertKind.TerrainPullUp, nowTickMs)) return AvionicAlertKind.TerrainPullUp;
                }
                if (_config.EnableGTol && gTolAlert)
                {
                    if (TryDispatchLocked(AvionicAlertKind.GTolWarning, nowTickMs)) return AvionicAlertKind.GTolWarning;
                }
                if (_config.EnableHullHit && IsHullHitActive(frame))
                {
                    if (TryDispatchLocked(AvionicAlertKind.HullHit, nowTickMs)) return AvionicAlertKind.HullHit;
                }
                if (_config.EnableShieldLow && IsShieldCritical(frame))
                {
                    if (TryDispatchLocked(AvionicAlertKind.ShieldCritical, nowTickMs)) return AvionicAlertKind.ShieldCritical;
                }
                if (_config.EnableBdl && bdlLevelPuOnly >= 2)
                {
                    long cd = bdlLevelPuOnly >= 3 ? 6000 : CooldownMs[(int)AvionicAlertKind.BdlWarning];
                    if (TryDispatchWithCooldownLocked(AvionicAlertKind.BdlWarning, nowTickMs, cd)) return AvionicAlertKind.BdlWarning;
                }
                if (_config.EnableFpsExhaust && fpsExhaustAlert && IsOnFoot(frame))
                {
                    if (TryDispatchLocked(AvionicAlertKind.FpsExhaust, nowTickMs)) return AvionicAlertKind.FpsExhaust;
                }
                if (_config.EnableLowOxygen && IsLowOxygen(frame))
                {
                    if (TryDispatchLocked(AvionicAlertKind.LowOxygen, nowTickMs)) return AvionicAlertKind.LowOxygen;
                }
                return null;
            }
        }

        private bool UpdateTerrainAlertLocked(UnifiedTelemetryFrame frame, long nowTickMs)
        {
            double? agl = frame.Location != null ? frame.Location.AglM : null;
            double? vsi = frame.Movement != null ? frame.Movement.VerticalSpeedMps : null;
            bool alert = false;
            if (agl.HasValue && _prevAglM.HasValue && _prevAglTickMs > 0 && nowTickMs > _prevAglTickMs)
            {
                double dt = (nowTickMs - _prevAglTickMs) / 1000.0;
                if (dt > 0.01 && dt <= 5.0 && agl.Value < 600.0)
                {
                    double closingRate = (_prevAglM.Value - agl.Value) / dt;
                    double vsiAbs = Math.Abs(vsi ?? 0.0);
                    alert = closingRate > Math.Max(12.0, vsiAbs + 8.0);
                }
            }
            if (agl.HasValue)
            {
                _prevAglM = agl;
                _prevAglTickMs = nowTickMs;
            }
            return alert;
        }

        public void PreviewAlert(AvionicAlertKind kind)
        {
            double vol;
            lock (_sync)
            {
                if (_disposed) return;
                vol = _config.VolumePct / 100.0;
                byte[] wav = AvionicPcmSynthesizer.BuildWavBytes(kind, vol);
                DispatchWavLocked(kind, wav);
            }
        }

        private bool TryDispatchLocked(AvionicAlertKind kind, long nowTickMs)
        {
            int idx = (int)kind;
            if (idx < 0 || idx >= CooldownMs.Length) return false;
            return TryDispatchWithCooldownLocked(kind, nowTickMs, CooldownMs[idx]);
        }

        private bool TryDispatchWithCooldownLocked(AvionicAlertKind kind, long nowTickMs, long cooldownMs)
        {
            int idx = (int)kind;
            if (idx < 0 || idx >= _everPlayed.Length) return false;
            if (_everPlayed[idx] && (nowTickMs - _lastPlayedMs[idx]) < cooldownMs) return false;
            _everPlayed[idx] = true;
            _lastPlayedMs[idx] = nowTickMs;
            double vol = _config.VolumePct / 100.0;
            byte[] wav = AvionicPcmSynthesizer.BuildWavBytes(kind, vol);
            DispatchWavLocked(kind, wav);
            return true;
        }

        private static bool IsOnFoot(UnifiedTelemetryFrame f)
        {
            string loco = (f?.Actor?.Locomotion ?? string.Empty).ToUpperInvariant();
            return loco.Contains("ON_FOOT") && !loco.Contains("EVA") && !loco.Contains("ZERO_G");
        }

        private void DispatchWavLocked(AvionicAlertKind kind, byte[] wav)
        {
            if (_playbackSink != null)
            {
                _playbackSink(kind, wav);
                return;
            }
            try
            {
                PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
                if (_hasPinned) { _pinnedWav.Free(); _hasPinned = false; }
                _pinnedWav = GCHandle.Alloc(wav, GCHandleType.Pinned);
                _hasPinned = true;
                PlaySound(_pinnedWav.AddrOfPinnedObject(), IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
            }
            catch { }
        }

        private static bool IsAnnActive(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            string u = s.Trim().ToUpperInvariant();
            if (u == "OFF" || u == "NOM" || u == "NONE" || u == "OK" || u == "CLEAR" || u == "0" || u == "FALSE")
                return false;
            return u == "MAJ" || u == "MAJ_F" || u == "CRITICAL" || u == "CRIT" ||
                   u == "ACTIVE" || u == "WARNING" || u == "WARN" || u == "ALERT" ||
                   u == "ON" || u == "1" || u == "TRUE";
        }

        private static bool HasEvent(UnifiedTelemetryFrame f, string token)
        {
            if (f.CombatEvents == null) return false;
            for (int i = 0; i < f.CombatEvents.Count; i++)
            {
                string ev = f.CombatEvents[i];
                if (!string.IsNullOrEmpty(ev) && ev.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static bool IsMissileActive(UnifiedTelemetryFrame f) =>
            (f.Combat != null && IsAnnActive(f.Combat.AnnMisl)) || HasEvent(f, "MISSILE_INCOMING");

        private static bool IsHullHitActive(UnifiedTelemetryFrame f) =>
            (f.Combat != null && IsAnnActive(f.Combat.AnnHit)) || HasEvent(f, "HIT_HULL") || HasEvent(f, "FPS_HIT");

        private static bool IsShieldCritical(UnifiedTelemetryFrame f) =>
            (f.Vehicle != null && f.Vehicle.ShieldLevel.HasValue && f.Vehicle.ShieldLevel.Value > 0.0 && f.Vehicle.ShieldLevel.Value < 0.25) ||
            (f.Combat != null && IsAnnActive(f.Combat.AnnShld));

        private static bool IsLowOxygen(UnifiedTelemetryFrame f) =>
            (f.Actor != null && f.Actor.Oxygen.HasValue && f.Actor.Oxygen.Value > 0.0 && f.Actor.Oxygen.Value < 0.35) ||
            HasEvent(f, "LOW_O2");

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                try { if (_playbackSink == null) PlaySound(IntPtr.Zero, IntPtr.Zero, 0); } catch { }
                if (_hasPinned) { try { _pinnedWav.Free(); } catch { } _hasPinned = false; }
            }
        }
    }
}

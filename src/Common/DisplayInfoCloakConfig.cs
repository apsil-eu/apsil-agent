using System;
using System.Collections.Generic;

namespace Apsil.Agent.Common
{
    /// <summary>
    /// Opt-in configuration for DisplayInfo Cloak - Diag V1 (ARB-05 Option 1: ScreenCaptureMode.HideWindow
    /// strictly preserved on LayeredOverlayHost; OBS streaming requires an opaque OBS scene cover).
    /// Disabled by default (Enabled = false).
    /// </summary>
    public sealed class DisplayInfoCloakConfig
    {
        public const string ModeCompact = "Compact";
        public const string ModeDiag = "Diag";
        public const string CoverageCompact = "Compact";
        public const string CoverageFull = "Full";
        public const int DefaultMarginPx = 0;
        public const int MaxMarginPx = 32;
        public const double MinOpacity = 0.75;
        public const double MaxOpacity = 1.00;
        public const double DefaultOpacity = 0.94;

        public bool Enabled { get; set; }
        public string Mode { get; set; }
        public string Coverage { get; set; }
        public bool HideInMenu { get; set; }
        public bool ShowAnomalyLog { get; set; }
        public bool ExportDiagLog { get; set; }
        public int MarginPx { get; set; }
        public double Opacity { get; set; }

        public bool IsDiagMode => string.Equals(Mode, ModeDiag, StringComparison.OrdinalIgnoreCase);
        public bool IsFullCoverage => string.Equals(Coverage, CoverageFull, StringComparison.OrdinalIgnoreCase);

        public DisplayInfoCloakConfig()
        {
            Enabled = false;
            Mode = ModeCompact;
            Coverage = CoverageCompact;
            HideInMenu = true;
            ShowAnomalyLog = true;
            ExportDiagLog = false;
            MarginPx = DefaultMarginPx;
            Opacity = DefaultOpacity;
        }

        public static string NormalizeMode(string raw)
        {
            return string.Equals(raw, ModeDiag, StringComparison.OrdinalIgnoreCase) ? ModeDiag : ModeCompact;
        }

        public static string NormalizeCoverage(string raw)
        {
            return string.Equals(raw, CoverageFull, StringComparison.OrdinalIgnoreCase) ? CoverageFull : CoverageCompact;
        }

        public void NormalizeAndClamp()
        {
            Mode = NormalizeMode(Mode);
            Coverage = NormalizeCoverage(Coverage);
            if (MarginPx < 0) MarginPx = 0;
            else if (MarginPx > MaxMarginPx) MarginPx = MaxMarginPx;
            if (double.IsNaN(Opacity) || double.IsInfinity(Opacity)) Opacity = DefaultOpacity;
            else if (Opacity < MinOpacity) Opacity = MinOpacity;
            else if (Opacity > MaxOpacity) Opacity = MaxOpacity;
        }

        public DisplayInfoCloakConfig Clone()
        {
            DisplayInfoCloakConfig c = new DisplayInfoCloakConfig
            {
                Enabled = Enabled,
                Mode = Mode,
                Coverage = Coverage,
                HideInMenu = HideInMenu,
                ShowAnomalyLog = ShowAnomalyLog,
                ExportDiagLog = ExportDiagLog,
                MarginPx = MarginPx,
                Opacity = Opacity
            };
            c.NormalizeAndClamp();
            return c;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            NormalizeAndClamp();
            return new Dictionary<string, object>(8, StringComparer.Ordinal)
            {
                ["Enabled"] = Enabled,
                ["Mode"] = Mode ?? ModeCompact,
                ["Coverage"] = Coverage ?? CoverageCompact,
                ["HideInMenu"] = HideInMenu,
                ["ShowAnomalyLog"] = ShowAnomalyLog,
                ["ExportDiagLog"] = ExportDiagLog,
                ["MarginPx"] = MarginPx,
                ["Opacity"] = Math.Round(Opacity, 3)
            };
        }

        public static DisplayInfoCloakConfig FromJsonObject(IDictionary<string, object> obj)
        {
            DisplayInfoCloakConfig c = new DisplayInfoCloakConfig();
            if (obj == null) return c;
            bool bv;
            string sv;
            int iv;
            double dv;
            if (ConfigJsonHelper.TryGetBool(obj, "Enabled", out bv) || ConfigJsonHelper.TryGetBool(obj, "enabled", out bv)) c.Enabled = bv;
            if (ConfigJsonHelper.TryGetString(obj, "Mode", out sv) || ConfigJsonHelper.TryGetString(obj, "mode", out sv)) c.Mode = sv;
            if (ConfigJsonHelper.TryGetString(obj, "Coverage", out sv) || ConfigJsonHelper.TryGetString(obj, "coverage", out sv)) c.Coverage = sv;
            if (ConfigJsonHelper.TryGetBool(obj, "HideInMenu", out bv) || ConfigJsonHelper.TryGetBool(obj, "hide_in_menu", out bv)) c.HideInMenu = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "ShowAnomalyLog", out bv) || ConfigJsonHelper.TryGetBool(obj, "show_anomaly_log", out bv)) c.ShowAnomalyLog = bv;
            if (ConfigJsonHelper.TryGetBool(obj, "ExportDiagLog", out bv) || ConfigJsonHelper.TryGetBool(obj, "export_diag_log", out bv)) c.ExportDiagLog = bv;
            if (ConfigJsonHelper.TryGetInt(obj, "MarginPx", out iv) || ConfigJsonHelper.TryGetInt(obj, "margin_px", out iv)) c.MarginPx = iv;
            if (ConfigJsonHelper.TryGetDouble(obj, "Opacity", out dv) || ConfigJsonHelper.TryGetDouble(obj, "opacity", out dv)) c.Opacity = dv;
            c.NormalizeAndClamp();
            return c;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;

namespace Apsil.Agent.Common
{
    public sealed class AgentBuildCapabilities
    {
        public string ProfileName { get; set; }
        public bool EnableLiveRelay { get; set; }
        public bool EnableUpload30Hz { get; set; }
        public bool EnableDebriefShare { get; set; }
        public bool EnableDebugProbe { get; set; }
        public bool RequiresAuthorizedAccess { get; set; }
        public bool AllowAdvancedCaptureModes { get; set; }
    }

    public sealed class AgentSinkContext
    {
        public ClientConfig Config { get; set; }
        public string ConfigPath { get; set; }
        public string OutputDirectory { get; set; }
        public Action<Exception> OnSinkError { get; set; }
    }

    public sealed class ExtensionAccessStatus
    {
        public bool Authorized { get; set; }
        public string Role { get; set; }
        public string DisplayName { get; set; }
        public string Message { get; set; }
        public bool NeedsPairing { get; set; }
    }

    public sealed class DiagnosticProbeFrameInput
    {
        public UnifiedTelemetryFrame Frame { get; set; }
        public DisplayInfoSnapshot OcrSnapshot { get; set; }
        public TelemetryStreamResponse GrpcResponse { get; set; }
        public IList<UnknownFieldObservation> NewUnknownFields { get; set; }
        public OcrGridDiagnostic GridDiagnostic { get; set; }
        public Bitmap BitmapClone { get; set; }
        public string OcrBackend { get; set; }
        public double MeanNcc { get; set; }
        public bool WinRtFallbackOccurred { get; set; }
        public bool CamDirGlitchDetected { get; set; }
        public bool ShipLocalRejected { get; set; }
        public bool HadRecentWorldPos { get; set; }
        public bool HadRecentCamDir { get; set; }
        public bool HadRecentShipZone { get; set; }
        public bool HasBookmark { get; set; }
    }

    public interface IFrameDiagnosticProbe
    {
        bool Enabled { get; }
        string SessionDirectory { get; }
        bool CanCaptureBitmapNow(double monotonicMs, bool hasPendingBookmark);
        void OnFrame(DiagnosticProbeFrameInput input);
        void FlushAndWriteSummary(string outputFilePath, CaptureRegionConfig region, string ocrBackend, int timeoutMs);
        string GetStatusSummary();
    }

    public sealed class ShareExportResult
    {
        public bool Success { get; set; }
        public string OutputPath { get; set; }
        public int FrameCount { get; set; }
        public string Error { get; set; }
    }

    public sealed class AgentNavigationEntry
    {
        public string Id { get; set; }
        public string LabelFr { get; set; }
        public string LabelEn { get; set; }
        public string IconGlyph { get; set; }
        public int Order { get; set; }
        public bool OpensExternalWindow { get; set; }
        public Action<object, ClientConfig> OnActivate { get; set; }
        public Func<object, ClientConfig, object> CreateEmbeddedView { get; set; }
        public Func<string> GetStatusBadge { get; set; }
        public Action<object, string, bool> SyncEmbeddedViewLocale { get; set; }

        public string GetLabel(string lang)
        {
            if (string.Equals(lang, "fr", StringComparison.OrdinalIgnoreCase))
            {
                return string.IsNullOrEmpty(LabelFr) ? (LabelEn ?? Id ?? string.Empty) : LabelFr;
            }
            return string.IsNullOrEmpty(LabelEn) ? (LabelFr ?? Id ?? string.Empty) : LabelEn;
        }
    }

    public interface IAgentExtension
    {
        string Name { get; }
        bool RequiresAuthorizedAccess { get; }
        bool SupportsShareExport { get; }
        bool SupportsSignedDebrief { get; }
        bool SupportsSessionPanel { get; }
        void ConfigureCapabilities(AgentBuildCapabilities capabilities);
        ITelemetrySink[] CreateSinks(AgentSinkContext context);
        ExtensionAccessStatus VerifyAccess(ClientConfig config, Action persistConfigCallback);
        IFrameDiagnosticProbe CreateDiagnosticProbe(string baseDirectory, string sessionId, ClientConfig config);
        ShareExportResult ExportShareReplay(string inputPath, string outputPath, string displayAlias);
        ShareExportResult ExportSignedDebrief(object ownerWindow, string inputPath, ClientConfig config, bool isCaptureRunning);
        string GetSignedDebriefActionLabel(string lang);
        string GetSignedDebriefShortLabel(string lang);
        string GetHeaderCertBadge(string lang, out bool isWarning);
        void OpenSessionPanel(object ownerWindow, ClientConfig config);
        AgentNavigationEntry[] CreateNavigationEntries();
        IOverlayLayerProvider[] CreateOverlayLayers(AgentOverlayContext context);
    }

    public static class ExtensionHost
    {
        public static void ApplyProfileCapturePolicy(ClientConfig cfg, bool allowAdvancedCaptureModes)
        {
            if (cfg == null || cfg.Output == null || allowAdvancedCaptureModes) return;
            cfg.Output.AutoSplitOnMainMenu = true;
            cfg.Output.InstantReplayMode = false;
        }

        public static AgentBuildCapabilities BuildCapabilities(IAgentExtension[] extensions, string profileName)
        {
            AgentBuildCapabilities caps = new AgentBuildCapabilities();
            caps.ProfileName = profileName ?? "public-local";
            if (extensions != null)
            {
                for (int i = 0; i < extensions.Length; i++)
                {
                    if (extensions[i] != null)
                    {
                        extensions[i].ConfigureCapabilities(caps);
                    }
                }
            }
            return caps;
        }

        public static ITelemetrySink[] CreateSinks(IAgentExtension[] extensions, AgentSinkContext context)
        {
            if (extensions == null || extensions.Length == 0)
            {
                return new ITelemetrySink[0];
            }

            List<ITelemetrySink> sinks = new List<ITelemetrySink>();
            for (int i = 0; i < extensions.Length; i++)
            {
                IAgentExtension ext = extensions[i];
                if (ext == null) continue;
                ITelemetrySink[] extSinks = ext.CreateSinks(context);
                if (extSinks == null) continue;
                for (int j = 0; j < extSinks.Length; j++)
                {
                    if (extSinks[j] != null)
                    {
                        sinks.Add(extSinks[j]);
                    }
                }
            }
            return sinks.ToArray();
        }

        public static bool RequiresAuthorizedAccess(IAgentExtension[] extensions)
        {
            if (extensions == null) return false;
            for (int i = 0; i < extensions.Length; i++)
            {
                if (extensions[i] != null && extensions[i].RequiresAuthorizedAccess)
                {
                    return true;
                }
            }
            return false;
        }

        public static ExtensionAccessStatus VerifyAccess(IAgentExtension[] extensions, ClientConfig config, Action persistConfigCallback)
        {
            if (!RequiresAuthorizedAccess(extensions))
            {
                ExtensionAccessStatus open = new ExtensionAccessStatus();
                open.Authorized = true;
                open.Role = "public";
                open.DisplayName = string.Empty;
                open.Message = string.Empty;
                open.NeedsPairing = false;
                return open;
            }

            for (int i = 0; i < extensions.Length; i++)
            {
                IAgentExtension ext = extensions[i];
                if (ext == null || !ext.RequiresAuthorizedAccess) continue;
                ExtensionAccessStatus st = ext.VerifyAccess(config, persistConfigCallback);
                if (st == null || !st.Authorized)
                {
                    if (st != null) return st;
                    ExtensionAccessStatus denied = new ExtensionAccessStatus();
                    denied.Authorized = false;
                    denied.NeedsPairing = true;
                    denied.Message = "Access verification failed.";
                    return denied;
                }
                return st;
            }

            ExtensionAccessStatus fallback = new ExtensionAccessStatus();
            fallback.Authorized = false;
            fallback.NeedsPairing = true;
            fallback.Message = "Access verification failed.";
            return fallback;
        }

        public static IFrameDiagnosticProbe CreateDiagnosticProbe(
            IAgentExtension[] extensions,
            string baseDirectory,
            string sessionId,
            ClientConfig config)
        {
            if (extensions == null || extensions.Length == 0)
            {
                return null;
            }
            for (int i = 0; i < extensions.Length; i++)
            {
                IAgentExtension ext = extensions[i];
                if (ext == null) continue;
                IFrameDiagnosticProbe probe = ext.CreateDiagnosticProbe(baseDirectory, sessionId, config);
                if (probe != null)
                {
                    return probe;
                }
            }
            return null;
        }

        public static bool SupportsDiagnosticProbe(IAgentExtension[] extensions)
        {
            AgentBuildCapabilities caps = BuildCapabilities(extensions, "check");
            return caps.EnableDebugProbe;
        }

        public static bool AllowAdvancedCaptureModes(IAgentExtension[] extensions)
        {
            AgentBuildCapabilities caps = BuildCapabilities(extensions, "check");
            return caps.AllowAdvancedCaptureModes;
        }

        public static bool SupportsShareExport(IAgentExtension[] extensions)
        {
            if (extensions == null) return false;
            for (int i = 0; i < extensions.Length; i++)
            {
                if (extensions[i] != null && extensions[i].SupportsShareExport)
                {
                    return true;
                }
            }
            return false;
        }

        public static bool SupportsSessionPanel(IAgentExtension[] extensions)
        {
            if (extensions == null) return false;
            for (int i = 0; i < extensions.Length; i++)
            {
                if (extensions[i] != null && extensions[i].SupportsSessionPanel)
                {
                    return true;
                }
            }
            return false;
        }

        public static AgentNavigationEntry[] CreateNavigationEntries(IAgentExtension[] extensions)
        {
            if (extensions == null || extensions.Length == 0)
            {
                return new AgentNavigationEntry[0];
            }
            List<AgentNavigationEntry> entries = new List<AgentNavigationEntry>();
            for (int i = 0; i < extensions.Length; i++)
            {
                IAgentExtension ext = extensions[i];
                if (ext == null) continue;
                AgentNavigationEntry[] extEntries = ext.CreateNavigationEntries();
                if (extEntries == null) continue;
                for (int j = 0; j < extEntries.Length; j++)
                {
                    if (extEntries[j] != null)
                    {
                        entries.Add(extEntries[j]);
                    }
                }
            }
            entries.Sort(delegate(AgentNavigationEntry a, AgentNavigationEntry b)
            {
                int cmp = a.Order.CompareTo(b.Order);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty);
            });
            return entries.ToArray();
        }

        public static IOverlayLayerProvider[] CreateOverlayLayers(IAgentExtension[] extensions, AgentOverlayContext context)
        {
            if (extensions == null || extensions.Length == 0)
            {
                return Array.Empty<IOverlayLayerProvider>();
            }
            List<IOverlayLayerProvider> layers = new List<IOverlayLayerProvider>();
            for (int i = 0; i < extensions.Length; i++)
            {
                IAgentExtension ext = extensions[i];
                if (ext == null) continue;
                IOverlayLayerProvider[] extLayers = ext.CreateOverlayLayers(context);
                if (extLayers == null) continue;
                for (int j = 0; j < extLayers.Length; j++)
                {
                    if (extLayers[j] != null)
                    {
                        layers.Add(extLayers[j]);
                    }
                }
            }
            layers.Sort(delegate(IOverlayLayerProvider a, IOverlayLayerProvider b)
            {
                int cmp = a.ZOrder.CompareTo(b.ZOrder);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.LayerId ?? string.Empty, b.LayerId ?? string.Empty);
            });
            return layers.ToArray();
        }

        public static void OpenSessionPanel(IAgentExtension[] extensions, object ownerWindow, ClientConfig config)
        {
            if (extensions == null) return;
            for (int i = 0; i < extensions.Length; i++)
            {
                IAgentExtension ext = extensions[i];
                if (ext != null && ext.SupportsSessionPanel)
                {
                    ext.OpenSessionPanel(ownerWindow, config);
                    return;
                }
            }
        }

        public static ShareExportResult ExportShareReplay(
            IAgentExtension[] extensions,
            string inputPath,
            string outputPath,
            string displayAlias)
        {
            if (extensions != null)
            {
                for (int i = 0; i < extensions.Length; i++)
                {
                    IAgentExtension ext = extensions[i];
                    if (ext != null && ext.SupportsShareExport)
                    {
                        return ext.ExportShareReplay(inputPath, outputPath, displayAlias);
                    }
                }
            }
            ShareExportResult res = new ShareExportResult();
            res.Success = false;
            res.Error = "Share export is not available in this build profile.";
            return res;
        }

        public static bool SupportsSignedDebrief(IAgentExtension[] extensions)
        {
            if (extensions == null) return false;
            for (int i = 0; i < extensions.Length; i++)
            {
                if (extensions[i] != null && extensions[i].SupportsSignedDebrief)
                {
                    return true;
                }
            }
            return false;
        }

        public static ShareExportResult ExportSignedDebrief(
            IAgentExtension[] extensions,
            object ownerWindow,
            string inputPath,
            ClientConfig config,
            bool isCaptureRunning)
        {
            if (extensions != null)
            {
                for (int i = 0; i < extensions.Length; i++)
                {
                    IAgentExtension ext = extensions[i];
                    if (ext != null && ext.SupportsSignedDebrief)
                    {
                        return ext.ExportSignedDebrief(ownerWindow, inputPath, config, isCaptureRunning);
                    }
                }
            }
            ShareExportResult res = new ShareExportResult();
            res.Success = false;
            res.Error = "Signed debrief export is not available in this build profile.";
            return res;
        }

        public static string GetSignedDebriefActionLabel(IAgentExtension[] extensions, string lang)
        {
            if (extensions == null) return string.Empty;
            for (int i = 0; i < extensions.Length; i++)
            {
                IAgentExtension ext = extensions[i];
                if (ext != null && ext.SupportsSignedDebrief)
                {
                    return ext.GetSignedDebriefActionLabel(lang) ?? string.Empty;
                }
            }
            return string.Empty;
        }

        public static string GetSignedDebriefShortLabel(IAgentExtension[] extensions, string lang)
        {
            if (extensions == null) return string.Empty;
            for (int i = 0; i < extensions.Length; i++)
            {
                IAgentExtension ext = extensions[i];
                if (ext != null && ext.SupportsSignedDebrief)
                {
                    return ext.GetSignedDebriefShortLabel(lang) ?? string.Empty;
                }
            }
            return string.Empty;
        }

        public static string GetHeaderCertBadge(IAgentExtension[] extensions, string lang, out bool isWarning)
        {
            isWarning = false;
            if (extensions == null) return string.Empty;
            for (int i = 0; i < extensions.Length; i++)
            {
                IAgentExtension ext = extensions[i];
                if (ext != null && ext.SupportsSignedDebrief)
                {
                    return ext.GetHeaderCertBadge(lang, out isWarning) ?? string.Empty;
                }
            }
            return string.Empty;
        }

        public static string FormatCapabilitiesLine(AgentBuildCapabilities caps, int extensionCount)
        {
            if (caps == null)
            {
                return "ApsilAgent profile=public-local extensions=0 liveRelay=False";
            }

            string baseLine = "ApsilAgent profile=" + caps.ProfileName +
                " extensions=" + extensionCount +
                " liveRelay=" + caps.EnableLiveRelay;

            if (string.Equals(caps.ProfileName, "full-lab", StringComparison.Ordinal))
            {
                return baseLine +
                    " upload30Hz=" + caps.EnableUpload30Hz +
                    " debriefShare=" + caps.EnableDebriefShare +
                    " debugProbe=" + caps.EnableDebugProbe +
                    " accessGate=" + caps.RequiresAuthorizedAccess;
            }
            return baseLine;
        }
    }
}

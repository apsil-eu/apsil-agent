using System;
using Apsil.Agent.Common;

namespace Apsil.Agent.Extensions
{
    // Empty stub compiled in public-local builds.
    // Zero references to network relay, diagnostic probe, share export, or role gate modules.
    public static class ExtensionRegistry
    {
        public static IAgentExtension[] CreateExtensions()
        {
            return new IAgentExtension[0];
        }

        public static AgentNavigationEntry[] CreateNavigationEntries()
        {
            return new AgentNavigationEntry[0];
        }

        public static IOverlayLayerProvider[] CreateOverlayLayers(AgentOverlayContext context)
        {
            return Array.Empty<IOverlayLayerProvider>();
        }

        public static AgentBuildCapabilities GetBuildCapabilities(out int extensionCount)
        {
            IAgentExtension[] exts = CreateExtensions();
            extensionCount = exts.Length;
            return ExtensionHost.BuildCapabilities(exts, "public-local");
        }

        public static string GetCapabilitiesLine()
        {
            int count;
            AgentBuildCapabilities caps = GetBuildCapabilities(out count);
            return ExtensionHost.FormatCapabilitiesLine(caps, count);
        }
    }
}

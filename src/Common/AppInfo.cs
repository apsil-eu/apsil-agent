using System;
using System.Reflection;

namespace Apsil.Agent.Common
{
    public static class AppInfo
    {
        private static readonly string ResolvedVersion = ResolveVersion();

        public static string Version
        {
            get { return ResolvedVersion; }
        }

        public static string TagVersion
        {
            get { return "v" + ResolvedVersion; }
        }

        public static string UserAgent
        {
            get { return "ApsilAgent/" + ResolvedVersion; }
        }

        public static string LabUserAgent
        {
            get { return "ApsilAgent-Lab/" + ResolvedVersion; }
        }

        private static string ResolveVersion()
        {
            Assembly asm = typeof(AppInfo).Assembly;
            AssemblyInformationalVersionAttribute attr =
                asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            if (attr != null && !string.IsNullOrWhiteSpace(attr.InformationalVersion))
            {
                string raw = attr.InformationalVersion.Trim();
                int plusIdx = raw.IndexOf('+');
                if (plusIdx > 0)
                {
                    raw = raw.Substring(0, plusIdx).Trim();
                }
                if (raw.StartsWith("v", StringComparison.OrdinalIgnoreCase) && raw.Length > 1)
                {
                    raw = raw.Substring(1);
                }
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    return raw;
                }
            }

            Version v = asm.GetName().Version;
            if (v == null) return "0.0.0";
            if (v.Revision > 0)
            {
                return v.Major + "." + v.Minor + "." + v.Build + "." + v.Revision;
            }
            return v.Major + "." + v.Minor + "." + (v.Build >= 0 ? v.Build : 0);
        }
    }
}

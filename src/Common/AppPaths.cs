using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Apsil.Agent.Common
{
    /// <summary>
    /// Resolves per-user configuration and replay capture storage paths for installed
    /// (%LOCALAPPDATA%\ApsilAgent\ and Documents\ApsilAgent\captures\) versus portable
    /// (presence of portable.flag next to the executable) execution modes.
    /// </summary>
    public static class AppPaths
    {
        public const string PortableFlagFileName = "portable.flag";
        public const string MigrationMarkerFileName = ".migrated_v1";
        public const string AppFolderName = "ApsilAgent";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly object MigrationLock = new object();

        private static readonly string[] LegacyConfigFileNames = new string[]
        {
            "client.local.json",
            "solo_hud.local.json",
            "audio_alerts.local.json"
        };

        private static readonly List<string> ExtraLegacyConfigFiles = new List<string>();

        public static void RegisterExtraConfigFiles(params string[] fileNames)
        {
            if (fileNames == null || fileNames.Length == 0) return;
            lock (MigrationLock)
            {
                for (int i = 0; i < fileNames.Length; i++)
                {
                    string name = ValidateConfigFileName(fileNames[i]);
                    bool exists = false;
                    for (int j = 0; j < ExtraLegacyConfigFiles.Count; j++)
                    {
                        if (string.Equals(ExtraLegacyConfigFiles[j], name, StringComparison.OrdinalIgnoreCase))
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists) ExtraLegacyConfigFiles.Add(name);
                }
            }
        }

        private static string ValidateConfigFileName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                throw new ArgumentException("Config file name must not be empty.", "fileName");
            string trimmed = fileName.Trim();
            if (trimmed == "." || trimmed == ".." || trimmed.Contains("..") ||
                trimmed.IndexOf('/') >= 0 || trimmed.IndexOf('\\') >= 0 || trimmed.IndexOf(':') >= 0 ||
                trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new ArgumentException("Invalid config file name (path traversal rejected).", "fileName");
            }
            return trimmed;
        }

        public static bool IsPortableMode(string appBaseDir = null)
        {
            string dir = ResolveAppBaseDir(appBaseDir);
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                return File.Exists(Path.Combine(dir, PortableFlagFileName));
            }
            catch (ArgumentException) { return false; }
            catch (IOException) { return false; }
        }

        public static string GetConfigDirectory(string appBaseDir = null, string localAppDataRoot = null)
        {
            string dir = ResolveAppBaseDir(appBaseDir);
            if (IsPortableMode(dir))
            {
                return Path.GetFullPath(Path.Combine(dir, "config"));
            }
            string localRoot = !string.IsNullOrWhiteSpace(localAppDataRoot)
                ? localAppDataRoot.Trim()
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localRoot))
            {
                return Path.GetFullPath(Path.Combine(dir, "config"));
            }
            return Path.GetFullPath(Path.Combine(localRoot, AppFolderName));
        }

        public static string GetConfigFilePath(string fileName, string appBaseDir = null, string localAppDataRoot = null)
        {
            string cleanName = ValidateConfigFileName(fileName);
            string cfgDir = Path.GetFullPath(GetConfigDirectory(appBaseDir, localAppDataRoot))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string combined = Path.GetFullPath(Path.Combine(cfgDir, cleanName));
            string prefix = cfgDir + Path.DirectorySeparatorChar;
            if (!combined.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Config file path escapes configuration directory.", "fileName");
            }
            return combined;
        }

        public static string GetDataRootDirectory(string appBaseDir = null, string documentsRoot = null)
        {
            string dir = ResolveAppBaseDir(appBaseDir);
            if (IsPortableMode(dir))
            {
                return Path.GetFullPath(dir);
            }
            string docsRoot = !string.IsNullOrWhiteSpace(documentsRoot)
                ? documentsRoot.Trim()
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(docsRoot))
            {
                return Path.GetFullPath(dir);
            }
            return Path.GetFullPath(Path.Combine(docsRoot, AppFolderName));
        }

        public static string GetDefaultCapturesDirectory(string appBaseDir = null, string documentsRoot = null)
        {
            return Path.GetFullPath(Path.Combine(GetDataRootDirectory(appBaseDir, documentsRoot), "captures"));
        }

        public static bool IsInInstalledConfigDirectory(string path, string localAppDataRoot = null)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                string localRoot = !string.IsNullOrWhiteSpace(localAppDataRoot)
                    ? localAppDataRoot.Trim()
                    : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrWhiteSpace(localRoot)) return false;
                string installedDir = Path.GetFullPath(Path.Combine(localRoot, AppFolderName))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string fullPath = Path.GetFullPath(path)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(fullPath, installedDir, StringComparison.OrdinalIgnoreCase)) return true;
                string prefix = installedDir + Path.DirectorySeparatorChar;
                return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { return false; }
            catch (IOException) { return false; }
        }

        public static bool EnsureLegacyDataMigratedOnce(
            string appBaseDir = null,
            string localAppDataRoot = null,
            string documentsRoot = null)
        {
            string appDir = ResolveAppBaseDir(appBaseDir);
            if (string.IsNullOrEmpty(appDir)) return false;
            if (IsPortableMode(appDir) || IsInsideDevRepo(appDir)) return false;

            string targetConfigDir = GetConfigDirectory(appDir, localAppDataRoot);
            string markerPath = Path.Combine(targetConfigDir, MigrationMarkerFileName);

            lock (MigrationLock)
            {
                try
                {
                    if (File.Exists(markerPath)) return false;

                    string legacyConfigDir = Path.Combine(appDir, "config");
                    string legacyCapturesDir = Path.Combine(appDir, "captures");
                    string targetCapturesDir = GetDefaultCapturesDirectory(appDir, documentsRoot);
                    if (IsReparsePoint(targetConfigDir) || IsReparsePoint(targetCapturesDir))
                    {
                        return false;
                    }

                    int errors = 0;
                    if (Directory.Exists(legacyConfigDir) && !IsReparsePoint(legacyConfigDir))
                    {
                        List<string> allConfigNames = new List<string>(LegacyConfigFileNames);
                        allConfigNames.AddRange(ExtraLegacyConfigFiles);
                        for (int i = 0; i < allConfigNames.Count; i++)
                        {
                            string fileName = allConfigNames[i];
                            string src = Path.Combine(legacyConfigDir, fileName);
                            if (!File.Exists(src) || IsReparsePoint(src)) continue;
                            EnsureDirectory(targetConfigDir);
                            string dst = Path.Combine(targetConfigDir, fileName);
                            if (!TryCopyNoOverwrite(src, dst)) errors++;
                        }
                    }

                    if (Directory.Exists(legacyCapturesDir) && !IsReparsePoint(legacyCapturesDir))
                    {
                        string[] legacyFiles = null;
                        try { legacyFiles = Directory.GetFiles(legacyCapturesDir, "*", SearchOption.TopDirectoryOnly); }
                        catch (IOException) { errors++; }
                        catch (UnauthorizedAccessException) { errors++; }

                        if (legacyFiles != null && legacyFiles.Length > 0)
                        {
                            for (int i = 0; i < legacyFiles.Length; i++)
                            {
                                string src = legacyFiles[i];
                                if (!ShouldMigrateCaptureFile(src) || IsReparsePoint(src)) continue;
                                EnsureDirectory(targetCapturesDir);
                                string dst = Path.Combine(targetCapturesDir, Path.GetFileName(src));
                                if (!TryCopyNoOverwrite(src, dst)) errors++;
                            }
                        }
                    }

                    if (errors == 0)
                    {
                        EnsureDirectory(targetConfigDir);
                        File.WriteAllText(markerPath, "v1\n", Utf8NoBom);
                        return true;
                    }
                    return false;
                }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        internal static bool IsInsideDevRepo(string startDir)
        {
            if (string.IsNullOrWhiteSpace(startDir)) return false;
            string current = startDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (HasDevRepoMarker(current)) return true;
            for (int level = 0; level < 3; level++)
            {
                try
                {
                    DirectoryInfo parent = Directory.GetParent(current);
                    if (parent == null) break;
                    current = parent.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (HasDevRepoMarker(current)) return true;
                }
                catch (ArgumentException) { break; }
            }
            return false;
        }

        private static bool HasDevRepoMarker(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            try
            {
                if (File.Exists(Path.Combine(dir, "ApsilAgent.sln"))) return true;
                string gitPath = Path.Combine(dir, ".git");
                return Directory.Exists(gitPath) || File.Exists(gitPath);
            }
            catch (ArgumentException) { return false; }
            catch (IOException) { return false; }
        }

        private static bool ShouldMigrateCaptureFile(string path)
        {
            string name = Path.GetFileName(path);
            if (string.IsNullOrEmpty(name)) return false;
            return name.EndsWith(".apreplay", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, FlightLogIndex.IndexFileName, StringComparison.OrdinalIgnoreCase);
        }

        private static void EnsureDirectory(string dir)
        {
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }

        private static bool IsReparsePoint(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path)) return false;
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }

        private static bool TryCopyNoOverwrite(string src, string dst)
        {
            if (File.Exists(dst)) return true;
            try
            {
                File.Copy(src, dst, false);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static string ResolveAppBaseDir(string appBaseDir)
        {
            string raw = !string.IsNullOrWhiteSpace(appBaseDir)
                ? appBaseDir.Trim()
                : AppDomain.CurrentDomain.BaseDirectory;
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            try
            {
                return Path.GetFullPath(raw).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (ArgumentException) { return raw; }
        }
    }
}

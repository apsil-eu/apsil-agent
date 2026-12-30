using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Apsil.Agent.Common
{
    public enum UserCfgStatusKind
    {
        MissingFolder = 0,
        MissingFile = 1,
        MissingDisplayInfo = 2,
        ConfiguredLow = 3,
        ConfiguredOk = 4
    }

    public sealed class UserCfgInspection
    {
        public UserCfgStatusKind Status { get; set; }
        public string LiveDirectory { get; set; }
        public string UserCfgPath { get; set; }
        public int? DisplayInfoLevel { get; set; }

        public bool IsReady
        {
            get { return Status == UserCfgStatusKind.ConfiguredOk; }
        }
    }

    /// <summary>
    /// Zero-admin, zero-registry filesystem helper to locate Star Citizen channel USER.cfg
    /// and atomically enable r_DisplayInfo = 3 while backing up existing USER.cfg to USER.cfg.bak.
    /// </summary>
    public static class StarCitizenUserCfgHelper
    {
        private static readonly Regex DisplayInfoLineRx = new Regex(
            @"^\s*r_DisplayInfo\s*=\s*(\d+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly string[] KnownChannels = new string[]
        {
            "LIVE", "PTU", "EPTU", "HOTFIX", "TECH-PREVIEW"
        };

        private static readonly Regex LauncherPathRx = new Regex(
            @"([A-Za-z]:[\\/][^""'\r\n]*?StarCitizen[\\/](?:LIVE|PTU|EPTU|HOTFIX|TECH-PREVIEW))",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string[] FindCandidateLiveDirectories()
        {
            return FindCandidateChannelDirectories();
        }

        public static string[] FindCandidateChannelDirectories()
        {
            return FindCandidateChannelDirectories(null, null);
        }

        internal static string[] FindCandidateChannelDirectories(string[] customInstallRoots)
        {
            return FindCandidateChannelDirectories(customInstallRoots, null);
        }

        internal static string[] FindCandidateChannelDirectories(string[] customInstallRoots, string launcherLogPath)
        {
            List<string> launcherHits = new List<string>(4);
            List<string> liveHits = new List<string>(4);
            List<string> otherHits = new List<string>(4);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Prioritize most recent active channel from RSI Launcher log.log (shared read while launcher runs)
            string effectiveLogPath = launcherLogPath;
            if (effectiveLogPath == null && customInstallRoots == null)
            {
                try
                {
                    string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                    if (!string.IsNullOrEmpty(appData))
                    {
                        effectiveLogPath = Path.Combine(Path.Combine(Path.Combine(appData, "rsilauncher"), "logs"), "log.log");
                    }
                }
                catch { }
            }

            if (!string.IsNullOrEmpty(effectiveLogPath))
            {
                ReadLauncherLogChannels(effectiveLogPath, launcherHits, seen);
            }

            // 2. Fallback to standard install roots across known channels (LIVE prioritized first)
            string[] relRoots = new string[]
            {
                @"Program Files\Roberts Space Industries\StarCitizen",
                @"Roberts Space Industries\StarCitizen",
                @"Games\Roberts Space Industries\StarCitizen",
                @"Games\StarCitizen",
                @"StarCitizen"
            };

            List<string> baseDirs = new List<string>(8);
            if (customInstallRoots != null)
            {
                for (int i = 0; i < customInstallRoots.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(customInstallRoots[i])) baseDirs.Add(customInstallRoots[i]);
                }
            }
            else
            {
                try
                {
                    DriveInfo[] drives = DriveInfo.GetDrives();
                    for (int d = 0; d < drives.Length; d++)
                    {
                        DriveInfo di = drives[d];
                        try
                        {
                            if (!di.IsReady || di.DriveType != DriveType.Fixed) continue;
                            string root = di.RootDirectory.FullName;
                            for (int c = 0; c < relRoots.Length; c++)
                            {
                                baseDirs.Add(Path.Combine(root, relRoots[c]));
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            for (int b = 0; b < baseDirs.Count; b++)
            {
                string scRoot = baseDirs[b];
                if (!Directory.Exists(scRoot)) continue;
                for (int ch = 0; ch < KnownChannels.Length; ch++)
                {
                    string full = Path.Combine(scRoot, KnownChannels[ch]);
                    if (Directory.Exists(full) && seen.Add(full))
                    {
                        if (ch == 0) liveHits.Add(full);
                        else otherHits.Add(full);
                    }
                }
            }

            List<string> results = new List<string>(launcherHits.Count + liveHits.Count + otherHits.Count);
            results.AddRange(launcherHits);
            results.AddRange(liveHits);
            results.AddRange(otherHits);
            return results.ToArray();
        }

        private const int LauncherLogTailBytes = 512 * 1024;

        internal static void ReadLauncherLogChannels(string logPath, List<string> launcherHits, HashSet<string> seen)
        {
            try
            {
                if (!File.Exists(logPath)) return;
                FileInfo fi = new FileInfo(logPath);
                if (fi.Length <= 0) return;

                string text;
                using (FileStream fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    bool tailed = false;
                    if (fs.Length > LauncherLogTailBytes)
                    {
                        fs.Seek(-LauncherLogTailBytes, SeekOrigin.End);
                        tailed = true;
                    }
                    using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, !tailed))
                    {
                        if (tailed) sr.ReadLine(); // Skip potentially truncated first line
                        text = sr.ReadToEnd();
                    }
                }

                MatchCollection matches = LauncherPathRx.Matches(text);
                for (int i = matches.Count - 1; i >= 0; i--)
                {
                    string raw = matches[i].Groups[1].Value.Replace('/', Path.DirectorySeparatorChar).Trim();
                    if (Directory.Exists(raw) && seen.Add(raw))
                    {
                        launcherHits.Add(raw);
                    }
                }
            }
            catch { }
        }

        public static UserCfgInspection InspectAuto()
        {
            string[] cands = FindCandidateLiveDirectories();
            if (cands.Length == 0)
            {
                return new UserCfgInspection { Status = UserCfgStatusKind.MissingFolder };
            }
            return InspectUserCfg(cands[0]);
        }

        public static UserCfgInspection InspectUserCfg(string liveDir)
        {
            UserCfgInspection res = new UserCfgInspection();
            if (string.IsNullOrWhiteSpace(liveDir) || !Directory.Exists(liveDir))
            {
                res.Status = UserCfgStatusKind.MissingFolder;
                return res;
            }

            string cfgPath = Path.Combine(liveDir, "USER.cfg");
            res.LiveDirectory = liveDir;
            res.UserCfgPath = cfgPath;

            if (!File.Exists(cfgPath))
            {
                res.Status = UserCfgStatusKind.MissingFile;
                return res;
            }

            string[] lines = File.ReadAllLines(cfgPath, Encoding.UTF8);
            int? foundLevel = null;
            for (int i = 0; i < lines.Length; i++)
            {
                Match m = DisplayInfoLineRx.Match(lines[i]);
                if (m.Success)
                {
                    int lvl;
                    if (int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out lvl))
                    {
                        foundLevel = lvl;
                    }
                }
            }

            res.DisplayInfoLevel = foundLevel;
            if (!foundLevel.HasValue) res.Status = UserCfgStatusKind.MissingDisplayInfo;
            else if (foundLevel.Value >= 2) res.Status = UserCfgStatusKind.ConfiguredOk;
            else res.Status = UserCfgStatusKind.ConfiguredLow;
            return res;
        }

        public static string FormatAccessDeniedMessage(string lang, string cfgPath)
        {
            string path = string.IsNullOrWhiteSpace(cfgPath) ? "USER.cfg" : cfgPath;
            if (string.Equals(UiStrings.NormalizeLang(lang), "fr", StringComparison.OrdinalIgnoreCase))
            {
                return "Accès refusé en écriture sur :\n" + path +
                       "\n\nAucun droit administrateur n'est demandé par Apsil Agent.\n" +
                       "Ajoutez manuellement « r_DisplayInfo = 3 » dans USER.cfg (copié dans le presse-papiers) " +
                       "ou ajustez les permissions du dossier Star Citizen.";
            }
            return "Write access denied for:\n" + path +
                   "\n\nApsil Agent never requests administrator (UAC) elevation.\n" +
                   "Please paste \"r_DisplayInfo = 3\" manually into USER.cfg (copied to your clipboard) " +
                   "or adjust write permissions on the Star Citizen folder.";
        }

        private static void RejectNetworkOrReparse(string path, string label)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("Invalid path for " + label + ".");
            string t = path.Trim();
            if (t.StartsWith(@"\\", StringComparison.Ordinal) || t.StartsWith("//", StringComparison.Ordinal))
                throw new InvalidOperationException("Network/UNC paths are not permitted for " + label + ".");
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(t));
                if (!string.IsNullOrEmpty(root))
                {
                    DriveInfo di = new DriveInfo(root);
                    if (di.DriveType == DriveType.Network)
                        throw new InvalidOperationException("Network drives are not permitted for " + label + ".");
                }
            }
            catch (InvalidOperationException) { throw; }
            catch { }
            try
            {
                if ((File.Exists(t) || Directory.Exists(t)) &&
                    (File.GetAttributes(t) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidOperationException("Symbolic links or reparse points are not permitted for " + label + ".");
                }
            }
            catch (InvalidOperationException) { throw; }
            catch { }
        }

        public static UserCfgInspection ApplyDisplayInfoLevel(string liveDir, int level)
        {
            if (string.IsNullOrWhiteSpace(liveDir) || !Directory.Exists(liveDir))
            {
                throw new DirectoryNotFoundException("Star Citizen channel directory not found: " + (liveDir ?? string.Empty));
            }
            RejectNetworkOrReparse(liveDir, "Star Citizen directory");
            if (level < 2) level = 2;
            if (level > 3) level = 3;

            string cfgPath = Path.Combine(liveDir, "USER.cfg");
            string bakPath = cfgPath + ".bak";
            RejectNetworkOrReparse(cfgPath, "USER.cfg");
            RejectNetworkOrReparse(bakPath, "USER.cfg.bak");
            string tmpPath = Path.Combine(liveDir, "USER.cfg." + Guid.NewGuid().ToString("N") + ".tmp");
            string desiredLine = "r_DisplayInfo = " + level.ToString(CultureInfo.InvariantCulture);
            List<string> lines = new List<string>();
            bool replaced = false;
            string eol = "\r\n";

            try
            {
                if (File.Exists(cfgPath))
                {
                    string rawText = File.ReadAllText(cfgPath, new UTF8Encoding(false));
                    if (rawText.Length > 0 && rawText.IndexOf("\r\n", StringComparison.Ordinal) < 0 && rawText.IndexOf('\n') >= 0)
                    {
                        eol = "\n";
                    }
                    string normalized = rawText.Replace("\r\n", "\n");
                    string[] existing = normalized.Split('\n');
                    int count = existing.Length;
                    if (count > 0 && existing[count - 1].Length == 0) count--;
                    for (int i = 0; i < count; i++)
                    {
                        if (DisplayInfoLineRx.IsMatch(existing[i]))
                        {
                            if (!replaced)
                            {
                                lines.Add(desiredLine);
                                replaced = true;
                            }
                        }
                        else
                        {
                            lines.Add(existing[i]);
                        }
                    }
                }

                if (!replaced)
                {
                    lines.Add(desiredLine);
                }

                UTF8Encoding utf8NoBom = new UTF8Encoding(false);
                File.WriteAllText(tmpPath, string.Join(eol, lines.ToArray()) + eol, utf8NoBom);

                if (File.Exists(cfgPath))
                {
                    // Preserve original USER.cfg.bak if it already exists; never overwrite user's first backup.
                    string replaceBackup = File.Exists(bakPath) ? null : bakPath;
                    File.Replace(tmpPath, cfgPath, replaceBackup, true);
                }
                else
                {
                    File.Move(tmpPath, cfgPath);
                }

                return InspectUserCfg(liveDir);
            }
            catch (UnauthorizedAccessException ex)
            {
                string msg = FormatAccessDeniedMessage("fr", cfgPath) + "\n---\n" + FormatAccessDeniedMessage("en", cfgPath);
                throw new UnauthorizedAccessException(msg, ex);
            }
            finally
            {
                try
                {
                    if (File.Exists(tmpPath)) File.Delete(tmpPath);
                }
                catch { }
            }
        }
    }
}

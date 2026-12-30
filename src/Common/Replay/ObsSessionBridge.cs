using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Apsil.Agent.Common
{
    public sealed class ObsVideoMatch
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public long SizeBytes { get; set; }
        public DateTime EstimatedStartUtc { get; set; }
        public long EstimatedOffsetMs { get; set; }
        public double? DurationSec { get; set; }
        public string SyncStatus { get; set; }
        public string MatchSource { get; set; }
    }

    public sealed class SessionFolderBuildResult
    {
        public bool Success { get; set; }
        public bool ReusedExisting { get; set; }
        public string FolderPath { get; set; }
        public string ManifestPath { get; set; }
        public string ReplayFileName { get; set; }
        public string VideoFileName { get; set; }
        public int VideoCount { get; set; }
        public int HardLinkedVideoCount { get; set; }
        public long CopiedVideoBytes { get; set; }
        public long? VideoOffsetMs { get; set; }
        public string Error { get; set; }
    }

    /// <summary>
    /// Passive local bridge between FlightLogEntry (.apreplay) and an optional OBS / ShadowPlay
    /// video folder. Detects matching videos by timestamp overlap and builds a 1-drop session folder
    /// containing .apreplay + optional video + pre-synced lightweight .apsil-session.json (apsil_session/1).
    /// Zero network calls, zero absolute Windows paths persisted in JSON, strict D4 freeze.
    /// </summary>
    public static class ObsSessionBridge
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

        private static readonly string[] VideoExtensions = new string[] { ".mp4", ".webm", ".mov", ".mkv", ".m4v" };
        private static readonly Regex ObsReplayTimestampRx = new Regex(
            @"(?:^|[\s_-])replay[\s_-]+(\d{4})-(\d{2})-(\d{2})[\s_T](\d{2})[-:](\d{2})[-:](\d{2})",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex ObsTimestampRx = new Regex(
            @"(\d{4})-(\d{2})-(\d{2})[\s_T](\d{2})[-:](\d{2})[-:](\d{2})",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex ShadowPlayTimestampRx = new Regex(
            @"(\d{4})\.(\d{2})\.(\d{2})\s*[-_]\s*(\d{2})\.(\d{2})\.(\d{2})(?:\.(\d{1,3}))?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex DvrSuffixRx = new Regex(
            @"\.dvr(?:\.|$)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        public static bool IsVideoExtension(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string ext = Path.GetExtension(path);
            for (int i = 0; i < VideoExtensions.Length; i++)
            {
                if (string.Equals(ext, VideoExtensions[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static bool TryParseObsTimestampUtc(string filename, out DateTime utc)
        {
            return TryParseVideoFilenameTimestamp(filename, out utc, out _, out _, out _);
        }

        public static bool TryParseVideoFilenameTimestamp(
            string filename,
            out DateTime utc,
            out bool isEndTime,
            out bool ambiguousEnd,
            out string kind)
        {
            utc = DateTime.MinValue;
            isEndTime = false;
            ambiguousEnd = false;
            kind = null;
            if (string.IsNullOrWhiteSpace(filename)) return false;

            Match mr = ObsReplayTimestampRx.Match(filename);
            if (mr.Success && TryBuildLocalUtc(mr, false, out utc))
            {
                isEndTime = true;
                kind = "obs_replay_buffer";
                return true;
            }

            Match msp = ShadowPlayTimestampRx.Match(filename);
            if (msp.Success && TryBuildLocalUtc(msp, true, out utc))
            {
                bool isDvr = DvrSuffixRx.IsMatch(filename);
                isEndTime = isDvr;
                ambiguousEnd = !isDvr;
                kind = isDvr ? "shadowplay_dvr" : "shadowplay_filename";
                return true;
            }

            Match mo = ObsTimestampRx.Match(filename);
            if (mo.Success && TryBuildLocalUtc(mo, false, out utc))
            {
                kind = "obs_filename";
                return true;
            }
            return false;
        }

        private static bool TryBuildLocalUtc(Match m, bool allowFractionMs, out DateTime utc)
        {
            utc = DateTime.MinValue;
            int y, mo, d, hh, mm, ss;
            if (!int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out y) ||
                !int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out mo) ||
                !int.TryParse(m.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out d) ||
                !int.TryParse(m.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out hh) ||
                !int.TryParse(m.Groups[5].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out mm) ||
                !int.TryParse(m.Groups[6].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ss))
            {
                return false;
            }
            int ms = 0;
            if (allowFractionMs && m.Groups.Count > 7 && m.Groups[7].Success)
            {
                string frac = (m.Groups[7].Value + "000").Substring(0, 3);
                if (!int.TryParse(frac, NumberStyles.Integer, CultureInfo.InvariantCulture, out ms)) ms = 0;
            }
            try
            {
                DateTime local = new DateTime(y, mo, d, hh, mm, ss, ms, DateTimeKind.Local);
                utc = local.ToUniversalTime();
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static ObsVideoMatch FindMatchingVideo(FlightLogEntry entry, string obsVideoFolder)
        {
            List<ObsVideoMatch> all = FindMatchingVideos(entry, obsVideoFolder);
            return all.Count > 0 ? all[0] : null;
        }

        /// <summary>
        /// Returns all OBS / ShadowPlay videos overlapping the replay session (chronologically sorted),
        /// supporting multi-clip playback when an OBS recording was split mid-session.
        /// </summary>
        public static List<ObsVideoMatch> FindMatchingVideos(FlightLogEntry entry, string obsVideoFolder)
        {
            List<ObsVideoMatch> matches = new List<ObsVideoMatch>();
            if (entry == null || string.IsNullOrWhiteSpace(obsVideoFolder)) return matches;
            string folder = obsVideoFolder.Trim();
            if (!Directory.Exists(folder)) return matches;

            DateTime startUtc;
            if (!TryParseUtc(entry.RecordedUtc, out startUtc)) return matches;
            DateTime endUtc;
            if (!TryParseUtc(entry.EndUtc, out endUtc) || endUtc < startUtc)
            {
                endUtc = startUtc.AddSeconds(Math.Max(1.0, entry.DurationSec));
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(folder, "*.*", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                return matches;
            }

            double maxLeadSec = 21600.0; // True interval overlap allows long recordings up to 6 h (matches viewer)
            double maxLagSec = Math.Max(120.0, entry.DurationSec + 120.0);

            for (int i = 0; i < files.Length; i++)
            {
                string fp = files[i];
                if (!IsVideoExtension(fp)) continue;
                FileInfo fi;
                try { fi = new FileInfo(fp); }
                catch { continue; }
                if (!fi.Exists || fi.Length <= 0) continue;

                // Cheap date pre-filter BEFORE opening container headers (avoids scanning unrelated multi-GB archives)
                DateTime fnUtc;
                bool isEndTime;
                bool ambiguousEnd;
                string fnKind;
                bool hasFnTs = TryParseVideoFilenameTimestamp(fi.Name, out fnUtc, out isEndTime, out ambiguousEnd, out fnKind);
                if (fi.LastWriteTimeUtc < startUtc.AddSeconds(-60.0)) continue;
                if (hasFnTs)
                {
                    if (isEndTime)
                    {
                        if (fnUtc < startUtc.AddSeconds(-30.0) || fnUtc > endUtc.AddSeconds(maxLeadSec + 900.0)) continue;
                    }
                    else if (!ambiguousEnd)
                    {
                        if (fnUtc > endUtc.AddSeconds(120.0) || fnUtc < startUtc.AddSeconds(-maxLeadSec - 60.0)) continue;
                    }
                    else
                    {
                        if (fnUtc < startUtc.AddSeconds(-maxLeadSec - 60.0) || fnUtc > endUtc.AddSeconds(maxLeadSec + 900.0)) continue;
                    }
                }
                else
                {
                    if (fi.LastWriteTimeUtc > endUtc.AddHours(7.0)) continue;
                }

                VideoContainerMeta cMeta = VideoContainerHeaderReader.TryRead(fp);
                double? durSec = (cMeta != null && cMeta.DurationSec.HasValue && cMeta.DurationSec.Value > 0.0) ? cMeta.DurationSec : null;

                DateTime estStartUtc;
                string src;
                string syncStatus = "presynced";
                if (hasFnTs)
                {
                    if (isEndTime)
                    {
                        if (durSec.HasValue)
                        {
                            estStartUtc = fnUtc.AddSeconds(-durSec.Value);
                            src = fnKind;
                        }
                        else
                        {
                            if (fnUtc < startUtc.AddSeconds(-30.0) || fnUtc > endUtc.AddSeconds(900.0)) continue;
                            estStartUtc = startUtc;
                            src = fnKind;
                            syncStatus = "manual";
                        }
                    }
                    else if (ambiguousEnd)
                    {
                        if (durSec.HasValue)
                        {
                            double errStartNamed = Math.Abs((fi.LastWriteTimeUtc - fnUtc.AddSeconds(durSec.Value)).TotalSeconds);
                            double errEndNamed = Math.Abs((fi.LastWriteTimeUtc - fnUtc).TotalSeconds);
                            estStartUtc = (errEndNamed + 3.0 < errStartNamed) ? fnUtc.AddSeconds(-durSec.Value) : fnUtc;
                        }
                        else
                        {
                            estStartUtc = fnUtc;
                        }
                        src = fnKind;
                    }
                    else
                    {
                        estStartUtc = fnUtc;
                        if (durSec.HasValue)
                        {
                            DateTime endBased = fi.LastWriteTimeUtc.AddSeconds(-durSec.Value);
                            if (endBased >= fnUtc.AddSeconds(-2.0) && endBased <= fnUtc.AddSeconds(15.0))
                            {
                                estStartUtc = endBased;
                            }
                        }
                        else if (fi.CreationTimeUtc >= fnUtc.AddSeconds(-0.5) && fi.CreationTimeUtc <= fnUtc.AddSeconds(2.0) &&
                                 (fi.LastWriteTimeUtc - fi.CreationTimeUtc).TotalSeconds >= 5.0)
                        {
                            estStartUtc = fi.CreationTimeUtc;
                        }
                        src = fnKind;
                        if (fi.LastWriteTimeUtc < startUtc.AddSeconds(-30.0))
                        {
                            continue;
                        }
                    }
                }
                else
                {
                    DateTime mtimeUtc = fi.LastWriteTimeUtc;
                    if (cMeta != null && cMeta.CreationTimeUtc.HasValue)
                    {
                        DateTime cUtc = cMeta.CreationTimeUtc.Value;
                        if (Math.Abs((startUtc - cUtc).TotalSeconds) <= maxLeadSec && (cUtc - endUtc).TotalSeconds <= 120.0)
                        {
                            estStartUtc = cUtc;
                            src = "container_meta";
                        }
                        else if (durSec.HasValue && Math.Abs((startUtc - cUtc.AddSeconds(-durSec.Value)).TotalSeconds) <= maxLeadSec)
                        {
                            estStartUtc = cUtc.AddSeconds(-durSec.Value);
                            src = "container_meta_end";
                        }
                        else
                        {
                            if (mtimeUtc < startUtc.AddSeconds(-60.0) || mtimeUtc > endUtc.AddSeconds(900.0)) continue;
                            estStartUtc = durSec.HasValue ? mtimeUtc.AddSeconds(-durSec.Value) : startUtc;
                            src = "mtime";
                            syncStatus = durSec.HasValue ? "presynced" : "manual";
                        }
                    }
                    else
                    {
                        // ShadowPlay / generic fallback: use mtime - durationSec when available (never blind 0ms if duration known)
                        if (mtimeUtc < startUtc.AddSeconds(-60.0) || mtimeUtc > endUtc.AddSeconds(900.0)) continue;
                        estStartUtc = durSec.HasValue ? mtimeUtc.AddSeconds(-durSec.Value) : startUtc;
                        src = "mtime";
                        syncStatus = durSec.HasValue ? "presynced" : "manual";
                    }
                }

                double deltaSec = (startUtc - estStartUtc).TotalSeconds;
                if (deltaSec < -maxLagSec || deltaSec > maxLeadSec) continue;
                if (durSec.HasValue)
                {
                    DateTime estEndUtc = estStartUtc.AddSeconds(durSec.Value);
                    if (estEndUtc < startUtc.AddSeconds(-30.0) || estStartUtc > endUtc.AddSeconds(120.0)) continue;
                }
                else if (string.Equals(src, "obs_filename", StringComparison.Ordinal))
                {
                    if (fi.LastWriteTimeUtc < startUtc.AddSeconds(-30.0) || estStartUtc > endUtc.AddSeconds(120.0)) continue;
                }

                matches.Add(new ObsVideoMatch
                {
                    FilePath = fi.FullName,
                    FileName = fi.Name,
                    SizeBytes = fi.Length,
                    EstimatedStartUtc = estStartUtc,
                    EstimatedOffsetMs = (long)Math.Round((startUtc - estStartUtc).TotalMilliseconds),
                    DurationSec = durSec,
                    SyncStatus = syncStatus,
                    MatchSource = src
                });
            }

            matches.Sort((a, b) =>
            {
                int cmp = a.EstimatedStartUtc.CompareTo(b.EstimatedStartUtc);
                return cmp != 0 ? cmp : string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase);
            });
            return matches;
        }

        public static string ResolveDefaultSessionsRoot(FlightLogEntry entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.FilePath)) return string.Empty;
            string replayDir = Path.GetDirectoryName(Path.GetFullPath(entry.FilePath)) ?? ".";
            DirectoryInfo parent = Directory.GetParent(replayDir);
            return Path.Combine(parent != null ? parent.FullName : replayDir, "sessions");
        }

        public static bool CanHardLinkBetween(string sourceFilePath, string targetDir)
        {
            if (string.IsNullOrWhiteSpace(sourceFilePath) || string.IsNullOrWhiteSpace(targetDir)) return false;
            try
            {
                string srcRoot = Path.GetPathRoot(Path.GetFullPath(sourceFilePath));
                string dstRoot = Path.GetPathRoot(Path.GetFullPath(targetDir));
                if (string.IsNullOrEmpty(srcRoot) || !string.Equals(srcRoot, dstRoot, StringComparison.OrdinalIgnoreCase))
                    return false;
                DriveInfo di = new DriveInfo(srcRoot);
                return di.IsReady && string.Equals(di.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryHardLinkOrCopy(string srcPath, string dstPath, out bool hardLinked)
        {
            hardLinked = false;
            try
            {
                if (File.Exists(dstPath)) File.Delete(dstPath);
                if (CanHardLinkBetween(srcPath, Path.GetDirectoryName(dstPath) ?? "."))
                {
                    if (CreateHardLink(dstPath, srcPath, IntPtr.Zero))
                    {
                        hardLinked = true;
                        return true;
                    }
                }
            }
            catch
            {
            }
            File.Copy(srcPath, dstPath, true);
            return true;
        }

        public static SessionFolderBuildResult CreateSessionFolder(
            FlightLogEntry entry,
            string obsVideoFolder,
            string targetRootDir,
            string playerAlias)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.FilePath) || !File.Exists(entry.FilePath))
            {
                return new SessionFolderBuildResult { Success = false, Error = "Replay file not found." };
            }

            try
            {
                string replayBaseName = SanitizeBasename(Path.GetFileName(entry.FilePath));
                if (string.IsNullOrEmpty(replayBaseName))
                {
                    return new SessionFolderBuildResult { Success = false, Error = "Invalid replay filename." };
                }

                string slug = BuildFolderSlug(entry);
                string rootDir = targetRootDir;
                if (string.IsNullOrWhiteSpace(rootDir))
                {
                    rootDir = ResolveDefaultSessionsRoot(entry);
                }
                Directory.CreateDirectory(rootDir);

                List<ObsVideoMatch> matches = FindMatchingVideos(entry, obsVideoFolder);
                string folderPath = Path.Combine(rootDir, slug);
                string manifestName = slug + ".apsil-session.json";
                string manifestPath = Path.Combine(folderPath, manifestName);

                // Reuse existing folder if same replay + matched videos are already present (avoid multi-GB duplicate copies!)
                if (Directory.Exists(folderPath))
                {
                    string existingReplay = Path.Combine(folderPath, replayBaseName);
                    FileInfo srcRepInfo = new FileInfo(entry.FilePath);
                    bool sameReplay = File.Exists(existingReplay) && new FileInfo(existingReplay).Length == srcRepInfo.Length;
                    bool sameVideos = true;
                    for (int mi = 0; mi < matches.Count; mi++)
                    {
                        string vName = SanitizeBasename(matches[mi].FileName);
                        if (string.IsNullOrEmpty(vName)) continue;
                        string exVid = Path.Combine(folderPath, vName);
                        if (!File.Exists(exVid) || new FileInfo(exVid).Length != matches[mi].SizeBytes)
                        {
                            sameVideos = false;
                            break;
                        }
                    }
                    if (sameReplay && sameVideos && File.Exists(manifestPath))
                    {
                        return new SessionFolderBuildResult
                        {
                            Success = true,
                            ReusedExisting = true,
                            FolderPath = folderPath,
                            ManifestPath = manifestPath,
                            ReplayFileName = replayBaseName,
                            VideoFileName = matches.Count > 0 ? SanitizeBasename(matches[0].FileName) : null,
                            VideoCount = matches.Count,
                            VideoOffsetMs = matches.Count > 0 ? (long?)matches[0].EstimatedOffsetMs : null
                        };
                    }
                    if (!sameReplay)
                    {
                        folderPath = Path.Combine(rootDir, slug + "_" + DateTime.UtcNow.ToString("HHmmss", CultureInfo.InvariantCulture));
                        manifestPath = Path.Combine(folderPath, manifestName);
                    }
                }
                Directory.CreateDirectory(folderPath);

                string destReplayPath = Path.Combine(folderPath, replayBaseName);
                if (!File.Exists(destReplayPath) || new FileInfo(destReplayPath).Length != new FileInfo(entry.FilePath).Length)
                {
                    File.Copy(entry.FilePath, destReplayPath, true);
                }

                string firstVideoBaseName = null;
                long? firstVideoOffsetMs = null;
                int hardLinkedCount = 0;
                long copiedVideoBytes = 0;
                List<object> clipList = new List<object>();
                for (int mi = 0; mi < matches.Count; mi++)
                {
                    ObsVideoMatch m = matches[mi];
                    if (m == null || string.IsNullOrWhiteSpace(m.FilePath) || !File.Exists(m.FilePath)) continue;
                    string vName = SanitizeBasename(m.FileName);
                    if (string.IsNullOrEmpty(vName)) continue;
                    string destVideoPath = Path.Combine(folderPath, vName);
                    if (!File.Exists(destVideoPath) || new FileInfo(destVideoPath).Length != m.SizeBytes)
                    {
                        bool linked;
                        TryHardLinkOrCopy(m.FilePath, destVideoPath, out linked);
                        if (linked) hardLinkedCount++;
                        else copiedVideoBytes += Math.Max(0L, m.SizeBytes);
                    }
                    if (firstVideoBaseName == null)
                    {
                        firstVideoBaseName = vName;
                        firstVideoOffsetMs = m.EstimatedOffsetMs;
                    }
                    Dictionary<string, object> clipObj = new Dictionary<string, object>(9, StringComparer.Ordinal);
                    clipObj["id"] = "vc_" + (clipList.Count + 1).ToString(CultureInfo.InvariantCulture);
                    clipObj["filename"] = vName;
                    clipObj["sizeBytes"] = m.SizeBytes;
                    clipObj["durationSec"] = m.DurationSec.HasValue ? (object)Math.Round(m.DurationSec.Value, 3) : null;
                    clipObj["offsetMs"] = m.EstimatedOffsetMs;
                    clipObj["sourceRatio"] = null;
                    clipObj["cropMode"] = "fit";
                    clipObj["syncStatus"] = string.IsNullOrEmpty(m.SyncStatus) ? "presynced" : m.SyncStatus;
                    clipObj["matchSource"] = m.MatchSource;
                    clipList.Add(clipObj);
                }

                string safeAlias = OutputConfig.SanitizePlayerAlias(playerAlias);
                string sessionTitle = FlightLogIndex.SanitizeUserText(entry.DisplayTitle, 48);
                if (string.IsNullOrEmpty(sessionTitle)) sessionTitle = slug;

                Dictionary<string, object> playerObj = new Dictionary<string, object>(10, StringComparer.Ordinal);
                playerObj["id"] = "p1";
                playerObj["name"] = safeAlias;
                playerObj["filename"] = replayBaseName;
                playerObj["team"] = "ally";
                playerObj["visible"] = true;
                playerObj["timeOffsetMs"] = 0;
                playerObj["headTrackerActive"] = false;
                playerObj["sourceFormat"] = replayBaseName.EndsWith(".apreplay", StringComparison.OrdinalIgnoreCase) ? "apreplay" : "jsonl";
                if (clipList.Count > 0) playerObj["videoClips"] = clipList;

                Dictionary<string, object> settingsObj = new Dictionary<string, object>(6, StringComparer.Ordinal);
                settingsObj["experienceMode"] = "debrief";
                settingsObj["videoLayout"] = "split";
                settingsObj["videoPipCorner"] = "br";
                settingsObj["videoPipSize"] = "sm";
                settingsObj["videoCropMode"] = "fit";
                settingsObj["videoHudOverlay"] = true;

                Dictionary<string, object> manifest = new Dictionary<string, object>(9, StringComparer.Ordinal);
                manifest["schema"] = "apsil_session/1";
                manifest["exportedAtUtc"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                manifest["viewerVersion"] = AppInfo.Version;
                manifest["sessionName"] = sessionTitle;
                manifest["activePlayerId"] = "p1";
                manifest["targetPlayerId"] = null;
                manifest["bookmarks"] = new List<object>();
                manifest["settings"] = settingsObj;
                manifest["players"] = new List<object> { playerObj };

                string json = JsonUtil.Serialize(manifest);
                File.WriteAllText(manifestPath, json, new UTF8Encoding(false));

                return new SessionFolderBuildResult
                {
                    Success = true,
                    ReusedExisting = false,
                    FolderPath = folderPath,
                    ManifestPath = manifestPath,
                    ReplayFileName = replayBaseName,
                    VideoFileName = firstVideoBaseName,
                    VideoCount = clipList.Count,
                    HardLinkedVideoCount = hardLinkedCount,
                    CopiedVideoBytes = copiedVideoBytes,
                    VideoOffsetMs = firstVideoOffsetMs
                };
            }
            catch (Exception ex)
            {
                return new SessionFolderBuildResult
                {
                    Success = false,
                    Error = SecretRedactor.SafeErrorMessage(ex)
                };
            }
        }

        public static string SanitizeBasename(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string name = Path.GetFileName(raw.Trim());
            if (string.IsNullOrEmpty(name)) return string.Empty;
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c == ':' || c == '\\' || c == '/' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|' || c < 0x20)
                    continue;
                sb.Append(c);
            }
            string clean = sb.ToString().Replace("..", string.Empty).Trim();
            return clean.Length > 255 ? clean.Substring(0, 255) : clean;
        }

        private static string BuildFolderSlug(FlightLogEntry entry)
        {
            string raw = !string.IsNullOrWhiteSpace(entry.CustomTitle)
                ? entry.CustomTitle
                : Path.GetFileNameWithoutExtension(entry.FileName ?? entry.SessionId ?? "apsil_session");
            StringBuilder sb = new StringBuilder(48);
            bool prevUnderscore = false;
            for (int i = 0; i < raw.Length && sb.Length < 44; i++)
            {
                char c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-')
                {
                    sb.Append(c);
                    prevUnderscore = false;
                }
                else if (!prevUnderscore && sb.Length > 0)
                {
                    sb.Append('_');
                    prevUnderscore = true;
                }
            }
            string slug = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(slug) ? "apsil_session" : slug;
        }

        private static bool TryParseUtc(string iso, out DateTime utc)
        {
            if (!string.IsNullOrWhiteSpace(iso) &&
                DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc))
            {
                return true;
            }
            utc = DateTime.MinValue;
            return false;
        }
    }
}

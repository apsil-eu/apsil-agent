using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Apsil.Agent.Common
{
    public sealed class FlightLogEvent
    {
        public double RelSec { get; set; }
        public double? EndRelSec { get; set; }
        /// <summary>Event kind: "combat", "death", "bookmark", or "transition".</summary>
        public string Kind { get; set; }
        public string Label { get; set; }
        public string Detail { get; set; }
        public bool IsManualBookmark { get; set; }

        public FlightLogEvent()
        {
            Kind = "transition";
            Label = string.Empty;
            Detail = string.Empty;
        }
    }

    public sealed class FlightLogEntry
    {
        public string SessionId { get; set; }
        public string FileName { get; set; }
        public string FilePath { get; set; }
        public string RecordedUtc { get; set; }
        public string EndUtc { get; set; }
        public string Mode { get; set; }
        public string Title { get; set; }
        public string CustomTitle { get; set; }
        public string Note { get; set; }
        public string ShipCode { get; set; }
        public List<string> ShipsUsed { get; set; }
        public string Location { get; set; }
        public double DurationSec { get; set; }
        public long SizeBytes { get; set; }
        public double OcrPct { get; set; }
        public bool HasCombat { get; set; }
        public int DeathCount { get; set; }
        public int RaceLapCount { get; set; }
        public double? RaceBestLapSec { get; set; }
        public bool IsFavorite { get; set; }
        public int FrameCount { get; set; }
        public List<FlightLogEvent> Events { get; set; }

        public string DisplayTitle
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(CustomTitle)) return CustomTitle.Trim();
                if (!string.IsNullOrWhiteSpace(Title)) return Title.Trim();
                return FileName ?? string.Empty;
            }
        }

        public FlightLogEntry()
        {
            SessionId = string.Empty;
            FileName = string.Empty;
            FilePath = string.Empty;
            RecordedUtc = string.Empty;
            EndUtc = string.Empty;
            Mode = "PU";
            Title = string.Empty;
            CustomTitle = string.Empty;
            Note = string.Empty;
            ShipCode = string.Empty;
            ShipsUsed = new List<string>();
            Location = string.Empty;
            Events = new List<FlightLogEvent>();
        }
    }

    /// <summary>
    /// Local replay catalog persisted at &lt;OutputDir&gt;\flightlog.index.json strictly OUTSIDE .apreplay files.
    /// Zero private mission/aUEC/crime_stat fields collected (D4 freeze). Never read by OcrShareExporter or Live.
    /// </summary>
    public sealed partial class FlightLogIndex
    {
        public const string IndexFileName = "flightlog.index.json";
        public const int CurrentSchemaVersion = 3;
        public const int CurrentIndexRevision = 2;
        public const string CurrentSchemaName = "apsil_flightlog/3";
        public const int MaxEventsPerEntry = 120;
        public const int MaxCustomTitleLength = 80;
        public const int MaxNoteLength = 240;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly List<FlightLogEntry> _entries = new List<FlightLogEntry>();
        private int _schemaVersion = CurrentSchemaVersion;
        private int _indexRevision = CurrentIndexRevision;

        public IList<FlightLogEntry> Entries => _entries;
        public int LoadedSchemaVersion => _schemaVersion;
        public int LoadedIndexRevision => _indexRevision;

        public long TotalSizeBytes
        {
            get
            {
                long total = 0;
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i] != null && _entries[i].SizeBytes > 0) total += _entries[i].SizeBytes;
                }
                return total;
            }
        }

        public static string GetIndexPath(string outputDir)
        {
            string dir = string.IsNullOrWhiteSpace(outputDir) ? "." : outputDir;
            return Path.Combine(dir, IndexFileName);
        }

        public static FlightLogIndex LoadOrEmpty(string outputDir)
        {
            FlightLogIndex idx = new FlightLogIndex();
            try
            {
                string path = GetIndexPath(outputDir);
                if (!File.Exists(path)) return idx;
                string raw = File.ReadAllText(path, Utf8NoBom);
                if (string.IsNullOrWhiteSpace(raw)) return idx;
                Dictionary<string, object> root = JsonUtil.ParseObject(raw);
                if (root == null) return idx;
                string schema = GetStr(root, "schema");
                if (string.Equals(schema, CurrentSchemaName, StringComparison.Ordinal)) idx._schemaVersion = 3;
                else if (string.Equals(schema, "apsil_flightlog/2", StringComparison.Ordinal)) idx._schemaVersion = 2;
                else idx._schemaVersion = 1;
                idx._indexRevision = (int)GetLng(root, "index_rev");

                if (root.TryGetValue("entries", out object listObj) && listObj is IList<object> arr)
                {
                    for (int i = 0; i < arr.Count; i++)
                    {
                        if (arr[i] is Dictionary<string, object> o)
                        {
                            FlightLogEntry e = ReadEntry(o);
                            if (!string.IsNullOrEmpty(e.SessionId)) idx._entries.Add(e);
                        }
                    }
                }
            }
            catch { }
            return idx;
        }

        public void Save(string outputDir)
        {
            string dir = string.IsNullOrWhiteSpace(outputDir) ? "." : outputDir;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string target = GetIndexPath(dir);
            string tmp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";

            List<object> serialized = new List<object>(_entries.Count);
            for (int i = 0; i < _entries.Count; i++)
            {
                serialized.Add(WriteEntry(_entries[i]));
            }
            _schemaVersion = CurrentSchemaVersion;
            _indexRevision = CurrentIndexRevision;
            Dictionary<string, object> root = new Dictionary<string, object>(3, StringComparer.Ordinal)
            {
                ["schema"] = CurrentSchemaName,
                ["index_rev"] = CurrentIndexRevision,
                ["entries"] = serialized
            };
            try
            {
                File.WriteAllText(tmp, JsonUtil.Serialize(root, 4096), Utf8NoBom);
                if (File.Exists(target)) File.Replace(tmp, target, null);
                else File.Move(tmp, target);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        public bool SyncDirectory(string outputDir)
        {
            if (string.IsNullOrWhiteSpace(outputDir) || !Directory.Exists(outputDir)) return false;
            bool changed = false;
            bool forceReindex = _schemaVersion < CurrentSchemaVersion || _indexRevision < CurrentIndexRevision;

            Dictionary<string, FlightLogEntry> byFileName = new Dictionary<string, FlightLogEntry>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _entries.Count; i++)
            {
                FlightLogEntry e = _entries[i];
                string key = !string.IsNullOrEmpty(e.FileName) ? e.FileName : (!string.IsNullOrEmpty(e.FilePath) ? Path.GetFileName(e.FilePath) : string.Empty);
                if (!string.IsNullOrEmpty(key)) byFileName[key] = e;
            }

            List<string> files = new List<string>();
            try
            {
                files.AddRange(Directory.GetFiles(outputDir, "*.apreplay", SearchOption.TopDirectoryOnly));
            }
            catch { return false; }

            HashSet<string> present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Count; i++)
            {
                string f = files[i];
                string name = Path.GetFileName(f);
                if (name.EndsWith(".share.apreplay", StringComparison.OrdinalIgnoreCase)) continue;
                present.Add(name);
                long size = 0;
                try { size = new FileInfo(f).Length; } catch { continue; }
                if (byFileName.TryGetValue(name, out FlightLogEntry existing) && !forceReindex && existing.SizeBytes == size)
                {
                    existing.FilePath = f;
                    continue;
                }
                FlightLogEntry indexed = IndexReplayFile(f);
                if (indexed == null) continue;
                if (existing != null)
                {
                    indexed.IsFavorite = existing.IsFavorite;
                    indexed.CustomTitle = SanitizeUserText(existing.CustomTitle, MaxCustomTitleLength);
                    indexed.Note = SanitizeUserText(existing.Note, MaxNoteLength);
                    _entries.Remove(existing);
                }
                _entries.Add(indexed);
                changed = true;
            }

            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                string nm = string.IsNullOrEmpty(_entries[i].FileName) ? Path.GetFileName(_entries[i].FilePath ?? string.Empty) : _entries[i].FileName;
                if (!string.IsNullOrEmpty(nm) && !present.Contains(nm))
                {
                    _entries.RemoveAt(i);
                    changed = true;
                }
            }

            if (forceReindex)
            {
                _schemaVersion = CurrentSchemaVersion;
                _indexRevision = CurrentIndexRevision;
                changed = true;
            }

            _entries.Sort((a, b) => string.CompareOrdinal(b.RecordedUtc ?? string.Empty, a.RecordedUtc ?? string.Empty));
            if (changed)
            {
                try { Save(outputDir); } catch { }
            }
            return changed;
        }

        public bool ToggleFavorite(string sessionId, string outputDir)
        {
            if (string.IsNullOrEmpty(sessionId)) return false;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
                {
                    _entries[i].IsFavorite = !_entries[i].IsFavorite;
                    try { Save(outputDir); } catch { }
                    return _entries[i].IsFavorite;
                }
            }
            return false;
        }

        public bool UpdateEntryMetadata(string sessionId, string customTitle, string note, string outputDir)
        {
            if (string.IsNullOrEmpty(sessionId)) return false;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
                {
                    _entries[i].CustomTitle = SanitizeUserText(customTitle, MaxCustomTitleLength);
                    _entries[i].Note = SanitizeUserText(note, MaxNoteLength);
                    if (!string.IsNullOrWhiteSpace(outputDir))
                    {
                        try { Save(outputDir); } catch { }
                    }
                    return true;
                }
            }
            return false;
        }

        public List<FlightLogEntry> Query(string search, string modeFilter, bool combatOnly, bool favoritesOnly, string sortBy)
        {
            string q = (search ?? string.Empty).Trim().ToLowerInvariant();
            string mf = (modeFilter ?? "ALL").Trim().ToUpperInvariant();
            List<FlightLogEntry> res = new List<FlightLogEntry>(_entries.Count);

            for (int i = 0; i < _entries.Count; i++)
            {
                FlightLogEntry e = _entries[i];
                if (favoritesOnly && !e.IsFavorite) continue;
                if (combatOnly && !e.HasCombat) continue;
                if (mf != "ALL" && !string.Equals(e.Mode, mf, StringComparison.OrdinalIgnoreCase)) continue;
                if (q.Length > 0)
                {
                    bool hit = ContainsCi(e.CustomTitle, q) || ContainsCi(e.Title, q) ||
                               ContainsCi(e.Note, q) || ContainsCi(e.Location, q) ||
                               ContainsCi(e.ShipCode, q) || ContainsCi(e.SessionId, q) ||
                               ContainsCi(e.FileName, q) || ContainsInListCi(e.ShipsUsed, q);
                    if (!hit) continue;
                }
                res.Add(e);
            }

            string sb = (sortBy ?? "recent").Trim().ToLowerInvariant();
            if (sb == "duration") res.Sort((a, b) => b.DurationSec.CompareTo(a.DurationSec));
            else if (sb == "size") res.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));
            else res.Sort((a, b) => string.CompareOrdinal(b.RecordedUtc ?? string.Empty, a.RecordedUtc ?? string.Empty));
            return res;
        }

        public FlightLogEntry GetLatest()
        {
            if (_entries.Count == 0) return null;
            FlightLogEntry best = _entries[0];
            for (int i = 1; i < _entries.Count; i++)
            {
                if (string.CompareOrdinal(_entries[i].RecordedUtc ?? string.Empty, best.RecordedUtc ?? string.Empty) > 0)
                    best = _entries[i];
            }
            return best;
        }

        public static string SanitizeUserText(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw) || maxLen <= 0) return string.Empty;
            string s = raw.Trim();
            StringBuilder sb = new StringBuilder(Math.Min(s.Length, maxLen));
            bool prevWs = false;
            for (int i = 0; i < s.Length && sb.Length < maxLen; i++)
            {
                char c = s[i];
                if (c < 0x20 || c == 0x7F || c == '\u200E' || c == '\u200F' ||
                    (c >= '\u202A' && c <= '\u202E') || (c >= '\u2066' && c <= '\u2069'))
                {
                    if ((c == '\r' || c == '\n' || c == '\t') && !prevWs && sb.Length > 0)
                    {
                        sb.Append(' ');
                        prevWs = true;
                    }
                    continue;
                }
                if (c == ' ')
                {
                    if (!prevWs) { sb.Append(' '); prevWs = true; }
                }
                else
                {
                    sb.Append(c);
                    prevWs = false;
                }
            }
            return sb.ToString().Trim();
        }

        private static bool ContainsCi(string src, string lowerNeedle) =>
            !string.IsNullOrEmpty(src) && src.ToLowerInvariant().Contains(lowerNeedle);

        private static bool ContainsInListCi(List<string> list, string lowerNeedle)
        {
            if (list == null || list.Count == 0) return false;
            for (int i = 0; i < list.Count; i++)
                if (ContainsCi(list[i], lowerNeedle)) return true;
            return false;
        }

        private static Dictionary<string, object> WriteEntry(FlightLogEntry e)
        {
            List<object> evs = new List<object>(e.Events != null ? e.Events.Count : 0);
            if (e.Events != null)
            {
                for (int i = 0; i < e.Events.Count; i++)
                {
                    FlightLogEvent ev = e.Events[i];
                    Dictionary<string, object> eo = new Dictionary<string, object>(6, StringComparer.Ordinal)
                    {
                        ["rel_sec"] = Math.Round(ev.RelSec, 2),
                        ["kind"] = ev.Kind ?? "transition",
                        ["label"] = ev.Label ?? string.Empty,
                        ["detail"] = ev.Detail ?? string.Empty
                    };
                    if (ev.EndRelSec.HasValue && ev.EndRelSec.Value > ev.RelSec)
                        eo["end_rel_sec"] = Math.Round(ev.EndRelSec.Value, 2);
                    if (ev.IsManualBookmark)
                        eo["manual_bm"] = true;
                    evs.Add(eo);
                }
            }
            List<object> ships = new List<object>(e.ShipsUsed != null ? e.ShipsUsed.Count : 0);
            if (e.ShipsUsed != null)
            {
                for (int i = 0; i < e.ShipsUsed.Count; i++)
                    if (!string.IsNullOrWhiteSpace(e.ShipsUsed[i])) ships.Add(e.ShipsUsed[i]);
            }

            Dictionary<string, object> d = new Dictionary<string, object>(22, StringComparer.Ordinal)
            {
                ["session_id"] = e.SessionId ?? string.Empty,
                ["file_name"] = e.FileName ?? string.Empty,
                ["file_path"] = e.FilePath ?? string.Empty,
                ["recorded_utc"] = e.RecordedUtc ?? string.Empty,
                ["end_utc"] = e.EndUtc ?? string.Empty,
                ["mode"] = e.Mode ?? "PU",
                ["title"] = e.Title ?? string.Empty,
                ["ship_code"] = e.ShipCode ?? string.Empty,
                ["ships_used"] = ships,
                ["location"] = e.Location ?? string.Empty,
                ["duration_sec"] = Math.Round(e.DurationSec, 2),
                ["size_bytes"] = e.SizeBytes,
                ["ocr_pct"] = Math.Round(e.OcrPct, 1),
                ["has_combat"] = e.HasCombat,
                ["death_count"] = e.DeathCount,
                ["is_favorite"] = e.IsFavorite,
                ["frame_count"] = e.FrameCount,
                ["events"] = evs
            };
            if (!string.IsNullOrWhiteSpace(e.CustomTitle)) d["custom_title"] = e.CustomTitle;
            if (!string.IsNullOrWhiteSpace(e.Note)) d["note"] = e.Note;
            if (e.RaceLapCount > 0) d["race_lap_count"] = e.RaceLapCount;
            if (e.RaceBestLapSec.HasValue && e.RaceBestLapSec.Value > 0.0) d["race_best_lap_sec"] = Math.Round(e.RaceBestLapSec.Value, 2);
            return d;
        }

        private static FlightLogEntry ReadEntry(Dictionary<string, object> o)
        {
            FlightLogEntry e = new FlightLogEntry
            {
                SessionId = GetStr(o, "session_id"),
                FileName = GetStr(o, "file_name"),
                FilePath = GetStr(o, "file_path"),
                RecordedUtc = GetStr(o, "recorded_utc"),
                EndUtc = GetStr(o, "end_utc"),
                Mode = GetStr(o, "mode", "PU"),
                Title = GetStr(o, "title"),
                CustomTitle = SanitizeUserText(GetStr(o, "custom_title"), MaxCustomTitleLength),
                Note = SanitizeUserText(GetStr(o, "note"), MaxNoteLength),
                ShipCode = GetStr(o, "ship_code"),
                Location = GetStr(o, "location"),
                DurationSec = GetDbl(o, "duration_sec"),
                SizeBytes = GetLng(o, "size_bytes"),
                OcrPct = GetDbl(o, "ocr_pct"),
                HasCombat = GetBool(o, "has_combat"),
                DeathCount = (int)GetLng(o, "death_count"),
                RaceLapCount = (int)GetLng(o, "race_lap_count"),
                IsFavorite = GetBool(o, "is_favorite"),
                FrameCount = (int)GetLng(o, "frame_count")
            };
            double bestLap = GetDbl(o, "race_best_lap_sec");
            if (bestLap > 0.0) e.RaceBestLapSec = bestLap;

            if (o.TryGetValue("ships_used", out object shObj) && shObj is IList<object> sArr)
            {
                for (int i = 0; i < sArr.Count; i++)
                {
                    if (sArr[i] is string sn && !string.IsNullOrWhiteSpace(sn))
                        e.ShipsUsed.Add(sn.Trim());
                }
            }
            if (e.ShipsUsed.Count == 0 && !string.IsNullOrWhiteSpace(e.ShipCode))
            {
                string cleaned = CleanShipDisplayName(e.ShipCode);
                if (!string.IsNullOrEmpty(cleaned)) e.ShipsUsed.Add(cleaned);
            }

            if (o.TryGetValue("events", out object evObj) && evObj is IList<object> arr)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i] is Dictionary<string, object> eo)
                    {
                        double rel = GetDbl(eo, "rel_sec");
                        double endRel = GetDbl(eo, "end_rel_sec");
                        string detail = GetStr(eo, "detail");
                        bool manualBm = GetBool(eo, "manual_bm") ||
                            string.Equals(detail, "USER_BOOKMARK", StringComparison.OrdinalIgnoreCase) ||
                            detail.StartsWith("BOOKMARK:", StringComparison.OrdinalIgnoreCase);
                        e.Events.Add(new FlightLogEvent
                        {
                            RelSec = rel,
                            EndRelSec = endRel > rel ? (double?)endRel : null,
                            Kind = GetStr(eo, "kind", "transition"),
                            Label = GetStr(eo, "label"),
                            Detail = detail,
                            IsManualBookmark = manualBm
                        });
                    }
                }
            }
            return e;
        }

        private static string GetStr(Dictionary<string, object> o, string k, string def = "") =>
            o.TryGetValue(k, out object v) && v is string s ? s : def;
        private static bool GetBool(Dictionary<string, object> o, string k) =>
            o.TryGetValue(k, out object v) && JsonUtil.TryGetBool(v, out bool b) && b;
        private static long GetLng(Dictionary<string, object> o, string k) =>
            o.TryGetValue(k, out object v) && JsonUtil.TryGetLong(v, out long l) ? l : 0L;
        private static double GetDbl(Dictionary<string, object> o, string k) =>
            o.TryGetValue(k, out object v) && JsonUtil.TryGetDouble(v, out double d) ? d : 0.0;
    }
}

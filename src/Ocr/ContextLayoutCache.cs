using System;
using System.Collections.Generic;

namespace Apsil.Agent.Ocr
{
    /// <summary>
    /// Immutable value-type cache key for r_DisplayInfo row geometry across game contexts.
    /// String fields are normalized (null/whitespace -> empty) and compared case-insensitively.
    /// </summary>
    public readonly struct ContextLayoutKey : IEquatable<ContextLayoutKey>
    {
        public readonly int ImgW;
        public readonly int ImgH;
        public readonly string GameMode;
        public readonly string Locomotion;
        public readonly bool HasPlanetBlock;

        public ContextLayoutKey(int imgW, int imgH, string gameMode, string locomotion, bool hasPlanetBlock)
        {
            ImgW = imgW;
            ImgH = imgH;
            GameMode = NormalizeToken(gameMode);
            Locomotion = NormalizeToken(locomotion);
            HasPlanetBlock = hasPlanetBlock;
        }

        public static string NormalizeToken(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        }

        public bool Equals(ContextLayoutKey other)
        {
            return ImgW == other.ImgW &&
                   ImgH == other.ImgH &&
                   HasPlanetBlock == other.HasPlanetBlock &&
                   StringComparer.OrdinalIgnoreCase.Equals(GameMode ?? string.Empty, other.GameMode ?? string.Empty) &&
                   StringComparer.OrdinalIgnoreCase.Equals(Locomotion ?? string.Empty, other.Locomotion ?? string.Empty);
        }

        public override bool Equals(object obj)
        {
            return obj is ContextLayoutKey && Equals((ContextLayoutKey)obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + ImgW;
                hash = hash * 31 + ImgH;
                hash = hash * 31 + (HasPlanetBlock ? 1 : 0);
                hash = hash * 31 + StringComparer.OrdinalIgnoreCase.GetHashCode(GameMode ?? string.Empty);
                hash = hash * 31 + StringComparer.OrdinalIgnoreCase.GetHashCode(Locomotion ?? string.Empty);
                return hash;
            }
        }

        public static bool operator ==(ContextLayoutKey left, ContextLayoutKey right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(ContextLayoutKey left, ContextLayoutKey right)
        {
            return !left.Equals(right);
        }

        public override string ToString()
        {
            return string.Format(
                "{0}x{1}|mode={2}|loco={3}|planet={4}",
                ImgW,
                ImgH,
                GameMode ?? string.Empty,
                Locomotion ?? string.Empty,
                HasPlanetBlock ? "1" : "0");
        }
    }

    /// <summary>
    /// Cached row indices, per-row horizontal crop windows, and grid metrics for a context key.
    /// </summary>
    public sealed class ContextLayoutEntry
    {
        public int ImgW { get; set; }
        public int ImgH { get; set; }
        public int RowCount { get; set; }
        public int ShipZoneRowIdx { get; set; }
        public int PlanetZoneRowIdx { get; set; }
        public int SolarOrRootRowIdx { get; set; }
        public int CamPosRowIdx { get; set; }
        public int RadiusRowIdx { get; set; }
        public int ClientRowIdx { get; set; }
        public int CamDirRowIdx { get; set; }
        public int[] RowCropStartX { get; set; }
        public int[] RowCropEndX { get; set; }
        public double Pitch { get; set; }
        public string CachedClientLine { get; set; }
        public string CachedLocationLine { get; set; }
        public string CachedPlanetLine { get; set; }
        public int AnchorMinLeftPx { get; set; }
        public double AnchorMaxBottomY { get; set; }
        public bool HasBottomAnchor { get; set; }
        public bool HasLowestBottomAnchor { get; set; }
        public long LastUpdatedMs { get; set; }

        public ContextLayoutEntry()
        {
            ShipZoneRowIdx = -1;
            PlanetZoneRowIdx = -1;
            SolarOrRootRowIdx = -1;
            CamPosRowIdx = -1;
            RadiusRowIdx = -1;
            ClientRowIdx = -1;
            CamDirRowIdx = -1;
            AnchorMinLeftPx = -1;
        }

        public bool HasUsableAnchor()
        {
            return RowCount >= 2 &&
                   (CamPosRowIdx >= 0 || PlanetZoneRowIdx >= 0 || SolarOrRootRowIdx >= 0 || RadiusRowIdx >= 0);
        }

        public ContextLayoutEntry Clone()
        {
            ContextLayoutEntry copy = new ContextLayoutEntry();
            copy.ImgW = ImgW;
            copy.ImgH = ImgH;
            copy.RowCount = RowCount;
            copy.ShipZoneRowIdx = ShipZoneRowIdx;
            copy.PlanetZoneRowIdx = PlanetZoneRowIdx;
            copy.SolarOrRootRowIdx = SolarOrRootRowIdx;
            copy.CamPosRowIdx = CamPosRowIdx;
            copy.RadiusRowIdx = RadiusRowIdx;
            copy.ClientRowIdx = ClientRowIdx;
            copy.CamDirRowIdx = CamDirRowIdx;
            copy.RowCropStartX = CloneArray(RowCropStartX);
            copy.RowCropEndX = CloneArray(RowCropEndX);
            copy.Pitch = Pitch;
            copy.CachedClientLine = CachedClientLine;
            copy.CachedLocationLine = CachedLocationLine;
            copy.CachedPlanetLine = CachedPlanetLine;
            copy.AnchorMinLeftPx = AnchorMinLeftPx;
            copy.AnchorMaxBottomY = AnchorMaxBottomY;
            copy.HasBottomAnchor = HasBottomAnchor;
            copy.HasLowestBottomAnchor = HasLowestBottomAnchor;
            copy.LastUpdatedMs = LastUpdatedMs;
            return copy;
        }

        private static int[] CloneArray(int[] source)
        {
            if (source == null) return null;
            int[] dst = new int[source.Length];
            Array.Copy(source, dst, source.Length);
            return dst;
        }
    }

    /// <summary>
    /// Thread-safe bounded cache of learned r_DisplayInfo row layouts keyed by
    /// (ImgW, ImgH, GameMode, Locomotion, HasPlanetBlock) for 0-frame context switches.
    /// </summary>
    public sealed class ContextLayoutCache
    {
        public const int DefaultMaxEntries = 32;

        private readonly object _lock = new object();
        private readonly Dictionary<ContextLayoutKey, ContextLayoutEntry> _entries;
        private readonly int _maxEntries;

        public ContextLayoutCache()
            : this(DefaultMaxEntries)
        {
        }

        public ContextLayoutCache(int maxEntries)
        {
            _maxEntries = maxEntries > 0 ? maxEntries : DefaultMaxEntries;
            _entries = new Dictionary<ContextLayoutKey, ContextLayoutEntry>(_maxEntries);
        }

        public int Count
        {
            get
            {
                lock (_lock)
                {
                    return _entries.Count;
                }
            }
        }

        public bool TryGet(ContextLayoutKey key, out ContextLayoutEntry entry)
        {
            lock (_lock)
            {
                ContextLayoutEntry stored;
                if (_entries.TryGetValue(key, out stored) && stored != null)
                {
                    entry = stored.Clone();
                    return true;
                }
            }
            entry = null;
            return false;
        }

        public bool TryGetLatestForResolution(
            int imgW,
            int imgH,
            out ContextLayoutKey matchedKey,
            out ContextLayoutEntry entry)
        {
            matchedKey = default(ContextLayoutKey);
            entry = null;
            lock (_lock)
            {
                ContextLayoutEntry best = null;
                foreach (KeyValuePair<ContextLayoutKey, ContextLayoutEntry> kv in _entries)
                {
                    if (kv.Key.ImgW != imgW || kv.Key.ImgH != imgH || kv.Value == null) continue;
                    if (best == null || kv.Value.LastUpdatedMs > best.LastUpdatedMs)
                    {
                        best = kv.Value;
                        matchedKey = kv.Key;
                    }
                }
                if (best != null)
                {
                    entry = best.Clone();
                    return true;
                }
            }
            return false;
        }

        public void Set(ContextLayoutKey key, ContextLayoutEntry entry)
        {
            if (entry == null) return;
            ContextLayoutEntry copy = entry.Clone();
            if (copy.ImgW <= 0) copy.ImgW = key.ImgW;
            if (copy.ImgH <= 0) copy.ImgH = key.ImgH;
            if (copy.LastUpdatedMs <= 0) copy.LastUpdatedMs = Environment.TickCount64;

            lock (_lock)
            {
                if (!_entries.ContainsKey(key) && _entries.Count >= _maxEntries)
                {
                    EvictOldestLocked();
                }
                _entries[key] = copy;
            }
        }

        public bool Invalidate(ContextLayoutKey key)
        {
            lock (_lock)
            {
                return _entries.Remove(key);
            }
        }

        public int InvalidateResolution(int imgW, int imgH)
        {
            lock (_lock)
            {
                List<ContextLayoutKey> toRemove = null;
                foreach (ContextLayoutKey key in _entries.Keys)
                {
                    if (key.ImgW == imgW && key.ImgH == imgH)
                    {
                        if (toRemove == null) toRemove = new List<ContextLayoutKey>();
                        toRemove.Add(key);
                    }
                }
                if (toRemove == null) return 0;
                for (int i = 0; i < toRemove.Count; i++)
                {
                    _entries.Remove(toRemove[i]);
                }
                return toRemove.Count;
            }
        }

        public void InvalidateAll()
        {
            lock (_lock)
            {
                _entries.Clear();
            }
        }

        public void Clear()
        {
            InvalidateAll();
        }

        private void EvictOldestLocked()
        {
            bool found = false;
            ContextLayoutKey oldestKey = default(ContextLayoutKey);
            long oldestTs = long.MaxValue;
            foreach (KeyValuePair<ContextLayoutKey, ContextLayoutEntry> kv in _entries)
            {
                long ts = kv.Value != null ? kv.Value.LastUpdatedMs : long.MinValue;
                if (!found || ts < oldestTs)
                {
                    found = true;
                    oldestTs = ts;
                    oldestKey = kv.Key;
                }
            }
            if (found)
            {
                _entries.Remove(oldestKey);
            }
        }
    }
}

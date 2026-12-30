using System;
using System.Collections.Generic;

namespace Apsil.Agent.Pipeline
{
    /// <summary>
    /// Majority-vote consensus stabilizer for quasi-static OCR fields (PlayerName, Planet).
    /// Eliminates single-character OCR confusions (e.g. G/d, 9/3, 0/O) like dreg34220 -> Greg94220.
    /// </summary>
    public sealed class StaticFieldConsensus
    {
        private const int MaxDistinctCandidates = 64;
        private const int PlanetSwitchConfirmThreshold = 3;
        private const int NearLabelSwitchConfirmThreshold = 6;

        private string _lockedGrpcPlayerName;
        private readonly Dictionary<string, int> _playerVotes = new Dictionary<string, int>(StringComparer.Ordinal);
        private int _totalPlayerVotes;

        private readonly Dictionary<string, int> _planetVotes = new Dictionary<string, int>(StringComparer.Ordinal);
        private string _activePlanetConsensus;
        private string _pendingOtherPlanet;
        private int _pendingOtherPlanetCount;

        private readonly Dictionary<string, int> _locationVotes = new Dictionary<string, int>(StringComparer.Ordinal);
        private string _activeLocationConsensus;
        private string _pendingOtherLocation;
        private int _pendingOtherLocationCount;

        public int TotalPlayerVotes { get { return _totalPlayerVotes; } }
        public bool HasLockedGrpcPlayerName { get { return !string.IsNullOrEmpty(_lockedGrpcPlayerName); } }

        public void Reset()
        {
            _lockedGrpcPlayerName = null;
            _playerVotes.Clear();
            _totalPlayerVotes = 0;
            _planetVotes.Clear();
            _activePlanetConsensus = null;
            _pendingOtherPlanet = null;
            _pendingOtherPlanetCount = 0;
            _locationVotes.Clear();
            _activeLocationConsensus = null;
            _pendingOtherLocation = null;
            _pendingOtherLocationCount = 0;
        }

        public void ResetLocationAndPlanet()
        {
            _planetVotes.Clear();
            _activePlanetConsensus = null;
            _pendingOtherPlanet = null;
            _pendingOtherPlanetCount = 0;
            _locationVotes.Clear();
            _activeLocationConsensus = null;
            _pendingOtherLocation = null;
            _pendingOtherLocationCount = 0;
        }

        public string StabilizePlayerName(string ocrName, string grpcName)
        {
            if (!string.IsNullOrWhiteSpace(grpcName))
            {
                _lockedGrpcPlayerName = grpcName.Trim();
                return _lockedGrpcPlayerName;
            }
            if (!string.IsNullOrEmpty(_lockedGrpcPlayerName))
            {
                return _lockedGrpcPlayerName;
            }

            if (!string.IsNullOrWhiteSpace(ocrName))
            {
                string clean = ocrName.Trim();
                if (_totalPlayerVotes < 120)
                {
                    AddVote(_playerVotes, clean);
                    _totalPlayerVotes++;
                }
            }

            return ComputeClusterMajority(_playerVotes);
        }

        public string StabilizePlanet(string ocrPlanet)
        {
            return StabilizeLabel(
                ocrPlanet,
                _planetVotes,
                ref _activePlanetConsensus,
                ref _pendingOtherPlanet,
                ref _pendingOtherPlanetCount);
        }

        public string StabilizeCurrentLocation(string ocrLocation)
        {
            return StabilizeLabel(
                ocrLocation,
                _locationVotes,
                ref _activeLocationConsensus,
                ref _pendingOtherLocation,
                ref _pendingOtherLocationCount);
        }

        private static string StabilizeLabel(
            string rawValue,
            Dictionary<string, int> votes,
            ref string activeConsensus,
            ref string pendingOther,
            ref int pendingOtherCount)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                return activeConsensus;
            }

            string clean = rawValue.Trim();
            if (!string.IsNullOrEmpty(activeConsensus))
            {
                int dist = EditDistance(activeConsensus, clean);
                if (dist > 4)
                {
                    if (pendingOther != null && EditDistance(pendingOther, clean) <= 3)
                    {
                        pendingOtherCount++;
                    }
                    else
                    {
                        pendingOther = clean;
                        pendingOtherCount = 1;
                    }
                    if (pendingOtherCount < PlanetSwitchConfirmThreshold)
                    {
                        return activeConsensus;
                    }
                    votes.Clear();
                    pendingOther = null;
                    pendingOtherCount = 0;
                }
                else if (dist >= 1)
                {
                    // Near-label switch (e.g. Stanton2b -> Stanton4b, edit dist=1):
                    // require 6 exact consecutive readings before switching consensus.
                    if (pendingOther != null && string.Equals(pendingOther, clean, StringComparison.OrdinalIgnoreCase))
                    {
                        pendingOtherCount++;
                    }
                    else
                    {
                        pendingOther = clean;
                        pendingOtherCount = 1;
                    }
                    if (pendingOtherCount >= NearLabelSwitchConfirmThreshold)
                    {
                        votes.Clear();
                        pendingOther = null;
                        pendingOtherCount = 0;
                        AddVote(votes, clean);
                        activeConsensus = clean;
                        return activeConsensus;
                    }
                }
                else
                {
                    pendingOther = null;
                    pendingOtherCount = 0;
                }
            }

            AddVote(votes, clean);
            activeConsensus = ComputeClusterMajority(votes);
            return activeConsensus;
        }

        private static void AddVote(Dictionary<string, int> table, string key)
        {
            int c;
            if (table.TryGetValue(key, out c))
            {
                table[key] = c + 1;
            }
            else if (table.Count < MaxDistinctCandidates)
            {
                table[key] = 1;
            }
        }

        private static string ComputeClusterMajority(Dictionary<string, int> table)
        {
            if (table == null || table.Count == 0) return null;
            if (table.Count == 1)
            {
                foreach (KeyValuePair<string, int> kv in table) return kv.Key;
            }

            string topExactKey = null;
            int topExactCount = -1;
            foreach (KeyValuePair<string, int> kv in table)
            {
                if (kv.Value > topExactCount)
                {
                    topExactCount = kv.Value;
                    topExactKey = kv.Key;
                }
            }

            // Homoglyph-normalized Levenshtein clustering (<= 1 for len <= 6, <= 2 for len > 6).
            string topNorm = NormalizeHomoglyphs(topExactKey);
            int maxClusterDist = topExactKey.Length <= 6 ? 1 : 2;
            Dictionary<int, int> lenWeights = new Dictionary<int, int>(4);
            List<KeyValuePair<string, int>> cluster = new List<KeyValuePair<string, int>>(table.Count);
            foreach (KeyValuePair<string, int> kv in table)
            {
                string candNorm = NormalizeHomoglyphs(kv.Key);
                if (EditDistance(topNorm, candNorm) <= maxClusterDist)
                {
                    cluster.Add(kv);
                    int len = kv.Key.Length;
                    int lw;
                    lenWeights.TryGetValue(len, out lw);
                    lenWeights[len] = lw + kv.Value;
                }
            }

            if (cluster.Count <= 1) return topExactKey;

            int bestLen = topExactKey.Length;
            int bestLenWeight = -1;
            foreach (KeyValuePair<int, int> lkv in lenWeights)
            {
                if (lkv.Value > bestLenWeight)
                {
                    bestLenWeight = lkv.Value;
                    bestLen = lkv.Key;
                }
            }

            // Pick anchor string of winning length with highest exact votes within cluster
            string anchor = topExactKey;
            int anchorVotes = -1;
            List<KeyValuePair<string, int>> sameLenCluster = new List<KeyValuePair<string, int>>(cluster.Count);
            for (int i = 0; i < cluster.Count; i++)
            {
                if (cluster[i].Key.Length == bestLen)
                {
                    sameLenCluster.Add(cluster[i]);
                    if (cluster[i].Value > anchorVotes)
                    {
                        anchorVotes = cluster[i].Value;
                        anchor = cluster[i].Key;
                    }
                }
            }

            if (sameLenCluster.Count <= 1) return anchor;

            char[] voted = new char[bestLen];
            for (int pos = 0; pos < bestLen; pos++)
            {
                Dictionary<char, int> charVotes = new Dictionary<char, int>(4);
                for (int i = 0; i < sameLenCluster.Count; i++)
                {
                    char ch = sameLenCluster[i].Key[pos];
                    int w = sameLenCluster[i].Value;
                    int prev;
                    charVotes.TryGetValue(ch, out prev);
                    charVotes[ch] = prev + w;
                }

                char bestChar = anchor[pos];
                int bestCharVotes = -1;
                foreach (KeyValuePair<char, int> ck in charVotes)
                {
                    if (ck.Value > bestCharVotes || (ck.Value == bestCharVotes && ck.Key == anchor[pos]))
                    {
                        bestCharVotes = ck.Value;
                        bestChar = ck.Key;
                    }
                }
                voted[pos] = bestChar;
            }
            return new string(voted);
        }

        private static string NormalizeHomoglyphs(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            char[] buf = new char[s.Length];
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '0') buf[i] = 'O';
                else if (c == '1' || c == 'l') buf[i] = 'I';
                else if (c == '5') buf[i] = 'S';
                else if (c == '8') buf[i] = 'B';
                else buf[i] = char.ToUpperInvariant(c);
            }
            return new string(buf);
        }

        private static int EditDistance(string a, string b)
        {
            if (string.IsNullOrEmpty(a)) return string.IsNullOrEmpty(b) ? 0 : b.Length;
            if (string.IsNullOrEmpty(b)) return a.Length;
            if (a.Length == b.Length)
            {
                int h = 0;
                for (int i = 0; i < a.Length; i++)
                {
                    if (char.ToUpperInvariant(a[i]) != char.ToUpperInvariant(b[i])) h++;
                }
                if (h <= 2) return h;
            }
            int n = a.Length;
            int m = b.Length;
            int[] prev = new int[m + 1];
            int[] curr = new int[m + 1];
            for (int j = 0; j <= m; j++) prev[j] = j;
            for (int i = 1; i <= n; i++)
            {
                curr[0] = i;
                char ca = char.ToUpperInvariant(a[i - 1]);
                for (int j = 1; j <= m; j++)
                {
                    char cb = char.ToUpperInvariant(b[j - 1]);
                    int cost = ca == cb ? 0 : 1;
                    int del = prev[j] + 1;
                    int ins = curr[j - 1] + 1;
                    int sub = prev[j - 1] + cost;
                    int best = del < ins ? del : ins;
                    curr[j] = sub < best ? sub : best;
                }
                int[] tmp = prev;
                prev = curr;
                curr = tmp;
            }
            return prev[m];
        }
    }
}

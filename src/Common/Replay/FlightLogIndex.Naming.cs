using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Apsil.Agent.Common
{
    public sealed partial class FlightLogIndex
    {
        private static readonly string[] ShipManufacturerPrefixes = new string[]
        {
            "AEGS_", "ANVL_", "AOPOA_", "APOA_", "ARGO_", "BANU_", "CNOU_", "CRUS_",
            "DRAK_", "ESPR_", "GAMA_", "GRIN_", "KRIG_", "MISC_", "MRAI_", "ORIG_",
            "RSI_", "TMBL_", "VNCL_", "XIAN_", "KRGR_", "AOPA_"
        };

        private static readonly Regex TrailingEntityIdRx = new Regex(@"(?:[_#]\d{4,})$", RegexOptions.Compiled);
        private static readonly Regex PrefixOocRx = new Regex(@"^OOC[_\s]*Stanton[_\s]*\d?[a-z]?[_\s]*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string CleanShipDisplayName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim();
            s = TrailingEntityIdRx.Replace(s, string.Empty).Trim();
            for (int i = 0; i < ShipManufacturerPrefixes.Length; i++)
            {
                string p = ShipManufacturerPrefixes[i];
                if (s.StartsWith(p, StringComparison.OrdinalIgnoreCase) && s.Length > p.Length)
                {
                    s = s.Substring(p.Length);
                    break;
                }
            }
            s = s.Replace('_', ' ');
            StringBuilder sb = new StringBuilder(s.Length);
            bool prevSpace = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c))
                {
                    if (!prevSpace && sb.Length > 0) { sb.Append(' '); prevSpace = true; }
                }
                else { sb.Append(c); prevSpace = false; }
            }
            return sb.ToString().Trim();
        }
        private static readonly Regex PrefixPyroRx = new Regex(@"^OOC[_\s]*Pyro[_\s]*\d?[a-z]?[_\s]*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PrefixNyxRx = new Regex(@"^OOC[_\s]*Nyx[_\s]*\d?[a-z]?[_\s]*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PrefixRaceRx = new Regex(@"^Race\s+TimeTrial\s+(?:Stanton|Pyro|Nyx|Ellis)?\d?\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PrefixHangarRx = new Regex(@"^Hangar[_\s]+(?:Small|Medium|Large|XL|ExtraLarge)(?:Front|Top)?[_\s]*(?:Rest|Landing)?[_\s]*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex CamelBoundaryRx = new Regex(@"([a-z])([A-Z])", RegexOptions.Compiled);
        private static readonly Regex LetterDigitRx = new Regex(@"([A-Za-z])(\d)", RegexOptions.Compiled);

        private static readonly KeyValuePair<string, string>[] LocationConcordance = new KeyValuePair<string, string>[]
        {
            new KeyValuePair<string, string>("xgrclub", "XGR Club Track"),
            new KeyValuePair<string, string>("xgrclud", "XGR Club Track"),
            new KeyValuePair<string, string>("snakespit", "Snake Pit"),
            new KeyValuePair<string, string>("lorvilleoutskirts", "Lorville Outskirts"),
            new KeyValuePair<string, string>("miner", "Miner's Lament"),
            new KeyValuePair<string, string>("defford", "Defford Link"),
            new KeyValuePair<string, string>("oldvanderval", "Old Vanderval"),
            new KeyValuePair<string, string>("rikkord", "Rikkord Memorial"),
            new KeyValuePair<string, string>("ellis3", "Ellis 3"),
            new KeyValuePair<string, string>("elis3", "Ellis 3"),
            new KeyValuePair<string, string>("elli53", "Ellis 3"),
            new KeyValuePair<string, string>("ell153", "Ellis 3"),
            new KeyValuePair<string, string>("arccorp", "ArcCorp"),
            new KeyValuePair<string, string>("arccord", "ArcCorp"),
            new KeyValuePair<string, string>("arccofro", "ArcCorp"),
            new KeyValuePair<string, string>("cellin", "Cellin"),
            new KeyValuePair<string, string>("kareah", "Kareah"),
            new KeyValuePair<string, string>("demien", "OP Station Demien"),
            new KeyValuePair<string, string>("gooddoctor", "The Good Doctor"),
            new KeyValuePair<string, string>("echo11", "Echo 11"),
            new KeyValuePair<string, string>("makerspoint", "Maker's Point"),
            new KeyValuePair<string, string>("bloodshot", "Bloodshot Ridge"),
            new KeyValuePair<string, string>("winnerscircle", "Winner's Circle"),
            new KeyValuePair<string, string>("dyingstar", "Dying Star"),
            new KeyValuePair<string, string>("brokenmoon", "Broken Moon"),
            new KeyValuePair<string, string>("jericho", "Jericho Station"),
            new KeyValuePair<string, string>("seraphim", "Seraphim"),
            new KeyValuePair<string, string>("everus", "Everus Harbor"),
            new KeyValuePair<string, string>("baijini", "Baijini Point"),
            new KeyValuePair<string, string>("tressler", "Port Tressler"),
            new KeyValuePair<string, string>("grimhex", "Grim HEX"),
            new KeyValuePair<string, string>("orison", "Orison"),
            new KeyValuePair<string, string>("newbabbage", "New Babbage"),
            new KeyValuePair<string, string>("area18", "Area 18"),
            new KeyValuePair<string, string>("lorville", "Lorville"),
            new KeyValuePair<string, string>("daymar", "Daymar"),
            new KeyValuePair<string, string>("yela", "Yela"),
            new KeyValuePair<string, string>("hurston", "Hurston"),
            new KeyValuePair<string, string>("crusader", "Crusader"),
            new KeyValuePair<string, string>("microtech", "microTech"),
            new KeyValuePair<string, string>("keeger", "Keeger")
        };

        private static readonly string[] AcFpsLocationKeywords = new string[]
        {
            "demien", "gooddoctor", "echo11", "makerspoint", "bloodshot", "winnerscircle", "gunrush", "gungame", "starmarine"
        };

        public static bool IsInvalidOcrLocation(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return true;
            string s = raw.Trim();
            if (s.Length < 3) return true;
            string compact = StripNonAlphaNumLower(s);
            if (compact.Length < 3) return true;
            if (compact.Contains("invalidloc") || compact.Contains("inval1id") || compact == "none" || compact == "unknown" || compact == "root" || compact == "roo" || compact == "oot")
                return true;
            return false;
        }

        public static bool LooksLikeAcFpsLocation(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string compact = StripNonAlphaNumLower(raw);
            for (int i = 0; i < AcFpsLocationKeywords.Length; i++)
            {
                if (compact.Contains(AcFpsLocationKeywords[i])) return true;
            }
            return false;
        }

        public static string NormalizeLocationDisplayName(string raw)
        {
            if (IsInvalidOcrLocation(raw)) return string.Empty;
            string s = raw.Trim();
            s = TrailingEntityIdRx.Replace(s, string.Empty).Trim();
            s = PrefixOocRx.Replace(s, string.Empty).Trim();
            s = PrefixPyroRx.Replace(s, string.Empty).Trim();
            s = PrefixNyxRx.Replace(s, string.Empty).Trim();
            s = PrefixRaceRx.Replace(s, string.Empty).Trim();
            s = PrefixHangarRx.Replace(s, string.Empty).Trim();
            s = s.Replace('_', ' ').Trim();

            string compact = StripNonAlphaNumLower(s);
            for (int i = 0; i < LocationConcordance.Length; i++)
            {
                if (compact.Contains(LocationConcordance[i].Key))
                    return LocationConcordance[i].Value;
            }

            s = CamelBoundaryRx.Replace(s, "$1 $2");
            s = LetterDigitRx.Replace(s, "$1 $2");
            StringBuilder sb = new StringBuilder(s.Length);
            bool prevSpace = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c))
                {
                    if (!prevSpace && sb.Length > 0) { sb.Append(' '); prevSpace = true; }
                }
                else { sb.Append(c); prevSpace = false; }
            }
            string clean = sb.ToString().Trim();
            if (clean.Length > 28) clean = clean.Substring(0, 27).TrimEnd() + "\u2026";
            return clean;
        }

        public static string BuildShortSessionTitle(string mode, string rawLocation, string primaryShipClean, string fallbackName)
        {
            string loc = NormalizeLocationDisplayName(rawLocation);
            string ship = (primaryShipClean ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(loc) && !string.IsNullOrEmpty(ship))
                return loc + " \u00B7 " + ship;
            if (!string.IsNullOrEmpty(loc))
                return loc;
            if (!string.IsNullOrEmpty(ship))
                return ship;

            string m = (mode ?? string.Empty).Trim().ToUpperInvariant();
            if (m == "FPS") return "FPS / Gun Rush";
            if (m == "RACE") return "Course AC";
            if (m == "AC") return "Arena Commander";
            return string.IsNullOrWhiteSpace(fallbackName) ? "Session PU" : fallbackName;
        }

        public static bool AreFuzzySameLocation(string a, string b)
        {
            string na = NormalizeForFuzzyCompare(a);
            string nb = NormalizeForFuzzyCompare(b);
            if (na.Length == 0 || nb.Length == 0) return na.Length == nb.Length;
            if (string.Equals(na, nb, StringComparison.Ordinal)) return true;
            int minLen = Math.Min(na.Length, nb.Length);
            int maxDist = minLen >= 6 ? 2 : 1;
            if (Math.Abs(na.Length - nb.Length) > maxDist) return false;
            return ComputeLevenshtein(na, nb, maxDist) <= maxDist;
        }

        private static string NormalizeForFuzzyCompare(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = StripNonAlphaNumLower(raw);
            if (s.Length == 0) return string.Empty;
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '0') c = 'o';
                else if (c == '1' || c == 'i') c = 'l';
                else if (c == '5') c = 's';
                else if (c == '8') c = 'b';
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static int ComputeLevenshtein(string a, string b, int limit)
        {
            int n = a.Length, m = b.Length;
            int[] prev = new int[m + 1];
            int[] curr = new int[m + 1];
            for (int j = 0; j <= m; j++) prev[j] = j;
            for (int i = 1; i <= n; i++)
            {
                curr[0] = i;
                int rowMin = curr[0];
                char ca = a[i - 1];
                for (int j = 1; j <= m; j++)
                {
                    int cost = ca == b[j - 1] ? 0 : 1;
                    int del = prev[j] + 1;
                    int ins = curr[j - 1] + 1;
                    int sub = prev[j - 1] + cost;
                    int v = del < ins ? del : ins;
                    if (sub < v) v = sub;
                    curr[j] = v;
                    if (v < rowMin) rowMin = v;
                }
                if (rowMin > limit) return limit + 1;
                int[] tmp = prev; prev = curr; curr = tmp;
            }
            return prev[m];
        }

        private static string StripNonAlphaNumLower(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }
    }
}

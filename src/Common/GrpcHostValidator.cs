using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Apsil.Agent.Common
{
    /// <summary>
    /// Strict validator for Grpc.Host values. Allows loopback, private RFC 1918 LAN,
    /// IPv6 ULA, Tailscale/CGNAT (100.64.0.0/10), and link-local dual-PC addresses while
    /// rejecting public routable IPs, schemes, userinfo, paths, queries, embedded ports,
    /// whitespace, control characters, zone IDs, multicast, broadcast, and doc ranges.
    /// </summary>
    public static class GrpcHostValidator
    {
        public const int MaxDnsHostLength = 253;
        public const int MaxDnsLabelLength = 63;

        public static bool IsValidHost(string rawHost)
        {
            string normalized;
            string error;
            return TryValidateHost(rawHost, out normalized, out error);
        }

        public static bool IsLoopbackAddress(string rawHost)
        {
            if (string.IsNullOrWhiteSpace(rawHost)) return true;
            string c = rawHost.Trim();
            if (string.Equals(c, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
            if (c.StartsWith("[", StringComparison.Ordinal) && c.EndsWith("]", StringComparison.Ordinal) && c.Length > 2)
                c = c.Substring(1, c.Length - 2);
            IPAddress ip;
            if (!IPAddress.TryParse(c, out ip)) return false;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            return IPAddress.IsLoopback(ip);
        }

        public static bool IsAllowedLanOrLoopbackAddress(IPAddress ip)
        {
            if (ip == null) return false;
            if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) ||
                ip.Equals(IPAddress.None) || ip.Equals(IPAddress.IPv6None) ||
                ip.Equals(IPAddress.Broadcast))
                return false;

            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();

            byte[] b = ip.GetAddressBytes();
            if (ip.AddressFamily == AddressFamily.InterNetwork && b.Length == 4)
            {
                if (b[0] == 127) return true;                                  // Loopback 127.0.0.0/8
                if (b[0] == 10) return true;                                   // RFC 1918 10.0.0.0/8
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;      // RFC 1918 172.16.0.0/12
                if (b[0] == 192 && b[1] == 168) return true;                   // RFC 1918 192.168.0.0/16
                if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;     // Tailscale/CGNAT 100.64.0.0/10
                if (b[0] == 169 && b[1] == 254) return true;                   // Link-local 169.254.0.0/16
                return false;
            }

            if (ip.AddressFamily == AddressFamily.InterNetworkV6 && b.Length == 16)
            {
                if (IPAddress.IsLoopback(ip)) return true;                     // Loopback ::1
                if ((b[0] & 0xFE) == 0xFC) return true;                        // ULA fc00::/7
                if (b[0] == 0xFE && (b[1] & 0xC0) == 0x80) return true;        // Link-local fe80::/10
                return false;
            }

            return false;
        }

        public static IPAddress ResolveAndValidateSingleHost(string host, int timeoutMs)
        {
            int effective = timeoutMs > 0 ? timeoutMs : 5000;
            using (CancellationTokenSource cts = new CancellationTokenSource(effective))
            {
                return ResolveAndValidateAsync(host, cts.Token).GetAwaiter().GetResult();
            }
        }

        public static async Task<IPAddress> ResolveAndValidateAsync(string host, CancellationToken ct)
        {
            string normalized;
            string err;
            if (!TryValidateHost(host, out normalized, out err))
                throw new ArgumentException(err ?? "Invalid gRPC host.", "host");

            IPAddress literal;
            if (IPAddress.TryParse(normalized, out literal))
            {
                if (!IsAllowedLanOrLoopbackAddress(literal))
                    throw new InvalidOperationException("gRPC host IP is outside allowed loopback/LAN/Tailscale ranges.");
                return literal.IsIPv4MappedToIPv6 ? literal.MapToIPv4() : literal;
            }

            IPAddress[] addrs = await Dns.GetHostAddressesAsync(normalized, ct).ConfigureAwait(false);
            if (addrs == null || addrs.Length == 0)
                throw new InvalidOperationException("gRPC hostname resolved to no IP addresses.");

            IPAddress chosen = null;
            for (int i = 0; i < addrs.Length; i++)
            {
                IPAddress addr = addrs[i];
                if (!IsAllowedLanOrLoopbackAddress(addr))
                    throw new InvalidOperationException("gRPC hostname resolved to a disallowed non-LAN IP address.");
                IPAddress normAddr = addr.IsIPv4MappedToIPv6 ? addr.MapToIPv4() : addr;
                if (chosen == null || (chosen.AddressFamily != AddressFamily.InterNetwork && normAddr.AddressFamily == AddressFamily.InterNetwork))
                    chosen = normAddr;
            }
            return chosen;
        }

        public static string SanitizeHeaderMessage(string raw, int maxLen = 1024)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            int cap = maxLen > 0 ? maxLen : 1024;
            StringBuilder sb = new StringBuilder(Math.Min(raw.Length, cap));
            for (int i = 0; i < raw.Length && sb.Length < cap; i++)
            {
                char c = raw[i];
                if (c < 0x20 || c == 0x7F || c == '\u200E' || c == '\u200F' ||
                    (c >= '\u202A' && c <= '\u202E') || (c >= '\u2066' && c <= '\u2069'))
                    continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        public static bool TryValidateHost(string rawHost, out string normalizedHost, out string error)
        {
            normalizedHost = null;
            error = null;

            if (string.IsNullOrWhiteSpace(rawHost))
            {
                error = "gRPC host must not be empty.";
                return false;
            }

            string candidate = rawHost.Trim();
            if (candidate.Length > MaxDnsHostLength)
            {
                error = "gRPC host exceeds maximum length.";
                return false;
            }

            if (candidate.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                error = "gRPC host must not include a URI scheme.";
                return false;
            }

            for (int i = 0; i < candidate.Length; i++)
            {
                char c = candidate[i];
                if (char.IsWhiteSpace(c) || char.IsControl(c) ||
                    c == '/' || c == '\\' || c == '?' || c == '#' || c == '@' ||
                    c == '%' || c == '"' || c == '\'' || c == '<' || c == '>' || c == '*')
                {
                    error = "gRPC host contains forbidden characters.";
                    return false;
                }
            }

            bool hasOpenBracket = candidate.StartsWith("[", StringComparison.Ordinal);
            bool hasCloseBracket = candidate.EndsWith("]", StringComparison.Ordinal);
            if (hasOpenBracket != hasCloseBracket)
            {
                error = "gRPC IPv6 host brackets are mismatched.";
                return false;
            }

            string unbracketed = (hasOpenBracket && hasCloseBracket && candidate.Length > 2)
                ? candidate.Substring(1, candidate.Length - 2)
                : candidate;

            IPAddress ip;
            if (IPAddress.TryParse(unbracketed, out ip))
            {
                if (!IsAllowedLanOrLoopbackAddress(ip))
                {
                    error = "gRPC host must be a loopback, private LAN (RFC 1918 / ULA), Tailscale (100.64/10), or link-local address.";
                    return false;
                }
                normalizedHost = (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
                return true;
            }

            if (hasOpenBracket || candidate.IndexOf(':') >= 0)
            {
                error = "gRPC host must not include a port, scheme prefix, or malformed IPv6 literal.";
                return false;
            }

            if (Uri.CheckHostName(candidate) != UriHostNameType.Dns)
            {
                error = "gRPC host is not a valid IP address or DNS hostname.";
                return false;
            }

            string[] labels = candidate.Split('.');
            for (int i = 0; i < labels.Length; i++)
            {
                string label = labels[i];
                if (label.Length == 0 || label.Length > MaxDnsLabelLength)
                {
                    error = "gRPC hostname contains an invalid DNS label length.";
                    return false;
                }
                if (label[0] == '-' || label[label.Length - 1] == '-')
                {
                    error = "gRPC hostname label must not start or end with a hyphen.";
                    return false;
                }
                for (int j = 0; j < label.Length; j++)
                {
                    char c = label[j];
                    bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                              (c >= '0' && c <= '9') || c == '-';
                    if (!ok)
                    {
                        error = "gRPC hostname contains invalid DNS characters.";
                        return false;
                    }
                }
            }

            normalizedHost = candidate;
            return true;
        }
    }
}

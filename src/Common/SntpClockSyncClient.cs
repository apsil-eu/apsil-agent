using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace Apsil.Agent.Common
{
    public static class SntpClockSyncClient
    {
        private static readonly DateTime NtpEpochUtc = new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime UnixEpochUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private const double TwoPow32 = 4294967296.0;
        private const int MaxStrayPacketsPerSample = 4;
        private const double MaxValidRttMs = 30000.0;
        private const double MaxValidOffsetMs = 86400000.0;

        public static byte[] BuildRequestPacket(DateTime transmitUtc)
        {
            byte[] packet = new byte[48];
            // LI = 0 (no warning), VN = 4 (NTPv4), Mode = 3 (Client)
            packet[0] = 0x23;
            WriteNtpTimestamp(packet, 40, transmitUtc);
            // Randomize fraction bits (bytes 44..47) with CSPRNG nonce to thwart off-path spoofing;
            // Query() retains exact t1Utc separately for Cristian offset math.
            byte[] nonce = new byte[4];
            RandomNumberGenerator.Fill(nonce);
            Buffer.BlockCopy(nonce, 0, packet, 44, 4);
            return packet;
        }

        public static bool IsExpectedSourceEndpoint(IPEndPoint senderEp, IPEndPoint expectedEp)
        {
            if (senderEp == null || expectedEp == null) return false;
            if (senderEp.Port != expectedEp.Port) return false;
            IPAddress sAddr = senderEp.Address;
            IPAddress eAddr = expectedEp.Address;
            if (sAddr == null || eAddr == null) return false;
            if (sAddr.IsIPv4MappedToIPv6) sAddr = sAddr.MapToIPv4();
            if (eAddr.IsIPv4MappedToIPv6) eAddr = eAddr.MapToIPv4();
            return sAddr.Equals(eAddr);
        }

        public static bool TryParseResponsePacket(byte[] packet, DateTime t1Utc, DateTime t4Utc, out ClockSyncResult result)
        {
            return TryParseResponsePacket(packet, null, t1Utc, t4Utc, out result);
        }

        public static bool TryParseResponsePacket(
            byte[] packet,
            byte[] expectedRequestOrOriginate,
            DateTime t1Utc,
            DateTime t4Utc,
            out ClockSyncResult result)
        {
            result = null;
            if (packet == null || packet.Length < 48)
            {
                return false;
            }

            int li = (packet[0] >> 6) & 0x03;
            int mode = packet[0] & 0x07;
            int stratum = packet[1];
            // Reject unsynchronized alarm condition (LI == 3), non-server mode, kiss-o'-death (stratum == 0), or reserved (>15)
            if (li == 3 || mode != 4 || stratum < 1 || stratum > 15)
            {
                return false;
            }

            if (expectedRequestOrOriginate != null)
            {
                int srcOff;
                if (expectedRequestOrOriginate.Length >= 48) srcOff = 40;
                else if (expectedRequestOrOriginate.Length == 8) srcOff = 0;
                else return false;

                for (int i = 0; i < 8; i++)
                {
                    if (packet[24 + i] != expectedRequestOrOriginate[srcOff + i])
                    {
                        return false;
                    }
                }
            }

            DateTime t2Utc;
            DateTime t3Utc;
            if (!TryReadNtpTimestamp(packet, 32, out t2Utc) ||
                !TryReadNtpTimestamp(packet, 40, out t3Utc))
            {
                return false;
            }

            double t1Ms = (EnsureUtc(t1Utc) - UnixEpochUtc).TotalMilliseconds;
            double t2Ms = (t2Utc - UnixEpochUtc).TotalMilliseconds;
            double t3Ms = (t3Utc - UnixEpochUtc).TotalMilliseconds;
            double t4Ms = (EnsureUtc(t4Utc) - UnixEpochUtc).TotalMilliseconds;

            double rawRttMs = (t4Ms - t1Ms) - (t3Ms - t2Ms);
            if (double.IsNaN(rawRttMs) || double.IsInfinity(rawRttMs) || rawRttMs < 0.0 || rawRttMs > MaxValidRttMs)
            {
                return false;
            }
            ClockSyncResult candidate = ClockSyncHelper.ComputeCristianSample(t1Ms, t2Ms, t3Ms, t4Ms, "sntp");
            if (candidate == null ||
                double.IsNaN(candidate.OffsetMs) || double.IsInfinity(candidate.OffsetMs) ||
                Math.Abs(candidate.OffsetMs) > MaxValidOffsetMs)
            {
                return false;
            }
            result = candidate;
            return true;
        }

        public static ClockSyncResult Query(string host, int port, int timeoutMs, int sampleCount = 3)
        {
            return Query(host, port, timeoutMs, sampleCount, ClockSyncHelper.GlobalBudgetMs);
        }

        public static ClockSyncResult Query(string host, int port, int timeoutMs, int sampleCount, int totalBudgetMs)
        {
            if (string.IsNullOrWhiteSpace(host))
            {
                return null;
            }
            if (port < 1 || port > 65535)
            {
                port = 123;
            }
            if (timeoutMs < 200) timeoutMs = 200;
            else if (timeoutMs > 5000) timeoutMs = 5000;
            if (sampleCount < 1) sampleCount = 1;
            else if (sampleCount > 5) sampleCount = 5;

            int budgetMs = totalBudgetMs < ClockSyncHelper.MinAttemptTimeoutMs
                ? ClockSyncHelper.MinAttemptTimeoutMs
                : Math.Min(totalBudgetMs, ClockSyncHelper.GlobalBudgetMs);
            Stopwatch budgetSw = Stopwatch.StartNew();

            List<ClockSyncResult> samples = new List<ClockSyncResult>(sampleCount);
            try
            {
                Task<IPAddress[]> dnsTask = Dns.GetHostAddressesAsync(host.Trim());
                int dnsWait = Math.Max(50, budgetMs - (int)budgetSw.ElapsedMilliseconds);
                if (!dnsTask.Wait(dnsWait))
                {
                    return null;
                }
                IPAddress[] addrs = dnsTask.Result;
                if (addrs == null || addrs.Length == 0)
                {
                    return null;
                }

                IPAddress targetIp = null;
                for (int i = 0; i < addrs.Length; i++)
                {
                    if (addrs[i].AddressFamily == AddressFamily.InterNetwork)
                    {
                        targetIp = addrs[i];
                        break;
                    }
                }
                if (targetIp == null)
                {
                    targetIp = addrs[0];
                }

                IPEndPoint remoteEp = new IPEndPoint(targetIp, port);
                using (UdpClient udp = new UdpClient(targetIp.AddressFamily))
                {
                    for (int s = 0; s < sampleCount; s++)
                    {
                        int remBudget = budgetMs - (int)budgetSw.ElapsedMilliseconds;
                        if (remBudget <= 0) break;
                        int sampleBudget = Math.Min(timeoutMs, remBudget);
                        Stopwatch sampleSw = Stopwatch.StartNew();
                        try
                        {
                            udp.Client.SendTimeout = Math.Max(50, sampleBudget);
                            udp.Client.ReceiveTimeout = Math.Max(50, sampleBudget);

                            DateTime t1Utc = DateTime.UtcNow;
                            byte[] req = BuildRequestPacket(t1Utc);
                            udp.Send(req, req.Length, remoteEp);

                            for (int stray = 0; stray < MaxStrayPacketsPerSample; stray++)
                            {
                                int waitMs = sampleBudget - (int)sampleSw.ElapsedMilliseconds;
                                if (waitMs <= 0) break;
                                udp.Client.ReceiveTimeout = Math.Max(50, waitMs);

                                IPEndPoint senderEp = new IPEndPoint(
                                    targetIp.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any,
                                    0);
                                byte[] resp = udp.Receive(ref senderEp);
                                DateTime t4Utc = DateTime.UtcNow;

                                if (!IsExpectedSourceEndpoint(senderEp, remoteEp))
                                {
                                    continue;
                                }

                                ClockSyncResult sample;
                                if (TryParseResponsePacket(resp, req, t1Utc, t4Utc, out sample) && sample != null)
                                {
                                    samples.Add(sample);
                                    break;
                                }
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
                return null;
            }

            return ClockSyncHelper.SelectBestSample(samples);
        }

        public static void WriteNtpTimestamp(byte[] buffer, int offset, DateTime utc)
        {
            TimeSpan span = EnsureUtc(utc) - NtpEpochUtc;
            double totalSec = span.TotalSeconds;
            if (totalSec < 0.0) totalSec = 0.0;
            uint intPart = (uint)Math.Floor(totalSec);
            uint fracPart = (uint)Math.Floor((totalSec - intPart) * TwoPow32);

            buffer[offset + 0] = (byte)(intPart >> 24);
            buffer[offset + 1] = (byte)(intPart >> 16);
            buffer[offset + 2] = (byte)(intPart >> 8);
            buffer[offset + 3] = (byte)intPart;
            buffer[offset + 4] = (byte)(fracPart >> 24);
            buffer[offset + 5] = (byte)(fracPart >> 16);
            buffer[offset + 6] = (byte)(fracPart >> 8);
            buffer[offset + 7] = (byte)fracPart;
        }

        private static bool TryReadNtpTimestamp(byte[] buffer, int offset, out DateTime utc)
        {
            utc = DateTime.MinValue;
            uint intPart = ((uint)buffer[offset + 0] << 24) |
                           ((uint)buffer[offset + 1] << 16) |
                           ((uint)buffer[offset + 2] << 8) |
                           buffer[offset + 3];
            uint fracPart = ((uint)buffer[offset + 4] << 24) |
                            ((uint)buffer[offset + 5] << 16) |
                            ((uint)buffer[offset + 6] << 8) |
                            buffer[offset + 7];
            if (intPart == 0u && fracPart == 0u)
            {
                return false;
            }

            double seconds = (double)intPart + ((double)fracPart / TwoPow32);
            utc = DateTime.SpecifyKind(NtpEpochUtc.AddSeconds(seconds), DateTimeKind.Utc);
            return true;
        }

        private static DateTime EnsureUtc(DateTime dt)
        {
            if (dt.Kind == DateTimeKind.Utc) return dt;
            return DateTime.SpecifyKind(dt.ToUniversalTime(), DateTimeKind.Utc);
        }
    }
}

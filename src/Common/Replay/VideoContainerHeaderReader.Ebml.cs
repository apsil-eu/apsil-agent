using System;
using System.IO;

namespace Apsil.Agent.Common
{
    public static partial class VideoContainerHeaderReader
    {
        private static readonly DateTime MkvEpochUtc = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private const int MaxEbmlElements = 512;
        private const long MaxEbmlInfoBytes = 2L * 1024L * 1024L;
        private const long MaxEbmlSeekHeadBytes = 256L * 1024L;
        private static readonly byte[] EbmlInfoIdBytes = new byte[] { 0x15, 0x49, 0xA9, 0x66 };

        private static VideoContainerMeta ReadEbmlMeta(Stream s)
        {
            long fileLen = s.Length;
            if (fileLen < 16) return null;
            s.Position = 0;

            if (!TryReadVintFromStream(s, fileLen, true, out ulong hdrId, out _) || hdrId != 0x1A45DFA3UL) return null;
            if (!TryReadVintFromStream(s, fileLen, false, out ulong hdrSize, out bool hdrUnknown) || hdrUnknown) return null;
            if (s.Position + (long)hdrSize > fileLen) return null;
            s.Position += (long)hdrSize;

            long segDataStart = -1;
            long segEnd = fileLen;
            for (int i = 0; i < 16 && s.Position < fileLen; i++)
            {
                if (!TryReadVintFromStream(s, fileLen, true, out ulong topId, out _)) break;
                if (!TryReadVintFromStream(s, fileLen, false, out ulong topSize, out bool topUnk)) break;
                long dataStart = s.Position;
                long dataEnd = topUnk ? fileLen : Math.Min(fileLen, dataStart + (long)Math.Min(topSize, (ulong)(fileLen - dataStart)));
                if (topId == 0x18538067UL) // Segment
                {
                    segDataStart = dataStart;
                    segEnd = dataEnd;
                    break;
                }
                if (topUnk || dataEnd <= dataStart) break;
                s.Position = dataEnd;
            }
            if (segDataStart < 0) return null;

            long infoSeekPos = -1;
            s.Position = segDataStart;
            for (int i = 0; i < MaxEbmlElements && s.Position < segEnd; i++)
            {
                if (!TryReadVintFromStream(s, segEnd, true, out ulong cid, out _)) break;
                if (!TryReadVintFromStream(s, segEnd, false, out ulong csz, out bool cUnk)) break;
                long childStart = s.Position;
                long childEnd = cUnk ? segEnd : Math.Min(segEnd, childStart + (long)Math.Min(csz, (ulong)(segEnd - childStart)));
                long childLen = childEnd - childStart;

                if (cid == 0x1549A966UL && childLen > 0 && childLen <= MaxEbmlInfoBytes) // Info
                {
                    byte[] infoBuf = new byte[(int)childLen];
                    int got = ReadExact(s, infoBuf, 0, infoBuf.Length);
                    return ParseEbmlInfo(infoBuf, 0, got);
                }
                if (cid == 0x114D9B74UL && childLen > 0 && childLen <= MaxEbmlSeekHeadBytes && infoSeekPos < 0) // SeekHead
                {
                    byte[] shBuf = new byte[(int)childLen];
                    int got = ReadExact(s, shBuf, 0, shBuf.Length);
                    long relPos = ParseSeekHeadForInfoOffset(shBuf, got);
                    if (relPos >= 0 && segDataStart <= segEnd - relPos)
                    {
                        infoSeekPos = segDataStart + relPos;
                    }
                }
                else if (cid == 0x1F43B675UL) // Cluster
                {
                    break;
                }

                if (cUnk || childEnd <= childStart) break;
                s.Position = childEnd;
            }

            if (infoSeekPos >= segDataStart && infoSeekPos < segEnd)
            {
                s.Position = infoSeekPos;
                if (TryReadVintFromStream(s, segEnd, true, out ulong seekId, out _) && seekId == 0x1549A966UL &&
                    TryReadVintFromStream(s, segEnd, false, out ulong infoSize, out bool infoUnk) && !infoUnk &&
                    infoSize > 0UL && infoSize <= (ulong)MaxEbmlInfoBytes && infoSize <= (ulong)(segEnd - s.Position))
                {
                    byte[] infoBuf = new byte[(int)infoSize];
                    int got = ReadExact(s, infoBuf, 0, infoBuf.Length);
                    return ParseEbmlInfo(infoBuf, 0, got);
                }
            }
            return null;
        }

        private static long ParseSeekHeadForInfoOffset(byte[] buf, int limit)
        {
            int pos = 0;
            while (pos < limit)
            {
                if (!TryReadVint(buf, pos, limit, true, out ulong id, out int idLen, out _)) break;
                pos += idLen;
                if (!TryReadVint(buf, pos, limit, false, out ulong sz, out int szLen, out bool unk)) break;
                pos += szLen;
                if (unk || sz > (ulong)(limit - pos)) break;
                int elEnd = pos + (int)sz;

                if (id == 0x4DBBUL) // Seek
                {
                    bool isInfo = false;
                    long seekPos = -1;
                    int sp = pos;
                    while (sp < elEnd)
                    {
                        if (!TryReadVint(buf, sp, elEnd, true, out ulong sid, out int sidLen, out _)) break;
                        sp += sidLen;
                        if (!TryReadVint(buf, sp, elEnd, false, out ulong ssz, out int sszLen, out bool sUnk)) break;
                        sp += sszLen;
                        if (sUnk || ssz > (ulong)(elEnd - sp)) break;
                        int slen = (int)ssz;
                        if (sid == 0x53ABUL && slen == 4 &&
                            buf[sp] == EbmlInfoIdBytes[0] && buf[sp + 1] == EbmlInfoIdBytes[1] &&
                            buf[sp + 2] == EbmlInfoIdBytes[2] && buf[sp + 3] == EbmlInfoIdBytes[3])
                        {
                            isInfo = true;
                        }
                        else if (sid == 0x53ACUL && slen >= 1 && slen <= 8)
                        {
                            ulong v = 0UL;
                            for (int k = 0; k < slen; k++) v = (v << 8) | buf[sp + k];
                            if (v <= (ulong)long.MaxValue) seekPos = (long)v;
                        }
                        sp += slen;
                    }
                    if (isInfo && seekPos >= 0) return seekPos;
                }
                pos = elEnd;
            }
            return -1;
        }

        private static VideoContainerMeta ParseEbmlInfo(byte[] buf, int start, int end)
        {
            int pos = start;
            ulong timecodeScale = 1000000UL;
            double? rawDur = null;
            DateTime? creationUtc = null;

            while (pos < end)
            {
                if (!TryReadVint(buf, pos, end, true, out ulong id, out int idLen, out _)) break;
                pos += idLen;
                if (!TryReadVint(buf, pos, end, false, out ulong sz, out int szLen, out bool unk)) break;
                pos += szLen;
                if (unk || sz > (ulong)(end - pos)) break;
                int elSize = (int)sz;

                if (id == 0x2AD7B1UL && elSize >= 1 && elSize <= 8) // TimecodeScale
                {
                    ulong sc = 0;
                    for (int k = 0; k < elSize; k++) sc = (sc << 8) | buf[pos + k];
                    if (sc > 0) timecodeScale = sc;
                }
                else if (id == 0x4489UL) // Duration
                {
                    if (elSize == 4)
                    {
                        int bits = (int)ReadUInt32BE(buf, pos);
                        float f = BitConverter.Int32BitsToSingle(bits);
                        if (!float.IsNaN(f) && !float.IsInfinity(f) && f > 0f) rawDur = f;
                    }
                    else if (elSize == 8)
                    {
                        long bits = (long)ReadUInt64BE(buf, pos);
                        double d = BitConverter.Int64BitsToDouble(bits);
                        if (!double.IsNaN(d) && !double.IsInfinity(d) && d > 0.0) rawDur = d;
                    }
                }
                else if (id == 0x4461UL && elSize == 8) // DateUTC (signed ns since 2001-01-01)
                {
                    long ns = (long)ReadUInt64BE(buf, pos);
                    double ms = ns / 1000000.0;
                    if (ms > -6.3e11 && ms < 1.3e12)
                    {
                        DateTime cand = MkvEpochUtc.AddMilliseconds(ms);
                        if (cand.Year >= 2015 && cand.Year <= 2040) creationUtc = cand;
                    }
                }
                pos += elSize;
            }

            double? durSec = (rawDur.HasValue && rawDur.Value > 0.0 && timecodeScale > 0UL)
                ? (double?)Math.Round((rawDur.Value * timecodeScale) / 1e9, 3)
                : null;
            if (!durSec.HasValue && !creationUtc.HasValue) return null;
            return new VideoContainerMeta
            {
                DurationSec = durSec,
                CreationTimeUtc = creationUtc,
                ContainerKind = "ebml"
            };
        }

        private static bool TryReadVintFromStream(Stream s, long limit, bool keepMarker, out ulong value, out bool unknown)
        {
            value = 0;
            unknown = false;
            if (s.Position >= limit) return false;
            int firstInt = s.ReadByte();
            if (firstInt <= 0) return false;
            byte first = (byte)firstInt;

            int mask = 0x80;
            int len = 1;
            while (len <= 8 && (first & mask) == 0)
            {
                mask >>= 1;
                len++;
            }
            if (len > 8 || s.Position + (len - 1) > limit) return false;

            ulong v = keepMarker ? first : (ulong)(first & (mask - 1));
            bool allOnes = !keepMarker && ((first & (mask - 1)) == (mask - 1));
            for (int i = 1; i < len; i++)
            {
                int bInt = s.ReadByte();
                if (bInt < 0) return false;
                byte b = (byte)bInt;
                v = (v << 8) | b;
                if (b != 0xFF) allOnes = false;
            }
            value = v;
            unknown = allOnes;
            return true;
        }

        private static bool TryReadVint(byte[] buf, int pos, int limit, bool keepMarker, out ulong value, out int length, out bool unknown)
        {
            value = 0;
            length = 0;
            unknown = false;
            if (pos >= limit) return false;
            byte first = buf[pos];
            if (first == 0) return false;

            int mask = 0x80;
            int len = 1;
            while (len <= 8 && (first & mask) == 0)
            {
                mask >>= 1;
                len++;
            }
            if (len > 8 || pos + len > limit) return false;

            ulong v = keepMarker ? first : (ulong)(first & (mask - 1));
            bool allOnes = !keepMarker && ((first & (mask - 1)) == (mask - 1));
            for (int i = 1; i < len; i++)
            {
                byte b = buf[pos + i];
                v = (v << 8) | b;
                if (b != 0xFF) allOnes = false;
            }
            value = v;
            length = len;
            unknown = allOnes;
            return true;
        }
    }
}

using System;
using System.IO;
using System.Text;

namespace Apsil.Agent.Common
{
    public sealed class VideoContainerMeta
    {
        public double? DurationSec { get; set; }
        public DateTime? CreationTimeUtc { get; set; }
        public string ContainerKind { get; set; }
    }

    /// <summary>
    /// Lightweight streaming container header reader (MP4/MOV incl. OBS 30.2+ Hybrid/Fragmented MP4
    /// with moov > 8 MiB or mvhd.duration == 0, and MKV/WebM EBML Info past 128 KiB / via SeekHead).
    /// Reads metadata bytes only — ZERO video frame decoding, ZERO WinRT, ZERO external libraries.
    /// </summary>
    public static partial class VideoContainerHeaderReader
    {
        private const ulong Mp4EpochOffsetSeconds = 2082844800UL; // 1904-01-01 to 1970-01-01
        private static readonly DateTime UnixEpochUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private const int MaxMp4Boxes = 256;
        private const int MaxMvhdBytes = 128;
        private const int MaxSidxBytes = 1024 * 1024;
        private const long MaxMfraBytes = 4L * 1024L * 1024L;

        public static VideoContainerMeta TryRead(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return null;
            try
            {
                if (!File.Exists(filePath)) return null;
                using (FileStream fs = new FileStream(
                    filePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length < 16) return null;
                    byte[] sig = new byte[16];
                    int read = ReadUpTo(fs, sig, 0, 16);
                    if (read < 8) return null;

                    if (sig[0] == 0x1A && sig[1] == 0x45 && sig[2] == 0xDF && sig[3] == 0xA3)
                    {
                        fs.Position = 0;
                        return ReadEbmlMeta(fs);
                    }

                    string tag = Encoding.ASCII.GetString(sig, 4, 4);
                    if (tag == "ftyp" || tag == "moov" || tag == "mdat" || tag == "free" || tag == "wide" || tag == "skip" || tag == "moof" || tag == "sidx")
                    {
                        fs.Position = 0;
                        return ReadMp4Meta(fs);
                    }

                    string ext = Path.GetExtension(filePath);
                    if (string.Equals(ext, ".mkv", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ext, ".webm", StringComparison.OrdinalIgnoreCase))
                    {
                        fs.Position = 0;
                        return ReadEbmlMeta(fs);
                    }
                    if (string.Equals(ext, ".mp4", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ext, ".mov", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ext, ".m4v", StringComparison.OrdinalIgnoreCase))
                    {
                        fs.Position = 0;
                        return ReadMp4Meta(fs);
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private sealed class Mp4ScanState
        {
            public DateTime? CreationUtc;
            public uint MvhdTimescale;
            public uint MdhdTimescale;
            public double? MvhdDurSec;
            public double? MehdDurSec;
            public double? MaxTkhdDurSec;
            public double? SidxDurSec;
            public bool SawMoov;
        }

        private static bool TryReadBoxHeader(Stream s, long containerEnd, byte[] hdr, out string boxType, out long payloadStart, out long boxEnd)
        {
            boxType = null;
            payloadStart = 0;
            boxEnd = 0;
            long pos = s.Position;
            if (pos < 0 || pos + 8 > containerEnd) return false;
            int want = (int)Math.Min(16L, containerEnd - pos);
            int got = ReadUpTo(s, hdr, 0, want);
            if (got < 8) return false;

            ulong boxSize = ReadUInt32BE(hdr, 0);
            boxType = Encoding.ASCII.GetString(hdr, 4, 4);
            int headerSize = 8;
            if (boxSize == 1UL)
            {
                if (got < 16) return false;
                boxSize = ReadUInt64BE(hdr, 8);
                headerSize = 16;
            }
            else if (boxSize == 0UL)
            {
                boxSize = (ulong)(containerEnd - pos);
            }

            if (boxSize < (ulong)headerSize || boxSize > (ulong)(containerEnd - pos)) return false;
            payloadStart = pos + headerSize;
            boxEnd = pos + (long)boxSize;
            return true;
        }

        private static VideoContainerMeta ReadMp4Meta(Stream s)
        {
            byte[] hdr = new byte[16];
            long fileLen = s.Length;
            long pos = 0;
            Mp4ScanState state = new Mp4ScanState();

            for (int i = 0; i < MaxMp4Boxes && pos + 8 <= fileLen; i++)
            {
                s.Position = pos;
                if (!TryReadBoxHeader(s, fileLen, hdr, out string boxType, out long payloadStart, out long boxEnd)) break;
                long payloadSize = boxEnd - payloadStart;

                if (boxType == "moov" && payloadSize > 0)
                {
                    state.SawMoov = true;
                    ReadMoovStream(s, payloadStart, boxEnd, state);
                    if (state.MvhdDurSec.HasValue) break;
                }
                else if (boxType == "sidx" && payloadSize >= 24 && !state.SidxDurSec.HasValue)
                {
                    double? sidxDur = ReadSidxDuration(s, payloadStart, payloadSize);
                    if (sidxDur.HasValue && sidxDur.Value > 0.0) state.SidxDurSec = sidxDur;
                }

                pos = boxEnd;
                if (state.SawMoov && (state.MvhdDurSec.HasValue || state.MehdDurSec.HasValue || state.MaxTkhdDurSec.HasValue))
                {
                    if (state.MvhdDurSec.HasValue || state.MehdDurSec.HasValue) break;
                }
            }

            double? durSec = state.MvhdDurSec ?? state.MehdDurSec ?? state.MaxTkhdDurSec ?? state.SidxDurSec;
            if (!durSec.HasValue && fileLen >= 32)
            {
                uint fallbackTs = state.MdhdTimescale > 0u ? state.MdhdTimescale : state.MvhdTimescale;
                durSec = TryReadMfraDuration(s, fileLen, fallbackTs);
            }

            if (!durSec.HasValue && !state.CreationUtc.HasValue) return null;
            return new VideoContainerMeta
            {
                DurationSec = durSec.HasValue ? (double?)Math.Round(durSec.Value, 3) : null,
                CreationTimeUtc = state.CreationUtc,
                ContainerKind = "mp4"
            };
        }

        private static void ReadMoovStream(Stream s, long moovStart, long moovEnd, Mp4ScanState state)
        {
            byte[] hdr = new byte[16];
            long pos = moovStart;
            for (int i = 0; i < MaxMp4Boxes && pos + 8 <= moovEnd; i++)
            {
                s.Position = pos;
                if (!TryReadBoxHeader(s, moovEnd, hdr, out string boxType, out long payloadStart, out long boxEnd)) break;
                long payloadSize = boxEnd - payloadStart;

                if (boxType == "mvhd" && payloadSize >= 20)
                {
                    int readLen = (int)Math.Min(MaxMvhdBytes, payloadSize);
                    byte[] buf = new byte[readLen];
                    s.Position = payloadStart;
                    int got = ReadExact(s, buf, 0, readLen);
                    ParseMvhdIntoState(buf, 0, got, state);
                }
                else if (boxType == "mvex" && payloadSize >= 8)
                {
                    ReadMvexStream(s, payloadStart, boxEnd, state);
                }
                else if (boxType == "trak" && payloadSize >= 8)
                {
                    ReadTrakStream(s, payloadStart, boxEnd, state);
                }

                pos = boxEnd;
            }
        }

        private static void ReadMvexStream(Stream s, long start, long end, Mp4ScanState state)
        {
            byte[] hdr = new byte[16];
            long pos = start;
            for (int i = 0; i < MaxMp4Boxes && pos + 8 <= end; i++)
            {
                s.Position = pos;
                if (!TryReadBoxHeader(s, end, hdr, out string boxType, out long payloadStart, out long boxEnd)) break;
                long payloadSize = boxEnd - payloadStart;
                if (boxType == "mehd" && payloadSize >= 8)
                {
                    int readLen = (int)Math.Min(16, payloadSize);
                    byte[] buf = new byte[readLen];
                    s.Position = payloadStart;
                    int got = ReadExact(s, buf, 0, readLen);
                    if (got >= 8)
                    {
                        byte ver = buf[0];
                        ulong fragDur = 0UL;
                        if (ver == 0) fragDur = ReadUInt32BE(buf, 4);
                        else if (ver == 1 && got >= 12) fragDur = ReadUInt64BE(buf, 4);
                        if (fragDur > 0UL && state.MvhdTimescale > 0u)
                        {
                            state.MehdDurSec = (double)fragDur / state.MvhdTimescale;
                        }
                    }
                }
                pos = boxEnd;
            }
        }

        private static void ReadTrakStream(Stream s, long start, long end, Mp4ScanState state)
        {
            byte[] hdr = new byte[16];
            long pos = start;
            for (int i = 0; i < MaxMp4Boxes && pos + 8 <= end; i++)
            {
                s.Position = pos;
                if (!TryReadBoxHeader(s, end, hdr, out string boxType, out long payloadStart, out long boxEnd)) break;
                long payloadSize = boxEnd - payloadStart;
                if (boxType == "tkhd" && payloadSize >= 24)
                {
                    int readLen = (int)Math.Min(40, payloadSize);
                    byte[] buf = new byte[readLen];
                    s.Position = payloadStart;
                    int got = ReadExact(s, buf, 0, readLen);
                    if (got >= 24)
                    {
                        byte ver = buf[0];
                        ulong dur = 0UL;
                        if (ver == 0) dur = ReadUInt32BE(buf, 20);
                        else if (ver == 1 && got >= 36) dur = ReadUInt64BE(buf, 28);
                        if (dur > 0UL && state.MvhdTimescale > 0u)
                        {
                            double sec = (double)dur / state.MvhdTimescale;
                            if (!state.MaxTkhdDurSec.HasValue || sec > state.MaxTkhdDurSec.Value)
                            {
                                state.MaxTkhdDurSec = sec;
                            }
                        }
                    }
                }
                else if (boxType == "mdia" && payloadSize >= 8 && state.MdhdTimescale == 0u)
                {
                    ReadMdiaTimescale(s, payloadStart, boxEnd, state);
                }
                pos = boxEnd;
            }
        }

        private static void ReadMdiaTimescale(Stream s, long start, long end, Mp4ScanState state)
        {
            byte[] hdr = new byte[16];
            long pos = start;
            for (int i = 0; i < MaxMp4Boxes && pos + 8 <= end; i++)
            {
                s.Position = pos;
                if (!TryReadBoxHeader(s, end, hdr, out string boxType, out long payloadStart, out long boxEnd)) break;
                long payloadSize = boxEnd - payloadStart;
                if (boxType == "mdhd" && payloadSize >= 16)
                {
                    int readLen = (int)Math.Min(32, payloadSize);
                    byte[] buf = new byte[readLen];
                    s.Position = payloadStart;
                    int got = ReadExact(s, buf, 0, readLen);
                    if (got >= 16)
                    {
                        byte ver = buf[0];
                        uint ts = 0u;
                        if (ver == 0) ts = ReadUInt32BE(buf, 12);
                        else if (ver == 1 && got >= 24) ts = ReadUInt32BE(buf, 20);
                        if (ts > 0u)
                        {
                            state.MdhdTimescale = ts;
                            return;
                        }
                    }
                }
                pos = boxEnd;
            }
        }

        private static void ParseMvhdIntoState(byte[] buf, int off, int len, Mp4ScanState state)
        {
            if (len < 20) return;
            byte version = buf[off];
            ulong creationSec;
            uint timescale;
            ulong duration;

            if (version == 0)
            {
                creationSec = ReadUInt32BE(buf, off + 4);
                timescale = ReadUInt32BE(buf, off + 12);
                duration = ReadUInt32BE(buf, off + 16);
            }
            else if (version == 1)
            {
                if (len < 32) return;
                creationSec = ReadUInt64BE(buf, off + 4);
                timescale = ReadUInt32BE(buf, off + 20);
                duration = ReadUInt64BE(buf, off + 24);
            }
            else
            {
                return;
            }

            if (timescale > 0u) state.MvhdTimescale = timescale;
            if (timescale > 0u && duration > 0UL)
            {
                state.MvhdDurSec = (double)duration / timescale;
            }
            if (creationSec > Mp4EpochOffsetSeconds)
            {
                ulong unixSec = creationSec - Mp4EpochOffsetSeconds;
                if (unixSec < 4102444800UL) // < year 2100
                {
                    DateTime cand = UnixEpochUtc.AddSeconds(unixSec);
                    if (cand.Year >= 2015 && cand.Year <= 2040) state.CreationUtc = cand;
                }
            }
        }

        private static double? ReadSidxDuration(Stream s, long payloadStart, long payloadSize)
        {
            if (payloadSize < 24 || payloadSize > MaxSidxBytes) return null;
            byte[] buf = new byte[(int)payloadSize];
            s.Position = payloadStart;
            int got = ReadExact(s, buf, 0, buf.Length);
            if (got < 24) return null;

            byte ver = buf[0];
            uint timescale = ReadUInt32BE(buf, 8);
            if (timescale == 0u) return null;
            int refCountOff = ver == 0 ? 22 : 30;
            int entryOff = refCountOff + 2;
            if (got < entryOff) return null;

            int refCount = (buf[refCountOff] << 8) | buf[refCountOff + 1];
            if (refCount <= 0) return null;
            ulong totalDur = 0UL;
            for (int i = 0; i < refCount; i++)
            {
                int off = entryOff + i * 12;
                if (off + 8 > got) break;
                totalDur += ReadUInt32BE(buf, off + 4);
            }
            return totalDur > 0UL ? (double?)((double)totalDur / timescale) : null;
        }

        private static double? TryReadMfraDuration(Stream s, long fileLen, uint fallbackTimescale)
        {
            if (fileLen < 32) return null;
            byte[] tail = new byte[16];
            s.Position = fileLen - 16;
            if (ReadExact(s, tail, 0, 16) < 16) return null;
            if (ReadUInt32BE(tail, 0) != 16u) return null;
            if (Encoding.ASCII.GetString(tail, 4, 4) != "mfro") return null;

            uint mfraSize = ReadUInt32BE(tail, 12);
            if (mfraSize < 16u || mfraSize > (ulong)fileLen || mfraSize > MaxMfraBytes) return null;
            long mfraStart = fileLen - mfraSize;
            s.Position = mfraStart;
            byte[] hdr = new byte[16];
            if (!TryReadBoxHeader(s, fileLen, hdr, out string boxType, out long payloadStart, out long boxEnd)) return null;
            if (boxType != "mfra") return null;

            double? bestDur = null;
            long pos = payloadStart;
            for (int i = 0; i < MaxMp4Boxes && pos + 8 <= boxEnd; i++)
            {
                s.Position = pos;
                if (!TryReadBoxHeader(s, boxEnd, hdr, out string childType, out long cStart, out long cEnd)) break;
                long cSize = cEnd - cStart;
                if (childType == "tfra" && cSize >= 16 && cSize <= MaxMfraBytes)
                {
                    byte[] buf = new byte[(int)cSize];
                    s.Position = cStart;
                    int got = ReadExact(s, buf, 0, buf.Length);
                    double? cand = ParseTfraLastTime(buf, got, fallbackTimescale);
                    if (cand.HasValue && (!bestDur.HasValue || cand.Value > bestDur.Value))
                    {
                        bestDur = cand;
                    }
                }
                pos = cEnd;
            }
            return bestDur;
        }

        private static double? ParseTfraLastTime(byte[] buf, int len, uint timescale)
        {
            if (len < 16 || timescale == 0u) return null;
            byte ver = buf[0];
            uint lenField = buf[11];
            int trafLen = (int)((lenField >> 4) & 0x3) + 1;
            int trunLen = (int)((lenField >> 2) & 0x3) + 1;
            int sampleLen = (int)(lenField & 0x3) + 1;
            uint count = ReadUInt32BE(buf, 12);
            if (count == 0u) return null;
            int timeSize = ver == 1 ? 8 : 4;
            int moofOffSize = ver == 1 ? 8 : 4;
            int entrySize = timeSize + moofOffSize + trafLen + trunLen + sampleLen;
            int lastOff = 16 + (int)(count - 1u) * entrySize;
            if (lastOff < 16 || lastOff + timeSize > len) return null;
            ulong lastTime = ver == 1 ? ReadUInt64BE(buf, lastOff) : ReadUInt32BE(buf, lastOff);
            if (lastTime == 0UL) return null;
            return (double)lastTime / timescale;
        }

        private static uint ReadUInt32BE(byte[] buf, int off)
        {
            return ((uint)buf[off] << 24) |
                   ((uint)buf[off + 1] << 16) |
                   ((uint)buf[off + 2] << 8) |
                   buf[off + 3];
        }

        private static ulong ReadUInt64BE(byte[] buf, int off)
        {
            return ((ulong)ReadUInt32BE(buf, off) << 32) | ReadUInt32BE(buf, off + 4);
        }

        private static int ReadUpTo(Stream s, byte[] buf, int off, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = s.Read(buf, off + total, count - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        private static int ReadExact(Stream s, byte[] buf, int off, int count)
        {
            return ReadUpTo(s, buf, off, count);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Apsil.Agent.Common
{
    public sealed class BinaryDeltaReplaySink : ITelemetrySink
    {
        public const int DefaultKeyframeInterval = 60;

        internal const uint ChunkMagic = 0x4B4E4843u; // "CHNK" little-endian
        internal const ushort FormatVersionV1 = 1;
        internal const ushort FormatVersionV2 = 2;
        internal const ushort FormatVersionV3 = 3;
        internal const ushort FormatVersionV4 = 4;
        internal const ushort FormatVersionV5 = 5;
        internal const ushort FormatVersion = 6;
        internal const ushort HeaderFlagCompress = 0x0001;
        internal const byte ChunkFlagDeflate = 0x01;
        internal const byte FrameKindKeyframe = 0x01;
        internal const byte FrameKindDelta = 0x02;

        internal static readonly byte[] FileMagic = new byte[]
        {
            (byte)'A', (byte)'P', (byte)'R', (byte)'E',
            (byte)'P', (byte)'L', (byte)'A', (byte)'Y'
        };

        private readonly object _lock = new object();
        private readonly bool _compress;
        private readonly List<UnifiedTelemetryFrame> _chunkFrames;
        private readonly MemoryStream _chunkPayloadStream;
        private readonly BinaryWriter _chunkWriter;

        private FileStream _stream;
        private long _framesWritten;
        private bool _disposed;

        public string FilePath { get; private set; }
        public int KeyframeInterval { get; private set; }
        public Exception LastDisposeError { get; private set; }

        public long FramesWritten
        {
            get
            {
                lock (_lock)
                {
                    return _framesWritten;
                }
            }
        }

        public BinaryDeltaReplaySink(string filePath, int keyframeInterval = 60, bool compress = true)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("File path must not be empty.", "filePath");
            }

            FilePath = filePath;
            if (keyframeInterval < 1) keyframeInterval = 1;
            else if (keyframeInterval > ushort.MaxValue) keyframeInterval = ushort.MaxValue;
            KeyframeInterval = keyframeInterval;
            _compress = compress;

            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            _chunkFrames = new List<UnifiedTelemetryFrame>(KeyframeInterval);
            try
            {
                _chunkPayloadStream = new MemoryStream(16384);
                _chunkWriter = new BinaryWriter(_chunkPayloadStream, BinaryCodec.Utf8NoBom, true);
                _stream = new FileStream(
                    filePath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.ReadWrite | FileShare.Delete);

                WriteFileHeader(_stream, KeyframeInterval, compress);
                _stream.Flush();
            }
            catch
            {
                if (_stream != null)
                {
                    try { _stream.Dispose(); } catch { }
                    _stream = null;
                }
                if (_chunkWriter != null)
                {
                    try { _chunkWriter.Dispose(); } catch { }
                    _chunkWriter = null;
                }
                if (_chunkPayloadStream != null)
                {
                    try { _chunkPayloadStream.Dispose(); } catch { }
                    _chunkPayloadStream = null;
                }
                throw;
            }
        }

        public static BinaryDeltaReplaySink CreateTimestamped(
            string outputDir,
            string filePrefix,
            int keyframeInterval = 60,
            bool compress = true)
        {
            string dir = string.IsNullOrWhiteSpace(outputDir) ? "captures" : outputDir.Trim();
            string prefix = string.IsNullOrWhiteSpace(filePrefix) ? "apsil_replay" : filePrefix.Trim();

            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            DateTime now = DateTime.UtcNow;
            string baseName = prefix + "_" + now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string candidate = Path.Combine(dir, baseName + ".apreplay");

            if (File.Exists(candidate))
            {
                string msName = prefix + "_" + now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
                candidate = Path.Combine(dir, msName + ".apreplay");
                int idx = 1;
                while (File.Exists(candidate))
                {
                    candidate = Path.Combine(dir, msName + "_" + idx.ToString(CultureInfo.InvariantCulture) + ".apreplay");
                    idx++;
                }
            }

            return new BinaryDeltaReplaySink(candidate, keyframeInterval, compress);
        }

        public void OnFrame(UnifiedTelemetryFrame frame)
        {
            if (frame == null) return;

            lock (_lock)
            {
                if (_disposed || _stream == null) return;

                _chunkFrames.Add(BinaryCodec.CloneFrame(frame));
                _framesWritten++;

                if (_chunkFrames.Count >= KeyframeInterval)
                {
                    EmitChunkLocked(false);
                }
            }
        }

        public void Flush()
        {
            lock (_lock)
            {
                if (_disposed || _stream == null) return;
                if (_chunkFrames.Count > 0)
                {
                    EmitChunkLocked(true);
                }
                else
                {
                    _stream.Flush();
                }
            }
        }

        public void Dispose()
        {
            IOException flushError = null;
            lock (_lock)
            {
                if (_disposed) return;

                try
                {
                    if (_stream != null)
                    {
                        if (_chunkFrames.Count > 0)
                        {
                            EmitChunkLocked(true);
                        }
                        else
                        {
                            _stream.Flush();
                        }
                    }
                }
                catch (IOException ex)
                {
                    flushError = ex;
                    LastDisposeError = ex;
                }
                catch (ObjectDisposedException)
                {
                }
                finally
                {
                    _disposed = true;
                    _chunkFrames.Clear();

                    if (_chunkWriter != null)
                    {
                        try { _chunkWriter.Dispose(); } catch { }
                    }
                    if (_chunkPayloadStream != null)
                    {
                        try { _chunkPayloadStream.Dispose(); } catch { }
                    }
                    if (_stream != null)
                    {
                        try { _stream.Dispose(); } catch { }
                        _stream = null;
                    }
                }
            }
            if (flushError != null)
            {
                throw flushError;
            }
        }

        private static void WriteFileHeader(Stream stream, int keyframeInterval, bool compress)
        {
            byte[] header = new byte[16];
            Buffer.BlockCopy(FileMagic, 0, header, 0, 8);
            BinaryCodec.WriteUInt16LE(header, 8, FormatVersion);
            BinaryCodec.WriteUInt16LE(header, 10, compress ? HeaderFlagCompress : (ushort)0);
            BinaryCodec.WriteUInt32LE(header, 12, (uint)keyframeInterval);
            stream.Write(header, 0, 16);
        }

        private void EmitChunkLocked(bool flushStream)
        {
            if (_chunkFrames.Count == 0 || _stream == null) return;

            int frameCount = _chunkFrames.Count;
            _chunkPayloadStream.SetLength(0);
            _chunkPayloadStream.Position = 0;

            FrameCodecState state = new FrameCodecState();
            for (int i = 0; i < frameCount; i++)
            {
                bool isKeyframe = (i == 0);
                if (isKeyframe)
                {
                    state.Reset();
                }
                BinaryCodec.EncodeFrame(_chunkWriter, _chunkFrames[i], isKeyframe, state);
            }
            _chunkWriter.Flush();

            byte[] rawBytes = _chunkPayloadStream.GetBuffer();
            int rawLen = (int)_chunkPayloadStream.Length;

            byte chunkFlags = 0x00;
            byte[] storedBytes = rawBytes;
            int storedLen = rawLen;

            if (_compress && rawLen > 0)
            {
                using (MemoryStream compressedStream = new MemoryStream(rawLen))
                {
                    using (DeflateStream deflate = new DeflateStream(compressedStream, CompressionMode.Compress, true))
                    {
                        deflate.Write(rawBytes, 0, rawLen);
                    }

                    int compLen = (int)compressedStream.Length;
                    if (compLen > 0 && compLen < rawLen)
                    {
                        chunkFlags = ChunkFlagDeflate;
                        storedBytes = compressedStream.GetBuffer();
                        storedLen = compLen;
                    }
                }
            }

            // Write 15-byte chunk header + payload in one contiguous header write + payload write
            byte[] chunkHeader = new byte[15];
            BinaryCodec.WriteUInt32LE(chunkHeader, 0, ChunkMagic);
            chunkHeader[4] = chunkFlags;
            BinaryCodec.WriteUInt16LE(chunkHeader, 5, (ushort)frameCount);
            BinaryCodec.WriteUInt32LE(chunkHeader, 7, (uint)rawLen);
            BinaryCodec.WriteUInt32LE(chunkHeader, 11, (uint)storedLen);

            _stream.Write(chunkHeader, 0, 15);
            if (storedLen > 0)
            {
                _stream.Write(storedBytes, 0, storedLen);
            }

            if (flushStream)
            {
                _stream.Flush();
            }

            _chunkFrames.Clear();
        }
    }

    public sealed class ReplayReadResult
    {
        public List<UnifiedTelemetryFrame> Frames { get; set; }
        public int CorruptChunkCount { get; set; }

        public ReplayReadResult()
        {
            Frames = new List<UnifiedTelemetryFrame>();
        }
    }

    public static class BinaryDeltaReplayReader
    {
        private const int MaxChunkPayloadBytes = 64 * 1024 * 1024;
        [ThreadStatic]
        private static int _lastCorruptChunkCount;

        public static int LastCorruptChunkCount
        {
            get { return _lastCorruptChunkCount; }
        }

        public static IList<UnifiedTelemetryFrame> ReadAll(string filePath)
        {
            List<UnifiedTelemetryFrame> frames = new List<UnifiedTelemetryFrame>();
            foreach (UnifiedTelemetryFrame frame in EnumerateFrames(filePath))
            {
                frames.Add(frame);
            }
            return frames;
        }

        public static ReplayReadResult ReadAllWithDiagnostics(string filePath)
        {
            ReplayReadResult result = new ReplayReadResult();
            foreach (UnifiedTelemetryFrame frame in EnumerateFrames(filePath))
            {
                result.Frames.Add(frame);
            }
            result.CorruptChunkCount = _lastCorruptChunkCount;
            return result;
        }

        public static IEnumerable<UnifiedTelemetryFrame> EnumerateFrames(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("File path must not be empty.", "filePath");
            }

            using (FileStream fs = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            {
                foreach (UnifiedTelemetryFrame frame in ReadFrames(fs, null))
                {
                    yield return frame;
                }
            }
        }

        public static IEnumerable<UnifiedTelemetryFrame> ReadFrames(Stream stream)
        {
            return ReadFrames(stream, null);
        }

        public static IEnumerable<UnifiedTelemetryFrame> ReadFrames(Stream stream, Action<int> onCorruptChunk)
        {
            if (stream == null)
            {
                throw new ArgumentNullException("stream");
            }

            _lastCorruptChunkCount = 0;
            int corruptCount = 0;

            byte[] header = new byte[16];
            int headerRead = ReadExactAllowEof(stream, header, 0, 16);
            if (headerRead < 16)
            {
                yield break;
            }

            for (int i = 0; i < 8; i++)
            {
                if (header[i] != BinaryDeltaReplaySink.FileMagic[i])
                {
                    throw new InvalidDataException("Invalid .apreplay file magic.");
                }
            }

            ushort version = BinaryCodec.ReadUInt16LE(header, 8);
            if (version < BinaryDeltaReplaySink.FormatVersionV1 ||
                version > BinaryDeltaReplaySink.FormatVersion)
            {
                throw new InvalidDataException("Unsupported .apreplay format version: " + version.ToString(CultureInfo.InvariantCulture));
            }

            byte[] chunkHeader = new byte[15];
            bool havePreloadedHeader = false;
            long currentChunkStartPos = -1L;

            while (true)
            {
                if (!havePreloadedHeader)
                {
                    currentChunkStartPos = stream.CanSeek ? stream.Position : -1L;
                    int chRead = ReadExactAllowEof(stream, chunkHeader, 0, 15);
                    if (chRead < 15)
                    {
                        // Clean EOF between chunks or truncated trailing chunk header on crash
                        yield break;
                    }
                }
                havePreloadedHeader = false;

                uint magic = BinaryCodec.ReadUInt32LE(chunkHeader, 0);
                if (magic != BinaryDeltaReplaySink.ChunkMagic)
                {
                    corruptCount++;
                    _lastCorruptChunkCount = corruptCount;
                    if (onCorruptChunk != null) onCorruptChunk(corruptCount);
                    if (!TryResyncToNextChunkMagic(stream, currentChunkStartPos, chunkHeader, 1, null, out currentChunkStartPos))
                    {
                        yield break;
                    }
                    havePreloadedHeader = true;
                    continue;
                }

                byte chunkFlags = chunkHeader[4];
                ushort frameCount = BinaryCodec.ReadUInt16LE(chunkHeader, 5);
                uint uncompressedLen = BinaryCodec.ReadUInt32LE(chunkHeader, 7);
                uint storedLen = BinaryCodec.ReadUInt32LE(chunkHeader, 11);

                if (uncompressedLen > MaxChunkPayloadBytes ||
                    storedLen > MaxChunkPayloadBytes)
                {
                    throw new InvalidDataException("Invalid chunk dimensions in .apreplay stream.");
                }
                if (frameCount == 0)
                {
                    corruptCount++;
                    _lastCorruptChunkCount = corruptCount;
                    if (onCorruptChunk != null) onCorruptChunk(corruptCount);
                    if (!TryResyncToNextChunkMagic(stream, currentChunkStartPos, chunkHeader, 1, null, out currentChunkStartPos))
                    {
                        yield break;
                    }
                    havePreloadedHeader = true;
                    continue;
                }

                byte[] storedBuf = new byte[storedLen];
                int payloadRead = ReadExactAllowEof(stream, storedBuf, 0, (int)storedLen);
                if (payloadRead < (int)storedLen)
                {
                    // Truncated trailing chunk payload on crash
                    yield break;
                }

                List<UnifiedTelemetryFrame> chunkFrames;
                if (!TryDecodeChunk(chunkFlags, frameCount, (int)uncompressedLen, storedBuf, out chunkFrames))
                {
                    corruptCount++;
                    _lastCorruptChunkCount = corruptCount;
                    if (onCorruptChunk != null) onCorruptChunk(corruptCount);
                    if (!TryResyncToNextChunkMagic(stream, currentChunkStartPos, chunkHeader, 1, storedBuf, out currentChunkStartPos))
                    {
                        yield break;
                    }
                    havePreloadedHeader = true;
                    continue;
                }

                for (int i = 0; i < chunkFrames.Count; i++)
                {
                    yield return chunkFrames[i];
                }
            }
        }

        private static bool TryResyncToNextChunkMagic(
            Stream stream,
            long badChunkStartPos,
            byte[] headerBuf,
            int headerStartOffset,
            byte[] extraBuf,
            out long foundChunkStartPos)
        {
            foundChunkStartPos = -1L;
            if (stream.CanSeek && badChunkStartPos >= 0L)
            {
                long scanPos = badChunkStartPos + 1L;
                stream.Position = scanPos;
                byte[] scanBuf = new byte[4096];
                int carry = 0;
                while (true)
                {
                    int read = stream.Read(scanBuf, carry, scanBuf.Length - carry);
                    if (read <= 0) return false;
                    int total = carry + read;
                    for (int i = 0; i <= total - 4; i++)
                    {
                        if (scanBuf[i] == 0x43 && scanBuf[i + 1] == 0x48 && scanBuf[i + 2] == 0x4E && scanBuf[i + 3] == 0x4B)
                        {
                            foundChunkStartPos = scanPos + i;
                            stream.Position = foundChunkStartPos;
                            return ReadExactAllowEof(stream, headerBuf, 0, 15) == 15;
                        }
                    }
                    if (total >= 3)
                    {
                        Buffer.BlockCopy(scanBuf, total - 3, scanBuf, 0, 3);
                        scanPos += total - 3;
                        carry = 3;
                    }
                    else
                    {
                        carry = total;
                    }
                }
            }

            // Non-seekable fallback: scan remaining unread bytes from headerBuf/extraBuf then stream.
            List<byte> carryBytes = new List<byte>(32 + (extraBuf != null ? extraBuf.Length : 0));
            for (int i = headerStartOffset; i < 15; i++) carryBytes.Add(headerBuf[i]);
            if (extraBuf != null)
            {
                for (int i = 0; i < extraBuf.Length; i++) carryBytes.Add(extraBuf[i]);
            }
            for (int i = 0; i <= carryBytes.Count - 4; i++)
            {
                if (carryBytes[i] == 0x43 && carryBytes[i + 1] == 0x48 && carryBytes[i + 2] == 0x4E && carryBytes[i + 3] == 0x4B)
                {
                    int avail = carryBytes.Count - i;
                    int copy = Math.Min(15, avail);
                    for (int k = 0; k < copy; k++) headerBuf[k] = carryBytes[i + k];
                    return copy == 15 || ReadExactAllowEof(stream, headerBuf, copy, 15 - copy) == (15 - copy);
                }
            }
            int keep = Math.Min(3, carryBytes.Count);
            byte[] tail = new byte[4096];
            for (int k = 0; k < keep; k++) tail[k] = carryBytes[carryBytes.Count - keep + k];
            int carryLen = keep;
            while (true)
            {
                int read = stream.Read(tail, carryLen, tail.Length - carryLen);
                if (read <= 0) return false;
                int total = carryLen + read;
                for (int i = 0; i <= total - 4; i++)
                {
                    if (tail[i] == 0x43 && tail[i + 1] == 0x48 && tail[i + 2] == 0x4E && tail[i + 3] == 0x4B)
                    {
                        int avail = total - i;
                        int copy = Math.Min(15, avail);
                        Buffer.BlockCopy(tail, i, headerBuf, 0, copy);
                        return copy == 15 || ReadExactAllowEof(stream, headerBuf, copy, 15 - copy) == (15 - copy);
                    }
                }
                if (total >= 3)
                {
                    Buffer.BlockCopy(tail, total - 3, tail, 0, 3);
                    carryLen = 3;
                }
                else
                {
                    carryLen = total;
                }
            }
        }

        private static bool TryDecodeChunk(
            byte chunkFlags,
            ushort frameCount,
            int uncompressedLen,
            byte[] storedBuf,
            out List<UnifiedTelemetryFrame> frames)
        {
            frames = null;

            byte[] rawBuf;
            if ((chunkFlags & BinaryDeltaReplaySink.ChunkFlagDeflate) != 0)
            {
                rawBuf = new byte[uncompressedLen];
                try
                {
                    using (MemoryStream compMs = new MemoryStream(storedBuf, false))
                    using (DeflateStream deflate = new DeflateStream(compMs, CompressionMode.Decompress))
                    {
                        int total = 0;
                        while (total < uncompressedLen)
                        {
                            int n = deflate.Read(rawBuf, total, uncompressedLen - total);
                            if (n <= 0) break;
                            total += n;
                        }
                        if (total < uncompressedLen)
                        {
                            return false;
                        }
                    }
                }
                catch (InvalidDataException)
                {
                    return false;
                }
                catch (EndOfStreamException)
                {
                    return false;
                }
            }
            else
            {
                if (storedBuf.Length < uncompressedLen)
                {
                    return false;
                }
                rawBuf = storedBuf;
            }

            List<UnifiedTelemetryFrame> decoded = new List<UnifiedTelemetryFrame>(frameCount);
            try
            {
                using (MemoryStream rawMs = new MemoryStream(rawBuf, 0, uncompressedLen, false))
                using (BinaryReader reader = new BinaryReader(rawMs, BinaryCodec.Utf8NoBom))
                {
                    FrameCodecState state = new FrameCodecState();
                    for (int i = 0; i < frameCount; i++)
                    {
                        UnifiedTelemetryFrame frame = BinaryCodec.DecodeFrame(reader, state);
                        decoded.Add(frame);
                    }
                }
            }
            catch (EndOfStreamException)
            {
                return false;
            }

            frames = decoded;
            return true;
        }

        private static int ReadExactAllowEof(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0)
                {
                    break;
                }
                total += read;
            }
            return total;
        }
    }

    internal sealed class FrameCodecState
    {
        public UnifiedTelemetryFrame PrevFrame;
        public long PrevTimestampUtcTicks;

        // Last-non-null predictors across nullable transitions
        public long LastGrpcGameTimeUnixMs;
        public long LastUniverseTimeUnixMs;
        public ulong LastGrpcSeq;
        public double LastGrpcAgeMs;
        public double LastClockOffsetMs;
        public double LastOcrPosCtcConf;
        public double LastOcrCamDirCtcConf;

        public Vec3 LastWorldPosM;
        public Vec3 LastWorldPosRawM;
        public Vec3 LastSolarPosM;
        public Vec3 LastShipLocalPosM;
        public double LastRadiusM;
        public double LastElevationM;
        public double LastAltitudeM;
        public double LastAglM;

        public double LastOcrSpeedMps;
        public Vec3 LastOcrVelocityMps;
        public double LastGrpcSpeedMps;
        public double LastVerticalSpeedMps;
        public double LastHeadingDeg;
        public double LastGCurrent;
        public double LastBoostReserves;

        public Vec3 LastCamDir;
        public double LastFovDeg;
        public Vec3 LastCamDirRaw;
        public double LastFocalMm;

        public double LastActorHealth;
        public double LastActorHealthMax;
        public double LastActorOxygen;
        public double LastActorHeartRate;
        public double LastActorExternalTempC;
        public double LastActorGravity;
        public double LastActorPressure;

        public double LastVehicleHealth;
        public double LastVehicleShieldLevel;
        public double LastVehicleGunfire;

        public FrameCodecState()
        {
            Reset();
        }

        public void Reset()
        {
            PrevFrame = new UnifiedTelemetryFrame();
            PrevTimestampUtcTicks = 0L;

            LastGrpcGameTimeUnixMs = 0L;
            LastUniverseTimeUnixMs = 0L;
            LastGrpcSeq = 0UL;
            LastGrpcAgeMs = 0.0;
            LastClockOffsetMs = 0.0;
            LastOcrPosCtcConf = 0.0;
            LastOcrCamDirCtcConf = 0.0;

            LastWorldPosM = new Vec3(0.0, 0.0, 0.0);
            LastWorldPosRawM = new Vec3(0.0, 0.0, 0.0);
            LastSolarPosM = new Vec3(0.0, 0.0, 0.0);
            LastShipLocalPosM = new Vec3(0.0, 0.0, 0.0);
            LastRadiusM = 0.0;
            LastElevationM = 0.0;
            LastAltitudeM = 0.0;
            LastAglM = 0.0;

            LastOcrSpeedMps = 0.0;
            LastOcrVelocityMps = new Vec3(0.0, 0.0, 0.0);
            LastGrpcSpeedMps = 0.0;
            LastVerticalSpeedMps = 0.0;
            LastHeadingDeg = 0.0;
            LastGCurrent = 0.0;
            LastBoostReserves = 0.0;

            LastCamDir = new Vec3(0.0, 0.0, 0.0);
            LastFovDeg = 0.0;
            LastCamDirRaw = new Vec3(0.0, 0.0, 0.0);
            LastFocalMm = 0.0;

            LastActorHealth = 0.0;
            LastActorHealthMax = 0.0;
            LastActorOxygen = 0.0;
            LastActorHeartRate = 0.0;
            LastActorExternalTempC = 0.0;
            LastActorGravity = 0.0;
            LastActorPressure = 0.0;

            LastVehicleHealth = 0.0;
            LastVehicleShieldLevel = 0.0;
            LastVehicleGunfire = 0.0;
        }
    }

    internal static class BinaryCodec
    {
        internal static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private const string IsoTimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffffffZ";

        internal static void WriteUInt16LE(byte[] buf, int offset, ushort value)
        {
            buf[offset] = (byte)(value & 0xFF);
            buf[offset + 1] = (byte)((value >> 8) & 0xFF);
        }

        internal static void WriteUInt32LE(byte[] buf, int offset, uint value)
        {
            buf[offset] = (byte)(value & 0xFF);
            buf[offset + 1] = (byte)((value >> 8) & 0xFF);
            buf[offset + 2] = (byte)((value >> 16) & 0xFF);
            buf[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        internal static ushort ReadUInt16LE(byte[] buf, int offset)
        {
            return (ushort)(buf[offset] | (buf[offset + 1] << 8));
        }

        internal static uint ReadUInt32LE(byte[] buf, int offset)
        {
            return (uint)(buf[offset] |
                         (buf[offset + 1] << 8) |
                         (buf[offset + 2] << 16) |
                         (buf[offset + 3] << 24));
        }

        internal static void EncodeFrame(
            BinaryWriter w,
            UnifiedTelemetryFrame cur,
            bool isKeyframe,
            FrameCodecState state)
        {
            UnifiedTelemetryFrame prev = state.PrevFrame;

            w.Write(isKeyframe ? BinaryDeltaReplaySink.FrameKindKeyframe : BinaryDeltaReplaySink.FrameKindDelta);

            // Section 0: Root (7 fields)
            byte rootMask = ComputeRootMask(cur, prev);

            // Section 1: SourceStatus
            bool srcPresent = cur.SourceStatus != null;
            bool srcSectionChanged = (prev.SourceStatus == null) != (cur.SourceStatus == null);
            byte srcMask = 0;
            if (srcPresent)
            {
                SourceStatusSection prevSrc = prev.SourceStatus ?? new SourceStatusSection();
                srcMask = ComputeSourceStatusMask(cur.SourceStatus, prevSrc);
                if (srcMask != 0) srcSectionChanged = true;
            }

            // Section 2: Identity
            bool idPresent = cur.Identity != null;
            bool idSectionChanged = (prev.Identity == null) != (cur.Identity == null);
            byte idMask = 0;
            if (idPresent)
            {
                IdentitySection prevId = prev.Identity ?? new IdentitySection();
                idMask = ComputeIdentityMask(cur.Identity, prevId);
                if (idMask != 0) idSectionChanged = true;
            }

            // Section 3: Location
            bool locPresent = cur.Location != null;
            bool locSectionChanged = (prev.Location == null) != (cur.Location == null);
            ushort locMask = 0;
            if (locPresent)
            {
                LocationSection prevLoc = prev.Location ?? new LocationSection();
                locMask = ComputeLocationMask(cur.Location, prevLoc);
                if (locMask != 0) locSectionChanged = true;
            }

            // Section 4: Movement
            bool movPresent = cur.Movement != null;
            bool movSectionChanged = (prev.Movement == null) != (cur.Movement == null);
            ushort movMask = 0;
            if (movPresent)
            {
                MovementSection prevMov = prev.Movement ?? new MovementSection();
                movMask = ComputeMovementMask(cur.Movement, prevMov);
                if (movMask != 0) movSectionChanged = true;
            }

            // Section 5: Look
            bool lookPresent = cur.Look != null;
            bool lookSectionChanged = (prev.Look == null) != (cur.Look == null);
            byte lookMask = 0;
            if (lookPresent)
            {
                LookSection prevLook = prev.Look ?? new LookSection();
                lookMask = ComputeLookMask(cur.Look, prevLook);
                if (lookMask != 0) lookSectionChanged = true;
            }

            // Section 6: Actor
            bool actorPresent = cur.Actor != null;
            bool actorSectionChanged = (prev.Actor == null) != (cur.Actor == null);
            byte actorMask = 0;
            if (actorPresent)
            {
                ActorSection prevActor = prev.Actor ?? new ActorSection();
                actorMask = ComputeActorMask(cur.Actor, prevActor);
                if (actorMask != 0) actorSectionChanged = true;
            }

            // Section 7: Vehicle
            bool vehPresent = cur.Vehicle != null;
            bool vehSectionChanged = (prev.Vehicle == null) != (cur.Vehicle == null);
            ushort vehMask = 0;
            if (vehPresent)
            {
                VehicleSection prevVeh = prev.Vehicle ?? new VehicleSection();
                vehMask = ComputeVehicleMask(cur.Vehicle, prevVeh);
                if (vehMask != 0) vehSectionChanged = true;
            }

            // Section 8: Events
            bool eventsChanged = !AreStringListsEqual(cur.Events, prev.Events);

            // Section 9: Combat (v2)
            bool combatPresent = cur.Combat != null;
            bool combatSectionChanged = (prev.Combat == null) != (cur.Combat == null);
            ushort combatMask = 0;
            if (combatPresent)
            {
                CombatSection prevCombat = prev.Combat ?? new CombatSection();
                combatMask = ComputeCombatMask(cur.Combat, prevCombat);
                if (combatMask != 0) combatSectionChanged = true;
            }

            // Section 10: CombatEvents (v2)
            bool combatEventsChanged = !AreStringListsEqual(cur.CombatEvents, prev.CombatEvents);

            // Section 11: V0.4 Extended Context (Game, Jurisdiction, Actor vitals/gravity/pressure, Vehicle doors/power)
            ushort extMask = ComputeV04ExtMask(cur, prev);

            // Section 12: V0.5 Clock Sync Extension (SourceStatus.ClockOffsetMs, SourceStatus.ClockSyncSource)
            byte v05ClockMask = ComputeV05ClockExtMask(cur, prev);

            // Section 13: V0.6 OCR Quality / Sensor Uncertainty Extension (Étage A)
            byte v06OcrQualityMask = ComputeV06OcrQualityExtMask(cur, prev);

            ushort sectionMask = 0;
            if (rootMask != 0) sectionMask |= 1 << 0;
            if (srcSectionChanged) sectionMask |= 1 << 1;
            if (idSectionChanged) sectionMask |= 1 << 2;
            if (locSectionChanged) sectionMask |= 1 << 3;
            if (movSectionChanged) sectionMask |= 1 << 4;
            if (lookSectionChanged) sectionMask |= 1 << 5;
            if (actorSectionChanged) sectionMask |= 1 << 6;
            if (vehSectionChanged) sectionMask |= 1 << 7;
            if (eventsChanged) sectionMask |= 1 << 8;
            if (combatSectionChanged) sectionMask |= 1 << 9;
            if (combatEventsChanged) sectionMask |= 1 << 10;
            if (extMask != 0) sectionMask |= 1 << 11;
            if (v05ClockMask != 0) sectionMask |= 1 << 12;
            if (v06OcrQualityMask != 0) sectionMask |= 1 << 13;

            w.Write(sectionMask);

            if ((sectionMask & (1 << 0)) != 0)
            {
                WriteRootSection(w, rootMask, cur, prev, state);
            }
            if ((sectionMask & (1 << 1)) != 0)
            {
                w.Write(srcPresent ? (byte)1 : (byte)0);
                if (srcPresent)
                {
                    WriteSourceStatusSection(w, srcMask, cur.SourceStatus, prev.SourceStatus ?? new SourceStatusSection(), state);
                }
            }
            if ((sectionMask & (1 << 2)) != 0)
            {
                w.Write(idPresent ? (byte)1 : (byte)0);
                if (idPresent)
                {
                    WriteIdentitySection(w, idMask, cur.Identity);
                }
            }
            if ((sectionMask & (1 << 3)) != 0)
            {
                w.Write(locPresent ? (byte)1 : (byte)0);
                if (locPresent)
                {
                    WriteLocationSection(w, locMask, cur.Location, state);
                }
            }
            if ((sectionMask & (1 << 4)) != 0)
            {
                w.Write(movPresent ? (byte)1 : (byte)0);
                if (movPresent)
                {
                    WriteMovementSection(w, movMask, cur.Movement, state);
                }
            }
            if ((sectionMask & (1 << 5)) != 0)
            {
                w.Write(lookPresent ? (byte)1 : (byte)0);
                if (lookPresent)
                {
                    WriteLookSection(w, lookMask, cur.Look, state);
                }
            }
            if ((sectionMask & (1 << 6)) != 0)
            {
                w.Write(actorPresent ? (byte)1 : (byte)0);
                if (actorPresent)
                {
                    WriteActorSection(w, actorMask, cur.Actor, state);
                }
            }
            if ((sectionMask & (1 << 7)) != 0)
            {
                w.Write(vehPresent ? (byte)1 : (byte)0);
                if (vehPresent)
                {
                    WriteVehicleSection(w, vehMask, cur.Vehicle, state);
                }
            }
            if ((sectionMask & (1 << 8)) != 0)
            {
                WriteStringList(w, cur.Events);
            }
            if ((sectionMask & (1 << 9)) != 0)
            {
                w.Write(combatPresent ? (byte)1 : (byte)0);
                if (combatPresent)
                {
                    WriteCombatSection(w, combatMask, cur.Combat);
                }
            }
            if ((sectionMask & (1 << 10)) != 0)
            {
                WriteStringList(w, cur.CombatEvents);
            }
            if ((sectionMask & (1 << 11)) != 0)
            {
                WriteV04ExtSection(w, extMask, cur, state);
            }
            if ((sectionMask & (1 << 12)) != 0)
            {
                WriteV05ClockExtSection(w, v05ClockMask, cur, state);
            }
            if ((sectionMask & (1 << 13)) != 0)
            {
                WriteV06OcrQualityExtSection(w, v06OcrQualityMask, cur, state);
            }

            state.PrevFrame = cur;
        }

        internal static UnifiedTelemetryFrame DecodeFrame(BinaryReader r, FrameCodecState state)
        {
            byte kind = r.ReadByte();
            if (kind == BinaryDeltaReplaySink.FrameKindKeyframe)
            {
                state.Reset();
            }
            else if (kind != BinaryDeltaReplaySink.FrameKindDelta)
            {
                throw new InvalidDataException("Unexpected frame kind: " + kind.ToString(CultureInfo.InvariantCulture));
            }

            UnifiedTelemetryFrame frame = CloneFrame(state.PrevFrame);
            ushort sectionMask = r.ReadUInt16();

            if ((sectionMask & (1 << 0)) != 0)
            {
                ReadRootSection(r, frame, state);
            }
            if ((sectionMask & (1 << 1)) != 0)
            {
                byte presence = r.ReadByte();
                if (presence == 0)
                {
                    frame.SourceStatus = null;
                }
                else
                {
                    if (frame.SourceStatus == null) frame.SourceStatus = new SourceStatusSection();
                    ReadSourceStatusSection(r, frame.SourceStatus, state);
                }
            }
            if ((sectionMask & (1 << 2)) != 0)
            {
                byte presence = r.ReadByte();
                if (presence == 0)
                {
                    frame.Identity = null;
                }
                else
                {
                    if (frame.Identity == null) frame.Identity = new IdentitySection();
                    ReadIdentitySection(r, frame.Identity);
                }
            }
            if ((sectionMask & (1 << 3)) != 0)
            {
                byte presence = r.ReadByte();
                if (presence == 0)
                {
                    frame.Location = null;
                }
                else
                {
                    if (frame.Location == null) frame.Location = new LocationSection();
                    ReadLocationSection(r, frame.Location, state);
                }
            }
            if ((sectionMask & (1 << 4)) != 0)
            {
                byte presence = r.ReadByte();
                if (presence == 0)
                {
                    frame.Movement = null;
                }
                else
                {
                    if (frame.Movement == null) frame.Movement = new MovementSection();
                    ReadMovementSection(r, frame.Movement, state);
                }
            }
            if ((sectionMask & (1 << 5)) != 0)
            {
                byte presence = r.ReadByte();
                if (presence == 0)
                {
                    frame.Look = null;
                }
                else
                {
                    if (frame.Look == null) frame.Look = new LookSection();
                    ReadLookSection(r, frame.Look, state);
                }
            }
            if ((sectionMask & (1 << 6)) != 0)
            {
                byte presence = r.ReadByte();
                if (presence == 0)
                {
                    frame.Actor = null;
                }
                else
                {
                    if (frame.Actor == null) frame.Actor = new ActorSection();
                    ReadActorSection(r, frame.Actor, state);
                }
            }
            if ((sectionMask & (1 << 7)) != 0)
            {
                byte presence = r.ReadByte();
                if (presence == 0)
                {
                    frame.Vehicle = null;
                }
                else
                {
                    if (frame.Vehicle == null) frame.Vehicle = new VehicleSection();
                    ReadVehicleSection(r, frame.Vehicle, state);
                }
            }
            if ((sectionMask & (1 << 8)) != 0)
            {
                frame.Events = ReadStringList(r);
            }
            if ((sectionMask & (1 << 9)) != 0)
            {
                byte presence = r.ReadByte();
                if (presence == 0)
                {
                    frame.Combat = null;
                }
                else
                {
                    if (frame.Combat == null) frame.Combat = new CombatSection();
                    ReadCombatSection(r, frame.Combat);
                }
            }
            if ((sectionMask & (1 << 10)) != 0)
            {
                frame.CombatEvents = ReadStringList(r);
            }
            if ((sectionMask & (1 << 11)) != 0)
            {
                ReadV04ExtSection(r, frame, state);
            }
            if ((sectionMask & (1 << 12)) != 0)
            {
                ReadV05ClockExtSection(r, frame, state);
            }
            if ((sectionMask & (1 << 13)) != 0)
            {
                ReadV06OcrQualityExtSection(r, frame, state);
            }

            state.PrevFrame = CloneFrame(frame);
            return frame;
        }

        private static ushort ComputeV04ExtMask(UnifiedTelemetryFrame cur, UnifiedTelemetryFrame prev)
        {
            GameSection cg = cur.Game ?? new GameSection();
            GameSection pg = prev.Game ?? new GameSection();
            LocationSection cl = cur.Location ?? new LocationSection();
            LocationSection pl = prev.Location ?? new LocationSection();
            ActorSection ca = cur.Actor ?? new ActorSection();
            ActorSection pa = prev.Actor ?? new ActorSection();
            VehicleSection cv = cur.Vehicle ?? new VehicleSection();
            VehicleSection pv = prev.Vehicle ?? new VehicleSection();

            ushort mask = 0;
            if (!string.Equals(cg.State, pg.State, StringComparison.Ordinal)) mask |= 1 << 0;
            if (!string.Equals(cg.GameMode, pg.GameMode, StringComparison.Ordinal)) mask |= 1 << 1;
            if (!NullableBoolEqual(cg.MenuOpen, pg.MenuOpen)) mask |= 1 << 2;
            if (!string.Equals(cg.ShardName, pg.ShardName, StringComparison.Ordinal)) mask |= 1 << 3;
            if (!string.Equals(cl.Jurisdiction, pl.Jurisdiction, StringComparison.Ordinal)) mask |= 1 << 4;
            if (!NullableDoublesBitEqual(ca.Gravity, pa.Gravity)) mask |= 1 << 5;
            if (!NullableDoublesBitEqual(ca.Pressure, pa.Pressure)) mask |= 1 << 6;
            if (!NullableDoublesBitEqual(ca.Oxygen, pa.Oxygen)) mask |= 1 << 7;
            if (!NullableDoublesBitEqual(ca.HealthMax, pa.HealthMax)) mask |= 1 << 8;
            if (!string.Equals(cv.DoorsOpen, pv.DoorsOpen, StringComparison.Ordinal)) mask |= 1 << 9;
            if (!NullableBoolEqual(cv.GravityGenerators, pv.GravityGenerators)) mask |= 1 << 10;
            if (!NullableBoolEqual(cv.LifeSupport, pv.LifeSupport)) mask |= 1 << 11;
            return mask;
        }

        private static void WriteV04ExtSection(BinaryWriter w, ushort mask, UnifiedTelemetryFrame cur, FrameCodecState state)
        {
            GameSection cg = cur.Game ?? new GameSection();
            LocationSection cl = cur.Location ?? new LocationSection();
            ActorSection ca = cur.Actor ?? new ActorSection();
            VehicleSection cv = cur.Vehicle ?? new VehicleSection();

            w.Write(mask);
            if ((mask & (1 << 0)) != 0) WriteNullableString(w, cg.State);
            if ((mask & (1 << 1)) != 0) WriteNullableString(w, cg.GameMode);
            if ((mask & (1 << 2)) != 0) WriteNullableBool(w, cg.MenuOpen);
            if ((mask & (1 << 3)) != 0) WriteNullableString(w, cg.ShardName);
            if ((mask & (1 << 4)) != 0) WriteNullableString(w, cl.Jurisdiction);
            if ((mask & (1 << 5)) != 0) WriteNullableXorDouble(w, ca.Gravity, ref state.LastActorGravity);
            if ((mask & (1 << 6)) != 0) WriteNullableXorDouble(w, ca.Pressure, ref state.LastActorPressure);
            if ((mask & (1 << 7)) != 0) WriteNullableXorDouble(w, ca.Oxygen, ref state.LastActorOxygen);
            if ((mask & (1 << 8)) != 0) WriteNullableXorDouble(w, ca.HealthMax, ref state.LastActorHealthMax);
            if ((mask & (1 << 9)) != 0) WriteNullableString(w, cv.DoorsOpen);
            if ((mask & (1 << 10)) != 0) WriteNullableBool(w, cv.GravityGenerators);
            if ((mask & (1 << 11)) != 0) WriteNullableBool(w, cv.LifeSupport);
        }

        private static void ReadV04ExtSection(BinaryReader r, UnifiedTelemetryFrame frame, FrameCodecState state)
        {
            ushort mask = r.ReadUInt16();
            if ((mask & 0x000F) != 0 && frame.Game == null) frame.Game = new GameSection();
            if ((mask & (1 << 4)) != 0 && frame.Location == null) frame.Location = new LocationSection();
            if ((mask & 0x01E0) != 0 && frame.Actor == null) frame.Actor = new ActorSection();
            if ((mask & 0x0E00) != 0 && frame.Vehicle == null) frame.Vehicle = new VehicleSection();

            if ((mask & (1 << 0)) != 0) frame.Game.State = ReadNullableString(r);
            if ((mask & (1 << 1)) != 0) frame.Game.GameMode = ReadNullableString(r);
            if ((mask & (1 << 2)) != 0) frame.Game.MenuOpen = ReadNullableBool(r);
            if ((mask & (1 << 3)) != 0) frame.Game.ShardName = ReadNullableString(r);
            if ((mask & (1 << 4)) != 0) frame.Location.Jurisdiction = ReadNullableString(r);
            if ((mask & (1 << 5)) != 0) frame.Actor.Gravity = ReadNullableXorDouble(r, ref state.LastActorGravity);
            if ((mask & (1 << 6)) != 0) frame.Actor.Pressure = ReadNullableXorDouble(r, ref state.LastActorPressure);
            if ((mask & (1 << 7)) != 0) frame.Actor.Oxygen = ReadNullableXorDouble(r, ref state.LastActorOxygen);
            if ((mask & (1 << 8)) != 0) frame.Actor.HealthMax = ReadNullableXorDouble(r, ref state.LastActorHealthMax);
            if ((mask & (1 << 9)) != 0) frame.Vehicle.DoorsOpen = ReadNullableString(r);
            if ((mask & (1 << 10)) != 0) frame.Vehicle.GravityGenerators = ReadNullableBool(r);
            if ((mask & (1 << 11)) != 0) frame.Vehicle.LifeSupport = ReadNullableBool(r);
        }

        private static byte ComputeV05ClockExtMask(UnifiedTelemetryFrame cur, UnifiedTelemetryFrame prev)
        {
            if (cur.SourceStatus == null)
            {
                return 0;
            }
            SourceStatusSection cs = cur.SourceStatus;
            SourceStatusSection ps = prev.SourceStatus ?? new SourceStatusSection();

            byte mask = 0;
            if (!NullableDoublesBitEqual(cs.ClockOffsetMs, ps.ClockOffsetMs)) mask |= 1 << 0;
            if (!string.Equals(cs.ClockSyncSource, ps.ClockSyncSource, StringComparison.Ordinal)) mask |= 1 << 1;
            return mask;
        }

        private static void WriteV05ClockExtSection(BinaryWriter w, byte mask, UnifiedTelemetryFrame cur, FrameCodecState state)
        {
            SourceStatusSection cs = cur.SourceStatus ?? new SourceStatusSection();
            w.Write(mask);
            if ((mask & (1 << 0)) != 0) WriteNullableXorDouble(w, cs.ClockOffsetMs, ref state.LastClockOffsetMs);
            if ((mask & (1 << 1)) != 0) WriteNullableString(w, cs.ClockSyncSource);
        }

        private static void ReadV05ClockExtSection(BinaryReader r, UnifiedTelemetryFrame frame, FrameCodecState state)
        {
            byte mask = r.ReadByte();
            if ((mask & 0x03) != 0 && frame.SourceStatus == null)
            {
                frame.SourceStatus = new SourceStatusSection();
            }
            if ((mask & (1 << 0)) != 0) frame.SourceStatus.ClockOffsetMs = ReadNullableXorDouble(r, ref state.LastClockOffsetMs);
            if ((mask & (1 << 1)) != 0) frame.SourceStatus.ClockSyncSource = ReadNullableString(r);
        }

        private static byte ComputeV06OcrQualityExtMask(UnifiedTelemetryFrame cur, UnifiedTelemetryFrame prev)
        {
            byte mask = 0;
            if (cur.SourceStatus != null)
            {
                SourceStatusSection cs = cur.SourceStatus;
                SourceStatusSection ps = prev.SourceStatus ?? new SourceStatusSection();
                if (!NullableBoolEqual(cs.IsDuplicatePixelFrame, ps.IsDuplicatePixelFrame)) mask |= 1 << 0;
                if (!NullableDoublesBitEqual(cs.OcrPosCtcConf, ps.OcrPosCtcConf)) mask |= 1 << 1;
                if (!NullableDoublesBitEqual(cs.OcrCamDirCtcConf, ps.OcrCamDirCtcConf)) mask |= 1 << 2;
                if (!NullableBoolEqual(cs.CamDirGlitchDetected, ps.CamDirGlitchDetected)) mask |= 1 << 3;
            }
            if (cur.Look != null)
            {
                LookSection cl = cur.Look;
                LookSection pl = prev.Look ?? new LookSection();
                if (!Vec3BitEqual(cl.CamDirRaw, pl.CamDirRaw)) mask |= 1 << 4;
                if (!NullableDoublesBitEqual(cl.FocalMm, pl.FocalMm)) mask |= 1 << 5;
            }
            return mask;
        }

        private static void WriteV06OcrQualityExtSection(BinaryWriter w, byte mask, UnifiedTelemetryFrame cur, FrameCodecState state)
        {
            SourceStatusSection cs = cur.SourceStatus ?? new SourceStatusSection();
            LookSection cl = cur.Look ?? new LookSection();
            w.Write(mask);
            if ((mask & (1 << 0)) != 0) WriteNullableBool(w, cs.IsDuplicatePixelFrame);
            if ((mask & (1 << 1)) != 0) WriteNullableXorDouble(w, cs.OcrPosCtcConf, ref state.LastOcrPosCtcConf);
            if ((mask & (1 << 2)) != 0) WriteNullableXorDouble(w, cs.OcrCamDirCtcConf, ref state.LastOcrCamDirCtcConf);
            if ((mask & (1 << 3)) != 0) WriteNullableBool(w, cs.CamDirGlitchDetected);
            if ((mask & (1 << 4)) != 0) WriteNullableVec3(w, cl.CamDirRaw, ref state.LastCamDirRaw);
            if ((mask & (1 << 5)) != 0) WriteNullableXorDouble(w, cl.FocalMm, ref state.LastFocalMm);
        }

        private static void ReadV06OcrQualityExtSection(BinaryReader r, UnifiedTelemetryFrame frame, FrameCodecState state)
        {
            byte mask = r.ReadByte();
            if ((mask & 0x0F) != 0 && frame.SourceStatus == null)
            {
                frame.SourceStatus = new SourceStatusSection();
            }
            if ((mask & 0x30) != 0 && frame.Look == null)
            {
                frame.Look = new LookSection();
            }
            if ((mask & (1 << 0)) != 0) frame.SourceStatus.IsDuplicatePixelFrame = ReadNullableBool(r);
            if ((mask & (1 << 1)) != 0) frame.SourceStatus.OcrPosCtcConf = ReadNullableXorDouble(r, ref state.LastOcrPosCtcConf);
            if ((mask & (1 << 2)) != 0) frame.SourceStatus.OcrCamDirCtcConf = ReadNullableXorDouble(r, ref state.LastOcrCamDirCtcConf);
            if ((mask & (1 << 3)) != 0) frame.SourceStatus.CamDirGlitchDetected = ReadNullableBool(r);
            if ((mask & (1 << 4)) != 0) frame.Look.CamDirRaw = ReadNullableVec3(r, ref state.LastCamDirRaw);
            if ((mask & (1 << 5)) != 0) frame.Look.FocalMm = ReadNullableXorDouble(r, ref state.LastFocalMm);
        }

        private static byte ComputeRootMask(UnifiedTelemetryFrame cur, UnifiedTelemetryFrame prev)
        {
            byte mask = 0;
            if (!string.Equals(cur.SchemaVersion, prev.SchemaVersion, StringComparison.Ordinal)) mask |= 1 << 0;
            if (!string.Equals(cur.SessionId, prev.SessionId, StringComparison.Ordinal)) mask |= 1 << 1;
            if (cur.FrameSeq != prev.FrameSeq) mask |= 1 << 2;
            if (!string.Equals(cur.TimestampUtc, prev.TimestampUtc, StringComparison.Ordinal)) mask |= 1 << 3;
            if (!DoublesBitEqual(cur.MonotonicMs, prev.MonotonicMs)) mask |= 1 << 4;
            if (!NullableLongEqual(cur.GrpcGameTimeUnixMs, prev.GrpcGameTimeUnixMs)) mask |= 1 << 5;
            if (!NullableLongEqual(cur.UniverseTimeUnixMs, prev.UniverseTimeUnixMs)) mask |= 1 << 6;
            return mask;
        }

        private static void WriteRootSection(
            BinaryWriter w,
            byte mask,
            UnifiedTelemetryFrame cur,
            UnifiedTelemetryFrame prev,
            FrameCodecState state)
        {
            w.Write(mask);
            if ((mask & (1 << 0)) != 0) WriteNullableString(w, cur.SchemaVersion);
            if ((mask & (1 << 1)) != 0) WriteNullableString(w, cur.SessionId);
            if ((mask & (1 << 2)) != 0) WriteZigZagVarint(w, unchecked((long)(cur.FrameSeq - prev.FrameSeq)));
            if ((mask & (1 << 3)) != 0)
            {
                long utcTicks;
                if (TryParseExactIsoTimestampTicks(cur.TimestampUtc, out utcTicks))
                {
                    w.Write((byte)0x01);
                    WriteZigZagVarint(w, unchecked(utcTicks - state.PrevTimestampUtcTicks));
                    state.PrevTimestampUtcTicks = utcTicks;
                }
                else
                {
                    w.Write((byte)0x00);
                    WriteNullableString(w, cur.TimestampUtc);
                }
            }
            if ((mask & (1 << 4)) != 0) WriteXorDouble(w, cur.MonotonicMs, prev.MonotonicMs);
            if ((mask & (1 << 5)) != 0) WriteNullableLong(w, cur.GrpcGameTimeUnixMs, ref state.LastGrpcGameTimeUnixMs);
            if ((mask & (1 << 6)) != 0) WriteNullableLong(w, cur.UniverseTimeUnixMs, ref state.LastUniverseTimeUnixMs);
        }

        private static void ReadRootSection(BinaryReader r, UnifiedTelemetryFrame frame, FrameCodecState state)
        {
            byte mask = r.ReadByte();
            if ((mask & (1 << 0)) != 0) frame.SchemaVersion = ReadNullableString(r);
            if ((mask & (1 << 1)) != 0) frame.SessionId = ReadNullableString(r);
            if ((mask & (1 << 2)) != 0) frame.FrameSeq = unchecked(frame.FrameSeq + (ulong)ReadZigZagVarint(r));
            if ((mask & (1 << 3)) != 0)
            {
                byte mode = r.ReadByte();
                if (mode == 0x01)
                {
                    long delta = ReadZigZagVarint(r);
                    long ticks = unchecked(state.PrevTimestampUtcTicks + delta);
                    if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
                    {
                        throw new InvalidDataException("TimestampUtc ticks out of valid DateTime range.");
                    }
                    state.PrevTimestampUtcTicks = ticks;
                    frame.TimestampUtc = new DateTime(ticks, DateTimeKind.Utc).ToString(IsoTimestampFormat, CultureInfo.InvariantCulture);
                }
                else if (mode == 0x00)
                {
                    frame.TimestampUtc = ReadNullableString(r);
                }
                else
                {
                    throw new InvalidDataException("Invalid TimestampUtc encoding mode.");
                }
            }
            if ((mask & (1 << 4)) != 0) frame.MonotonicMs = ReadXorDouble(r, frame.MonotonicMs);
            if ((mask & (1 << 5)) != 0) frame.GrpcGameTimeUnixMs = ReadNullableLong(r, ref state.LastGrpcGameTimeUnixMs);
            if ((mask & (1 << 6)) != 0) frame.UniverseTimeUnixMs = ReadNullableLong(r, ref state.LastUniverseTimeUnixMs);
        }

        private static byte ComputeSourceStatusMask(SourceStatusSection cur, SourceStatusSection prev)
        {
            byte mask = 0;
            if (cur.OcrOk != prev.OcrOk) mask |= 1 << 0;
            if (!DoublesBitEqual(cur.OcrLatencyMs, prev.OcrLatencyMs)) mask |= 1 << 1;
            if (!DoublesBitEqual(cur.OcrConfidence, prev.OcrConfidence)) mask |= 1 << 2;
            if (cur.OcrOutlierRejected != prev.OcrOutlierRejected) mask |= 1 << 3;
            if (cur.GrpcConnected != prev.GrpcConnected) mask |= 1 << 4;
            if (!NullableULongEqual(cur.GrpcSeq, prev.GrpcSeq)) mask |= 1 << 5;
            if (!NullableDoublesBitEqual(cur.GrpcAgeMs, prev.GrpcAgeMs)) mask |= 1 << 6;
            return mask;
        }

        private static void WriteSourceStatusSection(
            BinaryWriter w,
            byte mask,
            SourceStatusSection cur,
            SourceStatusSection prev,
            FrameCodecState state)
        {
            w.Write(mask);
            if ((mask & (1 << 0)) != 0) w.Write(cur.OcrOk ? (byte)1 : (byte)0);
            if ((mask & (1 << 1)) != 0) WriteXorDouble(w, cur.OcrLatencyMs, prev.OcrLatencyMs);
            if ((mask & (1 << 2)) != 0) WriteXorDouble(w, cur.OcrConfidence, prev.OcrConfidence);
            if ((mask & (1 << 3)) != 0) w.Write(cur.OcrOutlierRejected ? (byte)1 : (byte)0);
            if ((mask & (1 << 4)) != 0) w.Write(cur.GrpcConnected ? (byte)1 : (byte)0);
            if ((mask & (1 << 5)) != 0) WriteNullableULong(w, cur.GrpcSeq, ref state.LastGrpcSeq);
            if ((mask & (1 << 6)) != 0) WriteNullableXorDouble(w, cur.GrpcAgeMs, ref state.LastGrpcAgeMs);
        }

        private static void ReadSourceStatusSection(BinaryReader r, SourceStatusSection s, FrameCodecState state)
        {
            byte mask = r.ReadByte();
            if ((mask & (1 << 0)) != 0) s.OcrOk = r.ReadByte() != 0;
            if ((mask & (1 << 1)) != 0) s.OcrLatencyMs = ReadXorDouble(r, s.OcrLatencyMs);
            if ((mask & (1 << 2)) != 0) s.OcrConfidence = ReadXorDouble(r, s.OcrConfidence);
            if ((mask & (1 << 3)) != 0) s.OcrOutlierRejected = r.ReadByte() != 0;
            if ((mask & (1 << 4)) != 0) s.GrpcConnected = r.ReadByte() != 0;
            if ((mask & (1 << 5)) != 0) s.GrpcSeq = ReadNullableULong(r, ref state.LastGrpcSeq);
            if ((mask & (1 << 6)) != 0) s.GrpcAgeMs = ReadNullableXorDouble(r, ref state.LastGrpcAgeMs);
        }

        private static byte ComputeIdentityMask(IdentitySection cur, IdentitySection prev)
        {
            byte mask = 0;
            if (!string.Equals(cur.PlayerName, prev.PlayerName, StringComparison.Ordinal)) mask |= 1 << 0;
            if (!string.Equals(cur.ClientId, prev.ClientId, StringComparison.Ordinal)) mask |= 1 << 1;
            if (!string.Equals(cur.ShardId, prev.ShardId, StringComparison.Ordinal)) mask |= 1 << 2;
            return mask;
        }

        private static void WriteIdentitySection(BinaryWriter w, byte mask, IdentitySection cur)
        {
            w.Write(mask);
            if ((mask & (1 << 0)) != 0) WriteNullableString(w, cur.PlayerName);
            if ((mask & (1 << 1)) != 0) WriteNullableString(w, cur.ClientId);
            if ((mask & (1 << 2)) != 0) WriteNullableString(w, cur.ShardId);
        }

        private static void ReadIdentitySection(BinaryReader r, IdentitySection id)
        {
            byte mask = r.ReadByte();
            if ((mask & (1 << 0)) != 0) id.PlayerName = ReadNullableString(r);
            if ((mask & (1 << 1)) != 0) id.ClientId = ReadNullableString(r);
            if ((mask & (1 << 2)) != 0) id.ShardId = ReadNullableString(r);
        }

        private static ushort ComputeLocationMask(LocationSection cur, LocationSection prev)
        {
            ushort mask = 0;
            if (!string.Equals(cur.CurrentLocation, prev.CurrentLocation, StringComparison.Ordinal)) mask |= 1 << 0;
            if (!string.Equals(cur.Planet, prev.Planet, StringComparison.Ordinal)) mask |= 1 << 1;
            if (!string.Equals(cur.PlanetStatus, prev.PlanetStatus, StringComparison.Ordinal)) mask |= 1 << 2;
            if (!AreStringListsEqual(cur.Hierarchy, prev.Hierarchy)) mask |= 1 << 3;
            if (!NullableBoolEqual(cur.ArmisticeZone, prev.ArmisticeZone)) mask |= 1 << 4;
            if (!string.Equals(cur.WorldFrame, prev.WorldFrame, StringComparison.Ordinal)) mask |= 1 << 5;
            if (!Vec3BitEqual(cur.WorldPosM, prev.WorldPosM)) mask |= 1 << 6;
            if (!Vec3BitEqual(cur.SolarPosM, prev.SolarPosM)) mask |= 1 << 7;
            if (!string.Equals(cur.ShipZone, prev.ShipZone, StringComparison.Ordinal)) mask |= 1 << 8;
            if (!Vec3BitEqual(cur.ShipLocalPosM, prev.ShipLocalPosM)) mask |= 1 << 9;
            if (!NullableDoublesBitEqual(cur.RadiusM, prev.RadiusM)) mask |= 1 << 10;
            if (!NullableDoublesBitEqual(cur.ElevationM, prev.ElevationM)) mask |= 1 << 11;
            if (!NullableDoublesBitEqual(cur.AltitudeM, prev.AltitudeM)) mask |= 1 << 12;
            if (!NullableDoublesBitEqual(cur.AglM, prev.AglM)) mask |= 1 << 13;
            if (!Vec3BitEqual(cur.WorldPosRawM, prev.WorldPosRawM)) mask |= 1 << 14;
            return mask;
        }

        private static void WriteLocationSection(BinaryWriter w, ushort mask, LocationSection cur, FrameCodecState state)
        {
            w.Write(mask);
            if ((mask & (1 << 0)) != 0) WriteNullableString(w, cur.CurrentLocation);
            if ((mask & (1 << 1)) != 0) WriteNullableString(w, cur.Planet);
            if ((mask & (1 << 2)) != 0) WriteNullableString(w, cur.PlanetStatus);
            if ((mask & (1 << 3)) != 0) WriteStringList(w, cur.Hierarchy);
            if ((mask & (1 << 4)) != 0) WriteNullableBool(w, cur.ArmisticeZone);
            if ((mask & (1 << 5)) != 0) WriteNullableString(w, cur.WorldFrame);
            if ((mask & (1 << 6)) != 0) WriteNullableVec3(w, cur.WorldPosM, ref state.LastWorldPosM);
            if ((mask & (1 << 7)) != 0) WriteNullableVec3(w, cur.SolarPosM, ref state.LastSolarPosM);
            if ((mask & (1 << 8)) != 0) WriteNullableString(w, cur.ShipZone);
            if ((mask & (1 << 9)) != 0) WriteNullableVec3(w, cur.ShipLocalPosM, ref state.LastShipLocalPosM);
            if ((mask & (1 << 10)) != 0) WriteNullableXorDouble(w, cur.RadiusM, ref state.LastRadiusM);
            if ((mask & (1 << 11)) != 0) WriteNullableXorDouble(w, cur.ElevationM, ref state.LastElevationM);
            if ((mask & (1 << 12)) != 0) WriteNullableXorDouble(w, cur.AltitudeM, ref state.LastAltitudeM);
            if ((mask & (1 << 13)) != 0) WriteNullableXorDouble(w, cur.AglM, ref state.LastAglM);
            if ((mask & (1 << 14)) != 0) WriteNullableVec3(w, cur.WorldPosRawM, ref state.LastWorldPosRawM);
        }

        private static void ReadLocationSection(BinaryReader r, LocationSection loc, FrameCodecState state)
        {
            ushort mask = r.ReadUInt16();
            if ((mask & (1 << 0)) != 0) loc.CurrentLocation = ReadNullableString(r);
            if ((mask & (1 << 1)) != 0) loc.Planet = ReadNullableString(r);
            if ((mask & (1 << 2)) != 0) loc.PlanetStatus = ReadNullableString(r);
            if ((mask & (1 << 3)) != 0) loc.Hierarchy = ReadStringList(r);
            if ((mask & (1 << 4)) != 0) loc.ArmisticeZone = ReadNullableBool(r);
            if ((mask & (1 << 5)) != 0) loc.WorldFrame = ReadNullableString(r);
            if ((mask & (1 << 6)) != 0) loc.WorldPosM = ReadNullableVec3(r, ref state.LastWorldPosM);
            if ((mask & (1 << 7)) != 0) loc.SolarPosM = ReadNullableVec3(r, ref state.LastSolarPosM);
            if ((mask & (1 << 8)) != 0) loc.ShipZone = ReadNullableString(r);
            if ((mask & (1 << 9)) != 0) loc.ShipLocalPosM = ReadNullableVec3(r, ref state.LastShipLocalPosM);
            if ((mask & (1 << 10)) != 0) loc.RadiusM = ReadNullableXorDouble(r, ref state.LastRadiusM);
            if ((mask & (1 << 11)) != 0) loc.ElevationM = ReadNullableXorDouble(r, ref state.LastElevationM);
            if ((mask & (1 << 12)) != 0) loc.AltitudeM = ReadNullableXorDouble(r, ref state.LastAltitudeM);
            if ((mask & (1 << 13)) != 0) loc.AglM = ReadNullableXorDouble(r, ref state.LastAglM);
            if ((mask & (1 << 14)) != 0) loc.WorldPosRawM = ReadNullableVec3(r, ref state.LastWorldPosRawM);
        }

        private static ushort ComputeMovementMask(MovementSection cur, MovementSection prev)
        {
            ushort mask = 0;
            if (!NullableDoublesBitEqual(cur.OcrSpeedMps, prev.OcrSpeedMps)) mask |= 1 << 0;
            if (!Vec3BitEqual(cur.OcrVelocityMps, prev.OcrVelocityMps)) mask |= 1 << 1;
            if (!NullableDoublesBitEqual(cur.GrpcSpeedMps, prev.GrpcSpeedMps)) mask |= 1 << 2;
            if (!NullableDoublesBitEqual(cur.VerticalSpeedMps, prev.VerticalSpeedMps)) mask |= 1 << 3;
            if (!NullableDoublesBitEqual(cur.HeadingDeg, prev.HeadingDeg)) mask |= 1 << 4;
            if (!NullableDoublesBitEqual(cur.GCurrent, prev.GCurrent)) mask |= 1 << 5;
            if (!NullableBoolEqual(cur.BoostEngaged, prev.BoostEngaged)) mask |= 1 << 6;
            if (!NullableDoublesBitEqual(cur.BoostReserves, prev.BoostReserves)) mask |= 1 << 7;
            if (!NullableBoolEqual(cur.IfcsCoupled, prev.IfcsCoupled)) mask |= 1 << 8;
            if (!NullableBoolEqual(cur.IsLanded, prev.IsLanded)) mask |= 1 << 9;
            if (!string.Equals(cur.Gear, prev.Gear, StringComparison.Ordinal)) mask |= 1 << 10;
            if (!string.Equals(cur.Vtol, prev.Vtol, StringComparison.Ordinal)) mask |= 1 << 11;
            return mask;
        }

        private static void WriteMovementSection(BinaryWriter w, ushort mask, MovementSection cur, FrameCodecState state)
        {
            w.Write(mask);
            if ((mask & (1 << 0)) != 0) WriteNullableXorDouble(w, cur.OcrSpeedMps, ref state.LastOcrSpeedMps);
            if ((mask & (1 << 1)) != 0) WriteNullableVec3(w, cur.OcrVelocityMps, ref state.LastOcrVelocityMps);
            if ((mask & (1 << 2)) != 0) WriteNullableXorDouble(w, cur.GrpcSpeedMps, ref state.LastGrpcSpeedMps);
            if ((mask & (1 << 3)) != 0) WriteNullableXorDouble(w, cur.VerticalSpeedMps, ref state.LastVerticalSpeedMps);
            if ((mask & (1 << 4)) != 0) WriteNullableXorDouble(w, cur.HeadingDeg, ref state.LastHeadingDeg);
            if ((mask & (1 << 5)) != 0) WriteNullableXorDouble(w, cur.GCurrent, ref state.LastGCurrent);
            if ((mask & (1 << 6)) != 0) WriteNullableBool(w, cur.BoostEngaged);
            if ((mask & (1 << 7)) != 0) WriteNullableXorDouble(w, cur.BoostReserves, ref state.LastBoostReserves);
            if ((mask & (1 << 8)) != 0) WriteNullableBool(w, cur.IfcsCoupled);
            if ((mask & (1 << 9)) != 0) WriteNullableBool(w, cur.IsLanded);
            if ((mask & (1 << 10)) != 0) WriteNullableString(w, cur.Gear);
            if ((mask & (1 << 11)) != 0) WriteNullableString(w, cur.Vtol);
        }

        private static void ReadMovementSection(BinaryReader r, MovementSection mov, FrameCodecState state)
        {
            ushort mask = r.ReadUInt16();
            if ((mask & (1 << 0)) != 0) mov.OcrSpeedMps = ReadNullableXorDouble(r, ref state.LastOcrSpeedMps);
            if ((mask & (1 << 1)) != 0) mov.OcrVelocityMps = ReadNullableVec3(r, ref state.LastOcrVelocityMps);
            if ((mask & (1 << 2)) != 0) mov.GrpcSpeedMps = ReadNullableXorDouble(r, ref state.LastGrpcSpeedMps);
            if ((mask & (1 << 3)) != 0) mov.VerticalSpeedMps = ReadNullableXorDouble(r, ref state.LastVerticalSpeedMps);
            if ((mask & (1 << 4)) != 0) mov.HeadingDeg = ReadNullableXorDouble(r, ref state.LastHeadingDeg);
            if ((mask & (1 << 5)) != 0) mov.GCurrent = ReadNullableXorDouble(r, ref state.LastGCurrent);
            if ((mask & (1 << 6)) != 0) mov.BoostEngaged = ReadNullableBool(r);
            if ((mask & (1 << 7)) != 0) mov.BoostReserves = ReadNullableXorDouble(r, ref state.LastBoostReserves);
            if ((mask & (1 << 8)) != 0) mov.IfcsCoupled = ReadNullableBool(r);
            if ((mask & (1 << 9)) != 0) mov.IsLanded = ReadNullableBool(r);
            if ((mask & (1 << 10)) != 0) mov.Gear = ReadNullableString(r);
            if ((mask & (1 << 11)) != 0) mov.Vtol = ReadNullableString(r);
        }

        private static byte ComputeLookMask(LookSection cur, LookSection prev)
        {
            byte mask = 0;
            if (!Vec3BitEqual(cur.CamDir, prev.CamDir)) mask |= 1 << 0;
            if (!NullableDoublesBitEqual(cur.FovDeg, prev.FovDeg)) mask |= 1 << 1;
            return mask;
        }

        private static void WriteLookSection(BinaryWriter w, byte mask, LookSection cur, FrameCodecState state)
        {
            w.Write(mask);
            if ((mask & (1 << 0)) != 0) WriteNullableVec3(w, cur.CamDir, ref state.LastCamDir);
            if ((mask & (1 << 1)) != 0) WriteNullableXorDouble(w, cur.FovDeg, ref state.LastFovDeg);
        }

        private static void ReadLookSection(BinaryReader r, LookSection look, FrameCodecState state)
        {
            byte mask = r.ReadByte();
            if ((mask & (1 << 0)) != 0) look.CamDir = ReadNullableVec3(r, ref state.LastCamDir);
            if ((mask & (1 << 1)) != 0) look.FovDeg = ReadNullableXorDouble(r, ref state.LastFovDeg);
        }

        private static byte ComputeActorMask(ActorSection cur, ActorSection prev)
        {
            byte mask = 0;
            if (!string.Equals(cur.Locomotion, prev.Locomotion, StringComparison.Ordinal)) mask |= 1 << 0;
            if (!string.Equals(cur.CrewRole, prev.CrewRole, StringComparison.Ordinal)) mask |= 1 << 1;
            if (!string.Equals(cur.SeatName, prev.SeatName, StringComparison.Ordinal)) mask |= 1 << 2;
            if (!string.Equals(cur.OperatorMode, prev.OperatorMode, StringComparison.Ordinal)) mask |= 1 << 3;
            if (!NullableDoublesBitEqual(cur.Health, prev.Health)) mask |= 1 << 4;
            if (!NullableDoublesBitEqual(cur.HeartRate, prev.HeartRate)) mask |= 1 << 5;
            if (!NullableDoublesBitEqual(cur.ExternalTempC, prev.ExternalTempC)) mask |= 1 << 6;
            if (!NullableBoolEqual(cur.Breathable, prev.Breathable)) mask |= 1 << 7;
            return mask;
        }

        private static void WriteActorSection(BinaryWriter w, byte mask, ActorSection cur, FrameCodecState state)
        {
            w.Write(mask);
            if ((mask & (1 << 0)) != 0) WriteNullableString(w, cur.Locomotion);
            if ((mask & (1 << 1)) != 0) WriteNullableString(w, cur.CrewRole);
            if ((mask & (1 << 2)) != 0) WriteNullableString(w, cur.SeatName);
            if ((mask & (1 << 3)) != 0) WriteNullableString(w, cur.OperatorMode);
            if ((mask & (1 << 4)) != 0) WriteNullableXorDouble(w, cur.Health, ref state.LastActorHealth);
            if ((mask & (1 << 5)) != 0) WriteNullableXorDouble(w, cur.HeartRate, ref state.LastActorHeartRate);
            if ((mask & (1 << 6)) != 0) WriteNullableXorDouble(w, cur.ExternalTempC, ref state.LastActorExternalTempC);
            if ((mask & (1 << 7)) != 0) WriteNullableBool(w, cur.Breathable);
        }

        private static void ReadActorSection(BinaryReader r, ActorSection actor, FrameCodecState state)
        {
            byte mask = r.ReadByte();
            if ((mask & (1 << 0)) != 0) actor.Locomotion = ReadNullableString(r);
            if ((mask & (1 << 1)) != 0) actor.CrewRole = ReadNullableString(r);
            if ((mask & (1 << 2)) != 0) actor.SeatName = ReadNullableString(r);
            if ((mask & (1 << 3)) != 0) actor.OperatorMode = ReadNullableString(r);
            if ((mask & (1 << 4)) != 0) actor.Health = ReadNullableXorDouble(r, ref state.LastActorHealth);
            if ((mask & (1 << 5)) != 0) actor.HeartRate = ReadNullableXorDouble(r, ref state.LastActorHeartRate);
            if ((mask & (1 << 6)) != 0) actor.ExternalTempC = ReadNullableXorDouble(r, ref state.LastActorExternalTempC);
            if ((mask & (1 << 7)) != 0) actor.Breathable = ReadNullableBool(r);
        }

        private static ushort ComputeVehicleMask(VehicleSection cur, VehicleSection prev)
        {
            ushort mask = 0;
            if (!string.Equals(cur.Name, prev.Name, StringComparison.Ordinal)) mask |= 1 << 0;
            if (!string.Equals(cur.ClassName, prev.ClassName, StringComparison.Ordinal)) mask |= 1 << 1;
            if (!string.Equals(cur.Type, prev.Type, StringComparison.Ordinal)) mask |= 1 << 2;
            if (!string.Equals(cur.MasterMode, prev.MasterMode, StringComparison.Ordinal)) mask |= 1 << 3;
            if (!NullableDoublesBitEqual(cur.Health, prev.Health)) mask |= 1 << 4;
            if (!NullableDoublesBitEqual(cur.ShieldLevel, prev.ShieldLevel)) mask |= 1 << 5;
            if (!AreDoubleListsBitEqual(cur.ShieldFaces, prev.ShieldFaces)) mask |= 1 << 6;
            if (!NullableDoublesBitEqual(cur.Gunfire, prev.Gunfire)) mask |= 1 << 7;
            if (!string.Equals(cur.QtState, prev.QtState, StringComparison.Ordinal)) mask |= 1 << 8;
            if (!string.Equals(cur.QtDestination, prev.QtDestination, StringComparison.Ordinal)) mask |= 1 << 9;
            return mask;
        }

        private static void WriteVehicleSection(BinaryWriter w, ushort mask, VehicleSection cur, FrameCodecState state)
        {
            w.Write(mask);
            if ((mask & (1 << 0)) != 0) WriteNullableString(w, cur.Name);
            if ((mask & (1 << 1)) != 0) WriteNullableString(w, cur.ClassName);
            if ((mask & (1 << 2)) != 0) WriteNullableString(w, cur.Type);
            if ((mask & (1 << 3)) != 0) WriteNullableString(w, cur.MasterMode);
            if ((mask & (1 << 4)) != 0) WriteNullableXorDouble(w, cur.Health, ref state.LastVehicleHealth);
            if ((mask & (1 << 5)) != 0) WriteNullableXorDouble(w, cur.ShieldLevel, ref state.LastVehicleShieldLevel);
            if ((mask & (1 << 6)) != 0) WriteDoubleList(w, cur.ShieldFaces);
            if ((mask & (1 << 7)) != 0) WriteNullableXorDouble(w, cur.Gunfire, ref state.LastVehicleGunfire);
            if ((mask & (1 << 8)) != 0) WriteNullableString(w, cur.QtState);
            if ((mask & (1 << 9)) != 0) WriteNullableString(w, cur.QtDestination);
        }

        private static void ReadVehicleSection(BinaryReader r, VehicleSection veh, FrameCodecState state)
        {
            ushort mask = r.ReadUInt16();
            if ((mask & (1 << 0)) != 0) veh.Name = ReadNullableString(r);
            if ((mask & (1 << 1)) != 0) veh.ClassName = ReadNullableString(r);
            if ((mask & (1 << 2)) != 0) veh.Type = ReadNullableString(r);
            if ((mask & (1 << 3)) != 0) veh.MasterMode = ReadNullableString(r);
            if ((mask & (1 << 4)) != 0) veh.Health = ReadNullableXorDouble(r, ref state.LastVehicleHealth);
            if ((mask & (1 << 5)) != 0) veh.ShieldLevel = ReadNullableXorDouble(r, ref state.LastVehicleShieldLevel);
            if ((mask & (1 << 6)) != 0) veh.ShieldFaces = ReadDoubleList(r);
            if ((mask & (1 << 7)) != 0) veh.Gunfire = ReadNullableXorDouble(r, ref state.LastVehicleGunfire);
            if ((mask & (1 << 8)) != 0) veh.QtState = ReadNullableString(r);
            if ((mask & (1 << 9)) != 0) veh.QtDestination = ReadNullableString(r);
        }

        private static bool NullableIntEqual(int? a, int? b)
        {
            if (a.HasValue != b.HasValue) return false;
            return !a.HasValue || a.Value == b.Value;
        }

        private static void WriteNullableZigZagInt(BinaryWriter w, int? value)
        {
            if (!value.HasValue)
            {
                w.Write((byte)0x00);
                return;
            }
            w.Write((byte)0x01);
            WriteZigZagVarint(w, (long)value.Value);
        }

        private static int? ReadNullableZigZagInt(BinaryReader r)
        {
            byte tag = r.ReadByte();
            if (tag == 0x00) return null;
            if (tag != 0x01) throw new InvalidDataException("Invalid nullable int tag.");
            return (int)ReadZigZagVarint(r);
        }

        private static ushort ComputeCombatMask(CombatSection cur, CombatSection prev)
        {
            ushort mask = 0;
            if (!NullableIntEqual(cur.DecoyCount, prev.DecoyCount)) mask |= 1 << 0;
            if (!NullableIntEqual(cur.NoiseCount, prev.NoiseCount)) mask |= 1 << 1;
            if (!string.Equals(cur.AnnHit, prev.AnnHit, StringComparison.Ordinal)) mask |= 1 << 2;
            if (!string.Equals(cur.AnnMisl, prev.AnnMisl, StringComparison.Ordinal)) mask |= 1 << 3;
            if (!string.Equals(cur.AnnRadr, prev.AnnRadr, StringComparison.Ordinal)) mask |= 1 << 4;
            if (!string.Equals(cur.AnnProx, prev.AnnProx, StringComparison.Ordinal)) mask |= 1 << 5;
            if (!string.Equals(cur.AnnShld, prev.AnnShld, StringComparison.Ordinal)) mask |= 1 << 6;
            if (!string.Equals(cur.AnnWpn, prev.AnnWpn, StringComparison.Ordinal)) mask |= 1 << 7;
            if (!string.Equals(cur.AnnThr, prev.AnnThr, StringComparison.Ordinal)) mask |= 1 << 8;
            if (!NullableBoolEqual(cur.MasterModeSpooled, prev.MasterModeSpooled)) mask |= 1 << 9;
            if (!NullableIntEqual(cur.WeaponsTotal, prev.WeaponsTotal)) mask |= 1 << 10;
            if (!NullableIntEqual(cur.WeaponsPowered, prev.WeaponsPowered)) mask |= 1 << 11;
            if (!NullableIntEqual(cur.WeaponsReady, prev.WeaponsReady)) mask |= 1 << 12;
            if (!string.Equals(cur.WeaponPreset, prev.WeaponPreset, StringComparison.Ordinal)) mask |= 1 << 13;
            return mask;
        }

        private static void WriteCombatSection(BinaryWriter w, ushort mask, CombatSection cur)
        {
            w.Write(mask);
            if ((mask & (1 << 0)) != 0) WriteNullableZigZagInt(w, cur.DecoyCount);
            if ((mask & (1 << 1)) != 0) WriteNullableZigZagInt(w, cur.NoiseCount);
            if ((mask & (1 << 2)) != 0) WriteNullableString(w, cur.AnnHit);
            if ((mask & (1 << 3)) != 0) WriteNullableString(w, cur.AnnMisl);
            if ((mask & (1 << 4)) != 0) WriteNullableString(w, cur.AnnRadr);
            if ((mask & (1 << 5)) != 0) WriteNullableString(w, cur.AnnProx);
            if ((mask & (1 << 6)) != 0) WriteNullableString(w, cur.AnnShld);
            if ((mask & (1 << 7)) != 0) WriteNullableString(w, cur.AnnWpn);
            if ((mask & (1 << 8)) != 0) WriteNullableString(w, cur.AnnThr);
            if ((mask & (1 << 9)) != 0) WriteNullableBool(w, cur.MasterModeSpooled);
            if ((mask & (1 << 10)) != 0) WriteNullableZigZagInt(w, cur.WeaponsTotal);
            if ((mask & (1 << 11)) != 0) WriteNullableZigZagInt(w, cur.WeaponsPowered);
            if ((mask & (1 << 12)) != 0) WriteNullableZigZagInt(w, cur.WeaponsReady);
            if ((mask & (1 << 13)) != 0) WriteNullableString(w, cur.WeaponPreset);
        }

        private static void ReadCombatSection(BinaryReader r, CombatSection c)
        {
            ushort mask = r.ReadUInt16();
            if ((mask & (1 << 0)) != 0) c.DecoyCount = ReadNullableZigZagInt(r);
            if ((mask & (1 << 1)) != 0) c.NoiseCount = ReadNullableZigZagInt(r);
            if ((mask & (1 << 2)) != 0) c.AnnHit = ReadNullableString(r);
            if ((mask & (1 << 3)) != 0) c.AnnMisl = ReadNullableString(r);
            if ((mask & (1 << 4)) != 0) c.AnnRadr = ReadNullableString(r);
            if ((mask & (1 << 5)) != 0) c.AnnProx = ReadNullableString(r);
            if ((mask & (1 << 6)) != 0) c.AnnShld = ReadNullableString(r);
            if ((mask & (1 << 7)) != 0) c.AnnWpn = ReadNullableString(r);
            if ((mask & (1 << 8)) != 0) c.AnnThr = ReadNullableString(r);
            if ((mask & (1 << 9)) != 0) c.MasterModeSpooled = ReadNullableBool(r);
            if ((mask & (1 << 10)) != 0) c.WeaponsTotal = ReadNullableZigZagInt(r);
            if ((mask & (1 << 11)) != 0) c.WeaponsPowered = ReadNullableZigZagInt(r);
            if ((mask & (1 << 12)) != 0) c.WeaponsReady = ReadNullableZigZagInt(r);
            if ((mask & (1 << 13)) != 0) c.WeaponPreset = ReadNullableString(r);
        }

        private static void WriteUVarint(BinaryWriter w, ulong value)
        {
            while (value >= 0x80UL)
            {
                w.Write((byte)((value & 0x7FUL) | 0x80UL));
                value >>= 7;
            }
            w.Write((byte)value);
        }

        private static ulong ReadUVarint(BinaryReader r)
        {
            ulong result = 0;
            int shift = 0;
            while (true)
            {
                if (shift >= 70)
                {
                    throw new InvalidDataException("Malformed UVarint.");
                }
                byte b = r.ReadByte();
                result |= ((ulong)(b & 0x7F)) << shift;
                if ((b & 0x80) == 0)
                {
                    return result;
                }
                shift += 7;
            }
        }

        private static void WriteZigZagVarint(BinaryWriter w, long value)
        {
            ulong encoded = unchecked((ulong)((value << 1) ^ (value >> 63)));
            WriteUVarint(w, encoded);
        }

        private static long ReadZigZagVarint(BinaryReader r)
        {
            ulong encoded = ReadUVarint(r);
            long signed = unchecked((long)(encoded >> 1)) ^ -unchecked((long)(encoded & 1UL));
            return signed;
        }

        private static void WriteNullableString(BinaryWriter w, string value)
        {
            if (value == null)
            {
                w.Write((byte)0x00);
                return;
            }
            w.Write((byte)0x01);
            byte[] bytes = Utf8NoBom.GetBytes(value);
            WriteUVarint(w, (ulong)bytes.Length);
            if (bytes.Length > 0)
            {
                w.Write(bytes);
            }
        }

        private static string ReadNullableString(BinaryReader r)
        {
            byte presence = r.ReadByte();
            if (presence == 0x00) return null;
            if (presence != 0x01)
            {
                throw new InvalidDataException("Invalid nullable string tag.");
            }
            ulong len = ReadUVarint(r);
            if (len > 16 * 1024 * 1024UL)
            {
                throw new InvalidDataException("String length exceeds maximum.");
            }
            if (len == 0UL) return string.Empty;
            byte[] bytes = r.ReadBytes((int)len);
            if (bytes.Length != (int)len)
            {
                throw new EndOfStreamException("Truncated string payload.");
            }
            return Utf8NoBom.GetString(bytes);
        }

        private static void WriteNullableBool(BinaryWriter w, bool? value)
        {
            if (!value.HasValue)
            {
                w.Write((byte)0);
            }
            else
            {
                w.Write(value.Value ? (byte)2 : (byte)1);
            }
        }

        private static bool? ReadNullableBool(BinaryReader r)
        {
            byte b = r.ReadByte();
            if (b == 0) return null;
            if (b == 1) return false;
            if (b == 2) return true;
            throw new InvalidDataException("Invalid nullable bool tag.");
        }

        private static void WriteNullableLong(BinaryWriter w, long? cur, ref long lastNonNull)
        {
            if (!cur.HasValue)
            {
                w.Write((byte)0x00);
                return;
            }
            w.Write((byte)0x01);
            WriteZigZagVarint(w, unchecked(cur.Value - lastNonNull));
            lastNonNull = cur.Value;
        }

        private static long? ReadNullableLong(BinaryReader r, ref long lastNonNull)
        {
            byte tag = r.ReadByte();
            if (tag == 0x00) return null;
            if (tag != 0x01) throw new InvalidDataException("Invalid nullable long tag.");
            long delta = ReadZigZagVarint(r);
            long val = unchecked(lastNonNull + delta);
            lastNonNull = val;
            return val;
        }

        private static void WriteNullableULong(BinaryWriter w, ulong? cur, ref ulong lastNonNull)
        {
            if (!cur.HasValue)
            {
                w.Write((byte)0x00);
                return;
            }
            w.Write((byte)0x01);
            WriteZigZagVarint(w, unchecked((long)(cur.Value - lastNonNull)));
            lastNonNull = cur.Value;
        }

        private static ulong? ReadNullableULong(BinaryReader r, ref ulong lastNonNull)
        {
            byte tag = r.ReadByte();
            if (tag == 0x00) return null;
            if (tag != 0x01) throw new InvalidDataException("Invalid nullable ulong tag.");
            long delta = ReadZigZagVarint(r);
            ulong val = unchecked(lastNonNull + (ulong)delta);
            lastNonNull = val;
            return val;
        }

        private static void WriteXorDouble(BinaryWriter w, double cur, double prev)
        {
            long curBits = BitConverter.DoubleToInt64Bits(cur);
            long prevBits = BitConverter.DoubleToInt64Bits(prev);
            ulong xor = unchecked((ulong)(curBits ^ prevBits));

            int tag = 0;
            ulong tmp = xor;
            while (tmp != 0UL)
            {
                tag++;
                tmp >>= 8;
            }

            w.Write((byte)tag);
            for (int i = 0; i < tag; i++)
            {
                w.Write((byte)((xor >> (i * 8)) & 0xFFUL));
            }
        }

        private static double ReadXorDouble(BinaryReader r, double prev)
        {
            byte tag = r.ReadByte();
            if (tag > 8)
            {
                throw new InvalidDataException("Invalid XorDouble byte count.");
            }
            ulong xor = 0UL;
            for (int i = 0; i < tag; i++)
            {
                xor |= ((ulong)r.ReadByte()) << (i * 8);
            }
            long prevBits = BitConverter.DoubleToInt64Bits(prev);
            long curBits = prevBits ^ unchecked((long)xor);
            return BitConverter.Int64BitsToDouble(curBits);
        }

        private static void WriteNullableXorDouble(BinaryWriter w, double? cur, ref double lastNonNull)
        {
            if (!cur.HasValue)
            {
                w.Write((byte)0x00);
                return;
            }
            w.Write((byte)0x01);
            WriteXorDouble(w, cur.Value, lastNonNull);
            lastNonNull = cur.Value;
        }

        private static double? ReadNullableXorDouble(BinaryReader r, ref double lastNonNull)
        {
            byte tag = r.ReadByte();
            if (tag == 0x00) return null;
            if (tag != 0x01) throw new InvalidDataException("Invalid nullable double tag.");
            double val = ReadXorDouble(r, lastNonNull);
            lastNonNull = val;
            return val;
        }

        private static void WriteNullableVec3(BinaryWriter w, Vec3 cur, ref Vec3 lastNonNull)
        {
            if (cur == null)
            {
                w.Write((byte)0x00);
                return;
            }

            w.Write((byte)0x01);
            byte compMask = 0;
            if (!DoublesBitEqual(cur.X, lastNonNull.X)) compMask |= 1 << 0;
            if (!DoublesBitEqual(cur.Y, lastNonNull.Y)) compMask |= 1 << 1;
            if (!DoublesBitEqual(cur.Z, lastNonNull.Z)) compMask |= 1 << 2;

            w.Write(compMask);
            if ((compMask & (1 << 0)) != 0) WriteXorDouble(w, cur.X, lastNonNull.X);
            if ((compMask & (1 << 1)) != 0) WriteXorDouble(w, cur.Y, lastNonNull.Y);
            if ((compMask & (1 << 2)) != 0) WriteXorDouble(w, cur.Z, lastNonNull.Z);

            lastNonNull = new Vec3(cur.X, cur.Y, cur.Z);
        }

        private static Vec3 ReadNullableVec3(BinaryReader r, ref Vec3 lastNonNull)
        {
            byte tag = r.ReadByte();
            if (tag == 0x00) return null;
            if (tag != 0x01) throw new InvalidDataException("Invalid nullable Vec3 tag.");

            byte compMask = r.ReadByte();
            double x = lastNonNull.X;
            double y = lastNonNull.Y;
            double z = lastNonNull.Z;

            if ((compMask & (1 << 0)) != 0) x = ReadXorDouble(r, x);
            if ((compMask & (1 << 1)) != 0) y = ReadXorDouble(r, y);
            if ((compMask & (1 << 2)) != 0) z = ReadXorDouble(r, z);

            Vec3 res = new Vec3(x, y, z);
            lastNonNull = new Vec3(x, y, z);
            return res;
        }

        private static void WriteStringList(BinaryWriter w, List<string> list)
        {
            if (list == null || list.Count == 0)
            {
                WriteUVarint(w, 0UL);
                return;
            }
            WriteUVarint(w, (ulong)list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                WriteNullableString(w, list[i]);
            }
        }

        private static List<string> ReadStringList(BinaryReader r)
        {
            ulong count = ReadUVarint(r);
            if (count > 1000000UL)
            {
                throw new InvalidDataException("String list count exceeds maximum.");
            }
            int n = (int)count;
            List<string> list = new List<string>(n);
            for (int i = 0; i < n; i++)
            {
                list.Add(ReadNullableString(r));
            }
            return list;
        }

        private static void WriteDoubleList(BinaryWriter w, List<double> list)
        {
            if (list == null || list.Count == 0)
            {
                WriteUVarint(w, 0UL);
                return;
            }
            WriteUVarint(w, (ulong)list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                w.Write(BitConverter.DoubleToInt64Bits(list[i]));
            }
        }

        private static List<double> ReadDoubleList(BinaryReader r)
        {
            ulong count = ReadUVarint(r);
            if (count > 1000000UL)
            {
                throw new InvalidDataException("Double list count exceeds maximum.");
            }
            int n = (int)count;
            List<double> list = new List<double>(n);
            for (int i = 0; i < n; i++)
            {
                long bits = r.ReadInt64();
                list.Add(BitConverter.Int64BitsToDouble(bits));
            }
            return list;
        }

        private static bool TryParseExactIsoTimestampTicks(string ts, out long ticks)
        {
            ticks = 0L;
            if (string.IsNullOrEmpty(ts) || ts.Length != 28 || ts[27] != 'Z')
            {
                return false;
            }
            DateTime dt;
            if (!DateTime.TryParseExact(
                ts,
                IsoTimestampFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out dt))
            {
                return false;
            }
            DateTime utc = dt.ToUniversalTime();
            string formatted = utc.ToString(IsoTimestampFormat, CultureInfo.InvariantCulture);
            if (!string.Equals(formatted, ts, StringComparison.Ordinal))
            {
                return false;
            }
            ticks = utc.Ticks;
            return true;
        }

        private static bool DoublesBitEqual(double a, double b)
        {
            return BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
        }

        private static bool NullableDoublesBitEqual(double? a, double? b)
        {
            if (a.HasValue != b.HasValue) return false;
            if (!a.HasValue) return true;
            return BitConverter.DoubleToInt64Bits(a.Value) == BitConverter.DoubleToInt64Bits(b.Value);
        }

        private static bool NullableLongEqual(long? a, long? b)
        {
            if (a.HasValue != b.HasValue) return false;
            return !a.HasValue || a.Value == b.Value;
        }

        private static bool NullableULongEqual(ulong? a, ulong? b)
        {
            if (a.HasValue != b.HasValue) return false;
            return !a.HasValue || a.Value == b.Value;
        }

        private static bool NullableBoolEqual(bool? a, bool? b)
        {
            if (a.HasValue != b.HasValue) return false;
            return !a.HasValue || a.Value == b.Value;
        }

        private static bool Vec3BitEqual(Vec3 a, Vec3 b)
        {
            if (object.ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            return DoublesBitEqual(a.X, b.X) &&
                   DoublesBitEqual(a.Y, b.Y) &&
                   DoublesBitEqual(a.Z, b.Z);
        }

        private static bool AreStringListsEqual(List<string> a, List<string> b)
        {
            int countA = a != null ? a.Count : 0;
            int countB = b != null ? b.Count : 0;
            if (countA != countB) return false;
            for (int i = 0; i < countA; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool AreDoubleListsBitEqual(List<double> a, List<double> b)
        {
            int countA = a != null ? a.Count : 0;
            int countB = b != null ? b.Count : 0;
            if (countA != countB) return false;
            for (int i = 0; i < countA; i++)
            {
                if (!DoublesBitEqual(a[i], b[i]))
                {
                    return false;
                }
            }
            return true;
        }

        internal static UnifiedTelemetryFrame CloneFrame(UnifiedTelemetryFrame src)
        {
            if (src == null) return null;

            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame();
            f.SchemaVersion = src.SchemaVersion;
            f.SessionId = src.SessionId;
            f.FrameSeq = src.FrameSeq;
            f.TimestampUtc = src.TimestampUtc;
            f.MonotonicMs = src.MonotonicMs;
            f.GrpcGameTimeUnixMs = src.GrpcGameTimeUnixMs;
            f.UniverseTimeUnixMs = src.UniverseTimeUnixMs;

            if (src.SourceStatus != null)
            {
                f.SourceStatus = new SourceStatusSection();
                f.SourceStatus.OcrOk = src.SourceStatus.OcrOk;
                f.SourceStatus.OcrLatencyMs = src.SourceStatus.OcrLatencyMs;
                f.SourceStatus.OcrConfidence = src.SourceStatus.OcrConfidence;
                f.SourceStatus.OcrOutlierRejected = src.SourceStatus.OcrOutlierRejected;
                f.SourceStatus.GrpcConnected = src.SourceStatus.GrpcConnected;
                f.SourceStatus.GrpcSeq = src.SourceStatus.GrpcSeq;
                f.SourceStatus.GrpcAgeMs = src.SourceStatus.GrpcAgeMs;
                f.SourceStatus.ClockOffsetMs = src.SourceStatus.ClockOffsetMs;
                f.SourceStatus.ClockSyncSource = src.SourceStatus.ClockSyncSource;
                f.SourceStatus.IsDuplicatePixelFrame = src.SourceStatus.IsDuplicatePixelFrame;
                f.SourceStatus.OcrPosCtcConf = src.SourceStatus.OcrPosCtcConf;
                f.SourceStatus.OcrCamDirCtcConf = src.SourceStatus.OcrCamDirCtcConf;
                f.SourceStatus.CamDirGlitchDetected = src.SourceStatus.CamDirGlitchDetected;
            }
            else
            {
                f.SourceStatus = null;
            }

            if (src.Identity != null)
            {
                f.Identity = new IdentitySection();
                f.Identity.PlayerName = src.Identity.PlayerName;
                f.Identity.ClientId = src.Identity.ClientId;
                f.Identity.ShardId = src.Identity.ShardId;
            }
            else
            {
                f.Identity = null;
            }

            if (src.Game != null)
            {
                f.Game = new GameSection();
                f.Game.State = src.Game.State;
                f.Game.GameMode = src.Game.GameMode;
                f.Game.MenuOpen = src.Game.MenuOpen;
                f.Game.ShardName = src.Game.ShardName;
            }
            else
            {
                f.Game = null;
            }

            if (src.Location != null)
            {
                f.Location = new LocationSection();
                f.Location.CurrentLocation = src.Location.CurrentLocation;
                f.Location.Planet = src.Location.Planet;
                f.Location.PlanetStatus = src.Location.PlanetStatus;
                f.Location.Hierarchy = src.Location.Hierarchy != null
                    ? new List<string>(src.Location.Hierarchy)
                    : new List<string>();
                f.Location.Jurisdiction = src.Location.Jurisdiction;
                f.Location.ArmisticeZone = src.Location.ArmisticeZone;
                f.Location.WorldFrame = src.Location.WorldFrame;
                f.Location.WorldPosM = src.Location.WorldPosM != null ? src.Location.WorldPosM.Clone() : null;
                f.Location.WorldPosRawM = src.Location.WorldPosRawM != null ? src.Location.WorldPosRawM.Clone() : null;
                f.Location.SolarPosM = src.Location.SolarPosM != null ? src.Location.SolarPosM.Clone() : null;
                f.Location.ShipZone = src.Location.ShipZone;
                f.Location.ShipZoneRaw = src.Location.ShipZoneRaw;
                f.Location.ShipLocalPosM = src.Location.ShipLocalPosM != null ? src.Location.ShipLocalPosM.Clone() : null;
                f.Location.RadiusM = src.Location.RadiusM;
                f.Location.ElevationM = src.Location.ElevationM;
                f.Location.AltitudeM = src.Location.AltitudeM;
                f.Location.AglM = src.Location.AglM;
            }
            else
            {
                f.Location = null;
            }

            if (src.Movement != null)
            {
                f.Movement = new MovementSection();
                f.Movement.OcrSpeedMps = src.Movement.OcrSpeedMps;
                f.Movement.OcrVelocityMps = src.Movement.OcrVelocityMps != null ? src.Movement.OcrVelocityMps.Clone() : null;
                f.Movement.GrpcSpeedMps = src.Movement.GrpcSpeedMps;
                f.Movement.VerticalSpeedMps = src.Movement.VerticalSpeedMps;
                f.Movement.HeadingDeg = src.Movement.HeadingDeg;
                f.Movement.GCurrent = src.Movement.GCurrent;
                f.Movement.BoostEngaged = src.Movement.BoostEngaged;
                f.Movement.BoostReserves = src.Movement.BoostReserves;
                f.Movement.IfcsCoupled = src.Movement.IfcsCoupled;
                f.Movement.IsLanded = src.Movement.IsLanded;
                f.Movement.Gear = src.Movement.Gear;
                f.Movement.Vtol = src.Movement.Vtol;
            }
            else
            {
                f.Movement = null;
            }

            if (src.Look != null)
            {
                f.Look = new LookSection();
                f.Look.CamDir = src.Look.CamDir != null ? src.Look.CamDir.Clone() : null;
                f.Look.FovDeg = src.Look.FovDeg;
                f.Look.CamDirRaw = src.Look.CamDirRaw != null ? src.Look.CamDirRaw.Clone() : null;
                f.Look.FocalMm = src.Look.FocalMm;
            }
            else
            {
                f.Look = null;
            }

            if (src.Actor != null)
            {
                f.Actor = new ActorSection();
                f.Actor.Locomotion = src.Actor.Locomotion;
                f.Actor.CrewRole = src.Actor.CrewRole;
                f.Actor.SeatName = src.Actor.SeatName;
                f.Actor.OperatorMode = src.Actor.OperatorMode;
                f.Actor.Health = src.Actor.Health;
                f.Actor.HealthMax = src.Actor.HealthMax;
                f.Actor.Oxygen = src.Actor.Oxygen;
                f.Actor.HeartRate = src.Actor.HeartRate;
                f.Actor.ExternalTempC = src.Actor.ExternalTempC;
                f.Actor.Breathable = src.Actor.Breathable;
                f.Actor.Gravity = src.Actor.Gravity;
                f.Actor.Pressure = src.Actor.Pressure;
            }
            else
            {
                f.Actor = null;
            }

            if (src.Vehicle != null)
            {
                f.Vehicle = new VehicleSection();
                f.Vehicle.Name = src.Vehicle.Name;
                f.Vehicle.ClassName = src.Vehicle.ClassName;
                f.Vehicle.Type = src.Vehicle.Type;
                f.Vehicle.MasterMode = src.Vehicle.MasterMode;
                f.Vehicle.Health = src.Vehicle.Health;
                f.Vehicle.ShieldLevel = src.Vehicle.ShieldLevel;
                f.Vehicle.ShieldFaces = src.Vehicle.ShieldFaces != null
                    ? new List<double>(src.Vehicle.ShieldFaces)
                    : new List<double>();
                f.Vehicle.Gunfire = src.Vehicle.Gunfire;
                f.Vehicle.QtState = src.Vehicle.QtState;
                f.Vehicle.QtDestination = src.Vehicle.QtDestination;
                f.Vehicle.DoorsOpen = src.Vehicle.DoorsOpen;
                f.Vehicle.GravityGenerators = src.Vehicle.GravityGenerators;
                f.Vehicle.LifeSupport = src.Vehicle.LifeSupport;
            }
            else
            {
                f.Vehicle = null;
            }

            if (src.Combat != null)
            {
                f.Combat = new CombatSection();
                f.Combat.DecoyCount = src.Combat.DecoyCount;
                f.Combat.NoiseCount = src.Combat.NoiseCount;
                f.Combat.AnnHit = src.Combat.AnnHit;
                f.Combat.AnnMisl = src.Combat.AnnMisl;
                f.Combat.AnnRadr = src.Combat.AnnRadr;
                f.Combat.AnnProx = src.Combat.AnnProx;
                f.Combat.AnnShld = src.Combat.AnnShld;
                f.Combat.AnnWpn = src.Combat.AnnWpn;
                f.Combat.AnnThr = src.Combat.AnnThr;
                f.Combat.MasterModeSpooled = src.Combat.MasterModeSpooled;
                f.Combat.WeaponsTotal = src.Combat.WeaponsTotal;
                f.Combat.WeaponsPowered = src.Combat.WeaponsPowered;
                f.Combat.WeaponsReady = src.Combat.WeaponsReady;
                f.Combat.WeaponPreset = src.Combat.WeaponPreset;
            }
            else
            {
                f.Combat = null;
            }

            f.Events = src.Events != null ? new List<string>(src.Events) : new List<string>();
            f.CombatEvents = src.CombatEvents != null ? new List<string>(src.CombatEvents) : new List<string>();
            return f;
        }
    }
}

using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Apsil.Agent.Ocr
{
    /// <summary>
    /// Fast managed SIMD 64-bit pixel hash for ROI duplicate-frame detection (zero unsafe).
    /// Any single-byte change in the BGRA buffer changes the resulting hash.
    /// </summary>
    public static class RoiPixelHasher
    {
        private const ulong Prime1 = 0x9E3779B185EBCA87UL;
        private const ulong Prime2 = 0xC2B2AE3D27D4EB4FUL;
        private const ulong Mix1 = 0xBF58476D1CE4E5B9UL;
        private const ulong Mix2 = 0x94D049BB133111EBUL;

        public static ulong ComputeHash64(byte[] bgra, int width, int height)
        {
            if (bgra == null || width <= 0 || height <= 0) return 0UL;
            long expected = (long)width * (long)height * 4L;
            if (expected <= 0L) return 0UL;
            int byteLen = expected > bgra.Length ? bgra.Length : (int)expected;
            if (byteLen <= 0) return 0UL;

            int u64Len = byteLen >> 3;
            ReadOnlySpan<ulong> longs = MemoryMarshal.Cast<byte, ulong>(bgra.AsSpan(0, u64Len << 3));

            ulong dims = ((ulong)(uint)width << 32) | (uint)height;
            ulong h = dims ^ (Prime1 * (ulong)(uint)byteLen);

            int vecLen = Vector<ulong>.Count;
            int i = 0;
            if (u64Len >= vecLen)
            {
                Vector<ulong> acc = new Vector<ulong>(h ^ Prime2);
                Vector<ulong> mult = new Vector<ulong>(Prime1);
                for (; i + vecLen <= u64Len; i += vecLen)
                {
                    Vector<ulong> v = new Vector<ulong>(longs.Slice(i, vecLen));
                    acc = (acc ^ v) * mult + new Vector<ulong>((ulong)(i + 1) * Prime2);
                }

                for (int lane = 0; lane < vecLen; lane++)
                {
                    ulong lv = acc[lane];
                    lv ^= lv >> 31;
                    h ^= lv * (Prime2 + (ulong)lane * 0x100000001B3UL);
                    h = (h << 27) | (h >> 37);
                    h *= Prime1;
                }
            }

            for (; i < u64Len; i++)
            {
                h ^= longs[i] * Prime2;
                h = (h << 27) | (h >> 37);
                h *= Prime1;
            }

            int tailStart = u64Len << 3;
            if (tailStart < byteLen)
            {
                ulong tail = 0UL;
                int shift = 0;
                for (int t = tailStart; t < byteLen; t++)
                {
                    tail |= ((ulong)bgra[t]) << shift;
                    shift += 8;
                }
                h ^= tail * Prime2;
                h = (h << 27) | (h >> 37);
                h *= Prime1;
            }

            // SplitMix64 final avalanche
            h ^= h >> 30;
            h *= Mix1;
            h ^= h >> 27;
            h *= Mix2;
            h ^= h >> 31;
            return h;
        }

        /// <summary>
        /// Fast managed 64-bit hash for a horizontal row strip [cropStartX, cropEndX) centered at centerY.
        /// Used to skip redundant CNN inference on static CamDir/CamPos rows.
        /// </summary>
        public static ulong ComputeRowStripHash64(byte[] bgra, int width, int height, double centerY, int stripH, int cropStartX, int cropEndX)
        {
            if (bgra == null || width <= 0 || height <= 0 || stripH <= 0) return 0UL;
            int sx = cropStartX < 0 ? 0 : (cropStartX >= width ? width - 1 : cropStartX);
            int ex = (cropEndX > sx && cropEndX <= width) ? cropEndX : width;
            int top = (int)Math.Round(centerY - stripH * 0.5, MidpointRounding.ToEven);
            int bot = top + stripH;
            if (top < 0) top = 0;
            if (bot > height) bot = height;
            if (bot <= top || ex <= sx) return 0UL;

            int strideBytes = width * 4;
            int startByte = sx * 4;
            int rowByteLen = (ex - sx) * 4;
            ulong h = ((ulong)(uint)(ex - sx) << 32) | (ulong)(uint)(bot - top);
            h ^= Prime1 * (ulong)(uint)top;

            for (int y = top; y < bot; y++)
            {
                int rowOff = y * strideBytes + startByte;
                if (rowOff + rowByteLen > bgra.Length) break;
                int u64Len = rowByteLen >> 3;
                ReadOnlySpan<ulong> longs = MemoryMarshal.Cast<byte, ulong>(bgra.AsSpan(rowOff, u64Len << 3));
                for (int i = 0; i < u64Len; i++)
                {
                    h ^= longs[i] * Prime2;
                    h = (h << 27) | (h >> 37);
                    h *= Prime1;
                }
                int tailStart = rowOff + (u64Len << 3);
                int rowEnd = rowOff + rowByteLen;
                if (tailStart < rowEnd)
                {
                    ulong tail = 0UL;
                    int shift = 0;
                    for (int t = tailStart; t < rowEnd; t++)
                    {
                        tail |= ((ulong)bgra[t]) << shift;
                        shift += 8;
                    }
                    h ^= tail * Prime2;
                    h = (h << 27) | (h >> 37);
                    h *= Prime1;
                }
            }

            h ^= h >> 30;
            h *= Mix1;
            h ^= h >> 27;
            h *= Mix2;
            h ^= h >> 31;
            return h;
        }
    }
}

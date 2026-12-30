using System;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Text;

namespace Apsil.Agent.Ocr
{
    public sealed class MiniCnnWorkspace
    {
        public float[] InputChw;
        public float[] StemConv;
        public float[] BufA;
        public float[] BufB;
        public float[] BufC;
        public float[] Residual;
        public float[] Logits;
        public float[] PwPackBuf;
        public int[] X0;
        public int[] X1;
        public float[] Wx;
        public char[] Top2Chars;
        public float[] Top1Margins;
        public int[] EmittedTimesteps;
        public char[] BlankCandChars;
        public float[] BlankCandMargins;
        public StringBuilder TextBuf = new StringBuilder(96);
        public StringBuilder AltTextBuf = new StringBuilder(96);

        public void EnsureForInputWidth(int width, int dstHeight, int numClasses)
        {
            int stemC = dstHeight >= 24 ? 24 : 16;
            int s2C = dstHeight >= 24 ? 48 : 32;
            int projC = dstHeight >= 24 ? 96 : 64;
            EnsureForInputWidth(width, dstHeight, numClasses, stemC, s2C, projC);
        }

        public void EnsureForInputWidth(int width, int dstHeight, int numClasses, int stemC, int s2C, int projC)
        {
            int t = width >> 1;
            int h1 = dstHeight >> 1;
            int h2 = dstHeight >> 2;
            int inLen = 3 * dstHeight * width;
            int stemLen = stemC * h1 * width;
            int midLen = Math.Max(stemC * h1 * t, s2C * h2 * t);
            int projLen = projC * t;
            int logitsLen = numClasses * t;
            int packLen = Math.Max(s2C * h2, Math.Max(stemC * 9, projC)) * 16;

            if (InputChw == null || InputChw.Length < inLen) InputChw = new float[inLen];
            if (StemConv == null || StemConv.Length < stemLen) StemConv = new float[stemLen];
            if (BufA == null || BufA.Length < midLen) BufA = new float[midLen];
            if (BufB == null || BufB.Length < midLen) BufB = new float[midLen];
            if (BufC == null || BufC.Length < projLen) BufC = new float[projLen];
            if (Residual == null || Residual.Length < projLen) Residual = new float[projLen];
            if (Logits == null || Logits.Length < logitsLen) Logits = new float[logitsLen];
            if (PwPackBuf == null || PwPackBuf.Length < packLen) PwPackBuf = new float[packLen];
            if (X0 == null || X0.Length < width) X0 = new int[width];
            if (X1 == null || X1.Length < width) X1 = new int[width];
            if (Wx == null || Wx.Length < width) Wx = new float[width];
            if (Top2Chars == null || Top2Chars.Length < t) Top2Chars = new char[t];
            if (Top1Margins == null || Top1Margins.Length < t) Top1Margins = new float[t];
            if (EmittedTimesteps == null || EmittedTimesteps.Length < t) EmittedTimesteps = new int[t];
            if (BlankCandChars == null || BlankCandChars.Length < t) BlankCandChars = new char[t];
            if (BlankCandMargins == null || BlankCandMargins.Length < t) BlankCandMargins = new float[t];
        }
    }

    /// <summary>
    /// Immutable, thread-safe pure .NET 10 managed inference engine for SCCNN01 v3/v4 (Mini-CRNN CTC V2-VertCat).
    /// Zero external dependencies, zero BatchNorm at runtime (folded at export time).
    /// </summary>
    public sealed class MiniCnnModel
    {
        private static readonly byte[] MagicBytes = new byte[] { (byte)'S', (byte)'C', (byte)'C', (byte)'N', (byte)'N', (byte)'0', (byte)'1', 0 };

        public int Version { get; private set; }
        public int DstHeight { get; private set; }
        public int NumClasses { get; private set; }
        public int NumDilatedBlocks { get; private set; }
        public string Chars { get; private set; }
        internal static int AreaDownscaleMinSrcH = 28;

        // Folded weights & biases (10 layers for SCCNN01 v3, 12 layers for SCCNN01 v4)
        private readonly int _stemC;
        private readonly int _s2C;
        private readonly int _projC;
        private readonly float[] _stemW;
        private readonly float[] _stemB;
        private readonly float[] _s2W;
        private readonly float[] _s2B;
        private readonly float[] _s3dW;
        private readonly float[] _s3dB;
        private readonly float[] _s3pW;
        private readonly float[] _s3pB;
        private readonly float[] _projW;
        private readonly float[] _projB;
        private readonly float[] _s5aDwW;
        private readonly float[] _s5aDwB;
        private readonly float[] _s5aPwW;
        private readonly float[] _s5aPwB;
        private readonly float[] _s5bDwW;
        private readonly float[] _s5bDwB;
        private readonly float[] _s5bPwW;
        private readonly float[] _s5bPwB;
        private readonly float[] _s5cDwW;
        private readonly float[] _s5cDwB;
        private readonly float[] _s5cPwW;
        private readonly float[] _s5cPwB;
        private readonly float[] _headW;
        private readonly float[] _headB;

        // Pre-packed [oBlock, k, 6/4/1] weights for FMA Gemm6x16/6x8 kernels
        private readonly float[] _stemWPack;
        private readonly float[] _s2WPack;
        private readonly float[] _s3pWPack;
        private readonly float[] _projWPack;
        private readonly float[] _s5aPwWPack;
        private readonly float[] _s5bPwWPack;
        private readonly float[] _s5cPwWPack;
        private readonly float[] _headWPack;

        private MiniCnnModel(
            int version,
            int dstHeight,
            int numClasses,
            int numDilated,
            int stemC,
            int s2C,
            int projC,
            string chars,
            float[][] weights,
            float[][] biases)
        {
            Version = version;
            DstHeight = dstHeight;
            NumClasses = numClasses;
            NumDilatedBlocks = numDilated;
            _stemC = stemC;
            _s2C = s2C;
            _projC = projC;
            Chars = chars;

            _stemW = weights[0]; _stemB = biases[0];
            _s2W = weights[1]; _s2B = biases[1];
            _s3dW = weights[2]; _s3dB = biases[2];
            _s3pW = weights[3]; _s3pB = biases[3];
            _projW = weights[4]; _projB = biases[4];
            _s5aDwW = weights[5]; _s5aDwB = biases[5];
            _s5aPwW = weights[6]; _s5aPwB = biases[6];
            _s5bDwW = weights[7]; _s5bDwB = biases[7];
            _s5bPwW = weights[8]; _s5bPwB = biases[8];
            if (numDilated >= 3 && weights.Length >= 12)
            {
                _s5cDwW = weights[9]; _s5cDwB = biases[9];
                _s5cPwW = weights[10]; _s5cPwB = biases[10];
                _headW = weights[11]; _headB = biases[11];
            }
            else
            {
                _headW = weights[9]; _headB = biases[9];
            }

            int h2 = dstHeight >> 2;
            int vertCatC = s2C * h2;
            _stemWPack = PackWeights6(_stemW, stemC, 3 * 9);
            _s2WPack = PackWeights6(_s2W, s2C, stemC * 9);
            _s3pWPack = PackWeights6(_s3pW, s2C, s2C);
            _projWPack = PackWeights6(_projW, projC, vertCatC);
            _s5aPwWPack = PackWeights6(_s5aPwW, projC, projC);
            _s5bPwWPack = PackWeights6(_s5bPwW, projC, projC);
            if (_s5cPwW != null)
            {
                _s5cPwWPack = PackWeights6(_s5cPwW, projC, projC);
            }
            _headWPack = PackWeights6(_headW, numClasses, projC);
        }

        private static float[] PackWeights6(float[] w, int outC, int inK)
        {
            float[] packed = new float[outC * inK];
            int o = 0;
            for (; o + 5 < outC; o += 6)
            {
                int dstBase = o * inK;
                for (int k = 0; k < inK; k++)
                {
                    int d = dstBase + k * 6;
                    packed[d] = w[o * inK + k];
                    packed[d + 1] = w[(o + 1) * inK + k];
                    packed[d + 2] = w[(o + 2) * inK + k];
                    packed[d + 3] = w[(o + 3) * inK + k];
                    packed[d + 4] = w[(o + 4) * inK + k];
                    packed[d + 5] = w[(o + 5) * inK + k];
                }
            }
            if (o + 3 < outC)
            {
                int dstBase = o * inK;
                for (int k = 0; k < inK; k++)
                {
                    int d = dstBase + k * 4;
                    packed[d] = w[o * inK + k];
                    packed[d + 1] = w[(o + 1) * inK + k];
                    packed[d + 2] = w[(o + 2) * inK + k];
                    packed[d + 3] = w[(o + 3) * inK + k];
                }
                o += 4;
            }
            if (o < outC)
            {
                int remOff = o * inK;
                Array.Copy(w, remOff, packed, remOff, (outC - o) * inK);
            }
            return packed;
        }

        public static MiniCnnModel Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                throw new FileNotFoundException("Mini-CNN model file not found.", path);
            }

            byte[] raw = File.ReadAllBytes(path);
            using (MemoryStream ms = new MemoryStream(raw, false))
            using (BinaryReader br = new BinaryReader(ms, Encoding.ASCII))
            {
                byte[] magic = br.ReadBytes(8);
                if (magic.Length != 8)
                {
                    throw new InvalidDataException("Truncated Mini-CNN magic header.");
                }
                for (int i = 0; i < 8; i++)
                {
                    if (magic[i] != MagicBytes[i])
                    {
                        throw new InvalidDataException("Invalid Mini-CNN magic header.");
                    }
                }

                int version = (int)br.ReadUInt32();
                int dstH = (int)br.ReadUInt32();
                int numClasses = (int)br.ReadUInt32();
                int numDilated = (int)br.ReadUInt32();
                bool isV3 = (version == 3 && dstH == 16 && numDilated == 2);
                bool isV4 = (version == 4 && dstH == 24 && numDilated == 3);
                if ((!isV3 && !isV4) || numClasses < 2)
                {
                    throw new InvalidDataException(
                        "Unsupported Mini-CNN model header (version=" + version +
                        ", dstH=" + dstH + ", classes=" + numClasses + ", dilated=" + numDilated + ").");
                }

                int alphaLen = (int)br.ReadUInt32();
                if (alphaLen != numClasses - 1)
                {
                    throw new InvalidDataException("Alphabet length does not match NumClasses - 1.");
                }
                byte[] alphaBytes = br.ReadBytes(alphaLen);
                if (alphaBytes.Length != alphaLen)
                {
                    throw new InvalidDataException("Truncated Mini-CNN alphabet.");
                }
                string chars = Encoding.ASCII.GetString(alphaBytes);

                int expectedLayers = isV4 ? 12 : 10;
                int layerCount = (int)br.ReadUInt32();
                if (layerCount != expectedLayers)
                {
                    throw new InvalidDataException("Expected " + expectedLayers + " folded layers in SCCNN01 v" + version + ", got " + layerCount + ".");
                }

                int stemC = isV4 ? 24 : 16;
                int s2C = isV4 ? 48 : 32;
                int projC = isV4 ? 96 : 64;
                int[] expectedW = isV4
                    ? new int[] { 648, 10368, 432, 2304, 27648, 480, 9216, 480, 9216, 480, 9216, numClasses * 96 }
                    : new int[] { 432, 4608, 288, 1024, 8192, 320, 4096, 320, 4096, numClasses * 64 };
                int[] expectedB = isV4
                    ? new int[] { 24, 48, 48, 48, 96, 96, 96, 96, 96, 96, 96, numClasses }
                    : new int[] { 16, 32, 32, 32, 64, 64, 64, 64, 64, numClasses };

                float[][] weights = new float[expectedLayers][];
                float[][] biases = new float[expectedLayers][];
                for (int i = 0; i < expectedLayers; i++)
                {
                    int wc = (int)br.ReadUInt32();
                    int bc = (int)br.ReadUInt32();
                    if (wc != expectedW[i] || bc != expectedB[i])
                    {
                        throw new InvalidDataException(
                            "Layer " + i + " shape mismatch (got w=" + wc + ", b=" + bc +
                            "; expected w=" + expectedW[i] + ", b=" + expectedB[i] + ").");
                    }

                    byte[] wb = br.ReadBytes(wc * 4);
                    if (wb.Length != wc * 4) throw new InvalidDataException("Truncated layer weights at layer " + i);
                    float[] wf = new float[wc];
                    Buffer.BlockCopy(wb, 0, wf, 0, wc * 4);

                    byte[] bb = br.ReadBytes(bc * 4);
                    if (bb.Length != bc * 4) throw new InvalidDataException("Truncated layer biases at layer " + i);
                    float[] bf = new float[bc];
                    Buffer.BlockCopy(bb, 0, bf, 0, bc * 4);

                    weights[i] = wf;
                    biases[i] = bf;
                }

                return new MiniCnnModel(version, dstH, numClasses, numDilated, stemC, s2C, projC, chars, weights, biases);
            }
        }

        /// <summary>
        /// Extract a horizontal row strip from BGRA image (with edge padding in Y),
        /// convert BGRA -> RGB [0,1], and resize to (3, dstH, dstW) using exact half-pixel
        /// bilinear interpolation matching model.py bit-for-bit.
        /// </summary>
        public int ExtractAndResizeStripRgb(
            byte[] bgra,
            int imgW,
            int imgH,
            double centerY,
            int stripH,
            MiniCnnWorkspace ws)
        {
            return ExtractAndResizeStripRgb(bgra, imgW, imgH, centerY, stripH, 0, ws);
        }

        /// <summary>
        /// Extract a horizontal row strip from BGRA image starting at cropStartX (with edge padding in Y),
        /// convert BGRA -> RGB [0,1], and resize to (3, dstH, dstW) using exact half-pixel
        /// bilinear interpolation matching model.py bit-for-bit.
        /// </summary>
        public int ExtractAndResizeStripRgb(
            byte[] bgra,
            int imgW,
            int imgH,
            double centerY,
            int stripH,
            int cropStartX,
            MiniCnnWorkspace ws)
        {
            return ExtractAndResizeStripRgb(bgra, imgW, imgH, centerY, stripH, cropStartX, imgW, ws);
        }

        /// <summary>
        /// Extract a horizontal row strip from BGRA image in [cropStartX, cropEndX) (with edge padding in Y),
        /// convert BGRA -> RGB [0,1], and resize to (3, dstH, dstW) using exact half-pixel
        /// bilinear interpolation matching model.py bit-for-bit.
        /// </summary>
        public int ExtractAndResizeStripRgb(
            byte[] bgra,
            int imgW,
            int imgH,
            double centerY,
            int stripH,
            int cropStartX,
            int cropEndX,
            MiniCnnWorkspace ws)
        {
            int dstH = DstHeight;
            int srcH = Math.Max(12, stripH);
            int maxStartX = Math.Max(0, imgW - 32);
            if (cropStartX < 0) cropStartX = 0;
            else if (cropStartX > maxStartX) cropStartX = maxStartX;
            int minEndX = Math.Min(imgW, cropStartX + 32);
            if (cropEndX <= 0 || cropEndX > imgW) cropEndX = imgW;
            else if (cropEndX < minEndX) cropEndX = minEndX;
            int srcW = cropEndX - cropStartX;
            int dstW = Math.Max(16, (int)Math.Round(srcW * (double)dstH / (double)srcH, MidpointRounding.ToEven));
            if ((dstW & 1) != 0) dstW++;

            ws.EnsureForInputWidth(dstW, dstH, NumClasses, _stemC, _s2C, _projC);

            if (srcH >= AreaDownscaleMinSrcH && srcH > dstH)
            {
                ExtractAndResizeStripRgbArea(bgra, imgW, imgH, centerY, srcH, cropStartX, srcW, dstW, dstH, ws);
                return dstW;
            }

            int top = (int)Math.Round(centerY - srcH * 0.5, MidpointRounding.ToEven);
            int[] x0Arr = ws.X0;
            int[] x1Arr = ws.X1;
            float[] wxArr = ws.Wx;

            float scaleX = (float)srcW / (float)dstW;
            float maxX = (float)Math.Max(0, srcW - 1);
            for (int x = 0; x < dstW; x++)
            {
                float xs = (x + 0.5f) * scaleX - 0.5f;
                if (xs < 0.0f) xs = 0.0f;
                else if (xs > maxX) xs = maxX;
                int ix0 = (int)Math.Floor(xs);
                int ix1 = ix0 + 1;
                if (ix1 >= srcW) ix1 = srcW - 1;
                x0Arr[x] = (cropStartX + ix0) * 4;
                x1Arr[x] = (cropStartX + ix1) * 4;
                wxArr[x] = xs - ix0;
            }

            float[] outChw = ws.InputChw;
            int planeSize = dstH * dstW;
            int strideBytes = imgW * 4;
            float scaleY = (float)srcH / (float)dstH;
            float maxY = (float)Math.Max(0, srcH - 1);
            float inv255 = 1.0f / 255.0f;

            for (int y = 0; y < dstH; y++)
            {
                float ys = (y + 0.5f) * scaleY - 0.5f;
                if (ys < 0.0f) ys = 0.0f;
                else if (ys > maxY) ys = maxY;
                int iy0 = (int)Math.Floor(ys);
                int iy1 = iy0 + 1;
                if (iy1 >= srcH) iy1 = srcH - 1;
                float wy = ys - iy0;
                float wy0 = 1.0f - wy;

                int sy0 = top + iy0;
                if (sy0 < 0) sy0 = 0;
                else if (sy0 >= imgH) sy0 = imgH - 1;
                int sy1 = top + iy1;
                if (sy1 < 0) sy1 = 0;
                else if (sy1 >= imgH) sy1 = imgH - 1;

                int rowOff0 = sy0 * strideBytes;
                int rowOff1 = sy1 * strideBytes;
                int dstRowR = y * dstW;
                int dstRowG = planeSize + dstRowR;
                int dstRowB = planeSize + dstRowG;

                for (int x = 0; x < dstW; x++)
                {
                    int px0 = x0Arr[x];
                    int px1 = x1Arr[x];
                    float wx = wxArr[x];
                    float wx0 = 1.0f - wx;

                    int p00 = rowOff0 + px0;
                    int p01 = rowOff0 + px1;
                    int p10 = rowOff1 + px0;
                    int p11 = rowOff1 + px1;

                    // BGRA -> RGB channels
                    float bTop = (bgra[p00] * wx0 + bgra[p01] * wx) * inv255;
                    float bBot = (bgra[p10] * wx0 + bgra[p11] * wx) * inv255;
                    outChw[dstRowB + x] = bTop * wy0 + bBot * wy;

                    float gTop = (bgra[p00 + 1] * wx0 + bgra[p01 + 1] * wx) * inv255;
                    float gBot = (bgra[p10 + 1] * wx0 + bgra[p11 + 1] * wx) * inv255;
                    outChw[dstRowG + x] = gTop * wy0 + gBot * wy;

                    float rTop = (bgra[p00 + 2] * wx0 + bgra[p01 + 2] * wx) * inv255;
                    float rBot = (bgra[p10 + 2] * wx0 + bgra[p11 + 2] * wx) * inv255;
                    outChw[dstRowR + x] = rTop * wy0 + rBot * wy;
                }
            }

            return dstW;
        }

        private static void ExtractAndResizeStripRgbArea(
            byte[] bgra,
            int imgW,
            int imgH,
            double centerY,
            int srcH,
            int cropStartX,
            int srcW,
            int dstW,
            int dstH,
            MiniCnnWorkspace ws)
        {
            int top = (int)Math.Round(centerY - srcH * 0.5, MidpointRounding.ToEven);
            float[] outChw = ws.InputChw;
            int planeSize = dstH * dstW;
            int strideBytes = imgW * 4;
            float scaleY = (float)srcH / (float)dstH;
            float scaleX = (float)srcW / (float)dstW;
            float inv255 = 1.0f / 255.0f;

            for (int y = 0; y < dstH; y++)
            {
                float fy0 = y * scaleY;
                float fy1 = fy0 + scaleY;
                int iy0 = (int)Math.Floor(fy0);
                int iy1 = (int)Math.Ceiling(fy1);
                if (iy0 < 0) iy0 = 0;
                if (iy1 > srcH) iy1 = srcH;
                if (iy1 <= iy0) iy1 = Math.Min(srcH, iy0 + 1);

                int dstRowR = y * dstW;
                int dstRowG = planeSize + dstRowR;
                int dstRowB = planeSize + dstRowG;

                for (int x = 0; x < dstW; x++)
                {
                    float fx0 = x * scaleX;
                    float fx1 = fx0 + scaleX;
                    int ix0 = (int)Math.Floor(fx0);
                    int ix1 = (int)Math.Ceiling(fx1);
                    if (ix0 < 0) ix0 = 0;
                    if (ix1 > srcW) ix1 = srcW;
                    if (ix1 <= ix0) ix1 = Math.Min(srcW, ix0 + 1);

                    float sumR = 0.0f, sumG = 0.0f, sumB = 0.0f, wSum = 0.0f;
                    for (int iy = iy0; iy < iy1; iy++)
                    {
                        float oy0 = iy > fy0 ? iy : fy0;
                        float oy1 = (iy + 1) < fy1 ? (iy + 1) : fy1;
                        float wy = oy1 - oy0;
                        if (wy <= 0.0f) continue;

                        int sy = top + iy;
                        if (sy < 0) sy = 0;
                        else if (sy >= imgH) sy = imgH - 1;
                        int rowOff = sy * strideBytes;

                        for (int ix = ix0; ix < ix1; ix++)
                        {
                            float ox0 = ix > fx0 ? ix : fx0;
                            float ox1 = (ix + 1) < fx1 ? (ix + 1) : fx1;
                            float w = wy * (ox1 - ox0);
                            if (w <= 0.0f) continue;

                            int px = rowOff + (cropStartX + ix) * 4;
                            sumB += bgra[px] * w;
                            sumG += bgra[px + 1] * w;
                            sumR += bgra[px + 2] * w;
                            wSum += w;
                        }
                    }

                    float inv = (wSum > 0.0f) ? (inv255 / wSum) : 0.0f;
                    outChw[dstRowR + x] = sumR * inv;
                    outChw[dstRowG + x] = sumG * inv;
                    outChw[dstRowB + x] = sumB * inv;
                }
            }
        }

        /// <summary>
        /// In-buffer strip extraction with percentile p2/p98 adaptive local contrast stretch
        /// over the active right-hand text band (immune to isolated black/white outlier pixels).
        /// </summary>
        public int ExtractAndResizeStripRgbEnhanced(
            byte[] bgra,
            int imgW,
            int imgH,
            double centerY,
            int stripH,
            int cropStartX,
            int cropEndX,
            bool localContrastBoost,
            MiniCnnWorkspace ws)
        {
            int dstW = ExtractAndResizeStripRgb(bgra, imgW, imgH, centerY, stripH, cropStartX, cropEndX, ws);
            if (!localContrastBoost) return dstW;

            int dstH = DstHeight;
            int planeSize = dstH * dstW;
            float[] chw = ws.InputChw;
            Span<int> hist = stackalloc int[64];
            hist.Clear();

            int xStart = dstW > 128 ? (dstW * 35) / 100 : 0;
            int sampleCount = 0;
            for (int y = 0; y < dstH; y++)
            {
                int row = y * dstW;
                for (int x = xStart; x < dstW; x++)
                {
                    int i = row + x;
                    float lum = 0.299f * chw[i] + 0.587f * chw[planeSize + i] + 0.114f * chw[planeSize * 2 + i];
                    int bin = (int)(lum * 63.0f);
                    if (bin < 0) bin = 0;
                    else if (bin > 63) bin = 63;
                    hist[bin]++;
                    sampleCount++;
                }
            }

            if (sampleCount <= 0) return dstW;
            int targetLo = Math.Max(1, (sampleCount * 2) / 100);
            int targetHi = Math.Max(targetLo + 1, (sampleCount * 98) / 100);
            int cum = 0;
            int binLo = 0;
            int binHi = 63;
            bool gotLo = false;
            for (int b = 0; b < 64; b++)
            {
                cum += hist[b];
                if (!gotLo && cum >= targetLo) { binLo = b; gotLo = true; }
                if (cum >= targetHi) { binHi = b; break; }
            }

            float p02 = binLo / 63.0f;
            float p98 = binHi / 63.0f;
            if (p02 > 0.18f || (p98 - p02) < 0.72f)
            {
                float scale = 1.0f / Math.Max(0.18f, p98 - p02);
                int total = planeSize * 3;
                for (int i = 0; i < total; i++)
                {
                    float v = (chw[i] - p02) * scale;
                    if (v < 0.0f) v = 0.0f;
                    else if (v > 1.0f) v = 1.0f;
                    chw[i] = v;
                }
            }
            return dstW;
        }

        /// <summary>
        /// Execute forward pass on (3, DstHeight, width) float32 CHW tensor in ws.InputChw (or explicit inputChw).
        /// Supports both SCCNN01 v3 (H=16, 2 dilated blocks) and v4 (H=24, 3 dilated blocks).
        /// Output logits of shape (NumClasses, outT) are written into ws.Logits.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Forward(float[] inputChw, int width, MiniCnnWorkspace ws, out int outT)
        {
            if ((width & 1) != 0 || width < 2)
            {
                throw new ArgumentException("Width must be even and >= 2.", "width");
            }
            ws.EnsureForInputWidth(width, DstHeight, NumClasses, _stemC, _s2C, _projC);

            int t = width >> 1;
            int h1 = DstHeight >> 1;
            int h2 = DstHeight >> 2;
            int vertCatC = _s2C * h2;
            outT = t;

            // 1. Stem: Conv2d(3->stemC, 3x3, stride=(2,1), pad=1) + ReLU -> (stemC, h1, W)
            Conv2dRelu(inputChw, 3, DstHeight, width, _stemW, _stemWPack, _stemB, _stemC, 2, 1, ws.StemConv, ws.PwPackBuf);

            // 2. Stem MaxPool(1, 2) -> (stemC, h1, T) in ws.BufA
            MaxPoolW2(ws.StemConv, _stemC, h1, width, ws.BufA);

            // 3. S2: Full Conv2d(stemC->s2C, 3x3, stride=(2,1), pad=1) + ReLU -> (s2C, h2, T) in ws.BufB
            Conv2dRelu(ws.BufA, _stemC, h1, t, _s2W, _s2WPack, _s2B, _s2C, 2, 1, ws.BufB, ws.PwPackBuf);

            // 4. S3Dw: Depthwise Conv2d(s2C, 3x3, stride=(1,1), pad=1) + ReLU -> (s2C, h2, T) in ws.BufA
            DepthwiseConv2dRelu(ws.BufB, _s2C, h2, t, _s3dW, _s3dB, ws.BufA);

            // 5. S3Pw: Pointwise 1x1(s2C->s2C) + ReLU -> (s2C, h2, T) in ws.BufB
            Pointwise2dRelu(ws.BufA, _s2C, h2, t, _s3pW, _s3pWPack, _s3pB, _s2C, ws.BufB, ws.PwPackBuf);

            // 6. VertCat (zero-copy reshape (s2C, h2, T) -> (vertCatC, T)) + Proj 1x1(vertCatC->projC) + ReLU -> ws.BufC
            Pw1d(ws.BufB, vertCatC, t, _projW, _projWPack, _projB, _projC, true, ws.BufC, ws.PwPackBuf);

            // 7. Residual Dilated Block 5a (dil=1, pad=2)
            Dw1dRelu(ws.BufC, _projC, t, _s5aDwW, _s5aDwB, 2, 1, ws.Residual);
            Pw1d(ws.Residual, _projC, t, _s5aPwW, _s5aPwWPack, _s5aPwB, _projC, false, ws.BufA, ws.PwPackBuf);
            AddReluInPlace(ws.BufC, ws.BufA, _projC * t);

            // 8. Residual Dilated Block 5b (dil=2, pad=4)
            Dw1dRelu(ws.BufC, _projC, t, _s5bDwW, _s5bDwB, 4, 2, ws.Residual);
            Pw1d(ws.Residual, _projC, t, _s5bPwW, _s5bPwWPack, _s5bPwB, _projC, false, ws.BufA, ws.PwPackBuf);
            AddReluInPlace(ws.BufC, ws.BufA, _projC * t);

            // 9. Optional Residual Dilated Block 5c (v4 only: dil=4, pad=8)
            if (NumDilatedBlocks >= 3 && _s5cDwW != null)
            {
                Dw1dRelu(ws.BufC, _projC, t, _s5cDwW, _s5cDwB, 8, 4, ws.Residual);
                Pw1d(ws.Residual, _projC, t, _s5cPwW, _s5cPwWPack, _s5cPwB, _projC, false, ws.BufA, ws.PwPackBuf);
                AddReluInPlace(ws.BufC, ws.BufA, _projC * t);
            }

            // 10. Head: 1x1(projC->NumClasses), no ReLU -> ws.Logits
            Pw1d(ws.BufC, _projC, t, _headW, _headWPack, _headB, NumClasses, false, ws.Logits, ws.PwPackBuf);
        }

        public float[] ForwardToArray(float[] inputChw, int width, MiniCnnWorkspace ws, out int outT)
        {
            Forward(inputChw, width, ws, out outT);
            int len = NumClasses * outT;
            float[] res = new float[len];
            Buffer.BlockCopy(ws.Logits, 0, res, 0, len * 4);
            return res;
        }

        public string CtcGreedyDecode(float[] logits, int outT, StringBuilder sb, out double meanCharProb)
        {
            int firstCharT;
            return CtcGreedyDecode(logits, outT, sb, out meanCharProb, out firstCharT);
        }

        public string CtcGreedyDecode(float[] logits, int outT, StringBuilder sb, out double meanCharProb, out int firstCharT)
        {
            int lastCharT;
            return CtcGreedyDecode(logits, outT, sb, out meanCharProb, out firstCharT, out lastCharT);
        }

        public string CtcGreedyDecode(
            float[] logits,
            int outT,
            StringBuilder sb,
            out double meanCharProb,
            out int firstCharT,
            out int lastCharT)
        {
            sb.Clear();
            int numC = NumClasses;
            int prev = -1;
            double probSum = 0.0;
            int probCount = 0;
            firstCharT = -1;
            lastCharT = -1;

            for (int t = 0; t < outT; t++)
            {
                int bestC = 0;
                float bestV = logits[t];
                for (int c = 1; c < numC; c++)
                {
                    float v = logits[c * outT + t];
                    if (v > bestV)
                    {
                        bestV = v;
                        bestC = c;
                    }
                }
                if (bestC != 0 && bestC != prev)
                {
                    if (firstCharT < 0) firstCharT = t;
                    lastCharT = t;
                    sb.Append(Chars[bestC - 1]);
                    double expSum = 0.0;
                    float cutoff = bestV - 8.0f;
                    for (int c = 0; c < numC; c++)
                    {
                        float v = logits[c * outT + t];
                        if (v >= cutoff)
                        {
                            expSum += Math.Exp(v - bestV);
                        }
                    }
                    probSum += (expSum > 0.0) ? (1.0 / expSum) : 0.0;
                    probCount++;
                }
                prev = bestC;
            }

            meanCharProb = (probCount > 0) ? (probSum / probCount) : 0.0;
            return sb.ToString();
        }

        public string CtcDecodeWithTop2(
            float[] logits,
            int outT,
            MiniCnnWorkspace ws,
            out double meanCharProb,
            out int firstCharT,
            out int lastCharT,
            out string altText)
        {
            StringBuilder sb = ws.TextBuf;
            sb.Clear();
            altText = null;
            int numC = NumClasses;
            int prev = -1;
            double probSum = 0.0;
            int probCount = 0;
            firstCharT = -1;
            lastCharT = -1;

            int minusIdx = Chars.IndexOf('-') + 1;
            int dotIdx = Chars.IndexOf('.') + 1;
            int spaceIdx = Chars.IndexOf(' ') + 1;

            int bestWeakCharPos = -1;
            float bestWeakMargin = 2.4f;
            char bestWeakSub = '\0';

            int bestBlankInsertPos = -1;
            float bestBlankMargin = 2.0f;
            char bestBlankChar = '\0';

            for (int t = 0; t < outT; t++)
            {
                int bestC = 0;
                float bestV = logits[t];
                int secondC = -1;
                float secondV = -1e30f;

                for (int c = 1; c < numC; c++)
                {
                    float v = logits[c * outT + t];
                    if (v > bestV)
                    {
                        secondV = bestV;
                        secondC = bestC;
                        bestV = v;
                        bestC = c;
                    }
                    else if (v > secondV)
                    {
                        secondV = v;
                        secondC = c;
                    }
                }

                if (bestC == 0)
                {
                    // Check if a punctuation/separator token (-, ., space) was narrowly beaten by blank
                    if (firstCharT >= 0 && sb.Length > 0 && prev != -1)
                    {
                        if (minusIdx > 0)
                        {
                            float mv = bestV - logits[minusIdx * outT + t];
                            if (mv < bestBlankMargin)
                            {
                                bestBlankMargin = mv;
                                bestBlankInsertPos = sb.Length;
                                bestBlankChar = '-';
                            }
                        }
                        if (dotIdx > 0)
                        {
                            float dv = bestV - logits[dotIdx * outT + t];
                            if (dv < bestBlankMargin)
                            {
                                bestBlankMargin = dv;
                                bestBlankInsertPos = sb.Length;
                                bestBlankChar = '.';
                            }
                        }
                        if (spaceIdx > 0)
                        {
                            float sv = bestV - logits[spaceIdx * outT + t];
                            if (sv < bestBlankMargin)
                            {
                                bestBlankMargin = sv;
                                bestBlankInsertPos = sb.Length;
                                bestBlankChar = ' ';
                            }
                        }
                    }
                }
                else if (bestC != prev)
                {
                    if (firstCharT < 0) firstCharT = t;
                    lastCharT = t;
                    char ch = Chars[bestC - 1];
                    int curPos = sb.Length;
                    sb.Append(ch);

                    if (secondC > 0 && ws.Top1Margins != null && curPos < ws.Top1Margins.Length)
                    {
                        float margin = bestV - secondV;
                        char sCh = Chars[secondC - 1];
                        ws.Top2Chars[curPos] = sCh;
                        ws.Top1Margins[curPos] = margin;
                        ws.EmittedTimesteps[curPos] = t;
                        if (margin < bestWeakMargin && IsNumericOrSignConfusion(ch, sCh))
                        {
                            bestWeakMargin = margin;
                            bestWeakCharPos = curPos;
                            bestWeakSub = sCh;
                        }
                    }

                    if (secondC >= 0 && (bestV - secondV) > 6.0f)
                    {
                        probSum += 0.998;
                    }
                    else
                    {
                        double expSum = 0.0;
                        float cutoff = bestV - 8.0f;
                        for (int c = 0; c < numC; c++)
                        {
                            float v = logits[c * outT + t];
                            if (v >= cutoff)
                            {
                                expSum += Math.Exp(v - bestV);
                            }
                        }
                        probSum += (expSum > 0.0) ? (1.0 / expSum) : 0.0;
                    }
                    probCount++;
                }
                prev = bestC;
            }

            meanCharProb = (probCount > 0) ? (probSum / probCount) : 0.0;
            string primary = sb.ToString();

            // Build at most 1 targeted Top-2 alternative string (prefer low-margin minus/dot blank insertion if tighter, else digit/sign swap)
            if (bestBlankInsertPos >= 0 && (bestWeakCharPos < 0 || bestBlankMargin <= bestWeakMargin))
            {
                StringBuilder alt = ws.AltTextBuf;
                alt.Clear();
                alt.Append(primary, 0, bestBlankInsertPos);
                alt.Append(bestBlankChar);
                if (bestBlankInsertPos < primary.Length)
                {
                    alt.Append(primary, bestBlankInsertPos, primary.Length - bestBlankInsertPos);
                }
                altText = alt.ToString();
            }
            else if (bestWeakCharPos >= 0 && bestWeakCharPos < primary.Length)
            {
                StringBuilder alt = ws.AltTextBuf;
                alt.Clear();
                alt.Append(primary);
                alt[bestWeakCharPos] = bestWeakSub;
                altText = alt.ToString();
            }

            return primary;
        }

        private static bool IsNumericOrSignConfusion(char a, char b)
        {
            if (a == '-' || b == '-' || a == '.' || b == '.' || a == ' ' || b == ' ') return true;
            bool aDig = (a >= '0' && a <= '9');
            bool bDig = (b >= '0' && b <= '9');
            return aDig && bDig;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void Gemm6x16Fma(
            ReadOnlySpan<Vector256<float>> aPack,
            float[] wPack,
            float[] b,
            int outC,
            int inK,
            bool applyRelu,
            Span<float> outSpan,
            int outStride,
            int colOff)
        {
            // Register-blocked 6 outC x 16 cols (12 YMM accumulators + 2 input vecs + 1 broadcast weight = 15/16 YMM).
            Vector256<float> zero256 = Vector256<float>.Zero;
            ReadOnlySpan<float> wSpan = wPack;
            int o = 0;
            for (; o + 5 < outC; o += 6)
            {
                Vector256<float> a00 = Vector256.Create(b[o]); Vector256<float> a01 = a00;
                Vector256<float> a10 = Vector256.Create(b[o + 1]); Vector256<float> a11 = a10;
                Vector256<float> a20 = Vector256.Create(b[o + 2]); Vector256<float> a21 = a20;
                Vector256<float> a30 = Vector256.Create(b[o + 3]); Vector256<float> a31 = a30;
                Vector256<float> a40 = Vector256.Create(b[o + 4]); Vector256<float> a41 = a40;
                Vector256<float> a50 = Vector256.Create(b[o + 5]); Vector256<float> a51 = a50;

                int wOff = o * inK;
                int ak = 0;
                for (int k = 0; k < inK; k++, ak += 2, wOff += 6)
                {
                    Vector256<float> x0 = aPack[ak];
                    Vector256<float> x1 = aPack[ak + 1];

                    Vector256<float> w0 = Vector256.Create(wSpan[wOff]);
                    a00 = Fma.MultiplyAdd(x0, w0, a00);
                    a01 = Fma.MultiplyAdd(x1, w0, a01);

                    Vector256<float> w1 = Vector256.Create(wSpan[wOff + 1]);
                    a10 = Fma.MultiplyAdd(x0, w1, a10);
                    a11 = Fma.MultiplyAdd(x1, w1, a11);

                    Vector256<float> w2 = Vector256.Create(wSpan[wOff + 2]);
                    a20 = Fma.MultiplyAdd(x0, w2, a20);
                    a21 = Fma.MultiplyAdd(x1, w2, a21);

                    Vector256<float> w3 = Vector256.Create(wSpan[wOff + 3]);
                    a30 = Fma.MultiplyAdd(x0, w3, a30);
                    a31 = Fma.MultiplyAdd(x1, w3, a31);

                    Vector256<float> w4 = Vector256.Create(wSpan[wOff + 4]);
                    a40 = Fma.MultiplyAdd(x0, w4, a40);
                    a41 = Fma.MultiplyAdd(x1, w4, a41);

                    Vector256<float> w5 = Vector256.Create(wSpan[wOff + 5]);
                    a50 = Fma.MultiplyAdd(x0, w5, a50);
                    a51 = Fma.MultiplyAdd(x1, w5, a51);
                }

                if (applyRelu)
                {
                    a00 = Vector256.Max(a00, zero256); a01 = Vector256.Max(a01, zero256);
                    a10 = Vector256.Max(a10, zero256); a11 = Vector256.Max(a11, zero256);
                    a20 = Vector256.Max(a20, zero256); a21 = Vector256.Max(a21, zero256);
                    a30 = Vector256.Max(a30, zero256); a31 = Vector256.Max(a31, zero256);
                    a40 = Vector256.Max(a40, zero256); a41 = Vector256.Max(a41, zero256);
                    a50 = Vector256.Max(a50, zero256); a51 = Vector256.Max(a51, zero256);
                }

                int o0 = o * outStride + colOff;
                a00.CopyTo(outSpan.Slice(o0, 8)); a01.CopyTo(outSpan.Slice(o0 + 8, 8));
                o0 += outStride;
                a10.CopyTo(outSpan.Slice(o0, 8)); a11.CopyTo(outSpan.Slice(o0 + 8, 8));
                o0 += outStride;
                a20.CopyTo(outSpan.Slice(o0, 8)); a21.CopyTo(outSpan.Slice(o0 + 8, 8));
                o0 += outStride;
                a30.CopyTo(outSpan.Slice(o0, 8)); a31.CopyTo(outSpan.Slice(o0 + 8, 8));
                o0 += outStride;
                a40.CopyTo(outSpan.Slice(o0, 8)); a41.CopyTo(outSpan.Slice(o0 + 8, 8));
                o0 += outStride;
                a50.CopyTo(outSpan.Slice(o0, 8)); a51.CopyTo(outSpan.Slice(o0 + 8, 8));
            }

            for (; o + 3 < outC; o += 4)
            {
                Vector256<float> a00 = Vector256.Create(b[o]); Vector256<float> a01 = a00;
                Vector256<float> a10 = Vector256.Create(b[o + 1]); Vector256<float> a11 = a10;
                Vector256<float> a20 = Vector256.Create(b[o + 2]); Vector256<float> a21 = a20;
                Vector256<float> a30 = Vector256.Create(b[o + 3]); Vector256<float> a31 = a30;

                int wOff = o * inK;
                int ak = 0;
                for (int k = 0; k < inK; k++, ak += 2, wOff += 4)
                {
                    Vector256<float> x0 = aPack[ak];
                    Vector256<float> x1 = aPack[ak + 1];

                    Vector256<float> w0 = Vector256.Create(wSpan[wOff]);
                    a00 = Fma.MultiplyAdd(x0, w0, a00); a01 = Fma.MultiplyAdd(x1, w0, a01);
                    Vector256<float> w1 = Vector256.Create(wSpan[wOff + 1]);
                    a10 = Fma.MultiplyAdd(x0, w1, a10); a11 = Fma.MultiplyAdd(x1, w1, a11);
                    Vector256<float> w2 = Vector256.Create(wSpan[wOff + 2]);
                    a20 = Fma.MultiplyAdd(x0, w2, a20); a21 = Fma.MultiplyAdd(x1, w2, a21);
                    Vector256<float> w3 = Vector256.Create(wSpan[wOff + 3]);
                    a30 = Fma.MultiplyAdd(x0, w3, a30); a31 = Fma.MultiplyAdd(x1, w3, a31);
                }

                if (applyRelu)
                {
                    a00 = Vector256.Max(a00, zero256); a01 = Vector256.Max(a01, zero256);
                    a10 = Vector256.Max(a10, zero256); a11 = Vector256.Max(a11, zero256);
                    a20 = Vector256.Max(a20, zero256); a21 = Vector256.Max(a21, zero256);
                    a30 = Vector256.Max(a30, zero256); a31 = Vector256.Max(a31, zero256);
                }

                int o0 = o * outStride + colOff;
                a00.CopyTo(outSpan.Slice(o0, 8)); a01.CopyTo(outSpan.Slice(o0 + 8, 8));
                o0 += outStride;
                a10.CopyTo(outSpan.Slice(o0, 8)); a11.CopyTo(outSpan.Slice(o0 + 8, 8));
                o0 += outStride;
                a20.CopyTo(outSpan.Slice(o0, 8)); a21.CopyTo(outSpan.Slice(o0 + 8, 8));
                o0 += outStride;
                a30.CopyTo(outSpan.Slice(o0, 8)); a31.CopyTo(outSpan.Slice(o0 + 8, 8));
            }

            for (; o < outC; o++)
            {
                Vector256<float> a00 = Vector256.Create(b[o]);
                Vector256<float> a01 = a00;
                int wOff = o * inK;
                int ak = 0;
                for (int k = 0; k < inK; k++, ak += 2, wOff++)
                {
                    Vector256<float> w0 = Vector256.Create(wSpan[wOff]);
                    a00 = Fma.MultiplyAdd(aPack[ak], w0, a00);
                    a01 = Fma.MultiplyAdd(aPack[ak + 1], w0, a01);
                }
                if (applyRelu)
                {
                    a00 = Vector256.Max(a00, zero256);
                    a01 = Vector256.Max(a01, zero256);
                }
                int o0 = o * outStride + colOff;
                a00.CopyTo(outSpan.Slice(o0, 8));
                a01.CopyTo(outSpan.Slice(o0 + 8, 8));
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void Gemm6x8Fma(
            ReadOnlySpan<Vector256<float>> aPack,
            float[] wPack,
            float[] b,
            int outC,
            int inK,
            bool applyRelu,
            Span<float> outSpan,
            int outStride,
            int colOff)
        {
            Vector256<float> zero256 = Vector256<float>.Zero;
            ReadOnlySpan<float> wSpan = wPack;
            int o = 0;
            for (; o + 5 < outC; o += 6)
            {
                Vector256<float> a0 = Vector256.Create(b[o]);
                Vector256<float> a1 = Vector256.Create(b[o + 1]);
                Vector256<float> a2 = Vector256.Create(b[o + 2]);
                Vector256<float> a3 = Vector256.Create(b[o + 3]);
                Vector256<float> a4 = Vector256.Create(b[o + 4]);
                Vector256<float> a5 = Vector256.Create(b[o + 5]);

                int wOff = o * inK;
                for (int k = 0; k < inK; k++, wOff += 6)
                {
                    Vector256<float> xv = aPack[k];
                    a0 = Fma.MultiplyAdd(xv, Vector256.Create(wSpan[wOff]), a0);
                    a1 = Fma.MultiplyAdd(xv, Vector256.Create(wSpan[wOff + 1]), a1);
                    a2 = Fma.MultiplyAdd(xv, Vector256.Create(wSpan[wOff + 2]), a2);
                    a3 = Fma.MultiplyAdd(xv, Vector256.Create(wSpan[wOff + 3]), a3);
                    a4 = Fma.MultiplyAdd(xv, Vector256.Create(wSpan[wOff + 4]), a4);
                    a5 = Fma.MultiplyAdd(xv, Vector256.Create(wSpan[wOff + 5]), a5);
                }

                if (applyRelu)
                {
                    a0 = Vector256.Max(a0, zero256);
                    a1 = Vector256.Max(a1, zero256);
                    a2 = Vector256.Max(a2, zero256);
                    a3 = Vector256.Max(a3, zero256);
                    a4 = Vector256.Max(a4, zero256);
                    a5 = Vector256.Max(a5, zero256);
                }

                int o0 = o * outStride + colOff;
                a0.CopyTo(outSpan.Slice(o0, 8)); o0 += outStride;
                a1.CopyTo(outSpan.Slice(o0, 8)); o0 += outStride;
                a2.CopyTo(outSpan.Slice(o0, 8)); o0 += outStride;
                a3.CopyTo(outSpan.Slice(o0, 8)); o0 += outStride;
                a4.CopyTo(outSpan.Slice(o0, 8)); o0 += outStride;
                a5.CopyTo(outSpan.Slice(o0, 8));
            }

            for (; o + 3 < outC; o += 4)
            {
                Vector256<float> a0 = Vector256.Create(b[o]);
                Vector256<float> a1 = Vector256.Create(b[o + 1]);
                Vector256<float> a2 = Vector256.Create(b[o + 2]);
                Vector256<float> a3 = Vector256.Create(b[o + 3]);

                int wOff = o * inK;
                for (int k = 0; k < inK; k++, wOff += 4)
                {
                    Vector256<float> xv = aPack[k];
                    a0 = Fma.MultiplyAdd(xv, Vector256.Create(wSpan[wOff]), a0);
                    a1 = Fma.MultiplyAdd(xv, Vector256.Create(wSpan[wOff + 1]), a1);
                    a2 = Fma.MultiplyAdd(xv, Vector256.Create(wSpan[wOff + 2]), a2);
                    a3 = Fma.MultiplyAdd(xv, Vector256.Create(wSpan[wOff + 3]), a3);
                }

                if (applyRelu)
                {
                    a0 = Vector256.Max(a0, zero256);
                    a1 = Vector256.Max(a1, zero256);
                    a2 = Vector256.Max(a2, zero256);
                    a3 = Vector256.Max(a3, zero256);
                }

                int o0 = o * outStride + colOff;
                a0.CopyTo(outSpan.Slice(o0, 8)); o0 += outStride;
                a1.CopyTo(outSpan.Slice(o0, 8)); o0 += outStride;
                a2.CopyTo(outSpan.Slice(o0, 8)); o0 += outStride;
                a3.CopyTo(outSpan.Slice(o0, 8));
            }

            for (; o < outC; o++)
            {
                Vector256<float> acc = Vector256.Create(b[o]);
                int wOff = o * inK;
                for (int k = 0; k < inK; k++, wOff++)
                {
                    acc = Fma.MultiplyAdd(aPack[k], Vector256.Create(wSpan[wOff]), acc);
                }
                if (applyRelu) acc = Vector256.Max(acc, zero256);
                acc.CopyTo(outSpan.Slice(o * outStride + colOff, 8));
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void Conv2dRelu(
            float[] inp,
            int inC,
            int inH,
            int inW,
            float[] w,
            float[] wPack,
            float[] b,
            int outC,
            int strideY,
            int pad,
            float[] outBuf,
            float[] packBuf)
        {
            int outH = (inH + 2 * pad - 3) / strideY + 1;
            int outW = inW;
            int inPlane = inH * inW;
            int outPlane = outH * outW;
            int wOutStride = inC * 9;
            int vecLen = Vector<float>.Count;
            Vector<float> zeroVec = Vector<float>.Zero;
            ReadOnlySpan<float> inSpan = inp.AsSpan();
            Span<float> outSpan = outBuf.AsSpan();

            if (Fma.IsSupported && outW >= 18 && wPack != null && packBuf != null && packBuf.Length >= wOutStride * 16)
            {
                int lim = outW - 1;
                Span<float> pack16 = packBuf.AsSpan(0, wOutStride * 16);
                ReadOnlySpan<Vector256<float>> aVec16 = MemoryMarshal.Cast<float, Vector256<float>>(pack16);
                Span<float> pack8 = packBuf.AsSpan(0, wOutStride * 8);
                ReadOnlySpan<Vector256<float>> aVec8 = MemoryMarshal.Cast<float, Vector256<float>>(pack8);

                for (int oy = 0; oy < outH; oy++)
                {
                    int outRowOff = oy * outW;
                    int iyBase = oy * strideY - pad;
                    bool hasPadY = (iyBase < 0 || iyBase + 2 >= inH);

                    int x = 1;
                    for (; x + 16 <= lim; x += 16)
                    {
                        if (hasPadY) pack16.Clear();
                        for (int i = 0; i < inC; i++)
                        {
                            int iPlaneBase = i * inPlane;
                            int kBase = i * 9;
                            for (int ky = 0; ky < 3; ky++)
                            {
                                int iy = iyBase + ky;
                                if (iy < 0 || iy >= inH) continue;
                                int inOff = iPlaneBase + iy * inW + x;
                                int pk = (kBase + ky * 3) << 4;
                                inSpan.Slice(inOff - 1, 16).CopyTo(pack16.Slice(pk, 16));
                                inSpan.Slice(inOff, 16).CopyTo(pack16.Slice(pk + 16, 16));
                                inSpan.Slice(inOff + 1, 16).CopyTo(pack16.Slice(pk + 32, 16));
                            }
                        }
                        Gemm6x16Fma(aVec16, wPack, b, outC, wOutStride, true, outSpan, outPlane, outRowOff + x);
                    }

                    for (; x + 8 <= lim; x += 8)
                    {
                        if (hasPadY) pack8.Clear();
                        for (int i = 0; i < inC; i++)
                        {
                            int iPlaneBase = i * inPlane;
                            int kBase = i * 9;
                            for (int ky = 0; ky < 3; ky++)
                            {
                                int iy = iyBase + ky;
                                if (iy < 0 || iy >= inH) continue;
                                int inOff = iPlaneBase + iy * inW + x;
                                int pk = (kBase + ky * 3) << 3;
                                inSpan.Slice(inOff - 1, 8).CopyTo(pack8.Slice(pk, 8));
                                inSpan.Slice(inOff, 8).CopyTo(pack8.Slice(pk + 8, 8));
                                inSpan.Slice(inOff + 1, 8).CopyTo(pack8.Slice(pk + 16, 8));
                            }
                        }
                        Gemm6x8Fma(aVec8, wPack, b, outC, wOutStride, true, outSpan, outPlane, outRowOff + x);
                    }

                    // Scalar borders: left edge (x = 0), interior tail (x..lim-1), right edge (x = lim)
                    int xTailStart = x;
                    for (int oS = 0; oS < outC; oS++)
                    {
                        float bias = b[oS];
                        int rBase = oS * outPlane + outRowOff;
                        int woBase = oS * wOutStride;

                        float accL = bias;
                        float accR = bias;
                        for (int i = 0; i < inC; i++)
                        {
                            int iPlaneBase = i * inPlane;
                            int wiBase = woBase + i * 9;
                            for (int ky = 0; ky < 3; ky++)
                            {
                                int iy = iyBase + ky;
                                if (iy < 0 || iy >= inH) continue;
                                int inRow = iPlaneBase + iy * inW;
                                int wk = wiBase + ky * 3;
                                accL += inSpan[inRow] * w[wk + 1] + inSpan[inRow + 1] * w[wk + 2];
                                accR += inSpan[inRow + lim - 1] * w[wk] + inSpan[inRow + lim] * w[wk + 1];
                            }
                        }
                        outSpan[rBase] = accL > 0.0f ? accL : 0.0f;
                        outSpan[rBase + lim] = accR > 0.0f ? accR : 0.0f;

                        for (int tx = xTailStart; tx < lim; tx++)
                        {
                            float accT = bias;
                            for (int i = 0; i < inC; i++)
                            {
                                int iPlaneBase = i * inPlane;
                                int wiBase = woBase + i * 9;
                                for (int ky = 0; ky < 3; ky++)
                                {
                                    int iy = iyBase + ky;
                                    if (iy < 0 || iy >= inH) continue;
                                    int inOff = iPlaneBase + iy * inW + tx;
                                    int wk = wiBase + ky * 3;
                                    accT += inSpan[inOff - 1] * w[wk] + inSpan[inOff] * w[wk + 1] + inSpan[inOff + 1] * w[wk + 2];
                                }
                            }
                            outSpan[rBase + tx] = accT > 0.0f ? accT : 0.0f;
                        }
                    }
                }
                return;
            }

            int o = 0;
            for (; o + 3 < outC; o += 4)
            {
                float b0 = b[o];
                float b1 = b[o + 1];
                float b2 = b[o + 2];
                float b3 = b[o + 3];
                int o0 = o * outPlane;
                int o1 = o0 + outPlane;
                int o2 = o1 + outPlane;
                int o3 = o2 + outPlane;
                outSpan.Slice(o0, outPlane).Fill(b0);
                outSpan.Slice(o1, outPlane).Fill(b1);
                outSpan.Slice(o2, outPlane).Fill(b2);
                outSpan.Slice(o3, outPlane).Fill(b3);

                int wo0 = o * wOutStride;
                int wo1 = wo0 + wOutStride;
                int wo2 = wo1 + wOutStride;
                int wo3 = wo2 + wOutStride;

                for (int i = 0; i < inC; i++)
                {
                    int iPlaneBase = i * inPlane;
                    int wi0 = wo0 + i * 9;
                    int wi1 = wo1 + i * 9;
                    int wi2 = wo2 + i * 9;
                    int wi3 = wo3 + i * 9;

                    for (int oy = 0; oy < outH; oy++)
                    {
                        int outOff = oy * outW;
                        int r0 = o0 + outOff;
                        int r1 = o1 + outOff;
                        int r2 = o2 + outOff;
                        int r3 = o3 + outOff;
                        int iyBase = oy * strideY - pad;

                        for (int ky = 0; ky < 3; ky++)
                        {
                            int iy = iyBase + ky;
                            if (iy < 0 || iy >= inH) continue;
                            int inRow = iPlaneBase + iy * inW;
                            int wk = ky * 3;
                            float a0 = w[wi0 + wk], a1 = w[wi0 + wk + 1], a2 = w[wi0 + wk + 2];
                            float c0 = w[wi1 + wk], c1 = w[wi1 + wk + 1], c2 = w[wi1 + wk + 2];
                            float d0 = w[wi2 + wk], d1 = w[wi2 + wk + 1], d2 = w[wi2 + wk + 2];
                            float e0 = w[wi3 + wk], e1 = w[wi3 + wk + 1], e2 = w[wi3 + wk + 2];

                            float pL0 = inSpan[inRow];
                            float pL1 = (inW > 1) ? inSpan[inRow + 1] : 0.0f;
                            outSpan[r0] += pL0 * a1 + pL1 * a2;
                            outSpan[r1] += pL0 * c1 + pL1 * c2;
                            outSpan[r2] += pL0 * d1 + pL1 * d2;
                            outSpan[r3] += pL0 * e1 + pL1 * e2;

                            int lim = outW - 1;
                            int x = 1;
                            if (x + vecLen <= lim)
                            {
                                Vector<float> va0 = new Vector<float>(a0);
                                Vector<float> va1 = new Vector<float>(a1);
                                Vector<float> va2 = new Vector<float>(a2);
                                Vector<float> vc0 = new Vector<float>(c0);
                                Vector<float> vc1 = new Vector<float>(c1);
                                Vector<float> vc2 = new Vector<float>(c2);
                                Vector<float> vd0 = new Vector<float>(d0);
                                Vector<float> vd1 = new Vector<float>(d1);
                                Vector<float> vd2 = new Vector<float>(d2);
                                Vector<float> ve0 = new Vector<float>(e0);
                                Vector<float> ve1 = new Vector<float>(e1);
                                Vector<float> ve2 = new Vector<float>(e2);

                                for (; x + vecLen <= lim; x += vecLen)
                                {
                                    Vector<float> pm = new Vector<float>(inSpan.Slice(inRow + x - 1, vecLen));
                                    Vector<float> pc = new Vector<float>(inSpan.Slice(inRow + x, vecLen));
                                    Vector<float> pp = new Vector<float>(inSpan.Slice(inRow + x + 1, vecLen));

                                    Span<float> s0 = outSpan.Slice(r0 + x, vecLen);
                                    Span<float> s1 = outSpan.Slice(r1 + x, vecLen);
                                    Span<float> s2 = outSpan.Slice(r2 + x, vecLen);
                                    Span<float> s3 = outSpan.Slice(r3 + x, vecLen);

                                    (new Vector<float>(s0) + pm * va0 + pc * va1 + pp * va2).CopyTo(s0);
                                    (new Vector<float>(s1) + pm * vc0 + pc * vc1 + pp * vc2).CopyTo(s1);
                                    (new Vector<float>(s2) + pm * vd0 + pc * vd1 + pp * vd2).CopyTo(s2);
                                    (new Vector<float>(s3) + pm * ve0 + pc * ve1 + pp * ve2).CopyTo(s3);
                                }
                            }
                            for (; x < lim; x++)
                            {
                                float pm = inSpan[inRow + x - 1];
                                float pc = inSpan[inRow + x];
                                float pp = inSpan[inRow + x + 1];
                                outSpan[r0 + x] += pm * a0 + pc * a1 + pp * a2;
                                outSpan[r1 + x] += pm * c0 + pc * c1 + pp * c2;
                                outSpan[r2 + x] += pm * d0 + pc * d1 + pp * d2;
                                outSpan[r3 + x] += pm * e0 + pc * e1 + pp * e2;
                            }

                            if (outW > 1)
                            {
                                int rx = outW - 1;
                                float pRm = inSpan[inRow + rx - 1];
                                float pRc = inSpan[inRow + rx];
                                outSpan[r0 + rx] += pRm * a0 + pRc * a1;
                                outSpan[r1 + rx] += pRm * c0 + pRc * c1;
                                outSpan[r2 + rx] += pRm * d0 + pRc * d1;
                                outSpan[r3 + rx] += pRm * e0 + pRc * e1;
                            }
                        }
                    }
                }

                int idx = 0;
                for (; idx + vecLen <= outPlane; idx += vecLen)
                {
                    Span<float> s0 = outSpan.Slice(o0 + idx, vecLen);
                    Span<float> s1 = outSpan.Slice(o1 + idx, vecLen);
                    Span<float> s2 = outSpan.Slice(o2 + idx, vecLen);
                    Span<float> s3 = outSpan.Slice(o3 + idx, vecLen);
                    Vector.Max(new Vector<float>(s0), zeroVec).CopyTo(s0);
                    Vector.Max(new Vector<float>(s1), zeroVec).CopyTo(s1);
                    Vector.Max(new Vector<float>(s2), zeroVec).CopyTo(s2);
                    Vector.Max(new Vector<float>(s3), zeroVec).CopyTo(s3);
                }
                for (; idx < outPlane; idx++)
                {
                    float v0 = outSpan[o0 + idx]; outSpan[o0 + idx] = v0 > 0.0f ? v0 : 0.0f;
                    float v1 = outSpan[o1 + idx]; outSpan[o1 + idx] = v1 > 0.0f ? v1 : 0.0f;
                    float v2 = outSpan[o2 + idx]; outSpan[o2 + idx] = v2 > 0.0f ? v2 : 0.0f;
                    float v3 = outSpan[o3 + idx]; outSpan[o3 + idx] = v3 > 0.0f ? v3 : 0.0f;
                }
            }

            for (; o < outC; o++)
            {
                float bias = b[o];
                int oBase = o * outPlane;
                outSpan.Slice(oBase, outPlane).Fill(bias);
                int woBase = o * wOutStride;
                for (int i = 0; i < inC; i++)
                {
                    int iPlaneBase = i * inPlane;
                    int wiBase = woBase + i * 9;
                    for (int oy = 0; oy < outH; oy++)
                    {
                        int outRow = oBase + oy * outW;
                        int iyBase = oy * strideY - pad;
                        for (int ky = 0; ky < 3; ky++)
                        {
                            int iy = iyBase + ky;
                            if (iy < 0 || iy >= inH) continue;
                            int inRow = iPlaneBase + iy * inW;
                            int wRow = wiBase + ky * 3;
                            float w0 = w[wRow], w1 = w[wRow + 1], w2 = w[wRow + 2];
                            outSpan[outRow] += inSpan[inRow] * w1 + ((inW > 1) ? inSpan[inRow + 1] * w2 : 0.0f);
                            int lim = outW - 1;
                            int x = 1;
                            if (x + vecLen <= lim)
                            {
                                Vector<float> vw0 = new Vector<float>(w0);
                                Vector<float> vw1 = new Vector<float>(w1);
                                Vector<float> vw2 = new Vector<float>(w2);
                                for (; x + vecLen <= lim; x += vecLen)
                                {
                                    Vector<float> pm = new Vector<float>(inSpan.Slice(inRow + x - 1, vecLen));
                                    Vector<float> pc = new Vector<float>(inSpan.Slice(inRow + x, vecLen));
                                    Vector<float> pp = new Vector<float>(inSpan.Slice(inRow + x + 1, vecLen));
                                    Span<float> s = outSpan.Slice(outRow + x, vecLen);
                                    (new Vector<float>(s) + pm * vw0 + pc * vw1 + pp * vw2).CopyTo(s);
                                }
                            }
                            for (; x < lim; x++)
                            {
                                outSpan[outRow + x] += inSpan[inRow + x - 1] * w0 + inSpan[inRow + x] * w1 + inSpan[inRow + x + 1] * w2;
                            }
                            if (outW > 1)
                            {
                                int rx = outW - 1;
                                outSpan[outRow + rx] += inSpan[inRow + rx - 1] * w0 + inSpan[inRow + rx] * w1;
                            }
                        }
                    }
                }
                int idx = 0;
                for (; idx + vecLen <= outPlane; idx += vecLen)
                {
                    Span<float> s = outSpan.Slice(oBase + idx, vecLen);
                    Vector.Max(new Vector<float>(s), zeroVec).CopyTo(s);
                }
                for (; idx < outPlane; idx++)
                {
                    float v = outSpan[oBase + idx];
                    outSpan[oBase + idx] = v > 0.0f ? v : 0.0f;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void MaxPoolW2(float[] inp, int cCount, int hCount, int inW, float[] outBuf)
        {
            int outW = inW >> 1;
            int rows = cCount * hCount;
            for (int r = 0; r < rows; r++)
            {
                int iOff = r * inW;
                int oOff = r * outW;
                for (int x = 0; x < outW; x++)
                {
                    float a = inp[iOff + (x << 1)];
                    float b = inp[iOff + (x << 1) + 1];
                    outBuf[oOff + x] = (a >= b) ? a : b;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void DepthwiseConv2dRelu(
            float[] inp,
            int channels,
            int hCount,
            int wCount,
            float[] w,
            float[] b,
            float[] outBuf)
        {
            int plane = hCount * wCount;
            int vecLen = Vector<float>.Count;
            Vector<float> zeroVec = Vector<float>.Zero;
            ReadOnlySpan<float> inSpan = inp.AsSpan();
            Span<float> outSpan = outBuf.AsSpan();

            for (int c = 0; c < channels; c++)
            {
                float bias = b[c];
                int cBase = c * plane;
                int wBase = c * 9;

                for (int y = 0; y < hCount; y++)
                {
                    int outRow = cBase + y * wCount;
                    outSpan.Slice(outRow, wCount).Fill(bias);

                    for (int ky = 0; ky < 3; ky++)
                    {
                        int iy = y + ky - 1;
                        if (iy < 0 || iy >= hCount) continue;
                        int inRow = cBase + iy * wCount;
                        int wRow = wBase + ky * 3;
                        float w0 = w[wRow];
                        float w1 = w[wRow + 1];
                        float w2 = w[wRow + 2];

                        outSpan[outRow] += inSpan[inRow] * w1 + ((wCount > 1) ? inSpan[inRow + 1] * w2 : 0.0f);
                        int lim = wCount - 1;
                        int x = 1;
                        if (Fma.IsSupported && x + 8 <= lim)
                        {
                            Vector256<float> vw0 = Vector256.Create(w0);
                            Vector256<float> vw1 = Vector256.Create(w1);
                            Vector256<float> vw2 = Vector256.Create(w2);
                            for (; x + 8 <= lim; x += 8)
                            {
                                Span<float> s = outSpan.Slice(outRow + x, 8);
                                Vector256<float> acc = Vector256.Create((ReadOnlySpan<float>)s);
                                acc = Fma.MultiplyAdd(Vector256.Create(inSpan.Slice(inRow + x - 1, 8)), vw0, acc);
                                acc = Fma.MultiplyAdd(Vector256.Create(inSpan.Slice(inRow + x, 8)), vw1, acc);
                                acc = Fma.MultiplyAdd(Vector256.Create(inSpan.Slice(inRow + x + 1, 8)), vw2, acc);
                                acc.CopyTo(s);
                            }
                        }
                        if (x + vecLen <= lim)
                        {
                            Vector<float> vw0 = new Vector<float>(w0);
                            Vector<float> vw1 = new Vector<float>(w1);
                            Vector<float> vw2 = new Vector<float>(w2);
                            for (; x + vecLen <= lim; x += vecLen)
                            {
                                Vector<float> pm = new Vector<float>(inSpan.Slice(inRow + x - 1, vecLen));
                                Vector<float> pc = new Vector<float>(inSpan.Slice(inRow + x, vecLen));
                                Vector<float> pp = new Vector<float>(inSpan.Slice(inRow + x + 1, vecLen));
                                Span<float> s = outSpan.Slice(outRow + x, vecLen);
                                (new Vector<float>(s) + pm * vw0 + pc * vw1 + pp * vw2).CopyTo(s);
                            }
                        }
                        for (; x < lim; x++)
                        {
                            outSpan[outRow + x] += inSpan[inRow + x - 1] * w0 + inSpan[inRow + x] * w1 + inSpan[inRow + x + 1] * w2;
                        }
                        if (wCount > 1)
                        {
                            int rx = wCount - 1;
                            outSpan[outRow + rx] += inSpan[inRow + rx - 1] * w0 + inSpan[inRow + rx] * w1;
                        }
                    }

                    int idx = 0;
                    for (; idx + vecLen <= wCount; idx += vecLen)
                    {
                        Span<float> s = outSpan.Slice(outRow + idx, vecLen);
                        Vector.Max(new Vector<float>(s), zeroVec).CopyTo(s);
                    }
                    for (; idx < wCount; idx++)
                    {
                        float v = outSpan[outRow + idx];
                        outSpan[outRow + idx] = v > 0.0f ? v : 0.0f;
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void Pointwise2dRelu(
            float[] inp,
            int inC,
            int hCount,
            int wCount,
            float[] w,
            float[] wPack,
            float[] b,
            int outC,
            float[] outBuf,
            float[] packBuf)
        {
            Pw1d(inp, inC, hCount * wCount, w, wPack, b, outC, true, outBuf, packBuf);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void Pw1d(
            float[] inp,
            int inC,
            int lenT,
            float[] w,
            float[] wPack,
            float[] b,
            int outC,
            bool applyRelu,
            float[] outBuf,
            float[] packBuf)
        {
            // Safe SIMD register-blocked pointwise 1x1:
            // On x64 FMA CPUs, pack 16 (or 8) time-steps contiguously in L1D and accumulate
            // 6 output channels in Vector256<float> registers with pre-packed weights (zero unsafe).
            ReadOnlySpan<float> inSpan = inp.AsSpan();
            Span<float> outSpan = outBuf.AsSpan();

            if (Fma.IsSupported && lenT >= 8 && wPack != null && packBuf != null && packBuf.Length >= inC * 8)
            {
                int t = 0;
                if (packBuf.Length >= inC * 16)
                {
                    Span<float> pack16 = packBuf.AsSpan(0, inC * 16);
                    ReadOnlySpan<Vector256<float>> aVec16 = MemoryMarshal.Cast<float, Vector256<float>>(pack16);
                    for (; t + 16 <= lenT; t += 16)
                    {
                        for (int i = 0; i < inC; i++)
                        {
                            inSpan.Slice(i * lenT + t, 16).CopyTo(pack16.Slice(i * 16, 16));
                        }
                        Gemm6x16Fma(aVec16, wPack, b, outC, inC, applyRelu, outSpan, lenT, t);
                    }
                }

                if (t + 8 <= lenT)
                {
                    Span<float> pack8 = packBuf.AsSpan(0, inC * 8);
                    ReadOnlySpan<Vector256<float>> aVec8 = MemoryMarshal.Cast<float, Vector256<float>>(pack8);
                    for (; t + 8 <= lenT; t += 8)
                    {
                        for (int i = 0; i < inC; i++)
                        {
                            inSpan.Slice(i * lenT + t, 8).CopyTo(pack8.Slice(i * 8, 8));
                        }
                        Gemm6x8Fma(aVec8, wPack, b, outC, inC, applyRelu, outSpan, lenT, t);
                    }
                }

                // Scalar tail for lenT % 8 remaining timesteps
                for (; t < lenT; t++)
                {
                    for (int oT = 0; oT < outC; oT++)
                    {
                        float acc = b[oT];
                        int wB = oT * inC;
                        int iOff = t;
                        for (int i = 0; i < inC; i++)
                        {
                            acc += inSpan[iOff] * w[wB + i];
                            iOff += lenT;
                        }
                        outSpan[oT * lenT + t] = (applyRelu && acc < 0.0f) ? 0.0f : acc;
                    }
                }
                return;
            }

            int vecLen = Vector<float>.Count;
            Vector<float> zeroVec = Vector<float>.Zero;

            int o = 0;
            for (; o + 3 < outC; o += 4)
            {
                float b0 = b[o];
                float b1 = b[o + 1];
                float b2 = b[o + 2];
                float b3 = b[o + 3];
                Vector<float> vb0 = new Vector<float>(b0);
                Vector<float> vb1 = new Vector<float>(b1);
                Vector<float> vb2 = new Vector<float>(b2);
                Vector<float> vb3 = new Vector<float>(b3);
                int o0 = o * lenT;
                int o1 = o0 + lenT;
                int o2 = o1 + lenT;
                int o3 = o2 + lenT;
                int w0Base = o * inC;
                int w1Base = w0Base + inC;
                int w2Base = w1Base + inC;
                int w3Base = w2Base + inC;

                int t = 0;
                for (; t + vecLen <= lenT; t += vecLen)
                {
                    Vector<float> acc0 = vb0;
                    Vector<float> acc1 = vb1;
                    Vector<float> acc2 = vb2;
                    Vector<float> acc3 = vb3;
                    int iOff = t;
                    for (int i = 0; i < inC; i++)
                    {
                        Vector<float> xv = new Vector<float>(inSpan.Slice(iOff, vecLen));
                        acc0 += xv * w[w0Base + i];
                        acc1 += xv * w[w1Base + i];
                        acc2 += xv * w[w2Base + i];
                        acc3 += xv * w[w3Base + i];
                        iOff += lenT;
                    }
                    if (applyRelu)
                    {
                        acc0 = Vector.Max(acc0, zeroVec);
                        acc1 = Vector.Max(acc1, zeroVec);
                        acc2 = Vector.Max(acc2, zeroVec);
                        acc3 = Vector.Max(acc3, zeroVec);
                    }
                    acc0.CopyTo(outSpan.Slice(o0 + t, vecLen));
                    acc1.CopyTo(outSpan.Slice(o1 + t, vecLen));
                    acc2.CopyTo(outSpan.Slice(o2 + t, vecLen));
                    acc3.CopyTo(outSpan.Slice(o3 + t, vecLen));
                }

                for (; t < lenT; t++)
                {
                    float a0 = b0;
                    float a1 = b1;
                    float a2 = b2;
                    float a3 = b3;
                    int iOff = t;
                    for (int i = 0; i < inC; i++)
                    {
                        float xv = inSpan[iOff];
                        a0 += xv * w[w0Base + i];
                        a1 += xv * w[w1Base + i];
                        a2 += xv * w[w2Base + i];
                        a3 += xv * w[w3Base + i];
                        iOff += lenT;
                    }
                    if (applyRelu)
                    {
                        if (a0 < 0.0f) a0 = 0.0f;
                        if (a1 < 0.0f) a1 = 0.0f;
                        if (a2 < 0.0f) a2 = 0.0f;
                        if (a3 < 0.0f) a3 = 0.0f;
                    }
                    outSpan[o0 + t] = a0;
                    outSpan[o1 + t] = a1;
                    outSpan[o2 + t] = a2;
                    outSpan[o3 + t] = a3;
                }
            }

            for (; o < outC; o++)
            {
                float bias = b[o];
                Vector<float> vb = new Vector<float>(bias);
                int oBase = o * lenT;
                int wBase = o * inC;

                int t = 0;
                for (; t + vecLen <= lenT; t += vecLen)
                {
                    Vector<float> acc = vb;
                    int iOff = t;
                    for (int i = 0; i < inC; i++)
                    {
                        acc += new Vector<float>(inSpan.Slice(iOff, vecLen)) * w[wBase + i];
                        iOff += lenT;
                    }
                    if (applyRelu)
                    {
                        acc = Vector.Max(acc, zeroVec);
                    }
                    acc.CopyTo(outSpan.Slice(oBase + t, vecLen));
                }

                for (; t < lenT; t++)
                {
                    float acc = bias;
                    int iOff = t;
                    for (int i = 0; i < inC; i++)
                    {
                        acc += inSpan[iOff] * w[wBase + i];
                        iOff += lenT;
                    }
                    outSpan[oBase + t] = (applyRelu && acc < 0.0f) ? 0.0f : acc;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void Dw1dRelu(
            float[] inp,
            int channels,
            int lenT,
            float[] w,
            float[] b,
            int pad,
            int dil,
            float[] outBuf)
        {
            int vecLen = Vector<float>.Count;
            Vector<float> zeroVec = Vector<float>.Zero;
            ReadOnlySpan<float> inSpan = inp.AsSpan();
            Span<float> outSpan = outBuf.AsSpan();
            int dil2 = 2 * dil;
            int interiorStart = pad < lenT ? pad : lenT;
            int interiorEnd = lenT - pad;
            if (interiorEnd < interiorStart) interiorEnd = interiorStart;

            for (int c = 0; c < channels; c++)
            {
                float bias = b[c];
                int cBase = c * lenT;
                int wBase = c * 5;
                float w0 = w[wBase];
                float w1 = w[wBase + 1];
                float w2 = w[wBase + 2];
                float w3 = w[wBase + 3];
                float w4 = w[wBase + 4];

                // Left boundary (scalar)
                for (int t = 0; t < interiorStart; t++)
                {
                    float acc = bias;
                    int i0 = t - dil2, i1 = t - dil, i3 = t + dil, i4 = t + dil2;
                    if (i0 >= 0 && i0 < lenT) acc += inSpan[cBase + i0] * w0;
                    if (i1 >= 0 && i1 < lenT) acc += inSpan[cBase + i1] * w1;
                    acc += inSpan[cBase + t] * w2;
                    if (i3 >= 0 && i3 < lenT) acc += inSpan[cBase + i3] * w3;
                    if (i4 >= 0 && i4 < lenT) acc += inSpan[cBase + i4] * w4;
                    outSpan[cBase + t] = acc > 0.0f ? acc : 0.0f;
                }

                // Interior (SIMD FMA Vector256 when supported, Vector<float> fallback)
                int tv = interiorStart;
                if (Fma.IsSupported && tv + 8 <= interiorEnd)
                {
                    Vector256<float> vb256 = Vector256.Create(bias);
                    Vector256<float> vw0_256 = Vector256.Create(w0);
                    Vector256<float> vw1_256 = Vector256.Create(w1);
                    Vector256<float> vw2_256 = Vector256.Create(w2);
                    Vector256<float> vw3_256 = Vector256.Create(w3);
                    Vector256<float> vw4_256 = Vector256.Create(w4);
                    Vector256<float> zero256 = Vector256<float>.Zero;
                    for (; tv + 8 <= interiorEnd; tv += 8)
                    {
                        int p = cBase + tv;
                        Vector256<float> acc = vb256;
                        acc = Fma.MultiplyAdd(Vector256.Create(inSpan.Slice(p - dil2, 8)), vw0_256, acc);
                        acc = Fma.MultiplyAdd(Vector256.Create(inSpan.Slice(p - dil, 8)), vw1_256, acc);
                        acc = Fma.MultiplyAdd(Vector256.Create(inSpan.Slice(p, 8)), vw2_256, acc);
                        acc = Fma.MultiplyAdd(Vector256.Create(inSpan.Slice(p + dil, 8)), vw3_256, acc);
                        acc = Fma.MultiplyAdd(Vector256.Create(inSpan.Slice(p + dil2, 8)), vw4_256, acc);
                        Vector256.Max(acc, zero256).CopyTo(outSpan.Slice(p, 8));
                    }
                }
                if (tv + vecLen <= interiorEnd)
                {
                    Vector<float> vb = new Vector<float>(bias);
                    Vector<float> vw0 = new Vector<float>(w0);
                    Vector<float> vw1 = new Vector<float>(w1);
                    Vector<float> vw2 = new Vector<float>(w2);
                    Vector<float> vw3 = new Vector<float>(w3);
                    Vector<float> vw4 = new Vector<float>(w4);
                    for (; tv + vecLen <= interiorEnd; tv += vecLen)
                    {
                        int p = cBase + tv;
                        Vector<float> acc = vb;
                        acc += new Vector<float>(inSpan.Slice(p - dil2, vecLen)) * vw0;
                        acc += new Vector<float>(inSpan.Slice(p - dil, vecLen)) * vw1;
                        acc += new Vector<float>(inSpan.Slice(p, vecLen)) * vw2;
                        acc += new Vector<float>(inSpan.Slice(p + dil, vecLen)) * vw3;
                        acc += new Vector<float>(inSpan.Slice(p + dil2, vecLen)) * vw4;
                        Vector.Max(acc, zeroVec).CopyTo(outSpan.Slice(p, vecLen));
                    }
                }
                for (; tv < interiorEnd; tv++)
                {
                    int p = cBase + tv;
                    float acc = bias +
                                inSpan[p - dil2] * w0 +
                                inSpan[p - dil] * w1 +
                                inSpan[p] * w2 +
                                inSpan[p + dil] * w3 +
                                inSpan[p + dil2] * w4;
                    outSpan[p] = acc > 0.0f ? acc : 0.0f;
                }

                // Right boundary (scalar)
                for (int t = interiorEnd; t < lenT; t++)
                {
                    float acc = bias;
                    int i0 = t - dil2, i1 = t - dil, i3 = t + dil, i4 = t + dil2;
                    if (i0 >= 0 && i0 < lenT) acc += inSpan[cBase + i0] * w0;
                    if (i1 >= 0 && i1 < lenT) acc += inSpan[cBase + i1] * w1;
                    acc += inSpan[cBase + t] * w2;
                    if (i3 >= 0 && i3 < lenT) acc += inSpan[cBase + i3] * w3;
                    if (i4 >= 0 && i4 < lenT) acc += inSpan[cBase + i4] * w4;
                    outSpan[cBase + t] = acc > 0.0f ? acc : 0.0f;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void AddReluInPlace(float[] dst, float[] residual, int len)
        {
            int vecLen = Vector<float>.Count;
            Vector<float> zeroVec = Vector<float>.Zero;
            Span<float> dstSpan = dst.AsSpan(0, len);
            ReadOnlySpan<float> resSpan = residual.AsSpan(0, len);
            int i = 0;
            for (; i + vecLen <= len; i += vecLen)
            {
                Vector<float> vd = new Vector<float>(dstSpan.Slice(i, vecLen));
                Vector<float> vr = new Vector<float>(resSpan.Slice(i, vecLen));
                Vector.Max(Vector.Add(vd, vr), zeroVec).CopyTo(dstSpan.Slice(i, vecLen));
            }
            for (; i < len; i++)
            {
                float v = dstSpan[i] + resSpan[i];
                dstSpan[i] = v > 0.0f ? v : 0.0f;
            }
        }
    }
}

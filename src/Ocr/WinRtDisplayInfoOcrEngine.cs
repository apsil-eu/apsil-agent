using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;

namespace Apsil.Agent.Ocr
{
    public interface IOcrEngine : IDisposable
    {
        IList<string> RecognizeLines(Bitmap regionBitmap);
        IOcrEngine CreateWorkerInstance();
    }

    public sealed class OcrWordRect
    {
        public string Text { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double CenterY { get; set; }
    }

    /// <summary>
    /// Windows.Media.Ocr engine with adaptive local contrast and reusable upscale/scratch buffers.
    /// THREADING CONSTRAINT: RunOcrAsyncSync blocks on WinRT IAsyncOperation via .AsTask().GetAwaiter().GetResult().
    /// NEVER call RecognizeLines / RecognizeWordsWithBounds from a WinForms UI (STA) thread with an active
    /// SynchronizationContext, or the call can deadlock. Always run on a background/MTA worker thread.
    /// Each instance owns non-shared scratch buffers; concurrent workers must call CreateWorkerInstance().
    /// </summary>
    public sealed class WinRtDisplayInfoOcrEngine : IOcrEngine
    {
        private readonly string _languageTag;
        private readonly bool _enableRowBandPacking;
        private readonly OcrEngine _engine;
        private readonly AdaptiveContrastBuffers _contrastBuffers = new AdaptiveContrastBuffers();
        private volatile bool _disposed;

        internal int UpscaleBufferAllocations { get { return _contrastBuffers.UpscaleAllocations; } }

        internal sealed class AdaptiveContrastBuffers
        {
            public byte[] SrcBgra;
            public byte[] GrayBgra;
            public byte[] PackedBgra;
            public byte[] Sig;
            public int[] Sum1;
            public long[] Sum2;
            public byte[] SigMin;
            public int[] Sum1Min;
            public long[] Sum2Min;
            public byte[] ContrastBgra;
            public byte[] UpscaledBgra;
            public Bitmap UpscaleSrcBmp;
            public Bitmap UpscaleDstBmp;
            public Graphics UpscaleGraphics;
            public int UpscaleSrcW;
            public int UpscaleSrcH;
            public int UpscaleDstW;
            public int UpscaleDstH;
            public int UpscaleAllocations;

            public byte[] EnsureExact(ref byte[] buf, int byteLen)
            {
                if (buf == null || buf.Length != byteLen)
                {
                    buf = new byte[byteLen];
                }
                return buf;
            }

            public byte[] EnsureContrastBgra(int pixelCount)
            {
                return EnsureExact(ref ContrastBgra, pixelCount * 4);
            }

            public byte[] EnsureUpscaleResources(int srcW, int srcH, int dstW, int dstH, out Bitmap srcBmp, out Bitmap dstBmp, out Graphics g)
            {
                bool allocated = false;
                if (UpscaleSrcBmp == null || UpscaleSrcW != srcW || UpscaleSrcH != srcH)
                {
                    if (UpscaleSrcBmp != null) { try { UpscaleSrcBmp.Dispose(); } catch { } }
                    UpscaleSrcBmp = new Bitmap(srcW, srcH, PixelFormat.Format32bppArgb);
                    UpscaleSrcW = srcW;
                    UpscaleSrcH = srcH;
                    allocated = true;
                }
                if (UpscaleDstBmp == null || UpscaleGraphics == null || UpscaleDstW != dstW || UpscaleDstH != dstH)
                {
                    if (UpscaleGraphics != null) { try { UpscaleGraphics.Dispose(); } catch { } UpscaleGraphics = null; }
                    if (UpscaleDstBmp != null) { try { UpscaleDstBmp.Dispose(); } catch { } }
                    UpscaleDstBmp = new Bitmap(dstW, dstH, PixelFormat.Format32bppArgb);
                    UpscaleGraphics = Graphics.FromImage(UpscaleDstBmp);
                    UpscaleGraphics.CompositingMode = CompositingMode.SourceCopy;
                    UpscaleGraphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    UpscaleGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    UpscaleGraphics.SmoothingMode = SmoothingMode.None;
                    UpscaleDstW = dstW;
                    UpscaleDstH = dstH;
                    allocated = true;
                }
                int neededBytes = dstW * dstH * 4;
                if (UpscaledBgra == null || UpscaledBgra.Length != neededBytes)
                {
                    UpscaledBgra = new byte[neededBytes];
                    allocated = true;
                }
                if (allocated) UpscaleAllocations++;
                srcBmp = UpscaleSrcBmp;
                dstBmp = UpscaleDstBmp;
                g = UpscaleGraphics;
                return UpscaledBgra;
            }

            public void DisposeGdiResources()
            {
                if (UpscaleGraphics != null) { try { UpscaleGraphics.Dispose(); } catch { } UpscaleGraphics = null; }
                if (UpscaleDstBmp != null) { try { UpscaleDstBmp.Dispose(); } catch { } UpscaleDstBmp = null; }
                if (UpscaleSrcBmp != null) { try { UpscaleSrcBmp.Dispose(); } catch { } UpscaleSrcBmp = null; }
                UpscaleSrcW = 0; UpscaleSrcH = 0; UpscaleDstW = 0; UpscaleDstH = 0;
            }

            public void EnsureIntegral(int pixelCount, int integralLen, bool useMinChannelBoost)
            {
                if (Sig == null || Sig.Length < pixelCount) Sig = new byte[pixelCount];
                if (Sum1 == null || Sum1.Length < integralLen) Sum1 = new int[integralLen];
                if (Sum2 == null || Sum2.Length < integralLen) Sum2 = new long[integralLen];
                if (useMinChannelBoost)
                {
                    if (SigMin == null || SigMin.Length < pixelCount) SigMin = new byte[pixelCount];
                    if (Sum1Min == null || Sum1Min.Length < integralLen) Sum1Min = new int[integralLen];
                    if (Sum2Min == null || Sum2Min.Length < integralLen) Sum2Min = new long[integralLen];
                }
            }
        }

        private struct RowBand
        {
            public int Top;
            public int Bottom;
        }

        private struct WordBox
        {
            public string Text;
            public double X;
            public double Y;
            public double Width;
            public double Height;
            public double CenterY;
        }

        public WinRtDisplayInfoOcrEngine()
            : this("en-US", true)
        {
        }

        public WinRtDisplayInfoOcrEngine(string languageTag, bool enableRowBandPacking = true)
        {
            _languageTag = string.IsNullOrWhiteSpace(languageTag) ? "en-US" : languageTag.Trim();
            _enableRowBandPacking = enableRowBandPacking;
            _engine = CreateWinRtOcrEngine(_languageTag);
        }

        public IOcrEngine CreateWorkerInstance()
        {
            if (_disposed) throw new ObjectDisposedException("WinRtDisplayInfoOcrEngine");
            return new WinRtDisplayInfoOcrEngine(_languageTag, _enableRowBandPacking);
        }

        public IList<OcrWordRect> RecognizeWordsWithBounds(Bitmap regionBitmap)
        {
            if (_disposed) throw new ObjectDisposedException("WinRtDisplayInfoOcrEngine");
            if (regionBitmap == null || regionBitmap.Width <= 0 || regionBitmap.Height <= 0)
            {
                return new List<OcrWordRect>(0);
            }

            int width = regionBitmap.Width;
            int height = regionBitmap.Height;
            byte[] srcBgra = ExtractBgraBytesInto(regionBitmap, width, height, ref _contrastBuffers.SrcBgra);

            bool darkBackground;
            bool useLocalContrastPrimary;
            ClassifyBackground(srcBgra, width, height, out darkBackground, out useLocalContrastPrimary);

            double scale = (height < 420) ? 1.5 : 1.0;

            byte[] pass1Bgra = _contrastBuffers.EnsureContrastBgra(width * height);
            if (useLocalContrastPrimary)
            {
                ApplyAdaptiveLocalContrastInvertCore(srcBgra, pass1Bgra, width, height, 11, false, 0.35, 2.20, false, _contrastBuffers);
            }
            else
            {
                ApplySoftGrayInvert(srcBgra, pass1Bgra, width * height, darkBackground);
            }

            IList<OcrWordRect> pass1Words = RecognizeWordsFromPreprocessed(pass1Bgra, width, height, scale);
            int pass1Anchors = CountDisplayInfoAnchorWords(pass1Words);
            if (pass1Words.Count >= 3 && pass1Anchors >= 2)
            {
                return pass1Words;
            }

            byte[] pass2Bgra = _contrastBuffers.EnsureContrastBgra(width * height);
            ApplyAdaptiveLocalContrastInvertCore(srcBgra, pass2Bgra, width, height, 7, false, 0.20, 1.45, true, _contrastBuffers);
            IList<OcrWordRect> pass2Words = RecognizeWordsFromPreprocessed(pass2Bgra, width, height, scale);
            int pass2Anchors = CountDisplayInfoAnchorWords(pass2Words);

            if (pass2Anchors > pass1Anchors) return pass2Words;
            if (pass1Anchors > pass2Anchors) return pass1Words;
            return (pass2Words.Count > pass1Words.Count) ? pass2Words : pass1Words;
        }

        private IList<OcrWordRect> RecognizeWordsFromPreprocessed(byte[] bgra, int width, int height, double scale)
        {
            byte[] workBgra = bgra;
            int workW = width;
            int workH = height;

            if (scale > 1.01)
            {
                workW = Math.Max(1, (int)(width * scale));
                workH = Math.Max(1, (int)(height * scale));
                workBgra = UpscaleBgraReusable(bgra, width, height, workW, workH, _contrastBuffers);
            }

            double invScale = (scale > 0.0) ? (1.0 / scale) : 1.0;
            IBuffer buffer = CryptographicBuffer.CreateFromByteArray(workBgra);
            using (SoftwareBitmap swBmp = SoftwareBitmap.CreateCopyFromBuffer(
                buffer,
                BitmapPixelFormat.Bgra8,
                workW,
                workH,
                BitmapAlphaMode.Ignore))
            {
                OcrResult result = RunOcrAsyncSync(swBmp);
                List<OcrWordRect> words = new List<OcrWordRect>(64);
                if (result == null || result.Lines == null) return words;

                IReadOnlyList<OcrLine> lines = result.Lines;
                for (int i = 0; i < lines.Count; i++)
                {
                    OcrLine line = lines[i];
                    if (line == null || line.Words == null) continue;
                    IReadOnlyList<OcrWord> lineWords = line.Words;
                    for (int j = 0; j < lineWords.Count; j++)
                    {
                        OcrWord w = lineWords[j];
                        if (w == null || string.IsNullOrWhiteSpace(w.Text)) continue;
                        Windows.Foundation.Rect r = w.BoundingRect;
                        OcrWordRect wr = new OcrWordRect();
                        wr.Text = w.Text.Trim();
                        wr.X = r.X * invScale;
                        wr.Y = r.Y * invScale;
                        wr.Width = r.Width * invScale;
                        wr.Height = r.Height * invScale;
                        wr.CenterY = wr.Y + wr.Height * 0.5;
                        words.Add(wr);
                    }
                }
                return words;
            }
        }

        private static int CountDisplayInfoAnchorWords(IList<OcrWordRect> words)
        {
            if (words == null || words.Count == 0) return 0;
            int hits = 0;
            for (int i = 0; i < words.Count; i++)
            {
                string t = words[i].Text;
                if (string.IsNullOrEmpty(t)) continue;
                if (t.IndexOf("Client", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("CamDir", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("FOV", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Zone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Pos", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("FPS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Planet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Radius", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Altitude", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("UniverseTime", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("VRAM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Entities", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("ShardId", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Session", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    hits++;
                }
            }
            return hits;
        }

        public IList<string> RecognizeLines(Bitmap regionBitmap)
        {
            if (_disposed) throw new ObjectDisposedException("WinRtDisplayInfoOcrEngine");
            if (regionBitmap == null || regionBitmap.Width <= 0 || regionBitmap.Height <= 0)
            {
                return new List<string>(0);
            }

            int width = regionBitmap.Width;
            int height = regionBitmap.Height;

            byte[] srcBgra = ExtractBgraBytesInto(regionBitmap, width, height, ref _contrastBuffers.SrcBgra);
            bool darkBackground;
            bool useLocalContrastPrimary;
            ClassifyBackground(srcBgra, width, height, out darkBackground, out useLocalContrastPrimary);

            if (useLocalContrastPrimary)
            {
                return RecognizeWithAdaptiveLocalContrast(srcBgra, width, height);
            }

            List<RowBand> bands = DetectTextRowBands(srcBgra, width, height, darkBackground);
            double medianBandHeight = ComputeMedianBandHeight(bands);
            bool shouldUpscale = (bands.Count == 0) ? (height < 420) : (medianBandHeight < 18.0);

            IList<string> primaryLines;
            if (_enableRowBandPacking && bands.Count > 16)
            {
                List<RowBand> packedBands = SelectTargetBands(bands);
                primaryLines = RunOcrOnBands(srcBgra, width, height, packedBands, darkBackground, shouldUpscale);
            }
            else
            {
                primaryLines = RunOcrFullCrop(srcBgra, width, height, darkBackground, shouldUpscale);
            }

            DisplayInfoSnapshot primarySnap = CouldHaveWorldPosition(primaryLines)
                ? DisplayInfoParser.ParseLines(primaryLines)
                : null;
            if (primarySnap != null && primarySnap.WorldPosM != null)
            {
                return primaryLines;
            }

            if (bands.Count == 0 && primaryLines.Count == 0)
            {
                return primaryLines;
            }

            if (primaryLines.Count > 0)
            {
                byte[] fallbackBgra = _contrastBuffers.EnsureContrastBgra(width * height);
                ApplyAdaptiveLocalContrastInvertCore(srcBgra, fallbackBgra, width, height, 11, false, 0.35, 2.20, false, _contrastBuffers);
                List<RowBand> fallbackBands = DetectTextRowBands(fallbackBgra, width, height, false);
                if (fallbackBands.Count == 0)
                {
                    return primaryLines;
                }
                double fallbackMedianHeight = ComputeMedianBandHeight(fallbackBands);
                bool fallbackUpscale = shouldUpscale || (height < 480) || (fallbackMedianHeight < 18.0);
                IList<string> fallbackLines = RecognizePreprocessedPacked(fallbackBgra, width, height, fallbackBands, fallbackUpscale);
                return PickBetterOcrResult(primaryLines, primarySnap, fallbackLines);
            }

            return primaryLines;
        }

        private IList<string> RecognizeWithAdaptiveLocalContrast(byte[] srcBgra, int width, int height)
        {
            byte[] contrastBgra = _contrastBuffers.EnsureContrastBgra(width * height);
            ApplyAdaptiveLocalContrastInvertCore(srcBgra, contrastBgra, width, height, 11, false, 0.35, 2.20, false, _contrastBuffers);

            List<RowBand> contrastBands = DetectTextRowBands(contrastBgra, width, height, false);
            if (contrastBands.Count == 0)
            {
                return new List<string>(0);
            }

            double medianBandHeight = ComputeMedianBandHeight(contrastBands);
            bool shouldUpscale = (height < 480) || (medianBandHeight < 18.0);

            IList<string> primaryLines = RecognizePreprocessedPacked(contrastBgra, width, height, contrastBands, shouldUpscale);

            DisplayInfoSnapshot primarySnap = CouldHaveWorldPosition(primaryLines)
                ? DisplayInfoParser.ParseLines(primaryLines)
                : null;
            if (primarySnap != null && primarySnap.WorldPosM != null)
            {
                return primaryLines;
            }

            byte[] sharpBgra = _contrastBuffers.EnsureContrastBgra(width * height);
            ApplyAdaptiveLocalContrastInvertCore(srcBgra, sharpBgra, width, height, 7, false, 0.20, 1.45, true, _contrastBuffers);
            List<RowBand> sharpBands = DetectTextRowBands(sharpBgra, width, height, false);
            if (sharpBands.Count == 0)
            {
                return primaryLines;
            }

            IList<string> retryLines = RecognizePreprocessedPacked(sharpBgra, width, height, sharpBands, shouldUpscale);
            return PickBetterOcrResult(primaryLines, primarySnap, retryLines);
        }

        private IList<string> RecognizePreprocessedPacked(
            byte[] preprocessedBgra,
            int width,
            int height,
            List<RowBand> bands,
            bool shouldUpscale)
        {
            if (_enableRowBandPacking && bands != null && bands.Count > 0)
            {
                List<RowBand> chosenBands = bands.Count > 16 ? SelectTargetBands(bands) : bands;
                int gap = 2;
                int packedHeight = ComputePackedHeight(chosenBands, gap);
                bool shouldPack = (bands.Count > 16) || (packedHeight > 0 && packedHeight * 5 <= height * 4);
                if (shouldPack && packedHeight > 0)
                {
                    byte[] packedBgra = PackBands(preprocessedBgra, width, chosenBands, gap, 255, packedHeight, ref _contrastBuffers.PackedBgra);
                    return RecognizePreprocessedBgra(packedBgra, width, packedHeight, shouldUpscale);
                }
            }

            return RecognizePreprocessedBgra(preprocessedBgra, width, height, shouldUpscale);
        }

        private static int ComputePackedHeight(List<RowBand> bands, int gap)
        {
            if (bands == null || bands.Count == 0) return 0;
            int packedHeight = 0;
            for (int i = 0; i < bands.Count; i++)
            {
                packedHeight += (bands[i].Bottom - bands[i].Top + 1);
                if (i + 1 < bands.Count)
                {
                    packedHeight += gap;
                }
            }
            return packedHeight;
        }

        private static byte[] PackBands(
            byte[] srcBgra,
            int srcWidth,
            List<RowBand> bands,
            int gap,
            byte fillGray,
            int packedHeight,
            ref byte[] scratchBuf)
        {
            int byteLen = srcWidth * packedHeight * 4;
            if (scratchBuf == null || scratchBuf.Length != byteLen) scratchBuf = new byte[byteLen];
            byte[] packedBgra = scratchBuf;
            if (fillGray == 255)
            {
                for (int i = 0; i < packedBgra.Length; i++) packedBgra[i] = 255;
            }
            else
            {
                for (int i = 0; i < packedBgra.Length; i += 4)
                {
                    packedBgra[i] = fillGray;
                    packedBgra[i + 1] = fillGray;
                    packedBgra[i + 2] = fillGray;
                    packedBgra[i + 3] = 255;
                }
            }

            int dstY = 0;
            int rowStride = srcWidth * 4;
            for (int i = 0; i < bands.Count; i++)
            {
                RowBand b = bands[i];
                int bandH = b.Bottom - b.Top + 1;
                System.Buffer.BlockCopy(srcBgra, b.Top * rowStride, packedBgra, dstY * rowStride, bandH * rowStride);
                dstY += bandH + gap;
            }

            return packedBgra;
        }

        private IList<string> RunOcrOnBands(
            byte[] srcBgra,
            int srcWidth,
            int srcHeight,
            List<RowBand> bands,
            bool darkBackground,
            bool upscale15x)
        {
            int gap = 2;
            int packedHeight = ComputePackedHeight(bands, gap);
            if (packedHeight <= 0)
            {
                return RunOcrFullCrop(srcBgra, srcWidth, srcHeight, darkBackground, upscale15x);
            }

            // Fill separators with dark background value when inverted so inversion yields clean white
            byte fillGray = darkBackground ? (byte)40 : (byte)255;
            byte[] packedBgra = PackBands(srcBgra, srcWidth, bands, gap, fillGray, packedHeight, ref _contrastBuffers.PackedBgra);
            return PreprocessAndRecognize(packedBgra, srcWidth, packedHeight, darkBackground, upscale15x);
        }

        private IList<string> RunOcrFullCrop(
            byte[] srcBgra,
            int width,
            int height,
            bool darkBackground,
            bool upscale15x)
        {
            return PreprocessAndRecognize(srcBgra, width, height, darkBackground, upscale15x);
        }

        private IList<string> PreprocessAndRecognize(
            byte[] srcBgra,
            int width,
            int height,
            bool darkBackground,
            bool upscale15x)
        {
            byte[] grayBgra = _contrastBuffers.EnsureExact(ref _contrastBuffers.GrayBgra, width * height * 4);
            ApplySoftGrayInvert(srcBgra, grayBgra, width * height, darkBackground);
            return RecognizePreprocessedBgra(grayBgra, width, height, upscale15x);
        }

        private IList<string> RecognizePreprocessedBgra(
            byte[] grayBgra,
            int width,
            int height,
            bool upscale15x)
        {
            if (!upscale15x)
            {
                return RecognizeRawBgra(grayBgra, width, height);
            }

            int scaledW = Math.Max(1, (int)(width * 1.5));
            int scaledH = Math.Max(1, (int)(height * 1.5));
            byte[] scaledBgra = UpscaleBgraReusable(grayBgra, width, height, scaledW, scaledH, _contrastBuffers);
            return RecognizeRawBgra(scaledBgra, scaledW, scaledH);
        }

        internal static byte[] UpscaleBgraReusable(
            byte[] srcBgra, int width, int height, int dstW, int dstH, AdaptiveContrastBuffers buffers)
        {
            Bitmap srcBmp;
            Bitmap dstBmp;
            Graphics g;
            byte[] dstBgra = buffers.EnsureUpscaleResources(width, height, dstW, dstH, out srcBmp, out dstBmp, out g);
            CopyBgraToBitmap(srcBgra, width, height, srcBmp);
            g.DrawImage(srcBmp, new Rectangle(0, 0, dstW, dstH), new Rectangle(0, 0, width, height), GraphicsUnit.Pixel);
            ExtractBgraBytesInto(dstBmp, dstW, dstH, ref buffers.UpscaledBgra);
            return buffers.UpscaledBgra;
        }

        private IList<string> RecognizeRawBgra(byte[] bgraBytes, int width, int height)
        {
            IBuffer buffer = CryptographicBuffer.CreateFromByteArray(bgraBytes);
            using (SoftwareBitmap swBmp = SoftwareBitmap.CreateCopyFromBuffer(
                buffer,
                BitmapPixelFormat.Bgra8,
                width,
                height,
                BitmapAlphaMode.Ignore))
            {
                OcrResult result = RunOcrAsyncSync(swBmp);
                return ReassembleLines(result);
            }
        }

        private OcrResult RunOcrAsyncSync(SoftwareBitmap swBmp)
        {
            return _engine.RecognizeAsync(swBmp).AsTask().GetAwaiter().GetResult();
        }

        private static IList<string> ReassembleLines(OcrResult result)
        {
            if (result == null || result.Lines == null || result.Lines.Count == 0)
            {
                return new List<string>(0);
            }

            List<WordBox> words = new List<WordBox>(64);
            IReadOnlyList<OcrLine> lines = result.Lines;
            for (int i = 0; i < lines.Count; i++)
            {
                OcrLine line = lines[i];
                if (line == null || line.Words == null) continue;
                IReadOnlyList<OcrWord> lineWords = line.Words;
                for (int j = 0; j < lineWords.Count; j++)
                {
                    OcrWord w = lineWords[j];
                    if (w == null || string.IsNullOrWhiteSpace(w.Text)) continue;
                    Windows.Foundation.Rect r = w.BoundingRect;
                    WordBox box;
                    box.Text = w.Text.Trim();
                    box.X = r.X;
                    box.Y = r.Y;
                    box.Width = r.Width;
                    box.Height = r.Height;
                    box.CenterY = r.Y + r.Height * 0.5;
                    words.Add(box);
                }
            }

            if (words.Count == 0)
            {
                return new List<string>(0);
            }

            double[] heights = new double[words.Count];
            for (int i = 0; i < words.Count; i++)
            {
                heights[i] = words[i].Height;
            }
            Array.Sort(heights);
            double medianH = heights[heights.Length / 2];
            if (medianH < 4.0) medianH = 12.0;
            double rowTol = Math.Max(4.0, medianH * 0.55);

            words.Sort(delegate(WordBox a, WordBox b)
            {
                int cmp = a.CenterY.CompareTo(b.CenterY);
                return cmp != 0 ? cmp : a.X.CompareTo(b.X);
            });

            List<string> assembled = new List<string>(24);
            List<WordBox> currentRow = new List<WordBox>(16);
            double clusterMeanY = words[0].CenterY;
            currentRow.Add(words[0]);

            for (int i = 1; i < words.Count; i++)
            {
                WordBox wb = words[i];
                if (Math.Abs(wb.CenterY - clusterMeanY) <= rowTol)
                {
                    int n = currentRow.Count;
                    clusterMeanY = (clusterMeanY * n + wb.CenterY) / (n + 1);
                    currentRow.Add(wb);
                }
                else
                {
                    assembled.Add(JoinRowSortedByX(currentRow));
                    currentRow.Clear();
                    currentRow.Add(wb);
                    clusterMeanY = wb.CenterY;
                }
            }

            if (currentRow.Count > 0)
            {
                assembled.Add(JoinRowSortedByX(currentRow));
            }

            return assembled;
        }

        private static string JoinRowSortedByX(List<WordBox> row)
        {
            row.Sort(delegate(WordBox a, WordBox b)
            {
                return a.X.CompareTo(b.X);
            });

            if (row.Count == 1) return row[0].Text;
            string[] parts = new string[row.Count];
            for (int i = 0; i < row.Count; i++)
            {
                parts[i] = row[i].Text;
            }
            return string.Join(" ", parts);
        }

        private static bool CouldHaveWorldPosition(IList<string> lines)
        {
            if (lines == null || lines.Count == 0) return false;
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line)) continue;
                if (line.IndexOf("Pos", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("P0s", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool HasWorldPositionAnchor(IList<string> lines)
        {
            if (!CouldHaveWorldPosition(lines)) return false;
            DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines);
            return snap.WorldPosM != null;
        }

        private static IList<string> PickBetterOcrResult(IList<string> primary, DisplayInfoSnapshot preParsedPrimary, IList<string> retry)
        {
            if (retry == null || retry.Count == 0) return primary ?? new List<string>(0);
            if (primary == null || primary.Count == 0) return retry;

            DisplayInfoSnapshot pSnap = preParsedPrimary ?? DisplayInfoParser.ParseLines(primary);
            DisplayInfoSnapshot rSnap = DisplayInfoParser.ParseLines(retry);

            if (rSnap.WorldPosM != null && pSnap.WorldPosM == null) return retry;
            if (pSnap.WorldPosM != null && rSnap.WorldPosM == null) return primary;

            if (rSnap.Confidence > pSnap.Confidence + 0.01) return retry;
            if (pSnap.Confidence > rSnap.Confidence + 0.01) return primary;

            int pScore = (pSnap.ShipLocalPosM != null ? 2 : 0) + (pSnap.CamDir != null ? 2 : 0) + pSnap.RawLines.Count;
            int rScore = (rSnap.ShipLocalPosM != null ? 2 : 0) + (rSnap.CamDir != null ? 2 : 0) + rSnap.RawLines.Count;
            return (rScore > pScore) ? retry : primary;
        }

        private static List<RowBand> SelectTargetBands(List<RowBand> allBands)
        {
            List<RowBand> selected = new List<RowBand>(18);
            int topCount = Math.Min(7, allBands.Count);
            for (int i = 0; i < topCount; i++)
            {
                selected.Add(allBands[i]);
            }

            int bottomStart = Math.Max(topCount, allBands.Count - 11);
            for (int i = bottomStart; i < allBands.Count; i++)
            {
                selected.Add(allBands[i]);
            }

            return selected;
        }

        private static List<RowBand> DetectTextRowBands(byte[] bgra, int width, int height, bool darkBackground)
        {
            bool[] activeRows = new bool[height];
            int stride = width * 4;
            int minActivePixels = Math.Max(6, width / 100);

            for (int y = 0; y < height; y++)
            {
                int rowOff = y * stride;
                int hits = 0;
                for (int x = 0; x < width; x++)
                {
                    int p = rowOff + x * 4;
                    int b = bgra[p];
                    int g = bgra[p + 1];
                    int r = bgra[p + 2];
                    int lum = (77 * r + 150 * g + 29 * b) >> 8;

                    if (darkBackground ? (lum >= 145) : (lum <= 145))
                    {
                        hits++;
                        if (hits >= minActivePixels)
                        {
                            activeRows[y] = true;
                            break;
                        }
                    }
                }
            }

            List<RowBand> rawBands = new List<RowBand>(28);
            int yIdx = 0;
            while (yIdx < height)
            {
                if (!activeRows[yIdx])
                {
                    yIdx++;
                    continue;
                }
                int start = yIdx;
                int lastActive = yIdx;
                yIdx++;
                while (yIdx < height)
                {
                    if (activeRows[yIdx])
                    {
                        lastActive = yIdx;
                        yIdx++;
                    }
                    else if (yIdx + 1 < height && activeRows[yIdx + 1])
                    {
                        yIdx++;
                    }
                    else
                    {
                        break;
                    }
                }

                if (lastActive - start >= 3)
                {
                    RowBand rb;
                    rb.Top = Math.Max(0, start - 1);
                    rb.Bottom = Math.Min(height - 1, lastActive + 1);
                    rawBands.Add(rb);
                }
            }

            if (rawBands.Count <= 1) return rawBands;

            List<RowBand> merged = new List<RowBand>(rawBands.Count);
            RowBand cur = rawBands[0];
            for (int i = 1; i < rawBands.Count; i++)
            {
                RowBand next = rawBands[i];
                if (next.Top <= cur.Bottom)
                {
                    if (next.Bottom > cur.Bottom) cur.Bottom = next.Bottom;
                }
                else
                {
                    merged.Add(cur);
                    cur = next;
                }
            }
            merged.Add(cur);
            return merged;
        }

        private static double ComputeMedianBandHeight(List<RowBand> bands)
        {
            if (bands == null || bands.Count == 0) return 0.0;
            int[] heights = new int[bands.Count];
            for (int i = 0; i < bands.Count; i++)
            {
                heights[i] = bands[i].Bottom - bands[i].Top + 1;
            }
            Array.Sort(heights);
            return heights[heights.Length / 2];
        }

        internal static void ClassifyBackground(
            byte[] bgra,
            int width,
            int height,
            out bool darkBackground,
            out bool useLocalContrastPrimary)
        {
            int pixelCount = width * height;
            if (pixelCount <= 0 || width <= 0 || height <= 0 || bgra == null || bgra.Length < pixelCount * 4)
            {
                darkBackground = true;
                useLocalContrastPrimary = false;
                return;
            }

            int step = Math.Max(1, pixelCount / 4096);
            int samples = 0;
            int bright135 = 0;
            int bright145 = 0;

            int[] bandSamples = new int[8];
            int[] bandBright135 = new int[8];

            for (int i = 0; i < pixelCount; i += step)
            {
                int p = i * 4;
                int lum = (77 * bgra[p + 2] + 150 * bgra[p + 1] + 29 * bgra[p]) >> 8;
                int y = i / width;
                int band = (int)(((long)y * 8) / height);
                if (band < 0) band = 0;
                else if (band > 7) band = 7;

                bandSamples[band]++;
                if (lum >= 135)
                {
                    bright135++;
                    bandBright135[band]++;
                }
                if (lum >= 145)
                {
                    bright145++;
                }
                samples++;
            }

            darkBackground = (samples == 0) || (bright145 * 2 <= samples);
            bool anyBandBright = false;
            for (int b = 0; b < 8; b++)
            {
                if (bandSamples[b] > 0 && (bandBright135[b] * 4 >= bandSamples[b]))
                {
                    anyBandBright = true;
                    break;
                }
            }

            useLocalContrastPrimary = (samples > 0 && (bright135 * 100 >= samples * 18)) || anyBandBright;
        }

        internal static void ApplyAdaptiveLocalContrastInvert(
            byte[] srcBgra,
            byte[] dstBgra,
            int width,
            int height,
            int radius,
            bool usePeakOnly,
            double zLow,
            double zHigh,
            bool useMinChannelBoost = false)
        {
            ApplyAdaptiveLocalContrastInvertCore(srcBgra, dstBgra, width, height, radius, usePeakOnly, zLow, zHigh, useMinChannelBoost, null);
        }

        internal static void ApplyAdaptiveLocalContrastInvertCore(
            byte[] srcBgra,
            byte[] dstBgra,
            int width,
            int height,
            int radius,
            bool usePeakOnly,
            double zLow,
            double zHigh,
            bool useMinChannelBoost,
            AdaptiveContrastBuffers scratch)
        {
            if (srcBgra == null || dstBgra == null || width <= 0 || height <= 0)
            {
                return;
            }

            int pixelCount = width * height;
            if (srcBgra.Length < pixelCount * 4 || dstBgra.Length < pixelCount * 4)
            {
                return;
            }

            if (radius < 1) radius = 1;
            int iw = width + 1;
            int ih = height + 1;
            int integralLen = iw * ih;

            byte[] sig;
            int[] sum1;
            long[] sum2;
            byte[] sigMin;
            int[] sum1Min;
            long[] sum2Min;
            if (scratch != null)
            {
                scratch.EnsureIntegral(pixelCount, integralLen, useMinChannelBoost);
                sig = scratch.Sig;
                sum1 = scratch.Sum1;
                sum2 = scratch.Sum2;
                sigMin = useMinChannelBoost ? scratch.SigMin : null;
                sum1Min = useMinChannelBoost ? scratch.Sum1Min : null;
                sum2Min = useMinChannelBoost ? scratch.Sum2Min : null;
                // Row 0 and column 0 must be zero when reusing integral image buffers
                Array.Clear(sum1, 0, iw);
                Array.Clear(sum2, 0, iw);
                if (useMinChannelBoost)
                {
                    Array.Clear(sum1Min, 0, iw);
                    Array.Clear(sum2Min, 0, iw);
                }
            }
            else
            {
                sig = new byte[pixelCount];
                sum1 = new int[integralLen];
                sum2 = new long[integralLen];
                sigMin = useMinChannelBoost ? new byte[pixelCount] : null;
                sum1Min = useMinChannelBoost ? new int[integralLen] : null;
                sum2Min = useMinChannelBoost ? new long[integralLen] : null;
            }

            for (int y = 0; y < height; y++)
            {
                int rowSum1 = 0;
                long rowSum2 = 0;
                int rowSum1Min = 0;
                long rowSum2Min = 0;
                int srcRow = y * width;
                int prevRow = y * iw;
                int curRow = (y + 1) * iw;
                sum1[curRow] = 0;
                sum2[curRow] = 0;
                if (useMinChannelBoost)
                {
                    sum1Min[curRow] = 0;
                    sum2Min[curRow] = 0;
                }

                for (int x = 0; x < width; x++)
                {
                    int idx = srcRow + x;
                    int p = idx * 4;
                    int b = srcBgra[p];
                    int g = srcBgra[p + 1];
                    int r = srcBgra[p + 2];

                    int lum = (77 * r + 150 * g + 29 * b) >> 8;
                    int peak = r >= g ? (r >= b ? r : b) : (g >= b ? g : b);
                    int s = usePeakOnly ? peak : ((lum + peak) >> 1);
                    if (s > 255) s = 255;

                    sig[idx] = (byte)s;
                    rowSum1 += s;
                    rowSum2 += (long)(s * s);

                    int col = x + 1;
                    sum1[curRow + col] = sum1[prevRow + col] + rowSum1;
                    sum2[curRow + col] = sum2[prevRow + col] + rowSum2;

                    if (useMinChannelBoost)
                    {
                        int minCh = r <= g ? (r <= b ? r : b) : (g <= b ? g : b);
                        sigMin[idx] = (byte)minCh;
                        rowSum1Min += minCh;
                        rowSum2Min += (long)(minCh * minCh);
                        sum1Min[curRow + col] = sum1Min[prevRow + col] + rowSum1Min;
                        sum2Min[curRow + col] = sum2Min[prevRow + col] + rowSum2Min;
                    }
                }
            }

            double invZRange = (zHigh > zLow) ? (255.0 / (zHigh - zLow)) : 255.0;
            double denomFloor = useMinChannelBoost ? 4.5 : 10.0;

            for (int y = 0; y < height; y++)
            {
                int y0 = y - radius;
                if (y0 < 0) y0 = 0;
                int y1 = y + radius;
                if (y1 >= height) y1 = height - 1;

                int r0 = y0 * iw;
                int r1 = (y1 + 1) * iw;
                int boxH = y1 - y0 + 1;
                int rowBase = y * width;

                for (int x = 0; x < width; x++)
                {
                    int x0 = x - radius;
                    if (x0 < 0) x0 = 0;
                    int x1 = x + radius;
                    if (x1 >= width) x1 = width - 1;

                    int cx1 = x1 + 1;
                    int sum1Box = sum1[r1 + cx1] - sum1[r0 + cx1] - sum1[r1 + x0] + sum1[r0 + x0];
                    long sum2Box = sum2[r1 + cx1] - sum2[r0 + cx1] - sum2[r1 + x0] + sum2[r0 + x0];

                    int cnt = (x1 - x0 + 1) * boxH;
                    double invCnt = 1.0 / cnt;
                    double mean = sum1Box * invCnt;

                    // Hybrid per-pixel blend: crisp soft-dark inversion on dark backgrounds (preserves 8/9/a),
                    // full adaptive local contrast only on bright/reflective local regions (moons, clouds, cockpit)
                    int idx = rowBase + x;
                    int sPx = sig[idx];
                    int stretched = (sPx <= 75) ? 0 : (sPx >= 225 ? 255 : ((sPx - 75) * 255) / 150);
                    byte softDarkVal = (byte)(255 - stretched);

                    byte val;
                    if (mean <= 55.0)
                    {
                        val = softDarkVal;
                    }
                    else
                    {
                        double var = (sum2Box * invCnt) - (mean * mean);
                        double std = Math.Sqrt(var > 0.0 ? var : 0.0);
                        double denom = std > denomFloor ? std : denomFloor;

                        double z = (sPx - mean) / denom;

                        if (useMinChannelBoost)
                        {
                            int sum1MinBox = sum1Min[r1 + cx1] - sum1Min[r0 + cx1] - sum1Min[r1 + x0] + sum1Min[r0 + x0];
                            long sum2MinBox = sum2Min[r1 + cx1] - sum2Min[r0 + cx1] - sum2Min[r1 + x0] + sum2Min[r0 + x0];
                            double meanMin = sum1MinBox * invCnt;
                            double varMin = (sum2MinBox * invCnt) - (meanMin * meanMin);
                            double stdMin = Math.Sqrt(varMin > 0.0 ? varMin : 0.0);
                            double denomMin = stdMin > denomFloor ? stdMin : denomFloor;
                            double zMin = (sigMin[idx] - meanMin) / denomMin;
                            if (zMin > z) z = zMin;
                        }

                        byte adaptiveVal;
                        if (z <= zLow)
                        {
                            adaptiveVal = 255;
                        }
                        else if (z >= zHigh)
                        {
                            adaptiveVal = 0;
                        }
                        else
                        {
                            int mapped = (int)(255.0 - (z - zLow) * invZRange + 0.5);
                            if (mapped < 0) mapped = 0;
                            else if (mapped > 255) mapped = 255;
                            adaptiveVal = (byte)mapped;
                        }

                        if (mean >= 95.0)
                        {
                            val = adaptiveVal;
                        }
                        else
                        {
                            double blend = (mean - 55.0) / 40.0;
                            int blended = (int)(softDarkVal * (1.0 - blend) + adaptiveVal * blend + 0.5);
                            if (blended < 0) blended = 0;
                            else if (blended > 255) blended = 255;
                            val = (byte)blended;
                        }
                    }

                    int p = idx * 4;
                    dstBgra[p] = val;
                    dstBgra[p + 1] = val;
                    dstBgra[p + 2] = val;
                    dstBgra[p + 3] = 255;
                }
            }
        }

        private static void ApplySoftGrayInvert(byte[] srcBgra, byte[] dstBgra, int pixelCount, bool darkBackground)
        {
            for (int i = 0; i < pixelCount; i++)
            {
                int p = i * 4;
                int b = srcBgra[p];
                int g = srcBgra[p + 1];
                int r = srcBgra[p + 2];
                int lum = (77 * r + 150 * g + 29 * b) >> 8;
                int peak = r >= g ? (r >= b ? r : b) : (g >= b ? g : b);
                int signal = (lum + peak) >> 1;

                byte val;
                if (darkBackground)
                {
                    // Suppress noisy dark/mid-dark 3D background and stretch bright HUD glyphs while preserving anti-aliasing
                    int stretched = (signal <= 75) ? 0 : (signal >= 225 ? 255 : ((signal - 75) * 255) / 150);
                    val = (byte)(255 - stretched);
                }
                else
                {
                    val = (byte)lum;
                }

                dstBgra[p] = val;
                dstBgra[p + 1] = val;
                dstBgra[p + 2] = val;
                dstBgra[p + 3] = 255;
            }
        }

        private static byte[] ExtractBgraBytesInto(Bitmap bitmap, int width, int height, ref byte[] dstBuffer)
        {
            Bitmap source = bitmap;
            Bitmap converted = null;

            try
            {
                if (bitmap.PixelFormat != PixelFormat.Format32bppArgb &&
                    bitmap.PixelFormat != PixelFormat.Format32bppRgb)
                {
                    converted = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(converted))
                    {
                        g.DrawImageUnscaled(bitmap, 0, 0);
                    }
                    source = converted;
                }

                int totalBytes = width * height * 4;
                if (dstBuffer == null || dstBuffer.Length != totalBytes) dstBuffer = new byte[totalBytes];
                byte[] result = dstBuffer;
                BitmapData bd = source.LockBits(
                    new Rectangle(0, 0, width, height),
                    ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppArgb);
                try
                {
                    int rowBytes = width * 4;
                    if (bd.Stride == rowBytes)
                    {
                        Marshal.Copy(bd.Scan0, result, 0, result.Length);
                    }
                    else
                    {
                        for (int y = 0; y < height; y++)
                        {
                            IntPtr rowPtr = new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride);
                            Marshal.Copy(rowPtr, result, y * rowBytes, rowBytes);
                        }
                    }
                }
                finally
                {
                    source.UnlockBits(bd);
                }
                return result;
            }
            finally
            {
                if (converted != null)
                {
                    converted.Dispose();
                }
            }
        }

        private static void CopyBgraToBitmap(byte[] bgra, int width, int height, Bitmap bmp)
        {
            BitmapData bd = bmp.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                int rowBytes = width * 4;
                if (bd.Stride == rowBytes)
                {
                    Marshal.Copy(bgra, 0, bd.Scan0, rowBytes * height);
                }
                else
                {
                    for (int y = 0; y < height; y++)
                    {
                        IntPtr rowPtr = new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride);
                        Marshal.Copy(bgra, y * rowBytes, rowPtr, rowBytes);
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }
        }

        private static OcrEngine CreateWinRtOcrEngine(string languageTag)
        {
            try
            {
                Language lang = new Language(languageTag);
                OcrEngine eng = OcrEngine.TryCreateFromLanguage(lang);
                if (eng != null) return eng;
            }
            catch
            {
            }

            OcrEngine fallback = OcrEngine.TryCreateFromUserProfileLanguages();
            if (fallback != null) return fallback;

            throw new InvalidOperationException("Unable to initialize Windows.Media.Ocr.OcrEngine.");
        }

        public void Dispose()
        {
            _disposed = true;
            _contrastBuffers.DisposeGdiResources();
        }
    }
}

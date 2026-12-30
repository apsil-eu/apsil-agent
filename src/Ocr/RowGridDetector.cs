using System;

namespace Apsil.Agent.Ocr
{
    public sealed class RowGridResult
    {
        public double Pitch;
        public double[] Centers;
        public int StripHeight;
    }

    public sealed class RowGridBuffers
    {
        public int[] Lum;
        public float[] RowEnergy;
        public float[] Smoothed;
        public float[] AcSrc;
        public float[] AcVals;
        public double[] CentersBuf;
        public double[] SampleE;
        public double[] Peaks;
        public bool[] HasMid;
        public double[] Mids;
        public double[] Residuals;
        public double[] MedianScratch;
        public double[] CachedCenters;
        public RowGridResult CachedResult = new RowGridResult();

        public void Ensure(int scanWidth, int height)
        {
            int lumLen = ((scanWidth + 1) >> 1) * height;
            if (Lum == null || Lum.Length < lumLen)
            {
                Lum = new int[lumLen];
            }
            if (RowEnergy == null || RowEnergy.Length < height)
            {
                RowEnergy = new float[height];
            }
            if (Smoothed == null || Smoothed.Length < height)
            {
                Smoothed = new float[height];
            }
            if (AcSrc == null || AcSrc.Length < height)
            {
                AcSrc = new float[height];
            }
            int acLen = Math.Min(34, Math.Max(12, height / 4)) + 2;
            if (AcVals == null || AcVals.Length < acLen)
            {
                AcVals = new float[acLen];
            }
            int maxRows = Math.Max(64, (height / 8) + 8);
            EnsureRowArrays(maxRows);
        }

        public void EnsureRowArrays(int capacity)
        {
            if (CentersBuf == null || CentersBuf.Length < capacity)
            {
                int cap = Math.Max(64, capacity);
                CentersBuf = new double[cap];
                SampleE = new double[cap];
                Peaks = new double[cap];
                HasMid = new bool[cap];
                Mids = new double[cap];
                Residuals = new double[cap];
                MedianScratch = new double[cap];
            }
        }
    }

    /// <summary>
    /// Fundamental-pitch autocorrelation + periodic-comb + local glyph-span centering
    /// row detector matching the offline OCR training pipeline.
    /// Uses pure integer BT.601 luminance ((77*R + 150*G + 29*B) &gt;&gt; 8) with horizontal
    /// step=2 subsampling and pre-allocated buffers for zero per-frame steady-state allocations.
    /// </summary>
    public static class RowGridDetector
    {
        public static RowGridResult Detect(byte[] bgra, int width, int height, RowGridBuffers buf)
        {
            return Detect(bgra, width, height, buf, 0.0);
        }

        public static RowGridResult Detect(byte[] bgra, int width, int height, RowGridBuffers buf, double hintPitch)
        {
            if (buf == null)
            {
                buf = new RowGridBuffers();
            }

            if (bgra == null || width < 32 || height < 24)
            {
                return SetEmpty(buf);
            }

            bool hasHint = (hintPitch >= 9.5 && hintPitch <= 35.0);
            int primaryD = (hasHint ? (hintPitch >= 22.0) : (height >= 760)) ? 2 : 1;
            RowGridResult res = DetectWithShadowOffset(bgra, width, height, buf, hintPitch, hasHint, primaryD);
            if (res.Centers.Length < 2)
            {
                int altD = (primaryD == 1) ? 2 : 1;
                RowGridResult altRes = DetectWithShadowOffset(bgra, width, height, buf, hintPitch, hasHint, altD);
                if (altRes.Centers.Length >= 2)
                {
                    return altRes;
                }
            }
            return res;
        }

        private static RowGridResult DetectWithShadowOffset(
            byte[] bgra,
            int width,
            int height,
            RowGridBuffers buf,
            double hintPitch,
            bool hasHint,
            int shadowD)
        {
            int xStart = (int)(width * 0.45);
            int scanW = width - xStart;
            int validW = scanW - shadowD;
            if (validW <= 4 || height <= shadowD + 8)
            {
                return SetEmpty(buf);
            }

            buf.Ensure(scanW, height);
            float[] rowE = buf.RowEnergy;
            float[] smoothed = buf.Smoothed;
            float[] acSrc = buf.AcSrc;

            // 1. Fused integer luminance ((77*R + 150*G + 29*B) >> 8) + dual-regime shadow-pair energy
            //    over the right 55% band with horizontal subsampling step=2.
            //    Standard branch (sv <= 145, diff >= 35) matches exact v0.7.0b vertical centering on dark/solar
            //    scenes; bright/HDR neutral-white branch recovers washed shadows on snow/clouds (sv in 146..228).
            int sampleCount = (validW + 1) >> 1;
            float normFactor = 1.0f / (255.0f * (float)sampleCount);
            int srcStride = width * 4;
            int xStartBytes = xStart * 4;
            int shadowXBytes = shadowD * 4;
            int shadowRowDelta = shadowD * srcStride;
            int yLimit = height - shadowD;

            for (int y = 0; y < yLimit; y++)
            {
                int srcRow = y * srcStride + xStartBytes;
                int shRow = srcRow + shadowRowDelta + shadowXBytes;
                int accStd = 0;
                int accBright = 0;
                for (int sx = 0; sx < validW; sx += 2)
                {
                    int off = sx << 2;
                    int p = srcRow + off;
                    int pb = bgra[p];
                    int pg = bgra[p + 1];
                    int pr = bgra[p + 2];
                    int pv = (77 * pr + 150 * pg + 29 * pb) >> 8;
                    if (pv >= 120)
                    {
                        int ps = shRow + off;
                        int sv = (77 * bgra[ps + 2] + 150 * bgra[ps + 1] + 29 * bgra[ps]) >> 8;
                        int diff = pv - sv;
                        if (sv <= 145 && diff >= 35)
                        {
                            accStd += diff;
                        }
                        else if (pv >= 185 && sv > 145 && sv <= 228 && diff >= 22)
                        {
                            int maxC = pr >= pg ? (pr >= pb ? pr : pb) : (pg >= pb ? pg : pb);
                            int minC = pr <= pg ? (pr <= pb ? pr : pb) : (pg <= pb ? pg : pb);
                            if ((maxC - minC) <= 48) accBright += diff;
                        }
                    }
                }
                rowE[y] = accStd * normFactor;
                acSrc[y] = accBright * normFactor;
            }
            for (int y = yLimit; y < height; y++)
            {
                rowE[y] = 0.0f;
                acSrc[y] = 0.0f;
            }

            // Only engage bright/HDR washed-shadow energy on rows where neither y nor y+/-1 has standard signal,
            // preventing snow above a dark shadow edge from broadening row peaks upward by 1-2 px.
            for (int y = 0; y < yLimit; y++)
            {
                float localStd = rowE[y];
                if (y > 0 && rowE[y - 1] > localStd) localStd = rowE[y - 1];
                if (y + 1 < yLimit && rowE[y + 1] > localStd) localStd = rowE[y + 1];
                if (localStd < 0.004f && acSrc[y] > 0.0f)
                {
                    rowE[y] += 0.75f * acSrc[y];
                }
            }

            // 2. 3-tap vertical smoothing [0.25, 0.5, 0.25]
            smoothed[0] = rowE[0];
            smoothed[height - 1] = rowE[height - 1];
            for (int y = 1; y < height - 1; y++)
            {
                smoothed[y] = 0.25f * rowE[y - 1] + 0.5f * rowE[y] + 0.25f * rowE[y + 1];
            }

            double pLo;
            double pHi;
            double bestPitch;
            if (hasHint)
            {
                // Skip autocorrelation when steady-state pitch is known; still run tight comb + phase + centering.
                pLo = Math.Max(9.5, hintPitch - 0.15);
                pHi = Math.Min(35.0, hintPitch + 0.15);
                bestPitch = hintPitch;
            }
            else
            {
                float sumE = 0.0f;
                for (int y = 0; y < height; y++)
                {
                    sumE += smoothed[y];
                }

                float meanE = sumE / (float)height;
                float denom = 1e-8f;
                for (int y = 0; y < height; y++)
                {
                    float d = smoothed[y] - meanE;
                    acSrc[y] = d;
                    denom += d * d;
                }

                // 3. Fundamental pitch via autocorrelation
                int maxLag = Math.Min(34, height / 4);
                if (maxLag < 10)
                {
                    return SetEmpty(buf);
                }

                float[] acVals = buf.AcVals;
                int acLen = maxLag + 2;
                for (int i = 0; i < acLen; i++) acVals[i] = -1.0f;

                int bestLag = 13;
                float bestAc = -1.0f;
                for (int lag = 10; lag <= maxLag; lag++)
                {
                    float dot = 0.0f;
                    int limit = height - lag;
                    for (int y = 0; y < limit; y++)
                    {
                        dot += acSrc[y] * acSrc[y + lag];
                    }
                    float val = dot / denom;
                    acVals[lag] = val;
                    if (val > bestAc)
                    {
                        bestAc = val;
                        bestLag = lag;
                    }
                }

                // Prefer fundamental period over 2x harmonic
                int candLag = bestLag;
                while (candLag / 2 >= 10)
                {
                    int half = candLag / 2;
                    int bestHalfLag = half;
                    float bestHalf = -1.0f;
                    for (int k = half - 1; k <= half + 1; k++)
                    {
                        if (k >= 0 && k < acLen && acVals[k] > bestHalf)
                        {
                            bestHalf = acVals[k];
                            bestHalfLag = k;
                        }
                    }
                    if (bestHalf >= bestAc * 0.65f)
                    {
                        candLag = bestHalfLag;
                    }
                    else
                    {
                        break;
                    }
                }

                // 4. Fine pitch + phase comb search (+/- 1.5 px around fundamental lag)
                pLo = Math.Max(9.5, candLag - 1.5);
                pHi = Math.Min(35.0, candLag + 1.5);
                bestPitch = (double)candLag;
            }

            double bestScore = -1.0;
            double bestY0 = 10.0;

            for (double pitch = pLo; pitch <= pHi + 0.01; pitch += 0.05)
            {
                int nSteps = Math.Max(2, (int)((height - 2) / pitch));
                for (double y0 = 0.0; y0 < pitch; y0 += 0.25)
                {
                    double sc = 0.0;
                    int validCount = 0;
                    for (int s = 0; s < nSteps; s++)
                    {
                        int iy = (int)Math.Round(y0 + s * pitch, MidpointRounding.ToEven);
                        if (iy >= 0 && iy < height)
                        {
                            sc += smoothed[iy];
                            validCount++;
                        }
                    }
                    if (validCount >= 3 && sc > bestScore)
                    {
                        bestScore = sc;
                        bestPitch = pitch;
                        bestY0 = y0;
                    }
                }
            }

            // Shift y0 back to earliest valid row inside [0, height)
            double startY = bestY0;
            while (startY - bestPitch >= 3.0)
            {
                startY -= bestPitch;
            }

            int estimatedRows = (int)((height - startY) / bestPitch) + 4;
            if (estimatedRows > buf.CentersBuf.Length)
            {
                buf.EnsureRowArrays(estimatedRows);
            }
            double[] centersBuf = buf.CentersBuf;
            int cCount = 0;
            double cy = startY;
            while (cy <= height - 3.0)
            {
                if (cCount >= centersBuf.Length)
                {
                    buf.EnsureRowArrays(cCount * 2);
                    centersBuf = buf.CentersBuf;
                }
                centersBuf[cCount++] = cy;
                cy += bestPitch;
            }

            // Drop empty leading slot in top margin
            int cStart = 0;
            if (cCount >= 4)
            {
                double[] sampleE = buf.SampleE;
                for (int i = 0; i < cCount; i++)
                {
                    int iy = (int)Math.Round(centersBuf[i], MidpointRounding.ToEven);
                    if (iy < 0) iy = 0;
                    else if (iy >= height) iy = height - 1;
                    sampleE[i] = smoothed[iy];
                }
                double medE = ComputeMedian(sampleE, cCount, buf.MedianScratch);
                while (cCount >= 4)
                {
                    int iy0 = (int)Math.Round(centersBuf[cStart], MidpointRounding.ToEven);
                    if (iy0 < 0) iy0 = 0;
                    else if (iy0 >= height) iy0 = height - 1;
                    int lo0 = Math.Max(0, iy0 - 1);
                    int hi0 = Math.Min(height - 1, iy0 + 1);
                    float localE = 0.0f;
                    for (int y = lo0; y <= hi0; y++)
                    {
                        if (smoothed[y] > localE) localE = smoothed[y];
                    }
                    if (localE < medE * 0.25 || centersBuf[cStart] < 4.5)
                    {
                        cStart++;
                        cCount--;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            // 5. Local glyph-span vertical centering
            if (cCount >= 3)
            {
                double[] peaks = buf.Peaks;
                bool[] hasMid = buf.HasMid;
                double[] mids = buf.Mids;
                double[] residuals = buf.Residuals;
                int resCount = 0;

                for (int i = 0; i < cCount; i++)
                {
                    hasMid[i] = false;
                    double c = centersBuf[cStart + i];
                    int lo = Math.Max(0, (int)Math.Round(c - 0.48 * bestPitch, MidpointRounding.ToEven));
                    int hi = Math.Min(height - 1, (int)Math.Round(c + 0.48 * bestPitch, MidpointRounding.ToEven));
                    float pk = 0.0f;
                    for (int y = lo; y <= hi; y++)
                    {
                        if (smoothed[y] > pk) pk = smoothed[y];
                    }
                    peaks[i] = pk;
                }

                double medPk = ComputeMedian(peaks, cCount, buf.MedianScratch);
                if (medPk > 1e-6)
                {
                    for (int i = 0; i < cCount; i++)
                    {
                        double pk = peaks[i];
                        if (pk >= 0.18 * medPk)
                        {
                            double c = centersBuf[cStart + i];
                            int lo = Math.Max(0, (int)Math.Round(c - 0.48 * bestPitch, MidpointRounding.ToEven));
                            int hi = Math.Min(height - 1, (int)Math.Round(c + 0.48 * bestPitch, MidpointRounding.ToEven));
                            float thresh = (float)(0.25 * pk);
                            int firstIdx = -1;
                            int lastIdx = -1;
                            for (int y = lo; y <= hi; y++)
                            {
                                if (smoothed[y] >= thresh)
                                {
                                    if (firstIdx < 0) firstIdx = y - lo;
                                    lastIdx = y - lo;
                                }
                            }
                            if (firstIdx >= 0)
                            {
                                double yMid = lo + 0.5 * (firstIdx + lastIdx);
                                hasMid[i] = true;
                                mids[i] = yMid;
                                residuals[resCount++] = yMid - c;
                            }
                        }
                    }
                }

                double globalBias = resCount > 0 ? ComputeMedian(residuals, resCount, buf.MedianScratch) : 0.0;
                double maxDev = 0.22 * bestPitch;
                for (int i = 0; i < cCount; i++)
                {
                    double baseC = centersBuf[cStart + i] + globalBias;
                    if (hasMid[i])
                    {
                        double ym = mids[i];
                        if (ym < baseC - maxDev) ym = baseC - maxDev;
                        else if (ym > baseC + maxDev) ym = baseC + maxDev;
                        centersBuf[cStart + i] = ym;
                    }
                    else
                    {
                        centersBuf[cStart + i] = baseC;
                    }
                }
            }

            if (buf.CachedCenters == null || buf.CachedCenters.Length != cCount)
            {
                buf.CachedCenters = new double[cCount];
            }
            if (cCount > 0)
            {
                Array.Copy(centersBuf, cStart, buf.CachedCenters, 0, cCount);
            }

            RowGridResult res = buf.CachedResult;
            res.Pitch = bestPitch;
            res.Centers = buf.CachedCenters;
            res.StripHeight = Math.Max(12, (int)Math.Round(bestPitch * 1.16, MidpointRounding.ToEven));
            return res;
        }

        private static RowGridResult SetEmpty(RowGridBuffers buf)
        {
            if (buf.CachedCenters == null || buf.CachedCenters.Length != 0)
            {
                buf.CachedCenters = new double[0];
            }
            RowGridResult empty = buf.CachedResult;
            empty.Pitch = 0.0;
            empty.Centers = buf.CachedCenters;
            empty.StripHeight = 16;
            return empty;
        }

        private static double ComputeMedian(double[] values, int count, double[] scratch)
        {
            if (values == null || count <= 0) return 0.0;
            Array.Copy(values, 0, scratch, 0, count);
            Array.Sort(scratch, 0, count);
            int mid = count >> 1;
            if ((count & 1) == 1)
            {
                return scratch[mid];
            }
            return 0.5 * (scratch[mid - 1] + scratch[mid]);
        }
    }
}

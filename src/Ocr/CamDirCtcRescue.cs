using System;
using System.Collections.Generic;
using System.Globalization;
using Apsil.Agent.Common;

namespace Apsil.Agent.Ocr
{
    /// <summary>
    /// Modulo-360° angular helpers and CTC logit sign-recovery for CamDir OCR glitches.
    /// Zero unsafe code, zero allocations on clean frames.
    /// </summary>
    public static class CamDirCtcRescue
    {
        public static double WrapDeltaDeg360(double a, double b)
        {
            double d = (a - b) % 360.0;
            if (d > 180.0) d -= 360.0;
            else if (d < -180.0) d += 360.0;
            return Math.Abs(d);
        }

        public static double MaxAngularDiffDeg360(Vec3 a, Vec3 b)
        {
            if (a == null || b == null) return 999.0;
            double dx = WrapDeltaDeg360(a.X, b.X);
            double dy = WrapDeltaDeg360(a.Y, b.Y);
            double dz = WrapDeltaDeg360(a.Z, b.Z);
            return Math.Max(dx, Math.Max(dy, dz));
        }

        public static bool IsNearZeroCamDir(Vec3 v)
        {
            return v != null &&
                   Math.Abs(v.X) <= 1.5 &&
                   Math.Abs(v.Y) <= 1.5 &&
                   Math.Abs(v.Z) <= 1.5;
        }

        public static double ComputeDynamicGlitchThresholdDeg(double dtSec)
        {
            double safeDt = Math.Max(0.01, Math.Min(1.5, dtSec));
            return Math.Max(35.0, 300.0 * safeDt);
        }

        public static bool IsSuspiciousCamDir(Vec3 candidate, Vec3 prior, double dtSec)
        {
            if (prior == null || dtSec < 0.0 || dtSec > 1.5) return false;
            if (candidate == null) return true;
            if (IsNearZeroCamDir(candidate) && !IsNearZeroCamDir(prior) && MaxAngularDiffDeg360(candidate, prior) > 20.0)
            {
                return true;
            }
            return MaxAngularDiffDeg360(candidate, prior) > ComputeDynamicGlitchThresholdDeg(dtSec);
        }

        public static Vec3 TryRecoverSignFromCtc(
            string primaryText,
            string altText,
            float[] logits,
            int outT,
            MiniCnnModel model,
            Vec3 prior,
            double dtSec,
            DisplayInfoParseContext parseCtx)
        {
            if (prior == null || dtSec < 0.0 || dtSec > 1.5) return null;

            double threshold = ComputeDynamicGlitchThresholdDeg(dtSec);
            Vec3 primaryCam = ParseCamDirOnly(primaryText, parseCtx);
            double baseDist = (primaryCam != null && !(IsNearZeroCamDir(primaryCam) && !IsNearZeroCamDir(prior)))
                ? MaxAngularDiffDeg360(primaryCam, prior)
                : 999.0;

            Vec3 bestCam = null;
            double bestDist = baseDist;

            // 1. Check CTC Top-2 alternate text if provided
            if (!string.IsNullOrEmpty(altText))
            {
                Vec3 altCam = ParseCamDirOnly(altText, parseCtx);
                ConsiderCandidate(altCam, prior, baseDist, threshold, ref bestCam, ref bestDist);
            }

            // 2. Inspect CTC blank timesteps for weak '-' tokens beaten narrowly by blank
            bool hasWeakMinusEvidence = false;
            List<int> weakMinusPositions = null;
            if (logits != null && outT > 0 && model != null && !string.IsNullOrEmpty(model.Chars))
            {
                int minusIdx = model.Chars.IndexOf('-') + 1;
                if (minusIdx > 0 && logits.Length >= model.NumClasses * outT)
                {
                    int numC = model.NumClasses;
                    int prevC = -1;
                    int charPos = 0;
                    bool lastWasBlankWithWeakMinus = false;
                    for (int t = 0; t < outT; t++)
                    {
                        int bestC = 0;
                        float bestV = logits[t];
                        for (int c = 1; c < numC; c++)
                        {
                            float v = logits[c * outT + t];
                            if (v > bestV) { bestV = v; bestC = c; }
                        }

                        if (bestC == 0)
                        {
                            float margin = bestV - logits[minusIdx * outT + t];
                            if (margin < 5.5f) hasWeakMinusEvidence = true;
                            if (margin < 4.5f) lastWasBlankWithWeakMinus = true;
                        }
                        else if (bestC != prevC)
                        {
                            if (lastWasBlankWithWeakMinus && primaryText != null && charPos < primaryText.Length)
                            {
                                char emitted = model.Chars[bestC - 1];
                                if (emitted >= '0' && emitted <= '9')
                                {
                                    if (weakMinusPositions == null) weakMinusPositions = new List<int>(4);
                                    if (weakMinusPositions.Count < 3) weakMinusPositions.Add(charPos);
                                }
                            }
                            lastWasBlankWithWeakMinus = false;
                            charPos++;
                        }
                        prevC = bestC;
                    }
                }
            }

            // 2a. Try inserting '-' at up to 3 weak-minus digit-start positions in primaryText
            if (weakMinusPositions != null && weakMinusPositions.Count > 0 && !string.IsNullOrEmpty(primaryText))
            {
                int k = weakMinusPositions.Count;
                int masks = (1 << k) - 1;
                for (int m = 1; m <= masks; m++)
                {
                    string mod = primaryText;
                    for (int bit = k - 1; bit >= 0; bit--)
                    {
                        if ((m & (1 << bit)) != 0)
                        {
                            int pos = weakMinusPositions[bit];
                            if (pos >= 0 && pos <= mod.Length)
                            {
                                if (pos == 0 || mod[pos - 1] != '-')
                                    mod = mod.Insert(pos, "-");
                            }
                        }
                    }
                    Vec3 cand = ParseCamDirOnly(mod, parseCtx);
                    ConsiderCandidate(cand, prior, baseDist, threshold, ref bestCam, ref bestDist);
                }
            }

            // 2b. Per-axis / pair dropped-minus test when CTC confirms weak '-' evidence
            if (hasWeakMinusEvidence && primaryCam != null)
            {
                bool fx = primaryCam.X >= 10.0 && primaryCam.X <= 170.0;
                bool fy = primaryCam.Y >= 10.0 && primaryCam.Y <= 85.0;
                bool fz = primaryCam.Z >= 10.0 && primaryCam.Z <= 170.0;

                if (fx) ConsiderCandidate(new Vec3(-primaryCam.X, primaryCam.Y, primaryCam.Z), prior, baseDist, threshold, ref bestCam, ref bestDist);
                if (fy) ConsiderCandidate(new Vec3(primaryCam.X, -primaryCam.Y, primaryCam.Z), prior, baseDist, threshold, ref bestCam, ref bestDist);
                if (fz) ConsiderCandidate(new Vec3(primaryCam.X, primaryCam.Y, -primaryCam.Z), prior, baseDist, threshold, ref bestCam, ref bestDist);
                if (fx && fy) ConsiderCandidate(new Vec3(-primaryCam.X, -primaryCam.Y, primaryCam.Z), prior, baseDist, threshold, ref bestCam, ref bestDist);
                if (fx && fz) ConsiderCandidate(new Vec3(-primaryCam.X, primaryCam.Y, -primaryCam.Z), prior, baseDist, threshold, ref bestCam, ref bestDist);
                if (fy && fz) ConsiderCandidate(new Vec3(primaryCam.X, -primaryCam.Y, -primaryCam.Z), prior, baseDist, threshold, ref bestCam, ref bestDist);
            }

            return bestCam;
        }

        public static Vec3 ParseCamDirOnly(string line, DisplayInfoParseContext parseCtx)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            DisplayInfoSnapshot s = DisplayInfoParser.ParseLines(new string[] { line }, parseCtx);
            return s != null ? s.CamDir : null;
        }

        public static string FormatCamDirLine(Vec3 camDir, double? fovDeg)
        {
            string line = "CamDir: " +
                          camDir.X.ToString("0.###", CultureInfo.InvariantCulture) + " " +
                          camDir.Y.ToString("0.###", CultureInfo.InvariantCulture) + " " +
                          camDir.Z.ToString("0.###", CultureInfo.InvariantCulture);
            if (fovDeg.HasValue)
            {
                line += " FOV: " + fovDeg.Value.ToString("0.##", CultureInfo.InvariantCulture);
            }
            return line;
        }

        private static void ConsiderCandidate(
            Vec3 cand,
            Vec3 prior,
            double baseDist,
            double threshold,
            ref Vec3 bestCam,
            ref double bestDist)
        {
            if (cand == null) return;
            if (IsNearZeroCamDir(cand) && !IsNearZeroCamDir(prior)) return;
            double d = MaxAngularDiffDeg360(cand, prior);
            bool acceptable = (d <= threshold) || ((baseDist - d) >= 25.0 && d <= threshold * 1.15);
            if (acceptable && d < bestDist)
            {
                bestDist = d;
                bestCam = cand.Clone();
            }
        }
    }
}

using System;
using System.Globalization;
using Apsil.Agent.Common;

namespace Apsil.Agent.Pipeline
{
    public sealed class CamDirKinematicFilter
    {
        private Vec3 _lastAcceptedCamDir;
        private double _lastAcceptedCamDirMs;
        private Vec3 _pendingCamDir;
        private int _camDirJumpConfirmCount;
        private int _camDirConsecutiveRepairs;

        public void Reset()
        {
            _lastAcceptedCamDir = null;
            _lastAcceptedCamDirMs = 0.0;
            _pendingCamDir = null;
            _camDirJumpConfirmCount = 0;
            _camDirConsecutiveRepairs = 0;
        }

        public Vec3 Filter(
            Vec3 rawCamDir,
            double monotonicMs,
            out bool glitchDetected,
            out Vec3 priorToPush,
            out double priorMsToPush)
        {
            glitchDetected = false;
            priorToPush = null;
            priorMsToPush = 0.0;
            if (rawCamDir == null) return null;

            double prevAcceptedMs = _lastAcceptedCamDirMs;
            Vec3 output = FilterStep(
                rawCamDir,
                monotonicMs,
                ref _lastAcceptedCamDir,
                ref _lastAcceptedCamDirMs,
                ref _pendingCamDir,
                ref _camDirJumpConfirmCount,
                ref _camDirConsecutiveRepairs,
                out glitchDetected);

            priorToPush = _lastAcceptedCamDir != null ? _lastAcceptedCamDir.Clone() : null;
            priorMsToPush = prevAcceptedMs > 0.0 ? prevAcceptedMs : _lastAcceptedCamDirMs;
            return output;
        }

        public static Vec3 FilterStep(
            Vec3 rawCamDir,
            double monotonicMs,
            ref Vec3 lastAccepted,
            ref double lastAcceptedMs,
            ref Vec3 pendingCandidate,
            ref int confirmCount,
            ref int consecutiveRepairs,
            out bool glitchDetected)
        {
            glitchDetected = false;
            if (rawCamDir == null) return null;

            if (lastAccepted == null || (monotonicMs - lastAcceptedMs) > 1200.0)
            {
                lastAccepted = rawCamDir.Clone();
                lastAcceptedMs = monotonicMs;
                pendingCandidate = null;
                confirmCount = 0;
                consecutiveRepairs = 0;
                return lastAccepted.Clone();
            }

            double dt = Math.Max(0.03, (monotonicMs - lastAcceptedMs) / 1000.0);
            double maxAllowed = Math.Min(105.0, Math.Max(35.0, dt * 360.0 + 20.0));

            double dx = AngularDiffDeg(rawCamDir.X, lastAccepted.X);
            double dy = AngularDiffDeg(rawCamDir.Y, lastAccepted.Y);
            double dz = AngularDiffDeg(rawCamDir.Z, lastAccepted.Z);
            double maxDiff = Math.Max(dx, Math.Max(dy, dz));

            if (maxDiff <= maxAllowed)
            {
                lastAccepted = rawCamDir.Clone();
                lastAcceptedMs = monotonicMs;
                pendingCandidate = null;
                confirmCount = 0;
                consecutiveRepairs = 0;
                return lastAccepted.Clone();
            }

            // Try per-axis single-digit confusion / sign-flip repair (at most 2 consecutive frames to break mirror locks)
            double maxRepairDiff = maxAllowed * 0.75;
            double repX = rawCamDir.X;
            double repY = rawCamDir.Y;
            double repZ = rawCamDir.Z;
            bool okX = (dx <= maxAllowed) || TryRepairCamDirAxis(rawCamDir.X, lastAccepted.X, maxRepairDiff, out repX);
            bool okY = (dy <= maxAllowed) || TryRepairCamDirAxis(rawCamDir.Y, lastAccepted.Y, maxRepairDiff, out repY);
            bool okZ = (dz <= maxAllowed) || TryRepairCamDirAxis(rawCamDir.Z, lastAccepted.Z, maxRepairDiff, out repZ);

            glitchDetected = true;

            if (okX && okY && okZ && consecutiveRepairs < 2)
            {
                Vec3 repaired = new Vec3(repX, repY, repZ);
                lastAccepted = repaired.Clone();
                lastAcceptedMs = monotonicMs;
                pendingCandidate = null;
                confirmCount = 0;
                consecutiveRepairs++;
                return repaired;
            }

            // Require 3 mutually consistent frames before resyncing on a large camera cut
            if (pendingCandidate != null &&
                AngularDiffDeg(rawCamDir.X, pendingCandidate.X) <= 25.0 &&
                AngularDiffDeg(rawCamDir.Y, pendingCandidate.Y) <= 25.0 &&
                AngularDiffDeg(rawCamDir.Z, pendingCandidate.Z) <= 25.0)
            {
                confirmCount++;
            }
            else
            {
                pendingCandidate = rawCamDir.Clone();
                confirmCount = 1;
            }

            if (confirmCount >= 3)
            {
                lastAccepted = rawCamDir.Clone();
                lastAcceptedMs = monotonicMs;
                pendingCandidate = null;
                confirmCount = 0;
                consecutiveRepairs = 0;
                return lastAccepted.Clone();
            }

            return lastAccepted.Clone();
        }

        private static bool TryRepairCamDirAxis(double rawVal, double prevVal, double maxRepairDiff, out double repairedVal)
        {
            repairedVal = rawVal;
            double bestDiff = maxRepairDiff + 0.0001;
            bool found = false;

            if (Math.Abs(rawVal) >= 15.0)
            {
                double negDiff = AngularDiffDeg(-rawVal, prevVal);
                if (negDiff <= maxRepairDiff && negDiff < bestDiff)
                {
                    bestDiff = negDiff;
                    repairedVal = -rawVal;
                    found = true;
                }
            }

            int rounded = (int)Math.Round(rawVal);
            string text = rounded.ToString(CultureInfo.InvariantCulture);
            char[] chars = text.ToCharArray();

            for (int i = 0; i < chars.Length; i++)
            {
                char orig = chars[i];
                if (orig < '0' || orig > '9') continue;

                string alts = GetCamDirConfusionDigits(orig);
                for (int ai = 0; ai < alts.Length; ai++)
                {
                    chars[i] = alts[ai];
                    int cand;
                    if (int.TryParse(new string(chars), NumberStyles.Integer, CultureInfo.InvariantCulture, out cand) &&
                        Math.Abs(cand) <= 180)
                    {
                        double d = AngularDiffDeg(cand, prevVal);
                        if (d <= maxRepairDiff && d < bestDiff)
                        {
                            bestDiff = d;
                            repairedVal = cand;
                            found = true;
                        }
                    }
                }
                chars[i] = orig;
            }

            return found;
        }

        private static double AngularDiffDeg(double a, double b)
        {
            double diff = Math.Abs(a - b) % 360.0;
            return diff > 180.0 ? 360.0 - diff : diff;
        }

        private static string GetCamDirConfusionDigits(char digit)
        {
            switch (digit)
            {
                case '0': return "689";
                case '1': return "74";
                case '3': return "85";
                case '4': return "1";
                case '5': return "36";
                case '6': return "058";
                case '7': return "1";
                case '8': return "036";
                case '9': return "0";
                default: return string.Empty;
            }
        }
    }
}

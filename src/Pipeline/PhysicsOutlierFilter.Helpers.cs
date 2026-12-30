using System;
using Apsil.Agent.Common;

namespace Apsil.Agent.Pipeline
{
    public sealed partial class PhysicsOutlierFilter
    {
        public bool TryRepairSingleAxisKinematic(
            string worldFrame, Vec3 primaryPosM, string planet, double monotonicMs,
            double? grpcSpeedMps, double? grpcAgeMs, string qtState, double? gCurrent,
            out Vec3 stabilizedWorldPosM, out Vec3 ocrVelocityMps, out double? ocrSpeedMps)
        {
            stabilizedWorldPosM = null; ocrVelocityMps = null; ocrSpeedMps = null;
            if (!_hasBaseline || _lastPos == null || _lastAcceptedVel == null || primaryPosM == null || string.IsNullOrEmpty(worldFrame)) return false;
            if (IsQuantumTraveling(qtState) || _consecutiveAxisRepairs >= 2) return false;
            if (!AreCompatibleFrames(_lastWorldFrame, worldFrame)) return false;
            if (!string.IsNullOrEmpty(_lastPlanet) && !string.IsNullOrEmpty(planet) && !AreSamePlanet(_lastPlanet, planet)) return false;
            if (double.IsNaN(primaryPosM.X) || double.IsInfinity(primaryPosM.X) ||
                double.IsNaN(primaryPosM.Y) || double.IsInfinity(primaryPosM.Y) ||
                double.IsNaN(primaryPosM.Z) || double.IsInfinity(primaryPosM.Z)) return false;

            double dt = (monotonicMs - _lastMonotonicMs) / 1000.0;
            if (dt < 0.002 || dt > 0.25) return false;

            bool isInertialStarFrame = string.Equals(worldFrame, "SOLAR_SYSTEM", StringComparison.Ordinal) || string.Equals(worldFrame, "ROOT", StringComparison.Ordinal);
            double maxAbsRef = Math.Max(Math.Max(Math.Abs(_lastPos.X), Math.Max(Math.Abs(_lastPos.Y), Math.Abs(_lastPos.Z))), Math.Max(Math.Abs(primaryPosM.X), Math.Max(Math.Abs(primaryPosM.Y), Math.Abs(primaryPosM.Z))));
            bool usePlanetaryRotationMargin = isInertialStarFrame && maxAbsRef > 100000.0;
            bool isPedestrianGate = !usePlanetaryRotationMargin && grpcSpeedMps.HasValue && grpcSpeedMps.Value >= 0.0 && grpcSpeedMps.Value <= 16.0 && (!gCurrent.HasValue || Math.Abs(gCurrent.Value) <= 3.0);
            double maxStepForAxis = usePlanetaryRotationMargin ? 550.0 * dt + 25.0 : (isPedestrianGate ? 3.5 : 25.0);
            if (!isPedestrianGate && grpcSpeedMps.HasValue && grpcSpeedMps.Value >= 0.0 && !double.IsNaN(grpcSpeedMps.Value) && !double.IsInfinity(grpcSpeedMps.Value))
                maxStepForAxis = Math.Max(maxStepForAxis, grpcSpeedMps.Value * _maxSpeedMismatchRatio * dt + 25.0);
            if (!IsLikelyOcrDigitGlitch(_lastPos, primaryPosM, maxStepForAxis)) return false;

            double[] pPrev = new double[] { _lastPos.X, _lastPos.Y, _lastPos.Z };
            double[] pCur = new double[] { primaryPosM.X, primaryPosM.Y, primaryPosM.Z };
            int badAxis = -1, badCount = 0;
            for (int a = 0; a < 3; a++) { if (Math.Abs(pCur[a] - pPrev[a]) > maxStepForAxis) { badAxis = a; badCount++; } }
            if (badCount != 1 || badAxis < 0) return false;
            double ratio = Math.Abs(pCur[badAxis]) / Math.Max(1.0, Math.Abs(pPrev[badAxis]));
            if ((ratio >= 0.085 && ratio <= 0.115) || (ratio >= 8.5 && ratio <= 11.5)) return false;

            double[] pVel = _lastAcceptedVel != null ? new double[] { _lastAcceptedVel.X, _lastAcceptedVel.Y, _lastAcceptedVel.Z } : new double[] { 0.0, 0.0, 0.0 };
            double predDelta = pVel[badAxis] * dt;
            if (predDelta > maxStepForAxis) predDelta = maxStepForAxis;
            else if (predDelta < -maxStepForAxis) predDelta = -maxStepForAxis;
            pCur[badAxis] = pPrev[badAxis] + predDelta;

            Vec3 repairedAxisPos = new Vec3(pCur[0], pCur[1], pCur[2]);
            double rdx = repairedAxisPos.X - _lastPos.X, rdy = repairedAxisPos.Y - _lastPos.Y, rdz = repairedAxisPos.Z - _lastPos.Z;
            double rDist = Math.Sqrt(rdx * rdx + rdy * rdy + rdz * rdz);
            Vec3 rVel = new Vec3(rdx / dt, rdy / dt, rdz / dt);

            int nextRepairs = _consecutiveAxisRepairs + 1;
            SetBaseline(worldFrame, planet, repairedAxisPos, monotonicMs, false);
            _consecutiveAxisRepairs = nextRepairs;
            stabilizedWorldPosM = repairedAxisPos.Clone(); ocrVelocityMps = rVel; ocrSpeedMps = rDist / dt;
            return true;
        }

        private double ComputeMaxStepMeters(bool usePlanetaryRotationMargin, double dt, double? grpcSpeedMps, double? grpcAgeMs, double? gCurrent, out bool hasGrpcGate)
        {
            if (grpcSpeedMps.HasValue && grpcAgeMs.HasValue && grpcAgeMs.Value >= 0.0 && grpcAgeMs.Value < 500.0 &&
                !double.IsNaN(grpcSpeedMps.Value) && !double.IsInfinity(grpcSpeedMps.Value) && grpcSpeedMps.Value >= 0.0)
            {
                hasGrpcGate = true;
                double gEff = (gCurrent.HasValue && !double.IsNaN(gCurrent.Value) && !double.IsInfinity(gCurrent.Value)) ? Math.Max(1.0, Math.Abs(gCurrent.Value)) : 12.0;
                double accelMarginDist = 0.5 * (gEff * 9.81 + 20.0) * dt * dt;
                if (usePlanetaryRotationMargin) return Math.Max(550.0, grpcSpeedMps.Value * _maxSpeedMismatchRatio + 550.0) * dt + accelMarginDist + 12.0;
                if (grpcSpeedMps.Value <= 16.0 && gEff <= 3.0) return Math.Max(15.0, grpcSpeedMps.Value * _maxSpeedMismatchRatio + 8.0) * dt + accelMarginDist + 2.5;
                return Math.Max(20.0, grpcSpeedMps.Value * _maxSpeedMismatchRatio + 25.0) * dt + accelMarginDist + 5.0;
            }
            hasGrpcGate = false;
            return MaxNonQtSingleStepMeters;
        }

        private void SetBaseline(string worldFrame, string planet, Vec3 pos, double monotonicMs, bool resetPlanet, bool posChanged = true)
        {
            _hasBaseline = true;
            _lastWorldFrame = worldFrame;
            if (resetPlanet) { _lastPlanet = string.IsNullOrEmpty(planet) ? null : planet; _lastAcceptedVel = null; _consecutiveAxisRepairs = 0; }
            else if (!string.IsNullOrEmpty(planet)) _lastPlanet = planet;
            _lastPos = pos.Clone();
            _lastMonotonicMs = monotonicMs;
            if (resetPlanet || posChanged) _lastPosChangedMonotonicMs = monotonicMs;
            _consecutiveRejections = 0;
        }

        private static bool AreCompatibleFrames(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.Ordinal)) return true;
            bool aStar = string.Equals(a, "SOLAR_SYSTEM", StringComparison.Ordinal) || string.Equals(a, "ROOT", StringComparison.Ordinal);
            bool bStar = string.Equals(b, "SOLAR_SYSTEM", StringComparison.Ordinal) || string.Equals(b, "ROOT", StringComparison.Ordinal);
            if (aStar && bStar) return true;
            bool aPlanet = string.Equals(a, "PLANET_FIXED", StringComparison.Ordinal) || string.Equals(a, "PLANET_COARSE", StringComparison.Ordinal);
            bool bPlanet = string.Equals(b, "PLANET_FIXED", StringComparison.Ordinal) || string.Equals(b, "PLANET_COARSE", StringComparison.Ordinal);
            return aPlanet && bPlanet;
        }

        private static bool TryRepairSignFlip(Vec3 prev, Vec3 cur, double minAxisMag, double maxDeltaMag, out bool signFlipDetected, out Vec3 repaired)
        {
            signFlipDetected = false; repaired = null;
            if (prev == null || cur == null) return false;
            bool flipX = (prev.X * cur.X < 0.0) && Math.Abs(prev.X) > minAxisMag && Math.Abs(Math.Abs(prev.X) - Math.Abs(cur.X)) < maxDeltaMag;
            bool flipY = (prev.Y * cur.Y < 0.0) && Math.Abs(prev.Y) > minAxisMag && Math.Abs(Math.Abs(prev.Y) - Math.Abs(cur.Y)) < maxDeltaMag;
            bool flipZ = (prev.Z * cur.Z < 0.0) && Math.Abs(prev.Z) > minAxisMag && Math.Abs(Math.Abs(prev.Z) - Math.Abs(cur.Z)) < maxDeltaMag;
            int flipCount = (flipX ? 1 : 0) + (flipY ? 1 : 0) + (flipZ ? 1 : 0);
            if (flipCount != 1 && flipCount != 2) return false;
            signFlipDetected = true;
            if ((!flipX && Math.Abs(prev.X - cur.X) >= maxDeltaMag) ||
                (!flipY && Math.Abs(prev.Y - cur.Y) >= maxDeltaMag) ||
                (!flipZ && Math.Abs(prev.Z - cur.Z) >= maxDeltaMag)) return false;
            repaired = new Vec3(flipX ? -cur.X : cur.X, flipY ? -cur.Y : cur.Y, flipZ ? -cur.Z : cur.Z);
            return true;
        }

        internal static bool AreSamePlanet(string a, string b)
        {
            string leafA = ExtractHierarchyLeaf(a);
            string leafB = ExtractHierarchyLeaf(b);
            string na = NormalizeAlnum(leafA), nb = NormalizeAlnum(leafB);
            if (string.IsNullOrEmpty(na) || string.IsNullOrEmpty(nb)) return true;
            if (string.Equals(na, nb, StringComparison.Ordinal)) return true;

            string sysA, digA, moonA;
            string sysB, digB, moonB;
            bool codeA = TryParseBodyCode(na, out sysA, out digA, out moonA);
            bool codeB = TryParseBodyCode(nb, out sysB, out digB, out moonB);
            if (codeA && codeB && digA.Length <= 2 && digB.Length <= 2)
            {
                if (!string.Equals(digA, digB, StringComparison.Ordinal)) return false;
                if (!string.Equals(moonA, moonB, StringComparison.Ordinal)) return false;
                int maxSys = Math.Max(sysA.Length, sysB.Length);
                return LevenshteinDistance(sysA, sysB) <= Math.Max(1, maxSys / 4);
            }

            int minLen = Math.Min(na.Length, nb.Length);
            int lenDiff = Math.Abs(na.Length - nb.Length);
            if (minLen >= 5 && lenDiff >= 2 && (na.StartsWith(nb, StringComparison.Ordinal) || nb.StartsWith(na, StringComparison.Ordinal)))
            {
                string tail = na.Length > nb.Length ? na.Substring(nb.Length) : nb.Substring(na.Length);
                if (ExtractDigits(tail).Length == 0) return true;
            }

            string da = ExtractDigits(na), db = ExtractDigits(nb), la = ExtractLetters(na), lb = ExtractLetters(nb);
            int maxLen = Math.Max(la.Length, lb.Length);
            if (da.Length > 0 && db.Length > 0 && !string.Equals(da, db, StringComparison.Ordinal))
            {
                bool allowSingleDigitTypo = false;
                if (da.Length >= 3 && da.Length == db.Length && maxLen >= 8)
                {
                    int diffDigits = 0;
                    for (int i = 0; i < da.Length; i++) if (da[i] != db[i]) diffDigits++;
                    if (diffDigits == 1 && LevenshteinDistance(la, lb) <= Math.Max(2, maxLen / 4)) allowSingleDigitTypo = true;
                }
                if (!allowSingleDigitTypo) return false;
            }
            if (maxLen == 0) return true;
            int allowed = (da.Length == 0 || db.Length == 0) ? Math.Max(3, maxLen / 3) : Math.Max(2, maxLen / 4);
            return LevenshteinDistance(la, lb) <= allowed;
        }

        private static string ExtractHierarchyLeaf(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            int slash = text.LastIndexOf('/');
            return (slash >= 0 && slash + 1 < text.Length) ? text.Substring(slash + 1) : text;
        }

        private static bool TryParseBodyCode(string normalized, out string system, out string digits, out string moonSuffix)
        {
            system = string.Empty;
            digits = string.Empty;
            moonSuffix = string.Empty;
            if (string.IsNullOrEmpty(normalized)) return false;

            int i = 0;
            int n = normalized.Length;
            while (i < n && normalized[i] >= 'a' && normalized[i] <= 'z') i++;
            if (i < 2 || i >= n) return false;
            int dStart = i;
            while (i < n && normalized[i] >= '0' && normalized[i] <= '9') i++;
            if (i == dStart) return false;
            int dEnd = i;
            while (i < n && normalized[i] >= 'a' && normalized[i] <= 'z') i++;
            if (i != n || (n - dEnd) > 2) return false;

            system = normalized.Substring(0, dStart);
            digits = normalized.Substring(dStart, dEnd - dStart);
            moonSuffix = dEnd < n ? normalized.Substring(dEnd) : string.Empty;
            return true;
        }

        private static string NormalizeAlnum(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            char[] buf = new char[text.Length]; int len = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= 'A' && c <= 'Z') buf[len++] = (char)(c + 32);
                else if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) buf[len++] = c;
            }
            return new string(buf, 0, len);
        }

        private static string ExtractDigits(string s)
        {
            char[] buf = new char[s.Length]; int len = 0;
            for (int i = 0; i < s.Length; i++) if (s[i] >= '0' && s[i] <= '9') buf[len++] = s[i];
            return new string(buf, 0, len);
        }

        private static string ExtractLetters(string s)
        {
            char[] buf = new char[s.Length]; int len = 0;
            for (int i = 0; i < s.Length; i++) if (s[i] >= 'a' && s[i] <= 'z') buf[len++] = s[i];
            return new string(buf, 0, len);
        }

        private static int LevenshteinDistance(string a, string b)
        {
            int n = a.Length, m = b.Length;
            if (n == 0) return m;
            if (m == 0) return n;
            int[] prev = new int[m + 1];
            int[] curr = new int[m + 1];
            for (int j = 0; j <= m; j++) prev[j] = j;
            for (int i = 1; i <= n; i++)
            {
                curr[0] = i;
                char ca = a[i - 1];
                for (int j = 1; j <= m; j++)
                {
                    int del = prev[j] + 1;
                    int ins = curr[j - 1] + 1;
                    int sub = prev[j - 1] + ((ca == b[j - 1]) ? 0 : 1);
                    int best = del < ins ? del : ins;
                    if (sub < best) best = sub;
                    curr[j] = best;
                }
                int[] tmp = prev; prev = curr; curr = tmp;
            }
            return prev[m];
        }

        private static bool IsLikelyOcrDigitGlitch(Vec3 prev, Vec3 cur, double maxNormalAxisStep)
        {
            if (prev == null || cur == null) return false;
            double tol = maxNormalAxisStep < 25.0 ? Math.Max(2.5, maxNormalAxisStep) : Math.Max(25.0, maxNormalAxisStep);
            double dx = Math.Abs(cur.X - prev.X), dy = Math.Abs(cur.Y - prev.Y), dz = Math.Abs(cur.Z - prev.Z);
            bool jumpX = dx > tol, jumpY = dy > tol, jumpZ = dz > tol;
            int jumpCount = (jumpX ? 1 : 0) + (jumpY ? 1 : 0) + (jumpZ ? 1 : 0);
            if (jumpCount == 0) return false;
            if (jumpCount == 1 && tol < 25.0)
            {
                double singleDelta = jumpX ? dx : (jumpY ? dy : dz);
                double sScale = 1.0;
                for (int sk = 0; sk <= 2; sk++)
                {
                    for (int sd = 1; sd <= 9; sd++) if (Math.Abs(singleDelta - sd * sScale) <= tol) return true;
                    sScale *= 10.0;
                }
            }
            bool multiAxis = jumpCount >= 2;
            if (jumpX && !IsLikelyAxisDigitGlitch(prev.X, cur.X, dx, tol, multiAxis)) return false;
            if (jumpY && !IsLikelyAxisDigitGlitch(prev.Y, cur.Y, dy, tol, multiAxis)) return false;
            if (jumpZ && !IsLikelyAxisDigitGlitch(prev.Z, cur.Z, dz, tol, multiAxis)) return false;
            return true;
        }

        private static bool IsLikelyAxisDigitGlitch(double pv, double cv, double absDelta, double tol, bool multiAxis)
        {
            double absP = Math.Abs(pv), absC = Math.Abs(cv);
            if (absP > 10000.0 && absC < 1000.0) return true;
            double ratio = absC / Math.Max(1.0, absP);
            if ((ratio >= 8.5 && ratio <= 11.5) || (ratio >= 0.085 && ratio <= 0.115)) return true;
            double absMagDiff = Math.Abs(absC - absP);
            if (pv * cv < 0.0 && absP > 100000.0 && absMagDiff <= Math.Max(5000.0, tol)) return true;

            double scale = 100.0;
            for (int k = 2; k <= 9; k++)
            {
                double digitTol = Math.Min(tol, scale * (multiAxis ? ((k == 2) ? 0.40 : 0.15) : 0.35));
                for (int d = 1; d <= 9; d++)
                {
                    double expected = d * scale;
                    if (Math.Abs(absDelta - expected) <= digitTol || Math.Abs(absMagDiff - expected) <= digitTol) return true;
                }
                scale *= 10.0;
            }
            double pScale = 10000.0;
            for (int pk = 4; pk <= 9; pk++)
            {
                double prefixTol = Math.Min(tol, pScale * 0.15);
                if (absC < pScale && absP >= pScale &&
                    ((absDelta >= pScale && Math.Abs(absDelta - Math.Round(absDelta / pScale) * pScale) <= prefixTol) ||
                     (absMagDiff >= pScale && Math.Abs(absMagDiff - Math.Round(absMagDiff / pScale) * pScale) <= prefixTol))) return true;
                pScale *= 10.0;
            }
            return false;
        }

        private static bool IsQuantumTraveling(string qtState)
        {
            if (string.IsNullOrEmpty(qtState)) return false;
            return string.Equals(qtState, "QUANTUM_TRAVEL_STATE_TRAVELING", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(qtState, "TRAVELING", StringComparison.OrdinalIgnoreCase);
        }
    }
}

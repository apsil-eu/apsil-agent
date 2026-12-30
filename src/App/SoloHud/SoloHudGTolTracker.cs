using System;
using System.Collections.Generic;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    public enum GTolVisionState
    {
        Nominal = 0,
        Tunnel = 1,
        Gloc = 2,
        Redout = 3
    }

    /// <summary>
    /// Live RAM-only G-TOL physiological integrator snapshot (§15, port of replay-core analytics.js computeGVisionTrack).
    /// Zero persistence to .apreplay.
    /// </summary>
    public sealed class LiveGTolSnapshot
    {
        public double RawG { get; set; }
        public double SignedG { get; set; }
        public double Stress { get; set; }
        public double Severity { get; set; }
        public GTolVisionState State { get; set; }
        public SoloHudArmorProfile ArmorProfile { get; set; }
        public double ArmorMultiplier { get; set; } = 1.0;
        public bool? GSafeActive { get; set; }
        public bool GSafeDisabledByBoost { get; set; }
        public bool UsedSignedProjection { get; set; }
        public bool ShouldShowInNav { get; set; }
        public bool AudioAlertTriggered { get; set; }
    }

    /// <summary>
    /// Stateful 30 Hz live G-TOL tracker (ported from computeGVisionTrack in replay-core/parser/analytics.js).
    /// Integrates positive (+G -> tunnel/G-LOC) and negative (-G -> redout) stress scaled by armor profile
    /// (FlightSuit 1.0x, LightMedium 0.85x, Heavy 0.70x) with CryEngine Ang3 seat-up projection and safe rawG fallback.
    /// </summary>
    public sealed class SoloHudGTolTracker
    {
        // Calibrated against real AC Race (MISC_Razor) & FreeFlight (ORIG_m50) captures:
        // higher sustained flight-suit tolerance, spike saturation, longitudinal fallback attenuation,
        // and realistic ~4.5 s blackout hold once G-LOC occurs.
        private const double BasePosThresholdG = 6.0;
        private const double BaseNegThresholdG = -3.2;
        private const double BasePosRecoverBelowG = 5.5;
        private const double BaseNegRecoverAboveG = -2.8;
        private const double BaseInstantStartG = 8.0;
        private const double BaseInstantSpanG = 6.0;
        private const double GlocHoldDurationSec = 4.5;
        private const double GravityMps2 = 9.81;

        private struct PosHistSample
        {
            public double T;
            public double X, Y, Z;
        }

        private readonly List<PosHistSample> _posHist = new List<PosHistSample>(16);
        private double _stress;
        private double _glocHoldSec;
        private double _lastSec = -1.0;

        public LiveGTolSnapshot Latest { get; private set; } = new LiveGTolSnapshot();

        public void Reset()
        {
            _posHist.Clear();
            _stress = 0.0;
            _glocHoldSec = 0.0;
            _lastSec = -1.0;
            Latest = new LiveGTolSnapshot();
        }

        public LiveGTolSnapshot Update(
            UnifiedTelemetryFrame frame,
            LiveActorVitalsProbe liveExtras,
            SoloHudArmorProfile armorProfile,
            double nowSec)
        {
            if (frame == null) return Latest;
            double dt = (_lastSec >= 0.0 && nowSec > _lastSec) ? (nowSec - _lastSec) : 0.033;
            if (dt > 5.0)
            {
                _posHist.Clear();
                _stress = 0.0;
                _glocHoldSec = 0.0;
                dt = 0.033;
            }
            dt = Clamp(dt, 0.005, 0.25);
            _lastSec = nowSec;

            string loco = (frame.Actor?.Locomotion ?? string.Empty).ToUpperInvariant();
            bool isDead = loco.Contains("DEAD") || loco.Contains("DOWNED") || (frame.Actor?.Health.HasValue == true && frame.Actor.Health.Value <= 0.0);
            if (isDead) { _stress = 0.0; _glocHoldSec = 0.0; }

            bool inShip = loco.Contains("SEATED") || loco.Contains("PILOT") || loco.Contains("CREW") || loco.Contains("TURRET") ||
                          (frame.Vehicle != null && !string.IsNullOrWhiteSpace(frame.Vehicle.ClassName) && !loco.Contains("ON_FOOT") && !loco.Contains("EVA"));
            bool inQt = IsInQt(frame);

            double? rawGOpt = SanitizeG(frame.Movement?.GCurrent);
            double rawG = rawGOpt ?? 0.0;
            double signedG = 0.0;
            bool usedProj = false;

            // Track homogeneous PLANET_FIXED positions for vertical seat projection
            Vec3 wpos = (frame.SourceStatus == null || !frame.SourceStatus.OcrOutlierRejected) ? frame.Location?.WorldPosM : null;
            if (IsFinitePlanetLocal(wpos) && !inQt)
            {
                _posHist.Add(new PosHistSample { T = nowSec, X = wpos.X, Y = wpos.Y, Z = wpos.Z });
                while (_posHist.Count > 14 || (_posHist.Count > 3 && (nowSec - _posHist[0].T) > 1.0))
                    _posHist.RemoveAt(0);
            }
            else if (inQt)
            {
                _posHist.Clear();
            }

            if (rawGOpt.HasValue)
            {
                if (rawG < 0.0)
                {
                    signedG = rawG;
                }
                else
                {
                    double? spd = frame.Movement?.GrpcSpeedMps ?? frame.Movement?.OcrSpeedMps;
                    bool stationaryGlitch = (!IsFinitePlanetLocal(wpos) && spd.HasValue && spd.Value < 0.5 && rawG > 3.0);
                    if (stationaryGlitch)
                    {
                        signedG = 0.0;
                        usedProj = true;
                    }
                    else if (!inQt && frame.SourceStatus?.OcrOk == true && frame.Look?.CamDir != null &&
                             TryProjectSignedG(rawG, frame.Look.CamDir, out double projected))
                    {
                        signedG = projected;
                        usedProj = true;
                    }
                    else
                    {
                        // Unprojected rawG mixes forward/lateral boost G with seat-up +Gz: apply conservative attenuation
                        signedG = rawG * 0.85;
                    }
                }
            }

            double mult = SoloHudConfig.GetArmorGTolMultiplier(armorProfile);
            double posThresh = BasePosThresholdG * mult;
            double negThresh = BaseNegThresholdG * mult;
            double posRecBelow = BasePosRecoverBelowG * mult;
            double negRecAbove = BaseNegRecoverAboveG * mult;
            double effSignedG = Clamp(signedG, -10.0, 16.0);

            if (!inShip && !rawGOpt.HasValue)
            {
                _stress *= Math.Max(0.0, 1.0 - dt * 1.2);
                _glocHoldSec = Math.Max(0.0, _glocHoldSec - dt);
            }
            else if (effSignedG > posThresh)
            {
                _stress = Math.Min(1.0, _stress + ((effSignedG - posThresh) / (5.5 * mult)) * dt * 0.48);
                if (_stress >= 0.92) _glocHoldSec = Math.Max(_glocHoldSec, GlocHoldDurationSec);
            }
            else if (effSignedG < negThresh)
            {
                _stress = Math.Max(-1.0, _stress - ((-effSignedG + negThresh) / (3.5 * mult)) * dt * 0.65);
            }
            else if (_glocHoldSec > 0.0)
            {
                // Maintain G-LOC state while pilot recovers consciousness even after stick release
                _glocHoldSec = Math.Max(0.0, _glocHoldSec - dt);
                _stress = Math.Max(_stress, 0.92);
            }
            else if (_stress > 0.0 && effSignedG < posRecBelow)
            {
                _stress = Math.Max(0.0, _stress - 0.42 * dt);
            }
            else if (_stress < 0.0 && effSignedG > negRecAbove)
            {
                _stress = Math.Min(0.0, _stress + 0.55 * dt);
            }

            double absSigned = Math.Abs(effSignedG);
            double instStart = BaseInstantStartG * mult;
            double instantFactor = absSigned >= instStart
                ? Clamp(((absSigned - instStart) / (BaseInstantSpanG * mult)) * 0.45, 0.0, 0.45)
                : 0.0;
            double severity = Clamp(Math.Max(Math.Abs(_stress), instantFactor), 0.0, 1.0);

            GTolVisionState state = GTolVisionState.Nominal;
            if (severity >= 0.14)
            {
                if (_stress <= -0.22 || (effSignedG < negThresh && instantFactor >= 0.18)) state = GTolVisionState.Redout;
                else if (_glocHoldSec > 0.0 || _stress >= 0.92) state = GTolVisionState.Gloc;
                else state = GTolVisionState.Tunnel;
            }

            bool audioAlert = !isDead && inShip && (_stress >= 0.78 || _stress <= -0.70 || state == GTolVisionState.Gloc);
            bool showNav = Math.Abs(effSignedG) >= 4.5 || Math.Abs(_stress) >= 0.12;

            Latest = new LiveGTolSnapshot
            {
                RawG = rawG,
                SignedG = signedG,
                Stress = _stress,
                Severity = severity,
                State = state,
                ArmorProfile = armorProfile,
                ArmorMultiplier = mult,
                GSafeActive = liveExtras?.IfcsGSafeActive,
                GSafeDisabledByBoost = liveExtras != null && liveExtras.IfcsGSafeDisabledByBoost,
                UsedSignedProjection = usedProj,
                ShouldShowInNav = showNav,
                AudioAlertTriggered = audioAlert
            };
            return Latest;
        }

        private bool TryProjectSignedG(double rawG, Vec3 camDir, out double signedG)
        {
            signedG = rawG;
            int n = _posHist.Count;
            if (n < 3) return false;

            // Find p2 = latest, pC ~0.08..0.25s earlier, p0 ~0.08..0.25s before pC
            PosHistSample p2 = _posHist[n - 1];
            int cIdx = -1;
            for (int i = n - 2; i >= 1; i--)
            {
                double dt2 = p2.T - _posHist[i].T;
                if (dt2 > 0.45) break;
                if (dt2 >= 0.05) { cIdx = i; if (dt2 >= 0.14) break; }
            }
            if (cIdx < 1) return false;

            PosHistSample pC = _posHist[cIdx];
            int lIdx = -1;
            for (int i = cIdx - 1; i >= 0; i--)
            {
                double dt1 = pC.T - _posHist[i].T;
                if (dt1 > 0.45) break;
                if (dt1 >= 0.05) { lIdx = i; if (dt1 >= 0.14) break; }
            }
            if (lIdx < 0) return false;

            PosHistSample p0 = _posHist[lIdx];
            double d1 = pC.T - p0.T, d2 = p2.T - pC.T;
            if (d1 < 0.05 || d2 < 0.05 || d1 > 0.45 || d2 > 0.45) return false;

            double v1x = (pC.X - p0.X) / d1, v1y = (pC.Y - p0.Y) / d1, v1z = (pC.Z - p0.Z) / d1;
            double v2x = (p2.X - pC.X) / d2, v2y = (p2.Y - pC.Y) / d2, v2z = (p2.Z - pC.Z) / d2;
            double dtM = 0.5 * (d1 + d2);
            double ax = (v2x - v1x) / dtM, ay = (v2y - v1y) / dtM, az = (v2z - v1z) / dtM;
            double aMagG = Math.Sqrt(ax * ax + ay * ay + az * az) / GravityMps2;
            if (aMagG < 1.5 || aMagG > 120.0) return false;

            if (!TryComputeSeatUpVector(camDir, out double ux, out double uy, out double uz)) return false;
            double aUpG = (ax * ux + ay * uy + az * uz) / GravityMps2;
            double cosZ = Clamp(aUpG / aMagG, -1.0, 1.0);
            signedG = rawG * cosZ;
            return true;
        }

        internal static bool TryComputeSeatUpVector(Vec3 camDir, out double ux, out double uy, out double uz)
        {
            ux = 0; uy = 0; uz = 1;
            if (camDir == null || double.IsNaN(camDir.X) || double.IsNaN(camDir.Y) || double.IsNaN(camDir.Z)) return false;
            double x = camDir.X, y = camDir.Y, z = camDir.Z;
            double norm = Math.Sqrt(x * x + y * y + z * z);

            // Unit-vector fallback (raw forward vector)
            if (Math.Abs(x) <= 1.05 && Math.Abs(y) <= 1.05 && Math.Abs(z) <= 1.05 && norm > 0.5)
            {
                double fx = x / norm, fy = y / norm, fz = z / norm;
                double rx, ry, rz;
                if (Math.Abs(fz) < 0.92) { rx = fy; ry = -fx; rz = 0.0; }
                else { rx = 0.0; ry = fz; rz = -fy; }
                double rLen = Math.Sqrt(rx * rx + ry * ry + rz * rz);
                if (rLen < 1e-6) return false;
                rx /= rLen; ry /= rLen; rz /= rLen;
                ux = ry * fz - rz * fy;
                uy = rz * fx - rx * fz;
                uz = rx * fy - ry * fx;
                return true;
            }

            // CryEngine Ang3 (deg): M = Rz(z) * Ry(y) * Rx(x), 3rd column = seat up
            const double d2r = Math.PI / 180.0;
            double rxRad = x * d2r, ryRad = y * d2r, rzRad = z * d2r;
            double cx = Math.Cos(rxRad), sx = Math.Sin(rxRad);
            double cy = Math.Cos(ryRad), sy = Math.Sin(ryRad);
            double cz = Math.Cos(rzRad), sz = Math.Sin(rzRad);
            ux = cz * sy * cx + sz * sx;
            uy = sz * sy * cx - cz * sx;
            uz = cy * cx;
            return true;
        }

        private static double? SanitizeG(double? raw)
        {
            if (!raw.HasValue || double.IsNaN(raw.Value) || double.IsInfinity(raw.Value)) return null;
            if (Math.Abs(raw.Value) > 60.0) return null;
            return raw.Value;
        }

        private static bool IsInQt(UnifiedTelemetryFrame f)
        {
            string qt = (f.Vehicle?.QtState ?? string.Empty).ToUpperInvariant();
            return qt.Contains("TRAVELING") || qt.Contains("JUMP");
        }

        private static bool IsFinitePlanetLocal(Vec3 v)
        {
            if (v == null || double.IsNaN(v.X) || double.IsNaN(v.Y) || double.IsNaN(v.Z) ||
                double.IsInfinity(v.X) || double.IsInfinity(v.Y) || double.IsInfinity(v.Z)) return false;
            return (v.X * v.X + v.Y * v.Y + v.Z * v.Z) <= 1e14;
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}

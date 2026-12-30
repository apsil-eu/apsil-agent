using System;
using System.Collections.Generic;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    /// <summary>
    /// Live RAM-only snapshot for SoloHud Racing bank angle (§21 Option A+), dynamic speed bar, and IFCS state.
    /// Zero bytes written to .apreplay (D4 freeze intact).
    /// </summary>
    public sealed class LiveRacingBankSnapshot
    {
        public double? BankDeg { get; set; }
        public double? RawBankDeg { get; set; }
        public double? PeakSignedBankDeg { get; set; }
        public double? PeakAbsBankDeg { get; set; }
        public bool IsInverted { get; set; }
        public bool IsSphericalPlanet { get; set; }
        public double ThetaSStoPFDeg { get; set; }
        public bool HasThetaLock { get; set; }
        public bool HasHeadingSeed { get; set; }
        public bool IsNearGimbalPole { get; set; }
        public double SpeedMps { get; set; }
        public double SessionVmaxMps { get; set; }
        public double SpeedBarMaxMps { get; set; } = SoloHudBankTracker.MinSpeedBarMaxMps;
        public double SpeedAccelMps2 { get; set; }
        public bool BoostEngaged { get; set; }
        public bool? IfcsCoupled { get; set; }
    }

    /// <summary>
    /// Computes lateral bank angle (aviation sign: + right wing down, - left wing down) from OCR CamDir (CryEngine Ang3).
    /// Automatically selects flat Z-up tracks vs spherical PLANET_FIXED planets (|WorldPosM| &gt; 100 km) with an online
    /// 6x6 sliding-window geometric solver for theta(SOLAR_SYSTEM -&gt; PLANET_FIXED) plus gRPC HeadingDeg warm-start.
    /// Also tracks session Vmax, smoothed acceleration dv/dt, BoostEngaged, and IfcsCoupled.
    /// </summary>
    public sealed partial class SoloHudBankTracker
    {
        public const double MinSpeedBarMaxMps = 350.0;
        private const double SphericalRadiusThresholdM = 100000.0;
        private const double MaxPlanetLocalRadiusM = 1e7;
        private const double CamDirStaleTimeoutSec = 0.50;
        private const double BankSmoothTauSec = 0.080;
        private const double PeakWindowSec = 2.0;
        private const double AccelSmoothTauSec = 0.120;
        private const double MaxPlausibleSpeedMps = 1800.0;
        private const double MaxPlausibleAccelMps2 = 250.0;
        private const double GimbalPoleMinHorizNorm = 0.15;
        private const double MaxTeleportResetM = 50000.0;

        private const int MaxYawSamples = 80;
        private const int MinYawSamples = 12;
        private const double YawWindowSec = 45.0;
        private const double YawMinSampleDtSec = 0.25;
        private const double YawMinSampleDistM = 12.0;
        private const double YawMinSpanSec = 1.5;
        private const double YawFitIntervalSec = 0.50;
        private const double YawMaxFitSpeedMps = 2500.0;
        private const double YawMaxRmsM = 25.0;
        private const double DegToRad = Math.PI / 180.0;
        private const double RadToDeg = 180.0 / Math.PI;

        private struct BankPeakSample
        {
            public double T;
            public double BankDeg;
        }

        private struct YawPairSample
        {
            public double T;
            public double Px, Py;
            public double Sx, Sy;
        }

        private readonly Queue<BankPeakSample> _peakHistory = new Queue<BankPeakSample>(96);
        private readonly List<YawPairSample> _yawSamples = new List<YawPairSample>(MaxYawSamples);

        private double _lastUpdateSec = -1.0;
        private double _lastValidCamDirSec = -1.0;
        private double? _smoothedBankDeg;
        private double? _lastRawBankDeg;
        private bool _isNearGimbalPole;

        private bool _lastIsSpherical;
        private string _lastPlanetKey = string.Empty;
        private bool _hasLastWorldPos;
        private double _lastWx, _lastWy, _lastWz;

        private double _thetaSStoPFDeg;
        private bool _hasGeometricThetaLock;
        private bool _hasHeadingSeed;
        private double _lastYawFitSec = -1.0;

        private string _lastVehicleClass = string.Empty;
        private double _sessionVmaxMps;
        private bool _hasPrevSpeed;
        private double _prevSpeedMps;
        private double _prevSpeedSec = -1.0;
        private double _smoothedAccelMps2;

        public LiveRacingBankSnapshot Latest { get; private set; } = new LiveRacingBankSnapshot();

        public void Reset()
        {
            _peakHistory.Clear();
            _yawSamples.Clear();
            _lastUpdateSec = -1.0;
            _lastValidCamDirSec = -1.0;
            _smoothedBankDeg = null;
            _lastRawBankDeg = null;
            _isNearGimbalPole = false;
            _lastIsSpherical = false;
            _lastPlanetKey = string.Empty;
            _hasLastWorldPos = false;
            _lastWx = 0.0; _lastWy = 0.0; _lastWz = 0.0;
            _thetaSStoPFDeg = 0.0;
            _hasGeometricThetaLock = false;
            _hasHeadingSeed = false;
            _lastYawFitSec = -1.0;
            _lastVehicleClass = string.Empty;
            _sessionVmaxMps = 0.0;
            _hasPrevSpeed = false;
            _prevSpeedMps = 0.0;
            _prevSpeedSec = -1.0;
            _smoothedAccelMps2 = 0.0;
            Latest = new LiveRacingBankSnapshot();
        }

        private void ResetYawFit()
        {
            _yawSamples.Clear();
            _thetaSStoPFDeg = 0.0;
            _hasGeometricThetaLock = false;
            _hasHeadingSeed = false;
            _lastYawFitSec = -1.0;
        }

        public LiveRacingBankSnapshot Update(UnifiedTelemetryFrame frame, double nowSec)
        {
            if (frame == null) return Latest;

            double dt = (_lastUpdateSec >= 0.0 && nowSec > _lastUpdateSec) ? (nowSec - _lastUpdateSec) : 0.033;
            bool largeGap = (_lastUpdateSec >= 0.0 && dt > 10.0) || (_lastUpdateSec >= 0.0 && nowSec < _lastUpdateSec - 1.0);
            _lastUpdateSec = nowSec;
            if (largeGap)
            {
                ResetYawFit();
                _peakHistory.Clear();
                _smoothedBankDeg = null;
                _lastRawBankDeg = null;
                _lastValidCamDirSec = -1.0;
                _hasPrevSpeed = false;
                _smoothedAccelMps2 = 0.0;
                _hasLastWorldPos = false;
                dt = 0.033;
            }
            double clampedDt = Clamp(dt, 0.005, 0.50);

            bool inQt = IsInQt(frame);
            bool ocrRejected = frame.SourceStatus != null && frame.SourceStatus.OcrOutlierRejected;

            // Reset session Vmax when switching ship class
            string vClass = frame.Vehicle != null ? (frame.Vehicle.ClassName ?? string.Empty).Trim() : string.Empty;
            if (!string.IsNullOrEmpty(vClass))
            {
                if (!string.IsNullOrEmpty(_lastVehicleClass) &&
                    !string.Equals(_lastVehicleClass, vClass, StringComparison.OrdinalIgnoreCase))
                {
                    _sessionVmaxMps = 0.0;
                    _hasPrevSpeed = false;
                    _smoothedAccelMps2 = 0.0;
                }
                _lastVehicleClass = vClass;
            }

            // Detect flat Z-up track vs spherical PLANET_FIXED planet (|WorldPosM| > 100 km)
            Vec3 wpos = frame.Location != null ? frame.Location.WorldPosM : null;
            string worldFrame = frame.Location != null ? (frame.Location.WorldFrame ?? string.Empty).ToUpperInvariant() : string.Empty;
            double rNorm = 0.0;
            bool validPlanetLocal = !inQt && !ocrRejected && worldFrame != "SOLAR_SYSTEM" && IsFinitePlanetLocal(wpos, out rNorm);
            bool isSpherical = validPlanetLocal && rNorm > SphericalRadiusThresholdM;

            double uPfX = 0.0, uPfY = 0.0, uPfZ = 1.0;
            if (isSpherical)
            {
                uPfX = wpos.X / rNorm;
                uPfY = wpos.Y / rNorm;
                uPfZ = wpos.Z / rNorm;
            }

            string planetKey = frame.Location != null ? (frame.Location.Planet ?? string.Empty).Trim().ToUpperInvariant() : string.Empty;
            if (validPlanetLocal)
            {
                bool planetChanged = !string.IsNullOrEmpty(planetKey) && !string.IsNullOrEmpty(_lastPlanetKey) &&
                                     !string.Equals(planetKey, _lastPlanetKey, StringComparison.Ordinal);
                bool jumped = _hasLastWorldPos && Dist3(wpos.X, wpos.Y, wpos.Z, _lastWx, _lastWy, _lastWz) > MaxTeleportResetM;
                if (isSpherical != _lastIsSpherical || planetChanged || jumped)
                {
                    ResetYawFit();
                }
                _lastIsSpherical = isSpherical;
                if (!string.IsNullOrEmpty(planetKey)) _lastPlanetKey = planetKey;
                _hasLastWorldPos = true;
                _lastWx = wpos.X; _lastWy = wpos.Y; _lastWz = wpos.Z;
            }

            // Compute CryEngine Ang3 attitude basis from OCR CamDir
            double rx = 0, ry = 0, rz = 0, fx = 0, fy = 0, fz = 0, ux = 0, uy = 0, uz = 0;
            bool hasCamBasis = !ocrRejected && frame.Look != null &&
                               TryComputeAttitudeBasis(frame.Look.CamDir, out rx, out ry, out rz, out fx, out fy, out fz, out ux, out uy, out uz);

            // Online theta(SOLAR_SYSTEM -> PLANET_FIXED) estimation on spherical planets
            if (isSpherical)
            {
                Vec3 spos = frame.Location != null ? frame.Location.SolarPosM : null;
                if (IsFiniteVec3(spos))
                {
                    TryUpdateGeometricYawFit(nowSec, wpos.X, wpos.Y, spos.X, spos.Y);
                }
                if (!_hasGeometricThetaLock && hasCamBasis && frame.Movement != null && frame.Movement.HeadingDeg.HasValue)
                {
                    TryWarmStartYawFromHeading(uPfX, uPfY, uPfZ, fx, fy, fz, ux, uy, uz, frame.Movement.HeadingDeg.Value);
                }
            }

            // Rotate local vertical from PLANET_FIXED into SOLAR_SYSTEM frame
            double uSsX = uPfX, uSsY = uPfY, uSsZ = uPfZ;
            if (isSpherical && Math.Abs(_thetaSStoPFDeg) > 1e-4)
            {
                double invRad = -_thetaSStoPFDeg * DegToRad;
                double ct = Math.Cos(invRad), st = Math.Sin(invRad);
                uSsX = ct * uPfX - st * uPfY;
                uSsY = st * uPfX + ct * uPfY;
            }

            // Compute aviation bank angle (+ right wing down, - left wing down, [-180, +180])
            _isNearGimbalPole = false;
            if (hasCamBasis)
            {
                _lastValidCamDirSec = nowSec;
                double rDot = rx * uSsX + ry * uSsY + rz * uSsZ;
                double uDot = ux * uSsX + uy * uSsY + uz * uSsZ;
                double horizNorm = Math.Sqrt(rDot * rDot + uDot * uDot);
                if (horizNorm >= GimbalPoleMinHorizNorm)
                {
                    double rawBank = Math.Atan2(-rDot, uDot) * RadToDeg;
                    _lastRawBankDeg = rawBank;
                    if (!_smoothedBankDeg.HasValue)
                    {
                        _smoothedBankDeg = rawBank;
                    }
                    else
                    {
                        double alpha = 1.0 - Math.Exp(-clampedDt / BankSmoothTauSec);
                        double diff = Wrap180(rawBank - _smoothedBankDeg.Value);
                        _smoothedBankDeg = Wrap180(_smoothedBankDeg.Value + alpha * diff);
                    }
                }
                else
                {
                    _isNearGimbalPole = true;
                }
            }

            // Degrade to BNK -- after 500 ms without valid CamDir
            if (_lastValidCamDirSec < 0.0 || (nowSec - _lastValidCamDirSec) > CamDirStaleTimeoutSec)
            {
                _smoothedBankDeg = null;
                _lastRawBankDeg = null;
                _peakHistory.Clear();
            }

            // Update 2 s sliding signed peak
            double? peakSigned = null;
            double? peakAbs = null;
            if (_smoothedBankDeg.HasValue)
            {
                _peakHistory.Enqueue(new BankPeakSample { T = nowSec, BankDeg = _smoothedBankDeg.Value });
                while (_peakHistory.Count > 0 && (nowSec - _peakHistory.Peek().T) > PeakWindowSec)
                {
                    _peakHistory.Dequeue();
                }
                double bestAbs = -1.0;
                double bestSigned = 0.0;
                foreach (BankPeakSample s in _peakHistory)
                {
                    double a = Math.Abs(s.BankDeg);
                    if (a > bestAbs)
                    {
                        bestAbs = a;
                        bestSigned = s.BankDeg;
                    }
                }
                if (bestAbs >= 0.0)
                {
                    peakSigned = bestSigned;
                    peakAbs = bestAbs;
                }
            }

            // Update speed, auto-scaled session Vmax, smoothed acceleration dv/dt, boost, IFCS
            double? spdOpt = !inQt && !ocrRejected
                ? (SanitizeSpeed(frame.Movement != null ? frame.Movement.GrpcSpeedMps : null) ??
                   SanitizeSpeed(frame.Movement != null ? frame.Movement.OcrSpeedMps : null))
                : null;
            double curSpeed = spdOpt ?? (SanitizeSpeed(frame.Movement != null ? frame.Movement.GrpcSpeedMps : null) ??
                                          SanitizeSpeed(frame.Movement != null ? frame.Movement.OcrSpeedMps : null) ?? 0.0);
            if (spdOpt.HasValue && spdOpt.Value > _sessionVmaxMps)
            {
                _sessionVmaxMps = spdOpt.Value;
            }
            if (spdOpt.HasValue)
            {
                if (_hasPrevSpeed && _prevSpeedSec >= 0.0)
                {
                    double sDt = nowSec - _prevSpeedSec;
                    if (sDt > 0.50 || sDt < 0.0)
                    {
                        _smoothedAccelMps2 = 0.0;
                    }
                    else if (sDt >= 0.015)
                    {
                        double instAccel = (spdOpt.Value - _prevSpeedMps) / sDt;
                        if (Math.Abs(instAccel) <= MaxPlausibleAccelMps2)
                        {
                            double aAlpha = 1.0 - Math.Exp(-sDt / AccelSmoothTauSec);
                            _smoothedAccelMps2 += aAlpha * (instAccel - _smoothedAccelMps2);
                        }
                    }
                }
                _prevSpeedMps = spdOpt.Value;
                _prevSpeedSec = nowSec;
                _hasPrevSpeed = true;
            }
            else if (_hasPrevSpeed && _prevSpeedSec >= 0.0 && (nowSec - _prevSpeedSec) > 0.50)
            {
                _smoothedAccelMps2 = 0.0;
            }

            bool grpcOnline = frame.SourceStatus == null || frame.SourceStatus.GrpcConnected;
            bool? ifcsCoupled = grpcOnline && frame.Movement != null ? frame.Movement.IfcsCoupled : (bool?)null;
            bool boostEngaged = frame.Movement != null && frame.Movement.BoostEngaged == true;

            Latest = new LiveRacingBankSnapshot
            {
                BankDeg = _smoothedBankDeg,
                RawBankDeg = _lastRawBankDeg,
                PeakSignedBankDeg = peakSigned,
                PeakAbsBankDeg = peakAbs,
                IsInverted = _smoothedBankDeg.HasValue && Math.Abs(_smoothedBankDeg.Value) > 90.0,
                IsSphericalPlanet = isSpherical,
                ThetaSStoPFDeg = _thetaSStoPFDeg,
                HasThetaLock = _hasGeometricThetaLock,
                HasHeadingSeed = _hasHeadingSeed,
                IsNearGimbalPole = _isNearGimbalPole,
                SpeedMps = curSpeed,
                SessionVmaxMps = _sessionVmaxMps,
                SpeedBarMaxMps = Math.Max(MinSpeedBarMaxMps, 1.05 * _sessionVmaxMps),
                SpeedAccelMps2 = _smoothedAccelMps2,
                BoostEngaged = boostEngaged,
                IfcsCoupled = ifcsCoupled
            };
            return Latest;
        }

        private static double? SanitizeSpeed(double? raw)
        {
            if (!raw.HasValue || double.IsNaN(raw.Value) || double.IsInfinity(raw.Value)) return null;
            if (raw.Value < 0.0 || raw.Value > MaxPlausibleSpeedMps) return null;
            return raw.Value;
        }

        private static bool IsInQt(UnifiedTelemetryFrame f)
        {
            string qt = (f.Vehicle != null && f.Vehicle.QtState != null) ? f.Vehicle.QtState.ToUpperInvariant() : string.Empty;
            return qt.Contains("TRAVELING") || qt.Contains("JUMP");
        }

        private static bool IsFiniteVec3(Vec3 v)
        {
            return v != null &&
                   !double.IsNaN(v.X) && !double.IsNaN(v.Y) && !double.IsNaN(v.Z) &&
                   !double.IsInfinity(v.X) && !double.IsInfinity(v.Y) && !double.IsInfinity(v.Z);
        }

        private static bool IsFinitePlanetLocal(Vec3 v, out double norm)
        {
            norm = 0.0;
            if (!IsFiniteVec3(v)) return false;
            double sq = v.X * v.X + v.Y * v.Y + v.Z * v.Z;
            if (sq > MaxPlanetLocalRadiusM * MaxPlanetLocalRadiusM) return false;
            norm = Math.Sqrt(sq);
            return true;
        }

        private static double Dist3(double x1, double y1, double z1, double x2, double y2, double z2)
        {
            double dx = x2 - x1, dy = y2 - y1, dz = z2 - z1;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static double Wrap180(double deg)
        {
            double v = (deg + 180.0) % 360.0;
            if (v < 0.0) v += 360.0;
            return v - 180.0;
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}

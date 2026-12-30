using System;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;

namespace Apsil.Agent.Pipeline
{
    public sealed partial class PhysicsOutlierFilter
    {
        public const int DefaultResyncAfterRejections = 5;
        public const double MaxNonQtSingleStepMeters = 10000.0;
        public const double MaxNonQtSpeedMps = 2000.0;
        public const double MaxQtSpeedMps = 350000000.0;
        public const double MaxSolarCoordMeters = 1e12;
        private const int AntiPoisonSignFlipThreshold = 20;

        private readonly double _maxSpeedMismatchRatio;
        private readonly int _resyncAfterRejections;

        private bool _hasBaseline;
        private string _lastWorldFrame;
        private string _lastPlanet;
        private Vec3 _lastPos;
        private Vec3 _lastAcceptedVel;
        private double _lastMonotonicMs;
        private double _lastPosChangedMonotonicMs = -1.0;
        private int _consecutiveRejections;
        private int _consecutiveAxisRepairs;
        private int _consecutiveSignFlipRepairs;
        private Vec3 _lastRawSignFlipPos;
        private double _lastRawSignFlipMonoMs = -1.0;
        private bool _hasPendingPassiveQt;
        private Vec3 _pendingPassiveQtPos;
        private double _pendingPassiveQtMonoMs;
        private Vec3 _pendingPassiveQtDir;

        public PhysicsOutlierFilter(double maxSpeedMismatchRatio = 1.5, int resyncAfterRejections = DefaultResyncAfterRejections)
        {
            _maxSpeedMismatchRatio = (double.IsNaN(maxSpeedMismatchRatio) || double.IsInfinity(maxSpeedMismatchRatio) || maxSpeedMismatchRatio < 1.05) ? 1.5 : maxSpeedMismatchRatio;
            _resyncAfterRejections = resyncAfterRejections >= 1 ? resyncAfterRejections : DefaultResyncAfterRejections;
        }

        public void Reset()
        {
            _hasBaseline = false;
            _lastWorldFrame = null;
            _lastPlanet = null;
            _lastPos = null;
            _lastAcceptedVel = null;
            _lastMonotonicMs = 0.0;
            _lastPosChangedMonotonicMs = -1.0;
            _consecutiveRejections = 0;
            _consecutiveAxisRepairs = 0;
            _consecutiveSignFlipRepairs = 0;
            _lastRawSignFlipPos = null;
            _lastRawSignFlipMonoMs = -1.0;
            _hasPendingPassiveQt = false;
            _pendingPassiveQtPos = null;
            _pendingPassiveQtMonoMs = 0.0;
            _pendingPassiveQtDir = null;
        }

        public void Apply(DisplayInfoSnapshot ocr, double monotonicMs, double? grpcSpeedMps, double? grpcAgeMs, string qtState,
            out bool outlierRejected, out Vec3 stabilizedWorldPosM, out Vec3 ocrVelocityMps, out double? ocrSpeedMps)
        {
            Apply(ocr, monotonicMs, grpcSpeedMps, grpcAgeMs, qtState, null, out outlierRejected, out stabilizedWorldPosM, out ocrVelocityMps, out ocrSpeedMps);
        }

        public void Apply(DisplayInfoSnapshot ocr, double monotonicMs, double? grpcSpeedMps, double? grpcAgeMs, string qtState, double? gCurrent,
            out bool outlierRejected, out Vec3 stabilizedWorldPosM, out Vec3 ocrVelocityMps, out double? ocrSpeedMps)
        {
            if (ocr == null) { outlierRejected = false; stabilizedWorldPosM = null; ocrVelocityMps = null; ocrSpeedMps = null; return; }
            Apply(ocr.WorldFrame, ocr.WorldPosM, ocr.Planet, monotonicMs, grpcSpeedMps, grpcAgeMs, qtState, gCurrent, out outlierRejected, out stabilizedWorldPosM, out ocrVelocityMps, out ocrSpeedMps);
        }

        public void Apply(string worldFrame, Vec3 worldPosM, string planet, double monotonicMs, double? grpcSpeedMps, double? grpcAgeMs, string qtState, double? gCurrent,
            out bool outlierRejected, out Vec3 stabilizedWorldPosM, out Vec3 ocrVelocityMps, out double? ocrSpeedMps)
        {
            if (worldPosM == null || string.IsNullOrEmpty(worldFrame) || string.Equals(worldFrame, "NONE", StringComparison.Ordinal))
            {
                outlierRejected = false; stabilizedWorldPosM = null; ocrVelocityMps = null; ocrSpeedMps = null; return;
            }
            if (double.IsNaN(worldPosM.X) || double.IsInfinity(worldPosM.X) ||
                double.IsNaN(worldPosM.Y) || double.IsInfinity(worldPosM.Y) ||
                double.IsNaN(worldPosM.Z) || double.IsInfinity(worldPosM.Z))
            {
                outlierRejected = false;
                stabilizedWorldPosM = _hasBaseline && _lastPos != null ? _lastPos.Clone() : null;
                ocrVelocityMps = null; ocrSpeedMps = null; return;
            }

            bool isInertialStarFrame = string.Equals(worldFrame, "SOLAR_SYSTEM", StringComparison.Ordinal) || string.Equals(worldFrame, "ROOT", StringComparison.Ordinal);
            if (isInertialStarFrame)
            {
                double maxAbsCoord = Math.Max(Math.Abs(worldPosM.X), Math.Max(Math.Abs(worldPosM.Y), Math.Abs(worldPosM.Z)));
                if (maxAbsCoord > MaxSolarCoordMeters)
                {
                    outlierRejected = true;
                    stabilizedWorldPosM = (_hasBaseline && _lastPos != null) ? _lastPos.Clone() : null;
                    ocrVelocityMps = null; ocrSpeedMps = null; return;
                }
            }

            double dt = _hasBaseline ? (monotonicMs - _lastMonotonicMs) / 1000.0 : 0.0;
            bool inQt = IsQuantumTraveling(qtState);
            bool frameChanged = _hasBaseline && !AreCompatibleFrames(_lastWorldFrame, worldFrame);
            bool planetChanged = _hasBaseline && !string.IsNullOrEmpty(_lastPlanet) && !string.IsNullOrEmpty(planet) && !AreSamePlanet(_lastPlanet, planet);

            double maxAbsCur = Math.Max(Math.Abs(worldPosM.X), Math.Max(Math.Abs(worldPosM.Y), Math.Abs(worldPosM.Z)));
            double maxAbsRef = (_hasBaseline && _lastPos != null) ? Math.Max(maxAbsCur, Math.Max(Math.Abs(_lastPos.X), Math.Max(Math.Abs(_lastPos.Y), Math.Abs(_lastPos.Z)))) : maxAbsCur;
            bool usePlanetaryRotationMargin = isInertialStarFrame && maxAbsRef > 100000.0;
            bool isLocalArenaScale = !usePlanetaryRotationMargin && maxAbsRef <= 100000.0;

            bool hasEarlyGate;
            double maxAllowedStep = (_hasBaseline && dt > 0.0 && dt <= 5.0)
                ? (inQt ? Math.Max(5000000.0, MaxQtSpeedMps * dt) : ComputeMaxStepMeters(usePlanetaryRotationMargin, dt, grpcSpeedMps, grpcAgeMs, gCurrent, out hasEarlyGate))
                : MaxNonQtSingleStepMeters;
            if (!inQt && _hasBaseline && dt > 0.0 && dt <= 5.0 && maxAllowedStep >= MaxNonQtSingleStepMeters)
                maxAllowedStep = Math.Min(MaxNonQtSingleStepMeters, MaxNonQtSpeedMps * Math.Max(0.01, dt) + 25.0);

            Vec3 candidatePos = worldPosM;
            bool signFlipDetected = false;
            bool signFlipRepaired = false;
            if (_hasBaseline && (frameChanged || !planetChanged))
            {
                Vec3 repaired;
                double sfMinMag = inQt ? 100000.0 : Math.Max(5.0, maxAllowedStep * 1.5);
                double sfMaxDelta = inQt ? Math.Max(500000.0, MaxQtSpeedMps * Math.Max(0.05, dt))
                    : (isLocalArenaScale ? Math.Max(3.0, maxAllowedStep) : Math.Min(5000.0, Math.Max(25.0, maxAllowedStep * 1.35)));
                if (TryRepairSignFlip(_lastPos, worldPosM, sfMinMag, sfMaxDelta, out signFlipDetected, out repaired))
                {
                    candidatePos = repaired;
                    signFlipRepaired = true;
                }
            }

            if (!_hasBaseline || (!signFlipDetected && frameChanged) || planetChanged || dt <= 0.0)
            {
                if (signFlipDetected && !signFlipRepaired && dt <= 0.0)
                {
                    outlierRejected = true; stabilizedWorldPosM = _lastPos.Clone(); ocrVelocityMps = null; ocrSpeedMps = null; return;
                }
                _consecutiveSignFlipRepairs = 0;
                _lastRawSignFlipPos = null;
                _lastRawSignFlipMonoMs = -1.0;
                SetBaseline(worldFrame, planet, candidatePos, monotonicMs, true);
                outlierRejected = false; stabilizedWorldPosM = candidatePos.Clone(); ocrVelocityMps = null; ocrSpeedMps = null; return;
            }

            double dx = candidatePos.X - _lastPos.X;
            double dy = candidatePos.Y - _lastPos.Y;
            double dz = candidatePos.Z - _lastPos.Z;
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double effectiveDt = (_lastPosChangedMonotonicMs >= 0.0 && monotonicMs > _lastPosChangedMonotonicMs)
                ? Math.Max(dt, Math.Min(inQt ? 3.0 : 2.0, (monotonicMs - _lastPosChangedMonotonicMs) / 1000.0))
                : dt;
            double impliedSpeed = dist / dt;
            double qtMaxStep = Math.Max(150000000.0, MaxQtSpeedMps * Math.Max(effectiveDt, 0.35));

            bool passiveQt = false;
            if (!inQt && string.IsNullOrEmpty(qtState) && isInertialStarFrame && dt >= 0.002 && effectiveDt <= 3.0 && dist <= qtMaxStep)
            {
                bool establishedQt = false;
                if (dist > 5000.0 && _lastAcceptedVel != null)
                {
                    double lv = Math.Sqrt(_lastAcceptedVel.X * _lastAcceptedVel.X + _lastAcceptedVel.Y * _lastAcceptedVel.Y + _lastAcceptedVel.Z * _lastAcceptedVel.Z);
                    if (lv > 50000.0)
                    {
                        double cos = (dx * _lastAcceptedVel.X + dy * _lastAcceptedVel.Y + dz * _lastAcceptedVel.Z) / (dist * lv);
                        if (cos >= 0.90) establishedQt = true;
                    }
                }

                if (establishedQt)
                {
                    passiveQt = true;
                    _hasPendingPassiveQt = false;
                    _pendingPassiveQtPos = null;
                    _pendingPassiveQtDir = null;
                }
                else if (_hasPendingPassiveQt && _pendingPassiveQtPos != null && _pendingPassiveQtDir != null)
                {
                    double candDt = (monotonicMs - _pendingPassiveQtMonoMs) / 1000.0;
                    if (candDt > 0.0 && candDt <= 3.0)
                    {
                        double cdx = candidatePos.X - _pendingPassiveQtPos.X;
                        double cdy = candidatePos.Y - _pendingPassiveQtPos.Y;
                        double cdz = candidatePos.Z - _pendingPassiveQtPos.Z;
                        double distFromCand = Math.Sqrt(cdx * cdx + cdy * cdy + cdz * cdz);
                        if (distFromCand > 50000.0 && distFromCand <= qtMaxStep)
                        {
                            double cosCand = (cdx * _pendingPassiveQtDir.X + cdy * _pendingPassiveQtDir.Y + cdz * _pendingPassiveQtDir.Z) / distFromCand;
                            if (cosCand >= 0.85)
                            {
                                passiveQt = true;
                            }
                        }
                    }
                    _hasPendingPassiveQt = false;
                    _pendingPassiveQtPos = null;
                    _pendingPassiveQtDir = null;
                }

                if (!passiveQt && dist > 500000.0)
                {
                    _hasPendingPassiveQt = true;
                    _pendingPassiveQtPos = candidatePos.Clone();
                    _pendingPassiveQtMonoMs = monotonicMs;
                    _pendingPassiveQtDir = new Vec3(dx / dist, dy / dist, dz / dist);
                    outlierRejected = true;
                    stabilizedWorldPosM = _lastPos.Clone();
                    ocrVelocityMps = null;
                    ocrSpeedMps = null;
                    return;
                }
            }
            else if (_hasPendingPassiveQt)
            {
                _hasPendingPassiveQt = false;
                _pendingPassiveQtPos = null;
                _pendingPassiveQtDir = null;
            }
            bool effInQt = inQt || passiveQt;

            bool isJumpOutlier = !effInQt && dist > MaxNonQtSingleStepMeters;
            if (effInQt && dt >= 0.002 && effectiveDt <= 5.0 && dist > qtMaxStep) isJumpOutlier = true;

            bool isSpeedOutlier = false;
            if (!effInQt && dt >= 0.002 && dt <= 5.0)
            {
                if (impliedSpeed > MaxNonQtSpeedMps) isSpeedOutlier = true;
                else
                {
                    bool hasGrpcGate;
                    double maxStep = ComputeMaxStepMeters(usePlanetaryRotationMargin, dt, grpcSpeedMps, grpcAgeMs, gCurrent, out hasGrpcGate);
                    if (hasGrpcGate && dist > maxStep) isSpeedOutlier = true;
                }
            }

            bool isPedestrianGate = !usePlanetaryRotationMargin && grpcSpeedMps.HasValue && grpcSpeedMps.Value >= 0.0 && grpcSpeedMps.Value <= 16.0 && (!gCurrent.HasValue || Math.Abs(gCurrent.Value) <= 3.0);
            double maxStepForAxis = usePlanetaryRotationMargin ? 550.0 * dt + 25.0 : (isPedestrianGate ? 3.5 : 25.0);
            if (isJumpOutlier || isSpeedOutlier)
            {
                if (!isPedestrianGate && grpcSpeedMps.HasValue && grpcSpeedMps.Value >= 0.0 && !double.IsNaN(grpcSpeedMps.Value) && !double.IsInfinity(grpcSpeedMps.Value))
                    maxStepForAxis = Math.Max(maxStepForAxis, grpcSpeedMps.Value * _maxSpeedMismatchRatio * dt + 25.0);
                bool digitGlitch = !signFlipDetected && IsLikelyOcrDigitGlitch(_lastPos, candidatePos, maxStepForAxis);
                if ((!signFlipDetected && !digitGlitch) || dt > 2.5)
                {
                    _consecutiveRejections++;
                    if (_consecutiveRejections >= _resyncAfterRejections)
                    {
                        _hasBaseline = false; _lastAcceptedVel = null; _consecutiveRejections = 0; _consecutiveAxisRepairs = 0;
                    }
                }
                outlierRejected = true; stabilizedWorldPosM = _lastPos.Clone(); ocrVelocityMps = null; ocrSpeedMps = null; return;
            }

            if (signFlipRepaired)
            {
                bool rawConsistent = false;
                if (_lastRawSignFlipPos != null && _lastRawSignFlipMonoMs >= 0.0 && monotonicMs >= _lastRawSignFlipMonoMs)
                {
                    double rawDt = Math.Max(0.01, (monotonicMs - _lastRawSignFlipMonoMs) / 1000.0);
                    double rdx = worldPosM.X - _lastRawSignFlipPos.X;
                    double rdy = worldPosM.Y - _lastRawSignFlipPos.Y;
                    double rdz = worldPosM.Z - _lastRawSignFlipPos.Z;
                    double rDist = Math.Sqrt(rdx * rdx + rdy * rdy + rdz * rdz);
                    double rawStepCap = effInQt ? Math.Max(5000000.0, MaxQtSpeedMps * rawDt) : Math.Max(maxAllowedStep, MaxNonQtSpeedMps * rawDt + 50.0);
                    rawConsistent = rDist <= rawStepCap;
                }
                _consecutiveSignFlipRepairs = rawConsistent ? (_consecutiveSignFlipRepairs + 1) : 1;
                _lastRawSignFlipPos = worldPosM.Clone();
                _lastRawSignFlipMonoMs = monotonicMs;
                if (_consecutiveSignFlipRepairs >= AntiPoisonSignFlipThreshold)
                {
                    _consecutiveSignFlipRepairs = 0;
                    _lastRawSignFlipPos = null;
                    _lastRawSignFlipMonoMs = -1.0;
                    _consecutiveAxisRepairs = 0;
                    SetBaseline(worldFrame, planet, worldPosM, monotonicMs, true);
                    outlierRejected = false; stabilizedWorldPosM = worldPosM.Clone(); ocrVelocityMps = null; ocrSpeedMps = null; return;
                }
            }
            else
            {
                _consecutiveSignFlipRepairs = 0;
                _lastRawSignFlipPos = null;
                _lastRawSignFlipMonoMs = -1.0;
            }

            Vec3 vel = null; double? spd = null;
            double velDt = effInQt ? effectiveDt : dt;
            if (velDt >= 0.002 && velDt <= 2.5 && (!effInQt || dist > 1e-3))
            {
                vel = new Vec3(dx / velDt, dy / velDt, dz / velDt);
                spd = dist / velDt;
                _lastAcceptedVel = vel.Clone();
            }
            _consecutiveAxisRepairs = 0;
            bool moved = dist > 1e-3;
            SetBaseline(worldFrame, planet, candidatePos, monotonicMs, frameChanged || planetChanged, moved);
            outlierRejected = false; stabilizedWorldPosM = candidatePos.Clone(); ocrVelocityMps = vel; ocrSpeedMps = spd;
        }

        public bool TryAcceptAlternate(string worldFrame, Vec3 worldPosM, string planet, double monotonicMs, double? grpcSpeedMps, double? grpcAgeMs, string qtState, double? gCurrent,
            out Vec3 stabilizedWorldPosM, out Vec3 ocrVelocityMps, out double? ocrSpeedMps)
        {
            stabilizedWorldPosM = null; ocrVelocityMps = null; ocrSpeedMps = null;
            if (!_hasBaseline || _lastPos == null || worldPosM == null || string.IsNullOrEmpty(worldFrame)) return false;
            if (double.IsNaN(worldPosM.X) || double.IsInfinity(worldPosM.X) || double.IsNaN(worldPosM.Y) || double.IsInfinity(worldPosM.Y) || double.IsNaN(worldPosM.Z) || double.IsInfinity(worldPosM.Z)) return false;
            if (!AreCompatibleFrames(_lastWorldFrame, worldFrame)) return false;
            if (!string.IsNullOrEmpty(_lastPlanet) && !string.IsNullOrEmpty(planet) && !AreSamePlanet(_lastPlanet, planet)) return false;
            double dt = (monotonicMs - _lastMonotonicMs) / 1000.0;
            if (dt <= 0.0) return false;

            bool inQt = IsQuantumTraveling(qtState);
            bool isInertialStarFrame = string.Equals(worldFrame, "SOLAR_SYSTEM", StringComparison.Ordinal) || string.Equals(worldFrame, "ROOT", StringComparison.Ordinal);
            double altMaxAbs = Math.Max(Math.Max(Math.Abs(worldPosM.X), Math.Max(Math.Abs(worldPosM.Y), Math.Abs(worldPosM.Z))), Math.Max(Math.Abs(_lastPos.X), Math.Max(Math.Abs(_lastPos.Y), Math.Abs(_lastPos.Z))));
            bool usePlanetaryRotationMargin = isInertialStarFrame && altMaxAbs > 100000.0;
            bool isLocalArenaScale = !usePlanetaryRotationMargin && altMaxAbs <= 100000.0;

            bool hasAltGate;
            double altMaxAllowed = inQt ? Math.Max(5000000.0, MaxQtSpeedMps * dt) : ComputeMaxStepMeters(usePlanetaryRotationMargin, dt, grpcSpeedMps, grpcAgeMs, gCurrent, out hasAltGate);
            if (!inQt && altMaxAllowed >= MaxNonQtSingleStepMeters) altMaxAllowed = Math.Min(MaxNonQtSingleStepMeters, MaxNonQtSpeedMps * Math.Max(0.01, dt) + 25.0);

            Vec3 candidatePos = worldPosM;
            bool signFlipDetected = false;
            if (!inQt)
            {
                Vec3 repaired;
                double sfMinMag = Math.Max(5.0, altMaxAllowed * 1.5);
                double sfMaxDelta = isLocalArenaScale ? Math.Max(3.0, altMaxAllowed) : Math.Min(5000.0, Math.Max(25.0, altMaxAllowed * 1.35));
                if (TryRepairSignFlip(_lastPos, worldPosM, sfMinMag, sfMaxDelta, out signFlipDetected, out repaired)) candidatePos = repaired;
            }

            double dx = candidatePos.X - _lastPos.X; double dy = candidatePos.Y - _lastPos.Y; double dz = candidatePos.Z - _lastPos.Z;
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double impliedSpeed = dist / dt;
            if (!inQt && dist > MaxNonQtSingleStepMeters) return false;
            if (!inQt && dt >= 0.002 && dt <= 5.0)
            {
                if (impliedSpeed > MaxNonQtSpeedMps) return false;
                bool hasGrpcGate;
                double maxStep = ComputeMaxStepMeters(usePlanetaryRotationMargin, dt, grpcSpeedMps, grpcAgeMs, gCurrent, out hasGrpcGate);
                if (hasGrpcGate && dist > maxStep) return false;
            }

            Vec3 vel = null; double? spd = null;
            if (dt >= 0.002 && dt <= 2.0) { vel = new Vec3(dx / dt, dy / dt, dz / dt); spd = impliedSpeed; }
            SetBaseline(worldFrame, planet, candidatePos, monotonicMs, !string.Equals(_lastWorldFrame, worldFrame, StringComparison.Ordinal));
            stabilizedWorldPosM = candidatePos.Clone(); ocrVelocityMps = vel; ocrSpeedMps = spd;
            return true;
        }

        public bool TryRepairAxesFromAlternate(string worldFrame, Vec3 primaryPosM, Vec3 altPosM, string planet, double monotonicMs, double? grpcSpeedMps, double? grpcAgeMs, string qtState, double? gCurrent,
            out Vec3 stabilizedWorldPosM, out Vec3 ocrVelocityMps, out double? ocrSpeedMps)
        {
            stabilizedWorldPosM = null; ocrVelocityMps = null; ocrSpeedMps = null;
            if (!_hasBaseline || _lastPos == null || primaryPosM == null || altPosM == null || string.IsNullOrEmpty(worldFrame) || IsQuantumTraveling(qtState)) return false;
            if (double.IsNaN(primaryPosM.X) || double.IsInfinity(primaryPosM.X) || double.IsNaN(primaryPosM.Y) || double.IsInfinity(primaryPosM.Y) || double.IsNaN(primaryPosM.Z) || double.IsInfinity(primaryPosM.Z) ||
                double.IsNaN(altPosM.X) || double.IsInfinity(altPosM.X) || double.IsNaN(altPosM.Y) || double.IsInfinity(altPosM.Y) || double.IsNaN(altPosM.Z) || double.IsInfinity(altPosM.Z)) return false;
            if (!AreCompatibleFrames(_lastWorldFrame, worldFrame)) return false;
            if (!string.IsNullOrEmpty(_lastPlanet) && !string.IsNullOrEmpty(planet) && !AreSamePlanet(_lastPlanet, planet)) return false;
            double dt = (monotonicMs - _lastMonotonicMs) / 1000.0;
            if (dt <= 0.0) return false;

            bool isInertialStarFrame = string.Equals(worldFrame, "SOLAR_SYSTEM", StringComparison.Ordinal) || string.Equals(worldFrame, "ROOT", StringComparison.Ordinal);
            double repMaxAbs = Math.Max(Math.Max(Math.Abs(_lastPos.X), Math.Max(Math.Abs(_lastPos.Y), Math.Abs(_lastPos.Z))), Math.Max(Math.Abs(primaryPosM.X), Math.Max(Math.Abs(primaryPosM.Y), Math.Abs(primaryPosM.Z))));
            bool hasGrpcGate;
            double maxStep = ComputeMaxStepMeters(isInertialStarFrame && repMaxAbs > 100000.0, dt, grpcSpeedMps, grpcAgeMs, gCurrent, out hasGrpcGate);
            double maxAxisStep = hasGrpcGate ? maxStep : Math.Min(MaxNonQtSingleStepMeters, MaxNonQtSpeedMps * dt + 25.0);

            double[] prev = new double[] { _lastPos.X, _lastPos.Y, _lastPos.Z };
            double[] prim = new double[] { primaryPosM.X, primaryPosM.Y, primaryPosM.Z };
            double[] alt = new double[] { altPosM.X, altPosM.Y, altPosM.Z };
            double[] hybrid = new double[3];
            int keptPrimary = 0, repairedFromAlt = 0;
            for (int a = 0; a < 3; a++)
            {
                if (Math.Abs(prim[a] - prev[a]) <= maxAxisStep) { hybrid[a] = prim[a]; keptPrimary++; }
                else if (Math.Abs(alt[a] - prev[a]) <= maxAxisStep) { hybrid[a] = alt[a]; repairedFromAlt++; }
                else return false;
            }
            if (keptPrimary < 1 || repairedFromAlt < 1) return false;
            return TryAcceptAlternate(worldFrame, new Vec3(hybrid[0], hybrid[1], hybrid[2]), planet, monotonicMs, grpcSpeedMps, grpcAgeMs, qtState, gCurrent, out stabilizedWorldPosM, out ocrVelocityMps, out ocrSpeedMps);
        }
    }
}

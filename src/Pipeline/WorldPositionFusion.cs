using System;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;

namespace Apsil.Agent.Pipeline
{
    internal sealed class WorldPositionFusion
    {
        private readonly PhysicsOutlierFilter _outlierFilter;
        private readonly PhysicsOutlierFilter _solarOutlierFilter;
        private string _lastPlanetFrame;
        private double _lastPlanetFrameMonoMs;
        private bool _hasLastEmitted;
        private string _lastEmittedWorldFrame;
        private Vec3 _lastEmittedWorldPos;
        private Vec3 _lastEmittedSolarPos;
        private Vec3 _lastEmittedOcrVel;
        private double? _lastEmittedOcrSpd;
        private double? _prevAltitudeM;
        private double _prevAltitudeMonoMs = -1.0;
        private double _prevAcceptedPosMonoMs = -1.0;

        public WorldPositionFusion(double maxSpeedMismatchRatio)
        {
            _outlierFilter = new PhysicsOutlierFilter(maxSpeedMismatchRatio);
            _solarOutlierFilter = new PhysicsOutlierFilter(maxSpeedMismatchRatio);
        }

        public void Reset()
        {
            _outlierFilter.Reset();
            _solarOutlierFilter.Reset();
            _lastPlanetFrame = null;
            _lastPlanetFrameMonoMs = 0.0;
            _hasLastEmitted = false;
            _lastEmittedWorldFrame = null;
            _lastEmittedWorldPos = null;
            _lastEmittedSolarPos = null;
            _lastEmittedOcrVel = null;
            _lastEmittedOcrSpd = null;
            _prevAltitudeM = null;
            _prevAltitudeMonoMs = -1.0;
            _prevAcceptedPosMonoMs = -1.0;
        }

        public bool ApplyWorldPosition(
            UnifiedTelemetryFrame frame,
            DisplayInfoSnapshot ocr,
            bool grpcConnected,
            double? grpcSpeedMps,
            double? grpcAgeMs,
            string qtState,
            double monotonicMs,
            IAdaptiveOcrEngine adaptiveOcr)
        {
            // Preserve previous baseline timestamp on true pixel-duplicate frames so next real frame computes speed over true dt.
            if (ocr != null && ocr.IsDuplicatePixelFrame && _hasLastEmitted)
            {
                frame.Location.WorldFrame = _lastEmittedWorldFrame ?? frame.Location.WorldFrame;
                frame.SourceStatus.OcrOutlierRejected = false;
                frame.Location.WorldPosM = _lastEmittedWorldPos != null ? _lastEmittedWorldPos.Clone() : null;
                frame.Location.WorldPosRawM = null;
                frame.Location.SolarPosM = _lastEmittedSolarPos != null ? _lastEmittedSolarPos.Clone() : null;
                frame.Movement.OcrVelocityMps = _lastEmittedOcrVel != null ? _lastEmittedOcrVel.Clone() : null;
                frame.Movement.OcrSpeedMps = _lastEmittedOcrSpd;
                return true;
            }
            bool primaryIsSolarOrRoot = string.Equals(ocr.WorldFrame, "SOLAR_SYSTEM", StringComparison.Ordinal) ||
                                        string.Equals(ocr.WorldFrame, "ROOT", StringComparison.Ordinal);

            string filterPlanet = ResolveFilterPlanetKey(frame, ocr, primaryIsSolarOrRoot);

            double? altDropRateMps = ComputeAltitudeDescentRate(ocr != null ? ocr.AltitudeM : null, monotonicMs);
            bool isOnFootOutsideShip = IsOnFootOrEvaOutsideShip(
                grpcConnected, grpcSpeedMps, frame.Actor.Locomotion, frame.Location.ShipZone, frame.Vehicle.ClassName);
            double? outsideSpeedGate;
            double? outsideGGate;
            ComputeOutsideShipGates(
                isOnFootOutsideShip, frame.Actor.Locomotion, frame.Movement.VerticalSpeedMps, altDropRateMps,
                out outsideSpeedGate, out outsideGGate);
            double? filterSpeedMps = grpcSpeedMps.HasValue ? grpcSpeedMps : outsideSpeedGate;
            double? filterGCurrent = frame.Movement.GCurrent.HasValue ? frame.Movement.GCurrent : outsideGGate;

            bool holdPlanetBlip = primaryIsSolarOrRoot &&
                                  ShouldHoldPlanetFrameOnBlip(
                                      _lastPlanetFrame,
                                      _lastPlanetFrameMonoMs,
                                      monotonicMs,
                                      ocr.WorldFrame,
                                      ocr.Planet,
                                      ocr.RadiusM,
                                      qtState);

            bool outlierRejected;
            Vec3 stabilizedPos;
            Vec3 ocrVelocity;
            double? ocrSpeed;

            if (primaryIsSolarOrRoot)
            {
                // Route temporary SOLAR_SYSTEM/ROOT frames through _solarOutlierFilter so the planet baseline stays intact
                _solarOutlierFilter.Apply(
                    ocr.WorldFrame,
                    ocr.WorldPosM,
                    null,
                    monotonicMs,
                    filterSpeedMps,
                    grpcAgeMs,
                    qtState,
                    filterGCurrent,
                    out outlierRejected,
                    out stabilizedPos,
                    out ocrVelocity,
                    out ocrSpeed);

                if (!holdPlanetBlip && !outlierRejected && stabilizedPos != null)
                {
                    Vec3 syncPos, syncVel;
                    double? syncSpd;
                    _outlierFilter.TryAcceptAlternate(
                        "PLANET_COARSE",
                        stabilizedPos,
                        null,
                        monotonicMs,
                        filterSpeedMps,
                        grpcAgeMs,
                        qtState,
                        filterGCurrent,
                        out syncPos,
                        out syncVel,
                        out syncSpd);
                }
            }
            else
            {
                _outlierFilter.Apply(
                    ocr.WorldFrame,
                    ocr.WorldPosM,
                    filterPlanet,
                    monotonicMs,
                    filterSpeedMps,
                    grpcAgeMs,
                    qtState,
                    filterGCurrent,
                    out outlierRejected,
                    out stabilizedPos,
                    out ocrVelocity,
                    out ocrSpeed);
            }

            string effectiveWorldFrame = ocr.WorldFrame;
            if (!primaryIsSolarOrRoot && outlierRejected)
            {
                TryRepairFromAlternates(
                    frame,
                    ocr,
                    filterPlanet,
                    monotonicMs,
                    filterSpeedMps,
                    grpcAgeMs,
                    qtState,
                    filterGCurrent,
                    ref effectiveWorldFrame,
                    ref outlierRejected,
                    ref stabilizedPos,
                    ref ocrVelocity,
                    ref ocrSpeed);
            }

            if (holdPlanetBlip)
            {
                frame.Location.WorldFrame = _lastPlanetFrame;
                frame.SourceStatus.OcrOutlierRejected = false;
                frame.Location.WorldPosM = null;
                frame.Location.WorldPosRawM = null;
                frame.Location.SolarPosM = stabilizedPos != null ? stabilizedPos.Clone() : null;
                frame.Movement.OcrVelocityMps = null;
                frame.Movement.OcrSpeedMps = null;
                return false;
            }

            frame.SourceStatus.OcrOutlierRejected = outlierRejected;
            frame.Location.WorldPosM = stabilizedPos;
            bool worldPosModified = ocr.WorldPosM != null && (stabilizedPos == null || !Vec3BitEqual(ocr.WorldPosM, stabilizedPos));
            frame.Location.WorldPosRawM = ((outlierRejected || worldPosModified) && ocr.WorldPosM != null) ? ocr.WorldPosM.Clone() : null;
            frame.Location.SolarPosM = primaryIsSolarOrRoot
                ? (stabilizedPos != null ? stabilizedPos.Clone() : null)
                : FilterSolarPos(ocr, monotonicMs, grpcSpeedMps, grpcAgeMs, qtState, frame.Movement.GCurrent);
            frame.Movement.OcrVelocityMps = ocrVelocity;
            frame.Movement.OcrSpeedMps = ocrSpeed;

            if (stabilizedPos != null && !outlierRejected)
            {
                if (!primaryIsSolarOrRoot &&
                    (string.Equals(effectiveWorldFrame, "PLANET_FIXED", StringComparison.Ordinal) ||
                     string.Equals(effectiveWorldFrame, "PLANET_COARSE", StringComparison.Ordinal)))
                {
                    _lastPlanetFrame = effectiveWorldFrame;
                    _lastPlanetFrameMonoMs = monotonicMs;
                }
                _hasLastEmitted = true;
                _lastEmittedWorldFrame = frame.Location.WorldFrame;
                _lastEmittedWorldPos = stabilizedPos.Clone();
                _lastEmittedSolarPos = frame.Location.SolarPosM != null ? frame.Location.SolarPosM.Clone() : null;
                _lastEmittedOcrVel = frame.Movement.OcrVelocityMps != null ? frame.Movement.OcrVelocityMps.Clone() : null;
                _lastEmittedOcrSpd = frame.Movement.OcrSpeedMps;
                if (adaptiveOcr != null)
                {
                    double priorMs = _prevAcceptedPosMonoMs >= 0.0 ? _prevAcceptedPosMonoMs : monotonicMs;
                    adaptiveOcr.UpdatePhysicalPrior(
                        effectiveWorldFrame,
                        stabilizedPos,
                        ocrVelocity,
                        priorMs,
                        frame.Location.SolarPosM,
                        monotonicMs);
                }
                _prevAcceptedPosMonoMs = monotonicMs;
                return true;
            }

            return false;
        }

        private static string ResolveFilterPlanetKey(UnifiedTelemetryFrame frame, DisplayInfoSnapshot ocr, bool primaryIsSolarOrRoot)
        {
            if (primaryIsSolarOrRoot) return null;
            string filterPlanet = ocr.Planet;
            if (frame.Location.Hierarchy != null && frame.Location.Hierarchy.Count >= 2)
            {
                int take = Math.Min(3, frame.Location.Hierarchy.Count);
                string[] parts = new string[take];
                for (int h = 0; h < take; h++)
                {
                    parts[h] = frame.Location.Hierarchy[h] ?? string.Empty;
                }
                string grpcPlanetKey = string.Join("/", parts);
                if (!string.IsNullOrEmpty(grpcPlanetKey))
                {
                    filterPlanet = grpcPlanetKey;
                }
            }
            return filterPlanet;
        }

        private void TryRepairFromAlternates(
            UnifiedTelemetryFrame frame,
            DisplayInfoSnapshot ocr,
            string filterPlanet,
            double monotonicMs,
            double? filterSpeedMps,
            double? grpcAgeMs,
            string qtState,
            double? filterGCurrent,
            ref string effectiveWorldFrame,
            ref bool outlierRejected,
            ref Vec3 stabilizedPos,
            ref Vec3 ocrVelocity,
            ref double? ocrSpeed)
        {
            Vec3 altPos, altVel;
            double? altSpeed;

            if (string.Equals(ocr.WorldFrame, "PLANET_FIXED", StringComparison.Ordinal))
            {
                if (ocr.PlanetCoarsePosM != null &&
                    _outlierFilter.TryRepairAxesFromAlternate("PLANET_FIXED", ocr.WorldPosM, ocr.PlanetCoarsePosM, filterPlanet, monotonicMs, filterSpeedMps, grpcAgeMs, qtState, filterGCurrent, out altPos, out altVel, out altSpeed))
                {
                    AcceptAlternate(frame, "PLANET_FIXED", altPos, altVel, altSpeed, ref effectiveWorldFrame, ref outlierRejected, ref stabilizedPos, ref ocrVelocity, ref ocrSpeed);
                }
                else if (ocr.SolarPosM != null &&
                    _outlierFilter.TryRepairAxesFromAlternate("PLANET_FIXED", ocr.WorldPosM, ocr.SolarPosM, filterPlanet, monotonicMs, filterSpeedMps, grpcAgeMs, qtState, filterGCurrent, out altPos, out altVel, out altSpeed))
                {
                    AcceptAlternate(frame, "PLANET_FIXED", altPos, altVel, altSpeed, ref effectiveWorldFrame, ref outlierRejected, ref stabilizedPos, ref ocrVelocity, ref ocrSpeed);
                }
                else if (ocr.PlanetCoarsePosM != null &&
                    _outlierFilter.TryAcceptAlternate("PLANET_COARSE", ocr.PlanetCoarsePosM, filterPlanet, monotonicMs, filterSpeedMps, grpcAgeMs, qtState, filterGCurrent, out altPos, out altVel, out altSpeed))
                {
                    AcceptAlternate(frame, "PLANET_COARSE", altPos, altVel, altSpeed, ref effectiveWorldFrame, ref outlierRejected, ref stabilizedPos, ref ocrVelocity, ref ocrSpeed);
                }
                else if (ocr.SolarPosM != null &&
                    _outlierFilter.TryAcceptAlternate("PLANET_COARSE", ocr.SolarPosM, filterPlanet, monotonicMs, filterSpeedMps, grpcAgeMs, qtState, filterGCurrent, out altPos, out altVel, out altSpeed))
                {
                    AcceptAlternate(frame, "PLANET_COARSE", altPos, altVel, altSpeed, ref effectiveWorldFrame, ref outlierRejected, ref stabilizedPos, ref ocrVelocity, ref ocrSpeed);
                }
            }
            else if (string.Equals(ocr.WorldFrame, "PLANET_COARSE", StringComparison.Ordinal) && ocr.SolarPosM != null)
            {
                if (_outlierFilter.TryAcceptAlternate("PLANET_COARSE", ocr.SolarPosM, filterPlanet, monotonicMs, filterSpeedMps, grpcAgeMs, qtState, filterGCurrent, out altPos, out altVel, out altSpeed) ||
                    _outlierFilter.TryRepairAxesFromAlternate("PLANET_COARSE", ocr.WorldPosM, ocr.SolarPosM, filterPlanet, monotonicMs, filterSpeedMps, grpcAgeMs, qtState, filterGCurrent, out altPos, out altVel, out altSpeed))
                {
                    AcceptAlternate(frame, "PLANET_COARSE", altPos, altVel, altSpeed, ref effectiveWorldFrame, ref outlierRejected, ref stabilizedPos, ref ocrVelocity, ref ocrSpeed);
                }
            }

            if (outlierRejected && ocr.WorldPosM != null)
            {
                Vec3 kinPos, kinVel;
                double? kinSpeed;
                if (_outlierFilter.TryRepairSingleAxisKinematic(effectiveWorldFrame, ocr.WorldPosM, filterPlanet, monotonicMs, filterSpeedMps, grpcAgeMs, qtState, filterGCurrent, out kinPos, out kinVel, out kinSpeed))
                {
                    outlierRejected = false;
                    stabilizedPos = kinPos;
                    ocrVelocity = kinVel;
                    ocrSpeed = kinSpeed;
                }
            }
        }

        private static void AcceptAlternate(
            UnifiedTelemetryFrame frame,
            string worldFrame,
            Vec3 altPos,
            Vec3 altVel,
            double? altSpeed,
            ref string effectiveWorldFrame,
            ref bool outlierRejected,
            ref Vec3 stabilizedPos,
            ref Vec3 ocrVelocity,
            ref double? ocrSpeed)
        {
            outlierRejected = false;
            effectiveWorldFrame = worldFrame;
            frame.Location.WorldFrame = worldFrame;
            stabilizedPos = altPos;
            ocrVelocity = altVel;
            ocrSpeed = altSpeed;
        }

        private Vec3 FilterSolarPos(
            DisplayInfoSnapshot ocr,
            double monotonicMs,
            double? grpcSpeedMps,
            double? grpcAgeMs,
            string qtState,
            double? gCurrent)
        {
            if (ocr == null || ocr.SolarPosM == null) return null;
            bool solarRejected;
            Vec3 stabilizedSolarPos, solarVel;
            double? solarSpd;
            _solarOutlierFilter.Apply(
                "SOLAR_SYSTEM",
                ocr.SolarPosM,
                null,
                monotonicMs,
                grpcSpeedMps,
                grpcAgeMs,
                qtState,
                gCurrent,
                out solarRejected,
                out stabilizedSolarPos,
                out solarVel,
                out solarSpd);
            return stabilizedSolarPos;
        }

        private static bool Vec3BitEqual(Vec3 a, Vec3 b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;
            return BitConverter.DoubleToInt64Bits(a.X) == BitConverter.DoubleToInt64Bits(b.X) &&
                   BitConverter.DoubleToInt64Bits(a.Y) == BitConverter.DoubleToInt64Bits(b.Y) &&
                   BitConverter.DoubleToInt64Bits(a.Z) == BitConverter.DoubleToInt64Bits(b.Z);
        }

        private double? ComputeAltitudeDescentRate(double? curAltM, double monotonicMs)
        {
            double? rate = null;
            if (curAltM.HasValue && !double.IsNaN(curAltM.Value) && !double.IsInfinity(curAltM.Value))
            {
                if (_prevAltitudeM.HasValue && _prevAltitudeMonoMs >= 0.0 && monotonicMs > _prevAltitudeMonoMs)
                {
                    double dt = (monotonicMs - _prevAltitudeMonoMs) / 1000.0;
                    if (dt >= 0.02 && dt <= 2.0)
                    {
                        double drop = _prevAltitudeM.Value - curAltM.Value;
                        if (drop > 0.0 && drop < 500.0)
                        {
                            rate = drop / dt;
                        }
                    }
                }
                _prevAltitudeM = curAltM.Value;
                _prevAltitudeMonoMs = monotonicMs;
            }
            return rate;
        }

        internal static bool IsOnFootOrEvaOutsideShip(
            bool grpcConnected,
            double? grpcSpeedMps,
            string locomotion,
            string shipZone,
            string vehicleClassName)
        {
            if (!grpcConnected || grpcSpeedMps.HasValue) return false;
            if (!string.IsNullOrEmpty(shipZone) || !string.IsNullOrEmpty(vehicleClassName)) return false;
            if (string.IsNullOrWhiteSpace(locomotion)) return false;
            if (locomotion.IndexOf("SEATED", StringComparison.OrdinalIgnoreCase) >= 0 ||
                locomotion.IndexOf("PILOT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                locomotion.IndexOf("TURRET", StringComparison.OrdinalIgnoreCase) >= 0 ||
                locomotion.IndexOf("NONE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                locomotion.IndexOf("UNSPECIFIED", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }
            return locomotion.IndexOf("ON_FOOT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   locomotion.IndexOf("EVA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   locomotion.IndexOf("ZERO_G", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   locomotion.IndexOf("FALL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   locomotion.IndexOf("CROUCH", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   locomotion.IndexOf("PRONE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   locomotion.IndexOf("CLIMB", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   locomotion.IndexOf("SWIM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   locomotion.IndexOf("DOWNED", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static void ComputeOutsideShipGates(
            bool isOutsideShip,
            string locomotion,
            double? verticalSpeedMps,
            double? altitudeDropRateMps,
            out double? maxSpeedMps,
            out double? gCurrent)
        {
            maxSpeedMps = null;
            gCurrent = null;
            if (!isOutsideShip) return;

            bool isEva = !string.IsNullOrEmpty(locomotion) &&
                         (locomotion.IndexOf("EVA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          locomotion.IndexOf("ZERO_G", StringComparison.OrdinalIgnoreCase) >= 0);
            bool isFallLoco = !string.IsNullOrEmpty(locomotion) &&
                              locomotion.IndexOf("FALL", StringComparison.OrdinalIgnoreCase) >= 0;

            double observedVert = 0.0;
            if (verticalSpeedMps.HasValue && !double.IsNaN(verticalSpeedMps.Value) && !double.IsInfinity(verticalSpeedMps.Value))
            {
                observedVert = Math.Max(observedVert, Math.Abs(verticalSpeedMps.Value));
            }
            if (altitudeDropRateMps.HasValue && !double.IsNaN(altitudeDropRateMps.Value) && !double.IsInfinity(altitudeDropRateMps.Value))
            {
                observedVert = Math.Max(observedVert, altitudeDropRateMps.Value);
            }

            if (isEva)
            {
                maxSpeedMps = Math.Min(150.0, Math.Max(40.0, observedVert * 1.35));
                gCurrent = 3.5;
            }
            else if (isFallLoco || observedVert > 15.0)
            {
                maxSpeedMps = Math.Min(150.0, Math.Max(45.0, observedVert * 1.35));
                gCurrent = 3.5;
            }
            else
            {
                maxSpeedMps = 15.0;
                gCurrent = 2.5;
            }
        }

        public static bool ShouldHoldPlanetFrameOnBlip(
            string lastPlanetFrame,
            double lastPlanetFrameMonoMs,
            double monotonicMs,
            string ocrWorldFrame,
            string ocrPlanet,
            double? ocrRadiusM,
            string qtState)
        {
            bool isLastPlanet = string.Equals(lastPlanetFrame, "PLANET_FIXED", StringComparison.Ordinal) ||
                                string.Equals(lastPlanetFrame, "PLANET_COARSE", StringComparison.Ordinal);
            if (!isLastPlanet) return false;
            if (lastPlanetFrameMonoMs <= 0.0 || monotonicMs < lastPlanetFrameMonoMs) return false;
            if ((monotonicMs - lastPlanetFrameMonoMs) > 450.0) return false;

            bool isOcrSolarOrRoot = string.Equals(ocrWorldFrame, "ROOT", StringComparison.Ordinal) ||
                                    string.Equals(ocrWorldFrame, "SOLAR_SYSTEM", StringComparison.Ordinal);
            if (!isOcrSolarOrRoot) return false;
            if (string.IsNullOrEmpty(ocrPlanet) ||
                ocrPlanet.IndexOf("No Current Planet", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }
            if (ocrRadiusM.HasValue && ocrRadiusM.Value <= 1000.0) return false;

            if (!string.IsNullOrEmpty(qtState) &&
                (qtState.IndexOf("TRAVELING", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 qtState.IndexOf("TRAVEL_ACTIVE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 qtState.IndexOf("IN_QUANTUM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 qtState.IndexOf("JUMP", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return false;
            }
            return true;
        }
    }
}

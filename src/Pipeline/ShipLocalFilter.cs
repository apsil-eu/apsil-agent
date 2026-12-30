using System;
using System.Collections.Generic;
using Apsil.Agent.Common;

namespace Apsil.Agent.Pipeline
{
    public sealed class ShipLocalFilter
    {
        private const double MaxShipLocalSpeedMps = 30.0;
        private const double MaxShipLocalScaleMeters = 500.0;
        private const int ShipLocalResyncAfterRejections = 5;

        private bool _hasLastShipLocal;
        private Vec3 _lastShipLocalPos;
        private double _lastShipLocalMonoMs;
        private string _lastShipEntityId;
        private int _shipLocalConfirmCount;
        private string _lastLocomotion;
        private string _lastSeatName;
        private double _seatEntryGraceUntilMs;
        private Vec3 _seatedStableCandidate;
        private int _seatedStableCount;
        private int _shipLocalConsecutiveRejections;
        private bool _hasPendingShipCandidate;
        private string _pendingShipEntityId;
        private Vec3 _pendingShipLocalPos;
        private double _pendingShipLocalMonoMs;
        private readonly Dictionary<string, string> _bestShipZoneByEntity = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _bestOcrShipZoneByEntity = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _clientIdCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private string _lockedClientId;

        public string LockedClientId { get { return _lockedClientId; } }

        public void Reset()
        {
            _hasLastShipLocal = false;
            _lastShipLocalPos = null;
            _lastShipLocalMonoMs = 0.0;
            _lastShipEntityId = null;
            _shipLocalConfirmCount = 0;
            _lastLocomotion = null;
            _lastSeatName = null;
            _seatEntryGraceUntilMs = 0.0;
            _seatedStableCandidate = null;
            _seatedStableCount = 0;
            _shipLocalConsecutiveRejections = 0;
            ClearPendingShipCandidate();
            _bestShipZoneByEntity.Clear();
            _bestOcrShipZoneByEntity.Clear();
            _clientIdCounts.Clear();
            _lockedClientId = null;
        }

        public string StabilizeClientId(string rawClientId)
        {
            if (string.IsNullOrEmpty(rawClientId)) return _lockedClientId;
            if (!string.IsNullOrEmpty(_lockedClientId)) return _lockedClientId;
            if (rawClientId.Length >= 8)
            {
                int count;
                _clientIdCounts.TryGetValue(rawClientId, out count);
                _clientIdCounts[rawClientId] = ++count;
                if (count >= 3) _lockedClientId = rawClientId;
            }
            return rawClientId;
        }

        public string StabilizeShipZone(string rawShipZone, string grpcVehicleClassName)
        {
            string unusedOcr;
            return StabilizeShipZone(rawShipZone, grpcVehicleClassName, out unusedOcr);
        }

        public string StabilizeShipZone(string rawShipZone, string grpcVehicleClassName, out string ocrOnlyShipZone)
        {
            ocrOnlyShipZone = null;
            if (string.IsNullOrEmpty(rawShipZone)) return null;
            string entityId = ExtractTrailingEntityId(rawShipZone);

            // Pure OCR stabilization cache: never enriched or overwritten by gRPC Vehicle.ClassName.
            string pureOcr = StabilizePureOcrShipZone(rawShipZone, entityId);
            ocrOnlyShipZone = pureOcr;

            if (!string.IsNullOrEmpty(entityId) && !string.IsNullOrEmpty(grpcVehicleClassName))
            {
                string canonical = grpcVehicleClassName + "_" + entityId;
                _bestShipZoneByEntity[entityId] = canonical;
                return canonical;
            }

            if (!string.IsNullOrEmpty(entityId))
            {
                string existing;
                if (_bestShipZoneByEntity.TryGetValue(entityId, out existing))
                {
                    bool curClean = IsCleanAsciiZoneName(rawShipZone);
                    bool existingClean = IsCleanAsciiZoneName(existing);
                    if (!existingClean && curClean) { _bestShipZoneByEntity[entityId] = rawShipZone; return rawShipZone; }
                    if (existingClean && !curClean) return existing;
                    if (existing.IndexOf('_') >= 0 && rawShipZone.IndexOf('_') < 0) return existing;
                    if (curClean && existingClean && rawShipZone.Length > existing.Length)
                    {
                        _bestShipZoneByEntity[entityId] = rawShipZone;
                        return rawShipZone;
                    }
                    return existing;
                }
                _bestShipZoneByEntity[entityId] = pureOcr;
            }

            return pureOcr;
        }

        private string StabilizePureOcrShipZone(string rawShipZone, string entityId)
        {
            if (string.IsNullOrEmpty(entityId)) return rawShipZone;
            bool curClean = IsCleanAsciiZoneName(rawShipZone);
            string existing;
            if (_bestOcrShipZoneByEntity.TryGetValue(entityId, out existing))
            {
                bool existingClean = IsCleanAsciiZoneName(existing);
                if (!existingClean && curClean) { _bestOcrShipZoneByEntity[entityId] = rawShipZone; return rawShipZone; }
                if (existingClean && !curClean) return existing;
                if (existing.IndexOf('_') >= 0 && rawShipZone.IndexOf('_') < 0) return existing;
                if (curClean && existingClean && rawShipZone.Length > existing.Length)
                {
                    _bestOcrShipZoneByEntity[entityId] = rawShipZone;
                    return rawShipZone;
                }
                return existing;
            }
            _bestOcrShipZoneByEntity[entityId] = rawShipZone;
            return rawShipZone;
        }

        public void UpdateSeatContext(string locomotion, string seatName, IList<string> events, double monotonicMs)
        {
            bool wasSeated = string.Equals(_lastLocomotion, "ACTOR_LOCOMOTION_STATE_SEATED", StringComparison.Ordinal);
            bool nowSeated = string.Equals(locomotion, "ACTOR_LOCOMOTION_STATE_SEATED", StringComparison.Ordinal);
            bool enterSeatEvent = events != null && events.Contains("GAME_EVENT_TYPE_ACTOR_ENTER_SEAT");
            bool transitionToSeated = !string.IsNullOrEmpty(_lastLocomotion) && !wasSeated && nowSeated;
            bool seatChanged = nowSeated && !string.IsNullOrEmpty(_lastSeatName) && !string.IsNullOrEmpty(seatName) &&
                               !string.Equals(_lastSeatName, seatName, StringComparison.Ordinal);
            if (enterSeatEvent || transitionToSeated || seatChanged)
            {
                _seatEntryGraceUntilMs = monotonicMs + 2000.0;
                _seatedStableCandidate = null;
                _seatedStableCount = 0;
            }
            _lastLocomotion = locomotion;
            if (!string.IsNullOrEmpty(seatName)) _lastSeatName = seatName;
            else if (!nowSeated) _lastSeatName = null;
        }

        public Vec3 FilterShipLocalPos(
            Vec3 rawPos,
            string stabilizedShipZone,
            string locomotion,
            double monotonicMs,
            out bool shipLocalRejected,
            out Vec3 prevPos,
            out double prevMonoMs)
        {
            prevPos = null;
            prevMonoMs = 0.0;

            if (rawPos == null) { shipLocalRejected = false; return null; }

            if (double.IsNaN(rawPos.X) || double.IsInfinity(rawPos.X) ||
                double.IsNaN(rawPos.Y) || double.IsInfinity(rawPos.Y) ||
                double.IsNaN(rawPos.Z) || double.IsInfinity(rawPos.Z) ||
                Math.Max(Math.Abs(rawPos.X), Math.Max(Math.Abs(rawPos.Y), Math.Abs(rawPos.Z))) > MaxShipLocalScaleMeters)
            {
                shipLocalRejected = true;
                return (_hasLastShipLocal && _lastShipLocalPos != null) ? _lastShipLocalPos.Clone() : null;
            }

            string entityId = ExtractTrailingEntityId(stabilizedShipZone);

            if (!_hasLastShipLocal)
            {
                AcceptBaseline(rawPos, entityId, monotonicMs, 1);
                shipLocalRejected = false;
                return rawPos.Clone();
            }

            double dt = (monotonicMs - _lastShipLocalMonoMs) / 1000.0;
            bool sameEntity = IsSameShipEntity(_lastShipEntityId, entityId, dt);

            if (dt <= 0.0)
            {
                if (!sameEntity) { shipLocalRejected = true; return _lastShipLocalPos.Clone(); }
                _lastShipLocalPos = rawPos.Clone();
                _lastShipLocalMonoMs = monotonicMs;
                if (string.IsNullOrEmpty(_lastShipEntityId) && !string.IsNullOrEmpty(entityId)) _lastShipEntityId = entityId;
                _shipLocalConsecutiveRejections = 0;
                ClearPendingShipCandidate();
                shipLocalRejected = false;
                return rawPos.Clone();
            }

            bool isSeated = string.Equals(locomotion, "ACTOR_LOCOMOTION_STATE_SEATED", StringComparison.Ordinal);
            double maxStep = MaxShipLocalSpeedMps * dt + 1.5;
            if (isSeated && maxStep > 3.5) maxStep = 3.5;

            double dist = Distance(rawPos, _lastShipLocalPos);

            if (!sameEntity)
            {
                if (dist <= maxStep || ConfirmPendingEntitySwitch(rawPos, entityId, monotonicMs))
                {
                    _lastShipLocalPos = rawPos.Clone();
                    _lastShipLocalMonoMs = monotonicMs;
                    _lastShipEntityId = entityId;
                    _shipLocalConsecutiveRejections = 0;
                    ClearPendingShipCandidate();
                    shipLocalRejected = false;
                    return rawPos.Clone();
                }

                _hasPendingShipCandidate = true;
                _pendingShipEntityId = entityId;
                _pendingShipLocalPos = rawPos.Clone();
                _pendingShipLocalMonoMs = monotonicMs;
                shipLocalRejected = true;
                return _lastShipLocalPos.Clone();
            }

            ClearPendingShipCandidate();

            Vec3 acceptedPos = null;
            if (dist <= maxStep) acceptedPos = rawPos.Clone();
            else
            {
                Vec3 repaired;
                if (TryRepairShipLocalSignFlip(_lastShipLocalPos, rawPos, maxStep, out repaired)) acceptedPos = repaired;
            }

            if (acceptedPos != null)
            {
                prevPos = _lastShipLocalPos.Clone();
                prevMonoMs = _lastShipLocalMonoMs;
                _lastShipLocalPos = acceptedPos.Clone();
                _lastShipLocalMonoMs = monotonicMs;
                if (string.IsNullOrEmpty(_lastShipEntityId) && !string.IsNullOrEmpty(entityId)) _lastShipEntityId = entityId;
                _shipLocalConfirmCount++;
                _seatedStableCandidate = null;
                _seatedStableCount = 0;
                _shipLocalConsecutiveRejections = 0;
                shipLocalRejected = false;
                return acceptedPos;
            }

            Vec3 held = _lastShipLocalPos.Clone();
            if (!(isSeated && dist > 3.5))
            {
                _shipLocalConsecutiveRejections++;
                if (_shipLocalConsecutiveRejections >= ShipLocalResyncAfterRejections)
                {
                    _hasLastShipLocal = false;
                    _shipLocalConfirmCount = 0;
                    _shipLocalConsecutiveRejections = 0;
                }
            }
            else if (TryConfirmSeatedResync(rawPos, entityId, monotonicMs, out prevPos, out prevMonoMs))
            {
                shipLocalRejected = false;
                return rawPos.Clone();
            }

            shipLocalRejected = true;
            return held;
        }

        private void AcceptBaseline(Vec3 rawPos, string entityId, double monotonicMs, int confirmCount)
        {
            _hasLastShipLocal = true;
            _lastShipLocalPos = rawPos.Clone();
            _lastShipLocalMonoMs = monotonicMs;
            _lastShipEntityId = entityId;
            _shipLocalConfirmCount = confirmCount;
            _seatedStableCandidate = null;
            _seatedStableCount = 0;
            _shipLocalConsecutiveRejections = 0;
            ClearPendingShipCandidate();
        }

        private bool ConfirmPendingEntitySwitch(Vec3 rawPos, string entityId, double monotonicMs)
        {
            if (!_hasPendingShipCandidate) return false;
            double dtPending = (monotonicMs - _pendingShipLocalMonoMs) / 1000.0;
            bool samePendingEntity = !string.IsNullOrEmpty(_pendingShipEntityId) &&
                                     !string.IsNullOrEmpty(entityId) &&
                                     IsSameShipEntity(_pendingShipEntityId, entityId, dtPending);
            if (!samePendingEntity || dtPending <= 0.0 || dtPending > 3.0) return false;
            return Distance(rawPos, _pendingShipLocalPos) <= MaxShipLocalSpeedMps * dtPending + 1.5;
        }

        private bool TryConfirmSeatedResync(Vec3 rawPos, string entityId, double monotonicMs, out Vec3 prevPos, out double prevMonoMs)
        {
            prevPos = null;
            prevMonoMs = 0.0;
            bool plausibleSeatCoord = Math.Abs(rawPos.X) <= 25.0 && Math.Abs(rawPos.Y) <= 150.0 && Math.Abs(rawPos.Z) <= 40.0;
            if (!plausibleSeatCoord) return false;

            if (_seatedStableCandidate != null && Distance(rawPos, _seatedStableCandidate) <= 0.25)
            {
                _seatedStableCount++;
            }
            else
            {
                _seatedStableCandidate = rawPos.Clone();
                _seatedStableCount = 1;
            }

            bool inGrace = monotonicMs <= _seatEntryGraceUntilMs;
            if ((inGrace && _seatedStableCount >= 2) || (_shipLocalConfirmCount == 1 && _seatedStableCount >= 5))
            {
                prevPos = _lastShipLocalPos.Clone();
                prevMonoMs = _lastShipLocalMonoMs;
                AcceptBaseline(rawPos, entityId, monotonicMs, _seatedStableCount);
                return true;
            }
            return false;
        }

        private void ClearPendingShipCandidate()
        {
            _hasPendingShipCandidate = false;
            _pendingShipEntityId = null;
            _pendingShipLocalPos = null;
            _pendingShipLocalMonoMs = 0.0;
        }

        public static void UpdateShipLocalVelocityFallback(
            UnifiedTelemetryFrame frame,
            double monotonicMs,
            bool shipLocalRejected,
            Vec3 prevPos,
            double prevMonoMs)
        {
            if (shipLocalRejected || prevPos == null) return;
            Vec3 curPos = frame.Location.ShipLocalPosM;
            if (curPos == null ||
                double.IsNaN(curPos.X) || double.IsInfinity(curPos.X) ||
                double.IsNaN(curPos.Y) || double.IsInfinity(curPos.Y) ||
                double.IsNaN(curPos.Z) || double.IsInfinity(curPos.Z))
            {
                return;
            }
            double dt = (monotonicMs - prevMonoMs) / 1000.0;
            if (dt < 0.002 || dt > 2.0) return;

            double dx = curPos.X - prevPos.X;
            double dy = curPos.Y - prevPos.Y;
            double dz = curPos.Z - prevPos.Z;
            double speed = Math.Sqrt(dx * dx + dy * dy + dz * dz) / dt;
            if (speed > MaxShipLocalSpeedMps) return;

            bool allowShipLocalSpeed =
                string.Equals(frame.Actor.Locomotion, "ACTOR_LOCOMOTION_STATE_ON_FOOT", StringComparison.Ordinal) ||
                (string.IsNullOrEmpty(frame.Actor.Locomotion) && !frame.Movement.GrpcSpeedMps.HasValue);

            if (allowShipLocalSpeed && !frame.Movement.OcrSpeedMps.HasValue)
            {
                frame.Movement.OcrVelocityMps = new Vec3(dx / dt, dy / dt, dz / dt);
                frame.Movement.OcrSpeedMps = speed;
            }
        }

        private static double Distance(Vec3 a, Vec3 b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            double dz = a.Z - b.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static bool IsSameShipEntity(string lastEntityId, string curEntityId, double dtSeconds)
        {
            if (string.Equals(lastEntityId ?? string.Empty, curEntityId ?? string.Empty, StringComparison.Ordinal)) return true;
            if (string.IsNullOrEmpty(lastEntityId)) return false;
            if (string.IsNullOrEmpty(curEntityId)) return dtSeconds >= 0.0 && dtSeconds <= 3.0;
            if (curEntityId.Length == lastEntityId.Length && curEntityId.Length >= 10)
            {
                int diff = 0;
                for (int i = 0; i < curEntityId.Length; i++)
                {
                    if (curEntityId[i] != lastEntityId[i] && ++diff > 4) return false;
                }
                return true;
            }
            return false;
        }

        private static bool TryRepairShipLocalSignFlip(Vec3 prev, Vec3 cur, double maxStep, out Vec3 repaired)
        {
            repaired = null;
            if (prev == null || cur == null) return false;
            double bestDist = double.MaxValue;
            Vec3 bestCandidate = null;
            for (int axis = 0; axis < 3; axis++)
            {
                double prevAxis = axis == 0 ? prev.X : (axis == 1 ? prev.Y : prev.Z);
                double curAxis = axis == 0 ? cur.X : (axis == 1 ? cur.Y : cur.Z);
                if (prevAxis * curAxis >= 0.0 || Math.Abs(prevAxis) < 1.0) continue;
                Vec3 cand = new Vec3(axis == 0 ? -cur.X : cur.X, axis == 1 ? -cur.Y : cur.Y, axis == 2 ? -cur.Z : cur.Z);
                double d = Distance(cand, prev);
                if (d <= maxStep && d < bestDist)
                {
                    bestDist = d;
                    bestCandidate = cand;
                }
            }
            if (bestCandidate != null)
            {
                repaired = bestCandidate;
                return true;
            }
            return false;
        }

        private static string ExtractTrailingEntityId(string shipZone)
        {
            if (string.IsNullOrEmpty(shipZone)) return null;
            int end = shipZone.Length - 1;
            while (end >= 0 && !char.IsDigit(shipZone[end])) end--;
            if (end < 0) return null;
            int start = end;
            while (start >= 0 && char.IsDigit(shipZone[start])) start--;
            start++;
            return (end - start + 1) >= 6 ? shipZone.Substring(start, end - start + 1) : null;
        }

        private static bool IsCleanAsciiZoneName(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == ' '))
                    return false;
            }
            return true;
        }
    }
}

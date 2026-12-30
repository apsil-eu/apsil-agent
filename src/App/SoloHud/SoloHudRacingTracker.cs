using System;
using System.Collections.Generic;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    /// <summary>
    /// Live RAM-only snapshot for SoloHud Racing Δt &amp; "TOUR DE FORMATION" / "FORMATION LAP" (§11).
    /// Pure geometric calculation on WorldPosM (PLANET_FIXED, 30 Hz, &lt; 0.05 ms CPU, 0 extra OCR ROI).
    /// </summary>
    public sealed class LiveRacingSnapshot
    {
        public bool IsFormationLap { get; set; } = true;
        public bool HasReference { get; set; }
        public int LapNumber { get; set; } = 1;
        public int ValidCompletedLaps { get; set; }
        public double CurrentLapSec { get; set; }
        public double? LastLapSec { get; set; }
        public double? BestLapSec { get; set; }
        public double? TheoreticalBestSec { get; set; }
        public double? LiveDeltaSec { get; set; }
        public int ActiveSector { get; set; } = 1;
        public bool CurrentLapInvalid { get; set; }
        public bool LastLapInvalid { get; set; }
    }

    /// <summary>
    /// Tracks intra-session racing laps, S1/S2/S3 sector splits, Best Lap, Theoretical Best, and Live Δt.
    /// Lap 1 defaults to "TOUR DE FORMATION" / "FORMATION LAP" and can be re-triggered anytime via hotkey.
    /// When a re-triggered formation lap closes, previously recorded laps in the session are retroactively
    /// re-evaluated against the new reference trace to refresh Best Lap &amp; Theoretical Best.
    /// </summary>
    public sealed class SoloHudRacingTracker
    {
        private const double MinMovingSpeedMps = 18.0;
        private const double MinSustainedMoveSec = 0.5;
        private const double GateRadiusM = 150.0;
        private const double MinLapDistM = 400.0;
        private const double MinLapSec = 10.0;
        private const double MaxTeleportJumpM = 500.0;
        private const double MaxLateralDevM = 150.0;
        private const double MinRefLengthRatio = 0.75;
        private const double SampleSpacingM = 12.0;

        private struct TrackPoint
        {
            public double X, Y, Z;
            public double CumDist;
            public double RelSec;
        }

        private sealed class RecordedLap
        {
            public List<TrackPoint> Points = new List<TrackPoint>(256);
            public double DurationSec;
            public double TotalDist;
            public bool HadIncident;
        }

        private bool _isFormationLap = true;
        private bool _gateArmed;
        private double _movingStreakSec;
        private double _gateX, _gateY, _gateZ;
        private double _gateTx, _gateTy, _gateTz;
        private double _prevDot;

        private double _lapStartSec = -1.0;
        private double _lapCumDist;
        private bool _curLapInvalid;
        private bool _lastLapInvalid;
        private int _lapNumber = 1;
        private bool _hasPrevPos;
        private double _prevX, _prevY, _prevZ, _prevSec;

        private readonly List<TrackPoint> _curPoints = new List<TrackPoint>(256);
        private readonly List<RecordedLap> _completedLaps = new List<RecordedLap>(32);
        private List<TrackPoint> _refTrace;
        private double _refTotalDist;
        private double? _bestLapSec;
        private double? _lastLapSec;
        private double? _bestS1, _bestS2, _bestS3;
        private double? _curS1Start, _curS2Start;
        private int _curSector = 1;
        private int _refSearchHint;

        public LiveRacingSnapshot Latest { get; private set; } = new LiveRacingSnapshot();

        public void Reset()
        {
            _isFormationLap = true;
            _gateArmed = false;
            _movingStreakSec = 0.0;
            _prevDot = 0.0;
            _lapStartSec = -1.0;
            _lapCumDist = 0.0;
            _curLapInvalid = false;
            _lastLapInvalid = false;
            _lapNumber = 1;
            _hasPrevPos = false;
            _curPoints.Clear();
            _completedLaps.Clear();
            _refTrace = null;
            _refTotalDist = 0.0;
            _bestLapSec = null;
            _lastLapSec = null;
            _bestS1 = null; _bestS2 = null; _bestS3 = null;
            _curS1Start = null; _curS2Start = null;
            _curSector = 1;
            _refSearchHint = 0;
            Latest = new LiveRacingSnapshot();
        }

        /// <summary>
        /// Re-triggers a fresh "TOUR DE FORMATION" / "FORMATION LAP" at any moment via hotkey.
        /// Keeps completed session laps so they can be retroactively evaluated once the new formation lap closes.
        /// </summary>
        public void TriggerFormationLap()
        {
            _isFormationLap = true;
            _gateArmed = false;
            _movingStreakSec = 0.0;
            _prevDot = 0.0;
            _lapStartSec = -1.0;
            _lapCumDist = 0.0;
            _curLapInvalid = false;
            _curPoints.Clear();
            _curSector = 1;
            _curS1Start = null;
            _curS2Start = null;
            _refSearchHint = 0;
            PublishSnapshot(null);
        }

        public LiveRacingSnapshot Update(UnifiedTelemetryFrame frame, double nowSec)
        {
            if (frame == null) return Latest;
            if (IsDeadOrRespawn(frame))
            {
                _curLapInvalid = true;
                _hasPrevPos = false;
                PublishSnapshot(null);
                return Latest;
            }
            if (frame.SourceStatus != null && frame.SourceStatus.OcrOutlierRejected)
                return Latest;

            Vec3 p = frame.Location != null ? frame.Location.WorldPosM : null;
            if (!IsFinitePlanetLocal(p)) return Latest;

            if (!_hasPrevPos)
            {
                _prevX = p.X; _prevY = p.Y; _prevZ = p.Z; _prevSec = nowSec;
                _hasPrevPos = true;
                PublishSnapshot(null);
                return Latest;
            }

            double dt = nowSec - _prevSec;
            if (dt <= 0.002) return Latest;
            double dx = p.X - _prevX, dy = p.Y - _prevY, dz = p.Z - _prevZ;
            double segD = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double spd = frame.Movement != null && frame.Movement.GrpcSpeedMps.HasValue
                ? frame.Movement.GrpcSpeedMps.Value
                : (segD / dt);

            if (segD > MaxTeleportJumpM || dt > 5.0)
            {
                // Spawn/grid teleport during early formation lap: cleanly disarm and wait for pilot-driven launch
                _movingStreakSec = 0.0;
                if (_isFormationLap && (!_gateArmed || _lapCumDist < MinLapDistM))
                {
                    _gateArmed = false;
                    _lapStartSec = -1.0;
                    _lapCumDist = 0.0;
                    _curLapInvalid = false;
                    _curPoints.Clear();
                }
                else
                {
                    _curLapInvalid = true;
                }
                _prevX = p.X; _prevY = p.Y; _prevZ = p.Z; _prevSec = nowSec;
                if (_gateArmed) _prevDot = DotGate(p.X, p.Y, p.Z);
                PublishSnapshot(null);
                return Latest;
            }

            // Arm S/F gate only after sustained pilot-driven movement (never on spawn jitter/teleport)
            if (!_gateArmed)
            {
                if (spd >= MinMovingSpeedMps && segD >= 0.5 && segD <= 180.0)
                {
                    _movingStreakSec += Math.Min(dt, 0.5);
                    if (_movingStreakSec >= MinSustainedMoveSec)
                    {
                        _gateArmed = true;
                        _gateX = p.X; _gateY = p.Y; _gateZ = p.Z;
                        double inv = 1.0 / segD;
                        _gateTx = dx * inv; _gateTy = dy * inv; _gateTz = dz * inv;
                        _prevDot = 0.0;
                        _lapStartSec = nowSec;
                        _lapCumDist = 0.0;
                        _curLapInvalid = false;
                        _curSector = 1;
                        _curS1Start = nowSec;
                        _curS2Start = null;
                        _curPoints.Clear();
                        _curPoints.Add(new TrackPoint { X = p.X, Y = p.Y, Z = p.Z, CumDist = 0.0, RelSec = 0.0 });
                    }
                }
                else
                {
                    _movingStreakSec = 0.0;
                }
                _prevX = p.X; _prevY = p.Y; _prevZ = p.Z; _prevSec = nowSec;
                PublishSnapshot(null);
                return Latest;
            }

            _lapCumDist += segD;
            double curElapsed = Math.Max(0.0, nowSec - _lapStartSec);
            if (_curPoints.Count == 0 || (_lapCumDist - _curPoints[_curPoints.Count - 1].CumDist) >= SampleSpacingM)
            {
                _curPoints.Add(new TrackPoint { X = p.X, Y = p.Y, Z = p.Z, CumDist = _lapCumDist, RelSec = curElapsed });
            }

            // Live Δt & lateral deviation check against reference trace
            double? liveDelta = null;
            if (!_isFormationLap && _refTrace != null && _refTrace.Count >= 6)
            {
                int bestIdx;
                double latDist;
                FindNearestOnReference(p.X, p.Y, p.Z, out bestIdx, out latDist);
                if (latDist > MaxLateralDevM)
                {
                    _curLapInvalid = true;
                }
                else if (bestIdx >= 0)
                {
                    _refSearchHint = bestIdx;
                    TrackPoint rp = _refTrace[bestIdx];
                    liveDelta = curElapsed - rp.RelSec;

                    double frac = _refTotalDist > 1.0 ? (rp.CumDist / _refTotalDist) : 0.0;
                    int newSec = frac < (1.0 / 3.0) ? 1 : (frac < (2.0 / 3.0) ? 2 : 3);
                    if (newSec > _curSector)
                    {
                        if (_curSector == 1 && newSec >= 2) _curS2Start = nowSec;
                        _curSector = newSec;
                    }
                }
            }

            // S/F gate crossing check (+ automatic self-intersection closure during formation lap when spawn was off-circuit)
            double dot = DotGate(p.X, p.Y, p.Z);
            double dGate = Dist3(p.X, p.Y, p.Z, _gateX, _gateY, _gateZ);
            bool crossedGate = _lapCumDist >= MinLapDistM && curElapsed >= MinLapSec &&
                               _prevDot < 0.0 && dot >= 0.0 && dGate <= GateRadiusM;

            if (!crossedGate && _isFormationLap && !_curLapInvalid && _lapCumDist >= MinLapDistM && curElapsed >= MinLapSec && _curPoints.Count >= 12 && segD > 0.5 && dGate > GateRadiusM * 1.4)
            {
                int loopStartIdx = TryFindFormationLoopClosure(p.X, p.Y, p.Z, _prevX, _prevY, _prevZ, dx / segD, dy / segD, dz / segD, _lapCumDist, curElapsed);
                if (loopStartIdx >= 0)
                {
                    PromoteFormationSelfIntersectionLoop(loopStartIdx, p.X, p.Y, p.Z, dx / segD, dy / segD, dz / segD, nowSec);
                    dot = 0.0;
                    liveDelta = null;
                    _prevDot = dot;
                    _prevX = p.X; _prevY = p.Y; _prevZ = p.Z; _prevSec = nowSec;
                    PublishSnapshot(liveDelta);
                    return Latest;
                }
            }

            if (crossedGate)
            {
                double denom = dot - _prevDot;
                double frac = denom > 1e-4 ? Clamp(-_prevDot / denom, 0.0, 1.0) : 0.5;
                double tCross = _prevSec + frac * dt;
                double lapDur = Math.Max(MinLapSec, tCross - _lapStartSec);

                CompleteLap(lapDur, _lapCumDist, _curLapInvalid);
                _lapStartSec = tCross;
                _lapCumDist = 0.0;
                _curLapInvalid = false;
                _curSector = 1;
                _curS1Start = tCross;
                _curS2Start = null;
                _refSearchHint = 0;
                _curPoints.Clear();
                _curPoints.Add(new TrackPoint { X = p.X, Y = p.Y, Z = p.Z, CumDist = 0.0, RelSec = 0.0 });
                liveDelta = null;
            }

            _prevDot = dot;
            _prevX = p.X; _prevY = p.Y; _prevZ = p.Z; _prevSec = nowSec;
            PublishSnapshot(liveDelta);
            return Latest;
        }

        private int TryFindFormationLoopClosure(double px, double py, double pz, double prevX, double prevY, double prevZ, double vx, double vy, double vz, double curCumDist, double curElapsed)
        {
            int bestIdx = -1;
            double bestDist = GateRadiusM;
            for (int i = 0; i < _curPoints.Count - 8; i++)
            {
                TrackPoint tp = _curPoints[i];
                if ((curCumDist - tp.CumDist) < MinLapDistM || (curElapsed - tp.RelSec) < MinLapSec) break;
                double d = Dist3(px, py, pz, tp.X, tp.Y, tp.Z);
                if (d > bestDist) continue;
                TrackPoint nxt = _curPoints[i + 1];
                double tx = nxt.X - tp.X, ty = nxt.Y - tp.Y, tz = nxt.Z - tp.Z;
                double tLen = Math.Sqrt(tx * tx + ty * ty + tz * tz);
                if (tLen < 0.5) continue;
                double uTx = tx / tLen, uTy = ty / tLen, uTz = tz / tLen;
                double headingDot = vx * uTx + vy * uTy + vz * uTz;
                if (headingDot < 0.35) continue;
                // Require actual plane crossing across the candidate loop anchor so lap never closes prematurely
                double pDotPrev = (prevX - tp.X) * uTx + (prevY - tp.Y) * uTy + (prevZ - tp.Z) * uTz;
                double pDotCur = (px - tp.X) * uTx + (py - tp.Y) * uTy + (pz - tp.Z) * uTz;
                if (pDotPrev < 0.0 && pDotCur >= 0.0)
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        private void PromoteFormationSelfIntersectionLoop(int startIdx, double px, double py, double pz, double vx, double vy, double vz, double nowSec)
        {
            TrackPoint anchor = _curPoints[startIdx];
            TrackPoint next = _curPoints[Math.Min(_curPoints.Count - 1, startIdx + 1)];
            double tx = next.X - anchor.X, ty = next.Y - anchor.Y, tz = next.Z - anchor.Z;
            double tLen = Math.Sqrt(tx * tx + ty * ty + tz * tz);
            if (tLen >= 0.5) { _gateTx = tx / tLen; _gateTy = ty / tLen; _gateTz = tz / tLen; }
            else { _gateTx = vx; _gateTy = vy; _gateTz = vz; }
            _gateX = anchor.X; _gateY = anchor.Y; _gateZ = anchor.Z;

            double baseDist = anchor.CumDist;
            double baseRel = anchor.RelSec;
            List<TrackPoint> loopPts = new List<TrackPoint>(_curPoints.Count - startIdx);
            for (int i = startIdx; i < _curPoints.Count; i++)
            {
                TrackPoint pt = _curPoints[i];
                loopPts.Add(new TrackPoint { X = pt.X, Y = pt.Y, Z = pt.Z, CumDist = Math.Max(0.0, pt.CumDist - baseDist), RelSec = Math.Max(0.0, pt.RelSec - baseRel) });
            }
            double loopDist = Math.Max(MinLapDistM, _lapCumDist - baseDist);
            double loopDur = Math.Max(MinLapSec, (nowSec - _lapStartSec) - baseRel);
            _curPoints.Clear();
            _curPoints.AddRange(loopPts);
            CompleteLap(loopDur, loopDist, false);

            _lapStartSec = nowSec;
            _lapCumDist = 0.0;
            _curLapInvalid = false;
            _curSector = 1;
            _curS1Start = nowSec;
            _curS2Start = null;
            _refSearchHint = 0;
            _curPoints.Clear();
            _curPoints.Add(new TrackPoint { X = px, Y = py, Z = pz, CumDist = 0.0, RelSec = 0.0 });
        }

        private void CompleteLap(double lapDur, double lapDist, bool hadIncident)
        {
            RecordedLap rec = new RecordedLap
            {
                Points = new List<TrackPoint>(_curPoints),
                DurationSec = lapDur,
                TotalDist = lapDist,
                HadIncident = hadIncident
            };
            _completedLaps.Add(rec);
            _lastLapSec = lapDur;

            if (_isFormationLap)
            {
                if (!hadIncident && rec.Points.Count >= 6)
                {
                    _refTrace = new List<TrackPoint>(rec.Points);
                    _refTotalDist = lapDist;
                    _isFormationLap = false;
                    // Retroactively evaluate ALL recorded laps in the session against the new formation reference
                    ReevaluateAllCompletedLaps();
                }
                else
                {
                    _lastLapInvalid = true;
                }
            }
            else
            {
                bool valid = EvaluateLapAgainstReference(rec, out double s1, out double s2, out double s3);
                _lastLapInvalid = !valid;
                if (valid)
                {
                    if (!_bestLapSec.HasValue || rec.DurationSec < _bestLapSec.Value) _bestLapSec = rec.DurationSec;
                    UpdateSectorBest(ref _bestS1, s1);
                    UpdateSectorBest(ref _bestS2, s2);
                    UpdateSectorBest(ref _bestS3, s3);
                }
            }
            _lapNumber++;
        }

        private void ReevaluateAllCompletedLaps()
        {
            _bestLapSec = null;
            _bestS1 = null; _bestS2 = null; _bestS3 = null;
            _lastLapInvalid = false;

            for (int i = 0; i < _completedLaps.Count; i++)
            {
                RecordedLap lap = _completedLaps[i];
                bool valid = EvaluateLapAgainstReference(lap, out double s1, out double s2, out double s3);
                if (i == _completedLaps.Count - 1) _lastLapInvalid = !valid;
                if (!valid) continue;
                if (!_bestLapSec.HasValue || lap.DurationSec < _bestLapSec.Value) _bestLapSec = lap.DurationSec;
                UpdateSectorBest(ref _bestS1, s1);
                UpdateSectorBest(ref _bestS2, s2);
                UpdateSectorBest(ref _bestS3, s3);
            }
        }

        private bool EvaluateLapAgainstReference(RecordedLap lap, out double s1, out double s2, out double s3)
        {
            s1 = 0; s2 = 0; s3 = 0;
            if (lap == null || lap.HadIncident || _refTrace == null || _refTrace.Count < 6) return false;
            if (_refTotalDist > 1.0 && lap.TotalDist < _refTotalDist * MinRefLengthRatio) return false;

            double maxLat = 0.0;
            double? tS1End = null, tS2End = null;
            for (int i = 0; i < lap.Points.Count; i++)
            {
                TrackPoint lp = lap.Points[i];
                int bestIdx = -1;
                double bestD = double.MaxValue;
                for (int j = 0; j < _refTrace.Count; j++)
                {
                    double d = Dist3(lp.X, lp.Y, lp.Z, _refTrace[j].X, _refTrace[j].Y, _refTrace[j].Z);
                    if (d < bestD) { bestD = d; bestIdx = j; }
                }
                if (bestD > maxLat) maxLat = bestD;
                if (maxLat > MaxLateralDevM) return false;

                if (bestIdx >= 0 && _refTotalDist > 1.0)
                {
                    double frac = _refTrace[bestIdx].CumDist / _refTotalDist;
                    if (!tS1End.HasValue && frac >= (1.0 / 3.0)) tS1End = lp.RelSec;
                    if (!tS2End.HasValue && frac >= (2.0 / 3.0)) tS2End = lp.RelSec;
                }
            }

            if (tS1End.HasValue && tS2End.HasValue && tS2End.Value > tS1End.Value && lap.DurationSec > tS2End.Value)
            {
                s1 = tS1End.Value;
                s2 = tS2End.Value - tS1End.Value;
                s3 = lap.DurationSec - tS2End.Value;
            }
            else
            {
                s1 = lap.DurationSec / 3.0;
                s2 = lap.DurationSec / 3.0;
                s3 = lap.DurationSec - s1 - s2;
            }
            return true;
        }

        private void FindNearestOnReference(double x, double y, double z, out int bestIdx, out double bestDist)
        {
            bestIdx = -1;
            bestDist = double.MaxValue;
            int n = _refTrace.Count;
            int lo = Math.Max(0, _refSearchHint - 12);
            int hi = Math.Min(n - 1, _refSearchHint + 36);
            for (int i = lo; i <= hi; i++)
            {
                double d = Dist3(x, y, z, _refTrace[i].X, _refTrace[i].Y, _refTrace[i].Z);
                if (d < bestDist) { bestDist = d; bestIdx = i; }
            }
            if (bestDist > MaxLateralDevM * 0.75)
            {
                for (int i = 0; i < n; i++)
                {
                    double d = Dist3(x, y, z, _refTrace[i].X, _refTrace[i].Y, _refTrace[i].Z);
                    if (d < bestDist) { bestDist = d; bestIdx = i; }
                }
            }
        }

        private void PublishSnapshot(double? liveDelta)
        {
            double? theo = (_bestS1.HasValue && _bestS2.HasValue && _bestS3.HasValue)
                ? (double?)(_bestS1.Value + _bestS2.Value + _bestS3.Value)
                : null;
            int validCnt = 0;
            if (_refTrace != null)
            {
                for (int i = 0; i < _completedLaps.Count; i++)
                {
                    if (!_completedLaps[i].HadIncident && _completedLaps[i].TotalDist >= _refTotalDist * MinRefLengthRatio)
                        validCnt++;
                }
            }
            double curSec = (_lapStartSec >= 0.0 && _prevSec >= _lapStartSec) ? (_prevSec - _lapStartSec) : 0.0;
            Latest = new LiveRacingSnapshot
            {
                IsFormationLap = _isFormationLap,
                HasReference = _refTrace != null && _refTrace.Count >= 6,
                LapNumber = _lapNumber,
                ValidCompletedLaps = validCnt,
                CurrentLapSec = curSec,
                LastLapSec = _lastLapSec,
                BestLapSec = _bestLapSec,
                TheoreticalBestSec = theo,
                LiveDeltaSec = liveDelta,
                ActiveSector = _curSector,
                CurrentLapInvalid = _curLapInvalid,
                LastLapInvalid = _lastLapInvalid
            };
        }

        private double DotGate(double x, double y, double z) =>
            (x - _gateX) * _gateTx + (y - _gateY) * _gateTy + (z - _gateZ) * _gateTz;

        private static void UpdateSectorBest(ref double? best, double cand)
        {
            if (cand <= 0.1) return;
            if (!best.HasValue || cand < best.Value) best = cand;
        }

        private static bool IsDeadOrRespawn(UnifiedTelemetryFrame f)
        {
            string loco = (f.Actor?.Locomotion ?? string.Empty).ToUpperInvariant();
            if (loco.Contains("DEAD") || loco.Contains("DOWNED")) return true;
            if (f.Events != null)
            {
                for (int i = 0; i < f.Events.Count; i++)
                {
                    string e = (f.Events[i] ?? string.Empty).ToUpperInvariant();
                    if (e.Contains("ACTOR_DEAD") || e.Contains("RESPAWN")) return true;
                }
            }
            return false;
        }

        private static bool IsFinitePlanetLocal(Vec3 v)
        {
            if (v == null || double.IsNaN(v.X) || double.IsNaN(v.Y) || double.IsNaN(v.Z) ||
                double.IsInfinity(v.X) || double.IsInfinity(v.Y) || double.IsInfinity(v.Z)) return false;
            return (v.X * v.X + v.Y * v.Y + v.Z * v.Z) <= 1e14;
        }

        private static double Dist3(double x1, double y1, double z1, double x2, double y2, double z2)
        {
            double dx = x2 - x1, dy = y2 - y1, dz = z2 - z1;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using Apsil.Agent.Common;

namespace Apsil.Agent.Pipeline
{
    public sealed class CombatEventDetector
    {
        private const int WarmUpFrameCount = 5;
        private const double HitShieldDebounceMs = 250.0;
        private const double HitHullDebounceMs = 250.0;
        private const double MissileLockDebounceMs = 1000.0;
        private const double MissileIncomingDebounceMs = 1000.0;
        private const double RadarLockDebounceMs = 1000.0;
        private const double ProximityDebounceMs = 1500.0;
        private const double SeatNameBlipGraceMs = 1500.0;
        private const double ShieldDropThreshold = 0.015;
        private const double HullDropThreshold = 0.002;
        private const int MaxCountermeasureDelta = 16;
        private const double FpsHitDebounceMs = 250.0;
        private const double FpsHealDebounceMs = 1500.0;
        private const double LowO2DebounceMs = 10000.0;
        private const double FpsHitThresholdPct = 1.0;
        private const double FpsHealThresholdPct = 2.0;
        private const double LowO2ThresholdNorm = 0.35;

        private string _lastVehicleKey = string.Empty;
        private string _lastVehicleClass = string.Empty;
        private string _lastSeatName = string.Empty;
        private double _seatNameBlipSinceMs = -1.0;
        private string _prevLocomotion = string.Empty;
        private string _prevOpMode = string.Empty;
        private int _warmUpFramesRemaining;

        private int? _prevDecoy;
        private int? _prevNoise;
        private string _prevAnnHit;
        private string _prevAnnMisl;
        private string _prevAnnRadr;
        private string _prevAnnProx;
        private List<double> _prevShieldFaces;
        private double? _prevHealth;
        private double? _prevActorHpPct;
        private double? _prevActorO2Norm;

        private double _lastHitShieldMs = -1e9;
        private double _lastHitHullMs = -1e9;
        private double _lastMissileLockMs = -1e9;
        private double _lastMissileIncomingMs = -1e9;
        private double _lastRadarLockMs = -1e9;
        private double _lastProximityMs = -1e9;
        private double _lastFpsHitMs = -1e9;
        private double _lastFpsHealMs = -1e9;
        private double _lastLowO2Ms = -1e9;

        public static bool IsRaceGameMode(string gameMode)
        {
            if (string.IsNullOrWhiteSpace(gameMode)) return false;
            string gm = gameMode.ToUpperInvariant();
            return gm.Contains("RACE") || gm.Contains("RACING") || gm.Contains("SCRAMBLE") ||
                   gm.Contains("TIME_TRIAL") || gm.Contains("MURRAY");
        }

        public static bool IsTrueCombatEvent(string ev)
        {
            if (string.IsNullOrWhiteSpace(ev)) return false;
            string u = ev.Trim().ToUpperInvariant();
            if (u.Contains("BOOKMARK") || u.Contains("PROXIMITY") || u.Contains("RADAR_LOCK") ||
                u.StartsWith("OP_MODE_", StringComparison.Ordinal) ||
                u == "FPS_HEAL" || u == "LOW_O2")
            {
                return false;
            }
            return u.StartsWith("HIT_SHIELD", StringComparison.Ordinal) ||
                   u.StartsWith("HIT_HULL", StringComparison.Ordinal) ||
                   u.StartsWith("MISSILE_INCOMING", StringComparison.Ordinal) ||
                   u.StartsWith("MISSILE_LOCK", StringComparison.Ordinal) ||
                   u.StartsWith("DECOY_LAUNCHED", StringComparison.Ordinal) ||
                   u.StartsWith("NOISE_LAUNCHED", StringComparison.Ordinal) ||
                   u.StartsWith("FPS_HIT", StringComparison.Ordinal);
        }

        public static string FormatShortAnnunciator(AnnunciatorState state)
        {
            switch (state)
            {
                case AnnunciatorState.Nominal: return "NOM";
                case AnnunciatorState.Off: return "OFF";
                case AnnunciatorState.MinorOn: return "MIN";
                case AnnunciatorState.MinorFlashing: return "MIN_F";
                case AnnunciatorState.MajorOn: return "MAJ";
                case AnnunciatorState.MajorFlashing: return "MAJ_F";
                default: return null;
            }
        }

        public void Reset()
        {
            _lastVehicleKey = string.Empty;
            _lastVehicleClass = string.Empty;
            _lastSeatName = string.Empty;
            _seatNameBlipSinceMs = -1.0;
            _prevLocomotion = string.Empty;
            _prevOpMode = string.Empty;
            _warmUpFramesRemaining = 0;

            _prevDecoy = null;
            _prevNoise = null;
            _prevAnnHit = null;
            _prevAnnMisl = null;
            _prevAnnRadr = null;
            _prevAnnProx = null;
            _prevShieldFaces = null;
            _prevHealth = null;
            _prevActorHpPct = null;
            _prevActorO2Norm = null;

            _lastHitShieldMs = -1e9;
            _lastHitHullMs = -1e9;
            _lastMissileLockMs = -1e9;
            _lastMissileIncomingMs = -1e9;
            _lastRadarLockMs = -1e9;
            _lastProximityMs = -1e9;
            _lastFpsHitMs = -1e9;
            _lastFpsHealMs = -1e9;
            _lastLowO2Ms = -1e9;
        }

        public List<string> Detect(double monotonicMs, UnifiedTelemetryFrame frame, IList<string> nativeEvents)
        {
            List<string> emitted = new List<string>();
            if (frame == null) return emitted;

            CombatSection combat = frame.Combat;
            VehicleSection vehicle = frame.Vehicle;
            ActorSection actor = frame.Actor;

            string vehicleClass = (vehicle != null && !string.IsNullOrEmpty(vehicle.ClassName)) ? vehicle.ClassName : string.Empty;
            string rawSeatName = (actor != null && !string.IsNullOrEmpty(actor.SeatName)) ? actor.SeatName : string.Empty;

            string curLocomotion = (actor != null && !string.IsNullOrEmpty(actor.Locomotion)) ? actor.Locomotion : string.Empty;
            string curOpMode = (actor != null && !string.IsNullOrEmpty(actor.OperatorMode)) ? actor.OperatorMode : string.Empty;

            bool isSeated = string.Equals(curLocomotion, "ACTOR_LOCOMOTION_STATE_SEATED", StringComparison.Ordinal);
            bool wasSeated = string.Equals(_prevLocomotion, "ACTOR_LOCOMOTION_STATE_SEATED", StringComparison.Ordinal);
            bool isDead = curLocomotion.IndexOf("DEAD", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isRaceMode = IsRaceGameMode(frame.Game != null ? frame.Game.GameMode : null);

            bool hasSpawnOrSeatEvent = false;
            bool hasLeaveSeatEvent = false;
            if (nativeEvents != null)
            {
                for (int i = 0; i < nativeEvents.Count; i++)
                {
                    string ev = nativeEvents[i];
                    if (string.IsNullOrEmpty(ev)) continue;
                    if (ev.IndexOf("ENTER_SEAT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        ev.IndexOf("RESPAWN", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        ev.IndexOf("ACTOR_SPAWN", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasSpawnOrSeatEvent = true;
                    }
                    if (ev.IndexOf("LEAVE_SEAT", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasLeaveSeatEvent = true;
                    }
                }
            }

            // Anti-blip SeatName: tolerate brief empty SeatName dropouts while seated in the same vehicle.
            string effectiveSeatName = rawSeatName;
            if (!string.IsNullOrEmpty(rawSeatName))
            {
                _seatNameBlipSinceMs = -1.0;
            }
            else if (isSeated && wasSeated && !isDead && !hasSpawnOrSeatEvent && !hasLeaveSeatEvent &&
                     !string.IsNullOrEmpty(_lastSeatName) &&
                     string.Equals(vehicleClass, _lastVehicleClass, StringComparison.Ordinal))
            {
                if (_seatNameBlipSinceMs < 0.0) _seatNameBlipSinceMs = monotonicMs;
                if ((monotonicMs - _seatNameBlipSinceMs) <= SeatNameBlipGraceMs)
                {
                    effectiveSeatName = _lastSeatName;
                }
            }
            else
            {
                _seatNameBlipSinceMs = -1.0;
            }

            string curVehicleKey = vehicleClass + "|" + effectiveSeatName;
            bool vehicleChanged = !string.Equals(curVehicleKey, _lastVehicleKey, StringComparison.Ordinal);
            bool seatTransition = (isSeated != wasSeated);

            if (vehicleChanged || seatTransition || hasSpawnOrSeatEvent || isDead)
            {
                _lastVehicleKey = curVehicleKey;
                _lastVehicleClass = vehicleClass;
                _lastSeatName = effectiveSeatName;
                _warmUpFramesRemaining = WarmUpFrameCount;
                _prevDecoy = null;
                _prevNoise = null;
                _prevShieldFaces = null;
                _prevHealth = null;
                _prevActorHpPct = null;
                _prevActorO2Norm = null;
                _prevAnnHit = null;
                _prevAnnMisl = null;
                _prevAnnRadr = null;
                _prevAnnProx = null;
                _prevOpMode = string.Empty;
            }

            int? curDecoy = combat != null ? combat.DecoyCount : null;
            int? curNoise = combat != null ? combat.NoiseCount : null;
            string curAnnHit = combat != null ? combat.AnnHit : null;
            string curAnnMisl = combat != null ? combat.AnnMisl : null;
            string curAnnRadr = combat != null ? combat.AnnRadr : null;
            string curAnnProx = combat != null ? combat.AnnProx : null;
            string curAnnShld = combat != null ? combat.AnnShld : null;
            List<double> curShieldFaces = vehicle != null ? vehicle.ShieldFaces : null;
            double? curHealth = vehicle != null ? vehicle.Health : null;
            double? curActorHpPct = null;
            double? curActorO2Norm = null;
            if (actor != null)
            {
                if (actor.Health.HasValue && !double.IsNaN(actor.Health.Value) && !double.IsInfinity(actor.Health.Value))
                {
                    double maxHp = (actor.HealthMax.HasValue && actor.HealthMax.Value > 0.0 &&
                                    !double.IsNaN(actor.HealthMax.Value) && !double.IsInfinity(actor.HealthMax.Value))
                        ? actor.HealthMax.Value
                        : 100.0;
                    curActorHpPct = (actor.Health.Value / maxHp) * 100.0;
                }
                if (actor.Oxygen.HasValue && !double.IsNaN(actor.Oxygen.Value) && !double.IsInfinity(actor.Oxygen.Value))
                {
                    double ox = actor.Oxygen.Value;
                    curActorO2Norm = ox > 1.01 ? (ox / 100.0) : ox;
                }
            }

            bool warmingUp = _warmUpFramesRemaining > 0;
            if (warmingUp)
            {
                _warmUpFramesRemaining--;
            }
            else if (!isDead && isSeated)
            {
                // 1. Countermeasures (DECOY / NOISE) — ignore 0 -> N spawn init and N -> 0 despawn reset
                if (_prevDecoy.HasValue && curDecoy.HasValue &&
                    _prevDecoy.Value > 0 && curDecoy.Value >= 0 && curDecoy.Value < _prevDecoy.Value)
                {
                    int delta = _prevDecoy.Value - curDecoy.Value;
                    if (delta <= MaxCountermeasureDelta)
                    {
                        emitted.Add("DECOY_LAUNCHED:" + delta.ToString(CultureInfo.InvariantCulture));
                    }
                }

                if (_prevNoise.HasValue && curNoise.HasValue &&
                    _prevNoise.Value > 0 && curNoise.Value >= 0 && curNoise.Value < _prevNoise.Value)
                {
                    int delta = _prevNoise.Value - curNoise.Value;
                    if (delta <= MaxCountermeasureDelta)
                    {
                        emitted.Add("NOISE_LAUNCHED:" + delta.ToString(CultureInfo.InvariantCulture));
                    }
                }

                // 2. Shield hit (annunciator rise OR face drop while shield system is active)
                bool hitAnnRose = IsWarningOrAlert(curAnnHit) && !IsWarningOrAlert(_prevAnnHit);
                bool shieldFaceDropped = false;
                bool shieldSystemBlocked = string.Equals(curAnnShld, "MAJ", StringComparison.Ordinal) ||
                                           string.Equals(curAnnShld, "OFF", StringComparison.Ordinal);
                if (!shieldSystemBlocked &&
                    _prevShieldFaces != null && curShieldFaces != null &&
                    _prevShieldFaces.Count > 0 && _prevShieldFaces.Count == curShieldFaces.Count)
                {
                    for (int i = 0; i < curShieldFaces.Count; i++)
                    {
                        double prevF = _prevShieldFaces[i];
                        double curF = curShieldFaces[i];
                        if (!double.IsNaN(prevF) && !double.IsInfinity(prevF) &&
                            !double.IsNaN(curF) && !double.IsInfinity(curF) &&
                            (prevF - curF) > ShieldDropThreshold)
                        {
                            shieldFaceDropped = true;
                            break;
                        }
                    }
                }

                if ((hitAnnRose || shieldFaceDropped) && (monotonicMs - _lastHitShieldMs) >= HitShieldDebounceMs)
                {
                    emitted.Add("HIT_SHIELD");
                    _lastHitShieldMs = monotonicMs;
                }

                // 3. Hull hit
                if (_prevHealth.HasValue && curHealth.HasValue &&
                    !double.IsNaN(_prevHealth.Value) && !double.IsInfinity(_prevHealth.Value) &&
                    !double.IsNaN(curHealth.Value) && !double.IsInfinity(curHealth.Value) &&
                    (_prevHealth.Value - curHealth.Value) > HullDropThreshold &&
                    (curHealth.Value > 0.0 || _prevHealth.Value > 0.01) &&
                    (monotonicMs - _lastHitHullMs) >= HitHullDebounceMs)
                {
                    emitted.Add("HIT_HULL");
                    _lastHitHullMs = monotonicMs;
                }

                // 4. Missile alerts: MIN / MIN_F / MAJ = lock, MAJ_F = incoming (independently debounced)
                if (string.Equals(curAnnMisl, "MAJ_F", StringComparison.Ordinal) &&
                    !string.Equals(_prevAnnMisl, "MAJ_F", StringComparison.Ordinal) &&
                    (monotonicMs - _lastMissileIncomingMs) >= MissileIncomingDebounceMs)
                {
                    emitted.Add("MISSILE_INCOMING");
                    _lastMissileIncomingMs = monotonicMs;
                }
                else if (IsMissileLockState(curAnnMisl) && !IsWarningOrAlert(_prevAnnMisl) &&
                         (monotonicMs - _lastMissileLockMs) >= MissileLockDebounceMs)
                {
                    emitted.Add("MISSILE_LOCK");
                    _lastMissileLockMs = monotonicMs;
                }

                // 5. Radar lock (major alert) — suppressed in RACE modes to prevent false combat flags
                if (!isRaceMode && IsMajorState(curAnnRadr) && !IsMajorState(_prevAnnRadr) &&
                    (monotonicMs - _lastRadarLockMs) >= RadarLockDebounceMs)
                {
                    emitted.Add("RADAR_LOCK");
                    _lastRadarLockMs = monotonicMs;
                }

                // 6. Proximity alert (major alert) — suppressed in RACE modes (gates/walls/racers)
                if (!isRaceMode && IsMajorState(curAnnProx) && !IsMajorState(_prevAnnProx) &&
                    (monotonicMs - _lastProximityMs) >= ProximityDebounceMs)
                {
                    emitted.Add("PROXIMITY_ALERT");
                    _lastProximityMs = monotonicMs;
                }

                // 7. Operator mode switch while seated
                if (!string.IsNullOrEmpty(_prevOpMode) &&
                    !string.IsNullOrEmpty(curOpMode) &&
                    !string.Equals(_prevOpMode, curOpMode, StringComparison.Ordinal))
                {
                    string opEv = MapOperatorModeEvent(curOpMode);
                    if (opEv != null)
                    {
                        emitted.Add(opEv);
                    }
                }
            }

            // On-foot / EVA / passenger vitals detections outside seated vehicle events
            if (!warmingUp && !isDead && actor != null)
            {
                if (!isSeated && _prevActorHpPct.HasValue && curActorHpPct.HasValue)
                {
                    double hpDrop = _prevActorHpPct.Value - curActorHpPct.Value;
                    double hpGain = curActorHpPct.Value - _prevActorHpPct.Value;
                    if (hpDrop >= FpsHitThresholdPct && (monotonicMs - _lastFpsHitMs) >= FpsHitDebounceMs)
                    {
                        int roundedDrop = Math.Max(1, (int)Math.Round(hpDrop));
                        emitted.Add("FPS_HIT:" + roundedDrop.ToString(CultureInfo.InvariantCulture));
                        _lastFpsHitMs = monotonicMs;
                    }
                    else if (hpGain >= FpsHealThresholdPct && (monotonicMs - _lastFpsHealMs) >= FpsHealDebounceMs)
                    {
                        emitted.Add("FPS_HEAL");
                        _lastFpsHealMs = monotonicMs;
                    }
                }

                if (curActorO2Norm.HasValue &&
                    curActorO2Norm.Value < LowO2ThresholdNorm &&
                    (!_prevActorO2Norm.HasValue || _prevActorO2Norm.Value >= LowO2ThresholdNorm) &&
                    (monotonicMs - _lastLowO2Ms) >= LowO2DebounceMs)
                {
                    emitted.Add("LOW_O2");
                    _lastLowO2Ms = monotonicMs;
                }
            }

            // Update baselines
            _prevLocomotion = curLocomotion;
            _prevOpMode = curOpMode;
            _prevDecoy = curDecoy;
            _prevNoise = curNoise;
            _prevAnnHit = curAnnHit;
            _prevAnnMisl = curAnnMisl;
            _prevAnnRadr = curAnnRadr;
            _prevAnnProx = curAnnProx;
            _prevHealth = curHealth;
            if (!isDead)
            {
                _prevActorHpPct = curActorHpPct;
                _prevActorO2Norm = curActorO2Norm;
            }
            if (curShieldFaces != null && curShieldFaces.Count > 0)
            {
                _prevShieldFaces = new List<double>(curShieldFaces);
            }
            else
            {
                _prevShieldFaces = null;
            }

            return emitted;
        }

        private static bool IsWarningOrAlert(string ann)
        {
            return string.Equals(ann, "MIN", StringComparison.Ordinal) ||
                   string.Equals(ann, "MIN_F", StringComparison.Ordinal) ||
                   string.Equals(ann, "MAJ", StringComparison.Ordinal) ||
                   string.Equals(ann, "MAJ_F", StringComparison.Ordinal);
        }

        private static bool IsMissileLockState(string ann)
        {
            return string.Equals(ann, "MIN", StringComparison.Ordinal) ||
                   string.Equals(ann, "MIN_F", StringComparison.Ordinal) ||
                   string.Equals(ann, "MAJ", StringComparison.Ordinal);
        }

        private static bool IsMajorState(string ann)
        {
            return string.Equals(ann, "MAJ", StringComparison.Ordinal) ||
                   string.Equals(ann, "MAJ_F", StringComparison.Ordinal);
        }

        private static string MapOperatorModeEvent(string opMode)
        {
            if (string.Equals(opMode, "ACTOR_OPERATOR_MODE_MISSILE", StringComparison.Ordinal)) return "OP_MODE_MISSILE";
            if (string.Equals(opMode, "ACTOR_OPERATOR_MODE_COMBAT", StringComparison.Ordinal)) return "OP_MODE_COMBAT";
            if (string.Equals(opMode, "ACTOR_OPERATOR_MODE_TURRET", StringComparison.Ordinal)) return "OP_MODE_TURRET";
            if (string.Equals(opMode, "ACTOR_OPERATOR_MODE_SCANNING", StringComparison.Ordinal)) return "OP_MODE_SCANNING";
            return null;
        }
    }
}

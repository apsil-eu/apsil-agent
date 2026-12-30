using System;
using System.Collections.Generic;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    public enum FpsEffortState
    {
        Ok = 0,
        Sway = 1,
        Exhaust = 2
    }

    /// <summary>
    /// Live RAM-only snapshot for SoloHud FPS / EVA lens (Vague 3 §14 + real-time ground speed).
    /// Zero persistence to .apreplay or flightlog.index.json (gel D4 strictly respected).
    /// </summary>
    public sealed class LiveFpsEvaSnapshot
    {
        public bool IsEva { get; set; }
        public bool IsOnFoot { get; set; }
        public bool IsPuMode { get; set; }
        public double HealthFrac { get; set; } = 1.0;
        public double OxygenFrac { get; set; } = 1.0;
        public bool Breathable { get; set; } = true;
        public bool? ArmisticeZone { get; set; }
        public double? GravityG { get; set; }

        // Real-time ground speed (m/s) for CQB strafing / exterior movement & EVA speed
        public double GroundSpeedMps { get; set; }
        public bool HasGroundSpeed { get; set; }
        public double EvaSpeedMps { get; set; }

        // Empirical ARB-06 Stamina / Effort model (60 rest, 90 sway, 120 warn, 170 sprint cut)
        public double HeartRateBpm { get; set; } = 60.0;
        public double HeartRateSlopeBpmPerSec { get; set; }
        public double StaminaFrac { get; set; } = 1.0;
        public FpsEffortState EffortState { get; set; }
        public double? SprintSecondsLeft { get; set; }
        public double? RecoveryToSwaySec { get; set; }
        public bool EffortAudioAlert { get; set; }

        // Life-safety & PU-only reminders
        public bool NoHelmetO2Alert { get; set; }
        public bool BleedAlert { get; set; }
        public int BdlLevel { get; set; }
        public bool BdlResurgeraHint { get; set; }
        public bool BdlDroppingFast { get; set; }
        public int BdlAudioLevel { get; set; }
        public bool LowThirstAlert { get; set; }
        public double? ThirstFrac { get; set; }
        public bool LowHungerAlert { get; set; }
        public double? HungerFrac { get; set; }
        public uint CrimeStat { get; set; }
    }

    /// <summary>
    /// Stateful 30 Hz RAM-only tracker for SoloHud FPS / EVA:
    /// - Calibrated ARB-06 stamina bar &amp; predictive sprint cutoff (60 / 90 / 120 / 170 BPM, auto-adapts to armor via dBPM/dt)
    /// - Real-time smoothed ground speed in m/s (WorldPosM or ShipLocalPosM) for CQB strafing &amp; exterior movement
    /// - No-helmet vacuum detector (Breathable == false + sustained dO2/dt drop)
    /// - Bleed detector (continuous dHP/dt &lt; 0 over &gt;= 2s)
    /// - PU-only BDL (intoxication_level 0..3 + Resurgera hint), H2O/FOOD &lt; 25%, CrimeStat RAM-only
    /// </summary>
    public sealed class SoloHudFpsEvaTracker
    {
        public const double BpmRest = 60.0;
        public const double BpmSway = 90.0;
        public const double BpmWarn = 120.0;
        public const double BpmExhaust = 158.0;
        public const double BpmMax = 170.0;

        private struct PosSample { public double T; public double X, Y, Z; public bool IsShipLocal; }

        private readonly Queue<PosSample> _posHist = new Queue<PosSample>(24);
        private double _lastSec = -1.0;
        private double? _prevHr;
        private double _emaHrSlope;
        private double _emaGroundSpeed;
        private bool _hasSpeedSample;

        private double? _prevO2;
        private double _o2DropSinceSec = -1.0;
        private double _emaO2Slope;

        private double? _prevHp;
        private double _hpDropSinceSec = -1.0;
        private double _emaHpSlope;

        private int _prevBdlLevel;
        private double _bdlDropDetectedUntilSec = -1.0;

        public LiveFpsEvaSnapshot Latest { get; private set; } = new LiveFpsEvaSnapshot();

        public void Reset()
        {
            _posHist.Clear();
            _lastSec = -1.0;
            _prevHr = null;
            _emaHrSlope = 0.0;
            _emaGroundSpeed = 0.0;
            _hasSpeedSample = false;
            _prevO2 = null;
            _o2DropSinceSec = -1.0;
            _emaO2Slope = 0.0;
            _prevHp = null;
            _hpDropSinceSec = -1.0;
            _emaHpSlope = 0.0;
            _prevBdlLevel = 0;
            _bdlDropDetectedUntilSec = -1.0;
            Latest = new LiveFpsEvaSnapshot();
        }

        public LiveFpsEvaSnapshot Update(UnifiedTelemetryFrame frame, LiveActorVitalsProbe liveExtras, double nowSec)
        {
            if (frame == null) return Latest;
            double dt = (_lastSec >= 0.0 && nowSec > _lastSec) ? (nowSec - _lastSec) : 0.033;
            if (dt > 5.0) Reset();
            dt = Clamp(dt, 0.005, 0.5);
            _lastSec = nowSec;

            ActorSection a = frame.Actor ?? new ActorSection();
            LocationSection l = frame.Location ?? new LocationSection();
            string loco = (a.Locomotion ?? string.Empty).ToUpperInvariant();
            bool isDead = loco.Contains("DEAD") || (a.Health.HasValue && a.Health.Value <= 0.0);
            bool isEva = loco.Contains("EVA") || loco.Contains("ZERO_G") || (a.Gravity.HasValue && a.Gravity.Value <= 0.05 && loco.Contains("ON_FOOT"));
            bool isOnFoot = !isEva && (loco.Contains("ON_FOOT") || loco.Contains("CROUCH") || loco.Contains("PRONE"));

            string gm = (frame.Game != null && !string.IsNullOrWhiteSpace(frame.Game.GameMode)) ? frame.Game.GameMode.Trim() : string.Empty;
            bool isPu = (liveExtras != null && liveExtras.IsPuMode) ||
                        string.Equals(gm, "SC_Default", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(gm, "PU", StringComparison.OrdinalIgnoreCase);

            double hpFrac = NormalizeFrac(a.HealthMax.HasValue && a.HealthMax.Value > 0.0 && a.Health.HasValue ? (a.Health.Value / a.HealthMax.Value) : a.Health) ?? 1.0;
            double hpVal = a.Health ?? (hpFrac * 100.0);
            double o2Frac = NormalizeFrac(a.Oxygen) ?? 1.0;
            bool breathable = a.Breathable ?? (liveExtras?.Breathable ?? true);
            double hr = a.HeartRate ?? liveExtras?.HeartRate ?? BpmRest;
            if (double.IsNaN(hr) || double.IsInfinity(hr) || hr < 30.0) hr = BpmRest;

            // 1. Heart rate EMA slope & empirical ARB-06 stamina model
            if (isDead)
            {
                _prevHr = hr;
                _emaHrSlope = 0.0;
            }
            else if (_prevHr.HasValue && dt > 0.005)
            {
                double instSlope = (hr - _prevHr.Value) / dt;
                instSlope = Clamp(instSlope, -25.0, 25.0);
                double alphaHr = Clamp(dt / 1.6, 0.02, 0.45);
                _emaHrSlope += alphaHr * (instSlope - _emaHrSlope);
            }
            _prevHr = hr;

            double stamFrac = Clamp((BpmMax - hr) / (BpmMax - BpmRest), 0.0, 1.0);
            double? sprintLeft = null;
            if (isOnFoot && _emaHrSlope > 0.6 && hr < BpmMax)
            {
                double left = (BpmMax - hr) / _emaHrSlope;
                if (left >= 0.0 && left <= 25.0) sprintLeft = left;
            }
            double? recToSway = null;
            if (isOnFoot && hr > BpmSway && _emaHrSlope < -1.0)
            {
                double rec = (hr - BpmSway) / (-_emaHrSlope);
                if (rec >= 0.0 && rec <= 30.0) recToSway = rec;
            }

            FpsEffortState effort = FpsEffortState.Ok;
            if (isOnFoot)
            {
                if (hr >= BpmExhaust || (sprintLeft.HasValue && sprintLeft.Value <= 3.0)) effort = FpsEffortState.Exhaust;
                else if (hr >= BpmSway) effort = FpsEffortState.Sway;
            }
            bool effortAlert = isOnFoot && !isDead && (effort == FpsEffortState.Exhaust || (sprintLeft.HasValue && sprintLeft.Value <= 3.0));

            // 2. Real-time ground speed (m/s) for CQB strafing / exterior movement + EVA speed
            UpdateGroundSpeed(frame, isEva, nowSec, dt);
            double evaSpd = (frame.Movement != null && frame.Movement.OcrSpeedMps.HasValue && !double.IsNaN(frame.Movement.OcrSpeedMps.Value))
                ? Math.Max(0.0, frame.Movement.OcrSpeedMps.Value)
                : _emaGroundSpeed;

            // 3. No-helmet vacuum detector (Breathable == false + continuous dO2/dt drop)
            bool noHelmetAlert = false;
            if (!isDead && !breathable)
            {
                if (_prevO2.HasValue && dt > 0.005)
                {
                    double instO2 = (o2Frac - _prevO2.Value) / dt;
                    double alphaO2 = Clamp(dt / 0.8, 0.05, 0.5);
                    _emaO2Slope += alphaO2 * (instO2 - _emaO2Slope);
                    if (instO2 < -0.006 || _emaO2Slope < -0.008)
                    {
                        if (_o2DropSinceSec < 0.0) _o2DropSinceSec = nowSec;
                        if ((nowSec - _o2DropSinceSec) >= 1.0) noHelmetAlert = true;
                    }
                    else
                    {
                        _o2DropSinceSec = -1.0;
                    }
                }
            }
            else
            {
                _o2DropSinceSec = -1.0;
                _emaO2Slope = 0.0;
            }
            _prevO2 = o2Frac;

            // 4. Continuous BLEED detector (dHP/dt < -0.3 HP/s over >= 2.0s)
            bool bleedAlert = false;
            if (!isDead && _prevHp.HasValue && dt > 0.005)
            {
                double dHp = hpVal - _prevHp.Value;
                if (dHp > 5.0)
                {
                    // Heal or respawn resets bleed
                    _hpDropSinceSec = -1.0;
                    _emaHpSlope = 0.0;
                }
                else
                {
                    double instHp = Clamp(dHp / dt, -50.0, 50.0);
                    double alphaHp = Clamp(dt / 1.2, 0.04, 0.5);
                    _emaHpSlope += alphaHp * (instHp - _emaHpSlope);
                    if (_emaHpSlope < -0.3)
                    {
                        if (_hpDropSinceSec < 0.0) _hpDropSinceSec = nowSec;
                        if ((nowSec - _hpDropSinceSec) >= 2.0) bleedAlert = true;
                    }
                    else
                    {
                        _hpDropSinceSec = -1.0;
                    }
                }
            }
            else if (isDead)
            {
                _hpDropSinceSec = -1.0;
                _emaHpSlope = 0.0;
            }
            _prevHp = hpVal;

            // 5. PU-only BDL (intoxication_level 0..3) & Resurgera hint + H2O/FOOD/CrimeStat (RAM-only)
            int bdl = 0;
            bool bdlDroppingFast = false;
            bool bdlResurgeraHint = false;
            if (isPu && liveExtras != null && liveExtras.IntoxicationLevel.HasValue)
            {
                bdl = Math.Max(0, Math.Min(3, liveExtras.IntoxicationLevel.Value));
                if (bdl < _prevBdlLevel && _prevBdlLevel >= 2)
                {
                    _bdlDropDetectedUntilSec = nowSec + 12.0;
                }
                _prevBdlLevel = bdl;
                bdlDroppingFast = bdl > 0 && nowSec <= _bdlDropDetectedUntilSec;
                bdlResurgeraHint = bdl >= 3 || bdlDroppingFast;
            }
            else
            {
                _prevBdlLevel = 0;
                _bdlDropDetectedUntilSec = -1.0;
            }

            double? thirst = isPu ? liveExtras?.ThirstFrac : null;
            double? hunger = isPu ? liveExtras?.HungerFrac : null;
            uint cs = (isPu && liveExtras != null && liveExtras.CrimeStat.HasValue) ? liveExtras.CrimeStat.Value : 0u;

            Latest = new LiveFpsEvaSnapshot
            {
                IsEva = isEva,
                IsOnFoot = isOnFoot,
                IsPuMode = isPu,
                HealthFrac = hpFrac,
                OxygenFrac = o2Frac,
                Breathable = breathable,
                ArmisticeZone = l.ArmisticeZone,
                GravityG = a.Gravity,
                GroundSpeedMps = _emaGroundSpeed,
                HasGroundSpeed = _hasSpeedSample,
                EvaSpeedMps = evaSpd,
                HeartRateBpm = hr,
                HeartRateSlopeBpmPerSec = _emaHrSlope,
                StaminaFrac = stamFrac,
                EffortState = effort,
                SprintSecondsLeft = sprintLeft,
                RecoveryToSwaySec = recToSway,
                EffortAudioAlert = effortAlert,
                NoHelmetO2Alert = noHelmetAlert,
                BleedAlert = bleedAlert,
                BdlLevel = bdl,
                BdlResurgeraHint = bdlResurgeraHint,
                BdlDroppingFast = bdlDroppingFast,
                BdlAudioLevel = (isPu && !isDead && bdl >= 2) ? bdl : 0,
                LowThirstAlert = thirst.HasValue && thirst.Value < 0.25,
                ThirstFrac = thirst,
                LowHungerAlert = hunger.HasValue && hunger.Value < 0.25,
                HungerFrac = hunger,
                CrimeStat = cs
            };
            return Latest;
        }

        private void UpdateGroundSpeed(UnifiedTelemetryFrame frame, bool isEva, double nowSec, double dt)
        {
            if (frame.SourceStatus != null && frame.SourceStatus.OcrOutlierRejected) return;
            Vec3 pos = null;
            bool isShipLocal = false;
            if (frame.Location != null)
            {
                if (frame.Location.ShipLocalPosM != null && IsFiniteVec(frame.Location.ShipLocalPosM))
                {
                    pos = frame.Location.ShipLocalPosM;
                    isShipLocal = true;
                }
                else if (frame.Location.WorldPosM != null && IsFinitePlanetLocal(frame.Location.WorldPosM))
                {
                    pos = frame.Location.WorldPosM;
                }
            }

            if (pos != null)
            {
                // Flush if coordinate frame switched
                if (_posHist.Count > 0 && _posHist.Peek().IsShipLocal != isShipLocal) _posHist.Clear();
                _posHist.Enqueue(new PosSample { T = nowSec, X = pos.X, Y = pos.Y, Z = pos.Z, IsShipLocal = isShipLocal });
                while (_posHist.Count > 2 && (nowSec - _posHist.Peek().T) > 0.42) _posHist.Dequeue();

                PosSample oldest = _posHist.Peek();
                double span = nowSec - oldest.T;
                if (span >= 0.14 && span <= 0.65)
                {
                    double dx = pos.X - oldest.X, dy = pos.Y - oldest.Y, dz = pos.Z - oldest.Z;
                    double dist = isEva ? Math.Sqrt(dx * dx + dy * dy + dz * dz) : Math.Sqrt(dx * dx + dy * dy);
                    double rawSpd = dist / span;
                    double maxPlausible = isEva ? 250.0 : 18.0;
                    if (rawSpd <= maxPlausible)
                    {
                        double alpha = Clamp(dt / 0.18, 0.15, 0.55);
                        _emaGroundSpeed = _hasSpeedSample ? (_emaGroundSpeed + alpha * (rawSpd - _emaGroundSpeed)) : rawSpd;
                        if (_emaGroundSpeed < 0.15) _emaGroundSpeed = 0.0;
                        _hasSpeedSample = true;
                    }
                    return;
                }
            }

            if (frame.Movement != null && frame.Movement.OcrSpeedMps.HasValue &&
                !double.IsNaN(frame.Movement.OcrSpeedMps.Value) && !double.IsInfinity(frame.Movement.OcrSpeedMps.Value))
            {
                double raw = Math.Max(0.0, frame.Movement.OcrSpeedMps.Value);
                if (isEva || raw <= 18.0)
                {
                    _emaGroundSpeed = _hasSpeedSample ? (_emaGroundSpeed + 0.35 * (raw - _emaGroundSpeed)) : raw;
                    if (_emaGroundSpeed < 0.15) _emaGroundSpeed = 0.0;
                    _hasSpeedSample = true;
                }
            }
        }

        private static bool IsFiniteVec(Vec3 v) =>
            v != null && !double.IsNaN(v.X) && !double.IsNaN(v.Y) && !double.IsNaN(v.Z) &&
            !double.IsInfinity(v.X) && !double.IsInfinity(v.Y) && !double.IsInfinity(v.Z);

        private static bool IsFinitePlanetLocal(Vec3 v)
        {
            if (!IsFiniteVec(v)) return false;
            return (v.X * v.X + v.Y * v.Y + v.Z * v.Z) <= 1e14;
        }

        private static double? NormalizeFrac(double? raw)
        {
            if (!raw.HasValue || double.IsNaN(raw.Value) || double.IsInfinity(raw.Value)) return null;
            double v = raw.Value > 1.001 ? raw.Value / 100.0 : raw.Value;
            return Clamp(v, 0.0, 1.0);
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}

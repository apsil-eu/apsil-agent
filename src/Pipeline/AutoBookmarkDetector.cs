using System;
using System.Collections.Generic;
using Apsil.Agent.Common;

namespace Apsil.Agent.Pipeline
{
    public sealed class AutoBookmarkDetector
    {
        public const double CooldownMs = 10000.0;
        public const double LowShieldThreshold = 0.25;
        public const double HighGThreshold = 8.0;

        private const string TagMissileIncoming = "MISSILE_INCOMING";
        private const string TagLowShield = "LOW_SHIELD";
        private const string TagHighG = "HIGH_G";
        private const string TagActorDowned = "ACTOR_DOWNED";
        private const string TagActorDead = "ACTOR_DEAD";

        private readonly Dictionary<string, double> _lastEmittedByCategory = new Dictionary<string, double>(5, StringComparer.Ordinal);
        private double? _prevShieldLevel;

        public void Reset()
        {
            _lastEmittedByCategory.Clear();
            _prevShieldLevel = null;
        }

        public void ApplyToFrame(double monotonicMs, UnifiedTelemetryFrame frame, bool enabled)
        {
            if (!enabled || frame == null) return;
            List<string> emitted = Detect(monotonicMs, frame);
            if (emitted.Count == 0) return;
            if (frame.Events == null) frame.Events = new List<string>(emitted.Count);
            for (int i = 0; i < emitted.Count; i++)
            {
                string marker = emitted[i];
                if (!ContainsExact(frame.Events, marker))
                {
                    frame.Events.Add(marker);
                }
            }
        }

        public List<string> Detect(double monotonicMs, UnifiedTelemetryFrame frame)
        {
            List<string> emitted = new List<string>(4);
            if (frame == null) return emitted;

            // 1. MISSILE_INCOMING (combat events or native events)
            if (ContainsEventToken(frame.CombatEvents, "MISSILE_INCOMING") ||
                ContainsEventToken(frame.Events, "MISSILE_INCOMING"))
            {
                TryEmit(emitted, TagMissileIncoming, monotonicMs);
            }

            // 2. Shield drop transition >= 0.25 -> < 0.25
            double? curShield = ResolveShieldRatio(frame.Vehicle);
            if (curShield.HasValue)
            {
                if (_prevShieldLevel.HasValue &&
                    _prevShieldLevel.Value >= LowShieldThreshold &&
                    curShield.Value < LowShieldThreshold)
                {
                    TryEmit(emitted, TagLowShield, monotonicMs);
                }
                _prevShieldLevel = curShield.Value;
            }

            // 3. High-G maneuver (GCurrent >= 8.0)
            if (frame.Movement != null && frame.Movement.GCurrent.HasValue)
            {
                double g = frame.Movement.GCurrent.Value;
                if (!double.IsNaN(g) && !double.IsInfinity(g) && g >= HighGThreshold)
                {
                    TryEmit(emitted, TagHighG, monotonicMs);
                }
            }

            // 4. ACTOR_DOWNED / ACTOR_DEAD
            if (ContainsEventToken(frame.Events, "ACTOR_DOWNED") ||
                ContainsEventToken(frame.CombatEvents, "ACTOR_DOWNED"))
            {
                TryEmit(emitted, TagActorDowned, monotonicMs);
            }
            if (ContainsEventToken(frame.Events, "ACTOR_DEAD") ||
                ContainsEventToken(frame.CombatEvents, "ACTOR_DEAD"))
            {
                TryEmit(emitted, TagActorDead, monotonicMs);
            }

            return emitted;
        }

        private void TryEmit(List<string> emitted, string tag, double monotonicMs)
        {
            double lastMs;
            if (_lastEmittedByCategory.TryGetValue(tag, out lastMs) && (monotonicMs - lastMs) < CooldownMs)
            {
                return;
            }
            _lastEmittedByCategory[tag] = monotonicMs;
            emitted.Add("AUTO_BOOKMARK:" + tag);
        }

        private static double? ResolveShieldRatio(VehicleSection vehicle)
        {
            if (vehicle == null) return null;
            if (vehicle.ShieldLevel.HasValue && IsUnitRatio(vehicle.ShieldLevel.Value))
            {
                return vehicle.ShieldLevel.Value;
            }
            if (vehicle.ShieldFaces != null && vehicle.ShieldFaces.Count > 0)
            {
                double minFace = double.MaxValue;
                bool found = false;
                for (int i = 0; i < vehicle.ShieldFaces.Count; i++)
                {
                    double f = vehicle.ShieldFaces[i];
                    if (IsUnitRatio(f) && f < minFace)
                    {
                        minFace = f;
                        found = true;
                    }
                }
                if (found) return minFace;
            }
            return null;
        }

        private static bool IsUnitRatio(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0.0 && value <= 1.0;
        }

        private static bool ContainsEventToken(IList<string> list, string token)
        {
            if (list == null || list.Count == 0 || string.IsNullOrEmpty(token)) return false;
            for (int i = 0; i < list.Count; i++)
            {
                string item = list[i];
                if (!string.IsNullOrEmpty(item) && item.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsExact(IList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}

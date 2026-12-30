using System;
using System.Collections.Generic;
using Apsil.Agent.Common;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Pipeline
{
    internal static class GrpcFrameMapper
    {
        public static void PopulateGrpcFields(
            UnifiedTelemetryFrame frame,
            TelemetryStreamResponse grpc,
            ulong grpcSeq,
            double? grpcAgeMs,
            double monotonicMs,
            CombatEventDetector combatDetector,
            out double? grpcSpeedMps,
            out string qtState)
        {
            grpcSpeedMps = null;
            qtState = null;

            frame.SourceStatus.GrpcSeq = grpcSeq;
            frame.SourceStatus.GrpcAgeMs = grpcAgeMs;

            if (grpc.Header != null)
            {
                frame.GrpcGameTimeUnixMs = grpc.Header.GameTimeUnixMs;
            }

            if (grpc.Game != null)
            {
                PopulateGame(frame, grpc.Game);
            }

            if (grpc.Actor != null)
            {
                PopulateActor(frame, grpc.Actor);
            }

            if (grpc.Vehicle != null && grpc.Vehicle.State != null)
            {
                PopulateVehicle(frame, grpc.Vehicle.State, out grpcSpeedMps, out qtState);
            }

            if (grpc.Weapons != null)
            {
                PopulateWeapons(frame, grpc.Weapons);
            }

            if (grpc.ForceFeedback != null)
            {
                frame.Vehicle.Gunfire = grpc.ForceFeedback.Gunfire;
            }

            if (combatDetector != null)
            {
                frame.CombatEvents = combatDetector.Detect(monotonicMs, frame, frame.Events);
            }
        }

        private static void PopulateGame(UnifiedTelemetryFrame frame, GameFrame game)
        {
            if (game.State != GameState.Unspecified)
            {
                frame.Game.State = ProtoEnumNames.Format(game.State);
            }
            if (!string.IsNullOrEmpty(game.GameMode))
            {
                frame.Game.GameMode = game.GameMode;
            }
            frame.Game.MenuOpen = game.MenuOpen;
            if (game.Debug != null)
            {
                if (game.Debug.UniverseTimeUnixMs > 0)
                {
                    frame.UniverseTimeUnixMs = game.Debug.UniverseTimeUnixMs;
                }
                if (game.Debug.HasShardId && !string.IsNullOrEmpty(game.Debug.ShardId))
                {
                    frame.Identity.ShardId = game.Debug.ShardId;
                }
                if (game.Debug.HasShardName && !string.IsNullOrEmpty(game.Debug.ShardName))
                {
                    frame.Game.ShardName = game.Debug.ShardName;
                }
            }
        }

        private static void PopulateActor(UnifiedTelemetryFrame frame, ActorFrame actor)
        {
            ActorState aState = actor.State;
            ActorVitals aVitals = actor.Vitals;
            ActorEnvironment aEnv = actor.Environment;

            if (aState != null)
            {
                if (!string.IsNullOrEmpty(aState.PlayerName))
                {
                    frame.Identity.PlayerName = aState.PlayerName;
                }
                if (aState.Location != null)
                {
                    if (aState.Location.Hierarchy != null)
                    {
                        for (int i = 0; i < aState.Location.Hierarchy.Count; i++)
                        {
                            LocationName ln = aState.Location.Hierarchy[i];
                            if (ln == null) continue;
                            string name = !string.IsNullOrEmpty(ln.Id) ? ln.Id : ln.DisplayName;
                            if (!string.IsNullOrEmpty(name))
                            {
                                frame.Location.Hierarchy.Add(name);
                            }
                        }
                    }
                    if (aState.Location.Jurisdiction != null)
                    {
                        LocationName j = aState.Location.Jurisdiction;
                        string jName = !string.IsNullOrEmpty(j.DisplayName) ? j.DisplayName : j.Id;
                        if (!string.IsNullOrEmpty(jName))
                        {
                            frame.Location.Jurisdiction = jName;
                        }
                    }
                    frame.Location.ArmisticeZone = aState.Location.ArmisticeZone;
                }

                frame.Actor.Locomotion = ProtoEnumNames.Format(aState.Locomotion);
                frame.Actor.CrewRole = ProtoEnumNames.Format(aState.CrewRole);
                frame.Actor.SeatName = !string.IsNullOrEmpty(aState.SeatName) ? aState.SeatName : null;
                if (aState.HasOperatorMode)
                {
                    frame.Actor.OperatorMode = ProtoEnumNames.Format(aState.OperatorMode);
                }
            }

            if (aVitals != null)
            {
                if (aVitals.Health != null)
                {
                    frame.Actor.Health = aVitals.Health.Current;
                    frame.Actor.HealthMax = aVitals.Health.Max;
                }
                if (aVitals.Oxygen != null)
                {
                    frame.Actor.Oxygen = aVitals.Oxygen.Current;
                }
                frame.Actor.HeartRate = aVitals.HeartRate;
                frame.Actor.Gravity = aVitals.Gravity;
                frame.Actor.Pressure = aVitals.Pressure;
            }

            if (aEnv != null)
            {
                frame.Actor.ExternalTempC = aEnv.ExternalTemperature;
                frame.Actor.Breathable = aEnv.BreathableAtmosphere;
            }
        }

        private static void PopulateVehicle(
            UnifiedTelemetryFrame frame,
            VehicleState vState,
            out double? grpcSpeedMps,
            out string qtState)
        {
            grpcSpeedMps = null;
            qtState = null;

            frame.Vehicle.Name = !string.IsNullOrEmpty(vState.Name) ? vState.Name : null;
            frame.Vehicle.ClassName = !string.IsNullOrEmpty(vState.ClassName) ? vState.ClassName : null;
            if (vState.Type != VehicleType.Unspecified)
            {
                frame.Vehicle.Type = ProtoEnumNames.Format(vState.Type);
            }
            if (vState.Doors != null && vState.Doors.OpenState != DoorOpenState.Unspecified)
            {
                frame.Vehicle.DoorsOpen = ProtoEnumNames.Format(vState.Doors.OpenState);
            }
            if (vState.Power != null)
            {
                frame.Vehicle.GravityGenerators = vState.Power.GravityGenerators;
                frame.Vehicle.LifeSupport = vState.Power.LifeSupport;
            }
            if (vState.MasterMode != null)
            {
                frame.Vehicle.MasterMode = ProtoEnumNames.Format(vState.MasterMode.Mode);
                frame.Combat.MasterModeSpooled = vState.MasterMode.Spooled;
            }
            if (vState.Annunciators != null)
            {
                frame.Combat.AnnHit = CombatEventDetector.FormatShortAnnunciator(vState.Annunciators.Hit);
                frame.Combat.AnnMisl = CombatEventDetector.FormatShortAnnunciator(vState.Annunciators.Misl);
                frame.Combat.AnnRadr = CombatEventDetector.FormatShortAnnunciator(vState.Annunciators.Radr);
                frame.Combat.AnnProx = CombatEventDetector.FormatShortAnnunciator(vState.Annunciators.Prox);
                frame.Combat.AnnShld = CombatEventDetector.FormatShortAnnunciator(vState.Annunciators.Shld);
                frame.Combat.AnnWpn = CombatEventDetector.FormatShortAnnunciator(vState.Annunciators.Wpn);
                frame.Combat.AnnThr = CombatEventDetector.FormatShortAnnunciator(vState.Annunciators.Thr);
            }
            if (vState.HasHealth)
            {
                frame.Vehicle.Health = vState.Health;
            }
            if (vState.Shields != null)
            {
                frame.Vehicle.ShieldLevel = vState.Shields.Level;
                if (vState.Shields.Faces != null)
                {
                    for (int i = 0; i < vState.Shields.Faces.Count; i++)
                    {
                        frame.Vehicle.ShieldFaces.Add(vState.Shields.Faces[i]);
                    }
                }
            }
            if (vState.QuantumTravel != null)
            {
                qtState = ProtoEnumNames.Format(vState.QuantumTravel.State);
                frame.Vehicle.QtState = qtState;
                if (vState.QuantumTravel.Destination != null)
                {
                    string dest = !string.IsNullOrEmpty(vState.QuantumTravel.Destination.DisplayName)
                        ? vState.QuantumTravel.Destination.DisplayName
                        : vState.QuantumTravel.Destination.Id;
                    frame.Vehicle.QtDestination = !string.IsNullOrEmpty(dest) ? dest : null;
                }
            }

            if (vState.Flight != null)
            {
                VehicleFlightState fs = vState.Flight.State;
                if (fs != null)
                {
                    frame.Movement.IsLanded = fs.IsLanded;
                    if (fs.HasGear) frame.Movement.Gear = ProtoEnumNames.Format(fs.Gear);
                    if (fs.HasVtol) frame.Movement.Vtol = ProtoEnumNames.Format(fs.Vtol);
                }

                VehicleFlightSettings fset = vState.Flight.Settings;
                if (fset != null && fset.IfcsCoupled != null)
                {
                    frame.Movement.IfcsCoupled = fset.IfcsCoupled.Active;
                }

                VehicleFlightInstruments inst = vState.Flight.Instruments;
                if (inst != null)
                {
                    grpcSpeedMps = inst.Speed;
                    frame.Movement.GrpcSpeedMps = inst.Speed;
                    frame.Movement.VerticalSpeedMps = inst.VerticalSpeedIndicator;
                    frame.Movement.HeadingDeg = inst.Heading;
                    if (inst.GMeter != null) frame.Movement.GCurrent = inst.GMeter.Current;
                    if (inst.Boost != null)
                    {
                        frame.Movement.BoostEngaged = inst.Boost.Engaged;
                        frame.Movement.BoostReserves = inst.Boost.Reserves;
                    }
                }
            }
        }

        private static void PopulateWeapons(UnifiedTelemetryFrame frame, WeaponsFrame weapons)
        {
            frame.Combat.WeaponPreset = !string.IsNullOrEmpty(weapons.PresetName)
                ? weapons.PresetName
                : null;
            if (weapons.Weapons != null)
            {
                int total = weapons.Weapons.Count;
                int powered = 0;
                int ready = 0;
                for (int i = 0; i < total; i++)
                {
                    WeaponState ws = weapons.Weapons[i];
                    if (ws == null) continue;
                    if (ws.IsPowered) powered++;
                    if (ws.ReadyToFire) ready++;
                }
                frame.Combat.WeaponsTotal = total;
                frame.Combat.WeaponsPowered = powered;
                frame.Combat.WeaponsReady = ready;
            }
            if (weapons.Countermeasures != null)
            {
                for (int i = 0; i < weapons.Countermeasures.Count; i++)
                {
                    Countermeasures cm = weapons.Countermeasures[i];
                    if (cm == null) continue;
                    if (cm.Type == CountermeasureType.Decoy)
                    {
                        frame.Combat.DecoyCount = (int)cm.Amount;
                    }
                    else if (cm.Type == CountermeasureType.Noise)
                    {
                        frame.Combat.NoiseCount = (int)cm.Amount;
                    }
                }
            }
        }

        public static void ApplyRadarAltitudeFallback(UnifiedTelemetryFrame frame, bool grpcConnected, TelemetryStreamResponse grpc)
        {
            if (frame.Location.AglM.HasValue || !grpcConnected || grpc == null ||
                grpc.Vehicle == null || grpc.Vehicle.State == null ||
                grpc.Vehicle.State.Flight == null || grpc.Vehicle.State.Flight.Instruments == null)
            {
                return;
            }
            float ra = grpc.Vehicle.State.Flight.Instruments.RadarAltitude;
            if (!float.IsNaN(ra) && !float.IsInfinity(ra) && ra > -100000.0f && ra < 10000000.0f)
            {
                frame.Location.AglM = ra;
            }
        }

        public static LivePerfDiagRaw ExtractDebugInfo(TelemetryStreamResponse grpc, double monotonicMs, DateTime utcNow, bool inMenuOrLoading)
        {
            if (grpc == null || grpc.Game == null || grpc.Game.Debug == null) return null;
            GameDebugInfo d = grpc.Game.Debug;
            LivePerfDiagRaw raw = new LivePerfDiagRaw
            {
                MonotonicMs = monotonicMs,
                UtcNow = utcNow,
                InMenuOrLoading = inMenuOrLoading,
                Fps = d.Fps,
                FrameTimeMs = d.FrameTimeMs,
                MainThreadMs = d.MainThreadMs,
                RenderThreadMs = d.RenderThreadMs,
                HasGpuMs = d.HasGpuMs,
                GpuMs = d.GpuMs
            };
            if (d.Vram != null)
            {
                raw.HasVram = true;
                raw.VramUsedMb = d.Vram.UsedMb;
                raw.VramBudgetMb = d.Vram.BudgetMb;
            }
            if (d.Network != null)
            {
                raw.HasNetwork = true;
                raw.PingMs = d.Network.PingMs;
                raw.PacketLossPct = d.Network.PacketLossPercent;
                raw.BitsPerSecondIn = d.Network.BitsPerSecondIn;
                raw.BitsPerSecondOut = d.Network.BitsPerSecondOut;
            }
            if (d.Server != null)
            {
                raw.HasServer = true;
                raw.ServerFps = d.Server.Fps;
                raw.ServerMinFrameMs = d.Server.MinFrameTimeMs;
                raw.ServerMaxFrameMs = d.Server.MaxFrameTimeMs;
                raw.ServerHitchCount = d.Server.HitchCount;
            }
            return raw;
        }

        public static LiveActorVitalsProbe ExtractActorVitalsProbe(TelemetryStreamResponse grpc)
        {
            if (grpc == null) return null;
            ActorVitals v = grpc.Actor != null ? grpc.Actor.Vitals : null;
            ActorEnvironment env = grpc.Actor != null ? grpc.Actor.Environment : null;
            ActorState aState = grpc.Actor != null ? grpc.Actor.State : null;
            VehicleFlightSettings fset = (grpc.Vehicle != null && grpc.Vehicle.State != null && grpc.Vehicle.State.Flight != null)
                ? grpc.Vehicle.State.Flight.Settings
                : null;
            if (v == null && env == null && aState == null && fset == null) return null;

            string gm = (grpc.Game != null && !string.IsNullOrWhiteSpace(grpc.Game.GameMode))
                ? grpc.Game.GameMode.Trim()
                : string.Empty;
            bool isPu = string.Equals(gm, "SC_Default", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(gm, "PU", StringComparison.OrdinalIgnoreCase);

            LiveActorVitalsProbe p = new LiveActorVitalsProbe
            {
                Available = v != null || env != null,
                Locomotion = aState != null ? ProtoEnumNames.Format(aState.Locomotion) : null,
                CrimeStat = aState != null ? (uint?)aState.CrimeStat : null,
                IsPuMode = isPu
            };
            if (v != null)
            {
                p.IntoxicationLevel = v.IntoxicationLevel;
                p.HeartRate = v.HeartRate;
                if (v.Oxygen != null)
                {
                    p.OxygenCurrent = v.Oxygen.Current;
                    p.OxygenMax = v.Oxygen.Max;
                }
                p.HungerFrac = NormalizeGaugeFrac(v.Hunger);
                p.ThirstFrac = NormalizeGaugeFrac(v.Thirst);
            }
            if (env != null)
            {
                p.Breathable = env.BreathableAtmosphere;
            }
            if (fset != null)
            {
                if (fset.IfcsGSafe != null) p.IfcsGSafeActive = fset.IfcsGSafe.Active;
                p.IfcsGSafeDisabledByBoost = fset.IfcsGSafeDisabledByBoost;
            }
            return p;
        }

        private static double? NormalizeGaugeFrac(Gauge g)
        {
            if (g == null) return null;
            double raw = g.Max > 0.001f
                ? (g.Current / (double)g.Max)
                : (g.Current > 1.001f ? (g.Current / 100.0) : (double)g.Current);
            if (double.IsNaN(raw) || double.IsInfinity(raw)) return null;
            return Math.Max(0.0, Math.Min(1.0, raw));
        }
    }
}

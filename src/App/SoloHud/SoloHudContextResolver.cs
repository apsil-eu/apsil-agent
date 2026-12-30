using System;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    public enum SoloHudLens
    {
        Hidden = 0,
        Dogfight = 1,
        Racing = 2,
        NavQuantum = 3,
        FpsEva = 4
    }

    /// <summary>
    /// Resolves the active contextual Solo HUD lens from live UnifiedTelemetryFrame fields
    /// (Game.GameMode, Actor.Locomotion, Vehicle.MasterMode, Vehicle.QtState), or honors
    /// manual lens overrides. Also produces rich synthetic frames for off-game Preview mode.
    /// </summary>
    public static class SoloHudContextResolver
    {
        public static SoloHudLens Resolve(UnifiedTelemetryFrame frame, SoloHudLensMode mode)
        {
            if (frame != null && frame.Game != null)
            {
                if (frame.Game.MenuOpen == true) return SoloHudLens.Hidden;
                if (ContainsAny(Upper(frame.Game.State), "MENU", "LOADING", "FRONTEND", "DISCONNECTED"))
                    return SoloHudLens.Hidden;
            }

            if (mode == SoloHudLensMode.Dogfight) return SoloHudLens.Dogfight;
            if (mode == SoloHudLensMode.Racing) return SoloHudLens.Racing;
            if (mode == SoloHudLensMode.NavQuantum) return SoloHudLens.NavQuantum;
            if (mode == SoloHudLensMode.FpsEva) return SoloHudLens.FpsEva;

            if (frame == null) return SoloHudLens.Hidden;

            string gameMode = frame.Game != null ? Upper(frame.Game.GameMode) : string.Empty;
            string loco = frame.Actor != null ? Upper(frame.Actor.Locomotion) : string.Empty;
            string masterMode = frame.Vehicle != null ? Upper(frame.Vehicle.MasterMode) : string.Empty;
            string qtState = frame.Vehicle != null ? Upper(frame.Vehicle.QtState) : string.Empty;

            bool isOnFootOrEva = ContainsAny(loco, "ON_FOOT", "EVA", "ZERO_G", "PRONE", "CROUCH", "DOWNED", "DEAD");
            bool isSeated = ContainsAny(loco, "SEATED", "PILOT", "VEHICLE", "TURRET", "GUNNER", "CREW");

            if (!isOnFootOrEva && ContainsAny(gameMode, "RACE", "RACING", "SCRAMBLE")) return SoloHudLens.Racing;
            if (!isSeated && ContainsAny(gameMode, "GUNRUSH", "ELIMINATION")) return SoloHudLens.FpsEva;
            if (isOnFootOrEva) return SoloHudLens.FpsEva;
            if (IsActiveQtState(qtState) || ContainsAny(masterMode, "NAV")) return SoloHudLens.NavQuantum;
            if (isSeated || ContainsAny(masterMode, "SCM") ||
                ContainsAny(gameMode, "DOGFIGHT", "SWARM", "BATTLE", "FREEFLIGHT", "DUEL", "VANDUUL", "PIRATE"))
                return SoloHudLens.Dogfight;

            return SoloHudLens.Hidden;
        }

        public static SoloHudLens ResolvePreviewLens(SoloHudLensMode mode)
        {
            if (mode == SoloHudLensMode.Racing) return SoloHudLens.Racing;
            if (mode == SoloHudLensMode.NavQuantum) return SoloHudLens.NavQuantum;
            if (mode == SoloHudLensMode.FpsEva) return SoloHudLens.FpsEva;
            return SoloHudLens.Dogfight;
        }

        public static UnifiedTelemetryFrame BuildPreviewFrame(SoloHudLens lens)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
            {
                SessionId = "solo-hud-preview",
                FrameSeq = 1UL,
                TimestampUtc = "2026-12-24T12:00:00Z"
            };
            f.SourceStatus.OcrOk = true;
            f.SourceStatus.GrpcConnected = true;

            switch (lens)
            {
                case SoloHudLens.Dogfight:
                    f.Game.State = "IN_GAME";
                    f.Game.GameMode = "AC_SquadronBattle";
                    f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                    f.Actor.CrewRole = "ACTOR_CREW_ROLE_PILOT";
                    f.Vehicle.ClassName = "AEGS_Gladius";
                    f.Vehicle.MasterMode = "SCM";
                    f.Vehicle.Health = 0.84;
                    f.Vehicle.ShieldLevel = 0.53;
                    f.Vehicle.ShieldFaces.AddRange(new double[] { 0.82, 0.45, 0.61, 0.22 });
                    f.Movement.OcrSpeedMps = 212.0;
                    f.Movement.GCurrent = 6.4;
                    f.Movement.BoostReserves = 0.22;
                    f.Movement.BoostEngaged = true;
                    f.Movement.IfcsCoupled = true;
                    f.Movement.Gear = "UP";
                    f.Movement.Vtol = "OFF";
                    f.Combat.DecoyCount = 14;
                    f.Combat.NoiseCount = 4;
                    f.Combat.AnnMisl = "MAJ_F";
                    f.Combat.AnnHit = "WARN";
                    f.Combat.AnnProx = "INFO";
                    f.Combat.AnnShld = "CRIT";
                    f.Combat.AnnWpn = "OFF";
                    f.Combat.WeaponsTotal = 3;
                    f.Combat.WeaponsReady = 3;
                    break;

                case SoloHudLens.Racing:
                    f.Game.State = "IN_GAME";
                    f.Game.GameMode = "AC_ClassicRace";
                    f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                    f.Vehicle.ClassName = "MISC_Razor_EX";
                    f.Vehicle.MasterMode = "SCM";
                    f.Vehicle.Health = 1.0;
                    f.Vehicle.ShieldLevel = 1.0;
                    f.Movement.OcrSpeedMps = 418.0;
                    f.Movement.GrpcSpeedMps = 416.0;
                    f.Movement.OcrVelocityMps = new Vec3(210.0, 361.0, 0.0);
                    f.Movement.GCurrent = 9.2;
                    f.Movement.BoostReserves = 0.62;
                    f.Movement.BoostEngaged = true;
                    f.Movement.HeadingDeg = 18.0;
                    f.Movement.IfcsCoupled = false;
                    f.Look.CamDir = new Vec3(3.0, 48.0, 42.5);
                    break;

                case SoloHudLens.NavQuantum:
                    f.Game.State = "IN_GAME";
                    f.Game.GameMode = "PU";
                    f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                    f.Location.CurrentLocation = "microTech Orbit";
                    f.Location.Planet = "Stanton4";
                    f.Location.AglM = 1245.0;
                    f.Vehicle.ClassName = "RSI_Zeus_CL";
                    f.Vehicle.MasterMode = "NAV";
                    f.Vehicle.QtState = "CALIBRATING 68%";
                    f.Vehicle.QtDestination = "Port Tressler";
                    f.Movement.OcrSpeedMps = 820.0;
                    f.Movement.VerticalSpeedMps = 14.5;
                    f.Movement.Gear = "DOWN";
                    f.Movement.Vtol = "ON";
                    f.Movement.IfcsCoupled = true;
                    f.Movement.BoostReserves = 0.91;
                    break;

                case SoloHudLens.FpsEva:
                    f.Game.State = "IN_GAME";
                    f.Game.GameMode = "PU";
                    f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_EVA";
                    f.Actor.Health = 78.0;
                    f.Actor.HealthMax = 100.0;
                    f.Actor.Oxygen = 0.42;
                    f.Actor.Gravity = 0.0;
                    f.Actor.Breathable = false;
                    f.Actor.Pressure = 0.0;
                    f.Actor.ExternalTempC = -165.0;
                    f.Location.CurrentLocation = "Security Post Kareah";
                    f.Location.ArmisticeZone = false;
                    f.Location.Jurisdiction = "Crusader (CS 2)";
                    break;

                default:
                    f.Game.State = "MAIN_MENU";
                    f.Game.MenuOpen = true;
                    break;
            }
            return f;
        }

        public static string ResolveModeBadge(UnifiedTelemetryFrame frame)
        {
            if (frame == null) return "SCM \u00B7 GUNS";
            string masterMode = frame.Vehicle != null ? Upper(frame.Vehicle.MasterMode) : string.Empty;
            string qtState = frame.Vehicle != null ? Upper(frame.Vehicle.QtState) : string.Empty;
            string opMode = frame.Actor != null ? Upper(frame.Actor.OperatorMode) : string.Empty;

            if (IsActiveQtState(qtState) || ContainsAny(opMode, "QUANTUM")) return "NAV \u00B7 QT";
            if (ContainsAny(masterMode, "NAV")) return "NAV \u00B7 FLT";
            if (ContainsAny(opMode, "MISSILE")) return "SCM \u00B7 MSL";
            if (ContainsAny(opMode, "TURRET")) return "SCM \u00B7 TURRET";
            if (ContainsAny(opMode, "SCAN")) return "SCM \u00B7 SCAN";
            if (ContainsAny(opMode, "MINING")) return "SCM \u00B7 MINE";
            if (ContainsAny(opMode, "SALVAGE")) return "SCM \u00B7 SALV";
            return "SCM \u00B7 GUNS";
        }

        private static bool IsActiveQtState(string qtState)
        {
            if (string.IsNullOrWhiteSpace(qtState)) return false;
            string u = Upper(qtState);
            if (u == "0" || ContainsAny(u, "OFF", "IDLE", "UNSPECIFIED", "NONE", "DISABLED", "INACTIVE"))
            {
                return false;
            }
            return ContainsAny(u, "ALIGN", "SPOOL", "CALIBR", "TRAVELING", "ENGAG", "COOLDOWN", "JUMP", "%");
        }

        private static string Upper(string s)
        {
            return string.IsNullOrWhiteSpace(s) ? string.Empty : s.Trim().ToUpperInvariant();
        }

        private static bool ContainsAny(string text, params string[] needles)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < needles.Length; i++)
            {
                if (text.IndexOf(needles[i], StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }
    }
}

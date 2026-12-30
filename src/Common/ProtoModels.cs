using System;
using System.Collections.Generic;
using System.Globalization;

namespace Apsil.Agent.Common
{
    public enum VehicleComponentDeploymentState
    {
        Unspecified = 0,
        Retracted = 1,
        Deploying = 2,
        Deployed = 3,
        Retracting = 4
    }

    public enum VehicleType
    {
        Unspecified = 0,
        Spaceship = 1,
        Ground = 2,
        Gravlev = 3,
        Boat = 4
    }

    public enum VehicleMasterMode
    {
        Unspecified = 0,
        Navigation = 1,
        Scm = 2,
        Stealth = 3
    }

    public enum ActorLocomotionState
    {
        Unspecified = 0,
        OnFoot = 1,
        Eva = 2,
        Seated = 3
    }

    public enum ActorCrewRole
    {
        Unspecified = 0,
        Pilot = 1,
        Gunner = 2,
        Crew = 3
    }

    public enum ActorOperatorMode
    {
        Unspecified = 0,
        Inactive = 1,
        Flight = 2,
        Combat = 3,
        Turret = 4,
        Missile = 5,
        Scanning = 6,
        Mining = 7,
        QuantumNavigation = 8,
        Refuel = 9,
        Salvage = 11
    }

    public enum QuantumTravelState
    {
        Unspecified = 0,
        Off = 1,
        Idle = 2,
        Aligning = 3,
        Traveling = 4,
        Cooldown = 5
    }

    public enum GameState
    {
        Unspecified = 0,
        FrontEnd = 1,
        Loading = 2,
        InGame = 3
    }

    public enum DoorOpenState
    {
        Unspecified = 0,
        Opened = 1,
        Closed = 2
    }

    public enum DoorLockState
    {
        Unspecified = 0,
        Unlocked = 1,
        Locked = 2
    }

    public enum AnnunciatorState
    {
        Unspecified = 0,
        Nominal = 1,
        Off = 2,
        MinorFlashing = 3,
        MinorOn = 4,
        MajorFlashing = 5,
        MajorOn = 6
    }

    public enum CountermeasureType
    {
        Unspecified = 0,
        Decoy = 1,
        Noise = 2
    }

    public enum GameEventType
    {
        Unspecified = 0,
        ActorSpawn = 1,
        ActorDead = 2,
        ActorEnterSeat = 3,
        ActorLeaveSeat = 4,
        ActorRespawn = 5,
        ActorDowned = 6
    }

    public static class ProtoEnumNames
    {
        public static string Format(VehicleComponentDeploymentState value)
        {
            switch (value)
            {
                case VehicleComponentDeploymentState.Unspecified: return "VEHICLE_COMPONENT_DEPLOYMENT_STATE_UNSPECIFIED";
                case VehicleComponentDeploymentState.Retracted: return "VEHICLE_COMPONENT_DEPLOYMENT_STATE_RETRACTED";
                case VehicleComponentDeploymentState.Deploying: return "VEHICLE_COMPONENT_DEPLOYMENT_STATE_DEPLOYING";
                case VehicleComponentDeploymentState.Deployed: return "VEHICLE_COMPONENT_DEPLOYMENT_STATE_DEPLOYED";
                case VehicleComponentDeploymentState.Retracting: return "VEHICLE_COMPONENT_DEPLOYMENT_STATE_RETRACTING";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(VehicleType value)
        {
            switch (value)
            {
                case VehicleType.Unspecified: return "VEHICLE_TYPE_UNSPECIFIED";
                case VehicleType.Spaceship: return "VEHICLE_TYPE_SPACESHIP";
                case VehicleType.Ground: return "VEHICLE_TYPE_GROUND";
                case VehicleType.Gravlev: return "VEHICLE_TYPE_GRAVLEV";
                case VehicleType.Boat: return "VEHICLE_TYPE_BOAT";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(VehicleMasterMode value)
        {
            switch (value)
            {
                case VehicleMasterMode.Unspecified: return "VEHICLE_MASTER_MODE_UNSPECIFIED";
                case VehicleMasterMode.Navigation: return "VEHICLE_MASTER_MODE_NAVIGATION";
                case VehicleMasterMode.Scm: return "VEHICLE_MASTER_MODE_SCM";
                case VehicleMasterMode.Stealth: return "VEHICLE_MASTER_MODE_STEALTH";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string FormatShort(VehicleMasterMode value)
        {
            switch (value)
            {
                case VehicleMasterMode.Unspecified: return "UNSPECIFIED";
                case VehicleMasterMode.Navigation: return "NAVIGATION";
                case VehicleMasterMode.Scm: return "SCM";
                case VehicleMasterMode.Stealth: return "STEALTH";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(ActorLocomotionState value)
        {
            switch (value)
            {
                case ActorLocomotionState.Unspecified: return "ACTOR_LOCOMOTION_STATE_UNSPECIFIED";
                case ActorLocomotionState.OnFoot: return "ACTOR_LOCOMOTION_STATE_ON_FOOT";
                case ActorLocomotionState.Eva: return "ACTOR_LOCOMOTION_STATE_EVA";
                case ActorLocomotionState.Seated: return "ACTOR_LOCOMOTION_STATE_SEATED";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string FormatShort(ActorLocomotionState value)
        {
            switch (value)
            {
                case ActorLocomotionState.Unspecified: return "NONE";
                case ActorLocomotionState.OnFoot: return "ON_FOOT";
                case ActorLocomotionState.Eva: return "EVA";
                case ActorLocomotionState.Seated: return "SEATED";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(ActorCrewRole value)
        {
            switch (value)
            {
                case ActorCrewRole.Unspecified: return "ACTOR_CREW_ROLE_UNSPECIFIED";
                case ActorCrewRole.Pilot: return "ACTOR_CREW_ROLE_PILOT";
                case ActorCrewRole.Gunner: return "ACTOR_CREW_ROLE_GUNNER";
                case ActorCrewRole.Crew: return "ACTOR_CREW_ROLE_CREW";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string FormatShort(ActorCrewRole value)
        {
            switch (value)
            {
                case ActorCrewRole.Unspecified: return "NONE";
                case ActorCrewRole.Pilot: return "PILOT";
                case ActorCrewRole.Gunner: return "GUNNER";
                case ActorCrewRole.Crew: return "CREW";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(ActorOperatorMode value)
        {
            switch (value)
            {
                case ActorOperatorMode.Unspecified: return "ACTOR_OPERATOR_MODE_UNSPECIFIED";
                case ActorOperatorMode.Inactive: return "ACTOR_OPERATOR_MODE_INACTIVE";
                case ActorOperatorMode.Flight: return "ACTOR_OPERATOR_MODE_FLIGHT";
                case ActorOperatorMode.Combat: return "ACTOR_OPERATOR_MODE_COMBAT";
                case ActorOperatorMode.Turret: return "ACTOR_OPERATOR_MODE_TURRET";
                case ActorOperatorMode.Missile: return "ACTOR_OPERATOR_MODE_MISSILE";
                case ActorOperatorMode.Scanning: return "ACTOR_OPERATOR_MODE_SCANNING";
                case ActorOperatorMode.Mining: return "ACTOR_OPERATOR_MODE_MINING";
                case ActorOperatorMode.QuantumNavigation: return "ACTOR_OPERATOR_MODE_QUANTUM_NAVIGATION";
                case ActorOperatorMode.Refuel: return "ACTOR_OPERATOR_MODE_REFUEL";
                case ActorOperatorMode.Salvage: return "ACTOR_OPERATOR_MODE_SALVAGE";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string FormatShort(ActorOperatorMode value)
        {
            switch (value)
            {
                case ActorOperatorMode.Unspecified: return "UNSPECIFIED";
                case ActorOperatorMode.Inactive: return "INACTIVE";
                case ActorOperatorMode.Flight: return "FLIGHT";
                case ActorOperatorMode.Combat: return "COMBAT";
                case ActorOperatorMode.Turret: return "TURRET";
                case ActorOperatorMode.Missile: return "MISSILE";
                case ActorOperatorMode.Scanning: return "SCANNING";
                case ActorOperatorMode.Mining: return "MINING";
                case ActorOperatorMode.QuantumNavigation: return "QUANTUM_NAVIGATION";
                case ActorOperatorMode.Refuel: return "REFUEL";
                case ActorOperatorMode.Salvage: return "SALVAGE";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(QuantumTravelState value)
        {
            switch (value)
            {
                case QuantumTravelState.Unspecified: return "QUANTUM_TRAVEL_STATE_UNSPECIFIED";
                case QuantumTravelState.Off: return "QUANTUM_TRAVEL_STATE_OFF";
                case QuantumTravelState.Idle: return "QUANTUM_TRAVEL_STATE_IDLE";
                case QuantumTravelState.Aligning: return "QUANTUM_TRAVEL_STATE_ALIGNING";
                case QuantumTravelState.Traveling: return "QUANTUM_TRAVEL_STATE_TRAVELING";
                case QuantumTravelState.Cooldown: return "QUANTUM_TRAVEL_STATE_COOLDOWN";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string FormatShort(QuantumTravelState value)
        {
            switch (value)
            {
                case QuantumTravelState.Unspecified: return "UNSPECIFIED";
                case QuantumTravelState.Off: return "OFF";
                case QuantumTravelState.Idle: return "IDLE";
                case QuantumTravelState.Aligning: return "ALIGNING";
                case QuantumTravelState.Traveling: return "TRAVELING";
                case QuantumTravelState.Cooldown: return "COOLDOWN";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(GameState value)
        {
            switch (value)
            {
                case GameState.Unspecified: return "GAME_STATE_UNSPECIFIED";
                case GameState.FrontEnd: return "GAME_STATE_FRONT_END";
                case GameState.Loading: return "GAME_STATE_LOADING";
                case GameState.InGame: return "GAME_STATE_IN_GAME";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string FormatShort(GameState value)
        {
            switch (value)
            {
                case GameState.Unspecified: return "NONE";
                case GameState.FrontEnd: return "FRONT_END";
                case GameState.Loading: return "LOADING";
                case GameState.InGame: return "IN_GAME";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(DoorOpenState value)
        {
            switch (value)
            {
                case DoorOpenState.Unspecified: return "DOOR_OPEN_STATE_UNSPECIFIED";
                case DoorOpenState.Opened: return "DOOR_OPEN_STATE_OPENED";
                case DoorOpenState.Closed: return "DOOR_OPEN_STATE_CLOSED";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(DoorLockState value)
        {
            switch (value)
            {
                case DoorLockState.Unspecified: return "DOOR_LOCK_STATE_UNSPECIFIED";
                case DoorLockState.Unlocked: return "DOOR_LOCK_STATE_UNLOCKED";
                case DoorLockState.Locked: return "DOOR_LOCK_STATE_LOCKED";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(AnnunciatorState value)
        {
            switch (value)
            {
                case AnnunciatorState.Unspecified: return "ANNUNCIATOR_STATE_UNSPECIFIED";
                case AnnunciatorState.Nominal: return "ANNUNCIATOR_STATE_NOMINAL";
                case AnnunciatorState.Off: return "ANNUNCIATOR_STATE_OFF";
                case AnnunciatorState.MinorFlashing: return "ANNUNCIATOR_STATE_MINOR_FLASHING";
                case AnnunciatorState.MinorOn: return "ANNUNCIATOR_STATE_MINOR_ON";
                case AnnunciatorState.MajorFlashing: return "ANNUNCIATOR_STATE_MAJOR_FLASHING";
                case AnnunciatorState.MajorOn: return "ANNUNCIATOR_STATE_MAJOR_ON";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(CountermeasureType value)
        {
            switch (value)
            {
                case CountermeasureType.Unspecified: return "COUNTERMEASURE_TYPE_UNSPECIFIED";
                case CountermeasureType.Decoy: return "COUNTERMEASURE_TYPE_DECOY";
                case CountermeasureType.Noise: return "COUNTERMEASURE_TYPE_NOISE";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }

        public static string Format(GameEventType value)
        {
            switch (value)
            {
                case GameEventType.Unspecified: return "GAME_EVENT_TYPE_UNSPECIFIED";
                case GameEventType.ActorSpawn: return "GAME_EVENT_TYPE_ACTOR_SPAWN";
                case GameEventType.ActorDead: return "GAME_EVENT_TYPE_ACTOR_DEAD";
                case GameEventType.ActorEnterSeat: return "GAME_EVENT_TYPE_ACTOR_ENTER_SEAT";
                case GameEventType.ActorLeaveSeat: return "GAME_EVENT_TYPE_ACTOR_LEAVE_SEAT";
                case GameEventType.ActorRespawn: return "GAME_EVENT_TYPE_ACTOR_RESPAWN";
                case GameEventType.ActorDowned: return "GAME_EVENT_TYPE_ACTOR_DOWNED";
                default: return "UNKNOWN_" + ((int)value).ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    public sealed class Availability
    {
        public bool Enabled { get; set; }
        public bool Active { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(2, StringComparer.Ordinal);
            d["enabled"] = Enabled;
            d["active"] = Active;
            return d;
        }
    }

    public sealed class Gauge
    {
        public float Current { get; set; }
        public float Max { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(2, StringComparer.Ordinal);
            d["current"] = Current;
            d["max"] = Max;
            return d;
        }
    }

    public sealed class VehicleDoorState
    {
        public DoorOpenState OpenState { get; set; }
        public DoorLockState LockState { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(2, StringComparer.Ordinal);
            d["open_state"] = ProtoEnumNames.Format(OpenState);
            d["lock_state"] = ProtoEnumNames.Format(LockState);
            return d;
        }
    }

    public sealed class VehicleFlightSettings
    {
        public Availability IfcsCoupled { get; set; }
        public Availability IfcsEsp { get; set; }
        public Availability IfcsGravityCompensation { get; set; }
        public Availability IfcsGSafe { get; set; }
        public Availability IfcsCruiseMode { get; set; }
        public bool IfcsSpacebreakEnablesBoost { get; set; }
        public Availability IfcsSpeedLimiter { get; set; }
        public Availability IfcsProximityAssist { get; set; }
        public Availability IfcsProximityAssistLanding { get; set; }
        public Availability IfcsStability { get; set; }
        public Availability IfcsCore { get; set; }
        public bool AdvancedHudEnabledScm { get; set; }
        public bool AdvancedHudEnabledNav { get; set; }
        public bool AdvancedHudLabels { get; set; }
        public bool CoursePrediction { get; set; }
        public Availability IfcsWindCompensation { get; set; }
        public bool IfcsGSafeDisabledByBoost { get; set; }
        public Availability IfcsCommandBehaviour { get; set; }
        public bool FlightLightAmplification { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(19, StringComparer.Ordinal);
            if (IfcsCoupled != null) d["ifcs_coupled"] = IfcsCoupled.ToJsonObject();
            if (IfcsEsp != null) d["ifcs_esp"] = IfcsEsp.ToJsonObject();
            if (IfcsGravityCompensation != null) d["ifcs_gravity_compensation"] = IfcsGravityCompensation.ToJsonObject();
            if (IfcsGSafe != null) d["ifcs_g_safe"] = IfcsGSafe.ToJsonObject();
            if (IfcsCruiseMode != null) d["ifcs_cruise_mode"] = IfcsCruiseMode.ToJsonObject();
            d["ifcs_spacebreak_enables_boost"] = IfcsSpacebreakEnablesBoost;
            if (IfcsSpeedLimiter != null) d["ifcs_speed_limiter"] = IfcsSpeedLimiter.ToJsonObject();
            if (IfcsProximityAssist != null) d["ifcs_proximity_assist"] = IfcsProximityAssist.ToJsonObject();
            if (IfcsProximityAssistLanding != null) d["ifcs_proximity_assist_landing"] = IfcsProximityAssistLanding.ToJsonObject();
            if (IfcsStability != null) d["ifcs_stability"] = IfcsStability.ToJsonObject();
            if (IfcsCore != null) d["ifcs_core"] = IfcsCore.ToJsonObject();
            d["advanced_hud_enabled_scm"] = AdvancedHudEnabledScm;
            d["advanced_hud_enabled_nav"] = AdvancedHudEnabledNav;
            d["advanced_hud_labels"] = AdvancedHudLabels;
            d["course_prediction"] = CoursePrediction;
            if (IfcsWindCompensation != null) d["ifcs_wind_compensation"] = IfcsWindCompensation.ToJsonObject();
            d["ifcs_g_safe_disabled_by_boost"] = IfcsGSafeDisabledByBoost;
            if (IfcsCommandBehaviour != null) d["ifcs_command_behaviour"] = IfcsCommandBehaviour.ToJsonObject();
            d["flight_light_amplification"] = FlightLightAmplification;
            return d;
        }
    }

    public sealed class VehicleFlightState
    {
        public bool IsLanded { get; set; }
        public bool HasGear { get; set; }
        public VehicleComponentDeploymentState Gear { get; set; }
        public bool HasVtol { get; set; }
        public VehicleComponentDeploymentState Vtol { get; set; }
        public bool HasTransformation { get; set; }
        public VehicleComponentDeploymentState Transformation { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(4, StringComparer.Ordinal);
            d["is_landed"] = IsLanded;
            if (HasGear) d["gear"] = ProtoEnumNames.Format(Gear);
            if (HasVtol) d["vtol"] = ProtoEnumNames.Format(Vtol);
            if (HasTransformation) d["transformation"] = ProtoEnumNames.Format(Transformation);
            return d;
        }
    }

    public sealed class VehicleThrusterBoost
    {
        public bool Engaged { get; set; }
        public float Output { get; set; }
        public float Reserves { get; set; }
        public bool Critical { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(4, StringComparer.Ordinal);
            d["engaged"] = Engaged;
            d["output"] = Output;
            d["reserves"] = Reserves;
            d["critical"] = Critical;
            return d;
        }
    }

    public sealed class VehicleFlightInstruments
    {
        public float Speed { get; set; }
        public float HydrogenFuel { get; set; }
        public bool HasQuantumFuel { get; set; }
        public float QuantumFuel { get; set; }
        public Gauge GMeter { get; set; }
        public VehicleThrusterBoost Boost { get; set; }
        public bool HasAltitude { get; set; }
        public float Altitude { get; set; }
        public float RadarAltitude { get; set; }
        public float VerticalSpeedIndicator { get; set; }
        public float AtmosphericDensity { get; set; }
        public float Heading { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(10, StringComparer.Ordinal);
            d["speed"] = Speed;
            d["hydrogen_fuel"] = HydrogenFuel;
            if (HasQuantumFuel) d["quantum_fuel"] = QuantumFuel;
            if (GMeter != null) d["g_meter"] = GMeter.ToJsonObject();
            if (Boost != null) d["boost"] = Boost.ToJsonObject();
            if (HasAltitude) d["altitude"] = Altitude;
            d["radar_altitude"] = RadarAltitude;
            d["vertical_speed_indicator"] = VerticalSpeedIndicator;
            d["atmospheric_density"] = AtmosphericDensity;
            d["heading"] = Heading;
            return d;
        }
    }

    public sealed class VehicleFlight
    {
        public VehicleFlightState State { get; set; }
        public VehicleFlightSettings Settings { get; set; }
        public VehicleFlightInstruments Instruments { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(3, StringComparer.Ordinal);
            if (State != null) d["state"] = State.ToJsonObject();
            if (Settings != null) d["settings"] = Settings.ToJsonObject();
            if (Instruments != null) d["instruments"] = Instruments.ToJsonObject();
            return d;
        }
    }

    public sealed class VehiclePowerState
    {
        public bool Powerplants { get; set; }
        public bool Engines { get; set; }
        public bool Weapons { get; set; }
        public bool Coolers { get; set; }
        public bool LifeSupport { get; set; }
        public bool GravityGenerators { get; set; }
        public bool Sensors { get; set; }
        public bool ShieldGenerators { get; set; }
        public bool ShieldEmitters { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(9, StringComparer.Ordinal);
            d["powerplants"] = Powerplants;
            d["engines"] = Engines;
            d["weapons"] = Weapons;
            d["coolers"] = Coolers;
            d["life_support"] = LifeSupport;
            d["gravity_generators"] = GravityGenerators;
            d["sensors"] = Sensors;
            d["shield_generators"] = ShieldGenerators;
            d["shield_emitters"] = ShieldEmitters;
            return d;
        }
    }

    public sealed class VehicleAnnunciator
    {
        public AnnunciatorState Pwr { get; set; }
        public AnnunciatorState Wpn { get; set; }
        public AnnunciatorState Thr { get; set; }
        public AnnunciatorState Shld { get; set; }
        public AnnunciatorState Cool { get; set; }
        public AnnunciatorState Qdrv { get; set; }
        public AnnunciatorState Radr { get; set; }
        public AnnunciatorState Prox { get; set; }
        public AnnunciatorState Hit { get; set; }
        public AnnunciatorState Misl { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(10, StringComparer.Ordinal);
            d["pwr"] = ProtoEnumNames.Format(Pwr);
            d["wpn"] = ProtoEnumNames.Format(Wpn);
            d["thr"] = ProtoEnumNames.Format(Thr);
            d["shld"] = ProtoEnumNames.Format(Shld);
            d["cool"] = ProtoEnumNames.Format(Cool);
            d["qdrv"] = ProtoEnumNames.Format(Qdrv);
            d["radr"] = ProtoEnumNames.Format(Radr);
            d["prox"] = ProtoEnumNames.Format(Prox);
            d["hit"] = ProtoEnumNames.Format(Hit);
            d["misl"] = ProtoEnumNames.Format(Misl);
            return d;
        }
    }

    public sealed class VehicleShields
    {
        public float Level { get; set; }
        public List<float> Faces { get; private set; }

        public VehicleShields()
        {
            Faces = new List<float>();
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(2, StringComparer.Ordinal);
            d["level"] = Level;
            List<object> faces = new List<object>(Faces.Count);
            for (int i = 0; i < Faces.Count; i++)
            {
                faces.Add(Faces[i]);
            }
            d["faces"] = faces;
            return d;
        }
    }

    public sealed class VehicleMasterModeState
    {
        public VehicleMasterMode Mode { get; set; }
        public bool Spooled { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(2, StringComparer.Ordinal);
            d["mode"] = ProtoEnumNames.Format(Mode);
            d["spooled"] = Spooled;
            return d;
        }
    }

    public sealed class LocationName
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }

        public LocationName()
        {
            Id = string.Empty;
            DisplayName = string.Empty;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(2, StringComparer.Ordinal);
            d["id"] = Id ?? string.Empty;
            d["display_name"] = DisplayName ?? string.Empty;
            return d;
        }
    }

    public sealed class VehicleQuantumTravel
    {
        public QuantumTravelState State { get; set; }
        public float SpoolRatio { get; set; }
        public float CalibrationRatio { get; set; }
        public LocationName Destination { get; set; }
        public bool HasEtaSeconds { get; set; }
        public float EtaSeconds { get; set; }
        public bool HasRemainingDistanceM { get; set; }
        public double RemainingDistanceM { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(6, StringComparer.Ordinal);
            d["state"] = ProtoEnumNames.Format(State);
            d["spool_ratio"] = SpoolRatio;
            d["calibration_ratio"] = CalibrationRatio;
            if (Destination != null) d["destination"] = Destination.ToJsonObject();
            if (HasEtaSeconds) d["eta_seconds"] = EtaSeconds;
            if (HasRemainingDistanceM) d["remaining_distance_m"] = RemainingDistanceM;
            return d;
        }
    }

    public sealed class VehicleState
    {
        public string Name { get; set; }
        public string ClassName { get; set; }
        public string Manufacturer { get; set; }
        public VehicleType Type { get; set; }
        public bool LightsEnabled { get; set; }
        public VehicleDoorState Doors { get; set; }
        public VehicleAnnunciator Annunciators { get; set; }
        public VehicleFlight Flight { get; set; }
        public VehiclePowerState Power { get; set; }
        public VehicleShields Shields { get; set; }
        public bool HasHealth { get; set; }
        public float Health { get; set; }
        public VehicleMasterModeState MasterMode { get; set; }
        public VehicleQuantumTravel QuantumTravel { get; set; }

        public VehicleState()
        {
            Name = string.Empty;
            ClassName = string.Empty;
            Manufacturer = string.Empty;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(13, StringComparer.Ordinal);
            d["name"] = Name ?? string.Empty;
            d["class_name"] = ClassName ?? string.Empty;
            d["manufacturer"] = Manufacturer ?? string.Empty;
            d["type"] = ProtoEnumNames.Format(Type);
            d["lights_enabled"] = LightsEnabled;
            if (Doors != null) d["doors"] = Doors.ToJsonObject();
            if (Annunciators != null) d["annunciators"] = Annunciators.ToJsonObject();
            if (Flight != null) d["flight"] = Flight.ToJsonObject();
            if (Power != null) d["power"] = Power.ToJsonObject();
            if (Shields != null) d["shields"] = Shields.ToJsonObject();
            if (HasHealth) d["health"] = Health;
            if (MasterMode != null) d["master_mode"] = MasterMode.ToJsonObject();
            if (QuantumTravel != null) d["quantum_travel"] = QuantumTravel.ToJsonObject();
            return d;
        }
    }

    public sealed class VehicleFrame
    {
        public VehicleState State { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(1, StringComparer.Ordinal);
            if (State != null) d["state"] = State.ToJsonObject();
            return d;
        }
    }

    public sealed class WeaponsSettings
    {
        public bool FallbackConvergenceDistance { get; set; }
        public bool MagnifiedUi { get; set; }
        public bool PrecisionLines { get; set; }
        public bool StaggeredFire { get; set; }
        public bool UseLagPips { get; set; }
        public bool UseSinglePips { get; set; }
        public bool UseFadingPips { get; set; }
        public bool GimbalsLocked { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(8, StringComparer.Ordinal);
            d["fallback_convergence_distance"] = FallbackConvergenceDistance;
            d["magnified_ui"] = MagnifiedUi;
            d["precision_lines"] = PrecisionLines;
            d["staggered_fire"] = StaggeredFire;
            d["use_lag_pips"] = UseLagPips;
            d["use_single_pips"] = UseSinglePips;
            d["use_fading_pips"] = UseFadingPips;
            d["gimbals_locked"] = GimbalsLocked;
            return d;
        }
    }

    public sealed class WeaponState
    {
        public string Name { get; set; }
        public bool IsPowered { get; set; }
        public bool ReadyToFire { get; set; }
        public bool ContainedInPreset { get; set; }

        public WeaponState()
        {
            Name = string.Empty;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(4, StringComparer.Ordinal);
            d["name"] = Name ?? string.Empty;
            d["is_powered"] = IsPowered;
            d["ready_to_fire"] = ReadyToFire;
            d["contained_in_preset"] = ContainedInPreset;
            return d;
        }
    }

    public sealed class Countermeasures
    {
        public CountermeasureType Type { get; set; }
        public uint Amount { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(2, StringComparer.Ordinal);
            d["type"] = ProtoEnumNames.Format(Type);
            d["amount"] = Amount;
            return d;
        }
    }

    public sealed class WeaponsFrame
    {
        public WeaponsSettings Settings { get; set; }
        public uint PresetIndex { get; set; }
        public string PresetName { get; set; }
        public List<WeaponState> Weapons { get; private set; }
        public List<Countermeasures> Countermeasures { get; private set; }

        public WeaponsFrame()
        {
            PresetName = string.Empty;
            Weapons = new List<WeaponState>();
            Countermeasures = new List<Countermeasures>();
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(5, StringComparer.Ordinal);
            if (Settings != null) d["settings"] = Settings.ToJsonObject();
            d["preset_index"] = PresetIndex;
            d["preset_name"] = PresetName ?? string.Empty;
            List<object> weapons = new List<object>(Weapons.Count);
            for (int i = 0; i < Weapons.Count; i++)
            {
                weapons.Add(Weapons[i].ToJsonObject());
            }
            d["weapons"] = weapons;
            List<object> cms = new List<object>(Countermeasures.Count);
            for (int i = 0; i < Countermeasures.Count; i++)
            {
                cms.Add(Countermeasures[i].ToJsonObject());
            }
            d["countermeasures"] = cms;
            return d;
        }
    }

    public sealed class GameEvent
    {
        public GameEventType Type { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(1, StringComparer.Ordinal);
            d["type"] = ProtoEnumNames.Format(Type);
            return d;
        }
    }

    public sealed class EventsFrame
    {
        public List<GameEvent> Events { get; private set; }

        public EventsFrame()
        {
            Events = new List<GameEvent>();
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(1, StringComparer.Ordinal);
            List<object> evs = new List<object>(Events.Count);
            for (int i = 0; i < Events.Count; i++)
            {
                evs.Add(Events[i].ToJsonObject());
            }
            d["events"] = evs;
            return d;
        }
    }

    public sealed class AxisFeedback
    {
        public float Resistance { get; set; }
        public float Damping { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(2, StringComparer.Ordinal);
            d["resistance"] = Resistance;
            d["damping"] = Damping;
            return d;
        }
    }

    public sealed class FeedbackAxes
    {
        public AxisFeedback X { get; set; }
        public AxisFeedback Y { get; set; }
        public AxisFeedback Z { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(3, StringComparer.Ordinal);
            if (X != null) d["x"] = X.ToJsonObject();
            if (Y != null) d["y"] = Y.ToJsonObject();
            if (Z != null) d["z"] = Z.ToJsonObject();
            return d;
        }
    }

    public sealed class ForceFeedbackFrame
    {
        public FeedbackAxes Angular { get; set; }
        public FeedbackAxes Linear { get; set; }
        public float Gunfire { get; set; }
        public float StickShaker { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(4, StringComparer.Ordinal);
            if (Angular != null) d["angular"] = Angular.ToJsonObject();
            if (Linear != null) d["linear"] = Linear.ToJsonObject();
            d["gunfire"] = Gunfire;
            d["stick_shaker"] = StickShaker;
            return d;
        }
    }

    public sealed class ActorLocation
    {
        public List<LocationName> Hierarchy { get; private set; }
        public LocationName Jurisdiction { get; set; }
        public bool ArmisticeZone { get; set; }

        public ActorLocation()
        {
            Hierarchy = new List<LocationName>();
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(3, StringComparer.Ordinal);
            List<object> hier = new List<object>(Hierarchy.Count);
            for (int i = 0; i < Hierarchy.Count; i++)
            {
                hier.Add(Hierarchy[i].ToJsonObject());
            }
            d["hierarchy"] = hier;
            if (Jurisdiction != null) d["jurisdiction"] = Jurisdiction.ToJsonObject();
            d["armistice_zone"] = ArmisticeZone;
            return d;
        }
    }

    public sealed class ActorVitals
    {
        public Gauge Health { get; set; }
        public Gauge Oxygen { get; set; }
        public Gauge Hunger { get; set; }
        public Gauge Thirst { get; set; }
        public Gauge BodyTemperature { get; set; }
        public float HeartRate { get; set; }
        public float Gravity { get; set; }
        public float Pressure { get; set; }
        public int IntoxicationLevel { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(9, StringComparer.Ordinal);
            if (Health != null) d["health"] = Health.ToJsonObject();
            if (Oxygen != null) d["oxygen"] = Oxygen.ToJsonObject();
            if (Hunger != null) d["hunger"] = Hunger.ToJsonObject();
            if (Thirst != null) d["thirst"] = Thirst.ToJsonObject();
            if (BodyTemperature != null) d["body_temperature"] = BodyTemperature.ToJsonObject();
            d["heart_rate"] = HeartRate;
            d["gravity"] = Gravity;
            d["pressure"] = Pressure;
            d["intoxication_level"] = IntoxicationLevel;
            return d;
        }
    }

    public sealed class ActorEnvironment
    {
        public float ExternalTemperature { get; set; }
        public float AmbientRadiationRate { get; set; }
        public bool BreathableAtmosphere { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(3, StringComparer.Ordinal);
            d["external_temperature"] = ExternalTemperature;
            d["ambient_radiation_rate"] = AmbientRadiationRate;
            d["breathable_atmosphere"] = BreathableAtmosphere;
            return d;
        }
    }

    public sealed class ContractObjective
    {
        public string Text { get; set; }

        public ContractObjective()
        {
            Text = string.Empty;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(1, StringComparer.Ordinal);
            d["text"] = Text ?? string.Empty;
            return d;
        }
    }

    public sealed class ContractDetails
    {
        public string ContractId { get; set; }
        public string Title { get; set; }
        public string GiverName { get; set; }
        public ContractObjective CurrentObjective { get; set; }
        public uint ObjectivesCompleted { get; set; }
        public uint ObjectivesTotal { get; set; }
        public bool HasEndsAtUnixMs { get; set; }
        public long EndsAtUnixMs { get; set; }

        public ContractDetails()
        {
            ContractId = string.Empty;
            Title = string.Empty;
            GiverName = string.Empty;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(7, StringComparer.Ordinal);
            d["contract_id"] = ContractId ?? string.Empty;
            d["title"] = Title ?? string.Empty;
            d["giver_name"] = GiverName ?? string.Empty;
            if (CurrentObjective != null) d["current_objective"] = CurrentObjective.ToJsonObject();
            d["objectives_completed"] = ObjectivesCompleted;
            d["objectives_total"] = ObjectivesTotal;
            if (HasEndsAtUnixMs) d["ends_at_unix_ms"] = EndsAtUnixMs;
            return d;
        }
    }

    public sealed class ActorContract
    {
        public uint Revision { get; set; }
        public ContractDetails Details { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(2, StringComparer.Ordinal);
            d["revision"] = Revision;
            if (Details != null) d["details"] = Details.ToJsonObject();
            return d;
        }
    }

    public sealed class ActorState
    {
        public ActorLocomotionState Locomotion { get; set; }
        public ActorCrewRole CrewRole { get; set; }
        public string SeatName { get; set; }
        public long UecBalance { get; set; }
        public bool HasOperatorMode { get; set; }
        public ActorOperatorMode OperatorMode { get; set; }
        public ActorLocation Location { get; set; }
        public ActorContract TrackedContract { get; set; }
        public uint CrimeStat { get; set; }
        public string PlayerName { get; set; }

        public ActorState()
        {
            SeatName = string.Empty;
            PlayerName = string.Empty;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(9, StringComparer.Ordinal);
            d["locomotion"] = ProtoEnumNames.Format(Locomotion);
            d["crew_role"] = ProtoEnumNames.Format(CrewRole);
            d["seat_name"] = SeatName ?? string.Empty;
            d["uec_balance"] = UecBalance;
            if (HasOperatorMode) d["operator_mode"] = ProtoEnumNames.Format(OperatorMode);
            if (Location != null) d["location"] = Location.ToJsonObject();
            if (TrackedContract != null) d["tracked_contract"] = TrackedContract.ToJsonObject();
            d["crime_stat"] = CrimeStat;
            d["player_name"] = PlayerName ?? string.Empty;
            return d;
        }
    }

    public sealed class ActorFrame
    {
        public ActorVitals Vitals { get; set; }
        public ActorState State { get; set; }
        public ActorEnvironment Environment { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(3, StringComparer.Ordinal);
            if (Vitals != null) d["vitals"] = Vitals.ToJsonObject();
            if (State != null) d["state"] = State.ToJsonObject();
            if (Environment != null) d["environment"] = Environment.ToJsonObject();
            return d;
        }
    }

    public sealed class TurretFrame
    {
        public bool LightAmplification { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(1, StringComparer.Ordinal);
            d["light_amplification"] = LightAmplification;
            return d;
        }
    }

    public sealed class FrameHeader
    {
        public ulong Sequence { get; set; }
        public long GameTimeUnixMs { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(2, StringComparer.Ordinal);
            d["sequence"] = Sequence;
            d["game_time_unix_ms"] = GameTimeUnixMs;
            return d;
        }
    }

    public sealed class VideoMemory
    {
        public uint UsedMb { get; set; }
        public uint BudgetMb { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(2, StringComparer.Ordinal);
            d["used_mb"] = UsedMb;
            d["budget_mb"] = BudgetMb;
            return d;
        }
    }

    public sealed class NetworkStats
    {
        public float PingMs { get; set; }
        public float PacketLossPercent { get; set; }
        public uint BitsPerSecondIn { get; set; }
        public uint BitsPerSecondOut { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(4, StringComparer.Ordinal);
            d["ping_ms"] = PingMs;
            d["packet_loss_percent"] = PacketLossPercent;
            d["bits_per_second_in"] = BitsPerSecondIn;
            d["bits_per_second_out"] = BitsPerSecondOut;
            return d;
        }
    }

    public sealed class ServerPerformance
    {
        public float Fps { get; set; }
        public float MinFrameTimeMs { get; set; }
        public float MaxFrameTimeMs { get; set; }
        public uint HitchCount { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(4, StringComparer.Ordinal);
            d["fps"] = Fps;
            d["min_frame_time_ms"] = MinFrameTimeMs;
            d["max_frame_time_ms"] = MaxFrameTimeMs;
            d["hitch_count"] = HitchCount;
            return d;
        }
    }

    public sealed class GameDebugInfo
    {
        public float Fps { get; set; }
        public float FrameTimeMs { get; set; }
        public float MainThreadMs { get; set; }
        public float RenderThreadMs { get; set; }
        public bool HasGpuMs { get; set; }
        public float GpuMs { get; set; }
        public VideoMemory Vram { get; set; }
        public NetworkStats Network { get; set; }
        public ServerPerformance Server { get; set; }
        public long UniverseTimeUnixMs { get; set; }
        public bool HasShardId { get; set; }
        public string ShardId { get; set; }
        public bool HasShardName { get; set; }
        public string ShardName { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(11, StringComparer.Ordinal);
            d["fps"] = Fps;
            d["frame_time_ms"] = FrameTimeMs;
            d["main_thread_ms"] = MainThreadMs;
            d["render_thread_ms"] = RenderThreadMs;
            if (HasGpuMs) d["gpu_ms"] = GpuMs;
            if (Vram != null) d["vram"] = Vram.ToJsonObject();
            if (Network != null) d["network"] = Network.ToJsonObject();
            if (Server != null) d["server"] = Server.ToJsonObject();
            d["universe_time_unix_ms"] = UniverseTimeUnixMs;
            if (HasShardId) d["shard_id"] = ShardId ?? string.Empty;
            if (HasShardName) d["shard_name"] = ShardName ?? string.Empty;
            return d;
        }
    }

    public sealed class GameFrame
    {
        public GameState State { get; set; }
        public bool MenuOpen { get; set; }
        public string GameMode { get; set; }
        public GameDebugInfo Debug { get; set; }

        public GameFrame()
        {
            GameMode = string.Empty;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(4, StringComparer.Ordinal);
            d["state"] = ProtoEnumNames.Format(State);
            d["menu_open"] = MenuOpen;
            d["game_mode"] = GameMode ?? string.Empty;
            if (Debug != null) d["debug"] = Debug.ToJsonObject();
            return d;
        }
    }

    public sealed class TelemetryStreamRequest
    {
    }

    public sealed class TelemetryStreamResponse
    {
        public FrameHeader Header { get; set; }
        public VehicleFrame Vehicle { get; set; }
        public WeaponsFrame Weapons { get; set; }
        public EventsFrame Events { get; set; }
        public ActorFrame Actor { get; set; }
        public ForceFeedbackFrame ForceFeedback { get; set; }
        public TurretFrame Turret { get; set; }
        public GameFrame Game { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(8, StringComparer.Ordinal);
            if (Header != null) d["header"] = Header.ToJsonObject();
            if (Vehicle != null) d["vehicle"] = Vehicle.ToJsonObject();
            if (Weapons != null) d["weapons"] = Weapons.ToJsonObject();
            if (Events != null) d["events"] = Events.ToJsonObject();
            if (Actor != null) d["actor"] = Actor.ToJsonObject();
            if (ForceFeedback != null) d["force_feedback"] = ForceFeedback.ToJsonObject();
            if (Turret != null) d["turret"] = Turret.ToJsonObject();
            if (Game != null) d["game"] = Game.ToJsonObject();
            return d;
        }
    }

    public sealed class ListTriggerableActionsRequest
    {
    }

    public sealed class TriggerableAction
    {
        public string ActionName { get; set; }
        public string Category { get; set; }
        public bool Holdable { get; set; }

        public TriggerableAction()
        {
            ActionName = string.Empty;
            Category = string.Empty;
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(3, StringComparer.Ordinal);
            d["action_name"] = ActionName ?? string.Empty;
            d["category"] = Category ?? string.Empty;
            d["holdable"] = Holdable;
            return d;
        }
    }

    public sealed class ListTriggerableActionsResponse
    {
        public List<TriggerableAction> Actions { get; private set; }

        public ListTriggerableActionsResponse()
        {
            Actions = new List<TriggerableAction>();
        }
    }

    public static class TelemetryContextSignature
    {
        public static string Compute(TelemetryStreamResponse response)
        {
            if (response == null)
            {
                return "NONE|menu=unknown|none|NONE|NONE|UNSET|none|UNSET|UNSET|armistice=unknown";
            }

            string gameState = response.Game != null
                ? ProtoEnumNames.FormatShort(response.Game.State)
                : "NONE";

            string menu = response.Game != null
                ? (response.Game.MenuOpen ? "menu=true" : "menu=false")
                : "menu=unknown";

            string gameMode = (response.Game != null && !string.IsNullOrEmpty(response.Game.GameMode))
                ? response.Game.GameMode
                : "none";

            ActorState actorState = response.Actor != null ? response.Actor.State : null;

            string locomotion = actorState != null
                ? ProtoEnumNames.FormatShort(actorState.Locomotion)
                : "NONE";

            string crewRole = actorState != null
                ? ProtoEnumNames.FormatShort(actorState.CrewRole)
                : "NONE";

            string operatorMode = (actorState != null && actorState.HasOperatorMode)
                ? ProtoEnumNames.FormatShort(actorState.OperatorMode)
                : "UNSET";

            VehicleState vehicleState = response.Vehicle != null ? response.Vehicle.State : null;

            string vehicleClass = (vehicleState != null && !string.IsNullOrEmpty(vehicleState.ClassName))
                ? vehicleState.ClassName
                : "none";

            string masterMode = (vehicleState != null && vehicleState.MasterMode != null)
                ? ProtoEnumNames.FormatShort(vehicleState.MasterMode.Mode)
                : "UNSET";

            string qtState = (vehicleState != null && vehicleState.QuantumTravel != null)
                ? ProtoEnumNames.FormatShort(vehicleState.QuantumTravel.State)
                : "UNSET";

            string armistice = (actorState != null && actorState.Location != null)
                ? (actorState.Location.ArmisticeZone ? "armistice=true" : "armistice=false")
                : "armistice=unknown";

            return string.Join("|", new string[]
            {
                gameState,
                menu,
                gameMode,
                locomotion,
                crewRole,
                operatorMode,
                vehicleClass,
                masterMode,
                qtState,
                armistice
            });
        }
    }
}

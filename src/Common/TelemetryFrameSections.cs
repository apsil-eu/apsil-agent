using System;
using System.Collections.Generic;

namespace Apsil.Agent.Common
{
    internal static class FrameJsonHelper
    {
        public static object FiniteOrNull(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return null;
            return value;
        }

        public static object FiniteOrNull(double? value)
        {
            if (!value.HasValue) return null;
            double v = value.Value;
            if (double.IsNaN(v) || double.IsInfinity(v)) return null;
            return v;
        }

        public static object BoxNullableInt(int? value)
        {
            return value.HasValue ? (object)value.Value : null;
        }

        public static object BoxNullableLong(long? value)
        {
            return value.HasValue ? (object)value.Value : null;
        }

        public static object BoxNullableULong(ulong? value)
        {
            return value.HasValue ? (object)value.Value : null;
        }

        public static object BoxNullableBool(bool? value)
        {
            return value.HasValue ? (object)value.Value : null;
        }
    }

    public sealed class Vec3
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }

        public Vec3() { }

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public Vec3 Clone()
        {
            return new Vec3(X, Y, Z);
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(3, StringComparer.Ordinal);
            d["x"] = FrameJsonHelper.FiniteOrNull(X);
            d["y"] = FrameJsonHelper.FiniteOrNull(Y);
            d["z"] = FrameJsonHelper.FiniteOrNull(Z);
            return d;
        }
    }

    public sealed class SourceStatusSection
    {
        public bool OcrOk { get; set; }
        public double OcrLatencyMs { get; set; }
        public double OcrConfidence { get; set; }
        public bool OcrOutlierRejected { get; set; }
        public bool GrpcConnected { get; set; }
        public ulong? GrpcSeq { get; set; }
        public double? GrpcAgeMs { get; set; }
        public double? ClockOffsetMs { get; set; }
        public string ClockSyncSource { get; set; }
        public bool? IsDuplicatePixelFrame { get; set; }
        public double? OcrPosCtcConf { get; set; }
        public double? OcrCamDirCtcConf { get; set; }
        public bool? CamDirGlitchDetected { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            int cap = 7;
            if (ClockOffsetMs.HasValue) cap++;
            if (!string.IsNullOrEmpty(ClockSyncSource)) cap++;
            if (IsDuplicatePixelFrame.HasValue) cap++;
            if (OcrPosCtcConf.HasValue) cap++;
            if (OcrCamDirCtcConf.HasValue) cap++;
            if (CamDirGlitchDetected.HasValue) cap++;
            Dictionary<string, object> d = new Dictionary<string, object>(cap, StringComparer.Ordinal);
            d["ocr_ok"] = OcrOk;
            d["ocr_latency_ms"] = FrameJsonHelper.FiniteOrNull(OcrLatencyMs);
            d["ocr_confidence"] = FrameJsonHelper.FiniteOrNull(OcrConfidence);
            d["ocr_outlier_rejected"] = OcrOutlierRejected;
            d["grpc_connected"] = GrpcConnected;
            d["grpc_seq"] = FrameJsonHelper.BoxNullableULong(GrpcSeq);
            d["grpc_age_ms"] = FrameJsonHelper.FiniteOrNull(GrpcAgeMs);
            if (ClockOffsetMs.HasValue) d["clock_offset_ms"] = FrameJsonHelper.FiniteOrNull(ClockOffsetMs);
            if (!string.IsNullOrEmpty(ClockSyncSource)) d["clock_sync_source"] = ClockSyncSource;
            if (IsDuplicatePixelFrame.HasValue) d["is_duplicate_pixel_frame"] = IsDuplicatePixelFrame.Value;
            if (OcrPosCtcConf.HasValue) d["ocr_pos_ctc_conf"] = FrameJsonHelper.FiniteOrNull(OcrPosCtcConf);
            if (OcrCamDirCtcConf.HasValue) d["ocr_cam_dir_ctc_conf"] = FrameJsonHelper.FiniteOrNull(OcrCamDirCtcConf);
            if (CamDirGlitchDetected.HasValue) d["cam_dir_glitch_detected"] = CamDirGlitchDetected.Value;
            return d;
        }
    }

    public sealed class IdentitySection
    {
        public string PlayerName { get; set; }
        public string ClientId { get; set; }
        public string ShardId { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(3, StringComparer.Ordinal);
            d["player_name"] = PlayerName;
            d["client_id"] = ClientId;
            d["shard_id"] = ShardId;
            return d;
        }
    }

    public sealed class LocationSection
    {
        public string CurrentLocation { get; set; }
        public string Planet { get; set; }
        public string PlanetStatus { get; set; }
        public List<string> Hierarchy { get; set; }
        public bool? ArmisticeZone { get; set; }
        public string Jurisdiction { get; set; }
        public string WorldFrame { get; set; }
        public Vec3 WorldPosM { get; set; }
        public Vec3 WorldPosRawM { get; set; }
        public Vec3 SolarPosM { get; set; }
        public string ShipZone { get; set; }
        public string ShipZoneRaw { get; set; }
        public Vec3 ShipLocalPosM { get; set; }
        public double? RadiusM { get; set; }
        public double? ElevationM { get; set; }
        public double? AltitudeM { get; set; }
        public double? AglM { get; set; }

        public LocationSection()
        {
            Hierarchy = new List<string>();
            WorldFrame = "NONE";
        }

        public Dictionary<string, object> ToJsonObject()
        {
            int cap = 14;
            if (WorldPosRawM != null) cap++;
            if (ShipZoneRaw != null) cap++;
            if (!string.IsNullOrEmpty(Jurisdiction)) cap++;
            Dictionary<string, object> d = new Dictionary<string, object>(cap, StringComparer.Ordinal);
            d["current_location"] = CurrentLocation;
            d["planet"] = Planet;
            d["planet_status"] = PlanetStatus;
            if (Hierarchy != null)
            {
                List<object> h = new List<object>(Hierarchy.Count);
                for (int i = 0; i < Hierarchy.Count; i++) h.Add(Hierarchy[i]);
                d["hierarchy"] = h;
            }
            else d["hierarchy"] = new List<object>(0);
            if (!string.IsNullOrEmpty(Jurisdiction)) d["jurisdiction"] = Jurisdiction;
            d["armistice_zone"] = FrameJsonHelper.BoxNullableBool(ArmisticeZone);
            d["world_frame"] = string.IsNullOrEmpty(WorldFrame) ? "NONE" : WorldFrame;
            d["world_pos_m"] = WorldPosM != null ? WorldPosM.ToJsonObject() : null;
            if (WorldPosRawM != null) d["world_pos_raw_m"] = WorldPosRawM.ToJsonObject();
            d["solar_pos_m"] = SolarPosM != null ? SolarPosM.ToJsonObject() : null;
            d["ship_zone"] = ShipZone;
            if (ShipZoneRaw != null) d["ship_zone_raw"] = ShipZoneRaw;
            d["ship_local_pos_m"] = ShipLocalPosM != null ? ShipLocalPosM.ToJsonObject() : null;
            d["radius_m"] = FrameJsonHelper.FiniteOrNull(RadiusM);
            d["elevation_m"] = FrameJsonHelper.FiniteOrNull(ElevationM);
            d["altitude_m"] = FrameJsonHelper.FiniteOrNull(AltitudeM);
            d["agl_m"] = FrameJsonHelper.FiniteOrNull(AglM);
            return d;
        }
    }

    public sealed class MovementSection
    {
        public double? OcrSpeedMps { get; set; }
        public Vec3 OcrVelocityMps { get; set; }
        public double? GrpcSpeedMps { get; set; }
        public double? VerticalSpeedMps { get; set; }
        public double? HeadingDeg { get; set; }
        public double? GCurrent { get; set; }
        public bool? BoostEngaged { get; set; }
        public double? BoostReserves { get; set; }
        public bool? IfcsCoupled { get; set; }
        public bool? IsLanded { get; set; }
        public string Gear { get; set; }
        public string Vtol { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(12, StringComparer.Ordinal);
            d["ocr_speed_mps"] = FrameJsonHelper.FiniteOrNull(OcrSpeedMps);
            d["ocr_velocity_mps"] = OcrVelocityMps != null ? OcrVelocityMps.ToJsonObject() : null;
            d["grpc_speed_mps"] = FrameJsonHelper.FiniteOrNull(GrpcSpeedMps);
            d["vertical_speed_mps"] = FrameJsonHelper.FiniteOrNull(VerticalSpeedMps);
            d["heading_deg"] = FrameJsonHelper.FiniteOrNull(HeadingDeg);
            d["g_current"] = FrameJsonHelper.FiniteOrNull(GCurrent);
            d["boost_engaged"] = FrameJsonHelper.BoxNullableBool(BoostEngaged);
            d["boost_reserves"] = FrameJsonHelper.FiniteOrNull(BoostReserves);
            d["ifcs_coupled"] = FrameJsonHelper.BoxNullableBool(IfcsCoupled);
            d["is_landed"] = FrameJsonHelper.BoxNullableBool(IsLanded);
            d["gear"] = Gear;
            d["vtol"] = Vtol;
            return d;
        }
    }

    public sealed class LookSection
    {
        public Vec3 CamDir { get; set; }
        public double? FovDeg { get; set; }
        public Vec3 CamDirRaw { get; set; }
        public double? FocalMm { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            int cap = 2;
            if (CamDirRaw != null) cap++;
            if (FocalMm.HasValue) cap++;
            Dictionary<string, object> d = new Dictionary<string, object>(cap, StringComparer.Ordinal);
            d["cam_dir"] = CamDir != null ? CamDir.ToJsonObject() : null;
            d["fov_deg"] = FrameJsonHelper.FiniteOrNull(FovDeg);
            if (CamDirRaw != null) d["cam_dir_raw"] = CamDirRaw.ToJsonObject();
            if (FocalMm.HasValue) d["focal_mm"] = FrameJsonHelper.FiniteOrNull(FocalMm);
            return d;
        }
    }

    public sealed class ActorSection
    {
        public string Locomotion { get; set; }
        public string CrewRole { get; set; }
        public string SeatName { get; set; }
        public string OperatorMode { get; set; }
        public double? Health { get; set; }
        public double? HealthMax { get; set; }
        public double? Oxygen { get; set; }
        public double? HeartRate { get; set; }
        public double? ExternalTempC { get; set; }
        public bool? Breathable { get; set; }
        public double? Gravity { get; set; }
        public double? Pressure { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            int cap = 8;
            if (HealthMax.HasValue) cap++;
            if (Oxygen.HasValue) cap++;
            if (Gravity.HasValue) cap++;
            if (Pressure.HasValue) cap++;
            Dictionary<string, object> d = new Dictionary<string, object>(cap, StringComparer.Ordinal);
            d["locomotion"] = Locomotion;
            d["crew_role"] = CrewRole;
            d["seat_name"] = SeatName;
            d["operator_mode"] = OperatorMode;
            d["health"] = FrameJsonHelper.FiniteOrNull(Health);
            if (HealthMax.HasValue) d["health_max"] = FrameJsonHelper.FiniteOrNull(HealthMax);
            if (Oxygen.HasValue) d["oxygen"] = FrameJsonHelper.FiniteOrNull(Oxygen);
            d["heart_rate"] = FrameJsonHelper.FiniteOrNull(HeartRate);
            d["external_temp_c"] = FrameJsonHelper.FiniteOrNull(ExternalTempC);
            d["breathable"] = FrameJsonHelper.BoxNullableBool(Breathable);
            if (Gravity.HasValue) d["gravity"] = FrameJsonHelper.FiniteOrNull(Gravity);
            if (Pressure.HasValue) d["pressure"] = FrameJsonHelper.FiniteOrNull(Pressure);
            return d;
        }
    }

    public sealed class GameSection
    {
        public string State { get; set; }
        public string GameMode { get; set; }
        public bool? MenuOpen { get; set; }
        public string ShardName { get; set; }

        public bool HasAnyData
        {
            get
            {
                return !string.IsNullOrEmpty(State) ||
                       !string.IsNullOrEmpty(GameMode) ||
                       MenuOpen.HasValue ||
                       !string.IsNullOrEmpty(ShardName);
            }
        }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(4, StringComparer.Ordinal);
            d["state"] = State;
            d["game_mode"] = GameMode;
            d["menu_open"] = FrameJsonHelper.BoxNullableBool(MenuOpen);
            d["shard_name"] = ShardName;
            return d;
        }
    }

    public sealed class VehicleSection
    {
        public string Name { get; set; }
        public string ClassName { get; set; }
        public string Type { get; set; }
        public string MasterMode { get; set; }
        public double? Health { get; set; }
        public double? ShieldLevel { get; set; }
        public List<double> ShieldFaces { get; set; }
        public double? Gunfire { get; set; }
        public string QtState { get; set; }
        public string QtDestination { get; set; }
        public string DoorsOpen { get; set; }
        public bool? GravityGenerators { get; set; }
        public bool? LifeSupport { get; set; }

        public VehicleSection()
        {
            ShieldFaces = new List<double>();
        }

        public Dictionary<string, object> ToJsonObject()
        {
            int cap = 10;
            if (!string.IsNullOrEmpty(DoorsOpen)) cap++;
            if (GravityGenerators.HasValue) cap++;
            if (LifeSupport.HasValue) cap++;
            Dictionary<string, object> d = new Dictionary<string, object>(cap, StringComparer.Ordinal);
            d["name"] = Name;
            d["class_name"] = ClassName;
            d["type"] = Type;
            d["master_mode"] = MasterMode;
            d["health"] = FrameJsonHelper.FiniteOrNull(Health);
            d["shield_level"] = FrameJsonHelper.FiniteOrNull(ShieldLevel);
            if (ShieldFaces != null)
            {
                List<object> faces = new List<object>(ShieldFaces.Count);
                for (int i = 0; i < ShieldFaces.Count; i++) faces.Add(FrameJsonHelper.FiniteOrNull(ShieldFaces[i]));
                d["shield_faces"] = faces;
            }
            else d["shield_faces"] = new List<object>(0);
            d["gunfire"] = FrameJsonHelper.FiniteOrNull(Gunfire);
            d["qt_state"] = QtState;
            d["qt_destination"] = QtDestination;
            if (!string.IsNullOrEmpty(DoorsOpen)) d["doors_open"] = DoorsOpen;
            if (GravityGenerators.HasValue) d["gravity_generators"] = FrameJsonHelper.BoxNullableBool(GravityGenerators);
            if (LifeSupport.HasValue) d["life_support"] = FrameJsonHelper.BoxNullableBool(LifeSupport);
            return d;
        }
    }

    public sealed class CombatSection
    {
        public int? DecoyCount { get; set; }
        public int? NoiseCount { get; set; }
        public string AnnHit { get; set; }
        public string AnnMisl { get; set; }
        public string AnnRadr { get; set; }
        public string AnnProx { get; set; }
        public string AnnShld { get; set; }
        public string AnnWpn { get; set; }
        public string AnnThr { get; set; }
        public bool? MasterModeSpooled { get; set; }
        public int? WeaponsTotal { get; set; }
        public int? WeaponsPowered { get; set; }
        public int? WeaponsReady { get; set; }
        public string WeaponPreset { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(14, StringComparer.Ordinal);
            d["decoy_count"] = FrameJsonHelper.BoxNullableInt(DecoyCount);
            d["noise_count"] = FrameJsonHelper.BoxNullableInt(NoiseCount);
            d["ann_hit"] = AnnHit;
            d["ann_misl"] = AnnMisl;
            d["ann_radr"] = AnnRadr;
            d["ann_prox"] = AnnProx;
            d["ann_shld"] = AnnShld;
            d["ann_wpn"] = AnnWpn;
            d["ann_thr"] = AnnThr;
            d["master_mode_spooled"] = FrameJsonHelper.BoxNullableBool(MasterModeSpooled);
            d["weapons_total"] = FrameJsonHelper.BoxNullableInt(WeaponsTotal);
            d["weapons_powered"] = FrameJsonHelper.BoxNullableInt(WeaponsPowered);
            d["weapons_ready"] = FrameJsonHelper.BoxNullableInt(WeaponsReady);
            d["weapon_preset"] = WeaponPreset;
            return d;
        }
    }
}

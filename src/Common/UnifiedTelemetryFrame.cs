using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Apsil.Agent.Common
{
    public sealed class UnifiedTelemetryFrame
    {
        public const string CurrentSchemaVersion = "0.4";

        public string SchemaVersion { get; set; }
        public string SessionId { get; set; }
        public ulong FrameSeq { get; set; }
        public string TimestampUtc { get; set; }
        public double MonotonicMs { get; set; }
        public long? GrpcGameTimeUnixMs { get; set; }
        public long? UniverseTimeUnixMs { get; set; }

        public SourceStatusSection SourceStatus { get; set; }
        public IdentitySection Identity { get; set; }
        public GameSection Game { get; set; }
        public LocationSection Location { get; set; }
        public MovementSection Movement { get; set; }
        public LookSection Look { get; set; }
        public ActorSection Actor { get; set; }
        public VehicleSection Vehicle { get; set; }
        public CombatSection Combat { get; set; }
        public List<string> Events { get; set; }
        public List<string> CombatEvents { get; set; }

        public UnifiedTelemetryFrame()
        {
            SchemaVersion = CurrentSchemaVersion;
            SessionId = string.Empty;
            TimestampUtc = string.Empty;
            SourceStatus = new SourceStatusSection();
            Identity = new IdentitySection();
            Game = new GameSection();
            Location = new LocationSection();
            Movement = new MovementSection();
            Look = new LookSection();
            Actor = new ActorSection();
            Vehicle = new VehicleSection();
            Combat = new CombatSection();
            Events = new List<string>();
            CombatEvents = new List<string>();
        }

        public Dictionary<string, object> ToJsonObject()
        {
            bool includeGame = (Game != null && Game.HasAnyData);
            Dictionary<string, object> d = new Dictionary<string, object>(includeGame ? 18 : 17, StringComparer.Ordinal);
            d["schema_version"] = string.IsNullOrEmpty(SchemaVersion) ? CurrentSchemaVersion : SchemaVersion;
            d["session_id"] = SessionId ?? string.Empty;
            d["frame_seq"] = FrameSeq;
            d["timestamp_utc"] = TimestampUtc ?? string.Empty;
            d["monotonic_ms"] = FrameJsonHelper.FiniteOrNull(MonotonicMs);
            d["grpc_game_time_unix_ms"] = FrameJsonHelper.BoxNullableLong(GrpcGameTimeUnixMs);
            d["universe_time_unix_ms"] = FrameJsonHelper.BoxNullableLong(UniverseTimeUnixMs);
            d["source_status"] = SourceStatus != null ? SourceStatus.ToJsonObject() : null;
            d["identity"] = Identity != null ? Identity.ToJsonObject() : null;
            if (includeGame) d["game"] = Game.ToJsonObject();
            d["location"] = Location != null ? Location.ToJsonObject() : null;
            d["movement"] = Movement != null ? Movement.ToJsonObject() : null;
            d["look"] = Look != null ? Look.ToJsonObject() : null;
            d["actor"] = Actor != null ? Actor.ToJsonObject() : null;
            d["vehicle"] = Vehicle != null ? Vehicle.ToJsonObject() : null;
            d["combat"] = Combat != null ? Combat.ToJsonObject() : null;
            d["events"] = ToObjectList(Events);
            d["combat_events"] = ToObjectList(CombatEvents);
            return d;
        }

        private static List<object> ToObjectList(List<string> src)
        {
            if (src == null) return new List<object>(0);
            List<object> dst = new List<object>(src.Count);
            for (int i = 0; i < src.Count; i++) dst.Add(src[i]);
            return dst;
        }

        public string ToJsonLine()
        {
            StringBuilder sb = new StringBuilder(2048);
            sb.Append("{\"schema_version\":");
            JsonUtil.WriteString(sb, string.IsNullOrEmpty(SchemaVersion) ? CurrentSchemaVersion : SchemaVersion);
            sb.Append(",\"session_id\":");
            JsonUtil.WriteString(sb, SessionId ?? string.Empty);
            sb.Append(",\"frame_seq\":");
            sb.Append(FrameSeq.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"timestamp_utc\":");
            JsonUtil.WriteString(sb, TimestampUtc ?? string.Empty);
            sb.Append(",\"monotonic_ms\":");
            AppendFiniteDouble(sb, MonotonicMs);
            sb.Append(",\"grpc_game_time_unix_ms\":");
            AppendNullableLong(sb, GrpcGameTimeUnixMs);
            sb.Append(",\"universe_time_unix_ms\":");
            AppendNullableLong(sb, UniverseTimeUnixMs);

            sb.Append(",\"source_status\":");
            if (SourceStatus == null) sb.Append("null");
            else
            {
                sb.Append("{\"ocr_ok\":"); sb.Append(SourceStatus.OcrOk ? "true" : "false");
                sb.Append(",\"ocr_latency_ms\":"); AppendFiniteDouble(sb, SourceStatus.OcrLatencyMs);
                sb.Append(",\"ocr_confidence\":"); AppendFiniteDouble(sb, SourceStatus.OcrConfidence);
                sb.Append(",\"ocr_outlier_rejected\":"); sb.Append(SourceStatus.OcrOutlierRejected ? "true" : "false");
                sb.Append(",\"grpc_connected\":"); sb.Append(SourceStatus.GrpcConnected ? "true" : "false");
                sb.Append(",\"grpc_seq\":"); AppendNullableULong(sb, SourceStatus.GrpcSeq);
                sb.Append(",\"grpc_age_ms\":"); AppendNullableDouble(sb, SourceStatus.GrpcAgeMs);
                if (SourceStatus.ClockOffsetMs.HasValue) { sb.Append(",\"clock_offset_ms\":"); AppendNullableDouble(sb, SourceStatus.ClockOffsetMs); }
                if (!string.IsNullOrEmpty(SourceStatus.ClockSyncSource)) { sb.Append(",\"clock_sync_source\":"); JsonUtil.WriteString(sb, SourceStatus.ClockSyncSource); }
                if (SourceStatus.IsDuplicatePixelFrame.HasValue) { sb.Append(",\"is_duplicate_pixel_frame\":"); sb.Append(SourceStatus.IsDuplicatePixelFrame.Value ? "true" : "false"); }
                if (SourceStatus.OcrPosCtcConf.HasValue) { sb.Append(",\"ocr_pos_ctc_conf\":"); AppendNullableDouble(sb, SourceStatus.OcrPosCtcConf); }
                if (SourceStatus.OcrCamDirCtcConf.HasValue) { sb.Append(",\"ocr_cam_dir_ctc_conf\":"); AppendNullableDouble(sb, SourceStatus.OcrCamDirCtcConf); }
                if (SourceStatus.CamDirGlitchDetected.HasValue) { sb.Append(",\"cam_dir_glitch_detected\":"); sb.Append(SourceStatus.CamDirGlitchDetected.Value ? "true" : "false"); }
                sb.Append('}');
            }

            sb.Append(",\"identity\":");
            if (Identity == null) sb.Append("null");
            else
            {
                sb.Append("{\"player_name\":"); AppendNullableString(sb, Identity.PlayerName);
                sb.Append(",\"client_id\":"); AppendNullableString(sb, Identity.ClientId);
                sb.Append(",\"shard_id\":"); AppendNullableString(sb, Identity.ShardId);
                sb.Append('}');
            }

            if (Game != null && Game.HasAnyData)
            {
                sb.Append(",\"game\":{\"state\":"); AppendNullableString(sb, Game.State);
                sb.Append(",\"game_mode\":"); AppendNullableString(sb, Game.GameMode);
                sb.Append(",\"menu_open\":"); AppendNullableBool(sb, Game.MenuOpen);
                sb.Append(",\"shard_name\":"); AppendNullableString(sb, Game.ShardName);
                sb.Append('}');
            }

            sb.Append(",\"location\":");
            if (Location == null) sb.Append("null");
            else
            {
                sb.Append("{\"current_location\":"); AppendNullableString(sb, Location.CurrentLocation);
                sb.Append(",\"planet\":"); AppendNullableString(sb, Location.Planet);
                sb.Append(",\"planet_status\":"); AppendNullableString(sb, Location.PlanetStatus);
                sb.Append(",\"hierarchy\":"); AppendStringList(sb, Location.Hierarchy);
                if (!string.IsNullOrEmpty(Location.Jurisdiction)) { sb.Append(",\"jurisdiction\":"); JsonUtil.WriteString(sb, Location.Jurisdiction); }
                sb.Append(",\"armistice_zone\":"); AppendNullableBool(sb, Location.ArmisticeZone);
                sb.Append(",\"world_frame\":"); JsonUtil.WriteString(sb, string.IsNullOrEmpty(Location.WorldFrame) ? "NONE" : Location.WorldFrame);
                sb.Append(",\"world_pos_m\":"); AppendVec3(sb, Location.WorldPosM);
                if (Location.WorldPosRawM != null) { sb.Append(",\"world_pos_raw_m\":"); AppendVec3(sb, Location.WorldPosRawM); }
                sb.Append(",\"solar_pos_m\":"); AppendVec3(sb, Location.SolarPosM);
                sb.Append(",\"ship_zone\":"); AppendNullableString(sb, Location.ShipZone);
                if (Location.ShipZoneRaw != null) { sb.Append(",\"ship_zone_raw\":"); JsonUtil.WriteString(sb, Location.ShipZoneRaw); }
                sb.Append(",\"ship_local_pos_m\":"); AppendVec3(sb, Location.ShipLocalPosM);
                sb.Append(",\"radius_m\":"); AppendNullableDouble(sb, Location.RadiusM);
                sb.Append(",\"elevation_m\":"); AppendNullableDouble(sb, Location.ElevationM);
                sb.Append(",\"altitude_m\":"); AppendNullableDouble(sb, Location.AltitudeM);
                sb.Append(",\"agl_m\":"); AppendNullableDouble(sb, Location.AglM);
                sb.Append('}');
            }

            sb.Append(",\"movement\":");
            if (Movement == null) sb.Append("null");
            else
            {
                sb.Append("{\"ocr_speed_mps\":"); AppendNullableDouble(sb, Movement.OcrSpeedMps);
                sb.Append(",\"ocr_velocity_mps\":"); AppendVec3(sb, Movement.OcrVelocityMps);
                sb.Append(",\"grpc_speed_mps\":"); AppendNullableDouble(sb, Movement.GrpcSpeedMps);
                sb.Append(",\"vertical_speed_mps\":"); AppendNullableDouble(sb, Movement.VerticalSpeedMps);
                sb.Append(",\"heading_deg\":"); AppendNullableDouble(sb, Movement.HeadingDeg);
                sb.Append(",\"g_current\":"); AppendNullableDouble(sb, Movement.GCurrent);
                sb.Append(",\"boost_engaged\":"); AppendNullableBool(sb, Movement.BoostEngaged);
                sb.Append(",\"boost_reserves\":"); AppendNullableDouble(sb, Movement.BoostReserves);
                sb.Append(",\"ifcs_coupled\":"); AppendNullableBool(sb, Movement.IfcsCoupled);
                sb.Append(",\"is_landed\":"); AppendNullableBool(sb, Movement.IsLanded);
                sb.Append(",\"gear\":"); AppendNullableString(sb, Movement.Gear);
                sb.Append(",\"vtol\":"); AppendNullableString(sb, Movement.Vtol);
                sb.Append('}');
            }

            sb.Append(",\"look\":");
            if (Look == null) sb.Append("null");
            else
            {
                sb.Append("{\"cam_dir\":"); AppendVec3(sb, Look.CamDir);
                sb.Append(",\"fov_deg\":"); AppendNullableDouble(sb, Look.FovDeg);
                if (Look.CamDirRaw != null) { sb.Append(",\"cam_dir_raw\":"); AppendVec3(sb, Look.CamDirRaw); }
                if (Look.FocalMm.HasValue) { sb.Append(",\"focal_mm\":"); AppendNullableDouble(sb, Look.FocalMm); }
                sb.Append('}');
            }

            sb.Append(",\"actor\":");
            if (Actor == null) sb.Append("null");
            else
            {
                sb.Append("{\"locomotion\":"); AppendNullableString(sb, Actor.Locomotion);
                sb.Append(",\"crew_role\":"); AppendNullableString(sb, Actor.CrewRole);
                sb.Append(",\"seat_name\":"); AppendNullableString(sb, Actor.SeatName);
                sb.Append(",\"operator_mode\":"); AppendNullableString(sb, Actor.OperatorMode);
                sb.Append(",\"health\":"); AppendNullableDouble(sb, Actor.Health);
                if (Actor.HealthMax.HasValue) { sb.Append(",\"health_max\":"); AppendNullableDouble(sb, Actor.HealthMax); }
                if (Actor.Oxygen.HasValue) { sb.Append(",\"oxygen\":"); AppendNullableDouble(sb, Actor.Oxygen); }
                sb.Append(",\"heart_rate\":"); AppendNullableDouble(sb, Actor.HeartRate);
                sb.Append(",\"external_temp_c\":"); AppendNullableDouble(sb, Actor.ExternalTempC);
                sb.Append(",\"breathable\":"); AppendNullableBool(sb, Actor.Breathable);
                if (Actor.Gravity.HasValue) { sb.Append(",\"gravity\":"); AppendNullableDouble(sb, Actor.Gravity); }
                if (Actor.Pressure.HasValue) { sb.Append(",\"pressure\":"); AppendNullableDouble(sb, Actor.Pressure); }
                sb.Append('}');
            }

            sb.Append(",\"vehicle\":");
            if (Vehicle == null) sb.Append("null");
            else
            {
                sb.Append("{\"name\":"); AppendNullableString(sb, Vehicle.Name);
                sb.Append(",\"class_name\":"); AppendNullableString(sb, Vehicle.ClassName);
                sb.Append(",\"type\":"); AppendNullableString(sb, Vehicle.Type);
                sb.Append(",\"master_mode\":"); AppendNullableString(sb, Vehicle.MasterMode);
                sb.Append(",\"health\":"); AppendNullableDouble(sb, Vehicle.Health);
                sb.Append(",\"shield_level\":"); AppendNullableDouble(sb, Vehicle.ShieldLevel);
                sb.Append(",\"shield_faces\":"); AppendDoubleList(sb, Vehicle.ShieldFaces);
                sb.Append(",\"gunfire\":"); AppendNullableDouble(sb, Vehicle.Gunfire);
                sb.Append(",\"qt_state\":"); AppendNullableString(sb, Vehicle.QtState);
                sb.Append(",\"qt_destination\":"); AppendNullableString(sb, Vehicle.QtDestination);
                if (!string.IsNullOrEmpty(Vehicle.DoorsOpen)) { sb.Append(",\"doors_open\":"); JsonUtil.WriteString(sb, Vehicle.DoorsOpen); }
                if (Vehicle.GravityGenerators.HasValue) { sb.Append(",\"gravity_generators\":"); AppendNullableBool(sb, Vehicle.GravityGenerators); }
                if (Vehicle.LifeSupport.HasValue) { sb.Append(",\"life_support\":"); AppendNullableBool(sb, Vehicle.LifeSupport); }
                sb.Append('}');
            }

            sb.Append(",\"combat\":");
            if (Combat == null) sb.Append("null");
            else
            {
                sb.Append("{\"decoy_count\":"); AppendNullableInt(sb, Combat.DecoyCount);
                sb.Append(",\"noise_count\":"); AppendNullableInt(sb, Combat.NoiseCount);
                sb.Append(",\"ann_hit\":"); AppendNullableString(sb, Combat.AnnHit);
                sb.Append(",\"ann_misl\":"); AppendNullableString(sb, Combat.AnnMisl);
                sb.Append(",\"ann_radr\":"); AppendNullableString(sb, Combat.AnnRadr);
                sb.Append(",\"ann_prox\":"); AppendNullableString(sb, Combat.AnnProx);
                sb.Append(",\"ann_shld\":"); AppendNullableString(sb, Combat.AnnShld);
                sb.Append(",\"ann_wpn\":"); AppendNullableString(sb, Combat.AnnWpn);
                sb.Append(",\"ann_thr\":"); AppendNullableString(sb, Combat.AnnThr);
                sb.Append(",\"master_mode_spooled\":"); AppendNullableBool(sb, Combat.MasterModeSpooled);
                sb.Append(",\"weapons_total\":"); AppendNullableInt(sb, Combat.WeaponsTotal);
                sb.Append(",\"weapons_powered\":"); AppendNullableInt(sb, Combat.WeaponsPowered);
                sb.Append(",\"weapons_ready\":"); AppendNullableInt(sb, Combat.WeaponsReady);
                sb.Append(",\"weapon_preset\":"); AppendNullableString(sb, Combat.WeaponPreset);
                sb.Append('}');
            }

            sb.Append(",\"events\":"); AppendStringList(sb, Events);
            sb.Append(",\"combat_events\":"); AppendStringList(sb, CombatEvents);
            sb.Append('}');
            return sb.ToString();
        }

        private static void AppendNullableString(StringBuilder sb, string value)
        {
            if (value == null) sb.Append("null"); else JsonUtil.WriteString(sb, value);
        }
        private static void AppendFiniteDouble(StringBuilder sb, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) sb.Append("null");
            else sb.Append(value.ToString("R", CultureInfo.InvariantCulture));
        }
        private static void AppendNullableDouble(StringBuilder sb, double? value)
        {
            if (!value.HasValue) sb.Append("null"); else AppendFiniteDouble(sb, value.Value);
        }
        private static void AppendNullableInt(StringBuilder sb, int? value)
        {
            if (!value.HasValue) sb.Append("null"); else sb.Append(value.Value.ToString(CultureInfo.InvariantCulture));
        }
        private static void AppendNullableLong(StringBuilder sb, long? value)
        {
            if (!value.HasValue) sb.Append("null"); else sb.Append(value.Value.ToString(CultureInfo.InvariantCulture));
        }
        private static void AppendNullableULong(StringBuilder sb, ulong? value)
        {
            if (!value.HasValue) sb.Append("null"); else sb.Append(value.Value.ToString(CultureInfo.InvariantCulture));
        }
        private static void AppendNullableBool(StringBuilder sb, bool? value)
        {
            if (!value.HasValue) sb.Append("null"); else sb.Append(value.Value ? "true" : "false");
        }
        private static void AppendVec3(StringBuilder sb, Vec3 vec)
        {
            if (vec == null) { sb.Append("null"); return; }
            sb.Append("{\"x\":"); AppendFiniteDouble(sb, vec.X);
            sb.Append(",\"y\":"); AppendFiniteDouble(sb, vec.Y);
            sb.Append(",\"z\":"); AppendFiniteDouble(sb, vec.Z);
            sb.Append('}');
        }
        private static void AppendStringList(StringBuilder sb, List<string> list)
        {
            if (list == null || list.Count == 0) { sb.Append("[]"); return; }
            sb.Append('[');
            for (int i = 0; i < list.Count; i++) { if (i > 0) sb.Append(','); AppendNullableString(sb, list[i]); }
            sb.Append(']');
        }
        private static void AppendDoubleList(StringBuilder sb, List<double> list)
        {
            if (list == null || list.Count == 0) { sb.Append("[]"); return; }
            sb.Append('[');
            for (int i = 0; i < list.Count; i++) { if (i > 0) sb.Append(','); AppendFiniteDouble(sb, list[i]); }
            sb.Append(']');
        }
    }

    public sealed class PipelineSnapshot
    {
        public bool IsRunning { get; set; }
        public double CaptureHz { get; set; }
        public double OcrHz { get; set; }
        public double FusionHz { get; set; }
        public double AvgOcrLatencyMs { get; set; }
        public double P95OcrLatencyMs { get; set; }
        public long TotalFrames { get; set; }
        public long OutliersRejected { get; set; }
        public bool OcrOk { get; set; }
        public string LastOcrStatus { get; set; }
        public string GrpcStatus { get; set; }
        public double GrpcHz { get; set; }
        public ulong? GrpcLastSeq { get; set; }
        public string OutputFilePath { get; set; }
        public long CaptureErrors { get; set; }
        public long OcrErrors { get; set; }
        public long SinkErrors { get; set; }
        public string LastSinkError { get; set; }
        public double OcrQualityPct { get; set; }
        public double CamDirOkPct { get; set; }
        public double ActiveElapsedSec { get; set; }
        public string RecordingMode { get; set; }
        public string ClockSyncSummary { get; set; }
        public string ToastMessage { get; set; }
        public string OcrQualityWarning { get; set; }
        public string OcrBackend { get; set; }
        public double OcrMeanNcc { get; set; }
        public long OcrAtlasHits { get; set; }
        public long OcrWinRtFallbacks { get; set; }
        public long OcrQueueDrops { get; set; }
        public long OcrEmptyDrops { get; set; }
        public long OcrDuplicateSkips { get; set; }
        public long OcrOutOfOrderDrops { get; set; }
        public int OcrActiveWorkers { get; set; }
        public bool OcrRescueWorkerActive { get; set; }
        public long OcrDroppedFrames { get { return OcrQueueDrops + OcrEmptyDrops; } }
        public bool OversampleActive { get; set; }
        public string ReadinessHint { get; set; }
        public string DebugProbeSummary { get; set; }
        public string DebugProbeDir { get; set; }
        public UnifiedTelemetryFrame LatestFrame { get; set; }
        public IList<string> LatestRawOcrLines { get; set; }
        // RAM-only live diagnostics & ActorVitals probe (never serialized into .apreplay).
        public LivePerfDiagSnapshot PerfDiag { get; set; }
        public LiveActorVitalsProbe VitalsProbe { get; set; }

        public PipelineSnapshot()
        {
            LastOcrStatus = "Idle";
            GrpcStatus = "Disconnected";
            OutputFilePath = string.Empty;
            LastSinkError = string.Empty;
            RecordingMode = "IDLE";
            ClockSyncSummary = string.Empty;
            ToastMessage = string.Empty;
            OcrQualityWarning = string.Empty;
            OcrBackend = "Idle";
            ReadinessHint = "Waiting for spawn...";
            DebugProbeSummary = "Off";
            DebugProbeDir = string.Empty;
            LatestRawOcrLines = new List<string>(0);
        }
    }
}

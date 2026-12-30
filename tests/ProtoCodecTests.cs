using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Apsil.Agent.Common;

namespace Apsil.Agent.Tests
{
    public static class ProtoCodecTests
    {
        public static void RunAll(TestRunnerContext ctx)
        {
            ctx.Run("ProtoCodec.TelemetryStreamFullRoundTrip", TestTelemetryStreamFullRoundTrip);
            ctx.Run("ProtoCodec.ListTriggerableActionsRoundTrip", TestListTriggerableActionsRoundTrip);
            ctx.Run("ProtoCodec.PackedAndUnpackedRepeatedFloat", TestPackedAndUnpackedRepeatedFloat);
            ctx.Run("ProtoCodec.NegativeInt32AndUnknownEnums", TestNegativeInt32AndUnknownEnums);
            ctx.Run("ProtoCodec.OptionalPresenceVsUnsetAndJsonOmission", TestOptionalPresenceVsUnset);
            ctx.Run("ProtoCodec.UnknownFieldsAndSchemaDrivenStringDecoding", TestUnknownFieldsAndSchemaDrivenString);
            ctx.Run("ProtoCodec.ContextSignatureComputation", TestContextSignature);
            ctx.Run("JsonUtil.FloatSentinelsSurrogatesInt64AndLocale", TestJsonUtilEdgeCases);
        }

        private static void TestTelemetryStreamFullRoundTrip()
        {
            TelemetryStreamResponse orig = BuildFullTelemetryResponse();
            byte[] encoded = ProtoWireDecoder.EncodeTelemetryStreamResponse(orig);
            List<UnknownFieldObservation> unknown = new List<UnknownFieldObservation>();
            TelemetryStreamResponse dec = ProtoWireDecoder.DecodeTelemetryStreamResponse(encoded, unknown);

            AssertEqual(0, unknown.Count, "Expected zero unknown fields");
            AssertTrue(dec.Header != null, "Header null");
            AssertEqual(12345678901234UL, dec.Header.Sequence, "Header.Sequence");
            AssertEqual(1797782988349L, dec.Header.GameTimeUnixMs, "Header.GameTimeUnixMs");

            AssertTrue(dec.Vehicle != null && dec.Vehicle.State != null, "Vehicle.State");
            VehicleState vs = dec.Vehicle.State;
            AssertEqual("Cutlass Black", vs.Name, "Vehicle.Name");
            AssertEqual("DRAK_Cutlass_Black_Exec_Stealth", vs.ClassName, "Vehicle.ClassName");
            AssertEqual("Drake Interplanetary", vs.Manufacturer, "Vehicle.Manufacturer");
            AssertEqual(VehicleType.Spaceship, vs.Type, "Vehicle.Type");
            AssertTrue(vs.LightsEnabled, "LightsEnabled");
            AssertEqual(DoorOpenState.Opened, vs.Doors.OpenState, "Doors.OpenState");
            AssertEqual(DoorLockState.Unlocked, vs.Doors.LockState, "Doors.LockState");
            AssertEqual(AnnunciatorState.Nominal, vs.Annunciators.Pwr, "Annunciator.Pwr");
            AssertEqual(AnnunciatorState.MajorFlashing, vs.Annunciators.Misl, "Annunciator.Misl");
            AssertTrue(vs.Flight.State.IsLanded, "Flight.State.IsLanded");
            AssertTrue(vs.Flight.State.HasGear, "HasGear");
            AssertEqual(VehicleComponentDeploymentState.Deployed, vs.Flight.State.Gear, "Gear");
            AssertTrue(vs.Flight.State.HasVtol, "HasVtol");
            AssertEqual(VehicleComponentDeploymentState.Deploying, vs.Flight.State.Vtol, "Vtol");
            AssertTrue(vs.Flight.State.HasTransformation, "HasTransformation");
            AssertEqual(VehicleComponentDeploymentState.Retracted, vs.Flight.State.Transformation, "Transformation");
            AssertTrue(vs.Flight.Settings.IfcsCoupled.Enabled && vs.Flight.Settings.IfcsCoupled.Active, "IfcsCoupled");
            AssertTrue(vs.Flight.Settings.FlightLightAmplification, "FlightLightAmplification");
            AssertFloatClose(245.5f, vs.Flight.Instruments.Speed, 0.001f, "Speed");
            AssertTrue(vs.Flight.Instruments.HasQuantumFuel, "HasQuantumFuel");
            AssertFloatClose(0.82f, vs.Flight.Instruments.QuantumFuel, 0.001f, "QuantumFuel");
            AssertTrue(vs.Flight.Instruments.HasAltitude, "HasAltitude");
            AssertFloatClose(1250.25f, vs.Flight.Instruments.Altitude, 0.001f, "Altitude");
            AssertFloatClose(1.5f, vs.Flight.Instruments.GMeter.Current, 0.001f, "GMeter.Current");
            AssertTrue(vs.Flight.Instruments.Boost.Engaged, "Boost.Engaged");
            AssertTrue(vs.Power.Powerplants && vs.Power.ShieldEmitters, "Power");
            AssertFloatClose(0.95f, vs.Shields.Level, 0.001f, "Shields.Level");
            AssertEqual(4, vs.Shields.Faces.Count, "Shields.Faces.Count");
            AssertFloatClose(0.75f, vs.Shields.Faces[2], 0.001f, "Shields.Faces[2]");
            AssertTrue(vs.HasHealth, "HasHealth");
            AssertFloatClose(0.99f, vs.Health, 0.001f, "Vehicle.Health");
            AssertEqual(VehicleMasterMode.Scm, vs.MasterMode.Mode, "MasterMode.Mode");
            AssertTrue(vs.MasterMode.Spooled, "MasterMode.Spooled");
            AssertEqual(QuantumTravelState.Traveling, vs.QuantumTravel.State, "QuantumTravel.State");
            AssertEqual("Crusader", vs.QuantumTravel.Destination.DisplayName, "QuantumTravel.Destination");
            AssertTrue(vs.QuantumTravel.HasEtaSeconds, "HasEtaSeconds");
            AssertFloatClose(14.5f, vs.QuantumTravel.EtaSeconds, 0.001f, "EtaSeconds");
            AssertTrue(vs.QuantumTravel.HasRemainingDistanceM, "HasRemainingDistanceM");
            AssertTrue(Math.Abs(123456789.5 - vs.QuantumTravel.RemainingDistanceM) < 0.01, "RemainingDistanceM");

            AssertTrue(dec.Weapons != null, "Weapons");
            AssertEqual(2U, dec.Weapons.PresetIndex, "PresetIndex");
            AssertEqual("Default", dec.Weapons.PresetName, "PresetName");
            AssertEqual(2, dec.Weapons.Weapons.Count, "Weapons.Count");
            AssertEqual("CF-337 Panther", dec.Weapons.Weapons[0].Name, "Weapon[0].Name");
            AssertEqual(2, dec.Weapons.Countermeasures.Count, "Countermeasures.Count");
            AssertEqual(CountermeasureType.Decoy, dec.Weapons.Countermeasures[0].Type, "CM[0].Type");
            AssertEqual(24U, dec.Weapons.Countermeasures[0].Amount, "CM[0].Amount");

            AssertTrue(dec.Events != null && dec.Events.Events.Count == 2, "Events.Count");
            AssertEqual(GameEventType.ActorEnterSeat, dec.Events.Events[0].Type, "Event[0]");
            AssertEqual(GameEventType.ActorDowned, dec.Events.Events[1].Type, "Event[1]");

            AssertTrue(dec.Actor != null && dec.Actor.Vitals != null && dec.Actor.State != null && dec.Actor.Environment != null, "Actor");
            AssertFloatClose(98.5f, dec.Actor.Vitals.Health.Current, 0.001f, "Actor.Health");
            AssertEqual(-3, dec.Actor.Vitals.IntoxicationLevel, "IntoxicationLevel");
            AssertEqual(ActorLocomotionState.Seated, dec.Actor.State.Locomotion, "Locomotion");
            AssertEqual(ActorCrewRole.Pilot, dec.Actor.State.CrewRole, "CrewRole");
            AssertEqual("PilotSeat", dec.Actor.State.SeatName, "SeatName");
            AssertEqual(5000000000L, dec.Actor.State.UecBalance, "UecBalance");
            AssertTrue(dec.Actor.State.HasOperatorMode, "HasOperatorMode");
            AssertEqual(ActorOperatorMode.Flight, dec.Actor.State.OperatorMode, "OperatorMode");
            AssertEqual(2, dec.Actor.State.Location.Hierarchy.Count, "Location.Hierarchy.Count");
            AssertEqual("UnclaimedSpace", dec.Actor.State.Location.Jurisdiction.Id, "Jurisdiction.Id");
            AssertEqual("Bounty Hunter", dec.Actor.State.TrackedContract.Details.Title, "Contract.Title");
            AssertTrue(dec.Actor.State.TrackedContract.Details.HasEndsAtUnixMs, "HasEndsAtUnixMs");
            AssertEqual(1797790000000L, dec.Actor.State.TrackedContract.Details.EndsAtUnixMs, "EndsAtUnixMs");
            AssertEqual(3U, dec.Actor.State.CrimeStat, "CrimeStat");
            AssertEqual("PilotAce", dec.Actor.State.PlayerName, "PlayerName");
            AssertTrue(dec.Actor.Environment.BreathableAtmosphere, "BreathableAtmosphere");

            AssertTrue(dec.ForceFeedback != null && dec.ForceFeedback.Angular != null && dec.ForceFeedback.Linear != null, "ForceFeedback");
            AssertFloatClose(0.4f, dec.ForceFeedback.Angular.X.Resistance, 0.001f, "Angular.X.Resistance");
            AssertFloatClose(0.25f, dec.ForceFeedback.StickShaker, 0.001f, "StickShaker");

            AssertTrue(dec.Turret != null && dec.Turret.LightAmplification, "Turret.LightAmplification");

            AssertTrue(dec.Game != null && dec.Game.Debug != null, "Game.Debug");
            AssertEqual(GameState.InGame, dec.Game.State, "Game.State");
            AssertEqual("SC_Default", dec.Game.GameMode, "GameMode");
            AssertFloatClose(60.5f, dec.Game.Debug.Fps, 0.001f, "Debug.Fps");
            AssertTrue(dec.Game.Debug.HasGpuMs, "HasGpuMs");
            AssertEqual(8192U, dec.Game.Debug.Vram.UsedMb, "Vram.UsedMb");
            AssertFloatClose(22.5f, dec.Game.Debug.Network.PingMs, 0.001f, "Network.PingMs");
            AssertEqual(2U, dec.Game.Debug.Server.HitchCount, "Server.HitchCount");
            AssertEqual(1797782900000L, dec.Game.Debug.UniverseTimeUnixMs, "UniverseTimeUnixMs");
            AssertTrue(dec.Game.Debug.HasShardId, "HasShardId");
            AssertEqual("pub_us_1", dec.Game.Debug.ShardId, "ShardId");
            AssertTrue(dec.Game.Debug.HasShardName, "HasShardName");
            AssertEqual("US-East-001", dec.Game.Debug.ShardName, "ShardName");
        }

        private static void TestListTriggerableActionsRoundTrip()
        {
            ListTriggerableActionsResponse resp = new ListTriggerableActionsResponse();
            TriggerableAction a1 = new TriggerableAction();
            a1.ActionName = "v_lights";
            a1.Category = "lights_controller";
            a1.Holdable = false;
            resp.Actions.Add(a1);

            TriggerableAction a2 = new TriggerableAction();
            a2.ActionName = "v_boost";
            a2.Category = "spaceship_movement";
            a2.Holdable = true;
            resp.Actions.Add(a2);

            byte[] bytes = ProtoWireDecoder.EncodeListTriggerableActionsResponse(resp);
            List<UnknownFieldObservation> unknown = new List<UnknownFieldObservation>();
            ListTriggerableActionsResponse dec = ProtoWireDecoder.DecodeListTriggerableActionsResponse(bytes, unknown);

            AssertEqual(0, unknown.Count, "Unknown count");
            AssertEqual(2, dec.Actions.Count, "Actions.Count");
            AssertEqual("v_lights", dec.Actions[0].ActionName, "Action[0].Name");
            AssertEqual(false, dec.Actions[0].Holdable, "Action[0].Holdable");
            AssertEqual("v_boost", dec.Actions[1].ActionName, "Action[1].Name");
            AssertEqual("spaceship_movement", dec.Actions[1].Category, "Action[1].Category");
            AssertEqual(true, dec.Actions[1].Holdable, "Action[1].Holdable");
        }

        private static void TestPackedAndUnpackedRepeatedFloat()
        {
            TelemetryStreamResponse msg = new TelemetryStreamResponse();
            msg.Vehicle = new VehicleFrame();
            msg.Vehicle.State = new VehicleState();
            msg.Vehicle.State.Shields = new VehicleShields();
            msg.Vehicle.State.Shields.Level = 0.8f;
            msg.Vehicle.State.Shields.Faces.Add(0.1f);
            msg.Vehicle.State.Shields.Faces.Add(0.2f);
            msg.Vehicle.State.Shields.Faces.Add(0.3f);
            msg.Vehicle.State.Shields.Faces.Add(0.4f);

            byte[] packedBytes = ProtoWireDecoder.EncodeTelemetryStreamResponse(msg);
            TelemetryStreamResponse decPacked = ProtoWireDecoder.DecodeTelemetryStreamResponse(packedBytes, null);
            AssertEqual(4, decPacked.Vehicle.State.Shields.Faces.Count, "Packed faces count");
            AssertFloatClose(0.3f, decPacked.Vehicle.State.Shields.Faces[2], 0.0001f, "Packed face[2]");

            MemoryStream shieldsMs = new MemoryStream();
            WriteTag(shieldsMs, 1, 5);
            WriteFloatLE(shieldsMs, 0.5f);
            float[] expectedFaces = new float[] { 0.25f, 0.5f, 0.75f, 1.0f };
            for (int i = 0; i < expectedFaces.Length; i++)
            {
                WriteTag(shieldsMs, 2, 5);
                WriteFloatLE(shieldsMs, expectedFaces[i]);
            }

            MemoryStream vsMs = new MemoryStream();
            WriteBytesField(vsMs, 10, shieldsMs.ToArray());
            MemoryStream vfMs = new MemoryStream();
            WriteBytesField(vfMs, 2, vsMs.ToArray());
            MemoryStream topMs = new MemoryStream();
            WriteBytesField(topMs, 3, vfMs.ToArray());

            TelemetryStreamResponse decUnpacked = ProtoWireDecoder.DecodeTelemetryStreamResponse(topMs.ToArray(), null);
            AssertEqual(4, decUnpacked.Vehicle.State.Shields.Faces.Count, "Unpacked faces count");
            for (int i = 0; i < expectedFaces.Length; i++)
            {
                AssertFloatClose(expectedFaces[i], decUnpacked.Vehicle.State.Shields.Faces[i], 0.0001f, "Unpacked face");
            }
        }

        private static void TestNegativeInt32AndUnknownEnums()
        {
            int[] negCases = new int[] { -1, -42, int.MinValue };
            for (int i = 0; i < negCases.Length; i++)
            {
                TelemetryStreamResponse resp = new TelemetryStreamResponse();
                resp.Actor = new ActorFrame();
                resp.Actor.Vitals = new ActorVitals();
                resp.Actor.Vitals.IntoxicationLevel = negCases[i];

                byte[] wire = ProtoWireDecoder.EncodeTelemetryStreamResponse(resp);
                TelemetryStreamResponse dec = ProtoWireDecoder.DecodeTelemetryStreamResponse(wire, null);
                AssertEqual(negCases[i], dec.Actor.Vitals.IntoxicationLevel, "Negative int32 round-trip");
            }

            AssertEqual("UNKNOWN_10", ProtoEnumNames.Format((ActorOperatorMode)10), "ActorOperatorMode(10)");
            AssertEqual("UNKNOWN_10", ProtoEnumNames.FormatShort((ActorOperatorMode)10), "ActorOperatorMode short(10)");
            AssertEqual("UNKNOWN_99", ProtoEnumNames.Format((VehicleType)99), "VehicleType(99)");
            AssertEqual("UNKNOWN_77", ProtoEnumNames.Format((QuantumTravelState)77), "QuantumTravelState(77)");
            AssertEqual("UNKNOWN_42", ProtoEnumNames.Format((GameState)42), "GameState(42)");
            AssertEqual("UNKNOWN_99", ProtoEnumNames.Format((GameEventType)99), "GameEventType(99)");
        }

        private static void TestOptionalPresenceVsUnset()
        {
            TelemetryStreamResponse empty = new TelemetryStreamResponse();
            empty.Header = new FrameHeader();
            empty.Header.Sequence = 1;
            Dictionary<string, object> emptyJson = empty.ToJsonObject();
            AssertTrue(emptyJson.ContainsKey("header"), "header present");
            AssertTrue(!emptyJson.ContainsKey("vehicle"), "vehicle omitted");
            AssertTrue(!emptyJson.ContainsKey("weapons"), "weapons omitted");
            AssertTrue(!emptyJson.ContainsKey("events"), "events omitted");
            AssertTrue(!emptyJson.ContainsKey("actor"), "actor omitted");
            AssertTrue(!emptyJson.ContainsKey("force_feedback"), "force_feedback omitted");
            AssertTrue(!emptyJson.ContainsKey("turret"), "turret omitted");
            AssertTrue(!emptyJson.ContainsKey("game"), "game omitted");

            TelemetryStreamResponse setDefaults = new TelemetryStreamResponse();
            setDefaults.Vehicle = new VehicleFrame();
            setDefaults.Vehicle.State = new VehicleState();
            setDefaults.Vehicle.State.HasHealth = true;
            setDefaults.Vehicle.State.Health = 0f;
            setDefaults.Vehicle.State.Flight = new VehicleFlight();
            setDefaults.Vehicle.State.Flight.State = new VehicleFlightState();
            setDefaults.Vehicle.State.Flight.State.HasGear = true;
            setDefaults.Vehicle.State.Flight.State.Gear = VehicleComponentDeploymentState.Unspecified;
            setDefaults.Vehicle.State.Flight.Instruments = new VehicleFlightInstruments();
            setDefaults.Vehicle.State.Flight.Instruments.HasQuantumFuel = true;
            setDefaults.Vehicle.State.Flight.Instruments.QuantumFuel = 0f;
            setDefaults.Actor = new ActorFrame();
            setDefaults.Actor.State = new ActorState();
            setDefaults.Actor.State.HasOperatorMode = true;
            setDefaults.Actor.State.OperatorMode = ActorOperatorMode.Unspecified;
            setDefaults.Game = new GameFrame();
            setDefaults.Game.Debug = new GameDebugInfo();
            setDefaults.Game.Debug.HasShardId = true;
            setDefaults.Game.Debug.ShardId = string.Empty;

            byte[] bytes = ProtoWireDecoder.EncodeTelemetryStreamResponse(setDefaults);
            TelemetryStreamResponse dec = ProtoWireDecoder.DecodeTelemetryStreamResponse(bytes, null);

            AssertTrue(dec.Vehicle.State.HasHealth, "HasHealth preserved for 0f");
            AssertTrue(!dec.Vehicle.State.Flight.State.HasVtol, "HasVtol unset");
            AssertTrue(dec.Vehicle.State.Flight.State.HasGear, "HasGear preserved for Unspecified");
            AssertTrue(dec.Vehicle.State.Flight.Instruments.HasQuantumFuel, "HasQuantumFuel preserved for 0f");
            AssertTrue(!dec.Vehicle.State.Flight.Instruments.HasAltitude, "HasAltitude unset");
            AssertTrue(dec.Actor.State.HasOperatorMode, "HasOperatorMode preserved for Unspecified");
            AssertTrue(dec.Game.Debug.HasShardId, "HasShardId preserved for empty string");
            AssertTrue(!dec.Game.Debug.HasShardName, "HasShardName unset");

            Dictionary<string, object> decJson = dec.ToJsonObject();
            Dictionary<string, object> vState = (Dictionary<string, object>)((Dictionary<string, object>)decJson["vehicle"])["state"];
            AssertTrue(vState.ContainsKey("health"), "health key in JSON when HasHealth=true");
            Dictionary<string, object> fState = (Dictionary<string, object>)((Dictionary<string, object>)vState["flight"])["state"];
            AssertTrue(fState.ContainsKey("gear"), "gear key in JSON when HasGear=true");
            AssertTrue(!fState.ContainsKey("vtol"), "vtol omitted when HasVtol=false");
            Dictionary<string, object> dbg = (Dictionary<string, object>)((Dictionary<string, object>)decJson["game"])["debug"];
            AssertTrue(dbg.ContainsKey("shard_id"), "shard_id key in JSON when HasShardId=true");
            AssertTrue(!dbg.ContainsKey("shard_name"), "shard_name omitted when HasShardName=false");
        }

        private static void TestUnknownFieldsAndSchemaDrivenString()
        {
            MemoryStream locNameMs = new MemoryStream();
            WriteStringField(locNameMs, 1, "UnclaimedSpace");
            WriteStringField(locNameMs, 2, "Unclaimed Space");
            WriteVarintField(locNameMs, 99, 42UL);
            WriteTag(locNameMs, 100, 1);
            locNameMs.Write(new byte[8], 0, 8);
            WriteBytesField(locNameMs, 101, new byte[] { 1, 2, 3 });
            WriteFloatField(locNameMs, 102, 1.0f);

            MemoryStream locMs = new MemoryStream();
            WriteBytesField(locMs, 2, locNameMs.ToArray());
            MemoryStream actorStateMs = new MemoryStream();
            WriteBytesField(actorStateMs, 6, locMs.ToArray());
            WriteStringField(actorStateMs, 9, "UnclaimedSpace");
            MemoryStream actorMs = new MemoryStream();
            WriteBytesField(actorMs, 2, actorStateMs.ToArray());
            MemoryStream topMs = new MemoryStream();
            WriteBytesField(topMs, 6, actorMs.ToArray());
            WriteVarintField(topMs, 77, 123UL);

            List<UnknownFieldObservation> obs = new List<UnknownFieldObservation>();
            TelemetryStreamResponse dec = ProtoWireDecoder.DecodeTelemetryStreamResponse(topMs.ToArray(), obs);

            AssertEqual("UnclaimedSpace", dec.Actor.State.Location.Jurisdiction.Id, "Jurisdiction.Id string");
            AssertEqual("UnclaimedSpace", dec.Actor.State.PlayerName, "PlayerName string");
            AssertEqual(5, obs.Count, "Unknown field observations");
            AssertEqual("LocationName", obs[0].MessageName, "Unknown[0].MessageName");
            AssertEqual(99, obs[0].FieldNumber, "Unknown[0].FieldNumber");
            AssertEqual("TelemetryStreamResponse", obs[4].MessageName, "Unknown[4].MessageName");
            AssertEqual(77, obs[4].FieldNumber, "Unknown[4].FieldNumber");
        }

        private static void TestContextSignature()
        {
            AssertEqual("NONE|menu=unknown|none|NONE|NONE|UNSET|none|UNSET|UNSET|armistice=unknown",
                TelemetryContextSignature.Compute(null), "null context signature");

            TelemetryStreamResponse resp = BuildFullTelemetryResponse();
            string sig = TelemetryContextSignature.Compute(resp);
            AssertEqual(
                "IN_GAME|menu=false|SC_Default|SEATED|PILOT|FLIGHT|DRAK_Cutlass_Black_Exec_Stealth|SCM|TRAVELING|armistice=false",
                sig,
                "full context signature");
        }

        private static void TestJsonUtilEdgeCases()
        {
            CultureInfo prev = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

                Dictionary<string, object> obj = new Dictionary<string, object>(StringComparer.Ordinal);
                obj["max_f"] = float.MaxValue;
                obj["nan_f"] = float.NaN;
                obj["inf_f"] = float.PositiveInfinity;
                obj["ninf_d"] = double.NegativeInfinity;
                obj["pi"] = 3.14159265;
                obj["u64"] = ulong.MaxValue;
                obj["i64_min"] = long.MinValue;
                obj["seq"] = 1797782988349L;

                string json = JsonUtil.Serialize(obj);
                if (json.IndexOf("NaN", StringComparison.Ordinal) >= 0 || json.IndexOf("Infinity", StringComparison.Ordinal) >= 0)
                {
                    throw new InvalidOperationException("Non-finite float leaked into JSON: " + json);
                }
                if (json.IndexOf("3,14", StringComparison.Ordinal) >= 0)
                {
                    throw new InvalidOperationException("Locale comma leaked into JSON: " + json);
                }

                Dictionary<string, object> parsed = JsonUtil.ParseObject(json);
                AssertTrue(parsed["nan_f"] == null, "NaN serialized as null");
                AssertTrue(parsed["inf_f"] == null, "+Inf serialized as null");
                AssertTrue(parsed["ninf_d"] == null, "-Inf serialized as null");

                double maxF;
                AssertTrue(JsonUtil.TryGetDouble(parsed["max_f"], out maxF), "float.MaxValue parsed as finite double");
                AssertTrue(!double.IsInfinity(maxF) && maxF > 3.4e38, "float.MaxValue value");

                ulong u64;
                AssertTrue(JsonUtil.TryGetULong(parsed["u64"], out u64) && u64 == ulong.MaxValue, "ulong.MaxValue precision");
                long i64Min;
                AssertTrue(JsonUtil.TryGetLong(parsed["i64_min"], out i64Min) && i64Min == long.MinValue, "long.MinValue precision");
                long seq;
                AssertTrue(JsonUtil.TryGetLong(parsed["seq"], out seq) && seq == 1797782988349L, "64-bit seq precision");
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prev;
            }

            Dictionary<string, object> uni = JsonUtil.ParseObject("{\"s\":\"Hello \\u0041 \\uD83D\\uDE80\"}");
            AssertEqual("Hello A \uD83D\uDE80", (string)uni["s"], "Surrogate pair unescape");
        }

        private static TelemetryStreamResponse BuildFullTelemetryResponse()
        {
            TelemetryStreamResponse r = new TelemetryStreamResponse();
            r.Header = new FrameHeader();
            r.Header.Sequence = 12345678901234UL;
            r.Header.GameTimeUnixMs = 1797782988349L;

            r.Vehicle = new VehicleFrame();
            r.Vehicle.State = new VehicleState();
            VehicleState vs = r.Vehicle.State;
            vs.Name = "Cutlass Black";
            vs.ClassName = "DRAK_Cutlass_Black_Exec_Stealth";
            vs.Manufacturer = "Drake Interplanetary";
            vs.Type = VehicleType.Spaceship;
            vs.LightsEnabled = true;
            vs.Doors = new VehicleDoorState();
            vs.Doors.OpenState = DoorOpenState.Opened;
            vs.Doors.LockState = DoorLockState.Unlocked;
            vs.Annunciators = new VehicleAnnunciator();
            vs.Annunciators.Pwr = AnnunciatorState.Nominal;
            vs.Annunciators.Misl = AnnunciatorState.MajorFlashing;
            vs.Flight = new VehicleFlight();
            vs.Flight.State = new VehicleFlightState();
            vs.Flight.State.IsLanded = true;
            vs.Flight.State.HasGear = true;
            vs.Flight.State.Gear = VehicleComponentDeploymentState.Deployed;
            vs.Flight.State.HasVtol = true;
            vs.Flight.State.Vtol = VehicleComponentDeploymentState.Deploying;
            vs.Flight.State.HasTransformation = true;
            vs.Flight.State.Transformation = VehicleComponentDeploymentState.Retracted;
            vs.Flight.Settings = new VehicleFlightSettings();
            vs.Flight.Settings.IfcsCoupled = new Availability();
            vs.Flight.Settings.IfcsCoupled.Enabled = true;
            vs.Flight.Settings.IfcsCoupled.Active = true;
            vs.Flight.Settings.FlightLightAmplification = true;
            vs.Flight.Instruments = new VehicleFlightInstruments();
            vs.Flight.Instruments.Speed = 245.5f;
            vs.Flight.Instruments.HydrogenFuel = 0.91f;
            vs.Flight.Instruments.HasQuantumFuel = true;
            vs.Flight.Instruments.QuantumFuel = 0.82f;
            vs.Flight.Instruments.GMeter = new Gauge();
            vs.Flight.Instruments.GMeter.Current = 1.5f;
            vs.Flight.Instruments.GMeter.Max = 10.0f;
            vs.Flight.Instruments.Boost = new VehicleThrusterBoost();
            vs.Flight.Instruments.Boost.Engaged = true;
            vs.Flight.Instruments.Boost.Output = 0.7f;
            vs.Flight.Instruments.Boost.Reserves = 0.9f;
            vs.Flight.Instruments.HasAltitude = true;
            vs.Flight.Instruments.Altitude = 1250.25f;
            vs.Flight.Instruments.RadarAltitude = 300.0f;
            vs.Flight.Instruments.VerticalSpeedIndicator = -2.5f;
            vs.Flight.Instruments.AtmosphericDensity = 0.6f;
            vs.Flight.Instruments.Heading = 180.0f;
            vs.Power = new VehiclePowerState();
            vs.Power.Powerplants = true;
            vs.Power.ShieldEmitters = true;
            vs.Shields = new VehicleShields();
            vs.Shields.Level = 0.95f;
            vs.Shields.Faces.Add(1.0f);
            vs.Shields.Faces.Add(0.9f);
            vs.Shields.Faces.Add(0.75f);
            vs.Shields.Faces.Add(0.95f);
            vs.HasHealth = true;
            vs.Health = 0.99f;
            vs.MasterMode = new VehicleMasterModeState();
            vs.MasterMode.Mode = VehicleMasterMode.Scm;
            vs.MasterMode.Spooled = true;
            vs.QuantumTravel = new VehicleQuantumTravel();
            vs.QuantumTravel.State = QuantumTravelState.Traveling;
            vs.QuantumTravel.SpoolRatio = 1.0f;
            vs.QuantumTravel.CalibrationRatio = 1.0f;
            vs.QuantumTravel.Destination = new LocationName();
            vs.QuantumTravel.Destination.Id = "Crusader";
            vs.QuantumTravel.Destination.DisplayName = "Crusader";
            vs.QuantumTravel.HasEtaSeconds = true;
            vs.QuantumTravel.EtaSeconds = 14.5f;
            vs.QuantumTravel.HasRemainingDistanceM = true;
            vs.QuantumTravel.RemainingDistanceM = 123456789.5;

            r.Weapons = new WeaponsFrame();
            r.Weapons.Settings = new WeaponsSettings();
            r.Weapons.Settings.GimbalsLocked = true;
            r.Weapons.PresetIndex = 2;
            r.Weapons.PresetName = "Default";
            WeaponState w1 = new WeaponState();
            w1.Name = "CF-337 Panther";
            w1.IsPowered = true;
            w1.ReadyToFire = true;
            w1.ContainedInPreset = true;
            r.Weapons.Weapons.Add(w1);
            WeaponState w2 = new WeaponState();
            w2.Name = "Attrition-3";
            w2.IsPowered = true;
            r.Weapons.Weapons.Add(w2);
            Countermeasures cm1 = new Countermeasures();
            cm1.Type = CountermeasureType.Decoy;
            cm1.Amount = 24;
            r.Weapons.Countermeasures.Add(cm1);
            Countermeasures cm2 = new Countermeasures();
            cm2.Type = CountermeasureType.Noise;
            cm2.Amount = 6;
            r.Weapons.Countermeasures.Add(cm2);

            r.Events = new EventsFrame();
            GameEvent ge1 = new GameEvent();
            ge1.Type = GameEventType.ActorEnterSeat;
            r.Events.Events.Add(ge1);
            GameEvent ge2 = new GameEvent();
            ge2.Type = GameEventType.ActorDowned;
            r.Events.Events.Add(ge2);

            r.Actor = new ActorFrame();
            r.Actor.Vitals = new ActorVitals();
            r.Actor.Vitals.Health = new Gauge();
            r.Actor.Vitals.Health.Current = 98.5f;
            r.Actor.Vitals.Health.Max = 100.0f;
            r.Actor.Vitals.HeartRate = 72.0f;
            r.Actor.Vitals.Gravity = 1.0f;
            r.Actor.Vitals.IntoxicationLevel = -3;
            r.Actor.State = new ActorState();
            r.Actor.State.Locomotion = ActorLocomotionState.Seated;
            r.Actor.State.CrewRole = ActorCrewRole.Pilot;
            r.Actor.State.SeatName = "PilotSeat";
            r.Actor.State.UecBalance = 5000000000L;
            r.Actor.State.HasOperatorMode = true;
            r.Actor.State.OperatorMode = ActorOperatorMode.Flight;
            r.Actor.State.Location = new ActorLocation();
            LocationName ln1 = new LocationName();
            ln1.Id = "Stanton";
            ln1.DisplayName = "Stanton System";
            r.Actor.State.Location.Hierarchy.Add(ln1);
            LocationName ln2 = new LocationName();
            ln2.Id = "Crusader";
            ln2.DisplayName = "Crusader";
            r.Actor.State.Location.Hierarchy.Add(ln2);
            r.Actor.State.Location.Jurisdiction = new LocationName();
            r.Actor.State.Location.Jurisdiction.Id = "UnclaimedSpace";
            r.Actor.State.Location.Jurisdiction.DisplayName = "Unclaimed Space";
            r.Actor.State.Location.ArmisticeZone = false;
            r.Actor.State.TrackedContract = new ActorContract();
            r.Actor.State.TrackedContract.Revision = 4;
            r.Actor.State.TrackedContract.Details = new ContractDetails();
            r.Actor.State.TrackedContract.Details.ContractId = "c-101";
            r.Actor.State.TrackedContract.Details.Title = "Bounty Hunter";
            r.Actor.State.TrackedContract.Details.GiverName = "Crusader Security";
            r.Actor.State.TrackedContract.Details.CurrentObjective = new ContractObjective();
            r.Actor.State.TrackedContract.Details.CurrentObjective.Text = "Neutralize target";
            r.Actor.State.TrackedContract.Details.ObjectivesCompleted = 1;
            r.Actor.State.TrackedContract.Details.ObjectivesTotal = 3;
            r.Actor.State.TrackedContract.Details.HasEndsAtUnixMs = true;
            r.Actor.State.TrackedContract.Details.EndsAtUnixMs = 1797790000000L;
            r.Actor.State.CrimeStat = 3;
            r.Actor.State.PlayerName = "PilotAce";
            r.Actor.Environment = new ActorEnvironment();
            r.Actor.Environment.ExternalTemperature = 22.0f;
            r.Actor.Environment.BreathableAtmosphere = true;

            r.ForceFeedback = new ForceFeedbackFrame();
            r.ForceFeedback.Angular = new FeedbackAxes();
            r.ForceFeedback.Angular.X = new AxisFeedback();
            r.ForceFeedback.Angular.X.Resistance = 0.4f;
            r.ForceFeedback.Linear = new FeedbackAxes();
            r.ForceFeedback.Linear.Y = new AxisFeedback();
            r.ForceFeedback.Linear.Y.Damping = 0.2f;
            r.ForceFeedback.Gunfire = 0.1f;
            r.ForceFeedback.StickShaker = 0.25f;

            r.Turret = new TurretFrame();
            r.Turret.LightAmplification = true;

            r.Game = new GameFrame();
            r.Game.State = GameState.InGame;
            r.Game.MenuOpen = false;
            r.Game.GameMode = "SC_Default";
            r.Game.Debug = new GameDebugInfo();
            r.Game.Debug.Fps = 60.5f;
            r.Game.Debug.FrameTimeMs = 16.5f;
            r.Game.Debug.MainThreadMs = 10.0f;
            r.Game.Debug.RenderThreadMs = 8.0f;
            r.Game.Debug.HasGpuMs = true;
            r.Game.Debug.GpuMs = 12.0f;
            r.Game.Debug.Vram = new VideoMemory();
            r.Game.Debug.Vram.UsedMb = 8192;
            r.Game.Debug.Vram.BudgetMb = 16384;
            r.Game.Debug.Network = new NetworkStats();
            r.Game.Debug.Network.PingMs = 22.5f;
            r.Game.Debug.Network.PacketLossPercent = 0.0f;
            r.Game.Debug.Network.BitsPerSecondIn = 128000;
            r.Game.Debug.Network.BitsPerSecondOut = 64000;
            r.Game.Debug.Server = new ServerPerformance();
            r.Game.Debug.Server.Fps = 30.0f;
            r.Game.Debug.Server.MinFrameTimeMs = 20.0f;
            r.Game.Debug.Server.MaxFrameTimeMs = 50.0f;
            r.Game.Debug.Server.HitchCount = 2;
            r.Game.Debug.UniverseTimeUnixMs = 1797782900000L;
            r.Game.Debug.HasShardId = true;
            r.Game.Debug.ShardId = "pub_us_1";
            r.Game.Debug.HasShardName = true;
            r.Game.Debug.ShardName = "US-East-001";

            return r;
        }

        private static void WriteTag(Stream s, int fieldNumber, int wireType)
        {
            WriteVarint(s, (ulong)((uint)(fieldNumber << 3) | (uint)wireType));
        }

        private static void WriteVarint(Stream s, ulong v)
        {
            while (v >= 0x80)
            {
                s.WriteByte((byte)((v & 0x7F) | 0x80));
                v >>= 7;
            }
            s.WriteByte((byte)v);
        }

        private static void WriteVarintField(Stream s, int fieldNumber, ulong v)
        {
            WriteTag(s, fieldNumber, 0);
            WriteVarint(s, v);
        }

        private static void WriteStringField(Stream s, int fieldNumber, string v)
        {
            WriteBytesField(s, fieldNumber, Encoding.UTF8.GetBytes(v));
        }

        private static void WriteBytesField(Stream s, int fieldNumber, byte[] bytes)
        {
            WriteTag(s, fieldNumber, 2);
            WriteVarint(s, (ulong)bytes.Length);
            s.Write(bytes, 0, bytes.Length);
        }

        private static void WriteFloatLE(Stream s, float v)
        {
            byte[] b = BitConverter.GetBytes(v);
            if (!BitConverter.IsLittleEndian) Array.Reverse(b);
            s.Write(b, 0, 4);
        }

        private static void WriteFloatField(Stream s, int fieldNumber, float v)
        {
            WriteTag(s, fieldNumber, 5);
            WriteFloatLE(s, v);
        }

        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("Assertion failed: " + msg);
        }

        private static void AssertEqual<T>(T expected, T actual, string msg)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException(msg + ": expected=" + expected + " actual=" + actual);
            }
        }

        private static void AssertFloatClose(float expected, float actual, float tol, string msg)
        {
            if (Math.Abs(expected - actual) > tol)
            {
                throw new InvalidOperationException(msg + ": expected=" + expected + " actual=" + actual);
            }
        }
    }
}

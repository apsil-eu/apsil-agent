using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Apsil.Agent.Common
{
    public sealed class UnknownFieldObservation
    {
        public string MessageName { get; set; }
        public int FieldNumber { get; set; }
        public int WireType { get; set; }

        public Dictionary<string, object> ToJsonObject()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(3, StringComparer.Ordinal);
            d["message"] = MessageName ?? string.Empty;
            d["field"] = FieldNumber;
            d["wire_type"] = WireType;
            return d;
        }
    }

    public static class ProtoWireDecoder
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static TelemetryStreamResponse DecodeTelemetryStreamResponse(byte[] data, List<UnknownFieldObservation> unknownFields)
        {
            if (data == null) throw new ArgumentNullException("data");
            TelemetryStreamResponse msg = new TelemetryStreamResponse();
            WireReader r = new WireReader(data, 0, data.Length);
            DecodeTelemetryStreamResponseInto(ref r, msg, unknownFields);
            return msg;
        }

        public static ListTriggerableActionsResponse DecodeListTriggerableActionsResponse(byte[] data, List<UnknownFieldObservation> unknownFields)
        {
            if (data == null) throw new ArgumentNullException("data");
            ListTriggerableActionsResponse msg = new ListTriggerableActionsResponse();
            WireReader r = new WireReader(data, 0, data.Length);
            while (!r.End)
            {
                int fieldNumber;
                int wireType;
                r.ReadTag(out fieldNumber, out wireType);
                if (fieldNumber == 1 && wireType == 2)
                {
                    WireReader sub = r.ReadSubReader();
                    TriggerableAction action = new TriggerableAction();
                    DecodeTriggerableActionInto(ref sub, action, unknownFields);
                    msg.Actions.Add(action);
                }
                else
                {
                    RecordAndSkip(ref r, "ListTriggerableActionsResponse", fieldNumber, wireType, unknownFields);
                }
            }
            return msg;
        }

        private static void DecodeTriggerableActionInto(ref WireReader r, TriggerableAction msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int fieldNumber;
                int wireType;
                r.ReadTag(out fieldNumber, out wireType);
                switch (fieldNumber)
                {
                    case 1:
                        if (wireType == 2) { msg.ActionName = r.ReadString(); break; }
                        goto default;
                    case 2:
                        if (wireType == 2) { msg.Category = r.ReadString(); break; }
                        goto default;
                    case 3:
                        if (wireType == 0) { msg.Holdable = r.ReadBool(); break; }
                        goto default;
                    default:
                        RecordAndSkip(ref r, "TriggerableAction", fieldNumber, wireType, unknownFields);
                        break;
                }
            }
        }

        private static void DecodeTelemetryStreamResponseInto(ref WireReader r, TelemetryStreamResponse msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int fieldNumber;
                int wireType;
                r.ReadTag(out fieldNumber, out wireType);
                switch (fieldNumber)
                {
                    case 1:
                        if (wireType == 2)
                        {
                            if (msg.Header == null) msg.Header = new FrameHeader();
                            WireReader sub = r.ReadSubReader();
                            DecodeFrameHeaderInto(ref sub, msg.Header, unknownFields);
                            break;
                        }
                        goto default;
                    case 3:
                        if (wireType == 2)
                        {
                            if (msg.Vehicle == null) msg.Vehicle = new VehicleFrame();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehicleFrameInto(ref sub, msg.Vehicle, unknownFields);
                            break;
                        }
                        goto default;
                    case 4:
                        if (wireType == 2)
                        {
                            if (msg.Weapons == null) msg.Weapons = new WeaponsFrame();
                            WireReader sub = r.ReadSubReader();
                            DecodeWeaponsFrameInto(ref sub, msg.Weapons, unknownFields);
                            break;
                        }
                        goto default;
                    case 5:
                        if (wireType == 2)
                        {
                            if (msg.Events == null) msg.Events = new EventsFrame();
                            WireReader sub = r.ReadSubReader();
                            DecodeEventsFrameInto(ref sub, msg.Events, unknownFields);
                            break;
                        }
                        goto default;
                    case 6:
                        if (wireType == 2)
                        {
                            if (msg.Actor == null) msg.Actor = new ActorFrame();
                            WireReader sub = r.ReadSubReader();
                            DecodeActorFrameInto(ref sub, msg.Actor, unknownFields);
                            break;
                        }
                        goto default;
                    case 7:
                        if (wireType == 2)
                        {
                            if (msg.ForceFeedback == null) msg.ForceFeedback = new ForceFeedbackFrame();
                            WireReader sub = r.ReadSubReader();
                            DecodeForceFeedbackFrameInto(ref sub, msg.ForceFeedback, unknownFields);
                            break;
                        }
                        goto default;
                    case 8:
                        if (wireType == 2)
                        {
                            if (msg.Turret == null) msg.Turret = new TurretFrame();
                            WireReader sub = r.ReadSubReader();
                            DecodeTurretFrameInto(ref sub, msg.Turret, unknownFields);
                            break;
                        }
                        goto default;
                    case 9:
                        if (wireType == 2)
                        {
                            if (msg.Game == null) msg.Game = new GameFrame();
                            WireReader sub = r.ReadSubReader();
                            DecodeGameFrameInto(ref sub, msg.Game, unknownFields);
                            break;
                        }
                        goto default;
                    default:
                        RecordAndSkip(ref r, "TelemetryStreamResponse", fieldNumber, wireType, unknownFields);
                        break;
                }
            }
        }

        private static void DecodeFrameHeaderInto(ref WireReader r, FrameHeader msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1:
                        if (w == 0) { msg.Sequence = r.ReadVarint(); break; }
                        goto default;
                    case 2:
                        if (w == 0) { msg.GameTimeUnixMs = unchecked((long)r.ReadVarint()); break; }
                        goto default;
                    default:
                        RecordAndSkip(ref r, "FrameHeader", f, w, unknownFields);
                        break;
                }
            }
        }

        private static void DecodeVehicleFrameInto(ref WireReader r, VehicleFrame msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                if (f == 2 && w == 2)
                {
                    if (msg.State == null) msg.State = new VehicleState();
                    WireReader sub = r.ReadSubReader();
                    DecodeVehicleStateInto(ref sub, msg.State, unknownFields);
                }
                else
                {
                    RecordAndSkip(ref r, "VehicleFrame", f, w, unknownFields);
                }
            }
        }

        private static void DecodeVehicleStateInto(ref WireReader r, VehicleState msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 2) { msg.Name = r.ReadString(); break; } goto default;
                    case 2: if (w == 2) { msg.ClassName = r.ReadString(); break; } goto default;
                    case 3: if (w == 2) { msg.Manufacturer = r.ReadString(); break; } goto default;
                    case 4: if (w == 0) { msg.Type = (VehicleType)r.ReadInt32(); break; } goto default;
                    case 5: if (w == 0) { msg.LightsEnabled = r.ReadBool(); break; } goto default;
                    case 6:
                        if (w == 2)
                        {
                            if (msg.Doors == null) msg.Doors = new VehicleDoorState();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehicleDoorStateInto(ref sub, msg.Doors, unknownFields);
                            break;
                        }
                        goto default;
                    case 7:
                        if (w == 2)
                        {
                            if (msg.Annunciators == null) msg.Annunciators = new VehicleAnnunciator();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehicleAnnunciatorInto(ref sub, msg.Annunciators, unknownFields);
                            break;
                        }
                        goto default;
                    case 8:
                        if (w == 2)
                        {
                            if (msg.Flight == null) msg.Flight = new VehicleFlight();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehicleFlightInto(ref sub, msg.Flight, unknownFields);
                            break;
                        }
                        goto default;
                    case 9:
                        if (w == 2)
                        {
                            if (msg.Power == null) msg.Power = new VehiclePowerState();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehiclePowerStateInto(ref sub, msg.Power, unknownFields);
                            break;
                        }
                        goto default;
                    case 10:
                        if (w == 2)
                        {
                            if (msg.Shields == null) msg.Shields = new VehicleShields();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehicleShieldsInto(ref sub, msg.Shields, unknownFields);
                            break;
                        }
                        goto default;
                    case 11:
                        if (w == 5) { msg.HasHealth = true; msg.Health = r.ReadFloat(); break; }
                        goto default;
                    case 12:
                        if (w == 2)
                        {
                            if (msg.MasterMode == null) msg.MasterMode = new VehicleMasterModeState();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehicleMasterModeStateInto(ref sub, msg.MasterMode, unknownFields);
                            break;
                        }
                        goto default;
                    case 13:
                        if (w == 2)
                        {
                            if (msg.QuantumTravel == null) msg.QuantumTravel = new VehicleQuantumTravel();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehicleQuantumTravelInto(ref sub, msg.QuantumTravel, unknownFields);
                            break;
                        }
                        goto default;
                    default:
                        RecordAndSkip(ref r, "VehicleState", f, w, unknownFields);
                        break;
                }
            }
        }

        private static void DecodeVehicleDoorStateInto(ref WireReader r, VehicleDoorState msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 0) { msg.OpenState = (DoorOpenState)r.ReadInt32(); break; } goto default;
                    case 2: if (w == 0) { msg.LockState = (DoorLockState)r.ReadInt32(); break; } goto default;
                    default: RecordAndSkip(ref r, "VehicleDoorState", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeVehicleAnnunciatorInto(ref WireReader r, VehicleAnnunciator msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                if (w == 0)
                {
                    switch (f)
                    {
                        case 1: msg.Pwr = (AnnunciatorState)r.ReadInt32(); continue;
                        case 2: msg.Wpn = (AnnunciatorState)r.ReadInt32(); continue;
                        case 3: msg.Thr = (AnnunciatorState)r.ReadInt32(); continue;
                        case 4: msg.Shld = (AnnunciatorState)r.ReadInt32(); continue;
                        case 5: msg.Cool = (AnnunciatorState)r.ReadInt32(); continue;
                        case 6: msg.Qdrv = (AnnunciatorState)r.ReadInt32(); continue;
                        case 7: msg.Radr = (AnnunciatorState)r.ReadInt32(); continue;
                        case 8: msg.Prox = (AnnunciatorState)r.ReadInt32(); continue;
                        case 9: msg.Hit = (AnnunciatorState)r.ReadInt32(); continue;
                        case 10: msg.Misl = (AnnunciatorState)r.ReadInt32(); continue;
                    }
                }
                RecordAndSkip(ref r, "VehicleAnnunciator", f, w, unknownFields);
            }
        }

        private static void DecodeVehicleFlightInto(ref WireReader r, VehicleFlight msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1:
                        if (w == 2)
                        {
                            if (msg.State == null) msg.State = new VehicleFlightState();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehicleFlightStateInto(ref sub, msg.State, unknownFields);
                            break;
                        }
                        goto default;
                    case 2:
                        if (w == 2)
                        {
                            if (msg.Settings == null) msg.Settings = new VehicleFlightSettings();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehicleFlightSettingsInto(ref sub, msg.Settings, unknownFields);
                            break;
                        }
                        goto default;
                    case 3:
                        if (w == 2)
                        {
                            if (msg.Instruments == null) msg.Instruments = new VehicleFlightInstruments();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehicleFlightInstrumentsInto(ref sub, msg.Instruments, unknownFields);
                            break;
                        }
                        goto default;
                    default:
                        RecordAndSkip(ref r, "VehicleFlight", f, w, unknownFields);
                        break;
                }
            }
        }

        private static void DecodeVehicleFlightStateInto(ref WireReader r, VehicleFlightState msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 0) { msg.IsLanded = r.ReadBool(); break; } goto default;
                    case 2: if (w == 0) { msg.HasGear = true; msg.Gear = (VehicleComponentDeploymentState)r.ReadInt32(); break; } goto default;
                    case 3: if (w == 0) { msg.HasVtol = true; msg.Vtol = (VehicleComponentDeploymentState)r.ReadInt32(); break; } goto default;
                    case 4: if (w == 0) { msg.HasTransformation = true; msg.Transformation = (VehicleComponentDeploymentState)r.ReadInt32(); break; } goto default;
                    default: RecordAndSkip(ref r, "VehicleFlightState", f, w, unknownFields); break;
                }
            }
        }

        private static Availability DecodeAvailabilitySub(ref WireReader r, Availability existing, List<UnknownFieldObservation> unknownFields)
        {
            Availability msg = existing ?? new Availability();
            WireReader sub = r.ReadSubReader();
            while (!sub.End)
            {
                int f, w;
                sub.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 0) { msg.Enabled = sub.ReadBool(); break; } goto default;
                    case 2: if (w == 0) { msg.Active = sub.ReadBool(); break; } goto default;
                    default: RecordAndSkip(ref sub, "Availability", f, w, unknownFields); break;
                }
            }
            return msg;
        }

        private static Gauge DecodeGaugeSub(ref WireReader r, Gauge existing, List<UnknownFieldObservation> unknownFields)
        {
            Gauge msg = existing ?? new Gauge();
            WireReader sub = r.ReadSubReader();
            while (!sub.End)
            {
                int f, w;
                sub.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 5) { msg.Current = sub.ReadFloat(); break; } goto default;
                    case 2: if (w == 5) { msg.Max = sub.ReadFloat(); break; } goto default;
                    default: RecordAndSkip(ref sub, "Gauge", f, w, unknownFields); break;
                }
            }
            return msg;
        }

        private static void DecodeVehicleFlightSettingsInto(ref WireReader r, VehicleFlightSettings msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 2) { msg.IfcsCoupled = DecodeAvailabilitySub(ref r, msg.IfcsCoupled, unknownFields); break; } goto default;
                    case 2: if (w == 2) { msg.IfcsEsp = DecodeAvailabilitySub(ref r, msg.IfcsEsp, unknownFields); break; } goto default;
                    case 3: if (w == 2) { msg.IfcsGravityCompensation = DecodeAvailabilitySub(ref r, msg.IfcsGravityCompensation, unknownFields); break; } goto default;
                    case 4: if (w == 2) { msg.IfcsGSafe = DecodeAvailabilitySub(ref r, msg.IfcsGSafe, unknownFields); break; } goto default;
                    case 5: if (w == 2) { msg.IfcsCruiseMode = DecodeAvailabilitySub(ref r, msg.IfcsCruiseMode, unknownFields); break; } goto default;
                    case 6: if (w == 0) { msg.IfcsSpacebreakEnablesBoost = r.ReadBool(); break; } goto default;
                    case 7: if (w == 2) { msg.IfcsSpeedLimiter = DecodeAvailabilitySub(ref r, msg.IfcsSpeedLimiter, unknownFields); break; } goto default;
                    case 8: if (w == 2) { msg.IfcsProximityAssist = DecodeAvailabilitySub(ref r, msg.IfcsProximityAssist, unknownFields); break; } goto default;
                    case 9: if (w == 2) { msg.IfcsProximityAssistLanding = DecodeAvailabilitySub(ref r, msg.IfcsProximityAssistLanding, unknownFields); break; } goto default;
                    case 10: if (w == 2) { msg.IfcsStability = DecodeAvailabilitySub(ref r, msg.IfcsStability, unknownFields); break; } goto default;
                    case 11: if (w == 2) { msg.IfcsCore = DecodeAvailabilitySub(ref r, msg.IfcsCore, unknownFields); break; } goto default;
                    case 12: if (w == 0) { msg.AdvancedHudEnabledScm = r.ReadBool(); break; } goto default;
                    case 13: if (w == 0) { msg.AdvancedHudEnabledNav = r.ReadBool(); break; } goto default;
                    case 14: if (w == 0) { msg.AdvancedHudLabels = r.ReadBool(); break; } goto default;
                    case 15: if (w == 0) { msg.CoursePrediction = r.ReadBool(); break; } goto default;
                    case 16: if (w == 2) { msg.IfcsWindCompensation = DecodeAvailabilitySub(ref r, msg.IfcsWindCompensation, unknownFields); break; } goto default;
                    case 17: if (w == 0) { msg.IfcsGSafeDisabledByBoost = r.ReadBool(); break; } goto default;
                    case 18: if (w == 2) { msg.IfcsCommandBehaviour = DecodeAvailabilitySub(ref r, msg.IfcsCommandBehaviour, unknownFields); break; } goto default;
                    case 19: if (w == 0) { msg.FlightLightAmplification = r.ReadBool(); break; } goto default;
                    default: RecordAndSkip(ref r, "VehicleFlightSettings", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeVehicleFlightInstrumentsInto(ref WireReader r, VehicleFlightInstruments msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 5) { msg.Speed = r.ReadFloat(); break; } goto default;
                    case 2: if (w == 5) { msg.HydrogenFuel = r.ReadFloat(); break; } goto default;
                    case 3: if (w == 5) { msg.HasQuantumFuel = true; msg.QuantumFuel = r.ReadFloat(); break; } goto default;
                    case 4: if (w == 2) { msg.GMeter = DecodeGaugeSub(ref r, msg.GMeter, unknownFields); break; } goto default;
                    case 5:
                        if (w == 2)
                        {
                            if (msg.Boost == null) msg.Boost = new VehicleThrusterBoost();
                            WireReader sub = r.ReadSubReader();
                            DecodeVehicleThrusterBoostInto(ref sub, msg.Boost, unknownFields);
                            break;
                        }
                        goto default;
                    case 6: if (w == 5) { msg.HasAltitude = true; msg.Altitude = r.ReadFloat(); break; } goto default;
                    case 7: if (w == 5) { msg.RadarAltitude = r.ReadFloat(); break; } goto default;
                    case 8: if (w == 5) { msg.VerticalSpeedIndicator = r.ReadFloat(); break; } goto default;
                    case 9: if (w == 5) { msg.AtmosphericDensity = r.ReadFloat(); break; } goto default;
                    case 10: if (w == 5) { msg.Heading = r.ReadFloat(); break; } goto default;
                    default: RecordAndSkip(ref r, "VehicleFlightInstruments", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeVehicleThrusterBoostInto(ref WireReader r, VehicleThrusterBoost msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 0) { msg.Engaged = r.ReadBool(); break; } goto default;
                    case 2: if (w == 5) { msg.Output = r.ReadFloat(); break; } goto default;
                    case 3: if (w == 5) { msg.Reserves = r.ReadFloat(); break; } goto default;
                    case 4: if (w == 0) { msg.Critical = r.ReadBool(); break; } goto default;
                    default: RecordAndSkip(ref r, "VehicleThrusterBoost", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeVehiclePowerStateInto(ref WireReader r, VehiclePowerState msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                if (w == 0)
                {
                    switch (f)
                    {
                        case 1: msg.Powerplants = r.ReadBool(); continue;
                        case 2: msg.Engines = r.ReadBool(); continue;
                        case 3: msg.Weapons = r.ReadBool(); continue;
                        case 4: msg.Coolers = r.ReadBool(); continue;
                        case 5: msg.LifeSupport = r.ReadBool(); continue;
                        case 6: msg.GravityGenerators = r.ReadBool(); continue;
                        case 7: msg.Sensors = r.ReadBool(); continue;
                        case 8: msg.ShieldGenerators = r.ReadBool(); continue;
                        case 9: msg.ShieldEmitters = r.ReadBool(); continue;
                    }
                }
                RecordAndSkip(ref r, "VehiclePowerState", f, w, unknownFields);
            }
        }

        private static void DecodeVehicleShieldsInto(ref WireReader r, VehicleShields msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                if (f == 1 && w == 5)
                {
                    msg.Level = r.ReadFloat();
                }
                else if (f == 2 && w == 2)
                {
                    WireReader packed = r.ReadSubReader();
                    while (!packed.End)
                    {
                        msg.Faces.Add(packed.ReadFloat());
                    }
                }
                else if (f == 2 && w == 5)
                {
                    msg.Faces.Add(r.ReadFloat());
                }
                else
                {
                    RecordAndSkip(ref r, "VehicleShields", f, w, unknownFields);
                }
            }
        }

        private static void DecodeVehicleMasterModeStateInto(ref WireReader r, VehicleMasterModeState msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 0) { msg.Mode = (VehicleMasterMode)r.ReadInt32(); break; } goto default;
                    case 2: if (w == 0) { msg.Spooled = r.ReadBool(); break; } goto default;
                    default: RecordAndSkip(ref r, "VehicleMasterModeState", f, w, unknownFields); break;
                }
            }
        }

        private static LocationName DecodeLocationNameSub(ref WireReader r, LocationName existing, List<UnknownFieldObservation> unknownFields)
        {
            LocationName msg = existing ?? new LocationName();
            WireReader sub = r.ReadSubReader();
            while (!sub.End)
            {
                int f, w;
                sub.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 2) { msg.Id = sub.ReadString(); break; } goto default;
                    case 2: if (w == 2) { msg.DisplayName = sub.ReadString(); break; } goto default;
                    default: RecordAndSkip(ref sub, "LocationName", f, w, unknownFields); break;
                }
            }
            return msg;
        }

        private static void DecodeVehicleQuantumTravelInto(ref WireReader r, VehicleQuantumTravel msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 0) { msg.State = (QuantumTravelState)r.ReadInt32(); break; } goto default;
                    case 2: if (w == 5) { msg.SpoolRatio = r.ReadFloat(); break; } goto default;
                    case 3: if (w == 5) { msg.CalibrationRatio = r.ReadFloat(); break; } goto default;
                    case 4: if (w == 2) { msg.Destination = DecodeLocationNameSub(ref r, msg.Destination, unknownFields); break; } goto default;
                    case 5: if (w == 5) { msg.HasEtaSeconds = true; msg.EtaSeconds = r.ReadFloat(); break; } goto default;
                    case 6: if (w == 1) { msg.HasRemainingDistanceM = true; msg.RemainingDistanceM = r.ReadDouble(); break; } goto default;
                    default: RecordAndSkip(ref r, "VehicleQuantumTravel", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeWeaponsFrameInto(ref WireReader r, WeaponsFrame msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1:
                        if (w == 2)
                        {
                            if (msg.Settings == null) msg.Settings = new WeaponsSettings();
                            WireReader sub = r.ReadSubReader();
                            DecodeWeaponsSettingsInto(ref sub, msg.Settings, unknownFields);
                            break;
                        }
                        goto default;
                    case 2: if (w == 0) { msg.PresetIndex = r.ReadUInt32(); break; } goto default;
                    case 3: if (w == 2) { msg.PresetName = r.ReadString(); break; } goto default;
                    case 4:
                        if (w == 2)
                        {
                            WeaponState ws = new WeaponState();
                            WireReader sub = r.ReadSubReader();
                            DecodeWeaponStateInto(ref sub, ws, unknownFields);
                            msg.Weapons.Add(ws);
                            break;
                        }
                        goto default;
                    case 5:
                        if (w == 2)
                        {
                            Countermeasures cm = new Countermeasures();
                            WireReader sub = r.ReadSubReader();
                            DecodeCountermeasuresInto(ref sub, cm, unknownFields);
                            msg.Countermeasures.Add(cm);
                            break;
                        }
                        goto default;
                    default: RecordAndSkip(ref r, "WeaponsFrame", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeWeaponsSettingsInto(ref WireReader r, WeaponsSettings msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                if (w == 0)
                {
                    switch (f)
                    {
                        case 1: msg.FallbackConvergenceDistance = r.ReadBool(); continue;
                        case 2: msg.MagnifiedUi = r.ReadBool(); continue;
                        case 3: msg.PrecisionLines = r.ReadBool(); continue;
                        case 4: msg.StaggeredFire = r.ReadBool(); continue;
                        case 5: msg.UseLagPips = r.ReadBool(); continue;
                        case 6: msg.UseSinglePips = r.ReadBool(); continue;
                        case 7: msg.UseFadingPips = r.ReadBool(); continue;
                        case 8: msg.GimbalsLocked = r.ReadBool(); continue;
                    }
                }
                RecordAndSkip(ref r, "WeaponsSettings", f, w, unknownFields);
            }
        }

        private static void DecodeWeaponStateInto(ref WireReader r, WeaponState msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 2) { msg.Name = r.ReadString(); break; } goto default;
                    case 2: if (w == 0) { msg.IsPowered = r.ReadBool(); break; } goto default;
                    case 3: if (w == 0) { msg.ReadyToFire = r.ReadBool(); break; } goto default;
                    case 4: if (w == 0) { msg.ContainedInPreset = r.ReadBool(); break; } goto default;
                    default: RecordAndSkip(ref r, "WeaponState", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeCountermeasuresInto(ref WireReader r, Countermeasures msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 0) { msg.Type = (CountermeasureType)r.ReadInt32(); break; } goto default;
                    case 2: if (w == 0) { msg.Amount = r.ReadUInt32(); break; } goto default;
                    default: RecordAndSkip(ref r, "Countermeasures", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeEventsFrameInto(ref WireReader r, EventsFrame msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                if (f == 1 && w == 2)
                {
                    GameEvent ev = new GameEvent();
                    WireReader sub = r.ReadSubReader();
                    while (!sub.End)
                    {
                        int ef, ew;
                        sub.ReadTag(out ef, out ew);
                        if (ef == 1 && ew == 0)
                        {
                            ev.Type = (GameEventType)sub.ReadInt32();
                        }
                        else
                        {
                            RecordAndSkip(ref sub, "GameEvent", ef, ew, unknownFields);
                        }
                    }
                    msg.Events.Add(ev);
                }
                else
                {
                    RecordAndSkip(ref r, "EventsFrame", f, w, unknownFields);
                }
            }
        }

        private static void DecodeForceFeedbackFrameInto(ref WireReader r, ForceFeedbackFrame msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 2:
                        if (w == 2)
                        {
                            if (msg.Angular == null) msg.Angular = new FeedbackAxes();
                            WireReader sub = r.ReadSubReader();
                            DecodeFeedbackAxesInto(ref sub, msg.Angular, unknownFields);
                            break;
                        }
                        goto default;
                    case 3:
                        if (w == 2)
                        {
                            if (msg.Linear == null) msg.Linear = new FeedbackAxes();
                            WireReader sub = r.ReadSubReader();
                            DecodeFeedbackAxesInto(ref sub, msg.Linear, unknownFields);
                            break;
                        }
                        goto default;
                    case 4: if (w == 5) { msg.Gunfire = r.ReadFloat(); break; } goto default;
                    case 5: if (w == 5) { msg.StickShaker = r.ReadFloat(); break; } goto default;
                    default: RecordAndSkip(ref r, "ForceFeedbackFrame", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeFeedbackAxesInto(ref WireReader r, FeedbackAxes msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1:
                        if (w == 2)
                        {
                            if (msg.X == null) msg.X = new AxisFeedback();
                            WireReader sub = r.ReadSubReader();
                            DecodeAxisFeedbackInto(ref sub, msg.X, unknownFields);
                            break;
                        }
                        goto default;
                    case 2:
                        if (w == 2)
                        {
                            if (msg.Y == null) msg.Y = new AxisFeedback();
                            WireReader sub = r.ReadSubReader();
                            DecodeAxisFeedbackInto(ref sub, msg.Y, unknownFields);
                            break;
                        }
                        goto default;
                    case 3:
                        if (w == 2)
                        {
                            if (msg.Z == null) msg.Z = new AxisFeedback();
                            WireReader sub = r.ReadSubReader();
                            DecodeAxisFeedbackInto(ref sub, msg.Z, unknownFields);
                            break;
                        }
                        goto default;
                    default: RecordAndSkip(ref r, "FeedbackAxes", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeAxisFeedbackInto(ref WireReader r, AxisFeedback msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 5) { msg.Resistance = r.ReadFloat(); break; } goto default;
                    case 2: if (w == 5) { msg.Damping = r.ReadFloat(); break; } goto default;
                    default: RecordAndSkip(ref r, "AxisFeedback", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeActorFrameInto(ref WireReader r, ActorFrame msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1:
                        if (w == 2)
                        {
                            if (msg.Vitals == null) msg.Vitals = new ActorVitals();
                            WireReader sub = r.ReadSubReader();
                            DecodeActorVitalsInto(ref sub, msg.Vitals, unknownFields);
                            break;
                        }
                        goto default;
                    case 2:
                        if (w == 2)
                        {
                            if (msg.State == null) msg.State = new ActorState();
                            WireReader sub = r.ReadSubReader();
                            DecodeActorStateInto(ref sub, msg.State, unknownFields);
                            break;
                        }
                        goto default;
                    case 3:
                        if (w == 2)
                        {
                            if (msg.Environment == null) msg.Environment = new ActorEnvironment();
                            WireReader sub = r.ReadSubReader();
                            DecodeActorEnvironmentInto(ref sub, msg.Environment, unknownFields);
                            break;
                        }
                        goto default;
                    default: RecordAndSkip(ref r, "ActorFrame", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeActorVitalsInto(ref WireReader r, ActorVitals msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 2) { msg.Health = DecodeGaugeSub(ref r, msg.Health, unknownFields); break; } goto default;
                    case 2: if (w == 2) { msg.Oxygen = DecodeGaugeSub(ref r, msg.Oxygen, unknownFields); break; } goto default;
                    case 3: if (w == 2) { msg.Hunger = DecodeGaugeSub(ref r, msg.Hunger, unknownFields); break; } goto default;
                    case 4: if (w == 2) { msg.Thirst = DecodeGaugeSub(ref r, msg.Thirst, unknownFields); break; } goto default;
                    case 5: if (w == 2) { msg.BodyTemperature = DecodeGaugeSub(ref r, msg.BodyTemperature, unknownFields); break; } goto default;
                    case 7: if (w == 5) { msg.HeartRate = r.ReadFloat(); break; } goto default;
                    case 8: if (w == 5) { msg.Gravity = r.ReadFloat(); break; } goto default;
                    case 9: if (w == 5) { msg.Pressure = r.ReadFloat(); break; } goto default;
                    case 10: if (w == 0) { msg.IntoxicationLevel = r.ReadInt32(); break; } goto default;
                    default: RecordAndSkip(ref r, "ActorVitals", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeActorEnvironmentInto(ref WireReader r, ActorEnvironment msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 5) { msg.ExternalTemperature = r.ReadFloat(); break; } goto default;
                    case 2: if (w == 5) { msg.AmbientRadiationRate = r.ReadFloat(); break; } goto default;
                    case 3: if (w == 0) { msg.BreathableAtmosphere = r.ReadBool(); break; } goto default;
                    default: RecordAndSkip(ref r, "ActorEnvironment", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeActorStateInto(ref WireReader r, ActorState msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 0) { msg.Locomotion = (ActorLocomotionState)r.ReadInt32(); break; } goto default;
                    case 2: if (w == 0) { msg.CrewRole = (ActorCrewRole)r.ReadInt32(); break; } goto default;
                    case 3: if (w == 2) { msg.SeatName = r.ReadString(); break; } goto default;
                    case 4: if (w == 0) { msg.UecBalance = unchecked((long)r.ReadVarint()); break; } goto default;
                    case 5: if (w == 0) { msg.HasOperatorMode = true; msg.OperatorMode = (ActorOperatorMode)r.ReadInt32(); break; } goto default;
                    case 6:
                        if (w == 2)
                        {
                            if (msg.Location == null) msg.Location = new ActorLocation();
                            WireReader sub = r.ReadSubReader();
                            DecodeActorLocationInto(ref sub, msg.Location, unknownFields);
                            break;
                        }
                        goto default;
                    case 7:
                        if (w == 2)
                        {
                            if (msg.TrackedContract == null) msg.TrackedContract = new ActorContract();
                            WireReader sub = r.ReadSubReader();
                            DecodeActorContractInto(ref sub, msg.TrackedContract, unknownFields);
                            break;
                        }
                        goto default;
                    case 8: if (w == 0) { msg.CrimeStat = r.ReadUInt32(); break; } goto default;
                    case 9: if (w == 2) { msg.PlayerName = r.ReadString(); break; } goto default;
                    default: RecordAndSkip(ref r, "ActorState", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeActorLocationInto(ref WireReader r, ActorLocation msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1:
                        if (w == 2)
                        {
                            msg.Hierarchy.Add(DecodeLocationNameSub(ref r, null, unknownFields));
                            break;
                        }
                        goto default;
                    case 2:
                        if (w == 2)
                        {
                            msg.Jurisdiction = DecodeLocationNameSub(ref r, msg.Jurisdiction, unknownFields);
                            break;
                        }
                        goto default;
                    case 3: if (w == 0) { msg.ArmisticeZone = r.ReadBool(); break; } goto default;
                    default: RecordAndSkip(ref r, "ActorLocation", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeActorContractInto(ref WireReader r, ActorContract msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 0) { msg.Revision = r.ReadUInt32(); break; } goto default;
                    case 2:
                        if (w == 2)
                        {
                            if (msg.Details == null) msg.Details = new ContractDetails();
                            WireReader sub = r.ReadSubReader();
                            DecodeContractDetailsInto(ref sub, msg.Details, unknownFields);
                            break;
                        }
                        goto default;
                    default: RecordAndSkip(ref r, "ActorContract", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeContractDetailsInto(ref WireReader r, ContractDetails msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 2) { msg.ContractId = r.ReadString(); break; } goto default;
                    case 2: if (w == 2) { msg.Title = r.ReadString(); break; } goto default;
                    case 3: if (w == 2) { msg.GiverName = r.ReadString(); break; } goto default;
                    case 4:
                        if (w == 2)
                        {
                            if (msg.CurrentObjective == null) msg.CurrentObjective = new ContractObjective();
                            WireReader sub = r.ReadSubReader();
                            while (!sub.End)
                            {
                                int cf, cw;
                                sub.ReadTag(out cf, out cw);
                                if (cf == 1 && cw == 2) msg.CurrentObjective.Text = sub.ReadString();
                                else RecordAndSkip(ref sub, "ContractObjective", cf, cw, unknownFields);
                            }
                            break;
                        }
                        goto default;
                    case 5: if (w == 0) { msg.ObjectivesCompleted = r.ReadUInt32(); break; } goto default;
                    case 6: if (w == 0) { msg.ObjectivesTotal = r.ReadUInt32(); break; } goto default;
                    case 7: if (w == 0) { msg.HasEndsAtUnixMs = true; msg.EndsAtUnixMs = unchecked((long)r.ReadVarint()); break; } goto default;
                    default: RecordAndSkip(ref r, "ContractDetails", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeTurretFrameInto(ref WireReader r, TurretFrame msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                if (f == 1 && w == 0) msg.LightAmplification = r.ReadBool();
                else RecordAndSkip(ref r, "TurretFrame", f, w, unknownFields);
            }
        }

        private static void DecodeGameFrameInto(ref WireReader r, GameFrame msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 0) { msg.State = (GameState)r.ReadInt32(); break; } goto default;
                    case 2: if (w == 0) { msg.MenuOpen = r.ReadBool(); break; } goto default;
                    case 3: if (w == 2) { msg.GameMode = r.ReadString(); break; } goto default;
                    case 5:
                        if (w == 2)
                        {
                            if (msg.Debug == null) msg.Debug = new GameDebugInfo();
                            WireReader sub = r.ReadSubReader();
                            DecodeGameDebugInfoInto(ref sub, msg.Debug, unknownFields);
                            break;
                        }
                        goto default;
                    default: RecordAndSkip(ref r, "GameFrame", f, w, unknownFields); break;
                }
            }
        }

        private static void DecodeGameDebugInfoInto(ref WireReader r, GameDebugInfo msg, List<UnknownFieldObservation> unknownFields)
        {
            while (!r.End)
            {
                int f, w;
                r.ReadTag(out f, out w);
                switch (f)
                {
                    case 1: if (w == 5) { msg.Fps = r.ReadFloat(); break; } goto default;
                    case 2: if (w == 5) { msg.FrameTimeMs = r.ReadFloat(); break; } goto default;
                    case 3: if (w == 5) { msg.MainThreadMs = r.ReadFloat(); break; } goto default;
                    case 4: if (w == 5) { msg.RenderThreadMs = r.ReadFloat(); break; } goto default;
                    case 5: if (w == 5) { msg.HasGpuMs = true; msg.GpuMs = r.ReadFloat(); break; } goto default;
                    case 6:
                        if (w == 2)
                        {
                            if (msg.Vram == null) msg.Vram = new VideoMemory();
                            WireReader sub = r.ReadSubReader();
                            while (!sub.End)
                            {
                                int vf, vw;
                                sub.ReadTag(out vf, out vw);
                                if (vf == 1 && vw == 0) msg.Vram.UsedMb = sub.ReadUInt32();
                                else if (vf == 2 && vw == 0) msg.Vram.BudgetMb = sub.ReadUInt32();
                                else RecordAndSkip(ref sub, "VideoMemory", vf, vw, unknownFields);
                            }
                            break;
                        }
                        goto default;
                    case 7:
                        if (w == 2)
                        {
                            if (msg.Network == null) msg.Network = new NetworkStats();
                            WireReader sub = r.ReadSubReader();
                            while (!sub.End)
                            {
                                int nf, nw;
                                sub.ReadTag(out nf, out nw);
                                if (nf == 1 && nw == 5) msg.Network.PingMs = sub.ReadFloat();
                                else if (nf == 2 && nw == 5) msg.Network.PacketLossPercent = sub.ReadFloat();
                                else if (nf == 3 && nw == 0) msg.Network.BitsPerSecondIn = sub.ReadUInt32();
                                else if (nf == 4 && nw == 0) msg.Network.BitsPerSecondOut = sub.ReadUInt32();
                                else RecordAndSkip(ref sub, "NetworkStats", nf, nw, unknownFields);
                            }
                            break;
                        }
                        goto default;
                    case 8:
                        if (w == 2)
                        {
                            if (msg.Server == null) msg.Server = new ServerPerformance();
                            WireReader sub = r.ReadSubReader();
                            while (!sub.End)
                            {
                                int sf, sw;
                                sub.ReadTag(out sf, out sw);
                                if (sf == 1 && sw == 5) msg.Server.Fps = sub.ReadFloat();
                                else if (sf == 2 && sw == 5) msg.Server.MinFrameTimeMs = sub.ReadFloat();
                                else if (sf == 3 && sw == 5) msg.Server.MaxFrameTimeMs = sub.ReadFloat();
                                else if (sf == 4 && sw == 0) msg.Server.HitchCount = sub.ReadUInt32();
                                else RecordAndSkip(ref sub, "ServerPerformance", sf, sw, unknownFields);
                            }
                            break;
                        }
                        goto default;
                    case 9: if (w == 0) { msg.UniverseTimeUnixMs = unchecked((long)r.ReadVarint()); break; } goto default;
                    case 10: if (w == 2) { msg.HasShardId = true; msg.ShardId = r.ReadString(); break; } goto default;
                    case 11: if (w == 2) { msg.HasShardName = true; msg.ShardName = r.ReadString(); break; } goto default;
                    default: RecordAndSkip(ref r, "GameDebugInfo", f, w, unknownFields); break;
                }
            }
        }

        private static void RecordAndSkip(ref WireReader r, string messageName, int fieldNumber, int wireType, List<UnknownFieldObservation> unknownFields)
        {
            if (unknownFields != null)
            {
                UnknownFieldObservation obs = new UnknownFieldObservation();
                obs.MessageName = messageName;
                obs.FieldNumber = fieldNumber;
                obs.WireType = wireType;
                unknownFields.Add(obs);
            }
            r.SkipField(wireType);
        }

        // --- Wire Encoding (for requests and unit tests; strictly read-only) ---

        public static byte[] EncodeTelemetryStreamRequest(TelemetryStreamRequest req)
        {
            return new byte[0];
        }

        public static byte[] EncodeListTriggerableActionsRequest(ListTriggerableActionsRequest req)
        {
            return new byte[0];
        }

        public static byte[] EncodeListTriggerableActionsResponse(ListTriggerableActionsResponse msg)
        {
            MemoryStream ms = new MemoryStream();
            if (msg != null)
            {
                for (int i = 0; i < msg.Actions.Count; i++)
                {
                    TriggerableAction a = msg.Actions[i];
                    MemoryStream sub = new MemoryStream();
                    if (!string.IsNullOrEmpty(a.ActionName)) WriteStringField(sub, 1, a.ActionName);
                    if (!string.IsNullOrEmpty(a.Category)) WriteStringField(sub, 2, a.Category);
                    if (a.Holdable) WriteBoolField(sub, 3, true);
                    WriteBytesField(ms, 1, sub.ToArray());
                }
            }
            return ms.ToArray();
        }

        public static byte[] EncodeTelemetryStreamResponse(TelemetryStreamResponse msg)
        {
            MemoryStream ms = new MemoryStream();
            if (msg == null) return ms.ToArray();

            if (msg.Header != null)
            {
                MemoryStream sub = new MemoryStream();
                if (msg.Header.Sequence != 0) WriteVarintField(sub, 1, msg.Header.Sequence);
                if (msg.Header.GameTimeUnixMs != 0) WriteVarintField(sub, 2, unchecked((ulong)msg.Header.GameTimeUnixMs));
                WriteBytesField(ms, 1, sub.ToArray());
            }

            if (msg.Vehicle != null)
            {
                MemoryStream vFrame = new MemoryStream();
                if (msg.Vehicle.State != null)
                {
                    WriteBytesField(vFrame, 2, EncodeVehicleState(msg.Vehicle.State));
                }
                WriteBytesField(ms, 3, vFrame.ToArray());
            }

            if (msg.Weapons != null)
            {
                WriteBytesField(ms, 4, EncodeWeaponsFrame(msg.Weapons));
            }

            if (msg.Events != null)
            {
                MemoryStream evFrame = new MemoryStream();
                for (int i = 0; i < msg.Events.Events.Count; i++)
                {
                    MemoryStream ev = new MemoryStream();
                    if (msg.Events.Events[i].Type != GameEventType.Unspecified)
                    {
                        WriteInt32Field(ev, 1, (int)msg.Events.Events[i].Type);
                    }
                    WriteBytesField(evFrame, 1, ev.ToArray());
                }
                WriteBytesField(ms, 5, evFrame.ToArray());
            }

            if (msg.Actor != null)
            {
                WriteBytesField(ms, 6, EncodeActorFrame(msg.Actor));
            }

            if (msg.ForceFeedback != null)
            {
                MemoryStream ff = new MemoryStream();
                if (msg.ForceFeedback.Angular != null) WriteBytesField(ff, 2, EncodeFeedbackAxes(msg.ForceFeedback.Angular));
                if (msg.ForceFeedback.Linear != null) WriteBytesField(ff, 3, EncodeFeedbackAxes(msg.ForceFeedback.Linear));
                if (msg.ForceFeedback.Gunfire != 0f) WriteFloatField(ff, 4, msg.ForceFeedback.Gunfire);
                if (msg.ForceFeedback.StickShaker != 0f) WriteFloatField(ff, 5, msg.ForceFeedback.StickShaker);
                WriteBytesField(ms, 7, ff.ToArray());
            }

            if (msg.Turret != null)
            {
                MemoryStream tf = new MemoryStream();
                if (msg.Turret.LightAmplification) WriteBoolField(tf, 1, true);
                WriteBytesField(ms, 8, tf.ToArray());
            }

            if (msg.Game != null)
            {
                WriteBytesField(ms, 9, EncodeGameFrame(msg.Game));
            }

            return ms.ToArray();
        }

        private static byte[] EncodeVehicleState(VehicleState vs)
        {
            MemoryStream ms = new MemoryStream();
            if (!string.IsNullOrEmpty(vs.Name)) WriteStringField(ms, 1, vs.Name);
            if (!string.IsNullOrEmpty(vs.ClassName)) WriteStringField(ms, 2, vs.ClassName);
            if (!string.IsNullOrEmpty(vs.Manufacturer)) WriteStringField(ms, 3, vs.Manufacturer);
            if (vs.Type != VehicleType.Unspecified) WriteInt32Field(ms, 4, (int)vs.Type);
            if (vs.LightsEnabled) WriteBoolField(ms, 5, true);
            if (vs.Doors != null)
            {
                MemoryStream d = new MemoryStream();
                if (vs.Doors.OpenState != DoorOpenState.Unspecified) WriteInt32Field(d, 1, (int)vs.Doors.OpenState);
                if (vs.Doors.LockState != DoorLockState.Unspecified) WriteInt32Field(d, 2, (int)vs.Doors.LockState);
                WriteBytesField(ms, 6, d.ToArray());
            }
            if (vs.Annunciators != null)
            {
                MemoryStream a = new MemoryStream();
                if (vs.Annunciators.Pwr != AnnunciatorState.Unspecified) WriteInt32Field(a, 1, (int)vs.Annunciators.Pwr);
                if (vs.Annunciators.Wpn != AnnunciatorState.Unspecified) WriteInt32Field(a, 2, (int)vs.Annunciators.Wpn);
                if (vs.Annunciators.Thr != AnnunciatorState.Unspecified) WriteInt32Field(a, 3, (int)vs.Annunciators.Thr);
                if (vs.Annunciators.Shld != AnnunciatorState.Unspecified) WriteInt32Field(a, 4, (int)vs.Annunciators.Shld);
                if (vs.Annunciators.Cool != AnnunciatorState.Unspecified) WriteInt32Field(a, 5, (int)vs.Annunciators.Cool);
                if (vs.Annunciators.Qdrv != AnnunciatorState.Unspecified) WriteInt32Field(a, 6, (int)vs.Annunciators.Qdrv);
                if (vs.Annunciators.Radr != AnnunciatorState.Unspecified) WriteInt32Field(a, 7, (int)vs.Annunciators.Radr);
                if (vs.Annunciators.Prox != AnnunciatorState.Unspecified) WriteInt32Field(a, 8, (int)vs.Annunciators.Prox);
                if (vs.Annunciators.Hit != AnnunciatorState.Unspecified) WriteInt32Field(a, 9, (int)vs.Annunciators.Hit);
                if (vs.Annunciators.Misl != AnnunciatorState.Unspecified) WriteInt32Field(a, 10, (int)vs.Annunciators.Misl);
                WriteBytesField(ms, 7, a.ToArray());
            }
            if (vs.Flight != null)
            {
                WriteBytesField(ms, 8, EncodeVehicleFlight(vs.Flight));
            }
            if (vs.Power != null)
            {
                MemoryStream p = new MemoryStream();
                if (vs.Power.Powerplants) WriteBoolField(p, 1, true);
                if (vs.Power.Engines) WriteBoolField(p, 2, true);
                if (vs.Power.Weapons) WriteBoolField(p, 3, true);
                if (vs.Power.Coolers) WriteBoolField(p, 4, true);
                if (vs.Power.LifeSupport) WriteBoolField(p, 5, true);
                if (vs.Power.GravityGenerators) WriteBoolField(p, 6, true);
                if (vs.Power.Sensors) WriteBoolField(p, 7, true);
                if (vs.Power.ShieldGenerators) WriteBoolField(p, 8, true);
                if (vs.Power.ShieldEmitters) WriteBoolField(p, 9, true);
                WriteBytesField(ms, 9, p.ToArray());
            }
            if (vs.Shields != null)
            {
                MemoryStream s = new MemoryStream();
                if (vs.Shields.Level != 0f) WriteFloatField(s, 1, vs.Shields.Level);
                if (vs.Shields.Faces.Count > 0)
                {
                    MemoryStream packed = new MemoryStream();
                    for (int i = 0; i < vs.Shields.Faces.Count; i++) WriteFloatRaw(packed, vs.Shields.Faces[i]);
                    WriteBytesField(s, 2, packed.ToArray());
                }
                WriteBytesField(ms, 10, s.ToArray());
            }
            if (vs.HasHealth) WriteFloatField(ms, 11, vs.Health);
            if (vs.MasterMode != null)
            {
                MemoryStream m = new MemoryStream();
                if (vs.MasterMode.Mode != VehicleMasterMode.Unspecified) WriteInt32Field(m, 1, (int)vs.MasterMode.Mode);
                if (vs.MasterMode.Spooled) WriteBoolField(m, 2, true);
                WriteBytesField(ms, 12, m.ToArray());
            }
            if (vs.QuantumTravel != null)
            {
                MemoryStream q = new MemoryStream();
                if (vs.QuantumTravel.State != QuantumTravelState.Unspecified) WriteInt32Field(q, 1, (int)vs.QuantumTravel.State);
                if (vs.QuantumTravel.SpoolRatio != 0f) WriteFloatField(q, 2, vs.QuantumTravel.SpoolRatio);
                if (vs.QuantumTravel.CalibrationRatio != 0f) WriteFloatField(q, 3, vs.QuantumTravel.CalibrationRatio);
                if (vs.QuantumTravel.Destination != null) WriteBytesField(q, 4, EncodeLocationName(vs.QuantumTravel.Destination));
                if (vs.QuantumTravel.HasEtaSeconds) WriteFloatField(q, 5, vs.QuantumTravel.EtaSeconds);
                if (vs.QuantumTravel.HasRemainingDistanceM) WriteDoubleField(q, 6, vs.QuantumTravel.RemainingDistanceM);
                WriteBytesField(ms, 13, q.ToArray());
            }
            return ms.ToArray();
        }

        private static byte[] EncodeVehicleFlight(VehicleFlight vf)
        {
            MemoryStream ms = new MemoryStream();
            if (vf.State != null)
            {
                MemoryStream s = new MemoryStream();
                if (vf.State.IsLanded) WriteBoolField(s, 1, true);
                if (vf.State.HasGear) WriteInt32Field(s, 2, (int)vf.State.Gear);
                if (vf.State.HasVtol) WriteInt32Field(s, 3, (int)vf.State.Vtol);
                if (vf.State.HasTransformation) WriteInt32Field(s, 4, (int)vf.State.Transformation);
                WriteBytesField(ms, 1, s.ToArray());
            }
            if (vf.Settings != null)
            {
                MemoryStream st = new MemoryStream();
                if (vf.Settings.IfcsCoupled != null) WriteBytesField(st, 1, EncodeAvailability(vf.Settings.IfcsCoupled));
                if (vf.Settings.IfcsEsp != null) WriteBytesField(st, 2, EncodeAvailability(vf.Settings.IfcsEsp));
                if (vf.Settings.IfcsGravityCompensation != null) WriteBytesField(st, 3, EncodeAvailability(vf.Settings.IfcsGravityCompensation));
                if (vf.Settings.IfcsGSafe != null) WriteBytesField(st, 4, EncodeAvailability(vf.Settings.IfcsGSafe));
                if (vf.Settings.IfcsCruiseMode != null) WriteBytesField(st, 5, EncodeAvailability(vf.Settings.IfcsCruiseMode));
                if (vf.Settings.IfcsSpacebreakEnablesBoost) WriteBoolField(st, 6, true);
                if (vf.Settings.IfcsSpeedLimiter != null) WriteBytesField(st, 7, EncodeAvailability(vf.Settings.IfcsSpeedLimiter));
                if (vf.Settings.IfcsProximityAssist != null) WriteBytesField(st, 8, EncodeAvailability(vf.Settings.IfcsProximityAssist));
                if (vf.Settings.IfcsProximityAssistLanding != null) WriteBytesField(st, 9, EncodeAvailability(vf.Settings.IfcsProximityAssistLanding));
                if (vf.Settings.IfcsStability != null) WriteBytesField(st, 10, EncodeAvailability(vf.Settings.IfcsStability));
                if (vf.Settings.IfcsCore != null) WriteBytesField(st, 11, EncodeAvailability(vf.Settings.IfcsCore));
                if (vf.Settings.AdvancedHudEnabledScm) WriteBoolField(st, 12, true);
                if (vf.Settings.AdvancedHudEnabledNav) WriteBoolField(st, 13, true);
                if (vf.Settings.AdvancedHudLabels) WriteBoolField(st, 14, true);
                if (vf.Settings.CoursePrediction) WriteBoolField(st, 15, true);
                if (vf.Settings.IfcsWindCompensation != null) WriteBytesField(st, 16, EncodeAvailability(vf.Settings.IfcsWindCompensation));
                if (vf.Settings.IfcsGSafeDisabledByBoost) WriteBoolField(st, 17, true);
                if (vf.Settings.IfcsCommandBehaviour != null) WriteBytesField(st, 18, EncodeAvailability(vf.Settings.IfcsCommandBehaviour));
                if (vf.Settings.FlightLightAmplification) WriteBoolField(st, 19, true);
                WriteBytesField(ms, 2, st.ToArray());
            }
            if (vf.Instruments != null)
            {
                MemoryStream ins = new MemoryStream();
                if (vf.Instruments.Speed != 0f) WriteFloatField(ins, 1, vf.Instruments.Speed);
                if (vf.Instruments.HydrogenFuel != 0f) WriteFloatField(ins, 2, vf.Instruments.HydrogenFuel);
                if (vf.Instruments.HasQuantumFuel) WriteFloatField(ins, 3, vf.Instruments.QuantumFuel);
                if (vf.Instruments.GMeter != null) WriteBytesField(ins, 4, EncodeGauge(vf.Instruments.GMeter));
                if (vf.Instruments.Boost != null)
                {
                    MemoryStream b = new MemoryStream();
                    if (vf.Instruments.Boost.Engaged) WriteBoolField(b, 1, true);
                    if (vf.Instruments.Boost.Output != 0f) WriteFloatField(b, 2, vf.Instruments.Boost.Output);
                    if (vf.Instruments.Boost.Reserves != 0f) WriteFloatField(b, 3, vf.Instruments.Boost.Reserves);
                    if (vf.Instruments.Boost.Critical) WriteBoolField(b, 4, true);
                    WriteBytesField(ins, 5, b.ToArray());
                }
                if (vf.Instruments.HasAltitude) WriteFloatField(ins, 6, vf.Instruments.Altitude);
                if (vf.Instruments.RadarAltitude != 0f) WriteFloatField(ins, 7, vf.Instruments.RadarAltitude);
                if (vf.Instruments.VerticalSpeedIndicator != 0f) WriteFloatField(ins, 8, vf.Instruments.VerticalSpeedIndicator);
                if (vf.Instruments.AtmosphericDensity != 0f) WriteFloatField(ins, 9, vf.Instruments.AtmosphericDensity);
                if (vf.Instruments.Heading != 0f) WriteFloatField(ins, 10, vf.Instruments.Heading);
                WriteBytesField(ms, 3, ins.ToArray());
            }
            return ms.ToArray();
        }

        private static byte[] EncodeAvailability(Availability a)
        {
            MemoryStream ms = new MemoryStream();
            if (a.Enabled) WriteBoolField(ms, 1, true);
            if (a.Active) WriteBoolField(ms, 2, true);
            return ms.ToArray();
        }

        private static byte[] EncodeGauge(Gauge g)
        {
            MemoryStream ms = new MemoryStream();
            if (g.Current != 0f) WriteFloatField(ms, 1, g.Current);
            if (g.Max != 0f) WriteFloatField(ms, 2, g.Max);
            return ms.ToArray();
        }

        private static byte[] EncodeLocationName(LocationName l)
        {
            MemoryStream ms = new MemoryStream();
            if (!string.IsNullOrEmpty(l.Id)) WriteStringField(ms, 1, l.Id);
            if (!string.IsNullOrEmpty(l.DisplayName)) WriteStringField(ms, 2, l.DisplayName);
            return ms.ToArray();
        }

        private static byte[] EncodeWeaponsFrame(WeaponsFrame wf)
        {
            MemoryStream ms = new MemoryStream();
            if (wf.Settings != null)
            {
                MemoryStream s = new MemoryStream();
                if (wf.Settings.FallbackConvergenceDistance) WriteBoolField(s, 1, true);
                if (wf.Settings.MagnifiedUi) WriteBoolField(s, 2, true);
                if (wf.Settings.PrecisionLines) WriteBoolField(s, 3, true);
                if (wf.Settings.StaggeredFire) WriteBoolField(s, 4, true);
                if (wf.Settings.UseLagPips) WriteBoolField(s, 5, true);
                if (wf.Settings.UseSinglePips) WriteBoolField(s, 6, true);
                if (wf.Settings.UseFadingPips) WriteBoolField(s, 7, true);
                if (wf.Settings.GimbalsLocked) WriteBoolField(s, 8, true);
                WriteBytesField(ms, 1, s.ToArray());
            }
            if (wf.PresetIndex != 0) WriteVarintField(ms, 2, wf.PresetIndex);
            if (!string.IsNullOrEmpty(wf.PresetName)) WriteStringField(ms, 3, wf.PresetName);
            for (int i = 0; i < wf.Weapons.Count; i++)
            {
                WeaponState w = wf.Weapons[i];
                MemoryStream wm = new MemoryStream();
                if (!string.IsNullOrEmpty(w.Name)) WriteStringField(wm, 1, w.Name);
                if (w.IsPowered) WriteBoolField(wm, 2, true);
                if (w.ReadyToFire) WriteBoolField(wm, 3, true);
                if (w.ContainedInPreset) WriteBoolField(wm, 4, true);
                WriteBytesField(ms, 4, wm.ToArray());
            }
            for (int i = 0; i < wf.Countermeasures.Count; i++)
            {
                Countermeasures cm = wf.Countermeasures[i];
                MemoryStream c = new MemoryStream();
                if (cm.Type != CountermeasureType.Unspecified) WriteInt32Field(c, 1, (int)cm.Type);
                if (cm.Amount != 0) WriteVarintField(c, 2, cm.Amount);
                WriteBytesField(ms, 5, c.ToArray());
            }
            return ms.ToArray();
        }

        private static byte[] EncodeFeedbackAxes(FeedbackAxes fa)
        {
            MemoryStream ms = new MemoryStream();
            if (fa.X != null) WriteBytesField(ms, 1, EncodeAxisFeedback(fa.X));
            if (fa.Y != null) WriteBytesField(ms, 2, EncodeAxisFeedback(fa.Y));
            if (fa.Z != null) WriteBytesField(ms, 3, EncodeAxisFeedback(fa.Z));
            return ms.ToArray();
        }

        private static byte[] EncodeAxisFeedback(AxisFeedback af)
        {
            MemoryStream ms = new MemoryStream();
            if (af.Resistance != 0f) WriteFloatField(ms, 1, af.Resistance);
            if (af.Damping != 0f) WriteFloatField(ms, 2, af.Damping);
            return ms.ToArray();
        }

        private static byte[] EncodeActorFrame(ActorFrame af)
        {
            MemoryStream ms = new MemoryStream();
            if (af.Vitals != null)
            {
                MemoryStream v = new MemoryStream();
                if (af.Vitals.Health != null) WriteBytesField(v, 1, EncodeGauge(af.Vitals.Health));
                if (af.Vitals.Oxygen != null) WriteBytesField(v, 2, EncodeGauge(af.Vitals.Oxygen));
                if (af.Vitals.Hunger != null) WriteBytesField(v, 3, EncodeGauge(af.Vitals.Hunger));
                if (af.Vitals.Thirst != null) WriteBytesField(v, 4, EncodeGauge(af.Vitals.Thirst));
                if (af.Vitals.BodyTemperature != null) WriteBytesField(v, 5, EncodeGauge(af.Vitals.BodyTemperature));
                if (af.Vitals.HeartRate != 0f) WriteFloatField(v, 7, af.Vitals.HeartRate);
                if (af.Vitals.Gravity != 0f) WriteFloatField(v, 8, af.Vitals.Gravity);
                if (af.Vitals.Pressure != 0f) WriteFloatField(v, 9, af.Vitals.Pressure);
                if (af.Vitals.IntoxicationLevel != 0) WriteInt32Field(v, 10, af.Vitals.IntoxicationLevel);
                WriteBytesField(ms, 1, v.ToArray());
            }
            if (af.State != null)
            {
                MemoryStream s = new MemoryStream();
                if (af.State.Locomotion != ActorLocomotionState.Unspecified) WriteInt32Field(s, 1, (int)af.State.Locomotion);
                if (af.State.CrewRole != ActorCrewRole.Unspecified) WriteInt32Field(s, 2, (int)af.State.CrewRole);
                if (!string.IsNullOrEmpty(af.State.SeatName)) WriteStringField(s, 3, af.State.SeatName);
                if (af.State.UecBalance != 0) WriteVarintField(s, 4, unchecked((ulong)af.State.UecBalance));
                if (af.State.HasOperatorMode) WriteInt32Field(s, 5, (int)af.State.OperatorMode);
                if (af.State.Location != null)
                {
                    MemoryStream loc = new MemoryStream();
                    for (int i = 0; i < af.State.Location.Hierarchy.Count; i++)
                    {
                        WriteBytesField(loc, 1, EncodeLocationName(af.State.Location.Hierarchy[i]));
                    }
                    if (af.State.Location.Jurisdiction != null) WriteBytesField(loc, 2, EncodeLocationName(af.State.Location.Jurisdiction));
                    if (af.State.Location.ArmisticeZone) WriteBoolField(loc, 3, true);
                    WriteBytesField(s, 6, loc.ToArray());
                }
                if (af.State.TrackedContract != null)
                {
                    MemoryStream c = new MemoryStream();
                    if (af.State.TrackedContract.Revision != 0) WriteVarintField(c, 1, af.State.TrackedContract.Revision);
                    if (af.State.TrackedContract.Details != null)
                    {
                        ContractDetails cd = af.State.TrackedContract.Details;
                        MemoryStream dm = new MemoryStream();
                        if (!string.IsNullOrEmpty(cd.ContractId)) WriteStringField(dm, 1, cd.ContractId);
                        if (!string.IsNullOrEmpty(cd.Title)) WriteStringField(dm, 2, cd.Title);
                        if (!string.IsNullOrEmpty(cd.GiverName)) WriteStringField(dm, 3, cd.GiverName);
                        if (cd.CurrentObjective != null)
                        {
                            MemoryStream om = new MemoryStream();
                            if (!string.IsNullOrEmpty(cd.CurrentObjective.Text)) WriteStringField(om, 1, cd.CurrentObjective.Text);
                            WriteBytesField(dm, 4, om.ToArray());
                        }
                        if (cd.ObjectivesCompleted != 0) WriteVarintField(dm, 5, cd.ObjectivesCompleted);
                        if (cd.ObjectivesTotal != 0) WriteVarintField(dm, 6, cd.ObjectivesTotal);
                        if (cd.HasEndsAtUnixMs) WriteVarintField(dm, 7, unchecked((ulong)cd.EndsAtUnixMs));
                        WriteBytesField(c, 2, dm.ToArray());
                    }
                    WriteBytesField(s, 7, c.ToArray());
                }
                if (af.State.CrimeStat != 0) WriteVarintField(s, 8, af.State.CrimeStat);
                if (!string.IsNullOrEmpty(af.State.PlayerName)) WriteStringField(s, 9, af.State.PlayerName);
                WriteBytesField(ms, 2, s.ToArray());
            }
            if (af.Environment != null)
            {
                MemoryStream e = new MemoryStream();
                if (af.Environment.ExternalTemperature != 0f) WriteFloatField(e, 1, af.Environment.ExternalTemperature);
                if (af.Environment.AmbientRadiationRate != 0f) WriteFloatField(e, 2, af.Environment.AmbientRadiationRate);
                if (af.Environment.BreathableAtmosphere) WriteBoolField(e, 3, true);
                WriteBytesField(ms, 3, e.ToArray());
            }
            return ms.ToArray();
        }

        private static byte[] EncodeGameFrame(GameFrame gf)
        {
            MemoryStream ms = new MemoryStream();
            if (gf.State != GameState.Unspecified) WriteInt32Field(ms, 1, (int)gf.State);
            if (gf.MenuOpen) WriteBoolField(ms, 2, true);
            if (!string.IsNullOrEmpty(gf.GameMode)) WriteStringField(ms, 3, gf.GameMode);
            if (gf.Debug != null)
            {
                GameDebugInfo d = gf.Debug;
                MemoryStream dm = new MemoryStream();
                if (d.Fps != 0f) WriteFloatField(dm, 1, d.Fps);
                if (d.FrameTimeMs != 0f) WriteFloatField(dm, 2, d.FrameTimeMs);
                if (d.MainThreadMs != 0f) WriteFloatField(dm, 3, d.MainThreadMs);
                if (d.RenderThreadMs != 0f) WriteFloatField(dm, 4, d.RenderThreadMs);
                if (d.HasGpuMs) WriteFloatField(dm, 5, d.GpuMs);
                if (d.Vram != null)
                {
                    MemoryStream vm = new MemoryStream();
                    if (d.Vram.UsedMb != 0) WriteVarintField(vm, 1, d.Vram.UsedMb);
                    if (d.Vram.BudgetMb != 0) WriteVarintField(vm, 2, d.Vram.BudgetMb);
                    WriteBytesField(dm, 6, vm.ToArray());
                }
                if (d.Network != null)
                {
                    MemoryStream nm = new MemoryStream();
                    if (d.Network.PingMs != 0f) WriteFloatField(nm, 1, d.Network.PingMs);
                    if (d.Network.PacketLossPercent != 0f) WriteFloatField(nm, 2, d.Network.PacketLossPercent);
                    if (d.Network.BitsPerSecondIn != 0) WriteVarintField(nm, 3, d.Network.BitsPerSecondIn);
                    if (d.Network.BitsPerSecondOut != 0) WriteVarintField(nm, 4, d.Network.BitsPerSecondOut);
                    WriteBytesField(dm, 7, nm.ToArray());
                }
                if (d.Server != null)
                {
                    MemoryStream sm = new MemoryStream();
                    if (d.Server.Fps != 0f) WriteFloatField(sm, 1, d.Server.Fps);
                    if (d.Server.MinFrameTimeMs != 0f) WriteFloatField(sm, 2, d.Server.MinFrameTimeMs);
                    if (d.Server.MaxFrameTimeMs != 0f) WriteFloatField(sm, 3, d.Server.MaxFrameTimeMs);
                    if (d.Server.HitchCount != 0) WriteVarintField(sm, 4, d.Server.HitchCount);
                    WriteBytesField(dm, 8, sm.ToArray());
                }
                if (d.UniverseTimeUnixMs != 0) WriteVarintField(dm, 9, unchecked((ulong)d.UniverseTimeUnixMs));
                if (d.HasShardId) WriteStringField(dm, 10, d.ShardId ?? string.Empty);
                if (d.HasShardName) WriteStringField(dm, 11, d.ShardName ?? string.Empty);
                WriteBytesField(ms, 5, dm.ToArray());
            }
            return ms.ToArray();
        }

        private static void WriteTag(Stream s, int fieldNumber, int wireType)
        {
            WriteVarint(s, (ulong)((uint)(fieldNumber << 3) | (uint)wireType));
        }

        private static void WriteVarint(Stream s, ulong value)
        {
            while (value >= 0x80)
            {
                s.WriteByte((byte)((value & 0x7F) | 0x80));
                value >>= 7;
            }
            s.WriteByte((byte)value);
        }

        private static void WriteVarintField(Stream s, int fieldNumber, ulong value)
        {
            WriteTag(s, fieldNumber, 0);
            WriteVarint(s, value);
        }

        private static void WriteInt32Field(Stream s, int fieldNumber, int value)
        {
            WriteTag(s, fieldNumber, 0);
            WriteVarint(s, unchecked((ulong)(long)value));
        }

        private static void WriteBoolField(Stream s, int fieldNumber, bool value)
        {
            WriteTag(s, fieldNumber, 0);
            s.WriteByte(value ? (byte)1 : (byte)0);
        }

        private static void WriteStringField(Stream s, int fieldNumber, string value)
        {
            byte[] bytes = Utf8.GetBytes(value ?? string.Empty);
            WriteBytesField(s, fieldNumber, bytes);
        }

        private static void WriteBytesField(Stream s, int fieldNumber, byte[] bytes)
        {
            WriteTag(s, fieldNumber, 2);
            WriteVarint(s, (ulong)bytes.Length);
            if (bytes.Length > 0) s.Write(bytes, 0, bytes.Length);
        }

        private static void WriteFloatRaw(Stream s, float value)
        {
            byte[] b = BitConverter.GetBytes(value);
            if (!BitConverter.IsLittleEndian) Array.Reverse(b);
            s.Write(b, 0, 4);
        }

        private static void WriteFloatField(Stream s, int fieldNumber, float value)
        {
            WriteTag(s, fieldNumber, 5);
            WriteFloatRaw(s, value);
        }

        private static void WriteDoubleField(Stream s, int fieldNumber, double value)
        {
            WriteTag(s, fieldNumber, 1);
            byte[] b = BitConverter.GetBytes(value);
            if (!BitConverter.IsLittleEndian) Array.Reverse(b);
            s.Write(b, 0, 8);
        }

        private struct WireReader
        {
            private readonly byte[] _buf;
            private int _pos;
            private readonly int _end;

            public WireReader(byte[] buf, int offset, int length)
            {
                _buf = buf;
                _pos = offset;
                _end = offset + length;
            }

            public bool End { get { return _pos >= _end; } }

            public void ReadTag(out int fieldNumber, out int wireType)
            {
                ulong tag = ReadVarint();
                if (tag == 0)
                {
                    throw new InvalidDataException("Encountered zero protobuf tag.");
                }
                fieldNumber = (int)(tag >> 3);
                wireType = (int)(tag & 0x07);
            }

            public ulong ReadVarint()
            {
                ulong result = 0;
                int shift = 0;
                while (true)
                {
                    if (_pos >= _end)
                    {
                        throw new InvalidDataException("Truncated protobuf varint.");
                    }
                    byte b = _buf[_pos++];
                    if (shift == 63 && b > 1)
                    {
                        throw new InvalidDataException("Malformed 64-bit protobuf varint.");
                    }
                    result |= (ulong)(b & 0x7F) << shift;
                    if ((b & 0x80) == 0)
                    {
                        return result;
                    }
                    shift += 7;
                    if (shift >= 70)
                    {
                        throw new InvalidDataException("Overlong protobuf varint.");
                    }
                }
            }

            public int ReadInt32()
            {
                return unchecked((int)(long)ReadVarint());
            }

            public uint ReadUInt32()
            {
                return unchecked((uint)ReadVarint());
            }

            public bool ReadBool()
            {
                return ReadVarint() != 0;
            }

            public float ReadFloat()
            {
                if (_pos + 4 > _end)
                {
                    throw new InvalidDataException("Truncated protobuf 32-bit float.");
                }
                float val;
                if (BitConverter.IsLittleEndian)
                {
                    val = BitConverter.ToSingle(_buf, _pos);
                }
                else
                {
                    byte[] tmp = new byte[4];
                    tmp[0] = _buf[_pos + 3];
                    tmp[1] = _buf[_pos + 2];
                    tmp[2] = _buf[_pos + 1];
                    tmp[3] = _buf[_pos];
                    val = BitConverter.ToSingle(tmp, 0);
                }
                _pos += 4;
                return val;
            }

            public double ReadDouble()
            {
                if (_pos + 8 > _end)
                {
                    throw new InvalidDataException("Truncated protobuf 64-bit double.");
                }
                double val;
                if (BitConverter.IsLittleEndian)
                {
                    val = BitConverter.ToDouble(_buf, _pos);
                }
                else
                {
                    byte[] tmp = new byte[8];
                    for (int i = 0; i < 8; i++) tmp[i] = _buf[_pos + 7 - i];
                    val = BitConverter.ToDouble(tmp, 0);
                }
                _pos += 8;
                return val;
            }

            public string ReadString()
            {
                ulong lenU = ReadVarint();
                if (lenU > (ulong)(_end - _pos))
                {
                    throw new InvalidDataException("Truncated protobuf length-delimited string.");
                }
                int len = (int)lenU;
                string s = Utf8.GetString(_buf, _pos, len);
                _pos += len;
                return s;
            }

            public WireReader ReadSubReader()
            {
                ulong lenU = ReadVarint();
                if (lenU > (ulong)(_end - _pos))
                {
                    throw new InvalidDataException("Truncated protobuf submessage.");
                }
                int len = (int)lenU;
                WireReader sub = new WireReader(_buf, _pos, len);
                _pos += len;
                return sub;
            }

            public void SkipField(int wireType)
            {
                switch (wireType)
                {
                    case 0:
                        ReadVarint();
                        break;
                    case 1:
                        if (_pos + 8 > _end) throw new InvalidDataException("Truncated 64-bit field.");
                        _pos += 8;
                        break;
                    case 2:
                        ulong lenU = ReadVarint();
                        if (lenU > (ulong)(_end - _pos)) throw new InvalidDataException("Truncated length-delimited field.");
                        _pos += (int)lenU;
                        break;
                    case 5:
                        if (_pos + 4 > _end) throw new InvalidDataException("Truncated 32-bit field.");
                        _pos += 4;
                        break;
                    default:
                        throw new InvalidDataException("Unsupported protobuf wire type: " + wireType);
                }
            }
        }
    }
}

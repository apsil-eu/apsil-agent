using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Apsil.Agent.Common;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public sealed class MockH2Frame
    {
        public byte Type;
        public byte Flags;
        public int StreamId;
        public byte[] Payload;
    }

    public sealed class MockH2Connection : IDisposable
    {
        private static readonly byte[] PrefaceBytes = Encoding.ASCII.GetBytes("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n");

        private readonly TcpClient _tcp;
        private readonly NetworkStream _stream;
        private readonly object _writeLock = new object();
        private readonly Queue<MockH2Frame> _buffered = new Queue<MockH2Frame>();

        public MockH2Connection(TcpClient tcp)
        {
            _tcp = tcp;
            _tcp.NoDelay = true;
            _stream = tcp.GetStream();
        }

        public void Handshake(bool sendSettings)
        {
            byte[] preface = new byte[PrefaceBytes.Length];
            if (!ReadExact(_stream, preface, 0, preface.Length) || !BytesEqual(preface, PrefaceBytes))
            {
                throw new IOException("Invalid HTTP/2 client preface.");
            }
            if (sendSettings)
            {
                // SETTINGS_HEADER_TABLE_SIZE (1) = 0 so RFC 7541 clients skip persistent dynamic table state
                SendFrame(0x04, 0x00, 0, new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x00 });
            }

            bool gotClientSettings = false;
            bool gotSettingsAck = !sendSettings;
            while (!gotClientSettings || !gotSettingsAck)
            {
                MockH2Frame f = ReadFrameFromWire();
                if (f.Type == 0x04 && (f.Flags & 0x01) == 0)
                {
                    gotClientSettings = true;
                    SendFrame(0x04, 0x01, 0, new byte[0]);
                }
                else if (f.Type == 0x04 && (f.Flags & 0x01) != 0)
                {
                    gotSettingsAck = true;
                }
                else
                {
                    _buffered.Enqueue(f);
                }
            }
        }

        public MockH2Frame TryReadFrame(int timeoutMs)
        {
            if (_buffered.Count > 0)
            {
                return _buffered.Dequeue();
            }
            if (!_tcp.Client.Poll(timeoutMs * 1000, SelectMode.SelectRead))
            {
                return null;
            }
            return ReadFrameFromWire();
        }

        public MockH2Frame ReadFrame()
        {
            while (true)
            {
                MockH2Frame f = _buffered.Count > 0 ? _buffered.Dequeue() : ReadFrameFromWire();
                if (f.Type == 0x06 && (f.Flags & 0x01) == 0 && f.Payload.Length == 8)
                {
                    SendFrame(0x06, 0x01, 0, f.Payload);
                    continue;
                }
                return f;
            }
        }

        public void ReadToStreamEnd(int streamId)
        {
            while (true)
            {
                MockH2Frame f = ReadFrame();
                if (f.StreamId == streamId && (f.Flags & 0x01) != 0)
                {
                    return;
                }
            }
        }

        private MockH2Frame ReadFrameFromWire()
        {
            byte[] hdr = new byte[9];
            if (!ReadExact(_stream, hdr, 0, 9))
            {
                throw new EndOfStreamException("Mock client closed.");
            }
            int len = (hdr[0] << 16) | (hdr[1] << 8) | hdr[2];
            MockH2Frame f = new MockH2Frame();
            f.Type = hdr[3];
            f.Flags = hdr[4];
            f.StreamId = ((hdr[5] & 0x7F) << 24) | (hdr[6] << 16) | (hdr[7] << 8) | hdr[8];
            f.Payload = len > 0 ? new byte[len] : new byte[0];
            if (len > 0 && !ReadExact(_stream, f.Payload, 0, len))
            {
                throw new EndOfStreamException("Truncated frame.");
            }
            if (f.Type == 0x01 && ((f.Flags & 0x08) != 0 || (f.Flags & 0x20) != 0))
            {
                int off = 0;
                int end = f.Payload.Length;
                if ((f.Flags & 0x08) != 0 && off < end)
                {
                    int padLen = f.Payload[off++];
                    if (off + padLen <= end) end -= padLen;
                }
                if ((f.Flags & 0x20) != 0 && off + 5 <= end)
                {
                    off += 5;
                }
                int fragLen = Math.Max(0, end - off);
                byte[] frag = new byte[fragLen];
                if (fragLen > 0) Buffer.BlockCopy(f.Payload, off, frag, 0, fragLen);
                f.Payload = frag;
                f.Flags = (byte)(f.Flags & ~0x28);
            }
            return f;
        }

        public void SendFrame(byte type, byte flags, int streamId, byte[] payload)
        {
            byte[] p = payload ?? new byte[0];
            byte[] frame = new byte[9 + p.Length];
            frame[0] = (byte)((p.Length >> 16) & 0xFF);
            frame[1] = (byte)((p.Length >> 8) & 0xFF);
            frame[2] = (byte)(p.Length & 0xFF);
            frame[3] = type;
            frame[4] = flags;
            frame[5] = (byte)((streamId >> 24) & 0x7F);
            frame[6] = (byte)((streamId >> 16) & 0xFF);
            frame[7] = (byte)((streamId >> 8) & 0xFF);
            frame[8] = (byte)(streamId & 0xFF);
            if (p.Length > 0) Buffer.BlockCopy(p, 0, frame, 9, p.Length);

            lock (_writeLock)
            {
                _stream.Write(frame, 0, frame.Length);
                _stream.Flush();
            }
        }

        private static bool ReadExact(Stream s, byte[] buf, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = s.Read(buf, offset + total, count - total);
                if (n <= 0) return false;
                total += n;
            }
            return true;
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        public void Dispose()
        {
            try { _stream.Close(); } catch { }
            try { _tcp.Close(); } catch { }
        }
    }

    public sealed class MockH2Server : IDisposable
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private readonly TcpListener _listener;
        private readonly Thread _acceptThread;
        private readonly object _lock = new object();
        private readonly List<string> _receivedRpcPaths = new List<string>();
        private readonly List<MockH2Connection> _activeConnections = new List<MockH2Connection>();

        private readonly string _expectedPassphrase;
        private readonly Func<int, TelemetryStreamResponse> _streamFrameFactory;
        private readonly List<TriggerableAction> _actions;
        private readonly int _streamIntervalMs;
        private readonly Action<MockH2Connection> _customHandler;

        private volatile bool _stopped;
        private int _authFailures;
        private int _streamFramesSent;
        private Exception _serverError;

        public int Port { get; private set; }

        public int AuthFailures
        {
            get { return Volatile.Read(ref _authFailures); }
        }

        public int StreamFramesSent
        {
            get { return Volatile.Read(ref _streamFramesSent); }
        }

        public MockH2Server(
            string expectedPassphrase,
            Func<int, TelemetryStreamResponse> streamFrameFactory,
            List<TriggerableAction> actions,
            int streamIntervalMs)
        {
            _expectedPassphrase = expectedPassphrase ?? string.Empty;
            _streamFrameFactory = streamFrameFactory ?? DefaultFrameFactory;
            _actions = actions ?? BuildDefaultActions();
            _streamIntervalMs = streamIntervalMs > 0 ? streamIntervalMs : 50;

            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

            _acceptThread = new Thread(AcceptLoop);
            _acceptThread.IsBackground = true;
            _acceptThread.Name = "MockH2ServerAccept";
            _acceptThread.Start();
        }

        public MockH2Server(Action<MockH2Connection> customHandler)
        {
            _customHandler = customHandler;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

            _acceptThread = new Thread(AcceptLoop);
            _acceptThread.IsBackground = true;
            _acceptThread.Name = "MockH2ServerAccept";
            _acceptThread.Start();
        }

        public List<string> GetReceivedRpcPaths()
        {
            lock (_lock)
            {
                return new List<string>(_receivedRpcPaths);
            }
        }

        private void RecordRpcPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (_lock)
            {
                _receivedRpcPaths.Add(path);
            }
        }

        private void AcceptLoop()
        {
            try
            {
                while (!_stopped)
                {
                    TcpClient tcp = _listener.AcceptTcpClient();
                    Thread connThread = new Thread(delegate()
                    {
                        MockH2Connection conn = new MockH2Connection(tcp);
                        lock (_lock)
                        {
                            _activeConnections.Add(conn);
                        }
                        try
                        {
                            if (_customHandler != null)
                            {
                                _customHandler(conn);
                            }
                            else
                            {
                                HandleStandardConnection(conn);
                            }
                        }
                        catch (Exception ex)
                        {
                            if (!_stopped && !(ex is EndOfStreamException) && !(ex is IOException) && !(ex is ObjectDisposedException))
                            {
                                _serverError = ex;
                            }
                        }
                        finally
                        {
                            lock (_lock)
                            {
                                _activeConnections.Remove(conn);
                            }
                            conn.Dispose();
                        }
                    });
                    connThread.IsBackground = true;
                    connThread.Start();
                }
            }
            catch
            {
            }
        }

        private void HandleStandardConnection(MockH2Connection conn)
        {
            conn.Handshake(true);

            int activeStreamId = 0;
            bool streamActive = false;
            int streamFrameIndex = 0;
            long nextSendTickMs = Environment.TickCount;

            while (!_stopped)
            {
                int pollMs = streamActive ? 5 : 50;
                MockH2Frame f = null;
                try
                {
                    f = conn.TryReadFrame(pollMs);
                }
                catch (EndOfStreamException)
                {
                    return;
                }
                catch (IOException)
                {
                    return;
                }

                if (f != null)
                {
                    if (f.Type == 0x06 && (f.Flags & 0x01) == 0)
                    {
                        conn.SendFrame(0x06, 0x01, 0, f.Payload);
                    }
                    else if (f.Type == 0x04 || f.Type == 0x08 || f.Type == 0x02)
                    {
                        if (f.Type == 0x04 && (f.Flags & 0x01) == 0)
                        {
                            conn.SendFrame(0x04, 0x01, 0, new byte[0]);
                        }
                    }
                    else if (f.Type == 0x03)
                    {
                        if (f.StreamId == activeStreamId)
                        {
                            streamActive = false;
                        }
                    }
                    else if (f.Type == 0x01)
                    {
                        List<KeyValuePair<string, string>> reqHeaders = DecodeClientHeaders(f.Payload);
                        string path = FindHeader(reqHeaders, ":path");
                        string auth = FindHeader(reqHeaders, "authorization");
                        RecordRpcPath(path);

                        if ((f.Flags & 0x01) == 0)
                        {
                            conn.ReadToStreamEnd(f.StreamId);
                        }

                        string expectedAuth = "Bearer " + _expectedPassphrase;
                        if (!string.Equals(auth, expectedAuth, StringComparison.Ordinal))
                        {
                            Interlocked.Increment(ref _authFailures);
                            byte[] trailersOnly = EncodePlainHeaders(new KeyValuePair<string, string>[]
                            {
                                new KeyValuePair<string, string>(":status", "200"),
                                new KeyValuePair<string, string>("content-type", "application/grpc"),
                                new KeyValuePair<string, string>("grpc-status", "16"),
                                new KeyValuePair<string, string>("grpc-message", "Missing%20or%20wrong%20telemetry%20passphrase.")
                            });
                            conn.SendFrame(0x01, 0x05, f.StreamId, trailersOnly);
                            continue;
                        }

                        if (string.Equals(path, H2GrpcClient.ListTriggerableActionsRpcPath, StringComparison.Ordinal))
                        {
                            ListTriggerableActionsResponse ar = new ListTriggerableActionsResponse();
                            for (int i = 0; i < _actions.Count; i++)
                            {
                                ar.Actions.Add(_actions[i]);
                            }
                            byte[] h = EncodePlainHeaders(new KeyValuePair<string, string>[]
                            {
                                new KeyValuePair<string, string>(":status", "200"),
                                new KeyValuePair<string, string>("content-type", "application/grpc")
                            });
                            conn.SendFrame(0x01, 0x04, f.StreamId, h);
                            byte[] body = FrameGrpc(ProtoWireDecoder.EncodeListTriggerableActionsResponse(ar));
                            conn.SendFrame(0x00, 0x00, f.StreamId, body);
                            byte[] tr = EncodePlainHeaders(new KeyValuePair<string, string>[]
                            {
                                new KeyValuePair<string, string>("grpc-status", "0")
                            });
                            conn.SendFrame(0x01, 0x05, f.StreamId, tr);
                        }
                        else if (string.Equals(path, H2GrpcClient.TelemetryStreamRpcPath, StringComparison.Ordinal))
                        {
                            byte[] h = EncodePlainHeaders(new KeyValuePair<string, string>[]
                            {
                                new KeyValuePair<string, string>(":status", "200"),
                                new KeyValuePair<string, string>("content-type", "application/grpc")
                            });
                            conn.SendFrame(0x01, 0x04, f.StreamId, h);
                            activeStreamId = f.StreamId;
                            streamActive = true;
                            nextSendTickMs = Environment.TickCount;
                        }
                        else
                        {
                            byte[] unimpl = EncodePlainHeaders(new KeyValuePair<string, string>[]
                            {
                                new KeyValuePair<string, string>(":status", "200"),
                                new KeyValuePair<string, string>("content-type", "application/grpc"),
                                new KeyValuePair<string, string>("grpc-status", "12"),
                                new KeyValuePair<string, string>("grpc-message", "Unimplemented")
                            });
                            conn.SendFrame(0x01, 0x05, f.StreamId, unimpl);
                        }
                    }
                }

                if (streamActive && !_stopped)
                {
                    int nowTick = Environment.TickCount;
                    if (unchecked(nowTick - (int)nextSendTickMs) >= 0)
                    {
                        nextSendTickMs = nowTick + _streamIntervalMs;
                        TelemetryStreamResponse msg = _streamFrameFactory(streamFrameIndex++);
                        if (msg != null)
                        {
                            byte[] grpc = FrameGrpc(ProtoWireDecoder.EncodeTelemetryStreamResponse(msg));
                            conn.SendFrame(0x00, 0x00, activeStreamId, grpc);
                            Interlocked.Increment(ref _streamFramesSent);
                        }
                    }
                }
            }
        }

        private static TelemetryStreamResponse DefaultFrameFactory(int index)
        {
            TelemetryStreamResponse r = new TelemetryStreamResponse();
            r.Header = new FrameHeader();
            r.Header.Sequence = (ulong)(index + 1);
            r.Header.GameTimeUnixMs = 1797783869000L + index * 50L;

            r.Game = new GameFrame();
            r.Game.State = GameState.InGame;
            r.Game.MenuOpen = false;
            r.Game.GameMode = "SC_Default";
            r.Game.Debug = new GameDebugInfo();
            r.Game.Debug.Fps = 60.0f;
            r.Game.Debug.UniverseTimeUnixMs = 32245525614829L + index * 50L;
            r.Game.Debug.HasShardId = true;
            r.Game.Debug.ShardId = "pub_test_1";

            r.Actor = new ActorFrame();
            r.Actor.State = new ActorState();
            r.Actor.State.PlayerName = "skollatine";
            r.Actor.State.Locomotion = ActorLocomotionState.Seated;
            r.Actor.State.CrewRole = ActorCrewRole.Pilot;
            r.Actor.State.SeatName = "PilotSeat";
            r.Actor.State.HasOperatorMode = true;
            r.Actor.State.OperatorMode = ActorOperatorMode.Flight;
            r.Actor.State.Location = new ActorLocation();
            LocationName ln = new LocationName();
            ln.Id = "Stanton4";
            ln.DisplayName = "Stanton 4";
            r.Actor.State.Location.Hierarchy.Add(ln);
            r.Actor.State.Location.ArmisticeZone = false;
            r.Actor.Vitals = new ActorVitals();
            r.Actor.Vitals.Health = new Gauge();
            r.Actor.Vitals.Health.Current = 100.0f;
            r.Actor.Vitals.Health.Max = 100.0f;
            r.Actor.Vitals.HeartRate = 68.0f;
            r.Actor.Environment = new ActorEnvironment();
            r.Actor.Environment.ExternalTemperature = 21.5f;
            r.Actor.Environment.BreathableAtmosphere = true;

            r.Vehicle = new VehicleFrame();
            r.Vehicle.State = new VehicleState();
            r.Vehicle.State.Name = "F7A Hornet Mk II";
            r.Vehicle.State.ClassName = "ANVL_Hornet_F7A_Mk2";
            r.Vehicle.State.Type = VehicleType.Spaceship;
            r.Vehicle.State.HasHealth = true;
            r.Vehicle.State.Health = 1.0f;
            r.Vehicle.State.MasterMode = new VehicleMasterModeState();
            r.Vehicle.State.MasterMode.Mode = VehicleMasterMode.Scm;
            r.Vehicle.State.Shields = new VehicleShields();
            r.Vehicle.State.Shields.Level = 1.0f;
            r.Vehicle.State.Shields.Faces.Add(1.0f);
            r.Vehicle.State.Shields.Faces.Add(1.0f);
            r.Vehicle.State.QuantumTravel = new VehicleQuantumTravel();
            r.Vehicle.State.QuantumTravel.State = QuantumTravelState.Idle;
            r.Vehicle.State.Flight = new VehicleFlight();
            r.Vehicle.State.Flight.State = new VehicleFlightState();
            r.Vehicle.State.Flight.State.IsLanded = false;
            r.Vehicle.State.Flight.State.HasGear = true;
            r.Vehicle.State.Flight.State.Gear = VehicleComponentDeploymentState.Retracted;
            r.Vehicle.State.Flight.Settings = new VehicleFlightSettings();
            r.Vehicle.State.Flight.Settings.IfcsCoupled = new Availability();
            r.Vehicle.State.Flight.Settings.IfcsCoupled.Enabled = true;
            r.Vehicle.State.Flight.Settings.IfcsCoupled.Active = true;
            r.Vehicle.State.Flight.Instruments = new VehicleFlightInstruments();
            r.Vehicle.State.Flight.Instruments.Speed = 150.0f;
            r.Vehicle.State.Flight.Instruments.VerticalSpeedIndicator = 1.25f;
            r.Vehicle.State.Flight.Instruments.Heading = 90.0f;
            r.Vehicle.State.Flight.Instruments.GMeter = new Gauge();
            r.Vehicle.State.Flight.Instruments.GMeter.Current = 1.05f;
            r.Vehicle.State.Flight.Instruments.Boost = new VehicleThrusterBoost();
            r.Vehicle.State.Flight.Instruments.Boost.Engaged = false;
            r.Vehicle.State.Flight.Instruments.Boost.Reserves = 0.95f;

            return r;
        }

        private static List<TriggerableAction> BuildDefaultActions()
        {
            List<TriggerableAction> list = new List<TriggerableAction>();
            TriggerableAction a1 = new TriggerableAction();
            a1.ActionName = "v_lights";
            a1.Category = "lights_controller";
            a1.Holdable = false;
            list.Add(a1);

            TriggerableAction a2 = new TriggerableAction();
            a2.ActionName = "v_boost";
            a2.Category = "spaceship_movement";
            a2.Holdable = true;
            list.Add(a2);
            return list;
        }

        public static byte[] FrameGrpc(byte[] payload)
        {
            byte[] p = payload ?? new byte[0];
            byte[] res = new byte[5 + p.Length];
            res[0] = 0;
            res[1] = (byte)((p.Length >> 24) & 0xFF);
            res[2] = (byte)((p.Length >> 16) & 0xFF);
            res[3] = (byte)((p.Length >> 8) & 0xFF);
            res[4] = (byte)(p.Length & 0xFF);
            if (p.Length > 0) Buffer.BlockCopy(p, 0, res, 5, p.Length);
            return res;
        }

        private static readonly KeyValuePair<string, string>[] StaticTable = new KeyValuePair<string, string>[]
        {
            new KeyValuePair<string, string>("", ""), // 0 unused
            new KeyValuePair<string, string>(":authority", ""),
            new KeyValuePair<string, string>(":method", "GET"),
            new KeyValuePair<string, string>(":method", "POST"),
            new KeyValuePair<string, string>(":path", "/"),
            new KeyValuePair<string, string>(":path", "/index.html"),
            new KeyValuePair<string, string>(":scheme", "http"),
            new KeyValuePair<string, string>(":scheme", "https"),
            new KeyValuePair<string, string>(":status", "200"),
            new KeyValuePair<string, string>(":status", "204"),
            new KeyValuePair<string, string>(":status", "206"),
            new KeyValuePair<string, string>(":status", "304"),
            new KeyValuePair<string, string>(":status", "400"),
            new KeyValuePair<string, string>(":status", "404"),
            new KeyValuePair<string, string>(":status", "500"),
            new KeyValuePair<string, string>("accept-charset", ""),
            new KeyValuePair<string, string>("accept-encoding", "gzip, deflate"),
            new KeyValuePair<string, string>("accept-language", ""),
            new KeyValuePair<string, string>("accept-ranges", ""),
            new KeyValuePair<string, string>("accept", ""),
            new KeyValuePair<string, string>("access-control-allow-origin", ""),
            new KeyValuePair<string, string>("age", ""),
            new KeyValuePair<string, string>("allow", ""),
            new KeyValuePair<string, string>("authorization", ""),
            new KeyValuePair<string, string>("cache-control", ""),
            new KeyValuePair<string, string>("content-disposition", ""),
            new KeyValuePair<string, string>("content-encoding", ""),
            new KeyValuePair<string, string>("content-language", ""),
            new KeyValuePair<string, string>("content-length", ""),
            new KeyValuePair<string, string>("content-location", ""),
            new KeyValuePair<string, string>("content-range", ""),
            new KeyValuePair<string, string>("content-type", ""),
            new KeyValuePair<string, string>("cookie", ""),
            new KeyValuePair<string, string>("date", ""),
            new KeyValuePair<string, string>("etag", ""),
            new KeyValuePair<string, string>("expect", ""),
            new KeyValuePair<string, string>("expires", ""),
            new KeyValuePair<string, string>("from", ""),
            new KeyValuePair<string, string>("host", ""),
            new KeyValuePair<string, string>("if-match", ""),
            new KeyValuePair<string, string>("if-modified-since", ""),
            new KeyValuePair<string, string>("if-none-match", ""),
            new KeyValuePair<string, string>("if-range", ""),
            new KeyValuePair<string, string>("if-unmodified-since", ""),
            new KeyValuePair<string, string>("last-modified", ""),
            new KeyValuePair<string, string>("link", ""),
            new KeyValuePair<string, string>("location", ""),
            new KeyValuePair<string, string>("max-forwards", ""),
            new KeyValuePair<string, string>("proxy-authenticate", ""),
            new KeyValuePair<string, string>("proxy-authorization", ""),
            new KeyValuePair<string, string>("range", ""),
            new KeyValuePair<string, string>("referer", ""),
            new KeyValuePair<string, string>("refresh", ""),
            new KeyValuePair<string, string>("retry-after", ""),
            new KeyValuePair<string, string>("server", ""),
            new KeyValuePair<string, string>("set-cookie", ""),
            new KeyValuePair<string, string>("strict-transport-security", ""),
            new KeyValuePair<string, string>("transfer-encoding", ""),
            new KeyValuePair<string, string>("user-agent", ""),
            new KeyValuePair<string, string>("vary", ""),
            new KeyValuePair<string, string>("via", ""),
            new KeyValuePair<string, string>("www-authenticate", "")
        };

        public static byte[] EncodePlainHeaders(KeyValuePair<string, string>[] headers)
        {
            MemoryStream ms = new MemoryStream();
            for (int i = 0; i < headers.Length; i++)
            {
                ms.WriteByte(0x00);
                WritePlainString(ms, headers[i].Key);
                WritePlainString(ms, headers[i].Value);
            }
            return ms.ToArray();
        }

        private static void WritePlainString(Stream s, string v)
        {
            byte[] b = Utf8.GetBytes(v ?? string.Empty);
            WriteHpackInt(s, 0x00, 7, b.Length);
            if (b.Length > 0) s.Write(b, 0, b.Length);
        }

        private static void WriteHpackInt(Stream s, byte prefixMask, int prefixBits, int value)
        {
            int maxPrefix = (1 << prefixBits) - 1;
            if (value < maxPrefix)
            {
                s.WriteByte((byte)(prefixMask | value));
                return;
            }
            s.WriteByte((byte)(prefixMask | maxPrefix));
            int rem = value - maxPrefix;
            while (rem >= 128)
            {
                s.WriteByte((byte)((rem & 0x7F) | 0x80));
                rem >>= 7;
            }
            s.WriteByte((byte)rem);
        }

        public static List<KeyValuePair<string, string>> DecodeClientHeaders(byte[] buf)
        {
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            List<KeyValuePair<string, string>> dyn = new List<KeyValuePair<string, string>>();
            int pos = 0;
            while (pos < buf.Length)
            {
                byte b = buf[pos];
                if ((b & 0x80) != 0)
                {
                    int idx = ReadInt(buf, ref pos, 7);
                    list.Add(LookupHeader(idx, dyn));
                }
                else if ((b & 0x40) != 0)
                {
                    int idx = ReadInt(buf, ref pos, 6);
                    string name = idx > 0 ? LookupHeader(idx, dyn).Key : ReadStr(buf, ref pos);
                    string val = ReadStr(buf, ref pos);
                    KeyValuePair<string, string> kv = new KeyValuePair<string, string>(name, val);
                    dyn.Insert(0, kv);
                    list.Add(kv);
                }
                else if ((b & 0x20) != 0)
                {
                    ReadInt(buf, ref pos, 5); // Dynamic table size update
                    dyn.Clear();
                }
                else
                {
                    int idx = ReadInt(buf, ref pos, 4);
                    string name = idx > 0 ? LookupHeader(idx, dyn).Key : ReadStr(buf, ref pos);
                    string val = ReadStr(buf, ref pos);
                    list.Add(new KeyValuePair<string, string>(name, val));
                }
            }
            return list;
        }

        private static KeyValuePair<string, string> LookupHeader(int idx, List<KeyValuePair<string, string>> dyn)
        {
            if (idx > 0 && idx < StaticTable.Length) return StaticTable[idx];
            int di = idx - StaticTable.Length;
            if (di >= 0 && di < dyn.Count) return dyn[di];
            return new KeyValuePair<string, string>("", "");
        }

        private static int ReadInt(byte[] buf, ref int pos, int prefixBits)
        {
            int mask = (1 << prefixBits) - 1;
            int val = buf[pos++] & mask;
            if (val < mask) return val;
            int m = 0;
            while (true)
            {
                byte b = buf[pos++];
                val += (b & 0x7F) << m;
                if ((b & 0x80) == 0) break;
                m += 7;
            }
            return val;
        }

        private static string ReadStr(byte[] buf, ref int pos)
        {
            bool huffman = (buf[pos] & 0x80) != 0;
            int len = ReadInt(buf, ref pos, 7);
            string s = huffman
                ? MockHpackHuffman.Decode(buf, pos, len)
                : Utf8.GetString(buf, pos, len);
            pos += len;
            return s;
        }

        private static class MockHpackHuffman
        {
            private sealed class Node { public int Symbol = -1; public Node Left; public Node Right; }
            private static readonly Node Root = BuildTrie();

            public static string Decode(byte[] buf, int offset, int length)
            {
                using (MemoryStream ms = new MemoryStream(length * 2))
                {
                    Node cur = Root;
                    int depth = 0;
                    uint pad = 0;
                    for (int i = 0; i < length; i++)
                    {
                        byte b = buf[offset + i];
                        for (int bit = 7; bit >= 0; bit--)
                        {
                            int v = (b >> bit) & 1;
                            pad = (pad << 1) | (uint)v;
                            depth++;
                            cur = (v == 0) ? cur.Left : cur.Right;
                            if (cur == null) throw new IOException("Invalid HPACK Huffman code.");
                            if (cur.Symbol >= 0)
                            {
                                if (cur.Symbol == 256) throw new IOException("EOS in HPACK Huffman string.");
                                ms.WriteByte((byte)cur.Symbol);
                                cur = Root;
                                depth = 0;
                                pad = 0;
                            }
                        }
                    }
                    if (depth > 7 || (depth > 0 && pad != (uint)((1 << depth) - 1)))
                        throw new IOException("Invalid HPACK Huffman padding.");
                    return Utf8.GetString(ms.ToArray());
                }
            }

            private static Node BuildTrie()
            {
                uint[] codes = new uint[]
                {
                    0x1ff8, 0x7fffd8, 0xfffffe2, 0xfffffe3, 0xfffffe4, 0xfffffe5, 0xfffffe6, 0xfffffe7,
                    0xfffffe8, 0xffffea, 0x3ffffffc, 0xfffffe9, 0xfffffea, 0x3ffffffd, 0xfffffeb, 0xfffffec,
                    0xfffffed, 0xfffffee, 0xfffffef, 0xffffff0, 0xffffff1, 0xffffff2, 0x3ffffffe, 0xffffff3,
                    0xffffff4, 0xffffff5, 0xffffff6, 0xffffff7, 0xffffff8, 0xffffff9, 0xffffffa, 0xffffffb,
                    0x14, 0x3f8, 0x3f9, 0xffa, 0x1ff9, 0x15, 0xf8, 0x7fa,
                    0x3fa, 0x3fb, 0xf9, 0x7fb, 0xfa, 0x16, 0x17, 0x18,
                    0x0, 0x1, 0x2, 0x19, 0x1a, 0x1b, 0x1c, 0x1d,
                    0x1e, 0x1f, 0x5c, 0xfb, 0x7ffc, 0x20, 0xffb, 0x3fc,
                    0x1ffa, 0x21, 0x5d, 0x5e, 0x5f, 0x60, 0x61, 0x62,
                    0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6a,
                    0x6b, 0x6c, 0x6d, 0x6e, 0x6f, 0x70, 0x71, 0x72,
                    0xfc, 0x73, 0xfd, 0x1ffb, 0x7fff0, 0x1ffc, 0x3ffc, 0x22,
                    0x7ffd, 0x3, 0x23, 0x4, 0x24, 0x5, 0x25, 0x26,
                    0x27, 0x6, 0x74, 0x75, 0x28, 0x29, 0x2a, 0x7,
                    0x2b, 0x76, 0x2c, 0x8, 0x9, 0x2d, 0x77, 0x78,
                    0x79, 0x7a, 0x7b, 0x7ffe, 0x7fc, 0x3ffd, 0x1ffd, 0xffffffc,
                    0xfffe6, 0x3fffd2, 0xfffe7, 0xfffe8, 0x3fffd3, 0x3fffd4, 0x3fffd5, 0x7fffd9,
                    0x3fffd6, 0x7fffda, 0x7fffdb, 0x7fffdc, 0x7fffdd, 0x7fffde, 0xffffeb, 0x7fffdf,
                    0xffffec, 0xffffed, 0x3fffd7, 0x7fffe0, 0xffffee, 0x7fffe1, 0x7fffe2, 0x7fffe3,
                    0x7fffe4, 0x1fffdc, 0x3fffd8, 0x7fffe5, 0x3fffd9, 0x7fffe6, 0x7fffe7, 0xffffef,
                    0x3fffda, 0x1fffdd, 0xfffe9, 0x3fffdb, 0x3fffdc, 0x7fffe8, 0x7fffe9, 0x1fffde,
                    0x7fffea, 0x3fffdd, 0x3fffde, 0xfffff0, 0x1fffdf, 0x3fffdf, 0x7fffeb, 0x7fffec,
                    0x1fffe0, 0x1fffe1, 0x3fffe0, 0x1fffe2, 0x7fffed, 0x3fffe1, 0x7fffee, 0x7fffef,
                    0xfffea, 0x3fffe2, 0x3fffe3, 0x3fffe4, 0x7ffff0, 0x3fffe5, 0x3fffe6, 0x7ffff1,
                    0x3ffffe0, 0x3ffffe1, 0xfffeb, 0x7fff1, 0x3fffe7, 0x7ffff2, 0x3fffe8, 0x1ffffec,
                    0x3ffffe2, 0x3ffffe3, 0x3ffffe4, 0x7ffffde, 0x7ffffdf, 0x3ffffe5, 0xfffff1, 0x1ffffed,
                    0x7fff2, 0x1fffe3, 0x3ffffe6, 0x7ffffe0, 0x7ffffe1, 0x3ffffe7, 0x7ffffe2, 0xfffff2,
                    0x1fffe4, 0x1fffe5, 0x3ffffe8, 0x3ffffe9, 0xffffffd, 0x7ffffe3, 0x7ffffe4, 0x7ffffe5,
                    0xfffec, 0xfffff3, 0xfffed, 0x1fffe6, 0x3fffe9, 0x1fffe7, 0x1fffe8, 0x7ffff3,
                    0x3fffea, 0x3fffeb, 0x1ffffee, 0x1ffffef, 0xfffff4, 0xfffff5, 0x3ffffea, 0x7ffff4,
                    0x3ffffeb, 0x7ffffe6, 0x3ffffec, 0x3ffffed, 0x7ffffe7, 0x7ffffe8, 0x7ffffe9, 0x7ffffea,
                    0x7ffffeb, 0xffffffe, 0x7ffffec, 0x7ffffed, 0x7ffffee, 0x7ffffef, 0x7fffff0, 0x3ffffee,
                    0x3fffffff
                };
                int[] bitLens = new int[]
                {
                    13, 23, 28, 28, 28, 28, 28, 28,
                    28, 24, 30, 28, 28, 30, 28, 28,
                    28, 28, 28, 28, 28, 28, 30, 28,
                    28, 28, 28, 28, 28, 28, 28, 28,
                    6, 10, 10, 12, 13, 6, 8, 11,
                    10, 10, 8, 11, 8, 6, 6, 6,
                    5, 5, 5, 6, 6, 6, 6, 6,
                    6, 6, 7, 8, 15, 6, 12, 10,
                    13, 6, 7, 7, 7, 7, 7, 7,
                    7, 7, 7, 7, 7, 7, 7, 7,
                    7, 7, 7, 7, 7, 7, 7, 7,
                    8, 7, 8, 13, 19, 13, 14, 6,
                    15, 5, 6, 5, 6, 5, 6, 6,
                    6, 5, 7, 7, 6, 6, 6, 5,
                    6, 7, 6, 5, 5, 6, 7, 7,
                    7, 7, 7, 15, 11, 14, 13, 28,
                    20, 22, 20, 20, 22, 22, 22, 23,
                    22, 23, 23, 23, 23, 23, 24, 23,
                    24, 24, 22, 23, 24, 23, 23, 23,
                    23, 21, 22, 23, 22, 23, 23, 24,
                    22, 21, 20, 22, 22, 23, 23, 21,
                    23, 22, 22, 24, 21, 22, 23, 23,
                    21, 21, 22, 21, 23, 22, 23, 23,
                    20, 22, 22, 22, 23, 22, 22, 23,
                    26, 26, 20, 19, 22, 23, 22, 25,
                    26, 26, 26, 27, 27, 26, 24, 25,
                    19, 21, 26, 27, 27, 26, 27, 24,
                    21, 21, 26, 26, 28, 27, 27, 27,
                    20, 24, 20, 21, 22, 21, 21, 23,
                    22, 22, 25, 25, 24, 24, 26, 23,
                    26, 27, 26, 26, 27, 27, 27, 27,
                    27, 28, 27, 27, 27, 27, 27, 26,
                    30
                };
                Node root = new Node();
                for (int sym = 0; sym < 257; sym++)
                {
                    uint code = codes[sym];
                    int len = bitLens[sym];
                    Node cur = root;
                    for (int b = len - 1; b >= 0; b--)
                    {
                        int bit = (int)((code >> b) & 1);
                        if (bit == 0) { if (cur.Left == null) cur.Left = new Node(); cur = cur.Left; }
                        else { if (cur.Right == null) cur.Right = new Node(); cur = cur.Right; }
                    }
                    cur.Symbol = sym;
                }
                return root;
            }
        }

        public static string FindHeader(List<KeyValuePair<string, string>> headers, string name)
        {
            for (int i = 0; i < headers.Count; i++)
            {
                if (string.Equals(headers[i].Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    return headers[i].Value;
                }
            }
            return null;
        }

        public void Dispose()
        {
            _stopped = true;
            try { _listener.Stop(); } catch { }
            List<MockH2Connection> conns;
            lock (_lock)
            {
                conns = new List<MockH2Connection>(_activeConnections);
            }
            for (int i = 0; i < conns.Count; i++)
            {
                try { conns[i].Dispose(); } catch { }
            }
            try { _acceptThread.Join(500); } catch { }
            if (_serverError != null)
            {
                throw new InvalidOperationException("MockH2Server error: " + _serverError.Message, _serverError);
            }
        }
    }
}

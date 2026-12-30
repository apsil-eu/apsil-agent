using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using Apsil.Agent.Common;

namespace Apsil.Agent.Telemetry
{
    public enum GrpcConnectionStatus
    {
        Disconnected = 0,
        Connecting = 1,
        Connected = 2,
        AuthError = 3,
        Error = 4
    }

    public sealed class GrpcTestResult
    {
        public bool Success { get; set; }
        public GrpcConnectionStatus Status { get; set; }
        public int ActionCount { get; set; }
        public ulong? SampleSequence { get; set; }
        public string GameState { get; set; }
        public bool? MenuOpen { get; set; }
        public bool IsInGame { get; set; }
        public string Message { get; set; }

        public GrpcTestResult()
        {
            GameState = string.Empty;
            Message = string.Empty;
        }
    }

    public sealed class GrpcTelemetryMonitor : IDisposable
    {
        private const int MaxPendingEvents = 256;
        private const int MaxUnknownFields = 128;
        private const int RateWindowMs = 1000;
        private const int MaxRateSamples = 256;

        private readonly string _host;
        private readonly int _port;
        private readonly string _passphrase;
        private readonly int _actionsIntervalMs;

        private readonly object _stateLock = new object();
        private readonly object _eventsLock = new object();
        private readonly object _unknownLock = new object();
        private readonly Queue<string> _pendingEvents = new Queue<string>(32);
        private readonly Dictionary<string, UnknownFieldObservation> _seenUnknownFields = new Dictionary<string, UnknownFieldObservation>(StringComparer.Ordinal);
        private readonly Queue<UnknownFieldObservation> _newUnknownFields = new Queue<UnknownFieldObservation>(16);
        private readonly Queue<double> _frameTimestampsMs = new Queue<double>(64);
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private TelemetryStreamResponse _latestResponse;
        private DateTime _latestReceivedUtc;
        private ulong _latestSeq;
        private bool _hasLatest;

        private volatile GrpcConnectionStatus _status = GrpcConnectionStatus.Disconnected;
        private volatile int _actionCount;
        private volatile string _lastError = string.Empty;
        private volatile bool _running;
        private volatile bool _disposed;

        private Thread _workerThread;
        private ManualResetEventSlim _stopEvent;
        private H2GrpcClient _activeClient;
        private double? _firstFrameMs;
        internal int AuthBackoffInitialMs { get; set; } = 10000;

        public GrpcTelemetryMonitor(string host, int port, string passphrase, int actionsIntervalMs = 5000)
        {
            _host = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim();
            _port = (port >= 1 && port <= 65535) ? port : 2942;
            _passphrase = passphrase ?? string.Empty;
            _actionsIntervalMs = actionsIntervalMs >= 500 ? actionsIntervalMs : 500;
        }

        public GrpcConnectionStatus Status
        {
            get { return _status; }
        }

        public int ActionCount
        {
            get { return _actionCount; }
        }

        public string LastError
        {
            get { return _lastError ?? string.Empty; }
        }

        public double GrpcHz
        {
            get
            {
                lock (_stateLock)
                {
                    if (_status != GrpcConnectionStatus.Connected)
                    {
                        return 0.0;
                    }
                    double nowMs = _clock.Elapsed.TotalMilliseconds;
                    PruneTimestampsLocked(nowMs);
                    int count = _frameTimestampsMs.Count;
                    if (count == 0) return 0.0;
                    if (count == 1) return 1.0;

                    double spanSec = 1.0;
                    if (_firstFrameMs.HasValue)
                    {
                        double elapsedMs = nowMs - _firstFrameMs.Value;
                        if (elapsedMs < RateWindowMs)
                        {
                            spanSec = Math.Max(0.1, elapsedMs / 1000.0);
                        }
                    }
                    return count / spanSec;
                }
            }
        }

        public void Start()
        {
            if (_disposed) throw new ObjectDisposedException("GrpcTelemetryMonitor");
            lock (_stateLock)
            {
                if (_running) return;
                _running = true;
                _stopEvent = new ManualResetEventSlim(false);
                _status = GrpcConnectionStatus.Connecting;
                _lastError = string.Empty;
                _workerThread = new Thread(WorkerLoop);
                _workerThread.IsBackground = true;
                _workerThread.Name = "GrpcTelemetryMonitor";
                _workerThread.Start();
            }
        }

        public void Stop()
        {
            Thread threadToJoin = null;
            H2GrpcClient clientToDispose = null;
            ManualResetEventSlim stopEvt = null;

            lock (_stateLock)
            {
                if (!_running && _workerThread == null)
                {
                    _status = GrpcConnectionStatus.Disconnected;
                    return;
                }
                _running = false;
                stopEvt = _stopEvent;
                if (stopEvt != null)
                {
                    try { stopEvt.Set(); } catch { }
                }
                clientToDispose = _activeClient;
                _activeClient = null;
                threadToJoin = _workerThread;
                _workerThread = null;
            }

            if (clientToDispose != null)
            {
                try { clientToDispose.Dispose(); } catch { }
            }

            if (threadToJoin != null && threadToJoin != Thread.CurrentThread)
            {
                try { threadToJoin.Join(2000); } catch { }
            }

            lock (_stateLock)
            {
                if (_stopEvent != null) { try { _stopEvent.Dispose(); } catch { } _stopEvent = null; }
                _status = GrpcConnectionStatus.Disconnected;
                ClearLatestSampleLocked();
                _frameTimestampsMs.Clear();
                _firstFrameMs = null;
            }
        }

        private void ClearLatestSampleLocked() { _hasLatest = false; _latestResponse = null; _latestReceivedUtc = DateTime.MinValue; _latestSeq = 0; }

        public bool TryGetLatest(out TelemetryStreamResponse resp, out DateTime receivedUtc, out ulong seq)
        {
            lock (_stateLock)
            {
                if (!_hasLatest || _latestResponse == null) { resp = null; receivedUtc = DateTime.MinValue; seq = 0; return false; }
                resp = _latestResponse; receivedUtc = _latestReceivedUtc; seq = _latestSeq;
                return true;
            }
        }

        public List<string> DrainPendingEvents()
        {
            lock (_eventsLock)
            {
                List<string> result = new List<string>(_pendingEvents.Count);
                while (_pendingEvents.Count > 0) result.Add(_pendingEvents.Dequeue());
                return result;
            }
        }

        public static GrpcTestResult TestConnection(string host, int port, string passphrase, int timeoutMs)
        {
            string effectiveHost = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim();
            int effectivePort = (port >= 1 && port <= 65535) ? port : 2942;
            int effectiveTimeout = timeoutMs > 0 ? timeoutMs : 3000;
            string effectivePassphrase = passphrase ?? string.Empty;

            GrpcTestResult result = new GrpcTestResult();
            string validatedHost;
            string hostErr;
            if (!GrpcHostValidator.TryValidateHost(effectiveHost, out validatedHost, out hostErr))
            {
                result.Success = false;
                result.Status = GrpcConnectionStatus.Error;
                result.Message = hostErr ?? "Invalid gRPC host.";
                return result;
            }
            effectiveHost = validatedHost;
            Stopwatch sw = Stopwatch.StartNew();

            try
            {
                using (H2GrpcClient client = new H2GrpcClient(effectiveHost, effectivePort, effectivePassphrase))
                {
                    client.Connect(effectiveTimeout);

                    int remAfterConnect = effectiveTimeout - (int)sw.ElapsedMilliseconds;
                    if (remAfterConnect < 250) remAfterConnect = 250;

                    ListTriggerableActionsResponse actions = client.ListTriggerableActions(remAfterConnect);
                    int actionCount = (actions != null && actions.Actions != null) ? actions.Actions.Count : 0;
                    result.ActionCount = actionCount;

                    int remForStream = effectiveTimeout - (int)sw.ElapsedMilliseconds;
                    if (remForStream > 150)
                    {
                        ulong? sampleSeq = null;
                        string gameState = string.Empty;
                        bool? menuOpen = null;
                        bool isInGame = false;
                        bool gotGameInfo = false;
                        int framesSeen = 0;
                        long streamDeadlineMs = sw.ElapsedMilliseconds + Math.Min(remForStream, 1000);

                        try
                        {
                            client.StreamTelemetry(
                                delegate(TelemetryStreamResponse resp, byte[] raw)
                                {
                                    framesSeen++;
                                    if (resp != null)
                                    {
                                        if (resp.Header != null)
                                        {
                                            sampleSeq = resp.Header.Sequence;
                                        }
                                        if (resp.Game != null)
                                        {
                                            string st = ProtoEnumNames.Format(resp.Game.State);
                                            if (!string.IsNullOrEmpty(st))
                                            {
                                                gameState = st;
                                                gotGameInfo = true;
                                            }
                                            menuOpen = resp.Game.MenuOpen;
                                            bool inG = !string.IsNullOrEmpty(gameState) &&
                                                       gameState.IndexOf("IN_GAME", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                                       menuOpen != true;
                                            if (inG) isInGame = true;
                                        }
                                        if (!isInGame && menuOpen != true && !gotGameInfo &&
                                            (resp.Actor != null || resp.Vehicle != null) &&
                                            framesSeen >= 2)
                                        {
                                            // Telemetry stream emitting live Actor/Vehicle updates without FRONT_END
                                            isInGame = true;
                                        }
                                    }
                                },
                                delegate()
                                {
                                    return isInGame || (gotGameInfo && framesSeen >= 2) || framesSeen >= 6 || sw.ElapsedMilliseconds >= streamDeadlineMs;
                                });
                        }
                        catch (GrpcException gexStream)
                        {
                            if (IsAuthFailure(gexStream))
                            {
                                result.Success = false;
                                result.Status = GrpcConnectionStatus.AuthError;
                                result.Message = "Authentication failed (gRPC status " + gexStream.GrpcStatus.ToString(CultureInfo.InvariantCulture) + ").";
                                return result;
                            }
                            result.Success = false;
                            result.Status = GrpcConnectionStatus.Error;
                            result.Message = SafeErrorMessage(gexStream, effectivePassphrase);
                            return result;
                        }
                        catch
                        {
                            // ListTriggerableActions succeeded; stream may simply have not emitted within test window.
                        }

                        result.SampleSequence = sampleSeq;
                        result.GameState = gameState;
                        result.MenuOpen = menuOpen;
                        result.IsInGame = isInGame;
                    }

                    result.Success = true;
                    result.Status = GrpcConnectionStatus.Connected;
                    result.Message = "Connected (" + actionCount.ToString(CultureInfo.InvariantCulture) + " actions" +
                        (result.SampleSequence.HasValue
                            ? ", seq " + result.SampleSequence.Value.ToString(CultureInfo.InvariantCulture)
                            : "") + ").";
                    return result;
                }
            }
            catch (GrpcException gex)
            {
                bool auth = IsAuthFailure(gex);
                result.Success = false;
                result.Status = auth ? GrpcConnectionStatus.AuthError : GrpcConnectionStatus.Error;
                result.Message = auth
                    ? "Authentication failed (gRPC status " + gex.GrpcStatus.ToString(CultureInfo.InvariantCulture) + ")."
                    : SafeErrorMessage(gex, effectivePassphrase);
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Status = GrpcConnectionStatus.Error;
                result.Message = SafeErrorMessage(ex, effectivePassphrase);
                return result;
            }
        }

        private void WorkerLoop()
        {
            int backoffMs = 250;
            int authBackoffMs = 0;

            while (_running)
            {
                bool isAuthError = false;
                H2GrpcClient client = null;
                try
                {
                    _status = GrpcConnectionStatus.Connecting;
                    client = new H2GrpcClient(_host, _port, _passphrase);

                    lock (_stateLock)
                    {
                        if (!_running)
                        {
                            client.Dispose();
                            return;
                        }
                        _activeClient = client;
                    }

                    client.Connect(3000);

                    try
                    {
                        ListTriggerableActionsResponse actions = client.ListTriggerableActions(2500);
                        _actionCount = (actions != null && actions.Actions != null) ? actions.Actions.Count : 0;
                    }
                    catch (GrpcException)
                    {
                        throw;
                    }
                    catch
                    {
                        // Non-fatal if server does not implement ListTriggerableActions; proceed to TelemetryStream.
                    }

                    _status = GrpcConnectionStatus.Connected;
                    _lastError = string.Empty;
                    backoffMs = 250;
                    authBackoffMs = 0;

                    long lastActionsPollMs = _clock.ElapsedMilliseconds;

                    client.StreamTelemetry(
                        delegate(TelemetryStreamResponse resp, byte[] raw, IList<UnknownFieldObservation> unknownFields)
                        {
                            if (unknownFields != null && unknownFields.Count > 0)
                            {
                                RecordUnknownFields(unknownFields);
                            }
                            if (resp != null)
                            {
                                OnTelemetryMessage(resp);
                            }

                            long nowMs = _clock.ElapsedMilliseconds;
                            if (nowMs - lastActionsPollMs >= _actionsIntervalMs)
                            {
                                lastActionsPollMs = nowMs;
                                TryRefreshActionsAsync(client);
                            }
                        },
                        delegate()
                        {
                            return !_running;
                        });
                }
                catch (GrpcException gex)
                {
                    if (!_running) break;
                    isAuthError = IsAuthFailure(gex);
                    _status = isAuthError ? GrpcConnectionStatus.AuthError : GrpcConnectionStatus.Error;
                    _lastError = SafeErrorMessage(gex);
                }
                catch (Exception ex)
                {
                    if (!_running) break;
                    _status = GrpcConnectionStatus.Error;
                    _lastError = SafeErrorMessage(ex);
                }
                finally
                {
                    lock (_stateLock)
                    {
                        if (object.ReferenceEquals(_activeClient, client))
                        {
                            _activeClient = null;
                        }
                        ClearLatestSampleLocked();
                        _frameTimestampsMs.Clear();
                        _firstFrameMs = null;
                    }
                    if (client != null)
                    {
                        try { client.Dispose(); } catch { }
                    }
                }

                if (!_running) break;

                int waitMs;
                if (isAuthError)
                {
                    int initAuth = AuthBackoffInitialMs > 0 ? AuthBackoffInitialMs : 10000;
                    authBackoffMs = authBackoffMs <= 0 ? initAuth : Math.Min(30000, authBackoffMs * 2);
                    waitMs = authBackoffMs;
                }
                else
                {
                    authBackoffMs = 0;
                    waitMs = backoffMs;
                    backoffMs = Math.Min(4000, backoffMs * 2);
                }

                ManualResetEventSlim evt = _stopEvent;
                if (evt != null)
                {
                    try
                    {
                        if (evt.Wait(waitMs))
                        {
                            break;
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                }
                else
                {
                    Thread.Sleep(waitMs);
                }
            }
        }

        private void TryRefreshActionsAsync(H2GrpcClient client)
        {
            if (client == null || !client.IsConnected || !_running) return;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                H2GrpcClient c = state as H2GrpcClient;
                if (c == null || !c.IsConnected || !_running) return;
                try
                {
                    ListTriggerableActionsResponse actions = c.ListTriggerableActions(1500);
                    if (actions != null && actions.Actions != null)
                    {
                        _actionCount = actions.Actions.Count;
                    }
                }
                catch
                {
                }
            }, client);
        }

        private void OnTelemetryMessage(TelemetryStreamResponse resp)
        {
            DateTime nowUtc = DateTime.UtcNow;
            ulong seq = resp.Header != null ? resp.Header.Sequence : 0UL;
            double nowMs = _clock.Elapsed.TotalMilliseconds;

            lock (_stateLock)
            {
                _latestResponse = resp;
                _latestReceivedUtc = nowUtc;
                _latestSeq = seq;
                _hasLatest = true;

                if (!_firstFrameMs.HasValue)
                {
                    _firstFrameMs = nowMs;
                }
                while (_frameTimestampsMs.Count >= MaxRateSamples)
                {
                    _frameTimestampsMs.Dequeue();
                }
                _frameTimestampsMs.Enqueue(nowMs);
                PruneTimestampsLocked(nowMs);
            }

            if (resp.Events != null && resp.Events.Events != null && resp.Events.Events.Count > 0)
            {
                lock (_eventsLock)
                {
                    for (int i = 0; i < resp.Events.Events.Count; i++)
                    {
                        GameEvent ev = resp.Events.Events[i];
                        if (ev == null) continue;
                        string evName = ProtoEnumNames.Format(ev.Type);
                        while (_pendingEvents.Count >= MaxPendingEvents)
                        {
                            _pendingEvents.Dequeue();
                        }
                        _pendingEvents.Enqueue(evName);
                    }
                }
            }
        }

        public void RecordUnknownFields(IList<UnknownFieldObservation> observations)
        {
            if (observations == null || observations.Count == 0) return;
            lock (_unknownLock)
            {
                for (int i = 0; i < observations.Count; i++)
                {
                    UnknownFieldObservation obs = observations[i];
                    if (obs == null) continue;
                    string msgName = obs.MessageName ?? string.Empty;
                    string key = msgName + "|" + obs.FieldNumber.ToString(CultureInfo.InvariantCulture) + "|" + obs.WireType.ToString(CultureInfo.InvariantCulture);
                    if (_seenUnknownFields.ContainsKey(key)) continue;
                    if (_seenUnknownFields.Count >= MaxUnknownFields) break;
                    UnknownFieldObservation copy = new UnknownFieldObservation();
                    copy.MessageName = msgName;
                    copy.FieldNumber = obs.FieldNumber;
                    copy.WireType = obs.WireType;
                    _seenUnknownFields[key] = copy;
                    _newUnknownFields.Enqueue(copy);
                }
            }
        }

        public List<UnknownFieldObservation> DrainNewUnknownFields()
        {
            lock (_unknownLock)
            {
                if (_newUnknownFields.Count == 0) return new List<UnknownFieldObservation>(0);
                List<UnknownFieldObservation> drained = new List<UnknownFieldObservation>(_newUnknownFields.Count);
                while (_newUnknownFields.Count > 0)
                {
                    drained.Add(_newUnknownFields.Dequeue());
                }
                return drained;
            }
        }

        public List<UnknownFieldObservation> GetAllUnknownFieldsSnapshot()
        {
            lock (_unknownLock)
            {
                if (_seenUnknownFields.Count == 0) return new List<UnknownFieldObservation>(0);
                return new List<UnknownFieldObservation>(_seenUnknownFields.Values);
            }
        }

        private void PruneTimestampsLocked(double nowMs)
        {
            double cutoff = nowMs - RateWindowMs;
            while (_frameTimestampsMs.Count > 0 && _frameTimestampsMs.Peek() < cutoff)
            {
                _frameTimestampsMs.Dequeue();
            }
        }

        private static bool IsAuthFailure(GrpcException gex)
        {
            if (gex == null) return false;
            return gex.GrpcStatus == 16 || gex.HttpStatus == 401 || gex.HttpStatus == 403;
        }

        private string SafeErrorMessage(Exception ex)
        {
            return SafeErrorMessage(ex, _passphrase);
        }

        private static string SafeErrorMessage(Exception ex, string passphrase)
        {
            return SecretRedactor.SafeErrorMessage(ex, passphrase);
        }

        internal static string RedactSensitiveText(string message, string passphrase)
        {
            return SecretRedactor.Redact(message, passphrase);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }
    }
}

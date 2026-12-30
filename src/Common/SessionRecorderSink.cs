using System;
using System.Collections.Generic;
using System.IO;

namespace Apsil.Agent.Common
{
    public sealed partial class SessionRecorderSink : ITelemetrySink
    {
        private const int ArmAfterGameplayFrames = 10;
        private const int ModeChangeConfirmFrames = 10;
        private const int ShardChangeConfirmFrames = 10;
        private const double MenuSplitDelayMs = 3000.0;
        private const int InitialIoBackoffMs = 5000;
        private const int MaxIoBackoffMs = 30000;

        private readonly object _lock = new object();
        private readonly string _outputDir;
        private readonly OutputConfig _outputConfig;
        private readonly int _targetHz;
        private readonly Action<string> _onSegmentFinalized;
        private readonly Action<Exception> _onError;

        private BinaryDeltaReplaySink _activeBinarySink;
        private JsonlFileSink _activeJsonlSink;
        private string _activeBinaryPath = string.Empty;
        private string _activeJsonlPath = string.Empty;
        private DateTime _segmentStartUtc;
        private int _segmentFrameCount;
        private readonly Dictionary<string, int> _playerCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _shipCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _modeCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        private int _gameplayFrames;
        private bool _hasAnyGameplayFrame;
        private bool _armedForMenuSplit;
        private string _activeSegmentMode;
        private string _pendingNewMode;
        private int _pendingNewModeFrames;
        private string _activeSegmentShard;
        private string _pendingNewShard;
        private int _pendingNewShardFrames;
        private double? _menuStartMonoMs;
        private bool _waitingForGameplayAfterSplit;
        private int _splitCount;

        private readonly UnifiedTelemetryFrame[] _ringBuffer;
        private int _ringHead;
        private int _ringCount;
        private string _lastSavedPath = string.Empty;
        private int _ioBackoffMs;
        private long _ioRetryAfterTickMs;
        private bool _disposed;

        public bool IsInstantReplayMode { get { return _outputConfig.InstantReplayMode; } }
        public int BufferCapacitySeconds { get { return _outputConfig.InstantReplaySeconds; } }
        public int BufferedFrameCount { get { lock (_lock) { return _ringCount; } } }
        public int SplitCount { get { lock (_lock) { return _splitCount; } } }
        public bool ArmedForMenuSplit { get { lock (_lock) { return _armedForMenuSplit; } } }
        public string LastSavedPath { get { lock (_lock) { return _lastSavedPath ?? string.Empty; } } }

        public double BufferedSeconds
        {
            get
            {
                lock (_lock)
                {
                    if (!_outputConfig.InstantReplayMode || _ringCount <= 1) return 0.0;
                    UnifiedTelemetryFrame first = _ringBuffer[_ringHead];
                    UnifiedTelemetryFrame last = _ringBuffer[(_ringHead + _ringCount - 1) % _ringBuffer.Length];
                    if (first == null || last == null) return 0.0;
                    double spanSec = (last.MonotonicMs - first.MonotonicMs) / 1000.0;
                    return spanSec > 0.0 ? spanSec : 0.0;
                }
            }
        }

        public string ActiveOutputPath
        {
            get
            {
                lock (_lock)
                {
                    if (_outputConfig.InstantReplayMode) return "RAM Instant Replay Buffer";
                    if (!string.IsNullOrEmpty(_activeBinaryPath)) return _activeBinaryPath;
                    return _activeJsonlPath ?? string.Empty;
                }
            }
        }

        public SessionRecorderSink(
            string outputDir,
            OutputConfig outputConfig,
            int targetHz,
            Action<string> onSegmentFinalized,
            Action<Exception> onError)
        {
            _outputDir = string.IsNullOrWhiteSpace(outputDir) ? "captures" : outputDir.Trim();
            _outputConfig = outputConfig != null ? outputConfig.Clone() : new OutputConfig();
            _outputConfig.NormalizeAndClamp();
            _targetHz = targetHz < 1 ? 30 : (targetHz > 60 ? 60 : targetHz);
            _onSegmentFinalized = onSegmentFinalized;
            _onError = onError;

            if (!Directory.Exists(_outputDir)) Directory.CreateDirectory(_outputDir);
            ConfigStore.TryHardenUserOnlyAcl(_outputDir, true);
            if (_outputConfig.InstantReplayMode)
            {
                int cap = _outputConfig.InstantReplaySeconds * _targetHz;
                if (cap < 30) cap = 30;
                else if (cap > 36000) cap = 36000;
                _ringBuffer = new UnifiedTelemetryFrame[cap];
            }
        }

        public void OnFrame(UnifiedTelemetryFrame frame)
        {
            if (frame == null) return;
            string finalizedToNotify = null;

            lock (_lock)
            {
                if (_disposed) return;
                if (_outputConfig.InstantReplayMode)
                {
                    if (!IsActiveGameplayFrame(frame)) return;
                    UnifiedTelemetryFrame cloned = BinaryCodec.CloneFrame(frame);
                    int idx = (_ringHead + _ringCount) % _ringBuffer.Length;
                    _ringBuffer[idx] = cloned;
                    if (_ringCount == _ringBuffer.Length) _ringHead = (_ringHead + 1) % _ringBuffer.Length;
                    else _ringCount++;
                    return;
                }

                bool isGameplay = IsActiveGameplayFrame(frame);
                bool isMenu = IsMainMenuFrame(frame);

                if (!_waitingForGameplayAfterSplit && !_hasAnyGameplayFrame && _gameplayFrames == 0 && !isGameplay)
                {
                    bool noWorldFrame = (frame.Location == null ||
                        string.IsNullOrEmpty(frame.Location.WorldFrame) ||
                        string.Equals(frame.Location.WorldFrame, "NONE", StringComparison.Ordinal));
                    if (IsFrontendOrLoadingGame(frame.Game) || noWorldFrame) return;
                }

                if (_waitingForGameplayAfterSplit)
                {
                    if (!isGameplay) return;
                    _waitingForGameplayAfterSplit = false;
                    OpenSegmentLocked(DateTime.UtcNow);
                }

                if (_activeBinarySink == null && _activeJsonlSink == null) OpenSegmentLocked(DateTime.UtcNow);
                if (isGameplay) _hasAnyGameplayFrame = true;

                RecordDominantMetaLocked(frame);
                _segmentFrameCount++;
                WriteActiveSinksLocked(frame);

                if (_outputConfig.AutoSplitOnMainMenu)
                {
                    finalizedToNotify = EvaluateAutoSplitLocked(frame, isGameplay, isMenu);
                }
            }

            if (!string.IsNullOrEmpty(finalizedToNotify)) NotifyFinalized(finalizedToNotify);
        }

        private string EvaluateAutoSplitLocked(UnifiedTelemetryFrame frame, bool isGameplay, bool isMenu)
        {
            if (isGameplay)
            {
                _gameplayFrames++;
                _menuStartMonoMs = null;
                if (_gameplayFrames >= ArmAfterGameplayFrames) _armedForMenuSplit = true;

                string frameMode = ExtractContextModeLabel(frame);
                if (_armedForMenuSplit && !string.IsNullOrEmpty(frameMode))
                {
                    if (string.IsNullOrEmpty(_activeSegmentMode))
                    {
                        _activeSegmentMode = frameMode;
                        _pendingNewMode = null;
                        _pendingNewModeFrames = 0;
                    }
                    else if (string.Equals(_activeSegmentMode, frameMode, StringComparison.Ordinal) ||
                             (_activeSegmentMode.StartsWith("PU_", StringComparison.OrdinalIgnoreCase) &&
                              frameMode.StartsWith("PU_", StringComparison.OrdinalIgnoreCase)))
                    {
                        _activeSegmentMode = frameMode;
                        _pendingNewMode = null;
                        _pendingNewModeFrames = 0;
                    }
                    else
                    {
                        if (string.Equals(_pendingNewMode, frameMode, StringComparison.Ordinal)) _pendingNewModeFrames++;
                        else { _pendingNewMode = frameMode; _pendingNewModeFrames = 1; }

                        if (_pendingNewModeFrames >= ModeChangeConfirmFrames)
                        {
                            string finalized = FinalizeSegmentLocked(true);
                            _splitCount++;
                            _gameplayFrames = 0;
                            _armedForMenuSplit = false;
                            _menuStartMonoMs = null;
                            OpenSegmentLocked(DateTime.UtcNow);
                            _activeSegmentMode = frameMode;
                            RecordDominantMetaLocked(frame);
                            _segmentFrameCount++;
                            WriteActiveSinksLocked(frame);
                            return finalized;
                        }
                    }
                }

                if (_armedForMenuSplit)
                {
                    string frameShard = (frame.Identity != null && !string.IsNullOrWhiteSpace(frame.Identity.ShardId))
                        ? frame.Identity.ShardId.Trim()
                        : null;
                    if (!string.IsNullOrEmpty(frameShard) &&
                        !string.Equals(frameShard, "local_shard", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(_activeSegmentShard))
                        {
                            _activeSegmentShard = frameShard;
                            _pendingNewShard = null;
                            _pendingNewShardFrames = 0;
                        }
                        else if (string.Equals(_activeSegmentShard, frameShard, StringComparison.Ordinal))
                        {
                            _pendingNewShard = null;
                            _pendingNewShardFrames = 0;
                        }
                        else
                        {
                            if (string.Equals(_pendingNewShard, frameShard, StringComparison.Ordinal)) _pendingNewShardFrames++;
                            else { _pendingNewShard = frameShard; _pendingNewShardFrames = 1; }

                            if (_pendingNewShardFrames >= ShardChangeConfirmFrames)
                            {
                                string finalized = FinalizeSegmentLocked(true);
                                _splitCount++;
                                _gameplayFrames = 0;
                                _armedForMenuSplit = false;
                                _menuStartMonoMs = null;
                                OpenSegmentLocked(DateTime.UtcNow);
                                _activeSegmentMode = frameMode;
                                _activeSegmentShard = frameShard;
                                RecordDominantMetaLocked(frame);
                                _segmentFrameCount++;
                                WriteActiveSinksLocked(frame);
                                return finalized;
                            }
                        }
                    }
                }
            }
            else if (_armedForMenuSplit && isMenu)
            {
                _pendingNewMode = null;
                _pendingNewModeFrames = 0;
                if (!_menuStartMonoMs.HasValue) _menuStartMonoMs = frame.MonotonicMs;
                else if ((frame.MonotonicMs - _menuStartMonoMs.Value) >= MenuSplitDelayMs)
                {
                    string finalized = FinalizeSegmentLocked(true);
                    _splitCount++;
                    _gameplayFrames = 0;
                    _armedForMenuSplit = false;
                    _menuStartMonoMs = null;
                    _waitingForGameplayAfterSplit = true;
                    return finalized;
                }
            }
            else if (!isMenu)
            {
                _menuStartMonoMs = null;
            }
            return null;
        }

        public static string ResolveDiskAlias(OutputConfig outputConfig)
        {
            return OutputConfig.SanitizePlayerAlias(outputConfig != null ? outputConfig.LocalPlayerAlias : null);
        }

        public static UnifiedTelemetryFrame SanitizeFrameForDisk(UnifiedTelemetryFrame frame, OutputConfig outputConfig)
        {
            if (frame == null) return null;
            UnifiedTelemetryFrame copy = BinaryCodec.CloneFrame(frame);
            if (copy.Identity == null) copy.Identity = new IdentitySection();
            copy.Identity.PlayerName = ResolveDiskAlias(outputConfig);
            copy.Identity.ClientId = null;
            copy.Identity.ShardId = null;
            if (copy.Game != null) copy.Game.ShardName = null;
            return copy;
        }

        private void WriteActiveSinksLocked(UnifiedTelemetryFrame frame)
        {
            if (_activeBinarySink == null && _activeJsonlSink == null) return;
            if (!CanAttemptIoLocked()) return;
            UnifiedTelemetryFrame diskFrame = SanitizeFrameForDisk(frame, _outputConfig);
            bool anyIoFailure = false;
            bool anySuccess = false;
            if (_activeBinarySink != null)
            {
                try { _activeBinarySink.OnFrame(diskFrame); anySuccess = true; }
                catch (IOException ex) { anyIoFailure = true; RecordIoFailureLocked(); NotifyError(ex); }
                catch (Exception ex) { NotifyError(ex); }
            }
            if (_activeJsonlSink != null)
            {
                try { _activeJsonlSink.OnFrame(diskFrame); anySuccess = true; }
                catch (IOException ex) { anyIoFailure = true; RecordIoFailureLocked(); NotifyError(ex); }
                catch (Exception ex) { NotifyError(ex); }
            }
            if (!anyIoFailure && anySuccess) ResetIoBackoffLocked();
        }

        private bool CanAttemptIoLocked()
        {
            return _ioBackoffMs <= 0 || Environment.TickCount64 >= _ioRetryAfterTickMs;
        }

        private void RecordIoFailureLocked()
        {
            _ioBackoffMs = _ioBackoffMs <= 0 ? InitialIoBackoffMs : Math.Min(MaxIoBackoffMs, _ioBackoffMs * 2);
            _ioRetryAfterTickMs = Environment.TickCount64 + _ioBackoffMs;
        }

        private void ResetIoBackoffLocked()
        {
            _ioBackoffMs = 0;
            _ioRetryAfterTickMs = 0;
        }

        public void Flush()
        {
            lock (_lock)
            {
                if (_disposed) return;
                if (_activeBinarySink != null) { try { _activeBinarySink.Flush(); } catch (Exception ex) { NotifyError(ex); } }
                if (_activeJsonlSink != null) { try { _activeJsonlSink.Flush(); } catch (Exception ex) { NotifyError(ex); } }
            }
        }

        public void Dispose()
        {
            string finalizedToNotify = null;
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                if (!_outputConfig.InstantReplayMode) finalizedToNotify = FinalizeSegmentLocked(true);
            }
            if (!string.IsNullOrEmpty(finalizedToNotify)) NotifyFinalized(finalizedToNotify);
        }
    }
}

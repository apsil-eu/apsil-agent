using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Apsil.Agent.Common;

namespace Apsil.Agent.Pipeline
{
    public sealed class CaptureSchedulerContext
    {
        public bool InMenuOrLoading;
        public bool LocomotionNoneInGame;
        public bool GrpcConnected;
        public string MasterMode;
        public string QtState;
        public string GameMode;
        public double? GCurrent;
        public double? SpeedMps;
        public double LastCombatMonoMs = -100000.0;
    }

    public sealed class CaptureScheduler
    {
        public const int MenuThrottleHz = 2;
        public const int EmptyBackoffHz = 4;
        public const int NavQtCruiseHz = 10;
        public const int GrpcCruiseHz = 20;
        public const int BurstDefaultHz = 30;
        public const double BurstCombatWindowMs = 5000.0;
        public const double BurstGThreshold = 2.5;
        public const double BurstSpeedThresholdMps = 300.0;

        private readonly object _stateLock = new object();
        private CaptureSchedulerContext _ctx = new CaptureSchedulerContext();
        private volatile int _consecutiveEmptyOcrCount;
        private volatile int _lastEffectiveHz = BurstDefaultHz;
        private volatile bool _running;
        private Thread _captureThread;

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint uPeriod);

        public int LastEffectiveHz
        {
            get { return _lastEffectiveHz; }
        }

        public bool InMenuOrLoading
        {
            get { lock (_stateLock) { return _ctx.InMenuOrLoading; } }
        }

        public void Reset()
        {
            lock (_stateLock)
            {
                _ctx = new CaptureSchedulerContext();
            }
            _consecutiveEmptyOcrCount = 0;
            _lastEffectiveHz = BurstDefaultHz;
        }

        public void UpdateContext(
            bool inMenuOrLoading,
            bool locomotionNoneInGame,
            bool grpcConnected,
            string masterMode,
            string gameMode,
            double? gCurrent,
            double? speedMps,
            bool hasRecentCombatEvent,
            double monotonicMs)
        {
            UpdateContext(inMenuOrLoading, locomotionNoneInGame, grpcConnected, masterMode, gameMode, gCurrent, speedMps, hasRecentCombatEvent, monotonicMs, null);
        }

        public void UpdateContext(
            bool inMenuOrLoading,
            bool locomotionNoneInGame,
            bool grpcConnected,
            string masterMode,
            string gameMode,
            double? gCurrent,
            double? speedMps,
            bool hasRecentCombatEvent,
            double monotonicMs,
            string qtState)
        {
            lock (_stateLock)
            {
                _ctx.InMenuOrLoading = inMenuOrLoading;
                _ctx.LocomotionNoneInGame = locomotionNoneInGame;
                _ctx.GrpcConnected = grpcConnected;
                _ctx.MasterMode = masterMode;
                _ctx.QtState = qtState;
                _ctx.GameMode = gameMode;
                _ctx.GCurrent = gCurrent;
                _ctx.SpeedMps = speedMps;
                if (hasRecentCombatEvent)
                {
                    _ctx.LastCombatMonoMs = monotonicMs;
                }
            }
        }

        public void RecordOcrUsability(bool usable)
        {
            if (usable)
            {
                _consecutiveEmptyOcrCount = 0;
            }
            else
            {
                int cur = _consecutiveEmptyOcrCount;
                if (cur < 100) _consecutiveEmptyOcrCount = cur + 1;
            }
        }

        public int GetEffectiveHz(int baseTargetHz, bool wantOversample, double monotonicMs)
        {
            bool inMenu;
            bool locoNone;
            bool grpcConnected;
            string masterMode;
            string qtState;
            string gameMode;
            double? gCurrent;
            double? speedMps;
            double lastCombatMs;

            lock (_stateLock)
            {
                inMenu = _ctx.InMenuOrLoading;
                locoNone = _ctx.LocomotionNoneInGame;
                grpcConnected = _ctx.GrpcConnected;
                masterMode = _ctx.MasterMode;
                qtState = _ctx.QtState;
                gameMode = _ctx.GameMode;
                gCurrent = _ctx.GCurrent;
                speedMps = _ctx.SpeedMps;
                lastCombatMs = _ctx.LastCombatMonoMs;
            }

            double? msSinceCombat = lastCombatMs >= 0.0 && monotonicMs >= lastCombatMs
                ? (double?)(monotonicMs - lastCombatMs)
                : null;

            return ComputeEffectiveCaptureHz(
                baseTargetHz,
                wantOversample,
                inMenu,
                locoNone,
                _consecutiveEmptyOcrCount,
                grpcConnected,
                masterMode,
                gameMode,
                gCurrent,
                speedMps,
                msSinceCombat,
                qtState);
        }

        public void Start(
            int baseTargetHz,
            Func<bool> wantOversample,
            Func<double> getMonotonicMs,
            Action captureTick,
            ManualResetEventSlim stopEvent)
        {
            if (captureTick == null) throw new ArgumentNullException("captureTick");
            if (getMonotonicMs == null) throw new ArgumentNullException("getMonotonicMs");

            int clampedBase = ClampTargetHz(baseTargetHz);
            _running = true;
            _captureThread = new Thread(delegate()
            {
                RunLoop(clampedBase, wantOversample, getMonotonicMs, captureTick, stopEvent);
            });
            _captureThread.IsBackground = true;
            _captureThread.Name = "CaptureLoopAdaptive";
            _captureThread.Priority = ThreadPriority.AboveNormal;
            _captureThread.Start();
        }

        public void SignalStop()
        {
            _running = false;
        }

        public void Join(int timeoutMs)
        {
            Thread t = _captureThread;
            _captureThread = null;
            if (t != null && t != Thread.CurrentThread)
            {
                try { t.Join(timeoutMs); } catch { }
            }
        }

        private void RunLoop(
            int baseTargetHz,
            Func<bool> wantOversample,
            Func<double> getMonotonicMs,
            Action captureTick,
            ManualResetEventSlim stopEvent)
        {
            bool timerActive = false;
            try
            {
                try
                {
                    timeBeginPeriod(1);
                    timerActive = true;
                }
                catch
                {
                }

                long nextDeadlineTicks = Stopwatch.GetTimestamp();

                while (_running)
                {
                    bool oversample = wantOversample != null && wantOversample();
                    int effectiveHz = GetEffectiveHz(baseTargetHz, oversample, getMonotonicMs());
                    _lastEffectiveHz = effectiveHz;

                    double periodTicksDouble = Stopwatch.Frequency / (double)effectiveHz;
                    long periodTicks = Math.Max(1L, (long)Math.Round(periodTicksDouble));

                    captureTick();

                    nextDeadlineTicks += periodTicks;
                    long nowTicks = Stopwatch.GetTimestamp();
                    if (nowTicks > nextDeadlineTicks + periodTicks * 2)
                    {
                        nextDeadlineTicks = nowTicks;
                    }

                    while (_running)
                    {
                        nowTicks = Stopwatch.GetTimestamp();
                        long remTicks = nextDeadlineTicks - nowTicks;
                        if (remTicks <= 0) break;
                        // Snap deadline immediately when waking from low-Hz menu/backoff to full capture rate
                        if (remTicks > periodTicks)
                        {
                            nextDeadlineTicks = nowTicks + periodTicks;
                            remTicks = periodTicks;
                        }

                        double remMs = (remTicks * 1000.0) / Stopwatch.Frequency;
                        if (remMs > 2.0)
                        {
                            int sleepMs = (int)(remMs - 1.5);
                            if (sleepMs < 1) sleepMs = 1;
                            if (stopEvent != null)
                            {
                                try
                                {
                                    if (stopEvent.Wait(sleepMs)) return;
                                }
                                catch (ObjectDisposedException)
                                {
                                    return;
                                }
                            }
                            else
                            {
                                Thread.Sleep(sleepMs);
                            }
                        }
                        else
                        {
                            Thread.SpinWait(20);
                        }
                    }
                }
            }
            finally
            {
                if (timerActive)
                {
                    try { timeEndPeriod(1); } catch { }
                }
            }
        }

        public static int ClampTargetHz(int baseTargetHz)
        {
            if (baseTargetHz < 1) return 30;
            if (baseTargetHz > 60) return 60;
            return baseTargetHz;
        }

        // Legacy 5-arg overload preserved for v0.6.5 tests & callers.
        public static int ComputeEffectiveCaptureHz(
            int baseTargetHz,
            bool wantOversample,
            bool inMenuOrLoading,
            bool locomotionNoneInGame,
            int consecutiveEmptyOcrCount)
        {
            baseTargetHz = ClampTargetHz(baseTargetHz);
            if (inMenuOrLoading) return Math.Min(baseTargetHz, MenuThrottleHz);
            if (consecutiveEmptyOcrCount >= 3) return Math.Min(baseTargetHz, EmptyBackoffHz);
            if (locomotionNoneInGame && consecutiveEmptyOcrCount >= 1) return Math.Min(baseTargetHz, EmptyBackoffHz);
            return wantOversample ? Math.Min(60, baseTargetHz * 2) : baseTargetHz;
        }

        // v0.7.0 adaptive 2 / 4 / 10 / 20 / 30+ Hz cadence selector.
        public static int ComputeEffectiveCaptureHz(
            int baseTargetHz,
            bool wantOversample,
            bool inMenuOrLoading,
            bool locomotionNoneInGame,
            int consecutiveEmptyOcrCount,
            bool grpcConnected,
            string masterMode,
            string gameMode,
            double? gCurrent,
            double? speedMps,
            double? msSinceLastCombat)
        {
            return ComputeEffectiveCaptureHz(
                baseTargetHz, wantOversample, inMenuOrLoading, locomotionNoneInGame, consecutiveEmptyOcrCount,
                grpcConnected, masterMode, gameMode, gCurrent, speedMps, msSinceLastCombat, null);
        }

        public static int ComputeEffectiveCaptureHz(
            int baseTargetHz,
            bool wantOversample,
            bool inMenuOrLoading,
            bool locomotionNoneInGame,
            int consecutiveEmptyOcrCount,
            bool grpcConnected,
            string masterMode,
            string gameMode,
            double? gCurrent,
            double? speedMps,
            double? msSinceLastCombat,
            string qtState)
        {
            baseTargetHz = ClampTargetHz(baseTargetHz);
            if (inMenuOrLoading) return Math.Min(baseTargetHz, MenuThrottleHz);
            if (consecutiveEmptyOcrCount >= 3) return Math.Min(baseTargetHz, EmptyBackoffHz);
            if (locomotionNoneInGame && consecutiveEmptyOcrCount >= 1) return Math.Min(baseTargetHz, EmptyBackoffHz);
            if (wantOversample) return Math.Min(60, baseTargetHz * 2);

            bool hasValidG = gCurrent.HasValue && !double.IsNaN(gCurrent.Value) && !double.IsInfinity(gCurrent.Value);
            bool hasValidSpd = speedMps.HasValue && !double.IsNaN(speedMps.Value) && !double.IsInfinity(speedMps.Value);
            bool isNavOrQt = IsNavOrQtMasterMode(masterMode) || IsQuantumActiveState(qtState);
            bool burst = !grpcConnected ||
                         IsScmMasterMode(masterMode) ||
                         IsHighTempoGameMode(gameMode) ||
                         (hasValidG && gCurrent.Value >= BurstGThreshold) ||
                         (!isNavOrQt && hasValidSpd && speedMps.Value > BurstSpeedThresholdMps) ||
                         (msSinceLastCombat.HasValue && msSinceLastCombat.Value >= 0.0 && msSinceLastCombat.Value < BurstCombatWindowMs);

            if (burst)
            {
                return baseTargetHz;
            }
            return isNavOrQt ? Math.Min(baseTargetHz, NavQtCruiseHz) : Math.Min(baseTargetHz, GrpcCruiseHz);
        }

        public static bool IsQuantumActiveState(string qtState)
        {
            if (string.IsNullOrEmpty(qtState)) return false;
            return qtState.IndexOf("TRAVELING", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   qtState.IndexOf("SPOOLING", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   qtState.IndexOf("ALIGNING", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   qtState.IndexOf("CALIBRAT", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsNavOrQtMasterMode(string masterMode)
        {
            if (string.IsNullOrEmpty(masterMode)) return false;
            return masterMode.IndexOf("NAV", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   masterMode.IndexOf("QUANTUM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   masterMode.IndexOf("QT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   masterMode.IndexOf("FLT", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsScmMasterMode(string masterMode)
        {
            return !string.IsNullOrEmpty(masterMode) &&
                   masterMode.IndexOf("SCM", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsHighTempoGameMode(string gameMode)
        {
            if (string.IsNullOrEmpty(gameMode)) return false;
            return gameMode.IndexOf("Race", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gameMode.IndexOf("Elimination", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gameMode.IndexOf("BattleRoyale", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gameMode.IndexOf("SquadronBattle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gameMode.IndexOf("FreeFlight", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gameMode.IndexOf("GunRush", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gameMode.IndexOf("GunGame", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gameMode.IndexOf("FPS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gameMode.IndexOf("StarMarine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gameMode.IndexOf("Swarm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gameMode.IndexOf("Control", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gameMode.IndexOf("TankRoyale", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsMenuOrFrontendState(string gameState, string gameMode, bool menuOpen)
        {
            if (menuOpen) return true;
            if (!string.IsNullOrEmpty(gameState))
            {
                if (gameState.IndexOf("MAIN_MENU", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    gameState.IndexOf("FRONT_END", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    gameState.IndexOf("FRONTEND", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    gameState.IndexOf("LOADING", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            if (!string.IsNullOrEmpty(gameMode) &&
                gameMode.IndexOf("Frontend", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            return false;
        }

        public static bool IsTransitionRecalibrateEvent(string eventName)
        {
            if (string.IsNullOrEmpty(eventName)) return false;
            return eventName.IndexOf("RESPAWN", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   eventName.IndexOf("ENTER_SEAT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   eventName.IndexOf("LEAVE_SEAT", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}

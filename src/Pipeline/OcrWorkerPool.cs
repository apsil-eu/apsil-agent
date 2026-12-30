using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Threading;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;

namespace Apsil.Agent.Pipeline
{
    public sealed class OcrWorkResult
    {
        public long CaptureIndex;
        public DateTime CapturedAtUtc;
        public double MonotonicMs;
        public DisplayInfoSnapshot Snapshot;
        public double LatencyMs;
        public Bitmap DebugBitmap;
        public bool WinRtFallbackOccurred;
    }

    public sealed class OcrWorkerPoolOptions
    {
        public int WorkerCount = 1;
        public int TargetHz = 30;
        public bool IsSlowEngine;
        public IOcrEngine OcrEngine;
        public Func<double, bool> CanCaptureDebugBitmap;
        public Action<OcrWorkResult> OnFrameCompleted;
        public Action<string> OnFrameDropped;
    }

    public sealed class OcrWorkerPool
    {
        public const int MaxOcrQueueDepth = 4;
        public const int SingleWorkerQueueDepth = 3;
        public const double DuplicatePixelTimeoutMs = 400.0;
        private const int RescueDropWindowMs = 3000;
        private const int RescueDropThreshold = 3;
        private const int LatencyRingSize = 20;
        private const int RescueMinLatencySamples = 15;

        private readonly object _queueLock = new object();
        private readonly object _dupLock = new object();
        private readonly object _elasticLock = new object();
        private readonly Queue<CapturedFrame> _ocrQueue = new Queue<CapturedFrame>(MaxOcrQueueDepth);
        private readonly Queue<long> _recentDropTicks = new Queue<long>(8);
        private readonly double[] _latencyRing = new double[LatencyRingSize];
        private int _latencyIdx;
        private int _latencyCount;
        private double _latencySum;
        private Thread[] _workerThreads;
        private Thread _rescueThread;
        private OcrWorkerPoolOptions _activeOptions;
        private int _targetHz = 30;
        private int _activeWorkerCount;
        private volatile bool _rescueWorkerActive;
        private volatile bool _running;
        private Action<string> _onFrameDropped;
        private long _ocrErrors;
        private long _ocrQueueDrops;
        private long _ocrEmptyDrops;
        private long _ocrStoppedDrops;
        private long _duplicateFrameSkips;

        private bool _hasLastHash;
        private ulong _lastHash;
        private int _lastW;
        private int _lastH;
        private double _lastDecodedMonoMs;
        private long _lastCaptureIndex;
        private DisplayInfoSnapshot _lastTemplateSnap;

        public long OcrErrors
        {
            get { return Interlocked.Read(ref _ocrErrors); }
        }

        public long OcrQueueDrops
        {
            get { return Interlocked.Read(ref _ocrQueueDrops); }
        }

        public long OcrEmptyDrops
        {
            get { return Interlocked.Read(ref _ocrEmptyDrops); }
        }

        public long OcrStoppedDrops
        {
            get { return Interlocked.Read(ref _ocrStoppedDrops); }
        }

        public long OcrDroppedFrames
        {
            get { return Interlocked.Read(ref _ocrQueueDrops) + Interlocked.Read(ref _ocrEmptyDrops) + Interlocked.Read(ref _ocrStoppedDrops); }
        }

        public long DuplicateFrameSkips
        {
            get { return Interlocked.Read(ref _duplicateFrameSkips); }
        }

        public int QueueCount
        {
            get { lock (_queueLock) { return _ocrQueue.Count; } }
        }

        public int ActiveWorkerCount
        {
            get { return Volatile.Read(ref _activeWorkerCount); }
        }

        public bool RescueWorkerActive
        {
            get { return _rescueWorkerActive; }
        }

        public void ResetCounters()
        {
            Interlocked.Exchange(ref _ocrErrors, 0);
            Interlocked.Exchange(ref _ocrQueueDrops, 0);
            Interlocked.Exchange(ref _ocrEmptyDrops, 0);
            Interlocked.Exchange(ref _ocrStoppedDrops, 0);
            Interlocked.Exchange(ref _duplicateFrameSkips, 0);
            lock (_elasticLock)
            {
                _recentDropTicks.Clear();
                Array.Clear(_latencyRing, 0, _latencyRing.Length);
                _latencyIdx = 0;
                _latencyCount = 0;
                _latencySum = 0.0;
            }
            lock (_dupLock)
            {
                _hasLastHash = false;
                _lastHash = 0UL;
                _lastW = 0;
                _lastH = 0;
                _lastDecodedMonoMs = 0.0;
                _lastCaptureIndex = 0;
                _lastTemplateSnap = null;
            }
        }

        public void Start(OcrWorkerPoolOptions options)
        {
            if (options == null) throw new ArgumentNullException("options");
            if (options.OcrEngine == null) throw new ArgumentNullException("options.OcrEngine");

            ClearQueue();
            _onFrameDropped = options.OnFrameDropped;
            _activeOptions = options;
            _targetHz = options.TargetHz >= 1 ? Math.Min(60, options.TargetHz) : 30;
            _rescueWorkerActive = false;
            _rescueThread = null;
            _running = true;

            int workerCount = options.WorkerCount;
            if (workerCount < 1) workerCount = 1;
            if (workerCount > 4) workerCount = 4;
            if (options.IsSlowEngine && workerCount < 2) workerCount = 2;

            Volatile.Write(ref _activeWorkerCount, workerCount);
            _workerThreads = new Thread[workerCount];
            for (int i = 0; i < workerCount; i++)
            {
                int workerId = i;
                Thread wt = new Thread(delegate() { WorkerLoop(workerId, options); });
                wt.IsBackground = true;
                wt.Name = "OcrWorker-" + workerId.ToString(CultureInfo.InvariantCulture);
                _workerThreads[i] = wt;
                wt.Start();
            }
        }

        internal static double ComputeRescueLatencyThresholdMs(int targetHz)
        {
            int hz = targetHz >= 1 ? targetHz : 30;
            return Math.Max(22.0, 0.85 * (1000.0 / hz));
        }

        private void TrySpawnRescueWorker(string triggerReason)
        {
            Thread toStart = null;
            lock (_queueLock)
            {
                if (!_running || _rescueWorkerActive || Volatile.Read(ref _activeWorkerCount) >= 2 || _activeOptions == null)
                    return;
                _rescueWorkerActive = true;
                Volatile.Write(ref _activeWorkerCount, 2);
                OcrWorkerPoolOptions opts = _activeOptions;
                toStart = new Thread(delegate() { WorkerLoop(1, opts); });
                toStart.IsBackground = true;
                toStart.Name = "OcrWorker-Rescue";
                _rescueThread = toStart;
            }
            if (toStart != null)
            {
                try { toStart.Start(); }
                catch
                {
                    lock (_queueLock)
                    {
                        _rescueThread = null;
                        _rescueWorkerActive = false;
                        if (_workerThreads != null) Volatile.Write(ref _activeWorkerCount, _workerThreads.Length);
                    }
                }
            }
        }

        private void RecordQueueDropForRescue()
        {
            bool shouldSpawn = false;
            long now = Environment.TickCount64;
            lock (_elasticLock)
            {
                _recentDropTicks.Enqueue(now);
                while (_recentDropTicks.Count > 0 && (now - _recentDropTicks.Peek()) > RescueDropWindowMs)
                    _recentDropTicks.Dequeue();
                if (_recentDropTicks.Count >= RescueDropThreshold)
                    shouldSpawn = true;
            }
            if (shouldSpawn) TrySpawnRescueWorker("drops");
        }

        private void RecordDecodedLatencyForRescue(double latencyMs)
        {
            bool shouldSpawn = false;
            lock (_elasticLock)
            {
                if (_latencyCount == LatencyRingSize)
                    _latencySum -= _latencyRing[_latencyIdx];
                else
                    _latencyCount++;
                _latencyRing[_latencyIdx] = latencyMs;
                _latencySum += latencyMs;
                _latencyIdx = (_latencyIdx + 1) % LatencyRingSize;
                if (_latencyCount >= RescueMinLatencySamples)
                {
                    double avg = _latencySum / _latencyCount;
                    if (avg > ComputeRescueLatencyThresholdMs(_targetHz))
                        shouldSpawn = true;
                }
            }
            if (shouldSpawn) TrySpawnRescueWorker("latency");
        }

        public void Enqueue(CapturedFrame frame)
        {
            if (frame == null) return;
            int evictedCount = 0;
            bool stoppedDrop = false;
            lock (_queueLock)
            {
                if (!_running)
                {
                    frame.Dispose();
                    stoppedDrop = true;
                }
                else
                {
                    int effectiveCap = (Volatile.Read(ref _activeWorkerCount) <= 1) ? SingleWorkerQueueDepth : MaxOcrQueueDepth;
                    while (_ocrQueue.Count >= effectiveCap)
                    {
                        CapturedFrame evicted = _ocrQueue.Dequeue();
                        if (evicted != null)
                        {
                            evicted.Dispose();
                            evictedCount++;
                        }
                    }
                    _ocrQueue.Enqueue(frame);
                    Monitor.Pulse(_queueLock);
                }
            }

            if (stoppedDrop)
            {
                Interlocked.Increment(ref _ocrStoppedDrops);
                NotifyDropped("stopped");
            }
            else if (evictedCount > 0)
            {
                Interlocked.Add(ref _ocrQueueDrops, evictedCount);
                for (int i = 0; i < evictedCount; i++)
                {
                    RecordQueueDropForRescue();
                    NotifyDropped("queue_full");
                }
            }
        }

        private void NotifyDropped(string reason)
        {
            Action<string> cb = _onFrameDropped;
            if (cb != null)
            {
                try { cb(reason); } catch { }
            }
        }

        public void SignalStop()
        {
            _running = false;
            lock (_queueLock)
            {
                Monitor.PulseAll(_queueLock);
            }
        }

        public void Join(int timeoutMs)
        {
            Thread[] workers;
            Thread rescue;
            lock (_queueLock)
            {
                workers = _workerThreads;
                _workerThreads = null;
                rescue = _rescueThread;
                _rescueThread = null;
                _rescueWorkerActive = false;
                Volatile.Write(ref _activeWorkerCount, 0);
            }
            if (workers != null)
            {
                for (int i = 0; i < workers.Length; i++)
                {
                    if (workers[i] != null && workers[i] != Thread.CurrentThread)
                    {
                        try { workers[i].Join(timeoutMs); } catch { }
                    }
                }
            }
            if (rescue != null && rescue != Thread.CurrentThread)
            {
                try { rescue.Join(timeoutMs); } catch { }
            }
            ClearQueue();
        }

        public void ClearQueue()
        {
            lock (_queueLock)
            {
                while (_ocrQueue.Count > 0)
                {
                    CapturedFrame f = _ocrQueue.Dequeue();
                    if (f != null)
                    {
                        f.Dispose();
                    }
                }
            }
        }

        private void WorkerLoop(int workerId, OcrWorkerPoolOptions options)
        {
            IOcrEngine workerEngine = null;
            try
            {
                workerEngine = options.OcrEngine.CreateWorkerInstance();
                IAdaptiveOcrEngine workerAdaptive = workerEngine as IAdaptiveOcrEngine;
                Stopwatch ocrSw = new Stopwatch();

                while (true)
                {
                    CapturedFrame frame = DequeueNext();
                    if (frame == null)
                    {
                        return;
                    }

                    DisplayInfoSnapshot ocrSnap = null;
                    double latencyMs = 0.0;
                    Bitmap debugBitmap = null;
                    bool winRtFallbackOccurred = false;

                    try
                    {
                        if (frame.HasImage)
                        {
                            if (options.CanCaptureDebugBitmap != null && options.CanCaptureDebugBitmap(frame.MonotonicMs))
                            {
                                Bitmap dbgSrc = frame.Image;
                                if (dbgSrc != null)
                                {
                                    try { debugBitmap = (Bitmap)dbgSrc.Clone(); }
                                    catch { debugBitmap = null; }
                                }
                            }

                            long winRtBefore = workerAdaptive != null ? workerAdaptive.WinRtFallbacks : 0;
                            ocrSw.Restart();
                            bool skippedDuplicate = false;
                            ulong roiHash = 0UL;
                            bool hasHash = frame.BgraBuffer != null && frame.Width > 0 && frame.Height > 0;
                            if (hasHash)
                            {
                                roiHash = RoiPixelHasher.ComputeHash64(frame.BgraBuffer, frame.Width, frame.Height);
                                lock (_dupLock)
                                {
                                    if (_hasLastHash &&
                                        roiHash == _lastHash &&
                                        frame.Width == _lastW &&
                                        frame.Height == _lastH &&
                                        frame.MonotonicMs >= _lastDecodedMonoMs &&
                                        (frame.MonotonicMs - _lastDecodedMonoMs) < DuplicatePixelTimeoutMs &&
                                        _lastTemplateSnap != null &&
                                        _lastTemplateSnap.HasUsableData)
                                    {
                                        ocrSnap = _lastTemplateSnap.CloneSnapshot(true);
                                        skippedDuplicate = true;
                                    }
                                }
                            }

                            if (skippedDuplicate)
                            {
                                ocrSw.Stop();
                                latencyMs = ocrSw.Elapsed.TotalMilliseconds;
                                ocrSnap.OcrLatencyMs = latencyMs;
                                Interlocked.Increment(ref _duplicateFrameSkips);
                            }
                            else
                            {
                                ocrSnap = RecognizeSingleFrame(workerEngine, workerAdaptive, frame);
                                ocrSw.Stop();
                                latencyMs = ocrSw.Elapsed.TotalMilliseconds;
                                RecordDecodedLatencyForRescue(latencyMs);
                                winRtFallbackOccurred = workerAdaptive != null && workerAdaptive.WinRtFallbacks > winRtBefore;
                                if (ocrSnap == null) ocrSnap = new DisplayInfoSnapshot();
                                ocrSnap.OcrLatencyMs = latencyMs;

                                if (hasHash && ocrSnap != null && ocrSnap.HasUsableData)
                                {
                                    lock (_dupLock)
                                    {
                                        if (frame.CaptureIndex >= _lastCaptureIndex)
                                        {
                                            _hasLastHash = true;
                                            _lastHash = roiHash;
                                            _lastW = frame.Width;
                                            _lastH = frame.Height;
                                            _lastDecodedMonoMs = frame.MonotonicMs;
                                            _lastCaptureIndex = frame.CaptureIndex;
                                            _lastTemplateSnap = ocrSnap.CloneSnapshot(false);
                                        }
                                    }
                                }
                            }
                        }
                        else
                        {
                            Interlocked.Increment(ref _ocrEmptyDrops);
                            NotifyDropped("empty_frame");
                            ocrSnap = new DisplayInfoSnapshot();
                            ocrSnap.OcrLatencyMs = 0.0;
                        }
                    }
                    catch
                    {
                        Interlocked.Increment(ref _ocrErrors);
                        ocrSw.Stop();
                        latencyMs = ocrSw.Elapsed.TotalMilliseconds;
                        ocrSnap = new DisplayInfoSnapshot();
                        ocrSnap.OcrLatencyMs = latencyMs;
                    }
                    finally
                    {
                        frame.Dispose();
                    }

                    if (options.OnFrameCompleted != null)
                    {
                        OcrWorkResult result = new OcrWorkResult();
                        result.CaptureIndex = frame.CaptureIndex;
                        result.CapturedAtUtc = frame.CapturedAtUtc;
                        result.MonotonicMs = frame.MonotonicMs;
                        result.Snapshot = ocrSnap;
                        result.LatencyMs = latencyMs;
                        result.DebugBitmap = debugBitmap;
                        result.WinRtFallbackOccurred = winRtFallbackOccurred;
                        options.OnFrameCompleted(result);
                        debugBitmap = null;
                    }
                    else if (debugBitmap != null)
                    {
                        try { debugBitmap.Dispose(); } catch { }
                        debugBitmap = null;
                    }
                }
            }
            finally
            {
                if (workerEngine != null)
                {
                    try { workerEngine.Dispose(); } catch { }
                }
            }
        }

        private CapturedFrame DequeueNext()
        {
            lock (_queueLock)
            {
                while (_ocrQueue.Count == 0 && _running)
                {
                    Monitor.Wait(_queueLock, 100);
                }
                if (!_running && _ocrQueue.Count == 0)
                {
                    return null;
                }
                if (_ocrQueue.Count > 0)
                {
                    return _ocrQueue.Dequeue();
                }
                return null;
            }
        }

        private static DisplayInfoSnapshot RecognizeSingleFrame(
            IOcrEngine workerEngine,
            IAdaptiveOcrEngine workerAdaptive,
            CapturedFrame frame)
        {
            if (workerAdaptive != null && frame.BgraBuffer != null)
            {
                CapturedFrame frameRef = frame;
                return workerAdaptive.RecognizeSnapshot(
                    frame.BgraBuffer,
                    frame.Width,
                    frame.Height,
                    delegate() { return frameRef.Image; });
            }
            IList<string> lines = workerEngine.RecognizeLines(frame.Image);
            return DisplayInfoParser.ParseLines(lines);
        }
    }
}

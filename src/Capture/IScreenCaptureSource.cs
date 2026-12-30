using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;

namespace Apsil.Agent.Capture
{
    public sealed class CapturedFrame : IDisposable
    {
        private readonly object _imgLock = new object();
        private Bitmap _image;
        private byte[] _bgraBuffer;
        private Action<byte[]> _returnBuffer;
        private int _disposed;

        public long CaptureIndex { get; private set; }
        public DateTime CapturedAtUtc { get; private set; }
        public double MonotonicMs { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }

        public byte[] BgraBuffer
        {
            get { return _bgraBuffer; }
        }

        public bool HasImage
        {
            get { return (_bgraBuffer != null && Width > 0 && Height > 0) || _image != null; }
        }

        public Bitmap Image
        {
            get
            {
                if (_image != null) return _image;
                byte[] buf = _bgraBuffer;
                if (buf == null || Width <= 0 || Height <= 0) return null;
                lock (_imgLock)
                {
                    if (_image == null && _bgraBuffer != null && Width > 0 && Height > 0)
                    {
                        _image = BgraBitmapUtil.CreateBitmapFromBgra(_bgraBuffer, Width, Height);
                    }
                    return _image;
                }
            }
        }

        public CapturedFrame(long captureIndex, DateTime capturedAtUtc, double monotonicMs, Bitmap image)
        {
            CaptureIndex = captureIndex;
            CapturedAtUtc = capturedAtUtc;
            MonotonicMs = monotonicMs;
            _image = image;
            if (image != null)
            {
                Width = image.Width;
                Height = image.Height;
            }
        }

        public CapturedFrame(
            long captureIndex,
            DateTime capturedAtUtc,
            double monotonicMs,
            byte[] bgraBuffer,
            int width,
            int height,
            Action<byte[]> returnBuffer)
        {
            CaptureIndex = captureIndex;
            CapturedAtUtc = capturedAtUtc;
            MonotonicMs = monotonicMs;
            _bgraBuffer = bgraBuffer;
            Width = width;
            Height = height;
            _returnBuffer = returnBuffer;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }
            Bitmap bmp;
            byte[] buf;
            Action<byte[]> ret;
            lock (_imgLock)
            {
                bmp = _image;
                _image = null;
                buf = _bgraBuffer;
                _bgraBuffer = null;
                ret = _returnBuffer;
                _returnBuffer = null;
            }
            if (bmp != null)
            {
                try { bmp.Dispose(); } catch { }
            }
            if (buf != null && ret != null)
            {
                try { ret(buf); } catch { }
            }
        }
    }

    public interface IScreenCaptureSource : IDisposable
    {
        CapturedFrame CaptureRegion(CaptureRegionConfig region, long captureIndex, double monotonicMs);
    }

    internal sealed class FrameBufferPool
    {
        private readonly object _lock = new object();
        private readonly Stack<byte[]> _pool;
        private readonly int _maxCount;
        private int _byteLen;
        private volatile bool _disposed;

        public FrameBufferPool(int maxCount)
        {
            _maxCount = maxCount > 0 ? maxCount : 8;
            _pool = new Stack<byte[]>(_maxCount);
        }

        public byte[] Rent(int totalBytes)
        {
            lock (_lock)
            {
                if (_byteLen != totalBytes)
                {
                    _pool.Clear();
                    _byteLen = totalBytes;
                }
                if (_pool.Count > 0)
                {
                    return _pool.Pop();
                }
            }
            return new byte[totalBytes];
        }

        public void Return(byte[] buf)
        {
            if (buf == null || _disposed) return;
            lock (_lock)
            {
                if (!_disposed && buf.Length == _byteLen && _pool.Count < _maxCount)
                {
                    _pool.Push(buf);
                }
            }
        }

        public void Clear()
        {
            _disposed = true;
            lock (_lock)
            {
                _pool.Clear();
                _byteLen = 0;
            }
        }
    }

    public static class Win32DpiHelper
    {
        public static void EnsureDpiAwareness()
        {
            DpiAwarenessHelper.EnsurePerMonitorV2();
        }
    }

    public static class ScreenCaptureFactory
    {
        public static IScreenCaptureSource Create(string backend)
        {
            string normalized = CaptureConfig.NormalizeBackend(backend);
            if (string.Equals(normalized, "Gdi", StringComparison.OrdinalIgnoreCase))
            {
                return new GdiRegionCaptureSource();
            }
            return new WgcWindowCaptureSource();
        }
    }
}

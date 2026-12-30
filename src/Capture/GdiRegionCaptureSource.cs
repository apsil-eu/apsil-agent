using System;
using System.Runtime.InteropServices;
using Apsil.Agent.Common;

namespace Apsil.Agent.Capture
{
    public sealed class GdiRegionCaptureSource : IScreenCaptureSource
    {
        private const int SRCCOPY = 0x00CC0020;
        private const uint DIB_RGB_COLORS = 0u;
        private const uint BI_RGB = 0u;

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        private readonly object _poolLock = new object();
        private readonly FrameBufferPool _bufPool = new FrameBufferPool(8);
        private IntPtr _memDc;
        private IntPtr _hDib;
        private IntPtr _oldObj;
        private IntPtr _dibBits;
        private int _pooledWidth;
        private int _pooledHeight;
        private volatile bool _disposed;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateDIBSection(
            IntPtr hdc,
            ref BITMAPINFO pbmi,
            uint usage,
            out IntPtr ppvBits,
            IntPtr hSection,
            uint offset);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool BitBlt(
            IntPtr hdcDest,
            int nXDest,
            int nYDest,
            int nWidth,
            int nHeight,
            IntPtr hdcSrc,
            int nXSrc,
            int nYSrc,
            int dwRop);

        public GdiRegionCaptureSource()
        {
            Win32DpiHelper.EnsureDpiAwareness();
        }

        public CapturedFrame CaptureRegion(CaptureRegionConfig region, long captureIndex, double monotonicMs)
        {
            if (_disposed) throw new ObjectDisposedException("GdiRegionCaptureSource");
            if (region == null) throw new ArgumentNullException("region");

            int width = region.Width >= 1 ? region.Width : 64;
            int height = region.Height >= 1 ? region.Height : 64;
            int srcX = region.X;
            int srcY = region.Y;

            lock (_poolLock)
            {
                if (_disposed) throw new ObjectDisposedException("GdiRegionCaptureSource");

                IntPtr screenDc = IntPtr.Zero;
                try
                {
                    screenDc = GetDC(IntPtr.Zero);
                    if (screenDc == IntPtr.Zero)
                    {
                        throw new InvalidOperationException("GetDC(IntPtr.Zero) failed.");
                    }

                    EnsurePoolLocked(screenDc, width, height);

                    // SRCCOPY only: avoids DWM layered-window sync and accidental capture of overlaid windows.
                    if (!BitBlt(_memDc, 0, 0, width, height, screenDc, srcX, srcY, SRCCOPY))
                    {
                        throw new InvalidOperationException("BitBlt failed.");
                    }

                    int totalBytes = width * height * 4;
                    byte[] frameBytes = _bufPool.Rent(totalBytes);
                    Marshal.Copy(_dibBits, frameBytes, 0, totalBytes);

                    return new CapturedFrame(captureIndex, DateTime.UtcNow, monotonicMs, frameBytes, width, height, _bufPool.Return);
                }
                finally
                {
                    if (screenDc != IntPtr.Zero)
                    {
                        try { ReleaseDC(IntPtr.Zero, screenDc); } catch { }
                    }
                }
            }
        }

        private void EnsurePoolLocked(IntPtr screenDc, int width, int height)
        {
            if (_memDc != IntPtr.Zero && _hDib != IntPtr.Zero && _dibBits != IntPtr.Zero &&
                _pooledWidth == width && _pooledHeight == height)
            {
                return;
            }

            ReleasePoolLocked();

            _memDc = CreateCompatibleDC(screenDc);
            if (_memDc == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateCompatibleDC failed.");
            }

            BITMAPINFO bmi = new BITMAPINFO();
            bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.bmiHeader.biWidth = width;
            bmi.bmiHeader.biHeight = -height; // top-down DIB
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = BI_RGB;
            bmi.bmiHeader.biSizeImage = (uint)(width * height * 4);

            IntPtr bits;
            _hDib = CreateDIBSection(screenDc, ref bmi, DIB_RGB_COLORS, out bits, IntPtr.Zero, 0u);
            if (_hDib == IntPtr.Zero || bits == IntPtr.Zero)
            {
                ReleasePoolLocked();
                throw new InvalidOperationException("CreateDIBSection failed.");
            }

            _oldObj = SelectObject(_memDc, _hDib);
            if (_oldObj == IntPtr.Zero)
            {
                ReleasePoolLocked();
                throw new InvalidOperationException("SelectObject failed.");
            }

            _dibBits = bits;
            _pooledWidth = width;
            _pooledHeight = height;
        }

        private void ReleasePoolLocked()
        {
            if (_oldObj != IntPtr.Zero && _memDc != IntPtr.Zero)
            {
                try { SelectObject(_memDc, _oldObj); } catch { }
                _oldObj = IntPtr.Zero;
            }
            if (_hDib != IntPtr.Zero)
            {
                try { DeleteObject(_hDib); } catch { }
                _hDib = IntPtr.Zero;
            }
            if (_memDc != IntPtr.Zero)
            {
                try { DeleteDC(_memDc); } catch { }
                _memDc = IntPtr.Zero;
            }
            _dibBits = IntPtr.Zero;
            _pooledWidth = 0;
            _pooledHeight = 0;
        }

        public void Dispose()
        {
            _disposed = true;
            lock (_poolLock)
            {
                ReleasePoolLocked();
            }
            _bufPool.Clear();
        }
    }
}

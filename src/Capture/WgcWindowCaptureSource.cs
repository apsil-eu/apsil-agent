using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Apsil.Agent.Common;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Apsil.Agent.Capture
{
    public sealed class WgcWindowCaptureSource : IScreenCaptureSource
    {
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const int D3D_DRIVER_TYPE_HARDWARE = 1;
        private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20u;
        private const uint D3D11_SDK_VERSION = 7u;
        private const uint DXGI_FORMAT_B8G8R8A8_UNORM = 87u;
        private const uint D3D11_USAGE_STAGING = 3u;
        private const uint D3D11_CPU_ACCESS_READ = 0x20000u;
        private const uint D3D11_MAP_READ = 1u;
        private const long RetryCooldownMs = 2000L;

        private const int VTBL_ID3D11DEVICE_CREATE_TEXTURE2D = 5;
        private const int VTBL_ID3D11TEXTURE2D_GET_DESC = 10;
        private const int VTBL_ID3D11CONTEXT_MAP = 14;
        private const int VTBL_ID3D11CONTEXT_UNMAP = 15;
        private const int VTBL_ID3D11CONTEXT_COPY_SUBRESOURCE_REGION = 46;

        private static readonly Guid IidGraphicsCaptureItem = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        private static readonly Guid IidDxgiDevice = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
        private static readonly Guid IidD3d11Texture2D = new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
        private static readonly bool WgcBorderControlSupported = CheckWgcBorderControlSupported();
        private static readonly PropertyInfo IsBorderRequiredProp = typeof(GraphicsCaptureSession).GetProperty("IsBorderRequired");
        private static readonly PropertyInfo IsCursorCaptureEnabledProp = typeof(GraphicsCaptureSession).GetProperty("IsCursorCaptureEnabled");

        [ComImport]
        [System.Runtime.InteropServices.Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IGraphicsCaptureItemInterop
        {
            [PreserveSig]
            int CreateForWindow(IntPtr window, [In] ref Guid iid, out IntPtr result);
            [PreserveSig]
            int CreateForMonitor(IntPtr monitor, [In] ref Guid iid, out IntPtr result);
        }

        [ComImport]
        [System.Runtime.InteropServices.Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDirect3DDxgiInterfaceAccess
        {
            [PreserveSig]
            int GetInterface([In] ref Guid iid, out IntPtr result);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3D11_TEXTURE2D_DESC
        {
            public uint Width, Height, MipLevels, ArraySize, Format;
            public uint SampleCount, SampleQuality, Usage, BindFlags, CpuAccessFlags, MiscFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3D11_MAPPED_SUBRESOURCE { public IntPtr pData; public uint RowPitch, DepthPitch; }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3D11_BOX { public uint Left, Top, Front, Right, Bottom, Back; }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateTexture2DDelegate(IntPtr pDevice, ref D3D11_TEXTURE2D_DESC pDesc, IntPtr pInitialData, out IntPtr ppTexture2D);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void GetTexture2DDescDelegate(IntPtr pTexture, out D3D11_TEXTURE2D_DESC pDesc);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MapDelegate(IntPtr pContext, IntPtr pResource, uint subresource, uint mapType, uint mapFlags, out D3D11_MAPPED_SUBRESOURCE pMappedResource);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void UnmapDelegate(IntPtr pContext, IntPtr pResource, uint subresource);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void CopySubresourceRegionDelegate(
            IntPtr pContext, IntPtr pDst, uint dstSub, uint dstX, uint dstY, uint dstZ,
            IntPtr pSrc, uint srcSub, ref D3D11_BOX pSrcBox);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hWnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("d3d11.dll", CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
        private static extern int D3D11CreateDevice(
            IntPtr pAdapter, int driverType, IntPtr software, uint flags, IntPtr pFeatureLevels,
            uint featureLevels, uint sdkVersion, out IntPtr ppDevice, out int pFeatureLevel, out IntPtr ppImmediateContext);

        [DllImport("d3d11.dll", EntryPoint = "CreateDirect3D11DeviceFromDXGISurface", CallingConvention = CallingConvention.StdCall, PreserveSig = true)]
        private static extern int CreateDirect3D11DeviceFromDXGISurface(IntPtr dxgiSurface, out IntPtr graphicsDevice);

        private const int MaxConsecutiveCaptureFailures = 3;
        private readonly object _lock = new object();
        private readonly GdiRegionCaptureSource _gdiFallback;
        private readonly FrameBufferPool _bufPool = new FrameBufferPool(8);

        private IntPtr _targetHwnd, _d3dDevicePtr, _d3dContextPtr, _stagingTexPtr;
        private int _stagingW, _stagingH, _lastRoiX, _lastRoiY;
        private int _consecutiveCaptureFailures;
        private bool _hasStagingData;
        private IDirect3DDevice _winrtDevice;
        private GraphicsCaptureItem _item;
        private Direct3D11CaptureFramePool _framePool;
        private GraphicsCaptureSession _session;
        private SizeInt32 _poolSize;
        private long _nextInitAttemptMs;
        private volatile bool _sessionClosed, _disposed;
        private volatile string _activeBackend = "Gdi";

        public string ActiveBackend { get { return _activeBackend; } }
        public static bool IsWgcSupported { get { return WgcBorderControlSupported; } }

        public WgcWindowCaptureSource()
        {
            Win32DpiHelper.EnsureDpiAwareness();
            _gdiFallback = new GdiRegionCaptureSource();
        }

        public CapturedFrame CaptureRegion(CaptureRegionConfig region, long captureIndex, double monotonicMs)
        {
            if (_disposed) throw new ObjectDisposedException("WgcWindowCaptureSource");
            if (region == null) throw new ArgumentNullException("region");

            if (WgcBorderControlSupported)
            {
                bool isGameMinimized;
                CapturedFrame wgcFrame = TryCaptureWithWgc(region, captureIndex, monotonicMs, out isGameMinimized);
                if (isGameMinimized)
                {
                    _activeBackend = "Wgc";
                    return new CapturedFrame(captureIndex, DateTime.UtcNow, monotonicMs, null);
                }
                if (wgcFrame != null)
                {
                    _activeBackend = "Wgc";
                    return wgcFrame;
                }

                // Prevent BitBlt desktop capture over Borderless Star Citizen when game is unfocused (Alt-Tab).
                IntPtr fgGameHwnd = FindGameWindow();
                if (fgGameHwnd != IntPtr.Zero && IsWindow(fgGameHwnd) && GetForegroundWindow() != fgGameHwnd)
                {
                    _activeBackend = "Wgc";
                    return new CapturedFrame(captureIndex, DateTime.UtcNow, monotonicMs, null);
                }
            }

            _activeBackend = "Gdi";
            return _gdiFallback.CaptureRegion(region, captureIndex, monotonicMs);
        }

        private CapturedFrame TryCaptureWithWgc(CaptureRegionConfig region, long captureIndex, double monotonicMs, out bool isGameMinimized)
        {
            isGameMinimized = false;
            lock (_lock)
            {
                if (_disposed) return null;

                IntPtr hwnd = FindGameWindow();
                if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
                {
                    ReleaseWgcLocked();
                    return null;
                }
                if (IsIconic(hwnd))
                {
                    ReleaseWgcLocked();
                    isGameMinimized = true;
                    return null;
                }

                if (_sessionClosed || _targetHwnd != hwnd || _framePool == null || _session == null)
                {
                    ReleaseWgcLocked();
                    if (Environment.TickCount64 < _nextInitAttemptMs) return null;
                    if (!InitializeWgcLocked(hwnd))
                    {
                        ReleaseWgcLocked();
                        _nextInitAttemptMs = Environment.TickCount64 + RetryCooldownMs;
                        return null;
                    }
                }

                try
                {
                    RECT bounds;
                    if (!TryGetWindowBounds(hwnd, out bounds))
                    {
                        RecordFailureOrResetLocked();
                        return null;
                    }

                    int width = region.Width >= 1 ? region.Width : 64;
                    int height = region.Height >= 1 ? region.Height : 64;
                    int roiX = region.X - bounds.Left;
                    int roiY = region.Y - bounds.Top;

                    // Drain to the latest available frame on the free-threaded pool.
                    Direct3D11CaptureFrame latest = null;
                    while (true)
                    {
                        Direct3D11CaptureFrame next = _framePool.TryGetNextFrame();
                        if (next == null) break;
                        if (latest != null) latest.Dispose();
                        latest = next;
                    }

                    if (latest != null)
                    {
                        using (latest)
                        {
                            SizeInt32 contentSize = latest.ContentSize;
                            if (contentSize.Width > 0 && contentSize.Height > 0 &&
                                (contentSize.Width != _poolSize.Width || contentSize.Height != _poolSize.Height))
                            {
                                _hasStagingData = false;
                                if (!TryRecreateFramePoolLocked(contentSize))
                                {
                                    return null;
                                }
                            }
                            if (!CopyFrameRoiToStagingLocked(latest, roiX, roiY, width, height))
                            {
                                RecordFailureOrResetLocked();
                                return null;
                            }
                        }
                    }
                    else if (!_hasStagingData || _stagingW != width || _stagingH != height ||
                             _lastRoiX != roiX || _lastRoiY != roiY)
                    {
                        return null;
                    }

                    CapturedFrame frame = ReadStagingToFrameLocked(captureIndex, monotonicMs, width, height);
                    if (frame != null) _consecutiveCaptureFailures = 0;
                    return frame;
                }
                catch
                {
                    ReleaseWgcLocked();
                    _nextInitAttemptMs = Environment.TickCount64 + RetryCooldownMs;
                    return null;
                }
            }
        }

        private bool InitializeWgcLocked(IntPtr hwnd)
        {
            IntPtr dxgiDevicePtr = IntPtr.Zero;
            IntPtr winrtDevicePtr = IntPtr.Zero;
            IntPtr itemPtr = IntPtr.Zero;
            try
            {
                int featureLevel;
                int hr = D3D11CreateDevice(
                    IntPtr.Zero, D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    IntPtr.Zero, 0u, D3D11_SDK_VERSION, out _d3dDevicePtr, out featureLevel, out _d3dContextPtr);
                if (hr < 0 || _d3dDevicePtr == IntPtr.Zero || _d3dContextPtr == IntPtr.Zero) return false;

                Guid dxgiGuid = IidDxgiDevice;
                hr = Marshal.QueryInterface(_d3dDevicePtr, in dxgiGuid, out dxgiDevicePtr);
                if (hr < 0 || dxgiDevicePtr == IntPtr.Zero) return false;

                hr = CreateDirect3D11DeviceFromDXGISurface(dxgiDevicePtr, out winrtDevicePtr);
                if (hr < 0 || winrtDevicePtr == IntPtr.Zero) return false;

                _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(winrtDevicePtr);
                if (_winrtDevice == null) return false;

                IGraphicsCaptureItemInterop interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
                Guid itemGuid = IidGraphicsCaptureItem;
                hr = interop.CreateForWindow(hwnd, ref itemGuid, out itemPtr);
                if (hr < 0 || itemPtr == IntPtr.Zero) return false;

                _item = GraphicsCaptureItem.FromAbi(itemPtr);
                if (_item == null || _item.Size.Width <= 0 || _item.Size.Height <= 0) return false;

                _sessionClosed = false;
                _item.Closed += OnCaptureItemClosed;
                _poolSize = _item.Size;
                _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                    _winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
                _session = _framePool.CreateCaptureSession(_item);

                TrySetBoolProperty(_session, IsBorderRequiredProp, false);
                TrySetBoolProperty(_session, IsCursorCaptureEnabledProp, false);

                _session.StartCapture();
                _targetHwnd = hwnd;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (itemPtr != IntPtr.Zero) Marshal.Release(itemPtr);
                if (winrtDevicePtr != IntPtr.Zero) Marshal.Release(winrtDevicePtr);
                if (dxgiDevicePtr != IntPtr.Zero) Marshal.Release(dxgiDevicePtr);
            }
        }

        private bool CopyFrameRoiToStagingLocked(Direct3D11CaptureFrame frame, int roiX, int roiY, int width, int height)
        {
            if (frame.Surface == null) return false;
            IDirect3DDxgiInterfaceAccess access = frame.Surface.As<IDirect3DDxgiInterfaceAccess>();
            Guid texGuid = IidD3d11Texture2D;
            IntPtr srcTexPtr;
            if (access.GetInterface(ref texGuid, out srcTexPtr) < 0 || srcTexPtr == IntPtr.Zero) return false;

            try
            {
                GetTexture2DDescDelegate getDesc = GetVtblDelegate<GetTexture2DDescDelegate>(srcTexPtr, VTBL_ID3D11TEXTURE2D_GET_DESC);
                D3D11_TEXTURE2D_DESC srcDesc;
                getDesc(srcTexPtr, out srcDesc);

                int clampedX, clampedY;
                if (!TryClampRoiToSurface(roiX, roiY, width, height, (int)srcDesc.Width, (int)srcDesc.Height, out clampedX, out clampedY)) return false;
                if (!EnsureStagingTextureLocked(width, height)) return false;

                D3D11_BOX srcBox = new D3D11_BOX
                {
                    Left = (uint)clampedX,
                    Top = (uint)clampedY,
                    Front = 0u,
                    Right = (uint)(clampedX + width),
                    Bottom = (uint)(clampedY + height),
                    Back = 1u
                };

                CopySubresourceRegionDelegate copyRegion =
                    GetVtblDelegate<CopySubresourceRegionDelegate>(_d3dContextPtr, VTBL_ID3D11CONTEXT_COPY_SUBRESOURCE_REGION);
                copyRegion(_d3dContextPtr, _stagingTexPtr, 0u, 0u, 0u, 0u, srcTexPtr, 0u, ref srcBox);

                _lastRoiX = roiX;
                _lastRoiY = roiY;
                _hasStagingData = true;
                return true;
            }
            finally
            {
                Marshal.Release(srcTexPtr);
            }
        }

        private bool EnsureStagingTextureLocked(int width, int height)
        {
            if (_stagingTexPtr != IntPtr.Zero && _stagingW == width && _stagingH == height) return true;
            if (_stagingTexPtr != IntPtr.Zero) { Marshal.Release(_stagingTexPtr); _stagingTexPtr = IntPtr.Zero; }
            _stagingW = 0;
            _stagingH = 0;
            _hasStagingData = false;

            D3D11_TEXTURE2D_DESC desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1u,
                ArraySize = 1u,
                Format = DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleCount = 1u,
                SampleQuality = 0u,
                Usage = D3D11_USAGE_STAGING,
                BindFlags = 0u,
                CpuAccessFlags = D3D11_CPU_ACCESS_READ,
                MiscFlags = 0u
            };

            CreateTexture2DDelegate createTex = GetVtblDelegate<CreateTexture2DDelegate>(_d3dDevicePtr, VTBL_ID3D11DEVICE_CREATE_TEXTURE2D);
            IntPtr texPtr;
            if (createTex(_d3dDevicePtr, ref desc, IntPtr.Zero, out texPtr) < 0 || texPtr == IntPtr.Zero) return false;

            _stagingTexPtr = texPtr;
            _stagingW = width;
            _stagingH = height;
            return true;
        }

        private CapturedFrame ReadStagingToFrameLocked(long captureIndex, double monotonicMs, int width, int height)
        {
            MapDelegate mapFn = GetVtblDelegate<MapDelegate>(_d3dContextPtr, VTBL_ID3D11CONTEXT_MAP);
            UnmapDelegate unmapFn = GetVtblDelegate<UnmapDelegate>(_d3dContextPtr, VTBL_ID3D11CONTEXT_UNMAP);
            D3D11_MAPPED_SUBRESOURCE mapped;
            if (mapFn(_d3dContextPtr, _stagingTexPtr, 0u, D3D11_MAP_READ, 0u, out mapped) < 0 || mapped.pData == IntPtr.Zero)
            {
                ReleaseWgcLocked();
                _nextInitAttemptMs = Environment.TickCount64 + RetryCooldownMs;
                return null;
            }

            try
            {
                int rowBytes = width * 4;
                int totalBytes = rowBytes * height;
                byte[] frameBytes = _bufPool.Rent(totalBytes);
                if (mapped.RowPitch == (uint)rowBytes)
                {
                    Marshal.Copy(mapped.pData, frameBytes, 0, totalBytes);
                }
                else
                {
                    int pitch = (int)mapped.RowPitch;
                    for (int y = 0; y < height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(mapped.pData, y * pitch), frameBytes, y * rowBytes, rowBytes);
                    }
                }
                return new CapturedFrame(captureIndex, DateTime.UtcNow, monotonicMs, frameBytes, width, height, _bufPool.Return);
            }
            finally
            {
                unmapFn(_d3dContextPtr, _stagingTexPtr, 0u);
            }
        }

        private void OnCaptureItemClosed(GraphicsCaptureItem sender, object args) { _sessionClosed = true; }

        private bool TryRecreateFramePoolLocked(SizeInt32 contentSize)
        {
            if (_framePool == null || _winrtDevice == null)
            {
                ReleaseWgcLocked();
                _nextInitAttemptMs = Environment.TickCount64 + RetryCooldownMs;
                return false;
            }
            try
            {
                _framePool.Recreate(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, contentSize);
                _poolSize = contentSize;
                _consecutiveCaptureFailures = 0;
                return true;
            }
            catch
            {
                ReleaseWgcLocked();
                _nextInitAttemptMs = Environment.TickCount64 + RetryCooldownMs;
                return false;
            }
        }

        private void RecordFailureOrResetLocked()
        {
            if (++_consecutiveCaptureFailures >= MaxConsecutiveCaptureFailures)
            {
                ReleaseWgcLocked();
                _nextInitAttemptMs = Environment.TickCount64 + RetryCooldownMs;
            }
        }

        private void ReleaseWgcLocked()
        {
            _targetHwnd = IntPtr.Zero;
            _hasStagingData = false;
            _stagingW = 0;
            _stagingH = 0;
            _consecutiveCaptureFailures = 0;
            _poolSize = default;
            _sessionClosed = false;

            if (_session != null) { try { _session.Dispose(); } catch { } _session = null; }
            if (_framePool != null) { try { _framePool.Dispose(); } catch { } _framePool = null; }
            if (_item != null) { try { _item.Closed -= OnCaptureItemClosed; } catch { } _item = null; }
            if (_stagingTexPtr != IntPtr.Zero) { try { Marshal.Release(_stagingTexPtr); } catch { } _stagingTexPtr = IntPtr.Zero; }
            if (_winrtDevice != null) { try { _winrtDevice.Dispose(); } catch { } _winrtDevice = null; }
            if (_d3dContextPtr != IntPtr.Zero) { try { Marshal.Release(_d3dContextPtr); } catch { } _d3dContextPtr = IntPtr.Zero; }
            if (_d3dDevicePtr != IntPtr.Zero) { try { Marshal.Release(_d3dDevicePtr); } catch { } _d3dDevicePtr = IntPtr.Zero; }
        }

        private static T GetVtblDelegate<T>(IntPtr comPtr, int index) where T : Delegate
        {
            IntPtr vtbl = Marshal.ReadIntPtr(comPtr);
            IntPtr fnPtr = Marshal.ReadIntPtr(vtbl, index * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer<T>(fnPtr);
        }

        public static bool TryClampRoiToSurface(
            int roiX, int roiY, int width, int height, int surfW, int surfH,
            out int clampedX, out int clampedY)
        {
            const int borderTol = 12;
            clampedX = 0;
            clampedY = 0;
            if (width <= 0 || height <= 0 || surfW <= 0 || surfH <= 0) return false;
            if (width > surfW || height > surfH) return false;
            if (roiX < -borderTol || roiY < -borderTol ||
                roiX + width > surfW + borderTol || roiY + height > surfH + borderTol)
            {
                return false;
            }
            clampedX = Math.Clamp(roiX, 0, surfW - width);
            clampedY = Math.Clamp(roiY, 0, surfH - height);
            return true;
        }

        public static bool TryGetGameWindowBounds(out System.Drawing.Rectangle bounds)
        {
            bounds = System.Drawing.Rectangle.Empty;
            try
            {
                IntPtr hwnd = FindGameWindow();
                if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || IsIconic(hwnd)) return false;
                RECT rect;
                if (!TryGetWindowBounds(hwnd, out rect)) return false;
                int w = rect.Right - rect.Left;
                int h = rect.Bottom - rect.Top;
                if (w < 640 || h < 400) return false;
                bounds = new System.Drawing.Rectangle(rect.Left, rect.Top, w, h);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static System.Drawing.Rectangle[] PrioritizeMonitorsForGameWindow(
            System.Drawing.Rectangle[] monitors,
            System.Drawing.Rectangle gameBounds,
            bool hasGameBounds)
        {
            if (monitors == null || monitors.Length == 0)
            {
                return hasGameBounds && gameBounds.Width >= 640 && gameBounds.Height >= 400
                    ? new System.Drawing.Rectangle[] { gameBounds }
                    : new System.Drawing.Rectangle[0];
            }
            if (!hasGameBounds || gameBounds.Width < 640 || gameBounds.Height < 400)
            {
                return (System.Drawing.Rectangle[])monitors.Clone();
            }

            System.Drawing.Point center = new System.Drawing.Point(
                gameBounds.Left + gameBounds.Width / 2,
                gameBounds.Top + gameBounds.Height / 2);
            int containingIdx = -1;
            for (int i = 0; i < monitors.Length; i++)
            {
                if (monitors[i].Contains(center))
                {
                    containingIdx = i;
                    break;
                }
            }
            if (containingIdx < 0) return (System.Drawing.Rectangle[])monitors.Clone();

            System.Drawing.Rectangle mon = monitors[containingIdx];
            bool isWindowed = gameBounds.Width < mon.Width - 40 || gameBounds.Height < mon.Height - 40;
            int outLen = isWindowed ? monitors.Length + 1 : monitors.Length;
            System.Drawing.Rectangle[] ordered = new System.Drawing.Rectangle[outLen];
            int k = 0;
            if (isWindowed) ordered[k++] = gameBounds;
            ordered[k++] = mon;
            for (int i = 0; i < monitors.Length; i++)
            {
                if (i == containingIdx) continue;
                ordered[k++] = monitors[i];
            }
            return ordered;
        }

        private static IntPtr FindGameWindow()
        {
            return StarCitizenWindowMatcher.FindStarCitizenWindow();
        }

        private static bool TryGetWindowBounds(IntPtr hwnd, out RECT rect)
        {
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf(typeof(RECT))) == 0 &&
                rect.Right > rect.Left && rect.Bottom > rect.Top)
            {
                return true;
            }
            return GetWindowRect(hwnd, out rect) && rect.Right > rect.Left && rect.Bottom > rect.Top;
        }

        private static bool CheckWgcBorderControlSupported()
        {
            try
            {
                return GraphicsCaptureSession.IsSupported() &&
                       ApiInformation.IsPropertyPresent(
                           "Windows.Graphics.Capture.GraphicsCaptureSession",
                           "IsBorderRequired");
            }
            catch
            {
                return false;
            }
        }

        private static void TrySetBoolProperty(object target, PropertyInfo prop, bool value)
        {
            if (target == null || prop == null || !prop.CanWrite) return;
            try { prop.SetValue(target, value, null); } catch { }
        }

        public void Dispose()
        {
            _disposed = true;
            lock (_lock) { ReleaseWgcLocked(); }
            _bufPool.Clear();
            try { _gdiFallback.Dispose(); } catch { }
        }
    }
}

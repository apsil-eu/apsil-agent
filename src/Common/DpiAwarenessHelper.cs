using System;
using System.Runtime.InteropServices;

namespace Apsil.Agent.Common
{
    /// <summary>
    /// Thread-safe, idempotent process DPI awareness initializer.
    /// Attempts Per-Monitor V2, then Per-Monitor V1 (Win10 1607+), then shcore Per-Monitor (Win8.1/Win10),
    /// and finally system-aware SetProcessDPIAware. Must be called before creating any window or Graphics handle.
    /// </summary>
    public static class DpiAwarenessHelper
    {
        private const int ProcessPerMonitorDpiAware = 2;

        private static readonly object InitLock = new object();
        private static bool _initialized;
        private static bool _succeeded;
        private static string _appliedContext = "Uninitialized";

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate bool SetProcessDpiAwarenessContextDelegate(IntPtr dpiContext);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetProcessDpiAwarenessDelegate(int value);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetProcessDPIAware();

        public static bool IsInitialized
        {
            get { lock (InitLock) { return _initialized; } }
        }

        public static string AppliedContext
        {
            get { lock (InitLock) { return _appliedContext; } }
        }

        /// <summary>
        /// Ensures the process requests Per-Monitor V2 DPI awareness with Windows 10 fallbacks.
        /// Returns true if any DPI awareness API reported success (or was already initialized successfully).
        /// </summary>
        public static bool EnsurePerMonitorV2()
        {
            lock (InitLock)
            {
                if (_initialized) return _succeeded;
                _initialized = true;

                if (TryUser32DpiAwarenessContext(out _appliedContext))
                {
                    _succeeded = true;
                    return true;
                }

                if (TryShcorePerMonitor())
                {
                    _appliedContext = "ShcorePerMonitor";
                    _succeeded = true;
                    return true;
                }

                try
                {
                    if (SetProcessDPIAware())
                    {
                        _appliedContext = "SystemAware";
                        _succeeded = true;
                        return true;
                    }
                }
                catch
                {
                }

                _appliedContext = "Failed";
                _succeeded = false;
                return false;
            }
        }

        private static bool TryUser32DpiAwarenessContext(out string contextName)
        {
            contextName = "Uninitialized";
            IntPtr user32 = IntPtr.Zero;
            try
            {
                user32 = LoadLibrary("user32.dll");
                if (user32 == IntPtr.Zero) return false;
                IntPtr proc = GetProcAddress(user32, "SetProcessDpiAwarenessContext");
                if (proc == IntPtr.Zero) return false;

                SetProcessDpiAwarenessContextDelegate fn =
                    (SetProcessDpiAwarenessContextDelegate)Marshal.GetDelegateForFunctionPointer(
                        proc,
                        typeof(SetProcessDpiAwarenessContextDelegate));

                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = (HANDLE)-4
                if (fn(new IntPtr(-4)))
                {
                    contextName = "PerMonitorV2";
                    return true;
                }
                // Fallback: DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE = (HANDLE)-3
                if (fn(new IntPtr(-3)))
                {
                    contextName = "PerMonitor";
                    return true;
                }
            }
            catch
            {
            }
            finally
            {
                if (user32 != IntPtr.Zero)
                {
                    try { FreeLibrary(user32); } catch { }
                }
            }
            return false;
        }

        private static bool TryShcorePerMonitor()
        {
            IntPtr shcore = IntPtr.Zero;
            try
            {
                shcore = LoadLibrary("shcore.dll");
                if (shcore == IntPtr.Zero) return false;
                IntPtr proc = GetProcAddress(shcore, "SetProcessDpiAwareness");
                if (proc == IntPtr.Zero) return false;

                SetProcessDpiAwarenessDelegate fn =
                    (SetProcessDpiAwarenessDelegate)Marshal.GetDelegateForFunctionPointer(
                        proc,
                        typeof(SetProcessDpiAwarenessDelegate));

                // S_OK (0) or E_ACCESSDENIED (0x80070005, already set via manifest/prior call)
                int hr = fn(ProcessPerMonitorDpiAware);
                return hr == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (shcore != IntPtr.Zero)
                {
                    try { FreeLibrary(shcore); } catch { }
                }
            }
        }
    }
}

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Apsil.Agent.Capture
{
    /// <summary>
    /// Strict top-level window matcher for Star Citizen.
    /// Rejects browsers, explorers, editors, and unrelated windows containing "Star Citizen" in their title.
    /// Uses read-only Process.GetProcessById(...).ProcessName lookup (zero memory/handle injection APIs).
    /// </summary>
    public static class StarCitizenWindowMatcher
    {
        private static readonly string[] ExcludedProcessNames = new string[]
        {
            "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "iexplore",
            "explorer", "code", "devenv", "discord", "obs64", "notepad", "notepad++",
            "powershell", "pwsh", "cmd", "windowsterminal", "vlc", "steam", "epicgameslauncher"
        };

        private static readonly string[] ExcludedWindowClasses = new string[]
        {
            "Chrome_WidgetWin_1", "MozillaWindowClass", "CabinetWClass",
            "ApplicationFrameWindow", "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS",
            "Notepad", "Notepad++"
        };

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        public static bool IsStarCitizenWindowCandidate(string className, string windowTitle, string processName)
        {
            string cls = (className ?? string.Empty).Trim();
            string title = (windowTitle ?? string.Empty).Trim();
            string proc = (processName ?? string.Empty).Trim();

            for (int i = 0; i < ExcludedWindowClasses.Length; i++)
            {
                if (string.Equals(cls, ExcludedWindowClasses[i], StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            if (proc.Length > 0)
            {
                for (int i = 0; i < ExcludedProcessNames.Length; i++)
                {
                    if (string.Equals(proc, ExcludedProcessNames[i], StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
                if (!string.Equals(proc, "StarCitizen", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                return string.Equals(cls, "CryENGINE", StringComparison.OrdinalIgnoreCase) ||
                       title.StartsWith("Star Citizen", StringComparison.OrdinalIgnoreCase);
            }

            // Fallback only when ProcessName cannot be read: require exact CryENGINE class AND Star Citizen title.
            return string.Equals(cls, "CryENGINE", StringComparison.OrdinalIgnoreCase) &&
                   title.StartsWith("Star Citizen", StringComparison.OrdinalIgnoreCase);
        }

        public static IntPtr FindStarCitizenWindow()
        {
            IntPtr matched = IntPtr.Zero;
            StringBuilder clsBuf = new StringBuilder(128);
            StringBuilder titleBuf = new StringBuilder(256);

            try
            {
                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hWnd) && !IsIconic(hWnd)) return true;

                    clsBuf.Clear();
                    GetClassName(hWnd, clsBuf, clsBuf.Capacity);
                    string cls = clsBuf.ToString();

                    titleBuf.Clear();
                    GetWindowText(hWnd, titleBuf, titleBuf.Capacity);
                    string title = titleBuf.ToString();

                    bool quickMatch = string.Equals(cls, "CryENGINE", StringComparison.OrdinalIgnoreCase) ||
                                      title.IndexOf("Star Citizen", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!quickMatch) return true;

                    string procName = TryGetProcessName(hWnd);
                    if (IsStarCitizenWindowCandidate(cls, title, procName))
                    {
                        matched = hWnd;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch
            {
                return IntPtr.Zero;
            }
            return matched;
        }

        private static string TryGetProcessName(IntPtr hWnd)
        {
            uint pid;
            if (GetWindowThreadProcessId(hWnd, out pid) == 0 || pid == 0) return null;
            try
            {
                using (Process p = Process.GetProcessById((int)pid))
                {
                    return p.ProcessName;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}

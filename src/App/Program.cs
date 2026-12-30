using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Apsil.Agent.Extensions;
using Apsil.Agent.App.Shell;
using Apsil.Agent.Common;

namespace Apsil.Agent.App
{
    public static class Program
    {
        private const int AttachParentProcess = -1;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [STAThread]
        public static int Main(string[] args)
        {
            DpiAwarenessHelper.EnsurePerMonitorV2();

            if (HasFlag(args, "--print-capabilities"))
            {
                string line = ExtensionRegistry.GetCapabilitiesLine();
                try
                {
                    if (!Console.IsOutputRedirected)
                    {
                        AttachConsole(AttachParentProcess);
                    }
                }
                catch { }
                Console.WriteLine(line);
                Console.Out.Flush();
                return 0;
            }

            bool createdNew;
            using (Mutex singleInstance = new Mutex(true, "Local\\ApsilAgent_SingleInstance_v1", out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        Win32OverlayInterop.PostMessage(
                            Win32OverlayInterop.HWND_BROADCAST,
                            Win32OverlayInterop.WM_SHOW_APSIL_AGENT,
                            IntPtr.Zero,
                            IntPtr.Zero);
                    }
                    catch { }
                    return 0;
                }

                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += OnUiThreadException;
                AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
                TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
#pragma warning disable WFO5001
                Application.SetColorMode(SystemColorMode.Dark);
#pragma warning restore WFO5001

                string configPath = ConfigStore.ResolveConfigPath();
                ClientConfig config = ConfigStore.LoadOrDefault(configPath);
                config.NormalizeAndClamp();

                DiagnosticLogger.Info(
                    "Startup",
                    "Starting Apsil Agent " + AppInfo.TagVersion +
                    " | " + ExtensionRegistry.GetCapabilitiesLine() +
                    " | OS=" + RuntimeInformation.OSDescription +
                    " | Runtime=" + RuntimeInformation.FrameworkDescription,
                    config.Grpc != null ? config.Grpc.Passphrase : null,
                    config.Account != null ? config.Account.RefreshToken : null);

                using (AgentShellForm form = new AgentShellForm(config, configPath))
                {
                    Application.Run(form);
                }
                GC.KeepAlive(singleInstance);
            }
            return 0;
        }

        private static void OnUiThreadException(object sender, ThreadExceptionEventArgs e)
        {
            DiagnosticLogger.Error("Crash.UI", "Unhandled UI thread exception", e != null ? e.Exception : null);
            try
            {
                string logPath = DiagnosticLogger.GetLogFilePath();
                MessageBox.Show(
                    "An unexpected UI error occurred and was logged (redacted) to:\n" + logPath +
                    "\n\nUse Debug -> Export diagnostic to share a clean report.",
                    "Apsil Agent Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            catch { }
        }

        private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Exception ex = e != null ? (e.ExceptionObject as Exception) : null;
            DiagnosticLogger.Error(
                "Crash.Domain",
                "Unhandled AppDomain exception (terminating=" + (e != null && e.IsTerminating) + ")",
                ex);
        }

        private static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            if (e == null) return;
            DiagnosticLogger.Error("Crash.Task", "Unobserved task exception", e.Exception);
            e.SetObserved();
        }

        private static bool HasFlag(string[] args, string flag)
        {
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}

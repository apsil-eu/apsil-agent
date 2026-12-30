using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Apsil.Agent.App.Controllers;
using Apsil.Agent.Common;

namespace Apsil.Agent.Tests
{
    public static class V0712LotCUxTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V0712.Ux.CliFlagsAndExitCodes", delegate { TestCliFlagsAndExitCodes(repoRoot); });
            ctx.Run("V0712.Ux.ProcessLauncherSafeErrors", TestProcessLauncherSafeErrors);
            ctx.Run("V0712.Ux.DebugViewTogglePersistenceAndMetrics", TestDebugViewTogglePersistenceAndMetrics);
            ctx.Run("V0712.Ux.HeadlessViewsShellTrayAndHotkeySmoke", TestHeadlessViewsShellTrayAndHotkeySmoke);
            ctx.Run("V0712.Ux.DpiCsprojConfigsAndDFunc12Docs", delegate { TestDpiCsprojConfigsAndDocs(repoRoot); });
        }

        private static void TestCliFlagsAndExitCodes(string repoRoot)
        {
            string exe = Path.Combine(AppContext.BaseDirectory, "ApsilCollector.exe");
            AssertTrue(File.Exists(exe), "ApsilCollector.exe must exist next to TestRunner.exe at " + exe);

            int code;
            string stdout, stderr;

            code = RunCli(exe, "--help", out stdout, out stderr);
            AssertEqual(0, code, "--help exit code");
            AssertTrue(stdout.Contains("Exit codes:", StringComparison.Ordinal), "--help documents exit codes");
            AssertTrue(stdout.Contains("--version", StringComparison.Ordinal), "--help documents --version");
            AssertTrue(!stdout.Contains("--no-retry-glitch", StringComparison.Ordinal), "--help must not list removed --no-retry-glitch");

            code = RunCli(exe, "-h", out stdout, out stderr);
            AssertEqual(0, code, "-h exit code");

            code = RunCli(exe, "--version", out stdout, out stderr);
            AssertEqual(0, code, "--version exit code");
            AssertTrue(stdout.Contains(AppInfo.TagVersion, StringComparison.Ordinal), "--version must emit " + AppInfo.TagVersion);

            code = RunCli(exe, "-v", out stdout, out stderr);
            AssertEqual(0, code, "-v exit code");
            AssertTrue(stdout.Contains(AppInfo.TagVersion, StringComparison.Ordinal), "-v must emit " + AppInfo.TagVersion);

            code = RunCli(exe, "--print-capabilities", out stdout, out stderr);
            AssertEqual(0, code, "--print-capabilities exit code");
#if BUILD_FULL_LAB
            AssertTrue(stdout.Contains("profile=full-lab", StringComparison.Ordinal), "Expected full-lab capability profile");
#else
            AssertTrue(stdout.Contains("profile=public-local", StringComparison.Ordinal), "Expected public-local capability profile");
#endif

            code = RunCli(exe, "--no-retry-glitch", out stdout, out stderr);
            AssertEqual(2, code, "--no-retry-glitch must return usage error 2");
            AssertTrue(stderr.Contains("Unknown option", StringComparison.Ordinal), "Removed flag yields clean unknown option");
            AssertNoStackTrace(stderr, "--no-retry-glitch");

            code = RunCli(exe, "--bogus-flag", out stdout, out stderr);
            AssertEqual(2, code, "--bogus-flag exit code");
            AssertNoStackTrace(stderr, "--bogus-flag");

            code = RunCli(exe, "--port 99999", out stdout, out stderr);
            AssertEqual(2, code, "out-of-range --port exit code");
            AssertTrue(stderr.Contains("Invalid --port", StringComparison.Ordinal), "Invalid --port message");
            AssertNoStackTrace(stderr, "--port 99999");

            code = RunCli(exe, "--port", out stdout, out stderr);
            AssertEqual(2, code, "missing --port value exit code");
            AssertTrue(stderr.Contains("Missing value", StringComparison.Ordinal), "Missing value message");
            AssertNoStackTrace(stderr, "--port");

            code = RunCli(exe, "--version --pair-device", out stdout, out stderr);
            AssertEqual(2, code, "conflicting standalone modes exit code");
            AssertNoStackTrace(stderr, "--version --pair-device");

            code = RunCli(exe, "--check-backend-time --backend-time-url http://invalid.example.invalid/time", out stdout, out stderr);
            AssertEqual(1, code, "failed --check-backend-time must exit 1");
            AssertNoStackTrace(stderr, "--check-backend-time");

            // Ensure repoRoot referenced cleanly (no unused parameter)
            AssertTrue(Directory.Exists(repoRoot), "repoRoot must exist");
        }

        private static void TestProcessLauncherSafeErrors()
        {
            Assembly appAsm = LoadAppAssembly();
            Type launcher = appAsm.GetType("Apsil.Agent.App.ProcessLauncher", true);
            MethodInfo openShell = launcher.GetMethod("TryOpenShell", BindingFlags.Public | BindingFlags.Static);
            MethodInfo reveal = launcher.GetMethod("TryRevealInExplorer", BindingFlags.Public | BindingFlags.Static);
            MethodInfo openFolder = launcher.GetMethod("TryOpenFolder", BindingFlags.Public | BindingFlags.Static);

            object[] argsEmpty = { "", "fr", null, null };
            AssertTrue(!(bool)openShell.Invoke(null, argsEmpty), "Empty target returns false");
            AssertTrue(!string.IsNullOrWhiteSpace(argsEmpty[2] as string), "Empty target yields FR error");

            Func<ProcessStartInfo, bool> throwWin32 = delegate(ProcessStartInfo psi) { throw new Win32Exception(2, "Simulated missing handler"); };
            object[] argsWin32 = { "https://apsil.eu", "en", null, throwWin32 };
            AssertTrue(!(bool)openShell.Invoke(null, argsWin32), "Win32Exception caught cleanly");
            AssertTrue((argsWin32[2] as string ?? string.Empty).Contains("Failed to launch", StringComparison.Ordinal), "EN Win32Exception message");

            Func<ProcessStartInfo, bool> throwInvalidOp = delegate(ProcessStartInfo psi) { throw new InvalidOperationException("Simulated failure"); };
            object[] argsInv = { "https://apsil.eu", "fr", null, throwInvalidOp };
            AssertTrue(!(bool)openShell.Invoke(null, argsInv), "InvalidOperationException caught cleanly");
            AssertTrue(!string.IsNullOrWhiteSpace(argsInv[2] as string), "FR InvalidOperationException message");

            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0712_launch_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string missing = Path.Combine(tmp, "missing.apreplay");
                object[] argsMiss = { missing, "en", null, null };
                AssertTrue(!(bool)reveal.Invoke(null, argsMiss), "Missing file returns false");

                string existing = Path.Combine(tmp, "ok.apreplay");
                File.WriteAllText(existing, "ok", Utf8NoBom);
                ProcessStartInfo captured = null;
                Func<ProcessStartInfo, bool> capture = delegate(ProcessStartInfo psi) { captured = psi; return true; };
                object[] argsOk = { existing, "fr", null, capture };
                AssertTrue((bool)reveal.Invoke(null, argsOk), "Existing file reveal succeeds via stub");
                AssertTrue(captured != null && string.Equals(captured.FileName, "explorer.exe", StringComparison.OrdinalIgnoreCase), "Explorer invoked");
                AssertTrue(captured.ArgumentList.Count == 1 && captured.ArgumentList[0].StartsWith("/select,", StringComparison.Ordinal), "/select flag passed via ArgumentList");

                object[] argsFolder = { Path.Combine(tmp, "sub"), "en", null, true, capture };
                AssertTrue((bool)openFolder.Invoke(null, argsFolder), "OpenFolder succeeds via stub");
            }
            finally { TryDelete(tmp); }
        }

        private static void TestDebugViewTogglePersistenceAndMetrics()
        {
            Assembly appAsm = LoadAppAssembly();
            Type fontsType = appAsm.GetType("Apsil.Agent.App.Theme.ApsilFonts", true);
            Type cfgType = GetCommonType(appAsm, "Apsil.Agent.Common.ClientConfig");
            Type storeType = GetCommonType(appAsm, "Apsil.Agent.Common.ConfigStore");
            Type snapType = GetCommonType(appAsm, "Apsil.Agent.Common.PipelineSnapshot");
            Type debugType = appAsm.GetType("Apsil.Agent.App.Views.DebugView", true);

            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0712_dbg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            string cfgPath = Path.Combine(tmp, "client.local.json");

            try
            {
                using (IDisposable fonts = (IDisposable)Activator.CreateInstance(fontsType))
                {
                    object cfg = Activator.CreateInstance(cfgType);
                    object ov = GetProp(cfg, "Overlay");
                    object outCfg = GetProp(cfg, "Output");
                    SetProp(ov, "ShowCaptureGuide", true);
                    SetProp(ov, "DetailedHud", true);
                    SetProp(ov, "ClickThrough", true);
                    SetProp(outCfg, "EnableJsonlSink", true);

                    using (Control dbg1 = (Control)Activator.CreateInstance(debugType, new object[] { fonts, false, "en", false }))
                    {
                        dbg1.Size = new System.Drawing.Size(760, 520);
                        debugType.GetMethod("ApplyConfig").Invoke(dbg1, new object[] { cfg });

                        // Verify DebugSettingsChanged fires when _tglJsonl changes
                        bool dbgChangedFired = false;
                        EventHandler onDbgChanged = delegate { dbgChangedFired = true; };
                        EventInfo evDbg = debugType.GetEvent("DebugSettingsChanged");
                        AssertTrue(evDbg != null, "DebugView must expose DebugSettingsChanged");
                        evDbg.AddEventHandler(dbg1, onDbgChanged);
                        Control jsonlToggle = (Control)debugType.GetField("_tglJsonl", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(dbg1);
                        SetProp(jsonlToggle, "Checked", false);
                        AssertTrue(dbgChangedFired, "Toggling _tglJsonl must raise DebugSettingsChanged");
                        SetProp(jsonlToggle, "Checked", true);
                        evDbg.RemoveEventHandler(dbg1, onDbgChanged);

                        object roundCfg = Activator.CreateInstance(cfgType);
                        debugType.GetMethod("ReadConfigInto").Invoke(dbg1, new object[] { roundCfg });
                        storeType.GetMethod("Save", new Type[] { typeof(string), cfgType }).Invoke(null, new object[] { cfgPath, roundCfg });

                        // Verify OCR drop counters displayed instead of dead retry counter
                        object snap = Activator.CreateInstance(snapType);
                        SetProp(snap, "OcrQueueDrops", 5L);
                        SetProp(snap, "OcrEmptyDrops", 2L);
                        debugType.GetMethod("UpdateSnapshot").Invoke(dbg1, new object[] { snap });
                        Label lblOcr = (Label)debugType.GetField("_lblOcr", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(dbg1);
                        AssertTrue(lblOcr.Text.Contains("drop=7 (q=5)", StringComparison.Ordinal), "DebugView OCR line must show drop=7 (q=5), got: " + lblOcr.Text);
                        AssertTrue(!lblOcr.Text.Contains("retry=", StringComparison.Ordinal), "DebugView OCR line must not show dead retry=");
                    }

                    object reloaded = storeType.GetMethod("LoadOrDefault", new Type[] { typeof(string) }).Invoke(null, new object[] { cfgPath });
                    using (Control dbg2 = (Control)Activator.CreateInstance(debugType, new object[] { fonts, false, "fr", true }))
                    {
                        debugType.GetMethod("ApplyConfig").Invoke(dbg2, new object[] { reloaded });
                        object restored = Activator.CreateInstance(cfgType);
                        debugType.GetMethod("ReadConfigInto").Invoke(dbg2, new object[] { restored });
                        AssertEqual(true, (bool)GetProp(GetProp(restored, "Overlay"), "ShowCaptureGuide"), "Restored ShowCaptureGuide");
                        AssertEqual(true, (bool)GetProp(GetProp(restored, "Overlay"), "DetailedHud"), "Restored DetailedHud");
                        AssertEqual(true, (bool)GetProp(GetProp(restored, "Overlay"), "ClickThrough"), "Restored safe ClickThrough");
                        AssertEqual(true, (bool)GetProp(GetProp(restored, "Output"), "EnableJsonlSink"), "Restored EnableJsonlSink");
                    }
                }
            }
            finally { TryDelete(tmp); }
        }

        private static void TestHeadlessViewsShellTrayAndHotkeySmoke()
        {
            Assembly appAsm = LoadAppAssembly();
            Type fontsType = appAsm.GetType("Apsil.Agent.App.Theme.ApsilFonts", true);
            Type cfgType = GetCommonType(appAsm, "Apsil.Agent.Common.ClientConfig");
            Type settingsType = appAsm.GetType("Apsil.Agent.App.Views.SettingsView", true);
            Type captureType = appAsm.GetType("Apsil.Agent.App.Views.CaptureView", true);
            Type trayType = appAsm.GetType("Apsil.Agent.App.Controllers.TrayController", true);
            Type shellType = appAsm.GetType("Apsil.Agent.App.Shell.AgentShellForm", true);

            AssertTrue(settingsType.GetField("_tglRetryGlitch", BindingFlags.NonPublic | BindingFlags.Instance) == null,
                "SettingsView._tglRetryGlitch must be removed");

            string tmp = Path.Combine(Path.GetTempPath(), "apsil_v0712_shell_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            string cfgPath = Path.Combine(tmp, "client.local.json");
            try
            {
                using (IDisposable fonts = (IDisposable)Activator.CreateInstance(fontsType))
                {
                    object cfg = Activator.CreateInstance(cfgType);
                    SetProp(GetProp(cfg, "Overlay"), "Enabled", false);
                    SetProp(GetProp(cfg, "Overlay"), "MinimizeToTray", false);

                    using (Control sv = (Control)Activator.CreateInstance(settingsType, new object[] { fonts, "en", false, false }))
                    {
                        sv.Size = new System.Drawing.Size(860, 560);
                        settingsType.GetMethod("ApplyConfig").Invoke(sv, new object[] { cfg });
                        AssertTrue(!(bool)GetProp(sv, "IsDirty"), "SettingsView clean after ApplyConfig");
                        settingsType.GetMethod("ApplyLocale").Invoke(sv, new object[] { "fr", true });
                        object readBack = Activator.CreateInstance(cfgType);
                        settingsType.GetMethod("ReadConfigInto").Invoke(sv, new object[] { readBack });
                    }

                    using (Control cv = (Control)Activator.CreateInstance(captureType, new object[] { fonts, "en", false, false, false, "" }))
                    {
                        cv.Size = new System.Drawing.Size(860, 560);
                        captureType.GetMethod("ApplyConfig").Invoke(cv, new object[] { cfg });
                        captureType.GetMethod("SetRunningState").Invoke(cv, new object[] { false, false });
                        captureType.GetMethod("ApplyLocale", new Type[] { typeof(string), typeof(bool), typeof(string) }).Invoke(cv, new object[] { "fr", false, "" });
                    }

                    using (IDisposable tray = (IDisposable)Activator.CreateInstance(trayType, new object[] { "en", false, false, false }))
                    {
                        trayType.GetMethod("UpdateState").Invoke(tray, new object[] { true, "fr" });
                        trayType.GetMethod("UpdateState").Invoke(tray, new object[] { false, "en" });
                        trayType.GetMethod("SetAuthorized").Invoke(tray, new object[] { false });
                        SetProp(tray, "Visible", false);
                    }
                }

                // Hotkey validation sanity
                AssertEqual(0, HotkeyController.ValidateBindings(
                    new HotkeyConfig { StartStop = "Ctrl+Alt+F9", SaveInstantReplay = "None", Bookmark = "Ctrl+Alt+F11" }, false).Count,
                    "Valid hotkeys");
                AssertTrue(HotkeyController.ValidateBindings(
                    new HotkeyConfig { StartStop = "F9", SaveInstantReplay = "None", Bookmark = "Ctrl+Alt+F11" }, false).Count >= 1,
                    "Bare key rejected");

                // Headless AgentShellForm lens cycle + disposal (Overlay disabled, never calls Show/ShowDialog)
                object shellCfg = Activator.CreateInstance(cfgType);
                SetProp(GetProp(shellCfg, "Overlay"), "Enabled", false);
                SetProp(GetProp(shellCfg, "Overlay"), "ClickThrough", true);
                SetProp(GetProp(shellCfg, "Overlay"), "MinimizeToTray", false);
                using (Form shell = (Form)Activator.CreateInstance(shellType, new object[] { shellCfg, cfgPath }))
                {
                    MethodInfo selectLens = shellType.GetMethod("SelectLens", BindingFlags.NonPublic | BindingFlags.Instance);
                    selectLens.Invoke(shell, new object[] { "settings" });
                    selectLens.Invoke(shell, new object[] { "debug" });
                    selectLens.Invoke(shell, new object[] { "replays" });
                    selectLens.Invoke(shell, new object[] { "capture" });
                    shellType.GetMethod("ApplyConfigToViews", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(shell, null);
                    shellType.GetMethod("ReadAllViewsToConfig", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(shell, null);
                }
            }
            finally { TryDelete(tmp); }
        }

        private static void TestDpiCsprojConfigsAndDocs(string repoRoot)
        {
            AssertTrue(DpiAwarenessHelper.IsInitialized, "DpiAwarenessHelper should be initialized");

            string appProgram = File.ReadAllText(Path.Combine(repoRoot, "src", "App", "Program.cs"), Utf8NoBom);
            int dpiIdx = appProgram.IndexOf("DpiAwarenessHelper.EnsurePerMonitorV2()", StringComparison.Ordinal);
            int winFormsIdx = appProgram.IndexOf("Application.SetHighDpiMode", StringComparison.Ordinal);
            AssertTrue(dpiIdx > 0 && winFormsIdx > dpiIdx, "Program.Main must call DpiAwarenessHelper.EnsurePerMonitorV2() before Application.SetHighDpiMode");

            string[] deadFreeFiles =
            {
                Path.Combine(repoRoot, "src", "App", "Views", "SettingsView.cs"),
                Path.Combine(repoRoot, "src", "App", "Views", "DebugView.cs"),
                Path.Combine(repoRoot, "src", "Cli", "Program.cs"),
                Path.Combine(repoRoot, "src", "Cli", "Program.Commands.cs"),
                Path.Combine(repoRoot, "config", "client.example.json")
            };
            foreach (string path in deadFreeFiles)
            {
                string txt = File.ReadAllText(path, Utf8NoBom);
                AssertTrue(!txt.Contains("EnableRetryOnGlitch", StringComparison.Ordinal), "Dead EnableRetryOnGlitch in " + path);
                AssertTrue(!txt.Contains("_tglRetryGlitch", StringComparison.Ordinal), "Dead _tglRetryGlitch in " + path);
                AssertTrue(!txt.Contains("OcrGlitchRetries", StringComparison.Ordinal), "Dead OcrGlitchRetries in " + path);
                AssertTrue(!txt.Contains("--no-retry-glitch", StringComparison.Ordinal), "Dead --no-retry-glitch in " + path);
            }

            // Ensure no raw Process.Start remains in src/App outside ProcessLauncher.cs
            foreach (string cs in Directory.GetFiles(Path.Combine(repoRoot, "src", "App"), "*.cs", SearchOption.AllDirectories))
            {
                if (string.Equals(Path.GetFileName(cs), "ProcessLauncher.cs", StringComparison.OrdinalIgnoreCase)) continue;
                string txt = File.ReadAllText(cs, Utf8NoBom);
                AssertTrue(!txt.Contains("Process.Start(", StringComparison.Ordinal), "Unwrapped Process.Start( found in " + cs);
            }

            string ocrPatterns = File.ReadAllText(Path.Combine(repoRoot, "config", "ocr_patterns.json"), Utf8NoBom);
            AssertTrue(!ocrPatterns.Contains("deg_or_vec", StringComparison.Ordinal), "ocr_patterns.json cam_dir must use deg (D-FUNC-10)");

            string appCsproj = File.ReadAllText(Path.Combine(repoRoot, "ApsilAgent.App.csproj"), Utf8NoBom);
            AssertTrue(appCsproj.Contains("<AllowUnsafeBlocks>false</AllowUnsafeBlocks>", StringComparison.Ordinal), "App csproj AllowUnsafeBlocks=false");
            AssertTrue(appCsproj.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", StringComparison.Ordinal), "App csproj TreatWarningsAsErrors=true");
            AssertTrue(!appCsproj.Contains("PackageReference", StringComparison.OrdinalIgnoreCase), "App csproj must have 0 external NuGet PackageReference");

            string wf = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "release-public.yml"), Utf8NoBom);
            AssertTrue(wf.Contains("HAS_VIRUSTOTAL_API_KEY: ${{ secrets.VIRUSTOTAL_API_KEY != '' }}", StringComparison.Ordinal), "Workflow maps HAS_VIRUSTOTAL_API_KEY in env:");
            AssertTrue(!Regex.IsMatch(wf, @"if:\s*[^\r\n]*secrets\.", RegexOptions.IgnoreCase), "Workflow must never use secrets.* directly inside if:");
            AssertTrue(wf.Contains("https://www.virustotal.com/gui/file/", StringComparison.Ordinal), "Workflow includes deterministic VirusTotal link");

            string qs = File.ReadAllText(Path.Combine(repoRoot, "QUICKSTART.md"), Utf8NoBom);
            AssertTrue(qs.Contains("More info", StringComparison.Ordinal) && qs.Contains("Run anyway", StringComparison.Ordinal), "QUICKSTART EN SmartScreen note");
            AssertTrue(!qs.Contains("Unblock-File", StringComparison.OrdinalIgnoreCase), "QUICKSTART must not suggest Unblock-File");
            AssertTrue(!qs.Contains("Débloquer le ZIP", StringComparison.OrdinalIgnoreCase), "QUICKSTART must not suggest unblocking ZIP");
            AssertTrue(!qs.Contains("Unblock ZIP", StringComparison.OrdinalIgnoreCase), "QUICKSTART must not suggest unblocking ZIP");

            string sp = File.ReadAllText(Path.Combine(repoRoot, "packaging", "signpath", "README.md"), Utf8NoBom);
            AssertTrue(sp.Contains("AGPL-3.0", StringComparison.Ordinal), "signpath README updated to AGPL-3.0");
            AssertTrue(!Regex.IsMatch(sp, @"licence\s+\*{0,2}MIT\*{0,2}", RegexOptions.IgnoreCase), "signpath README must not claim MIT");
        }

        private static Type GetCommonType(Assembly appAsm, string fullName)
        {
            Type t = appAsm.GetType(fullName, false);
            return t != null ? t : typeof(ClientConfig).Assembly.GetType(fullName, true);
        }

        private static Assembly LoadAppAssembly()
        {
#if BUILD_FULL_LAB
            string dllName = "ApsilAgent-lab.dll";
#else
            string dllName = "ApsilAgent.dll";
#endif
            string path = Path.Combine(AppContext.BaseDirectory, dllName);
            AssertTrue(File.Exists(path), dllName + " must exist next to TestRunner.exe at " + path);
            return Assembly.LoadFrom(path);
        }

        private static int RunCli(string exe, string arguments, out string stdout, out string stderr)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (Process p = Process.Start(psi))
            {
                var outTask = p.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(10000))
                {
                    try { p.Kill(true); } catch { }
                    throw new TimeoutException("ApsilCollector timed out for args: " + arguments);
                }
                stdout = outTask.GetAwaiter().GetResult();
                stderr = errTask.GetAwaiter().GetResult();
                return p.ExitCode;
            }
        }

        private static void AssertNoStackTrace(string text, string context)
        {
            AssertTrue(!text.Contains("   at ", StringComparison.Ordinal) && !text.Contains("System.Exception", StringComparison.Ordinal),
                "Raw stack trace leaked on " + context + ": " + text);
        }

        private static object GetProp(object obj, string name) => obj.GetType().GetProperty(name).GetValue(obj, null);
        private static void SetProp(object obj, string name, object val) => obj.GetType().GetProperty(name).SetValue(obj, val, null);
        private static void TryDelete(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
        private static void AssertTrue(bool cond, string msg) { if (!cond) throw new InvalidOperationException("Assertion failed: " + msg); }
        private static void AssertEqual<T>(T exp, T act, string msg) { if (!EqualityComparer<T>.Default.Equals(exp, act)) throw new InvalidOperationException(msg + ": expected=" + exp + " actual=" + act); }
    }
}

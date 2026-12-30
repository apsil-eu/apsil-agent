using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Controllers
{
    public sealed class HotkeyController : IDisposable
    {
        public const int HotkeyIdStartStop = 1;
        public const int HotkeyIdSaveReplay = 2;
        public const int HotkeyIdBookmark = 3;
        public const int HotkeyIdFormationLap = 4;
        public const int HotkeyIdToggleSoloHud = 5;
        public const int HotkeyIdToggleExtOverlay = 6;
        public const int HotkeyIdQuickExtPing = 7;
        // Best-effort +Shift variants so Bookmark / FormationLap fire while holding Shift (FPS sprint / ship boost).
        public const int HotkeyIdBookmarkShift = 103;
        public const int HotkeyIdFormationLapShift = 104;

        private IntPtr _handle = IntPtr.Zero;
        private bool _authorized = true;
        private int _conflictCount;
        private string _statusText = string.Empty;
        private readonly List<string> _conflicts = new List<string>();
        private readonly List<string> _registrationFailures = new List<string>();
        private bool _disposed;

        public event Action StartStopRequested;
        public event Action SaveReplayRequested;
        public event Action BookmarkRequested;
        public event Action FormationLapRequested;
        public event Action ToggleSoloHudRequested;
        public event Action ToggleExtOverlayRequested;
        public event Action QuickExtPingRequested;
        public event Action<IReadOnlyList<string>> RegistrationFailed;

        public int ConflictCount { get { return _conflictCount; } }
        public IReadOnlyList<string> Conflicts { get { return _conflicts.AsReadOnly(); } }
        public IReadOnlyList<string> RegistrationFailures { get { return _registrationFailures.AsReadOnly(); } }
        public string StatusText { get { return _statusText ?? string.Empty; } }
        public bool IsAuthorized { get { return _authorized; } }

        public void Attach(IntPtr windowHandle)
        {
            if (_handle != IntPtr.Zero && _handle != windowHandle) UnregisterAll();
            _handle = windowHandle;
        }

        public void SetAuthorized(bool authorized)
        {
            _authorized = authorized;
            if (!authorized) UnregisterAll();
        }

        public static List<string> ValidateBindings(HotkeyConfig hotkeys, bool allowInstantReplay = true)
        {
            List<string> issues = new List<string>();
            if (hotkeys == null) return issues;

            List<KeyValuePair<string, string>> entries = new List<KeyValuePair<string, string>>(4)
            {
                new KeyValuePair<string, string>("StartStop", hotkeys.StartStop)
            };
            if (allowInstantReplay)
                entries.Add(new KeyValuePair<string, string>("SaveInstantReplay", hotkeys.SaveInstantReplay));
            entries.Add(new KeyValuePair<string, string>("Bookmark", hotkeys.Bookmark));
            entries.Add(new KeyValuePair<string, string>("FormationLap", hotkeys.FormationLap));
            entries.Add(new KeyValuePair<string, string>("ToggleSoloHud", hotkeys.ToggleSoloHud));
            if (allowInstantReplay)
            {
                entries.Add(new KeyValuePair<string, string>("ToggleExtOverlay", hotkeys.ToggleExtOverlay));
                entries.Add(new KeyValuePair<string, string>("QuickExtPing", hotkeys.QuickExtPing));
            }

            Dictionary<string, string> seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < entries.Count; i++)
            {
                string label = entries[i].Key;
                string raw = entries[i].Value;
                HotkeyBinding binding;
                if (!HotkeySpec.TryParse(raw, out binding))
                {
                    issues.Add(label + ": invalid (" + (raw ?? string.Empty) + ")");
                    continue;
                }
                if (binding.IsEmpty) continue;
                if (!HotkeySpec.HasRequiredModifier(binding.Modifiers))
                {
                    issues.Add(label + ": modifier required (" + binding.DisplayText + ")");
                    continue;
                }
                if (seen.TryGetValue(binding.DisplayText, out string prevLabel))
                {
                    issues.Add(prevLabel + " / " + label + " (" + binding.DisplayText + ")");
                }
                else
                {
                    seen[binding.DisplayText] = label;
                }
            }
            return issues;
        }

        public int Register(HotkeyConfig hotkeys, bool authorized, bool allowInstantReplay = true)
        {
            return Register(_handle, hotkeys, authorized, allowInstantReplay);
        }

        public int Register(IntPtr windowHandle, HotkeyConfig hotkeys, bool authorized, bool allowInstantReplay = true)
        {
            if (_disposed) return 0;

            if (_handle != IntPtr.Zero && _handle != windowHandle) UnregisterAll();
            _handle = windowHandle;
            _authorized = authorized;

            UnregisterAll();
            _conflicts.Clear();
            _registrationFailures.Clear();

            if (_handle == IntPtr.Zero || hotkeys == null || !authorized)
            {
                _conflictCount = 0;
                _statusText = string.Empty;
                return 0;
            }

            List<string> validationIssues = ValidateBindings(hotkeys, allowInstantReplay);
            _conflicts.AddRange(validationIssues);

            HashSet<string> usedDisplays = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int failed = 0;
            failed += RegisterChecked(HotkeyIdStartStop, "StartStop", hotkeys.StartStop, usedDisplays);
            if (allowInstantReplay)
                failed += RegisterChecked(HotkeyIdSaveReplay, "SaveInstantReplay", hotkeys.SaveInstantReplay, usedDisplays);
            failed += RegisterChecked(HotkeyIdBookmark, "Bookmark", hotkeys.Bookmark, usedDisplays);
            failed += RegisterChecked(HotkeyIdFormationLap, "FormationLap", hotkeys.FormationLap, usedDisplays);
            failed += RegisterChecked(HotkeyIdToggleSoloHud, "ToggleSoloHud", hotkeys.ToggleSoloHud, usedDisplays);
            if (allowInstantReplay)
            {
                failed += RegisterChecked(HotkeyIdToggleExtOverlay, "ToggleExtOverlay", hotkeys.ToggleExtOverlay, usedDisplays);
                failed += RegisterChecked(HotkeyIdQuickExtPing, "QuickExtPing", hotkeys.QuickExtPing, usedDisplays);
            }

            // Best-effort +Shift variants (never surfaced as errors/conflicts if already bound)
            TryRegisterShiftVariant(HotkeyIdBookmarkShift, hotkeys.Bookmark, usedDisplays);
            TryRegisterShiftVariant(HotkeyIdFormationLapShift, hotkeys.FormationLap, usedDisplays);

            _conflictCount = Math.Max(failed, _conflicts.Count);
            _statusText = _conflictCount > 0
                ? (" | Hotkey conflict(" + _conflictCount.ToString(CultureInfo.InvariantCulture) + ")")
                : string.Empty;

            if (_registrationFailures.Count > 0)
            {
                RegistrationFailed?.Invoke(_registrationFailures.AsReadOnly());
            }
            return _conflictCount;
        }

        private int RegisterChecked(int id, string name, string text, HashSet<string> usedDisplays)
        {
            HotkeyBinding binding;
            if (!HotkeySpec.TryParse(text, out binding)) return 1;
            if (binding.IsEmpty) return 0;
            if (!HotkeySpec.HasRequiredModifier(binding.Modifiers)) return 1;
            if (!usedDisplays.Add(binding.DisplayText)) return 1;

            try
            {
                bool ok = Win32OverlayInterop.RegisterHotKey(_handle, id, binding.Modifiers, binding.VirtualKey);
                if (!ok)
                {
                    string msg = name + " (" + binding.DisplayText + ")";
                    _registrationFailures.Add(msg);
                    _conflicts.Add(msg);
                    return 1;
                }
                return 0;
            }
            catch
            {
                string msg = name + " (" + binding.DisplayText + ")";
                _registrationFailures.Add(msg);
                _conflicts.Add(msg);
                return 1;
            }
        }

        private void TryRegisterShiftVariant(int id, string text, HashSet<string> usedDisplays)
        {
            if (!HotkeySpec.TryParse(text, out HotkeyBinding binding) || binding.IsEmpty) return;
            if ((binding.Modifiers & HotkeySpec.MOD_SHIFT) != 0u) return;
            uint shiftMods = binding.Modifiers | HotkeySpec.MOD_SHIFT;
            string shiftDisplay = HotkeySpec.Format(shiftMods, binding.VirtualKey);
            if (usedDisplays.Contains(shiftDisplay)) return;
            try
            {
                if (Win32OverlayInterop.RegisterHotKey(_handle, id, shiftMods, binding.VirtualKey))
                    usedDisplays.Add(shiftDisplay);
            }
            catch { }
        }

        public void UnregisterAll()
        {
            if (_handle == IntPtr.Zero) return;
            try { Win32OverlayInterop.UnregisterHotKey(_handle, HotkeyIdStartStop); } catch { }
            try { Win32OverlayInterop.UnregisterHotKey(_handle, HotkeyIdSaveReplay); } catch { }
            try { Win32OverlayInterop.UnregisterHotKey(_handle, HotkeyIdBookmark); } catch { }
            try { Win32OverlayInterop.UnregisterHotKey(_handle, HotkeyIdFormationLap); } catch { }
            try { Win32OverlayInterop.UnregisterHotKey(_handle, HotkeyIdToggleSoloHud); } catch { }
            try { Win32OverlayInterop.UnregisterHotKey(_handle, HotkeyIdToggleExtOverlay); } catch { }
            try { Win32OverlayInterop.UnregisterHotKey(_handle, HotkeyIdQuickExtPing); } catch { }
            try { Win32OverlayInterop.UnregisterHotKey(_handle, HotkeyIdBookmarkShift); } catch { }
            try { Win32OverlayInterop.UnregisterHotKey(_handle, HotkeyIdFormationLapShift); } catch { }
        }

        public bool HandleMessage(ref Message m)
        {
            if (m.Msg != Win32OverlayInterop.WM_HOTKEY) return false;
            if (!_authorized || _disposed) return true;

            int id = m.WParam.ToInt32();
            if (id == HotkeyIdStartStop) StartStopRequested?.Invoke();
            else if (id == HotkeyIdSaveReplay) SaveReplayRequested?.Invoke();
            else if (id == HotkeyIdBookmark || id == HotkeyIdBookmarkShift) BookmarkRequested?.Invoke();
            else if (id == HotkeyIdFormationLap || id == HotkeyIdFormationLapShift) FormationLapRequested?.Invoke();
            else if (id == HotkeyIdToggleSoloHud) ToggleSoloHudRequested?.Invoke();
            else if (id == HotkeyIdToggleExtOverlay) ToggleExtOverlayRequested?.Invoke();
            else if (id == HotkeyIdQuickExtPing) QuickExtPingRequested?.Invoke();
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UnregisterAll();
            _handle = IntPtr.Zero;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Apsil.Agent.Common
{
    public sealed class HotkeyBinding
    {
        public uint Modifiers { get; set; }
        public uint VirtualKey { get; set; }
        public string DisplayText { get; set; }

        public bool IsEmpty
        {
            get { return VirtualKey == 0u; }
        }

        public HotkeyBinding()
        {
            DisplayText = "None";
        }
    }

    public static class HotkeySpec
    {
        public const uint MOD_ALT = 0x0001u;
        public const uint MOD_CONTROL = 0x0002u;
        public const uint MOD_SHIFT = 0x0004u;
        public const uint MOD_WIN = 0x0008u;
        public const uint MOD_NOREPEAT = 0x4000u;

        public static bool HasRequiredModifier(uint modifiers)
        {
            return (modifiers & (MOD_CONTROL | MOD_ALT | MOD_SHIFT)) != 0u;
        }

        public static bool HasRequiredModifier(HotkeyBinding binding)
        {
            return binding != null && !binding.IsEmpty && HasRequiredModifier(binding.Modifiers);
        }

        public static bool IsAllowedGlobalBinding(string text, out HotkeyBinding binding)
        {
            if (!TryParse(text, out binding))
            {
                return false;
            }
            return binding.IsEmpty || HasRequiredModifier(binding.Modifiers);
        }

        public static bool TryParse(string text, out HotkeyBinding binding)
        {
            binding = new HotkeyBinding();
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            string trimmed = text.Trim();
            if (string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string[] parts = trimmed.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return false;
            }

            uint mods = 0u;
            uint vk = 0u;
            for (int i = 0; i < parts.Length; i++)
            {
                string tok = parts[i].Trim();
                if (string.IsNullOrEmpty(tok)) continue;

                if (string.Equals(tok, "Ctrl", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "Control", StringComparison.OrdinalIgnoreCase))
                {
                    mods |= MOD_CONTROL;
                }
                else if (string.Equals(tok, "Alt", StringComparison.OrdinalIgnoreCase))
                {
                    mods |= MOD_ALT;
                }
                else if (string.Equals(tok, "Shift", StringComparison.OrdinalIgnoreCase))
                {
                    mods |= MOD_SHIFT;
                }
                else if (string.Equals(tok, "Win", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(tok, "Windows", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(tok, "Meta", StringComparison.OrdinalIgnoreCase))
                {
                    mods |= MOD_WIN;
                }
                else
                {
                    if (vk != 0u)
                    {
                        return false;
                    }
                    if (!TryParseKeyToken(tok, out vk))
                    {
                        return false;
                    }
                }
            }

            if (vk == 0u)
            {
                return false;
            }

            binding.Modifiers = mods | MOD_NOREPEAT;
            binding.VirtualKey = vk;
            binding.DisplayText = Format(mods, vk);
            return true;
        }

        public static string NormalizeText(string text)
        {
            HotkeyBinding b;
            if (!TryParse(text, out b) || b.IsEmpty)
            {
                return "None";
            }
            return b.DisplayText;
        }

        public static string Format(uint modifiers, uint vk)
        {
            if (vk == 0u)
            {
                return "None";
            }

            List<string> parts = new List<string>(5);
            if ((modifiers & MOD_CONTROL) != 0u) parts.Add("Ctrl");
            if ((modifiers & MOD_ALT) != 0u) parts.Add("Alt");
            if ((modifiers & MOD_SHIFT) != 0u) parts.Add("Shift");
            if ((modifiers & MOD_WIN) != 0u) parts.Add("Win");
            parts.Add(FormatKeyName(vk));
            return string.Join("+", parts.ToArray());
        }

        private static bool TryParseKeyToken(string tok, out uint vk)
        {
            vk = 0u;
            if (tok.Length == 1)
            {
                char ch = char.ToUpperInvariant(tok[0]);
                if (ch >= 'A' && ch <= 'Z')
                {
                    vk = (uint)ch;
                    return true;
                }
                if (ch >= '0' && ch <= '9')
                {
                    vk = (uint)ch;
                    return true;
                }
            }

            if ((tok[0] == 'F' || tok[0] == 'f') && tok.Length >= 2 && tok.Length <= 3)
            {
                int fn;
                if (int.TryParse(tok.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out fn) &&
                    fn >= 1 && fn <= 24)
                {
                    vk = (uint)(0x70 + (fn - 1));
                    return true;
                }
            }

            if (tok.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase) && tok.Length == 7)
            {
                char d = tok[6];
                if (d >= '0' && d <= '9')
                {
                    vk = (uint)(0x60 + (d - '0'));
                    return true;
                }
            }

            if (string.Equals(tok, "Insert", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tok, "Ins", StringComparison.OrdinalIgnoreCase)) { vk = 0x2Du; return true; }
            if (string.Equals(tok, "Delete", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tok, "Del", StringComparison.OrdinalIgnoreCase)) { vk = 0x2Eu; return true; }
            if (string.Equals(tok, "Home", StringComparison.OrdinalIgnoreCase)) { vk = 0x24u; return true; }
            if (string.Equals(tok, "End", StringComparison.OrdinalIgnoreCase)) { vk = 0x23u; return true; }
            if (string.Equals(tok, "PageUp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tok, "PgUp", StringComparison.OrdinalIgnoreCase)) { vk = 0x21u; return true; }
            if (string.Equals(tok, "PageDown", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tok, "PgDn", StringComparison.OrdinalIgnoreCase)) { vk = 0x22u; return true; }
            if (string.Equals(tok, "Pause", StringComparison.OrdinalIgnoreCase)) { vk = 0x13u; return true; }
            if (string.Equals(tok, "ScrollLock", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tok, "Scroll", StringComparison.OrdinalIgnoreCase)) { vk = 0x91u; return true; }

            return false;
        }

        private static string FormatKeyName(uint vk)
        {
            if (vk >= 0x41u && vk <= 0x5Au)
            {
                return ((char)vk).ToString();
            }
            if (vk >= 0x30u && vk <= 0x39u)
            {
                return ((char)vk).ToString();
            }
            if (vk >= 0x70u && vk <= 0x87u)
            {
                return "F" + (vk - 0x70u + 1u).ToString(CultureInfo.InvariantCulture);
            }
            if (vk >= 0x60u && vk <= 0x69u)
            {
                return "NumPad" + (vk - 0x60u).ToString(CultureInfo.InvariantCulture);
            }
            switch (vk)
            {
                case 0x2Du: return "Insert";
                case 0x2Eu: return "Delete";
                case 0x24u: return "Home";
                case 0x23u: return "End";
                case 0x21u: return "PageUp";
                case 0x22u: return "PageDown";
                case 0x13u: return "Pause";
                case 0x91u: return "ScrollLock";
                default: return "VK" + vk.ToString("X2", CultureInfo.InvariantCulture);
            }
        }
    }
}

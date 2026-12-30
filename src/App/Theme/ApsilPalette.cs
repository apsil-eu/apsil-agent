using System;
using System.Drawing;

namespace Apsil.Agent.App.Theme
{
    /// <summary>
    /// Central Carbone &amp; Ambre Avionique palette (90% carbon / 8% structure &amp; text / 2% amber)
    /// with Okabe-Ito colorblind-safe semantic helpers.
    /// Shared across the core shell and optional UI extensions (zero duplication).
    /// </summary>
    public static class ApsilPalette
    {
        // --- Surfaces (90% Carbon) ---
        public static readonly Color BgCanvas = Color.FromArgb(0x0B, 0x0D, 0x11);       // #0B0D11 main canvas
        public static readonly Color BgSidebar = Color.FromArgb(0x0E, 0x11, 0x16);      // #0E1116 left lens rail
        public static readonly Color BgHeader = Color.FromArgb(0x0F, 0x12, 0x18);       // #0F1218 top bar
        public static readonly Color BgDetached = Color.FromArgb(0x10, 0x12, 0x16);     // #101216 detached windows
        public static readonly Color Surface1 = Color.FromArgb(0x14, 0x18, 0x20);       // #141820 cards / panels
        public static readonly Color Surface2 = Color.FromArgb(0x1D, 0x22, 0x2D);       // #1D222D elevated / controls
        public static readonly Color SurfaceHover = Color.FromArgb(0x25, 0x2B, 0x38);   // #252B38 hover surface
        public static readonly Color SurfacePressed = Color.FromArgb(0x18, 0x1C, 0x25); // #181C25 active press
        public static readonly Color InputBg = BgCanvas;                                // #0B0D11 text & combo inputs
        public static readonly Color PillCodeBg = Color.FromArgb(0x2C, 0x32, 0x3E);     // #2C323E ship / tag chip

        // --- Structure & Borders (8% Neutral) ---
        public static readonly Color Border = Color.FromArgb(0x25, 0x2C, 0x3A);         // #252C3A 1px card border
        public static readonly Color BorderStrong = Color.FromArgb(0x36, 0x40, 0x52);   // #364052 focused/input border
        public static readonly Color TextPrimary = Color.FromArgb(0xEC, 0xEF, 0xF4);    // #ECEFF4 primary text
        public static readonly Color TextSecondary = Color.FromArgb(0xA6, 0xAE, 0xBC);  // #A6AEBC labels / subtext
        public static readonly Color TextMuted = Color.FromArgb(0x6E, 0x76, 0x84);      // #6E7684 hints / disabled

        // --- Avionic Amber Accent (2% Signal) ---
        public static readonly Color Amber = Color.FromArgb(0xE8, 0x7A, 0x24);          // #E87A24 active amber
        public static readonly Color AmberBright = Color.FromArgb(0xF5, 0x9E, 0x0B);    // #F59E0B primary CTA / LED
        public static readonly Color AmberHover = Color.FromArgb(0xF9, 0xAB, 0x2E);     // #F9AB2E hover amber
        public static readonly Color AmberDim = Color.FromArgb(0x94, 0x4C, 0x16);       // #944C16 muted accent
        public static readonly Color AmberSubtleBg = Color.FromArgb(0x2A, 0x1D, 0x12);  // #2A1D12 tinted amber surface
        public static readonly Color OnAmberText = Color.FromArgb(0x0B, 0x0D, 0x11);    // #0B0D11 high-contrast CTA text

        // --- Danger Button (muted red) ---
        public static readonly Color Danger = Color.FromArgb(0xB8, 0x3B, 0x3B);         // #B83B3B muted crimson
        public static readonly Color DangerHover = Color.FromArgb(0xCF, 0x47, 0x47);    // #CF4747 hover crimson
        public static readonly Color DangerPressed = Color.FromArgb(0x96, 0x2E, 0x2E);  // #962E2E pressed crimson

        // --- Semantic Colors (standard vs Okabe-Ito colorblind-safe) ---
        public static Color OkColor(bool colorblind)
        {
            return colorblind
                ? Color.FromArgb(0x00, 0x9E, 0x73)  // Okabe-Ito bluish green
                : Color.FromArgb(0x2E, 0xC4, 0x70); // #2EC470 nominal green
        }

        public static Color WarnColor(bool colorblind)
        {
            return colorblind
                ? Color.FromArgb(0xE6, 0x9F, 0x00)  // Okabe-Ito orange
                : Color.FromArgb(0xF2, 0xB4, 0x38); // #F2B438 caution yellow-amber
        }

        public static Color ErrColor(bool colorblind)
        {
            return colorblind
                ? Color.FromArgb(0xD5, 0x5E, 0x00)  // Okabe-Ito vermilion
                : Color.FromArgb(0xE6, 0x44, 0x44); // #E64444 alert red
        }

        public static Color InfoColor(bool colorblind)
        {
            return colorblind
                ? Color.FromArgb(0x56, 0xB4, 0xE9)  // Okabe-Ito sky blue
                : Color.FromArgb(0x58, 0xA6, 0xFF); // #58A6FF telemetry blue
        }

        public static Color AccentColor(bool colorblind)
        {
            return colorblind
                ? Color.FromArgb(0xE6, 0x9F, 0x00)  // Okabe-Ito orange
                : Amber;
        }

        public static Color AccentBrightColor(bool colorblind)
        {
            return colorblind
                ? Color.FromArgb(0xF0, 0xAC, 0x1A)
                : AmberBright;
        }

        public static Color ShieldColor(bool colorblind)
        {
            return colorblind
                ? Color.FromArgb(0x56, 0xB4, 0xE9)  // Okabe-Ito sky blue
                : Color.FromArgb(0x48, 0xC0, 0xF0); // #48C0F0 shield cyan
        }

        public static Color PingDangerColor(bool colorblind)
        {
            return colorblind
                ? Color.FromArgb(0xCC, 0x79, 0xA7)  // Okabe-Ito reddish purple
                : Color.FromArgb(0xFF, 0x56, 0x56);
        }

        public static Color RaceColor(bool colorblind)
        {
            return colorblind
                ? Color.FromArgb(0xCC, 0x79, 0xA7)  // Okabe-Ito reddish purple
                : Color.FromArgb(0xC0, 0x84, 0xFC); // #C084FC bright violet
        }

        // --- Tactical Bar & Role Tokens (standard vs Okabe-Ito, neutral names) ---
        public static readonly Color DeficitBarBg = Color.FromArgb(0x11, 0x13, 0x18);    // #111318 missing health track
        public static readonly Color DarkDeficitFill = Color.FromArgb(0x28, 0x2E, 0x3A); // #282E3A ElvUI/Cell dark fill
        public static readonly Color DeadBarBg = Color.FromArgb(0x1C, 0x1F, 0x26);       // #1C1F26 dead/offline fill

        public static Color ShieldTrackBg(bool colorblind)
        {
            return colorblind ? Color.FromArgb(0x07, 0x11, 0x1A) : Color.FromArgb(0x07, 0x13, 0x1A);
        }

        public static Color HealthNominalBarColor(bool colorblind)
        {
            return colorblind ? Color.FromArgb(0x00, 0x72, 0x53) : Color.FromArgb(0x23, 0x6B, 0x52);
        }

        public static Color HealthWarnBarColor(bool colorblind)
        {
            return colorblind ? Color.FromArgb(0x9A, 0x8A, 0x12) : Color.FromArgb(0x9A, 0x66, 0x19);
        }

        public static Color HealthCritBarColor(bool colorblind)
        {
            return colorblind ? Color.FromArgb(0xA1, 0x45, 0x00) : Color.FromArgb(0x9E, 0x23, 0x23);
        }

        public static Color RoleBarColor(string roleCode, bool colorblind)
        {
            if (string.IsNullOrWhiteSpace(roleCode)) return Color.Empty;
            string code = roleCode.Trim().ToUpperInvariant();
            switch (code)
            {
                case "LEAD": return colorblind ? Color.FromArgb(0xB3, 0x7B, 0x00) : Color.FromArgb(0x9A, 0x65, 0x18);
                case "ESC":  return colorblind ? Color.FromArgb(0x00, 0x72, 0xB2) : Color.FromArgb(0x23, 0x5B, 0x8C);
                case "GUN":  return colorblind ? Color.FromArgb(0xA1, 0x59, 0x84) : Color.FromArgb(0x6E, 0x3E, 0x73);
                case "MED":  return colorblind ? Color.FromArgb(0x00, 0x7A, 0x59) : Color.FromArgb(0x1E, 0x6E, 0x54);
                case "FPS":  return colorblind ? Color.FromArgb(0x99, 0x5B, 0x2B) : Color.FromArgb(0x8C, 0x46, 0x2A);
                case "ENG":  return colorblind ? Color.FromArgb(0x39, 0x78, 0x9E) : Color.FromArgb(0x2F, 0x66, 0x6B);
                default:     return Color.Empty;
            }
        }

        // --- Surface Blending Helpers (opaque WinForms-safe) ---
        public static Color Blend(Color background, Color foreground, float amount)
        {
            if (amount <= 0f) return background;
            if (amount >= 1f) return foreground;
            int r = (int)Math.Round(background.R + ((foreground.R - background.R) * amount));
            int g = (int)Math.Round(background.G + ((foreground.G - background.G) * amount));
            int b = (int)Math.Round(background.B + ((foreground.B - background.B) * amount));
            return Color.FromArgb(ClampByte(r), ClampByte(g), ClampByte(b));
        }

        public static Color PillBg(Color stateColor)
        {
            return Blend(Surface1, stateColor, 0.14f);
        }

        public static Color PillBorder(Color stateColor)
        {
            return Blend(Border, stateColor, 0.45f);
        }

        public static Color DangerBg(bool colorblind)
        {
            return colorblind ? Color.FromArgb(0xA6, 0x4A, 0x00) : Danger;
        }

        public static Color DangerHoverBg(bool colorblind)
        {
            return colorblind ? Color.FromArgb(0xC2, 0x58, 0x00) : DangerHover;
        }

        public static Color ContrastText(Color background)
        {
            double luminance = ((0.299 * background.R) + (0.587 * background.G) + (0.114 * background.B)) / 255.0;
            return luminance >= 0.56 ? OnAmberText : TextPrimary;
        }

        private static int ClampByte(int value)
        {
            if (value < 0) return 0;
            if (value > 255) return 255;
            return value;
        }
    }
}

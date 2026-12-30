using System;
using System.Drawing;
using System.Windows.Forms;

namespace Apsil.Agent.App.Theme
{
    /// <summary>
    /// Central DPI and user UI scale helper for WinForms desktop windows (1080p to 4K 200%).
    /// </summary>
    public static class UiScale
    {
        public const double MinUserScale = 0.90;
        public const double MaxUserScale = 1.30;

        private static double _userUiScale = 1.0;

        /// <summary>
        /// Optional user multiplier. 0.0 means Auto (1.0x Windows DPI). Clamped to [0.90, 1.30] when &gt; 0.
        /// </summary>
        public static double UserUiScale
        {
            get { return _userUiScale; }
            set { _userUiScale = NormalizeUserScale(value); }
        }

        public static double NormalizeUserScale(double raw)
        {
            if (double.IsNaN(raw) || double.IsInfinity(raw) || raw <= 0.01) return 1.0;
            if (raw < MinUserScale) return MinUserScale;
            if (raw > MaxUserScale) return MaxUserScale;
            return raw;
        }

        public static float Factor(Control c)
        {
            float dpi = 96f;
            if (c != null)
            {
                try
                {
                    if (c.DeviceDpi > 0) dpi = c.DeviceDpi;
                }
                catch { }
            }
            return Math.Max(0.85f, (dpi / 96f) * (float)NormalizeUserScale(_userUiScale));
        }

        public static int S(Control c, int px)
        {
            if (px == 0) return 0;
            int scaled = (int)Math.Round(px * Factor(c));
            return px > 0 ? Math.Max(1, scaled) : Math.Min(-1, scaled);
        }

        public static float Sf(Control c, float px)
        {
            if (Math.Abs(px) < 0.0001f) return 0f;
            float scaled = px * Factor(c);
            return px > 0f ? Math.Max(0.5f, scaled) : Math.Min(-0.5f, scaled);
        }

        public static Size S(Control c, int width, int height)
        {
            return new Size(S(c, width), S(c, height));
        }

        public static Padding P(Control c, int left, int top, int right, int bottom)
        {
            return new Padding(S(c, left), S(c, top), S(c, right), S(c, bottom));
        }
    }
}

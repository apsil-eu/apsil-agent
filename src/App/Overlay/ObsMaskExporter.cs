using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Overlay
{
    /// <summary>
    /// ARB-05 Option 1 OBS Streamer helper: resolves exact VirtualOcrBounds (+ Cloak margin),
    /// formats copyable X, Y, W/L, H coordinates, and generates a 100% opaque PNG cover mask
    /// matching exact pixel dimensions for OBS Game Capture / Window Capture scenes.
    /// </summary>
    public static class ObsMaskExporter
    {
        public static Rectangle ResolveEffectiveCloakBounds(Rectangle virtualOcrBounds, CaptureRegionConfig captureRegion, int marginPx)
        {
            Rectangle baseRect;
            if (!virtualOcrBounds.IsEmpty && virtualOcrBounds.Width >= 16 && virtualOcrBounds.Height >= 16)
            {
                baseRect = virtualOcrBounds;
            }
            else if (captureRegion != null && captureRegion.Width >= 16 && captureRegion.Height >= 16)
            {
                baseRect = new Rectangle(captureRegion.X, captureRegion.Y, captureRegion.Width, captureRegion.Height);
            }
            else
            {
                baseRect = new Rectangle(1190, 0, 730, 389);
            }

            int m = Math.Max(0, Math.Min(DisplayInfoCloakConfig.MaxMarginPx, marginPx));
            int left = baseRect.X >= 0 ? Math.Max(0, baseRect.X - m) : (baseRect.X - m);
            int top = baseRect.Y >= 0 ? Math.Max(0, baseRect.Y - m) : (baseRect.Y - m);
            int right = baseRect.Right + m;
            int bottom = baseRect.Bottom + m;
            return new Rectangle(left, top, Math.Max(64, right - left), Math.Max(64, bottom - top));
        }

        public static string FormatObsCoordinates(Rectangle bounds, string lang)
        {
            bool fr = string.Equals(UiStrings.NormalizeLang(lang), "fr", StringComparison.Ordinal);
            return string.Format(
                CultureInfo.InvariantCulture,
                fr ? "X={0}, Y={1}, L={2}, H={3}" : "X={0}, Y={1}, W={2}, H={3}",
                bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }

        public static string FormatObsClipboardText(Rectangle bounds, string lang)
        {
            bool fr = string.Equals(UiStrings.NormalizeLang(lang), "fr", StringComparison.Ordinal);
            return string.Format(
                CultureInfo.InvariantCulture,
                fr
                    ? "OBS DisplayInfo Mask | X={0}, Y={1}, L={2}, H={3} (Position: {0},{1} | Taille: {2}x{3})"
                    : "OBS DisplayInfo Mask | X={0}, Y={1}, W={2}, H={3} (Position: {0},{1} | Size: {2}x{3})",
                bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }

        public static Rectangle ResolveTopBannerObsBounds(Rectangle virtualOcrBounds, CaptureRegionConfig captureRegion, int marginPx)
        {
            Rectangle full = ResolveEffectiveCloakBounds(virtualOcrBounds, captureRegion, marginPx);
            // Covers top lines of r_DisplayInfo (Client: <name> Id:, Zones, Session:, ShardId:, Server:) ~48% height
            int bannerH = (int)Math.Round(full.Height * 0.48);
            bannerH = Math.Max(Math.Min(full.Height, 108), Math.Min(full.Height, Math.Min(260, bannerH)));
            return new Rectangle(full.X, full.Y, full.Width, Math.Max(32, bannerH));
        }

        public static string SuggestPngFileName(Rectangle bounds)
        {
            return string.Format(CultureInfo.InvariantCulture, "apsil_obs_mask_{0}x{1}.png",
                Math.Max(16, bounds.Width), Math.Max(16, bounds.Height));
        }

        public static string SuggestTopBannerPngFileName(Rectangle bounds)
        {
            return string.Format(CultureInfo.InvariantCulture, "apsil_obs_banner_{0}x{1}.png",
                Math.Max(16, bounds.Width), Math.Max(16, bounds.Height));
        }

        public static Bitmap CreateOpaqueMaskBitmap(int width, int height, bool colorblind = false)
        {
            int w = Math.Max(16, Math.Min(7680, width));
            int h = Math.Max(16, Math.Min(4320, height));
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(255, ApsilPalette.BgCanvas));
                using (Pen border = new Pen(Color.FromArgb(255, ApsilPalette.Border), 1f))
                {
                    g.DrawRectangle(border, 0, 0, w - 1, h - 1);
                }
                int arm = Math.Min(16, Math.Min(w, h) / 4);
                if (arm >= 4)
                {
                    Color accent = Color.FromArgb(255, ApsilPalette.AccentColor(colorblind));
                    using (Pen cp = new Pen(accent, 2f))
                    {
                        g.DrawLine(cp, 1, 1, 1 + arm, 1);
                        g.DrawLine(cp, 1, 1, 1, 1 + arm);
                        g.DrawLine(cp, w - 2 - arm, 1, w - 2, 1);
                        g.DrawLine(cp, w - 2, 1, w - 2, 1 + arm);
                        g.DrawLine(cp, 1, h - 2 - arm, 1, h - 2);
                        g.DrawLine(cp, 1, h - 2, 1 + arm, h - 2);
                        g.DrawLine(cp, w - 2 - arm, h - 2, w - 2, h - 2);
                        g.DrawLine(cp, w - 2, h - 2 - arm, w - 2, h - 2);
                    }
                }
            }
            return bmp;
        }

        public static void ExportOpaqueMaskPng(Rectangle bounds, string filePath, bool colorblind = false)
        {
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("Output file path is required.", nameof(filePath));
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            using (Bitmap bmp = CreateOpaqueMaskBitmap(bounds.Width, bounds.Height, colorblind))
            {
                bmp.Save(filePath, ImageFormat.Png);
            }
        }
    }
}

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace Apsil.Agent.Tests
{
    public static class SyntheticTestFixtures
    {
        public const string SampleClientName = "Viper";
        public const string SampleClientId = "294258736415";
        public const string SampleShipZone = "ANVL_Hornet_F7A_Mk2_200000303986";
        public const string SamplePlanet = "stanton4";

        public static readonly string[] SampleDisplayInfoLines = new string[]
        {
            "Client: Viper Id: 294258736415",
            "CamDir: 92 4 -35 FOV: 71 Focal: 3.00 FStop: 64.0",
            "Zone: ANVL_Hornet_F7A_Mk2_200000303986 Pos: 0.00m 5.06m 0.47m",
            "Zone: SolarSystem_2000000001574 Pos: 20243760.3000km 33468394.5000km -17085.6000km",
            "Server: pub_euw1b_alpha_500 (30.0 Hz)",
            "Planet:stanton4 (Load Complete)",
            "CamPos Planet Zone: -811597.543805 578733.512772 -103952.351270",
            "Radius: 1000000.000000 ElevationUnderCam: 682.500000 Altitude 1529.624878",
            "UniverseTime: Thu Oct 27 07:31:05 2991",
            "Current player location : Stanton4"
        };

        public static Bitmap CreateDisplayInfoBitmap(string[] lines = null, int width = 760, int height = 220)
        {
            string[] textLines = lines ?? SampleDisplayInfoLines;
            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            bmp.SetResolution(96f, 96f);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(255, 8, 12, 16));
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (Font font = CreateMonoFont(10.0f, FontStyle.Regular))
                using (SolidBrush shadow = new SolidBrush(Color.FromArgb(255, 0, 0, 0)))
                using (SolidBrush brush = new SolidBrush(Color.FromArgb(255, 245, 248, 250)))
                {
                    float y = 16.0f;
                    float lineHeight = 16.0f;
                    for (int i = 0; i < textLines.Length; i++)
                    {
                        g.DrawString(textLines[i], font, shadow, 15.0f, y + 1.0f);
                        g.DrawString(textLines[i], font, brush, 14.0f, y);
                        y += lineHeight;
                    }
                }
            }
            return bmp;
        }

        public static byte[] CreateDisplayInfoPngBytes(string[] lines = null)
        {
            using (Bitmap bmp = CreateDisplayInfoBitmap(lines))
            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        private static Font CreateMonoFont(float sizePt, FontStyle style)
        {
            string[] candidates = new string[] { "Consolas", "Lucida Console", "Courier New" };
            for (int i = 0; i < candidates.Length; i++)
            {
                try
                {
                    Font f = new Font(candidates[i], sizePt, style, GraphicsUnit.Point);
                    if (string.Equals(f.Name, candidates[i], StringComparison.OrdinalIgnoreCase))
                    {
                        return f;
                    }
                    f.Dispose();
                }
                catch { }
            }
            return new Font(FontFamily.GenericMonospace, sizePt, style, GraphicsUnit.Point);
        }
    }
}

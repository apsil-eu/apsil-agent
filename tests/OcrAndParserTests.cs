using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;

namespace Apsil.Agent.Tests
{
    public static class OcrAndParserTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("Ocr.ReferenceSampleJpgFullExtraction", delegate()
            {
                TestReferenceSampleJpg(repoRoot);
            });

            ctx.Run("Ocr.BrightCockpitAdaptiveLocalContrast", delegate()
            {
                TestBrightCockpitAdaptiveLocalContrast(repoRoot);
            });

            ctx.Run("Ocr.SyntheticMultiResolutionFrames", delegate()
            {
                TestSyntheticMultiResolutionBitmaps();
            });

            ctx.Run("Parser.OcrNoiseNormalization", delegate()
            {
                TestParserOcrNoiseNormalization();
            });

            ctx.Run("Ocr.DisplayInfo4SyntheticAndRnMisreadRegression", delegate()
            {
                TestDisplayInfo4AndRnMisreadRegression();
            });

            ctx.Run("Parser.V011LiveCaptureRegressions", delegate()
            {
                TestV011LiveCaptureRegressions();
            });

            ctx.Run("Parser.V012PlanetSolarAndShipZoneCleanup", delegate()
            {
                TestV012PlanetSolarAndShipZoneCleanup();
            });

            ctx.Run("Parser.ZoneRootMainMenuAndUnits", delegate()
            {
                TestZoneRootMainMenuAndUnits();
            });

            ctx.Run("Ocr.CentralDeadBandCroppingAndSinglePassLatency", delegate()
            {
                TestCentralDeadBandCroppingAndSinglePassLatency();
            });

            ctx.Run("Parser.V022TruncatedCamPosEndAnchor", delegate()
            {
                TestV022TruncatedCamPosEndAnchor();
            });

            ctx.Run("Parser.V022CamDirRecoveryAndTrailingNoise", delegate()
            {
                TestV022CamDirRecoveryAndTrailingNoise();
            });

            ctx.Run("Ocr.V023ExtremeGlareAndColoredGlareRecovery", delegate()
            {
                TestV023ExtremeGlareAndColoredGlareRecovery();
            });

            ctx.Run("Parser.V023GluedNegativeAndUnicodeDashCoords", delegate()
            {
                TestV023GluedNegativeAndUnicodeDashCoords();
            });

            ctx.Run("Ocr.V023AutoDetectDisplayInfoRegionMultiRes", delegate()
            {
                TestV023AutoDetectDisplayInfoRegionMultiRes();
            });

            ctx.Run("Ocr.AdaptiveContrastBufferReuseWidthChange", delegate()
            {
                TestAdaptiveContrastBufferReuseWidthChange();
            });

            ctx.Run("Parser.V030FovAnchoredCamDirPreservesGluedMinus", delegate()
            {
                TestV030FovAnchoredCamDirPreservesGluedMinus();
            });
        }

        private static void TestReferenceSampleJpg(string repoRoot)
        {
            using (WinRtDisplayInfoOcrEngine engine = new WinRtDisplayInfoOcrEngine("en-US", true))
            using (Bitmap bmp = RenderDisplayInfoForWinRtTest(1100, 520, 14.0f, SyntheticTestFixtures.SampleDisplayInfoLines))
            {
                IList<string> lines = engine.RecognizeLines(bmp);
                if (lines == null || lines.Count == 0)
                {
                    throw new InvalidOperationException("OCR returned 0 lines for synthetic displayinfo fixture");
                }

                DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines);

                AssertEqual(SyntheticTestFixtures.SampleClientName, snap.ClientName, "ClientName");
                AssertEqual(SyntheticTestFixtures.SampleClientId, snap.ClientId, "ClientId");

                AssertTrue(snap.CamDir != null, "CamDir != null");
                AssertClose(92.0, snap.CamDir.X, 0.5, "CamDir.X");
                AssertClose(4.0, snap.CamDir.Y, 0.5, "CamDir.Y");
                AssertClose(-35.0, snap.CamDir.Z, 0.5, "CamDir.Z");

                AssertTrue(snap.FovDeg.HasValue, "FovDeg.HasValue");
                AssertClose(71.0, snap.FovDeg.Value, 0.5, "FovDeg");

                AssertTrue(!string.IsNullOrEmpty(snap.ShipZone), "ShipZone non-empty");
                if (!MatchesWildcard(snap.ShipZone, "ANVL*Hornet*200000303986"))
                {
                    throw new InvalidOperationException("ShipZone mismatch: " + snap.ShipZone);
                }

                AssertTrue(snap.ShipLocalPosM != null, "ShipLocalPosM != null");
                AssertClose(0.00, snap.ShipLocalPosM.X, 0.01, "ShipLocalPosM.X");
                AssertClose(5.06, snap.ShipLocalPosM.Y, 0.01, "ShipLocalPosM.Y");
                AssertClose(0.47, snap.ShipLocalPosM.Z, 0.01, "ShipLocalPosM.Z");

                AssertEqual("stanton4", snap.Planet, "Planet");
                AssertEqual("PLANET_FIXED", snap.WorldFrame, "WorldFrame");

                AssertTrue(snap.WorldPosM != null, "WorldPosM != null");
                AssertClose(-811597.543805, snap.WorldPosM.X, 0.01, "WorldPosM.X");
                AssertClose(578733.512772, snap.WorldPosM.Y, 0.01, "WorldPosM.Y");
                AssertClose(-103952.351270, snap.WorldPosM.Z, 0.01, "WorldPosM.Z");

                AssertTrue(snap.ElevationUnderCamM.HasValue, "ElevationUnderCamM.HasValue");
                AssertClose(682.5, snap.ElevationUnderCamM.Value, 0.01, "ElevationUnderCamM");

                AssertTrue(snap.AltitudeM.HasValue, "AltitudeM.HasValue");
                AssertClose(1529.624878, snap.AltitudeM.Value, 0.01, "AltitudeM");
            }
        }

        private static Bitmap RenderDisplayInfoForWinRtTest(int width, int height, float fontSizePt, string[] lines)
        {
            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            bmp.SetResolution(96f, 96f);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(255, 10, 14, 18));
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (Font font = new Font("Consolas", fontSizePt, FontStyle.Regular, GraphicsUnit.Point))
                using (Brush textBrush = new SolidBrush(Color.FromArgb(255, 250, 252, 255)))
                {
                    float y = 14.0f;
                    float step = font.GetHeight(g) + 6.0f;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        g.DrawString(lines[i], font, textBrush, 14.0f, y);
                        y += step;
                    }
                }
            }
            return bmp;
        }

        private sealed class BrightCockpitCase
        {
            public string Name;
            public Bitmap Image;
            public Vec3 ExpectedWorldPos;
            public Vec3 ExpectedShipLocalPos;
            public bool RequireShipLocal;
        }

        private static void TestBrightCockpitAdaptiveLocalContrast(string repoRoot)
        {
            Vec3 sampleWorldExpected = new Vec3(-811597.543805, 578733.512772, -103952.351270);
            List<BrightCockpitCase> cases = new List<BrightCockpitCase>(8);

            try
            {
                using (Bitmap sampleSrc = RenderBrightCockpitBitmap(
                    730, 389, 11.5f,
                    SyntheticTestFixtures.SampleDisplayInfoLines,
                    Color.FromArgb(255, 8, 12, 16),
                    Color.FromArgb(255, 8, 12, 16),
                    Color.FromArgb(255, 250, 252, 255),
                    0.0))
                {
                    // 1-4: Composited bright/mixed cockpit backgrounds over synthetic r_DisplayInfo bitmap
                    BrightCockpitCase c1 = new BrightCockpitCase();
                    c1.Name = "SampleComposite.CanopyGlareLower45";
                    c1.Image = CompositeBrightCockpitOverSample(sampleSrc, 0.55, 1.00, false, Color.FromArgb(255, 208, 214, 222), Color.FromArgb(255, 248, 250, 252));
                    c1.ExpectedWorldPos = sampleWorldExpected;
                    cases.Add(c1);

                    BrightCockpitCase c2 = new BrightCockpitCase();
                    c2.Name = "SampleComposite.BrightMfdBandLower55";
                    c2.Image = CompositeBrightCockpitOverSample(sampleSrc, 0.45, 1.00, false, Color.FromArgb(255, 170, 208, 216), Color.FromArgb(255, 246, 252, 255));
                    c2.ExpectedWorldPos = sampleWorldExpected;
                    cases.Add(c2);

                    BrightCockpitCase c3 = new BrightCockpitCase();
                    c3.Name = "SampleComposite.MixedStrutAndSky";
                    c3.Image = CompositeBrightCockpitOverSample(sampleSrc, 0.00, 1.00, true, Color.FromArgb(255, 198, 205, 212), Color.FromArgb(255, 248, 250, 252));
                    c3.ExpectedWorldPos = sampleWorldExpected;
                    cases.Add(c3);

                    BrightCockpitCase c4 = new BrightCockpitCase();
                    c4.Name = "SampleComposite.FullBrightHorizon";
                    c4.Image = CompositeBrightCockpitOverSample(sampleSrc, 0.12, 1.00, false, Color.FromArgb(255, 190, 198, 208), Color.FromArgb(255, 248, 250, 252));
                    c4.ExpectedWorldPos = sampleWorldExpected;
                    cases.Add(c4);
                }

                // 5-8: Synthetic bright-cockpit fixtures (730x389 crop, ~11.5pt bright HUD text over 160..215 background)
                string[] stdLines = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: 92 4 -35 FOV: 71 Focal: 3.00 FStop: 64.0",
                    "Zone: ANVL_Hornet_F7A_Mk2_200000303986 Pos: 0.00m 5.06m 0.47m",
                    "Zone: SolarSystem_2000000001574 Pos: 20243760.3000km 33468394.5000km -17085.6000km",
                    "Server: pub_euw1b_sc_alpha_500 (30.0 Hz)",
                    "FPS: 62.5 (16.0 ms)",
                    "Current player location : Stanton4",
                    "Planet:stanton4  (Load Complete)",
                    "CamPos Planet Zone: -811597.543805 578733.512772 -103952.351270",
                    "Radius: 1000000.000000 ElevationUnderCam: 682.500000 Altitude 1529.624878"
                };

                BrightCockpitCase s1 = new BrightCockpitCase();
                s1.Name = "Synthetic.LightGrayCanopy";
                s1.Image = RenderBrightCockpitBitmap(730, 389, 11.5f, stdLines,
                    Color.FromArgb(255, 192, 196, 202), Color.FromArgb(255, 192, 196, 202),
                    Color.FromArgb(255, 248, 250, 252), 0.0);
                s1.ExpectedWorldPos = sampleWorldExpected;
                cases.Add(s1);

                BrightCockpitCase s2 = new BrightCockpitCase();
                s2.Name = "Synthetic.CyanMfdCanopy";
                s2.Image = RenderBrightCockpitBitmap(730, 389, 11.5f, stdLines,
                    Color.FromArgb(255, 162, 206, 214), Color.FromArgb(255, 162, 206, 214),
                    Color.FromArgb(255, 244, 252, 255), 0.0);
                s2.ExpectedWorldPos = sampleWorldExpected;
                cases.Add(s2);

                BrightCockpitCase s3 = new BrightCockpitCase();
                s3.Name = "Synthetic.AmberSunlitCanopy";
                s3.Image = RenderBrightCockpitBitmap(730, 389, 11.5f, stdLines,
                    Color.FromArgb(255, 212, 186, 144), Color.FromArgb(255, 212, 186, 144),
                    Color.FromArgb(255, 252, 250, 240), 0.0);
                s3.ExpectedWorldPos = sampleWorldExpected;
                cases.Add(s3);

                // Critical mixed-strut case: Zone: <Ship_ID> Pos: on dark strut (top 52%), CamPos Planet Zone on bright glare (bottom 48%)
                string[] mixedLines = new string[]
                {
                    "Client: skollatine Id: 204100509301",
                    "CamDir: 45 -12 88 FOV: 75 Focal: 3.00 FStop: 64.0",
                    "Zone: ANVL_Hornet_F7A_Mk2_200000303986 Pos: 1.25m -2.50m 3.75m",
                    "Server: pub_euw1b_sc_alpha_500 (30.0 Hz)",
                    "FPS: 60.0 (16.6 ms)",
                    "Phys: 3.1 ms",
                    "Render: 8.2 ms",
                    "Current player location : Stanton4",
                    "Planet:stanton4  (Load Complete)",
                    "CamPos Planet Zone: -55123.456789 44210.987654 -1200.500000",
                    "Radius: 1000000.000000 ElevationUnderCam: 150.250000 Altitude 950.750000"
                };

                BrightCockpitCase s4 = new BrightCockpitCase();
                s4.Name = "Synthetic.DarkStrutShipLocalAndBrightGlarePlanet";
                s4.Image = RenderBrightCockpitBitmap(730, 389, 11.5f, mixedLines,
                    Color.FromArgb(255, 18, 22, 28), Color.FromArgb(255, 202, 208, 215),
                    Color.FromArgb(255, 248, 250, 252), 0.52);
                s4.ExpectedWorldPos = new Vec3(-55123.456789, 44210.987654, -1200.500000);
                s4.ExpectedShipLocalPos = new Vec3(1.25, -2.50, 3.75);
                s4.RequireShipLocal = true;
                cases.Add(s4);

                int adaptiveSuccesses = 0;
                int legacySuccesses = 0;
                List<string> details = new List<string>(cases.Count);

                using (WinRtDisplayInfoOcrEngine adaptiveEngine = new WinRtDisplayInfoOcrEngine("en-US", true))
                {
                    OcrEngine rawWinRt = CreateLegacyWinRtEngine("en-US");

                    for (int i = 0; i < cases.Count; i++)
                    {
                        BrightCockpitCase tc = cases[i];
                        DisplayInfoSnapshot adaptSnap = DisplayInfoParser.ParseLines(adaptiveEngine.RecognizeLines(tc.Image));
                        bool adaptOk = IsWorldPosMatch(adaptSnap, tc.ExpectedWorldPos, 0.5);
                        if (tc.RequireShipLocal)
                        {
                            AssertTrue(adaptSnap.ShipLocalPosM != null, tc.Name + " must also extract ShipLocalPosM on dark strut");
                            AssertClose(tc.ExpectedShipLocalPos.X, adaptSnap.ShipLocalPosM.X, 0.1, tc.Name + " ShipLocal.X");
                            AssertClose(tc.ExpectedShipLocalPos.Y, adaptSnap.ShipLocalPosM.Y, 0.1, tc.Name + " ShipLocal.Y");
                            AssertClose(tc.ExpectedShipLocalPos.Z, adaptSnap.ShipLocalPosM.Z, 0.1, tc.Name + " ShipLocal.Z");
                            AssertTrue(adaptOk, tc.Name + " must extract WorldPosM over bright glare even when ShipLocalPosM succeeded on dark strut");
                        }
                        if (adaptOk) adaptiveSuccesses++;

                        IList<string> legacyLines = RunLegacyBaselineOcr(rawWinRt, tc.Image);
                        DisplayInfoSnapshot legacySnap = DisplayInfoParser.ParseLines(legacyLines);
                        bool legacyOk = IsWorldPosMatch(legacySnap, tc.ExpectedWorldPos, 0.5);
                        if (legacyOk) legacySuccesses++;

                        details.Add(tc.Name + " [adaptive=" + (adaptOk ? "OK" : "FAIL") + ", legacy=" + (legacyOk ? "OK" : "FAIL") + "]");
                    }

                    // Blank / black frame must complete quickly with 0 lines and zero errors
                    using (Bitmap blankBmp = new Bitmap(730, 389, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(blankBmp))
                        {
                            g.Clear(Color.Black);
                        }
                        Stopwatch blankSw = Stopwatch.StartNew();
                        IList<string> blankLines = adaptiveEngine.RecognizeLines(blankBmp);
                        blankSw.Stop();
                        AssertEqual(0, blankLines != null ? blankLines.Count : 0, "Blank black frame returns 0 lines");
                        AssertTrue(blankSw.ElapsedMilliseconds < 1000,
                            "Blank frame must complete quickly without retry stall, took " + blankSw.ElapsedMilliseconds + " ms");
                    }
                }

                double adaptiveRate = (double)adaptiveSuccesses / (double)cases.Count;
                double legacyRate = (double)legacySuccesses / (double)cases.Count;
                Console.WriteLine("    [BrightCockpit] Adaptive world_pos_m=" + adaptiveSuccesses + "/" + cases.Count +
                                  " (" + (adaptiveRate * 100.0).ToString("F1", CultureInfo.InvariantCulture) + "%), Legacy baseline=" +
                                  legacySuccesses + "/" + cases.Count +
                                  " (" + (legacyRate * 100.0).ToString("F1", CultureInfo.InvariantCulture) + "%)");

                AssertTrue(adaptiveRate >= 0.85,
                    "Bright-cockpit world_pos_m extraction rate must be >= 85%, got " +
                    adaptiveSuccesses + "/" + cases.Count + ": " + string.Join("; ", details.ToArray()));
                AssertTrue(adaptiveSuccesses > legacySuccesses,
                    "Adaptive local-contrast OCR must measurably outperform legacy non-adaptive baseline (" +
                    adaptiveSuccesses + " vs " + legacySuccesses + "): " + string.Join("; ", details.ToArray()));
            }
            finally
            {
                for (int i = 0; i < cases.Count; i++)
                {
                    if (cases[i] != null && cases[i].Image != null)
                    {
                        cases[i].Image.Dispose();
                    }
                }
            }
        }

        private static bool IsWorldPosMatch(DisplayInfoSnapshot snap, Vec3 expected, double tol)
        {
            if (snap == null || snap.WorldPosM == null || expected == null) return false;
            return Math.Abs(snap.WorldPosM.X - expected.X) <= tol &&
                   Math.Abs(snap.WorldPosM.Y - expected.Y) <= tol &&
                   Math.Abs(snap.WorldPosM.Z - expected.Z) <= tol;
        }

        private static Bitmap CompositeBrightCockpitOverSample(
            Bitmap src,
            double startYRatio,
            double endYRatio,
            bool mixedStrutMask,
            Color glareColor,
            Color textColor)
        {
            int w = src.Width;
            int h = src.Height;
            Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            int y0 = (int)(h * startYRatio);
            int y1 = (int)(h * endYRatio);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = src.GetPixel(x, y);
                    bool inBrightRegion = (y >= y0 && y <= y1);
                    if (mixedStrutMask)
                    {
                        // Diagonal dark strut across left/top-center + bright sky across ~62% of frame
                        bool isStrut = (x < (int)(w * 0.28) && y < (int)(h * 0.72)) || (y < (int)(h * 0.22));
                        inBrightRegion = !isStrut;
                    }

                    if (!inBrightRegion)
                    {
                        dst.SetPixel(x, y, c);
                        continue;
                    }

                    int origLum = (77 * c.R + 150 * c.G + 29 * c.B) >> 8;
                    double t = (origLum - 115.0) / 110.0;
                    if (t < 0.0) t = 0.0;
                    if (t > 1.0) t = 1.0;

                    int wave = ((x * 3 + y * 5) % 17) - 8;
                    int bgR = ClampByte(glareColor.R + wave);
                    int bgG = ClampByte(glareColor.G + wave);
                    int bgB = ClampByte(glareColor.B + wave);

                    int outR = ClampByte((int)Math.Round(bgR * (1.0 - t) + textColor.R * t));
                    int outG = ClampByte((int)Math.Round(bgG * (1.0 - t) + textColor.G * t));
                    int outB = ClampByte((int)Math.Round(bgB * (1.0 - t) + textColor.B * t));
                    dst.SetPixel(x, y, Color.FromArgb(255, outR, outG, outB));
                }
            }

            return dst;
        }

        private static Bitmap RenderBrightCockpitBitmap(
            int width,
            int height,
            float fontSizePt,
            string[] lines,
            Color topBg,
            Color bottomBg,
            Color textColor,
            double splitYRatio)
        {
            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            bmp.SetResolution(96f, 96f);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.None;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                int splitY = (int)(height * splitYRatio);
                if (splitY > 0)
                {
                    using (Brush bTop = new SolidBrush(topBg))
                    {
                        g.FillRectangle(bTop, 0, 0, width, splitY);
                    }
                }
                if (splitY < height)
                {
                    using (Brush bBot = new SolidBrush(bottomBg))
                    {
                        g.FillRectangle(bBot, 0, splitY, width, height - splitY);
                    }
                    // Subtle canopy/MFD glare lines in the bright band without obscuring characters
                    using (Pen glarePen = new Pen(Color.FromArgb(30, 255, 255, 255), 1.0f))
                    {
                        for (int gx = 40; gx < width; gx += 140)
                        {
                            g.DrawLine(glarePen, gx, splitY, gx + 45, height);
                        }
                    }
                }

                using (Font font = new Font("Verdana", fontSizePt, FontStyle.Regular, GraphicsUnit.Point))
                using (Brush textBrush = new SolidBrush(textColor))
                {
                    float y = 12.0f;
                    float step = font.GetHeight(g) + 5.0f;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        g.DrawString(lines[i], font, textBrush, 14.0f, y);
                        y += step;
                    }
                }
            }
            return bmp;
        }

        private static int ClampByte(int v)
        {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return v;
        }

        private static IList<string> RunLegacyBaselineOcr(OcrEngine engine, Bitmap srcBmp)
        {
            int width = srcBmp.Width;
            int height = srcBmp.Height;
            byte[] srcBgra = ExtractBgraTestBytes(srcBmp, width, height);

            // Legacy IsDarkBackground (single global threshold lum >= 145 in > 50% of samples)
            int pixelCount = width * height;
            int step = Math.Max(1, pixelCount / 4096);
            int samples = 0;
            int brightSamples = 0;
            for (int i = 0; i < pixelCount; i += step)
            {
                int p = i * 4;
                int lum = (77 * srcBgra[p + 2] + 150 * srcBgra[p + 1] + 29 * srcBgra[p]) >> 8;
                if (lum >= 145) brightSamples++;
                samples++;
            }
            bool darkBg = samples == 0 || (brightSamples * 2) <= samples;

            byte[] grayBgra = new byte[pixelCount * 4];
            for (int i = 0; i < pixelCount; i++)
            {
                int p = i * 4;
                int b = srcBgra[p];
                int g = srcBgra[p + 1];
                int r = srcBgra[p + 2];
                int lum = (77 * r + 150 * g + 29 * b) >> 8;
                int peak = r >= g ? (r >= b ? r : b) : (g >= b ? g : b);
                int signal = (lum + peak) >> 1;
                byte val;
                if (darkBg)
                {
                    int stretched = (signal <= 75) ? 0 : (signal >= 225 ? 255 : ((signal - 75) * 255) / 150);
                    val = (byte)(255 - stretched);
                }
                else
                {
                    val = (byte)lum;
                }
                grayBgra[p] = val;
                grayBgra[p + 1] = val;
                grayBgra[p + 2] = val;
                grayBgra[p + 3] = 255;
            }

            byte[] ocrBgra = grayBgra;
            int ocrW = width;
            int ocrH = height;
            if (height < 420)
            {
                ocrW = Math.Max(1, (int)(width * 1.5));
                ocrH = Math.Max(1, (int)(height * 1.5));
                using (Bitmap tmpSrc = CreateBitmapFromBgraTest(grayBgra, width, height))
                using (Bitmap scaled = new Bitmap(ocrW, ocrH, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(scaled))
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.SmoothingMode = SmoothingMode.None;
                        g.DrawImage(tmpSrc, new Rectangle(0, 0, ocrW, ocrH), new Rectangle(0, 0, width, height), GraphicsUnit.Pixel);
                    }
                    ocrBgra = ExtractBgraTestBytes(scaled, ocrW, ocrH);
                }
            }

            IBuffer buf = CryptographicBuffer.CreateFromByteArray(ocrBgra);
            using (SoftwareBitmap swBmp = SoftwareBitmap.CreateCopyFromBuffer(buf, BitmapPixelFormat.Bgra8, ocrW, ocrH, BitmapAlphaMode.Ignore))
            {
                OcrResult res = engine.RecognizeAsync(swBmp).AsTask().GetAwaiter().GetResult();
                List<string> lines = new List<string>();
                if (res != null && res.Lines != null)
                {
                    for (int i = 0; i < res.Lines.Count; i++)
                    {
                        if (res.Lines[i] != null && !string.IsNullOrWhiteSpace(res.Lines[i].Text))
                        {
                            lines.Add(res.Lines[i].Text.Trim());
                        }
                    }
                }
                return lines;
            }
        }

        private static OcrEngine CreateLegacyWinRtEngine(string languageTag)
        {
            try
            {
                Language lang = new Language(languageTag);
                OcrEngine eng = OcrEngine.TryCreateFromLanguage(lang);
                if (eng != null) return eng;
            }
            catch
            {
            }
            OcrEngine fb = OcrEngine.TryCreateFromUserProfileLanguages();
            if (fb != null) return fb;
            throw new InvalidOperationException("Unable to create legacy OcrEngine.");
        }

        private static byte[] ExtractBgraTestBytes(Bitmap bitmap, int width, int height)
        {
            byte[] result = new byte[width * height * 4];
            BitmapData bd = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int rowBytes = width * 4;
                if (bd.Stride == rowBytes)
                {
                    Marshal.Copy(bd.Scan0, result, 0, result.Length);
                }
                else
                {
                    for (int y = 0; y < height; y++)
                    {
                        IntPtr rowPtr = new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride);
                        Marshal.Copy(rowPtr, result, y * rowBytes, rowBytes);
                    }
                }
            }
            finally
            {
                bitmap.UnlockBits(bd);
            }
            return result;
        }

        private static Bitmap CreateBitmapFromBgraTest(byte[] bgra, int width, int height)
        {
            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int rowBytes = width * 4;
                if (bd.Stride == rowBytes)
                {
                    Marshal.Copy(bgra, 0, bd.Scan0, bgra.Length);
                }
                else
                {
                    for (int y = 0; y < height; y++)
                    {
                        IntPtr rowPtr = new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride);
                        Marshal.Copy(bgra, y * rowBytes, rowPtr, rowBytes);
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }
            return bmp;
        }

        private static void TestSyntheticMultiResolutionBitmaps()
        {
            using (WinRtDisplayInfoOcrEngine engine = new WinRtDisplayInfoOcrEngine("en-US", true))
            {
                // 1) 1080p scale (~11.5pt font) - PLANET_FIXED + SHIP_LOCAL
                string[] planetFixed1080 = new string[]
                {
                    "Client: pilot01 Id: 100200300400",
                    "CamDir: 45 -12 88 FOV: 85 Focal: 3.00 FStop: 64.0",
                    "Zone: ANVL_Hornet_F7A_Mk2_200000303986 Pos: 1.25m -2.50m 3.75m",
                    "Zone: SolarSystem_2000000001574 Pos: 100.0000km 200.0000km -50.0000km",
                    "Current player location : Stanton4",
                    "Planet:stanton4  (Load Complete)",
                    "CamPos Planet Zone: -12345.678901 67890.123456 -321.000000",
                    "Radius: 1000000.000000 ElevationUnderCam: 150.250000 Altitude 950.750000"
                };
                using (Bitmap bmp1 = RenderDisplayInfoBitmap(760, 260, 11.5f, planetFixed1080))
                {
                    DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmp1));
                    AssertEqual("PLANET_FIXED", snap.WorldFrame, "1080p PLANET_FIXED frame");
                    AssertTrue(snap.WorldPosM != null, "1080p PLANET_FIXED WorldPosM");
                    AssertClose(-12345.678901, snap.WorldPosM.X, 0.05, "1080p WorldPosM.X");
                    AssertClose(67890.123456, snap.WorldPosM.Y, 0.05, "1080p WorldPosM.Y");
                    AssertClose(-321.0, snap.WorldPosM.Z, 0.05, "1080p WorldPosM.Z");
                    AssertTrue(snap.ShipLocalPosM != null, "1080p ShipLocalPosM");
                    AssertClose(1.25, snap.ShipLocalPosM.X, 0.05, "1080p ShipLocalPosM.X");
                    AssertClose(-2.50, snap.ShipLocalPosM.Y, 0.05, "1080p ShipLocalPosM.Y");
                    AssertClose(3.75, snap.ShipLocalPosM.Z, 0.05, "1080p ShipLocalPosM.Z");
                    AssertTrue(snap.CamDir != null, "1080p CamDir (lines=" + string.Join(" | ", snap.RawLines.ToArray()) + ")");
                    AssertClose(45.0, snap.CamDir.X, 0.5, "1080p CamDir.X");
                    AssertClose(-12.0, snap.CamDir.Y, 0.5, "1080p CamDir.Y");
                    AssertClose(88.0, snap.CamDir.Z, 0.5, "1080p CamDir.Z");
                    AssertTrue(snap.FovDeg.HasValue, "1080p FovDeg");
                    AssertClose(85.0, snap.FovDeg.Value, 0.5, "1080p FovDeg value");
                }

                // 2) 1440p scale (~15pt font) - SHIP_LOCAL only (WorldFrame NONE)
                string[] shipLocal1440 = new string[]
                {
                    "Client: crew_alpha Id: 9988776655",
                    "CamDir: -10 25 60 FOV: 75",
                    "Zone: RSI_Polaris_300000112233 Pos: -4.10m 12.80m 1.95m"
                };
                using (Bitmap bmp2 = RenderDisplayInfoBitmap(920, 180, 14.0f, shipLocal1440))
                {
                    IList<string> lines2 = engine.RecognizeLines(bmp2);
                    DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines2);
                    AssertEqual("NONE", snap.WorldFrame, "1440p SHIP_LOCAL WorldFrame");
                    AssertTrue(snap.ShipLocalPosM != null, "1440p ShipLocalPosM (lines=" + string.Join(" | ", snap.RawLines.ToArray()) + ")");
                    AssertClose(-4.10, snap.ShipLocalPosM.X, 0.05, "1440p ShipLocal.X");
                    AssertClose(12.80, snap.ShipLocalPosM.Y, 0.05, "1440p ShipLocal.Y");
                    AssertClose(1.95, snap.ShipLocalPosM.Z, 0.05, "1440p ShipLocal.Z");
                    AssertTrue(snap.CamDir != null, "1440p CamDir (lines=" + string.Join(" | ", snap.RawLines.ToArray()) + ")");
                    AssertClose(-10.0, snap.CamDir.X, 0.5, "1440p CamDir.X");
                }

                // 3) 1440p scale - SOLAR_SYSTEM (km -> m conversion)
                string[] solar1440 = new string[]
                {
                    "Client: racer01 Id: 555666777",
                    "CamDir: 0 1 0 FOV: 90",
                    "Zone: SolarSystem_2000000001574 Pos: 12.3450km -45.6780km 2.5000km"
                };
                using (Bitmap bmp3 = RenderDisplayInfoBitmap(1180, 200, 18.0f, solar1440))
                {
                    DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmp3));
                    AssertEqual("SOLAR_SYSTEM", snap.WorldFrame, "1440p SOLAR_SYSTEM frame");
                    AssertTrue(snap.WorldPosM != null, "1440p SOLAR_SYSTEM WorldPosM");
                    AssertClose(12345.0, snap.WorldPosM.X, 1.0, "SOLAR_SYSTEM X (m)");
                    AssertClose(-45678.0, snap.WorldPosM.Y, 1.0, "SOLAR_SYSTEM Y (m)");
                    AssertClose(2500.0, snap.WorldPosM.Z, 1.0, "SOLAR_SYSTEM Z (m)");
                }

                // 4) 1080p scale - ROOT (km -> m conversion)
                string[] root1080 = new string[]
                {
                    "Client: nav01 Id: 11223344",
                    "CamDir: 10 20 30 FOV: 70",
                    "Zone: Root Pos: 1.5000km 2.2500km -3.7500km"
                };
                using (Bitmap bmp4 = RenderDisplayInfoBitmap(720, 150, 11.5f, root1080))
                {
                    DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmp4));
                    AssertEqual("ROOT", snap.WorldFrame, "1080p ROOT frame");
                    AssertTrue(snap.WorldPosM != null, "1080p ROOT WorldPosM");
                    AssertClose(1500.0, snap.WorldPosM.X, 1.0, "ROOT X (m)");
                    AssertClose(2250.0, snap.WorldPosM.Y, 1.0, "ROOT Y (m)");
                    AssertClose(-3750.0, snap.WorldPosM.Z, 1.0, "ROOT Z (m)");
                }
            }
        }

        private static void TestParserOcrNoiseNormalization()
        {
            // Variant 1: "ld:" instead of "Id:", comma decimals, missing "_" in SolarSystem, extra spaces
            List<string> noisyLines1 = new List<string>
            {
                "Client :  skollatine   ld : 204100509301",
                "CamDir : 92,5  4  -35,25  FOV : 71,0",
                "Zone : SolarSystem 2000000001574 Pos : 10,5000km  -20,2500km  5,0000km",
                "Planet : stanton4 (Load Complete)",
                "CamPos-Planet-Zone : -811597,543805  578733,512772  -103952,351270",
                "Radius : 1000000,000000 ElevationUnderCam : 682,500000 Altitude : 1529,624878"
            };

            DisplayInfoSnapshot s1 = DisplayInfoParser.ParseLines(noisyLines1);
            AssertEqual("skollatine", s1.ClientName, "Noisy ClientName");
            AssertEqual("204100509301", s1.ClientId, "Noisy ld: ClientId");
            AssertTrue(s1.CamDir != null, "Noisy CamDir");
            AssertClose(92.5, s1.CamDir.X, 0.001, "Noisy CamDir.X");
            AssertClose(-35.25, s1.CamDir.Z, 0.001, "Noisy CamDir.Z");
            AssertClose(71.0, s1.FovDeg.Value, 0.001, "Noisy FovDeg");
            AssertEqual("PLANET_FIXED", s1.WorldFrame, "Noisy PLANET_FIXED priority");
            AssertClose(-811597.543805, s1.WorldPosM.X, 0.0001, "Noisy comma WorldPosM.X");
            AssertClose(682.5, s1.ElevationUnderCamM.Value, 0.001, "Noisy ElevationUnderCamM");
            AssertClose(1529.624878, s1.AltitudeM.Value, 0.0001, "Noisy AltitudeM");
            AssertClose(1529.624878 - 682.5, s1.AglM.Value, 0.001, "Noisy AglM");

            // Variant 2: Missing "_" + OCR "SolarSvstem" typo without CamPos Planet Zone -> must resolve SOLAR_SYSTEM
            List<string> noisyLines2 = new List<string>
            {
                "Zone: SolarSvstem 2000000001574 Pos: 1,500km 2,000km -0,500km"
            };
            DisplayInfoSnapshot s2 = DisplayInfoParser.ParseLines(noisyLines2);
            AssertEqual("SOLAR_SYSTEM", s2.WorldFrame, "SolarSvstem normalization -> SOLAR_SYSTEM");
            AssertTrue(s2.WorldPosM != null, "SolarSvstem WorldPosM");
            AssertClose(1500.0, s2.WorldPosM.X, 0.01, "SolarSvstem X (m)");
            AssertClose(2000.0, s2.WorldPosM.Y, 0.01, "SolarSvstem Y (m)");
            AssertClose(-500.0, s2.WorldPosM.Z, 0.01, "SolarSvstem Z (m)");

            // Variant 3: Planet coarse frame (Zone: stanton4 Pos: ...km)
            List<string> noisyLines3 = new List<string>
            {
                "Zone: stanton4 Pos: -811.5975km 578.7335km -103.9524km"
            };
            DisplayInfoSnapshot s3 = DisplayInfoParser.ParseLines(noisyLines3);
            AssertEqual("PLANET_COARSE", s3.WorldFrame, "PLANET_COARSE frame");
            AssertClose(-811597.5, s3.WorldPosM.X, 0.1, "PLANET_COARSE X (m)");
        }

        private static void TestDisplayInfo4AndRnMisreadRegression()
        {
            // 1) Parser unit regression: rn misread ("CarnDir", "CarnPos") and O/space digit OCR noise
            List<string> rnNoiseLines = new List<string>
            {
                "CarnDir: -45 12 -120 FOV: 90",
                "CarnPos Planet Zone: -123456.789012 -654321.123456 -9876.543210",
                "Zone: ORIG_325a_1001 Pos: -O. 75m O.00m 1.25m"
            };
            DisplayInfoSnapshot pSnap = DisplayInfoParser.ParseLines(rnNoiseLines);
            AssertTrue(pSnap.CamDir != null, "CarnDir CamDir != null");
            AssertClose(-45.0, pSnap.CamDir.X, 0.001, "CarnDir.X");
            AssertClose(12.0, pSnap.CamDir.Y, 0.001, "CarnDir.Y");
            AssertClose(-120.0, pSnap.CamDir.Z, 0.001, "CarnDir.Z");
            AssertTrue(pSnap.FovDeg.HasValue, "CarnDir FovDeg");
            AssertClose(90.0, pSnap.FovDeg.Value, 0.001, "CarnDir FovDeg value");

            AssertEqual("PLANET_FIXED", pSnap.WorldFrame, "CarnPos WorldFrame");
            AssertTrue(pSnap.WorldPosM != null, "CarnPos WorldPosM != null");
            AssertClose(-123456.789012, pSnap.WorldPosM.X, 0.0001, "CarnPos.X");
            AssertClose(-654321.123456, pSnap.WorldPosM.Y, 0.0001, "CarnPos.Y");
            AssertClose(-9876.543210, pSnap.WorldPosM.Z, 0.0001, "CarnPos.Z");

            AssertEqual("ORIG_325a_1001", pSnap.ShipZone, "ShipZone");
            AssertTrue(pSnap.ShipLocalPosM != null, "ShipLocalPosM != null");
            AssertClose(-0.75, pSnap.ShipLocalPosM.X, 0.001, "O-digit ShipLocalPosM.X");
            AssertClose(0.00, pSnap.ShipLocalPosM.Y, 0.001, "O-digit ShipLocalPosM.Y");
            AssertClose(1.25, pSnap.ShipLocalPosM.Z, 0.001, "O-digit ShipLocalPosM.Z");

            // 2) Full 27-line synthetic 12pt r_DisplayInfo=4 bitmap including extra bottom debug lines after Radius:
            string[] di4Lines = new string[]
            {
                "Client: skollatine Id: 204100509301",
                "CamDir: -45 12 -120 FOV: 90 Focal: 3.00 FStop: 64.0",
                "Zone: ORIG_325a_1001 Pos: 1.25m -2.50m 3.75m",
                "Zone: SolarSystem_2000000001574 Pos: 100.0000km 200.0000km -50.0000km",
                "Zone: Root Pos: 100.0000km 200.0000km -50.0000km",
                "Server: pub_use1b_13459838_190 (30.0 Hz)",
                "FPS: 72.4 (13.8 ms) Min: 10.1 Max: 18.2",
                "Session: 1234567890-abcdef",
                "Phys: 4.1 ms (240 objects)",
                "RL: 2.3 ms",
                "Render: 8.5 ms",
                "GPU: 7.2 ms",
                "VRAM: 11339 / 23748 MB",
                "Net: Ping 42 ms In 120 KB/s Out 35 KB/s",
                "Mem: 16200 MB WorkingSet",
                "Entities: 14201 Active: 382",
                "UniverseTime: Thu Oct 27 07:31:05 2991",
                "Current player location : Stanton4",
                "Planet:stanton4  (Load Complete)",
                "CamPos Planet Zone: -123456.789012 -654321.123456 -9876.543210",
                "Radius: 1000000.000000 ElevationUnderCam: 682.500000 Altitude 1529.624878",
                "LOD: 0.50 DrawCalls: 3102 Triangles: 4.2M",
                "Particles: 128 Lights: 24 Shadows: 6",
                "Audio: 32 Voices Streaming: 12.4 MB/s",
                "JobSystem: 16 Workers Queue: 2",
                "Input: Mouse/KB Gamepad: Off",
                "DebugFooter: Build 5.0.0-PTU"
            };

            using (WinRtDisplayInfoOcrEngine engine = new WinRtDisplayInfoOcrEngine("en-US", true))
            using (Bitmap bmp = RenderDisplayInfoBitmap(820, 680, 12.0f, di4Lines))
            {
                IList<string> lines = engine.RecognizeLines(bmp);
                DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines);

                AssertEqual("PLANET_FIXED", snap.WorldFrame, "DI=4 27-line WorldFrame (lines=" + string.Join(" | ", snap.RawLines.ToArray()) + ")");
                AssertEqual("stanton4", snap.Planet, "DI=4 27-line Planet");
                AssertTrue(snap.CamDir != null, "DI=4 27-line CamDir != null");
                AssertClose(-45.0, snap.CamDir.X, 0.5, "DI=4 CamDir.X");
                AssertClose(12.0, snap.CamDir.Y, 0.5, "DI=4 CamDir.Y");
                AssertClose(-120.0, snap.CamDir.Z, 0.5, "DI=4 CamDir.Z");
                AssertTrue(snap.WorldPosM != null, "DI=4 27-line WorldPosM != null");
                AssertClose(-123456.789012, snap.WorldPosM.X, 0.1, "DI=4 WorldPosM.X");
                AssertClose(-654321.123456, snap.WorldPosM.Y, 0.1, "DI=4 WorldPosM.Y");
                AssertClose(-9876.543210, snap.WorldPosM.Z, 0.1, "DI=4 WorldPosM.Z");
            }
        }

        private static void TestV011LiveCaptureRegressions()
        {
            // 1) Fuzzy SolarSystem and scale guard (> 1e8 m never PLANET_COARSE)
            DisplayInfoSnapshot ss1 = DisplayInfoParser.ParseLines(new string[]
            {
                "Zone: Solar System 2000000001574 Pos: 20243760.3km 33468394.5km -17085.6km"
            });
            AssertEqual("SOLAR_SYSTEM", ss1.WorldFrame, "Solar System (space) -> SOLAR_SYSTEM");

            DisplayInfoSnapshot ss2 = DisplayInfoParser.ParseLines(new string[]
            {
                "Zone: S0larSystem_1 Pos: 20243760.3km 33468394.5km -17085.6km"
            });
            AssertEqual("SOLAR_SYSTEM", ss2.WorldFrame, "S0larSystem_1 -> SOLAR_SYSTEM");

            DisplayInfoSnapshot ss3 = DisplayInfoParser.ParseLines(new string[]
            {
                "Zone: UnknownGarbled Pos: 20243760.3km 33468394.5km -17085.6km"
            });
            AssertEqual("SOLAR_SYSTEM", ss3.WorldFrame, "Scale guard > 1e8 m -> SOLAR_SYSTEM");

            // 2) CamDir range guard keeps valid FOV
            DisplayInfoSnapshot cd = DisplayInfoParser.ParseLines(new string[]
            {
                "CamDir: 2155 10 -5 FOV: 71"
            });
            AssertTrue(cd.CamDir == null, "CamDir out-of-range must be null");
            AssertTrue(cd.FovDeg.HasValue, "FOV preserved when CamDir rejected");
            AssertClose(71.0, cd.FovDeg.Value, 0.001, "FOV value preserved");

            // 3) Sentinel & garbage cleanup
            DisplayInfoSnapshot loc1 = DisplayInfoParser.ParseLines(new string[]
            {
                "Current player location : INVALID LOCATION ID",
                "Planet: .",
                "Zone: : Pos: 1.0m 2.0m 3.0m",
                "Client: skollatine Id: 2"
            });
            AssertTrue(loc1.CurrentLocation == null, "INVALID LOCATION ID -> null");
            AssertTrue(loc1.Planet == null, "Planet '.' -> null");
            AssertTrue(loc1.ShipZone == null, "ShipZone ':' -> null");
            AssertTrue(loc1.ShipLocalPosM != null, "ShipLocalPosM still parsed");
            AssertClose(1.0, loc1.ShipLocalPosM.X, 0.001, "ShipLocalPosM.X");
            AssertTrue(loc1.ClientId == null, "ClientId '2' -> null");

            DisplayInfoSnapshot loc2 = DisplayInfoParser.ParseLines(new string[]
            {
                "Current player location : WALID LOCATION ID"
            });
            AssertTrue(loc2.CurrentLocation == null, "WALID LOCATION ID -> null");

            // 4) Deep-space 18-line synthetic bitmap WITHOUT Planet: line
            string[] spaceLines = new string[]
            {
                "Client: skollatine Id: 204100509301",
                "CamDir: 35 -12 138 FOV: 71 Focal: 3.00 FStop: 64.0",
                "Zone: RSI_Apollo_Triage_200000009684 Pos: -1.46m 23.07m -0.55m",
                "Zone: SolarSystem_2000000001574 Pos: 20243760.3000km 33468394.5000km -17085.6000km",
                "Server: pub_euw1b_sc_alpha_500 (30.0 Hz)",
                "FPS: 60.0 (16.6 ms)",
                "Phys: 3.2 ms",
                "RL: 2.1 ms",
                "Render: 9.4 ms",
                "GPU: 8.8 ms",
                "VRAM: 12000 / 24000 MB",
                "Net: Ping 35 ms",
                "Mem: 18000 MB",
                "Entities: 10000",
                "LOD: 0.50",
                "Particles: 64",
                "Audio: 24 Voices",
                "Current player location : INVALID LOCATION ID"
            };
            using (WinRtDisplayInfoOcrEngine engine = new WinRtDisplayInfoOcrEngine("en-US", true))
            using (Bitmap bmp = RenderDisplayInfoBitmap(860, 480, 12.0f, spaceLines))
            {
                DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(engine.RecognizeLines(bmp));
                AssertEqual("SOLAR_SYSTEM", snap.WorldFrame, "Deep-space 18-line WorldFrame (lines=" + string.Join(" | ", snap.RawLines.ToArray()) + ")");
                AssertTrue(snap.CamDir != null, "Deep-space CamDir != null");
                AssertTrue(snap.ShipLocalPosM != null, "Deep-space ShipLocalPosM != null");
                AssertClose(-1.46, snap.ShipLocalPosM.X, 0.05, "Deep-space ShipLocal.X");
                AssertTrue(snap.CurrentLocation == null, "Deep-space sentinel filtered to null");
            }
        }

        private static void TestV012PlanetSolarAndShipZoneCleanup()
        {
            DisplayInfoSnapshot p1 = DisplayInfoParser.ParseLines(new string[]
            {
                "Planet: OOC Stanton 2a (Load Complete)"
            });
            AssertEqual("OOC_Stanton_2a", p1.Planet, "Multi-token Planet normalized with underscores");
            AssertEqual("Load Complete", p1.PlanetStatus, "PlanetStatus preserved");

            DisplayInfoSnapshot p2 = DisplayInfoParser.ParseLines(new string[]
            {
                "Planet: OOC,"
            });
            AssertEqual("OOC", p2.Planet, "Trailing comma trimmed from Planet");

            DisplayInfoSnapshot sz = DisplayInfoParser.ParseLines(new string[]
            {
                "Zone: l AEGS Vanguard Hoplite 200000439287 Pos: 0.01m 13.32m 0.88m"
            });
            AssertEqual("AEGS Vanguard Hoplite 200000439287", sz.ShipZone, "Leading OCR noise stripped from ShipZone");
            AssertTrue(sz.ShipLocalPosM != null, "ShipLocalPosM parsed");
            AssertClose(13.32, sz.ShipLocalPosM.Y, 0.001, "ShipLocalPosM.Y");

            DisplayInfoSnapshot dual = DisplayInfoParser.ParseLines(new string[]
            {
                "Zone: SolarSystem_2000000001574 Pos: 20243760.3000km 33468394.5000km -17085.6000km",
                "CamPos Planet Zone: 16452.185242 -418578.488598 196975.778917"
            });
            AssertEqual("PLANET_FIXED", dual.WorldFrame, "Dual frame keeps PLANET_FIXED primary");
            AssertTrue(dual.WorldPosM != null, "Dual WorldPosM != null");
            AssertClose(16452.185242, dual.WorldPosM.X, 0.0001, "Dual WorldPosM.X");
            AssertTrue(dual.SolarPosM != null, "Dual SolarPosM preserved alongside planet frame");
            AssertClose(20243760300.0, dual.SolarPosM.X, 1.0, "Dual SolarPosM.X (m)");
            AssertClose(33468394500.0, dual.SolarPosM.Y, 1.0, "Dual SolarPosM.Y (m)");
            AssertClose(-17085600.0, dual.SolarPosM.Z, 1.0, "Dual SolarPosM.Z (m)");
        }

        private static void TestZoneRootMainMenuAndUnits()
        {
            // 1) Main menu SolarSystem in meters must NOT populate ShipZone/ShipLocalPosM and must keep 1x meter scale
            DisplayInfoSnapshot menuSolar = DisplayInfoParser.ParseLines(new string[]
            {
                "Zone: SolarSystem_2000000001574 Pos: -3921.18m 120.50m -15.20m"
            });
            AssertTrue(menuSolar.ShipZone == null, "Main menu SolarSystem (m) must not populate ShipZone");
            AssertTrue(menuSolar.ShipLocalPosM == null, "Main menu SolarSystem (m) must not populate ShipLocalPosM");
            AssertEqual("SOLAR_SYSTEM", menuSolar.WorldFrame, "Main menu SolarSystem (m) WorldFrame");
            AssertTrue(menuSolar.WorldPosM != null, "Main menu SolarSystem (m) WorldPosM != null");
            AssertClose(-3921.18, menuSolar.WorldPosM.X, 0.01, "Main menu SolarSystem X stays in meters");
            AssertClose(120.50, menuSolar.WorldPosM.Y, 0.01, "Main menu SolarSystem Y stays in meters");
            AssertClose(-15.20, menuSolar.WorldPosM.Z, 0.01, "Main menu SolarSystem Z stays in meters");
            AssertTrue(menuSolar.SolarPosM != null, "Main menu SolarPosM populated");
            AssertClose(-3921.18, menuSolar.SolarPosM.X, 0.01, "Main menu SolarPosM.X stays in meters");

            // 2) Main menu Zone: Root in meters must NOT populate ShipZone/ShipLocalPosM and must keep 1x meter scale
            DisplayInfoSnapshot menuRoot = DisplayInfoParser.ParseLines(new string[]
            {
                "Zone: Root Pos: -3921.18m 120.50m -15.20m"
            });
            AssertTrue(menuRoot.ShipZone == null, "Main menu Root (m) must not populate ShipZone");
            AssertTrue(menuRoot.ShipLocalPosM == null, "Main menu Root (m) must not populate ShipLocalPosM");
            AssertEqual("ROOT", menuRoot.WorldFrame, "Main menu Root (m) WorldFrame");
            AssertTrue(menuRoot.WorldPosM != null, "Main menu Root (m) WorldPosM != null");
            AssertClose(-3921.18, menuRoot.WorldPosM.X, 0.01, "Main menu Root X stays in meters");
            AssertClose(120.50, menuRoot.WorldPosM.Y, 0.01, "Main menu Root Y stays in meters");
            AssertClose(-15.20, menuRoot.WorldPosM.Z, 0.01, "Main menu Root Z stays in meters");

            // 3) Combined main-menu lines keep SHIP_LOCAL clean
            DisplayInfoSnapshot menuBoth = DisplayInfoParser.ParseLines(new string[]
            {
                "Client: skollatine Id: 204100509301",
                "Zone: SolarSystem_2000000001574 Pos: -3921.18m 120.50m -15.20m",
                "Zone: Root Pos: -3921.18m 120.50m -15.20m"
            });
            AssertTrue(menuBoth.ShipZone == null && menuBoth.ShipLocalPosM == null, "Combined main menu leaves ShipZone/ShipLocalPosM null");
            AssertEqual("SOLAR_SYSTEM", menuBoth.WorldFrame, "Combined main menu WorldFrame");
            AssertClose(-3921.18, menuBoth.WorldPosM.X, 0.01, "Combined main menu X in meters");

            // 4) In-game SolarSystem km still converts km -> m, and ship zone m still populates ShipLocalPosM
            DisplayInfoSnapshot inGame = DisplayInfoParser.ParseLines(new string[]
            {
                "Zone: ANVL_Hornet_F7A_Mk2_200000303986 Pos: 1.25m -2.50m 3.75m",
                "Zone: SolarSystem_2000000001574 Pos: 20243760.3000km 33468394.5000km -17085.6000km"
            });
            AssertEqual("ANVL_Hornet_F7A_Mk2_200000303986", inGame.ShipZone, "In-game ShipZone preserved");
            AssertTrue(inGame.ShipLocalPosM != null, "In-game ShipLocalPosM preserved");
            AssertClose(1.25, inGame.ShipLocalPosM.X, 0.01, "In-game ShipLocalPosM.X");
            AssertClose(-2.50, inGame.ShipLocalPosM.Y, 0.01, "In-game ShipLocalPosM.Y");
            AssertClose(3.75, inGame.ShipLocalPosM.Z, 0.01, "In-game ShipLocalPosM.Z");
            AssertEqual("SOLAR_SYSTEM", inGame.WorldFrame, "In-game SolarSystem km WorldFrame");
            AssertClose(20243760300.0, inGame.WorldPosM.X, 1.0, "In-game SolarSystem km -> m X");
            AssertClose(33468394500.0, inGame.WorldPosM.Y, 1.0, "In-game SolarSystem km -> m Y");
            AssertClose(-17085600.0, inGame.WorldPosM.Z, 1.0, "In-game SolarSystem km -> m Z");
        }

        private static void TestCentralDeadBandCroppingAndSinglePassLatency()
        {
            string[] bright26Lines = new string[]
            {
                "Client: skollatine Id: 204100509301",
                "CamDir: -45 12 -120 FOV: 90 Focal: 3.00 FStop: 64.0",
                "Zone: ANVL_Hornet_F7A_Mk2_200000303986 Pos: 1.25m -2.50m 3.75m",
                "Zone: SolarSystem_2000000001574 Pos: 20243760.3000km 33468394.5000km -17085.6000km",
                "Server: pub_use1b_13459838_190 (30.0 Hz)",
                "FPS: 72.4 (13.8 ms) Min: 10.1 Max: 18.2",
                "Session: 1234567890-abcdef",
                "Phys: 4.1 ms (240 objects)",
                "RL: 2.3 ms",
                "Render: 8.5 ms",
                "GPU: 7.2 ms",
                "VRAM: 11339 / 23748 MB",
                "VRAM Demoted: 0 MB",
                "Net: Ping 42 ms In 120 KB/s Out 35 KB/s",
                "Mem: 16200 MB WorkingSet",
                "Entities: 14201 Active: 382",
                "LOD: 0.50 DrawCalls: 3102 Triangles: 4.2M",
                "Particles: 128 Lights: 24 Shadows: 6",
                "Audio: 32 Voices Streaming: 12.4 MB/s",
                "JobSystem: 16 Workers Queue: 2",
                "Input: Mouse/KB Gamepad: Off",
                "UniverseTime: Thu Oct 27 07:31:05 2991",
                "Current player location : Stanton4",
                "Planet:stanton4  (Load Complete)",
                "CamPos Planet Zone: -123456.789012 -654321.123456 -9876.543210",
                "Radius: 1000000.000000 ElevationUnderCam: 682.500000 Altitude 1529.624878"
            };

            string[] darkNoWorld24Lines = new string[]
            {
                "Client: skollatine Id: 204100509301",
                "CamDir: 15 -5 120 FOV: 71",
                "Server: pub_use1b_13459838_190 (30.0 Hz)",
                "FPS: 65.0 (15.4 ms)",
                "Session: 1234567890-abcdef",
                "Phys: 4.1 ms (240 objects)",
                "RL: 2.3 ms",
                "Render: 8.5 ms",
                "GPU: 7.2 ms",
                "VRAM: 11339 / 23748 MB",
                "VRAM Demoted: 0 MB",
                "Net: Ping 42 ms",
                "Mem: 16200 MB WorkingSet",
                "Entities: 14201 Active: 382",
                "LOD: 0.50 DrawCalls: 3102",
                "Particles: 128 Lights: 24",
                "Audio: 32 Voices",
                "JobSystem: 16 Workers",
                "Input: Mouse/KB",
                "Stream: Active",
                "Cache: Warm",
                "Build: 5.0.0-PTU",
                "Current player location : Stanton4",
                "Status: Loading"
            };

            using (WinRtDisplayInfoOcrEngine engine = new WinRtDisplayInfoOcrEngine("en-US", true))
            using (Bitmap bright26Bmp = RenderBrightCockpitBitmap(820, 660, 11.5f, bright26Lines,
                Color.FromArgb(255, 18, 22, 28), Color.FromArgb(255, 196, 204, 212),
                Color.FromArgb(255, 248, 250, 252), 0.22))
            using (Bitmap darkWorld24Bmp = RenderDisplayInfoBitmap(820, 660, 11.5f, bright26Lines))
            using (Bitmap darkNoWorld24Bmp = RenderDisplayInfoBitmap(820, 620, 11.5f, darkNoWorld24Lines))
            using (Bitmap darkEmptyBmp = new Bitmap(820, 620, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(darkEmptyBmp))
                {
                    g.Clear(Color.FromArgb(255, 14, 18, 24));
                }

                // Warm up WinRT OCR
                engine.RecognizeLines(darkWorld24Bmp);
                engine.RecognizeLines(bright26Bmp);

                // 1) Bright-cockpit 26-line r_DisplayInfo bitmap with central dead band must extract WorldPosM & ShipLocalPosM
                Stopwatch swBright = Stopwatch.StartNew();
                IList<string> brightLines = engine.RecognizeLines(bright26Bmp);
                swBright.Stop();
                DisplayInfoSnapshot brightSnap = DisplayInfoParser.ParseLines(brightLines);
                AssertEqual("PLANET_FIXED", brightSnap.WorldFrame, "Bright 26-line WorldFrame (lines=" + string.Join(" | ", brightSnap.RawLines.ToArray()) + ")");
                AssertTrue(brightSnap.WorldPosM != null, "Bright 26-line WorldPosM != null");
                AssertClose(-123456.789012, brightSnap.WorldPosM.X, 0.5, "Bright 26-line WorldPosM.X");
                AssertClose(-654321.123456, brightSnap.WorldPosM.Y, 0.5, "Bright 26-line WorldPosM.Y");
                AssertClose(-9876.543210, brightSnap.WorldPosM.Z, 0.5, "Bright 26-line WorldPosM.Z");
                AssertTrue(brightSnap.ShipLocalPosM != null, "Bright 26-line ShipLocalPosM != null");
                AssertClose(1.25, brightSnap.ShipLocalPosM.X, 0.1, "Bright 26-line ShipLocalPosM.X");
                AssertClose(-2.50, brightSnap.ShipLocalPosM.Y, 0.1, "Bright 26-line ShipLocalPosM.Y");
                AssertClose(3.75, brightSnap.ShipLocalPosM.Z, 0.1, "Bright 26-line ShipLocalPosM.Z");

                // 2) Single-pass dark 26-line baseline vs no-world-pos 24-line frame (must stay <= 2 passes, never 3-pass stall)
                Stopwatch swDarkWorld = Stopwatch.StartNew();
                IList<string> dwLines = engine.RecognizeLines(darkWorld24Bmp);
                swDarkWorld.Stop();
                DisplayInfoSnapshot dwSnap = DisplayInfoParser.ParseLines(dwLines);
                AssertTrue(dwSnap.WorldPosM != null, "Dark 26-line WorldPosM != null");

                Stopwatch swNoWorld = Stopwatch.StartNew();
                IList<string> nwLines = engine.RecognizeLines(darkNoWorld24Bmp);
                swNoWorld.Stop();
                AssertTrue(nwLines != null && nwLines.Count > 0, "Dark no-world 24-line returns text lines");

                Stopwatch swEmpty = Stopwatch.StartNew();
                IList<string> emptyLines = engine.RecognizeLines(darkEmptyBmp);
                swEmpty.Stop();
                AssertEqual(0, emptyLines != null ? emptyLines.Count : 0, "Empty dark frame returns 0 lines");

                double maxNoWorldMs = Math.Max(260.0, swDarkWorld.Elapsed.TotalMilliseconds * 2.8);
                AssertTrue(swNoWorld.Elapsed.TotalMilliseconds < maxNoWorldMs,
                    "No-world-pos 24-line latency exceeded 2-pass bound: " +
                    swNoWorld.ElapsedMilliseconds + " ms vs limit " + maxNoWorldMs.ToString("F0", CultureInfo.InvariantCulture) + " ms");
                AssertTrue(swEmpty.ElapsedMilliseconds < 200,
                    "Empty dark frame latency must be < 200 ms, took " + swEmpty.ElapsedMilliseconds + " ms");
            }
        }

        public static Bitmap RenderDisplayInfoBitmap(int width, int height, float fontSizePt, string[] lines)
        {
            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            bmp.SetResolution(96f, 96f);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.None;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.FromArgb(255, 14, 18, 24));

                using (Font font = new Font("Verdana", fontSizePt, FontStyle.Regular, GraphicsUnit.Point))
                using (Brush brush = new SolidBrush(Color.FromArgb(255, 238, 242, 248)))
                {
                    float y = 12.0f;
                    float step = font.GetHeight(g) + 5.0f;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        g.DrawString(lines[i], font, brush, 14.0f, y);
                        y += step;
                    }
                }
            }
            return bmp;
        }

        private static bool MatchesWildcard(string text, string pattern)
        {
            if (text == null || pattern == null) return false;
            string[] parts = pattern.Split('*');
            int pos = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.Length == 0) continue;
                int found = text.IndexOf(part, pos, StringComparison.OrdinalIgnoreCase);
                if (found < 0) return false;
                if (i == 0 && !pattern.StartsWith("*", StringComparison.Ordinal) && found != 0) return false;
                pos = found + part.Length;
            }
            if (!pattern.EndsWith("*", StringComparison.Ordinal) && pos != text.Length)
            {
                string last = parts[parts.Length - 1];
                if (!text.EndsWith(last, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        private static void TestV022TruncatedCamPosEndAnchor()
        {
            // Truncated/split line where OCR inserted a space inside the Z coordinate must NOT parse Z=1
            DisplayInfoSnapshot bad = DisplayInfoParser.ParseLines(new string[]
            {
                "CamPos Planet Zone: 9434.12 -417647.23 1 97812.45"
            });
            AssertTrue(bad.WorldPosM == null, "Truncated/split CamPos Planet Zone line must be rejected");

            // Truncated bare integer coordinate (e.g. Z=22 from live Marauder WinRT capture) must be rejected
            DisplayInfoSnapshot badBareInt = DisplayInfoParser.ParseLines(new string[]
            {
                "CamPos Planet Zone: 1034981.402134 60910.501234 22"
            });
            AssertTrue(badBareInt.WorldPosM == null, "Truncated bare-integer Z in CamPos Planet Zone must be rejected");

            // Valid 3-number line with trailing whitespace still parses cleanly
            DisplayInfoSnapshot good = DisplayInfoParser.ParseLines(new string[]
            {
                "CamPos Planet Zone: 9434.123456 -417647.234567 197812.456789   "
            });
            AssertEqual("PLANET_FIXED", good.WorldFrame, "Valid anchored CamPos WorldFrame");
            AssertTrue(good.WorldPosM != null, "Valid anchored CamPos WorldPosM != null");
            AssertClose(9434.123456, good.WorldPosM.X, 0.0001, "Valid X");
            AssertClose(-417647.234567, good.WorldPosM.Y, 0.0001, "Valid Y");
            AssertClose(197812.456789, good.WorldPosM.Z, 0.0001, "Valid Z");
        }

        private static void TestV022CamDirRecoveryAndTrailingNoise()
        {
            // 1) Glued negative signs (e.g. "-48-5 -9")
            DisplayInfoSnapshot glued = DisplayInfoParser.ParseLines(new string[]
            {
                "CamDir: -48-5 -9 FOV: 71 Focal: 3.00 FStop: 64.0"
            });
            AssertTrue(glued.CamDir != null, "Glued negative CamDir parsed");
            AssertClose(-48.0, glued.CamDir.X, 0.001, "Glued CamDir.X");
            AssertClose(-5.0, glued.CamDir.Y, 0.001, "Glued CamDir.Y");
            AssertClose(-9.0, glued.CamDir.Z, 0.001, "Glued CamDir.Z");
            AssertClose(71.0, glued.FovDeg.Value, 0.001, "Glued FOV");
            AssertClose(3.0, glued.Focal.Value, 0.001, "Glued Focal");
            AssertClose(64.0, glued.FStop.Value, 0.001, "Glued FStop");

            // 2) Unicode en-dash and I/l confusion inside CamDir angles
            DisplayInfoSnapshot confused = DisplayInfoParser.ParseLines(new string[]
            {
                "CamOir: \u201312 -I l48 FOV: 65"
            });
            AssertTrue(confused.CamDir != null, "Unicode dash / I/l CamDir parsed");
            AssertClose(-12.0, confused.CamDir.X, 0.001, "Confused CamDir.X");
            AssertClose(-1.0, confused.CamDir.Y, 0.001, "Confused CamDir.Y");
            AssertClose(148.0, confused.CamDir.Z, 0.001, "Confused CamDir.Z");
            AssertClose(65.0, confused.FovDeg.Value, 0.001, "Confused FOV");

            // 3) Garbled CamDir prefix recovered via FOV anchor
            DisplayInfoSnapshot fovAnchored = DisplayInfoParser.ParseLines(new string[]
            {
                "amDi: -10 -8 -66 FOV: 71 Focal: 3.00 FStop: 64.0"
            });
            AssertTrue(fovAnchored.CamDir != null, "FOV-anchored CamDir parsed");
            AssertClose(-10.0, fovAnchored.CamDir.X, 0.001, "Anchored CamDir.X");
            AssertClose(-8.0, fovAnchored.CamDir.Y, 0.001, "Anchored CamDir.Y");
            AssertClose(-66.0, fovAnchored.CamDir.Z, 0.001, "Anchored CamDir.Z");
            AssertClose(71.0, fovAnchored.FovDeg.Value, 0.001, "Anchored FOV");

            // 4) Benign trailing non-word speck on CamPos Planet Zone accepted; split numeric tail still rejected
            DisplayInfoSnapshot speck = DisplayInfoParser.ParseLines(new string[]
            {
                "CamPos Planet Zone: 9434.12 -417647.23 197812.45 \u2022"
            });
            AssertTrue(speck.WorldPosM != null, "CamPos with trailing speck accepted");
            AssertClose(9434.12, speck.WorldPosM.X, 0.001, "Speck X");
            AssertClose(-417647.23, speck.WorldPosM.Y, 0.001, "Speck Y");
            AssertClose(197812.45, speck.WorldPosM.Z, 0.001, "Speck Z");

            DisplayInfoSnapshot splitTail = DisplayInfoParser.ParseLines(new string[]
            {
                "CamPos Planet Zone: 9434.12 -417647.23 1 97812.45"
            });
            AssertTrue(splitTail.WorldPosM == null, "Split numeric tail CamPos remains rejected");
        }

        private static void TestV023ExtremeGlareAndColoredGlareRecovery()
        {
            string[] lines = new string[]
            {
                "Client: pilot_glare Id: 204100509301",
                "CamDir: 15 -8 112 FOV: 71 Focal: 3.00 FStop: 64.0",
                "Zone: TEST_Ship_200000303986 Pos: 1.50m -2.25m 0.75m",
                "Server: pub_test (30.0 Hz)",
                "FPS: 60.0 (16.6 ms)",
                "Current player location : TestOutpost",
                "Planet:test_moon  (Load Complete)",
                "CamPos Planet Zone: -55123.456789 44210.987654 -1200.500000",
                "Radius: 260000.000000 ElevationUnderCam: 150.250000 Altitude 950.750000"
            };
            Vec3 expectedWorld = new Vec3(-55123.456789, 44210.987654, -1200.500000);

            using (WinRtDisplayInfoOcrEngine engine = new WinRtDisplayInfoOcrEngine("en-US", true))
            {
                // 1) Near-white glare (RGB 224,228,232 vs text 252,253,255 -> only +25 contrast)
                using (Bitmap whiteGlare = RenderBrightCockpitBitmap(730, 389, 11.5f, lines,
                    Color.FromArgb(255, 224, 228, 232), Color.FromArgb(255, 224, 228, 232),
                    Color.FromArgb(255, 252, 253, 255), 0.0))
                {
                    DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(engine.RecognizeLines(whiteGlare));
                    AssertTrue(IsWorldPosMatch(snap, expectedWorld, 0.5),
                        "Near-white extreme glare WorldPosM failed (lines=" + string.Join(" | ", snap.RawLines.ToArray()) + ")");
                }

                // 2) Strong sunlit amber glare (RGB 235,195,125 vs text 252,250,244)
                using (Bitmap amberGlare = RenderBrightCockpitBitmap(730, 389, 11.5f, lines,
                    Color.FromArgb(255, 235, 195, 125), Color.FromArgb(255, 235, 195, 125),
                    Color.FromArgb(255, 252, 250, 244), 0.0))
                {
                    DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(engine.RecognizeLines(amberGlare));
                    AssertTrue(IsWorldPosMatch(snap, expectedWorld, 0.5),
                        "Strong amber solar glare WorldPosM failed (lines=" + string.Join(" | ", snap.RawLines.ToArray()) + ")");
                }
            }
        }

        private static void TestV023GluedNegativeAndUnicodeDashCoords()
        {
            // 1) Glued negative sign after km unit in Zone Pos
            DisplayInfoSnapshot solar = DisplayInfoParser.ParseLines(new string[]
            {
                "Zone: SolarSystem_2000000000001 Pos: 11.6227km-423.1383km 202.1903km"
            });
            AssertEqual("SOLAR_SYSTEM", solar.WorldFrame, "Glued km Zone Pos frame");
            AssertTrue(solar.WorldPosM != null, "Glued km Zone Pos parsed");
            AssertClose(11622.7, solar.WorldPosM.X, 0.5, "Glued solar X");
            AssertClose(-423138.3, solar.WorldPosM.Y, 0.5, "Glued solar Y");
            AssertClose(202190.3, solar.WorldPosM.Z, 0.5, "Glued solar Z");

            // 2) Glued negative signs in SHIP_LOCAL meters
            DisplayInfoSnapshot ship = DisplayInfoParser.ParseLines(new string[]
            {
                "Zone: RSI_Apollo_2000000446181 Pos: -1.50m-24.63m-0.54m"
            });
            AssertTrue(ship.ShipLocalPosM != null, "Glued ship-local Pos parsed");
            AssertClose(-1.50, ship.ShipLocalPosM.X, 0.01, "Glued ship X");
            AssertClose(-24.63, ship.ShipLocalPosM.Y, 0.01, "Glued ship Y");
            AssertClose(-0.54, ship.ShipLocalPosM.Z, 0.01, "Glued ship Z");

            // 3) Unicode minus/en-dash & glued sign on CamPos Planet Zone
            DisplayInfoSnapshot planet = DisplayInfoParser.ParseLines(new string[]
            {
                "CamPos Planet Zone: \u221211622.675412\u2013423138.313265 202190.330433"
            });
            AssertEqual("PLANET_FIXED", planet.WorldFrame, "Unicode dash CamPos frame");
            AssertTrue(planet.WorldPosM != null, "Unicode dash CamPos parsed");
            AssertClose(-11622.675412, planet.WorldPosM.X, 0.01, "Unicode planet X");
            AssertClose(-423138.313265, planet.WorldPosM.Y, 0.01, "Unicode planet Y");
            AssertClose(202190.330433, planet.WorldPosM.Z, 0.01, "Unicode planet Z");

            // 4) Split numeric tail remains strictly rejected
            DisplayInfoSnapshot bad = DisplayInfoParser.ParseLines(new string[]
            {
                "CamPos Planet Zone: 9434.12 -417647.23 1 97812.45"
            });
            AssertTrue(bad.WorldPosM == null, "Truncated split tail must remain rejected");
        }

        private static Bitmap RenderRightAlignedDisplayInfo(
            Rectangle screenBounds,
            Rectangle searchWin,
            float fontSizePt,
            string[] lines)
        {
            Bitmap bmp = new Bitmap(searchWin.Width, searchWin.Height, PixelFormat.Format32bppArgb);
            bmp.SetResolution(96f, 96f);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.None;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.FromArgb(255, 12, 16, 22));

                using (Font font = new Font("Consolas", fontSizePt, FontStyle.Regular, GraphicsUnit.Point))
                using (Brush brush = new SolidBrush(Color.FromArgb(255, 240, 244, 248)))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Far;
                    float y = 8.0f;
                    float step = font.GetHeight(g) + 3.0f;
                    float rightEdge = searchWin.Width - 10.0f;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        g.DrawString(lines[i], font, brush, rightEdge, y, sf);
                        y += step;
                    }
                }
            }
            return bmp;
        }

        private static void TestV023AutoDetectDisplayInfoRegionMultiRes()
        {
            string[] fullLines = new string[]
            {
                "Client: pilot_detect Id: 204100509301",
                "CamDir: -48 -5 -9 FOV: 71 Focal: 3.00 FStop: 64.0",
                "Zone: TEST_Vessel_2000000446181 Pos: -1.50m 24.63m -0.54m",
                "Zone: SolarSystem_2000000000001 Pos: -18987632.6158km -2709432.4124km 202.1903km",
                "FPS 120.0 [100..140], - 8.3ms [8.0ms]",
                "Session: 46d1446e-413a-f540-9d40-7d5c7937b2f6",
                "Current player location : TestStation",
                "Planet:test_body (Load Complete)",
                "CamPos Planet Zone: 11622.675412 -423138.313265 202190.330433",
                "Radius: 260000.000000 ElevationUnderCam: 519.718750 Altitude 208588.000000",
                "Entities: 8054, PS: 0, QdBatches: 0, LB: 0, QdFinalize: 0, Net-DeferredFinalize: 0, QdSOC: 0",
                "Component updates: 5254, Events handled: 164",
                "Game: 0.00ms"
            };

            string[] topOnlyLines = new string[]
            {
                "Client: pilot_detect Id: 204100509301",
                "CamDir: 0 0 148 FOV: 60 Focal: 0.02 FStop: 64.0",
                "Zone: SolarSystem_2000000000622 Pos: -3921.18m -1770.07m -30.94m",
                "Zone: Root Pos: -3921.18m -1770.07m -30.94m",
                "FPS 60.0 [58..60], - 16.7ms [1.5ms]"
            };

            using (WinRtDisplayInfoOcrEngine engine = new WinRtDisplayInfoOcrEngine("en-US", true))
            {
                Rectangle[] screens = new Rectangle[]
                {
                    new Rectangle(0, 0, 1920, 1080),
                    new Rectangle(0, 0, 2560, 1440),
                    new Rectangle(0, 0, 3440, 1440)
                };
                float[] fonts = new float[] { 10.5f, 13.5f, 13.5f };

                for (int i = 0; i < screens.Length; i++)
                {
                    Rectangle mon = screens[i];
                    Rectangle searchWin = DisplayInfoRegionDetector.ComputeSearchWindow(mon);
                    using (Bitmap bmp = RenderRightAlignedDisplayInfo(mon, searchWin, fonts[i], fullLines))
                    {
                        RegionDetectionResult res = DisplayInfoRegionDetector.DetectInBitmap(
                            bmp, searchWin.X, searchWin.Y, mon, engine);
                        AssertTrue(res.Success, "Auto-detect must succeed on " + mon.Width + "x" + mon.Height + ": " + res.Message);
                        AssertTrue(res.MatchedAnchorCount >= 3, "Anchor count >= 3 on " + mon.Width + "x" + mon.Height);
                        AssertTrue(res.Region.X >= mon.Left && res.Region.Y >= mon.Top, "Region inside top-left bounds");
                        AssertTrue(res.Region.X + res.Region.Width <= mon.Right, "Region inside right bound");
                        AssertTrue(res.Region.Y + res.Region.Height <= mon.Bottom, "Region inside bottom bound");
                        AssertTrue(res.Region.Width >= 520, "Region wide enough to avoid left-edge clipping on " + mon.Width + "x" + mon.Height);
                        // Verify tight crop excludes Entities: / Component updates: / Game: below Radius:
                        double estLineStep;
                        using (Font fCheck = new Font("Consolas", fonts[i], FontStyle.Regular, GraphicsUnit.Point))
                        using (Graphics gCheck = Graphics.FromImage(bmp))
                        {
                            estLineStep = fCheck.GetHeight(gCheck) + 3.0;
                        }
                        int maxExpectedHeightWithRadiusOnly = (int)Math.Ceiling(8.0 + 10.0 * estLineStep + 20.0);
                        AssertTrue(res.Region.Height <= maxExpectedHeightWithRadiusOnly,
                            "Auto-detect height should stop under Radius: (exclude Entities/Game) on " +
                            mon.Width + "x" + mon.Height + ", got " + res.Region.Height + " > " + maxExpectedHeightWithRadiusOnly);
                        // Verify Entities: does not blow up the width beyond the widest useful coordinate line
                        AssertTrue(res.Region.Width < (fonts[i] <= 11.0f ? 680 : 880),
                            "Auto-detect width should stay tight to core lines on " + mon.Width + "x" + mon.Height +
                            ", got " + res.Region.Width);
                        if (mon.Width >= 3440)
                        {
                            AssertTrue(res.Region.Width < mon.Width / 2, "Ultrawide 21:9 region should stay compact (< 50% width)");
                        }
                        Console.WriteLine("    [AutoDetect] " + mon.Width + "x" + mon.Height + " -> " + res.Message);
                    }
                }

                // Blank black screen must NOT falsely detect
                Rectangle mon1080 = screens[0];
                Rectangle sw1080 = DisplayInfoRegionDetector.ComputeSearchWindow(mon1080);
                using (Bitmap blank = new Bitmap(sw1080.Width, sw1080.Height, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(blank)) { g.Clear(Color.Black); }
                    RegionDetectionResult blankRes = DisplayInfoRegionDetector.DetectInBitmap(
                        blank, sw1080.X, sw1080.Y, mon1080, engine);
                    AssertTrue(!blankRes.Success, "Blank screen must return Success=false");
                }

                // Top-only menu (no bottom planet block) must succeed and reserve lower margin
                using (Bitmap topBmp = RenderRightAlignedDisplayInfo(mon1080, sw1080, 10.5f, topOnlyLines))
                {
                    RegionDetectionResult topRes = DisplayInfoRegionDetector.DetectInBitmap(
                        topBmp, sw1080.X, sw1080.Y, mon1080, engine);
                    AssertTrue(topRes.Success, "Top-only menu auto-detect must succeed: " + topRes.Message);
                    AssertTrue(!topRes.HasBottomPlanetBlock, "Top-only menu should report HasBottomPlanetBlock=false");
                    AssertTrue(topRes.Region.Height >= 210, "Top-only menu should reserve vertical margin for planet block, got " + topRes.Region.Height);
                }
            }
        }

        private static void TestAdaptiveContrastBufferReuseWidthChange()
        {
            const int w1 = 96;
            const int h1 = 48;
            const int w2 = 63;
            const int h2 = 37;

            byte[] src1 = BuildSyntheticBgra(w1, h1, 17);
            byte[] src2 = BuildSyntheticBgra(w2, h2, 41);

            for (int mode = 0; mode < 2; mode++)
            {
                bool useMinBoost = (mode == 1);
                WinRtDisplayInfoOcrEngine.AdaptiveContrastBuffers scratch = new WinRtDisplayInfoOcrEngine.AdaptiveContrastBuffers();

                // Warm buffers with larger width W1
                byte[] dst1 = new byte[w1 * h1 * 4];
                WinRtDisplayInfoOcrEngine.ApplyAdaptiveLocalContrastInvertCore(src1, dst1, w1, h1, 7, false, 0.20, 1.45, useMinBoost, scratch);

                // Reuse same buffers with smaller width W2 != W1 (exercises row 0 and col 0 clearing)
                byte[] dstReused = new byte[w2 * h2 * 4];
                WinRtDisplayInfoOcrEngine.ApplyAdaptiveLocalContrastInvertCore(src2, dstReused, w2, h2, 7, false, 0.20, 1.45, useMinBoost, scratch);

                // Compare bit-for-bit against fresh unbuffered call
                byte[] dstFresh = new byte[w2 * h2 * 4];
                WinRtDisplayInfoOcrEngine.ApplyAdaptiveLocalContrastInvert(src2, dstFresh, w2, h2, 7, false, 0.20, 1.45, useMinBoost);

                for (int i = 0; i < dstFresh.Length; i++)
                {
                    if (dstReused[i] != dstFresh[i])
                    {
                        int px = i / 4;
                        int ch = i % 4;
                        throw new InvalidOperationException(
                            "Buffer reuse mismatch (useMinBoost=" + useMinBoost + ") at px=" + px +
                            " (x=" + (px % w2) + ",y=" + (px / w2) + ") ch=" + ch +
                            ": reused=" + dstReused[i] + " fresh=" + dstFresh[i]);
                    }
                }
            }
        }

        private static void TestV030FovAnchoredCamDirPreservesGluedMinus()
        {
            DisplayInfoSnapshot s1 = DisplayInfoParser.ParseLines(new string[] { "CamDir-53 46 28 FOV: 71" });
            AssertTrue(s1.CamDir != null, "CamDir parsed for glued minus after CamDir");
            AssertClose(-53.0, s1.CamDir.X, 0.001, "CamDir.X preserves glued minus after CamDir");
            AssertClose(46.0, s1.CamDir.Y, 0.001, "CamDir.Y");
            AssertClose(28.0, s1.CamDir.Z, 0.001, "CamDir.Z");
            AssertTrue(s1.FovDeg.HasValue, "FOV parsed");
            AssertClose(71.0, s1.FovDeg.Value, 0.001, "FOV value");

            DisplayInfoSnapshot s2 = DisplayInfoParser.ParseLines(new string[] { "amDir-94 27 15 FOV: 71" });
            AssertTrue(s2.CamDir != null, "CamDir parsed for glued minus after amDir");
            AssertClose(-94.0, s2.CamDir.X, 0.001, "CamDir.X preserves glued minus after amDir");
            AssertClose(27.0, s2.CamDir.Y, 0.001, "CamDir.Y");
            AssertClose(15.0, s2.CamDir.Z, 0.001, "CamDir.Z");
        }

        private static byte[] BuildSyntheticBgra(int width, int height, int seed)
        {
            byte[] buf = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = (y * width + x) * 4;
                    buf[idx] = (byte)((x * 7 + y * 13 + seed) & 0xFF);
                    buf[idx + 1] = (byte)((x * 11 + y * 5 + seed * 3) & 0xFF);
                    buf[idx + 2] = (byte)((x * 3 + y * 17 + seed * 7 + 80) & 0xFF);
                    buf[idx + 3] = 255;
                }
            }
            return buf;
        }

        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("Assertion failed: " + msg);
        }

        private static void AssertEqual<T>(T expected, T actual, string msg)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException(msg + ": expected=" + expected + " actual=" + actual);
            }
        }

        private static void AssertClose(double expected, double actual, double tol, string msg)
        {
            if (Math.Abs(expected - actual) > tol)
            {
                throw new InvalidOperationException(msg + ": expected=" + expected + " actual=" + actual);
            }
        }
    }
}

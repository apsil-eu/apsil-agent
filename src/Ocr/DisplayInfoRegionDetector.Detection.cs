using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using Apsil.Agent.Common;

namespace Apsil.Agent.Ocr
{
    public static partial class DisplayInfoRegionDetector
    {
        public static RegionDetectionResult DetectInBitmap(
            Bitmap searchBitmap,
            int originScreenX,
            int originScreenY,
            Rectangle screenBounds,
            WinRtDisplayInfoOcrEngine ocrEngine)
        {
            RegionDetectionResult result = new RegionDetectionResult();
            if (searchBitmap == null || ocrEngine == null || searchBitmap.Width <= 0 || searchBitmap.Height <= 0)
            {
                result.Success = false;
                result.Message = "r_DisplayInfo not detected (empty capture).";
                return result;
            }

            IList<OcrWordRect> words = ocrEngine.RecognizeWordsWithBounds(searchBitmap);
            if (words == null || words.Count == 0)
            {
                result.Success = false;
                result.Message = "r_DisplayInfo not detected (0 words recognized). Enable r_DisplayInfo 3 in-game.";
                return result;
            }

            List<DetectedRow> rows = ClusterWordsIntoRows(words);
            List<DetectedRow> anchorRows = new List<DetectedRow>();
            for (int i = 0; i < rows.Count; i++)
            {
                DetectedRow row = rows[i];
                bool isCoreTop = CoreTopRegex.IsMatch(row.Text);
                bool isCoreBottom = CoreBottomRegex.IsMatch(row.Text);
                bool isSupport = SupportAnchorRegex.IsMatch(row.Text);
                if (isCoreTop || isCoreBottom || isSupport)
                {
                    row.IsCoreTop = isCoreTop;
                    row.IsCoreBottom = isCoreBottom;
                    row.IsLowestUseful = LowestUsefulRegex.IsMatch(row.Text);
                    row.IsCamPos = CamPosRegex.IsMatch(row.Text);
                    row.IsWideCoord = WideCoordRegex.IsMatch(row.Text);
                    row.IsExcludedBottomNoise = ExcludedBottomNoiseRegex.IsMatch(row.Text);
                    row.IsAnchor = true;
                    anchorRows.Add(row);
                }
            }

            result.DetectedLineCount = rows.Count;
            result.MatchedAnchorCount = anchorRows.Count;
            if (anchorRows.Count < 2)
            {
                result.Success = false;
                result.Message = string.Format(CultureInfo.InvariantCulture, "r_DisplayInfo not detected (found {0} anchor(s)). Enable r_DisplayInfo 3 in-game.", anchorRows.Count);
                return result;
            }

            double[] maxXs = new double[anchorRows.Count];
            for (int i = 0; i < anchorRows.Count; i++) maxXs[i] = anchorRows[i].MaxX;
            Array.Sort(maxXs);
            double rightEdgeRef = maxXs[(int)Math.Floor((maxXs.Length - 1) * 0.75)];
            double rightTol = Math.Max(90.0, Math.Min(180.0, searchBitmap.Width * 0.16));

            List<DetectedRow> filtered = new List<DetectedRow>(anchorRows.Count);
            double rawMinAnchorY = double.MaxValue;
            double rawMaxAnchorY = double.MinValue;
            for (int i = 0; i < anchorRows.Count; i++)
            {
                if (anchorRows[i].MaxX >= rightEdgeRef - rightTol)
                {
                    filtered.Add(anchorRows[i]);
                    if (anchorRows[i].MinY < rawMinAnchorY) rawMinAnchorY = anchorRows[i].MinY;
                    if (anchorRows[i].MaxY > rawMaxAnchorY) rawMaxAnchorY = anchorRows[i].MaxY;
                }
            }
            if (filtered.Count < 2)
            {
                filtered = anchorRows;
                rawMinAnchorY = anchorRows[0].MinY;
                rawMaxAnchorY = anchorRows[0].MaxY;
                for (int i = 1; i < anchorRows.Count; i++)
                {
                    if (anchorRows[i].MinY < rawMinAnchorY) rawMinAnchorY = anchorRows[i].MinY;
                    if (anchorRows[i].MaxY > rawMaxAnchorY) rawMaxAnchorY = anchorRows[i].MaxY;
                }
            }

            List<DetectedRow> blockRows = new List<DetectedRow>(filtered);
            for (int i = 0; i < anchorRows.Count; i++)
            {
                DetectedRow r = anchorRows[i];
                if (!blockRows.Contains(r) && r.MinY >= rawMinAnchorY - 20.0 && r.MaxY <= rawMaxAnchorY + 20.0) blockRows.Add(r);
            }

            List<DetectedRow> coreRows = new List<DetectedRow>(blockRows.Count);
            for (int i = 0; i < blockRows.Count; i++)
            {
                if (blockRows[i].IsCoreTop || blockRows[i].IsCoreBottom) coreRows.Add(blockRows[i]);
            }
            if (coreRows.Count == 0) coreRows = blockRows;

            double minCoreX = double.MaxValue, maxCoreX = double.MinValue;
            double minCoreY = double.MaxValue, maxCoreY = double.MinValue;
            double maxCoreBottomY = double.MinValue, minExcludedBottomY = double.MaxValue;
            bool hasAnyCoreBottom = false, hasLowestUseful = false, hasCamPos = false, hasWideCoord = false, hasPuNetBlock = false;
            int zoneRowCount = 0;
            List<double> lineHeights = new List<double>(coreRows.Count);

            for (int i = 0; i < blockRows.Count; i++)
            {
                string rowText = blockRows[i].Text;
                if (string.IsNullOrEmpty(rowText)) continue;
                if (!hasPuNetBlock && PuNetAnchorRegex.IsMatch(rowText)) hasPuNetBlock = true;
                if (rowText.IndexOf("Zone", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    rowText.IndexOf("Pos", StringComparison.OrdinalIgnoreCase) >= 0) zoneRowCount++;
            }
            int rightAlignedRows = 0;
            for (int i = 0; i < rows.Count; i++) if (rows[i].MaxX >= rightEdgeRef - rightTol) rightAlignedRows++;
            bool isFullDisplayInfoBlock = hasPuNetBlock || rightAlignedRows >= 16;

            for (int i = 0; i < coreRows.Count; i++)
            {
                DetectedRow r = coreRows[i];
                if (r.MinX < minCoreX) minCoreX = r.MinX;
                if (r.MaxX > maxCoreX) maxCoreX = r.MaxX;
                if (r.MinY < minCoreY) minCoreY = r.MinY;
                if (r.MaxY > maxCoreY) maxCoreY = r.MaxY;
                if (r.IsCoreBottom) { hasAnyCoreBottom = true; if (r.MaxY > maxCoreBottomY) maxCoreBottomY = r.MaxY; }
                if (r.IsLowestUseful) hasLowestUseful = true;
                if (r.IsCamPos) hasCamPos = true;
                if (r.IsWideCoord) hasWideCoord = true;
                if (r.MedianWordH > 1.0) lineHeights.Add(r.MedianWordH);
                result.DetectedLines.Add(r.Text);
            }

            for (int i = 0; i < blockRows.Count; i++)
            {
                DetectedRow r = blockRows[i];
                if (r.IsExcludedBottomNoise && hasAnyCoreBottom && r.MinY > maxCoreBottomY - 2.0 && r.MinY < minExcludedBottomY)
                    minExcludedBottomY = r.MinY;
            }

            double lineH = 14.0;
            if (lineHeights.Count > 0) { lineHeights.Sort(); lineH = lineHeights[lineHeights.Count / 2]; }
            if (lineH < 10.0) lineH = 10.0;
            if (lineH > 40.0) lineH = 40.0;

            List<double> rowCenters = new List<double>(rows.Count);
            for (int i = 0; i < rows.Count; i++) if (rows[i].MaxX >= rightEdgeRef - rightTol) rowCenters.Add((rows[i].MinY + rows[i].MaxY) * 0.5);
            rowCenters.Sort();
            List<double> rowDys = new List<double>(rowCenters.Count);
            for (int i = 1; i < rowCenters.Count; i++)
            {
                double dy = rowCenters[i] - rowCenters[i - 1];
                if (dy >= 9.0 && dy <= 32.0) rowDys.Add(dy);
            }
            double rowPitch;
            if (rowDys.Count > 0) { rowDys.Sort(); rowPitch = rowDys[rowDys.Count / 2]; }
            else rowPitch = Math.Max(lineH * 1.28, screenBounds.Height * 0.012);

            int rightScreen = originScreenX + (int)Math.Ceiling(maxCoreX) + Math.Max(6, (int)(lineH * 0.5));
            if (screenBounds.Right - rightScreen <= 28) rightScreen = screenBounds.Right;
            if (rightScreen > screenBounds.Right) rightScreen = screenBounds.Right;

            int rawLeftScreen = originScreenX + (int)Math.Floor(minCoreX);
            int finalW = hasWideCoord
                ? Math.Max(rightScreen - (rawLeftScreen - Math.Max(26, (int)(lineH * 2.2))), (int)(lineH * 47.0))
                : Math.Max(rightScreen - (rawLeftScreen - Math.Max(20, (int)(lineH * 1.6))), (int)(lineH * 40.0));
            int maxSaneW = Math.Min((int)Math.Round(screenBounds.Width * 0.46, MidpointRounding.ToEven), Math.Max(680, (int)Math.Ceiling(lineH * 62.0)));
            if (finalW > maxSaneW) finalW = maxSaneW;
            int finalX = Math.Max(screenBounds.Left, rightScreen - finalW);
            finalW = Math.Min(screenBounds.Right - finalX, Math.Max(64, rightScreen - finalX));

            int topScreen = originScreenY + (int)Math.Floor(minCoreY) - Math.Max(4, (int)(lineH * 0.4));
            if (topScreen - screenBounds.Top <= 28) topScreen = screenBounds.Top;
            if (topScreen < screenBounds.Top) topScreen = screenBounds.Top;

            int bottomScreen;
            bool needsMapChangeMargin = isFullDisplayInfoBlock && zoneRowCount < 4;
            if (hasLowestUseful)
            {
                int basePad = Math.Max(6, (int)(lineH * 0.45));
                if (needsMapChangeMargin) basePad += Math.Max(22, (int)Math.Ceiling(lineH * 2.1));
                bottomScreen = originScreenY + (int)Math.Ceiling(maxCoreBottomY) + basePad;
            }
            else if (hasCamPos)
            {
                int pad = hasPuNetBlock ? Math.Max(18, (int)(lineH * 1.9)) : Math.Max(52, (int)(lineH * 4.8));
                bottomScreen = originScreenY + (int)Math.Ceiling(maxCoreBottomY) + pad;
            }
            else if (hasAnyCoreBottom)
            {
                bottomScreen = originScreenY + (int)Math.Ceiling(maxCoreBottomY) + Math.Max(78, (int)(lineH * 6.8));
            }
            else
            {
                double estRows = hasPuNetBlock ? 29.0 : 26.5;
                int minEstimatedBottom = topScreen + Math.Max((int)Math.Ceiling(rowPitch * estRows), (int)Math.Round(screenBounds.Height * 0.36, MidpointRounding.ToEven));
                int maxEstimatedBottom = screenBounds.Top + (int)Math.Round(screenBounds.Height * 0.44, MidpointRounding.ToEven);
                bottomScreen = Math.Max(originScreenY + (int)Math.Ceiling(maxCoreY) + 18, Math.Min(minEstimatedBottom, maxEstimatedBottom));
            }

            if (hasLowestUseful && !needsMapChangeMargin && minExcludedBottomY < double.MaxValue)
            {
                int hardCap = originScreenY + (int)Math.Floor(minExcludedBottomY) + 2;
                if (bottomScreen > hardCap && hardCap > topScreen + 64) bottomScreen = hardCap;
            }
            int maxSaneH = Math.Min((int)Math.Round(screenBounds.Height * 0.48, MidpointRounding.ToEven), Math.Max(390, (int)Math.Ceiling(Math.Max(lineH * 34.0, rowPitch * 31.0))));
            if (bottomScreen - topScreen > maxSaneH) bottomScreen = topScreen + maxSaneH;
            if (bottomScreen > screenBounds.Bottom) bottomScreen = screenBounds.Bottom;
            int finalH = Math.Max(64, bottomScreen - topScreen);
            if (topScreen + finalH > screenBounds.Bottom) topScreen = Math.Max(screenBounds.Top, screenBounds.Bottom - finalH);

            CaptureRegionConfig detected = new CaptureRegionConfig { X = finalX, Y = topScreen, Width = finalW, Height = finalH };
            detected.NormalizeAndClamp();

            result.Success = true;
            result.Region = detected;
            result.MatchedAnchorCount = coreRows.Count;
            result.HasBottomPlanetBlock = hasAnyCoreBottom;
            result.Message = string.Format(CultureInfo.InvariantCulture, "Detected {0} anchors ({1},{2} {3}x{4}){5}",
                coreRows.Count, detected.X, detected.Y, detected.Width, detected.Height, hasAnyCoreBottom ? string.Empty : " [top-only margin]");
            return result;
        }

        private static List<DetectedRow> ClusterWordsIntoRows(IList<OcrWordRect> words)
        {
            List<OcrWordRect> sorted = new List<OcrWordRect>(words);
            double[] heights = new double[sorted.Count];
            for (int i = 0; i < sorted.Count; i++) heights[i] = sorted[i].Height;
            Array.Sort(heights);
            double medianH = heights[heights.Length / 2];
            if (medianH < 4.0) medianH = 12.0;
            double rowTol = Math.Max(4.0, medianH * 0.55);

            sorted.Sort(delegate(OcrWordRect a, OcrWordRect b)
            {
                int cmp = a.CenterY.CompareTo(b.CenterY);
                return cmp != 0 ? cmp : a.X.CompareTo(b.X);
            });

            List<DetectedRow> rows = new List<DetectedRow>(24);
            List<OcrWordRect> cur = new List<OcrWordRect>(16);
            double meanY = sorted[0].CenterY;
            cur.Add(sorted[0]);
            for (int i = 1; i < sorted.Count; i++)
            {
                OcrWordRect w = sorted[i];
                if (Math.Abs(w.CenterY - meanY) <= rowTol)
                {
                    int n = cur.Count;
                    meanY = (meanY * n + w.CenterY) / (n + 1);
                    cur.Add(w);
                }
                else
                {
                    AppendHorizontalRowSegments(cur, rows);
                    cur.Clear();
                    cur.Add(w);
                    meanY = w.CenterY;
                }
            }
            if (cur.Count > 0) AppendHorizontalRowSegments(cur, rows);
            return rows;
        }

        private static void AppendHorizontalRowSegments(List<OcrWordRect> rowWords, List<DetectedRow> outRows)
        {
            if (rowWords == null || rowWords.Count == 0) return;
            rowWords.Sort(delegate(OcrWordRect a, OcrWordRect b) { return a.X.CompareTo(b.X); });
            double[] hs = new double[rowWords.Count];
            for (int i = 0; i < rowWords.Count; i++) hs[i] = rowWords[i].Height;
            Array.Sort(hs);
            double medH = Math.Max(8.0, hs[hs.Length / 2]);
            double maxGapX = Math.Max(72.0, medH * 6.5);

            List<OcrWordRect> seg = new List<OcrWordRect>(rowWords.Count);
            seg.Add(rowWords[0]);
            double prevRight = rowWords[0].X + rowWords[0].Width;
            for (int i = 1; i < rowWords.Count; i++)
            {
                OcrWordRect w = rowWords[i];
                if (w.X - prevRight > maxGapX) { outRows.Add(BuildRow(seg)); seg.Clear(); }
                seg.Add(w);
                double r = w.X + w.Width;
                if (r > prevRight) prevRight = r;
            }
            if (seg.Count > 0) outRows.Add(BuildRow(seg));
        }

        private static DetectedRow BuildRow(List<OcrWordRect> rowWords)
        {
            rowWords.Sort(delegate(OcrWordRect a, OcrWordRect b) { return a.X.CompareTo(b.X); });
            string[] parts = new string[rowWords.Count];
            double[] hs = new double[rowWords.Count];
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            for (int i = 0; i < rowWords.Count; i++)
            {
                OcrWordRect w = rowWords[i];
                parts[i] = w.Text;
                hs[i] = w.Height;
                if (w.X < minX) minX = w.X;
                if (w.X + w.Width > maxX) maxX = w.X + w.Width;
                if (w.Y < minY) minY = w.Y;
                if (w.Y + w.Height > maxY) maxY = w.Y + w.Height;
            }
            Array.Sort(hs);
            return new DetectedRow { Text = string.Join(" ", parts), MinX = minX, MaxX = maxX, MinY = minY, MaxY = maxY, MedianWordH = hs[hs.Length / 2] };
        }
    }
}

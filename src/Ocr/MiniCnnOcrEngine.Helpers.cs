using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;

namespace Apsil.Agent.Ocr
{
    public sealed partial class MiniCnnOcrEngine
    {
        public static bool IsTruncatedLeftAnchorRowText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            bool hasElevOrAlt = text.IndexOf("ElevationUnderCam", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Altitude", StringComparison.OrdinalIgnoreCase) >= 0;
            if (hasElevOrAlt && text.IndexOf("Radius", StringComparison.OrdinalIgnoreCase) < 0) return true;
            if (text.IndexOf("Pos:", StringComparison.OrdinalIgnoreCase) >= 0 && text.IndexOf("km", StringComparison.OrdinalIgnoreCase) >= 0 && text.IndexOf("Zone", StringComparison.OrdinalIgnoreCase) < 0) return true;
            return text.IndexOf("Planet Zone:", StringComparison.OrdinalIgnoreCase) >= 0 && text.IndexOf("CamPos", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static bool IsDisplayInfoAnchorRowText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("CamPos", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("CamDir", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("Zone", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Pos:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("Radius", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("ElevationUnderCam", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("Client:", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Current player", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("Planet:", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsLikelyPhantomCamPosText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            int n = text.Length, i = 0;
            while (i < n)
            {
                while (i < n && (text[i] < '0' || text[i] > '9')) i++;
                int start = i;
                while (i < n && text[i] >= '0' && text[i] <= '9') i++;
                if (i - start >= 8 && i < n && text[i] == '.') return true;
            }
            return false;
        }

        private static bool IsCamPosRowText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.IndexOf("CamPos", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return text.IndexOf("Planet", StringComparison.OrdinalIgnoreCase) >= 0 && text.IndexOf("Zone", StringComparison.OrdinalIgnoreCase) >= 0 && text.IndexOf("Pos:", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static bool IsPlanetStatusRowText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.IndexOf("Load", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Complete", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return text.IndexOf("Planet:", StringComparison.OrdinalIgnoreCase) >= 0 && !IsCamPosRowText(text);
        }

        private static bool HasAtLeastTwoDecimalCoords(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            int matches = 0, n = text.Length, i = 0;
            while (i < n)
            {
                while (i < n && (text[i] == ' ' || text[i] == '\t' || text[i] == '_')) i++;
                int start = i;
                while (i < n && text[i] != ' ' && text[i] != '\t' && text[i] != '_') i++;
                int len = i - start;
                if (len >= 3)
                {
                    int dot = text.IndexOf('.', start, len);
                    if (dot > start && dot < i - 1 && text[dot - 1] >= '0' && text[dot - 1] <= '9' && text[dot + 1] >= '0' && text[dot + 1] <= '9')
                    {
                        if (++matches >= 2) return true;
                    }
                }
            }
            return false;
        }

        private static bool IsZoneAnchorText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("Zone", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Pos", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("Root", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Solar", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool ShouldUpdateCachedMetaLine(string existingLine, string candidateLine, bool isPlanet)
        {
            if (string.IsNullOrWhiteSpace(candidateLine)) return false;
            if (string.IsNullOrWhiteSpace(existingLine)) return true;
            DisplayInfoSnapshot curSnap = DisplayInfoParser.ParseLines(new string[] { existingLine }, null);
            DisplayInfoSnapshot candSnap = DisplayInfoParser.ParseLines(new string[] { candidateLine }, null);
            string curVal = curSnap != null ? (isPlanet ? curSnap.Planet : curSnap.CurrentLocation) : null;
            string candVal = candSnap != null ? (isPlanet ? candSnap.Planet : candSnap.CurrentLocation) : null;
            if (string.IsNullOrWhiteSpace(candVal)) return false;
            if (string.IsNullOrWhiteSpace(curVal)) return true;
            if (string.Equals(curVal, candVal, StringComparison.OrdinalIgnoreCase)) return false;
            int diff = Math.Abs(curVal.Length - candVal.Length);
            int minLen = Math.Min(curVal.Length, candVal.Length);
            for (int i = 0; i < minLen; i++) if (char.ToUpperInvariant(curVal[i]) != char.ToUpperInvariant(candVal[i])) diff++;
            if (diff > 4) return true;
            return ScoreMetaNoise(candVal) < ScoreMetaNoise(curVal);
        }

        private static int ScoreMetaNoise(string value)
        {
            if (string.IsNullOrEmpty(value)) return 999;
            int noise = 0;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '0' && ((i > 0 && (value[i - 1] == 'O' || value[i - 1] == '0')) || (i + 1 < value.Length && (value[i + 1] == 'O' || value[i + 1] == 'C')))) noise += 2;
                else if (c == '1' && ((i > 0 && (value[i - 1] == 'l' || value[i - 1] == 'I')) || (i + 1 < value.Length && (value[i + 1] == 'l' || value[i + 1] == 'I')))) noise += 2;
                else if (i > 0 && char.IsLower(value[i - 1]) && (c == '0' || c == '1' || c == '5' || c == '8') && i + 2 < value.Length && char.IsDigit(value[i + 1]) && char.IsDigit(value[i + 2])) noise += 2;
                else if (i > 0 && i + 1 < value.Length && char.IsDigit(value[i - 1]) && char.IsDigit(value[i + 1]) && (c == 'O' || c == 'I' || c == 'l' || c == 'S' || c == 'B')) noise += 2;
                else if (i > 0 && i + 1 < value.Length && char.IsLetter(value[i - 1]) && char.IsLetter(value[i + 1]) && char.IsDigit(c)) noise += 2;
                else if (c == ' ' || c == '\t') noise++;
            }
            if (value.IndexOf("__", StringComparison.Ordinal) >= 0) noise += 2;
            return noise;
        }

        private static bool HasValidPlanetFixed(string camPosText, DisplayInfoParseContext parseCtx)
        {
            if (string.IsNullOrWhiteSpace(camPosText) || !IsCamPosRowText(camPosText)) return false;
            DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(new string[] { camPosText }, parseCtx);
            if (snap == null || snap.WorldPosM == null || snap.WorldFrameKind != CoordinateFrameKind.PlanetFixed) return false;
            return !(parseCtx != null && parseCtx.ExpectedWorldPosM != null && parseCtx.MaxWorldStepM > 0.0) || IsWithinExpectedStep(snap.WorldPosM, parseCtx);
        }

        private static double ClampRoundConf(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return 0.0;
            if (v < 0.0) return 0.0;
            if (v > 1.0) return 1.0;
            return Math.Round(v, 2);
        }

        private static void ReplaceLine(List<string> lines, ref string currentText, string newText)
        {
            int idx = !string.IsNullOrEmpty(currentText) ? lines.LastIndexOf(currentText) : -1;
            if (idx >= 0) lines[idx] = newText; else lines.Add(newText);
            currentText = newText;
        }

        private int ComputeSafeCropStartX(int imgW, RowGridResult grid, int usedCropStartX, int usedCropEndX, int firstCharT)
        {
            if (firstCharT < 0) return 0;
            int srcW = Math.Max(32, usedCropEndX - usedCropStartX);
            int dstW = Math.Max(16, (int)Math.Round(srcW * (double)_shared.Model.DstHeight / (double)Math.Max(12, grid.StripHeight), MidpointRounding.ToEven));
            if ((dstW & 1) != 0) dstW++;
            int safeStart = usedCropStartX + (int)Math.Floor((firstCharT * 2.0) * srcW / (double)dstW) - (int)Math.Round(grid.Pitch * 4.5, MidpointRounding.ToEven);
            if (safeStart < 0) safeStart = 0;
            int maxStart = Math.Max(0, imgW - 32);
            return safeStart > maxStart ? maxStart : safeStart;
        }

        private int ComputeSafeCropEndX(int imgW, RowGridResult grid, int usedCropStartX, int usedCropEndX, int lastCharT, int safeStartX)
        {
            if (lastCharT < 0) return imgW;
            int srcW = Math.Max(32, usedCropEndX - usedCropStartX);
            int dstW = Math.Max(16, (int)Math.Round(srcW * (double)_shared.Model.DstHeight / (double)Math.Max(12, grid.StripHeight), MidpointRounding.ToEven));
            if ((dstW & 1) != 0) dstW++;
            int safeEnd = usedCropStartX + (int)Math.Ceiling((lastCharT * 2.0 + 2.0) * srcW / (double)dstW) + (int)Math.Round(grid.Pitch * 4.5, MidpointRounding.ToEven);
            if (safeEnd > imgW) safeEnd = imgW;
            int minEnd = Math.Min(imgW, safeStartX + Math.Max(64, (int)Math.Round(grid.Pitch * 10.0, MidpointRounding.ToEven)));
            return safeEnd < minEnd ? minEnd : safeEnd;
        }

        private void DecodeFullTargetRows(
            byte[] bgra, int width, int height, RowGridResult grid,
            bool[] decodedMask, string[] decodedTexts, int[] decodedCrops, int[] decodedCropEnds,
            int[] decodedFirstCharT, int[] decodedLastCharT, string[] decodedAlts,
            List<string> lines, ref double probSum, ref int probCount, ref bool leftClipped, ref bool bottomTight)
        {
            int nRows = grid.Centers.Length;
            int[] newCropStartX = new int[nRows];
            int[] newCropEndX = new int[nRows];
            for (int initI = 0; initI < nRows; initI++) newCropEndX[initI] = width;
            List<int> zoneRows = new List<int>(5);
            List<string> zoneTexts = new List<string>(5);
            int newCamPosIdx = -1, newRadiusIdx = -1, newLocIdx = -1, newPlanetIdx = -1, newNoPlanetIdx = -1;
            string newClient = null, newLoc = null, newPlanet = null;
            bool sawNoPlanet = false;
            int anchorMinLeftPx = int.MaxValue;
            int topEnd = Math.Min(nRows - 1, 6);
            int botStart = (nRows < 16) ? (topEnd + 1) : Math.Max(topEnd + 1, 10);
            int botEnd = (nRows < 16) ? (nRows - 1) : Math.Min(nRows - 1, 32);

            for (int r = 0; r <= topEnd; r++)
            {
                if (!decodedMask[r]) DecodeAndCollectTracked(bgra, width, height, grid, r, 0, width, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                int sc = ComputeSafeCropStartX(width, grid, decodedCrops[r], decodedCropEnds[r], decodedFirstCharT[r]);
                newCropStartX[r] = sc;
                newCropEndX[r] = ComputeSafeCropEndX(width, grid, decodedCrops[r], decodedCropEnds[r], decodedLastCharT[r], sc);
                if (IsDisplayInfoAnchorRowText(decodedTexts[r])) { int fp = ComputeFirstCharPx(width, grid, decodedCrops[r], decodedCropEnds[r], decodedFirstCharT[r]); if (fp >= 0 && fp < anchorMinLeftPx) anchorMinLeftPx = fp; }
                bool prevNoPlanet = sawNoPlanet; string prevLoc = newLoc, prevPlanet = newPlanet;
                ClassifyDecodedRow(r, decodedTexts[r], zoneRows, zoneTexts, ref newCamPosIdx, ref newRadiusIdx, ref newClient, ref newLoc, ref newPlanet, ref sawNoPlanet);
                if (sawNoPlanet && !prevNoPlanet) newNoPlanetIdx = r;
                if (newLoc != prevLoc) newLocIdx = r;
                if (newPlanet != prevPlanet) newPlanetIdx = r;
            }

            int botHintStartX = (anchorMinLeftPx < int.MaxValue && anchorMinLeftPx > (int)Math.Round(grid.Pitch * 12.0, MidpointRounding.ToEven))
                ? Math.Max(0, anchorMinLeftPx - (int)Math.Round(grid.Pitch * 10.0, MidpointRounding.ToEven)) : 0;
            for (int r = botStart; r <= botEnd; r++)
            {
                if (!decodedMask[r]) DecodeAndCollectTracked(bgra, width, height, grid, r, botHintStartX, width, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                int sc = ComputeSafeCropStartX(width, grid, decodedCrops[r], decodedCropEnds[r], decodedFirstCharT[r]);
                newCropStartX[r] = sc;
                newCropEndX[r] = ComputeSafeCropEndX(width, grid, decodedCrops[r], decodedCropEnds[r], decodedLastCharT[r], sc);
                if (IsDisplayInfoAnchorRowText(decodedTexts[r])) { int fp = ComputeFirstCharPx(width, grid, decodedCrops[r], decodedCropEnds[r], decodedFirstCharT[r]); if (fp >= 0 && fp < anchorMinLeftPx) anchorMinLeftPx = fp; }
                bool prevNoPlanet = sawNoPlanet; string prevLoc = newLoc, prevPlanet = newPlanet;
                ClassifyDecodedRow(r, decodedTexts[r], zoneRows, zoneTexts, ref newCamPosIdx, ref newRadiusIdx, ref newClient, ref newLoc, ref newPlanet, ref sawNoPlanet);
                if (sawNoPlanet && !prevNoPlanet) newNoPlanetIdx = r;
                if (newLoc != prevLoc) newLocIdx = r;
                if (newPlanet != prevPlanet) newPlanetIdx = r;
                if (nRows >= 16 && (newRadiusIdx >= 0 || sawNoPlanet)) break;
            }

            // Fallback scan for rows 7..9 when nRows >= 16 and bottom/zone anchors were missed.
            int prePlanetZoneIdx = -1, preSolarOrRootIdx = -1;
            for (int zi = 0; zi < zoneRows.Count; zi++)
            {
                string zt = zoneTexts[zi];
                if (zt.IndexOf("Root", StringComparison.OrdinalIgnoreCase) >= 0 || zt.IndexOf("SolarSystem", StringComparison.OrdinalIgnoreCase) >= 0) preSolarOrRootIdx = zoneRows[zi];
                else if (zt.IndexOf("OOC_", StringComparison.OrdinalIgnoreCase) >= 0 || zt.IndexOf("keeger_segment", StringComparison.OrdinalIgnoreCase) >= 0 || zt.IndexOf("km", StringComparison.OrdinalIgnoreCase) >= 0) prePlanetZoneIdx = zoneRows[zi];
            }
            if (ShouldScanMiddleFallbackRows(nRows, newCamPosIdx, newRadiusIdx, prePlanetZoneIdx, preSolarOrRootIdx, sawNoPlanet))
            {
                int midEnd = Math.Min(nRows - 1, 9);
                for (int r = 7; r <= midEnd; r++)
                {
                    if (!decodedMask[r]) DecodeAndCollectTracked(bgra, width, height, grid, r, 0, width, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                    int sc = ComputeSafeCropStartX(width, grid, decodedCrops[r], decodedCropEnds[r], decodedFirstCharT[r]);
                    newCropStartX[r] = sc;
                    newCropEndX[r] = ComputeSafeCropEndX(width, grid, decodedCrops[r], decodedCropEnds[r], decodedLastCharT[r], sc);
                    if (IsDisplayInfoAnchorRowText(decodedTexts[r])) { int fp = ComputeFirstCharPx(width, grid, decodedCrops[r], decodedCropEnds[r], decodedFirstCharT[r]); if (fp >= 0 && fp < anchorMinLeftPx) anchorMinLeftPx = fp; }
                    bool prevNoPlanet = sawNoPlanet; string prevLoc = newLoc, prevPlanet = newPlanet;
                    ClassifyDecodedRow(r, decodedTexts[r], zoneRows, zoneTexts, ref newCamPosIdx, ref newRadiusIdx, ref newClient, ref newLoc, ref newPlanet, ref sawNoPlanet);
                    if (sawNoPlanet && !prevNoPlanet) newNoPlanetIdx = r;
                    if (newLoc != prevLoc) newLocIdx = r;
                    if (newPlanet != prevPlanet) newPlanetIdx = r;
                }
            }

            if (newCamPosIdx < 0 && newRadiusIdx >= 1 && !sawNoPlanet)
            {
                int candIdx = newRadiusIdx - 1;
                bool wasDecoded = decodedMask[candIdx];
                if (!wasDecoded)
                {
                    DecodeAndCollectTracked(bgra, width, height, grid, candIdx, 0, width, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                    int sc = ComputeSafeCropStartX(width, grid, decodedCrops[candIdx], decodedCropEnds[candIdx], decodedFirstCharT[candIdx]);
                    newCropStartX[candIdx] = sc;
                    newCropEndX[candIdx] = ComputeSafeCropEndX(width, grid, decodedCrops[candIdx], decodedCropEnds[candIdx], decodedLastCharT[candIdx], sc);
                }
                string candText = decodedTexts[candIdx];
                bool isNonCamPosMeta = IsPlanetStatusRowText(candText) || (!string.IsNullOrEmpty(candText) && (candText.IndexOf("Current player", StringComparison.OrdinalIgnoreCase) >= 0 || candText.IndexOf("No Current Planet", StringComparison.OrdinalIgnoreCase) >= 0));
                if (isNonCamPosMeta) { if (!wasDecoded) ClassifyDecodedRow(candIdx, candText, zoneRows, zoneTexts, ref newCamPosIdx, ref newRadiusIdx, ref newClient, ref newLoc, ref newPlanet, ref sawNoPlanet); }
                else if (IsCamPosRowText(candText) || HasAtLeastTwoDecimalCoords(candText)) newCamPosIdx = candIdx;
            }

            string planetToken = ExtractPlanetToken(newPlanet);
            int newShipZoneIdx = -1, newPlanetZoneIdx = -1, newSolarOrRootIdx = -1;
            bool hasRootRow = false;
            List<int> otherZoneRows = new List<int>(3);
            for (int i = 0; i < zoneRows.Count; i++)
            {
                int r = zoneRows[i]; string t = zoneTexts[i];
                if (t.IndexOf("Root", StringComparison.OrdinalIgnoreCase) >= 0) { hasRootRow = true; newSolarOrRootIdx = r; }
                else if (t.IndexOf("SolarSystem", StringComparison.OrdinalIgnoreCase) >= 0) { if (!hasRootRow) newSolarOrRootIdx = r; }
                else if (t.IndexOf("OOC_", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("keeger_segment", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("km", StringComparison.OrdinalIgnoreCase) >= 0 || (!string.IsNullOrEmpty(planetToken) && t.IndexOf(planetToken, StringComparison.OrdinalIgnoreCase) >= 0))
                    newPlanetZoneIdx = r;
                else otherZoneRows.Add(r);
            }
            if (otherZoneRows.Count == 1) newShipZoneIdx = otherZoneRows[0];
            else if (otherZoneRows.Count >= 2) { newShipZoneIdx = otherZoneRows[0]; if (newPlanetZoneIdx < 0) newPlanetZoneIdx = otherZoneRows[otherZoneRows.Count - 1]; }

            int highestBottomAnchorRow = Math.Max(Math.Max(Math.Max(newRadiusIdx, newCamPosIdx), Math.Max(newNoPlanetIdx, newPlanetIdx)), newLocIdx);
            bool hasBottomAnchor = (newRadiusIdx >= 0 || newCamPosIdx >= 0 || sawNoPlanet || newPlanetIdx >= 0);
            bool hasLowestBottomAnchor = (newRadiusIdx >= 0 || sawNoPlanet);
            double anchorMaxBottomY = (highestBottomAnchorRow >= 0 && highestBottomAnchorRow < nRows) ? (grid.Centers[highestBottomAnchorRow] + grid.Pitch * 0.65) : 0.0;
            if (highestBottomAnchorRow >= 0 && newRadiusIdx < 0 && !sawNoPlanet && grid.Centers[highestBottomAnchorRow] >= height - grid.Pitch * 1.55) bottomTight = true;

            lock (_shared.LayoutLock)
            {
                _shared.LastRowCount = nRows; _shared.LastImgW = width; _shared.LastImgH = height; _shared.LastPitch = grid.Pitch;
                _shared.RowCropStartX = newCropStartX; _shared.RowCropEndX = newCropEndX;
                _shared.ShipZoneRowIdx = newShipZoneIdx; _shared.PlanetZoneRowIdx = sawNoPlanet ? -1 : newPlanetZoneIdx;
                _shared.SolarOrRootRowIdx = newSolarOrRootIdx; _shared.CamPosRowIdx = sawNoPlanet ? -1 : newCamPosIdx;
                _shared.RadiusRowIdx = sawNoPlanet ? -1 : newRadiusIdx;
                _shared.LastBottomEdgeTight = bottomTight; _shared.LastAnchorMinLeftPx = (anchorMinLeftPx < int.MaxValue) ? anchorMinLeftPx : -1;
                _shared.LastAnchorMaxBottomY = anchorMaxBottomY; _shared.LastHasBottomAnchor = hasBottomAnchor; _shared.LastHasLowestBottomAnchor = hasLowestBottomAnchor;
                _shared.FullScanCount++;
                string prevPlanetToken = !string.IsNullOrEmpty(_shared.CachedPlanetLine) ? ExtractPlanetToken(_shared.CachedPlanetLine) : null;
                string newPlanetToken = !string.IsNullOrEmpty(newPlanet) ? ExtractPlanetToken(newPlanet) : null;
                bool planetChanged = !string.IsNullOrEmpty(prevPlanetToken) && !string.IsNullOrEmpty(newPlanetToken) &&
                                     !string.Equals(prevPlanetToken, newPlanetToken, StringComparison.OrdinalIgnoreCase);
                bool scannedPlanetArea = sawNoPlanet || !hasBottomAnchor || nRows < 16 || newRadiusIdx > botStart || newCamPosIdx > botStart;
                bool scannedLocArea = sawNoPlanet || !hasBottomAnchor || nRows < 16 || newPlanetIdx > botStart || newCamPosIdx > botStart + 1;
                if (sawNoPlanet)
                {
                    _shared.CachedPlanetLine = null;
                    if (string.IsNullOrEmpty(newLoc)) _shared.CachedLocationLine = null;
                }
                else if (!string.IsNullOrEmpty(newPlanet))
                {
                    if (planetChanged || ShouldUpdateCachedMetaLine(_shared.CachedPlanetLine, newPlanet, true))
                        _shared.CachedPlanetLine = newPlanet;
                    if (planetChanged && string.IsNullOrEmpty(newLoc))
                        _shared.CachedLocationLine = null;
                }
                else if (scannedPlanetArea)
                {
                    _shared.CachedPlanetLine = null;
                }
                if (!string.IsNullOrEmpty(newClient)) _shared.CachedClientLine = newClient;
                if (!string.IsNullOrEmpty(newLoc))
                {
                    if (planetChanged || ShouldUpdateCachedMetaLine(_shared.CachedLocationLine, newLoc, false))
                        _shared.CachedLocationLine = newLoc;
                }
                else if (planetChanged || scannedLocArea)
                {
                    _shared.CachedLocationLine = null;
                }
                DateTime fullNow = _shared.UtcNow();
                if (newShipZoneIdx >= 0 && newShipZoneIdx < nRows && !string.IsNullOrWhiteSpace(decodedTexts[newShipZoneIdx]))
                {
                    byte[] shipSig = new byte[RowSigSamples];
                    ComputeRowLuminanceSignatureAndMae(bgra, width, height, grid.Centers[newShipZoneIdx], newCropStartX[newShipZoneIdx], newCropEndX[newShipZoneIdx], null, shipSig);
                    _shared.CachedShipZoneLine = decodedTexts[newShipZoneIdx]; _shared.LastShipZoneDecodeUtc = fullNow; _shared.LastShipZoneRowSig = shipSig;
                }
                else { _shared.CachedShipZoneLine = null; _shared.LastShipZoneDecodeUtc = DateTime.MinValue; _shared.LastShipZoneRowSig = null; }
                if (newSolarOrRootIdx >= 0 && newSolarOrRootIdx < nRows && !string.IsNullOrWhiteSpace(decodedTexts[newSolarOrRootIdx]))
                { _shared.CachedSolarOrRootLine = decodedTexts[newSolarOrRootIdx]; _shared.LastSolarDecodeUtc = fullNow; }
                else { _shared.CachedSolarOrRootLine = null; _shared.LastSolarDecodeUtc = DateTime.MinValue; }
                if (!sawNoPlanet && newRadiusIdx >= 0 && newRadiusIdx < nRows && !string.IsNullOrWhiteSpace(decodedTexts[newRadiusIdx]))
                { _shared.CachedRadiusLine = decodedTexts[newRadiusIdx]; _shared.LastRadiusDecodeUtc = fullNow; }
                else { _shared.CachedRadiusLine = null; _shared.LastRadiusDecodeUtc = DateTime.MinValue; }
                _shared.LastFullScanUtc = fullNow;
                bool currentHasPlanet = !sawNoPlanet && (newCamPosIdx >= 0 || newRadiusIdx >= 0 || newPlanetZoneIdx >= 0 || !string.IsNullOrEmpty(newPlanet));
                _shared.CurrentHasPlanetBlock = currentHasPlanet;
                _shared.SaveCurrentLayoutLocked(currentHasPlanet);
            }
        }

        private int ComputeFirstCharPx(int imgW, RowGridResult grid, int usedCropStartX, int usedCropEndX, int firstCharT)
        {
            if (firstCharT < 0) return -1;
            int srcW = Math.Max(32, usedCropEndX - usedCropStartX);
            int dstW = Math.Max(16, (int)Math.Round(srcW * (double)_shared.Model.DstHeight / (double)Math.Max(12, grid.StripHeight), MidpointRounding.ToEven));
            if ((dstW & 1) != 0) dstW++;
            int px = usedCropStartX + (int)Math.Floor((firstCharT * 2.0) * srcW / (double)dstW);
            return px < 0 ? 0 : (px >= imgW ? imgW - 1 : px);
        }

        private static string ExtractPlanetToken(string planetLine)
        {
            if (string.IsNullOrEmpty(planetLine)) return null;
            int colon = planetLine.IndexOf(':');
            if (colon < 0 || colon + 1 >= planetLine.Length) return null;
            string rest = planetLine.Substring(colon + 1).Trim();
            int end = rest.IndexOfAny(new char[] { ' ', '(' });
            string token = (end > 0) ? rest.Substring(0, end) : rest;
            return (token.Length >= 4) ? token : null;
        }

        internal static bool ShouldScanMiddleFallbackRows(
            int nRows, int newCamPosIdx, int newRadiusIdx, int newPlanetZoneIdx, int newSolarOrRootIdx, bool sawNoPlanet)
        {
            if (nRows < 16 || sawNoPlanet) return false;
            bool missingPlanetPos = newCamPosIdx < 0 && newRadiusIdx < 0;
            bool missingZone = newPlanetZoneIdx < 0 && newSolarOrRootIdx < 0;
            return missingPlanetPos || missingZone;
        }

        private static void ClassifyDecodedRow(int rowIdx, string text, List<int> zoneRows, List<string> zoneTexts,
            ref int camPosIdx, ref int radiusIdx, ref string clientLine, ref string locLine, ref string planetLine, ref bool sawNoPlanet)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (rowIdx >= 2 && rowIdx <= 9 && !IsCamPosRowText(text) && text.IndexOf("Zone", StringComparison.OrdinalIgnoreCase) >= 0) { zoneRows.Add(rowIdx); zoneTexts.Add(text); }
            if (text.IndexOf("No Current Planet", StringComparison.OrdinalIgnoreCase) >= 0) sawNoPlanet = true;
            else if (IsCamPosRowText(text)) camPosIdx = rowIdx;
            else if (text.IndexOf("Radius", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("ElevationUnderCam", StringComparison.OrdinalIgnoreCase) >= 0) radiusIdx = rowIdx;
            else if (rowIdx == 0 && text.IndexOf("Client", StringComparison.OrdinalIgnoreCase) >= 0) clientLine = text;
            else if (text.IndexOf("Current player location", StringComparison.OrdinalIgnoreCase) >= 0) locLine = text;
            else if (text.IndexOf("Planet:", StringComparison.OrdinalIgnoreCase) >= 0 && !IsCamPosRowText(text)) planetLine = text;
        }

        private DisplayInfoSnapshot RunWinRtFallbackSnapshot(Func<Bitmap> lazyBitmapProvider)
        {
            DateTime nowUtc = _shared.UtcNow();
            lock (_shared.LayoutLock)
            {
                if (_shared.LastWinRtFallbackUtc != DateTime.MinValue)
                {
                    double elapsedMs = (nowUtc - _shared.LastWinRtFallbackUtc).TotalMilliseconds;
                    if (elapsedMs >= 0.0 && elapsedMs < WinRtFallbackCooldownMs)
                    {
                        return new DisplayInfoSnapshot();
                    }
                }
                _shared.LastWinRtFallbackUtc = nowUtc;
            }
            Interlocked.Increment(ref _shared.WinRtFallbacks);
            Bitmap bmp = lazyBitmapProvider != null ? lazyBitmapProvider() : null;
            if (bmp == null) return new DisplayInfoSnapshot();
            if (_winRtFallback == null) _winRtFallback = new WinRtDisplayInfoOcrEngine(_shared.LanguageTag, _shared.EnableRowBandPacking);
            return DisplayInfoParser.ParseLines(_winRtFallback.RecognizeLines(bmp) ?? new List<string>(0));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_winRtFallback != null) { try { _winRtFallback.Dispose(); } catch { } _winRtFallback = null; }
        }
    }
}

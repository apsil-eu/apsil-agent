using System;
using System.Collections.Generic;
using System.Threading;
using Apsil.Agent.Common;

namespace Apsil.Agent.Ocr
{
    public sealed partial class MiniCnnOcrEngine
    {
        private bool TryQuickShiftCamPosAnchor(
            byte[] bgra, int width, int height, RowGridResult grid, int nRows, bool hasPlanetAnchor,
            ref int camPosRowIdx, ref string camPosText, DateTime nowUtc, double resyncInterval,
            string cachedClient, string cachedLoc, string cachedPlanet,
            bool[] decodedMask, string[] decodedTexts, int[] decodedCrops, int[] decodedCropEnds,
            int[] decodedFirstCharT, int[] decodedLastCharT, string[] decodedAlts, List<string> lines,
            ref double probSum, ref int probCount, ref bool leftClipped)
        {
            if (!hasPlanetAnchor || camPosRowIdx < 3) return false;
            int[] deltas = new int[] { 1, -1, 2, -2 };
            for (int di = 0; di < deltas.Length; di++)
            {
                int d = deltas[di];
                int candRow = camPosRowIdx + d;
                if (candRow < 2 || candRow >= nRows) continue;
                string candTxt = decodedMask[candRow]
                    ? decodedTexts[candRow]
                    : DecodeAndCollectTracked(bgra, width, height, grid, candRow, 0, width, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                if (!IsCamPosRowText(candTxt)) continue;

                camPosText = candTxt;
                camPosRowIdx = candRow;
                Interlocked.Increment(ref _shared.QuickRowShiftResyncs);
                lock (_shared.LayoutLock)
                {
                    _shared.CamPosRowIdx = candRow;
                    if (_shared.RadiusRowIdx >= 2) { int nr = _shared.RadiusRowIdx + d; _shared.RadiusRowIdx = (nr >= 2 && nr < nRows) ? nr : -1; }
                    if (_shared.PlanetZoneRowIdx >= 2) { int np = _shared.PlanetZoneRowIdx + d; _shared.PlanetZoneRowIdx = (np >= 2 && np < nRows) ? np : -1; }
                    if (_shared.SolarOrRootRowIdx >= 2) { int ns = _shared.SolarOrRootRowIdx + d; _shared.SolarOrRootRowIdx = (ns >= 2 && ns < nRows) ? ns : -1; }
                    if (_shared.ShipZoneRowIdx >= 2) { int nsh = _shared.ShipZoneRowIdx + d; _shared.ShipZoneRowIdx = (nsh >= 2 && nsh < nRows) ? nsh : -1; }
                    _shared.RowCropStartX = null; _shared.RowCropEndX = null;
                    _shared.CachedShipZoneLine = null; _shared.LastShipZoneRowSig = null;
                    _shared.CachedSolarOrRootLine = null; _shared.CachedRadiusLine = null;
                    _shared.LastFullScanUtc = nowUtc.AddMilliseconds(-(resyncInterval - 500.0));
                    _shared.LastCallUsedFastPath = true;
                }
                if (!decodedMask[0] && !string.IsNullOrEmpty(cachedClient)) lines.Add(cachedClient);
                if (!string.IsNullOrEmpty(cachedLoc)) lines.Add(cachedLoc);
                if (!string.IsNullOrEmpty(cachedPlanet)) lines.Add(cachedPlanet);
                return true;
            }
            return false;
        }

        private static DisplayInfoSnapshot TryRescueWithTop2(DisplayInfoSnapshot primary, string[] decodedAlts, int nRows, List<string> lines, DisplayInfoParseContext parseCtx)
        {
            if (primary != null && primary.WorldPosM != null && IsWithinExpectedStep(primary.WorldPosM, parseCtx)) return null;
            for (int r = 0; r < nRows; r++)
            {
                string alt = decodedAlts[r];
                if (string.IsNullOrEmpty(alt)) continue;
                if (alt.IndexOf("CamPos", StringComparison.OrdinalIgnoreCase) < 0 && alt.IndexOf("Pos:", StringComparison.OrdinalIgnoreCase) < 0) continue;
                List<string> candLines = new List<string>(lines.Count + 1);
                for (int i = 0; i < lines.Count; i++) candLines.Add(lines[i]);
                candLines.Add(alt);
                DisplayInfoSnapshot cand = DisplayInfoParser.ParseLines(candLines, parseCtx);
                if (cand != null && cand.WorldPosM != null && IsWithinExpectedStep(cand.WorldPosM, parseCtx)) return cand;
            }
            return null;
        }

        private static bool IsWithinExpectedStep(Vec3 pos, DisplayInfoParseContext ctx)
        {
            if (pos == null || ctx == null || ctx.ExpectedWorldPosM == null || ctx.MaxWorldStepM <= 0.0) return false;
            return Math.Abs(pos.X - ctx.ExpectedWorldPosM.X) <= ctx.MaxWorldStepM &&
                   Math.Abs(pos.Y - ctx.ExpectedWorldPosM.Y) <= ctx.MaxWorldStepM &&
                   Math.Abs(pos.Z - ctx.ExpectedWorldPosM.Z) <= ctx.MaxWorldStepM;
        }

        private string DecodeAndCollectTracked(
            byte[] bgra, int width, int height, RowGridResult grid, int rowIdx, int cropStartX, int cropEndX,
            List<string> lines, bool[] decodedMask, string[] decodedTexts, int[] decodedCrops, int[] decodedCropEnds,
            int[] decodedFirstCharT, int[] decodedLastCharT, string[] decodedAlts,
            ref double probSum, ref int probCount, ref bool leftClipped)
        {
            int firstCharT, lastCharT, usedCrop, usedEnd; string altText; double rowProb;
            string txt = DecodeAndCollect(bgra, width, height, grid, rowIdx, cropStartX, cropEndX, lines, decodedMask, ref probSum, ref probCount,
                out firstCharT, out lastCharT, out usedCrop, out usedEnd, out altText, out rowProb);
            decodedTexts[rowIdx] = txt; decodedCrops[rowIdx] = usedCrop; decodedCropEnds[rowIdx] = usedEnd;
            decodedFirstCharT[rowIdx] = firstCharT; decodedLastCharT[rowIdx] = lastCharT; decodedAlts[rowIdx] = altText;
            _decodedProbs[rowIdx] = rowProb;
            if ((usedCrop == 0 && firstCharT >= 0 && firstCharT <= 3 && IsDisplayInfoAnchorRowText(txt)) || IsTruncatedLeftAnchorRowText(txt))
                leftClipped = true;
            return txt;
        }

        private string DecodeAndCollect(
            byte[] bgra, int width, int height, RowGridResult grid, int rowIdx, int cropStartX, int cropEndX,
            List<string> lines, bool[] decodedMask, ref double probSum, ref int probCount,
            out int firstCharT, out int lastCharT, out int usedCropStartX, out int usedCropEndX, out string altText, out double rowProb)
        {
            decodedMask[rowIdx] = true;
            usedCropStartX = cropStartX;
            usedCropEndX = (cropEndX > 0 && cropEndX <= width) ? cropEndX : width;
            int dstW = _shared.Model.ExtractAndResizeStripRgb(bgra, width, height, grid.Centers[rowIdx], grid.StripHeight, usedCropStartX, usedCropEndX, _ws);
            int outT;
            _shared.Model.Forward(_ws.InputChw, dstW, _ws, out outT);
            _lastOutT = outT;
            string text = _shared.Model.CtcDecodeWithTop2(_ws.Logits, outT, _ws, out rowProb, out firstCharT, out lastCharT, out altText);

            bool hitLeft = (usedCropStartX > 0 && ((firstCharT >= 0 && firstCharT <= 3) || IsTruncatedLeftAnchorRowText(text)));
            bool hitRight = (usedCropEndX < width && lastCharT >= 0 && lastCharT >= outT - 4);
            if (hitLeft || hitRight)
            {
                if (hitLeft) usedCropStartX = 0;
                if (hitRight) usedCropEndX = width;
                dstW = _shared.Model.ExtractAndResizeStripRgb(bgra, width, height, grid.Centers[rowIdx], grid.StripHeight, usedCropStartX, usedCropEndX, _ws);
                _shared.Model.Forward(_ws.InputChw, dstW, _ws, out outT);
                _lastOutT = outT;
                text = _shared.Model.CtcDecodeWithTop2(_ws.Logits, outT, _ws, out rowProb, out firstCharT, out lastCharT, out altText);
                lock (_shared.LayoutLock)
                {
                    if (hitLeft && _shared.RowCropStartX != null && rowIdx < _shared.RowCropStartX.Length) _shared.RowCropStartX[rowIdx] = 0;
                    if (hitRight && _shared.RowCropEndX != null && rowIdx < _shared.RowCropEndX.Length) _shared.RowCropEndX[rowIdx] = width;
                }
            }
            if (!string.IsNullOrWhiteSpace(text)) { lines.Add(text); probSum += rowProb; probCount++; }
            return text;
        }

        private void TryRefineCamDirRowInBuffer(
            byte[] bgra, int width, int height, RowGridResult grid, int cropStartX, int cropEndX,
            ref string row1Text, string row1Alt, DisplayInfoParseContext parseCtx, List<string> lines, bool logitsMatchRow = true)
        {
            if (grid == null || grid.Centers == null || grid.Centers.Length <= 1) return;
            if (string.IsNullOrWhiteSpace(row1Text)) return;
            string trimmedRow1 = row1Text.Trim();
            if (trimmedRow1.Length < 4 ||
                (trimmedRow1.IndexOf("CamDir", StringComparison.OrdinalIgnoreCase) < 0 &&
                 trimmedRow1.IndexOf("CamOir", StringComparison.OrdinalIgnoreCase) < 0 &&
                 trimmedRow1.IndexOf("FOV", StringComparison.OrdinalIgnoreCase) < 0))
            {
                return;
            }
            double camDtSec;
            bool camPriorFresh;
            double nowTick = Environment.TickCount64;
            lock (_shared.PriorLock)
            {
                camDtSec = (_shared.PriorCamNowMs > _shared.PriorCamMonoMs) ? ((_shared.PriorCamNowMs - _shared.PriorCamMonoMs) / 1000.0) : 0.05;
                camPriorFresh = _shared.PriorCamUpdatedTickMs <= 0.0 || (nowTick - _shared.PriorCamUpdatedTickMs) <= 2000.0;
            }
            bool hasFreshPrior = camPriorFresh && parseCtx != null && parseCtx.ExpectedCamDir != null && camDtSec >= 0.0 && camDtSec <= 1.5;
            DisplayInfoSnapshot origParsed = !string.IsNullOrWhiteSpace(row1Text) ? DisplayInfoParser.ParseLines(new string[] { row1Text }, parseCtx) : null;
            Vec3 origCam = origParsed != null ? origParsed.CamDir : null;
            double? origFov = origParsed != null ? origParsed.FovDeg : null;
            double[] shifts = new double[] { 0.0, -1.0, 1.0 };
            int safeEnd = (cropEndX > 0 && cropEndX <= width) ? cropEndX : width;

            if (origCam == null)
            {
                double coldThreshold = hasFreshPrior ? CamDirCtcRescue.ComputeDynamicGlitchThresholdDeg(camDtSec) : 0.0;
                Vec3 coldBestCam = null;
                double coldBestDist = 999.0;
                double coldBestProb = _decodedProbs[1];
                for (int si = 0; si < shifts.Length; si++)
                {
                    int dstW = _shared.Model.ExtractAndResizeStripRgbEnhanced(bgra, width, height, grid.Centers[1] + shifts[si], grid.StripHeight, cropStartX, safeEnd, true, _ws);
                    int outT; _shared.Model.Forward(_ws.InputChw, dstW, _ws, out outT);
                    double pProb; int fc, lc; string altP;
                    string txtP = _shared.Model.CtcDecodeWithTop2(_ws.Logits, outT, _ws, out pProb, out fc, out lc, out altP);
                    Vec3 candP = CamDirCtcRescue.ParseCamDirOnly(txtP, parseCtx);
                    if (candP != null)
                    {
                        if (!hasFreshPrior) { coldBestCam = candP; coldBestProb = pProb; break; }
                        if (!(CamDirCtcRescue.IsNearZeroCamDir(candP) && !CamDirCtcRescue.IsNearZeroCamDir(parseCtx.ExpectedCamDir)))
                        {
                            double dp = CamDirCtcRescue.MaxAngularDiffDeg360(candP, parseCtx.ExpectedCamDir);
                            if (dp < coldBestDist) { coldBestCam = candP; coldBestDist = dp; coldBestProb = pProb; if (coldBestDist <= coldThreshold) break; }
                        }
                    }
                    if (hasFreshPrior)
                    {
                        Vec3 ctcP = CamDirCtcRescue.TryRecoverSignFromCtc(txtP, altP, _ws.Logits, outT, _shared.Model, parseCtx.ExpectedCamDir, camDtSec, parseCtx);
                        if (ctcP != null)
                        {
                            double dcp = CamDirCtcRescue.MaxAngularDiffDeg360(ctcP, parseCtx.ExpectedCamDir);
                            if (dcp < coldBestDist) { coldBestCam = ctcP; coldBestDist = dcp; coldBestProb = Math.Min(pProb, 0.72); if (coldBestDist <= coldThreshold) break; }
                        }
                    }
                }
                if (coldBestCam != null)
                {
                    string fixedLine = CamDirCtcRescue.FormatCamDirLine(coldBestCam, origFov);
                    ReplaceLine(lines, ref row1Text, fixedLine);
                    _decodedProbs[1] = coldBestProb;
                    Interlocked.Increment(ref _shared.Top2Repairs);
                }
                return;
            }

            if (!hasFreshPrior || !CamDirCtcRescue.IsSuspiciousCamDir(origCam, parseCtx.ExpectedCamDir, camDtSec)) return;
            double threshold = CamDirCtcRescue.ComputeDynamicGlitchThresholdDeg(camDtSec);
            Vec3 bestCam = origCam;
            double bestDist = !(CamDirCtcRescue.IsNearZeroCamDir(origCam) && !CamDirCtcRescue.IsNearZeroCamDir(parseCtx.ExpectedCamDir))
                ? CamDirCtcRescue.MaxAngularDiffDeg360(origCam, parseCtx.ExpectedCamDir)
                : 999.0;
            bool improved = false;
            double bestProb = _decodedProbs[1];

            if (logitsMatchRow)
            {
                Vec3 ctc1 = CamDirCtcRescue.TryRecoverSignFromCtc(row1Text, row1Alt, _ws.Logits, _lastOutT, _shared.Model, parseCtx.ExpectedCamDir, camDtSec, parseCtx);
                if (ctc1 != null)
                {
                    double d1 = CamDirCtcRescue.MaxAngularDiffDeg360(ctc1, parseCtx.ExpectedCamDir);
                    if (d1 < bestDist) { bestCam = ctc1; bestDist = d1; bestProb = bestProb >= 0.0 ? Math.Min(bestProb, 0.72) : 0.72; improved = true; }
                }
            }

            for (int si = 0; si < shifts.Length && bestDist > threshold; si++)
            {
                int dstW = _shared.Model.ExtractAndResizeStripRgbEnhanced(bgra, width, height, grid.Centers[1] + shifts[si], grid.StripHeight, cropStartX, safeEnd, true, _ws);
                int outT; _shared.Model.Forward(_ws.InputChw, dstW, _ws, out outT);
                double pProb; int fc, lc; string altP;
                string txtP = _shared.Model.CtcDecodeWithTop2(_ws.Logits, outT, _ws, out pProb, out fc, out lc, out altP);
                Vec3 candP = CamDirCtcRescue.ParseCamDirOnly(txtP, parseCtx);
                if (candP != null && !(CamDirCtcRescue.IsNearZeroCamDir(candP) && !CamDirCtcRescue.IsNearZeroCamDir(parseCtx.ExpectedCamDir)))
                {
                    double dp = CamDirCtcRescue.MaxAngularDiffDeg360(candP, parseCtx.ExpectedCamDir);
                    if (dp < bestDist) { bestCam = candP; bestDist = dp; bestProb = pProb; improved = true; }
                }
                Vec3 ctcP = CamDirCtcRescue.TryRecoverSignFromCtc(txtP, altP, _ws.Logits, outT, _shared.Model, parseCtx.ExpectedCamDir, camDtSec, parseCtx);
                if (ctcP != null)
                {
                    double dcp = CamDirCtcRescue.MaxAngularDiffDeg360(ctcP, parseCtx.ExpectedCamDir);
                    if (dcp < bestDist) { bestCam = ctcP; bestDist = dcp; bestProb = Math.Min(pProb, 0.72); improved = true; }
                }
            }

            if (improved && bestCam != null)
            {
                string fixedLine = CamDirCtcRescue.FormatCamDirLine(bestCam, origFov);
                ReplaceLine(lines, ref row1Text, fixedLine);
                _decodedProbs[1] = bestProb;
                Interlocked.Increment(ref _shared.Top2Repairs);
            }
        }

        private void TryRefineCoordRowInBuffer(
            byte[] bgra, int width, int height, RowGridResult grid, int rowIdx, int cropStartX, int cropEndX,
            bool isCamPosRow, ref string coordText, DisplayInfoParseContext parseCtx, List<string> lines, bool logitsMatchRow = true)
        {
            if (string.IsNullOrWhiteSpace(coordText) || grid == null || grid.Centers == null || rowIdx < 0 || rowIdx >= grid.Centers.Length) return;
            if (coordText.Trim().Length < 6 || !ContainsAnyDigit(coordText)) return;
            if (isCamPosRow && (!IsCamPosRowText(coordText) || IsLikelyPhantomCamPosText(coordText))) return;
            if (!isCamPosRow && !IsZoneAnchorText(coordText)) return;

            bool hasPrior = parseCtx != null && parseCtx.ExpectedWorldPosM != null && parseCtx.MaxWorldStepM > 0.0;
            DisplayInfoSnapshot origSnap = DisplayInfoParser.ParseLines(new string[] { coordText }, parseCtx);
            bool origOk = origSnap != null && origSnap.WorldPosM != null && (!isCamPosRow || origSnap.WorldFrameKind == CoordinateFrameKind.PlanetFixed) && (!hasPrior || IsWithinExpectedStep(origSnap.WorldPosM, parseCtx));
            if (origOk) return;

            if (logitsMatchRow)
            {
                string rescued = CtcNumericRescue.TryRescueCoordLine(coordText, _ws.Logits, _lastOutT, _shared.Model, parseCtx, isCamPosRow);
                if (!string.IsNullOrEmpty(rescued))
                {
                    ReplaceLine(lines, ref coordText, rescued);
                    _decodedProbs[rowIdx] = _decodedProbs[rowIdx] >= 0.0 ? Math.Min(_decodedProbs[rowIdx], 0.72) : 0.72;
                    Interlocked.Increment(ref _shared.Top2Repairs);
                    return;
                }
            }

            int safeEnd = (cropEndX > 0 && cropEndX <= width) ? cropEndX : width;
            double cy = grid.Centers[rowIdx];
            double[] shifts = new double[] { 0.0, -1.0, 1.0 };
            for (int si = 0; si < shifts.Length; si++)
            {
                double shiftedY = cy + shifts[si];
                if (shiftedY < 2.0 || shiftedY >= height - 2.0) continue;
                int dstW = _shared.Model.ExtractAndResizeStripRgbEnhanced(bgra, width, height, shiftedY, grid.StripHeight, cropStartX, safeEnd, true, _ws);
                int outT; _shared.Model.Forward(_ws.InputChw, dstW, _ws, out outT); _lastOutT = outT;
                double pProb; int fc, lc; string altP;
                string txtP = _shared.Model.CtcDecodeWithTop2(_ws.Logits, outT, _ws, out pProb, out fc, out lc, out altP);
                DisplayInfoSnapshot snapP = !string.IsNullOrWhiteSpace(txtP) ? DisplayInfoParser.ParseLines(new string[] { txtP }, parseCtx) : null;
                if (snapP != null && snapP.WorldPosM != null && (!isCamPosRow || snapP.WorldFrameKind == CoordinateFrameKind.PlanetFixed) && (!hasPrior || IsWithinExpectedStep(snapP.WorldPosM, parseCtx)))
                {
                    ReplaceLine(lines, ref coordText, txtP);
                    _decodedProbs[rowIdx] = pProb;
                    Interlocked.Increment(ref _shared.Top2Repairs);
                    return;
                }
                string rescuedP = CtcNumericRescue.TryRescueCoordLine(txtP, _ws.Logits, outT, _shared.Model, parseCtx, isCamPosRow);
                if (!string.IsNullOrEmpty(rescuedP))
                {
                    ReplaceLine(lines, ref coordText, rescuedP);
                    _decodedProbs[rowIdx] = Math.Min(pProb, 0.72);
                    Interlocked.Increment(ref _shared.Top2Repairs);
                    return;
                }
            }
        }

        private void PopulatePerFieldCtcConf(DisplayInfoSnapshot snap, int nRows, int camPosRowIdx, int planetZoneRowIdx, int solarOrRootRowIdx, bool top2PosRescued)
        {
            if (snap == null) return;
            if (snap.CamDir != null)
            {
                double camP = (1 < nRows && _decodedProbs[1] >= 0.0) ? _decodedProbs[1] : -1.0;
                if (camP < 0.0)
                {
                    for (int r = 0; r < nRows; r++)
                    {
                        if (_decodedProbs[r] >= 0.0 && !string.IsNullOrEmpty(_decodedTexts[r]) && _decodedTexts[r].IndexOf("CamDir", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            camP = _decodedProbs[r]; break;
                        }
                    }
                }
                if (camP >= 0.0) snap.CamDirCtcConf = ClampRoundConf(camP);
            }

            if (snap.WorldPosM != null)
            {
                double posP = -1.0;
                if (snap.WorldFrameKind == CoordinateFrameKind.PlanetFixed)
                {
                    if (camPosRowIdx >= 0 && camPosRowIdx < nRows && _decodedProbs[camPosRowIdx] >= 0.0 && IsCamPosRowText(_decodedTexts[camPosRowIdx])) posP = _decodedProbs[camPosRowIdx];
                    else for (int r = 0; r < nRows; r++) if (_decodedProbs[r] >= 0.0 && IsCamPosRowText(_decodedTexts[r])) { posP = _decodedProbs[r]; break; }
                }
                else if (snap.WorldFrameKind == CoordinateFrameKind.PlanetCoarse)
                {
                    if (planetZoneRowIdx >= 0 && planetZoneRowIdx < nRows && _decodedProbs[planetZoneRowIdx] >= 0.0) posP = _decodedProbs[planetZoneRowIdx];
                    else for (int r = 0; r < nRows; r++)
                    {
                        string t = _decodedTexts[r];
                        if (_decodedProbs[r] >= 0.0 && !string.IsNullOrEmpty(t) && t.IndexOf("Pos:", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            t.IndexOf("Solar", StringComparison.OrdinalIgnoreCase) < 0 && t.IndexOf("Root", StringComparison.OrdinalIgnoreCase) < 0)
                        { posP = _decodedProbs[r]; break; }
                    }
                }
                else if (snap.WorldFrameKind == CoordinateFrameKind.SolarSystem || snap.WorldFrameKind == CoordinateFrameKind.Root)
                {
                    if (solarOrRootRowIdx >= 0 && solarOrRootRowIdx < nRows && _decodedProbs[solarOrRootRowIdx] >= 0.0) posP = _decodedProbs[solarOrRootRowIdx];
                    else for (int r = 0; r < nRows; r++)
                    {
                        string t = _decodedTexts[r];
                        if (_decodedProbs[r] >= 0.0 && !string.IsNullOrEmpty(t) && (t.IndexOf("Solar", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Root", StringComparison.OrdinalIgnoreCase) >= 0))
                        { posP = _decodedProbs[r]; break; }
                    }
                }
                if (posP >= 0.0) { if (top2PosRescued && posP > 0.72) posP = 0.72; snap.PosCtcConf = ClampRoundConf(posP); }
            }
        }

        private static bool ContainsAnyDigit(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] >= '0' && s[i] <= '9') return true;
            }
            return false;
        }
    }
}

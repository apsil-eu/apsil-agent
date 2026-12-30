using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using Apsil.Agent.Common;

namespace Apsil.Agent.Ocr
{
    public sealed partial class MiniCnnOcrEngine
    {
        public IList<string> RecognizeLines(Bitmap regionBitmap)
        {
            if (_disposed) throw new ObjectDisposedException("MiniCnnOcrEngine");
            if (regionBitmap == null || regionBitmap.Width < 32 || regionBitmap.Height < 24) return new List<string>(0);
            byte[] bgra = BgraBitmapUtil.ExtractBgra(regionBitmap, ref _extractBuf);
            DisplayInfoSnapshot snap = RecognizeSnapshot(bgra, regionBitmap.Width, regionBitmap.Height, delegate() { return regionBitmap; });
            return (snap != null && snap.RawLines != null) ? (IList<string>)snap.RawLines : new List<string>(0);
        }

        public DisplayInfoSnapshot RecognizeSnapshot(byte[] bgra, int width, int height, Func<Bitmap> lazyBitmapProvider)
        {
            if (_disposed) throw new ObjectDisposedException("MiniCnnOcrEngine");
            if (bgra == null || width < 32 || height < 24) return new DisplayInfoSnapshot();

            int lastRowCount, lastImgW, lastImgH, shipZoneRowIdx, planetZoneRowIdx, solarOrRootRowIdx, camPosRowIdx, radiusRowIdx;
            double lastPitch;
            int[] cropStarts, cropEnds;
            string cachedClient, cachedLoc, cachedPlanet, cachedShip, cachedSolar, cachedRadius;
            DateTime lastShipUtc, lastSolarUtc, lastRadiusUtc, lastFullScanUtc;
            byte[] lastShipSig;
            lock (_shared.LayoutLock)
            {
                if (_shared.LastImgW != width || _shared.LastImgH != height)
                {
                    ContextLayoutEntry resEntry;
                    if (_shared.LayoutCache.TryGet(new ContextLayoutKey(width, height, _shared.CurrentGameMode, _shared.CurrentLocomotion, _shared.CurrentHasPlanetBlock), out resEntry))
                        _shared.ApplyLayoutEntryLocked(resEntry);
                }
                lastRowCount = _shared.LastRowCount; lastImgW = _shared.LastImgW; lastImgH = _shared.LastImgH; lastPitch = _shared.LastPitch;
                shipZoneRowIdx = _shared.ShipZoneRowIdx; planetZoneRowIdx = _shared.PlanetZoneRowIdx;
                solarOrRootRowIdx = _shared.SolarOrRootRowIdx; camPosRowIdx = _shared.CamPosRowIdx; radiusRowIdx = _shared.RadiusRowIdx;
                cropStarts = _shared.RowCropStartX; cropEnds = _shared.RowCropEndX;
                cachedClient = _shared.CachedClientLine; cachedLoc = _shared.CachedLocationLine; cachedPlanet = _shared.CachedPlanetLine;
                cachedShip = _shared.CachedShipZoneLine; lastShipUtc = _shared.LastShipZoneDecodeUtc; lastShipSig = _shared.LastShipZoneRowSig;
                cachedSolar = _shared.CachedSolarOrRootLine; lastSolarUtc = _shared.LastSolarDecodeUtc;
                cachedRadius = _shared.CachedRadiusLine; lastRadiusUtc = _shared.LastRadiusDecodeUtc;
                lastFullScanUtc = _shared.LastFullScanUtc;
            }

            DateTime nowUtc = _shared.UtcNow();
            double msSinceFull = (lastFullScanUtc == DateTime.MinValue) ? 999999.0 : (nowUtc - lastFullScanUtc).TotalMilliseconds;
            double resyncInterval = (camPosRowIdx >= 0) ? PeriodicResyncIntervalMs : NoPlanetResyncIntervalMs;
            double hintPitch = (width == lastImgW && height == lastImgH && msSinceFull < resyncInterval && lastPitch >= 9.5 && lastPitch <= 35.0) ? lastPitch : 0.0;

            RowGridResult grid = RowGridDetector.Detect(bgra, width, height, _gridBuf, hintPitch);
            int nRows = grid.Centers.Length;
            if (nRows < 2) return RunWinRtFallbackSnapshot(lazyBitmapProvider);

            bool hasPlanetAnchor = (camPosRowIdx >= 0 && camPosRowIdx < nRows);
            bool hasOnFootPlanetAnchor = !hasPlanetAnchor && ((planetZoneRowIdx >= 0 && planetZoneRowIdx < nRows) || (radiusRowIdx >= 0 && radiusRowIdx < nRows));
            bool hasSolarAnchor = (solarOrRootRowIdx >= 0 && solarOrRootRowIdx < nRows);
            bool canFastPath = (width == lastImgW) && (height == lastImgH) && (nRows == lastRowCount) && (msSinceFull < resyncInterval) &&
                               (hasPlanetAnchor || hasOnFootPlanetAnchor || hasSolarAnchor) && (hintPitch > 0.0);

            DisplayInfoParseContext parseCtx = BuildParseContext();
            List<string> lines = _linesBuf;
            lines.Clear();
            double probSum = 0.0;
            int probCount = 0;
            EnsureRowScratch(nRows);
            bool[] decodedMask = _decodedMask;
            string[] decodedTexts = _decodedTexts;
            int[] decodedCrops = _decodedCrops;
            int[] decodedCropEnds = _decodedCropEnds;
            int[] decodedFirstCharT = _decodedFirstCharT;
            int[] decodedLastCharT = _decodedLastCharT;
            string[] decodedAlts = _decodedAlts;
            bool leftClipped = false;
            bool slowRowRefreshed = false;
            bool bottomTight = false;

            if (canFastPath)
            {
                int clientSampleCount; DateTime lastClientUtc;
                lock (_shared.LayoutLock) { clientSampleCount = _shared.ClientSampleCount; lastClientUtc = _shared.LastClientDecodeUtc; }
                double msSinceClient = (lastClientUtc == DateTime.MinValue) ? 999999.0 : (nowUtc - lastClientUtc).TotalMilliseconds;
                if (0 < nRows && !string.IsNullOrEmpty(cachedClient) && clientSampleCount < MaxClientConsensusSamples && msSinceClient >= SlowClientRefreshMs && !slowRowRefreshed)
                {
                    slowRowRefreshed = true;
                    int c0 = (cropStarts != null && 0 < cropStarts.Length) ? cropStarts[0] : 0;
                    int e0 = (cropEnds != null && 0 < cropEnds.Length) ? cropEnds[0] : width;
                    string cTxt = DecodeAndCollectTracked(bgra, width, height, grid, 0, c0, e0, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                    lock (_shared.LayoutLock) { _shared.ClientSampleCount++; _shared.LastClientDecodeUtc = nowUtc; if (!string.IsNullOrWhiteSpace(cTxt)) { _shared.CachedClientLine = cTxt; cachedClient = cTxt; } }
                }

                if (1 < nRows)
                {
                    int c1 = (cropStarts != null && 1 < cropStarts.Length) ? cropStarts[1] : 0;
                    int e1 = (cropEnds != null && 1 < cropEnds.Length) ? cropEnds[1] : width;
                    ulong h1 = RoiPixelHasher.ComputeRowStripHash64(bgra, width, height, grid.Centers[1], grid.StripHeight, c1, e1);
                    double nowTick1 = Environment.TickCount64;
                    string cachedCamDirTxt = null; double cachedCamDirProb = 0.0; bool camDirHashHit = false;
                    if (h1 != 0UL)
                    {
                        lock (_shared.LayoutLock)
                        {
                            if (_shared.LastCamDirRowHash == h1 && !string.IsNullOrEmpty(_shared.LastCamDirRowText) && (nowTick1 - _shared.LastCamDirHashTickMs) < 250.0)
                            {
                                cachedCamDirTxt = _shared.LastCamDirRowText;
                                cachedCamDirProb = _shared.LastCamDirRowProb;
                                camDirHashHit = true;
                            }
                        }
                    }
                    if (camDirHashHit)
                    {
                        decodedMask[1] = true; decodedTexts[1] = cachedCamDirTxt; _decodedProbs[1] = cachedCamDirProb;
                        lines.Add(cachedCamDirTxt); probSum += cachedCamDirProb; probCount++;
                        Interlocked.Increment(ref _shared.FastRowSkips);
                    }
                    else
                    {
                        string row1Txt = DecodeAndCollectTracked(bgra, width, height, grid, 1, c1, e1, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                        TryRefineCamDirRowInBuffer(bgra, width, height, grid, c1, e1, ref row1Txt, decodedAlts[1], parseCtx, lines);
                        if (h1 != 0UL && !string.IsNullOrWhiteSpace(row1Txt))
                        {
                            lock (_shared.LayoutLock) { _shared.LastCamDirRowHash = h1; _shared.LastCamDirHashTickMs = nowTick1; _shared.LastCamDirRowText = row1Txt; _shared.LastCamDirRowProb = _decodedProbs[1]; }
                        }
                    }
                }

                if (shipZoneRowIdx >= 0 && shipZoneRowIdx < nRows && !decodedMask[shipZoneRowIdx])
                {
                    int cs = (cropStarts != null && shipZoneRowIdx < cropStarts.Length) ? cropStarts[shipZoneRowIdx] : 0;
                    int es = (cropEnds != null && shipZoneRowIdx < cropEnds.Length) ? cropEnds[shipZoneRowIdx] : width;
                    double shipMae = ComputeRowLuminanceSignatureAndMae(bgra, width, height, grid.Centers[shipZoneRowIdx], cs, es, lastShipSig, _rowSigScratch);
                    double msSinceShip = (lastShipUtc == DateTime.MinValue) ? 999999.0 : (nowUtc - lastShipUtc).TotalMilliseconds;
                    if (!string.IsNullOrEmpty(cachedShip) && shipMae < ShipZoneStaticMaeThreshold && (msSinceShip < SlowShipZoneRefreshMs || slowRowRefreshed))
                    {
                        lines.Add(cachedShip);
                        Interlocked.Increment(ref _shared.FastRowSkips);
                    }
                    else
                    {
                        slowRowRefreshed = true;
                        string shipTxt = DecodeAndCollectTracked(bgra, width, height, grid, shipZoneRowIdx, cs, es, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                        bool looksLikeZone = !string.IsNullOrWhiteSpace(shipTxt) && (shipTxt.IndexOf("Zone", StringComparison.OrdinalIgnoreCase) >= 0 || shipTxt.IndexOf("Pos", StringComparison.OrdinalIgnoreCase) >= 0);
                        if (!looksLikeZone)
                        {
                            int safeEndS = (es > 0 && es <= width) ? es : width;
                            int dstWS = _shared.Model.ExtractAndResizeStripRgbEnhanced(bgra, width, height, grid.Centers[shipZoneRowIdx], grid.StripHeight, cs, safeEndS, true, _ws);
                            int outTS; _shared.Model.Forward(_ws.InputChw, dstWS, _ws, out outTS); _lastOutT = outTS;
                            double pProbS; int fcS, lcS; string altS;
                            string enhShipTxt = _shared.Model.CtcDecodeWithTop2(_ws.Logits, outTS, _ws, out pProbS, out fcS, out lcS, out altS);
                            if (!string.IsNullOrWhiteSpace(enhShipTxt) && (enhShipTxt.IndexOf("Zone", StringComparison.OrdinalIgnoreCase) >= 0 || enhShipTxt.IndexOf("Pos", StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                ReplaceLine(lines, ref shipTxt, enhShipTxt);
                                decodedTexts[shipZoneRowIdx] = enhShipTxt; _decodedProbs[shipZoneRowIdx] = pProbS;
                                looksLikeZone = true;
                                Interlocked.Increment(ref _shared.Top2Repairs);
                            }
                        }
                        if (looksLikeZone)
                        {
                            string rescuedShip = CtcNumericRescue.TryRescueShipLocalLine(shipTxt, _ws.Logits, _lastOutT, _shared.Model, parseCtx);
                            if (!string.IsNullOrEmpty(rescuedShip)) { ReplaceLine(lines, ref shipTxt, rescuedShip); Interlocked.Increment(ref _shared.Top2Repairs); }
                            byte[] sigCopy = new byte[RowSigSamples];
                            Buffer.BlockCopy(_rowSigScratch, 0, sigCopy, 0, RowSigSamples);
                            lock (_shared.LayoutLock) { _shared.CachedShipZoneLine = shipTxt; _shared.ShipZoneMissCount = 0; _shared.LastShipZoneDecodeUtc = nowUtc; _shared.LastShipZoneRowSig = sigCopy; }
                        }
                        else if (!string.IsNullOrEmpty(cachedShip))
                        {
                            lock (_shared.LayoutLock)
                            {
                                _shared.ShipZoneMissCount++;
                                if (_shared.ShipZoneMissCount < 2) lines.Add(cachedShip);
                                else { _shared.CachedShipZoneLine = null; _shared.ShipZoneMissCount = 0; }
                            }
                        }
                    }
                }

                string planetZoneText = null;
                if (!hasPlanetAnchor && planetZoneRowIdx >= 0 && planetZoneRowIdx < nRows && !decodedMask[planetZoneRowIdx])
                {
                    int cpz = (cropStarts != null && planetZoneRowIdx < cropStarts.Length) ? cropStarts[planetZoneRowIdx] : 0;
                    int epz = (cropEnds != null && planetZoneRowIdx < cropEnds.Length) ? cropEnds[planetZoneRowIdx] : width;
                    planetZoneText = DecodeAndCollectTracked(bgra, width, height, grid, planetZoneRowIdx, cpz, epz, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                    TryRefineCoordRowInBuffer(bgra, width, height, grid, planetZoneRowIdx, cpz, epz, false, ref planetZoneText, parseCtx, lines);
                }

                bool prevCamPosWasPhantom;
                lock (_shared.LayoutLock) { prevCamPosWasPhantom = _shared.LastCamPosWasPhantom; }
                bool solarWasCached = false;
                string solarText = null;
                if (hasSolarAnchor && !decodedMask[solarOrRootRowIdx])
                {
                    double msSinceSolar = (lastSolarUtc == DateTime.MinValue) ? 999999.0 : (nowUtc - lastSolarUtc).TotalMilliseconds;
                    bool canRateSplitSolar = !prevCamPosWasPhantom && (hasPlanetAnchor || (planetZoneRowIdx >= 0 && IsZoneAnchorText(planetZoneText)));
                    if (canRateSplitSolar && !string.IsNullOrEmpty(cachedSolar) && (msSinceSolar < SlowSolarRefreshMs || slowRowRefreshed))
                    {
                        solarText = cachedSolar;
                        solarWasCached = true;
                        lines.Add(cachedSolar);
                        Interlocked.Increment(ref _shared.FastRowSkips);
                    }
                    else
                    {
                        slowRowRefreshed = true;
                        int csr = (cropStarts != null && solarOrRootRowIdx < cropStarts.Length) ? cropStarts[solarOrRootRowIdx] : 0;
                        int esr = (cropEnds != null && solarOrRootRowIdx < cropEnds.Length) ? cropEnds[solarOrRootRowIdx] : width;
                        solarText = DecodeAndCollectTracked(bgra, width, height, grid, solarOrRootRowIdx, csr, esr, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                        if (!hasPlanetAnchor || prevCamPosWasPhantom) TryRefineCoordRowInBuffer(bgra, width, height, grid, solarOrRootRowIdx, csr, esr, false, ref solarText, parseCtx, lines);
                        else if (!string.IsNullOrWhiteSpace(solarText))
                        {
                            string rescuedSol = CtcNumericRescue.TryRescueCoordLine(solarText, _ws.Logits, _lastOutT, _shared.Model, parseCtx, false);
                            if (!string.IsNullOrEmpty(rescuedSol)) { ReplaceLine(lines, ref solarText, rescuedSol); Interlocked.Increment(ref _shared.Top2Repairs); }
                        }
                        if (!string.IsNullOrWhiteSpace(solarText))
                        {
                            lock (_shared.LayoutLock) { _shared.CachedSolarOrRootLine = solarText; _shared.LastSolarDecodeUtc = nowUtc; }
                        }
                    }
                }

                string camPosText = null;
                bool camPosWasPhantom = false;
                if (hasPlanetAnchor && !decodedMask[camPosRowIdx])
                {
                    int ccp = (cropStarts != null && camPosRowIdx < cropStarts.Length) ? cropStarts[camPosRowIdx] : 0;
                    int ecp = (cropEnds != null && camPosRowIdx < cropEnds.Length) ? cropEnds[camPosRowIdx] : width;
                    ulong hcp = RoiPixelHasher.ComputeRowStripHash64(bgra, width, height, grid.Centers[camPosRowIdx], grid.StripHeight, ccp, ecp);
                    double nowTickCp = Environment.TickCount64;
                    string cachedCamPosTxt = null; double cachedCamPosProb = 0.0; bool camPosHashHit = false;
                    if (hcp != 0UL)
                    {
                        lock (_shared.LayoutLock)
                        {
                            if (_shared.LastCamPosRowHash == hcp && !string.IsNullOrEmpty(_shared.LastCamPosRowText) && (nowTickCp - _shared.LastCamPosHashTickMs) < 250.0)
                            {
                                cachedCamPosTxt = _shared.LastCamPosRowText;
                                cachedCamPosProb = _shared.LastCamPosRowProb;
                                camPosHashHit = true;
                            }
                        }
                    }
                    if (camPosHashHit)
                    {
                        camPosText = cachedCamPosTxt;
                        decodedMask[camPosRowIdx] = true; decodedTexts[camPosRowIdx] = cachedCamPosTxt; _decodedProbs[camPosRowIdx] = cachedCamPosProb;
                        lines.Add(cachedCamPosTxt); probSum += cachedCamPosProb; probCount++;
                        Interlocked.Increment(ref _shared.FastRowSkips);
                    }
                    else
                    {
                        camPosText = DecodeAndCollectTracked(bgra, width, height, grid, camPosRowIdx, ccp, ecp, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                        camPosWasPhantom = IsLikelyPhantomCamPosText(camPosText);
                        if (!camPosWasPhantom)
                        {
                            TryRefineCoordRowInBuffer(bgra, width, height, grid, camPosRowIdx, ccp, ecp, true, ref camPosText, parseCtx, lines);
                            if (hcp != 0UL && HasValidPlanetFixed(camPosText, parseCtx))
                            {
                                lock (_shared.LayoutLock) { _shared.LastCamPosRowHash = hcp; _shared.LastCamPosHashTickMs = nowTickCp; _shared.LastCamPosRowText = camPosText; _shared.LastCamPosRowProb = _decodedProbs[camPosRowIdx]; }
                            }
                        }
                    }
                    lock (_shared.LayoutLock) { _shared.LastCamPosWasPhantom = camPosWasPhantom; }
                    if (camPosWasPhantom && hasSolarAnchor && solarWasCached && !decodedMask[solarOrRootRowIdx])
                    {
                        int csr2 = (cropStarts != null && solarOrRootRowIdx < cropStarts.Length) ? cropStarts[solarOrRootRowIdx] : 0;
                        int esr2 = (cropEnds != null && solarOrRootRowIdx < cropEnds.Length) ? cropEnds[solarOrRootRowIdx] : width;
                        solarText = DecodeAndCollectTracked(bgra, width, height, grid, solarOrRootRowIdx, csr2, esr2, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                        TryRefineCoordRowInBuffer(bgra, width, height, grid, solarOrRootRowIdx, csr2, esr2, false, ref solarText, parseCtx, lines);
                        if (!string.IsNullOrWhiteSpace(solarText))
                        {
                            lock (_shared.LayoutLock) { _shared.CachedSolarOrRootLine = solarText; _shared.LastSolarDecodeUtc = nowUtc; }
                        }
                    }
                }

                bool camPosValid = !camPosWasPhantom && HasValidPlanetFixed(camPosText, parseCtx);
                if (hasPlanetAnchor && planetZoneRowIdx >= 0 && planetZoneRowIdx < nRows && !decodedMask[planetZoneRowIdx] &&
                    (!camPosValid || camPosWasPhantom))
                {
                    int cpz = (cropStarts != null && planetZoneRowIdx < cropStarts.Length) ? cropStarts[planetZoneRowIdx] : 0;
                    int epz = (cropEnds != null && planetZoneRowIdx < cropEnds.Length) ? cropEnds[planetZoneRowIdx] : width;
                    string pzTxt = DecodeAndCollectTracked(bgra, width, height, grid, planetZoneRowIdx, cpz, epz, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                    TryRefineCoordRowInBuffer(bgra, width, height, grid, planetZoneRowIdx, cpz, epz, false, ref pzTxt, parseCtx, lines);
                }

                if (radiusRowIdx >= 0 && radiusRowIdx < nRows && !decodedMask[radiusRowIdx])
                {
                    double msSinceRad = (lastRadiusUtc == DateTime.MinValue) ? 999999.0 : (nowUtc - lastRadiusUtc).TotalMilliseconds;
                    if (!string.IsNullOrEmpty(cachedRadius) && (msSinceRad < SlowRadiusRefreshMs || slowRowRefreshed))
                    {
                        lines.Add(cachedRadius);
                        Interlocked.Increment(ref _shared.FastRowSkips);
                    }
                    else
                    {
                        slowRowRefreshed = true;
                        int crad = (cropStarts != null && radiusRowIdx < cropStarts.Length) ? cropStarts[radiusRowIdx] : 0;
                        int erad = (cropEnds != null && radiusRowIdx < cropEnds.Length) ? cropEnds[radiusRowIdx] : width;
                        string radTxt = DecodeAndCollectTracked(bgra, width, height, grid, radiusRowIdx, crad, erad, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                        if (!string.IsNullOrWhiteSpace(radTxt))
                        {
                            lock (_shared.LayoutLock) { _shared.CachedRadiusLine = radTxt; _shared.LastRadiusDecodeUtc = nowUtc; }
                        }
                    }
                }

                bool anchorOk = hasPlanetAnchor ? IsCamPosRowText(camPosText) : (IsZoneAnchorText(solarText) || IsZoneAnchorText(planetZoneText));
                if (!anchorOk)
                {
                    bool quickShifted = TryQuickShiftCamPosAnchor(bgra, width, height, grid, nRows, hasPlanetAnchor, ref camPosRowIdx, ref camPosText, nowUtc, resyncInterval, cachedClient, cachedLoc, cachedPlanet, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, lines, ref probSum, ref probCount, ref leftClipped);
                    if (quickShifted)
                    {
                        if (1 < nRows && decodedMask[1] && !string.IsNullOrWhiteSpace(decodedTexts[1]))
                            TryRefineCamDirRowInBuffer(bgra, width, height, grid, decodedCrops[1], decodedCropEnds[1], ref decodedTexts[1], decodedAlts[1], parseCtx, lines, false);
                        if (camPosRowIdx >= 0 && camPosRowIdx < nRows && decodedMask[camPosRowIdx] && !string.IsNullOrWhiteSpace(decodedTexts[camPosRowIdx]))
                            TryRefineCoordRowInBuffer(bgra, width, height, grid, camPosRowIdx, decodedCrops[camPosRowIdx], decodedCropEnds[camPosRowIdx], hasPlanetAnchor, ref decodedTexts[camPosRowIdx], parseCtx, lines, false);
                    }
                    else if (Interlocked.CompareExchange(ref _shared.FullScanInFlight, 1, 0) == 0)
                    {
                        try
                        {
                            lock (_shared.LayoutLock) { _shared.LastCallUsedFastPath = false; }
                            lines.Clear();
                            Array.Clear(decodedMask, 0, nRows);
                            probSum = 0.0;
                            probCount = 0;
                            if (planetZoneRowIdx >= 0 && planetZoneRowIdx < nRows && !decodedMask[planetZoneRowIdx])
                                DecodeAndCollectTracked(bgra, width, height, grid, planetZoneRowIdx, 0, width, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                            if (solarOrRootRowIdx >= 0 && solarOrRootRowIdx < nRows && !decodedMask[solarOrRootRowIdx])
                                DecodeAndCollectTracked(bgra, width, height, grid, solarOrRootRowIdx, 0, width, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                            DecodeFullTargetRows(bgra, width, height, grid, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, lines, ref probSum, ref probCount, ref leftClipped, ref bottomTight);
                            RefinePostFullScanRows(bgra, width, height, grid, nRows, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedAlts, parseCtx, lines);
                        }
                        finally { Interlocked.Exchange(ref _shared.FullScanInFlight, 0); }
                    }
                    else
                    {
                        Interlocked.Increment(ref _shared.FullScanContentionDrops);
                    }
                }
                else
                {
                    if (hasPlanetAnchor && camPosRowIdx >= 0 && camPosRowIdx < nRows && radiusRowIdx < 0 && grid.Centers[camPosRowIdx] >= height - grid.Pitch * 1.65)
                        bottomTight = true;
                    lock (_shared.LayoutLock) { _shared.LastCallUsedFastPath = true; _shared.LastLeftEdgeClipped = leftClipped; _shared.LastBottomEdgeTight = bottomTight; }
                    if (!decodedMask[0] && !string.IsNullOrEmpty(cachedClient)) lines.Add(cachedClient);
                    if (!string.IsNullOrEmpty(cachedLoc)) lines.Add(cachedLoc);
                    if ((hasPlanetAnchor || hasOnFootPlanetAnchor) && !string.IsNullOrEmpty(cachedPlanet)) lines.Add(cachedPlanet);
                }
            }
            else
            {
                bool skipConcurrentFullScan;
                lock (_shared.LayoutLock) { skipConcurrentFullScan = _shared.HasHealthyLayoutLocked() && _shared.LastImgW == width && _shared.LastImgH == height && _shared.LastRowCount == nRows; }
                if (skipConcurrentFullScan && Interlocked.CompareExchange(ref _shared.FullScanInFlight, 1, 0) != 0)
                {
                    Interlocked.Increment(ref _shared.FullScanContentionDrops);
                    if (1 < nRows)
                    {
                        string r1 = DecodeAndCollectTracked(bgra, width, height, grid, 1, 0, width, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                        TryRefineCamDirRowInBuffer(bgra, width, height, grid, 0, width, ref r1, decodedAlts[1], parseCtx, lines);
                    }
                    int anchorRow = hasPlanetAnchor ? camPosRowIdx : (hasSolarAnchor ? solarOrRootRowIdx : planetZoneRowIdx);
                    if (anchorRow >= 0 && anchorRow < nRows && !decodedMask[anchorRow])
                    {
                        string ar = DecodeAndCollectTracked(bgra, width, height, grid, anchorRow, 0, width, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                        TryRefineCoordRowInBuffer(bgra, width, height, grid, anchorRow, 0, width, anchorRow == camPosRowIdx, ref ar, parseCtx, lines);
                    }
                }
                else
                {
                    bool acquired = skipConcurrentFullScan || (Interlocked.CompareExchange(ref _shared.FullScanInFlight, 1, 0) == 0);
                    if (!acquired)
                    {
                        Interlocked.Increment(ref _shared.FullScanContentionDrops);
                        long deadline = Environment.TickCount64 + 200L;
                        System.Threading.SpinWait sw = new System.Threading.SpinWait();
                        while (Volatile.Read(ref _shared.FullScanInFlight) != 0 && Environment.TickCount64 < deadline)
                        {
                            sw.SpinOnce();
                        }
                        bool layoutNowHealthy;
                        int wCam, wSol, wPz;
                        bool wHasPlanet, wHasSolar;
                        lock (_shared.LayoutLock)
                        {
                            layoutNowHealthy = _shared.HasHealthyLayoutLocked() && _shared.LastImgW == width && _shared.LastImgH == height && _shared.LastRowCount == nRows;
                            wCam = _shared.CamPosRowIdx;
                            wSol = _shared.SolarOrRootRowIdx;
                            wPz = _shared.PlanetZoneRowIdx;
                            wHasPlanet = wCam >= 0 && wCam < nRows;
                            wHasSolar = wSol >= 0 && wSol < nRows;
                        }
                        if (layoutNowHealthy)
                        {
                            if (1 < nRows)
                            {
                                string r1 = DecodeAndCollectTracked(bgra, width, height, grid, 1, 0, width, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                                TryRefineCamDirRowInBuffer(bgra, width, height, grid, 0, width, ref r1, decodedAlts[1], parseCtx, lines);
                            }
                            int anchorRow = wHasPlanet ? wCam : (wHasSolar ? wSol : wPz);
                            if (anchorRow >= 0 && anchorRow < nRows && !decodedMask[anchorRow])
                            {
                                string ar = DecodeAndCollectTracked(bgra, width, height, grid, anchorRow, 0, width, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                                TryRefineCoordRowInBuffer(bgra, width, height, grid, anchorRow, 0, width, anchorRow == wCam, ref ar, parseCtx, lines);
                            }
                        }
                        else if (Interlocked.CompareExchange(ref _shared.FullScanInFlight, 1, 0) == 0)
                        {
                            try
                            {
                                lock (_shared.LayoutLock) { _shared.LastCallUsedFastPath = false; _shared.LastLeftEdgeClipped = leftClipped; }
                                DecodeFullTargetRows(bgra, width, height, grid, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, lines, ref probSum, ref probCount, ref leftClipped, ref bottomTight);
                                RefinePostFullScanRows(bgra, width, height, grid, nRows, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedAlts, parseCtx, lines);
                            }
                            finally
                            {
                                Interlocked.Exchange(ref _shared.FullScanInFlight, 0);
                            }
                        }
                    }
                    else
                    {
                        try
                        {
                            lock (_shared.LayoutLock) { _shared.LastCallUsedFastPath = false; _shared.LastLeftEdgeClipped = leftClipped; }
                            DecodeFullTargetRows(bgra, width, height, grid, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, lines, ref probSum, ref probCount, ref leftClipped, ref bottomTight);
                            RefinePostFullScanRows(bgra, width, height, grid, nRows, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedAlts, parseCtx, lines);
                        }
                        finally
                        {
                            Interlocked.Exchange(ref _shared.FullScanInFlight, 0);
                        }
                    }
                }
            }

            DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines, parseCtx);
            bool top2PosRescued = false;
            if (parseCtx.ExpectedWorldPosM != null && parseCtx.MaxWorldStepM > 0.0)
            {
                DisplayInfoSnapshot rescued = TryRescueWithTop2(snap, decodedAlts, nRows, lines, parseCtx);
                if (rescued != null) { snap = rescued; top2PosRescued = true; Interlocked.Increment(ref _shared.Top2Repairs); }
            }

            if (canFastPath && hasPlanetAnchor && (snap == null || snap.WorldFrameKind != CoordinateFrameKind.PlanetFixed) &&
                planetZoneRowIdx >= 0 && planetZoneRowIdx < nRows && !decodedMask[planetZoneRowIdx])
            {
                int cpzFallback = (cropStarts != null && planetZoneRowIdx < cropStarts.Length) ? cropStarts[planetZoneRowIdx] : 0;
                int epzFallback = (cropEnds != null && planetZoneRowIdx < cropEnds.Length) ? cropEnds[planetZoneRowIdx] : width;
                DecodeAndCollectTracked(bgra, width, height, grid, planetZoneRowIdx, cpzFallback, epzFallback, lines, decodedMask, decodedTexts, decodedCrops, decodedCropEnds, decodedFirstCharT, decodedLastCharT, decodedAlts, ref probSum, ref probCount, ref leftClipped);
                snap = DisplayInfoParser.ParseLines(lines, parseCtx);
                top2PosRescued = false;
                if (parseCtx.ExpectedWorldPosM != null && parseCtx.MaxWorldStepM > 0.0)
                {
                    DisplayInfoSnapshot rescuedFallback = TryRescueWithTop2(snap, decodedAlts, nRows, lines, parseCtx);
                    if (rescuedFallback != null) { snap = rescuedFallback; top2PosRescued = true; Interlocked.Increment(ref _shared.Top2Repairs); }
                }
            }

            if (snap == null || !snap.HasUsableData) return RunWinRtFallbackSnapshot(lazyBitmapProvider);
            PopulatePerFieldCtcConf(snap, nRows, camPosRowIdx, planetZoneRowIdx, solarOrRootRowIdx, top2PosRescued);
            lock (_shared.LayoutLock) { _shared.LastLeftEdgeClipped = leftClipped; _shared.LastBottomEdgeTight = bottomTight; }
            Interlocked.Increment(ref _shared.CnnHits);
            Volatile.Write(ref _shared.LastMeanProb, (probCount > 0) ? (probSum / probCount) : 0.0);
            return snap;
        }

        private void RefinePostFullScanRows(
            byte[] bgra, int width, int height, RowGridResult grid, int nRows,
            bool[] decodedMask, string[] decodedTexts, int[] decodedCrops, int[] decodedCropEnds, string[] decodedAlts,
            DisplayInfoParseContext parseCtx, List<string> lines)
        {
            if (1 < nRows && decodedMask[1] && !string.IsNullOrWhiteSpace(decodedTexts[1]))
                TryRefineCamDirRowInBuffer(bgra, width, height, grid, decodedCrops[1], decodedCropEnds[1], ref decodedTexts[1], decodedAlts[1], parseCtx, lines, false);
            int cpIdx, pzIdx, srIdx;
            lock (_shared.LayoutLock) { cpIdx = _shared.CamPosRowIdx; pzIdx = _shared.PlanetZoneRowIdx; srIdx = _shared.SolarOrRootRowIdx; }
            if (cpIdx >= 0 && cpIdx < nRows && decodedMask[cpIdx] && !string.IsNullOrWhiteSpace(decodedTexts[cpIdx]) && !IsLikelyPhantomCamPosText(decodedTexts[cpIdx]))
                TryRefineCoordRowInBuffer(bgra, width, height, grid, cpIdx, decodedCrops[cpIdx], decodedCropEnds[cpIdx], true, ref decodedTexts[cpIdx], parseCtx, lines, false);
            else if (pzIdx >= 0 && pzIdx < nRows && decodedMask[pzIdx] && !string.IsNullOrWhiteSpace(decodedTexts[pzIdx]))
                TryRefineCoordRowInBuffer(bgra, width, height, grid, pzIdx, decodedCrops[pzIdx], decodedCropEnds[pzIdx], false, ref decodedTexts[pzIdx], parseCtx, lines, false);
            else if (srIdx >= 0 && srIdx < nRows && decodedMask[srIdx] && !string.IsNullOrWhiteSpace(decodedTexts[srIdx]))
                TryRefineCoordRowInBuffer(bgra, width, height, grid, srIdx, decodedCrops[srIdx], decodedCropEnds[srIdx], false, ref decodedTexts[srIdx], parseCtx, lines, false);
        }
    }
}

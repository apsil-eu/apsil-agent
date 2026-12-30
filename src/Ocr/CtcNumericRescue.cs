using System;
using System.Collections.Generic;
using System.Text;
using Apsil.Agent.Common;

namespace Apsil.Agent.Ocr
{
    /// <summary>
    /// Targeted multi-hypothesis CTC rescue scoped strictly to the numeric coordinate suffix
    /// of CamPos / Zone: ... Pos: rows. Zero allocations on clean primary decodes.
    /// </summary>
    public static class CtcNumericRescue
    {
        private struct WeakEdit
        {
            public int CharPos;
            public bool IsInsert;
            public char Ch;
            public float Margin;
            public float Rank;
        }

        public static string TryRescueCoordLine(
            string primaryText,
            float[] logits,
            int outT,
            MiniCnnModel model,
            DisplayInfoParseContext parseCtx,
            bool isCamPosRow)
        {
            return TryRescueLine(primaryText, logits, outT, model, parseCtx, isCamPosRow, false);
        }

        public static string TryRescueShipLocalLine(
            string primaryText,
            float[] logits,
            int outT,
            MiniCnnModel model,
            DisplayInfoParseContext parseCtx)
        {
            return TryRescueLine(primaryText, logits, outT, model, parseCtx, false, true);
        }

        private static string TryRescueLine(
            string primaryText,
            float[] logits,
            int outT,
            MiniCnnModel model,
            DisplayInfoParseContext parseCtx,
            bool isCamPosRow,
            bool isShipLocalMode)
        {
            if (string.IsNullOrEmpty(primaryText) || logits == null || outT <= 0 || model == null || string.IsNullOrEmpty(model.Chars))
            {
                return null;
            }

            bool hasPrior = !isShipLocalMode && parseCtx != null && parseCtx.ExpectedWorldPosM != null && parseCtx.MaxWorldStepM > 0.0;
            DisplayInfoSnapshot primSnap = DisplayInfoParser.ParseLines(new string[] { primaryText }, parseCtx);
            if (isShipLocalMode)
            {
                if (primSnap != null && primSnap.ShipLocalPosM != null)
                {
                    return null;
                }
            }
            else if (primSnap != null && primSnap.WorldPosM != null)
            {
                bool frameOk = !isCamPosRow || primSnap.WorldFrameKind == CoordinateFrameKind.PlanetFixed;
                if (frameOk && (!hasPrior || IsWithinStep(primSnap.WorldPosM, parseCtx)))
                {
                    return null;
                }
            }

            int numC = model.NumClasses;
            if (logits.Length < numC * outT) return null;

            int numericStart = FindNumericStartPos(primaryText, isCamPosRow);
            if (numericStart < 0 || numericStart >= primaryText.Length) return null;

            string chars = model.Chars;
            int minusIdx = chars.IndexOf('-') + 1;
            int dotIdx = chars.IndexOf('.') + 1;
            int spaceIdx = chars.IndexOf(' ') + 1;

            List<WeakEdit> edits = new List<WeakEdit>(3);
            int prev = -1;
            int charPos = 0;
            bool prevWasBlank = false;
            int lastBlankT = -1;
            float lastBlankBestV = 0.0f;

            for (int t = 0; t < outT; t++)
            {
                int bestC = 0;
                float bestV = logits[t];
                int secondC = -1;
                float secondV = -1e30f;

                for (int c = 1; c < numC; c++)
                {
                    float v = logits[c * outT + t];
                    if (v > bestV)
                    {
                        secondV = bestV;
                        secondC = bestC;
                        bestV = v;
                        bestC = c;
                    }
                    else if (v > secondV)
                    {
                        secondV = v;
                        secondC = c;
                    }
                }

                if (bestC == 0)
                {
                    prevWasBlank = true;
                    lastBlankT = t;
                    lastBlankBestV = bestV;
                }
                else if (bestC != prev)
                {
                    char emitted = chars[bestC - 1];
                    if (charPos >= numericStart && charPos < primaryText.Length && emitted == primaryText[charPos])
                    {
                        // 1) Low-margin Top-2 substitution to a numeric/punctuation symbol (skip genuine 'm'/'km' units)
                        bool isGenuineUnit = (emitted == 'm') ||
                                             (emitted == 'k' && charPos + 1 < primaryText.Length && primaryText[charPos + 1] == 'm');
                        if (secondC > 0 && !isGenuineUnit)
                        {
                            char altCh = chars[secondC - 1];
                            float margin = bestV - secondV;
                            if (IsNumericSymbol(altCh))
                            {
                                bool emittedNumeric = IsNumericSymbol(emitted);
                                float maxMargin = emittedNumeric ? 2.8f : 4.0f;
                                if (margin < maxMargin)
                                {
                                    AddTopWeakEdit(edits, new WeakEdit
                                    {
                                        CharPos = charPos,
                                        IsInsert = false,
                                        Ch = altCh,
                                        Margin = margin,
                                        Rank = emittedNumeric ? margin : (margin * 0.5f)
                                    });
                                }
                            }
                        }

                        // 2) Weak blank-beaten '-', '.', or ' ' right before/between digits
                        if (prevWasBlank && lastBlankT >= 0 && IsDigitOrMinus(emitted))
                        {
                            char prevChar = charPos > 0 ? primaryText[charPos - 1] : ' ';
                            char bestInsCh = '\0';
                            float bestInsMargin = float.MaxValue;
                            float minusLimit = hasPrior ? 4.2f : 2.6f;

                            if (minusIdx > 0 && IsDigit(emitted) && (prevChar == ' ' || prevChar == ':' || prevChar == 'm'))
                            {
                                float mv = lastBlankBestV - logits[minusIdx * outT + lastBlankT];
                                if (mv < minusLimit && mv < bestInsMargin) { bestInsMargin = mv; bestInsCh = '-'; }
                            }
                            if (dotIdx > 0 && IsDigit(emitted) && IsDigit(prevChar))
                            {
                                float dv = lastBlankBestV - logits[dotIdx * outT + lastBlankT];
                                if (dv < 2.6f && dv < bestInsMargin) { bestInsMargin = dv; bestInsCh = '.'; }
                            }
                            if (spaceIdx > 0 && (IsDigit(prevChar) || prevChar == 'm') && IsDigitOrMinus(emitted))
                            {
                                float sv = lastBlankBestV - logits[spaceIdx * outT + lastBlankT];
                                if (sv < 2.6f && sv < bestInsMargin) { bestInsMargin = sv; bestInsCh = ' '; }
                            }
                            if (bestInsCh != '\0')
                            {
                                AddTopWeakEdit(edits, new WeakEdit
                                {
                                    CharPos = charPos,
                                    IsInsert = true,
                                    Ch = bestInsCh,
                                    Margin = bestInsMargin,
                                    Rank = bestInsMargin
                                });
                            }
                        }
                    }

                    prevWasBlank = false;
                    charPos++;
                }
                prev = bestC;
            }

            if (edits.Count == 0) return null;

            // Sort descending by CharPos so applying subsets right-to-left preserves indices
            edits.Sort(delegate(WeakEdit a, WeakEdit b)
            {
                int cmp = b.CharPos.CompareTo(a.CharPos);
                return cmp != 0 ? cmp : (a.IsInsert == b.IsInsert ? 0 : (a.IsInsert ? -1 : 1));
            });

            int k = edits.Count;
            int totalMasks = (1 << k) - 1;
            string bestLine = null;
            double bestDistSq = double.MaxValue;
            StringBuilder sb = new StringBuilder(primaryText.Length + 4);

            for (int mask = 1; mask <= totalMasks; mask++)
            {
                sb.Clear();
                sb.Append(primaryText);
                bool conflict = false;
                int lastEditedPos = int.MaxValue;

                for (int bit = 0; bit < k; bit++)
                {
                    if ((mask & (1 << bit)) == 0) continue;
                    WeakEdit ed = edits[bit];
                    if (ed.CharPos == lastEditedPos && !ed.IsInsert)
                    {
                        conflict = true;
                        break;
                    }
                    lastEditedPos = ed.CharPos;
                    if (ed.IsInsert)
                    {
                        if (ed.CharPos >= 0 && ed.CharPos <= sb.Length)
                        {
                            sb.Insert(ed.CharPos, ed.Ch);
                        }
                    }
                    else
                    {
                        if (ed.CharPos >= 0 && ed.CharPos < sb.Length)
                        {
                            sb[ed.CharPos] = ed.Ch;
                        }
                    }
                }
                if (conflict) continue;

                string candLine = sb.ToString();
                DisplayInfoSnapshot candSnap = DisplayInfoParser.ParseLines(new string[] { candLine }, parseCtx);
                if (isShipLocalMode)
                {
                    if (candSnap != null && candSnap.ShipLocalPosM != null)
                    {
                        return candLine;
                    }
                    continue;
                }

                if (candSnap == null || candSnap.WorldPosM == null) continue;
                if (isCamPosRow && candSnap.WorldFrameKind != CoordinateFrameKind.PlanetFixed) continue;

                if (!hasPrior)
                {
                    return candLine;
                }

                if (IsWithinStep(candSnap.WorldPosM, parseCtx))
                {
                    Vec3 e = parseCtx.ExpectedWorldPosM;
                    double dx = candSnap.WorldPosM.X - e.X;
                    double dy = candSnap.WorldPosM.Y - e.Y;
                    double dz = candSnap.WorldPosM.Z - e.Z;
                    double d2 = dx * dx + dy * dy + dz * dz;
                    if (d2 < bestDistSq)
                    {
                        bestDistSq = d2;
                        bestLine = candLine;
                    }
                }
            }

            return bestLine;
        }

        private static int FindNumericStartPos(string text, bool isCamPosRow)
        {
            if (isCamPosRow)
            {
                int colon = text.IndexOf(':');
                if (colon >= 0 && colon + 1 < text.Length) return colon + 1;
            }
            int posIdx = text.LastIndexOf("Pos", StringComparison.OrdinalIgnoreCase);
            if (posIdx >= 0)
            {
                int colonAfter = text.IndexOf(':', posIdx);
                if (colonAfter >= 0 && colonAfter + 1 < text.Length) return colonAfter + 1;
                return Math.Min(text.Length - 1, posIdx + 3);
            }
            int lastColon = text.LastIndexOf(':');
            return (lastColon >= 0 && lastColon + 1 < text.Length) ? (lastColon + 1) : -1;
        }

        private static void AddTopWeakEdit(List<WeakEdit> edits, WeakEdit cand)
        {
            if (edits.Count < 3)
            {
                edits.Add(cand);
                return;
            }
            int worstIdx = 0;
            float worstRank = edits[0].Rank;
            for (int i = 1; i < edits.Count; i++)
            {
                if (edits[i].Rank > worstRank)
                {
                    worstRank = edits[i].Rank;
                    worstIdx = i;
                }
            }
            if (cand.Rank < worstRank)
            {
                edits[worstIdx] = cand;
            }
        }

        private static bool IsWithinStep(Vec3 pos, DisplayInfoParseContext ctx)
        {
            Vec3 e = ctx.ExpectedWorldPosM;
            double maxStep = ctx.MaxWorldStepM;
            return Math.Abs(pos.X - e.X) <= maxStep &&
                   Math.Abs(pos.Y - e.Y) <= maxStep &&
                   Math.Abs(pos.Z - e.Z) <= maxStep;
        }

        private static bool IsDigit(char c) { return c >= '0' && c <= '9'; }
        private static bool IsDigitOrMinus(char c) { return (c >= '0' && c <= '9') || c == '-'; }
        private static bool IsNumericSymbol(char c) { return (c >= '0' && c <= '9') || c == '-' || c == '.' || c == ' '; }
    }
}

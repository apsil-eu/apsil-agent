using System;
using System.Collections.Generic;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    public sealed partial class SoloHudBankTracker
    {
        private void TryUpdateGeometricYawFit(double nowSec, double px, double py, double sx, double sy)
        {
            if (_yawSamples.Count > 0)
            {
                YawPairSample last = _yawSamples[_yawSamples.Count - 1];
                double sDt = nowSec - last.T;
                double dP = Math.Sqrt((px - last.Px) * (px - last.Px) + (py - last.Py) * (py - last.Py));
                if (sDt > 0.05 && (dP / sDt) > YawMaxFitSpeedMps) return;
                if (sDt < YawMinSampleDtSec && dP < YawMinSampleDistM) return;
            }

            _yawSamples.Add(new YawPairSample { T = nowSec, Px = px, Py = py, Sx = sx, Sy = sy });
            while (_yawSamples.Count > 0 && ((nowSec - _yawSamples[0].T) > YawWindowSec || _yawSamples.Count > MaxYawSamples))
            {
                _yawSamples.RemoveAt(0);
            }

            if (_yawSamples.Count < MinYawSamples) return;
            double tSpan = _yawSamples[_yawSamples.Count - 1].T - _yawSamples[0].T;
            if (tSpan < YawMinSpanSec) return;
            if (_hasGeometricThetaLock && _lastYawFitSec >= 0.0 && (nowSec - _lastYawFitSec) < YawFitIntervalSec) return;
            _lastYawFitSec = nowSec;

            if (TrySolve6x6YawFit(_yawSamples, out double thetaCandDeg))
            {
                if (!_hasGeometricThetaLock)
                {
                    _thetaSStoPFDeg = thetaCandDeg;
                    _hasGeometricThetaLock = true;
                }
                else
                {
                    _thetaSStoPFDeg = Wrap180(_thetaSStoPFDeg + 0.35 * Wrap180(thetaCandDeg - _thetaSStoPFDeg));
                }
            }
        }

        private static bool TrySolve6x6YawFit(List<YawPairSample> samples, out double thetaSStoPFDeg)
        {
            thetaSStoPFDeg = 0.0;
            int n = samples.Count;
            if (n < MinYawSamples) return false;
            YawPairSample s0 = samples[0];
            double tSpan = Math.Max(1.0, samples[n - 1].T - s0.T);

            double[,] ata = new double[6, 6];
            double[] atb = new double[6];
            double[] rowX = new double[6];
            double[] rowY = new double[6];

            for (int i = 0; i < n; i++)
            {
                YawPairSample p = samples[i];
                double dpx = p.Px - s0.Px;
                double dpy = p.Py - s0.Py;
                double dsx = p.Sx - s0.Sx;
                double dsy = p.Sy - s0.Sy;
                double tau = (p.T - s0.T) / tSpan;

                // Model: dsx = a*dpx - b*dpy + cx + vx*tau, dsy = b*dpx + a*dpy + cy + vy*tau
                rowX[0] = dpx; rowX[1] = -dpy; rowX[2] = 1.0; rowX[3] = tau; rowX[4] = 0.0; rowX[5] = 0.0;
                rowY[0] = dpy; rowY[1] = dpx;  rowY[2] = 0.0; rowY[3] = 0.0; rowY[4] = 1.0; rowY[5] = tau;

                for (int r = 0; r < 6; r++)
                {
                    atb[r] += rowX[r] * dsx + rowY[r] * dsy;
                    for (int c = 0; c < 6; c++)
                    {
                        ata[r, c] += rowX[r] * rowX[c] + rowY[r] * rowY[c];
                    }
                }
            }

            if (!TrySolveLinear6x6(ata, atb, out double[] sol)) return false;
            double a = sol[0], b = sol[1], cx = sol[2], vx = sol[3], cy = sol[4], vy = sol[5];
            double scale = Math.Sqrt(a * a + b * b);
            if (double.IsNaN(scale) || double.IsInfinity(scale) || scale < 0.85 || scale > 1.15) return false;

            double sumSq = 0.0;
            for (int i = 0; i < n; i++)
            {
                YawPairSample p = samples[i];
                double dpx = p.Px - s0.Px;
                double dpy = p.Py - s0.Py;
                double tau = (p.T - s0.T) / tSpan;
                double ex = (p.Sx - s0.Sx) - (a * dpx - b * dpy + cx + vx * tau);
                double ey = (p.Sy - s0.Sy) - (b * dpx + a * dpy + cy + vy * tau);
                sumSq += ex * ex + ey * ey;
            }
            double rms = Math.Sqrt(sumSq / n);
            if (double.IsNaN(rms) || rms >= YawMaxRmsM) return false;

            thetaSStoPFDeg = Wrap180(-Math.Atan2(b, a) * RadToDeg);
            return true;
        }

        private static bool TrySolveLinear6x6(double[,] m, double[] b, out double[] x)
        {
            const int n = 6;
            double[,] a = new double[n, n + 1];
            for (int r = 0; r < n; r++)
            {
                for (int c = 0; c < n; c++) a[r, c] = m[r, c];
                a[r, n] = b[r];
            }

            for (int col = 0; col < n; col++)
            {
                int pivotRow = col;
                double maxAbs = Math.Abs(a[col, col]);
                for (int r = col + 1; r < n; r++)
                {
                    double val = Math.Abs(a[r, col]);
                    if (val > maxAbs) { maxAbs = val; pivotRow = r; }
                }
                if (maxAbs < 1e-10 || double.IsNaN(maxAbs)) { x = null; return false; }
                if (pivotRow != col)
                {
                    for (int c = col; c <= n; c++)
                    {
                        double tmp = a[col, c];
                        a[col, c] = a[pivotRow, c];
                        a[pivotRow, c] = tmp;
                    }
                }
                double pivot = a[col, col];
                for (int r = col + 1; r < n; r++)
                {
                    double factor = a[r, col] / pivot;
                    for (int c = col; c <= n; c++) a[r, c] -= factor * a[col, c];
                }
            }

            x = new double[n];
            for (int r = n - 1; r >= 0; r--)
            {
                double sum = a[r, n];
                for (int c = r + 1; c < n; c++) sum -= a[r, c] * x[c];
                x[r] = sum / a[r, r];
                if (double.IsNaN(x[r]) || double.IsInfinity(x[r])) return false;
            }
            return true;
        }

        private void TryWarmStartYawFromHeading(
            double uxL, double uyL, double uzL,
            double fx, double fy, double fz,
            double ux, double uy, double uz,
            double headingDeg)
        {
            if (double.IsNaN(headingDeg) || double.IsInfinity(headingDeg)) return;
            // Local ENU basis matching replay-core/parser/spatial.js
            double refX = 0.0, refY = Math.Abs(uzL) < 0.99 ? 0.0 : 1.0, refZ = Math.Abs(uzL) < 0.99 ? 1.0 : 0.0;
            double ex = refY * uzL - refZ * uyL;
            double ey = refZ * uxL - refX * uzL;
            double ez = refX * uyL - refY * uxL;
            double eLen = Math.Sqrt(ex * ex + ey * ey + ez * ez);
            if (eLen < 1e-6) return;
            ex /= eLen; ey /= eLen; ez /= eLen;

            double nx = uyL * ez - uzL * ey;
            double ny = uzL * ex - uxL * ez;
            double nz = uxL * ey - uyL * ex;

            double hRad = headingDeg * DegToRad;
            double sh = Math.Sin(hRad), ch = Math.Cos(hRad);
            double hParX = sh * ex + ch * nx, hParY = sh * ey + ch * ny, hParZ = sh * ez + ch * nz;
            double hPerpX = ch * ex - sh * nx, hPerpY = ch * ey - sh * ny, hPerpZ = ch * ez - sh * nz;

            double a = fx * hPerpX + fy * hPerpY;
            double b = fx * hPerpY - fy * hPerpX;
            double c = fz * hPerpZ;
            double r = Math.Sqrt(a * a + b * b);
            if (r < 0.30 || Math.Abs(c) > r * 0.98) return;

            double phi = Math.Atan2(b, a);
            double delta = Math.Acos(Clamp(-c / r, -1.0, 1.0));
            double[] cands = { Wrap180((phi + delta) * RadToDeg), Wrap180((phi - delta) * RadToDeg) };

            double bestTheta = 0.0;
            double bestScore = double.NegativeInfinity;
            bool found = false;
            for (int i = 0; i < 2; i++)
            {
                double thRad = cands[i] * DegToRad;
                double ct = Math.Cos(thRad), st = Math.Sin(thRad);
                double fPfX = ct * fx - st * fy;
                double fPfY = st * fx + ct * fy;
                double fPfZ = fz;
                if ((fPfX * hParX + fPfY * hParY + fPfZ * hParZ) <= 0.15) continue;
                if (Math.Abs(fPfX * uxL + fPfY * uyL + fPfZ * uzL) >= 0.85) continue;

                double uPfX = ct * ux - st * uy;
                double uPfY = st * ux + ct * uy;
                double uPfZ = uz;
                double score = _hasHeadingSeed
                    ? -Math.Abs(Wrap180(cands[i] - _thetaSStoPFDeg))
                    : (uPfX * uxL + uPfY * uyL + uPfZ * uzL);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestTheta = cands[i];
                    found = true;
                }
            }
            if (!found) return;

            if (!_hasHeadingSeed)
            {
                _thetaSStoPFDeg = bestTheta;
                _hasHeadingSeed = true;
            }
            else
            {
                _thetaSStoPFDeg = Wrap180(_thetaSStoPFDeg + 0.40 * Wrap180(bestTheta - _thetaSStoPFDeg));
            }
        }

        internal static bool TryComputeAttitudeBasis(
            Vec3 camDir,
            out double rx, out double ry, out double rz,
            out double fx, out double fy, out double fz,
            out double ux, out double uy, out double uz)
        {
            rx = 1; ry = 0; rz = 0;
            fx = 0; fy = 1; fz = 0;
            ux = 0; uy = 0; uz = 1;
            if (camDir == null ||
                double.IsNaN(camDir.X) || double.IsNaN(camDir.Y) || double.IsNaN(camDir.Z) ||
                double.IsInfinity(camDir.X) || double.IsInfinity(camDir.Y) || double.IsInfinity(camDir.Z))
            {
                return false;
            }

            double x = camDir.X, y = camDir.Y, z = camDir.Z;
            if (Math.Abs(x) > 180.5 || Math.Abs(y) > 90.5 || Math.Abs(z) > 180.5) return false;
            double norm = Math.Sqrt(x * x + y * y + z * z);
            // Reject unit-vector forward-only CamDir (carries no roll angle information)
            if (Math.Abs(x) <= 1.05 && Math.Abs(y) <= 1.05 && Math.Abs(z) <= 1.05 && norm > 0.5) return false;

            // CryEngine Ang3: M = Rz(z) * Ry(y) * Rx(x), columns [right, forward, up]
            double xRad = x * DegToRad, yRad = y * DegToRad, zRad = z * DegToRad;
            double cx = Math.Cos(xRad), sx = Math.Sin(xRad);
            double cy = Math.Cos(yRad), sy = Math.Sin(yRad);
            double cz = Math.Cos(zRad), sz = Math.Sin(zRad);

            rx = cz * cy;
            ry = sz * cy;
            rz = -sy;
            fx = cz * sy * sx - sz * cx;
            fy = sz * sy * sx + cz * cx;
            fz = cy * sx;
            ux = cz * sy * cx + sz * sx;
            uy = sz * sy * cx - cz * sx;
            uz = cy * cx;
            return true;
        }
    }
}

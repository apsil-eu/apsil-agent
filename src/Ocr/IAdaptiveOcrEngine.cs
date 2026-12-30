using System;
using System.Drawing;
using Apsil.Agent.Common;

namespace Apsil.Agent.Ocr
{
    public interface IAdaptiveOcrEngine : IOcrEngine
    {
        string ActiveBackendName { get; }
        bool IsFastAtlasActive { get; }
        double LastMeanNcc { get; }
        long AtlasHits { get; }
        long WinRtFallbacks { get; }
        string ReadinessHint { get; }
        DisplayInfoSnapshot RecognizeSnapshot(byte[] bgra, int width, int height, Func<Bitmap> lazyBitmapProvider);
        void UpdatePhysicalPrior(
            string worldFrame,
            Vec3 lastWorldPosM,
            Vec3 lastVelocityMps,
            double lastMonotonicMs,
            Vec3 lastSolarPosM,
            double nowMonotonicMs);
        void UpdateCamDirPrior(Vec3 lastCamDir, double lastMonotonicMs, double nowMonotonicMs);
        void ResetAtlasCache();
    }
}

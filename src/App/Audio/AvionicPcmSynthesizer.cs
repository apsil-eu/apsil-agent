using System;
using System.IO;
using System.Text;

namespace Apsil.Agent.App.Audio
{
    public enum AvionicAlertKind
    {
        AllSystemsGo = 0,
        MissileIncoming = 1,
        ShieldCritical = 2,
        HullHit = 3,
        TerrainPullUp = 4,
        LowOxygen = 5,
        BookmarkConfirm = 6,
        GTolWarning = 7,
        FpsExhaust = 8,
        NoHelmetO2 = 9,
        BdlWarning = 10
    }

    /// <summary>
    /// Pure managed RIFF/WAVE 16-bit mono PCM synthesizer for optional avionic audio cues (D8).
    /// Zero external audio assets, zero NuGet packages, zero unsafe code.
    /// </summary>
    public static class AvionicPcmSynthesizer
    {
        public const int SampleRateHz = 22050;
        public const short BitsPerSample = 16;
        public const short Channels = 1;
        public const int WavHeaderBytes = 44;

        public static byte[] BuildWavBytes(AvionicAlertKind kind, double volume01)
        {
            double vol = (double.IsNaN(volume01) || double.IsInfinity(volume01))
                ? 0.0
                : Math.Max(0.0, Math.Min(1.0, volume01));

            double durationSec = GetDurationSec(kind);
            int sampleCount = Math.Max(1, (int)Math.Round(SampleRateHz * durationSec));
            int dataBytes = sampleCount * 2;
            byte[] wav = new byte[WavHeaderBytes + dataBytes];

            WriteHeader(wav, dataBytes);

            double phase = 0.0;
            double invSr = 1.0 / SampleRateHz;
            for (int i = 0; i < sampleCount; i++)
            {
                double t = i * invSr;
                double frac = i / (double)Math.Max(1, sampleCount - 1);
                double env;
                double freq = EvaluateTone(kind, t, frac, out env);
                phase += (2.0 * Math.PI * freq) * invSr;
                double sample = Math.Sin(phase) * env * vol * 0.72;
                int pcm = (int)Math.Round(sample * 32767.0);
                if (pcm > 32767) pcm = 32767;
                if (pcm < -32768) pcm = -32768;

                int off = WavHeaderBytes + i * 2;
                wav[off] = (byte)(pcm & 0xFF);
                wav[off + 1] = (byte)((pcm >> 8) & 0xFF);
            }
            return wav;
        }

        private static double GetDurationSec(AvionicAlertKind kind)
        {
            switch (kind)
            {
                case AvionicAlertKind.AllSystemsGo: return 0.26;
                case AvionicAlertKind.MissileIncoming: return 0.36;
                case AvionicAlertKind.ShieldCritical: return 0.24;
                case AvionicAlertKind.HullHit: return 0.14;
                case AvionicAlertKind.TerrainPullUp: return 0.32;
                case AvionicAlertKind.LowOxygen: return 0.26;
                case AvionicAlertKind.BookmarkConfirm: return 0.09;
                case AvionicAlertKind.GTolWarning: return 0.28;
                case AvionicAlertKind.FpsExhaust: return 0.22;
                case AvionicAlertKind.NoHelmetO2: return 0.34;
                case AvionicAlertKind.BdlWarning: return 0.26;
                default: return 0.20;
            }
        }

        private static double EvaluateTone(AvionicAlertKind kind, double t, double frac, out double env)
        {
            switch (kind)
            {
                case AvionicAlertKind.AllSystemsGo:
                    // Ascending C5 -> E5 -> G5 triad chime
                    env = SegmentHann(frac < 0.33 ? frac / 0.33 : (frac < 0.66 ? (frac - 0.33) / 0.33 : (frac - 0.66) / 0.34));
                    if (frac < 0.33) return 523.25;
                    if (frac < 0.66) return 659.25;
                    return 783.99;

                case AvionicAlertKind.MissileIncoming:
                    // Urgent alternating dual-tone 3-chirp pulse
                    double mLocal = (frac * 3.0) % 1.0;
                    env = mLocal < 0.80 ? SegmentHann(mLocal / 0.80) : 0.0;
                    return (Math.Floor(frac * 6.0) % 2.0 == 0.0) ? 880.0 : 1174.66;

                case AvionicAlertKind.ShieldCritical:
                    // Double descending warning beep
                    double sLocal = (frac * 2.0) % 1.0;
                    env = sLocal < 0.82 ? SegmentHann(sLocal / 0.82) : 0.0;
                    return frac < 0.5 ? 520.0 : 390.0;

                case AvionicAlertKind.HullHit:
                    // Short percussive low impact tone
                    env = Math.Exp(-frac * 5.0) * SegmentHann(Math.Min(1.0, frac * 6.0));
                    return 330.0 - 95.0 * frac;

                case AvionicAlertKind.TerrainPullUp:
                    // GPWS rising sweep x2
                    double pLocal = (frac * 2.0) % 1.0;
                    env = pLocal < 0.88 ? SegmentHann(pLocal / 0.88) : 0.0;
                    return 420.0 + 420.0 * Math.Min(1.0, pLocal / 0.88);

                case AvionicAlertKind.LowOxygen:
                    // Gentle slow low pulse
                    env = SegmentHann(frac) * 0.85;
                    return 440.0;

                case AvionicAlertKind.BookmarkConfirm:
                    // Crisp short tactile confirmation chirp (C6 -> E6)
                    env = SegmentHann(frac) * 0.75;
                    return frac < 0.45 ? 1046.5 : 1318.5;

                case AvionicAlertKind.GTolWarning:
                    // Urgent double high-tension G-LOC/Redout pulse
                    double gLocal = (frac * 2.0) % 1.0;
                    env = gLocal < 0.78 ? SegmentHann(gLocal / 0.78) : 0.0;
                    return frac < 0.5 ? 740.0 : 987.77;

                case AvionicAlertKind.FpsExhaust:
                    // Subtle low double-pulse predictive effort cue
                    double fLocal = (frac * 2.0) % 1.0;
                    env = fLocal < 0.75 ? SegmentHann(fLocal / 0.75) * 0.78 : 0.0;
                    return frac < 0.5 ? 275.0 : 220.0;

                case AvionicAlertKind.NoHelmetO2:
                    // Fast triple urgent vacuum alarm
                    double nhLocal = (frac * 3.0) % 1.0;
                    env = nhLocal < 0.82 ? SegmentHann(nhLocal / 0.82) : 0.0;
                    return (Math.Floor(frac * 6.0) % 2.0 == 0.0) ? 960.0 : 640.0;

                case AvionicAlertKind.BdlWarning:
                    // Distinctive ascending medical double-beep (BDL >= 2)
                    double bLocal = (frac * 2.0) % 1.0;
                    env = bLocal < 0.80 ? SegmentHann(bLocal / 0.80) * 0.88 : 0.0;
                    return frac < 0.5 ? 659.25 : 880.0;

                default:
                    env = SegmentHann(frac);
                    return 523.25 + 10.0 * t;
            }
        }

        private static double SegmentHann(double u)
        {
            if (u <= 0.0 || u >= 1.0) return 0.0;
            return 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * u));
        }

        private static void WriteHeader(byte[] wav, int dataBytes)
        {
            int byteRate = SampleRateHz * Channels * (BitsPerSample / 8);
            short blockAlign = (short)(Channels * (BitsPerSample / 8));
            WriteAscii(wav, 0, "RIFF");
            WriteInt32Le(wav, 4, 36 + dataBytes);
            WriteAscii(wav, 8, "WAVE");
            WriteAscii(wav, 12, "fmt ");
            WriteInt32Le(wav, 16, 16); // PCM fmt chunk size
            WriteInt16Le(wav, 20, 1);  // AudioFormat = PCM
            WriteInt16Le(wav, 22, Channels);
            WriteInt32Le(wav, 24, SampleRateHz);
            WriteInt32Le(wav, 28, byteRate);
            WriteInt16Le(wav, 32, blockAlign);
            WriteInt16Le(wav, 34, BitsPerSample);
            WriteAscii(wav, 36, "data");
            WriteInt32Le(wav, 40, dataBytes);
        }

        private static void WriteAscii(byte[] dst, int offset, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            Buffer.BlockCopy(b, 0, dst, offset, b.Length);
        }

        private static void WriteInt32Le(byte[] dst, int offset, int v)
        {
            dst[offset] = (byte)(v & 0xFF);
            dst[offset + 1] = (byte)((v >> 8) & 0xFF);
            dst[offset + 2] = (byte)((v >> 16) & 0xFF);
            dst[offset + 3] = (byte)((v >> 24) & 0xFF);
        }

        private static void WriteInt16Le(byte[] dst, int offset, short v)
        {
            dst[offset] = (byte)(v & 0xFF);
            dst[offset + 1] = (byte)((v >> 8) & 0xFF);
        }
    }
}

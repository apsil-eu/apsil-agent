using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Apsil.Agent.Common
{
    public sealed class ClockSyncResult
    {
        public double OffsetMs { get; set; }
        public double RttMs { get; set; }
        public string Source { get; set; }
        public DateTime SyncedAtUtc { get; set; }

        public ClockSyncResult()
        {
            Source = "local";
            SyncedAtUtc = DateTime.UtcNow;
        }
    }

    public static class ClockSyncHelper
    {
        public const int GlobalBudgetMs = 3000;
        public const int MinAttemptTimeoutMs = 150;

        public static ClockSyncResult QueryWithGlobalBudget(ClockSyncConfig config, int totalBudgetMs = GlobalBudgetMs)
        {
            if (config == null) return null;
            int budget = totalBudgetMs < MinAttemptTimeoutMs ? MinAttemptTimeoutMs : Math.Min(totalBudgetMs, GlobalBudgetMs);
            Stopwatch sw = Stopwatch.StartNew();
            ClockSyncResult res = null;

            if (config.EnableBackendTime)
            {
                int rem = budget - (int)sw.ElapsedMilliseconds;
                if (rem >= MinAttemptTimeoutMs)
                {
                    res = BackendClockSyncClient.Query(config.BackendTimeUrl, Math.Min(config.BackendTimeoutMs, rem), 3, rem);
                }
            }

            if (res == null && config.EnableSntp)
            {
                int rem = budget - (int)sw.ElapsedMilliseconds;
                if (rem >= MinAttemptTimeoutMs)
                {
                    res = SntpClockSyncClient.Query(config.SntpHost, config.SntpPort, Math.Min(config.SntpTimeoutMs, rem), 3, rem);
                }
            }

            return res;
        }

        public static ClockSyncResult ComputeCristianSample(
            double t1ClientMs,
            double t2ServerMs,
            double t3ServerMs,
            double t4ClientMs,
            string source)
        {
            double rtt = (t4ClientMs - t1ClientMs) - (t3ServerMs - t2ServerMs);
            if (double.IsNaN(rtt) || double.IsInfinity(rtt) || rtt < 0.0)
            {
                rtt = 0.0;
            }
            double offset = ((t2ServerMs - t1ClientMs) + (t3ServerMs - t4ClientMs)) * 0.5;
            if (double.IsNaN(offset) || double.IsInfinity(offset))
            {
                offset = 0.0;
            }

            ClockSyncResult res = new ClockSyncResult();
            res.OffsetMs = offset;
            res.RttMs = rtt;
            res.Source = string.IsNullOrEmpty(source) ? "local" : source;
            res.SyncedAtUtc = DateTime.UtcNow;
            return res;
        }

        public static ClockSyncResult SelectBestSample(IList<ClockSyncResult> samples)
        {
            if (samples == null || samples.Count == 0)
            {
                return null;
            }

            ClockSyncResult best = null;
            for (int i = 0; i < samples.Count; i++)
            {
                ClockSyncResult s = samples[i];
                if (s == null) continue;
                if (double.IsNaN(s.RttMs) || double.IsInfinity(s.RttMs)) continue;
                if (double.IsNaN(s.OffsetMs) || double.IsInfinity(s.OffsetMs)) continue;
                if (best == null || s.RttMs < best.RttMs)
                {
                    best = s;
                }
            }
            return best;
        }

        public static DateTime ComputeSyncedTimestampUtc(
            DateTime sessionAnchorUtc,
            double monotonicMs,
            double clockOffsetMs)
        {
            DateTime anchorUtc = sessionAnchorUtc.Kind == DateTimeKind.Utc
                ? sessionAnchorUtc
                : DateTime.SpecifyKind(sessionAnchorUtc.ToUniversalTime(), DateTimeKind.Utc);
            double totalMs = monotonicMs + clockOffsetMs;
            if (double.IsNaN(totalMs) || double.IsInfinity(totalMs))
            {
                return anchorUtc;
            }
            return DateTime.SpecifyKind(anchorUtc.AddMilliseconds(totalMs), DateTimeKind.Utc);
        }
    }
}

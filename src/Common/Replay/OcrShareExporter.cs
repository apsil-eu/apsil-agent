using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Apsil.Agent.Common
{
    // Available in all build profiles (public-local and full-lab) for RSI-compliant sharing.
    // Produces an OCR-only share-safe .apreplay file with ZERO gRPC telemetry, ZERO client_id/shard_id,
    // fresh random session_id, folded millisecond UTC timestamp, rebased monotonic clock,
    // quantized OCR CTC confidences, zero OCR latency/confidence fingerprint, raw OCR positions
    // restored, pure-OCR re-derived velocity, and a neutral output filename.
    public static class OcrShareExporter
    {
        private const double MaxShipZoneBridgeGapMs = 2500.0;
        private const double MinVelocityDtSec = 0.005;
        private const double MaxVelocityDtSec = 5.0;
        private const double MaxPlausibleOcrSpeedMps = 100000.0;

        public static string NormalizeShareOutputPath(string outputPath, string inputPath)
        {
            return NormalizeShareOutputPath(outputPath, inputPath, null);
        }

        public static string NormalizeShareOutputPath(string outputPath, string inputPath, string displayAlias)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                string dir = !string.IsNullOrWhiteSpace(inputPath) ? Path.GetDirectoryName(inputPath) : string.Empty;
                string aliasTok = SmartFileNamer.SanitizeToken(SanitizeAlias(displayAlias), 24);
                if (string.IsNullOrEmpty(aliasTok)) aliasTok = "pilot";
                string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "Z";
                string neutralName = "apsil_share_" + aliasTok + "_" + stamp + ".share.apreplay";
                return string.IsNullOrEmpty(dir) ? neutralName : Path.Combine(dir, neutralName);
            }

            string outDir = Path.GetDirectoryName(outputPath);
            string name = StripReplaySuffixes(Path.GetFileName(outputPath));
            if (string.IsNullOrEmpty(name)) name = "replay";
            string fileName = name + ".share.apreplay";
            return string.IsNullOrEmpty(outDir) ? fileName : Path.Combine(outDir, fileName);
        }

        private static string StripReplaySuffixes(string fileName)
        {
            string n = fileName ?? string.Empty;
            string[] suffixes = new string[] { ".share.apreplay", ".apreplay", ".share" };
            bool stripped = true;
            while (stripped)
            {
                stripped = false;
                for (int i = 0; i < suffixes.Length; i++)
                {
                    if (n.EndsWith(suffixes[i], StringComparison.OrdinalIgnoreCase))
                    {
                        n = n.Substring(0, n.Length - suffixes[i].Length);
                        stripped = true;
                        break;
                    }
                }
            }
            return n;
        }

        public static ShareExportResult Export(string inputPath, string outputPath, string displayAlias)
        {
            ShareExportResult res = new ShareExportResult();
            res.Success = false;

            if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            {
                res.Error = "Input replay file not found.";
                return res;
            }

            string cleanAlias = SanitizeAlias(displayAlias);
            outputPath = NormalizeShareOutputPath(outputPath, inputPath, cleanAlias);

            try
            {
                IList<UnifiedTelemetryFrame> frames = BinaryDeltaReplayReader.ReadAll(inputPath);
                if (frames == null || frames.Count == 0)
                {
                    res.Error = "Replay file contains no frames.";
                    return res;
                }

                string outDir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                string shareSessionId = GenerateShareSessionId();
                double baseMonoMs = frames[0] != null ? frames[0].MonotonicMs : 0.0;
                List<UnifiedTelemetryFrame> strippedList = new List<UnifiedTelemetryFrame>(frames.Count);
                for (int i = 0; i < frames.Count; i++)
                {
                    strippedList.Add(StripToOcrOnly(frames[i], cleanAlias, shareSessionId, baseMonoMs));
                }
                BridgeTransientShipZoneGaps(strippedList);
                RecomputePureOcrVelocity(strippedList);

                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(outputPath, BinaryDeltaReplaySink.DefaultKeyframeInterval, true))
                {
                    for (int i = 0; i < strippedList.Count; i++)
                    {
                        sink.OnFrame(strippedList[i]);
                    }
                    sink.Flush();
                }

                res.Success = true;
                res.OutputPath = outputPath;
                res.FrameCount = strippedList.Count;
                return res;
            }
            catch (Exception ex)
            {
                res.Error = SecretRedactor.SafeErrorMessage(ex);
                return res;
            }
        }

        /// <summary>
        /// OCR-only smoothing: bridges brief missing ship_zone dropouts (<= 2500 ms) between
        /// identical OCR ship_zone observations within the same WorldFrame and CurrentLocation.
        /// Never reads any gRPC field.
        /// </summary>
        public static int BridgeTransientShipZoneGaps(IList<UnifiedTelemetryFrame> frames)
        {
            if (frames == null || frames.Count < 3) return 0;
            int bridged = 0;
            int i = 0;
            while (i < frames.Count)
            {
                UnifiedTelemetryFrame f = frames[i];
                string startZone = (f != null && f.Location != null) ? f.Location.ShipZone : null;
                if (string.IsNullOrEmpty(startZone)) { i++; continue; }

                int j = i + 1;
                while (j < frames.Count && (frames[j] == null || frames[j].Location == null || string.IsNullOrEmpty(frames[j].Location.ShipZone)))
                    j++;

                if (j > i + 1 && j < frames.Count)
                {
                    UnifiedTelemetryFrame endFrame = frames[j];
                    string endZone = endFrame.Location.ShipZone;
                    double gapMs = endFrame.MonotonicMs - f.MonotonicMs;
                    bool sameZone = string.Equals(startZone, endZone, StringComparison.Ordinal);
                    bool sameFrame = string.Equals(f.Location.WorldFrame ?? string.Empty, endFrame.Location.WorldFrame ?? string.Empty, StringComparison.Ordinal);
                    bool sameLoc = string.Equals(f.Location.CurrentLocation ?? string.Empty, endFrame.Location.CurrentLocation ?? string.Empty, StringComparison.Ordinal);
                    if (sameZone && sameFrame && sameLoc && gapMs >= 0.0 && gapMs <= MaxShipZoneBridgeGapMs)
                    {
                        for (int k = i + 1; k < j; k++)
                        {
                            if (frames[k] != null && frames[k].Location != null &&
                                string.Equals(frames[k].Location.WorldFrame ?? string.Empty, f.Location.WorldFrame ?? string.Empty, StringComparison.Ordinal) &&
                                string.Equals(frames[k].Location.CurrentLocation ?? string.Empty, f.Location.CurrentLocation ?? string.Empty, StringComparison.Ordinal))
                            {
                                frames[k].Location.ShipZone = startZone;
                                bridged++;
                            }
                        }
                    }
                }
                i = j;
            }
            return bridged;
        }

        /// <summary>
        /// Pure-OCR finite-difference velocity pass from consecutive restored WorldPosM and MonotonicMs.
        /// Eliminates any indirect gRPC conditioning from pre-export velocity fields.
        /// </summary>
        public static void RecomputePureOcrVelocity(IList<UnifiedTelemetryFrame> frames)
        {
            if (frames == null || frames.Count == 0) return;
            for (int i = 0; i < frames.Count; i++)
            {
                UnifiedTelemetryFrame cur = frames[i];
                if (cur == null) continue;
                if (cur.Movement == null) cur.Movement = new MovementSection();
                cur.Movement.OcrVelocityMps = null;
                cur.Movement.OcrSpeedMps = null;
                if (i == 0) continue;

                UnifiedTelemetryFrame prev = frames[i - 1];
                if (prev == null || prev.Location == null || cur.Location == null) continue;
                if (prev.Location.WorldPosM == null || cur.Location.WorldPosM == null) continue;
                string wfPrev = prev.Location.WorldFrame ?? string.Empty;
                string wfCur = cur.Location.WorldFrame ?? string.Empty;
                if (string.IsNullOrEmpty(wfCur) || wfCur == "NONE" || !string.Equals(wfPrev, wfCur, StringComparison.Ordinal))
                    continue;

                double dtSec = (cur.MonotonicMs - prev.MonotonicMs) / 1000.0;
                if (double.IsNaN(dtSec) || double.IsInfinity(dtSec) || dtSec < MinVelocityDtSec || dtSec > MaxVelocityDtSec)
                    continue;

                double vx = (cur.Location.WorldPosM.X - prev.Location.WorldPosM.X) / dtSec;
                double vy = (cur.Location.WorldPosM.Y - prev.Location.WorldPosM.Y) / dtSec;
                double vz = (cur.Location.WorldPosM.Z - prev.Location.WorldPosM.Z) / dtSec;
                double speed = Math.Sqrt(vx * vx + vy * vy + vz * vz);
                if (!double.IsNaN(speed) && !double.IsInfinity(speed) && speed <= MaxPlausibleOcrSpeedMps)
                {
                    cur.Movement.OcrVelocityMps = new Vec3(vx, vy, vz);
                    cur.Movement.OcrSpeedMps = speed;
                }
            }
        }

        public static UnifiedTelemetryFrame StripToOcrOnly(UnifiedTelemetryFrame src, string cleanAlias)
        {
            return StripToOcrOnly(src, cleanAlias, null, null);
        }

        public static UnifiedTelemetryFrame StripToOcrOnly(UnifiedTelemetryFrame src, string cleanAlias, string shareSessionId, double? baseMonoMs)
        {
            UnifiedTelemetryFrame dst = new UnifiedTelemetryFrame();
            if (src == null) return dst;

            dst.SchemaVersion = src.SchemaVersion;
            dst.SessionId = string.IsNullOrWhiteSpace(shareSessionId) ? GenerateShareSessionId() : shareSessionId;
            dst.FrameSeq = src.FrameSeq;
            double? clockOffset = (src.SourceStatus != null) ? src.SourceStatus.ClockOffsetMs : null;
            dst.TimestampUtc = FoldTimestampToMs(src.TimestampUtc, clockOffset);
            dst.MonotonicMs = baseMonoMs.HasValue
                ? Math.Round(Math.Max(0.0, src.MonotonicMs - baseMonoMs.Value), 1)
                : src.MonotonicMs;
            dst.GrpcGameTimeUnixMs = null;
            dst.UniverseTimeUnixMs = null;

            // SourceStatus: OCR-only sanitized metadata (zero latency/confidence fingerprint, quantized CTC conf, folded clock)
            if (src.SourceStatus != null)
            {
                dst.SourceStatus.OcrOk = src.SourceStatus.OcrOk;
                dst.SourceStatus.OcrLatencyMs = 0.0;
                dst.SourceStatus.OcrConfidence = 0.0;
                dst.SourceStatus.OcrOutlierRejected = false;
                dst.SourceStatus.GrpcConnected = false;
                dst.SourceStatus.GrpcSeq = null;
                dst.SourceStatus.GrpcAgeMs = null;
                dst.SourceStatus.ClockOffsetMs = 0.0;
                dst.SourceStatus.ClockSyncSource = IsSyncedClockSource(src.SourceStatus.ClockSyncSource) ? "synced" : "local_utc";
                dst.SourceStatus.IsDuplicatePixelFrame = src.SourceStatus.IsDuplicatePixelFrame;
                dst.SourceStatus.OcrPosCtcConf = QuantizeConfidence(src.SourceStatus.OcrPosCtcConf);
                dst.SourceStatus.OcrCamDirCtcConf = QuantizeConfidence(src.SourceStatus.OcrCamDirCtcConf);
                dst.SourceStatus.CamDirGlitchDetected = src.SourceStatus.CamDirGlitchDetected;
            }

            // Identity: user-chosen alias only (never player_name from gRPC, never client_id, never shard_id)
            dst.Identity.PlayerName = string.IsNullOrEmpty(cleanAlias) ? null : cleanAlias;
            dst.Identity.ClientId = null;
            dst.Identity.ShardId = null;

            // Location: raw OCR fields only (restore WorldPosRawM whenever present, even after non-rejecting gRPC-assisted repairs)
            if (src.Location != null)
            {
                Vec3 worldPos = src.Location.WorldPosRawM != null
                    ? src.Location.WorldPosRawM
                    : src.Location.WorldPosM;

                dst.Location.CurrentLocation = src.Location.CurrentLocation;
                dst.Location.Planet = src.Location.Planet;
                dst.Location.PlanetStatus = src.Location.PlanetStatus;
                dst.Location.WorldFrame = src.Location.WorldFrame;
                dst.Location.WorldPosM = worldPos != null ? worldPos.Clone() : null;
                dst.Location.WorldPosRawM = null;
                if (string.Equals(src.Location.WorldFrame, "SOLAR_SYSTEM", StringComparison.Ordinal) ||
                    string.Equals(src.Location.WorldFrame, "ROOT", StringComparison.Ordinal))
                {
                    dst.Location.SolarPosM = dst.Location.WorldPosM != null ? dst.Location.WorldPosM.Clone() : null;
                }
                else
                {
                    dst.Location.SolarPosM = src.Location.SolarPosM != null ? src.Location.SolarPosM.Clone() : null;
                }
                dst.Location.ShipZone = src.Location.ShipZoneRaw != null ? src.Location.ShipZoneRaw : src.Location.ShipZone;
                dst.Location.ShipZoneRaw = null;
                dst.Location.ShipLocalPosM = src.Location.ShipLocalPosM != null ? src.Location.ShipLocalPosM.Clone() : null;
                dst.Location.RadiusM = src.Location.RadiusM;
                dst.Location.ElevationM = src.Location.ElevationM;
                dst.Location.AltitudeM = src.Location.AltitudeM;
                // Recompute AGL strictly from OCR altitude - elevation (no gRPC radar fallback)
                if (src.Location.AltitudeM.HasValue && src.Location.ElevationM.HasValue)
                {
                    dst.Location.AglM = src.Location.AltitudeM.Value - src.Location.ElevationM.Value;
                }
                else
                {
                    dst.Location.AglM = null;
                }
                dst.Location.Hierarchy = null;
                dst.Location.Jurisdiction = null;
                dst.Location.ArmisticeZone = null;
            }

            // Look: camera direction, raw glitch backup, FOV and focal length from OCR
            if (src.Look != null)
            {
                dst.Look.CamDir = src.Look.CamDir != null ? src.Look.CamDir.Clone() : null;
                dst.Look.FovDeg = src.Look.FovDeg;
                dst.Look.CamDirRaw = src.Look.CamDirRaw != null ? src.Look.CamDirRaw.Clone() : null;
                dst.Look.FocalMm = src.Look.FocalMm;
            }

            // Movement: cleared here; Export() re-derives pure-OCR velocity from consecutive restored WorldPosM.
            if (dst.Movement != null)
            {
                dst.Movement.OcrSpeedMps = null;
                dst.Movement.OcrVelocityMps = null;
            }

            // Actor, Vehicle, Combat, Game, Events, CombatEvents remain empty/null.
            return dst;
        }

        private static string GenerateShareSessionId()
        {
            return "share-" + Guid.NewGuid().ToString("N").Substring(0, 12);
        }

        private static string FoldTimestampToMs(string rawTimestampUtc, double? clockOffsetMs)
        {
            if (string.IsNullOrWhiteSpace(rawTimestampUtc)) return string.Empty;
            DateTime parsed;
            if (!DateTime.TryParse(rawTimestampUtc, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out parsed))
            {
                return rawTimestampUtc;
            }
            if (clockOffsetMs.HasValue && !double.IsNaN(clockOffsetMs.Value) && !double.IsInfinity(clockOffsetMs.Value))
            {
                parsed = parsed.AddMilliseconds(clockOffsetMs.Value);
            }
            return parsed.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        }

        private static bool IsSyncedClockSource(string rawSource)
        {
            if (string.IsNullOrWhiteSpace(rawSource)) return false;
            return string.Equals(rawSource, "sntp", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rawSource, "backend", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rawSource, "live_ws", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rawSource, "synced", StringComparison.OrdinalIgnoreCase);
        }

        private static double? QuantizeConfidence(double? value)
        {
            if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value)) return null;
            double clamped = value.Value < 0.0 ? 0.0 : (value.Value > 1.0 ? 1.0 : value.Value);
            return Math.Round(Math.Round(clamped * 20.0, MidpointRounding.AwayFromZero) / 20.0, 2);
        }

        private static string SanitizeAlias(string raw)
        {
            return OutputConfig.SanitizePlayerAlias(raw);
        }
    }
}

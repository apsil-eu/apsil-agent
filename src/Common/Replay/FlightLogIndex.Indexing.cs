using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Apsil.Agent.Common
{
    public sealed partial class FlightLogIndex
    {
        public const double CombatEpisodeWindowSec = 30.0;
        public const double LandedDebounceSec = 3.0;
        private const double LocoDebounceSec = 2.0;
        private const double LocDebounceSec = 3.0;
        private const double DeathDebounceSec = 5.0;

        private sealed class CombatEpisodeBuilder
        {
            public double StartSec;
            public double EndSec;
            public int ShieldHits;
            public int HullHits;
            public int MissileIncoming;
            public int MissileLocks;
            public int Countermeasures;
            public int FpsHits;

            public bool IsFpsOnly => FpsHits > 0 && ShieldHits == 0 && HullHits == 0 && MissileIncoming == 0 && MissileLocks == 0 && Countermeasures == 0;

            public void Absorb(string ev, double relSec)
            {
                if (relSec > EndSec) EndSec = relSec;
                string u = ev.ToUpperInvariant();
                if (u.StartsWith("HIT_HULL", StringComparison.Ordinal)) HullHits++;
                else if (u.StartsWith("HIT_SHIELD", StringComparison.Ordinal)) ShieldHits++;
                else if (u.StartsWith("MISSILE_INCOMING", StringComparison.Ordinal)) MissileIncoming++;
                else if (u.StartsWith("MISSILE_LOCK", StringComparison.Ordinal)) MissileLocks++;
                else if (u.StartsWith("DECOY_LAUNCHED", StringComparison.Ordinal) || u.StartsWith("NOISE_LAUNCHED", StringComparison.Ordinal))
                    Countermeasures += ParseTrailingCount(u, 1);
                else if (u.StartsWith("FPS_HIT", StringComparison.Ordinal)) FpsHits++;
            }

            public FlightLogEvent BuildEvent()
            {
                int durSec = Math.Max(0, (int)Math.Round(EndSec - StartSec));
                string kindTag = IsFpsOnly ? "fps" : "ship";
                List<string> parts = new List<string>(4);
                if (durSec >= 1) parts.Add(FormatCompactDuration(durSec));
                if (IsFpsOnly)
                {
                    parts.Add(FpsHits.ToString(CultureInfo.InvariantCulture) + " hit" + (FpsHits > 1 ? "s" : string.Empty));
                }
                else
                {
                    if (HullHits > 0) parts.Add("hull");
                    if (ShieldHits > 0) parts.Add(ShieldHits.ToString(CultureInfo.InvariantCulture) + " shld");
                    int misl = MissileIncoming + MissileLocks;
                    if (misl > 0) parts.Add(misl.ToString(CultureInfo.InvariantCulture) + " misl");
                    if (Countermeasures > 0) parts.Add(Countermeasures.ToString(CultureInfo.InvariantCulture) + " cm");
                }
                string head = IsFpsOnly ? "FPS combat" : "Ship combat";
                string label = parts.Count > 0 ? (head + " (" + string.Join(" \u00B7 ", parts) + ")") : head;
                string detail = string.Format(
                    CultureInfo.InvariantCulture,
                    "EPISODE|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}",
                    kindTag, durSec, HullHits, ShieldHits, MissileIncoming, MissileLocks, Countermeasures, FpsHits);

                return new FlightLogEvent
                {
                    RelSec = StartSec,
                    EndRelSec = EndSec > StartSec + 0.5 ? (double?)Math.Round(EndSec, 2) : null,
                    Kind = "combat",
                    Label = label,
                    Detail = detail
                };
            }
        }

        private struct RaceSample
        {
            public double RelSec;
            public double X, Y, Z;
            public double Speed;
        }

        public static bool IsTrueCombatToken(string ev)
        {
            if (string.IsNullOrWhiteSpace(ev)) return false;
            string u = ev.Trim().ToUpperInvariant();
            if (u.Contains("BOOKMARK") || u.Contains("PROXIMITY") || u.Contains("RADAR_LOCK") ||
                u.StartsWith("OP_MODE_", StringComparison.Ordinal) ||
                u == "FPS_HEAL" || u == "LOW_O2")
            {
                return false;
            }
            return u.StartsWith("HIT_SHIELD", StringComparison.Ordinal) ||
                   u.StartsWith("HIT_HULL", StringComparison.Ordinal) ||
                   u.StartsWith("MISSILE_INCOMING", StringComparison.Ordinal) ||
                   u.StartsWith("MISSILE_LOCK", StringComparison.Ordinal) ||
                   u.StartsWith("DECOY_LAUNCHED", StringComparison.Ordinal) ||
                   u.StartsWith("NOISE_LAUNCHED", StringComparison.Ordinal) ||
                   u.StartsWith("FPS_HIT", StringComparison.Ordinal);
        }

        public static FlightLogEntry IndexReplayFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;
            FileInfo fi;
            try { fi = new FileInfo(filePath); } catch { return null; }

            FlightLogEntry entry = new FlightLogEntry
            {
                FileName = fi.Name,
                FilePath = fi.FullName,
                SizeBytes = fi.Length,
                RecordedUtc = fi.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                SessionId = Path.GetFileNameWithoutExtension(fi.Name),
                Title = Path.GetFileNameWithoutExtension(fi.Name)
            };

            string fnUpper = fi.Name.ToUpperInvariant();
            bool fnLooksRace = fnUpper.Contains("RACE") || fnUpper.Contains("RACING") || fnUpper.Contains("SCRAMBLE");

            int frameCount = 0, ocrOkCount = 0, lowSpdCount = 0, flightSpdCount = 0;
            double firstMono = 0.0, lastMono = 0.0;
            string lastUtc = string.Empty;
            bool sawRace = false, sawArena = false, sawFpsArena = false, sawSeated = false, sawOnFoot = false, sawPlanet = false, sawInvalidLoc = false;
            string settledLoc = string.Empty, pendingLoc = string.Empty, primaryLoc = string.Empty;
            double pendingLocSinceSec = 0.0;
            string lastShipClean = string.Empty, primaryShipRaw = string.Empty;

            HashSet<string> shipsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<FlightLogEvent> bookmarks = new List<FlightLogEvent>();
            List<FlightLogEvent> deaths = new List<FlightLogEvent>();
            List<FlightLogEvent> combatEpisodes = new List<FlightLogEvent>();
            List<FlightLogEvent> milestones = new List<FlightLogEvent>();
            CombatEpisodeBuilder activeEp = null;

            bool inQt = false;
            bool hasSettledLanded = false, settledLanded = false;
            bool? pendingLanded = null;
            double pendingLandedSinceSec = 0.0;

            string settledLocoCat = string.Empty, pendingLocoCat = string.Empty;
            double pendingLocoSinceSec = 0.0;

            double lastDeathSec = -100.0;
            bool wasDeadLoco = false;

            List<RaceSample> raceSamples = new List<RaceSample>(256);
            double lastRaceSampleSec = -10.0;

            try
            {
                foreach (UnifiedTelemetryFrame f in BinaryDeltaReplayReader.EnumerateFrames(filePath))
                {
                    if (f == null) continue;
                    if (frameCount == 0)
                    {
                        firstMono = f.MonotonicMs;
                        if (!string.IsNullOrWhiteSpace(f.SessionId)) entry.SessionId = f.SessionId;
                        if (!string.IsNullOrWhiteSpace(f.TimestampUtc)) entry.RecordedUtc = f.TimestampUtc;
                    }
                    lastMono = f.MonotonicMs;
                    if (!string.IsNullOrWhiteSpace(f.TimestampUtc)) lastUtc = f.TimestampUtc;
                    frameCount++;
                    double relSec = Math.Max(0.0, (f.MonotonicMs - firstMono) / 1000.0);

                    if (f.SourceStatus != null && f.SourceStatus.OcrOk) ocrOkCount++;

                    string gm = (f.Game != null && f.Game.GameMode != null) ? f.Game.GameMode.ToUpperInvariant() : string.Empty;
                    if (gm.Contains("RACE") || gm.Contains("RACING") || gm.Contains("SCRAMBLE") || gm.Contains("TIME_TRIAL") || gm.Contains("MURRAY"))
                        sawRace = true;
                    else if (gm.Contains("GUNRUSH") || gm.Contains("GUNGAME") || gm.Contains("FPS") || gm.Contains("ELIMINATION") || gm.Contains("STARMARINE") || gm.Contains("LASTSTAND"))
                        sawFpsArena = true;
                    else if (gm.Contains("AC_") || gm.Contains("SWARM") || gm.Contains("BATTLE") || gm.Contains("FREEFLIGHT") || gm.Contains("DUEL") || gm.Contains("VANDUUL") || gm.Contains("PIRATE"))
                        sawArena = true;

                    double curSpd = (f.Movement != null && f.Movement.GrpcSpeedMps.HasValue) ? f.Movement.GrpcSpeedMps.Value
                        : ((f.Movement != null && f.Movement.OcrSpeedMps.HasValue) ? f.Movement.OcrSpeedMps.Value : -1.0);
                    if (curSpd >= 0.0 && curSpd <= 14.0) lowSpdCount++;
                    else if (curSpd >= 24.0 && curSpd <= 1500.0) flightSpdCount++;

                    // Sample lightweight positions for RACE lap estimation
                    if ((sawRace || fnLooksRace || frameCount <= 300) &&
                        f.Location != null && f.Location.WorldPosM != null &&
                        !string.Equals(f.Location.WorldFrame, "SOLAR_SYSTEM", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(f.Location.WorldFrame, "NONE", StringComparison.OrdinalIgnoreCase) &&
                        (relSec - lastRaceSampleSec) >= 0.20)
                    {
                        double spd = (f.Movement != null && f.Movement.GrpcSpeedMps.HasValue) ? f.Movement.GrpcSpeedMps.Value
                            : ((f.Movement != null && f.Movement.OcrSpeedMps.HasValue) ? f.Movement.OcrSpeedMps.Value : 0.0);
                        raceSamples.Add(new RaceSample { RelSec = relSec, X = f.Location.WorldPosM.X, Y = f.Location.WorldPosM.Y, Z = f.Location.WorldPosM.Z, Speed = spd });
                        lastRaceSampleSec = relSec;
                    }
                    else if (!sawRace && !fnLooksRace && frameCount == 301 && raceSamples.Count > 0)
                    {
                        raceSamples.Clear();
                        raceSamples.TrimExcess();
                    }

                    string loco = (f.Actor != null && f.Actor.Locomotion != null) ? f.Actor.Locomotion.ToUpperInvariant() : string.Empty;
                    bool isSeated = loco.Contains("SEATED") || loco.Contains("PILOT") || loco.Contains("TURRET");
                    bool isEva = loco.Contains("EVA");
                    bool isOnFoot = loco.Contains("ON_FOOT");
                    bool isDeadLoco = loco.Contains("DEAD") || loco.Contains("DOWNED");
                    if (isSeated) sawSeated = true;
                    else if (isOnFoot || isEva) sawOnFoot = true;

                    // Location transitions (filter OCR garbage like INVALID LOCATION ID & detect AC FPS maps without gRPC)
                    string curLoc = f.Location != null && f.Location.CurrentLocation != null ? f.Location.CurrentLocation.Trim() : string.Empty;
                    string planet = f.Location != null && f.Location.Planet != null ? f.Location.Planet.Trim() : string.Empty;
                    if (!string.IsNullOrEmpty(curLoc) && IsInvalidOcrLocation(curLoc)) sawInvalidLoc = true;
                    if (LooksLikeAcFpsLocation(curLoc)) sawFpsArena = true;
                    if (!IsInvalidOcrLocation(planet)) sawPlanet = true;
                    string rawLoc = !IsInvalidOcrLocation(curLoc) ? curLoc : (!IsInvalidOcrLocation(planet) ? planet : string.Empty);
                    string loc = NormalizeLocationDisplayName(rawLoc);
                    if (!string.IsNullOrEmpty(loc))
                    {
                        if (string.IsNullOrEmpty(settledLoc)) { primaryLoc = loc; settledLoc = loc; }
                        else if (AreFuzzySameLocation(loc, settledLoc)) { pendingLoc = string.Empty; }
                        else if (!AreFuzzySameLocation(loc, pendingLoc)) { pendingLoc = loc; pendingLocSinceSec = relSec; }
                        else if ((relSec - pendingLocSinceSec) >= LocDebounceSec)
                        {
                            milestones.Add(new FlightLogEvent { RelSec = pendingLocSinceSec, Kind = "transition", Label = loc, Detail = "MILESTONE|loc|" + settledLoc + "|" + loc });
                            settledLoc = loc;
                            pendingLoc = string.Empty;
                        }
                    }

                    // ShipsUsed[] deduplicated + cleaned display name
                    string shipRaw = f.Vehicle != null ? (!string.IsNullOrWhiteSpace(f.Vehicle.ClassName) ? f.Vehicle.ClassName.Trim() : (f.Vehicle.Name ?? string.Empty).Trim()) : string.Empty;
                    string shipClean = CleanShipDisplayName(shipRaw);
                    if (!string.IsNullOrEmpty(shipRaw))
                    {
                        if (string.IsNullOrEmpty(primaryShipRaw)) primaryShipRaw = shipRaw;
                        if (!string.IsNullOrEmpty(shipClean) && shipsSeen.Add(shipClean))
                            entry.ShipsUsed.Add(shipClean);
                        if (!string.IsNullOrEmpty(shipClean) && !string.IsNullOrEmpty(lastShipClean) &&
                            !string.Equals(shipClean, lastShipClean, StringComparison.OrdinalIgnoreCase))
                        {
                            milestones.Add(new FlightLogEvent { RelSec = relSec, Kind = "transition", Label = shipClean, Detail = "MILESTONE|ship|" + lastShipClean + "|" + shipClean });
                        }
                        if (!string.IsNullOrEmpty(shipClean)) lastShipClean = shipClean;
                    }

                    // Locomotion category milestone (SEATED / ON_FOOT / EVA with anti-blip)
                    string locoCat = isSeated ? "SEATED" : (isEva ? "EVA" : (isOnFoot ? "ON_FOOT" : string.Empty));
                    if (!string.IsNullOrEmpty(locoCat))
                    {
                        if (string.IsNullOrEmpty(settledLocoCat)) settledLocoCat = locoCat;
                        else if (!string.Equals(locoCat, settledLocoCat, StringComparison.Ordinal))
                        {
                            if (!string.Equals(pendingLocoCat, locoCat, StringComparison.Ordinal))
                            {
                                pendingLocoCat = locoCat;
                                pendingLocoSinceSec = relSec;
                            }
                            else if ((relSec - pendingLocoSinceSec) >= LocoDebounceSec)
                            {
                                settledLocoCat = locoCat;
                                pendingLocoCat = string.Empty;
                                string tag = locoCat == "EVA" ? "eva" : (locoCat == "ON_FOOT" ? "on_foot" : "seated");
                                string lbl = locoCat == "EVA" ? "EVA" : (locoCat == "ON_FOOT" ? "On-foot" : (string.IsNullOrEmpty(shipClean) ? "Seated" : shipClean));
                                milestones.Add(new FlightLogEvent { RelSec = pendingLocoSinceSec, Kind = "transition", Label = lbl, Detail = "MILESTONE|" + tag + "|" + shipClean });
                            }
                        }
                        else { pendingLocoCat = string.Empty; }
                    }

                    // Quantum Travel milestone
                    string qtState = (f.Vehicle != null && f.Vehicle.QtState != null) ? f.Vehicle.QtState.ToUpperInvariant() : string.Empty;
                    bool nowQt = qtState.Contains("TRAVELING");
                    if (nowQt && !inQt)
                    {
                        string qtDest = (f.Vehicle != null && !string.IsNullOrWhiteSpace(f.Vehicle.QtDestination)) ? f.Vehicle.QtDestination.Trim() : string.Empty;
                        string lbl = string.IsNullOrEmpty(qtDest) ? "QT" : ("QT \u2192 " + qtDest);
                        milestones.Add(new FlightLogEvent { RelSec = relSec, Kind = "transition", Label = lbl, Detail = "MILESTONE|qt|" + qtDest });
                    }
                    inQt = nowQt;

                    // Takeoff / Landing milestone (IsLanded with 3 s anti-bounce)
                    if (isSeated && f.Movement != null && f.Movement.IsLanded.HasValue)
                    {
                        bool curLanded = f.Movement.IsLanded.Value;
                        if (!hasSettledLanded) { settledLanded = curLanded; hasSettledLanded = true; pendingLanded = null; }
                        else if (curLanded != settledLanded)
                        {
                            if (!pendingLanded.HasValue || pendingLanded.Value != curLanded)
                            {
                                pendingLanded = curLanded;
                                pendingLandedSinceSec = relSec;
                            }
                            else if ((relSec - pendingLandedSinceSec) >= LandedDebounceSec)
                            {
                                settledLanded = curLanded;
                                pendingLanded = null;
                                milestones.Add(new FlightLogEvent
                                {
                                    RelSec = pendingLandedSinceSec,
                                    Kind = "transition",
                                    Label = curLanded ? "Landing" : "Takeoff",
                                    Detail = curLanded ? "MILESTONE|landing" : "MILESTONE|takeoff"
                                });
                            }
                        }
                        else { pendingLanded = null; }
                    }
                    else if (!isSeated)
                    {
                        hasSettledLanded = false;
                        pendingLanded = null;
                    }

                    // Native events: Bookmarks + Deaths/Downed
                    if (f.Events != null && f.Events.Count > 0)
                    {
                        for (int eIdx = 0; eIdx < f.Events.Count; eIdx++)
                        {
                            string ev = f.Events[eIdx] ?? string.Empty;
                            if (ev.Length == 0) continue;
                            bool isUserBookmark = string.Equals(ev, "USER_BOOKMARK", StringComparison.OrdinalIgnoreCase);
                            bool isAutoBookmark = ev.StartsWith("AUTO_BOOKMARK:", StringComparison.OrdinalIgnoreCase);
                            if (isUserBookmark || isAutoBookmark)
                            {
                                string label = isUserBookmark ? "BOOKMARK" : TrimEventLabel(ev.Substring("AUTO_BOOKMARK:".Length));
                                if (string.IsNullOrEmpty(label)) label = "BOOKMARK";
                                if (!HasDuplicateBookmarkEvent(bookmarks, relSec, ev))
                                {
                                    bookmarks.Add(new FlightLogEvent { RelSec = relSec, Kind = "bookmark", Label = label, Detail = ev, IsManualBookmark = isUserBookmark });
                                }
                                continue;
                            }
                            if (ev.IndexOf("ACTOR_DEAD", StringComparison.OrdinalIgnoreCase) >= 0)
                                RecordDeathEvent(deaths, ref entry, ref lastDeathSec, relSec, "ACTOR_DEAD", ev);
                            else if (ev.IndexOf("ACTOR_DOWNED", StringComparison.OrdinalIgnoreCase) >= 0)
                                RecordDeathEvent(deaths, ref entry, ref lastDeathSec, relSec, "ACTOR_DOWNED", ev);
                        }
                    }

                    if (isDeadLoco && !wasDeadLoco && (relSec - lastDeathSec) >= DeathDebounceSec)
                    {
                        string lbl = loco.Contains("DEAD") ? "ACTOR_DEAD" : "ACTOR_DOWNED";
                        RecordDeathEvent(deaths, ref entry, ref lastDeathSec, relSec, lbl, loco);
                    }
                    wasDeadLoco = isDeadLoco;

                    // CombatEvents: bookmarks + true combat episodes (30s sliding window, zero PROXIMITY/RADAR_LOCK false positives)
                    if (f.CombatEvents != null && f.CombatEvents.Count > 0)
                    {
                        for (int c = 0; c < f.CombatEvents.Count; c++)
                        {
                            string ev = f.CombatEvents[c] ?? string.Empty;
                            if (ev.Length == 0) continue;
                            if (ev.IndexOf("BOOKMARK", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                if (!HasDuplicateBookmarkEvent(bookmarks, relSec, ev))
                                {
                                    bool isManual = !ev.StartsWith("AUTO_BOOKMARK:", StringComparison.OrdinalIgnoreCase);
                                    bookmarks.Add(new FlightLogEvent { RelSec = relSec, Kind = "bookmark", Label = TrimEventLabel(ev), Detail = ev, IsManualBookmark = isManual });
                                }
                                continue;
                            }
                            if (!IsTrueCombatToken(ev)) continue;

                            entry.HasCombat = true;
                            if (activeEp != null && (relSec - activeEp.EndSec) > CombatEpisodeWindowSec)
                            {
                                combatEpisodes.Add(activeEp.BuildEvent());
                                activeEp = null;
                            }
                            if (activeEp == null) activeEp = new CombatEpisodeBuilder { StartSec = relSec, EndSec = relSec };
                            activeEp.Absorb(ev, relSec);
                        }
                    }
                }
            }
            catch
            {
                return null;
            }
            if (frameCount == 0) return null;
            if (activeEp != null) combatEpisodes.Add(activeEp.BuildEvent());

            entry.FrameCount = frameCount;
            entry.DurationSec = Math.Max(0.0, (lastMono - firstMono) / 1000.0);
            entry.EndUtc = !string.IsNullOrEmpty(lastUtc) ? lastUtc : ComputeEndUtc(entry.RecordedUtc, entry.DurationSec);

            if (!sawRace && fnLooksRace) sawRace = true;
            // OCR-only Gunrush / Star Marine fallback: no gRPC GameMode, no planet, no ship, invalid/empty location and predominantly on-foot speeds
            bool ocrOnlyFpsSignature = !sawRace && !sawArena && !sawSeated && !sawPlanet &&
                                       entry.ShipsUsed.Count == 0 &&
                                       (sawInvalidLoc || string.IsNullOrEmpty(primaryLoc)) &&
                                       (lowSpdCount >= 10 && flightSpdCount * 8 < lowSpdCount);
            if (ocrOnlyFpsSignature) sawFpsArena = true;

            entry.Mode = sawRace ? "RACE" : (sawFpsArena ? "FPS" : (sawArena ? "AC" : ((sawOnFoot && !sawSeated) ? "FPS" : "PU")));
            entry.Location = primaryLoc;
            entry.ShipCode = primaryShipRaw;
            entry.OcrPct = Math.Round((ocrOkCount * 100.0) / Math.Max(1, frameCount), 1);
            string primaryShipClean = entry.ShipsUsed.Count > 0 ? entry.ShipsUsed[0] : CleanShipDisplayName(primaryShipRaw);
            entry.Title = BuildShortSessionTitle(entry.Mode, primaryLoc, primaryShipClean, Path.GetFileNameWithoutExtension(fi.Name));

            if (string.Equals(entry.Mode, "RACE", StringComparison.Ordinal) && raceSamples.Count >= 12)
            {
                EstimateRaceLaps(raceSamples, out int lapCount, out double? bestLapSec);
                entry.RaceLapCount = lapCount;
                entry.RaceBestLapSec = bestLapSec;
            }

            MergePrioritizedEvents(entry.Events, bookmarks, deaths, combatEpisodes, milestones);
            return entry;
        }

        private static void RecordDeathEvent(
            List<FlightLogEvent> deaths,
            ref FlightLogEntry entry,
            ref double lastDeathSec,
            double relSec,
            string label,
            string detail)
        {
            if (deaths.Count > 0 && (relSec - lastDeathSec) < DeathDebounceSec)
            {
                FlightLogEvent prev = deaths[deaths.Count - 1];
                if (string.Equals(prev.Label, "ACTOR_DOWNED", StringComparison.Ordinal) &&
                    string.Equals(label, "ACTOR_DEAD", StringComparison.Ordinal))
                {
                    prev.Label = "ACTOR_DEAD";
                    prev.Detail = detail;
                }
                return;
            }
            lastDeathSec = relSec;
            entry.DeathCount++;
            deaths.Add(new FlightLogEvent { RelSec = relSec, Kind = "death", Label = label, Detail = detail });
        }

        private static void MergePrioritizedEvents(
            List<FlightLogEvent> target,
            List<FlightLogEvent> bookmarks,
            List<FlightLogEvent> deaths,
            List<FlightLogEvent> combatEpisodes,
            List<FlightLogEvent> milestones)
        {
            target.Clear();
            // Priority 1: manual bookmarks, deaths, combat episodes, auto bookmarks (never starved by noisy transitions)
            AddCapped(target, bookmarks, MaxEventsPerEntry);
            AddCapped(target, deaths, MaxEventsPerEntry);
            AddCapped(target, combatEpisodes, MaxEventsPerEntry);

            int rem = MaxEventsPerEntry - target.Count;
            if (rem > 0 && milestones.Count > 0)
            {
                if (milestones.Count <= rem)
                {
                    target.AddRange(milestones);
                }
                else
                {
                    // Evenly sample milestones to preserve full timeline coverage
                    double step = (double)milestones.Count / rem;
                    for (int i = 0; i < rem; i++)
                    {
                        int idx = Math.Min(milestones.Count - 1, (int)Math.Floor(i * step));
                        target.Add(milestones[idx]);
                    }
                }
            }
            target.Sort((a, b) => a.RelSec.CompareTo(b.RelSec));
        }

        private static void AddCapped(List<FlightLogEvent> dst, List<FlightLogEvent> src, int maxTotal)
        {
            for (int i = 0; i < src.Count && dst.Count < maxTotal; i++) dst.Add(src[i]);
        }

        private static void EstimateRaceLaps(List<RaceSample> pts, out int lapCount, out double? bestLapSec)
        {
            lapCount = 0;
            bestLapSec = null;
            if (pts == null || pts.Count < 12) return;

            // Filter out initial SolarSystem/Root spawn frames (|p| > 1e7 m) before PlanetFixed lock
            List<RaceSample> localPts = new List<RaceSample>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                RaceSample p = pts[i];
                double rSq = p.X * p.X + p.Y * p.Y + p.Z * p.Z;
                if (double.IsNaN(rSq) || double.IsInfinity(rSq) || rSq > 1e14) continue;
                localPts.Add(p);
            }
            if (localPts.Count < 12) return;
            pts = localPts;

            // Find gate at first moving point (speed >= 15 m/s)
            int gateIdx = -1;
            for (int i = 0; i < pts.Count - 3; i++)
            {
                double spd = pts[i].Speed;
                if (spd < 0.1)
                {
                    double dt = pts[i + 1].RelSec - pts[i].RelSec;
                    if (dt > 0.05 && dt < 2.0) spd = Dist3(pts[i], pts[i + 1]) / dt;
                }
                if (spd >= 15.0 && spd < 2000.0) { gateIdx = i; break; }
            }
            if (gateIdx < 0 || gateIdx >= pts.Count - 6) return;

            int nextIdx = Math.Min(pts.Count - 1, gateIdx + 2);
            double tx = pts[nextIdx].X - pts[gateIdx].X;
            double ty = pts[nextIdx].Y - pts[gateIdx].Y;
            double tz = pts[nextIdx].Z - pts[gateIdx].Z;
            double tLen = Math.Sqrt(tx * tx + ty * ty + tz * tz);
            if (tLen < 1.0) return;
            tx /= tLen; ty /= tLen; tz /= tLen;

            RaceSample g = pts[gateIdx];
            double lastCrossT = g.RelSec;
            double cumDist = 0.0;
            bool breakInLap = false;
            double prevDot = 0.0;
            double minLap = double.MaxValue;

            for (int i = gateIdx + 1; i < pts.Count; i++)
            {
                double segD = Dist3(pts[i - 1], pts[i]);
                double segDt = pts[i].RelSec - pts[i - 1].RelSec;
                if (segD > 500.0 || segDt > 5.0)
                {
                    breakInLap = true;
                    prevDot = (pts[i].X - g.X) * tx + (pts[i].Y - g.Y) * ty + (pts[i].Z - g.Z) * tz;
                    continue;
                }
                cumDist += segD;

                double dx = pts[i].X - g.X, dy = pts[i].Y - g.Y, dz = pts[i].Z - g.Z;
                double dot = dx * tx + dy * ty + dz * tz;
                double dGate = Math.Sqrt(dx * dx + dy * dy + dz * dz);

                if (!breakInLap && cumDist >= 400.0 && (pts[i].RelSec - lastCrossT) >= 12.0 &&
                    prevDot < 0.0 && dot >= 0.0 && dGate <= 160.0)
                {
                    double denom = dot - prevDot;
                    double frac = denom > 1e-4 ? Math.Max(0.0, Math.Min(1.0, -prevDot / denom)) : 0.5;
                    double tCross = pts[i - 1].RelSec + frac * segDt;
                    double lapDur = tCross - lastCrossT;
                    if (lapDur >= 10.0)
                    {
                        lapCount++;
                        if (lapDur < minLap) minLap = lapDur;
                        lastCrossT = tCross;
                        cumDist = 0.0;
                    }
                }
                else if (breakInLap && dGate <= 160.0 && prevDot < 0.0 && dot >= 0.0)
                {
                    // Re-sync lap start cleanly after a respawn/reset
                    lastCrossT = pts[i].RelSec;
                    cumDist = 0.0;
                    breakInLap = false;
                }
                prevDot = dot;
            }
            if (lapCount > 0 && minLap < double.MaxValue) bestLapSec = Math.Round(minLap, 2);
        }

        private static double Dist3(RaceSample a, RaceSample b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static string ComputeEndUtc(string startUtc, double durationSec)
        {
            if (DateTime.TryParse(startUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime dt))
                return dt.AddSeconds(Math.Max(0.0, durationSec)).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            return startUtc ?? string.Empty;
        }

        private static int ParseTrailingCount(string ev, int def)
        {
            int colon = ev.IndexOf(':');
            if (colon >= 0 && colon + 1 < ev.Length && int.TryParse(ev.Substring(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0)
                return n;
            return def;
        }

        private static string FormatCompactDuration(int sec)
        {
            if (sec >= 60) return string.Format(CultureInfo.InvariantCulture, "{0}m{1:00}", sec / 60, sec % 60);
            return string.Format(CultureInfo.InvariantCulture, "{0}s", sec);
        }

        private static bool HasDuplicateBookmarkEvent(List<FlightLogEvent> events, double relSec, string detail)
        {
            for (int i = events.Count - 1; i >= 0; i--)
            {
                FlightLogEvent existing = events[i];
                if (existing != null &&
                    string.Equals(existing.Kind, "bookmark", StringComparison.Ordinal) &&
                    Math.Abs(existing.RelSec - relSec) < 0.001 &&
                    string.Equals(existing.Detail, detail, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string TrimEventLabel(string ev)
        {
            int idx = ev.IndexOf(':');
            string s = idx > 0 ? ev.Substring(0, idx) : ev;
            return s.Length > 24 ? s.Substring(0, 24) : s;
        }
    }
}

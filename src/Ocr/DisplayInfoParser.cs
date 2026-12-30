using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Apsil.Agent.Common;

namespace Apsil.Agent.Ocr
{
    public enum CoordinateFrameKind
    {
        None = 0,
        ShipLocal = 1,
        PlanetFixed = 2,
        PlanetCoarse = 3,
        SolarSystem = 4,
        Root = 5
    }

    public sealed class RawZoneObservation
    {
        public string ZoneName { get; set; }
        public string UnitX { get; set; }
        public string UnitY { get; set; }
        public string UnitZ { get; set; }
        public bool IsKm { get; set; }
        public Vec3 PosM { get; set; }
        public string RawLine { get; set; }
    }

    public sealed class DisplayInfoSnapshot
    {
        public string ClientName { get; set; }
        public string ClientId { get; set; }
        public string UniverseTimeRaw { get; set; }

        public Vec3 CamDir { get; set; }
        public double? FovDeg { get; set; }
        public double? Focal { get; set; }
        public double? FStop { get; set; }

        public string ShipZone { get; set; }
        public Vec3 ShipLocalPosM { get; set; }
        public string LocalContainerZone { get; set; }
        public Vec3 LocalContainerPosM { get; set; }

        public string WorldFrame { get; set; }
        public CoordinateFrameKind WorldFrameKind { get; set; }
        public Vec3 WorldPosM { get; set; }
        public Vec3 PlanetCoarsePosM { get; set; }
        public Vec3 SolarPosM { get; set; }
        public List<RawZoneObservation> AllZones { get; set; }

        public string CurrentLocation { get; set; }
        public string Planet { get; set; }
        public string PlanetStatus { get; set; }

        public double? RadiusM { get; set; }
        public double? ElevationUnderCamM { get; set; }
        public double? AltitudeM { get; set; }
        public double? AglM { get; set; }

        public double OcrLatencyMs { get; set; }
        public double Confidence { get; set; }
        public double? PosCtcConf { get; set; }
        public double? CamDirCtcConf { get; set; }
        public bool IsDuplicatePixelFrame { get; set; }
        public List<string> RawLines { get; set; }

        public DisplayInfoSnapshot()
        {
            WorldFrame = "NONE";
            WorldFrameKind = CoordinateFrameKind.None;
            AllZones = new List<RawZoneObservation>(4);
            RawLines = new List<string>();
        }

        public DisplayInfoSnapshot CloneSnapshot(bool markAsDuplicate)
        {
            DisplayInfoSnapshot copy = new DisplayInfoSnapshot();
            copy.ClientName = ClientName;
            copy.ClientId = ClientId;
            copy.UniverseTimeRaw = UniverseTimeRaw;
            copy.CamDir = CamDir != null ? CamDir.Clone() : null;
            copy.FovDeg = FovDeg;
            copy.Focal = Focal;
            copy.FStop = FStop;
            copy.ShipZone = ShipZone;
            copy.ShipLocalPosM = ShipLocalPosM != null ? ShipLocalPosM.Clone() : null;
            copy.LocalContainerZone = LocalContainerZone;
            copy.LocalContainerPosM = LocalContainerPosM != null ? LocalContainerPosM.Clone() : null;
            copy.WorldFrame = WorldFrame;
            copy.WorldFrameKind = WorldFrameKind;
            copy.WorldPosM = WorldPosM != null ? WorldPosM.Clone() : null;
            copy.PlanetCoarsePosM = PlanetCoarsePosM != null ? PlanetCoarsePosM.Clone() : null;
            copy.SolarPosM = SolarPosM != null ? SolarPosM.Clone() : null;
            if (AllZones != null)
            {
                for (int i = 0; i < AllZones.Count; i++)
                {
                    RawZoneObservation z = AllZones[i];
                    if (z == null) continue;
                    copy.AllZones.Add(new RawZoneObservation
                    {
                        ZoneName = z.ZoneName,
                        UnitX = z.UnitX,
                        UnitY = z.UnitY,
                        UnitZ = z.UnitZ,
                        IsKm = z.IsKm,
                        PosM = z.PosM != null ? z.PosM.Clone() : null,
                        RawLine = z.RawLine
                    });
                }
            }
            copy.CurrentLocation = CurrentLocation;
            copy.Planet = Planet;
            copy.PlanetStatus = PlanetStatus;
            copy.RadiusM = RadiusM;
            copy.ElevationUnderCamM = ElevationUnderCamM;
            copy.AltitudeM = AltitudeM;
            copy.AglM = AglM;
            copy.OcrLatencyMs = OcrLatencyMs;
            copy.Confidence = Confidence;
            copy.PosCtcConf = PosCtcConf;
            copy.CamDirCtcConf = CamDirCtcConf;
            copy.IsDuplicatePixelFrame = markAsDuplicate;
            if (RawLines != null && RawLines.Count > 0)
            {
                copy.RawLines.AddRange(RawLines);
            }
            return copy;
        }

        public bool HasUsableData
        {
            get
            {
                return WorldPosM != null ||
                       ShipLocalPosM != null ||
                       CamDir != null ||
                       !string.IsNullOrEmpty(ClientName) ||
                       !string.IsNullOrEmpty(Planet) ||
                       !string.IsNullOrEmpty(CurrentLocation);
            }
        }
    }

    public sealed class DisplayInfoParseContext
    {
        public Vec3 ExpectedCamDir { get; set; }
        public Vec3 ExpectedWorldPosM { get; set; }
        public double MaxWorldStepM { get; set; }
        public bool IsSeatedInGrpcVehicle { get; set; }
    }

    public static class DisplayInfoParser
    {
        private const string NumPattern = @"(?:[-\u2013\u2014\u2212]\s*)?[\dOo]+(?:\s*[.,]\s*[\dOo]+)?";
        private const string ZoneNumPattern = @"(?:[-\u2013\u2014\u2212zZ]\s*)?[\dOoIl]+(?:\s*[.,]\s*[\dOoIl]+)?";
        private const string DecimalNumPattern = @"(?:[-\u2013\u2014\u2212]\s*)?[\dOo]+\s*[.,]\s*[\dOo]+";
        private const string UnsignedNumPattern = @"[\dOo]+(?:\s*[.,]\s*[\dOo]+)?";
        private const string CoordSep = @"(?:\s+|(?=[-\u2013\u2014\u2212]))";
        private const string ZoneCoordSep = @"(?:[\s_]+|(?=[-\u2013\u2014\u2212]))";
        private const string CamAnglePattern = @"(?:[-\u2013\u2014\u2212]\s*)?[\dOoIl|]+(?:\s*[.,]\s*[\dOoIl|]+)?";
        private const string CamAngleSep = @"(?:[\s_]+|(?=[-\u2013\u2014\u2212]))";

        private static readonly Regex ClientRegex = new Regex(
            @"Client\s*:\s*(?<player>\S+)(?:\s+(?:Id|ld|1d)\s*:\s*(?<id>[\dOo]+))?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex IdOnlyRegex = new Regex(
            @"(?:^|\s)(?:Id|ld|1d)\s*:\s*(?<id>[\dOo]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CamDirRegex = new Regex(
            @"(?<![oO])C\s*a(?:m|rn|nn|n)\s*[D0O]?\s*[i1l]?\s*[rm]?\s*[:.;,_]?[\s_]*(?<x>" + CamAnglePattern + @")" + CamAngleSep + @"(?<y>" + CamAnglePattern + @")" + CamAngleSep + @"(?<z>" + CamAnglePattern + @")(?:[\s_]*[F7C][O0D][UV][I1s5]?\s*[:.;,_]?\s*(?<fov>" + UnsignedNumPattern + @"))?(?:[\s_]*Focal\s*[:.;,_]?\s*(?<focal>" + UnsignedNumPattern + @"))?(?:[\s_]*[F7][S5]t[O0o]p\s*[:.;,_]?\s*(?<fstop>" + UnsignedNumPattern + @"))?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex FovAnchoredCamDirRegex = new Regex(
            @"(?:^|(?<=[A-Za-z])(?=[-\u2013\u2014\u2212])|(?<=[^A-Za-z0-9-\u2013\u2014\u2212]))(?<x>" + CamAnglePattern + @")" + CamAngleSep + @"(?<y>" + CamAnglePattern + @")" + CamAngleSep + @"(?<z>" + CamAnglePattern + @")[\s_]*[F7C][O0D][UV][I1s5]?\s*[:.;,_]?\s*(?<fov>" + UnsignedNumPattern + @")(?:[\s_]*Focal\s*[:.;,_]?\s*(?<focal>" + UnsignedNumPattern + @"))?(?:[\s_]*[F7][S5]t[O0o]p\s*[:.;,_]?\s*(?<fstop>" + UnsignedNumPattern + @"))?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex GluedTwoTokenCamDirRegex = new Regex(
            @"(?<![oO])C\s*a(?:m|rn|nn|n)\s*[D0O]?\s*[i1l]?\s*[rm]?\s*[:.;,_]?[\s_]*(?<a>[-\u2013\u2014\u2212]?\d+)[\s_]+(?<b>[-\u2013\u2014\u2212]?\d+)[\s_]*[F7C][O0D][UV][I1s5]?\s*[:.;,_]?\s*(?<fov>" + UnsignedNumPattern + @")?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex GluedZeroRollCamDirRegex = new Regex(
            @"(?<![oO])C\s*a(?:m|rn|nn|n)\s*[D0O]?\s*[i1l]?\s*[rm]?\s*[:.;,_]?[\s_]*(?<a>[-\u2013\u2014\u2212]?\d{2,3})(?<b>[-\u2013\u2014\u2212]\d{1,3})[\s_]*[F7C][O0D][UV][I1s5]?\s*[:.;,_]?\s*(?<fov>" + UnsignedNumPattern + @")?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CamDirHeaderOnlyRegex = new Regex(
            @"(?<![oO])C\s*a(?:m|rn|nn|n)\s*[D0O]?\s*[i1l]?\s*[rm]?\s*[:.;,_]?[\s_]*(?<rest>.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CamDirTailTagRegex = new Regex(
            @"(?:[F7C][O0D][UV]|[F7]ocal|[F7][S5]t[o0]p)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RaceBarMinusCRegex = new Regex(
            @"C(?=\d)",
            RegexOptions.Compiled);

        private static readonly Regex FovOnlyRegex = new Regex(
            @"[F7C][O0D][UV][I1s5]?\s*[:.;,_]?\s*(?<fov>" + UnsignedNumPattern + @")",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex ZonePosRegex = new Regex(
            @"Zone\s*[:.]{0,2}\s*(?<zone>.+?)\s*Pos\s*[:.]{0,2}\s*(?<x>" + ZoneNumPattern + @")\s*(?<ux>km|krn|k\s*m|m)" + ZoneCoordSep + @"(?<y>" + ZoneNumPattern + @")\s*(?<uy>km|krn|k\s*m|m)" + ZoneCoordSep + @"(?<z>" + ZoneNumPattern + @")\s*(?<uz>km|krn|k\s*m|m)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex ShipPrefixGuardRegex = new Regex(
            @"^(?:an{1,2}v[l1i]|anwv[l1i]|aeg[s56]|ae[0o][s5]|ae[gf][0o][s5]|drak|orig|misc|rsi|crus|cnou|espr|banu|gatac|miri|argo|tumb|vncl|xian|krig|aopoa|grin|glsn|cutlass|pisces|gladius|[0o6cg]l[a4]d[i1l]u[s5]|arrow|hornet|h[o0][rtfn]{1,3}et|marauder|vanguard|f7[ac])[\s_-]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex NonShipContainerRegex = new Regex(
            @"han[09qgu]ar|hangar|ran[s5]itcarr|transit|station|rs[\s_]*[1i]nt|r5[\s_]*int|\bhab[\s_]|layout[\s_]|largerfront|trgerffont|elevator|concourse|lobby|outpost|bunker|asteroidcluster|social_|rr_jp_|rest[\s_]nyx|landingzone|segment[\s_]*(?:s[o0]c[1il]al|social)|[dou0]r[1li][cd]t|h[a4]n?[bp0o][s5]|[s5][ti1l]mn[t]?|r[a4][s5]t[a4]r|[0o]ccu[\s_]|blood[s5][nh][0o]t|[s5]ettl[e3]m|d[i1l][s5]tc[e3]nt|c[a4]v[e3][\s_]|ugf[\s_]|f[a4]c[i1l]l[i1l]ty|d[e3]p[0o]t[\s_]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex NonShipSpaceEntityIdRegex = new Regex(
            @"\s+\d{10,}\b",
            RegexOptions.Compiled);

        private static readonly Regex RootZoneRegex = new Regex(
            @"^(?:[^A-Za-z0-9]*)?(?:[A-Za-z0-9]?[RPKFB]|-)[o0cGD][o0cGdp][tIl1](?:[^A-Za-z0-9]*)?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex SolarSystemZoneRegex = new Regex(
            @"(?:^|[\s_])(?:[S5][op0]{1,2}[1li]?[a4]r|[S5]p[1li][a4]r)[\s_]*[S5i1l]?[yv1i][s5]t[e3]m",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CorruptShortZoneRegex = new Regex(
            @"^[A-Za-z0-9]\.[A-Za-z0-9]{2,5}$",
            RegexOptions.Compiled);

        private static readonly Regex InvalidLocationRegex = new Regex(
            @"^(?:i?n?[yv]?val[i1l0][do0u]|wal[i1l]d|nval[i1l])|^(?:location[\s._-]*[iyh][do0])$|i?n[yv]?val[i1l0][do0u]?[\s._-]*[l1i0][o0]ca",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CamPosHeaderRegex = new Regex(
            @"^(?<hdr>.*?Ca[mnrN]{1,3}P[o0]s[\s_-]+Plan[e3a-z]{1,3}[\s_-]+Z[o0]ne\s*[:.]?)(?<payload>.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CamPosPlanetZoneRegex = new Regex(
            @"Ca[mnrN]{1,3}P[o0]s[\s_-]+Plan[e3a-z]{1,3}[\s_-]+Z[o0]ne\s*[:.]?\s*(?:[^\w\r\n-]{1,6}\s+)?(?<x>" + DecimalNumPattern + @")" + ZoneCoordSep + @"(?<y>" + DecimalNumPattern + @")" + ZoneCoordSep + @"(?<z>" + DecimalNumPattern + @")(?:\s*[^\w\r\n-]+)?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex GluedSixDecimalRegex = new Regex(
            @"(\d+\.\d{6})[._]?(-?\d+\.\d{6})",
            RegexOptions.Compiled);

        private static readonly Regex SpaceAfterDotRegex = new Regex(
            @"(\d)\.\s+(\d)",
            RegexOptions.Compiled);

        private static readonly Regex DecimalAsSpaceRegex = new Regex(
            @"(?<=^|\s)(-?\d{1,7})\s+(\d{6})(?=\s|$)",
            RegexOptions.Compiled);

        private static readonly Regex FractionalTailRegex = new Regex(
            @"\.([0-9A-Za-z|]{6})(?=\s|$|[._])",
            RegexOptions.Compiled);

        private static readonly Regex PlanetStatusRegex = new Regex(
            @"Planet\s*[:.]\s*(?<planet>[^(\r\n]+?)(?:\s*\((?<status>[^)]+)\)|\s*$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex LeadingZoneNoiseRegex = new Regex(
            @"^(?:[Il1|\u2022\u00B7:;,'""`-]\s+)+",
            RegexOptions.Compiled);

        private static readonly Regex WhitespaceRunRegex = new Regex(
            @"\s+",
            RegexOptions.Compiled);

        private static readonly Regex PlanetMetricsRegex = new Regex(
            @"Radius\s*[:.]?\s*(?<radius>" + UnsignedNumPattern + @")(?:[\s.]+ElevationUnderCam\s*[:.]?\s*(?<elevation>" + NumPattern + @"))?(?:[\s.]+Altitude\s*[:.]?\s*(?<altitude>" + NumPattern + @"))?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex ElevationOnlyRegex = new Regex(
            @"ElevationUnderCam\s*[:.]?\s*(?<elevation>" + NumPattern + @")",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex AltitudeOnlyRegex = new Regex(
            @"Altitude\s*[:.]?\s*(?<altitude>" + NumPattern + @")",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex UniverseTimeRegex = new Regex(
            @"UniverseTime\s*[:.]\s*(?<ut>.+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CurrentLocationRegex = new Regex(
            @"Current\s+p[l1i][aeo][yv][e3]r\s+[l1i][o0]cat[i1l][o0]n\s*[:.]\s*(?<loc>.+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static DisplayInfoSnapshot ParseLines(IList<string> lines)
        {
            return ParseLines(lines, null);
        }

        public static DisplayInfoSnapshot ParseLines(IList<string> lines, DisplayInfoParseContext prior)
        {
            DisplayInfoSnapshot snap = new DisplayInfoSnapshot();
            if (lines == null || lines.Count == 0)
            {
                return snap;
            }

            Vec3 planetFixedPos = null;
            Vec3 planetCoarsePos = null;
            Vec3 solarSystemPos = null;
            Vec3 rootPos = null;

            for (int i = 0; i < lines.Count; i++)
            {
                string raw = lines[i];
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string line = raw.Trim();
                snap.RawLines.Add(line);

                Match m = (line.IndexOf("Client", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? ClientRegex.Match(line)
                    : Match.Empty;
                if (m.Success)
                {
                    string player = m.Groups["player"].Value.Trim();
                    if (!string.IsNullOrEmpty(player)) snap.ClientName = player;
                    if (m.Groups["id"].Success)
                    {
                        string id = NormalizeNumericToken(m.Groups["id"].Value);
                        if (!string.IsNullOrEmpty(id) && id.Length >= 6) snap.ClientId = id;
                    }
                }
                else if (string.IsNullOrEmpty(snap.ClientId))
                {
                    Match idm = IdOnlyRegex.Match(line);
                    if (idm.Success)
                    {
                        string id = NormalizeNumericToken(idm.Groups["id"].Value);
                        if (!string.IsNullOrEmpty(id) && id.Length >= 6) snap.ClientId = id;
                    }
                }

                Match cm = CamDirRegex.Match(line);
                if (!cm.Success && line.IndexOf("FOV", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cm = FovAnchoredCamDirRegex.Match(line);
                }
                if (cm.Success)
                {
                    double x, y, z;
                    if (TryParseCamAngle(cm.Groups["x"].Value, out x) &&
                        TryParseCamAngle(cm.Groups["y"].Value, out y) &&
                        TryParseCamAngle(cm.Groups["z"].Value, out z))
                    {
                        if (Math.Abs(x) <= 360.0 && Math.Abs(y) <= 360.0 && Math.Abs(z) <= 360.0)
                        {
                            snap.CamDir = new Vec3(x, y, z);
                        }
                    }
                    double fov, focal, fstop;
                    if (cm.Groups["fov"].Success && TryParseNumber(cm.Groups["fov"].Value, out fov) &&
                        fov >= 10.0 && fov <= 179.0)
                    {
                        snap.FovDeg = fov;
                    }
                    if (cm.Groups["focal"].Success && TryParseNumber(cm.Groups["focal"].Value, out focal))
                    {
                        snap.Focal = focal;
                    }
                    if (cm.Groups["fstop"].Success && TryParseNumber(cm.Groups["fstop"].Value, out fstop))
                    {
                        snap.FStop = fstop;
                    }
                }
                else
                {
                    if (line.IndexOf("Cam", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.IndexOf("Carn", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Vec3 gluedCamDir = null;
                        double? gluedFov = null;
                        if (line.IndexOf("F", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            TryParseGluedCamDir(line, prior != null ? prior.ExpectedCamDir : null, out gluedCamDir, out gluedFov))
                        {
                            snap.CamDir = gluedCamDir;
                            if (gluedFov.HasValue && !snap.FovDeg.HasValue)
                            {
                                snap.FovDeg = gluedFov;
                            }
                        }
                        else if (TryParseCamDirHeaderFallback(line, prior != null ? prior.ExpectedCamDir : null, out gluedCamDir))
                        {
                            snap.CamDir = gluedCamDir;
                        }
                    }
                    if (!snap.FovDeg.HasValue)
                    {
                        Match fm = FovOnlyRegex.Match(line);
                        double fov;
                        if (fm.Success && TryParseNumber(fm.Groups["fov"].Value, out fov) &&
                            fov >= 10.0 && fov <= 179.0)
                        {
                            snap.FovDeg = fov;
                        }
                    }
                }

                Match zp = ZonePosRegex.Match(line);
                if (zp.Success)
                {
                    string zoneRaw = zp.Groups["zone"].Value.Trim();
                    string zoneNorm = NormalizeZoneName(zoneRaw);
                    double x, y, z;
                    if (TryParseZoneNumber(zp.Groups["x"].Value, out x) &&
                        TryParseZoneNumber(zp.Groups["y"].Value, out y) &&
                        TryParseZoneNumber(zp.Groups["z"].Value, out z))
                    {
                        string ux = NormalizeDistanceUnit(zp.Groups["ux"].Value);
                        string uy = NormalizeDistanceUnit(zp.Groups["uy"].Value);
                        string uz = NormalizeDistanceUnit(zp.Groups["uz"].Value);

                        bool isKm = (ux == "km" || uy == "km" || uz == "km");
                        double obsXm = ux == "km" ? x * 1000.0 : x;
                        double obsYm = uy == "km" ? y * 1000.0 : y;
                        double obsZm = uz == "km" ? z * 1000.0 : z;
                        RawZoneObservation obs = new RawZoneObservation();
                        obs.ZoneName = TrimEdgeNoise(zoneNorm, new char[] { ':', '\u2022', '.', ' ', '\t' });
                        obs.ZoneName = LeadingZoneNoiseRegex.Replace(obs.ZoneName, string.Empty).Trim();
                        obs.UnitX = ux;
                        obs.UnitY = uy;
                        obs.UnitZ = uz;
                        obs.IsKm = isKm;
                        obs.PosM = new Vec3(obsXm, obsYm, obsZm);
                        obs.RawLine = line;
                        snap.AllZones.Add(obs);

                        if (!isKm)
                        {
                            if (IsRootZone(zoneNorm))
                            {
                                rootPos = new Vec3(x, y, z);
                            }
                            else if (IsSolarSystemZone(zoneNorm, null))
                            {
                                solarSystemPos = new Vec3(x, y, z);
                            }
                            else
                            {
                                // Meters scale: distinguish ship-local grid vs non-ship local container (hangar, elevator, station)
                                string cleanLocalZone = TrimEdgeNoise(zoneNorm, new char[] { ':', '\u2022', '.', ' ', '\t' });
                                cleanLocalZone = LeadingZoneNoiseRegex.Replace(cleanLocalZone, string.Empty).Trim();
                                bool hasCleanName = CountAlphaNum(cleanLocalZone) >= 3;
                                if (hasCleanName && IsNonShipLocalContainer(cleanLocalZone, prior != null && prior.IsSeatedInGrpcVehicle))
                                {
                                    if (snap.LocalContainerZone == null)
                                    {
                                        snap.LocalContainerZone = cleanLocalZone;
                                        snap.LocalContainerPosM = new Vec3(x, y, z);
                                    }
                                }
                                else if (snap.ShipLocalPosM == null)
                                {
                                    bool acceptShipZone = hasCleanName && !CorruptShortZoneRegex.IsMatch(cleanLocalZone);
                                    snap.ShipZone = acceptShipZone ? cleanLocalZone : null;
                                    snap.ShipLocalPosM = new Vec3(x, y, z);
                                }
                            }
                        }
                        else
                        {
                            double xm = ux == "km" ? x * 1000.0 : x;
                            double ym = uy == "km" ? y * 1000.0 : y;
                            double zm = uz == "km" ? z * 1000.0 : z;
                            Vec3 posM = new Vec3(xm, ym, zm);

                            if (IsRootZone(zoneNorm))
                            {
                                rootPos = posM;
                            }
                            else if (IsSolarSystemZone(zoneNorm, posM))
                            {
                                solarSystemPos = posM;
                            }
                            else
                            {
                                planetCoarsePos = posM;
                            }
                        }
                    }
                }

                string cpLine = (line.IndexOf("CamPos", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 (line.IndexOf("Zone", StringComparison.OrdinalIgnoreCase) >= 0 && line.IndexOf("Pos", StringComparison.OrdinalIgnoreCase) >= 0))
                    ? NormalizeCamPosLine(line)
                    : line;
                Match cp = CamPosPlanetZoneRegex.Match(cpLine);
                if (cp.Success)
                {
                    double x, y, z;
                    if (TryParseNumber(cp.Groups["x"].Value, out x) &&
                        TryParseNumber(cp.Groups["y"].Value, out y) &&
                        TryParseNumber(cp.Groups["z"].Value, out z))
                    {
                        planetFixedPos = new Vec3(x, y, z);
                    }
                }

                Match pm = (line.IndexOf("Planet", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? PlanetStatusRegex.Match(line)
                    : Match.Empty;
                if (pm.Success)
                {
                    string planet = TrimEdgeNoise(pm.Groups["planet"].Value, new char[] { '.', ',', ';', ':', ' ', '\t' });
                    if (!string.IsNullOrEmpty(planet))
                    {
                        planet = WhitespaceRunRegex.Replace(planet, "_");
                        if (CountAlphaNum(planet) >= 2) snap.Planet = planet;
                    }
                    if (pm.Groups["status"].Success)
                    {
                        string st = pm.Groups["status"].Value.Trim();
                        if (!string.IsNullOrEmpty(st)) snap.PlanetStatus = st;
                    }
                }

                Match met = (line.IndexOf("Radius", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? PlanetMetricsRegex.Match(line)
                    : Match.Empty;
                if (met.Success)
                {
                    double r, el, alt;
                    if (TryParseNumber(met.Groups["radius"].Value, out r))
                    {
                        snap.RadiusM = r;
                    }
                    if (met.Groups["elevation"].Success && TryParseNumber(met.Groups["elevation"].Value, out el))
                    {
                        snap.ElevationUnderCamM = el;
                    }
                    if (met.Groups["altitude"].Success && TryParseNumber(met.Groups["altitude"].Value, out alt))
                    {
                        snap.AltitudeM = alt;
                    }
                }
                else
                {
                    if (!snap.ElevationUnderCamM.HasValue)
                    {
                        Match em = ElevationOnlyRegex.Match(line);
                        double el;
                        if (em.Success && TryParseNumber(em.Groups["elevation"].Value, out el))
                        {
                            snap.ElevationUnderCamM = el;
                        }
                    }
                    if (!snap.AltitudeM.HasValue)
                    {
                        Match am = AltitudeOnlyRegex.Match(line);
                        double alt;
                        if (am.Success && TryParseNumber(am.Groups["altitude"].Value, out alt))
                        {
                            snap.AltitudeM = alt;
                        }
                    }
                }

                Match ut = (line.IndexOf("UniverseTime", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? UniverseTimeRegex.Match(line)
                    : Match.Empty;
                if (ut.Success)
                {
                    string val = ut.Groups["ut"].Value.Trim();
                    if (!string.IsNullOrEmpty(val)) snap.UniverseTimeRaw = val;
                }

                Match cl = (line.IndexOf("Current", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? CurrentLocationRegex.Match(line)
                    : Match.Empty;
                if (cl.Success)
                {
                    string val = TrimEdgeNoise(cl.Groups["loc"].Value, new char[] { '\u2022', '.', '-', '_', ' ', '\t' });
                    if (!string.IsNullOrEmpty(val) &&
                        val.IndexOf("INVALID LOCATION", StringComparison.OrdinalIgnoreCase) < 0 &&
                        !InvalidLocationRegex.IsMatch(val))
                    {
                        snap.CurrentLocation = val;
                    }
                    else
                    {
                        snap.CurrentLocation = null;
                    }
                }
            }

            if (snap.AltitudeM.HasValue && snap.ElevationUnderCamM.HasValue)
            {
                snap.AglM = snap.AltitudeM.Value - snap.ElevationUnderCamM.Value;
            }

            // 3-way same-frame zone consensus: repair an isolated single-axis digit glitch (>500m) when the other two zones agree (<=5m)
            ApplyThreeWayZoneConsensus(ref planetCoarsePos, ref solarSystemPos, ref rootPos);

            if (planetCoarsePos != null)
            {
                snap.PlanetCoarsePosM = planetCoarsePos;
            }

            // Phantom distant planet guard (e.g. Levski asteroid station or QT/Jump Point printing solar coords in CamPos)
            if (planetFixedPos != null && IsPhantomDistantPlanet(planetFixedPos, snap.AltitudeM, snap.RadiusM))
            {
                if (solarSystemPos == null && rootPos == null)
                {
                    double mag = Math.Sqrt(
                        planetFixedPos.X * planetFixedPos.X +
                        planetFixedPos.Y * planetFixedPos.Y +
                        planetFixedPos.Z * planetFixedPos.Z);
                    if (mag > 15000000.0 && mag <= 1e12)
                    {
                        solarSystemPos = planetFixedPos;
                    }
                }
                planetFixedPos = null;
            }

            // Note: CamPos (planetFixedPos) is intentionally kept pristine here; reconciliation vs Root/Solar/PlanetCoarse
            // happens temporally in PhysicsOutlierFilter so a glitched Root never overwrites a healthy CamPos.

            // Priority: PLANET_FIXED > PLANET_COARSE > SOLAR_SYSTEM > ROOT > NONE
            if (planetFixedPos != null)
            {
                snap.WorldFrame = "PLANET_FIXED";
                snap.WorldFrameKind = CoordinateFrameKind.PlanetFixed;
                snap.WorldPosM = planetFixedPos;
            }
            else if (planetCoarsePos != null)
            {
                snap.WorldFrame = "PLANET_COARSE";
                snap.WorldFrameKind = CoordinateFrameKind.PlanetCoarse;
                snap.WorldPosM = planetCoarsePos;
            }
            else if (solarSystemPos != null)
            {
                snap.WorldFrame = "SOLAR_SYSTEM";
                snap.WorldFrameKind = CoordinateFrameKind.SolarSystem;
                snap.WorldPosM = solarSystemPos;
            }
            else if (rootPos != null)
            {
                snap.WorldFrame = "ROOT";
                snap.WorldFrameKind = CoordinateFrameKind.Root;
                snap.WorldPosM = rootPos;
            }
            else
            {
                snap.WorldFrame = "NONE";
                snap.WorldFrameKind = CoordinateFrameKind.None;
                snap.WorldPosM = null;
            }

            // Always preserve the inertial solar-system position alongside planet-local frames
            snap.SolarPosM = solarSystemPos != null ? solarSystemPos.Clone() : (rootPos != null ? rootPos.Clone() : null);

            snap.Confidence = ComputeConfidence(snap);
            return snap;
        }

        private static string NormalizeCamPosLine(string line)
        {
            Match hm = CamPosHeaderRegex.Match(line);
            if (!hm.Success)
            {
                return line;
            }
            string hdr = hm.Groups["hdr"].Value;
            string payload = hm.Groups["payload"].Value;
            payload = FractionalTailRegex.Replace(payload, delegate(Match m)
            {
                string frac = m.Groups[1].Value;
                char[] chars = frac.ToCharArray();
                for (int i = 0; i < chars.Length; i++)
                {
                    char c = chars[i];
                    if (c >= '0' && c <= '9') continue;
                    switch (c)
                    {
                        case 'i':
                        case 'l':
                        case 'I':
                        case '|':
                            chars[i] = '1';
                            break;
                        case 'O':
                        case 'o':
                        case 'D':
                            chars[i] = '0';
                            break;
                        case 'S':
                        case 's':
                            chars[i] = '5';
                            break;
                        case 'Z':
                        case 'z':
                            chars[i] = '2';
                            break;
                        case 'g':
                        case 'q':
                            chars[i] = '9';
                            break;
                        case 'b':
                            chars[i] = '6';
                            break;
                        case 'B':
                            chars[i] = '8';
                            break;
                        default:
                            chars[i] = '0';
                            break;
                    }
                }
                return "." + new string(chars);
            });
            // Run twice to separate both X-Y and Y-Z when glued together
            payload = GluedSixDecimalRegex.Replace(GluedSixDecimalRegex.Replace(payload, "$1 $2"), "$1 $2");
            payload = SpaceAfterDotRegex.Replace(payload, "$1.$2");
            string trimmed = payload.Trim();
            string[] tokens = WhitespaceRunRegex.Split(trimmed);
            if (tokens.Length >= 4)
            {
                payload = DecimalAsSpaceRegex.Replace(payload, "$1.$2");
            }
            return hdr + payload;
        }

        public static bool IsNonShipLocalContainer(string zoneName)
        {
            return IsNonShipLocalContainer(zoneName, false);
        }

        public static bool IsNonShipLocalContainer(string zoneName, bool isSeatedInGrpcVehicle)
        {
            if (string.IsNullOrWhiteSpace(zoneName)) return false;
            string trimmed = zoneName.Trim();
            if (ShipPrefixGuardRegex.IsMatch(trimmed)) return false;
            if (NonShipContainerRegex.IsMatch(trimmed)) return true;
            if (!isSeatedInGrpcVehicle && NonShipSpaceEntityIdRegex.IsMatch(trimmed)) return true;
            return false;
        }

        public static bool IsPhantomDistantPlanet(Vec3 camPosM, double? altitudeM, double? radiusM)
        {
            double dist = 0.0;
            bool hasCamPos = camPosM != null;
            if (hasCamPos)
            {
                dist = Math.Sqrt(camPosM.X * camPosM.X + camPosM.Y * camPosM.Y + camPosM.Z * camPosM.Z);
                // No planet or moon in Star Citizen exceeds 15,000 km radius; > 15,000 km from planet origin is always solar/phantom.
                if (dist > 15000000.0)
                {
                    return true;
                }
            }
            if (!radiusM.HasValue || radiusM.Value <= 10000.0) return false;
            double r = radiusM.Value;
            if (altitudeM.HasValue && altitudeM.Value > r * 5.0)
            {
                return true;
            }
            if (hasCamPos && dist > r * 10.0)
            {
                return true;
            }
            return false;
        }

        private static string NormalizeAngleGlyphs(string token)
        {
            if (string.IsNullOrEmpty(token)) return token;
            char[] chars = token.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (c == 'S' || c == 's') chars[i] = '5';
                else if (c == 'B') chars[i] = '8';
                else if (c == 'G') chars[i] = '6';
                else if (c == 'O' || c == 'o') chars[i] = '0';
                else if (c == 'I' || c == 'l' || c == '|') chars[i] = '1';
            }
            return new string(chars);
        }

        private static bool TryParseCamDirHeaderFallback(string line, Vec3 expectedCamDir, out Vec3 camDir)
        {
            camDir = null;
            Match hm = CamDirHeaderOnlyRegex.Match(line);
            if (!hm.Success) return false;

            string rest = hm.Groups["rest"].Value;
            Match tailTag = CamDirTailTagRegex.Match(rest);
            bool hasTailTag = tailTag.Success;
            if (tailTag.Success)
            {
                rest = rest.Substring(0, tailTag.Index);
            }

            // Normalize race HUD white-bar artifacts strictly inside the leading angle zone
            rest = rest.Replace('\u2013', '-').Replace('\u2014', '-').Replace('\u2212', '-');
            rest = RaceBarMinusCRegex.Replace(rest, " -");
            rest = rest.Replace('_', ' ');
            // Separate trailing/glued minus before digit inside single token when preceded by digit (handled per token below too)
            string[] rawTokens = WhitespaceRunRegex.Split(rest.Trim());
            List<string> numTokens = new List<string>(3);

            for (int i = 0; i < rawTokens.Length && numTokens.Count < 3; i++)
            {
                string tok = NormalizeAngleGlyphs(rawTokens[i].Trim('_', ':', ';', ',', '.'));
                if (string.IsNullOrEmpty(tok)) continue;
                // Handle minus-glued pair(s) inside a single token (e.g. "-69-68", "4-2-10")
                int innerMinus = tok.IndexOf('-', 1);
                if (innerMinus > 0)
                {
                    int startSeg = 0;
                    bool splitOk = true;
                    List<string> parts = new List<string>(3);
                    while (startSeg < tok.Length)
                    {
                        int nextM = tok.IndexOf('-', startSeg + 1);
                        string seg = (nextM > 0) ? tok.Substring(startSeg, nextM - startSeg) : tok.Substring(startSeg);
                        if (IsPureSignedNumberToken(seg))
                        {
                            parts.Add(seg);
                        }
                        else
                        {
                            splitOk = false;
                            break;
                        }
                        if (nextM < 0) break;
                        startSeg = nextM;
                    }
                    if (splitOk && parts.Count >= 2)
                    {
                        for (int pi = 0; pi < parts.Count && numTokens.Count < 3; pi++)
                        {
                            numTokens.Add(parts[pi]);
                        }
                        continue;
                    }
                }
                if (IsPureSignedNumberToken(tok))
                {
                    numTokens.Add(tok);
                }
                else
                {
                    break;
                }
            }

            if (numTokens.Count == 3)
            {
                double x, y, z;
                if (TryParseFiniteDouble(NormalizeNumericToken(numTokens[0]), out x) &&
                    TryParseFiniteDouble(NormalizeNumericToken(numTokens[1]), out y) &&
                    TryParseFiniteDouble(NormalizeNumericToken(numTokens[2]), out z) &&
                    Math.Abs(x) <= 180.0 && Math.Abs(y) <= 180.0 && Math.Abs(z) <= 180.0)
                {
                    camDir = new Vec3(x, y, z);
                    return true;
                }
            }
            else if (numTokens.Count == 2)
            {
                string tokA = NormalizeNumericToken(numTokens[0]);
                string tokB = NormalizeNumericToken(numTokens[1]);
                double valA, valB;
                if (!TryParseFiniteDouble(tokA, out valA) || !TryParseFiniteDouble(tokB, out valB)) return false;

                // Case A: zero-roll glued pitch+roll with space before yaw (e.g. "-70 -23", "-80 17", "-50 147", "70 -23")
                if (Math.Abs(valA) <= 180.0 && Math.Abs(valB) <= 180.0 &&
                    tokA.IndexOf('.') < 0 && tokB.IndexOf('.') < 0 &&
                    tokA.EndsWith("0", StringComparison.Ordinal))
                {
                    string pitchStr = tokA.Substring(0, tokA.Length - 1);
                    int pitchVal;
                    if (pitchStr.Length > 0 && pitchStr != "-" &&
                        int.TryParse(pitchStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out pitchVal) &&
                        Math.Abs(pitchVal) <= 90)
                    {
                        bool zeroRollNoPrior = (expectedCamDir == null && hasTailTag &&
                                                (pitchStr.StartsWith("-", StringComparison.Ordinal) ? pitchStr.Length >= 2 : pitchStr.Length >= 1) &&
                                                tokA.Length >= (tokA.StartsWith("-", StringComparison.Ordinal) ? 3 : 2));
                        bool zeroRollWithPrior = (expectedCamDir != null &&
                                                  Math.Abs(expectedCamDir.Y) <= 5.0 &&
                                                  WrappedAngleDiffDeg(expectedCamDir.X, pitchVal) <= 25.0 &&
                                                  WrappedAngleDiffDeg(expectedCamDir.Z, valB) <= 35.0);
                        if (zeroRollNoPrior || zeroRollWithPrior)
                        {
                            camDir = new Vec3(pitchVal, 0.0, valB);
                            return true;
                        }
                    }
                }

                // Case B: glued pair (3..5+ digits, e.g. "-71 913", "76 136", "98 -13104", "-95 7108", "-40 232", "-93 -902")
                string digitsA = tokA.StartsWith("-", StringComparison.Ordinal) ? tokA.Substring(1) : tokA;
                string digitsB = tokB.StartsWith("-", StringComparison.Ordinal) ? tokB.Substring(1) : tokB;
                bool aGlued = Math.Abs(valA) > 180.0 && digitsA.Length >= 3;
                bool bGlued = Math.Abs(valB) > 180.0 && digitsB.Length >= 3;
                double p1, p2;
                if (aGlued && !bGlued && Math.Abs(valB) <= 180.0)
                {
                    double? exp1 = expectedCamDir != null ? (double?)expectedCamDir.X : null;
                    double? exp2 = expectedCamDir != null ? (double?)expectedCamDir.Y : null;
                    if (TryAnglePairSplit(tokA, exp1, exp2, out p1, out p2))
                    {
                        camDir = new Vec3(p1, p2, valB);
                        return true;
                    }
                }
                else if (bGlued && !aGlued && Math.Abs(valA) <= 180.0)
                {
                    double? exp1 = expectedCamDir != null ? (double?)expectedCamDir.Y : null;
                    double? exp2 = expectedCamDir != null ? (double?)expectedCamDir.Z : null;
                    if (TryAnglePairSplit(tokB, exp1, exp2, out p1, out p2))
                    {
                        camDir = new Vec3(valA, p1, p2);
                        return true;
                    }
                }
                else if (expectedCamDir != null && Math.Abs(valA) <= 180.0 && Math.Abs(valB) <= 180.0)
                {
                    double bestCost = double.MaxValue;
                    Vec3 bestVec = null;
                    double costA, costB;
                    double a1, a2, b1, b2;
                    if (digitsA.Length >= 2 && TryAnglePairSplitWithCost(tokA, expectedCamDir.X, expectedCamDir.Y, out a1, out a2, out costA))
                    {
                        double totA = costA + WrappedAngleDiffDeg(expectedCamDir.Z, valB);
                        if (totA < bestCost) { bestCost = totA; bestVec = new Vec3(a1, a2, valB); }
                    }
                    if (digitsB.Length >= 2 && TryAnglePairSplitWithCost(tokB, expectedCamDir.Y, expectedCamDir.Z, out b1, out b2, out costB))
                    {
                        double totB = WrappedAngleDiffDeg(expectedCamDir.X, valA) + costB;
                        if (totB < bestCost) { bestCost = totB; bestVec = new Vec3(valA, b1, b2); }
                    }
                    if (bestVec != null && bestCost < 40.0)
                    {
                        camDir = bestVec;
                        return true;
                    }
                }
            }
            else if (numTokens.Count == 1 && expectedCamDir != null)
            {
                string tok = NormalizeNumericToken(numTokens[0]);
                bool neg = tok.StartsWith("-", StringComparison.Ordinal);
                string digits = neg ? tok.Substring(1) : tok;
                if (tok.IndexOf('.') < 0 && digits.Length >= 4 && digits.Length <= 7)
                {
                    double bestCost = double.MaxValue;
                    double secondCost = double.MaxValue;
                    Vec3 bestVec = null;
                    for (int k1 = 1; k1 <= digits.Length - 2; k1++)
                    {
                        string s1 = digits.Substring(0, k1);
                        if (s1.Length > 1 && s1[0] == '0') continue;
                        int v1;
                        if (!int.TryParse(s1, NumberStyles.None, CultureInfo.InvariantCulture, out v1) || v1 > 180) continue;
                        double x = neg ? -v1 : v1;
                        for (int k2 = k1 + 1; k2 <= digits.Length - 1; k2++)
                        {
                            string s2 = digits.Substring(k1, k2 - k1);
                            string s3 = digits.Substring(k2);
                            if (s2.Length > 1 && s2[0] == '0') continue;
                            if (s3.Length > 1 && s3[0] == '0') continue;
                            int v2, v3;
                            if (!int.TryParse(s2, NumberStyles.None, CultureInfo.InvariantCulture, out v2) || v2 > 90) continue;
                            if (!int.TryParse(s3, NumberStyles.None, CultureInfo.InvariantCulture, out v3) || v3 > 180) continue;
                            double cost = WrappedAngleDiffDeg(expectedCamDir.X, x) +
                                          WrappedAngleDiffDeg(expectedCamDir.Y, v2) +
                                          WrappedAngleDiffDeg(expectedCamDir.Z, v3);
                            if (cost < bestCost)
                            {
                                secondCost = bestCost;
                                bestCost = cost;
                                bestVec = new Vec3(x, v2, v3);
                            }
                            else if (cost < secondCost)
                            {
                                secondCost = cost;
                            }
                        }
                    }
                    if (bestVec != null && bestCost < 35.0 && (secondCost - bestCost) >= 15.0)
                    {
                        camDir = bestVec;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsPureSignedNumberToken(string token)
        {
            if (string.IsNullOrEmpty(token)) return false;
            int idx = (token[0] == '-') ? 1 : 0;
            if (idx >= token.Length) return false;
            int digits = 0;
            bool hasDot = false;
            for (int i = idx; i < token.Length; i++)
            {
                char c = token[i];
                if (c >= '0' && c <= '9') digits++;
                else if (c == '.' && !hasDot) hasDot = true;
                else return false;
            }
            return digits > 0;
        }

        private static bool TryParseGluedCamDir(string line, Vec3 expectedCamDir, out Vec3 camDir, out double? fov)
        {
            camDir = null;
            fov = null;
            Match gm = GluedTwoTokenCamDirRegex.Match(line);
            if (!gm.Success)
            {
                // Unambiguous FPS zero-roll minus-glued pair: e.g. "CamDir:-60-81 FOV:71" -> (-6, 0, -81)
                Match zm = GluedZeroRollCamDirRegex.Match(line);
                if (!zm.Success) return false;
                if (zm.Groups["fov"].Success)
                {
                    double zfv;
                    if (TryParseNumber(zm.Groups["fov"].Value, out zfv) && zfv >= 10.0 && zfv <= 179.0)
                    {
                        fov = zfv;
                    }
                }
                string zA = NormalizeNumericToken(zm.Groups["a"].Value);
                string zB = NormalizeNumericToken(zm.Groups["b"].Value);
                if (zA.EndsWith("0", StringComparison.Ordinal))
                {
                    string pitchStr = zA.Substring(0, zA.Length - 1);
                    int pitchVal, yawVal;
                    if (pitchStr.Length > 0 && pitchStr != "-" &&
                        int.TryParse(pitchStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out pitchVal) &&
                        int.TryParse(zB, NumberStyles.Integer, CultureInfo.InvariantCulture, out yawVal) &&
                        Math.Abs(pitchVal) <= 90 && Math.Abs(yawVal) <= 180)
                    {
                        camDir = new Vec3(pitchVal, 0.0, yawVal);
                        return true;
                    }
                }
                return false;
            }

            if (gm.Groups["fov"].Success)
            {
                double fv;
                if (TryParseNumber(gm.Groups["fov"].Value, out fv) && fv >= 10.0 && fv <= 179.0)
                {
                    fov = fv;
                }
            }

            string tokA = NormalizeNumericToken(gm.Groups["a"].Value);
            string tokB = NormalizeNumericToken(gm.Groups["b"].Value);
            double valA, valB;
            if (!TryParseFiniteDouble(tokA, out valA) || !TryParseFiniteDouble(tokB, out valB))
            {
                return false;
            }

            string digitsA = tokA.StartsWith("-", StringComparison.Ordinal) ? tokA.Substring(1) : tokA;
            string digitsB = tokB.StartsWith("-", StringComparison.Ordinal) ? tokB.Substring(1) : tokB;
            bool aGlued = Math.Abs(valA) > 180.0 && digitsA.Length >= 4;
            bool bGlued = Math.Abs(valB) > 180.0 && digitsB.Length >= 4;
            if (aGlued == bGlued) return false;

            if (aGlued && Math.Abs(valB) <= 180.0)
            {
                double p1, p2;
                double? exp1 = expectedCamDir != null ? (double?)expectedCamDir.X : null;
                double? exp2 = expectedCamDir != null ? (double?)expectedCamDir.Y : null;
                if (TryAnglePairSplit(tokA, exp1, exp2, out p1, out p2))
                {
                    camDir = new Vec3(p1, p2, valB);
                    return true;
                }
            }
            else if (bGlued && Math.Abs(valA) <= 180.0)
            {
                double p1, p2;
                double? exp1 = expectedCamDir != null ? (double?)expectedCamDir.Y : null;
                double? exp2 = expectedCamDir != null ? (double?)expectedCamDir.Z : null;
                if (TryAnglePairSplit(tokB, exp1, exp2, out p1, out p2))
                {
                    camDir = new Vec3(valA, p1, p2);
                    return true;
                }
            }
            return false;
        }

        private static double WrappedAngleDiffDeg(double a, double b)
        {
            double d = ((b - a + 180.0) % 360.0);
            if (d < 0.0) d += 360.0;
            return Math.Abs(d - 180.0);
        }

        private static bool TryAnglePairSplit(
            string token,
            double? expectedFirst,
            double? expectedSecond,
            out double first,
            out double second)
        {
            double dummyCost;
            return TryAnglePairSplitInternal(token, expectedFirst, expectedSecond, out first, out second, out dummyCost);
        }

        private static bool TryAnglePairSplitWithCost(
            string token,
            double expectedFirst,
            double expectedSecond,
            out double first,
            out double second,
            out double costOut)
        {
            return TryAnglePairSplitInternal(token, expectedFirst, expectedSecond, out first, out second, out costOut);
        }

        private static bool TryAnglePairSplitInternal(
            string token,
            double? expectedFirst,
            double? expectedSecond,
            out double first,
            out double second,
            out double costOut)
        {
            first = 0.0;
            second = 0.0;
            costOut = double.MaxValue;
            if (string.IsNullOrEmpty(token)) return false;

            bool neg = token[0] == '-';
            string digits = neg ? token.Substring(1) : token;
            if (digits.Length < 2) return false;

            double fullVal;
            bool isOutOfRange = TryParseFiniteDouble(token, out fullVal) && Math.Abs(fullVal) > 180.0;

            int validCount = 0;
            double found1 = 0.0;
            double found2 = 0.0;
            bool hasPrior = expectedFirst.HasValue && expectedSecond.HasValue;
            double bestCost = double.MaxValue;
            double secondCost = double.MaxValue;
            double best1 = 0.0;
            double best2 = 0.0;

            for (int k = 1; k < digits.Length; k++)
            {
                string s1 = digits.Substring(0, k);
                string s2 = digits.Substring(k);
                if (s1.Length > 1 && s1[0] == '0') continue;
                if (s2.Length > 1 && s2[0] == '0') continue;
                int v1, v2;
                if (!int.TryParse(s1, NumberStyles.None, CultureInfo.InvariantCulture, out v1)) continue;
                if (!int.TryParse(s2, NumberStyles.None, CultureInfo.InvariantCulture, out v2)) continue;
                if (v1 > 180 || v2 > 180) continue;

                double cand1 = neg ? -v1 : v1;
                double cand2 = v2;
                validCount++;
                found1 = cand1;
                found2 = cand2;

                if (hasPrior)
                {
                    double cost = WrappedAngleDiffDeg(expectedFirst.Value, cand1) +
                                  WrappedAngleDiffDeg(expectedSecond.Value, cand2);
                    if (cost < bestCost)
                    {
                        secondCost = bestCost;
                        bestCost = cost;
                        best1 = cand1;
                        best2 = cand2;
                    }
                    else if (cost < secondCost)
                    {
                        secondCost = cost;
                    }
                }
            }

            if (isOutOfRange && validCount == 1 && (!hasPrior || bestCost <= 65.0))
            {
                first = found1;
                second = found2;
                costOut = hasPrior ? bestCost : 0.0;
                return true;
            }
            if (validCount >= 1 && hasPrior && bestCost < 40.0 && (validCount == 1 || (secondCost - bestCost) >= 12.0))
            {
                first = best1;
                second = best2;
                costOut = bestCost;
                return true;
            }
            return false;
        }

        private static void ApplyThreeWayZoneConsensus(ref Vec3 planetCoarsePos, ref Vec3 solarSystemPos, ref Vec3 rootPos)
        {
            if (planetCoarsePos == null || solarSystemPos == null || rootPos == null)
            {
                return;
            }

            double[] p = new double[] { planetCoarsePos.X, planetCoarsePos.Y, planetCoarsePos.Z };
            double[] s = new double[] { solarSystemPos.X, solarSystemPos.Y, solarSystemPos.Z };
            double[] r = new double[] { rootPos.X, rootPos.Y, rootPos.Z };
            bool changedP = false;
            bool changedS = false;
            bool changedR = false;

            for (int axis = 0; axis < 3; axis++)
            {
                bool othersAligned = true;
                for (int o = 0; o < 3; o++)
                {
                    if (o == axis) continue;
                    double maxOther = Math.Max(Math.Abs(p[o] - s[o]), Math.Max(Math.Abs(p[o] - r[o]), Math.Abs(s[o] - r[o])));
                    if (maxOther > 150.0)
                    {
                        othersAligned = false;
                        break;
                    }
                }
                if (!othersAligned) continue;

                double dps = Math.Abs(p[axis] - s[axis]);
                double dpr = Math.Abs(p[axis] - r[axis]);
                double dsr = Math.Abs(s[axis] - r[axis]);

                if (dsr <= 5.0)
                {
                    double avg = (s[axis] + r[axis]) * 0.5;
                    if (Math.Abs(p[axis] - avg) > 500.0)
                    {
                        p[axis] = avg;
                        changedP = true;
                    }
                }
                else if (dpr <= 5.0)
                {
                    double avg = (p[axis] + r[axis]) * 0.5;
                    if (Math.Abs(s[axis] - avg) > 500.0)
                    {
                        s[axis] = avg;
                        changedS = true;
                    }
                }
                else if (dps <= 5.0)
                {
                    double avg = (p[axis] + s[axis]) * 0.5;
                    if (Math.Abs(r[axis] - avg) > 500.0)
                    {
                        r[axis] = avg;
                        changedR = true;
                    }
                }
            }

            if (changedP) planetCoarsePos = new Vec3(p[0], p[1], p[2]);
            if (changedS) solarSystemPos = new Vec3(s[0], s[1], s[2]);
            if (changedR) rootPos = new Vec3(r[0], r[1], r[2]);
        }

        private static string NormalizeDistanceUnit(string unitRaw)
        {
            if (string.IsNullOrWhiteSpace(unitRaw)) return "m";
            string u = unitRaw.Trim().ToLowerInvariant();
            if (u.StartsWith("k", StringComparison.Ordinal)) return "km";
            return "m";
        }

        private static bool IsRootZone(string zoneNorm)
        {
            if (string.IsNullOrWhiteSpace(zoneNorm)) return false;
            string z = zoneNorm.Trim();
            return string.Equals(z, "Root", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(z, "R00t", StringComparison.OrdinalIgnoreCase) ||
                   RootZoneRegex.IsMatch(z);
        }

        private static bool IsSolarSystemZone(string zoneNorm, Vec3 posM)
        {
            if (!string.IsNullOrEmpty(zoneNorm))
            {
                if (zoneNorm.StartsWith("SolarSystem", StringComparison.OrdinalIgnoreCase) ||
                    SolarSystemZoneRegex.IsMatch(zoneNorm) ||
                    (zoneNorm.IndexOf("SolarSystem", StringComparison.OrdinalIgnoreCase) >= 0 && !ShipPrefixGuardRegex.IsMatch(zoneNorm)))
                {
                    return true;
                }
            }
            if (posM != null)
            {
                double mag = Math.Sqrt(posM.X * posM.X + posM.Y * posM.Y + posM.Z * posM.Z);
                if (mag > 100000000.0 && !IsRootZone(zoneNorm))
                {
                    return true;
                }
            }
            return false;
        }

        private static string TrimEdgeNoise(string text, char[] trimChars)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            return text.Trim(trimChars).Trim();
        }

        private static int CountAlphaNum(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int count = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    count++;
                }
            }
            return count;
        }

        private static string NormalizeZoneName(string zone)
        {
            if (string.IsNullOrWhiteSpace(zone)) return string.Empty;
            string trimmed = zone.Trim();
            // Handle OCR dropping underscore after SolarSystem (e.g. "SolarSystem 2000000001574")
            if (trimmed.StartsWith("SolarSystem ", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = "SolarSystem_" + trimmed.Substring("SolarSystem ".Length).Trim();
            }
            else if (trimmed.StartsWith("SolarSvstem ", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = "SolarSystem_" + trimmed.Substring("SolarSvstem ".Length).Trim();
            }
            else if (trimmed.StartsWith("SolarSvstem_", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = "SolarSystem_" + trimmed.Substring("SolarSvstem_".Length).Trim();
            }
            return trimmed;
        }

        private static string NormalizeNumericToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return string.Empty;
            return token
                .Replace(" ", string.Empty)
                .Replace("\t", string.Empty)
                .Replace('\u2013', '-')
                .Replace('\u2014', '-')
                .Replace('\u2212', '-')
                .Replace('O', '0')
                .Replace('o', '0')
                .Replace(',', '.');
        }

        private static bool TryParseCamAngle(string token, out double value)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                value = 0.0;
                return false;
            }
            string norm = NormalizeNumericToken(token)
                .Replace('I', '1')
                .Replace('l', '1')
                .Replace('|', '1');
            return TryParseFiniteDouble(norm, out value);
        }

        private static bool TryParseNumber(string token, out double value)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                value = 0.0;
                return false;
            }
            return TryParseFiniteDouble(NormalizeNumericToken(token), out value);
        }

        private static bool TryParseZoneNumber(string token, out double value)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                value = 0.0;
                return false;
            }
            string norm = NormalizeNumericToken(token)
                .Replace('I', '1')
                .Replace('l', '1');
            if (norm.Length > 1 && (norm[0] == 'z' || norm[0] == 'Z'))
            {
                norm = "-" + norm.Substring(1);
            }
            return TryParseFiniteDouble(norm, out value);
        }

        private static bool TryParseFiniteDouble(string norm, out double value)
        {
            if (!double.TryParse(norm, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                return false;
            }
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static double ComputeConfidence(DisplayInfoSnapshot snap)
        {
            int hits = 0;
            const int total = 5;

            if (!string.IsNullOrEmpty(snap.ClientName) || !string.IsNullOrEmpty(snap.ClientId)) hits++;
            if (snap.CamDir != null) hits++;
            if (snap.WorldPosM != null || snap.ShipLocalPosM != null) hits++;
            if (!string.IsNullOrEmpty(snap.Planet) || !string.IsNullOrEmpty(snap.CurrentLocation)) hits++;
            if (snap.RadiusM.HasValue || snap.AltitudeM.HasValue || !string.IsNullOrEmpty(snap.UniverseTimeRaw)) hits++;

            return (double)hits / total;
        }
    }
}

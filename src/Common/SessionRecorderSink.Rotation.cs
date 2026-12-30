using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Apsil.Agent.Common
{
    public static class SmartFileNamer
    {
        public static string SanitizeToken(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            StringBuilder sb = new StringBuilder(Math.Min(raw.Length, maxLen > 0 ? maxLen : 32));
            bool lastUnderscore = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                bool isValid = (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-';
                if (isValid) { sb.Append(ch); lastUnderscore = false; }
                else if (!lastUnderscore && sb.Length > 0) { sb.Append('_'); lastUnderscore = true; }
                if (maxLen > 0 && sb.Length >= maxLen) break;
            }
            return sb.ToString().Trim('_');
        }

        public static string FormatContextModeToken(string rawGameMode, string topHierarchy)
        {
            if (string.IsNullOrWhiteSpace(rawGameMode)) return string.Empty;
            string gm = rawGameMode.Trim();
            string gmUpper = gm.ToUpperInvariant();
            if (string.Equals(gmUpper, "SC_DEFAULT", StringComparison.Ordinal) ||
                string.Equals(gmUpper, "PU", StringComparison.Ordinal) ||
                string.Equals(gmUpper, "PERSISTENTUNIVERSE", StringComparison.Ordinal))
            {
                if (!string.IsNullOrWhiteSpace(topHierarchy))
                {
                    string th = topHierarchy.Trim();
                    if (th.StartsWith("Stanton", StringComparison.OrdinalIgnoreCase)) return "PU_Stanton";
                    if (th.StartsWith("Pyro", StringComparison.OrdinalIgnoreCase)) return "PU_Pyro";
                    if (th.StartsWith("Nyx", StringComparison.OrdinalIgnoreCase)) return "PU_Nyx";
                }
                return "PU";
            }
            if (gm.StartsWith("EA_", StringComparison.OrdinalIgnoreCase) && gm.Length > 3)
            {
                string rest = SanitizeToken(gm.Substring(3), 20);
                return string.IsNullOrEmpty(rest) ? "AC" : ("AC_" + rest);
            }
            return SanitizeToken(gm, 24);
        }

        public static string BuildSmartBaseName(string playerName, string vehicleNameOrClass, DateTime startUtc, string fallbackPrefix, string tagSuffix)
        {
            string playerTok = SanitizeToken(playerName, 24);
            string shipTok = SanitizeToken(vehicleNameOrClass, 28);
            string tagTok = SanitizeToken(tagSuffix, 12);
            DateTime utc = startUtc.Kind == DateTimeKind.Utc ? startUtc : startUtc.ToUniversalTime();
            string stamp = utc.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

            List<string> parts = new List<string>(4);
            if (!string.IsNullOrEmpty(playerTok)) parts.Add(playerTok);
            if (!string.IsNullOrEmpty(shipTok)) parts.Add(shipTok);
            if (parts.Count == 0)
            {
                string fb = SanitizeToken(fallbackPrefix, 32);
                parts.Add(string.IsNullOrEmpty(fb) ? "session" : fb);
            }
            if (!string.IsNullOrEmpty(tagTok)) parts.Add(tagTok);
            parts.Add(stamp);
            return string.Join("_", parts.ToArray());
        }

        public static string GetUniqueFilePath(string dir, string baseName, string ext)
        {
            string normalizedExt = string.IsNullOrEmpty(ext) ? ".apreplay" : (ext.StartsWith(".", StringComparison.Ordinal) ? ext : "." + ext);
            string candidate = Path.Combine(dir, baseName + normalizedExt);
            if (!File.Exists(candidate)) return candidate;
            int idx = 1;
            while (true)
            {
                string next = Path.Combine(dir, baseName + "_" + idx.ToString(CultureInfo.InvariantCulture) + normalizedExt);
                if (!File.Exists(next)) return next;
                idx++;
            }
        }
    }

    public sealed partial class SessionRecorderSink
    {
        public string SaveInstantReplayNow()
        {
            UnifiedTelemetryFrame[] snapshot = null;
            DateTime startUtc = DateTime.UtcNow;
            lock (_lock)
            {
                if (_disposed || !_outputConfig.InstantReplayMode || _ringCount == 0) return null;
                snapshot = new UnifiedTelemetryFrame[_ringCount];
                for (int i = 0; i < _ringCount; i++) snapshot[i] = _ringBuffer[(_ringHead + i) % _ringBuffer.Length];
                if (snapshot[0] != null && !string.IsNullOrEmpty(snapshot[0].TimestampUtc))
                {
                    DateTime parsed;
                    if (DateTime.TryParse(snapshot[0].TimestampUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out parsed))
                        startUtc = parsed;
                }
            }

            Dictionary<string, int> modes = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<string, int> ships = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < snapshot.Length; i++)
            {
                UnifiedTelemetryFrame f = snapshot[i];
                if (f == null) continue;
                string modeTok = ExtractContextModeLabel(f);
                if (!string.IsNullOrEmpty(modeTok)) IncrementCount(modes, modeTok);
                string ship = ExtractShipLabel(f);
                if (!string.IsNullOrEmpty(ship)) IncrementCount(ships, ship);
            }

            string bestPlayer = ResolveDiskAlias(_outputConfig);
            string bestMode = GetDominantKey(modes);
            string bestShip = GetDominantKey(ships);
            string contextOrShip = !string.IsNullOrEmpty(bestMode) ? bestMode : bestShip;
            string baseName = _outputConfig.SmartFileNaming
                ? SmartFileNamer.BuildSmartBaseName(bestPlayer, contextOrShip, startUtc, _outputConfig.FilePrefix, "IR")
                : SmartFileNamer.BuildSmartBaseName(null, null, startUtc, _outputConfig.FilePrefix, "IR");

            string primaryPath = null;
            BinaryDeltaReplaySink bin = null;
            JsonlFileSink js = null;
            try
            {
                if (!Directory.Exists(_outputDir)) Directory.CreateDirectory(_outputDir);
                if (_outputConfig.EnableBinaryReplaySink)
                {
                    string bp = SmartFileNamer.GetUniqueFilePath(_outputDir, baseName, ".apreplay");
                    bin = new BinaryDeltaReplaySink(bp, BinaryDeltaReplaySink.DefaultKeyframeInterval, true);
                    primaryPath = bp;
                }
                if (_outputConfig.EnableJsonlSink)
                {
                    string jp = SmartFileNamer.GetUniqueFilePath(_outputDir, baseName, ".jsonl");
                    js = new JsonlFileSink(jp, false);
                    if (string.IsNullOrEmpty(primaryPath)) primaryPath = jp;
                }
                for (int i = 0; i < snapshot.Length; i++)
                {
                    UnifiedTelemetryFrame f = snapshot[i];
                    if (f == null) continue;
                    UnifiedTelemetryFrame diskFrame = SanitizeFrameForDisk(f, _outputConfig);
                    if (bin != null) bin.OnFrame(diskFrame);
                    if (js != null) js.OnFrame(diskFrame);
                }
            }
            catch (Exception ex) { NotifyError(ex); }
            finally
            {
                if (bin != null) { try { bin.Dispose(); } catch (Exception ex) { NotifyError(ex); } }
                if (js != null) { try { js.Dispose(); } catch (Exception ex) { NotifyError(ex); } }
            }

            if (!string.IsNullOrEmpty(primaryPath))
            {
                lock (_lock) { _lastSavedPath = primaryPath; }
                NotifyFinalized(primaryPath);
            }
            return primaryPath;
        }

        private void OpenSegmentLocked(DateTime startUtc)
        {
            _segmentStartUtc = startUtc.Kind == DateTimeKind.Utc ? startUtc : startUtc.ToUniversalTime();
            _segmentFrameCount = 0;
            _hasAnyGameplayFrame = false;
            _playerCounts.Clear();
            _shipCounts.Clear();
            _modeCounts.Clear();
            _activeSegmentMode = null;
            _pendingNewMode = null;
            _pendingNewModeFrames = 0;
            _activeSegmentShard = null;
            _pendingNewShard = null;
            _pendingNewShardFrames = 0;

            string stamp = _segmentStartUtc.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string baseName = _outputConfig.SmartFileNaming ? ("session_" + stamp) : (SmartFileNamer.SanitizeToken(_outputConfig.FilePrefix, 32) + "_" + stamp);

            if (!CanAttemptIoLocked()) return;
            try
            {
                if (!Directory.Exists(_outputDir)) Directory.CreateDirectory(_outputDir);
                if (_outputConfig.EnableBinaryReplaySink)
                {
                    string bp = SmartFileNamer.GetUniqueFilePath(_outputDir, baseName, ".apreplay");
                    _activeBinarySink = new BinaryDeltaReplaySink(bp, BinaryDeltaReplaySink.DefaultKeyframeInterval, true);
                    _activeBinaryPath = bp;
                }
                if (_outputConfig.EnableJsonlSink)
                {
                    string jp = SmartFileNamer.GetUniqueFilePath(_outputDir, baseName, ".jsonl");
                    _activeJsonlSink = new JsonlFileSink(jp, _outputConfig.FlushEveryFrame);
                    _activeJsonlPath = jp;
                }
                ResetIoBackoffLocked();
            }
            catch (IOException ex)
            {
                RecordIoFailureLocked();
                NotifyError(ex);
            }
            catch (Exception ex) { NotifyError(ex); }
        }

        private string FinalizeSegmentLocked(bool renameIfSmart)
        {
            BinaryDeltaReplaySink bin = _activeBinarySink;
            JsonlFileSink js = _activeJsonlSink;
            string binPath = _activeBinaryPath;
            string jsonlPath = _activeJsonlPath;
            _activeBinarySink = null;
            _activeJsonlSink = null;
            _activeBinaryPath = string.Empty;
            _activeJsonlPath = string.Empty;

            if (bin != null) { try { bin.Dispose(); } catch (Exception ex) { NotifyError(ex); } }
            if (js != null) { try { js.Dispose(); } catch (Exception ex) { NotifyError(ex); } }
            if (bin == null && js == null) return null;

            if (!_hasAnyGameplayFrame)
            {
                try { if (!string.IsNullOrEmpty(binPath) && File.Exists(binPath)) File.Delete(binPath); } catch { }
                try { if (!string.IsNullOrEmpty(jsonlPath) && File.Exists(jsonlPath)) File.Delete(jsonlPath); } catch { }
                return null;
            }

            string finalBin = binPath;
            string finalJsonl = jsonlPath;
            if (renameIfSmart && _outputConfig.SmartFileNaming && _segmentFrameCount > 0)
            {
                string bestPlayer = GetDominantKey(_playerCounts);
                string bestMode = GetDominantKey(_modeCounts);
                string bestShip = GetDominantKey(_shipCounts);
                string contextOrShip = !string.IsNullOrEmpty(bestMode) ? bestMode : bestShip;
                if (!string.IsNullOrEmpty(bestPlayer) || !string.IsNullOrEmpty(contextOrShip))
                {
                    string targetBase = SmartFileNamer.BuildSmartBaseName(bestPlayer, contextOrShip, _segmentStartUtc, _outputConfig.FilePrefix, null);
                    finalBin = TryRenameFile(binPath, _outputDir, targetBase, ".apreplay");
                    finalJsonl = TryRenameFile(jsonlPath, _outputDir, targetBase, ".jsonl");
                }
            }

            string primary = !string.IsNullOrEmpty(finalBin) ? finalBin : finalJsonl;
            if (!string.IsNullOrEmpty(primary)) _lastSavedPath = primary;
            return primary;
        }

        private string TryRenameFile(string srcPath, string dir, string targetBase, string ext)
        {
            if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath)) return srcPath;
            try
            {
                string dstPath = SmartFileNamer.GetUniqueFilePath(dir, targetBase, ext);
                if (string.Equals(Path.GetFullPath(srcPath), Path.GetFullPath(dstPath), StringComparison.OrdinalIgnoreCase)) return srcPath;
                File.Move(srcPath, dstPath);
                return dstPath;
            }
            catch (Exception ex) { NotifyError(ex); return srcPath; }
        }

        private void RecordDominantMetaLocked(UnifiedTelemetryFrame frame)
        {
            IncrementCount(_playerCounts, ResolveDiskAlias(_outputConfig));
            string modeTok = ExtractContextModeLabel(frame);
            if (!string.IsNullOrEmpty(modeTok)) IncrementCount(_modeCounts, modeTok);
            string ship = ExtractShipLabel(frame);
            if (!string.IsNullOrEmpty(ship)) IncrementCount(_shipCounts, ship);
        }

        private static string ExtractContextModeLabel(UnifiedTelemetryFrame frame)
        {
            if (frame == null || frame.Game == null || string.IsNullOrWhiteSpace(frame.Game.GameMode)) return null;
            string topHierarchy = (frame.Location != null && frame.Location.Hierarchy != null && frame.Location.Hierarchy.Count > 0) ? frame.Location.Hierarchy[0] : null;
            string tok = SmartFileNamer.FormatContextModeToken(frame.Game.GameMode, topHierarchy);
            return string.IsNullOrEmpty(tok) ? null : tok;
        }

        private static string ExtractShipLabel(UnifiedTelemetryFrame frame)
        {
            if (frame.Vehicle == null) return null;
            if (!string.IsNullOrWhiteSpace(frame.Vehicle.ClassName)) return frame.Vehicle.ClassName.Trim();
            if (!string.IsNullOrWhiteSpace(frame.Vehicle.Name)) return frame.Vehicle.Name.Trim();
            return null;
        }

        private static void IncrementCount(Dictionary<string, int> dict, string key)
        {
            int cur;
            dict[key] = dict.TryGetValue(key, out cur) ? cur + 1 : 1;
        }

        private static string GetDominantKey(Dictionary<string, int> dict)
        {
            string best = null;
            int bestCount = 0;
            foreach (KeyValuePair<string, int> kvp in dict)
            {
                if (kvp.Value > bestCount) { bestCount = kvp.Value; best = kvp.Key; }
            }
            return best;
        }

        private static bool IsInGameState(GameSection game)
        {
            return game != null && !string.IsNullOrWhiteSpace(game.State) && game.State.IndexOf("IN_GAME", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsFrontendOrLoadingGame(GameSection game)
        {
            if (game == null) return false;
            if (game.MenuOpen.HasValue && game.MenuOpen.Value) return true;
            if (!string.IsNullOrWhiteSpace(game.State) &&
                (game.State.IndexOf("FRONT_END", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 game.State.IndexOf("FRONTEND", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 game.State.IndexOf("MAIN_MENU", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 game.State.IndexOf("LOADING", StringComparison.OrdinalIgnoreCase) >= 0))
                return true;
            return !string.IsNullOrWhiteSpace(game.GameMode) &&
                   game.GameMode.IndexOf("Frontend", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsActiveGameplayFrame(UnifiedTelemetryFrame frame)
        {
            if (IsFrontendOrLoadingGame(frame.Game)) return false;
            if (frame.Game != null && IsInGameState(frame.Game)) return true;
            LocationSection loc = frame.Location;
            if (loc == null) return false;
            string wf = loc.WorldFrame ?? string.Empty;
            if (string.Equals(wf, "ROOT", StringComparison.Ordinal)) return false;
            if (string.Equals(wf, "PLANET_FIXED", StringComparison.Ordinal) ||
                string.Equals(wf, "PLANET_COARSE", StringComparison.Ordinal) ||
                string.Equals(wf, "SOLAR_SYSTEM", StringComparison.Ordinal))
                return true;
            return !string.IsNullOrEmpty(loc.ShipZone) || !string.IsNullOrEmpty(loc.Planet) ||
                   (frame.Vehicle != null && !string.IsNullOrEmpty(frame.Vehicle.ClassName));
        }

        private static bool IsMainMenuFrame(UnifiedTelemetryFrame frame)
        {
            if (IsFrontendOrLoadingGame(frame.Game)) return true;
            if (frame.Game != null && IsInGameState(frame.Game)) return false;
            LocationSection loc = frame.Location;
            if (loc == null || !string.Equals(loc.WorldFrame, "ROOT", StringComparison.Ordinal)) return false;
            if (!string.IsNullOrEmpty(loc.ShipZone)) return false;
            return !(frame.Vehicle != null && !string.IsNullOrEmpty(frame.Vehicle.ClassName));
        }

        private void NotifyError(Exception ex)
        {
            if (_onError != null && ex != null) { try { _onError(ex); } catch { } }
        }

        private void NotifyFinalized(string path)
        {
            if (_onSegmentFinalized != null && !string.IsNullOrEmpty(path)) { try { _onSegmentFinalized(path); } catch { } }
        }
    }
}

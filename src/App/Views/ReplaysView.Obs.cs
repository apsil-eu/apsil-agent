using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Views
{
    public sealed partial class ReplaysView
    {
        private static readonly List<ObsVideoMatch> EmptyObsMatches = new List<ObsVideoMatch>(0);
        private readonly HashSet<string> _obsScanPending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private int _obsScanGen;
        private string _obsVideoFolder = string.Empty;
        private ObsVideoMatch _selectedObsVideo;
        private DarkPill _pillObsVideo;
        private DarkButton _btnCreateSessionFolder;

        public event Action<FlightLogEntry> CreateSessionFolderRequested;

        public void SetObsVideoFolder(string folder)
        {
            _obsVideoFolder = string.IsNullOrWhiteSpace(folder) ? string.Empty : folder.Trim();
            _obsCache.Clear();
            _obsScanPending.Clear();
            _obsScanGen++;
            if (_selectedEntry != null) UpdateObsVideoMatchUi(_selectedEntry);
            _listView?.Invalidate();
        }

        private List<ObsVideoMatch> GetCachedObsMatches(FlightLogEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(_obsVideoFolder)) return EmptyObsMatches;
            string key = !string.IsNullOrEmpty(entry.SessionId) ? entry.SessionId : (entry.FileName ?? string.Empty);
            if (key.Length == 0) return EmptyObsMatches;
            if (_obsCache.TryGetValue(key, out List<ObsVideoMatch> cached)) return cached;
            // Wait until handle exists so BeginInvoke can always deliver and clear _obsScanPending.
            if (IsDisposed || !IsHandleCreated) return EmptyObsMatches;

            if (_obsScanPending.Add(key))
            {
                int gen = _obsScanGen;
                string folder = _obsVideoFolder;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    List<ObsVideoMatch> found;
                    try { found = ObsSessionBridge.FindMatchingVideos(entry, folder); }
                    catch { found = EmptyObsMatches; }
                    if (IsDisposed || !IsHandleCreated) return;
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (IsDisposed || gen != _obsScanGen) return;
                            _obsScanPending.Remove(key);
                            _obsCache[key] = found ?? EmptyObsMatches;
                            _listView?.Invalidate();
                            if (_selectedEntry != null)
                            {
                                string selKey = !string.IsNullOrEmpty(_selectedEntry.SessionId) ? _selectedEntry.SessionId : (_selectedEntry.FileName ?? string.Empty);
                                if (string.Equals(selKey, key, StringComparison.OrdinalIgnoreCase))
                                {
                                    UpdateObsVideoMatchUi(_selectedEntry);
                                }
                            }
                        });
                    }
                    catch { }
                });
            }
            return EmptyObsMatches;
        }

        private void UpdateObsVideoMatchUi(FlightLogEntry entry)
        {
            List<ObsVideoMatch> all = GetCachedObsMatches(entry);
            _selectedObsVideo = all.Count > 0 ? all[0] : null;
            if (_pillObsVideo != null)
            {
                if (_selectedObsVideo != null)
                {
                    string lbl = all.Count > 1
                        ? ("\uD83C\uDFAC " + all.Count.ToString(CultureInfo.InvariantCulture) + " " + T("replays_obs_videos_found"))
                        : ("\uD83C\uDFAC " + T("replays_obs_video_found"));
                    _pillObsVideo.SetStatus(lbl, ApsilPalette.InfoColor(_colorblind));
                    _pillObsVideo.Size = _pillObsVideo.GetPreferredSize(Size.Empty);
                    _pillObsVideo.Visible = true;
                    _toolTip.SetToolTip(_pillObsVideo, string.Format(CultureInfo.InvariantCulture, T("replays_obs_video_tip"), _selectedObsVideo.FileName, _selectedObsVideo.EstimatedOffsetMs));
                }
                else _pillObsVideo.Visible = false;
            }
            if (_lblDetailObs != null)
            {
                if (_selectedObsVideo != null)
                {
                    _lblDetailObs.Text = all.Count > 1
                        ? string.Format(CultureInfo.InvariantCulture, T("replays_obs_detail_multi_fmt"), all.Count, _selectedObsVideo.FileName, all.Count - 1, _selectedObsVideo.EstimatedOffsetMs)
                        : string.Format(CultureInfo.InvariantCulture, T("replays_obs_detail_fmt"), _selectedObsVideo.FileName, _selectedObsVideo.EstimatedOffsetMs);
                    _lblDetailObs.ForeColor = ApsilPalette.InfoColor(_colorblind);
                    _lblDetailObs.Visible = true;
                }
                else _lblDetailObs.Visible = false;
            }
        }
    }
}

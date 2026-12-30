using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Views
{
    /// <summary>
    /// Scalable Master-Detail Flight Log &amp; Replays browser (50-500+ sessions) backed by
    /// flightlog.index.json v3 strictly outside .apreplay. Zero mission/aUEC fields (D4 freeze).
    /// Supports native file drag-out, custom title/note, multi-select batch deletion, and disk usage summary.
    /// </summary>
    public sealed partial class ReplaysView : UserControl
    {
        private sealed class DisplayRow
        {
            public bool IsGroupHeader;
            public string GroupLabel;
            public FlightLogEntry Entry;
        }

        private readonly ApsilFonts _fonts;
        private readonly bool _enableSignedDebrief;
        private readonly ToolTip _toolTip = new ToolTip();
        private string _signedDebriefLabel = string.Empty;
        private readonly System.Windows.Forms.Timer _searchTimer;
        private readonly List<DisplayRow> _rows = new List<DisplayRow>();
        private readonly List<FlightLogEvent> _visibleEvents = new List<FlightLogEvent>();
        private readonly Dictionary<string, List<ObsVideoMatch>> _obsCache = new Dictionary<string, List<ObsVideoMatch>>(StringComparer.OrdinalIgnoreCase);

        private FlightLogIndex _index = new FlightLogIndex();
        private FlightLogEntry _selectedEntry;
        private string _lang = "fr", _modeFilter = "ALL", _sortBy = "recent", _eventKindFilter = "all";
        private bool _colorblind, _combatOnly, _favoritesOnly, _suppressEvents, _editingMeta;
        private Point _dragMouseDownPt = Point.Empty;
        private int _dragCandidateRow = -1;
        private bool _dragInProgress;
        private int _lastFilteredCount;
        private long _lastFilteredBytes;

        private Panel _topBar, _filterRow, _chipsHost;
        private TableLayoutPanel _searchRow;
        private TextBox _txtSearch;
        private DarkButton _btnAll, _btnPu, _btnAc, _btnRace, _btnFps, _btnCombat, _btnFavs;
        private DarkComboBox _cmbSort;
        private DarkButton _btnRefresh, _btnFolder, _btnDelete;
        private Label _lblCount;

        private DarkPill _pillDetailMode;
        private Label _lblDetailTitle, _lblDetailMeta, _lblDetailObs, _lblDetailSubMeta, _lblDetailNote, _lblEventDetail, _lblEmptyDetail, _lblViewerHint;
        private DarkButton _btnFavToggle, _btnSignedDebrief, _btnReveal;
        private Panel _metaEditPanel;
        private Label _lblEditTitle, _lblEditNote;
        private TextBox _txtEditTitle, _txtEditNote;
        private DarkButton _btnMetaSave, _btnMetaCancel;
        private DarkButton _btnEvAll, _btnEvCombat, _btnEvDeath, _btnEvBm, _btnEvTrans;
        private ListView _listView;
        private ImageList _rowHeightImages;
        private ListBox _eventList;
        private SparkbarControl _sparkbar;
        private SplitContainer _split;
        private Panel _detailContent;

        public int RowHeightPx => _rowHeightImages != null ? _rowHeightImages.ImageSize.Height : 0;
        public int TopBarHeightPx => _topBar != null ? _topBar.Height : 0;

        public event EventHandler OpenFolderRequested, RefreshRequested;
        public event Action<string> SignedDebriefFileRequested, FavoriteToggled, RevealFileRequested, DeleteFileRequested;
        public event Action<IReadOnlyList<string>> DeleteFilesRequested;
        public event Action<string, string, string> EntryMetadataChanged;

        public ReplaysView(ApsilFonts fonts, string lang, bool colorblind, bool enableSignedDebrief = false, string signedDebriefLabel = "")
        {
            _fonts = fonts;
            _enableSignedDebrief = enableSignedDebrief;
            _signedDebriefLabel = signedDebriefLabel ?? string.Empty;
            _lang = UiStrings.NormalizeLang(lang);
            _colorblind = colorblind;
            BackColor = ApsilPalette.BgCanvas;
            ForeColor = ApsilPalette.TextPrimary;
            Font = _fonts.Body;
            Dock = DockStyle.Fill;
            Padding = new Padding(14, 10, 14, 12);

            _searchTimer = new System.Windows.Forms.Timer { Interval = 150 };
            _searchTimer.Tick += delegate { _searchTimer.Stop(); RebuildList(); };

            BuildLayout();
            ApplyLocale(_lang, _colorblind);
            RebuildList();
        }

        private string T(string key) => UiStrings.Get(_lang, key);

        private void BuildLayout()
        {
            // Compact top bar with explicit heights (eliminates wrapped FlowLayoutPanel phantom dead space)
            _topBar = new Panel { Dock = DockStyle.Top, Height = UiScale.S(this, 68), BackColor = ApsilPalette.BgCanvas, Padding = Padding.Empty };

            _searchRow = new TableLayoutPanel
            {
                ColumnCount = 5,
                RowCount = 1,
                Dock = DockStyle.Top,
                Height = UiScale.S(this, 30),
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            _searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _searchRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            _txtSearch = new TextBox
            {
                Dock = DockStyle.Fill,
                BackColor = ApsilPalette.InputBg,
                ForeColor = ApsilPalette.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = _fonts.BodySmall,
                Margin = new Padding(0, 3, 8, 2)
            };
            _txtSearch.TextChanged += delegate { _searchTimer.Stop(); _searchTimer.Start(); };

            _cmbSort = new DarkComboBox { Width = UiScale.S(this, 102), Height = UiScale.S(this, 24), Font = _fonts.BodySmall, Margin = new Padding(0, 2, 6, 2), ColorblindMode = _colorblind };
            _cmbSort.Items.AddRange(new object[] { T("replays_sort_recent"), T("replays_sort_duration"), T("replays_sort_size") });
            _cmbSort.SelectedIndex = 0;
            _cmbSort.SelectedIndexChanged += delegate
            {
                if (_suppressEvents) return;
                _sortBy = _cmbSort.SelectedIndex == 1 ? "duration" : (_cmbSort.SelectedIndex == 2 ? "size" : "recent");
                RebuildList();
            };

            _btnRefresh = new DarkButton { Size = UiScale.S(this, 86, 25), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, ColorblindMode = _colorblind, Margin = new Padding(0, 2, 6, 2) };
            _btnRefresh.Click += delegate { RefreshRequested?.Invoke(this, EventArgs.Empty); };

            _btnFolder = new DarkButton { Size = UiScale.S(this, 78, 25), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, ColorblindMode = _colorblind, Margin = new Padding(0, 2, 6, 2) };
            _btnFolder.Click += delegate { OpenFolderRequested?.Invoke(this, EventArgs.Empty); };

            _btnDelete = new DarkButton { Size = UiScale.S(this, 86, 25), Variant = DarkButtonVariant.Danger, Font = _fonts.BodySmall, ColorblindMode = _colorblind, Margin = new Padding(0, 2, 0, 2), Enabled = false };
            _btnDelete.Click += delegate { TriggerDeleteSelected(); };

            _searchRow.Controls.Add(_txtSearch, 0, 0);
            _searchRow.Controls.Add(_cmbSort, 1, 0);
            _searchRow.Controls.Add(_btnRefresh, 2, 0);
            _searchRow.Controls.Add(_btnFolder, 3, 0);
            _searchRow.Controls.Add(_btnDelete, 4, 0);

            _filterRow = new Panel { Dock = DockStyle.Top, Height = UiScale.S(this, 30), BackColor = Color.Transparent, Margin = Padding.Empty };
            _chipsHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            _btnAll = MakeChip("Tous", delegate { _modeFilter = "ALL"; _combatOnly = false; _favoritesOnly = false; SyncChipStates(); RebuildList(); });
            _btnPu = MakeChip("PU", delegate { _modeFilter = "PU"; SyncChipStates(); RebuildList(); });
            _btnAc = MakeChip("AC", delegate { _modeFilter = "AC"; SyncChipStates(); RebuildList(); });
            _btnRace = MakeChip("Course", delegate { _modeFilter = "RACE"; SyncChipStates(); RebuildList(); });
            _btnFps = MakeChip("FPS", delegate { _modeFilter = "FPS"; SyncChipStates(); RebuildList(); });
            _btnCombat = MakeChip("\u2694 Combat", delegate { _combatOnly = !_combatOnly; SyncChipStates(); RebuildList(); });
            _btnFavs = MakeChip("\u2605 Favoris", delegate { _favoritesOnly = !_favoritesOnly; SyncChipStates(); RebuildList(); });
            _chipsHost.Controls.AddRange(new Control[] { _btnAll, _btnPu, _btnAc, _btnRace, _btnFps, _btnCombat, _btnFavs });

            _lblCount = new Label { Dock = DockStyle.Right, AutoSize = false, Width = UiScale.S(this, 230), TextAlign = ContentAlignment.MiddleRight, Font = _fonts.MonoSmall, ForeColor = ApsilPalette.TextMuted, AutoEllipsis = true };
            _filterRow.Controls.Add(_chipsHost);
            _filterRow.Controls.Add(_lblCount);

            _topBar.Controls.Add(_filterRow);
            _topBar.Controls.Add(_searchRow);

            // Split Master-Detail
            _split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, BackColor = ApsilPalette.Border, SplitterWidth = 2 };

            // Left virtualized list with MultiSelect (Ctrl/Shift+Click) + native FileDrop drag-out
            _listView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                VirtualMode = true,
                FullRowSelect = true,
                MultiSelect = true,
                OwnerDraw = true,
                HeaderStyle = ColumnHeaderStyle.None,
                BackColor = ApsilPalette.BgCanvas,
                ForeColor = ApsilPalette.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle
            };
            _listView.Columns.Add("Row", 320);
            ApplyListRowHeight();
            _listView.RetrieveVirtualItem += OnRetrieveVirtualItem;
            _listView.DrawItem += OnDrawListItem;
            _listView.SelectedIndexChanged += OnListSelectionChanged;
            _listView.VirtualItemsSelectionRangeChanged += OnVirtualSelectionRangeChanged;
            _listView.MouseDown += OnListMouseDown;
            _listView.MouseMove += OnListMouseMove;
            _listView.MouseUp += delegate { _dragCandidateRow = -1; };
            _listView.KeyDown += OnListKeyDown;
            _listView.Resize += delegate { if (_listView.Columns.Count > 0) _listView.Columns[0].Width = Math.Max(120, _listView.ClientSize.Width - 6); };
            _split.Panel1.Controls.Add(_listView);

            Panel detailHost = BuildDetailPanel();
            _split.Panel2.Controls.Add(detailHost);

            Controls.Add(_split);
            Controls.Add(_topBar);
            Resize += delegate { LayoutTopBar(); SafeSetSplitter(); };
            Load += delegate { LayoutTopBar(); SafeSetSplitter(); };
            SyncChipStates();
            LayoutTopBar();
        }

        private void LayoutTopBar()
        {
            if (_topBar == null || _chipsHost == null || _filterRow == null || _searchRow == null) return;
            int searchH = UiScale.S(this, 30);
            _searchRow.Height = searchH;

            int countTextW = TextRenderer.MeasureText(_lblCount.Text ?? "999 / 999 sessions · 999.9 Mo", _fonts.MonoSmall).Width + UiScale.S(this, 12);
            _lblCount.Width = Math.Max(UiScale.S(this, 165), Math.Min(UiScale.S(this, 270), countTextW));

            int availW = Math.Max(UiScale.S(this, 180), _topBar.ClientSize.Width - _lblCount.Width - UiScale.S(this, 6));
            DarkButton[] chips = { _btnAll, _btnPu, _btnAc, _btnRace, _btnFps, _btnCombat, _btnFavs };
            int x = 0, y = UiScale.S(this, 3), gapX = UiScale.S(this, 4), gapY = UiScale.S(this, 4);
            int chipH = UiScale.S(this, 24);
            int rows = 1;
            for (int i = 0; i < chips.Length; i++)
            {
                DarkButton b = chips[i];
                if (b == null) continue;
                int bw = b.Width;
                if (x > 0 && x + bw > availW)
                {
                    x = 0;
                    y += chipH + gapY;
                    rows++;
                }
                b.Location = new Point(x, y);
                b.Height = chipH;
                x += bw + gapX;
            }
            int filterH = rows * chipH + (rows - 1) * gapY + UiScale.S(this, 6);
            _filterRow.Height = filterH;
            _topBar.Height = searchH + filterH + UiScale.S(this, 6);
        }

        public void SetIndex(FlightLogIndex index)
        {
            _index = index ?? new FlightLogIndex();
            _obsCache.Clear();
            _obsScanPending.Clear();
            _obsScanGen++;
            RebuildList();
        }

        private void RebuildList()
        {
            string prevId = _selectedEntry != null ? _selectedEntry.SessionId : null;
            List<FlightLogEntry> items = _index.Query(_txtSearch.Text, _modeFilter, _combatOnly, _favoritesOnly, _sortBy);
            _rows.Clear();
            _lastFilteredCount = items.Count;
            long filteredBytes = 0;

            string lastGroup = null;
            bool useGroups = _sortBy == "recent";
            for (int i = 0; i < items.Count; i++)
            {
                FlightLogEntry e = items[i];
                filteredBytes += Math.Max(0L, e.SizeBytes);
                if (useGroups)
                {
                    string grp = BucketLabel(e.RecordedUtc);
                    if (!string.Equals(grp, lastGroup, StringComparison.Ordinal))
                    {
                        _rows.Add(new DisplayRow { IsGroupHeader = true, GroupLabel = grp });
                        lastGroup = grp;
                    }
                }
                _rows.Add(new DisplayRow { Entry = e });
            }
            _lastFilteredBytes = filteredBytes;

            _listView.SelectedIndices.Clear();
            _listView.VirtualListSize = _rows.Count;
            _listView.Invalidate();
            UpdateCountAndSelectionUi();

            FlightLogEntry restored = null;
            if (!string.IsNullOrEmpty(prevId))
            {
                for (int i = 0; i < items.Count; i++)
                    if (string.Equals(items[i].SessionId, prevId, StringComparison.OrdinalIgnoreCase)) { restored = items[i]; break; }
            }
            ShowDetail(restored ?? (items.Count > 0 ? items[0] : null));
        }

        private void UpdateCountAndSelectionUi()
        {
            int totalCount = _index.Entries.Count;
            string sizeTxt = FormatBytes(_lastFilteredCount == totalCount ? _index.TotalSizeBytes : _lastFilteredBytes, _lang);
            string baseTxt = _lastFilteredCount == totalCount
                ? string.Format(CultureInfo.InvariantCulture, T("replays_count_disk_fmt"), totalCount, sizeTxt)
                : string.Format(CultureInfo.InvariantCulture, T("replays_count_filtered_disk_fmt"), _lastFilteredCount, totalCount, sizeTxt);

            int selCount = GetSelectedEntries().Count;
            if (selCount > 1)
                baseTxt += string.Format(CultureInfo.InvariantCulture, T("replays_selected_suffix"), selCount);

            _lblCount.Text = baseTxt;
            if (_btnDelete != null)
            {
                _btnDelete.Text = selCount > 1
                    ? string.Format(CultureInfo.InvariantCulture, T("replays_delete_selected_fmt"), selCount)
                    : T("replays_delete");
                _btnDelete.Enabled = selCount > 0 || _selectedEntry != null;
                _btnDelete.Width = Math.Max(UiScale.S(this, 82), TextRenderer.MeasureText(_btnDelete.Text, _fonts.BodySmall).Width + UiScale.S(this, 18));
            }
            LayoutTopBar();
        }

        public IReadOnlyList<string> GetSelectedFilePaths()
        {
            List<FlightLogEntry> sel = GetSelectedEntries();
            List<string> paths = new List<string>(sel.Count);
            for (int i = 0; i < sel.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(sel[i].FilePath)) paths.Add(sel[i].FilePath);
            }
            if (paths.Count == 0 && _selectedEntry != null && !string.IsNullOrWhiteSpace(_selectedEntry.FilePath))
                paths.Add(_selectedEntry.FilePath);
            return paths;
        }

        internal void SelectRowsForTest(params int[] rowIndices)
        {
            if (!_listView.IsHandleCreated) _listView.CreateControl();
            _listView.SelectedIndices.Clear();
            if (rowIndices != null)
            {
                for (int i = 0; i < rowIndices.Length; i++)
                {
                    int idx = rowIndices[i];
                    if (idx >= 0 && idx < _rows.Count) _listView.SelectedIndices.Add(idx);
                }
            }
            UpdateCountAndSelectionUi();
            if (rowIndices != null && rowIndices.Length > 0)
            {
                int last = rowIndices[rowIndices.Length - 1];
                if (last >= 0 && last < _rows.Count && !_rows[last].IsGroupHeader) ShowDetail(_rows[last].Entry);
            }
        }

        internal string[] CollectDragFilePathsForTest(int candidateRow) => CollectDragFilePaths(candidateRow);

        private List<FlightLogEntry> GetSelectedEntries()
        {
            List<FlightLogEntry> list = new List<FlightLogEntry>();
            for (int i = 0; i < _listView.SelectedIndices.Count; i++)
            {
                int idx = _listView.SelectedIndices[i];
                if (idx >= 0 && idx < _rows.Count && !_rows[idx].IsGroupHeader && _rows[idx].Entry != null)
                    list.Add(_rows[idx].Entry);
            }
            return list;
        }

        private string[] CollectDragFilePaths(int candidateRow)
        {
            List<string> files = new List<string>();
            bool candidateSelected = candidateRow >= 0 && _listView.SelectedIndices.Contains(candidateRow);
            if (candidateSelected)
            {
                List<FlightLogEntry> sel = GetSelectedEntries();
                for (int i = 0; i < sel.Count; i++)
                {
                    string p = sel[i].FilePath;
                    if (!string.IsNullOrWhiteSpace(p) && File.Exists(p)) files.Add(p);
                }
            }
            else if (candidateRow >= 0 && candidateRow < _rows.Count && !_rows[candidateRow].IsGroupHeader && _rows[candidateRow].Entry != null)
            {
                string p = _rows[candidateRow].Entry.FilePath;
                if (!string.IsNullOrWhiteSpace(p) && File.Exists(p)) files.Add(p);
            }
            return files.ToArray();
        }

        private void OnListMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) { _dragCandidateRow = -1; return; }
            ListViewHitTestInfo hit = _listView.HitTest(e.Location);
            if (hit.Item != null && hit.Item.Index >= 0 && hit.Item.Index < _rows.Count && !_rows[hit.Item.Index].IsGroupHeader)
            {
                _dragMouseDownPt = e.Location;
                _dragCandidateRow = hit.Item.Index;
            }
            else _dragCandidateRow = -1;
        }

        private void OnListMouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _dragInProgress || _dragCandidateRow < 0) return;
            Size dragSz = SystemInformation.DragSize;
            int minDx = Math.Max(4, dragSz.Width / 2);
            int minDy = Math.Max(4, dragSz.Height / 2);
            if (Math.Abs(e.X - _dragMouseDownPt.X) < minDx && Math.Abs(e.Y - _dragMouseDownPt.Y) < minDy) return;

            string[] files = CollectDragFilePaths(_dragCandidateRow);
            if (files.Length == 0) return;

            _dragInProgress = true;
            try
            {
                DataObject data = new DataObject(DataFormats.FileDrop, files);
                _listView.DoDragDrop(data, DragDropEffects.Copy);
            }
            catch { }
            finally
            {
                _dragInProgress = false;
                _dragCandidateRow = -1;
            }
        }

        private void OnListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete && !_editingMeta)
            {
                e.Handled = true;
                TriggerDeleteSelected();
            }
        }

        private void TriggerDeleteSelected()
        {
            IReadOnlyList<string> paths = GetSelectedFilePaths();
            if (paths.Count == 0) return;
            if (DeleteFilesRequested != null)
            {
                DeleteFilesRequested.Invoke(paths);
                return;
            }
            if (paths.Count == 1) DeleteFileRequested?.Invoke(paths[0]);
        }

        private void OnRetrieveVirtualItem(object sender, RetrieveVirtualItemEventArgs e)
        {
            if (e.ItemIndex >= 0 && e.ItemIndex < _rows.Count)
            {
                DisplayRow r = _rows[e.ItemIndex];
                e.Item = new ListViewItem(r.IsGroupHeader ? r.GroupLabel : r.Entry.DisplayTitle);
            }
            else e.Item = new ListViewItem(string.Empty);
        }

        private void ApplyListRowHeight()
        {
            if (_listView == null || _listView.IsDisposed) return;
            ImageList old = _rowHeightImages;
            int h = Math.Max(56, UiScale.S(this, 68));
            _rowHeightImages = new ImageList { ImageSize = new Size(1, h), ColorDepth = ColorDepth.Depth32Bit };
            _listView.SmallImageList = _rowHeightImages;
            old?.Dispose();
        }

        public void ApplyUiScale()
        {
            ApplyListRowHeight();
            if (_cmbSort != null) { _cmbSort.Width = UiScale.S(this, 102); _cmbSort.Height = UiScale.S(this, 24); }
            if (_btnRefresh != null) _btnRefresh.Size = UiScale.S(this, 86, 25);
            if (_btnFolder != null) _btnFolder.Size = UiScale.S(this, 78, 25);
            if (_btnDelete != null) _btnDelete.Height = UiScale.S(this, 25);
            if (_btnFavToggle != null) _btnFavToggle.Size = UiScale.S(this, 32, 26);
            if (_btnCreateSessionFolder != null)
            {
                int cw = Math.Max(UiScale.S(this, 205), TextRenderer.MeasureText(_btnCreateSessionFolder.Text ?? string.Empty, _fonts.Button).Width + UiScale.S(this, 24));
                _btnCreateSessionFolder.Size = new Size(cw, UiScale.S(this, 32));
            }
            if (_btnSignedDebrief != null) _btnSignedDebrief.Size = UiScale.S(this, 166, 32);
            if (_btnReveal != null) _btnReveal.Size = UiScale.S(this, 82, 32);
            if (_lblViewerHint != null) _lblViewerHint.Height = UiScale.S(this, 18);
            foreach (DarkButton b in new DarkButton[] { _btnAll, _btnPu, _btnAc, _btnRace, _btnFps, _btnCombat, _btnFavs, _btnEvAll, _btnEvCombat, _btnEvDeath, _btnEvBm, _btnEvTrans })
                ResizeChip(b);
            LayoutTopBar();
            _listView?.Invalidate();
            PerformLayout();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            ApplyUiScale();
            base.OnDpiChangedAfterParent(e);
        }

        private Color ModeColor(string mode)
        {
            if (string.Equals(mode, "RACE", StringComparison.OrdinalIgnoreCase)) return ApsilPalette.RaceColor(_colorblind);
            if (string.Equals(mode, "AC", StringComparison.OrdinalIgnoreCase)) return ApsilPalette.WarnColor(_colorblind);
            if (string.Equals(mode, "FPS", StringComparison.OrdinalIgnoreCase)) return ApsilPalette.InfoColor(_colorblind);
            return ApsilPalette.OkColor(_colorblind);
        }

        private void OnDrawListItem(object sender, DrawListViewItemEventArgs e)
        {
            if (e.ItemIndex < 0 || e.ItemIndex >= _rows.Count) return;
            Graphics g = e.Graphics;
            DisplayRow r = _rows[e.ItemIndex];
            Rectangle rc = e.Bounds;

            using (SolidBrush outer = new SolidBrush(ApsilPalette.BgCanvas)) g.FillRectangle(outer, rc);

            if (r.IsGroupHeader)
            {
                int tickW = Math.Max(2, UiScale.S(this, 3));
                int tickH = UiScale.S(this, 10);
                int lblH = UiScale.S(this, 22);
                int lblY = Math.Max(rc.Y + 2, rc.Bottom - UiScale.S(this, 26));
                using (SolidBrush acc = new SolidBrush(ApsilPalette.AccentBrightColor(_colorblind)))
                    g.FillRectangle(acc, rc.X + UiScale.S(this, 6), lblY + (lblH - tickH) / 2, tickW, tickH);
                using (Pen div = new Pen(ApsilPalette.Border, 1f))
                    g.DrawLine(div, rc.X + UiScale.S(this, 4), rc.Bottom - 1, rc.Right - UiScale.S(this, 4), rc.Bottom - 1);
                TextRenderer.DrawText(g, (r.GroupLabel ?? string.Empty).ToUpperInvariant(), _fonts.MonoSmall,
                    new Rectangle(rc.X + UiScale.S(this, 14), lblY, Math.Max(40, rc.Width - UiScale.S(this, 22)), lblH),
                    ApsilPalette.AccentBrightColor(_colorblind), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            FlightLogEntry item = r.Entry;
            bool isPrimary = _selectedEntry != null && string.Equals(_selectedEntry.SessionId, item.SessionId, StringComparison.OrdinalIgnoreCase);
            bool isMultiSel = _listView.SelectedIndices.Contains(e.ItemIndex);
            bool highlight = isPrimary || isMultiSel;
            Rectangle card = new Rectangle(
                rc.X + UiScale.S(this, 4),
                rc.Y + UiScale.S(this, 3),
                Math.Max(40, rc.Width - UiScale.S(this, 8)),
                Math.Max(24, rc.Height - UiScale.S(this, 6)));

            Color fill = isPrimary ? ApsilPalette.SurfaceHover : (isMultiSel ? ApsilPalette.Surface2 : ApsilPalette.Surface1);
            Color border = isPrimary ? ApsilPalette.AccentColor(_colorblind) : (isMultiSel ? ApsilPalette.InfoColor(_colorblind) : ApsilPalette.Border);
            using (SolidBrush bg = new SolidBrush(fill)) g.FillRectangle(bg, card);
            using (Pen bd = new Pen(border, 1f)) g.DrawRectangle(bd, card);
            if (highlight)
                using (SolidBrush bar = new SolidBrush(border)) g.FillRectangle(bar, card.X, card.Y, Math.Max(2, UiScale.S(this, 3)), card.Height);

            Color modeCol = ModeColor(item.Mode);
            int padX = UiScale.S(this, 10), topPad = UiScale.S(this, 6), line1H = UiScale.S(this, 20), lineGap = UiScale.S(this, 2), line2H = UiScale.S(this, 17);

            int rightEdge = card.Right - padX;
            if (item.DeathCount > 0)
            {
                string deathBadge = "\u2620 " + item.DeathCount.ToString(CultureInfo.InvariantCulture);
                int dw = Math.Max(UiScale.S(this, 30), TextRenderer.MeasureText(deathBadge, _fonts.MonoSmall).Width + UiScale.S(this, 8));
                Rectangle drc = new Rectangle(rightEdge - dw, card.Y + topPad + 1, dw, line1H - 2);
                Color errCol = ApsilPalette.ErrColor(_colorblind);
                using (SolidBrush dbg = new SolidBrush(ApsilPalette.PillBg(errCol))) g.FillRectangle(dbg, drc);
                using (Pen dbd = new Pen(ApsilPalette.PillBorder(errCol), 1f)) g.DrawRectangle(dbd, drc);
                TextRenderer.DrawText(g, deathBadge, _fonts.MonoSmall, drc, errCol, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                rightEdge = drc.Left - UiScale.S(this, 6);
            }

            if (GetCachedObsMatches(item).Count > 0)
            {
                string obsTag = "\uD83C\uDFAC OBS";
                int ow = Math.Max(UiScale.S(this, 44), TextRenderer.MeasureText(obsTag, _fonts.MonoSmall).Width + UiScale.S(this, 4));
                TextRenderer.DrawText(g, obsTag, _fonts.MonoSmall, new Rectangle(rightEdge - ow, card.Y + topPad, ow, line1H), ApsilPalette.InfoColor(_colorblind), TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                rightEdge -= (ow + UiScale.S(this, 6));
            }

            string tag = item.Mode + (item.IsFavorite ? " \u2605" : string.Empty) + (item.HasCombat ? " \u2694" : string.Empty);
            int tagW = Math.Max(UiScale.S(this, 40), TextRenderer.MeasureText(tag, _fonts.MonoSmall).Width + UiScale.S(this, 4));
            TextRenderer.DrawText(g, tag, _fonts.MonoSmall, new Rectangle(rightEdge - tagW, card.Y + topPad, tagW, line1H), modeCol, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            rightEdge -= (tagW + UiScale.S(this, 6));

            string startHhMm = FormatLocalHhMm(item.RecordedUtc);
            string cardTitle = string.IsNullOrEmpty(startHhMm) ? item.DisplayTitle : (startHhMm + " \u00B7 " + item.DisplayTitle);
            int titleW = Math.Max(40, rightEdge - (card.X + padX));
            TextRenderer.DrawText(g, cardTitle, _fonts.BodyBold, new Rectangle(card.X + padX, card.Y + topPad, titleW, line1H), ApsilPalette.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string cardMeta = BuildCardMetaLine(item);
            TextRenderer.DrawText(g, cardMeta, _fonts.MonoSmall, new Rectangle(card.X + padX, card.Y + topPad + line1H + lineGap, Math.Max(40, card.Width - (padX * 2)), line2H), highlight ? ApsilPalette.TextSecondary : ApsilPalette.TextMuted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            // Compact inline timeline bar at bottom of card
            DrawCardMiniTimeline(g, card, padX, item, modeCol);
        }

        private void OnListSelectionChanged(object sender, EventArgs e)
        {
            UpdateCountAndSelectionUi();
            if (_listView.SelectedIndices.Count == 0) return;
            int idx = _listView.SelectedIndices[_listView.SelectedIndices.Count - 1];
            if (idx >= 0 && idx < _rows.Count && !_rows[idx].IsGroupHeader)
                ShowDetail(_rows[idx].Entry);
            else
                _listView.Invalidate();
        }

        private void OnVirtualSelectionRangeChanged(object sender, ListViewVirtualItemsSelectionRangeChangedEventArgs e)
        {
            UpdateCountAndSelectionUi();
            _listView.Invalidate();
        }

        public static string FormatBytes(long bytes) => FormatBytes(bytes, "en");

        public static string FormatBytes(long bytes, string lang)
        {
            bool fr = string.Equals(lang, "fr", StringComparison.OrdinalIgnoreCase);
            if (bytes >= 1024L * 1024L * 1024L)
                return string.Format(CultureInfo.InvariantCulture, fr ? "{0:0.2} Go" : "{0:0.2} GB", bytes / (1024.0 * 1024.0 * 1024.0));
            if (bytes >= 1024L * 1024L)
                return string.Format(CultureInfo.InvariantCulture, fr ? "{0:0.1} Mo" : "{0:0.1} MB", bytes / (1024.0 * 1024.0));
            if (bytes >= 1024L)
                return string.Format(CultureInfo.InvariantCulture, fr ? "{0:0} Ko" : "{0:0} KB", bytes / 1024.0);
            return bytes.ToString(CultureInfo.InvariantCulture) + (fr ? " o" : " B");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _searchTimer.Stop(); _searchTimer.Dispose(); _toolTip.Dispose(); _rowHeightImages?.Dispose(); _rowHeightImages = null; }
            base.Dispose(disposing);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Views
{
    public sealed partial class ReplaysView
    {
        private void DrawCardMiniTimeline(Graphics g, Rectangle card, int padX, FlightLogEntry item, Color modeCol)
        {
            int barH = Math.Max(3, UiScale.S(this, 4));
            Rectangle bar = new Rectangle(card.X + padX, card.Bottom - barH - UiScale.S(this, 5), Math.Max(20, card.Width - (padX * 2)), barH);
            using (SolidBrush barBg = new SolidBrush(Color.FromArgb(65, modeCol))) g.FillRectangle(barBg, bar);
            if (item.DurationSec <= 0.5 || item.Events == null) return;
            for (int ei = 0; ei < item.Events.Count; ei++)
            {
                FlightLogEvent ev = item.Events[ei];
                Color? ec = string.Equals(ev.Kind, "death", StringComparison.OrdinalIgnoreCase) ? ApsilPalette.ErrColor(_colorblind)
                    : (string.Equals(ev.Kind, "combat", StringComparison.OrdinalIgnoreCase) ? ApsilPalette.WarnColor(_colorblind)
                    : (string.Equals(ev.Kind, "bookmark", StringComparison.OrdinalIgnoreCase) && ev.IsManualBookmark ? ApsilPalette.AccentBrightColor(_colorblind) : (Color?)null));
                if (!ec.HasValue) continue;
                double f0 = Math.Max(0.0, Math.Min(1.0, ev.RelSec / item.DurationSec));
                double f1 = ev.EndRelSec.HasValue && ev.EndRelSec.Value > ev.RelSec ? Math.Max(f0, Math.Min(1.0, ev.EndRelSec.Value / item.DurationSec)) : f0;
                int sx = bar.X + (int)Math.Round(bar.Width * f0);
                int sw = Math.Max(3, (int)Math.Round(bar.Width * (f1 - f0)));
                if (sx + sw > bar.Right) sw = Math.Max(1, bar.Right - sx);
                using (SolidBrush eb = new SolidBrush(ec.Value)) g.FillRectangle(eb, sx, bar.Y, sw, bar.Height);
            }
        }

        private string BuildCardMetaLine(FlightLogEntry item)
        {
            string ship = FormatShipsSummary(item, 1);
            List<string> parts = new List<string>(4);
            if (!string.IsNullOrEmpty(ship)) parts.Add(ship);
            parts.Add(SparkbarControl.FormatMmSs(item.DurationSec));
            if (string.Equals(item.Mode, "RACE", StringComparison.OrdinalIgnoreCase) && item.RaceLapCount > 0 && item.RaceBestLapSec.HasValue)
                parts.Add(FormatRaceCompact(item.RaceLapCount, item.RaceBestLapSec.Value, _lang));
            else if (item.HasCombat && item.Events != null)
            {
                int cc = 0;
                for (int i = 0; i < item.Events.Count; i++)
                    if (string.Equals(item.Events[i].Kind, "combat", StringComparison.OrdinalIgnoreCase)) cc++;
                parts.Add(cc > 0 ? (cc.ToString(CultureInfo.InvariantCulture) + (_lang == "fr" ? (cc > 1 ? " combats" : " combat") : (cc > 1 ? " fights" : " fight"))) : FormatBytes(item.SizeBytes, _lang));
            }
            else parts.Add(FormatBytes(item.SizeBytes, _lang));
            return string.Join(" \u00B7 ", parts);
        }

        private Panel BuildDetailPanel()
        {
            Panel detailHost = new Panel { Dock = DockStyle.Fill, BackColor = ApsilPalette.Surface1, Padding = new Padding(14, 12, 14, 12) };
            _lblEmptyDetail = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = _fonts.Body, ForeColor = ApsilPalette.TextMuted };
            _detailContent = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Visible = false };

            // Clean 1-row detail header (mock-aligned): Mode pill | full-width Title | OBS pill | compact Star button
            TableLayoutPanel dHdr = new TableLayoutPanel { ColumnCount = 4, RowCount = 1, Dock = DockStyle.Top, Height = UiScale.S(this, 32), BackColor = Color.Transparent, Margin = Padding.Empty, Padding = new Padding(0, 0, 0, 4) };
            dHdr.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            dHdr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            dHdr.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            dHdr.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            dHdr.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            _pillDetailMode = new DarkPill { Font = _fonts.Pill, Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 8, 2) };
            _lblDetailTitle = new Label { Dock = DockStyle.Fill, Height = UiScale.S(this, 26), Font = _fonts.DisplaySection, ForeColor = ApsilPalette.TextPrimary, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false, Margin = Padding.Empty };
            _pillObsVideo = new DarkPill { Font = _fonts.Pill, Anchor = AnchorStyles.Right, Margin = new Padding(6, 2, 6, 2), Visible = false };
            _btnFavToggle = new DarkButton { Size = UiScale.S(this, 32, 26), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, ColorblindMode = _colorblind, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
            _btnFavToggle.Click += delegate { if (_selectedEntry != null) FavoriteToggled?.Invoke(_selectedEntry.SessionId); };
            dHdr.Controls.Add(_pillDetailMode, 0, 0);
            dHdr.Controls.Add(_lblDetailTitle, 1, 0);
            dHdr.Controls.Add(_pillObsVideo, 2, 0);
            dHdr.Controls.Add(_btnFavToggle, 3, 0);

            _lblDetailMeta = new Label { Dock = DockStyle.Top, Height = UiScale.S(this, 19), Font = _fonts.MonoSmall, ForeColor = ApsilPalette.TextSecondary, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            _lblDetailObs = new Label { Dock = DockStyle.Top, Height = UiScale.S(this, 19), Font = _fonts.MonoSmall, ForeColor = ApsilPalette.InfoColor(_colorblind), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Visible = false };
            _lblDetailSubMeta = new Label { Dock = DockStyle.Top, Height = UiScale.S(this, 19), Font = _fonts.MonoSmall, ForeColor = ApsilPalette.TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            _lblDetailNote = new Label { Dock = DockStyle.Top, Height = UiScale.S(this, 20), Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Cursor = Cursors.Hand };
            _lblDetailNote.Click += delegate { if (_selectedEntry != null) ToggleMetaEditor(true); };

            // Inline custom title & short note editor (persisted only in flightlog.index.json)
            _metaEditPanel = new Panel { Dock = DockStyle.Top, Height = UiScale.S(this, 64), BackColor = ApsilPalette.Surface2, Padding = new Padding(8, 6, 8, 6), Visible = false };
            TableLayoutPanel editGrid = new TableLayoutPanel { ColumnCount = 4, RowCount = 2, Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = Padding.Empty };
            editGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            editGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            editGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            editGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            editGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            editGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

            _lblEditTitle = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextSecondary, Margin = new Padding(0, 0, 6, 0) };
            _txtEditTitle = new TextBox { Dock = DockStyle.Fill, MaxLength = FlightLogIndex.MaxCustomTitleLength, BackColor = ApsilPalette.InputBg, ForeColor = ApsilPalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = _fonts.BodySmall, Margin = new Padding(0, 1, 6, 2) };
            _btnMetaSave = new DarkButton { Text = "\u2713", Size = UiScale.S(this, 36, 23), Variant = DarkButtonVariant.Primary, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = new Padding(0, 1, 4, 1) };
            _btnMetaSave.Click += delegate { CommitMetaEdit(); };
            _btnMetaCancel = new DarkButton { Text = "\u2715", Size = UiScale.S(this, 36, 23), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = new Padding(0, 1, 0, 1) };
            _btnMetaCancel.Click += delegate { ToggleMetaEditor(false); };
            _lblEditNote = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextSecondary, Margin = new Padding(0, 0, 6, 0) };
            _txtEditNote = new TextBox { Dock = DockStyle.Fill, MaxLength = FlightLogIndex.MaxNoteLength, BackColor = ApsilPalette.InputBg, ForeColor = ApsilPalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = _fonts.BodySmall, Margin = new Padding(0, 1, 6, 1) };
            _txtEditTitle.KeyDown += OnMetaEditKeyDown;
            _txtEditNote.KeyDown += OnMetaEditKeyDown;

            editGrid.Controls.Add(_lblEditTitle, 0, 0);
            editGrid.Controls.Add(_txtEditTitle, 1, 0);
            editGrid.Controls.Add(_btnMetaSave, 2, 0);
            editGrid.Controls.Add(_btnMetaCancel, 3, 0);
            editGrid.Controls.Add(_lblEditNote, 0, 1);
            editGrid.Controls.Add(_txtEditNote, 1, 1);
            editGrid.SetColumnSpan(_txtEditNote, 3);
            _metaEditPanel.Controls.Add(editGrid);

            _sparkbar = new SparkbarControl { Dock = DockStyle.Top, Height = UiScale.S(this, 44), ColorblindMode = _colorblind };
            _sparkbar.SetFonts(_fonts);
            _sparkbar.EventSelected += OnSparkbarEventSelected;

            Panel evBar = new Panel { Dock = DockStyle.Top, Height = UiScale.S(this, 28), BackColor = Color.Transparent, Padding = new Padding(0, 2, 0, 2) };
            FlowLayoutPanel evFilters = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty, Padding = Padding.Empty };
            _btnEvAll = MakeChip("Tout", delegate { _eventKindFilter = "all"; SyncEventChipStates(); PopulateEvents(); });
            _btnEvCombat = MakeChip("Combat", delegate { _eventKindFilter = "combat"; SyncEventChipStates(); PopulateEvents(); });
            _btnEvDeath = MakeChip("Morts", delegate { _eventKindFilter = "death"; SyncEventChipStates(); PopulateEvents(); });
            _btnEvBm = MakeChip("Bookmarks", delegate { _eventKindFilter = "bookmark"; SyncEventChipStates(); PopulateEvents(); });
            _btnEvTrans = MakeChip("Jalons", delegate { _eventKindFilter = "transition"; SyncEventChipStates(); PopulateEvents(); });
            evFilters.Controls.AddRange(new Control[] { _btnEvAll, _btnEvCombat, _btnEvDeath, _btnEvBm, _btnEvTrans });
            _lblEventDetail = new Label { Dock = DockStyle.Right, Width = UiScale.S(this, 165), Font = _fonts.MonoSmall, ForeColor = ApsilPalette.AccentBrightColor(_colorblind), TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true };
            evBar.Controls.Add(evFilters);
            evBar.Controls.Add(_lblEventDetail);

            // Mock-aligned primary CTA bar: 1-Drop Session Folder (Primary Amber) + Reveal (+ Signed Debrief in full-lab)
            FlowLayoutPanel actionsBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, BackColor = Color.Transparent, Padding = new Padding(0, 8, 0, 2) };
            _btnCreateSessionFolder = new DarkButton { Size = UiScale.S(this, 224, 32), Variant = DarkButtonVariant.Primary, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = new Padding(0, 0, 8, 4) };
            _btnCreateSessionFolder.Click += delegate { if (_selectedEntry != null) CreateSessionFolderRequested?.Invoke(_selectedEntry); };
            actionsBar.Controls.Add(_btnCreateSessionFolder);
            _btnReveal = new DarkButton { Size = UiScale.S(this, 82, 32), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = new Padding(0, 0, 8, 4) };
            _btnReveal.Click += delegate { if (_selectedEntry != null) RevealFileRequested?.Invoke(_selectedEntry.FilePath); };
            actionsBar.Controls.Add(_btnReveal);
            if (_enableSignedDebrief)
            {
                _btnSignedDebrief = new DarkButton { Size = UiScale.S(this, 166, 32), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = new Padding(0, 0, 0, 4) };
                _btnSignedDebrief.Click += delegate { if (_selectedEntry != null) SignedDebriefFileRequested?.Invoke(_selectedEntry.FilePath); };
                actionsBar.Controls.Add(_btnSignedDebrief);
            }

            _lblViewerHint = new Label { Dock = DockStyle.Bottom, Height = UiScale.S(this, 18), Font = _fonts.MonoSmall, ForeColor = ApsilPalette.TextMuted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };

            _eventList = new ListBox
            {
                Dock = DockStyle.Fill,
                MinimumSize = new Size(100, 64),
                BackColor = ApsilPalette.BgCanvas,
                ForeColor = ApsilPalette.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = _fonts.MonoSmall,
                IntegralHeight = false
            };
            _eventList.SelectedIndexChanged += OnEventListSelectionChanged;

            _detailContent.Controls.Add(_eventList);
            _detailContent.Controls.Add(actionsBar);
            _detailContent.Controls.Add(_lblViewerHint);
            _detailContent.Controls.Add(evBar);
            _detailContent.Controls.Add(_sparkbar);
            _detailContent.Controls.Add(_metaEditPanel);
            _detailContent.Controls.Add(_lblDetailNote);
            _detailContent.Controls.Add(_lblDetailSubMeta);
            _detailContent.Controls.Add(_lblDetailObs);
            _detailContent.Controls.Add(_lblDetailMeta);
            _detailContent.Controls.Add(dHdr);

            detailHost.Controls.Add(_detailContent);
            detailHost.Controls.Add(_lblEmptyDetail);
            SyncEventChipStates();
            return detailHost;
        }

        private void OnMetaEditKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitMetaEdit(); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; ToggleMetaEditor(false); }
        }

        internal void SetMetadataEditForTest(string customTitle, string note)
        {
            ToggleMetaEditor(true);
            _txtEditTitle.Text = customTitle ?? string.Empty;
            _txtEditNote.Text = note ?? string.Empty;
            CommitMetaEdit();
        }

        private void ToggleMetaEditor(bool open)
        {
            _editingMeta = open && _selectedEntry != null;
            _metaEditPanel.Visible = _editingMeta;
            _lblDetailNote.Visible = !_editingMeta;
            if (_editingMeta)
            {
                _txtEditTitle.Text = _selectedEntry.CustomTitle ?? string.Empty;
                _txtEditNote.Text = _selectedEntry.Note ?? string.Empty;
                _txtEditTitle.Focus();
            }
        }

        private void CommitMetaEdit()
        {
            if (_selectedEntry == null) return;
            string cleanTitle = FlightLogIndex.SanitizeUserText(_txtEditTitle.Text, FlightLogIndex.MaxCustomTitleLength);
            string cleanNote = FlightLogIndex.SanitizeUserText(_txtEditNote.Text, FlightLogIndex.MaxNoteLength);
            _selectedEntry.CustomTitle = cleanTitle;
            _selectedEntry.Note = cleanNote;
            ToggleMetaEditor(false);
            ShowDetail(_selectedEntry);
            _listView.Invalidate();
            EntryMetadataChanged?.Invoke(_selectedEntry.SessionId, cleanTitle, cleanNote);
        }

        private void ShowDetail(FlightLogEntry entry)
        {
            _selectedEntry = entry;
            _editingMeta = false;
            if (_metaEditPanel != null) _metaEditPanel.Visible = false;
            if (_lblDetailNote != null) _lblDetailNote.Visible = true;
            _listView.Invalidate();
            if (entry == null)
            {
                _detailContent.Visible = false;
                _lblEmptyDetail.Visible = true;
                return;
            }
            _lblEmptyDetail.Visible = false;
            _detailContent.Visible = true;

            Color modeCol = ModeColor(entry.Mode);
            _pillDetailMode.SetStatus(entry.Mode, modeCol);
            _pillDetailMode.Size = _pillDetailMode.GetPreferredSize(Size.Empty);
            _lblDetailTitle.Text = entry.DisplayTitle;
            _btnFavToggle.Text = entry.IsFavorite ? "\u2605" : "\u2606";
            _btnFavToggle.Variant = entry.IsFavorite ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            if (_btnDelete != null) _btnDelete.Enabled = true;

            // Full detail header: local date + time slot + duration + size + OCR % (+ deaths)
            string dateSlot = FormatLocalDateTimeSlot(entry.RecordedUtc, entry.EndUtc, entry.DurationSec, _lang);
            string durTxt = FormatLongDuration(entry.DurationSec);
            string deathPart = entry.DeathCount > 0
                ? string.Format(CultureInfo.InvariantCulture, " \u00B7 \u2620 {0} {1}", entry.DeathCount, T("replays_deaths_lbl"))
                : string.Empty;
            _lblDetailMeta.Text = string.Format(CultureInfo.InvariantCulture, "{0} \u00B7 {1} \u00B7 {2} \u00B7 OCR {3:0.0}%{4}",
                dateSlot, durTxt, FormatBytes(entry.SizeBytes, _lang), entry.OcrPct, deathPart);

            // Secondary line: ShipsUsed[] + Race lap summary
            List<string> subParts = new List<string>(3);
            string shipsTxt = FormatShipsSummary(entry, 5);
            if (!string.IsNullOrEmpty(shipsTxt)) subParts.Add(T("replays_ships_lbl") + shipsTxt);
            if (string.Equals(entry.Mode, "RACE", StringComparison.OrdinalIgnoreCase) && entry.RaceLapCount > 0 && entry.RaceBestLapSec.HasValue)
                subParts.Add(string.Format(CultureInfo.InvariantCulture, T("replays_laps_fmt"), entry.RaceLapCount, FormatLapTime(entry.RaceBestLapSec.Value)));
            _lblDetailSubMeta.Text = subParts.Count > 0 ? string.Join(" \u00B7 ", subParts) : (entry.FileName ?? string.Empty);

            if (!string.IsNullOrWhiteSpace(entry.Note))
            {
                _lblDetailNote.Text = "\u270E " + entry.Note;
                _lblDetailNote.ForeColor = ApsilPalette.TextPrimary;
            }
            else
            {
                _lblDetailNote.Text = "\u270E " + T("replays_note_placeholder");
                _lblDetailNote.ForeColor = ApsilPalette.TextMuted;
            }

            List<SparkbarPin> pins = new List<SparkbarPin>();
            if (entry.Events != null)
            {
                for (int i = 0; i < entry.Events.Count; i++)
                {
                    FlightLogEvent ev = entry.Events[i];
                    pins.Add(new SparkbarPin
                    {
                        EventIndex = i,
                        RelSec = ev.RelSec,
                        EndRelSec = ev.EndRelSec,
                        Kind = ev.Kind,
                        Label = ev.Label,
                        IsManualBookmark = ev.IsManualBookmark
                    });
                }
            }
            _sparkbar.SetData(Math.Max(1.0, entry.DurationSec), pins);
            UpdateObsVideoMatchUi(entry);
            PopulateEvents();
        }

        private void PopulateEvents()
        {
            _visibleEvents.Clear();
            _eventList.BeginUpdate();
            _eventList.Items.Clear();
            if (_selectedEntry != null && _selectedEntry.Events != null)
            {
                for (int i = 0; i < _selectedEntry.Events.Count; i++)
                {
                    FlightLogEvent ev = _selectedEntry.Events[i];
                    if (_eventKindFilter != "all" && !string.Equals(ev.Kind, _eventKindFilter, StringComparison.OrdinalIgnoreCase)) continue;
                    _visibleEvents.Add(ev);
                    _eventList.Items.Add(FormatEventRow(ev, _lang));
                }
            }
            _eventList.EndUpdate();
            _sparkbar.KindFilter = _eventKindFilter;
            _lblEventDetail.Text = _visibleEvents.Count == 0
                ? (_lang == "fr" ? "Aucun jalon dans cette catégorie." : "No events in this filter.")
                : string.Format(CultureInfo.InvariantCulture, "{0} " + (_lang == "fr" ? "jalon(s)" : "event(s)"), _visibleEvents.Count);
        }

        private void OnSparkbarEventSelected(int rawEventIndex)
        {
            if (_selectedEntry == null || _selectedEntry.Events == null || rawEventIndex < 0 || rawEventIndex >= _selectedEntry.Events.Count) return;
            FlightLogEvent target = _selectedEntry.Events[rawEventIndex];
            _lblEventDetail.Text = FormatEventRow(target, _lang);
            int idx = _visibleEvents.IndexOf(target);
            if (idx >= 0 && idx < _eventList.Items.Count)
            {
                _suppressEvents = true;
                _eventList.SelectedIndex = idx;
                _suppressEvents = false;
            }
        }

        private void OnEventListSelectionChanged(object sender, EventArgs e)
        {
            if (_suppressEvents || _eventList.SelectedIndex < 0 || _eventList.SelectedIndex >= _visibleEvents.Count) return;
            FlightLogEvent ev = _visibleEvents[_eventList.SelectedIndex];
            _lblEventDetail.Text = FormatEventRow(ev, _lang);
            if (_selectedEntry != null && _selectedEntry.Events != null)
            {
                int raw = _selectedEntry.Events.IndexOf(ev);
                if (raw >= 0) _sparkbar.SelectedEventIndex = raw;
            }
        }

        private DarkButton MakeChip(string text, EventHandler onClick)
        {
            DarkButton b = new DarkButton { Text = text, Height = UiScale.S(this, 24), Width = Math.Max(UiScale.S(this, 44), TextRenderer.MeasureText(text, _fonts.BodySmall).Width + UiScale.S(this, 16)), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, Margin = new Padding(0, 1, 4, 2), ColorblindMode = _colorblind };
            b.Click += onClick;
            return b;
        }

        private void ResizeChip(DarkButton b)
        {
            if (b == null) return;
            b.Height = UiScale.S(this, 24);
            b.Width = Math.Max(UiScale.S(this, 44), TextRenderer.MeasureText(b.Text ?? string.Empty, _fonts.BodySmall).Width + UiScale.S(this, 16));
        }

        private void SyncChipStates()
        {
            _btnAll.Variant = (_modeFilter == "ALL" && !_combatOnly && !_favoritesOnly) ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnPu.Variant = _modeFilter == "PU" ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnAc.Variant = _modeFilter == "AC" ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnRace.Variant = _modeFilter == "RACE" ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnFps.Variant = _modeFilter == "FPS" ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnCombat.Variant = _combatOnly ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnFavs.Variant = _favoritesOnly ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
        }

        private void SyncEventChipStates()
        {
            _btnEvAll.Variant = _eventKindFilter == "all" ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnEvCombat.Variant = _eventKindFilter == "combat" ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnEvDeath.Variant = _eventKindFilter == "death" ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnEvBm.Variant = _eventKindFilter == "bookmark" ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnEvTrans.Variant = _eventKindFilter == "transition" ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
        }

        public void ApplyLocale(string lang, bool colorblind) { ApplyLocale(lang, colorblind, _signedDebriefLabel); }

        public void ApplyLocale(string lang, bool colorblind, string signedDebriefLabel)
        {
            _lang = UiStrings.NormalizeLang(lang);
            _colorblind = colorblind;
            _signedDebriefLabel = signedDebriefLabel ?? string.Empty;
            _suppressEvents = true;
            _cmbSort.Items.Clear();
            _cmbSort.Items.AddRange(new object[] { T("replays_sort_recent"), T("replays_sort_duration"), T("replays_sort_size") });
            _cmbSort.SelectedIndex = _sortBy == "duration" ? 1 : (_sortBy == "size" ? 2 : 0);
            _suppressEvents = false;

            _toolTip.SetToolTip(_lblCount, T("replays_index_badge"));
            _toolTip.SetToolTip(_btnRefresh, T("replays_index_badge"));
            _toolTip.SetToolTip(_txtSearch, T("replays_search_tip"));
            _toolTip.SetToolTip(_lblDetailNote, T("replays_edit_meta_tip"));
            _toolTip.SetToolTip(_btnFavToggle, T("replays_fav_tip"));
            _toolTip.SetToolTip(_lblViewerHint, T("replays_drag_hint"));

            _lblEmptyDetail.Text = T("replays_empty_detail");
            _lblEditTitle.Text = T("replays_title_lbl");
            _lblEditNote.Text = T("replays_note_lbl");
            if (_btnCreateSessionFolder != null)
            {
                _btnCreateSessionFolder.Text = T("replays_create_session_btn");
                _btnCreateSessionFolder.Width = Math.Max(UiScale.S(this, 205), TextRenderer.MeasureText(_btnCreateSessionFolder.Text, _fonts.Button).Width + UiScale.S(this, 24));
                _btnCreateSessionFolder.ColorblindMode = _colorblind;
                _toolTip.SetToolTip(_btnCreateSessionFolder, T("replays_create_session_tip"));
            }
            if (_btnSignedDebrief != null) { _btnSignedDebrief.Text = _signedDebriefLabel; _btnSignedDebrief.ColorblindMode = _colorblind; }
            _btnFolder.Text = T("replays_folder");
            _btnReveal.Text = T("replays_reveal");
            _btnRefresh.Text = T("replays_refresh");
            _btnDelete.Text = T("replays_delete");
            _lblViewerHint.Text = T("replays_drag_badge");
            _btnAll.Text = T("replays_all");
            _btnRace.Text = T("replays_race");
            _btnFavs.Text = T("replays_favs");
            _btnEvAll.Text = T("replays_ev_all");
            _btnEvDeath.Text = "\u2620 " + T("replays_ev_death");
            _btnEvTrans.Text = T("replays_ev_trans");
            foreach (DarkButton b in new DarkButton[] { _btnAll, _btnPu, _btnAc, _btnRace, _btnFps, _btnCombat, _btnFavs, _btnEvAll, _btnEvCombat, _btnEvDeath, _btnEvBm, _btnEvTrans })
            {
                ResizeChip(b);
                b.ColorblindMode = _colorblind;
            }
            _sparkbar.ColorblindMode = _colorblind;
            foreach (DarkButton b in new DarkButton[] { _btnFavToggle, _btnFolder, _btnReveal, _btnRefresh, _btnDelete, _btnMetaSave, _btnMetaCancel })
                if (b != null) b.ColorblindMode = _colorblind;
            _cmbSort.ColorblindMode = _colorblind;
            LayoutTopBar();
            RebuildList();
        }

        private void SafeSetSplitter()
        {
            try { if (_split.Width > 360) _split.SplitterDistance = Math.Max(220, Math.Min(_split.Width - 260, (int)(_split.Width * 0.43))); } catch { }
        }

        private string BucketLabel(string iso)
        {
            bool fr = _lang == "fr";
            if (!TryParseLocal(iso, out DateTime localDt)) return fr ? "Plus ancien" : "Older";
            TimeSpan age = DateTime.Now.Date - localDt.Date;
            if (age.TotalDays <= 0) return fr ? "Aujourd'hui" : "Today";
            if (age.TotalDays <= 1) return fr ? "Hier" : "Yesterday";
            if (age.TotalDays <= 7) return fr ? "Cette semaine" : "This week";
            return fr ? "Plus ancien" : "Older";
        }

        private static bool TryParseLocal(string iso, out DateTime localDt)
        {
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime utc))
            {
                localDt = utc.ToLocalTime();
                return true;
            }
            localDt = DateTime.MinValue;
            return false;
        }

        private static string FormatLocalHhMm(string iso) =>
            TryParseLocal(iso, out DateTime dt) ? dt.ToString("HH:mm", CultureInfo.InvariantCulture) : string.Empty;

        private static string FormatLocalDateTimeSlot(string startIso, string endIso, double durationSec, string lang)
        {
            if (!TryParseLocal(startIso, out DateTime startLocal)) return "--";
            if (!TryParseLocal(endIso, out DateTime endLocal) || endLocal < startLocal)
                endLocal = startLocal.AddSeconds(Math.Max(0.0, durationSec));
            string dateFmt = string.Equals(lang, "fr", StringComparison.OrdinalIgnoreCase) ? "dd/MM/yyyy" : "yyyy-MM-dd";
            return string.Format(CultureInfo.InvariantCulture, "{0} \u00B7 {1}\u2013{2}",
                startLocal.ToString(dateFmt, CultureInfo.InvariantCulture),
                startLocal.ToString("HH:mm", CultureInfo.InvariantCulture),
                endLocal.ToString("HH:mm", CultureInfo.InvariantCulture));
        }

        private static string FormatLongDuration(double sec)
        {
            int s = Math.Max(0, (int)Math.Round(sec));
            int h = s / 3600, m = (s % 3600) / 60, r = s % 60;
            if (h > 0) return string.Format(CultureInfo.InvariantCulture, "{0}h{1:00}m{2:00}s", h, m, r);
            if (m > 0) return string.Format(CultureInfo.InvariantCulture, "{0}m{1:00}s", m, r);
            return string.Format(CultureInfo.InvariantCulture, "{0}s", r);
        }

        private static string FormatLapTime(double sec)
        {
            int m = (int)Math.Floor(sec / 60.0);
            double rem = sec - m * 60.0;
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00.0}", m, rem);
        }

        private static string FormatRaceCompact(int laps, double bestSec, string lang)
        {
            bool fr = string.Equals(lang, "fr", StringComparison.OrdinalIgnoreCase);
            return string.Format(CultureInfo.InvariantCulture, "{0} {1} \u00B7 {2}", laps, fr ? (laps > 1 ? "tours" : "tour") : (laps > 1 ? "laps" : "lap"), FormatLapTime(bestSec));
        }

        private static string FormatShipsSummary(FlightLogEntry entry, int maxShown)
        {
            if (entry.ShipsUsed != null && entry.ShipsUsed.Count > 0)
            {
                if (entry.ShipsUsed.Count <= maxShown) return string.Join(", ", entry.ShipsUsed);
                List<string> head = entry.ShipsUsed.GetRange(0, maxShown);
                return string.Join(", ", head) + " +" + (entry.ShipsUsed.Count - maxShown).ToString(CultureInfo.InvariantCulture);
            }
            return FlightLogIndex.CleanShipDisplayName(entry.ShipCode);
        }

        public static string FormatEventRow(FlightLogEvent ev, string lang)
        {
            if (ev == null) return string.Empty;
            bool fr = string.Equals(lang, "fr", StringComparison.OrdinalIgnoreCase);
            string time = ev.EndRelSec.HasValue && ev.EndRelSec.Value > ev.RelSec + 0.5
                ? (SparkbarControl.FormatMmSs(ev.RelSec) + "\u2013" + SparkbarControl.FormatMmSs(ev.EndRelSec.Value))
                : SparkbarControl.FormatMmSs(ev.RelSec);

            string detail = ev.Detail ?? string.Empty;
            if (string.Equals(ev.Kind, "bookmark", StringComparison.OrdinalIgnoreCase))
            {
                string prefix = ev.IsManualBookmark ? "\u2605 " : string.Empty;
                return time + "  " + prefix + "[BM]  " + (ev.Label ?? "BOOKMARK");
            }
            if (string.Equals(ev.Kind, "death", StringComparison.OrdinalIgnoreCase))
            {
                string lbl = string.Equals(ev.Label, "ACTOR_DOWNED", StringComparison.OrdinalIgnoreCase)
                    ? (fr ? "Incapacité (Downed)" : "Actor Downed")
                    : (fr ? "Mort (Actor Dead)" : "Actor Dead");
                return time + "  [\u2620]  " + lbl;
            }
            if (detail.StartsWith("EPISODE|", StringComparison.Ordinal))
            {
                string[] p = detail.Split('|');
                if (p.Length >= 9)
                {
                    bool isFps = string.Equals(p[1], "fps", StringComparison.OrdinalIgnoreCase);
                    int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int dur);
                    int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int hull);
                    int.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int shld);
                    int.TryParse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out int mInc);
                    int.TryParse(p[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out int mLock);
                    int.TryParse(p[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out int cm);
                    int.TryParse(p[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out int fps);
                    List<string> bits = new List<string>(4);
                    if (dur >= 1) bits.Add(FormatLongDuration(dur));
                    if (isFps) bits.Add(fps.ToString(CultureInfo.InvariantCulture) + (fr ? " impacts" : " hits"));
                    else
                    {
                        if (hull > 0) bits.Add(fr ? "coque touchée" : "hull hit");
                        if (shld > 0) bits.Add(shld.ToString(CultureInfo.InvariantCulture) + (fr ? " bouclier" : " shield"));
                        int misl = mInc + mLock;
                        if (misl > 0) bits.Add(misl.ToString(CultureInfo.InvariantCulture) + (fr ? (misl > 1 ? " missiles" : " missile") : (misl > 1 ? " missiles" : " missile")));
                        if (cm > 0) bits.Add(cm.ToString(CultureInfo.InvariantCulture) + " CM");
                    }
                    string head = isFps ? (fr ? "Combat FPS" : "FPS combat") : (fr ? "Combat vaisseau" : "Ship combat");
                    string body = bits.Count > 0 ? (head + " (" + string.Join(" \u00B7 ", bits) + ")") : head;
                    return time + "  [\u2694]  " + body;
                }
            }
            if (detail.StartsWith("MILESTONE|", StringComparison.Ordinal))
            {
                string[] p = detail.Split('|');
                if (p.Length >= 2)
                {
                    if (p[1] == "qt") return time + "  [QT]  " + (p.Length >= 3 && !string.IsNullOrEmpty(p[2]) ? ("QT \u2192 " + p[2]) : "Quantum Travel");
                    if (p[1] == "takeoff") return time + "  [PU]  " + (fr ? "Décollage" : "Takeoff");
                    if (p[1] == "landing") return time + "  [PU]  " + (fr ? "Atterrissage" : "Landing");
                    if (p[1] == "on_foot") return time + "  [FPS]  " + (fr ? "Passage à pied" : "On-foot");
                    if (p[1] == "eva") return time + "  [EVA]  " + (fr ? "Sortie EVA" : "EVA");
                    if (p[1] == "seated") return time + "  [SHIP]  " + (p.Length >= 3 && !string.IsNullOrEmpty(p[2]) ? p[2] : (fr ? "Embarquement" : "Boarded"));
                    if (p[1] == "ship" && p.Length >= 4) return time + "  [SHIP]  " + p[2] + " \u2192 " + p[3];
                    if (p[1] == "loc" && p.Length >= 4) return time + "  [LOC]  " + p[2] + " \u2192 " + p[3];
                }
            }
            return time + "  [" + (ev.Kind ?? string.Empty).ToUpperInvariant() + "]  " + (ev.Label ?? string.Empty);
        }
    }
}

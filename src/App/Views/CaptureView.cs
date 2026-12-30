using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Views
{
    public sealed class CaptureView : UserControl
    {
        private readonly ApsilFonts _fonts;
        private readonly bool _allowAdvancedCapture;
        private readonly bool _enableSignedDebrief;
        private string _lang = "en", _latestFilePath = string.Empty, _signedDebriefShortLabel = string.Empty, _localAlias = string.Empty;
        private bool _colorblind, _suppressEvents, _isRunning, _instantReplayEnabled, _transitionBusy, _moveOverlayActive;

        private PreFlightRackControl _preFlightRack;
        private DarkPill _pillRsiSafe;
        private DarkCardPanel _heroCard, _rsiCard, _lastSessionCard;
        private TableLayoutPanel _heroActionsRow;
        private Label _lblLastSaved, _lblLatestMeta, _lblAutoRecOverlayWarn, _lblViewerHint;
        private DarkButton _btnStartStop, _btnInstantReplay, _btnBookmark, _btnFormationLap, _btnShareExport, _btnResetOverlayPos, _btnCallsign;
        private DarkButton _btnLatestViewer, _btnLatestShare, _btnLatestDebrief, _btnOpenReplays;
        private DarkToggleSwitch _tglAutoRecord, _tglOverlay, _tglMinTray, _tglMoveOverlay;

        public event EventHandler StartStopRequested, SaveReplayRequested, BookmarkRequested, FormationLapRequested, ShareExportRequested, EnableUserCfgRequested, OptionsChanged, ResetOverlayPositionsRequested, OpenViewerRequested, OpenReplaysRequested, AllSystemsGoReached, EditCallsignRequested;
        public event Action<string> TestGrpcRequested, PassphraseChanged, SignedDebriefFileRequested, ShareExportFileRequested;
        public event Action<bool> MoveOverlayChanged;

        public CaptureView(ApsilFonts fonts, string lang, bool colorblind)
            : this(fonts, lang, colorblind, false, false)
        {
        }

        public CaptureView(ApsilFonts fonts, string lang, bool colorblind, bool allowAdvancedCapture, bool enableSignedDebrief = false, string signedDebriefShortLabel = "")
        {
            _fonts = fonts; _lang = UiStrings.NormalizeLang(lang); _colorblind = colorblind; _allowAdvancedCapture = allowAdvancedCapture; _enableSignedDebrief = enableSignedDebrief; _signedDebriefShortLabel = signedDebriefShortLabel ?? string.Empty;
            BackColor = ApsilPalette.BgCanvas; ForeColor = ApsilPalette.TextPrimary; Font = _fonts.Body;
            Dock = DockStyle.Fill; AutoScroll = true; Padding = new Padding(18, 14, 18, 14);
            BuildLayout(); ApplyLocale(_lang, _colorblind);
        }

        private string T(string key) { return UiStrings.Get(_lang, key); }

        private void BuildLayout()
        {
            TableLayoutPanel stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, BackColor = ApsilPalette.BgCanvas, Margin = Padding.Empty };
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // 1. 3-LED Pre-Flight Checklist Rack + 2 opt-in pills
            _preFlightRack = new PreFlightRackControl(_fonts, _lang, _colorblind) { Margin = new Padding(0, 0, 0, 12) };
            _preFlightRack.EnableUserCfgRequested += delegate { EnableUserCfgRequested?.Invoke(this, EventArgs.Empty); };
            _preFlightRack.TestGrpcRequested += delegate(string p) { TestGrpcRequested?.Invoke(p); };
            _preFlightRack.PassphraseChanged += delegate(string p) { if (!_suppressEvents) PassphraseChanged?.Invoke(p); };
            _preFlightRack.AllSystemsGoReached += delegate { AllSystemsGoReached?.Invoke(this, EventArgs.Empty); };
            AddRow(stack, _preFlightRack);

            // 2. Hero capture card
            _heroCard = new DarkCardPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, CardPadding = 16, Margin = new Padding(0, 0, 0, 12), TitleFont = _fonts.DisplaySection, CardBackColor = ApsilPalette.Surface1, BorderColor = ApsilPalette.Border };
            TableLayoutPanel heroStack = MakeAutoStack();

            _heroActionsRow = new TableLayoutPanel { ColumnCount = _allowAdvancedCapture ? 4 : 3, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 12), BackColor = Color.Transparent };
            _heroActionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            if (_allowAdvancedCapture) _heroActionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 134F));
            _heroActionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 128F));
            _heroActionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126F));

            _btnStartStop = new DarkButton { Dock = DockStyle.Fill, MinimumSize = new Size(180, 52), Variant = DarkButtonVariant.Primary, Font = _fonts.DisplayHero, ColorblindMode = _colorblind, CornerRadius = 6, Margin = new Padding(0, 0, 8, 0) };
            _btnStartStop.Click += delegate { StartStopRequested?.Invoke(this, EventArgs.Empty); };
            _btnInstantReplay = new DarkButton { Dock = DockStyle.Fill, MinimumSize = new Size(120, 52), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, Enabled = false, Visible = _allowAdvancedCapture, ColorblindMode = _colorblind, Margin = new Padding(0, 0, 8, 0) };
            _btnInstantReplay.Click += delegate { SaveReplayRequested?.Invoke(this, EventArgs.Empty); };
            _btnBookmark = new DarkButton { Dock = DockStyle.Fill, MinimumSize = new Size(116, 52), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, Enabled = false, ColorblindMode = _colorblind, Margin = new Padding(0, 0, 8, 0) };
            _btnBookmark.Click += delegate { BookmarkRequested?.Invoke(this, EventArgs.Empty); };
            _btnFormationLap = new DarkButton { Dock = DockStyle.Fill, MinimumSize = new Size(114, 52), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, Enabled = false, ColorblindMode = _colorblind, Margin = Padding.Empty };
            _btnFormationLap.Click += delegate { FormationLapRequested?.Invoke(this, EventArgs.Empty); };

            int hCol = 0;
            _heroActionsRow.Controls.Add(_btnStartStop, hCol++, 0);
            if (_allowAdvancedCapture) _heroActionsRow.Controls.Add(_btnInstantReplay, hCol++, 0);
            _heroActionsRow.Controls.Add(_btnBookmark, hCol++, 0);
            _heroActionsRow.Controls.Add(_btnFormationLap, hCol, 0);
            AddRow(heroStack, _heroActionsRow);

            TableLayoutPanel togglesRow = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 10), BackColor = Color.Transparent };
            togglesRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F));
            togglesRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));
            togglesRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));
            _tglAutoRecord = MakeToggle(); _tglOverlay = MakeToggle(); _tglMinTray = MakeToggle();
            _tglAutoRecord.CheckedChanged += delegate { UpdateAutoRecOverlayWarning(); };
            togglesRow.Controls.Add(_tglAutoRecord, 0, 0); togglesRow.Controls.Add(_tglOverlay, 1, 0); togglesRow.Controls.Add(_tglMinTray, 2, 0);
            AddRow(heroStack, togglesRow);

            TableLayoutPanel overlayRow = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, BackColor = Color.Transparent };
            overlayRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            overlayRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _tglMoveOverlay = new DarkToggleSwitch { Dock = DockStyle.Fill, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextPrimary, ColorblindMode = _colorblind, Margin = new Padding(0, 3, 12, 2), MinimumSize = new Size(140, 26) };
            _tglMoveOverlay.CheckedChanged += delegate { _moveOverlayActive = _tglMoveOverlay.Checked; UpdateAutoRecOverlayWarning(); if (!_suppressEvents) MoveOverlayChanged?.Invoke(_tglMoveOverlay.Checked); };
            _btnResetOverlayPos = new DarkButton { AutoSize = false, Size = new Size(156, 30), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, ColorblindMode = _colorblind, Margin = new Padding(0, 1, 0, 1) };
            _btnResetOverlayPos.Click += delegate { ResetOverlayPositionsRequested?.Invoke(this, EventArgs.Empty); };
            overlayRow.Controls.Add(_tglMoveOverlay, 0, 0); overlayRow.Controls.Add(_btnResetOverlayPos, 1, 0);
            AddRow(heroStack, overlayRow);

            _lblAutoRecOverlayWarn = new Label { Dock = DockStyle.Top, AutoSize = true, Font = _fonts.BodySmall, ForeColor = ApsilPalette.WarnColor(_colorblind), Visible = false, Margin = new Padding(0, 6, 0, 0) };
            AddRow(heroStack, _lblAutoRecOverlayWarn);

            _heroCard.Controls.Add(heroStack);
            AddRow(stack, _heroCard);

            // 3. Dedicated RSI compliance & OCR-only export bar
            _rsiCard = new DarkCardPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, CardPadding = 12, Margin = new Padding(0, 0, 0, 12), CardBackColor = ApsilPalette.Surface1, BorderColor = ApsilPalette.Border };
            TableLayoutPanel rsiStack = MakeAutoStack();
            TableLayoutPanel rsiRow = new TableLayoutPanel { ColumnCount = 4, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, BackColor = Color.Transparent };
            rsiRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rsiRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rsiRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rsiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _btnShareExport = new DarkButton { Size = new Size(276, 34), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = new Padding(0, 0, 10, 0) };
            _btnShareExport.Click += delegate { ShareExportRequested?.Invoke(this, EventArgs.Empty); };
            _pillRsiSafe = new DarkPill { Font = _fonts.Pill, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 10, 4) };
            _btnCallsign = new DarkButton { Size = new Size(176, 26), Variant = DarkButtonVariant.Ghost, Font = _fonts.MonoSmall, ColorblindMode = _colorblind, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 8, 3) };
            _btnCallsign.Click += delegate { EditCallsignRequested?.Invoke(this, EventArgs.Empty); };
            _lblLastSaved = new Label { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleRight, Font = _fonts.MonoSmall, ForeColor = ApsilPalette.TextMuted, AutoEllipsis = true, Margin = new Padding(0, 6, 0, 4) };
            rsiRow.Controls.Add(_btnShareExport, 0, 0); rsiRow.Controls.Add(_pillRsiSafe, 1, 0); rsiRow.Controls.Add(_btnCallsign, 2, 0); rsiRow.Controls.Add(_lblLastSaved, 3, 0);
            _lblViewerHint = new Label { Dock = DockStyle.Top, AutoSize = true, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextMuted, Margin = new Padding(0, 6, 0, 0) };
            AddRow(rsiStack, rsiRow);
            AddRow(rsiStack, _lblViewerHint);
            _rsiCard.Controls.Add(rsiStack);
            AddRow(stack, _rsiCard);

            // 4. Compact "Dernière session" mini-card linking directly to latest export/Replays
            _lastSessionCard = new DarkCardPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, CardPadding = 12, Margin = new Padding(0, 0, 0, 4), TitleFont = _fonts.DisplaySection, CardBackColor = ApsilPalette.Surface1, BorderColor = ApsilPalette.Border };
            TableLayoutPanel latestRow = new TableLayoutPanel { ColumnCount = _enableSignedDebrief ? 5 : 4, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, BackColor = Color.Transparent };
            latestRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            latestRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            latestRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            if (_enableSignedDebrief) latestRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            latestRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _lblLatestMeta = new Label { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Font = _fonts.MonoSmall, ForeColor = ApsilPalette.TextSecondary, AutoEllipsis = true, Margin = new Padding(0, 4, 10, 4) };
            _btnLatestViewer = new DarkButton { Size = new Size(96, 28), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, ColorblindMode = _colorblind, Margin = new Padding(0, 0, 6, 0) };
            _btnLatestViewer.Click += delegate { OpenViewerRequested?.Invoke(this, EventArgs.Empty); };
            _btnLatestShare = new DarkButton { Size = new Size(126, 28), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, ColorblindMode = _colorblind, Margin = new Padding(0, 0, 6, 0), Enabled = false };
            _btnLatestShare.Click += delegate { if (!string.IsNullOrEmpty(_latestFilePath)) ShareExportFileRequested?.Invoke(_latestFilePath); };
            int colIdx = 0;
            latestRow.Controls.Add(_lblLatestMeta, colIdx++, 0);
            latestRow.Controls.Add(_btnLatestViewer, colIdx++, 0);
            latestRow.Controls.Add(_btnLatestShare, colIdx++, 0);
            if (_enableSignedDebrief)
            {
                _btnLatestDebrief = new DarkButton { Size = new Size(116, 28), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, ColorblindMode = _colorblind, Margin = new Padding(0, 0, 6, 0), Enabled = false };
                _btnLatestDebrief.Click += delegate { if (!string.IsNullOrEmpty(_latestFilePath)) SignedDebriefFileRequested?.Invoke(_latestFilePath); };
                latestRow.Controls.Add(_btnLatestDebrief, colIdx++, 0);
            }
            _btnOpenReplays = new DarkButton { Size = new Size(96, 28), Variant = DarkButtonVariant.Primary, Font = _fonts.BodySmall, ColorblindMode = _colorblind, Margin = Padding.Empty };
            _btnOpenReplays.Click += delegate { OpenReplaysRequested?.Invoke(this, EventArgs.Empty); };
            latestRow.Controls.Add(_btnOpenReplays, colIdx, 0);
            _lastSessionCard.Controls.Add(latestRow);
            AddRow(stack, _lastSessionCard);

            Controls.Add(stack);
            ApplyScaledSizes();
        }

        public void ApplyUiScale()
        {
            _preFlightRack.ApplyUiScale();
            ApplyScaledSizes();
            PerformLayout();
        }

        private void ApplyScaledSizes()
        {
            if (_heroActionsRow != null && _allowAdvancedCapture && _heroActionsRow.ColumnStyles.Count >= 4)
            { _heroActionsRow.ColumnStyles[1].Width = UiScale.S(this, 134); _heroActionsRow.ColumnStyles[2].Width = UiScale.S(this, 128); _heroActionsRow.ColumnStyles[3].Width = UiScale.S(this, 126); }
            else if (_heroActionsRow != null && _heroActionsRow.ColumnStyles.Count >= 3)
            { _heroActionsRow.ColumnStyles[1].Width = UiScale.S(this, 128); _heroActionsRow.ColumnStyles[2].Width = UiScale.S(this, 126); }
            int btnMinH = UiScale.S(this, 50);
            if (_btnStartStop != null) _btnStartStop.MinimumSize = new Size(UiScale.S(this, 180), btnMinH);
            if (_btnInstantReplay != null) _btnInstantReplay.MinimumSize = new Size(UiScale.S(this, 120), btnMinH);
            if (_btnBookmark != null) _btnBookmark.MinimumSize = new Size(UiScale.S(this, 116), btnMinH);
            if (_btnFormationLap != null) _btnFormationLap.MinimumSize = new Size(UiScale.S(this, 114), btnMinH);
            if (_btnShareExport != null) _btnShareExport.Size = UiScale.S(this, 276, 34);
            if (_btnResetOverlayPos != null) _btnResetOverlayPos.Size = new Size(Math.Max(UiScale.S(this, 144), _btnResetOverlayPos.GetPreferredSize(Size.Empty).Width + UiScale.S(this, 18)), UiScale.S(this, 30));
            if (_pillRsiSafe != null) _pillRsiSafe.Size = _pillRsiSafe.GetPreferredSize(Size.Empty);
            if (_btnCallsign != null) _btnCallsign.Size = new Size(Math.Max(UiScale.S(this, 148), _btnCallsign.GetPreferredSize(Size.Empty).Width + UiScale.S(this, 14)), UiScale.S(this, 26));
            if (_btnLatestViewer != null) _btnLatestViewer.Size = UiScale.S(this, 96, 28);
            if (_btnLatestShare != null) _btnLatestShare.Size = UiScale.S(this, 126, 28);
            if (_btnLatestDebrief != null) _btnLatestDebrief.Size = UiScale.S(this, 116, 28);
            if (_btnOpenReplays != null) _btnOpenReplays.Size = UiScale.S(this, 96, 28);
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            ApplyUiScale();
            base.OnDpiChangedAfterParent(e);
        }

        private static TableLayoutPanel MakeAutoStack()
        {
            TableLayoutPanel t = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, BackColor = Color.Transparent };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            return t;
        }

        private DarkToggleSwitch MakeToggle()
        {
            DarkToggleSwitch sw = new DarkToggleSwitch { Dock = DockStyle.Fill, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextPrimary, ColorblindMode = _colorblind, Margin = new Padding(0, 2, 10, 2), MinimumSize = new Size(120, 26) };
            sw.CheckedChanged += delegate { if (!_suppressEvents) OptionsChanged?.Invoke(this, EventArgs.Empty); };
            return sw;
        }

        private static void AddRow(TableLayoutPanel stack, Control c) { int idx = stack.RowCount++; stack.RowStyles.Add(new RowStyle(SizeType.AutoSize)); stack.Controls.Add(c, 0, idx); }

        private void UpdateAutoRecOverlayWarning()
        {
            if (_lblAutoRecOverlayWarn == null) return;
            bool show = _tglAutoRecord != null && _tglAutoRecord.Checked && _moveOverlayActive;
            _lblAutoRecOverlayWarn.Text = "\u26A0 " + T("auto_rec_paused_overlay");
            _lblAutoRecOverlayWarn.ForeColor = ApsilPalette.WarnColor(_colorblind);
            _lblAutoRecOverlayWarn.Visible = show;
        }

        public void ApplyConfig(ClientConfig cfg)
        {
            if (cfg == null) return;
            _suppressEvents = true;
            try
            {
                _preFlightRack.ApplyConfig(cfg);
                _localAlias = (cfg.Output != null && !string.IsNullOrWhiteSpace(cfg.Output.LocalPlayerAlias)) ? OutputConfig.SanitizePlayerAlias(cfg.Output.LocalPlayerAlias) : string.Empty;
                UpdateCallsignButton();
                _tglAutoRecord.Checked = cfg.Output != null && cfg.Output.AutoRecordOnInGame;
                _tglOverlay.Checked = cfg.Overlay != null && cfg.Overlay.Enabled;
                _tglMinTray.Checked = cfg.Overlay != null && cfg.Overlay.MinimizeToTray;
                _moveOverlayActive = cfg.Overlay != null && !cfg.Overlay.ClickThrough;
                _tglMoveOverlay.Checked = _moveOverlayActive;
            }
            finally { _suppressEvents = false; }
            UpdateAutoRecOverlayWarning();
        }

        public void SetMoveOverlay(bool active)
        {
            _suppressEvents = true;
            try { _moveOverlayActive = active; _tglMoveOverlay.Checked = active; }
            finally { _suppressEvents = false; }
            UpdateAutoRecOverlayWarning();
        }

        public void ReadOptionsInto(ClientConfig cfg)
        {
            if (cfg == null) return;
            cfg.Output.AutoRecordOnInGame = _tglAutoRecord.Checked;
            cfg.Overlay.Enabled = _tglOverlay.Checked;
            cfg.Overlay.MinimizeToTray = _tglMinTray.Checked;
            cfg.Grpc.Passphrase = _preFlightRack.Passphrase;
        }

        public void SetRunningState(bool isRunning, bool instantReplayEnabled)
        {
            _isRunning = isRunning;
            _instantReplayEnabled = instantReplayEnabled;
            _preFlightRack.SetRunningState(isRunning);
            if (!_transitionBusy)
            {
                _btnStartStop.Text = (isRunning ? T("btn_stop") : T("btn_start")).ToUpperInvariant();
                _btnStartStop.Variant = isRunning ? DarkButtonVariant.Danger : DarkButtonVariant.Primary;
                _btnStartStop.Enabled = true;
            }
            _btnInstantReplay.Visible = _allowAdvancedCapture;
            _btnInstantReplay.Enabled = !_transitionBusy && _allowAdvancedCapture && isRunning && instantReplayEnabled;
            _btnBookmark.Enabled = !_transitionBusy && isRunning;
            if (_btnFormationLap != null) _btnFormationLap.Enabled = !_transitionBusy && isRunning;
            _tglAutoRecord.Enabled = !_transitionBusy && !isRunning;
            if (_btnCallsign != null) _btnCallsign.Enabled = !_transitionBusy && !isRunning;
        }

        public void SetTransitionBusy(bool busy, string label = null)
        {
            _transitionBusy = busy;
            _btnStartStop.Enabled = !busy;
            _btnStartStop.Text = busy && !string.IsNullOrEmpty(label)
                ? label.ToUpperInvariant()
                : (_isRunning ? T("btn_stop") : T("btn_start")).ToUpperInvariant();
            _btnStartStop.Variant = _isRunning ? DarkButtonVariant.Danger : DarkButtonVariant.Primary;
            _btnInstantReplay.Enabled = !busy && _allowAdvancedCapture && _isRunning && _instantReplayEnabled;
            _btnBookmark.Enabled = !busy && _isRunning;
            if (_btnFormationLap != null) _btnFormationLap.Enabled = !busy && _isRunning;
            _tglAutoRecord.Enabled = !busy && !_isRunning;
        }

        public void SetShareExportBusy(bool busy)
        {
            _btnShareExport.Enabled = !busy;
            _btnLatestShare.Enabled = !busy && !string.IsNullOrEmpty(_latestFilePath);
            if (_btnLatestDebrief != null) _btnLatestDebrief.Enabled = !busy && !string.IsNullOrEmpty(_latestFilePath);
            _btnShareExport.Text = busy ? T("capture_busy_export") : T("capture_share_export");
        }

        public void SetUserCfgStatus(UserCfgInspection ins) => _preFlightRack.SetUserCfgStatus(ins);
        public void SetGrpcTestResult(string text, Color color, bool busy) => _preFlightRack.SetGrpcTestResult(text, color, busy);
        public void SetClockSyncStatus(string summary) => _preFlightRack.SetClockSyncStatus(summary);
        public void SetLastSavedNotice(string fileName) { _lblLastSaved.Text = string.IsNullOrEmpty(fileName) ? string.Empty : fileName; }

        public void SetLatestReplay(FlightLogEntry entry)
        {
            if (entry == null)
            {
                _latestFilePath = string.Empty;
                _lblLatestMeta.Text = T("capture_no_sessions");
                _btnLatestShare.Enabled = false;
                if (_btnLatestDebrief != null) _btnLatestDebrief.Enabled = false;
                return;
            }
            _latestFilePath = entry.FilePath ?? string.Empty;
            _btnLatestShare.Enabled = !string.IsNullOrEmpty(_latestFilePath);
            if (_btnLatestDebrief != null) _btnLatestDebrief.Enabled = !string.IsNullOrEmpty(_latestFilePath);
            _lblLatestMeta.Text = string.Format(CultureInfo.InvariantCulture, "[{0}] {1} \u00B7 {2} \u00B7 {3} \u00B7 OCR {4:0}%",
                entry.Mode,
                entry.DisplayTitle,
                SparkbarControl.FormatMmSs(entry.DurationSec),
                ReplaysView.FormatBytes(entry.SizeBytes, _lang),
                entry.OcrPct);
        }

        public void UpdateSnapshot(PipelineSnapshot snap)
        {
            if (snap == null) return;
            _preFlightRack.UpdateSnapshot(snap);
        }

        private void UpdateCallsignButton()
        {
            if (_btnCallsign == null) return;
            _btnCallsign.Text = T("capture_callsign_prefix") + (string.IsNullOrEmpty(_localAlias) ? "—" : _localAlias) + " \u270E";
            _btnCallsign.ColorblindMode = _colorblind;
            _btnCallsign.Size = new Size(Math.Max(UiScale.S(this, 148), _btnCallsign.GetPreferredSize(Size.Empty).Width + UiScale.S(this, 14)), UiScale.S(this, 26));
        }

        public void ApplyLocale(string lang, bool colorblind) { ApplyLocale(lang, colorblind, _signedDebriefShortLabel); }

        public void ApplyLocale(string lang, bool colorblind, string signedDebriefShortLabel)
        {
            _lang = UiStrings.NormalizeLang(lang); _colorblind = colorblind;
            _signedDebriefShortLabel = signedDebriefShortLabel ?? string.Empty;
            _preFlightRack.ApplyLocale(_lang, _colorblind);
            _heroCard.Title = T("capture_card_title"); _heroCard.AccentBarColor = ApsilPalette.AccentColor(_colorblind);
            _lastSessionCard.Title = T("capture_latest_title"); _lastSessionCard.AccentBarColor = ApsilPalette.InfoColor(_colorblind);
            foreach (DarkButton b in new DarkButton[] { _btnStartStop, _btnInstantReplay, _btnBookmark, _btnFormationLap, _btnShareExport, _btnResetOverlayPos, _btnLatestViewer, _btnLatestShare, _btnOpenReplays }) if (b != null) b.ColorblindMode = _colorblind;
            foreach (DarkToggleSwitch t in new DarkToggleSwitch[] { _tglAutoRecord, _tglOverlay, _tglMinTray, _tglMoveOverlay }) t.ColorblindMode = _colorblind;
            if (!_transitionBusy) _btnStartStop.Text = (_isRunning ? T("btn_stop") : T("btn_start")).ToUpperInvariant();
            _btnInstantReplay.Text = T("tray_save_ir"); _btnBookmark.Text = "\u2605 " + T("btn_bookmark");
            if (_btnFormationLap != null) _btnFormationLap.Text = T("btn_formation_lap");
            _tglAutoRecord.Text = T("capture_auto_rec");
            _tglOverlay.Text = T("capture_overlay_hud");
            _tglMinTray.Text = T("capture_min_tray");
            _tglMoveOverlay.Text = T("btn_move_overlay");
            _btnResetOverlayPos.Text = T("btn_reset_overlay_pos");
            _btnShareExport.Text = T("capture_share_export");
            _lblViewerHint.Text = T("viewer_drag_drop_hint");
            _pillRsiSafe.SetStatus(T("capture_ocr_only_badge"), ApsilPalette.OkColor(_colorblind));
            UpdateCallsignButton();
            _btnLatestViewer.Text = "\u25B6 Viewer";
            _btnLatestShare.Text = T("capture_latest_share");
            if (_btnLatestDebrief != null) { _btnLatestDebrief.Text = _signedDebriefShortLabel; _btnLatestDebrief.ColorblindMode = _colorblind; }
            _btnOpenReplays.Text = T("capture_open_replays");
            UpdateAutoRecOverlayWarning();
            ApplyScaledSizes();
        }
    }
}

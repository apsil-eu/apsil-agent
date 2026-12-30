using System;
using System.Drawing;
using System.Windows.Forms;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Views
{
    public sealed partial class SettingsView
    {
        private DarkCardPanel _cardCloak, _cardStreamerObs;
        private DarkToggleSwitch _tglCloakEnabled, _tglCloakHideMenu, _tglDockPillTopRight, _tglCloakLog, _tglCloakExportDiag;
        private Label _lblCloakMode, _lblCloakCoverage, _lblCloakMargin, _lblCloakObsWarn, _lblCloakCoords, _lblCloakStatus, _lblObsVideoDir;
        private TextBox _txtObsVideoDir;
        private DarkComboBox _cmbCloakMode, _cmbCloakCoverage, _cmbObsPreset;
        private NumericUpDown _numCloakMargin;
        private DarkButton _btnCopyObsCoords, _btnExportObsPng, _btnBrowseObsVideo;
        private Rectangle _lastObsBounds = new Rectangle(1190, 0, 730, 389);
        private Rectangle _lastObsTopBannerBounds = new Rectangle(1190, 0, 730, 187);
        private Label _lblHkSoloHud, _lblHkExtOverlay, _lblHkExtPing;
        private TextBox _txtHkSoloHud, _txtHkExtOverlay, _txtHkExtPing;
        private TableLayoutPanel _hkExtOverlayRow, _hkExtPingRow;

        public event EventHandler CopyObsCoordsRequested;
        public event EventHandler ExportObsMaskRequested;
        public event EventHandler BrowseObsVideoRequested;

        public int CurrentCloakMarginPx => _numCloakMargin != null ? (int)_numCloakMargin.Value : DisplayInfoCloakConfig.DefaultMarginPx;
        public bool IsObsTopBannerSelected => _cmbObsPreset != null && _cmbObsPreset.SelectedIndex == 1;
        public void SetObsVideoFolder(string dir) { if (_txtObsVideoDir != null) _txtObsVideoDir.Text = dir ?? string.Empty; }

        private TableLayoutPanel BuildObsVideoDirRow()
        {
            TableLayoutPanel obsDirRow = MakeRow(new float[] { -1f, 100f, -1f }, 3);
            _lblObsVideoDir = MakeLabel();
            _txtObsVideoDir = MakeTextBox();
            _txtObsVideoDir.Dock = DockStyle.Fill;
            _btnBrowseObsVideo = MakeBtn(DarkButtonVariant.Secondary, delegate { BrowseObsVideoRequested?.Invoke(this, EventArgs.Empty); });
            _btnBrowseObsVideo.MinimumSize = new Size(80, 26);
            _btnBrowseObsVideo.Size = new Size(86, 26);
            _btnBrowseObsVideo.Margin = new Padding(4, 1, 0, 1);
            obsDirRow.Controls.Add(_lblObsVideoDir, 0, 0);
            obsDirRow.Controls.Add(_txtObsVideoDir, 1, 0);
            obsDirRow.Controls.Add(_btnBrowseObsVideo, 2, 0);
            return obsDirRow;
        }

        private DarkCardPanel BuildCloakCard()
        {
            // Local Perf & Diag overlay card — 1 full-width toggle per row (fixes Capture 5 text truncation)
            _cardCloak = MakeCard(new Padding(0, 0, 0, 10));
            TableLayoutPanel body = MakeAutoStack();

            _tglCloakEnabled = MakeToggle();
            _tglDockPillTopRight = MakeToggle();
            _tglCloakHideMenu = MakeToggle();
            _tglCloakLog = MakeToggle();
            _tglCloakExportDiag = MakeToggle();

            AddRow(body, _tglCloakEnabled);
            AddRow(body, _tglDockPillTopRight);

            TableLayoutPanel modeRow = MakeRow(new float[] { -1f, 100f }, 2);
            _lblCloakMode = MakeLabel();
            _cmbCloakMode = MakeCombo("Compact", "Diag");
            modeRow.Controls.Add(_lblCloakMode, 0, 0);
            modeRow.Controls.Add(_cmbCloakMode, 1, 0);
            AddRow(body, modeRow);

            TableLayoutPanel covRow = new TableLayoutPanel { ColumnCount = 4, RowCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 4), BackColor = Color.Transparent };
            covRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            covRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70F));
            covRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            covRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
            _lblCloakCoverage = MakeLabel();
            _cmbCloakCoverage = MakeCombo("Compact", "Full");
            _lblCloakMargin = MakeLabel();
            _numCloakMargin = MakeNumeric(0, DisplayInfoCloakConfig.MaxMarginPx);
            _numCloakMargin.Value = DisplayInfoCloakConfig.DefaultMarginPx;
            covRow.Controls.Add(_lblCloakCoverage, 0, 0);
            covRow.Controls.Add(_cmbCloakCoverage, 1, 0);
            covRow.Controls.Add(_lblCloakMargin, 2, 0);
            covRow.Controls.Add(_numCloakMargin, 3, 0);
            AddRow(body, covRow);

            AddRow(body, _tglCloakHideMenu);
            AddRow(body, _tglCloakLog);
            AddRow(body, _tglCloakExportDiag);

            _cardCloak.Controls.Add(body);
            return _cardCloak;
        }

        private DarkCardPanel BuildStreamerObsCard()
        {
            // Dedicated OBS Streamer card (ARB-05 Option 1: opaque OBS scene cover + exact coordinates)
            _cardStreamerObs = MakeCard(new Padding(0, 0, 0, 10));
            TableLayoutPanel body = MakeAutoStack();

            _lblCloakObsWarn = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = _fonts.BodySmall,
                ForeColor = ApsilPalette.WarnColor(_colorblind),
                Margin = new Padding(0, 0, 0, 6)
            };
            AddRow(body, _lblCloakObsWarn);

            TableLayoutPanel obsPresetRow = MakeRow(new float[] { 54f, 46f }, 2);
            _cmbObsPreset = MakeCombo("Full", "TopBanner");
            _cmbObsPreset.SelectedIndexChanged += delegate { UpdateObsCoordsLabel(); };
            _lblCloakCoords = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = _fonts.MonoSmall,
                ForeColor = ApsilPalette.TextPrimary,
                Margin = new Padding(6, 0, 0, 0)
            };
            obsPresetRow.Controls.Add(_cmbObsPreset, 0, 0);
            obsPresetRow.Controls.Add(_lblCloakCoords, 1, 0);
            AddRow(body, obsPresetRow);

            TableLayoutPanel obsBtns = MakeEqualCols(2, 4);
            _btnCopyObsCoords = MakeBtn(DarkButtonVariant.Secondary, delegate { CopyObsCoordsRequested?.Invoke(this, EventArgs.Empty); });
            _btnExportObsPng = MakeBtn(DarkButtonVariant.Secondary, delegate { ExportObsMaskRequested?.Invoke(this, EventArgs.Empty); });
            obsBtns.Controls.Add(_btnCopyObsCoords, 0, 0);
            obsBtns.Controls.Add(_btnExportObsPng, 1, 0);
            AddRow(body, obsBtns);

            _lblCloakStatus = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = _fonts.MonoSmall,
                ForeColor = ApsilPalette.OkColor(_colorblind),
                Visible = false,
                Margin = new Padding(0, 2, 0, 0)
            };
            AddRow(body, _lblCloakStatus);

            _cardStreamerObs.Controls.Add(body);
            return _cardStreamerObs;
        }

        private void AddExtraHotkeyRows(TableLayoutPanel hkBody)
        {
            TableLayoutPanel soloRow = MakeRow(new float[] { 46f, 54f }, 2);
            _lblHkSoloHud = MakeLabel();
            _txtHkSoloHud = MakeHotkeyBox();
            soloRow.Controls.Add(_lblHkSoloHud, 0, 0);
            soloRow.Controls.Add(_txtHkSoloHud, 1, 0);
            AddRow(hkBody, soloRow);

            _hkExtOverlayRow = MakeRow(new float[] { 46f, 54f }, 2);
            _hkExtOverlayRow.Visible = _allowAdvancedCapture;
            _lblHkExtOverlay = MakeLabel();
            _txtHkExtOverlay = MakeHotkeyBox();
            _hkExtOverlayRow.Controls.Add(_lblHkExtOverlay, 0, 0);
            _hkExtOverlayRow.Controls.Add(_txtHkExtOverlay, 1, 0);
            AddRow(hkBody, _hkExtOverlayRow);

            _hkExtPingRow = MakeRow(new float[] { 46f, 54f }, 2);
            _hkExtPingRow.Visible = _allowAdvancedCapture;
            _lblHkExtPing = MakeLabel();
            _txtHkExtPing = MakeHotkeyBox();
            _hkExtPingRow.Controls.Add(_lblHkExtPing, 0, 0);
            _hkExtPingRow.Controls.Add(_txtHkExtPing, 1, 0);
            AddRow(hkBody, _hkExtPingRow);
        }

        private void ApplyCloakConfig(ClientConfig cfg)
        {
            DisplayInfoCloakConfig ck = (cfg != null && cfg.Overlay != null && cfg.Overlay.Cloak != null)
                ? cfg.Overlay.Cloak
                : new DisplayInfoCloakConfig();
            if (_tglCloakEnabled != null) _tglCloakEnabled.Checked = ck.Enabled;
            if (_tglDockPillTopRight != null) _tglDockPillTopRight.Checked = cfg == null || cfg.Overlay == null || cfg.Overlay.DockStatusPillTopRight;
            if (_cmbCloakMode != null) _cmbCloakMode.SelectedIndex = ck.IsDiagMode ? 1 : 0;
            if (_cmbCloakCoverage != null) _cmbCloakCoverage.SelectedIndex = ck.IsFullCoverage ? 1 : 0;
            if (_tglCloakHideMenu != null) _tglCloakHideMenu.Checked = ck.HideInMenu;
            if (_numCloakMargin != null) SetNum(_numCloakMargin, ck.MarginPx);
            if (_tglCloakLog != null) _tglCloakLog.Checked = ck.ShowAnomalyLog;
            if (_tglCloakExportDiag != null) _tglCloakExportDiag.Checked = ck.ExportDiagLog;
            if (_txtObsVideoDir != null) _txtObsVideoDir.Text = (cfg != null && cfg.Output != null ? cfg.Output.ObsVideoFolder : null) ?? string.Empty;
            if (_txtHkSoloHud != null) _txtHkSoloHud.Text = cfg?.Hotkeys?.ToggleSoloHud ?? "None";
            if (_txtHkExtOverlay != null) _txtHkExtOverlay.Text = cfg?.Hotkeys?.ToggleExtOverlay ?? "None";
            if (_txtHkExtPing != null) _txtHkExtPing.Text = cfg?.Hotkeys?.QuickExtPing ?? "None";
            if (cfg != null && cfg.CaptureRegion != null)
            {
                UpdateObsBoundsPreview(ObsMaskExporter.ResolveEffectiveCloakBounds(Rectangle.Empty, cfg.CaptureRegion, ck.MarginPx));
            }
        }

        private void ReadCloakConfigInto(ClientConfig cfg)
        {
            if (cfg == null) return;
            if (cfg.Overlay == null) cfg.Overlay = new OverlayConfig();
            if (cfg.Overlay.Cloak == null) cfg.Overlay.Cloak = new DisplayInfoCloakConfig();
            cfg.Overlay.DockStatusPillTopRight = _tglDockPillTopRight == null || _tglDockPillTopRight.Checked;
            cfg.Overlay.Cloak.Enabled = _tglCloakEnabled != null && _tglCloakEnabled.Checked;
            cfg.Overlay.Cloak.Mode = (_cmbCloakMode != null && _cmbCloakMode.SelectedIndex == 1)
                ? DisplayInfoCloakConfig.ModeDiag
                : DisplayInfoCloakConfig.ModeCompact;
            cfg.Overlay.Cloak.Coverage = (_cmbCloakCoverage != null && _cmbCloakCoverage.SelectedIndex == 1)
                ? DisplayInfoCloakConfig.CoverageFull
                : DisplayInfoCloakConfig.CoverageCompact;
            cfg.Overlay.Cloak.HideInMenu = _tglCloakHideMenu == null || _tglCloakHideMenu.Checked;
            cfg.Overlay.Cloak.MarginPx = _numCloakMargin != null ? (int)_numCloakMargin.Value : DisplayInfoCloakConfig.DefaultMarginPx;
            cfg.Overlay.Cloak.ShowAnomalyLog = _tglCloakLog != null && _tglCloakLog.Checked;
            cfg.Overlay.Cloak.ExportDiagLog = _tglCloakExportDiag != null && _tglCloakExportDiag.Checked;
            cfg.Overlay.Cloak.NormalizeAndClamp();
            if (cfg.Output == null) cfg.Output = new OutputConfig();
            if (_txtObsVideoDir != null) cfg.Output.ObsVideoFolder = (_txtObsVideoDir.Text ?? string.Empty).Trim();
            if (cfg.Hotkeys == null) cfg.Hotkeys = new HotkeyConfig();
            if (_txtHkSoloHud != null) cfg.Hotkeys.ToggleSoloHud = _txtHkSoloHud.Text;
            if (_allowAdvancedCapture)
            {
                if (_txtHkExtOverlay != null) cfg.Hotkeys.ToggleExtOverlay = _txtHkExtOverlay.Text;
                if (_txtHkExtPing != null) cfg.Hotkeys.QuickExtPing = _txtHkExtPing.Text;
            }
        }

        private void SetCloakRunningState(bool isRunning)
        {
            if (_tglCloakExportDiag != null) _tglCloakExportDiag.Enabled = !isRunning;
            if (_txtObsVideoDir != null) _txtObsVideoDir.Enabled = !isRunning;
            if (_btnBrowseObsVideo != null) _btnBrowseObsVideo.Enabled = !isRunning;
        }

        public void UpdateObsBoundsPreview(Rectangle effectiveBounds)
        {
            if (effectiveBounds.Width >= 16 && effectiveBounds.Height >= 16)
            {
                _lastObsBounds = effectiveBounds;
                _lastObsTopBannerBounds = ObsMaskExporter.ResolveTopBannerObsBounds(effectiveBounds, null, 0);
            }
            UpdateObsCoordsLabel();
        }

        private void UpdateObsCoordsLabel()
        {
            if (_lblCloakCoords == null) return;
            Rectangle active = IsObsTopBannerSelected ? _lastObsTopBannerBounds : _lastObsBounds;
            _lblCloakCoords.Text = "OBS : " + ObsMaskExporter.FormatObsCoordinates(active, _lang);
        }

        public void SetCloakActionStatus(string text, Color color)
        {
            if (_lblCloakStatus == null) return;
            _lblCloakStatus.Text = text ?? string.Empty;
            _lblCloakStatus.ForeColor = color;
            _lblCloakStatus.Visible = !string.IsNullOrWhiteSpace(text);
        }

        private void ApplyCloakScaledSizes()
        {
            if (_btnCopyObsCoords != null) _btnCopyObsCoords.MinimumSize = UiScale.S(this, 80, 28);
            if (_btnExportObsPng != null) _btnExportObsPng.MinimumSize = UiScale.S(this, 80, 28);
            if (_btnBrowseObsVideo != null) { _btnBrowseObsVideo.MinimumSize = UiScale.S(this, 78, 26); _btnBrowseObsVideo.Size = UiScale.S(this, 86, 26); }
        }

        private void ApplyCloakLocale()
        {
            if (_cardCloak == null) return;
            _cardCloak.Title = T("cloak_card_title");
            _cardCloak.AccentBarColor = ApsilPalette.InfoColor(_colorblind);
            if (_cardStreamerObs != null)
            {
                _cardStreamerObs.Title = T("streamer_obs_card_title");
                _cardStreamerObs.AccentBarColor = ApsilPalette.WarnColor(_colorblind);
            }
            _tglCloakEnabled.Text = T("cloak_enable");
            _tglDockPillTopRight.Text = T("cloak_dock_pill_tr");
            _lblCloakMode.Text = T("cloak_mode_lbl");
            _lblCloakCoverage.Text = T("cloak_cov_lbl");
            _tglCloakHideMenu.Text = T("cloak_hide_menu");
            _lblCloakMargin.Text = T("cloak_margin_lbl");
            _tglCloakLog.Text = T("cloak_show_log");
            _tglCloakExportDiag.Text = T("cloak_export_diag");
            _lblCloakObsWarn.Text = "\u26A0 " + T("cloak_obs_warn");
            _lblCloakObsWarn.ForeColor = ApsilPalette.WarnColor(_colorblind);
            _btnCopyObsCoords.Text = T("cloak_obs_copy");
            _btnExportObsPng.Text = T("cloak_obs_export_png");
            if (_lblObsVideoDir != null) _lblObsVideoDir.Text = T("obs_vid_folder_lbl");
            if (_lblHkSoloHud != null) _lblHkSoloHud.Text = T("lbl_hk_solo_hud");
            if (_lblHkExtOverlay != null) _lblHkExtOverlay.Text = T("lbl_hk_ext_overlay");
            if (_lblHkExtPing != null) _lblHkExtPing.Text = T("lbl_hk_ext_ping");
            Color hkColExtra = ApsilPalette.AccentBrightColor(_colorblind);
            if (_txtHkSoloHud != null) _txtHkSoloHud.ForeColor = hkColExtra;
            if (_txtHkExtOverlay != null) _txtHkExtOverlay.ForeColor = hkColExtra;
            if (_txtHkExtPing != null) _txtHkExtPing.ForeColor = hkColExtra;
            if (_btnBrowseObsVideo != null) { _btnBrowseObsVideo.Text = T("btn_browse"); _btnBrowseObsVideo.ColorblindMode = _colorblind; }
            if (_toolTip != null && _txtObsVideoDir != null) _toolTip.SetToolTip(_txtObsVideoDir, T("obs_vid_folder_tip"));

            bool prevSup = _suppressEvents;
            _suppressEvents = true;
            try
            {
                int idx = Math.Max(0, Math.Min(1, _cmbCloakMode.SelectedIndex));
                _cmbCloakMode.Items.Clear();
                _cmbCloakMode.Items.AddRange(new object[] { T("cloak_mode_compact"), T("cloak_mode_diag") });
                _cmbCloakMode.SelectedIndex = idx;

                int cidx = Math.Max(0, Math.Min(1, _cmbCloakCoverage.SelectedIndex));
                _cmbCloakCoverage.Items.Clear();
                _cmbCloakCoverage.Items.AddRange(new object[] { T("cloak_cov_compact"), T("cloak_cov_full") });
                _cmbCloakCoverage.SelectedIndex = cidx;

                int oidx = Math.Max(0, Math.Min(1, _cmbObsPreset.SelectedIndex));
                _cmbObsPreset.Items.Clear();
                _cmbObsPreset.Items.AddRange(new object[] { T("cloak_obs_preset_full"), T("cloak_obs_preset_banner") });
                _cmbObsPreset.SelectedIndex = oidx;
            }
            finally { _suppressEvents = prevSup; }

            _tglCloakEnabled.ColorblindMode = _colorblind;
            _tglDockPillTopRight.ColorblindMode = _colorblind;
            _tglCloakHideMenu.ColorblindMode = _colorblind;
            _tglCloakLog.ColorblindMode = _colorblind;
            _tglCloakExportDiag.ColorblindMode = _colorblind;
            _cmbCloakMode.ColorblindMode = _colorblind;
            _cmbCloakCoverage.ColorblindMode = _colorblind;
            _cmbObsPreset.ColorblindMode = _colorblind;
            _btnCopyObsCoords.ColorblindMode = _colorblind;
            _btnExportObsPng.ColorblindMode = _colorblind;
            UpdateObsCoordsLabel();
        }
    }
}

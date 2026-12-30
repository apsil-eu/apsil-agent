using System;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Apsil.Agent.App.Audio;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    /// <summary>
    /// Embedded dark-mode configuration panel for the Opt-in contextual Solo HUD.
    /// 3 left cards (Activation & Placement / Appearance & Modules / Avionics Audio),
    /// debounced 250ms auto-save with 3s confirmation badge, and live right preview.
    /// </summary>
    public sealed partial class SoloHudConfigView : UserControl
    {
        private sealed class PreviewCanvas : Panel
        {
            public PreviewCanvas() { DoubleBuffered = true; ResizeRedraw = true; }
        }

        private readonly ApsilFonts _fonts;
        private readonly bool _ownsFonts;
        private readonly ToolTip _toolTip = new ToolTip();
        private readonly string _configPath, _audioConfigPath;
        private readonly Action<AvionicAlertKind> _previewAlertCallback;
        private readonly Timer _autoSaveTimer;
        private readonly Timer _savedBadgeTimer;
        private SoloHudConfig _config;
        private AudioAlertConfig _audioConfig;
        private SoloHudLens _previewLens = SoloHudLens.Dogfight;
        private int _previewShieldFaces = 4;
        private int _previewBgMode; // 0=Dark, 1=Cockpit, 2=HDR Snow
        private bool _previewEva, _previewFormation, _previewTerrain = true, _previewInverted;
        private bool _masterOverlayEnabled = true;
        private bool _singleColumn;
        private string _lang;
        private bool _colorblind, _suppressEvents;

        private TableLayoutPanel _grid, _leftCol;
        private DarkCardPanel _cardActivation, _cardAppearance, _cardAudio, _rightCard;
        private DarkToggleSwitch _tglEnabled, _tglPreview, _tglMoveHud, _tglAudioEnabled;
        private DarkComboBox _cmbFormat, _cmbPreset, _cmbPosPreset, _cmbMonitor, _cmbAudioPreview;
        private DarkSlider _sldOpacity, _sldTextOpacity, _sldBlockScale, _sldAudioVol;
        private Label _lblOpacityVal, _lblTextOpacityVal, _lblScaleVal, _lblEffScale, _lblAudioVolVal, _lblSavedBadge, _lblWarnBanner;
        private DarkCheckChip _chkAudGo, _chkAudMsl, _chkAudTrn, _chkAudHit, _chkAudShld, _chkAudO2;
        private DarkButton _btnAudioTest, _btnResetPos;
        private DarkPill _pillState;
        private DarkButton _btnPrevDogfight, _btnPrevRace, _btnPrevNav, _btnPrevFps;
        private DarkButton _btnFace1, _btnFace2, _btnFace4;
        private DarkButton _btnBgDark, _btnBgCockpit, _btnBgSnow;
        private DarkCheckChip _chkPrevEva, _chkPrevForm, _chkPrevTerrain;
        private PreviewCanvas _previewCanvas;

        public event EventHandler ConfigChanged;
        public event EventHandler<SoloHudConfig> Saved;
        public event EventHandler<AudioAlertConfig> AudioConfigChanged;
        public event Action<bool> MoveHudChanged;

        public bool IsMoveHudActive => _tglMoveHud != null && _tglMoveHud.Checked;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public SoloHudConfig CurrentConfig => _config.Clone();

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public AudioAlertConfig CurrentAudioConfig => _audioConfig.Clone();

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ColorblindMode
        {
            get => _colorblind;
            set { if (_colorblind != value) { _colorblind = value; ApplyPalette(); } }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Language
        {
            get => _lang;
            set { string n = string.IsNullOrEmpty(value) ? "fr" : value; if (_lang != n) { _lang = n; ApplyLocale(); } }
        }

        public SoloHudConfigView(
            SoloHudConfig initialConfig,
            string lang = "fr",
            bool colorblind = false,
            string configPath = null,
            AudioAlertConfig initialAudioConfig = null,
            Action<AvionicAlertKind> previewAlertCallback = null,
            string audioConfigPath = null,
            ApsilFonts fonts = null)
        {
            _ownsFonts = fonts == null;
            _fonts = fonts ?? new ApsilFonts();
            _config = initialConfig != null ? initialConfig.Clone() : new SoloHudConfig();
            _config.NormalizeAndClamp();
            _audioConfigPath = string.IsNullOrWhiteSpace(audioConfigPath) ? AudioAlertConfig.DefaultPath : audioConfigPath;
            _audioConfig = initialAudioConfig != null ? initialAudioConfig.Clone() : AudioAlertConfig.LoadOrDefault(_audioConfigPath);
            _audioConfig.NormalizeAndClamp();
            _previewAlertCallback = previewAlertCallback;
            _lang = string.IsNullOrEmpty(lang) ? "fr" : lang;
            _colorblind = colorblind;
            _configPath = string.IsNullOrWhiteSpace(configPath) ? SoloHudConfig.DefaultPath : configPath;

            _autoSaveTimer = new Timer { Interval = 250 };
            _autoSaveTimer.Tick += delegate { _autoSaveTimer.Stop(); PersistAutoSave(); };
            _savedBadgeTimer = new Timer { Interval = 3000 };
            _savedBadgeTimer.Tick += delegate { _savedBadgeTimer.Stop(); if (_lblSavedBadge != null && !_lblSavedBadge.IsDisposed) _lblSavedBadge.Visible = false; };

            BackColor = ApsilPalette.BgCanvas;
            ForeColor = ApsilPalette.TextPrimary;
            Font = _fonts.Body;
            Dock = DockStyle.Fill;
            AutoScroll = true;
            Padding = new Padding(14, 10, 14, 12);

            BuildUi();
            ApplyConfigToControls();
            ApplyLocale();
            ApplyPalette();
            ApplyResponsiveLayout();
        }

        private bool IsFr => string.Equals(_lang, "fr", StringComparison.OrdinalIgnoreCase);
        private string T(string key) => UiStrings.Get(_lang, key);

        private void BuildUi()
        {
            _grid = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.Transparent, Margin = Padding.Empty };
            _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F));
            _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52F));
            _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _leftCol = MakeStack();
            _leftCol.Margin = new Padding(0, 0, 8, 0);

            // Card 1: Activation & Placement
            _cardActivation = MakeCard(new Padding(0, 0, 0, 8));
            TableLayoutPanel actStack = MakeStack();
            FlowLayoutPanel topRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 6) };
            _pillState = new DarkPill { Font = _fonts.Pill, Margin = new Padding(0, 2, 10, 0) };
            _lblSavedBadge = new Label { AutoSize = true, Font = _fonts.MonoSmall, ForeColor = ApsilPalette.OkColor(_colorblind), Margin = new Padding(0, 5, 0, 0), Visible = false };
            topRow.Controls.AddRange(new Control[] { _pillState, _lblSavedBadge });

            _tglEnabled = MakeToggle(_fonts.BodyBold, delegate { OnControlChanged(); });
            _tglPreview = MakeToggle(_fonts.BodySmall, delegate { OnControlChanged(); });
            _tglMoveHud = MakeToggle(_fonts.BodySmall, delegate { if (!_suppressEvents) { UpdateWarningBanner(); MoveHudChanged?.Invoke(_tglMoveHud.Checked); } });

            _cmbPosPreset = MakeCombo(delegate { ApplySelectedPosPreset(); });
            _cmbMonitor = MakeCombo(delegate { OnControlChanged(); });

            _lblWarnBanner = new Label { Dock = DockStyle.Top, AutoSize = true, Font = _fonts.BodySmall, ForeColor = ApsilPalette.WarnColor(_colorblind), Visible = false, Margin = new Padding(0, 2, 0, 6) };
            _btnResetPos = new DarkButton { Size = UiScale.S(this, 128, 28), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, Margin = new Padding(0, 4, 0, 0) };
            _btnResetPos.Click += delegate
            {
                _suppressEvents = true;
                _config.AnchorNormX = null; _config.AnchorNormY = null; _config.AnchorMonitor = string.Empty;
                _config.OffsetX = 0; _config.OffsetY = 0; _config.BlockScale = SoloHudConfig.DefaultBlockScale;
                _sldBlockScale.Value = 100;
                SyncPosAndMonitorCombos();
                _suppressEvents = false;
                OnControlChanged();
            };

            AddRow(actStack, topRow);
            AddRow(actStack, _tglEnabled);
            AddRow(actStack, _tglPreview);
            AddRow(actStack, _tglMoveHud);
            AddRow(actStack, _lblWarnBanner);
            AddRow(actStack, MakeFieldRow("lblPos", _cmbPosPreset));
            AddRow(actStack, MakeFieldRow("lblMon", _cmbMonitor));
            AddRow(actStack, _btnResetPos);
            _cardActivation.Controls.Add(actStack);

            // Card 2: Appearance & Modules
            _cardAppearance = MakeCard(new Padding(0, 0, 0, 8));
            TableLayoutPanel appStack = MakeStack();
            _cmbFormat = MakeCombo(OnFormatComboChanged);
            _cmbPreset = MakeCombo(OnPresetComboChanged);
            _sldOpacity = MakeSlider(20, 100, 85);
            _lblOpacityVal = MakeValLabel();
            _sldTextOpacity = MakeSlider(40, 100, 96);
            _lblTextOpacityVal = MakeValLabel();
            _sldBlockScale = MakeSlider(75, 150, 100);
            _lblScaleVal = MakeValLabel();
            _lblEffScale = new Label { Dock = DockStyle.Top, AutoSize = true, Font = _fonts.MonoSmall, ForeColor = ApsilPalette.TextMuted, Margin = new Padding(0, 0, 0, 6) };

            AddRow(appStack, MakeFieldRow("lblFmt", _cmbFormat));
            AddRow(appStack, MakeFieldRow("lblPreset", _cmbPreset));
            AddRow(appStack, BuildV3OptionsBlock());
            AddRow(appStack, MakeSliderRow("lblOp", _sldOpacity, _lblOpacityVal));
            AddRow(appStack, MakeSliderRow("lblTxtOp", _sldTextOpacity, _lblTextOpacityVal));
            AddRow(appStack, MakeSliderRow("lblScale", _sldBlockScale, _lblScaleVal));
            AddRow(appStack, _lblEffScale);
            _cardAppearance.Controls.Add(appStack);

            // Card 3: Avionics Audio Alerts (uniform 2x5 DarkCheckChip grid)
            _cardAudio = BuildAudioCard();

            AddRow(_leftCol, _cardActivation);
            AddRow(_leftCol, _cardAppearance);
            AddRow(_leftCol, _cardAudio);

            _rightCard = BuildPreviewCard();
            _grid.Controls.Add(_leftCol, 0, 0);
            _grid.Controls.Add(_rightCard, 1, 0);
            Controls.Add(_grid);
            SyncPrevBtns();
        }

        private DarkCardPanel MakeCard(Padding margin) => new DarkCardPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, CardPadding = 12, Margin = margin, TitleFont = _fonts.DisplaySection, CardBackColor = ApsilPalette.Surface1, BorderColor = ApsilPalette.Border };
        private static TableLayoutPanel MakeStack() { TableLayoutPanel t = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.Transparent, Margin = Padding.Empty }; t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F)); return t; }
        private DarkToggleSwitch MakeToggle(Font font, EventHandler onChange) { DarkToggleSwitch sw = new DarkToggleSwitch { Dock = DockStyle.Top, Height = UiScale.S(this, 24), Font = font, ForeColor = ApsilPalette.TextPrimary, BackColor = ApsilPalette.Surface1, Margin = new Padding(0, 0, 0, 5) }; sw.CheckedChanged += onChange; return sw; }
        private DarkComboBox MakeCombo(EventHandler onChange) { DarkComboBox cb = new DarkComboBox { Dock = DockStyle.Fill, Font = _fonts.BodySmall }; cb.SelectedIndexChanged += onChange; return cb; }
        private DarkSlider MakeSlider(int min, int max, int val) { DarkSlider sl = new DarkSlider { Dock = DockStyle.Fill, Minimum = min, Maximum = max, Value = val, SmallChange = 5, LargeChange = 10, Height = UiScale.S(this, 24), BackColor = ApsilPalette.Surface1 }; sl.ValueChanged += delegate { OnControlChanged(); }; return sl; }
        private Label MakeValLabel() => new Label { AutoSize = true, Anchor = AnchorStyles.Right, Font = _fonts.MonoSmall, ForeColor = ApsilPalette.TextPrimary };
        private DarkCheckChip MakeAudioChip(string text) { DarkCheckChip c = new DarkCheckChip { Text = text, Dock = DockStyle.Fill, Font = _fonts.MonoSmall, Margin = new Padding(0, 2, 4, 2), ColorblindMode = _colorblind }; c.CheckedChanged += delegate { OnAudioChanged(); }; return c; }

        private void ApplySelectedPosPreset()
        {
            if (_suppressEvents || _cmbPosPreset == null) return;
            int idx = _cmbPosPreset.SelectedIndex;
            if (idx >= 1 && idx <= 4)
            {
                _config.ApplyPositionPreset((SoloHudPositionPreset)idx);
                OnControlChanged();
            }
        }

        private void SyncPosAndMonitorCombos()
        {
            if (_cmbPosPreset != null) _cmbPosPreset.SelectedIndex = Math.Max(0, Math.Min(4, (int)_config.DetectPositionPreset()));
            if (_cmbMonitor != null)
            {
                int found = 0;
                if (!string.IsNullOrWhiteSpace(_config.AnchorMonitor))
                {
                    for (int i = 1; i < _cmbMonitor.Items.Count; i++)
                    {
                        if (_cmbMonitor.Items[i] is string s && s.StartsWith(_config.AnchorMonitor, StringComparison.OrdinalIgnoreCase))
                        { found = i; break; }
                    }
                }
                _cmbMonitor.SelectedIndex = found;
            }
        }

        private void ApplyConfigToControls()
        {
            _suppressEvents = true;
            _tglEnabled.Checked = _config.Enabled;
            _tglPreview.Checked = _config.PreviewMode;
            _sldOpacity.Value = Math.Max(20, Math.Min(100, (int)Math.Round(_config.Opacity * 100.0)));
            _sldTextOpacity.Value = Math.Max(40, Math.Min(100, (int)Math.Round(_config.TextOpacity * 100.0)));
            _sldBlockScale.Value = Math.Max(75, Math.Min(150, (int)Math.Round(_config.BlockScale * 100.0)));
            _tglAudioEnabled.Checked = _audioConfig.Enabled;
            _sldAudioVol.Value = Math.Max(0, Math.Min(100, _audioConfig.VolumePct));
            _chkAudGo.Checked = _audioConfig.EnableAllSystemsGo; _chkAudMsl.Checked = _audioConfig.EnableMissile;
            _chkAudTrn.Checked = _audioConfig.EnableTerrain; _chkAudHit.Checked = _audioConfig.EnableHullHit;
            _chkAudShld.Checked = _audioConfig.EnableShieldLow; _chkAudO2.Checked = _audioConfig.EnableLowOxygen;
            ApplyV3ConfigToControls();
            PopulateCombos();
            SyncPosAndMonitorCombos();
            _suppressEvents = false;
            UpdateReadouts();
        }

        public void ApplyExternalConfig(SoloHudConfig cfg)
        {
            if (cfg == null) return;
            _config = cfg.Clone();
            _config.NormalizeAndClamp();
            ApplyConfigToControls();
        }

        public void SetMasterOverlayEnabled(bool enabled)
        {
            if (_masterOverlayEnabled == enabled) return;
            _masterOverlayEnabled = enabled;
            UpdateWarningBanner();
        }

        public void SetMoveHud(bool unlocked)
        {
            if (_tglMoveHud == null || _tglMoveHud.IsDisposed) return;
            _suppressEvents = true;
            try { _tglMoveHud.Checked = unlocked; }
            finally { _suppressEvents = false; }
            UpdateWarningBanner();
        }

        public void SyncLayoutFromLayer(SoloHudConfig layerCfg)
        {
            if (layerCfg == null) return;
            _suppressEvents = true;
            try
            {
                _config.AnchorNormX = layerCfg.AnchorNormX;
                _config.AnchorNormY = layerCfg.AnchorNormY;
                _config.AnchorMonitor = layerCfg.AnchorMonitor ?? string.Empty;
                _config.OffsetX = layerCfg.OffsetX;
                _config.OffsetY = layerCfg.OffsetY;
                _config.BlockScale = layerCfg.BlockScale;
                _config.NormalizeAndClamp();
                _sldBlockScale.Value = Math.Max(75, Math.Min(150, (int)Math.Round(_config.BlockScale * 100.0)));
                SyncPosAndMonitorCombos();
            }
            finally { _suppressEvents = false; }
            UpdateReadouts();
        }

        private void UpdateWarningBanner()
        {
            if (_lblWarnBanner == null) return;
            if (_tglMoveHud != null && _tglMoveHud.Checked)
            {
                _lblWarnBanner.Text = "\u26A0 " + T("solo_warn_move_active");
                _lblWarnBanner.ForeColor = ApsilPalette.AccentBrightColor(_colorblind);
                _lblWarnBanner.Visible = true;
            }
            else if (!_masterOverlayEnabled && _config.Enabled)
            {
                _lblWarnBanner.Text = "\u26A0 " + T("solo_warn_master_off");
                _lblWarnBanner.ForeColor = ApsilPalette.WarnColor(_colorblind);
                _lblWarnBanner.Visible = true;
            }
            else _lblWarnBanner.Visible = false;
        }

        private void ScheduleAutoSave()
        {
            _autoSaveTimer.Stop();
            _autoSaveTimer.Start();
        }

        private void PersistAutoSave()
        {
            try
            {
                SoloHudConfig.Save(_configPath, _config);
                AudioAlertConfig.Save(_audioConfigPath, _audioConfig);
                if (_lblSavedBadge != null && !_lblSavedBadge.IsDisposed)
                {
                    _lblSavedBadge.Text = "\u2713 " + T("solo_saved_badge");
                    _lblSavedBadge.ForeColor = ApsilPalette.OkColor(_colorblind);
                    _lblSavedBadge.Visible = true;
                    _savedBadgeTimer.Stop();
                    _savedBadgeTimer.Start();
                }
                Saved?.Invoke(this, _config.Clone());
            }
            catch { }
        }

        private void OnAudioChanged()
        {
            if (_suppressEvents) return;
            _audioConfig.Enabled = _tglAudioEnabled.Checked;
            _audioConfig.VolumePct = _sldAudioVol.Value;
            _audioConfig.EnableAllSystemsGo = _chkAudGo.Checked; _audioConfig.EnableMissile = _chkAudMsl.Checked;
            _audioConfig.EnableTerrain = _chkAudTrn.Checked; _audioConfig.EnableHullHit = _chkAudHit.Checked;
            _audioConfig.EnableShieldLow = _chkAudShld.Checked; _audioConfig.EnableLowOxygen = _chkAudO2.Checked;
            ReadV3AudioControls();
            _audioConfig.NormalizeAndClamp();
            _lblAudioVolVal.Text = string.Format(CultureInfo.InvariantCulture, "{0}%", _audioConfig.VolumePct);
            ScheduleAutoSave();
            AudioConfigChanged?.Invoke(this, _audioConfig.Clone());
        }

        private void OnFormatComboChanged(object sender, EventArgs e)
        {
            if (_suppressEvents) return;
            _suppressEvents = true;
            try
            {
                if (_cmbFormat.SelectedIndex == 1) _cmbPreset.SelectedIndex = 5;
                else if (_cmbPreset.SelectedIndex == 5) _cmbPreset.SelectedIndex = 0;
            }
            finally { _suppressEvents = false; }
            OnControlChanged();
        }

        private void OnPresetComboChanged(object sender, EventArgs e)
        {
            if (_suppressEvents) return;
            _suppressEvents = true;
            try
            {
                _cmbFormat.SelectedIndex = (_cmbPreset.SelectedIndex == 5) ? 1 : 0;
            }
            finally { _suppressEvents = false; }
            OnControlChanged();
        }

        private void OnControlChanged()
        {
            if (_suppressEvents) return;
            _config.Enabled = _tglEnabled.Checked;
            _config.PreviewMode = _tglPreview.Checked;
            _config.Format = SoloHudFormat.WingCompact;
            _config.PresetMode = (SoloHudPresetMode)Math.Max(0, Math.Min(5, _cmbPreset.SelectedIndex));
            if (_cmbMonitor != null && _cmbMonitor.SelectedIndex > 0)
            {
                string raw = _cmbMonitor.SelectedItem as string ?? string.Empty;
                int sp = raw.IndexOf(' ');
                _config.AnchorMonitor = sp > 0 ? raw.Substring(0, sp) : raw;
            }
            else _config.AnchorMonitor = string.Empty;
            _config.Opacity = _sldOpacity.Value / 100.0;
            _config.TextOpacity = _sldTextOpacity.Value / 100.0;
            _config.BlockScale = _sldBlockScale.Value / 100.0;
            ReadV3ControlsIntoConfig();
            _config.NormalizeAndClamp();
            UpdateReadouts();
            ScheduleAutoSave();
            ConfigChanged?.Invoke(this, EventArgs.Empty);
        }

        private void UpdateReadouts()
        {
            _lblOpacityVal.Text = string.Format(CultureInfo.InvariantCulture, "{0}%", _sldOpacity.Value);
            _lblTextOpacityVal.Text = string.Format(CultureInfo.InvariantCulture, "{0}%", _sldTextOpacity.Value);
            _lblScaleVal.Text = string.Format(CultureInfo.InvariantCulture, "{0}%", _sldBlockScale.Value);
            _lblAudioVolVal.Text = string.Format(CultureInfo.InvariantCulture, "{0}%", _sldAudioVol.Value);
            float autoS = OverlayRenderContext.ComputeAutoScale(Screen.FromControl(this).WorkingArea);
            float effPct = autoS * (float)_config.BlockScale * 100f;
            if (_lblEffScale != null) _lblEffScale.Text = string.Format(CultureInfo.InvariantCulture, T("solo_lbl_eff_scale"), effPct);
            string pillText = _config.PreviewMode ? "PREVIEW" : (_config.Enabled ? "ON" : "OFF");
            Color pillCol = _config.PreviewMode ? ApsilPalette.WarnColor(_colorblind) : (_config.Enabled ? ApsilPalette.OkColor(_colorblind) : ApsilPalette.TextMuted);
            _pillState.SetStatus(pillText, pillCol);
            _pillState.Size = _pillState.GetPreferredSize(Size.Empty);
            UpdateWarningBanner();
            _previewCanvas?.Invalidate();
        }

        private void ApplyResponsiveLayout()
        {
            int threshold = UiScale.S(this, 720);
            bool wantSingle = ClientSize.Width > 0 && ClientSize.Width < threshold;
            if (wantSingle == _singleColumn || _grid == null) return;
            _singleColumn = wantSingle;
            _grid.SuspendLayout();
            _grid.ColumnStyles.Clear(); _grid.RowStyles.Clear();
            if (_singleColumn)
            {
                _grid.ColumnCount = 1; _grid.RowCount = 2;
                _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize)); _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                _grid.SetCellPosition(_leftCol, new TableLayoutPanelCellPosition(0, 0)); _leftCol.Margin = new Padding(0, 0, 0, 10);
                _grid.SetCellPosition(_rightCard, new TableLayoutPanelCellPosition(0, 1)); _rightCard.Margin = Padding.Empty;
            }
            else
            {
                _grid.ColumnCount = 2; _grid.RowCount = 1;
                _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F)); _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52F));
                _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                _grid.SetCellPosition(_leftCol, new TableLayoutPanelCellPosition(0, 0)); _leftCol.Margin = new Padding(0, 0, 8, 0);
                _grid.SetCellPosition(_rightCard, new TableLayoutPanelCellPosition(1, 0)); _rightCard.Margin = new Padding(8, 0, 0, 0);
            }
            _grid.ResumeLayout(true);
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); if (IsHandleCreated) ApplyResponsiveLayout(); }
        protected override void OnDpiChangedAfterParent(EventArgs e) { ApplyUiScale(); base.OnDpiChangedAfterParent(e); }

        public void ApplyUiScale()
        {
            if (_btnResetPos != null) _btnResetPos.Size = UiScale.S(this, 128, 28);
            if (_btnAudioTest != null) _btnAudioTest.Size = UiScale.S(this, 68, 26);
            if (_previewCanvas != null) _previewCanvas.Height = UiScale.S(this, 260);
            ApplyResponsiveLayout();
            _previewCanvas?.Invalidate();
            PerformLayout();
        }

        private static void SetLabelText(Control root, string name, string text)
        {
            Control[] hits = root.Controls.Find(name, true);
            if (hits.Length > 0 && hits[0] is Label lbl) lbl.Text = text;
        }

        private static void AddRow(TableLayoutPanel stack, Control c)
        { int idx = stack.RowCount++; stack.RowStyles.Add(new RowStyle(SizeType.AutoSize)); stack.Controls.Add(c, 0, idx); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _autoSaveTimer.Stop(); _autoSaveTimer.Dispose();
                _savedBadgeTimer.Stop(); _savedBadgeTimer.Dispose();
                _toolTip.Dispose();
                if (_ownsFonts) _fonts.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

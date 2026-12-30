using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Views
{
    /// <summary>
    /// Single-page 2-column Settings view (zero sub-tabs, zero wrapped FlowLayoutPanel dead space).
    /// Enforces D2 (hides RAM Replay / Auto-Split / IR hotkey outside full-lab) and tracks IsDirty.
    /// </summary>
    public sealed partial class SettingsView : UserControl
    {
        private static readonly double[] OverlayScaleValues = { 0.80, 1.00, 1.25, 1.50 };
        private static readonly double[] UiScaleValues = { 0.0, 0.90, 1.00, 1.15, 1.30 };

        private readonly ApsilFonts _fonts;
        private readonly bool _allowAdvancedCapture;
        private ClientConfig _savedSnapshot;
        private string _lang = "en";
        private bool _colorblind, _suppressEvents, _isDirty, _singleColumn;

        private TableLayoutPanel _grid, _leftCol, _rightCol;
        private DarkCardPanel _cardMain, _cardGrpc, _cardHotkeys;
        private TableLayoutPanel _labRow, _hkIrRow;

        private Label _lblOutputDir, _lblPlayerAlias, _lblUserCfg, _lblBackend, _lblOcrEngine, _lblTargetHz, _lblWorkers, _lblOverlayScale, _lblUiScale;
        private TextBox _txtOutputDir, _txtPlayerAlias;
        private DarkButton _btnBrowse, _btnOpenFolder, _btnOpenViewer, _btnUserCfg, _btnUserCfgHelp, _btnRegenAlias;
        private ToolTip _toolTip;
        private DarkComboBox _cmbBackend, _cmbOcrEngine, _cmbOverlayScale, _cmbUiScale;
        private NumericUpDown _numTargetHz, _numWorkers, _numIrSec, _numPort;
        private DarkToggleSwitch _tglInstantReplay, _tglAutoSplit, _tglMinOnRec, _tglOcrAlerts, _tglAutoBookmark, _tglAutoRegion;

        private Label _lblHost, _lblPort, _lblPass, _lblTestResult, _lblDpapiNote, _lblSntpStatus, _lblGrpcHostWarn, _lblClockSyncNote, _lblHotkeyAlert;
        private TextBox _txtHost, _txtPass, _txtSntpHost;
        private DarkButton _btnShowPass, _btnTestGrpc;
        private DarkPill _pillReadOnly;
        private DarkToggleSwitch _tglBackendTime, _tglSntp;

        private Label _lblHkRec, _lblHkIr, _lblHkMark, _lblHkFormation;
        private TextBox _txtHkRec, _txtHkIr, _txtHkMark, _txtHkFormation;
        private System.Collections.Generic.IReadOnlyList<string> _externalHotkeyConflicts;

        public event EventHandler SaveRequested;
        public event EventHandler BrowseOutputRequested;
        public event EventHandler OpenFolderRequested;
        public event EventHandler OpenViewerRequested;
        public event EventHandler EnableUserCfgRequested;
        public event EventHandler UserCfgHelpRequested;
        public event EventHandler TestGrpcRequested;
        public event Action<bool> DirtyChanged;

        public bool IsDirty { get { return _isDirty; } }

        public SettingsView(ApsilFonts fonts, string lang, bool colorblind)
            : this(fonts, lang, colorblind, false)
        {
        }

        public SettingsView(ApsilFonts fonts, string lang, bool colorblind, bool allowAdvancedCapture)
        {
            _fonts = fonts; _lang = UiStrings.NormalizeLang(lang); _colorblind = colorblind; _allowAdvancedCapture = allowAdvancedCapture;
            BackColor = ApsilPalette.BgCanvas; ForeColor = ApsilPalette.TextPrimary; Font = _fonts.Body;
            Dock = DockStyle.Fill; AutoScroll = true; Padding = new Padding(16, 12, 16, 12);
            BuildLayout(); ApplyLocale(_lang, _colorblind);
        }

        private string T(string key) { return UiStrings.Get(_lang, key); }

        private void BuildLayout()
        {
            _grid = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = ApsilPalette.BgCanvas, Margin = Padding.Empty };
            _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Left Column: Outputs & Capture + Streamer OBS
            _leftCol = MakeAutoStack();
            _leftCol.Margin = new Padding(0, 0, 8, 0);
            _cardMain = MakeCard(new Padding(0, 0, 0, 10));
            TableLayoutPanel mainBody = MakeAutoStack();

            TableLayoutPanel dirRow = MakeRow(new float[] { -1f, 100f }, 2);
            _lblOutputDir = MakeLabel();
            _txtOutputDir = MakeTextBox();
            _txtOutputDir.Dock = DockStyle.Fill;
            dirRow.Controls.Add(_lblOutputDir, 0, 0); dirRow.Controls.Add(_txtOutputDir, 1, 0);
            AddRow(mainBody, dirRow);

            // OBS / ShadowPlay Replay video folder (essential Replay feature — moved out of Streamer card)
            AddRow(mainBody, BuildObsVideoDirRow());

            TableLayoutPanel aliasRow = MakeRow(new float[] { -1f, 100f, -1f }, 3);
            _lblPlayerAlias = MakeLabel();
            _txtPlayerAlias = MakeTextBox();
            _txtPlayerAlias.MaxLength = 32;
            _txtPlayerAlias.Dock = DockStyle.Fill;
            _btnRegenAlias = MakeBtn(DarkButtonVariant.Secondary, delegate { _txtPlayerAlias.Text = OutputConfig.GenerateTacticalCallsign(); });
            _btnRegenAlias.MinimumSize = new Size(34, 24);
            _btnRegenAlias.Size = new Size(34, 26);
            _btnRegenAlias.Text = "\u21BB";
            _btnRegenAlias.Margin = new Padding(4, 1, 0, 1);
            _toolTip = new ToolTip();
            aliasRow.Controls.Add(_lblPlayerAlias, 0, 0); aliasRow.Controls.Add(_txtPlayerAlias, 1, 0); aliasRow.Controls.Add(_btnRegenAlias, 2, 0);
            AddRow(mainBody, aliasRow);

            TableLayoutPanel dirBtns = MakeEqualCols(3, 6);
            _btnBrowse = MakeBtn(DarkButtonVariant.Secondary, delegate { BrowseOutputRequested?.Invoke(this, EventArgs.Empty); });
            _btnOpenFolder = MakeBtn(DarkButtonVariant.Secondary, delegate { OpenFolderRequested?.Invoke(this, EventArgs.Empty); });
            _btnOpenViewer = MakeBtn(DarkButtonVariant.Primary, delegate { OpenViewerRequested?.Invoke(this, EventArgs.Empty); });
            dirBtns.Controls.Add(_btnBrowse, 0, 0); dirBtns.Controls.Add(_btnOpenFolder, 1, 0); dirBtns.Controls.Add(_btnOpenViewer, 2, 0);
            AddRow(mainBody, dirBtns);

            TableLayoutPanel cfgStatusRow = MakeRow(new float[] { 100f, -1f }, 2);
            _lblUserCfg = new Label { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextSecondary, AutoEllipsis = true, Margin = new Padding(0, 4, 6, 4) };
            _btnUserCfg = MakeBtn(DarkButtonVariant.Primary, delegate { EnableUserCfgRequested?.Invoke(this, EventArgs.Empty); });
            _btnUserCfg.Size = new Size(164, 28);
            cfgStatusRow.Controls.Add(_lblUserCfg, 0, 0); cfgStatusRow.Controls.Add(_btnUserCfg, 1, 0);
            AddRow(mainBody, cfgStatusRow);

            TableLayoutPanel cfgHelpRow = MakeRow(new float[] { 100f, -1f }, 2);
            cfgHelpRow.Margin = new Padding(0, 0, 0, 8);
            cfgHelpRow.Controls.Add(new Panel { Height = 1, Margin = Padding.Empty }, 0, 0);
            _btnUserCfgHelp = MakeBtn(DarkButtonVariant.Secondary, delegate { UserCfgHelpRequested?.Invoke(this, EventArgs.Empty); });
            _btnUserCfgHelp.MinimumSize = new Size(124, 30);
            _btnUserCfgHelp.Size = new Size(134, 30);
            _btnUserCfgHelp.Margin = new Padding(0, 1, 0, 2);
            cfgHelpRow.Controls.Add(_btnUserCfgHelp, 1, 0);
            AddRow(mainBody, cfgHelpRow);

            TableLayoutPanel capGrid = new TableLayoutPanel { ColumnCount = 4, RowCount = 2, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 4, 0, 6), BackColor = Color.Transparent };
            capGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); capGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            capGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); capGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            _lblBackend = MakeLabel(); _cmbBackend = MakeCombo("Auto", "Wgc", "Gdi");
            _lblOcrEngine = MakeLabel(); _cmbOcrEngine = MakeCombo("Auto (Mini-CNN)", "WinRtOnly");
            _lblTargetHz = MakeLabel(); _numTargetHz = MakeNumeric(1, 30);
            _lblWorkers = MakeLabel(); _numWorkers = MakeNumeric(1, 4);
            capGrid.Controls.Add(_lblBackend, 0, 0); capGrid.Controls.Add(_cmbBackend, 1, 0);
            capGrid.Controls.Add(_lblOcrEngine, 2, 0); capGrid.Controls.Add(_cmbOcrEngine, 3, 0);
            capGrid.Controls.Add(_lblTargetHz, 0, 1); capGrid.Controls.Add(_numTargetHz, 1, 1);
            capGrid.Controls.Add(_lblWorkers, 2, 1); capGrid.Controls.Add(_numWorkers, 3, 1);
            AddRow(mainBody, capGrid);

            TableLayoutPanel scaleGrid = new TableLayoutPanel { ColumnCount = 4, RowCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 6), BackColor = Color.Transparent };
            scaleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); scaleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            scaleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); scaleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            _lblOverlayScale = MakeLabel(); _cmbOverlayScale = MakeCombo("80%", "100%", "125%", "150%");
            _lblUiScale = MakeLabel(); _cmbUiScale = MakeCombo("Auto", "90%", "100%", "115%", "130%");
            scaleGrid.Controls.Add(_lblOverlayScale, 0, 0); scaleGrid.Controls.Add(_cmbOverlayScale, 1, 0);
            scaleGrid.Controls.Add(_lblUiScale, 2, 0); scaleGrid.Controls.Add(_cmbUiScale, 3, 0);
            AddRow(mainBody, scaleGrid);

            TableLayoutPanel toggleGrid = MakeEqualCols(2, 6);
            toggleGrid.RowCount = 2;
            _tglMinOnRec = MakeToggle(); _tglOcrAlerts = MakeToggle();
            _tglAutoBookmark = MakeToggle(); _tglAutoRegion = MakeToggle();
            toggleGrid.Controls.Add(_tglMinOnRec, 0, 0); toggleGrid.Controls.Add(_tglOcrAlerts, 1, 0);
            toggleGrid.Controls.Add(_tglAutoBookmark, 0, 1); toggleGrid.Controls.Add(_tglAutoRegion, 1, 1);
            AddRow(mainBody, toggleGrid);

            // Lab-only block (strictly hidden in public-local per D2)
            _labRow = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 6, 0, 0), BackColor = Color.Transparent, Visible = _allowAdvancedCapture };
            _labRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52F));
            _labRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));
            _labRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16F));
            _tglAutoSplit = MakeToggle(); _tglInstantReplay = MakeToggle(); _numIrSec = MakeNumeric(30, 600);
            _labRow.Controls.Add(_tglAutoSplit, 0, 0); _labRow.Controls.Add(_tglInstantReplay, 1, 0); _labRow.Controls.Add(_numIrSec, 2, 0);
            AddRow(mainBody, _labRow);

            _cardMain.Controls.Add(mainBody);

            // Right Column: gRPC RO & Clock + Hotkeys
            _rightCol = MakeAutoStack();
            _rightCol.Margin = new Padding(8, 0, 0, 0);

            _cardGrpc = MakeCard(new Padding(0, 0, 0, 10));
            TableLayoutPanel grpcBody = MakeAutoStack();
            TableLayoutPanel hostRow = new TableLayoutPanel { ColumnCount = 4, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 6), BackColor = Color.Transparent };
            hostRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); hostRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65F));
            hostRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); hostRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35F));
            _lblHost = MakeLabel(); _txtHost = MakeTextBox(); _txtHost.Dock = DockStyle.Fill; _txtHost.TextChanged += delegate { UpdateGrpcHostWarning(); };
            _lblPort = MakeLabel(); _numPort = MakeNumeric(1, 65535);
            hostRow.Controls.Add(_lblHost, 0, 0); hostRow.Controls.Add(_txtHost, 1, 0); hostRow.Controls.Add(_lblPort, 2, 0); hostRow.Controls.Add(_numPort, 3, 0);
            AddRow(grpcBody, hostRow);

            _lblGrpcHostWarn = new Label { Dock = DockStyle.Top, AutoSize = true, Font = _fonts.BodySmall, ForeColor = ApsilPalette.WarnColor(_colorblind), Visible = false, Margin = new Padding(0, 0, 0, 6) };
            AddRow(grpcBody, _lblGrpcHostWarn);

            TableLayoutPanel passRow = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 4), BackColor = Color.Transparent };
            passRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); passRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _lblPass = MakeLabel(); _txtPass = MakeTextBox(); _txtPass.Dock = DockStyle.Fill; _txtPass.UseSystemPasswordChar = true;
            passRow.Controls.Add(_lblPass, 0, 0); passRow.Controls.Add(_txtPass, 1, 0);
            AddRow(grpcBody, passRow);

            TableLayoutPanel passBtns = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 4), BackColor = Color.Transparent };
            passBtns.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); passBtns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F)); passBtns.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _pillReadOnly = new DarkPill { Font = _fonts.Pill, Margin = new Padding(0, 3, 8, 2) };
            _btnShowPass = MakeBtn(DarkButtonVariant.Secondary, delegate { _txtPass.UseSystemPasswordChar = !_txtPass.UseSystemPasswordChar; });
            _btnShowPass.Size = new Size(86, 26);
            _btnTestGrpc = MakeBtn(DarkButtonVariant.Secondary, delegate { TestGrpcRequested?.Invoke(this, EventArgs.Empty); });
            _btnTestGrpc.Size = new Size(88, 26);
            FlowLayoutPanel grpAct = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, AutoSize = true, Margin = Padding.Empty, BackColor = Color.Transparent };
            grpAct.Controls.Add(_btnTestGrpc); grpAct.Controls.Add(_btnShowPass);
            passBtns.Controls.Add(_pillReadOnly, 0, 0); passBtns.Controls.Add(new Panel { Height = 1, Margin = Padding.Empty }, 1, 0); passBtns.Controls.Add(grpAct, 2, 0);
            AddRow(grpcBody, passBtns);

            TableLayoutPanel grpcFoot = MakeEqualCols(2, 6);
            _lblTestResult = new Label { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextMuted, AutoEllipsis = true };
            _lblDpapiNote = new Label { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleRight, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextMuted, AutoEllipsis = true };
            grpcFoot.Controls.Add(_lblTestResult, 0, 0); grpcFoot.Controls.Add(_lblDpapiNote, 1, 0);
            AddRow(grpcBody, grpcFoot);

            Panel sep = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = ApsilPalette.Border, Margin = new Padding(0, 8, 0, 8) };
            AddRow(grpcBody, sep);

            TableLayoutPanel syncToggles = MakeEqualCols(2, 2);
            _tglBackendTime = MakeToggle(); _tglSntp = MakeToggle();
            syncToggles.Controls.Add(_tglBackendTime, 0, 0); syncToggles.Controls.Add(_tglSntp, 1, 0);
            AddRow(grpcBody, syncToggles);

            _lblClockSyncNote = new Label { Dock = DockStyle.Top, AutoSize = true, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextMuted, Margin = new Padding(0, 0, 0, 4) };
            AddRow(grpcBody, _lblClockSyncNote);

            TableLayoutPanel sntpRow = MakeRow(new float[] { 60f, 40f }, 2);
            _txtSntpHost = MakeTextBox(); _txtSntpHost.Dock = DockStyle.Fill;
            _lblSntpStatus = new Label { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleRight, Font = _fonts.MonoSmall, ForeColor = ApsilPalette.TextMuted, AutoEllipsis = true, Margin = new Padding(6, 4, 0, 2) };
            sntpRow.Controls.Add(_txtSntpHost, 0, 0); sntpRow.Controls.Add(_lblSntpStatus, 1, 0);
            AddRow(grpcBody, sntpRow);
            _cardGrpc.Controls.Add(grpcBody);

            _cardHotkeys = MakeCard(new Padding(0, 0, 0, 10));
            TableLayoutPanel hkBody = MakeAutoStack();
            TableLayoutPanel hkRecRow = MakeRow(new float[] { 46f, 54f }, 2);
            _lblHkRec = MakeLabel(); _txtHkRec = MakeHotkeyBox();
            hkRecRow.Controls.Add(_lblHkRec, 0, 0); hkRecRow.Controls.Add(_txtHkRec, 1, 0);
            AddRow(hkBody, hkRecRow);

            TableLayoutPanel hkMarkRow = MakeRow(new float[] { 46f, 54f }, 2);
            _lblHkMark = MakeLabel(); _txtHkMark = MakeHotkeyBox();
            hkMarkRow.Controls.Add(_lblHkMark, 0, 0); hkMarkRow.Controls.Add(_txtHkMark, 1, 0);
            AddRow(hkBody, hkMarkRow);

            TableLayoutPanel hkFormRow = MakeRow(new float[] { 46f, 54f }, 2);
            _lblHkFormation = MakeLabel(); _txtHkFormation = MakeHotkeyBox();
            hkFormRow.Controls.Add(_lblHkFormation, 0, 0); hkFormRow.Controls.Add(_txtHkFormation, 1, 0);
            AddRow(hkBody, hkFormRow);

            _hkIrRow = MakeRow(new float[] { 46f, 54f }, 2);
            _hkIrRow.Visible = _allowAdvancedCapture;
            _lblHkIr = MakeLabel(); _txtHkIr = MakeHotkeyBox();
            _hkIrRow.Controls.Add(_lblHkIr, 0, 0); _hkIrRow.Controls.Add(_txtHkIr, 1, 0);
            AddRow(hkBody, _hkIrRow);

            AddExtraHotkeyRows(hkBody);

            _lblHotkeyAlert = new Label { Dock = DockStyle.Top, AutoSize = true, Font = _fonts.BodySmall, ForeColor = ApsilPalette.WarnColor(_colorblind), Visible = false, Margin = new Padding(0, 4, 0, 0) };
            AddRow(hkBody, _lblHotkeyAlert);
            _cardHotkeys.Controls.Add(hkBody);

            AddRow(_leftCol, _cardMain);
            AddRow(_leftCol, BuildStreamerObsCard());
            AddRow(_rightCol, _cardGrpc);
            AddRow(_rightCol, _cardHotkeys);
            AddRow(_rightCol, BuildCloakCard());
            _grid.Controls.Add(_leftCol, 0, 0);
            _grid.Controls.Add(_rightCol, 1, 0);
            Controls.Add(_grid);
            ApplyResponsiveColumns();
        }

        private DarkCardPanel MakeCard(Padding margin) => new DarkCardPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, CardPadding = 12, Margin = margin, TitleFont = _fonts.DisplaySection, CardBackColor = ApsilPalette.Surface1, BorderColor = ApsilPalette.Border };
        private static TableLayoutPanel MakeAutoStack() { TableLayoutPanel t = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, BackColor = Color.Transparent }; t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F)); return t; }
        private static TableLayoutPanel MakeRow(float[] percents, int cols) { TableLayoutPanel t = new TableLayoutPanel { ColumnCount = cols, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 6), BackColor = Color.Transparent }; for (int i = 0; i < percents.Length; i++) t.ColumnStyles.Add(percents[i] < 0f ? new ColumnStyle(SizeType.AutoSize) : new ColumnStyle(SizeType.Percent, percents[i])); return t; }
        private static TableLayoutPanel MakeEqualCols(int cols, int bottomMargin) { TableLayoutPanel t = new TableLayoutPanel { ColumnCount = cols, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, bottomMargin), BackColor = Color.Transparent }; for (int i = 0; i < cols; i++) t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / cols)); return t; }
        private static void AddRow(TableLayoutPanel t, Control c) { int idx = t.RowCount++; t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.Controls.Add(c, 0, idx); }
        private Label MakeLabel() => new Label { AutoSize = true, Anchor = AnchorStyles.Left, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextSecondary, Margin = new Padding(0, 5, 6, 3) };
        private TextBox MakeTextBox() { TextBox tb = new TextBox { BackColor = ApsilPalette.InputBg, ForeColor = ApsilPalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = _fonts.Mono, Margin = new Padding(0, 2, 6, 2) }; tb.TextChanged += delegate { MarkDirty(); }; return tb; }
        private DarkComboBox MakeCombo(params object[] items) { DarkComboBox cb = new DarkComboBox { Dock = DockStyle.Fill, Font = _fonts.BodySmall, Margin = new Padding(0, 1, 6, 2), ColorblindMode = _colorblind }; cb.Items.AddRange(items); cb.SelectedIndex = 0; cb.SelectedIndexChanged += delegate { MarkDirty(); }; return cb; }
        private NumericUpDown MakeNumeric(int min, int max) { NumericUpDown n = new NumericUpDown { Minimum = min, Maximum = max, Dock = DockStyle.Fill, BackColor = ApsilPalette.InputBg, ForeColor = ApsilPalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = _fonts.Mono, Margin = new Padding(0, 2, 6, 2) }; n.MouseWheel += delegate(object s, MouseEventArgs e) { if (e is HandledMouseEventArgs h) h.Handled = true; }; n.ValueChanged += delegate { MarkDirty(); }; return n; }
        private DarkButton MakeBtn(DarkButtonVariant v, EventHandler onClick) { DarkButton b = new DarkButton { Dock = DockStyle.Fill, MinimumSize = new Size(80, 28), Variant = v, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = new Padding(0, 0, 4, 0) }; b.Click += onClick; return b; }
        private DarkToggleSwitch MakeToggle() { DarkToggleSwitch sw = new DarkToggleSwitch { Dock = DockStyle.Fill, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextPrimary, ColorblindMode = _colorblind, MinimumSize = new Size(100, 24), Margin = new Padding(0, 2, 6, 2) }; sw.CheckedChanged += delegate { MarkDirty(); }; return sw; }
        private TextBox MakeHotkeyBox() { TextBox tb = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = ApsilPalette.InputBg, ForeColor = ApsilPalette.AccentBrightColor(_colorblind), BorderStyle = BorderStyle.FixedSingle, Font = _fonts.MonoSmall, TextAlign = HorizontalAlignment.Center, Margin = new Padding(0, 2, 0, 2) }; tb.KeyDown += OnHotkeyKeyDown; tb.TextChanged += delegate { MarkDirty(); }; return tb; }

        private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
        {
            TextBox tb = sender as TextBox; if (tb == null) return;
            e.SuppressKeyPress = true; e.Handled = true;
            if (e.KeyCode == Keys.Back || e.KeyCode == Keys.Delete || e.KeyCode == Keys.Escape) { tb.Text = "None"; UpdateHotkeyConflictsUi(); return; }
            if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu || e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin) return;
            uint mods = (e.Control ? HotkeySpec.MOD_CONTROL : 0u) | (e.Alt ? HotkeySpec.MOD_ALT : 0u) | (e.Shift ? HotkeySpec.MOD_SHIFT : 0u);
            if (!HotkeySpec.HasRequiredModifier(mods))
            {
                ShowHotkeyAlert(T("hk_single_key_err"), ApsilPalette.WarnColor(_colorblind));
                return;
            }
            if (HotkeySpec.TryParse(HotkeySpec.Format(mods, (uint)e.KeyValue), out HotkeyBinding b) && !b.IsEmpty)
            {
                tb.Text = b.DisplayText;
                _externalHotkeyConflicts = null;
                UpdateHotkeyConflictsUi();
            }
        }

        public static bool IsLoopbackHost(string host)
        {
            return GrpcHostValidator.IsLoopbackAddress(host);
        }

        public bool TryValidateGrpcHost(out string error)
        {
            string norm;
            return GrpcHostValidator.TryValidateHost(GrpcHost, out norm, out error);
        }

        private void UpdateGrpcHostWarning()
        {
            if (_lblGrpcHostWarn == null) return;
            string norm, err;
            if (!GrpcHostValidator.TryValidateHost(_txtHost.Text, out norm, out err))
            {
                _lblGrpcHostWarn.Text = "\u2715 " + T("err_grpc_host_rejected");
                _lblGrpcHostWarn.ForeColor = ApsilPalette.ErrColor(_colorblind);
                _lblGrpcHostWarn.Visible = true;
                return;
            }
            bool warn = !IsLoopbackHost(_txtHost.Text);
            _lblGrpcHostWarn.Text = "\u26A0 " + T("warn_grpc_non_loopback");
            _lblGrpcHostWarn.ForeColor = ApsilPalette.WarnColor(_colorblind);
            _lblGrpcHostWarn.Visible = warn;
        }

        public void SetHotkeyConflicts(System.Collections.Generic.IReadOnlyList<string> conflicts)
        {
            _externalHotkeyConflicts = conflicts;
            UpdateHotkeyConflictsUi();
        }

        private void UpdateHotkeyConflictsUi()
        {
            if (_lblHotkeyAlert == null) return;
            if (_externalHotkeyConflicts != null && _externalHotkeyConflicts.Count > 0)
            {
                ShowHotkeyAlert(T("hk_conflict_prefix") + string.Join(", ", _externalHotkeyConflicts), ApsilPalette.ErrColor(_colorblind));
                return;
            }
            HotkeyConfig probe = new HotkeyConfig
            {
                StartStop = _txtHkRec.Text,
                SaveInstantReplay = _txtHkIr.Text,
                Bookmark = _txtHkMark.Text,
                FormationLap = _txtHkFormation.Text,
                ToggleSoloHud = _txtHkSoloHud != null ? _txtHkSoloHud.Text : "None",
                ToggleExtOverlay = _txtHkExtOverlay != null ? _txtHkExtOverlay.Text : "None",
                QuickExtPing = _txtHkExtPing != null ? _txtHkExtPing.Text : "None"
            };
            System.Collections.Generic.List<string> localIssues = Controllers.HotkeyController.ValidateBindings(probe, _allowAdvancedCapture);
            if (localIssues.Count > 0)
                ShowHotkeyAlert(T("hk_conflict_prefix") + string.Join(", ", localIssues), ApsilPalette.ErrColor(_colorblind));
            else
                _lblHotkeyAlert.Visible = false;
        }

        private void ShowHotkeyAlert(string msg, Color color)
        {
            if (_lblHotkeyAlert == null) return;
            _lblHotkeyAlert.Text = "\u26A0 " + msg;
            _lblHotkeyAlert.ForeColor = color;
            _lblHotkeyAlert.Visible = true;
        }

        private void ApplyResponsiveColumns()
        {
            int threshold = UiScale.S(this, 700);
            bool wantSingle = ClientSize.Width > 0 && ClientSize.Width < threshold;
            if (wantSingle == _singleColumn) return;
            _singleColumn = wantSingle;
            _grid.SuspendLayout();
            _grid.ColumnStyles.Clear(); _grid.RowStyles.Clear();
            if (_singleColumn)
            {
                _grid.ColumnCount = 1; _grid.RowCount = 2;
                _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize)); _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                _grid.SetCellPosition(_leftCol, new TableLayoutPanelCellPosition(0, 0)); _leftCol.Margin = new Padding(0, 0, 0, 10);
                _grid.SetCellPosition(_rightCol, new TableLayoutPanelCellPosition(0, 1)); _rightCol.Margin = Padding.Empty;
            }
            else
            {
                _grid.ColumnCount = 2; _grid.RowCount = 1;
                _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F)); _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
                _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                _grid.SetCellPosition(_leftCol, new TableLayoutPanelCellPosition(0, 0)); _leftCol.Margin = new Padding(0, 0, 8, 0);
                _grid.SetCellPosition(_rightCol, new TableLayoutPanelCellPosition(1, 0)); _rightCol.Margin = new Padding(8, 0, 0, 0);
            }
            _grid.ResumeLayout(true);
        }

        public void ApplyUiScale()
        {
            ApplyScaledSizes();
            ApplyResponsiveColumns();
            PerformLayout();
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); if (IsHandleCreated) ApplyResponsiveColumns(); }
        protected override void OnDpiChangedAfterParent(EventArgs e) { ApplyUiScale(); base.OnDpiChangedAfterParent(e); }

        private void ApplyScaledSizes()
        {
            if (_btnRegenAlias != null) _btnRegenAlias.Size = UiScale.S(this, 34, 26);
            if (_btnUserCfg != null) _btnUserCfg.Size = UiScale.S(this, 168, 30);
            if (_btnUserCfgHelp != null) { _btnUserCfgHelp.MinimumSize = UiScale.S(this, 124, 30); _btnUserCfgHelp.Size = UiScale.S(this, 134, 30); }
            if (_btnShowPass != null) _btnShowPass.Size = UiScale.S(this, 86, 26);
            if (_btnTestGrpc != null) _btnTestGrpc.Size = UiScale.S(this, 88, 26);
            if (_pillReadOnly != null) _pillReadOnly.Size = _pillReadOnly.GetPreferredSize(Size.Empty);
            ApplyCloakScaledSizes();
        }

        private void MarkDirty() { if (_suppressEvents || _isDirty) return; _isDirty = true; DirtyChanged?.Invoke(true); }
        private void ClearDirty() { if (!_isDirty) return; _isDirty = false; DirtyChanged?.Invoke(false); }
        public void RevertChanges() { if (_savedSnapshot != null) ApplyConfig(_savedSnapshot); }
        public void TriggerSave() => SaveRequested?.Invoke(this, EventArgs.Empty);

        private static void SetNum(NumericUpDown n, int v) { decimal d = v; if (d < n.Minimum) d = n.Minimum; if (d > n.Maximum) d = n.Maximum; n.Value = d; }
        private static int FindNearestIndex(double[] vals, double target) { int best = 0; double bd = double.MaxValue; for (int i = 0; i < vals.Length; i++) { double d = Math.Abs(vals[i] - target); if (d < bd) { bd = d; best = i; } } return best; }

        public void SetOutputDirectory(string dir) { _txtOutputDir.Text = dir ?? string.Empty; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string OutputDirectory => (_txtOutputDir.Text ?? string.Empty).Trim();
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string GrpcHost => (_txtHost.Text ?? string.Empty).Trim();
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int GrpcPort => (int)_numPort.Value;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string GrpcPassphrase { get => _txtPass.Text ?? string.Empty; set { _suppressEvents = true; try { _txtPass.Text = value ?? string.Empty; } finally { _suppressEvents = false; } } }

        public void ApplyConfig(ClientConfig cfg)
        {
            if (cfg == null) return;
            _savedSnapshot = cfg.Clone();
            _suppressEvents = true;
            try
            {
                _txtOutputDir.Text = cfg.Output.OutputDir ?? "captures";
                _txtPlayerAlias.Text = OutputConfig.SanitizePlayerAlias(cfg.Output.LocalPlayerAlias);
                _tglInstantReplay.Checked = _allowAdvancedCapture && cfg.Output.InstantReplayMode;
                SetNum(_numIrSec, cfg.Output.InstantReplaySeconds);
                _tglAutoSplit.Checked = !_allowAdvancedCapture || cfg.Output.AutoSplitOnMainMenu;
                _tglMinOnRec.Checked = cfg.Overlay.MinimizeOnRecord;
                _tglOcrAlerts.Checked = cfg.Overlay.ShowOcrQualityAlert;
                _tglAutoBookmark.Checked = cfg.Output.AutoBookmarkCombatEvents;
                _txtHost.Text = cfg.Grpc.Host ?? "127.0.0.1";
                SetNum(_numPort, cfg.Grpc.Port);
                _txtPass.Text = cfg.Grpc.Passphrase ?? string.Empty;
                string backend = cfg.Capture != null ? CaptureConfig.NormalizeBackend(cfg.Capture.Backend) : "Auto";
                _cmbBackend.SelectedIndex = backend == "Wgc" ? 1 : (backend == "Gdi" ? 2 : 0);
                _cmbOcrEngine.SelectedIndex = string.Equals(cfg.Ocr.EngineMode, "WinRtOnly", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                SetNum(_numTargetHz, cfg.Ocr.TargetHz); SetNum(_numWorkers, cfg.Ocr.WorkerCount);
                _cmbOverlayScale.SelectedIndex = FindNearestIndex(OverlayScaleValues, cfg.Overlay.GlobalScale);
                _cmbUiScale.SelectedIndex = FindNearestIndex(UiScaleValues, cfg.Ui != null ? cfg.Ui.UiScale : 0.0);
                _tglAutoRegion.Checked = cfg.Ocr.AutoManageRegion;
                _tglBackendTime.Checked = cfg.ClockSync.EnableBackendTime; _tglSntp.Checked = cfg.ClockSync.EnableSntp;
                _txtSntpHost.Text = cfg.ClockSync.SntpHost ?? "time.cloudflare.com";
                _txtHkRec.Text = cfg.Hotkeys.StartStop ?? "None"; _txtHkIr.Text = cfg.Hotkeys.SaveInstantReplay ?? "None"; _txtHkMark.Text = cfg.Hotkeys.Bookmark ?? "None"; _txtHkFormation.Text = cfg.Hotkeys.FormationLap ?? "None";
                ApplyCloakConfig(cfg);
            }
            finally { _suppressEvents = false; }
            UpdateGrpcHostWarning();
            UpdateHotkeyConflictsUi();
            ClearDirty();
        }

        public void ReadConfigInto(ClientConfig cfg)
        {
            if (cfg == null) return;
            cfg.Output.OutputDir = OutputDirectory;
            cfg.Output.LocalPlayerAlias = OutputConfig.SanitizePlayerAlias(_txtPlayerAlias.Text);
            if (_allowAdvancedCapture)
            {
                cfg.Output.InstantReplayMode = _tglInstantReplay.Checked;
                cfg.Output.InstantReplaySeconds = (int)_numIrSec.Value;
                cfg.Output.AutoSplitOnMainMenu = _tglAutoSplit.Checked;
                cfg.Hotkeys.SaveInstantReplay = _txtHkIr.Text;
            }
            else
            {
                cfg.Output.InstantReplayMode = false;
                cfg.Output.AutoSplitOnMainMenu = true;
            }
            cfg.Overlay.MinimizeOnRecord = _tglMinOnRec.Checked;
            cfg.Overlay.ShowOcrQualityAlert = _tglOcrAlerts.Checked;
            cfg.Overlay.GlobalScale = OverlayScaleValues[Math.Max(0, Math.Min(OverlayScaleValues.Length - 1, _cmbOverlayScale.SelectedIndex))];
            if (cfg.Ui == null) cfg.Ui = new UiConfig();
            cfg.Ui.UiScale = UiScaleValues[Math.Max(0, Math.Min(UiScaleValues.Length - 1, _cmbUiScale.SelectedIndex))];
            cfg.Output.AutoBookmarkCombatEvents = _tglAutoBookmark.Checked;
            cfg.Grpc.Host = string.IsNullOrEmpty(GrpcHost) ? "127.0.0.1" : GrpcHost;
            cfg.Grpc.Port = GrpcPort; cfg.Grpc.Passphrase = _txtPass.Text ?? string.Empty; cfg.Grpc.ReadOnly = true;
            if (cfg.Capture == null) cfg.Capture = new CaptureConfig();
            cfg.Capture.Backend = _cmbBackend.SelectedIndex == 1 ? "Wgc" : (_cmbBackend.SelectedIndex == 2 ? "Gdi" : "Auto");
            cfg.Ocr.EngineMode = _cmbOcrEngine.SelectedIndex == 1 ? "WinRtOnly" : "Auto";
            cfg.Ocr.TargetHz = (int)_numTargetHz.Value; cfg.Ocr.WorkerCount = (int)_numWorkers.Value;
            cfg.Ocr.AutoManageRegion = _tglAutoRegion.Checked;
            cfg.ClockSync.EnableBackendTime = _tglBackendTime.Checked; cfg.ClockSync.EnableSntp = _tglSntp.Checked;
            cfg.ClockSync.SntpHost = (_txtSntpHost.Text ?? string.Empty).Trim();
            cfg.Hotkeys.StartStop = _txtHkRec.Text; cfg.Hotkeys.Bookmark = _txtHkMark.Text; cfg.Hotkeys.FormationLap = _txtHkFormation.Text;
            ReadCloakConfigInto(cfg);
        }

        public void MarkSaved(ClientConfig cfg) { if (cfg != null) _savedSnapshot = cfg.Clone(); ClearDirty(); }

        public void SetRunningState(bool isRunning)
        {
            bool en = !isRunning;
            _txtOutputDir.Enabled = en; _txtPlayerAlias.Enabled = en; if (_btnRegenAlias != null) _btnRegenAlias.Enabled = en; _btnBrowse.Enabled = en;
            _tglInstantReplay.Enabled = _allowAdvancedCapture && en; _numIrSec.Enabled = _allowAdvancedCapture && en; _tglAutoSplit.Enabled = _allowAdvancedCapture && en;
            _tglAutoBookmark.Enabled = en; _txtHost.Enabled = en; _numPort.Enabled = en; _txtPass.Enabled = en;
            _cmbBackend.Enabled = en; _cmbOcrEngine.Enabled = en; _numTargetHz.Enabled = en; _numWorkers.Enabled = en;
            _tglAutoRegion.Enabled = en; _tglBackendTime.Enabled = en; _tglSntp.Enabled = en; _txtSntpHost.Enabled = en;
            SetCloakRunningState(isRunning);
        }

        public void SetUserCfgStatus(UserCfgInspection ins)
        {
            if (ins == null || ins.Status == UserCfgStatusKind.MissingFolder)
            {
                _lblUserCfg.Text = T("usercfg_missing_dir");
                _lblUserCfg.ForeColor = ApsilPalette.WarnColor(_colorblind);
                _btnUserCfg.Text = T("btn_choose_sc_dir");
            }
            else if (ins.Status == UserCfgStatusKind.ConfiguredOk)
            {
                _lblUserCfg.Text = "\u2713 " + T("usercfg_ok") + (ins.DisplayInfoLevel ?? 3) + ")";
                _lblUserCfg.ForeColor = ApsilPalette.OkColor(_colorblind);
                _btnUserCfg.Text = T("btn_enable_usercfg");
            }
            else if (ins.Status == UserCfgStatusKind.ConfiguredLow)
            {
                _lblUserCfg.Text = "! " + T("usercfg_low") + (ins.DisplayInfoLevel ?? 0) + ")";
                _lblUserCfg.ForeColor = ApsilPalette.WarnColor(_colorblind);
                _btnUserCfg.Text = T("btn_enable_usercfg");
            }
            else if (ins.Status == UserCfgStatusKind.MissingFile)
            {
                _lblUserCfg.Text = T("usercfg_missing_file");
                _lblUserCfg.ForeColor = ApsilPalette.WarnColor(_colorblind);
                _btnUserCfg.Text = T("btn_enable_usercfg");
            }
            else
            {
                _lblUserCfg.Text = T("usercfg_missing_line");
                _lblUserCfg.ForeColor = ApsilPalette.WarnColor(_colorblind);
                _btnUserCfg.Text = T("btn_enable_usercfg");
            }
        }

        public void SetGrpcTestResult(string text, Color color, bool busy) { _lblTestResult.Text = text ?? string.Empty; _lblTestResult.ForeColor = color; _btnTestGrpc.Enabled = !busy; }
        public void SetClockSyncStatus(string text) { _lblSntpStatus.Text = text ?? string.Empty; }

        public void ApplyLocale(string lang, bool colorblind)
        {
            _lang = UiStrings.NormalizeLang(lang); _colorblind = colorblind;
            Color acc = ApsilPalette.AccentColor(_colorblind);
            _cardMain.Title = _lang == "fr" ? "SORTIES & CAPTURE" : "OUTPUT & CAPTURE"; _cardMain.AccentBarColor = acc;
            _cardGrpc.Title = _lang == "fr" ? "GRPC (LECTURE SEULE) & HORLOGE" : "GRPC (READ-ONLY) & CLOCK"; _cardGrpc.AccentBarColor = ApsilPalette.OkColor(_colorblind);
            _cardHotkeys.Title = _lang == "fr" ? "RACCOURCIS GLOBAUX" : "GLOBAL HOTKEYS"; _cardHotkeys.AccentBarColor = ApsilPalette.InfoColor(_colorblind);

            _lblOutputDir.Text = T("lbl_output_dir"); _lblPlayerAlias.Text = T("lbl_player_alias"); _btnBrowse.Text = T("btn_browse"); _btnOpenFolder.Text = T("btn_open_folder"); _btnOpenViewer.Text = T("btn_open_viewer");
            if (_toolTip != null)
            {
                if (_btnRegenAlias != null) _toolTip.SetToolTip(_btnRegenAlias, T("btn_regen_alias_tip"));
                if (_numTargetHz != null) _toolTip.SetToolTip(_numTargetHz, T("tip_target_hz"));
                if (_lblTargetHz != null) _toolTip.SetToolTip(_lblTargetHz, T("tip_target_hz"));
                if (_numWorkers != null) _toolTip.SetToolTip(_numWorkers, T("tip_workers"));
                if (_lblWorkers != null) _toolTip.SetToolTip(_lblWorkers, T("tip_workers"));
            }
            _btnUserCfgHelp.Text = T("btn_user_cfg"); _lblBackend.Text = T("settings_backend"); _lblOcrEngine.Text = T("lbl_ocr_engine");
            _lblTargetHz.Text = T("lbl_target_hz"); _lblWorkers.Text = T("lbl_workers");
            _lblOverlayScale.Text = T("settings_overlay_scale"); _lblUiScale.Text = T("settings_ui_scale");
            _suppressEvents = true;
            try
            {
                int os = _cmbOverlayScale.SelectedIndex; _cmbOverlayScale.Items.Clear();
                _cmbOverlayScale.Items.AddRange(_lang == "fr" ? new object[] { "Petit (80%)", "Moyen (100%)", "Grand (125%)", "XL (150%)" } : new object[] { "Small (80%)", "Medium (100%)", "Large (125%)", "XL (150%)" });
                _cmbOverlayScale.SelectedIndex = Math.Max(0, Math.Min(3, os));
                int us = _cmbUiScale.SelectedIndex; _cmbUiScale.Items.Clear();
                _cmbUiScale.Items.AddRange(new object[] { "Auto (DPI)", "90%", "100%", "115%", "130%" });
                _cmbUiScale.SelectedIndex = Math.Max(0, Math.Min(4, us));
            }
            finally { _suppressEvents = false; }

            _tglInstantReplay.Text = T("settings_instant_replay"); _tglAutoSplit.Text = T("chk_autosplit");
            _tglMinOnRec.Text = T("settings_min_on_rec"); _tglOcrAlerts.Text = T("chk_ocr_alerts");
            _tglAutoBookmark.Text = T("chk_autobookmark"); _tglAutoRegion.Text = T("settings_auto_region");
            _lblHost.Text = T("lbl_host"); _lblPort.Text = T("lbl_port"); _lblPass.Text = T("lbl_passphrase"); _btnShowPass.Text = T("chk_show"); _btnTestGrpc.Text = T("btn_test_grpc");
            _pillReadOnly.SetStatus(T("badge_readonly"), ApsilPalette.OkColor(_colorblind)); _lblDpapiNote.Text = T("settings_dpapi_badge");
            _tglBackendTime.Text = T("settings_backend_time"); _tglSntp.Text = T("settings_sntp");
            _lblClockSyncNote.Text = T("settings_clock_sync_note");
            _lblHkRec.Text = T("lbl_hk_rec"); _lblHkIr.Text = T("lbl_hk_ir"); _lblHkMark.Text = T("lbl_hk_mark"); _lblHkFormation.Text = T("lbl_hk_formation");
            foreach (DarkButton b in new DarkButton[] { _btnBrowse, _btnOpenFolder, _btnOpenViewer, _btnShowPass, _btnTestGrpc, _btnUserCfg, _btnUserCfgHelp }) b.ColorblindMode = _colorblind;
            foreach (DarkToggleSwitch t in new DarkToggleSwitch[] { _tglInstantReplay, _tglAutoSplit, _tglMinOnRec, _tglOcrAlerts, _tglAutoBookmark, _tglAutoRegion, _tglBackendTime, _tglSntp }) t.ColorblindMode = _colorblind;
            foreach (DarkComboBox cb in new DarkComboBox[] { _cmbBackend, _cmbOcrEngine, _cmbOverlayScale, _cmbUiScale }) cb.ColorblindMode = _colorblind;
            Color hkCol = ApsilPalette.AccentBrightColor(_colorblind); _txtHkRec.ForeColor = hkCol; _txtHkIr.ForeColor = hkCol; _txtHkMark.ForeColor = hkCol; _txtHkFormation.ForeColor = hkCol;
            UpdateGrpcHostWarning();
            UpdateHotkeyConflictsUi();
            ApplyCloakLocale();
            ApplyScaledSizes();
        }
    }
}

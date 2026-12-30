using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Views
{
    public enum PreFlightLedState
    {
        Off = 0,
        Warn = 1,
        Go = 2
    }

    /// <summary>
    /// Avionic Pre-Flight Checklist rack: 3 mandatory LEDs (USER.cfg, CAPTURE, OCR CNN) driving
    /// 3/3 PRÊT + ALL SYSTEMS GO sweep (~450 ms, 0% CPU idle), plus 2 non-blocking opt-in pills
    /// (+gRPC, +Sync) and a collapsible Edit drawer locked during active capture.
    /// </summary>
    public sealed class PreFlightRackControl : UserControl
    {
        public const int MandatoryLedCount = 3;
        private const int TotalSlots = 5;
        private const int SweepDurationMs = 450;
        private const int SweepTickMs = 18;

        private readonly ApsilFonts _fonts;
        private readonly PreFlightLedState[] _states = new PreFlightLedState[TotalSlots];
        private readonly string[] _subValues = new string[TotalSlots];
        private readonly Panel _rackStrip;
        private readonly TableLayoutPanel _drawerBody;
        private readonly Label _lblHeaderStatus, _lblUserCfg, _lblBorderlessHint, _lblGrpcHint, _lblPassphrase, _lblTestResult, _lblDpapiNote, _lblGoSub;
        private readonly TextBox _txtPassphrase;
        private readonly DarkButton _btnToggleDrawer, _btnEnableUserCfg, _btnTogglePass, _btnTestGrpc;
        private readonly DarkPill _pillReadOnly, _pillOptGrpc, _pillOptSync;
        private readonly System.Windows.Forms.Timer _sweepTimer;

        private string _lang = "fr", _lastGrpcStatus = "Disconnected", _clockSyncSummary = "Disabled (local clock)";
        private bool _colorblind, _suppressEvents, _drawerExpanded, _drawerUserToggled, _modelFileOk, _clockSyncEnabled;
        private bool _wasAllGo, _sweepActive, _isRunning, _disposed;
        private double _sweepProgress;
        private long _sweepStartTickMs;
        private UserCfgInspection _lastUserCfg;
        private PipelineSnapshot _lastSnapshot;
        private ClientConfig _lastConfig;

        public event EventHandler EnableUserCfgRequested, AllSystemsGoReached;
        public event Action<string> TestGrpcRequested, PassphraseChanged;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int ReadyCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < MandatoryLedCount; i++) if (_states[i] == PreFlightLedState.Go) n++;
                return n;
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IsAllSystemsGo => ReadyCount == MandatoryLedCount;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IsSweepActive => _sweepActive;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public PreFlightLedState GrpcOptInState => _states[3];

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public PreFlightLedState SyncOptInState => _states[4];

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool AreEditControlsEnabled => _btnEnableUserCfg.Enabled && _txtPassphrase.Enabled;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Passphrase
        {
            get => _txtPassphrase.Text ?? string.Empty;
            set
            {
                _suppressEvents = true;
                try { _txtPassphrase.Text = value ?? string.Empty; }
                finally { _suppressEvents = false; }
                EvaluateStates();
            }
        }

        public PreFlightRackControl(ApsilFonts fonts, string lang, bool colorblind)
        {
            _fonts = fonts;
            _lang = UiStrings.NormalizeLang(lang);
            _colorblind = colorblind;
            DoubleBuffered = true;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Dock = DockStyle.Top;
            BackColor = ApsilPalette.Surface1;
            Padding = new Padding(12, 10, 12, 10);
            for (int i = 0; i < TotalSlots; i++) { _states[i] = PreFlightLedState.Off; _subValues[i] = "--"; }

            _sweepTimer = new System.Windows.Forms.Timer { Interval = SweepTickMs };
            _sweepTimer.Tick += OnSweepTick;

            TableLayoutPanel root = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, BackColor = Color.Transparent };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // Header row: 3/3 status + opt-in pills (+gRPC, +Sync) + Edit button
            TableLayoutPanel hdr = new TableLayoutPanel { ColumnCount = 4, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 6), BackColor = Color.Transparent };
            hdr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            hdr.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            hdr.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            hdr.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _lblHeaderStatus = new Label { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Font = _fonts.DisplaySection, ForeColor = ApsilPalette.TextPrimary, Margin = new Padding(0, 3, 8, 2) };
            _pillOptGrpc = new DarkPill { Font = _fonts.Pill, Margin = new Padding(0, 3, 6, 2), Anchor = AnchorStyles.Right };
            _pillOptSync = new DarkPill { Font = _fonts.Pill, Margin = new Padding(0, 3, 8, 2), Anchor = AnchorStyles.Right };
            _btnToggleDrawer = new DarkButton { AutoSize = false, Size = UiScale.S(this, 108, 26), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, ColorblindMode = _colorblind, Margin = Padding.Empty };
            _btnToggleDrawer.Click += delegate { _drawerUserToggled = true; _drawerExpanded = !_drawerExpanded; SyncDrawerUi(); };
            hdr.Controls.Add(_lblHeaderStatus, 0, 0);
            hdr.Controls.Add(_pillOptGrpc, 1, 0);
            hdr.Controls.Add(_pillOptSync, 2, 0);
            hdr.Controls.Add(_btnToggleDrawer, 3, 0);
            AddRow(root, hdr);

            // 3-LED mandatory rack strip
            _rackStrip = new BufferedPanel { Dock = DockStyle.Top, Height = UiScale.S(this, 68), BackColor = ApsilPalette.BgCanvas, Margin = new Padding(0, 0, 0, 2) };
            _rackStrip.Paint += OnPaintRackStrip;
            AddRow(root, _rackStrip);

            _lblGoSub = new Label { Dock = DockStyle.Top, AutoSize = true, Font = _fonts.BodySmall, ForeColor = ApsilPalette.OkColor(_colorblind), Visible = false, Margin = new Padding(0, 4, 0, 0) };
            AddRow(root, _lblGoSub);

            // Collapsible Edit drawer
            _drawerBody = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 8, 0, 0), BackColor = Color.Transparent, Visible = false };
            _drawerBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            TableLayoutPanel cfgRow = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 6), BackColor = Color.Transparent };
            cfgRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            cfgRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _lblUserCfg = new Label { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextSecondary, Margin = new Padding(0, 4, 8, 4) };
            _btnEnableUserCfg = new DarkButton { Size = UiScale.S(this, 192, 28), Variant = DarkButtonVariant.Primary, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = Padding.Empty };
            _btnEnableUserCfg.Click += delegate { EnableUserCfgRequested?.Invoke(this, EventArgs.Empty); };
            cfgRow.Controls.Add(_lblUserCfg, 0, 0); cfgRow.Controls.Add(_btnEnableUserCfg, 1, 0);
            AddRow(_drawerBody, cfgRow);

            _lblBorderlessHint = new Label { Dock = DockStyle.Top, AutoSize = true, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextMuted, Margin = new Padding(0, 0, 0, 4) };
            AddRow(_drawerBody, _lblBorderlessHint);

            _lblGrpcHint = new Label { Dock = DockStyle.Top, AutoSize = true, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextMuted, Margin = new Padding(0, 2, 0, 4) };
            AddRow(_drawerBody, _lblGrpcHint);

            TableLayoutPanel passRow = new TableLayoutPanel { ColumnCount = 4, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 6), BackColor = Color.Transparent };
            passRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            passRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            passRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            passRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _lblPassphrase = new Label { AutoSize = true, Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleLeft, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextSecondary, Margin = new Padding(0, 4, 8, 4) };
            _txtPassphrase = new TextBox { Dock = DockStyle.Fill, Anchor = AnchorStyles.Left | AnchorStyles.Right, UseSystemPasswordChar = true, BackColor = ApsilPalette.InputBg, ForeColor = ApsilPalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = _fonts.Mono, Margin = new Padding(0, 2, 6, 2) };
            _txtPassphrase.TextChanged += delegate { if (!_suppressEvents) { EvaluateStates(); PassphraseChanged?.Invoke(_txtPassphrase.Text); } };
            _btnTogglePass = new DarkButton { Size = UiScale.S(this, 86, 26), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, ColorblindMode = _colorblind, Margin = new Padding(0, 0, 6, 0) };
            _btnTogglePass.Click += delegate { _txtPassphrase.UseSystemPasswordChar = !_txtPassphrase.UseSystemPasswordChar; };
            _btnTestGrpc = new DarkButton { Size = UiScale.S(this, 92, 26), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = Padding.Empty };
            _btnTestGrpc.Click += delegate { TestGrpcRequested?.Invoke(_txtPassphrase.Text); };
            passRow.Controls.Add(_lblPassphrase, 0, 0); passRow.Controls.Add(_txtPassphrase, 1, 0); passRow.Controls.Add(_btnTogglePass, 2, 0); passRow.Controls.Add(_btnTestGrpc, 3, 0);
            AddRow(_drawerBody, passRow);

            TableLayoutPanel footRow = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, BackColor = Color.Transparent };
            footRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));
            footRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));
            _pillReadOnly = new DarkPill { Font = _fonts.Pill, Margin = new Padding(0, 2, 8, 2) };
            _lblTestResult = new Label { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextMuted, AutoEllipsis = true, Margin = new Padding(0, 4, 8, 2) };
            _lblDpapiNote = new Label { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleRight, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextMuted, AutoEllipsis = true, Margin = new Padding(0, 4, 0, 2) };
            footRow.Controls.Add(_pillReadOnly, 0, 0); footRow.Controls.Add(_lblTestResult, 1, 0); footRow.Controls.Add(_lblDpapiNote, 2, 0);
            AddRow(_drawerBody, footRow);

            AddRow(root, _drawerBody);
            Controls.Add(root);
            ApplyScaledSizes();
            ApplyLocale(_lang, _colorblind);
            CheckModelPresence();
            EvaluateStates();
        }

        private sealed class BufferedPanel : Panel
        {
            public BufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; }
        }

        private void CheckModelPresence()
        {
            try
            {
                string path = ConfigStore.ResolveModelPath(null);
                _modelFileOk = !string.IsNullOrEmpty(path) && File.Exists(path);
            }
            catch { _modelFileOk = false; }
        }

        public void SetRunningState(bool isRunning)
        {
            _isRunning = isRunning;
            bool editable = !isRunning;
            _btnEnableUserCfg.Enabled = editable;
            _txtPassphrase.Enabled = editable;
            _btnTestGrpc.Enabled = editable;
        }

        public void ApplyConfig(ClientConfig cfg)
        {
            _lastConfig = cfg != null ? cfg.Clone() : null;
            _suppressEvents = true;
            try
            {
                _txtPassphrase.Text = (cfg != null && cfg.Grpc != null) ? (cfg.Grpc.Passphrase ?? string.Empty) : string.Empty;
                _clockSyncEnabled = cfg != null && cfg.ClockSync != null && (cfg.ClockSync.EnableBackendTime || cfg.ClockSync.EnableSntp);
            }
            finally { _suppressEvents = false; }
            CheckModelPresence();
            EvaluateStates();
        }

        public void SetUserCfgStatus(UserCfgInspection ins)
        {
            _lastUserCfg = ins;
            bool ok = ins != null && ins.Status == UserCfgStatusKind.ConfiguredOk;
            if (!_drawerUserToggled) _drawerExpanded = !ok;
            SyncDrawerUi();
            EvaluateStates();
        }

        public void SetGrpcTestResult(string text, Color color, bool busy)
        {
            _lblTestResult.Text = text ?? string.Empty;
            _lblTestResult.ForeColor = color;
            _btnTestGrpc.Enabled = !busy && !_isRunning;
            if (!busy && !string.IsNullOrEmpty(text))
            {
                if (text.StartsWith("AuthError", StringComparison.OrdinalIgnoreCase)) _lastGrpcStatus = "AuthError";
                else if (color == ApsilPalette.OkColor(_colorblind)) _lastGrpcStatus = "Connected";
            }
            EvaluateStates();
        }

        public void SetClockSyncStatus(string summary)
        {
            _clockSyncSummary = string.IsNullOrWhiteSpace(summary) ? "Disabled (local clock)" : summary;
            EvaluateStates();
        }

        public void UpdateSnapshot(PipelineSnapshot snap)
        {
            _lastSnapshot = snap;
            if (snap != null)
            {
                _lastGrpcStatus = snap.GrpcStatus ?? _lastGrpcStatus;
                if (!string.IsNullOrEmpty(snap.ClockSyncSummary)) _clockSyncSummary = snap.ClockSyncSummary;
            }
            EvaluateStates();
        }

        public void SetIndicatorsForTest(PreFlightLedState[] states)
        {
            if (states == null || (states.Length != MandatoryLedCount && states.Length != TotalSlots)) return;
            for (int i = 0; i < states.Length; i++) _states[i] = states[i];
            OnStatesUpdated();
        }

        public void AdvanceSweepForTest(double progress01)
        {
            if (!_sweepActive) return;
            _sweepProgress = Math.Max(0.0, Math.Min(1.0, progress01));
            if (_sweepProgress >= 1.0) StopSweep();
            _rackStrip.Invalidate();
        }

        private void EvaluateStates()
        {
            bool fr = _lang == "fr";
            // 0. USER.cfg (mandatory)
            bool cfgOk = _lastUserCfg != null && _lastUserCfg.Status == UserCfgStatusKind.ConfiguredOk;
            _states[0] = cfgOk ? PreFlightLedState.Go : PreFlightLedState.Warn;
            _subValues[0] = cfgOk ? ("r_Display=" + (_lastUserCfg.DisplayInfoLevel ?? 3)) : UiStrings.Get(_lang, "preflight_action_req");

            // 1. CAPTURE (mandatory)
            bool capErr = _lastSnapshot != null && _lastSnapshot.CaptureErrors > 0;
            string backend = (_lastConfig != null && _lastConfig.Capture != null && !string.IsNullOrWhiteSpace(_lastConfig.Capture.Backend))
                ? _lastConfig.Capture.Backend : "WGC";
            int hz = (_lastConfig != null && _lastConfig.Ocr != null) ? _lastConfig.Ocr.TargetHz : 30;
            _states[1] = capErr ? PreFlightLedState.Warn : PreFlightLedState.Go;
            _subValues[1] = (_lastSnapshot != null && _lastSnapshot.IsRunning)
                ? string.Format(CultureInfo.InvariantCulture, "{0} {1:0.#}Hz", backend, _lastSnapshot.CaptureHz)
                : string.Format(CultureInfo.InvariantCulture, "{0} {1}Hz", backend, hz);

            // 2. OCR CNN (mandatory)
            bool ocrWarn = _lastSnapshot != null && _lastSnapshot.IsRunning && !string.IsNullOrEmpty(_lastSnapshot.OcrQualityWarning);
            _states[2] = ocrWarn ? PreFlightLedState.Warn : (_modelFileOk ? PreFlightLedState.Go : PreFlightLedState.Warn);
            _subValues[2] = (_lastSnapshot != null && _lastSnapshot.IsRunning)
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}ms · {1:0.#}Hz", _lastSnapshot.AvgOcrLatencyMs, _lastSnapshot.OcrHz)
                : (_modelFileOk ? "Mini-CNN v4" : "WinRT");

            // 3. Opt-in pill: +gRPC RO
            bool grpcConn = string.Equals(_lastGrpcStatus, "Connected", StringComparison.OrdinalIgnoreCase);
            bool grpcAuth = string.Equals(_lastGrpcStatus, "AuthError", StringComparison.OrdinalIgnoreCase);
            bool hasPass = !string.IsNullOrWhiteSpace(_txtPassphrase.Text);
            _states[3] = grpcConn ? PreFlightLedState.Go : ((grpcAuth || hasPass) ? PreFlightLedState.Warn : PreFlightLedState.Off);
            _subValues[3] = grpcConn ? "+gRPC RO" : (grpcAuth ? "+gRPC !" : (hasPass ? (fr ? "+gRPC veille" : "+gRPC idle") : "+gRPC off"));

            // 4. Opt-in pill: +Sync /time
            string cs = _clockSyncSummary ?? string.Empty;
            bool synced = cs.IndexOf("ms", StringComparison.OrdinalIgnoreCase) >= 0 &&
                          cs.IndexOf("Unavailable", StringComparison.OrdinalIgnoreCase) < 0 &&
                          cs.IndexOf("Disabled", StringComparison.OrdinalIgnoreCase) < 0;
            _states[4] = synced ? PreFlightLedState.Go : (_clockSyncEnabled ? PreFlightLedState.Warn : PreFlightLedState.Off);
            _subValues[4] = synced ? ("+Sync " + TrimClockLabel(cs)) : (_clockSyncEnabled ? "+Sync ..." : "+Sync local");

            OnStatesUpdated();
        }

        private void OnStatesUpdated()
        {
            bool allGo = IsAllSystemsGo;
            bool fr = _lang == "fr";
            if (allGo && !_wasAllGo)
            {
                _wasAllGo = true;
                StartSweep();
                AllSystemsGoReached?.Invoke(this, EventArgs.Empty);
            }
            else if (!allGo)
            {
                _wasAllGo = false;
                if (_sweepActive) StopSweep();
            }

            if (allGo)
            {
                bool grpcReady = _states[3] == PreFlightLedState.Go;
                _lblHeaderStatus.Text = fr ? "\u2726 3/3 PR\u00CAT \u00B7 ALL SYSTEMS GO" : "\u2726 3/3 READY \u00B7 ALL SYSTEMS GO";
                _lblHeaderStatus.ForeColor = ApsilPalette.OkColor(_colorblind);
                _lblGoSub.Text = grpcReady
                    ? (fr ? "Capture compl\u00E8te pr\u00EAte (OCR + gRPC lecture seule)." : "Full capture ready (OCR + read-only gRPC).")
                    : (fr ? "OCR pr\u00EAt \u2014 gRPC (fortement recommand\u00E9) inactif : sans gRPC, modes AC/Gunrush, boucliers, vitaux FPS et d\u00E9tails combat seront absents."
                          : "OCR ready \u2014 gRPC (strongly recommended) inactive: without gRPC, AC/Gunrush modes, shields, FPS vitals & combat events are unavailable.");
                _lblGoSub.ForeColor = grpcReady ? ApsilPalette.OkColor(_colorblind) : ApsilPalette.WarnColor(_colorblind);
                _lblGoSub.Visible = true;
            }
            else
            {
                _lblHeaderStatus.Text = (fr ? "PR\u00C9-VOL " : "PRE-FLIGHT ") + ReadyCount.ToString(CultureInfo.InvariantCulture) + "/3";
                _lblHeaderStatus.ForeColor = ApsilPalette.TextPrimary;
                _lblGoSub.Visible = false;
            }

            Color grpcCol = _states[3] == PreFlightLedState.Go ? ApsilPalette.OkColor(_colorblind)
                : (_states[3] == PreFlightLedState.Warn ? ApsilPalette.WarnColor(_colorblind) : ApsilPalette.TextMuted);
            Color syncCol = _states[4] == PreFlightLedState.Go ? ApsilPalette.OkColor(_colorblind)
                : (_states[4] == PreFlightLedState.Warn ? ApsilPalette.WarnColor(_colorblind) : ApsilPalette.TextMuted);
            _pillOptGrpc.SetStatus(_subValues[3] ?? "+gRPC", grpcCol);
            _pillOptSync.SetStatus(_subValues[4] ?? "+Sync", syncCol);
            _pillOptGrpc.Size = _pillOptGrpc.GetPreferredSize(Size.Empty);
            _pillOptSync.Size = _pillOptSync.GetPreferredSize(Size.Empty);

            _rackStrip.Invalidate();
            Invalidate();
        }

        private void StartSweep()
        {
            if (_disposed || !Visible) return;
            _sweepActive = true;
            _sweepProgress = 0.0;
            _sweepStartTickMs = Environment.TickCount64;
            _sweepTimer.Start();
        }

        private void StopSweep()
        {
            _sweepActive = false;
            _sweepProgress = 0.0;
            if (_sweepTimer.Enabled) _sweepTimer.Stop();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible && _sweepActive) StopSweep();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Color border = IsAllSystemsGo ? ApsilPalette.PillBorder(ApsilPalette.OkColor(_colorblind)) : ApsilPalette.Border;
            using (Pen p = new Pen(border, 1f))
                e.Graphics.DrawRectangle(p, 0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            Color bar = IsAllSystemsGo ? ApsilPalette.OkColor(_colorblind) : ApsilPalette.AccentColor(_colorblind);
            using (SolidBrush br = new SolidBrush(bar))
                e.Graphics.FillRectangle(br, 0, 0, Math.Max(2, UiScale.S(this, 3)), Height);
        }

        private void OnPaintRackStrip(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            Rectangle rc = _rackStrip.ClientRectangle;
            if (rc.Width <= 4 || rc.Height <= 4) return;

            int barH = UiScale.S(this, 5);
            int cellH = Math.Max(20, rc.Height - barH - 2);
            string[] labels = { "USER.cfg", "CAPTURE", "OCR CNN" };
            int colW = rc.Width / MandatoryLedCount;
            int ledD = UiScale.S(this, 10);
            int haloD = UiScale.S(this, 20);

            for (int i = 0; i < MandatoryLedCount; i++)
            {
                int x = i * colW;
                int w = (i == MandatoryLedCount - 1) ? (rc.Width - x) : colW;
                if (i > 0)
                    using (Pen sep = new Pen(ApsilPalette.Border, 1f)) g.DrawLine(sep, x, UiScale.S(this, 8), x, cellH - UiScale.S(this, 6));

                Color ledCol = _states[i] == PreFlightLedState.Go ? ApsilPalette.OkColor(_colorblind)
                    : (_states[i] == PreFlightLedState.Warn ? ApsilPalette.WarnColor(_colorblind) : Color.FromArgb(0x3A, 0x3D, 0x45));

                int cx = x + UiScale.S(this, 16);
                int cy = cellH / 2 - UiScale.S(this, 4);
                if (_states[i] != PreFlightLedState.Off)
                {
                    using (GraphicsPath gp = new GraphicsPath())
                    {
                        gp.AddEllipse(cx - haloD / 2, cy - haloD / 2, haloD, haloD);
                        using (PathGradientBrush pgb = new PathGradientBrush(gp))
                        {
                            pgb.CenterColor = Color.FromArgb(_states[i] == PreFlightLedState.Go ? 115 : 85, ledCol);
                            pgb.SurroundColors = new Color[] { Color.FromArgb(0, ledCol) };
                            g.FillEllipse(pgb, cx - haloD / 2, cy - haloD / 2, haloD, haloD);
                        }
                    }
                }
                using (SolidBrush lb = new SolidBrush(ledCol)) g.FillEllipse(lb, cx - ledD / 2, cy - ledD / 2, ledD, ledD);

                int tx = cx + haloD / 2 + UiScale.S(this, 4);
                int tw = Math.Max(16, (x + w) - tx - UiScale.S(this, 6));
                Rectangle titleRect = new Rectangle(tx, UiScale.S(this, 11), tw, UiScale.S(this, 19));
                Rectangle subRect = new Rectangle(tx, UiScale.S(this, 31), tw, UiScale.S(this, 19));
                TextRenderer.DrawText(g, labels[i], _fonts.BodyBold, titleRect, ApsilPalette.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, _subValues[i] ?? "--", _fonts.MonoSmall, subRect, _states[i] == PreFlightLedState.Go ? ApsilPalette.TextSecondary : ApsilPalette.TextMuted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            // Progress bar 0..3/3
            Rectangle track = new Rectangle(0, rc.Height - barH, rc.Width, barH);
            using (SolidBrush tbg = new SolidBrush(ApsilPalette.Surface2)) g.FillRectangle(tbg, track);
            int fillW = (int)Math.Round(rc.Width * (ReadyCount / (double)MandatoryLedCount));
            if (fillW > 0)
            {
                Color pCol = IsAllSystemsGo ? ApsilPalette.OkColor(_colorblind) : ApsilPalette.AccentColor(_colorblind);
                using (SolidBrush pfg = new SolidBrush(pCol)) g.FillRectangle(pfg, 0, track.Y, fillW, barH);
            }

            // Rising-edge diagonal sweep (~450 ms)
            if (_sweepActive && _sweepProgress >= 0.0 && _sweepProgress < 1.0)
            {
                float bandW = Math.Max(60f, rc.Width * 0.24f);
                float cx = (float)(-bandW + (rc.Width + bandW * 2f) * _sweepProgress);
                RectangleF sweepRect = new RectangleF(cx, 0, bandW, rc.Height);
                Color swCol = ApsilPalette.OkColor(_colorblind);
                using (LinearGradientBrush lgb = new LinearGradientBrush(sweepRect, Color.FromArgb(0, swCol), Color.FromArgb(110, Color.White), 22f))
                {
                    ColorBlend cb = new ColorBlend(3);
                    cb.Colors = new Color[] { Color.FromArgb(0, swCol), Color.FromArgb(105, Color.White), Color.FromArgb(0, swCol) };
                    cb.Positions = new float[] { 0f, 0.5f, 1f };
                    lgb.InterpolationColors = cb;
                    g.FillRectangle(lgb, sweepRect);
                }
            }
        }

        private void OnSweepTick(object sender, EventArgs e)
        {
            if (_disposed || !Visible || !_sweepActive) { StopSweep(); return; }
            double elapsed = Math.Max(0.0, Environment.TickCount64 - _sweepStartTickMs);
            _sweepProgress = Math.Min(1.0, elapsed / SweepDurationMs);
            if (_sweepProgress >= 1.0) StopSweep();
            _rackStrip.Invalidate();
        }

        private void SyncDrawerUi()
        {
            _drawerBody.Visible = _drawerExpanded;
            bool fr = _lang == "fr";
            _btnToggleDrawer.Text = _drawerExpanded ? (fr ? "Replier \u25B4" : "Collapse \u25B4") : (fr ? "Modifier \u25BE" : "Edit \u25BE");
            bool ok = _lastUserCfg != null && _lastUserCfg.Status == UserCfgStatusKind.ConfiguredOk;
            if (_lastUserCfg == null || _lastUserCfg.Status == UserCfgStatusKind.MissingFolder)
            { _lblUserCfg.Text = UiStrings.Get(_lang, "usercfg_missing_dir"); _lblUserCfg.ForeColor = ApsilPalette.WarnColor(_colorblind); _btnEnableUserCfg.Text = UiStrings.Get(_lang, "btn_choose_sc_dir"); }
            else if (ok)
            { _lblUserCfg.Text = "\u2713 " + UiStrings.Get(_lang, "usercfg_ok") + (_lastUserCfg.DisplayInfoLevel ?? 3) + ")"; _lblUserCfg.ForeColor = ApsilPalette.OkColor(_colorblind); _btnEnableUserCfg.Text = UiStrings.Get(_lang, "btn_enable_usercfg"); }
            else
            {
                _lblUserCfg.Text = _lastUserCfg.Status == UserCfgStatusKind.ConfiguredLow ? ("! " + UiStrings.Get(_lang, "usercfg_low") + (_lastUserCfg.DisplayInfoLevel ?? 0) + ")") : (_lastUserCfg.Status == UserCfgStatusKind.MissingDisplayInfo ? UiStrings.Get(_lang, "usercfg_missing_line") : UiStrings.Get(_lang, "usercfg_missing_file"));
                _lblUserCfg.ForeColor = ApsilPalette.WarnColor(_colorblind); _btnEnableUserCfg.Text = UiStrings.Get(_lang, "btn_enable_usercfg");
            }
        }

        public void ApplyLocale(string lang, bool colorblind)
        {
            _lang = UiStrings.NormalizeLang(lang);
            _colorblind = colorblind;
            foreach (DarkButton b in new DarkButton[] { _btnToggleDrawer, _btnEnableUserCfg, _btnTogglePass, _btnTestGrpc }) b.ColorblindMode = _colorblind;
            _lblBorderlessHint.Text = UiStrings.Get(_lang, "lbl_borderless_hint");
            _lblGrpcHint.Text = UiStrings.Get(_lang, "lbl_grpc_hint");
            _lblPassphrase.Text = UiStrings.Get(_lang, "lbl_passphrase");
            _btnTogglePass.Text = UiStrings.Get(_lang, "chk_show");
            _btnTestGrpc.Text = UiStrings.Get(_lang, "btn_test_grpc");
            _lblDpapiNote.Text = "Windows DPAPI CurrentUser";
            _pillReadOnly.SetStatus(UiStrings.Get(_lang, "badge_readonly"), ApsilPalette.OkColor(_colorblind));
            SyncDrawerUi();
            ApplyScaledSizes();
            EvaluateStates();
        }

        public void ApplyUiScale() => ApplyScaledSizes();

        private void ApplyScaledSizes()
        {
            _rackStrip.Height = UiScale.S(this, 68);
            _btnToggleDrawer.Size = UiScale.S(this, 108, 26);
            _btnEnableUserCfg.Size = UiScale.S(this, 192, 28);
            _btnTogglePass.Size = UiScale.S(this, 86, 26);
            _btnTestGrpc.Size = UiScale.S(this, 92, 26);
            _pillReadOnly.Size = _pillReadOnly.GetPreferredSize(Size.Empty);
            _pillOptGrpc.Size = _pillOptGrpc.GetPreferredSize(Size.Empty);
            _pillOptSync.Size = _pillOptSync.GetPreferredSize(Size.Empty);
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            ApplyScaledSizes();
            base.OnDpiChangedAfterParent(e);
        }

        private static string TrimClockLabel(string s)
        {
            int idx = s.IndexOf(':');
            string tail = idx >= 0 && idx + 1 < s.Length ? s.Substring(idx + 1).Trim() : s.Trim();
            return tail.Length > 10 ? tail.Substring(0, 10) : tail;
        }

        private static void AddRow(TableLayoutPanel stack, Control c)
        { int idx = stack.RowCount++; stack.RowStyles.Add(new RowStyle(SizeType.AutoSize)); stack.Controls.Add(c, 0, idx); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                StopSweep();
                _sweepTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

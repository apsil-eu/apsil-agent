using System;
using System.Drawing;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Views
{
    public sealed class DebugView : UserControl
    {
        private readonly ApsilFonts _fonts;
        private readonly bool _supportsProbe;
        private string _lang = "en";
        private bool _colorblind;
        private bool _suppressEvents;
        private string _lastOcrText = string.Empty;

        private DarkCardPanel _cardMetrics;
        private Label _lblCapture;
        private Label _lblOcr;
        private Label _lblGrpc;
        private Label _lblFrames;
        private Label _lblOutput;
        private Label _lblPos;
        private Label _lblLook;
        private Label _lblPerfDiag;
        private Label _lblVitalsProbe;
        private DarkButton _btnExportDiag;

        private DarkCardPanel _cardRegion;
        private DarkButton _btnAutoDetect;
        private DarkToggleSwitch _tglAdjustVisual;
        private DarkButton _btnPresetTr;
        private NumericUpDown _numX;
        private NumericUpDown _numY;
        private NumericUpDown _numW;
        private NumericUpDown _numH;
        private DarkToggleSwitch _tglGuideBox;
        private DarkToggleSwitch _tglDetailedHud;
        private DarkToggleSwitch _tglJsonl;
        private Label _lblDetectStatus;

        private DarkCardPanel _cardPreview;
        private TextBox _txtOcrPreview;

        private DarkCardPanel _cardProbe;
        private DarkToggleSwitch _tglProbe;
        private Label _lblProbeTag;
        private TextBox _txtProbeTag;
        private Label _lblProbeMax;
        private NumericUpDown _numProbeMax;
        private DarkButton _btnOpenProbe;
        private Label _lblProbeStatus;

        public event EventHandler AutoDetectRequested;
        public event EventHandler PresetTopRightRequested;
        public event Action<bool> AdjustVisuallyChanged;
        public event EventHandler OverlayToggleChanged;
        public event EventHandler DebugSettingsChanged;
        public event EventHandler CaptureRegionChanged;
        public event EventHandler OpenProbeRequested;
        public event EventHandler ProbeSettingsChanged;
        public event EventHandler ExportDiagnosticRequested;

        public DebugView(ApsilFonts fonts, bool supportsProbe, string lang, bool colorblind)
        {
            _fonts = fonts;
            _supportsProbe = supportsProbe;
            _lang = UiStrings.NormalizeLang(lang);
            _colorblind = colorblind;

            BackColor = ApsilPalette.BgCanvas;
            ForeColor = ApsilPalette.TextPrimary;
            Font = _fonts.Body;
            Dock = DockStyle.Fill;
            AutoScroll = true;
            Padding = new Padding(18, 14, 18, 14);

            BuildLayout();
            ApplyLocale(_lang, _colorblind);
        }

        private string T(string key) { return UiStrings.Get(_lang, key); }

        private void BuildLayout()
        {
            TableLayoutPanel stack = new TableLayoutPanel
            {
                ColumnCount = 1,
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = ApsilPalette.BgCanvas
            };
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // 1. Live Pipeline Metrics
            _cardMetrics = MakeCard();
            FlowLayoutPanel mCol = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.Transparent, Margin = new Padding(0) };
            _lblCapture = MakeMono("Capture / Fusion: 0.0 Hz / 0.0 Hz");
            _lblOcr = MakeMono("OCR: 0.0 Hz | avg 0.0 ms | p95 0.0 ms | Idle");
            _lblGrpc = MakeMono("gRPC: Disconnected | 0.0 Hz | seq -");
            _lblFrames = MakeMono("Frames: 0 | outliers 0 | sink err 0");
            _lblOutput = MakeMono("Output: -");
            _lblPos = MakeMono("WorldPos / Ship: -");
            _lblLook = MakeMono("CamDir / Speed: -");
            _lblPerfDiag = MakeMono("Diag (RAM): -");
            _lblVitalsProbe = MakeMono("ActorVitals (RAM): -");
            _btnExportDiag = new DarkButton { Size = new Size(168, 26), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = new Padding(0, 6, 0, 2) };
            _btnExportDiag.Click += delegate { ExportDiagnosticRequested?.Invoke(this, EventArgs.Empty); };
            mCol.Controls.AddRange(new Control[] { _lblCapture, _lblOcr, _lblGrpc, _lblFrames, _lblOutput, _lblPos, _lblLook, _lblPerfDiag, _lblVitalsProbe, _btnExportDiag });
            _cardMetrics.Controls.Add(mCol);
            AddRow(stack, _cardMetrics);

            // 2. Manual region & calibration (compact explicit row heights — fixes Capture 7 dead space)
            _cardRegion = MakeCard();
            TableLayoutPanel regBody = MakeCardStack();
            FlowLayoutPanel btnRow = MakeCompactRow(34);
            _btnAutoDetect = new DarkButton { Size = new Size(148, 28), Variant = DarkButtonVariant.Primary, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = new Padding(0, 1, 8, 2) };
            _btnAutoDetect.Click += delegate { if (AutoDetectRequested != null) AutoDetectRequested(this, EventArgs.Empty); };
            _btnPresetTr = new DarkButton { Size = new Size(134, 28), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, ColorblindMode = _colorblind, Margin = new Padding(0, 1, 12, 2) };
            _btnPresetTr.Click += delegate { if (PresetTopRightRequested != null) PresetTopRightRequested(this, EventArgs.Empty); };
            _tglAdjustVisual = new DarkToggleSwitch { Size = new Size(164, 24), Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextPrimary, ColorblindMode = _colorblind, Margin = new Padding(0, 3, 0, 2) };
            _tglAdjustVisual.CheckedChanged += delegate { if (!_suppressEvents && AdjustVisuallyChanged != null) AdjustVisuallyChanged(_tglAdjustVisual.Checked); };
            btnRow.Controls.AddRange(new Control[] { _btnAutoDetect, _btnPresetTr, _tglAdjustVisual });

            FlowLayoutPanel regRow = MakeCompactRow(28);
            _numX = MakeNum(-32768, 32768);
            _numY = MakeNum(-32768, 32768);
            _numW = MakeNum(64, 16384);
            _numH = MakeNum(64, 16384);
            regRow.Controls.AddRange(new Control[] { MakeLbl("X:"), _numX, MakeLbl("Y:"), _numY, MakeLbl("W:"), _numW, MakeLbl("H:"), _numH });

            FlowLayoutPanel dbgToggles = MakeCompactRow(28);
            _tglGuideBox = MakeToggle(delegate { if (!_suppressEvents && OverlayToggleChanged != null) OverlayToggleChanged(this, EventArgs.Empty); });
            _tglDetailedHud = MakeToggle(delegate { if (!_suppressEvents && OverlayToggleChanged != null) OverlayToggleChanged(this, EventArgs.Empty); });
            _tglJsonl = MakeToggle(delegate { if (!_suppressEvents && DebugSettingsChanged != null) DebugSettingsChanged(this, EventArgs.Empty); });
            _lblDetectStatus = new Label { AutoSize = true, Margin = new Padding(8, 4, 0, 0), Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextMuted };
            dbgToggles.Controls.AddRange(new Control[] { _tglGuideBox, _tglDetailedHud, _tglJsonl, _lblDetectStatus });
            AddCardRow(regBody, btnRow); AddCardRow(regBody, regRow); AddCardRow(regBody, dbgToggles);
            _cardRegion.Controls.Add(regBody);
            AddRow(stack, _cardRegion);

            // 3. Raw OCR preview
            _cardPreview = MakeCard();
            _txtOcrPreview = new TextBox
            {
                Dock = DockStyle.Top,
                Height = 112,
                Multiline = true,
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = ScrollBars.Both,
                BackColor = ApsilPalette.InputBg,
                ForeColor = ApsilPalette.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = _fonts.MonoSmall,
                Text = "(waiting for OCR lines...)"
            };
            _lastOcrText = _txtOcrPreview.Text;
            _cardPreview.Controls.Add(_txtOcrPreview);
            AddRow(stack, _cardPreview);

            // 4. Optional diagnostic probe card (only when extension supports it)
            if (_supportsProbe)
            {
                _cardProbe = MakeCard();
                TableLayoutPanel probeBody = MakeCardStack();
                FlowLayoutPanel pRow = MakeFlowRow();
                _tglProbe = MakeToggle(delegate { if (!_suppressEvents && ProbeSettingsChanged != null) ProbeSettingsChanged(this, EventArgs.Empty); });
                _lblProbeTag = MakeLbl("Tag:");
                _txtProbeTag = new TextBox { Width = 108, MaxLength = 32, BackColor = ApsilPalette.InputBg, ForeColor = ApsilPalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = _fonts.MonoSmall, Margin = new Padding(0, 3, 8, 0) };
                _txtProbeTag.Leave += delegate { if (!_suppressEvents && ProbeSettingsChanged != null) ProbeSettingsChanged(this, EventArgs.Empty); };
                _lblProbeMax = MakeLbl("Max:");
                _numProbeMax = new NumericUpDown { Minimum = 20, Maximum = 1000, Value = 300, Width = 62, BackColor = ApsilPalette.InputBg, ForeColor = ApsilPalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = _fonts.MonoSmall, Margin = new Padding(0, 3, 8, 0) };
                _numProbeMax.MouseWheel += SuppressNumericMouseWheel;
                _numProbeMax.ValueChanged += delegate { if (!_suppressEvents && ProbeSettingsChanged != null) ProbeSettingsChanged(this, EventArgs.Empty); };
                _btnOpenProbe = new DarkButton { Size = new Size(104, 26), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, ColorblindMode = _colorblind };
                _btnOpenProbe.Click += delegate { if (OpenProbeRequested != null) OpenProbeRequested(this, EventArgs.Empty); };
                pRow.Controls.AddRange(new Control[] { _tglProbe, _lblProbeTag, _txtProbeTag, _lblProbeMax, _numProbeMax, _btnOpenProbe });
                _lblProbeStatus = new Label { Dock = DockStyle.Top, Height = 20, Font = _fonts.MonoSmall, ForeColor = ApsilPalette.TextMuted, Text = "Probe: Off", AutoEllipsis = true };
                AddCardRow(probeBody, pRow); AddCardRow(probeBody, _lblProbeStatus);
                _cardProbe.Controls.Add(probeBody);
                AddRow(stack, _cardProbe);
            }

            Controls.Add(stack);
            ApplyScaledSizes();
        }

        public void ApplyUiScale()
        {
            ApplyScaledSizes();
            PerformLayout();
        }

        private void ApplyScaledSizes()
        {
            if (_btnAutoDetect != null) _btnAutoDetect.Size = UiScale.S(this, 148, 28);
            if (_btnPresetTr != null) _btnPresetTr.Size = UiScale.S(this, 134, 28);
            if (_tglAdjustVisual != null) _tglAdjustVisual.Size = UiScale.S(this, 164, 24);
            foreach (NumericUpDown n in new NumericUpDown[] { _numX, _numY, _numW, _numH }) if (n != null) n.Width = UiScale.S(this, 74);
            if (_txtOcrPreview != null) _txtOcrPreview.Height = UiScale.S(this, 112);
            if (_txtProbeTag != null) _txtProbeTag.Width = UiScale.S(this, 108);
            if (_numProbeMax != null) _numProbeMax.Width = UiScale.S(this, 62);
            if (_btnOpenProbe != null) _btnOpenProbe.Size = UiScale.S(this, 104, 26);
            if (_lblProbeStatus != null) _lblProbeStatus.Height = UiScale.S(this, 20);
            if (_btnExportDiag != null) _btnExportDiag.Size = UiScale.S(this, 168, 26);
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            ApplyUiScale();
            base.OnDpiChangedAfterParent(e);
        }

        private DarkCardPanel MakeCard()
        {
            return new DarkCardPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, CardPadding = 12, Margin = new Padding(0, 0, 0, 10), TitleFont = _fonts.DisplaySection, CardBackColor = ApsilPalette.Surface1, BorderColor = ApsilPalette.Border };
        }
        private static TableLayoutPanel MakeCardStack() { TableLayoutPanel t = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0), BackColor = Color.Transparent }; t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F)); return t; }
        private static FlowLayoutPanel MakeFlowRow() { return new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0, 0, 0, 4), BackColor = Color.Transparent }; }
        private FlowLayoutPanel MakeCompactRow(int heightPx) { return new FlowLayoutPanel { Dock = DockStyle.Top, Height = UiScale.S(this, heightPx), WrapContents = false, Margin = new Padding(0, 0, 0, 4), BackColor = Color.Transparent }; }
        private static void AddCardRow(TableLayoutPanel t, Control c) { int idx = t.RowCount++; t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.Controls.Add(c, 0, idx); }
        private Label MakeMono(string text) { return new Label { AutoSize = true, Font = _fonts.MonoSmall, ForeColor = ApsilPalette.TextPrimary, Text = text, Margin = new Padding(0, 1, 0, 1) }; }
        private Label MakeLbl(string text) { return new Label { AutoSize = true, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextSecondary, Text = text, Margin = new Padding(2, 5, 4, 0) }; }

        private NumericUpDown MakeNum(int min, int max)
        {
            NumericUpDown n = new NumericUpDown { Minimum = min, Maximum = max, Width = 74, BackColor = ApsilPalette.InputBg, ForeColor = ApsilPalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = _fonts.MonoSmall, Margin = new Padding(0, 2, 10, 0) };
            n.MouseWheel += SuppressNumericMouseWheel;
            n.ValueChanged += delegate { if (!_suppressEvents && CaptureRegionChanged != null) CaptureRegionChanged(this, EventArgs.Empty); };
            return n;
        }

        private static void SuppressNumericMouseWheel(object sender, MouseEventArgs e)
        {
            HandledMouseEventArgs h = e as HandledMouseEventArgs;
            if (h != null) h.Handled = true;
        }

        private DarkToggleSwitch MakeToggle(EventHandler onChange)
        {
            DarkToggleSwitch sw = new DarkToggleSwitch { Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextPrimary, ColorblindMode = _colorblind, Size = new Size(138, 24), Margin = new Padding(0, 1, 10, 0) };
            if (onChange != null) sw.CheckedChanged += onChange;
            return sw;
        }

        private static void AddRow(TableLayoutPanel stack, Control c)
        {
            int idx = stack.RowCount++;
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.Controls.Add(c, 0, idx);
        }

        private static void SetNum(NumericUpDown n, int v)
        {
            decimal d = v;
            if (d < n.Minimum) d = n.Minimum;
            if (d > n.Maximum) d = n.Maximum;
            n.Value = d;
        }

        public void ApplyConfig(ClientConfig cfg)
        {
            if (cfg == null) return;
            _suppressEvents = true;
            try
            {
                SetRegion(cfg.CaptureRegion);
                _tglGuideBox.Checked = cfg.Overlay.ShowCaptureGuide;
                _tglDetailedHud.Checked = cfg.Overlay.DetailedHud;
                _tglAdjustVisual.Checked = !cfg.Overlay.ClickThrough;
                _tglJsonl.Checked = cfg.Output.EnableJsonlSink;
                if (_supportsProbe)
                {
                    _tglProbe.Checked = cfg.Ocr.SaveOcrDebugCrops;
                    _txtProbeTag.Text = cfg.Ocr.DebugProbeTag ?? string.Empty;
                    SetNum(_numProbeMax, cfg.Ocr.DebugProbeMaxCrops);
                }
            }
            finally { _suppressEvents = false; }
        }

        public void SetRegion(CaptureRegionConfig region)
        {
            if (region == null) return;
            bool prev = _suppressEvents;
            _suppressEvents = true;
            try { SetNum(_numX, region.X); SetNum(_numY, region.Y); SetNum(_numW, region.Width); SetNum(_numH, region.Height); }
            finally { _suppressEvents = prev; }
        }

        public CaptureRegionConfig ReadRegion()
        {
            CaptureRegionConfig r = new CaptureRegionConfig { X = (int)_numX.Value, Y = (int)_numY.Value, Width = (int)_numW.Value, Height = (int)_numH.Value };
            r.NormalizeAndClamp();
            return r;
        }

        public void ReadConfigInto(ClientConfig cfg)
        {
            if (cfg == null) return;
            cfg.CaptureRegion = ReadRegion();
            cfg.Overlay.ShowCaptureGuide = _tglGuideBox.Checked;
            cfg.Overlay.DetailedHud = _tglDetailedHud.Checked;
            cfg.Overlay.ClickThrough = !_tglAdjustVisual.Checked;
            cfg.Output.EnableJsonlSink = _tglJsonl.Checked;
            if (_supportsProbe)
            {
                cfg.Ocr.SaveOcrDebugCrops = _tglProbe.Checked;
                cfg.Ocr.DebugProbeTag = (_txtProbeTag.Text ?? string.Empty).Trim();
                cfg.Ocr.DebugProbeMaxCrops = (int)_numProbeMax.Value;
            }
        }

        public void SetAdjustVisual(bool active) { _suppressEvents = true; _tglAdjustVisual.Checked = active; _suppressEvents = false; }
        public void SetRunningState(bool isRunning, bool detectInFlight) { _tglJsonl.Enabled = !isRunning; _btnPresetTr.Enabled = !isRunning && !detectInFlight; _btnAutoDetect.Enabled = !detectInFlight; if (_tglProbe != null) _tglProbe.Enabled = !isRunning; }
        public void SetDetectStatus(string text, Color color) { _lblDetectStatus.Text = text ?? string.Empty; _lblDetectStatus.ForeColor = color; }

        private static readonly Regex ClientMaskRx = new Regex(@"(?i)\b(Client\s*:\s*)\S+", RegexOptions.Compiled);
        private static readonly Regex IdMaskRx = new Regex(@"(?i)\b(Id\s*:\s*)\d+", RegexOptions.Compiled);

        public static string MaskSensitiveOcrPreviewLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return line ?? string.Empty;
            string masked = ClientMaskRx.Replace(line, "$1[MASKED]");
            return IdMaskRx.Replace(masked, "$1[MASKED]");
        }

        public void UpdateSnapshot(PipelineSnapshot snap)
        {
            if (snap == null) return;
            _lblCapture.Text = string.Format(CultureInfo.InvariantCulture, "Capture / Fusion: {0:0.0} Hz / {1:0.0} Hz | Err: {2}", snap.CaptureHz, snap.FusionHz, snap.CaptureErrors);
            string workerTag = snap.OcrActiveWorkers > 0
                ? string.Format(CultureInfo.InvariantCulture, " w={0}{1}", snap.OcrActiveWorkers, snap.OcrRescueWorkerActive ? "*" : string.Empty)
                : string.Empty;
            _lblOcr.Text = string.Format(CultureInfo.InvariantCulture, "OCR: {0:0.0} Hz | avg {1:0.0} ms | p95 {2:0.0} ms | {3} [{4}]{5} | fb={6} drop={7} (q={8})", snap.OcrHz, snap.AvgOcrLatencyMs, snap.P95OcrLatencyMs, snap.LastOcrStatus ?? "Idle", snap.OcrBackend ?? "Idle", workerTag, snap.OcrWinRtFallbacks, snap.OcrDroppedFrames, snap.OcrQueueDrops);
            string seq = snap.GrpcLastSeq.HasValue ? snap.GrpcLastSeq.Value.ToString(CultureInfo.InvariantCulture) : "-";
            _lblGrpc.Text = string.Format(CultureInfo.InvariantCulture, "gRPC: {0} | {1:0.0} Hz | seq {2}", snap.GrpcStatus ?? "Disconnected", snap.GrpcHz, seq);
            _lblFrames.Text = string.Format(CultureInfo.InvariantCulture, "Frames: {0} emitted | {1} outliers | {2} sink err", snap.TotalFrames, snap.OutliersRejected, snap.SinkErrors);
            _lblFrames.ForeColor = snap.SinkErrors > 0 ? ApsilPalette.ErrColor(_colorblind) : ApsilPalette.TextPrimary;
            _lblOutput.Text = "Output: " + (string.IsNullOrEmpty(snap.OutputFilePath) ? "-" : snap.OutputFilePath);

            if (_lblProbeStatus != null) _lblProbeStatus.Text = string.IsNullOrEmpty(snap.DebugProbeSummary) ? "Probe: Off" : snap.DebugProbeSummary;

            UnifiedTelemetryFrame f = snap.LatestFrame;
            if (f != null && f.Location != null)
            {
                string wp = f.Location.WorldPosM != null ? string.Format(CultureInfo.InvariantCulture, "({0:0.0}, {1:0.0}, {2:0.0}) m", f.Location.WorldPosM.X, f.Location.WorldPosM.Y, f.Location.WorldPosM.Z) : "-";
                _lblPos.Text = "WorldPos / Ship: " + wp + " | " + (string.IsNullOrEmpty(f.Location.ShipZone) ? "-" : f.Location.ShipZone);
            }
            else { _lblPos.Text = "WorldPos / Ship: -"; }

            if (f != null && f.Look != null && f.Look.CamDir != null)
            {
                string spd = (f.Movement != null && f.Movement.OcrSpeedMps.HasValue) ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} m/s", f.Movement.OcrSpeedMps.Value) : "-";
                _lblLook.Text = string.Format(CultureInfo.InvariantCulture, "CamDir / Speed: ({0:0.#}, {1:0.#}, {2:0.#}) | {3}", f.Look.CamDir.X, f.Look.CamDir.Y, f.Look.CamDir.Z, spd);
            }
            else { _lblLook.Text = "CamDir / Speed: -"; }

            if (snap.PerfDiag != null && snap.PerfDiag.Available)
            {
                LivePerfDiagSnapshot d = snap.PerfDiag;
                string gpu = d.HasGpuMs ? string.Format(CultureInfo.InvariantCulture, " GPU {0:0.0}ms", d.GpuMs) : string.Empty;
                string bTag = !string.IsNullOrEmpty(d.BottleneckTag) ? (" [" + d.BottleneckTag + "]") : string.Empty;
                string alert = !string.IsNullOrEmpty(d.NetAlertTag) ? (" | " + d.NetAlertTag) : string.Empty;
                _lblPerfDiag.Text = string.Format(CultureInfo.InvariantCulture,
                    "Diag (RAM): FPS {0:0.0} | M {1:0.0}ms R {2:0.0}ms{3}{4} | VRAM {5:0}% | SRV {6:0.0} | NET {7:0}ms loss {8:0.0}%{9}",
                    d.Fps, d.MainThreadMs, d.RenderThreadMs, gpu, bTag, d.VramPct, d.ServerFps, d.PingMs, d.PacketLossPct, alert);
                _lblPerfDiag.ForeColor = (d.Pre30kAlert || d.VramSeverity == DiagSeverity.Critical || d.ServerSeverity == DiagSeverity.Critical)
                    ? ApsilPalette.ErrColor(_colorblind)
                    : ((d.VramSeverity == DiagSeverity.Warn || d.ServerSeverity == DiagSeverity.Warn || d.NetSeverity == DiagSeverity.Warn)
                        ? ApsilPalette.WarnColor(_colorblind)
                        : ApsilPalette.TextPrimary);
            }
            else
            {
                _lblPerfDiag.Text = "Diag (RAM): " + T("cloak_diag_unavailable");
                _lblPerfDiag.ForeColor = ApsilPalette.TextMuted;
            }

            _lblVitalsProbe.Text = snap.VitalsProbe != null ? snap.VitalsProbe.FormatDebugLine() : "ActorVitals (RAM): -";

            string preview = "(waiting for OCR lines...)";
            if (snap.LatestRawOcrLines != null && snap.LatestRawOcrLines.Count > 0)
            {
                string[] lines = new string[snap.LatestRawOcrLines.Count];
                for (int i = 0; i < snap.LatestRawOcrLines.Count; i++) lines[i] = MaskSensitiveOcrPreviewLine(snap.LatestRawOcrLines[i]);
                preview = string.Join("\r\n", lines);
            }
            if (!string.Equals(_lastOcrText, preview, StringComparison.Ordinal)) { _lastOcrText = preview; _txtOcrPreview.Text = preview; }
        }

        public void ApplyLocale(string lang, bool colorblind)
        {
            _lang = UiStrings.NormalizeLang(lang);
            _colorblind = colorblind;
            Color warn = ApsilPalette.WarnColor(_colorblind);
            _cardMetrics.Title = _lang == "fr" ? "MÉTRIQUES PIPELINE" : "PIPELINE METRICS"; _cardMetrics.AccentBarColor = warn;
            _cardRegion.Title = _lang == "fr" ? "RÉGION OCR & CALIBRATION" : "OCR REGION & CALIBRATION"; _cardRegion.AccentBarColor = ApsilPalette.AccentColor(_colorblind);
            _cardPreview.Title = T("lbl_ocr_preview"); _cardPreview.AccentBarColor = ApsilPalette.InfoColor(_colorblind);
            _btnAutoDetect.Text = T("btn_autodetect"); _btnPresetTr.Text = T("btn_preset_tr"); _tglAdjustVisual.Text = T("btn_adjust_visual");
            if (_btnExportDiag != null) { _btnExportDiag.Text = T("btn_export_diag"); _btnExportDiag.ColorblindMode = _colorblind; }
            _tglGuideBox.Text = T("chk_guide_box"); _tglGuideBox.Width = _tglGuideBox.GetPreferredSize(Size.Empty).Width + 4;
            _tglDetailedHud.Text = T("chk_detailed_hud"); _tglDetailedHud.Width = _tglDetailedHud.GetPreferredSize(Size.Empty).Width + 4;
            _tglJsonl.Text = T("chk_jsonl"); _tglJsonl.Width = _tglJsonl.GetPreferredSize(Size.Empty).Width + 4;
            _btnAutoDetect.ColorblindMode = _colorblind; _btnPresetTr.ColorblindMode = _colorblind;
            _tglAdjustVisual.ColorblindMode = _colorblind; _tglGuideBox.ColorblindMode = _colorblind; _tglDetailedHud.ColorblindMode = _colorblind; _tglJsonl.ColorblindMode = _colorblind;
            if (_cardProbe != null)
            {
                _cardProbe.Title = _lang == "fr" ? "DEBUG PROBE" : "DEBUG PROBE"; _cardProbe.AccentBarColor = ApsilPalette.OkColor(_colorblind);
                _tglProbe.Text = T("chk_probe"); _tglProbe.Width = _tglProbe.GetPreferredSize(Size.Empty).Width + 4; _tglProbe.ColorblindMode = _colorblind;
                _lblProbeTag.Text = T("lbl_probe_tag"); _lblProbeMax.Text = T("lbl_probe_max");
                _btnOpenProbe.Text = T("btn_open_probe"); _btnOpenProbe.ColorblindMode = _colorblind;
            }
        }
    }
}

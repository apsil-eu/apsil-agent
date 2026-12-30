using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Apsil.Agent.Common;
using Apsil.Agent.Extensions;
using Apsil.Agent.App.Audio;
using Apsil.Agent.App.Controllers;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.App.SoloHud;
using Apsil.Agent.App.Theme;
using Apsil.Agent.App.Views;
using Apsil.Agent.Capture;
using Apsil.Agent.Ocr;

namespace Apsil.Agent.App.Shell
{
    public sealed partial class AgentShellForm : Form
    {
        private const string OnlineReplayUrl = "https://replay.apsil.eu/";

        private readonly string _configPath;
        private readonly IAgentExtension[] _extensions;
        private readonly AgentNavigationEntry[] _extNavEntries;
        private readonly bool _requiresAuthGate, _supportsProbe, _allowAdvancedCapture, _supportsSignedDebrief;
        private readonly ApsilFonts _fonts;
        private readonly PipelineController _pipeline;
        private readonly AutoRecordController _autoRecord;
        private readonly HotkeyController _hotkeys;
        private readonly TrayController _tray;

        private ClientConfig _config;
        private FlightLogIndex _flightLog = new FlightLogIndex();
        private SoloHudConfig _soloHudConfig;
        private SoloHudLayer _soloHudLayer;
        private DisplayInfoCloakLayer _cloakLayer;
        private SoloHudConfigView _soloHudView;
        private AudioAlertController _audioAlerts;
        private string _lang, _authRole = string.Empty, _authMessage = string.Empty, _activeLens = "capture";
        private bool _colorblind, _authorized = true, _authCheckInFlight, _detectInFlight, _testInFlight;
        private bool _transitionInFlight, _shareExportInFlight;
        private UserCfgInspection _userCfg;
        private LayeredOverlayHost _overlayHost;
        private System.Windows.Forms.Timer _uiTimer, _autoRecordTimer, _authTimer;
        private Panel _sidebar, _header, _contentHost, _dirtyBar, _sidebarFooter;
        private FlowLayoutPanel _headerBtns;
        private Label _lblBrand, _lblVer, _lblLensTitle, _lblHeaderSub, _lblAuthDesc, _lblDirtyMsg, _lblFooterStatus;
        private TableLayoutPanel _footBtns;
        private DarkButton _btnLang, _btnColorblind, _btnAccount, _btnNavCapture, _btnNavReplays, _btnNavSettings, _btnNavSoloHud, _btnNavDebug, _btnNavAbout;
        private DarkPill _pillCertBadge;
        private DarkButton _btnAuthConnect, _btnAuthRetry, _btnDirtyCancel, _btnDirtySave, _btnFooterViewer, _btnFooterCaptures;
        private DarkCardPanel _authLockBanner;
        private CaptureView _captureView;
        private ReplaysView _replaysView;
        private SettingsView _settingsView;
        private DebugView _debugView;
        private readonly List<DarkButton> _allNavButtons = new List<DarkButton>();
        private readonly List<KeyValuePair<AgentNavigationEntry, DarkButton>> _extNavButtons = new List<KeyValuePair<AgentNavigationEntry, DarkButton>>();
        private readonly Dictionary<string, Control> _embeddedViews = new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DarkButton> _embeddedNavButtons = new Dictionary<string, DarkButton>(StringComparer.OrdinalIgnoreCase);

        public AgentShellForm(ClientConfig initialConfig, string configPath)
        {
            _configPath = string.IsNullOrWhiteSpace(configPath) ? ConfigStore.ResolveConfigPath() : configPath;
            _config = initialConfig != null ? initialConfig.Clone() : new ClientConfig();
            _config.NormalizeAndClamp();
            _extensions = ExtensionRegistry.CreateExtensions();
            _extNavEntries = ExtensionHost.CreateNavigationEntries(_extensions);
            _requiresAuthGate = ExtensionHost.RequiresAuthorizedAccess(_extensions);
            _supportsProbe = ExtensionHost.SupportsDiagnosticProbe(_extensions);
            _allowAdvancedCapture = ExtensionHost.AllowAdvancedCaptureModes(_extensions);
            _supportsSignedDebrief = ExtensionHost.SupportsSignedDebrief(_extensions);
            _authorized = !_requiresAuthGate;
            _lang = _config.Ui != null ? UiStrings.NormalizeLang(_config.Ui.Language) : "en";
            _colorblind = _config.Ui != null && _config.Ui.ColorblindMode;
            UiScale.UserUiScale = _config.Ui != null ? _config.Ui.UiScale : 0.0;

            _fonts = new ApsilFonts(); _pipeline = new PipelineController(_extensions);
            _autoRecord = new AutoRecordController(); _hotkeys = new HotkeyController();
            _soloHudConfig = SoloHudConfig.LoadOrDefault(); _audioAlerts = new AudioAlertController();
            _tray = new TrayController(_lang, _requiresAuthGate, false, _allowAdvancedCapture);

            BuildShell(); WireEvents(); ApplyLocale(); ApplyConfigToViews(); RefreshUserCfg(); UpdateAuthUi();
            if (!File.Exists(ConfigStore.ResolveLocalSavePath(_configPath))) SaveConfigSilently();
            InitOverlayHost(); SyncOverlayVisibility(); RefreshFlightLogAsync();

            _uiTimer = new System.Windows.Forms.Timer { Interval = 200 }; _uiTimer.Tick += OnUiTick; _uiTimer.Start();
            _autoRecordTimer = new System.Windows.Forms.Timer { Interval = 3000 }; _autoRecordTimer.Tick += OnAutoRecordTick; _autoRecordTimer.Start();
            if (_requiresAuthGate) { _authTimer = new System.Windows.Forms.Timer { Interval = 15 * 60 * 1000 }; _authTimer.Tick += delegate { VerifyAccessAsync(); }; _authTimer.Start(); }
            SelectLens("capture");
        }

        private string T(string key) => UiStrings.Get(_lang, key);

        private void BuildShell()
        {
            Text = (_requiresAuthGate ? "Apsil Agent Lab " : "Apsil Agent ") + AppInfo.TagVersion;
            Icon = _tray.AppIcon; StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            Size = UiScale.S(this, 1060, 700); MinimumSize = UiScale.S(this, 860, 580);
            BackColor = ApsilPalette.BgCanvas; ForeColor = ApsilPalette.TextPrimary; Font = _fonts.Body;
            KeyPreview = true;

            _sidebar = new Panel { Dock = DockStyle.Left, Width = UiScale.S(this, 202), BackColor = ApsilPalette.BgSidebar, Padding = UiScale.P(this, 10, 14, 10, 10) };
            _sidebar.Paint += delegate(object s, PaintEventArgs e) { using (Pen p = new Pen(ApsilPalette.Border)) e.Graphics.DrawLine(p, _sidebar.Width - 1, 0, _sidebar.Width - 1, _sidebar.Height); };

            // Permanent sidebar footer (generous bottom padding prevents button border clipping — Capture 3)
            _sidebarFooter = new Panel { Dock = DockStyle.Bottom, Height = UiScale.S(this, 68), BackColor = ApsilPalette.BgHeader, Padding = UiScale.P(this, 6, 6, 6, 8) };
            _sidebarFooter.Paint += delegate(object s, PaintEventArgs e) { using (Pen p = new Pen(ApsilPalette.Border)) e.Graphics.DrawLine(p, 0, 0, _sidebarFooter.Width, 0); };
            _lblFooterStatus = new Label { Dock = DockStyle.Top, Height = UiScale.S(this, 20), Font = _fonts.MonoSmall, ForeColor = ApsilPalette.OkColor(_colorblind), AutoEllipsis = true, Text = T("footer_ready") };
            _footBtns = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Bottom, Height = UiScale.S(this, 32), Margin = Padding.Empty, BackColor = Color.Transparent };
            _footBtns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54F));
            _footBtns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
            _footBtns.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            _btnFooterViewer = new DarkButton { Dock = DockStyle.Fill, Variant = DarkButtonVariant.Primary, Font = _fonts.Button, Margin = new Padding(0, 1, 3, 2), ColorblindMode = _colorblind };
            _btnFooterViewer.Click += delegate { OpenViewer(); };
            _btnFooterCaptures = new DarkButton { Dock = DockStyle.Fill, Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, Margin = new Padding(3, 1, 0, 2), ColorblindMode = _colorblind };
            _btnFooterCaptures.Click += delegate { OpenCapturesFolder(); };
            _footBtns.Controls.Add(_btnFooterViewer, 0, 0); _footBtns.Controls.Add(_btnFooterCaptures, 1, 0);
            _sidebarFooter.Controls.Add(_lblFooterStatus); _sidebarFooter.Controls.Add(_footBtns);
            _sidebar.Controls.Add(_sidebarFooter);

            // Top brand
            Panel brandPad = new Panel { Dock = DockStyle.Top, Height = UiScale.S(this, 10), BackColor = Color.Transparent };
            _lblVer = new Label { Dock = DockStyle.Top, Height = UiScale.S(this, 18), Text = AppInfo.TagVersion + (_requiresAuthGate ? " \u00B7 LAB" : string.Empty), Font = _fonts.MonoSmall, ForeColor = ApsilPalette.AccentBrightColor(_colorblind) };
            _lblBrand = new Label { Dock = DockStyle.Top, Height = UiScale.S(this, 24), Text = "APSIL AGENT", Font = _fonts.DisplayTitle, ForeColor = ApsilPalette.TextPrimary };
            _sidebar.Controls.Add(brandPad); _sidebar.Controls.Add(_lblVer); _sidebar.Controls.Add(_lblBrand);

            // Core navigation
            _btnNavCapture = AddNavBtn(6, delegate { SelectLens("capture"); });
            _btnNavReplays = AddNavBtn(4, delegate { SelectLens("replays"); });
            _btnNavSettings = AddNavBtn(4, delegate { SelectLens("settings"); });
            _btnNavSoloHud = AddNavBtn(4, delegate { SelectLens("solo-hud"); });

            // Embedded extension views ordered < 90 appear above Debug/About
            List<AgentNavigationEntry> extHigh = new List<AgentNavigationEntry>();
            List<AgentNavigationEntry> extWindows = new List<AgentNavigationEntry>();
            for (int i = 0; i < _extNavEntries.Length; i++)
            {
                AgentNavigationEntry entry = _extNavEntries[i];
                if (entry.CreateEmbeddedView != null)
                {
                    if (entry.Order < 90)
                    {
                        string eid = entry.Id ?? ("ext-" + i.ToString(CultureInfo.InvariantCulture));
                        DarkButton btn = AddNavBtn(4, delegate { if (_authorized) SelectLens(eid); });
                        _embeddedNavButtons[eid] = btn;
                        _extNavButtons.Add(new KeyValuePair<AgentNavigationEntry, DarkButton>(entry, btn));
                    }
                    else extHigh.Add(entry);
                }
                else extWindows.Add(entry);
            }

            Panel sepDebug = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = ApsilPalette.Border, Margin = new Padding(0, 8, 0, 8) };
            _sidebar.Controls.Add(sepDebug); sepDebug.BringToFront();
            _btnNavDebug = AddNavBtn(4, delegate { SelectLens("debug"); });
            _btnNavAbout = AddNavBtn(2, delegate { ShowAboutDialog(); });

            for (int i = 0; i < extHigh.Count; i++)
            {
                AgentNavigationEntry entry = extHigh[i];
                string eid = entry.Id ?? ("ext-h-" + i.ToString(CultureInfo.InvariantCulture));
                DarkButton btn = AddNavBtn(4, delegate { if (_authorized) SelectLens(eid); });
                _embeddedNavButtons[eid] = btn;
                _extNavButtons.Add(new KeyValuePair<AgentNavigationEntry, DarkButton>(entry, btn));
            }

            if (extWindows.Count > 0)
            {
                Panel sepExt = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = ApsilPalette.Border, Margin = new Padding(0, 8, 0, 8) };
                _sidebar.Controls.Add(sepExt); sepExt.BringToFront();
                for (int i = 0; i < extWindows.Count; i++)
                {
                    AgentNavigationEntry entry = extWindows[i];
                    DarkButton btn = AddNavBtn(4, delegate { if (_authorized && entry.OnActivate != null) entry.OnActivate(this, _config); });
                    _extNavButtons.Add(new KeyValuePair<AgentNavigationEntry, DarkButton>(entry, btn));
                }
            }

            // Header
            _header = new Panel { Dock = DockStyle.Top, Height = UiScale.S(this, 50), BackColor = ApsilPalette.BgHeader, Padding = UiScale.P(this, 18, 8, 16, 6) };
            _header.Paint += delegate(object s, PaintEventArgs e) { using (Pen p = new Pen(ApsilPalette.Border)) e.Graphics.DrawLine(p, 0, _header.Height - 1, _header.Width, _header.Height - 1); };
            _lblLensTitle = new Label { Location = new Point(UiScale.S(this, 18), UiScale.S(this, 6)), Size = UiScale.S(this, 340, 22), Font = _fonts.DisplaySection, ForeColor = ApsilPalette.TextPrimary };
            _lblHeaderSub = new Label { Location = new Point(UiScale.S(this, 18), UiScale.S(this, 28)), Size = UiScale.S(this, 380, 16), Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextSecondary };
            _headerBtns = new FlowLayoutPanel { Dock = DockStyle.Right, Width = UiScale.S(this, 444), FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, UiScale.S(this, 4), 0, 0), BackColor = Color.Transparent };
            _btnAccount = new DarkButton { Size = UiScale.S(this, 146, 28), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, Margin = Padding.Empty }; _btnAccount.Click += OnAccountClick;
            _btnColorblind = new DarkButton { Size = UiScale.S(this, 96, 28), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, Margin = new Padding(0, 0, UiScale.S(this, 6), 0) };
            _btnColorblind.Click += delegate { _colorblind = !_colorblind; _config.Ui.ColorblindMode = _colorblind; SaveConfigSilently(); ApplyLocale(); };
            _btnLang = new DarkButton { Size = UiScale.S(this, 44, 28), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, Margin = new Padding(0, 0, UiScale.S(this, 6), 0) };
            _btnLang.Click += delegate { _lang = _lang == "fr" ? "en" : "fr"; _config.Ui.Language = _lang; SaveConfigSilently(); ApplyLocale(); };
            _pillCertBadge = new DarkPill { Font = _fonts.Pill, Margin = new Padding(0, UiScale.S(this, 4), UiScale.S(this, 6), 0), Visible = false };
            _headerBtns.Controls.AddRange(new Control[] { _btnAccount, _btnColorblind, _btnLang, _pillCertBadge });
            _header.Controls.AddRange(new Control[] { _lblLensTitle, _lblHeaderSub, _headerBtns });

            _authLockBanner = new DarkCardPanel { Dock = DockStyle.Top, Height = UiScale.S(this, 56), Visible = _requiresAuthGate, CardPadding = UiScale.S(this, 10), CardBackColor = ApsilPalette.Surface1, BorderColor = ApsilPalette.WarnColor(_colorblind), AccentBarColor = ApsilPalette.WarnColor(_colorblind) };
            _lblAuthDesc = new Label { Location = new Point(UiScale.S(this, 14), UiScale.S(this, 16)), Size = UiScale.S(this, 400, 24), TextAlign = ContentAlignment.MiddleLeft, Font = _fonts.BodySmall, ForeColor = ApsilPalette.TextPrimary, AutoEllipsis = true };
            _btnAuthConnect = new DarkButton { Size = UiScale.S(this, 138, 28), Variant = DarkButtonVariant.Primary, Font = _fonts.Button };
            _btnAuthConnect.Click += delegate { OnAccountClick(this, EventArgs.Empty); if (_requiresAuthGate) VerifyAccessAsync(); };
            _btnAuthRetry = new DarkButton { Size = UiScale.S(this, 94, 28), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button };
            _btnAuthRetry.Click += delegate { VerifyAccessAsync(); };
            _authLockBanner.Controls.AddRange(new Control[] { _lblAuthDesc, _btnAuthConnect, _btnAuthRetry });
            _authLockBanner.Resize += delegate { LayoutAuthBanner(); };

            _contentHost = new Panel { Dock = DockStyle.Fill, BackColor = ApsilPalette.BgCanvas };
            _captureView = new CaptureView(_fonts, _lang, _colorblind, _allowAdvancedCapture, _supportsSignedDebrief, ExtensionHost.GetSignedDebriefShortLabel(_extensions, _lang));
            _replaysView = new ReplaysView(_fonts, _lang, _colorblind, _supportsSignedDebrief, ExtensionHost.GetSignedDebriefActionLabel(_extensions, _lang));
            _settingsView = new SettingsView(_fonts, _lang, _colorblind, _allowAdvancedCapture);
            _debugView = new DebugView(_fonts, _supportsProbe, _lang, _colorblind);
            _dirtyBar = new Panel { Dock = DockStyle.Bottom, Height = UiScale.S(this, 44), BackColor = ApsilPalette.Surface2, Visible = false, Padding = UiScale.P(this, 16, 6, 16, 6) };
            _dirtyBar.Paint += delegate(object s, PaintEventArgs e) { using (Pen p = new Pen(ApsilPalette.AccentColor(_colorblind))) e.Graphics.DrawLine(p, 0, 0, _dirtyBar.Width, 0); };
            _lblDirtyMsg = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = _fonts.BodyBold, ForeColor = ApsilPalette.AccentBrightColor(_colorblind) };
            _btnDirtySave = new DarkButton { Dock = DockStyle.Right, Width = UiScale.S(this, 124), Variant = DarkButtonVariant.Primary, Font = _fonts.Button, Margin = new Padding(6, 0, 0, 0) };
            _btnDirtySave.Click += delegate { SaveFullConfig(); };
            _btnDirtyCancel = new DarkButton { Dock = DockStyle.Right, Width = UiScale.S(this, 104), Variant = DarkButtonVariant.Secondary, Font = _fonts.Button, Margin = new Padding(6, 0, 6, 0) };
            _btnDirtyCancel.Click += delegate { _settingsView.RevertChanges(); };
            _dirtyBar.Controls.Add(_lblDirtyMsg); _dirtyBar.Controls.Add(_btnDirtyCancel); _dirtyBar.Controls.Add(_btnDirtySave);

            _contentHost.Controls.AddRange(new Control[] { _captureView, _replaysView, _settingsView, _debugView, _dirtyBar });
            Controls.AddRange(new Control[] { _contentHost, _authLockBanner, _header, _sidebar });
        }

        private DarkButton AddNavBtn(int topMargin, EventHandler onClick)
        {
            DarkButton b = new DarkButton { Dock = DockStyle.Top, Height = UiScale.S(this, 34), Variant = DarkButtonVariant.Ghost, Font = _fonts.NavLabel, Margin = new Padding(0, UiScale.S(this, topMargin), 0, UiScale.S(this, 2)), TextAlign = ContentAlignment.MiddleLeft, ColorblindMode = _colorblind };
            b.Click += onClick; _sidebar.Controls.Add(b); b.BringToFront(); _allNavButtons.Add(b); return b;
        }

        private void LayoutAuthBanner()
        {
            int pad = UiScale.S(this, 14), gap = UiScale.S(this, 8);
            _btnAuthRetry.Left = _authLockBanner.Width - pad - _btnAuthRetry.Width; _btnAuthRetry.Top = pad;
            _btnAuthConnect.Left = _btnAuthRetry.Left - gap - _btnAuthConnect.Width; _btnAuthConnect.Top = pad;
            _lblAuthDesc.Left = pad; _lblAuthDesc.Top = UiScale.S(this, 16); _lblAuthDesc.Height = UiScale.S(this, 24);
            _lblAuthDesc.Width = Math.Max(120, _btnAuthConnect.Left - UiScale.S(this, 24));
        }

        private void ApplyUiScaleToShell()
        {
            SuspendLayout();
            _sidebar.Width = UiScale.S(this, 202);
            _sidebar.Padding = UiScale.P(this, 10, 14, 10, 10);
            _sidebarFooter.Height = UiScale.S(this, 68);
            _lblFooterStatus.Height = UiScale.S(this, 20);
            _footBtns.Height = UiScale.S(this, 32);
            _lblBrand.Height = UiScale.S(this, 24);
            _lblVer.Height = UiScale.S(this, 18);
            for (int i = 0; i < _allNavButtons.Count; i++) _allNavButtons[i].Height = UiScale.S(this, 34);
            _header.Height = UiScale.S(this, 50);
            _lblLensTitle.Location = new Point(UiScale.S(this, 18), UiScale.S(this, 6));
            _lblLensTitle.Size = UiScale.S(this, 340, 22);
            _lblHeaderSub.Location = new Point(UiScale.S(this, 18), UiScale.S(this, 28));
            _lblHeaderSub.Size = UiScale.S(this, 380, 16);
            _headerBtns.Width = UiScale.S(this, 444);
            _btnAccount.Size = UiScale.S(this, 146, 28);
            _btnColorblind.Size = UiScale.S(this, 96, 28);
            _btnLang.Size = UiScale.S(this, 44, 28);
            _authLockBanner.Height = UiScale.S(this, 56);
            _btnAuthConnect.Size = UiScale.S(this, 138, 28);
            _btnAuthRetry.Size = UiScale.S(this, 94, 28);
            LayoutAuthBanner();
            _dirtyBar.Height = UiScale.S(this, 44);
            _btnDirtySave.Width = UiScale.S(this, 124);
            _btnDirtyCancel.Width = UiScale.S(this, 104);
            _captureView.ApplyUiScale();
            _replaysView.ApplyUiScale();
            _settingsView.ApplyUiScale();
            _debugView.ApplyUiScale();
            if (_soloHudView != null && !_soloHudView.IsDisposed) _soloHudView.ApplyUiScale();
            ResumeLayout(true);
            Invalidate(true);
        }

        private void WireEvents()
        {
            _hotkeys.StartStopRequested += delegate { ToggleRecording(false); }; _hotkeys.SaveReplayRequested += delegate { _pipeline.SaveInstantReplayNow(); }; _hotkeys.BookmarkRequested += TriggerBookmarkWithFeedback; _hotkeys.FormationLapRequested += TriggerFormationLapWithFeedback;
            _hotkeys.ToggleSoloHudRequested += ToggleSoloHudViaHotkey;
            _hotkeys.ToggleExtOverlayRequested += delegate { _extToggleOverlayHotkey?.Invoke(); };
            _hotkeys.QuickExtPingRequested += delegate { _extQuickPingHotkey?.Invoke(); };
            _tray.ShowRequested += RestoreFromTray; _tray.ToggleRecordRequested += delegate { ToggleRecording(false); };
            _tray.SaveReplayRequested += delegate { _pipeline.SaveInstantReplayNow(); }; _tray.BookmarkRequested += TriggerBookmarkWithFeedback;
            _tray.OpenViewerRequested += OpenViewer; _tray.OpenFolderRequested += OpenCapturesFolder; _tray.AboutRequested += ShowAboutDialog; _tray.ExitRequested += Close;
            _pipeline.RunningStateChanged += delegate(bool r) { BeginSafe(delegate { SyncRunningUi(r); }); };
            _pipeline.SegmentFinalized += delegate(string p) { BeginSafe(delegate { _captureView.SetLastSavedNotice(Path.GetFileName(p)); RefreshFlightLogAsync(); }); };
            _pipeline.RegionAutoAdjusted += delegate(CaptureRegionConfig r) { BeginSafe(delegate { _config.CaptureRegion = r.Clone(); _debugView.SetRegion(r); SaveConfigSilently(); }); };
            _pipeline.ClockSyncUpdated += delegate(string t) { BeginSafe(delegate { _settingsView.SetClockSyncStatus(t); _captureView.SetClockSyncStatus(t); }); };
            _pipeline.StatusToast += ShowOverlayToast; _autoRecord.StatusToast += ShowOverlayToast;
            _autoRecord.StartRequested += delegate(CaptureRegionConfig r) { if (r != null) { _config.CaptureRegion = r.Clone(); _debugView.SetRegion(r); } ToggleRecording(true); };
            _autoRecord.StopRequested += delegate { if (_pipeline.IsRunning) _pipeline.Stop(true); };
            _captureView.StartStopRequested += delegate { ToggleRecording(false); }; _captureView.SaveReplayRequested += delegate { _pipeline.SaveInstantReplayNow(); };
            _captureView.BookmarkRequested += delegate { TriggerBookmarkWithFeedback(); }; _captureView.FormationLapRequested += delegate { TriggerFormationLapWithFeedback(); }; _captureView.ShareExportRequested += OnShareExportClick;
            _captureView.EditCallsignRequested += delegate { EditLocalCallsign(); };
            _captureView.ShareExportFileRequested += delegate(string fp) { ExportShareForFile(fp); };
            _captureView.SignedDebriefFileRequested += delegate(string fp) { ExportSignedDebriefForFile(fp); };
            _captureView.OpenViewerRequested += delegate { OpenViewer(); }; _captureView.OpenReplaysRequested += delegate { SelectLens("replays"); };
            _captureView.EnableUserCfgRequested += OnEnableUserCfgClick; _captureView.TestGrpcRequested += delegate(string p) { _settingsView.GrpcPassphrase = p; TestGrpcAsync(); };
            _captureView.AllSystemsGoReached += delegate { _audioAlerts?.TriggerPreFlightAllSystemsGo(Environment.TickCount64); };
            _captureView.PassphraseChanged += delegate(string p) { _settingsView.GrpcPassphrase = p; _config.Grpc.Passphrase = p; };
            _captureView.OptionsChanged += delegate { _captureView.ReadOptionsInto(_config); _settingsView.ApplyConfig(_config); SyncOverlayVisibility(); SaveConfigSilently(); };
            _captureView.MoveOverlayChanged += delegate(bool adj) { OnAdjustVisuallyChangedCore(adj, false); };
            _captureView.ResetOverlayPositionsRequested += delegate { if (_overlayHost != null && !_overlayHost.IsDisposed) _overlayHost.ResetPositions(); _config.Overlay.HudX = -1; _config.Overlay.HudY = -1; _config.Overlay.HudMonitor = string.Empty; SaveConfigSilently(); };
            _replaysView.OpenFolderRequested += delegate { OpenCapturesFolder(); };
            _replaysView.RefreshRequested += delegate { RefreshFlightLogAsync(); };
            _replaysView.RevealFileRequested += RevealReplayFile; _replaysView.DeleteFileRequested += DeleteReplayFile;
            _replaysView.DeleteFilesRequested += DeleteReplayFiles;
            _replaysView.EntryMetadataChanged += OnReplayMetadataChanged;
            _replaysView.CreateSessionFolderRequested += OnCreateSessionFolderRequested;
            _replaysView.SignedDebriefFileRequested += delegate(string fp) { ExportSignedDebriefForFile(fp); };
            _replaysView.FavoriteToggled += delegate(string sid) { string outDir = ConfigStore.ResolveOutputDirectory(_config.Output.OutputDir, _configPath); _flightLog.ToggleFavorite(sid, outDir); _replaysView.SetIndex(_flightLog); };
            _settingsView.SaveRequested += delegate { SaveFullConfig(); }; _settingsView.DirtyChanged += delegate { SyncDirtyUi(); }; _settingsView.BrowseOutputRequested += OnBrowseOutputClick; _settingsView.BrowseObsVideoRequested += OnBrowseObsVideoClick;
            _settingsView.OpenFolderRequested += delegate { OpenCapturesFolder(); }; _settingsView.OpenViewerRequested += delegate { OpenViewer(); };
            _settingsView.EnableUserCfgRequested += OnEnableUserCfgClick; _settingsView.TestGrpcRequested += delegate { TestGrpcAsync(); };
            _settingsView.CopyObsCoordsRequested += OnCopyObsCoordsClick; _settingsView.ExportObsMaskRequested += OnExportObsMaskClick;
            _settingsView.UserCfgHelpRequested += delegate { try { Clipboard.SetText("r_DisplayInfo = 3"); } catch { } MessageBox.Show(this, T("dlg_usercfg_msg"), T("dlg_usercfg_title"), MessageBoxButtons.OK, MessageBoxIcon.Information); };
            _debugView.AutoDetectRequested += OnAutoDetectClick; _debugView.AdjustVisuallyChanged += delegate(bool adj) { OnAdjustVisuallyChangedCore(adj, false); };
            _debugView.PresetTopRightRequested += delegate { CaptureRegionConfig p = DisplayInfoRegionDetector.ComputeFallbackTopRight(Screen.FromControl(this).Bounds); _config.CaptureRegion = p; _debugView.SetRegion(p); UpdateOverlayRegion(); SaveConfigSilently(); };
            _debugView.OverlayToggleChanged += delegate { _debugView.ReadConfigInto(_config); UpdateOverlayRegion(); SyncOverlayVisibility(); SaveConfigSilently(); };
            _debugView.DebugSettingsChanged += delegate { _debugView.ReadConfigInto(_config); SaveConfigSilently(); };
            _debugView.CaptureRegionChanged += delegate { _config.CaptureRegion = _debugView.ReadRegion(); UpdateOverlayRegion(); };
            _debugView.OpenProbeRequested += OnOpenProbeClick; _debugView.ProbeSettingsChanged += delegate { _debugView.ReadConfigInto(_config); SaveConfigSilently(); };
            _debugView.ExportDiagnosticRequested += OnExportDiagnosticClick;
        }

        private void BeginSafe(Action a) { if (IsDisposed || !IsHandleCreated) return; try { BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) a(); }); } catch { } }

        private void SelectLens(string id)
        {
            _activeLens = id;
            _captureView.Visible = id == "capture"; _replaysView.Visible = id == "replays";
            _settingsView.Visible = id == "settings"; _debugView.Visible = id == "debug";
            if (id == "solo-hud") EnsureSoloHudView();
            if (_soloHudView != null && !_soloHudView.IsDisposed) _soloHudView.Visible = id == "solo-hud";
            _btnNavCapture.Variant = id == "capture" ? DarkButtonVariant.Secondary : DarkButtonVariant.Ghost;
            _btnNavReplays.Variant = id == "replays" ? DarkButtonVariant.Secondary : DarkButtonVariant.Ghost;
            _btnNavSettings.Variant = id == "settings" ? DarkButtonVariant.Secondary : DarkButtonVariant.Ghost;
            _btnNavSoloHud.Variant = id == "solo-hud" ? DarkButtonVariant.Secondary : DarkButtonVariant.Ghost;
            _btnNavDebug.Variant = id == "debug" ? DarkButtonVariant.Secondary : DarkButtonVariant.Ghost;
            string title = id == "capture" ? "Capture" : (id == "replays" ? "Replays" : (id == "settings" ? T("nav_settings") : (id == "solo-hud" ? T("nav_solo_hud") : (id == "debug" ? "Debug" : id))));
            for (int i = 0; i < _extNavEntries.Length; i++)
            {
                AgentNavigationEntry entry = _extNavEntries[i];
                if (entry.CreateEmbeddedView == null) continue;
                string eid = entry.Id ?? string.Empty;
                bool active = string.Equals(id, eid, StringComparison.OrdinalIgnoreCase);
                if (active) { title = entry.GetLabel(_lang); EnsureEmbeddedView(entry, eid); }
                if (_embeddedViews.TryGetValue(eid, out Control view) && view != null) view.Visible = active;
                if (_embeddedNavButtons.TryGetValue(eid, out DarkButton btn)) btn.Variant = active ? DarkButtonVariant.Secondary : DarkButtonVariant.Ghost;
            }
            _lblLensTitle.Text = title;
            SyncDirtyUi();
        }

        private void EnsureSoloHudView()
        {
            if (_soloHudView != null && !_soloHudView.IsDisposed) return;
            _soloHudView = new SoloHudConfigView(_soloHudConfig, _lang, _colorblind, null, _audioAlerts.Config, delegate(AvionicAlertKind k) { _audioAlerts?.PreviewAlert(k); }, null, _fonts);
            _soloHudView.SetMoveHud(!_config.Overlay.ClickThrough);
            _soloHudView.SetMasterOverlayEnabled(_config.Overlay.Enabled);
            _soloHudView.ConfigChanged += delegate { _soloHudConfig = _soloHudView.CurrentConfig; _soloHudLayer?.ApplyConfig(_soloHudConfig); _soloSecondaryLayer?.ApplyConfig(_soloHudConfig); SyncOverlayVisibility(); };
            _soloHudView.Saved += delegate(object s, SoloHudConfig saved) { _soloHudConfig = saved != null ? saved.Clone() : new SoloHudConfig(); _soloHudLayer?.ApplyConfig(_soloHudConfig); _soloSecondaryLayer?.ApplyConfig(_soloHudConfig); SyncOverlayVisibility(); };
            _soloHudView.MoveHudChanged += delegate(bool adj) { OnAdjustVisuallyChangedCore(adj, adj); };
            _soloHudView.AudioConfigChanged += delegate(object s, AudioAlertConfig ac) { _audioAlerts?.ApplyConfig(ac); };
            _soloHudView.Dock = DockStyle.Fill; _contentHost.Controls.Add(_soloHudView);
        }

        private void EnsureEmbeddedView(AgentNavigationEntry entry, string eid)
        {
            if (_embeddedViews.ContainsKey(eid)) return;
            object raw = entry.CreateEmbeddedView(this, _config);
            if (raw is Control ctrl)
            {
                ctrl.Dock = DockStyle.Fill; _contentHost.Controls.Add(ctrl); _embeddedViews[eid] = ctrl;
                entry.SyncEmbeddedViewLocale?.Invoke(ctrl, _lang, _colorblind);
            }
        }

        private void SyncDirtyUi()
        {
            bool dirty = _settingsView != null && _settingsView.IsDirty;
            if (_dirtyBar != null) _dirtyBar.Visible = dirty && _activeLens == "settings";
            if (_btnNavSettings != null) _btnNavSettings.Text = "  " + T("nav_settings") + (dirty ? "  \u2022" : string.Empty);
        }

        private void UpdateNavLabels()
        {
            int count = _flightLog != null ? _flightLog.Entries.Count : 0;
            _btnNavCapture.Text = "  Capture";
            _btnNavReplays.Text = count > 0 ? ("  Replays (" + count.ToString(CultureInfo.InvariantCulture) + ")") : "  Replays";
            _btnNavSettings.Text = "  " + T("nav_settings") + ((_settingsView != null && _settingsView.IsDirty) ? "  \u2022" : string.Empty);
            if (_btnNavSoloHud != null) _btnNavSoloHud.Text = "  " + T("nav_solo_hud");
            _btnNavDebug.Text = "  Debug";
            if (_btnNavAbout != null) _btnNavAbout.Text = "  " + T("btn_about");
            for (int i = 0; i < _extNavButtons.Count; i++)
            {
                AgentNavigationEntry e = _extNavButtons[i].Key;
                string badge = e.GetStatusBadge != null ? e.GetStatusBadge() : null;
                string arrow = e.OpensExternalWindow ? " \u2197" : string.Empty;
                _extNavButtons[i].Value.Text = "  " + e.GetLabel(_lang) + arrow + (string.IsNullOrEmpty(badge) ? string.Empty : ("  [" + badge + "]"));
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _hotkeys.Register(Handle, _config.Hotkeys, _authorized, _allowAdvancedCapture);
            _settingsView.SetHotkeyConflicts(_hotkeys.Conflicts);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            ApplyUiScaleToShell();
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            if (Width > wa.Width || Height > wa.Height)
            {
                int w = Math.Min(Width, wa.Width), h = Math.Min(Height, wa.Height);
                Bounds = new Rectangle(Math.Max(wa.Left, Math.Min(Left, wa.Right - w)), Math.Max(wa.Top, Math.Min(Top, wa.Bottom - h)), w, h);
            }
        }

        protected override void WndProc(ref Message m) { if (Win32OverlayInterop.WM_SHOW_APSIL_AGENT != 0 && m.Msg == (int)Win32OverlayInterop.WM_SHOW_APSIL_AGENT) { RestoreFromTray(); return; } if (_hotkeys.HandleMessage(ref m)) return; base.WndProc(ref m); }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) { if (keyData == (Keys.Control | Keys.Shift | Keys.D) && _authorized) { SelectLens("debug"); return true; } return base.ProcessCmdKey(ref msg, keyData); }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            if (Width > wa.Width || Height > wa.Height) Bounds = new Rectangle(Math.Max(wa.Left, Math.Min(Left, wa.Right - Math.Min(Width, wa.Width))), Math.Max(wa.Top, Math.Min(Top, wa.Bottom - Math.Min(Height, wa.Height))), Math.Min(Width, wa.Width), Math.Min(Height, wa.Height));
            if (_requiresAuthGate) VerifyAccessAsync();
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (WindowState == FormWindowState.Minimized && _config.Overlay.MinimizeToTray) Hide(); }
        private void RestoreFromTray() { Show(); WindowState = FormWindowState.Normal; Activate(); try { Win32OverlayInterop.SetForegroundWindow(Handle); } catch { } }
        private void ApplyConfigToViews() { _captureView.ApplyConfig(_config); _settingsView.ApplyConfig(_config); _debugView.ApplyConfig(_config); _replaysView.SetObsVideoFolder(_config.Output != null ? _config.Output.ObsVideoFolder : string.Empty); }
        private void ReadAllViewsToConfig() { _captureView.ReadOptionsInto(_config); _settingsView.ReadConfigInto(_config); _debugView.ReadConfigInto(_config); _config.Ui.Language = _lang; _config.Ui.ColorblindMode = _colorblind; _config.NormalizeAndClamp(); }
        private void SaveConfigSilently() { try { ConfigStore.Save(ConfigStore.ResolveLocalSavePath(_configPath), _config); } catch { } }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_uiTimer != null) { _uiTimer.Stop(); _uiTimer.Dispose(); _uiTimer = null; }
            if (_autoRecordTimer != null) { _autoRecordTimer.Stop(); _autoRecordTimer.Dispose(); _autoRecordTimer = null; }
            if (_authTimer != null) { _authTimer.Stop(); _authTimer.Dispose(); _authTimer = null; }
            _hotkeys.Dispose(); _autoRecord.Dispose(); _pipeline.Dispose(); _tray.Dispose();
            if (_audioAlerts != null) { _audioAlerts.Dispose(); _audioAlerts = null; }
            if (_soloSecondaryHost != null && !_soloSecondaryHost.IsDisposed) { _soloSecondaryHost.Close(); _soloSecondaryHost.Dispose(); _soloSecondaryHost = null; }
            if (_overlayHost != null && !_overlayHost.IsDisposed) { _overlayHost.Close(); _overlayHost.Dispose(); _overlayHost = null; }
            _fonts.Dispose(); base.OnFormClosing(e);
        }
    }
}

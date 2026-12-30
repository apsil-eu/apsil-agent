using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using Apsil.Agent.App.Audio;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.SoloHud
{
    public sealed partial class SoloHudConfigView
    {
        private DarkComboBox _cmbArmorProfile;
        private DarkCheckChip _chkShowGTol, _chkShowFpsSpeed, _chkShowRacingDelta, _chkShowRacingBank, _chkPrevInv;
        private DarkCheckChip _chkAudMark, _chkAudGTol, _chkAudFpsExh, _chkAudBdl;

        private Control BuildV3OptionsBlock()
        {
            TableLayoutPanel box = MakeStack();
            _cmbArmorProfile = MakeCombo(delegate { OnControlChanged(); });
            AddRow(box, MakeFieldRow("lblArmor", _cmbArmorProfile));

            TableLayoutPanel v3Chips = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.Transparent, Margin = new Padding(0, 2, 0, 6) };
            v3Chips.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            v3Chips.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            v3Chips.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            v3Chips.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _chkShowGTol = MakeSoloChip("G-TOL");
            _chkShowFpsSpeed = MakeSoloChip("FPS m/s");
            _chkShowRacingDelta = MakeSoloChip("Race \u0394t");
            _chkShowRacingBank = MakeSoloChip("Inclinaison");
            v3Chips.Controls.Add(_chkShowGTol, 0, 0);
            v3Chips.Controls.Add(_chkShowFpsSpeed, 1, 0);
            v3Chips.Controls.Add(_chkShowRacingDelta, 0, 1);
            v3Chips.Controls.Add(_chkShowRacingBank, 1, 1);
            AddRow(box, v3Chips);
            return box;
        }

        private DarkCardPanel BuildAudioCard()
        {
            DarkCardPanel card = MakeCard(new Padding(0, 0, 0, 8));
            TableLayoutPanel stack = MakeStack();
            _tglAudioEnabled = MakeToggle(_fonts.BodySmall, delegate { OnAudioChanged(); });
            _sldAudioVol = new DarkSlider { Dock = DockStyle.Fill, Minimum = 0, Maximum = 100, Value = 55, SmallChange = 5, LargeChange = 10, Height = UiScale.S(this, 24), BackColor = ApsilPalette.Surface1 };
            _sldAudioVol.ValueChanged += delegate { OnAudioChanged(); };
            _lblAudioVolVal = MakeValLabel();

            // Uniform 2x5 DarkCheckChip grid (all 10 audio flags aligned cleanly)
            TableLayoutPanel chipGrid = new TableLayoutPanel { ColumnCount = 5, RowCount = 2, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.Transparent, Margin = new Padding(0, 4, 0, 8) };
            for (int c = 0; c < 5; c++) chipGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
            chipGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            chipGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _chkAudGo = MakeAudioChip("3/3 Go");
            _chkAudMsl = MakeAudioChip("Missile");
            _chkAudTrn = MakeAudioChip("Terrain");
            _chkAudHit = MakeAudioChip("Hit");
            _chkAudShld = MakeAudioChip("Shld");
            _chkAudO2 = MakeAudioChip("O\u2082");
            _chkAudGTol = MakeAudioChip("G-TOL");
            _chkAudFpsExh = MakeAudioChip("Effort");
            _chkAudBdl = MakeAudioChip("BDL");
            _chkAudMark = MakeAudioChip("Mark");

            chipGrid.Controls.Add(_chkAudGo, 0, 0); chipGrid.Controls.Add(_chkAudMsl, 1, 0);
            chipGrid.Controls.Add(_chkAudTrn, 2, 0); chipGrid.Controls.Add(_chkAudHit, 3, 0);
            chipGrid.Controls.Add(_chkAudShld, 4, 0);
            chipGrid.Controls.Add(_chkAudO2, 0, 1); chipGrid.Controls.Add(_chkAudGTol, 1, 1);
            chipGrid.Controls.Add(_chkAudFpsExh, 2, 1); chipGrid.Controls.Add(_chkAudBdl, 3, 1);
            chipGrid.Controls.Add(_chkAudMark, 4, 1);

            TableLayoutPanel previewRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.Transparent, Margin = new Padding(0, 2, 0, 0) };
            previewRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            previewRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _cmbAudioPreview = new DarkComboBox { Dock = DockStyle.Fill, Font = _fonts.BodySmall, Margin = new Padding(0, 0, 6, 0) };
            _btnAudioTest = new DarkButton { Text = "Test", Size = UiScale.S(this, 68, 26), Variant = DarkButtonVariant.Secondary, Font = _fonts.BodySmall, Margin = Padding.Empty };
            _btnAudioTest.Click += delegate { _previewAlertCallback?.Invoke(MapAudioPreviewIndex(_cmbAudioPreview.SelectedIndex)); };
            previewRow.Controls.Add(_cmbAudioPreview, 0, 0);
            previewRow.Controls.Add(_btnAudioTest, 1, 0);

            AddRow(stack, _tglAudioEnabled);
            AddRow(stack, MakeSliderRow("lblAudVol", _sldAudioVol, _lblAudioVolVal));
            AddRow(stack, chipGrid);
            AddRow(stack, previewRow);
            card.Controls.Add(stack);
            return card;
        }

        private DarkCardPanel BuildPreviewCard()
        {
            DarkCardPanel rightCard = MakeCard(new Padding(8, 0, 0, 0));
            TableLayoutPanel pStack = MakeStack();

            FlowLayoutPanel lensRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 4) };
            _btnPrevDogfight = MakeMiniBtn("Dogfight", delegate { _previewLens = SoloHudLens.Dogfight; SyncPrevBtns(); _previewCanvas.Invalidate(); });
            _btnPrevRace = MakeMiniBtn("Course", delegate { _previewLens = SoloHudLens.Racing; SyncPrevBtns(); _previewCanvas.Invalidate(); });
            _btnPrevNav = MakeMiniBtn("Nav/AGL", delegate { _previewLens = SoloHudLens.NavQuantum; SyncPrevBtns(); _previewCanvas.Invalidate(); });
            _btnPrevFps = MakeMiniBtn("FPS/EVA", delegate { _previewLens = SoloHudLens.FpsEva; SyncPrevBtns(); _previewCanvas.Invalidate(); });
            _btnFace1 = MakeMiniBtn("1B", delegate { _previewShieldFaces = 1; SyncPrevBtns(); _previewCanvas.Invalidate(); });
            _btnFace2 = MakeMiniBtn("2F", delegate { _previewShieldFaces = 2; SyncPrevBtns(); _previewCanvas.Invalidate(); });
            _btnFace4 = MakeMiniBtn("4Q", delegate { _previewShieldFaces = 4; SyncPrevBtns(); _previewCanvas.Invalidate(); });
            lensRow.Controls.AddRange(new Control[] { _btnPrevDogfight, _btnPrevRace, _btnPrevNav, _btnPrevFps, _btnFace1, _btnFace2, _btnFace4 });

            FlowLayoutPanel optRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 6) };
            _chkPrevEva = MakePrevChip("EVA", delegate { _previewEva = _chkPrevEva.Checked; _previewCanvas?.Invalidate(); });
            _chkPrevForm = MakePrevChip("Formation", delegate { _previewFormation = _chkPrevForm.Checked; _previewCanvas?.Invalidate(); });
            _chkPrevInv = MakePrevChip("Invers\u00E9", delegate { _previewInverted = _chkPrevInv.Checked; _previewCanvas?.Invalidate(); });
            _chkPrevTerrain = MakePrevChip("Terrain", delegate { _previewTerrain = _chkPrevTerrain.Checked; _previewCanvas?.Invalidate(); });
            _btnBgDark = MakeMiniBtn("Sombre", delegate { _previewBgMode = 0; SyncPrevBtns(); _previewCanvas?.Invalidate(); });
            _btnBgCockpit = MakeMiniBtn("Cockpit", delegate { _previewBgMode = 1; SyncPrevBtns(); _previewCanvas?.Invalidate(); });
            _btnBgSnow = MakeMiniBtn("Neige HDR", delegate { _previewBgMode = 2; SyncPrevBtns(); _previewCanvas?.Invalidate(); });
            optRow.Controls.AddRange(new Control[] { _chkPrevEva, _chkPrevForm, _chkPrevInv, _chkPrevTerrain, _btnBgDark, _btnBgCockpit, _btnBgSnow });

            _previewCanvas = new PreviewCanvas { Dock = DockStyle.Top, Height = UiScale.S(this, 260), BackColor = ApsilPalette.BgCanvas };
            _previewCanvas.Paint += OnPaintPreview;
            _chkPrevTerrain.Checked = true;

            AddRow(pStack, lensRow);
            AddRow(pStack, optRow);
            AddRow(pStack, _previewCanvas);
            rightCard.Controls.Add(pStack);
            return rightCard;
        }

        private void OnPaintPreview(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle rc = _previewCanvas.ClientRectangle;
            PaintPreviewBackdrop(g, rc);

            UnifiedTelemetryFrame frame = SoloHudContextResolver.BuildPreviewFrame(_previewLens);
            if (_previewLens == SoloHudLens.Dogfight && frame.Vehicle != null)
            {
                frame.Vehicle.ShieldFaces.Clear();
                if (_previewShieldFaces == 1) frame.Vehicle.ShieldFaces.Add(0.77);
                else if (_previewShieldFaces == 2) frame.Vehicle.ShieldFaces.AddRange(new double[] { 0.85, 0.42 });
                else frame.Vehicle.ShieldFaces.AddRange(new double[] { 0.82, 0.45, 0.61, 0.22 });
            }
            if (_previewLens == SoloHudLens.NavQuantum && frame.Location != null) frame.Location.AglM = _previewTerrain ? 180.0 : (double?)null;

            float scale = UiScale.Factor(this) * (float)_config.BlockScale;
            Size sz = AvionicsHudDraw.GetScaledSize(_previewLens, _config, scale);
            float fit = Math.Min(1.0f, Math.Min((rc.Width - 20f) / Math.Max(1f, sz.Width), (rc.Height - 20f) / Math.Max(1f, sz.Height)));
            if (fit < 1.0f) { scale *= fit; sz = AvionicsHudDraw.GetScaledSize(_previewLens, _config, scale); }
            Rectangle card = new Rectangle((rc.Width - sz.Width) / 2, (rc.Height - sz.Height) / 2, sz.Width, sz.Height);
            SoloHudLiveState previewLive = SoloHudLiveState.BuildPreview(_previewLens, _config, _previewEva, _previewFormation, _previewTerrain, _previewInverted);
            AvionicsHudDraw.RenderCard(g, card, _previewLens, _config, frame, 6.4, _previewLens == SoloHudLens.NavQuantum && _previewTerrain, _colorblind, _lang, scale, true, true, previewLive);
        }

        private void PaintPreviewBackdrop(Graphics g, Rectangle rc)
        {
            if (_previewBgMode == 1)
            {
                using (LinearGradientBrush br = new LinearGradientBrush(rc, Color.FromArgb(14, 24, 38), Color.FromArgb(46, 36, 26), LinearGradientMode.Vertical))
                    g.FillRectangle(br, rc);
                using (Pen mfd = new Pen(Color.FromArgb(55, 224, 150, 62), 1f))
                {
                    g.DrawLine(mfd, 0, rc.Height - 40, rc.Width, rc.Height - 40);
                    g.DrawLine(mfd, rc.Width / 2, 0, rc.Width / 2, rc.Height);
                }
            }
            else if (_previewBgMode == 2)
            {
                using (LinearGradientBrush br = new LinearGradientBrush(rc, Color.FromArgb(205, 218, 232), Color.FromArgb(240, 245, 250), LinearGradientMode.Vertical))
                    g.FillRectangle(br, rc);
            }
            else
            {
                using (SolidBrush br = new SolidBrush(ApsilPalette.BgCanvas)) g.FillRectangle(br, rc);
                using (Pen gridPen = new Pen(Color.FromArgb(20, 255, 255, 255), 1f))
                {
                    int step = UiScale.S(this, 24);
                    for (int x = step; x < rc.Width; x += step) g.DrawLine(gridPen, x, 0, x, rc.Height);
                    for (int y = step; y < rc.Height; y += step) g.DrawLine(gridPen, 0, y, rc.Width, y);
                }
            }
        }

        private DarkCheckChip MakeSoloChip(string text) { DarkCheckChip c = new DarkCheckChip { Text = text, Dock = DockStyle.Fill, Font = _fonts.MonoSmall, Margin = new Padding(0, 1, 4, 1), ColorblindMode = _colorblind }; c.CheckedChanged += delegate { OnControlChanged(); }; return c; }
        private DarkCheckChip MakePrevChip(string text, EventHandler onChange) { DarkCheckChip c = new DarkCheckChip { Text = text, Size = new Size(UiScale.S(this, 78), UiScale.S(this, 24)), Font = _fonts.MonoSmall, Margin = new Padding(0, 2, 4, 2), ColorblindMode = _colorblind }; c.CheckedChanged += onChange; return c; }
        private DarkButton MakeMiniBtn(string text, EventHandler onClick) { DarkButton b = new DarkButton { Text = text, Size = new Size(Math.Max(UiScale.S(this, 32), TextRenderer.MeasureText(text, _fonts.MonoSmall).Width + UiScale.S(this, 14)), UiScale.S(this, 24)), Variant = DarkButtonVariant.Secondary, Font = _fonts.MonoSmall, Margin = new Padding(0, 2, 4, 2) }; b.Click += onClick; return b; }

        private TableLayoutPanel MakeFieldRow(string lblName, Control input)
        {
            TableLayoutPanel t = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 2, 0, 5), BackColor = Color.Transparent };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60F));
            t.Controls.Add(new Label { Name = lblName, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = ApsilPalette.TextSecondary, Font = _fonts.BodySmall }, 0, 0);
            t.Controls.Add(input, 1, 0);
            return t;
        }

        private TableLayoutPanel MakeSliderRow(string lblName, DarkSlider sld, Label valLbl)
        {
            TableLayoutPanel t = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 2, 0, 4), BackColor = Color.Transparent };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16F));
            t.Controls.Add(new Label { Name = lblName, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = ApsilPalette.TextSecondary, Font = _fonts.BodySmall }, 0, 0);
            t.Controls.Add(sld, 1, 0); t.Controls.Add(valLbl, 2, 0);
            return t;
        }

        private void SyncPrevBtns()
        {
            _btnPrevDogfight.Variant = _previewLens == SoloHudLens.Dogfight ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnPrevRace.Variant = _previewLens == SoloHudLens.Racing ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnPrevNav.Variant = _previewLens == SoloHudLens.NavQuantum ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnPrevFps.Variant = _previewLens == SoloHudLens.FpsEva ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnFace1.Variant = _previewShieldFaces == 1 ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnFace2.Variant = _previewShieldFaces == 2 ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnFace4.Variant = _previewShieldFaces == 4 ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnBgDark.Variant = _previewBgMode == 0 ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnBgCockpit.Variant = _previewBgMode == 1 ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
            _btnBgSnow.Variant = _previewBgMode == 2 ? DarkButtonVariant.Primary : DarkButtonVariant.Secondary;
        }

        private void PopulateCombos()
        {
            _cmbFormat.Items.Clear();
            _cmbFormat.Items.AddRange(new object[] { T("solo_fmt_wing"), T("solo_fmt_v3") });
            _cmbFormat.SelectedIndex = _config.PresetMode == SoloHudPresetMode.Minimal ? 1 : 0;

            _cmbPreset.Items.Clear();
            _cmbPreset.Items.AddRange(IsFr ? new object[] { "Auto (contextuel)", "Dogfight", "Course / Racing", "Nav / Approche", "FPS / EVA", "Minimal" } : new object[] { "Auto (contextual)", "Dogfight", "Racing", "Nav / Approach", "FPS / EVA", "Minimal" });
            _cmbPreset.SelectedIndex = Math.Max(0, Math.Min(5, (int)_config.PresetMode));

            _cmbPosPreset.Items.Clear();
            _cmbPosPreset.Items.AddRange(new object[] { T("solo_pos_custom"), T("solo_pos_bl"), T("solo_pos_br"), T("solo_pos_tc"), T("solo_pos_bc") });

            _cmbMonitor.Items.Clear();
            _cmbMonitor.Items.Add(T("solo_monitor_auto"));
            Screen[] all = Screen.AllScreens;
            for (int i = 0; i < all.Length; i++)
                _cmbMonitor.Items.Add(string.Format(CultureInfo.InvariantCulture, "{0} ({1}\u00D7{2})", all[i].DeviceName, all[i].Bounds.Width, all[i].Bounds.Height));

            _cmbArmorProfile.Items.Clear();
            _cmbArmorProfile.Items.AddRange(IsFr
                ? new object[] { "Combinaison vol (1.0\u00D7)", "Armure l\u00E9g.\u2013moy. (0.85\u00D7)", "Armure lourde (0.70\u00D7)" }
                : new object[] { "Flight suit (1.0\u00D7)", "Light/Med armor (0.85\u00D7)", "Heavy armor (0.70\u00D7)" });
            _cmbArmorProfile.SelectedIndex = Math.Max(0, Math.Min(2, (int)_config.ArmorProfile));

            int audIdx = Math.Max(0, _cmbAudioPreview.SelectedIndex);
            _cmbAudioPreview.Items.Clear();
            _cmbAudioPreview.Items.AddRange(IsFr
                ? new object[] { "Syst\u00E8mes OK (3/3 Go)", "Missile verrouill\u00E9", "Alerte terrain", "Impact coque", "Bouclier faible (<25%)", "Oxyg\u00E8ne faible (<35%)", "Alerte G-TOL", "Effort FPS / \u00E9puisement", "Casque manquant / O\u2082", "Blessure BDL \u22652", "Confirmation marqueur" }
                : new object[] { "All Systems Go (3/3)", "Missile Incoming", "Terrain Pull-Up", "Hull Hit", "Shield Low (<25%)", "Low Oxygen (<35%)", "G-TOL Warning", "FPS Exhaustion", "No Helmet / O\u2082", "BDL Injury \u22652", "Bookmark Confirm" });
            _cmbAudioPreview.SelectedIndex = Math.Min(audIdx, _cmbAudioPreview.Items.Count - 1);
        }

        private void ApplyV3ConfigToControls()
        {
            if (_chkShowGTol != null) _chkShowGTol.Checked = _config.ShowGTolGauge;
            if (_chkShowFpsSpeed != null) _chkShowFpsSpeed.Checked = _config.ShowFpsGroundSpeed;
            if (_chkShowRacingDelta != null) _chkShowRacingDelta.Checked = _config.ShowRacingDelta;
            if (_chkShowRacingBank != null) _chkShowRacingBank.Checked = _config.ShowRacingBank;
            if (_chkAudGTol != null) _chkAudGTol.Checked = _audioConfig.EnableGTol;
            if (_chkAudFpsExh != null) _chkAudFpsExh.Checked = _audioConfig.EnableFpsExhaust;
            if (_chkAudBdl != null) _chkAudBdl.Checked = _audioConfig.EnableBdl;
            if (_chkAudMark != null) _chkAudMark.Checked = _audioConfig.EnableBookmarkConfirm;
        }

        private void ReadV3ControlsIntoConfig()
        {
            if (_cmbArmorProfile != null && _cmbArmorProfile.SelectedIndex >= 0) _config.ArmorProfile = (SoloHudArmorProfile)Math.Max(0, Math.Min(2, _cmbArmorProfile.SelectedIndex));
            if (_chkShowGTol != null) _config.ShowGTolGauge = _chkShowGTol.Checked;
            if (_chkShowFpsSpeed != null) _config.ShowFpsGroundSpeed = _chkShowFpsSpeed.Checked;
            if (_chkShowRacingDelta != null) _config.ShowRacingDelta = _chkShowRacingDelta.Checked;
            if (_chkShowRacingBank != null) _config.ShowRacingBank = _chkShowRacingBank.Checked;
        }

        private void ReadV3AudioControls()
        {
            if (_chkAudGTol != null) _audioConfig.EnableGTol = _chkAudGTol.Checked;
            if (_chkAudFpsExh != null) _audioConfig.EnableFpsExhaust = _chkAudFpsExh.Checked;
            if (_chkAudBdl != null) _audioConfig.EnableBdl = _chkAudBdl.Checked;
            if (_chkAudMark != null) _audioConfig.EnableBookmarkConfirm = _chkAudMark.Checked;
        }

        private void ApplyLocale()
        {
            Color acc = ApsilPalette.AccentColor(_colorblind);
            _cardActivation.Title = T("solo_card_activation"); _cardActivation.AccentBarColor = acc;
            _cardAppearance.Title = T("solo_card_appearance"); _cardAppearance.AccentBarColor = ApsilPalette.InfoColor(_colorblind);
            _cardAudio.Title = T("solo_card_audio"); _cardAudio.AccentBarColor = ApsilPalette.WarnColor(_colorblind);
            _rightCard.Title = T("solo_preview_title"); _rightCard.AccentBarColor = ApsilPalette.OkColor(_colorblind);
            _tglEnabled.Text = T("solo_enable"); _tglPreview.Text = T("solo_preview"); _tglMoveHud.Text = T("solo_move");
            _toolTip.SetToolTip(_tglMoveHud, T("solo_move_tip"));
            _btnResetPos.Text = T("solo_reset_pos"); _tglAudioEnabled.Text = T("solo_audio_enable"); _btnAudioTest.Text = T("solo_audio_test");
            SetLabelText(this, "lblPos", T("solo_lbl_pos_preset")); SetLabelText(this, "lblMon", T("solo_lbl_monitor"));
            SetLabelText(this, "lblFmt", T("solo_lbl_fmt")); SetLabelText(this, "lblPreset", T("solo_lbl_preset"));
            SetLabelText(this, "lblArmor", T("solo_lbl_armor")); SetLabelText(this, "lblOp", T("solo_lbl_bg_alpha"));
            SetLabelText(this, "lblTxtOp", T("solo_lbl_txt_alpha")); SetLabelText(this, "lblScale", T("solo_lbl_scale"));
            SetLabelText(this, "lblAudVol", T("solo_lbl_aud_vol"));
            _chkShowFpsSpeed.Text = T("solo_chk_fps_speed"); _chkShowRacingDelta.Text = T("solo_chk_race_delta");
            _chkShowRacingBank.Text = T("solo_chk_race_bank");
            _toolTip.SetToolTip(_chkShowRacingBank, T("solo_chk_race_bank_tip"));
            _chkPrevEva.Text = T("solo_prev_flag_eva"); _chkPrevForm.Text = T("solo_prev_flag_form"); _chkPrevInv.Text = T("solo_prev_flag_inv"); _chkPrevTerrain.Text = T("solo_prev_flag_terrain");
            _btnBgDark.Text = T("solo_prev_bg_dark"); _btnBgCockpit.Text = T("solo_prev_bg_cockpit"); _btnBgSnow.Text = T("solo_prev_bg_snow");
            _chkAudFpsExh.Text = IsFr ? "Effort" : "Effort"; _chkAudMark.Text = IsFr ? "Marq." : "Mark";
            _suppressEvents = true; PopulateCombos(); SyncPosAndMonitorCombos(); _suppressEvents = false;
            ApplyPalette();
        }

        private void ApplyPalette()
        {
            foreach (DarkButton b in new DarkButton[] { _btnResetPos, _btnAudioTest, _btnPrevDogfight, _btnPrevRace, _btnPrevNav, _btnPrevFps, _btnFace1, _btnFace2, _btnFace4, _btnBgDark, _btnBgCockpit, _btnBgSnow }) if (b != null) b.ColorblindMode = _colorblind;
            foreach (DarkToggleSwitch t in new DarkToggleSwitch[] { _tglEnabled, _tglPreview, _tglMoveHud, _tglAudioEnabled }) if (t != null) t.ColorblindMode = _colorblind;
            foreach (DarkComboBox cb in new DarkComboBox[] { _cmbFormat, _cmbPreset, _cmbPosPreset, _cmbMonitor, _cmbArmorProfile, _cmbAudioPreview }) if (cb != null) cb.ColorblindMode = _colorblind;
            foreach (DarkSlider sl in new DarkSlider[] { _sldOpacity, _sldTextOpacity, _sldBlockScale, _sldAudioVol }) if (sl != null) sl.ColorblindMode = _colorblind;
            foreach (DarkCheckChip ch in new DarkCheckChip[] { _chkShowGTol, _chkShowFpsSpeed, _chkShowRacingDelta, _chkShowRacingBank, _chkAudGo, _chkAudMsl, _chkAudTrn, _chkAudHit, _chkAudShld, _chkAudO2, _chkAudGTol, _chkAudFpsExh, _chkAudBdl, _chkAudMark, _chkPrevEva, _chkPrevForm, _chkPrevInv, _chkPrevTerrain }) if (ch != null) ch.ColorblindMode = _colorblind;
            UpdateReadouts();
        }

        private AvionicAlertKind MapAudioPreviewIndex(int idx)
        {
            switch (idx)
            {
                case 1: return AvionicAlertKind.MissileIncoming;
                case 2: return AvionicAlertKind.TerrainPullUp;
                case 3: return AvionicAlertKind.HullHit;
                case 4: return AvionicAlertKind.ShieldCritical;
                case 5: return AvionicAlertKind.LowOxygen;
                case 6: return AvionicAlertKind.GTolWarning;
                case 7: return AvionicAlertKind.FpsExhaust;
                case 8: return AvionicAlertKind.NoHelmetO2;
                case 9: return AvionicAlertKind.BdlWarning;
                case 10: return AvionicAlertKind.BookmarkConfirm;
                default: return AvionicAlertKind.AllSystemsGo;
            }
        }
    }
}

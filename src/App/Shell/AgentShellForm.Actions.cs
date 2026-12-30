using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Apsil.Agent.App.Theme;
using Apsil.Agent.App.Views;
using Apsil.Agent.Capture;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.App.Shell
{
    public sealed partial class AgentShellForm
    {
        private void RefreshFlightLogAsync()
        {
            string outDir = ConfigStore.ResolveOutputDirectory(_config.Output.OutputDir, _configPath);
            ThreadPool.QueueUserWorkItem(delegate
            {
                FlightLogIndex idx = FlightLogIndex.LoadOrEmpty(outDir);
                idx.SyncDirectory(outDir);
                BeginSafe(delegate
                {
                    _flightLog = idx;
                    _replaysView.SetIndex(_flightLog);
                    _captureView.SetLatestReplay(_flightLog.GetLatest());
                    UpdateNavLabels();
                });
            });
        }

        private void SaveFullConfig()
        {
            string hostErr;
            if (!_settingsView.TryValidateGrpcHost(out hostErr))
            {
                MessageBox.Show(this, T("err_grpc_host_rejected"), T("nav_settings"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string prevOutDir = ConfigStore.ResolveOutputDirectory(_config.Output.OutputDir, _configPath);
            double prevUiScale = UiScale.UserUiScale;
            ReadAllViewsToConfig();
            UiScale.UserUiScale = _config.Ui != null ? _config.Ui.UiScale : 0.0;
            try
            {
                ConfigStore.Save(ConfigStore.ResolveLocalSavePath(_configPath), _config);
                _settingsView.MarkSaved(_config);
                _hotkeys.Register(Handle, _config.Hotkeys, _authorized, _allowAdvancedCapture);
                _settingsView.SetHotkeyConflicts(_hotkeys.Conflicts);
                if (_hotkeys.RegistrationFailures.Count > 0)
                {
                    string msg = string.Format(CultureInfo.InvariantCulture, T("hk_win32_fail_fmt"), string.Join(", ", _hotkeys.RegistrationFailures));
                    MessageBox.Show(this, msg, T("nav_settings"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                UpdateOverlayRegion();
                SyncOverlayVisibility();
                _captureView.ApplyConfig(_config);
                _replaysView.SetObsVideoFolder(_config.Output != null ? _config.Output.ObsVideoFolder : string.Empty);
                if (Math.Abs(UiScale.UserUiScale - prevUiScale) > 0.001) ApplyUiScaleToShell();
                string nextOutDir = ConfigStore.ResolveOutputDirectory(_config.Output.OutputDir, _configPath);
                if (!string.Equals(prevOutDir, nextOutDir, StringComparison.OrdinalIgnoreCase)) RefreshFlightLogAsync();
                SyncDirtyUi();
            }
            catch (Exception ex)
            {
                DiagnosticLogger.Error("Config", "SaveFullConfig failed", ex, _config.Grpc.Passphrase);
                MessageBox.Show(this, SecretRedactor.SafeErrorMessage(ex, _config.Grpc.Passphrase), "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ApplyLocale()
        {
            bool fr = _lang == "fr";
            _btnLang.Text = fr ? "FR" : "EN"; _btnColorblind.Text = _colorblind ? (T("btn_cb_toggle") + " \u2713") : T("btn_cb_toggle");
            UpdateNavLabels();
            if (_lblDirtyMsg != null) _lblDirtyMsg.Text = fr ? "Modifications non enregistrées" : "Unsaved changes";
            if (_btnDirtyCancel != null) { _btnDirtyCancel.Text = fr ? "Annuler" : "Cancel"; _btnDirtyCancel.ColorblindMode = _colorblind; }
            if (_btnDirtySave != null) { _btnDirtySave.Text = fr ? "Enregistrer" : "Save"; _btnDirtySave.ColorblindMode = _colorblind; }
            if (_btnFooterViewer != null) { _btnFooterViewer.Text = "\u25B6 Viewer"; _btnFooterViewer.ColorblindMode = _colorblind; }
            if (_btnFooterCaptures != null) { _btnFooterCaptures.Text = fr ? "Captures" : "Captures"; _btnFooterCaptures.ColorblindMode = _colorblind; }
            _lblHeaderSub.Text = _requiresAuthGate ? (AppInfo.TagVersion + (_authorized ? (" \u00B7 Lab (" + _authRole + ")") : " \u00B7 " + T("lab_lock_title"))) : (T("app_subtitle") + " \u00B7 " + AppInfo.TagVersion);
            _lblAuthDesc.Text = string.IsNullOrEmpty(_authMessage) ? T("lab_lock_desc") : _authMessage;
            _btnAuthConnect.Text = T("lab_btn_connect"); _btnAuthRetry.Text = T("lab_btn_retry");
            bool linked = _config.Account != null && !string.IsNullOrEmpty(_config.Account.RefreshToken);
            _btnAccount.Text = linked ? (!string.IsNullOrEmpty(_config.Account.DisplayName) ? _config.Account.DisplayName : T("btn_account_linked")) : (fr ? "Local \u00B7 0 compte" : "Local \u00B7 No account");
            _captureView.ApplyLocale(_lang, _colorblind, ExtensionHost.GetSignedDebriefShortLabel(_extensions, _lang));
            _replaysView.ApplyLocale(_lang, _colorblind, ExtensionHost.GetSignedDebriefActionLabel(_extensions, _lang));
            _settingsView.ApplyLocale(_lang, _colorblind); _debugView.ApplyLocale(_lang, _colorblind);
            if (_soloHudView != null && !_soloHudView.IsDisposed) { _soloHudView.Language = _lang; _soloHudView.ColorblindMode = _colorblind; }
            if (_soloHudLayer != null) { _soloHudLayer.Language = _lang; _soloHudLayer.ColorblindMode = _colorblind; }
            if (_soloSecondaryLayer != null) { _soloSecondaryLayer.Language = _lang; _soloSecondaryLayer.ColorblindMode = _colorblind; }
            for (int i = 0; i < _extNavEntries.Length; i++)
            {
                AgentNavigationEntry e = _extNavEntries[i];
                if (_embeddedViews.TryGetValue(e.Id ?? string.Empty, out Control ctrl)) e.SyncEmbeddedViewLocale?.Invoke(ctrl, _lang, _colorblind);
            }
            _pipeline.SetLanguage(_lang); _autoRecord.SetLanguage(_lang); _tray.UpdateState(_pipeline.IsRunning, _lang);
            if (_overlayHost != null && !_overlayHost.IsDisposed) _overlayHost.UpdateUiPreferences(_colorblind, _lang);
            if (_soloSecondaryHost != null && !_soloSecondaryHost.IsDisposed) _soloSecondaryHost.UpdateUiPreferences(_colorblind, _lang);
            UpdateCertBadge();
            SelectLens(_activeLens);
        }

        private void ToggleRecording(bool autoTriggered)
        {
            if (!_authorized || _transitionInFlight) return;
            _transitionInFlight = true;
            if (_pipeline.IsRunning)
            {
                if (!autoTriggered) _autoRecord.NotifyManualStop();
                _captureView.SetTransitionBusy(true, T("capture_busy_stop"));
                Task.Run(delegate
                {
                    try { _pipeline.Stop(true); }
                    catch { }
                    BeginSafe(delegate
                    {
                        _transitionInFlight = false;
                        _captureView.SetTransitionBusy(false);
                        SyncRunningUi(_pipeline.IsRunning);
                    });
                });
                return;
            }

            if (!autoTriggered) _autoRecord.NotifyManualStart();
            _soloHudLayer?.ResetLiveTrackers();
            _soloSecondaryLayer?.ResetLiveTrackers();
            ReadAllViewsToConfig(); SaveConfigSilently();
            if (!_config.Overlay.ClickThrough) OnAdjustVisuallyChangedCore(false, false);
            ClientConfig startCfg = _config.Clone();
            string cfgPath = _configPath;
            Rectangle[] monitors = BuildMonitorBounds();
            bool minOnRec = _config.Overlay.MinimizeOnRecord;
            bool minToTray = _config.Overlay.MinimizeToTray;
            _captureView.SetTransitionBusy(true, T("capture_busy_start"));
            Task.Run(delegate
            {
                Exception startErr = null;
                try
                {
                    _autoRecord.ReleaseStandbyCache();
                    _pipeline.Start(startCfg, cfgPath, monitors);
                }
                catch (Exception ex) { startErr = ex; }
                BeginSafe(delegate
                {
                    _transitionInFlight = false;
                    _captureView.SetTransitionBusy(false);
                    SyncRunningUi(_pipeline.IsRunning);
                    if (startErr != null)
                    {
                        DiagnosticLogger.Error("Pipeline", "Failed to start capture pipeline", startErr, _config.Grpc.Passphrase);
                        MessageBox.Show(this, SecretRedactor.SafeErrorMessage(startErr, _config.Grpc.Passphrase), "Startup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else if (minOnRec)
                    {
                        WindowState = FormWindowState.Minimized;
                        if (minToTray) Hide();
                    }
                });
            });
        }

        private void SyncRunningUi(bool r)
        {
            _captureView.SetRunningState(r, _config.Output.InstantReplayMode);
            _settingsView.SetRunningState(r);
            _debugView.SetRunningState(r, _detectInFlight);
            _tray.UpdateState(r, _lang);
            if (!r && !string.IsNullOrEmpty(_pipeline.LastSavedNotice)) _captureView.SetLastSavedNotice(_pipeline.LastSavedNotice);
        }

        private void TriggerBookmarkWithFeedback()
        {
            if (!_pipeline.IsRunning) return;
            _pipeline.TriggerBookmark();
            _audioAlerts?.TriggerBookmarkConfirm(Environment.TickCount64);
        }

        private void TriggerFormationLapWithFeedback()
        {
            _soloHudLayer?.TriggerFormationLap();
            _soloSecondaryLayer?.TriggerFormationLap();
            ShowOverlayToast(T("ovl_toast_formation"));
            _audioAlerts?.TriggerBookmarkConfirm(Environment.TickCount64);
        }

        private void OnUiTick(object s, EventArgs e)
        {
            PipelineSnapshot snap = _pipeline.CurrentSnapshot;
            _captureView.UpdateSnapshot(snap);
            if (_debugView.Visible) _debugView.UpdateSnapshot(snap);
            if (_settingsView.Visible) RefreshObsBoundsPreview();
            if (_overlayHost != null && !_overlayHost.IsDisposed && _overlayHost.Visible) { _overlayHost.SetVirtualOcrBounds(_pipeline.VirtualContentBounds); _overlayHost.UpdateStatus(snap); }
            else { EvaluateAudioAlertsFromSnapshot(snap); }
            if (snap.IsRunning) { _lblFooterStatus.Text = "REC \u25CF " + SparkbarControl.FormatMmSs(snap.ActiveElapsedSec); _lblFooterStatus.ForeColor = ApsilPalette.ErrColor(_colorblind); }
            else { _lblFooterStatus.Text = T("footer_ready"); _lblFooterStatus.ForeColor = ApsilPalette.OkColor(_colorblind); }
            UpdateNavLabels();
            UpdateCertBadge();
        }

        private void UpdateCertBadge()
        {
            if (_pillCertBadge == null) return;
            bool warn;
            string txt = ExtensionHost.GetHeaderCertBadge(_extensions, _lang, out warn);
            if (string.IsNullOrEmpty(txt)) { _pillCertBadge.Visible = false; return; }
            _pillCertBadge.Visible = true;
            _pillCertBadge.SetStatus(txt, warn ? ApsilPalette.WarnColor(_colorblind) : ApsilPalette.OkColor(_colorblind));
            _pillCertBadge.Size = _pillCertBadge.GetPreferredSize(Size.Empty);
        }

        private void OnAutoRecordTick(object s, EventArgs e)
        {
            if (!_authorized || _detectInFlight || _transitionInFlight) return;
            bool en = _config.Output.AutoRecordOnInGame;
            _autoRecord.Tick(_pipeline.CurrentSnapshot, _pipeline.IsRunning, en);
            if (en && !_pipeline.IsRunning) _autoRecord.ProbeStandbyAsync(_config, _configPath, BuildMonitorBounds(), !_config.Overlay.ClickThrough, BeginSafe);
        }

        private void RefreshUserCfg() { try { _userCfg = StarCitizenUserCfgHelper.InspectAuto(); } catch { _userCfg = new UserCfgInspection { Status = UserCfgStatusKind.MissingFolder }; } _captureView.SetUserCfgStatus(_userCfg); _settingsView.SetUserCfgStatus(_userCfg); }

        private void OnEnableUserCfgClick(object sender, EventArgs e)
        {
            string dir = _userCfg != null ? _userCfg.LiveDirectory : null;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                using (var fbd = new FolderBrowserDialog { Description = T("btn_choose_sc_dir") })
                {
                    if (fbd.ShowDialog(this) != DialogResult.OK) return;
                    dir = fbd.SelectedPath;
                }
            }
            try
            {
                _userCfg = StarCitizenUserCfgHelper.ApplyDisplayInfoLevel(dir, 3);
                _captureView.SetUserCfgStatus(_userCfg); _settingsView.SetUserCfgStatus(_userCfg);
                try { Clipboard.SetText("r_DisplayInfo = 3"); } catch { }
                MessageBox.Show(this, T("usercfg_applied"), T("dlg_usercfg_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (UnauthorizedAccessException)
            {
                try { Clipboard.SetText("r_DisplayInfo = 3"); } catch { }
                string msg = StarCitizenUserCfgHelper.FormatAccessDeniedMessage(_lang, Path.Combine(dir, "USER.cfg"));
                MessageBox.Show(this, msg, T("dlg_usercfg_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, SecretRedactor.SafeErrorMessage(ex), T("dlg_usercfg_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void TestGrpcAsync()
        {
            if (_testInFlight || !_authorized) return;
            string hostErr;
            if (!_settingsView.TryValidateGrpcHost(out hostErr))
            {
                string rejected = "\u2715 " + T("err_grpc_host_rejected");
                Color errColor = ApsilPalette.ErrColor(_colorblind);
                _captureView.SetGrpcTestResult(rejected, errColor, false);
                _settingsView.SetGrpcTestResult(rejected, errColor, false);
                return;
            }
            ReadAllViewsToConfig(); SaveConfigSilently(); _testInFlight = true;
            _captureView.SetGrpcTestResult(T("lbl_test_testing"), ApsilPalette.WarnColor(_colorblind), true); _settingsView.SetGrpcTestResult(T("lbl_test_testing"), ApsilPalette.WarnColor(_colorblind), true);
            string host = _config.Grpc.Host, pass = _config.Grpc.Passphrase; int port = _config.Grpc.Port;
            ThreadPool.QueueUserWorkItem(delegate
            {
                GrpcTestResult res = GrpcTelemetryMonitor.TestConnection(host, port, pass, 3500);
                BeginSafe(delegate
                {
                    _testInFlight = false;
                    Color c = res.Success ? ApsilPalette.OkColor(_colorblind) : (res.Status == GrpcConnectionStatus.AuthError ? ApsilPalette.ErrColor(_colorblind) : ApsilPalette.WarnColor(_colorblind));
                    string m = res.Status == GrpcConnectionStatus.AuthError ? ("AuthError: " + res.Message) : res.Message;
                    _captureView.SetGrpcTestResult(m, c, false); _settingsView.SetGrpcTestResult(m, c, false);
                });
            });
        }

        private void OnAutoDetectClick(object sender, EventArgs e)
        {
            if (_detectInFlight || !_authorized) return; _detectInFlight = true; _debugView.SetRunningState(_pipeline.IsRunning, true); _debugView.SetDetectStatus(T("lbl_detect_scanning"), ApsilPalette.WarnColor(_colorblind));
            Rectangle[] monitors = BuildMonitorBounds(); string langTag = _config.Ocr.LanguageTag; bool pack = _config.Ocr.EnableRowBandPacking;
            ThreadPool.QueueUserWorkItem(delegate
            {
                RegionDetectionResult res = null;
                try
                {
                    using (var cap = new WgcWindowCaptureSource())
                    {
                        string modelPath = ConfigStore.ResolveModelPath(null);
                        if (!string.IsNullOrEmpty(modelPath) && File.Exists(modelPath))
                        {
                            try
                            {
                                using (var cnn = new MiniCnnOcrEngine(modelPath, langTag, pack))
                                {
                                    res = DisplayInfoRegionDetector.DetectAcrossMonitorsWithMiniCnn(monitors, cap, cnn);
                                }
                            }
                            catch (Exception ex)
                            {
                                DiagnosticLogger.Warn("AutoDetect", "Mini-CNN auto-detect failed, falling back to WinRT: " + SecretRedactor.SafeErrorMessage(ex));
                            }
                        }
                        if (res == null || !res.Success)
                        {
                            using (var ocr = new WinRtDisplayInfoOcrEngine(langTag, pack))
                            {
                                res = DisplayInfoRegionDetector.DetectAcrossMonitors(monitors, cap, ocr);
                            }
                        }
                    }
                }
                catch (Exception ex) { res = new RegionDetectionResult { Success = false, Message = SecretRedactor.SafeErrorMessage(ex) }; }
                BeginSafe(delegate
                {
                    _detectInFlight = false; _debugView.SetRunningState(_pipeline.IsRunning, false);
                    if (res != null && res.Success && res.Region != null) { _config.CaptureRegion = res.Region.Clone(); _debugView.SetRegion(res.Region); UpdateOverlayRegion(); SaveConfigSilently(); _debugView.SetDetectStatus(res.Message, ApsilPalette.OkColor(_colorblind)); }
                    else _debugView.SetDetectStatus(res != null ? res.Message : "Not detected.", ApsilPalette.WarnColor(_colorblind));
                });
            });
        }

        private void OnShareExportClick(object sender, EventArgs e)
        {
            using (OpenFileDialog ofd = new OpenFileDialog { Filter = "Apsil Replay (*.apreplay)|*.apreplay|All files (*.*)|*.*" })
            {
                string capDir = ConfigStore.ResolveOutputDirectory(_config.Output.OutputDir, _configPath);
                if (Directory.Exists(capDir)) ofd.InitialDirectory = capDir;
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                ExportShareForFile(ofd.FileName);
            }
        }

        private void ExportShareForFile(string inputPath)
        {
            if (_shareExportInFlight || string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath)) return;
            string alias = PromptAlias(); if (alias == null) return;
            string defaultName = Path.GetFileName(OcrShareExporter.NormalizeShareOutputPath(null, inputPath, alias));
            using (SaveFileDialog sfd = new SaveFileDialog { InitialDirectory = Path.GetDirectoryName(inputPath) ?? ".", FileName = defaultName, Filter = "Apsil Share Replay (*.apreplay)|*.apreplay", DefaultExt = "apreplay", AddExtension = true })
            {
                if (sfd.ShowDialog(this) != DialogResult.OK) return;
                string outPath = OcrShareExporter.NormalizeShareOutputPath(sfd.FileName, inputPath, alias);
                _shareExportInFlight = true;
                _captureView.SetShareExportBusy(true);
                Task.Run(delegate
                {
                    ShareExportResult res;
                    try { res = _pipeline.ExportShareReplay(inputPath, outPath, alias); }
                    catch (Exception ex) { res = new ShareExportResult { Success = false, Error = SecretRedactor.SafeErrorMessage(ex) }; }
                    BeginSafe(delegate
                    {
                        _shareExportInFlight = false;
                        _captureView.SetShareExportBusy(false);
                        if (res != null && res.Success) MessageBox.Show(this, T("dlg_share_done") + Path.GetFileName(res.OutputPath) + " (" + res.FrameCount.ToString(CultureInfo.InvariantCulture) + " frames)", T("dlg_share_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                        else MessageBox.Show(this, res != null ? res.Error : "error", T("dlg_share_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
                });
            }
        }

        private void ExportSignedDebriefForFile(string inputPath)
        {
            if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath)) return;
            ShareExportResult res = ExtensionHost.ExportSignedDebrief(_extensions, this, inputPath, _config, _pipeline.IsRunning);
            if (res == null || string.Equals(res.Error, "cancelled", StringComparison.Ordinal)) return;
            string label = ExtensionHost.GetSignedDebriefActionLabel(_extensions, _lang);
            if (res.Success) MessageBox.Show(this, T("dlg_share_done") + Path.GetFileName(res.OutputPath) + " (" + res.FrameCount.ToString(CultureInfo.InvariantCulture) + " frames)", label, MessageBoxButtons.OK, MessageBoxIcon.Information);
            else MessageBox.Show(this, res.Error ?? "error", label, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            UpdateCertBadge();
        }

        private void RevealReplayFile(string fp)
        {
            string err;
            if (!ProcessLauncher.TryRevealInExplorer(fp, _lang, out err))
            {
                ReportLaunchFailure(err);
            }
        }

        private void DeleteReplayFile(string fp)
        {
            if (string.IsNullOrWhiteSpace(fp)) return;
            DeleteReplayFiles(new string[] { fp });
        }

        private void DeleteReplayFiles(System.Collections.Generic.IReadOnlyList<string> paths)
        {
            if (paths == null || paths.Count == 0) return;
            System.Collections.Generic.List<string> existing = new System.Collections.Generic.List<string>(paths.Count);
            long totalBytes = 0;
            for (int i = 0; i < paths.Count; i++)
            {
                string p = paths[i];
                if (!string.IsNullOrWhiteSpace(p) && File.Exists(p))
                {
                    existing.Add(p);
                    try { totalBytes += new FileInfo(p).Length; } catch { }
                }
            }
            if (existing.Count == 0) return;

            string msg = existing.Count == 1
                ? string.Format(CultureInfo.InvariantCulture, T("replays_delete_confirm"), Path.GetFileName(existing[0]))
                : string.Format(CultureInfo.InvariantCulture, T("replays_delete_batch_confirm"), existing.Count, ReplaysView.FormatBytes(totalBytes, _lang));
            if (MessageBox.Show(this, msg, T("replays_delete_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            string firstErr = null;
            for (int i = 0; i < existing.Count; i++)
            {
                try
                {
                    File.Delete(existing[i]);
                    if (existing[i].EndsWith(".apreplay", StringComparison.OrdinalIgnoreCase))
                    {
                        string diagPath = PerfDiagJsonlWriter.ResolveDiagPath(null, null, existing[i]);
                        if (!string.IsNullOrEmpty(diagPath) && File.Exists(diagPath))
                        {
                            try { File.Delete(diagPath); }
                            catch (FileNotFoundException) { }
                        }
                    }
                }
                catch (Exception ex) { if (firstErr == null) firstErr = SecretRedactor.SafeErrorMessage(ex); }
            }
            RefreshFlightLogAsync();
            if (firstErr != null) MessageBox.Show(this, firstErr, T("replays_delete_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void OnReplayMetadataChanged(string sessionId, string customTitle, string note)
        {
            string outDir = ConfigStore.ResolveOutputDirectory(_config.Output.OutputDir, _configPath);
            if (_flightLog.UpdateEntryMetadata(sessionId, customTitle, note, outDir))
            {
                _captureView.SetLatestReplay(_flightLog.GetLatest());
            }
        }

        private Rectangle ResolveEffectiveObsBounds()
        {
            int margin = _settingsView != null ? _settingsView.CurrentCloakMarginPx : (_config.Overlay.Cloak != null ? _config.Overlay.Cloak.MarginPx : DisplayInfoCloakConfig.DefaultMarginPx);
            return Overlay.ObsMaskExporter.ResolveEffectiveCloakBounds(_pipeline.VirtualContentBounds, _config.CaptureRegion, margin);
        }

        private void RefreshObsBoundsPreview()
        {
            if (_settingsView != null && !_settingsView.IsDisposed)
                _settingsView.UpdateObsBoundsPreview(ResolveEffectiveObsBounds());
        }

        private void OnCopyObsCoordsClick(object sender, EventArgs e)
        {
            Rectangle full = ResolveEffectiveObsBounds();
            bool topBanner = _settingsView != null && _settingsView.IsObsTopBannerSelected;
            Rectangle b = topBanner ? Overlay.ObsMaskExporter.ResolveTopBannerObsBounds(full, null, 0) : full;
            string clip = Overlay.ObsMaskExporter.FormatObsClipboardText(b, _lang);
            try { Clipboard.SetText(clip); } catch { }
            _settingsView.UpdateObsBoundsPreview(full);
            _settingsView.SetCloakActionStatus("\u2713 " + T("cloak_obs_copied") + " (" + Overlay.ObsMaskExporter.FormatObsCoordinates(b, _lang) + ")", ApsilPalette.OkColor(_colorblind));
        }

        private void OnExportObsMaskClick(object sender, EventArgs e)
        {
            Rectangle full = ResolveEffectiveObsBounds();
            bool topBanner = _settingsView != null && _settingsView.IsObsTopBannerSelected;
            Rectangle b = topBanner ? Overlay.ObsMaskExporter.ResolveTopBannerObsBounds(full, null, 0) : full;
            using (SaveFileDialog sfd = new SaveFileDialog
            {
                FileName = topBanner ? Overlay.ObsMaskExporter.SuggestTopBannerPngFileName(b) : Overlay.ObsMaskExporter.SuggestPngFileName(b),
                Filter = "PNG Image (*.png)|*.png",
                DefaultExt = "png",
                AddExtension = true
            })
            {
                string outDir = ConfigStore.ResolveOutputDirectory(_config.Output.OutputDir, _configPath);
                if (Directory.Exists(outDir)) sfd.InitialDirectory = outDir;
                if (sfd.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Overlay.ObsMaskExporter.ExportOpaqueMaskPng(b, sfd.FileName, _colorblind);
                    _settingsView.SetCloakActionStatus("\u2713 " + T("cloak_obs_png_saved") + Path.GetFileName(sfd.FileName), ApsilPalette.OkColor(_colorblind));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, SecretRedactor.SafeErrorMessage(ex), T("cloak_obs_export_png"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void ShowAboutDialog() { MessageBox.Show(this, T("dlg_about_msg"), T("dlg_about_title"), MessageBoxButtons.OK, MessageBoxIcon.Information); }

        private void EditLocalCallsign()
        {
            if (_pipeline.IsRunning) return;
            using (Form dlg = new Form { Text = T("dlg_callsign_title"), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, AutoScaleMode = AutoScaleMode.None, ClientSize = UiScale.S(this, 420, 132), BackColor = ApsilPalette.BgCanvas, ForeColor = ApsilPalette.TextPrimary, Font = _fonts.Body })
            {
                string curAlias = (_config.Output != null && !string.IsNullOrWhiteSpace(_config.Output.LocalPlayerAlias))
                    ? OutputConfig.SanitizePlayerAlias(_config.Output.LocalPlayerAlias)
                    : OutputConfig.GenerateTacticalCallsign();
                TextBox tb = new TextBox { Location = new Point(UiScale.S(this, 14), UiScale.S(this, 52)), Size = UiScale.S(this, 352, 24), MaxLength = 32, BackColor = ApsilPalette.InputBg, ForeColor = ApsilPalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Text = curAlias };
                DarkButton regen = new DarkButton { Text = "\u21BB", Location = new Point(UiScale.S(this, 372), UiScale.S(this, 51)), Size = UiScale.S(this, 34, 26), Variant = DarkButtonVariant.Secondary, ColorblindMode = _colorblind };
                regen.Click += delegate { tb.Text = OutputConfig.GenerateTacticalCallsign(); };
                ToolTip tip = new ToolTip(); tip.SetToolTip(regen, T("btn_regen_alias_tip"));
                int btnY = UiScale.S(this, 90);
                DarkButton ok = new DarkButton { Text = _lang == "fr" ? "Enregistrer" : "Save", Location = new Point(UiScale.S(this, 212), btnY), Size = UiScale.S(this, 96, 28), Variant = DarkButtonVariant.Primary, ColorblindMode = _colorblind };
                ok.Click += delegate { if (string.IsNullOrWhiteSpace(tb.Text)) { tb.Text = OutputConfig.GenerateTacticalCallsign(); } dlg.DialogResult = DialogResult.OK; dlg.Close(); };
                DarkButton c = new DarkButton { Text = T("dlg_share_cancel"), Location = new Point(UiScale.S(this, 316), btnY), Size = UiScale.S(this, 90, 28), Variant = DarkButtonVariant.Ghost, DialogResult = DialogResult.Cancel, ColorblindMode = _colorblind };
                dlg.Controls.AddRange(new Control[] { new Label { Text = T("dlg_callsign_desc"), Location = new Point(UiScale.S(this, 14), UiScale.S(this, 12)), Size = UiScale.S(this, 392, 34), ForeColor = ApsilPalette.TextSecondary, Font = _fonts.BodySmall }, tb, regen, ok, c });
                dlg.AcceptButton = ok; dlg.CancelButton = c;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _config.Output.LocalPlayerAlias = OutputConfig.SanitizePlayerAlias(tb.Text);
                SaveConfigSilently();
                _captureView.ApplyConfig(_config);
                _settingsView.ApplyConfig(_config);
            }
        }

        private string PromptAlias()
        {
            bool offerClockSync = _config.ClockSync != null && !_config.ClockSync.EnableBackendTime && !_config.ClockSync.EnableSntp;
            int dlgH = offerClockSync ? 168 : 132;
            using (Form dlg = new Form { Text = T("dlg_share_title"), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, AutoScaleMode = AutoScaleMode.None, ClientSize = UiScale.S(this, 420, dlgH), BackColor = ApsilPalette.BgCanvas, ForeColor = ApsilPalette.TextPrimary, Font = _fonts.Body })
            {
                string defaultAlias = (_config.Output != null && !string.IsNullOrWhiteSpace(_config.Output.LocalPlayerAlias))
                    ? OutputConfig.SanitizePlayerAlias(_config.Output.LocalPlayerAlias)
                    : OutputConfig.GenerateTacticalCallsign();
                TextBox tb = new TextBox { Location = new Point(UiScale.S(this, 14), UiScale.S(this, 52)), Size = UiScale.S(this, 352, 24), MaxLength = 32, BackColor = ApsilPalette.InputBg, ForeColor = ApsilPalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Text = defaultAlias };
                DarkButton regen = new DarkButton { Text = "\u21BB", Location = new Point(UiScale.S(this, 372), UiScale.S(this, 51)), Size = UiScale.S(this, 34, 26), Variant = DarkButtonVariant.Secondary, ColorblindMode = _colorblind };
                regen.Click += delegate { tb.Text = OutputConfig.GenerateTacticalCallsign(); };
                ToolTip tip = new ToolTip(); tip.SetToolTip(regen, T("btn_regen_alias_tip"));
                CheckBox chkSync = null;
                if (offerClockSync)
                {
                    chkSync = new CheckBox { Text = T("dlg_share_clock_sync_optin"), Location = new Point(UiScale.S(this, 14), UiScale.S(this, 84)), Size = UiScale.S(this, 392, 34), ForeColor = ApsilPalette.TextSecondary, Font = _fonts.BodySmall, Checked = false };
                    dlg.Controls.Add(chkSync);
                }
                int btnY = UiScale.S(this, offerClockSync ? 126 : 90);
                DarkButton ok = new DarkButton { Text = T("dlg_share_ok"), Location = new Point(UiScale.S(this, 212), btnY), Size = UiScale.S(this, 96, 28), Variant = DarkButtonVariant.Primary, ColorblindMode = _colorblind };
                ok.Click += delegate
                {
                    if (string.IsNullOrWhiteSpace(tb.Text))
                    {
                        MessageBox.Show(dlg, _lang == "fr" ? "Veuillez saisir un alias d'affichage (ex. Echo-4F)." : "Please enter a display alias (e.g. Echo-4F).", T("dlg_share_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        tb.Focus();
                        return;
                    }
                    dlg.DialogResult = DialogResult.OK;
                    dlg.Close();
                };
                DarkButton c = new DarkButton { Text = T("dlg_share_cancel"), Location = new Point(UiScale.S(this, 316), btnY), Size = UiScale.S(this, 90, 28), Variant = DarkButtonVariant.Ghost, DialogResult = DialogResult.Cancel, ColorblindMode = _colorblind };
                dlg.Controls.AddRange(new Control[] { new Label { Text = T("dlg_share_alias_lbl"), Location = new Point(UiScale.S(this, 14), UiScale.S(this, 12)), Size = UiScale.S(this, 392, 34), ForeColor = ApsilPalette.TextSecondary, Font = _fonts.BodySmall }, tb, regen, ok, c });
                dlg.AcceptButton = ok; dlg.CancelButton = c;
                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                if (chkSync != null && chkSync.Checked)
                {
                    _config.ClockSync.EnableBackendTime = true;
                    SaveConfigSilently();
                    _settingsView.ApplyConfig(_config);
                }
                return OutputConfig.SanitizePlayerAlias(tb.Text);
            }
        }

        private void OnAccountClick(object s, EventArgs e) { using (var d = new AccountDialog(_config, SaveConfigSilently, _fonts, _lang, _colorblind)) d.ShowDialog(this); ApplyLocale(); }
        private void OnBrowseOutputClick(object s, EventArgs e) { using (var d = new FolderBrowserDialog { Description = T("dlg_folder_desc") }) if (d.ShowDialog(this) == DialogResult.OK) _settingsView.SetOutputDirectory(d.SelectedPath); }
        private void OnBrowseObsVideoClick(object s, EventArgs e) { using (var d = new FolderBrowserDialog { Description = T("obs_vid_folder_desc") }) if (d.ShowDialog(this) == DialogResult.OK) _settingsView.SetObsVideoFolder(d.SelectedPath); }
        private void OpenCapturesFolder()
        {
            string d = ConfigStore.ResolveOutputDirectory(_settingsView.OutputDirectory, _configPath);
            string err;
            if (!ProcessLauncher.TryOpenFolder(d, _lang, out err)) ReportLaunchFailure(err);
        }
        private void OpenViewer()
        {
            string cfgDir = Path.GetDirectoryName(Path.GetFullPath(ConfigStore.ResolveLocalSavePath(_configPath)));
            DirectoryInfo root = cfgDir != null ? Directory.GetParent(cfgDir) : null;
            string v = root != null ? Path.Combine(root.FullName, "viewer", "index.html") : string.Empty;
            string target = File.Exists(v) ? v : OnlineReplayUrl;
            string err;
            if (!ProcessLauncher.TryOpenShell(target, _lang, out err)) ReportLaunchFailure(err);
        }
        private void OnOpenProbeClick(object s, EventArgs e)
        {
            string d = !string.IsNullOrEmpty(_pipeline.LastDebugProbeDir) && Directory.Exists(_pipeline.LastDebugProbeDir) ? _pipeline.LastDebugProbeDir : ConfigStore.ResolveOutputDirectory(_config.Output.OutputDir, _configPath);
            string err;
            if (!ProcessLauncher.TryOpenFolder(d, _lang, out err)) ReportLaunchFailure(err);
        }
        private void ReportLaunchFailure(string err)
        {
            string title = _lang == "fr" ? "Ouverture impossible" : "Launch Error";
            MessageBox.Show(this, err ?? (_lang == "fr" ? "Erreur inconnue." : "Unknown error."), title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        private void ShowOverlayToast(string m) { BeginSafe(delegate { if (_overlayHost != null && !_overlayHost.IsDisposed) _overlayHost.ShowToast(m); }); }

        private Rectangle[] BuildMonitorBounds()
        {
            Screen[] sc = Screen.AllScreens;
            Rectangle[] r = sc.Length == 0 ? new Rectangle[] { Screen.FromControl(this).Bounds } : new Rectangle[sc.Length];
            for (int i = 0; i < sc.Length; i++) r[i] = sc[i].Bounds;
            Rectangle gameBounds; bool hasGame = WgcWindowCaptureSource.TryGetGameWindowBounds(out gameBounds);
            return WgcWindowCaptureSource.PrioritizeMonitorsForGameWindow(r, gameBounds, hasGame);
        }

        private void VerifyAccessAsync()
        {
            if (!_requiresAuthGate || _authCheckInFlight) return; _authCheckInFlight = true; _btnAuthRetry.Enabled = false;
            ClientConfig snap = _config.Clone(); string sp = ConfigStore.ResolveLocalSavePath(_configPath);
            ThreadPool.QueueUserWorkItem(delegate
            {
                ExtensionAccessStatus st;
                try { st = ExtensionHost.VerifyAccess(_extensions, snap, delegate { try { ConfigStore.Save(sp, snap); } catch { } }); }
                catch (Exception ex) { st = new ExtensionAccessStatus { Authorized = false, Message = SecretRedactor.SafeErrorMessage(ex) }; }
                BeginSafe(delegate
                {
                    _authCheckInFlight = false; _btnAuthRetry.Enabled = true;
                    if (snap.Account != null && _config.Account != null) { _config.Account.RefreshToken = snap.Account.RefreshToken; _config.Account.DeviceId = snap.Account.DeviceId; _config.Account.DisplayName = snap.Account.DisplayName; }
                    _authorized = st != null && st.Authorized; _authRole = st != null ? (st.Role ?? string.Empty) : string.Empty; _authMessage = st != null ? (st.Message ?? string.Empty) : T("lab_lock_desc");
                    _tray.SetAuthorized(_authorized); _hotkeys.Register(Handle, _config.Hotkeys, _authorized, _allowAdvancedCapture);
                    _settingsView.SetHotkeyConflicts(_hotkeys.Conflicts);
                    if (!_authorized && _pipeline.IsRunning) _pipeline.Stop(true);
                    UpdateAuthUi();
                });
            });
        }

        private void UpdateAuthUi() { _authLockBanner.Visible = _requiresAuthGate && !_authorized; _contentHost.Enabled = _authorized; for (int i = 0; i < _extNavButtons.Count; i++) _extNavButtons[i].Value.Enabled = _authorized; UpdateCertBadge(); ApplyLocale(); }
    }
}

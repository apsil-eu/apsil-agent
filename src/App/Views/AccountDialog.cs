using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Views
{
    public sealed class AccountDialog : Form
    {
        private readonly ClientConfig _config;
        private readonly Action _persistConfig;
        private readonly string _lang;
        private readonly bool _colorblind;
        private readonly string _apiBaseUrl;
        private readonly Font _codeFont;
        private readonly System.Windows.Forms.Timer _pollTimer;

        private Label _lblStatus, _lblUserCode, _lblPollState;
        private DarkButton _btnCopyCode, _btnConnect, _btnOpenPortal, _btnVerify, _btnUnlink;
        private string _activeDeviceCode, _activeUserCode, _activeVerifyUrl;
        private DateTime _expiresUtc = DateTime.MinValue;
        private int _pollIntervalSec = 5;
        private bool _busy, _dialogClosed;

        public AccountDialog(ClientConfig config, Action persistConfig, ApsilFonts fonts, string lang, bool colorblind)
        {
            _config = config ?? new ClientConfig();
            if (_config.Account == null) _config.Account = new AccountConfig();
            _persistConfig = persistConfig;
            _lang = UiStrings.NormalizeLang(lang);
            _colorblind = colorblind;
            _apiBaseUrl = string.IsNullOrWhiteSpace(_config.Account.ApiBaseUrl) ? DeviceFlowAuthClient.DefaultApiBaseUrl : _config.Account.ApiBaseUrl;
            _codeFont = fonts != null ? fonts.CreateMono(21f, true) : new Font("Consolas", 21f, FontStyle.Bold);
            _pollTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            _pollTimer.Tick += OnPollTick;
            BuildUi(fonts);
            RefreshStatusLabel();
        }

        private string T(string key) { return UiStrings.Get(_lang, key); }

        private void BuildUi(ApsilFonts fonts)
        {
            Text = T("dlg_acc_title");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = UiScale.S(this, 510, 342);
            BackColor = ApsilPalette.BgCanvas;
            ForeColor = ApsilPalette.TextPrimary;
            Font = fonts != null ? fonts.Body : SystemFonts.MessageBoxFont;

            Controls.Add(new Label { Location = new Point(UiScale.S(this, 16), UiScale.S(this, 14)), Size = UiScale.S(this, 478, 38), ForeColor = ApsilPalette.TextSecondary, Font = fonts != null ? fonts.BodySmall : Font, Text = T("dlg_acc_header") });
            _lblStatus = new Label { Location = new Point(UiScale.S(this, 16), UiScale.S(this, 56)), Size = UiScale.S(this, 478, 40), ForeColor = ApsilPalette.TextPrimary, Font = fonts != null ? fonts.BodyBold : Font };
            Controls.Add(_lblStatus);

            DarkCardPanel codeCard = new DarkCardPanel { Location = new Point(UiScale.S(this, 16), UiScale.S(this, 102)), Size = UiScale.S(this, 478, 92), CardBackColor = ApsilPalette.Surface1, BorderColor = ApsilPalette.Border, AccentBarColor = ApsilPalette.AccentColor(_colorblind), CardPadding = UiScale.S(this, 10) };
            codeCard.Controls.Add(new Label { Location = new Point(UiScale.S(this, 12), UiScale.S(this, 8)), Size = UiScale.S(this, 452, 18), ForeColor = ApsilPalette.TextSecondary, Font = fonts != null ? fonts.BodySmall : Font, Text = T("dlg_acc_code_hint") });
            _lblUserCode = new Label { Location = new Point(UiScale.S(this, 12), UiScale.S(this, 30)), Size = UiScale.S(this, 300, 48), ForeColor = ApsilPalette.AccentBrightColor(_colorblind), Font = _codeFont, TextAlign = ContentAlignment.MiddleLeft, Text = "---- ----" };
            _btnCopyCode = MakeBtn(T("dlg_acc_copy"), 324, 37, 138, 34, DarkButtonVariant.Secondary, fonts);
            _btnCopyCode.Enabled = false;
            _btnCopyCode.Click += OnCopyCodeClick;
            codeCard.Controls.Add(_lblUserCode);
            codeCard.Controls.Add(_btnCopyCode);
            Controls.Add(codeCard);

            _lblPollState = new Label { Location = new Point(UiScale.S(this, 16), UiScale.S(this, 202)), Size = UiScale.S(this, 478, 34), ForeColor = ApsilPalette.TextSecondary, Font = fonts != null ? fonts.MonoSmall : Font, Text = "Endpoint: " + _apiBaseUrl };
            Controls.Add(_lblPollState);

            _btnConnect = MakeBtn(T("dlg_acc_connect"), 16, 244, 154, 34, DarkButtonVariant.Primary, fonts);
            _btnConnect.Click += OnConnectClick;
            _btnOpenPortal = MakeBtn(T("dlg_acc_open_portal"), 176, 244, 158, 34, DarkButtonVariant.Secondary, fonts);
            _btnOpenPortal.Enabled = false;
            _btnOpenPortal.Click += OnOpenPortalClick;
            _btnVerify = MakeBtn(T("dlg_acc_verify"), 340, 244, 154, 34, DarkButtonVariant.Secondary, fonts);
            _btnVerify.Click += OnVerifyClick;
            _btnUnlink = MakeBtn(T("dlg_acc_unlink"), 16, 294, 132, 30, DarkButtonVariant.Danger, fonts);
            _btnUnlink.Click += OnUnlinkClick;
            DarkButton btnClose = MakeBtn(T("dlg_acc_close"), 398, 294, 96, 30, DarkButtonVariant.Ghost, fonts);
            btnClose.DialogResult = DialogResult.OK;
            Controls.AddRange(new Control[] { _btnConnect, _btnOpenPortal, _btnVerify, _btnUnlink, btnClose });
            CancelButton = btnClose;
        }

        private DarkButton MakeBtn(string text, int x, int y, int w, int h, DarkButtonVariant v, ApsilFonts f)
        {
            return new DarkButton { Text = text, Location = new Point(UiScale.S(this, x), UiScale.S(this, y)), Size = UiScale.S(this, w, h), Variant = v, ColorblindMode = _colorblind, Font = f != null ? f.Button : Font };
        }

        private void Persist() { if (_persistConfig != null) _persistConfig(); }
        private void StopPolling() { _pollTimer.Stop(); _activeDeviceCode = null; }

        private void SafeUi(Action a)
        {
            if (_dialogClosed || IsDisposed || Disposing || !IsHandleCreated) return;
            try { BeginInvoke((MethodInvoker)delegate { if (!_dialogClosed && !IsDisposed) a(); }); } catch { }
        }

        private void RefreshStatusLabel()
        {
            bool linked = _config.Account != null && !string.IsNullOrEmpty(_config.Account.RefreshToken);
            if (linked)
            {
                string name = string.IsNullOrEmpty(_config.Account.DisplayName) ? "Pilot" : _config.Account.DisplayName;
                string dev = string.IsNullOrEmpty(_config.Account.DeviceId) ? "-" : _config.Account.DeviceId;
                _lblStatus.Text = T("dlg_acc_linked") + name + "\nDevice ID: " + dev;
                _lblStatus.ForeColor = ApsilPalette.OkColor(_colorblind);
            }
            else
            {
                _lblStatus.Text = T("dlg_acc_not_linked");
                _lblStatus.ForeColor = ApsilPalette.TextPrimary;
            }
            _btnVerify.Enabled = linked && !_busy;
            _btnUnlink.Enabled = linked && !_busy;
        }

        private void OnPollTick(object sender, EventArgs e)
        {
            if (_dialogClosed || _busy || string.IsNullOrEmpty(_activeDeviceCode)) return;
            if (DateTime.UtcNow >= _expiresUtc) { StopPolling(); _btnConnect.Enabled = true; _lblPollState.Text = _lang == "fr" ? "Code expiré." : "Code expired."; return; }
            _busy = true;
            string code = _activeDeviceCode;
            ThreadPool.QueueUserWorkItem(delegate
            {
                DeviceTokenResult tok = DeviceFlowAuthClient.PollDeviceTokenOnce(_apiBaseUrl, code, 5000);
                SafeUi(delegate
                {
                    _busy = false;
                    if (tok.Success)
                    {
                        StopPolling();
                        _config.Account.ApiBaseUrl = _apiBaseUrl;
                        _config.Account.RefreshToken = tok.RefreshToken;
                        _config.Account.DeviceId = tok.DeviceId ?? string.Empty;
                        _config.Account.DisplayName = tok.DisplayName ?? string.Empty;
                        Persist();
                        _btnConnect.Enabled = true;
                        _lblPollState.Text = _lang == "fr" ? "Appairage réussi (DPAPI)." : "Paired OK (DPAPI).";
                        RefreshStatusLabel();
                    }
                    else if (tok.SlowDown)
                    {
                        _pollIntervalSec = Math.Min(30, _pollIntervalSec + 5);
                        _pollTimer.Interval = _pollIntervalSec * 1000;
                        _lblPollState.Text = "Waiting (" + _pollIntervalSec.ToString(CultureInfo.InvariantCulture) + "s)...";
                    }
                    else if (tok.Pending)
                    {
                        int rem = Math.Max(0, (int)(_expiresUtc - DateTime.UtcNow).TotalSeconds);
                        _lblPollState.Text = "Waiting on portal.apsil.eu (" + rem.ToString(CultureInfo.InvariantCulture) + "s)...";
                    }
                    else { StopPolling(); _btnConnect.Enabled = true; _lblPollState.Text = SecretRedactor.Redact(tok.ErrorDescription ?? tok.Error ?? "error"); }
                });
            });
        }

        private void OnCopyCodeClick(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(_activeUserCode)) return;
            try { Clipboard.SetText(_activeUserCode); _lblPollState.Text = (_lang == "fr" ? "Copié : " : "Copied: ") + _activeUserCode; }
            catch (Exception ex) { _lblPollState.Text = SecretRedactor.SafeErrorMessage(ex); }
        }

        private void OnOpenPortalClick(object sender, EventArgs e)
        {
            string target = !string.IsNullOrEmpty(_activeVerifyUrl) ? _activeVerifyUrl : (DeviceFlowAuthClient.DefaultPortalBaseUrl + "/");
            if (!DeviceFlowAuthClient.IsSafePortalUrl(target)) return;
            string err;
            if (!ProcessLauncher.TryOpenShell(target, _lang, out err))
            {
                _lblPollState.Text = err;
            }
        }

        private void OnConnectClick(object sender, EventArgs e)
        {
            if (_busy) return;
            StopPolling(); _busy = true;
            _btnConnect.Enabled = false; _btnCopyCode.Enabled = false; _btnOpenPortal.Enabled = false;
            _lblPollState.Text = _lang == "fr" ? "Demande du code..." : "Requesting code...";
            ThreadPool.QueueUserWorkItem(delegate
            {
                DeviceCodeStartResult start = DeviceFlowAuthClient.StartDeviceAuthorization(_apiBaseUrl, 5000);
                SafeUi(delegate
                {
                    _busy = false;
                    if (!start.Success) { _btnConnect.Enabled = true; _lblPollState.Text = SecretRedactor.Redact(start.ErrorDescription ?? start.Error ?? "error"); return; }
                    _activeDeviceCode = start.DeviceCode; _activeUserCode = start.UserCode;
                    string url = start.VerificationUriComplete;
                    _activeVerifyUrl = DeviceFlowAuthClient.IsSafePortalUrl(url) ? url : (DeviceFlowAuthClient.DefaultPortalBaseUrl + "/?user_code=" + Uri.EscapeDataString(_activeUserCode));
                    _pollIntervalSec = Math.Max(1, start.IntervalSeconds);
                    _expiresUtc = DateTime.UtcNow.AddSeconds(start.ExpiresIn);
                    _lblUserCode.Text = _activeUserCode; _btnCopyCode.Enabled = true; _btnOpenPortal.Enabled = true;
                    _pollTimer.Interval = _pollIntervalSec * 1000; _pollTimer.Start();
                });
            });
        }

        private void OnVerifyClick(object sender, EventArgs e)
        {
            if (_busy || _config.Account == null || string.IsNullOrEmpty(_config.Account.RefreshToken)) return;
            _busy = true; _btnVerify.Enabled = false; _btnUnlink.Enabled = false;
            string refresh = _config.Account.RefreshToken;
            ThreadPool.QueueUserWorkItem(delegate
            {
                DeviceTokenResult rot = DeviceFlowAuthClient.RefreshAccessToken(_apiBaseUrl, refresh, 5000);
                AccountIdentityResult id = rot.Success ? DeviceFlowAuthClient.GetIdentity(_apiBaseUrl, rot.AccessToken, 5000) : null;
                SafeUi(delegate
                {
                    _busy = false;
                    if (rot.Success)
                    {
                        _config.Account.RefreshToken = rot.RefreshToken;
                        if (!string.IsNullOrEmpty(rot.DeviceId)) _config.Account.DeviceId = rot.DeviceId;
                        if (!string.IsNullOrEmpty(rot.DisplayName)) _config.Account.DisplayName = rot.DisplayName;
                        if (id != null && id.Revoked) { ClearLocalAccount(); _lblPollState.Text = "Revoked on portal."; }
                        else if (id != null && id.Success)
                        {
                            if (!string.IsNullOrEmpty(id.DeviceId)) _config.Account.DeviceId = id.DeviceId;
                            if (!string.IsNullOrEmpty(id.DisplayName)) _config.Account.DisplayName = id.DisplayName;
                            Persist();
                            _lblPollState.Text = "OK: " + _config.Account.DisplayName + (string.IsNullOrEmpty(id.Role) ? "" : (" [" + id.Role + "]"));
                        }
                        else { Persist(); _lblPollState.Text = "Rotated, /me failed."; }
                    }
                    else if (rot.InvalidGrant) { ClearLocalAccount(); _lblPollState.Text = "Session expired/revoked."; }
                    else { _lblPollState.Text = SecretRedactor.Redact(rot.ErrorDescription ?? rot.Error ?? "network_error"); }
                    RefreshStatusLabel();
                });
            });
        }

        private void ClearLocalAccount()
        {
            _config.Account.RefreshToken = string.Empty;
            _config.Account.DeviceId = string.Empty;
            _config.Account.DisplayName = string.Empty;
            if (_config.Grpc != null) _config.Grpc.RefreshToken = string.Empty;
            Persist();
        }

        private void OnUnlinkClick(object sender, EventArgs e)
        {
            StopPolling(); ClearLocalAccount();
            _lblUserCode.Text = "---- ----";
            _lblPollState.Text = _lang == "fr" ? "Dissocié localement." : "Unlinked locally.";
            RefreshStatusLabel();
        }

        protected override void OnFormClosing(FormClosingEventArgs e) { _dialogClosed = true; StopPolling(); base.OnFormClosing(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _dialogClosed = true; _pollTimer.Stop(); _pollTimer.Dispose(); _codeFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}

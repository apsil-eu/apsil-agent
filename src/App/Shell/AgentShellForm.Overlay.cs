using System;
using System.Drawing;
using System.Windows.Forms;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.App.SoloHud;
using Apsil.Agent.Common;

namespace Apsil.Agent.App.Shell
{
    public sealed partial class AgentShellForm
    {
        private LayeredOverlayHost _soloSecondaryHost;
        private SoloHudLayer _soloSecondaryLayer;
        private Action _extToggleOverlayHotkey;
        private Action _extQuickPingHotkey;

        private void InitOverlayHost()
        {
            _overlayHost = new LayeredOverlayHost(_config);
            WireHostLiveProviders(_overlayHost);
            _overlayHost.RegisterLayer(new OcrBracketsLayer(_fonts.MonoBold));
            _cloakLayer = new DisplayInfoCloakLayer(_config.Overlay.Cloak, _fonts.MonoBold);
            _overlayHost.RegisterLayer(_cloakLayer);
            _overlayHost.RegisterLayer(new StatusPillLayer(_fonts.MonoBold));
            _soloHudLayer = new SoloHudLayer(_soloHudConfig, _fonts.MonoBold) { ColorblindMode = _colorblind, Language = _lang, AllowPreviewOnUnlock = false };
            _soloHudLayer.LayoutCommitted += OnSoloHudLayoutCommitted;
            _overlayHost.RegisterLayer(_soloHudLayer);
            AgentOverlayContext extCtx = new AgentOverlayContext
            {
                Config = _config,
                ColorblindMode = _colorblind,
                Language = _lang,
                Zones = _overlayHost.Zones,
                MonoBoldFont = _fonts.MonoBold,
                SetOverlayUnlocked = delegate(bool unlocked) { BeginSafe(delegate { OnAdjustVisuallyChangedCore(unlocked, false); }); },
                SyncOverlayVisibility = delegate { BeginSafe(SyncOverlayVisibility); },
                RequestStartLocalCapture = delegate { BeginSafe(delegate { if (!_pipeline.IsRunning) ToggleRecording(false); }); },
                BindToggleOverlayHotkey = delegate(Action cb) { _extToggleOverlayHotkey = cb; },
                BindQuickPingHotkey = delegate(Action cb) { _extQuickPingHotkey = cb; }
            };
            IOverlayLayerProvider[] extLayers = ExtensionHost.CreateOverlayLayers(_extensions, extCtx);
            for (int i = 0; i < extLayers.Length; i++) _overlayHost.RegisterLayer(extLayers[i]);
            _overlayHost.RegionChanged += delegate(CaptureRegionConfig r) { _config.CaptureRegion = r.Clone(); _debugView.SetRegion(_config.CaptureRegion); SaveConfigSilently(); };
            _overlayHost.HudPositionChanged += delegate(int x, int y) { _config.Overlay.HudX = x; _config.Overlay.HudY = y; SaveConfigSilently(); };
            _overlayHost.HudMonitorChanged += delegate(string mon) { _config.Overlay.HudMonitor = mon ?? string.Empty; SaveConfigSilently(); };
            _overlayHost.UnlockCancelled += delegate { BeginSafe(delegate { OnAdjustVisuallyChangedCore(false, false); }); };
        }

        private void WireHostLiveProviders(LayeredOverlayHost host)
        {
            host.LiveSnapshotProvider = delegate { return _pipeline.CurrentSnapshot; };
            host.VirtualOcrBoundsProvider = delegate { return _pipeline.VirtualContentBounds; };
            host.OnLiveFrameTick = EvaluateAudioAlertsFromSnapshot;
        }

        private void OnSoloHudLayoutCommitted(SoloHudConfig lc)
        {
            BeginSafe(delegate
            {
                _soloHudConfig = lc.Clone();
                _soloHudLayer?.ApplyConfig(_soloHudConfig);
                _soloSecondaryLayer?.ApplyConfig(_soloHudConfig);
                if (_soloHudView != null && !_soloHudView.IsDisposed) _soloHudView.SyncLayoutFromLayer(lc);
                SyncSecondarySoloHost();
                SyncOverlayVisibility();
            });
        }

        private void EvaluateAudioAlertsFromSnapshot(PipelineSnapshot snap)
        {
            if (snap == null || !snap.IsRunning || snap.LatestFrame == null || _audioAlerts == null || !_audioAlerts.Config.Enabled) return;
            SoloHudLayer activeSolo = (_soloSecondaryLayer != null && _soloSecondaryHost != null && _soloSecondaryHost.Visible) ? _soloSecondaryLayer : _soloHudLayer;
            SoloHudLiveState live = activeSolo != null ? activeSolo.TickLiveTrackers(snap.LatestFrame, snap.VitalsProbe) : null;
            bool terrain = activeSolo != null && activeSolo.LastTerrainAlert;
            bool gTol = live?.GTol != null && live.GTol.AudioAlertTriggered;
            bool fpsExh = live?.FpsEva != null && live.FpsEva.EffortAudioAlert;
            bool noHelmet = live?.FpsEva != null && live.FpsEva.NoHelmetO2Alert;
            int bdlAudio = live?.FpsEva != null ? live.FpsEva.BdlAudioLevel : 0;
            _audioAlerts.EvaluateFrame(snap.LatestFrame, terrain, gTol, fpsExh, noHelmet, bdlAudio, Environment.TickCount64);
        }

        private void ToggleSoloHudViaHotkey()
        {
            _soloHudConfig.Enabled = !_soloHudConfig.Enabled;
            try { SoloHudConfig.Save(SoloHudConfig.DefaultPath, _soloHudConfig); } catch { }
            _soloHudLayer?.ApplyConfig(_soloHudConfig);
            _soloSecondaryLayer?.ApplyConfig(_soloHudConfig);
            if (_soloHudView != null && !_soloHudView.IsDisposed) _soloHudView.ApplyExternalConfig(_soloHudConfig);
            ShowOverlayToast(_soloHudConfig.Enabled ? "SOLO HUD ON" : "SOLO HUD OFF");
            SyncOverlayVisibility();
        }

        private bool ShouldUseSecondarySoloMonitor(out string targetDevice)
        {
            targetDevice = string.Empty;
            string mon = _soloHudConfig != null ? (_soloHudConfig.AnchorMonitor ?? string.Empty).Trim() : string.Empty;
            if (string.IsNullOrEmpty(mon) || _overlayHost == null || _overlayHost.IsDisposed) return false;
            Screen[] all = Screen.AllScreens;
            bool exists = false;
            Rectangle targetBounds = Rectangle.Empty;
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].DeviceName, mon, StringComparison.OrdinalIgnoreCase))
                { exists = true; targetBounds = all[i].Bounds; break; }
            }
            if (!exists || targetBounds == _overlayHost.HostBounds) return false;
            targetDevice = mon;
            return true;
        }

        private void SyncSecondarySoloHost()
        {
            if (!ShouldUseSecondarySoloMonitor(out string targetMon))
            {
                if (_soloSecondaryHost != null && !_soloSecondaryHost.IsDisposed)
                {
                    _soloSecondaryHost.Hide();
                    _soloSecondaryHost.Close();
                    _soloSecondaryHost.Dispose();
                    _soloSecondaryHost = null;
                    _soloSecondaryLayer = null;
                }
                if (_soloHudLayer != null && _overlayHost != null && !_overlayHost.IsDisposed && !ContainsLayer(_overlayHost.Layers, _soloHudLayer))
                    _overlayHost.RegisterLayer(_soloHudLayer);
                return;
            }

            if (_soloSecondaryHost == null || _soloSecondaryHost.IsDisposed)
            {
                _soloSecondaryHost = new LayeredOverlayHost(_config)
                {
                    OnlyLayerId = OverlayZoneRegistry.ZoneContextualHud,
                    OverrideTargetMonitor = targetMon,
                    SoloUnlockModeOnly = true
                };
                WireHostLiveProviders(_soloSecondaryHost);
                _soloSecondaryLayer = new SoloHudLayer(_soloHudConfig, _fonts.MonoBold) { ColorblindMode = _colorblind, Language = _lang };
                _soloSecondaryLayer.LayoutCommitted += OnSoloHudLayoutCommitted;
                _soloSecondaryHost.RegisterLayer(_soloSecondaryLayer);
                _soloSecondaryHost.UnlockCancelled += delegate { BeginSafe(delegate { OnAdjustVisuallyChangedCore(false, false); }); };
            }
            else
            {
                _soloSecondaryHost.OverrideTargetMonitor = targetMon;
                _soloSecondaryHost.UpdateOverlayConfig(_config.Overlay);
                _soloSecondaryHost.UpdateUiPreferences(_colorblind, _lang);
                _soloSecondaryLayer?.ApplyConfig(_soloHudConfig);
            }
            if (_overlayHost != null && !_overlayHost.IsDisposed)
                _overlayHost.UnregisterLayer(OverlayZoneRegistry.ZoneContextualHud);
        }

        private void OnAdjustVisuallyChangedCore(bool adj, bool allowSoloHudPreview)
        {
            _config.Overlay.ClickThrough = !adj;
            if (adj && !allowSoloHudPreview) _config.Overlay.Enabled = true;
            _captureView.SetMoveOverlay(adj);
            _debugView.SetAdjustVisual(adj);
            if (_soloHudLayer != null)
            {
                _soloHudLayer.AllowPreviewOnUnlock = adj && allowSoloHudPreview;
                _soloHudLayer.LayoutUnlocked = adj;
            }
            if (_soloSecondaryLayer != null)
            {
                _soloSecondaryLayer.AllowPreviewOnUnlock = adj && allowSoloHudPreview;
                _soloSecondaryLayer.LayoutUnlocked = adj;
            }
            if (_soloHudView != null && !_soloHudView.IsDisposed) _soloHudView.SetMoveHud(adj);
            if (_overlayHost != null && !_overlayHost.IsDisposed)
            {
                _overlayHost.SoloUnlockModeOnly = adj && allowSoloHudPreview;
                _overlayHost.UpdateOverlayConfig(_config.Overlay);
                _overlayHost.SetClickThrough(!adj);
            }
            if (_soloSecondaryHost != null && !_soloSecondaryHost.IsDisposed)
            {
                _soloSecondaryHost.UpdateOverlayConfig(_config.Overlay);
                _soloSecondaryHost.SetClickThrough(!adj);
            }
            SyncOverlayVisibility();
        }

        private void UpdateOverlayRegion()
        {
            if (_cloakLayer != null) _cloakLayer.ApplyConfig(_config.Overlay.Cloak);
            if (_overlayHost != null && !_overlayHost.IsDisposed) { _overlayHost.UpdateRegion(_config.CaptureRegion); _overlayHost.UpdateOverlayConfig(_config.Overlay); }
            SyncSecondarySoloHost();
            _pipeline.UpdateActiveCaptureRegion(_config.CaptureRegion);
            RefreshObsBoundsPreview();
        }

        private void SyncOverlayVisibility()
        {
            SyncSecondarySoloHost();
            if (_soloHudView != null && !_soloHudView.IsDisposed)
                _soloHudView.SetMasterOverlayEnabled(_config.Overlay.Enabled);
            if (_overlayHost != null && !_overlayHost.IsDisposed)
            {
                bool anyExtVisible = false;
                for (int i = 0; i < _overlayHost.Layers.Count; i++)
                {
                    IOverlayLayerProvider l = _overlayHost.Layers[i];
                    if (l != null && l.IsVisible && string.Equals(l.LayerId, OverlayZoneRegistry.ZoneTacticalOverlay, StringComparison.OrdinalIgnoreCase))
                    { anyExtVisible = true; break; }
                }
                bool show = _config.Overlay.Enabled || !_overlayHost.ClickThrough ||
                            (_soloSecondaryHost == null && _soloHudLayer != null && _soloHudLayer.IsVisible) ||
                            (_cloakLayer != null && _cloakLayer.IsVisible) ||
                            anyExtVisible;
                if (show && !_overlayHost.Visible) _overlayHost.Show();
                else if (!show && _overlayHost.Visible) _overlayHost.Hide();
            }
            if (_soloSecondaryHost != null && !_soloSecondaryHost.IsDisposed)
            {
                bool showSec = _soloSecondaryLayer != null && _soloSecondaryLayer.IsVisible;
                if (showSec && !_soloSecondaryHost.Visible) _soloSecondaryHost.Show();
                else if (!showSec && _soloSecondaryHost.Visible) _soloSecondaryHost.Hide();
            }
        }
        private static bool ContainsLayer(System.Collections.Generic.IReadOnlyList<IOverlayLayerProvider> layers, IOverlayLayerProvider target)
        {
            if (layers == null || target == null) return false;
            for (int i = 0; i < layers.Count; i++)
                if (ReferenceEquals(layers[i], target) || string.Equals(layers[i]?.LayerId, target.LayerId, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}

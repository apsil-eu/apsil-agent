using System;
using System.Collections.Generic;

namespace Apsil.Agent.Common
{
    public static partial class UiStrings
    {
        private static Dictionary<string, string> BuildEn()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal);
            d["app_title"] = "Apsil Agent " + AppInfo.TagVersion;
            d["app_title_lab"] = "Apsil Agent Lab " + AppInfo.TagVersion;
            d["app_subtitle"] = "Passive local recorder · Read-only gRPC";
            d["app_subtitle_lab"] = "Authenticated Lab mode · Internal access";
            d["btn_account"] = "Account...";
            d["btn_account_linked"] = "Account \u2713";
            d["btn_about"] = "About";
            d["btn_debug_toggle"] = "Advanced / Debug (Ctrl+Shift+D)";
            d["btn_cb_toggle"] = "Colorblind";
            d["btn_user_cfg"] = "USER.cfg Help";

            // Onboarding & Health strip
            d["pill_ocr"] = "1. OCR";
            d["pill_grpc"] = "2. gRPC RO";
            d["pill_rec"] = "3. Capture";
            d["pill_not_ready"] = "Setup needed";
            d["pill_ready"] = "Ready";
            d["pill_connected"] = "Connected";
            d["pill_disconnected"] = "Offline";
            d["pill_recording"] = "REC";
            d["pill_buffering"] = "RAM";
            d["pill_idle"] = "Idle";

            // Lab lock banner
            d["lab_lock_title"] = "Lab access locked";
            d["lab_lock_desc"] = "This internal build requires an Apsil account with role 'tester' or 'admin'.";
            d["lab_lock_checking"] = "Verifying Lab authorization with api.apsil.eu...";
            d["lab_btn_connect"] = "Link Account";
            d["lab_btn_retry"] = "Retry";
            d["lab_badge_ok"] = "Lab authorized";

            // Quick Setup card
            d["card_setup"] = "Quick Setup";
            d["lbl_zone_hint"] = "Step 1: enable r_DisplayInfo = 3 in Star Citizen. The OCR capture region auto-adapts and auto-resizes.";
            d["btn_autodetect"] = "Auto-Detect OCR";
            d["btn_adjust_visual"] = "Adjust Visually";
            d["chk_auto_manage_region"] = "Auto-adaptive OCR region (resolution / multi-monitor)";
            d["btn_enable_usercfg"] = "Enable r_DisplayInfo = 3";
            d["btn_choose_sc_dir"] = "Browse LIVE folder...";
            d["usercfg_ok"] = "USER.cfg ready (r_DisplayInfo = ";
            d["usercfg_low"] = "USER.cfg: r_DisplayInfo too low (";
            d["usercfg_missing_line"] = "USER.cfg found — r_DisplayInfo line missing";
            d["usercfg_missing_file"] = "LIVE folder found — USER.cfg not created yet";
            d["usercfg_missing_dir"] = "Star Citizen LIVE folder not found (browse or set manually)";
            d["usercfg_applied"] = "USER.cfg updated (r_DisplayInfo = 3, USER.cfg.bak backup created). Restart the game if already running.";
            d["lbl_setup_auto_note"] = "Top-right auto-envelope active: no manual calibration needed on 1080p / 1440p / 4K / ultrawide.";
            d["lbl_detect_scanning"] = "Scanning all screens for r_DisplayInfo...";
            d["lbl_detect_idle"] = "Multi-monitor & 4K supported.";
            d["warn_displayinfo_low"] = "r_DisplayInfo < 2? Run r_DisplayInfo 2 or 3 in game";
            d["warn_grpc_non_loopback"] = "Non-loopback gRPC host: unencrypted h2c stream. Reserve for a private dual-PC LAN.";
            d["lbl_grpc_hint"] = "Step 2 (strongly recommended): Options > Comms, FOIP & Head Tracking \u2192 enable \"Game Telemetry\" & \"Game Telemetry Debug Info\" (keep \"Actions\" disabled), then paste your passphrase.";
            d["lbl_grpc_optional_note"] = "Strongly recommended: without gRPC, OCR alone records positions but AC/Gunrush modes, shields, FPS vitals & combat events remain unavailable.";
            d["lbl_passphrase"] = "gRPC Passphrase:";
            d["chk_show"] = "Show";
            d["btn_test_grpc"] = "Test";
            d["lbl_test_idle"] = "Not tested";
            d["lbl_test_testing"] = "Testing...";
            d["badge_readonly"] = "READ-ONLY";
            d["lbl_dpapi_note"] = "Encrypted locally (Windows DPAPI CurrentUser), never sent or logged.";
            d["btn_save_cfg"] = "Save Config";
            d["lbl_saved"] = "Configuration saved";

            // Recording & Actions card
            d["card_rec"] = "Recording & Replays";
            d["btn_start"] = "Start Capture";
            d["btn_stop"] = "Stop Capture";
            d["chk_auto_record"] = "Auto-record when in-game (IN_GAME / OCR)";
            d["auto_record_started"] = "AUTO-REC STARTED";
            d["auto_record_stopped"] = "AUTO-REC STOPPED";
            d["auto_record_manual_paused"] = "Auto-Rec paused after manual stop";
            d["auto_rec_paused_overlay"] = "Auto-Rec is suspended while \"Move overlay\" is active.";
            d["btn_move_overlay"] = "Move overlay";
            d["btn_reset_overlay_pos"] = "Reset positions";
            d["chk_instant_replay"] = "Instant Replay (RAM)";
            d["lbl_sec"] = "s";
            d["btn_save_ir"] = "Save Replay";
            d["btn_bookmark"] = "Bookmark";
            d["chk_autosplit"] = "Auto-split on menu";
            d["chk_autobookmark"] = "Combat auto-bookmarks";
            d["lbl_output_dir"] = "Folder:";
            d["lbl_player_alias"] = "Local alias (replays):";
            d["btn_browse"] = "Browse...";
            d["btn_open_folder"] = "Open Folder";
            d["btn_open_viewer"] = "Open Viewer";
            d["chk_backend_time"] = "Apsil /time clock sync (opt-in)";
            d["settings_clock_sync_note"] = "Optional: aligns timestamps to compare multi-pilot replays.";
            d["chk_overlay_hud"] = "In-game overlay HUD";
            d["chk_ocr_alerts"] = "OCR quality alerts";
            d["chk_min_tray"] = "Minimize to tray";
            d["chk_min_on_rec"] = "Auto-minimize on record";
            d["btn_share_export"] = "Export share-safe replay (OCR only)...";
            d["btn_ext_panel"] = "Live Session...";

            // Debug / Advanced card
            d["card_debug"] = "Advanced & Diagnostics (Ctrl+Shift+D)";
            d["lbl_region_manual"] = "Raw region (VirtualScreen px)";
            d["btn_preset_tr"] = "Preset Top-Right";
            d["chk_guide_box"] = "Show OCR guide box";
            d["chk_detailed_hud"] = "Detailed HUD (Hz/ms)";
            d["lbl_host"] = "API Host:";
            d["lbl_port"] = "Port:";
            d["lbl_target_hz"] = "Target Hz:";
            d["lbl_workers"] = "Workers:";
            d["lbl_ocr_engine"] = "OCR Engine:";
            d["chk_jsonl"] = ".jsonl (debug)";
            d["chk_sntp"] = "Manual SNTP (opt-in)";
            d["lbl_hotkeys"] = "Global hotkeys (Backspace = None):";
            d["lbl_hk_rec"] = "Rec:";
            d["lbl_hk_ir"] = "Save IR:";
            d["lbl_hk_mark"] = "Mark:";
            d["hk_single_key_err"] = "Modifier required (Ctrl, Alt, or Shift) — Backspace = None.";
            d["hk_conflict_prefix"] = "Hotkey conflict: ";
            d["hk_win32_fail_fmt"] = "Failed to register: {0} (already in use by Windows or another app)";
            d["lbl_ocr_preview"] = "Raw OCR preview:";
            d["lbl_probe_title"] = "Campaign Debug Probe (Lab)";
            d["chk_probe"] = "Enable Debug Probe";
            d["lbl_probe_tag"] = "Tag:";
            d["lbl_probe_max"] = "Max:";
            d["btn_open_probe"] = "Open Probe";

            // Tray menu
            d["tray_show"] = "Show Panel";
            d["tray_open_short"] = "Open";
            d["tray_start"] = "Start";
            d["tray_stop"] = "Stop";
            d["tray_toggle_rec"] = "Start / Stop Capture";
            d["tray_save_ir"] = "Instant Replay";
            d["tray_bookmark"] = "Bookmark";
            d["tray_about"] = "About";
            d["tray_viewer"] = "Open Viewer";
            d["tray_folder"] = "Open Captures Folder";
            d["tray_exit"] = "Exit";

            // Centralized shell & view strings
            d["footer_ready"] = "SC · READY";
            d["nav_settings"] = "Settings";
            d["nav_solo_hud"] = "Solo HUD";
            d["capture_card_title"] = "CAPTURE CONTROL";
            d["capture_latest_title"] = "LATEST SESSION";
            d["capture_auto_rec"] = "Auto-record in game";
            d["capture_overlay_hud"] = "HUD Overlay";
            d["capture_min_tray"] = "Minimize to tray";
            d["capture_share_export"] = "Export OCR-only (.share.apreplay)";
            d["capture_ocr_only_badge"] = "OCR only · 0 gRPC / 0 ID";
            d["capture_latest_share"] = "Export OCR-only";
            d["capture_open_replays"] = "Logbook \u2192";
            d["capture_no_sessions"] = "No recorded sessions yet.";
            d["capture_busy_start"] = "STARTING...";
            d["capture_busy_stop"] = "STOPPING...";
            d["capture_busy_export"] = "EXPORTING...";
            d["viewer_drag_drop_hint"] = "Tip: drag-and-drop any .apreplay onto https://replay.apsil.eu/";
            d["preflight_action_req"] = "Action req.";
            d["settings_backend"] = "Backend:";
            d["settings_overlay_scale"] = "Overlay:";
            d["settings_ui_scale"] = "UI:";
            d["settings_instant_replay"] = "RAM Replay (s)";
            d["settings_min_on_rec"] = "Min on REC";
            d["settings_auto_region"] = "Auto OCR region";
            d["settings_backend_time"] = "Apsil /time";
            d["settings_sntp"] = "SNTP";
            d["settings_dpapi_badge"] = "Windows DPAPI CurrentUser";
            d["replays_sort_recent"] = "Recent";
            d["replays_sort_duration"] = "Duration";
            d["replays_sort_size"] = "Size";
            d["replays_count_fmt"] = "Showing {0} / {1} sessions";
            d["replays_count_disk_fmt"] = "{0} sessions · {1}";
            d["replays_count_filtered_disk_fmt"] = "{0} / {1} sessions · {2}";
            d["replays_selected_suffix"] = " · {0} sel.";
            d["replays_index_badge"] = "Local index flightlog.index.json (strictly outside .apreplay)";
            d["replays_empty_detail"] = "No replays indexed in captures folder.";
            d["replays_folder"] = "Folder";
            d["replays_refresh"] = "Refresh";
            d["replays_reveal"] = "Reveal";
            d["replays_delete"] = "Delete";
            d["replays_delete_selected_fmt"] = "Delete ({0})";
            d["replays_delete_title"] = "Delete replay";
            d["replays_delete_confirm"] = "Permanently delete this file?\n\n{0}";
            d["replays_delete_batch_confirm"] = "Permanently delete {0} files ({1})?";
            d["replays_search_tip"] = "Search by title, ship, location, note or file...";
            d["replays_drag_hint"] = "Tip: drag any session directly from the list onto https://replay.apsil.eu/";
            d["replays_edit_meta"] = "Edit";
            d["replays_edit_meta_tip"] = "Click to customize title and note (stored only in flightlog.index.json)";
            d["replays_fav_tip"] = "Toggle favorite";
            d["replays_drag_badge"] = "Drag-out \u2192 replay.apsil.eu";
            d["replays_title_lbl"] = "Title:";
            d["replays_note_lbl"] = "Note:";
            d["replays_note_placeholder"] = "Add a custom title or short note...";
            d["replays_all"] = "All";
            d["replays_race"] = "Race";
            d["replays_favs"] = "\u2605 Starred";
            d["replays_ev_all"] = "All";
            d["replays_ev_death"] = "Deaths";
            d["replays_ev_trans"] = "Milestones";
            d["replays_ships_lbl"] = "Ships: ";
            d["replays_deaths_lbl"] = "deaths";
            d["replays_laps_fmt"] = "{0} lap(s) · best {1}";
            d["cloak_card_title"] = "LOCAL PERF & DIAG OVERLAY";
            d["streamer_obs_card_title"] = "OBS STREAMER (OPAQUE MASK)";
            d["cloak_enable"] = "Enable local Perf & Diag overlay (Borderless)";
            d["cloak_mode_lbl"] = "Mode:";
            d["cloak_mode_compact"] = "Compact (Dark Cockpit)";
            d["cloak_mode_diag"] = "Diag (GPU/CPU/VRAM/SRV/30K)";
            d["cloak_margin_lbl"] = "Margin (px):";
            d["cloak_show_log"] = "Anomaly mini-log (Diag mode)";
            d["cloak_export_diag"] = "Export <session>.diag.jsonl (outside .apreplay)";
            d["cloak_obs_warn"] = "OBS Game Capture / Window Capture: the local overlay uses HideWindow (zero-hook) and stays INVISIBLE to OBS. Add the opaque PNG cover below to your OBS scene.";
            d["btn_formation_lap"] = "Formation Lap";
            d["replays_obs_videos_found"] = "videos found";
            d["replays_obs_detail_fmt"] = "OBS: {0} \u00B7 computed offset: {1:+#;-#;0} ms";
            d["replays_obs_detail_multi_fmt"] = "OBS: {0} clips ({1}, +{2}) \u00B7 offset: {3:+#;-#;0} ms";
            d["replays_session_reused_toast"] = "Opened existing session folder (no duplicate copy)";
            d["cloak_obs_copy"] = "Copy OBS coords";
            d["cloak_obs_copied"] = "OBS coords copied";
            d["cloak_obs_export_png"] = "Export OBS PNG mask";
            d["cloak_obs_png_saved"] = "OBS PNG mask saved: ";
            d["cloak_diag_unavailable"] = "Diag unavailable";
            d["cloak_diag_enable_hint"] = "Enable Game Telemetry Debug Info";
            d["cloak_no_anomalies"] = "0 anomalies";
            d["solo_cfg_title"] = "CONFIGURATION";
            d["solo_preview_title"] = "LIVE PREVIEW";
            d["solo_enable"] = "Enable Solo HUD (opt-in)";
            d["solo_preview"] = "Off-game Preview (synthetic data)";
            d["solo_move"] = "Move / resize HUD on screen";
            d["solo_move_tip"] = "Unlocks the overlay to drag the HUD, resize from the bottom-right corner, or zoom (Ctrl+Wheel).";
            d["solo_save"] = "Save";
            d["solo_saved_badge"] = "Saved";
            d["solo_reset_pos"] = "Reset pos/size";
            d["solo_audio_enable"] = "Avionics audio alerts (PCM, OFF by default)";
            d["solo_audio_test"] = "Test";
            d["solo_lbl_fmt"] = "Format";
            d["solo_lbl_preset"] = "Preset / Lens";
            d["solo_lbl_opacity"] = "Opacity";
            d["solo_lbl_scale"] = "Block scale";
            d["solo_lbl_aud_vol"] = "Audio vol";
            d["auto_rec_paused_toast"] = "AUTO-REC PAUSED (manual stop)";

            // Dialogs
            d["dlg_folder_desc"] = "Select output folder for .apreplay captures";
            d["dlg_usercfg_title"] = "USER.cfg Help — Star Citizen";
            d["dlg_usercfg_msg"] =
                "To enable r_DisplayInfo = 3 automatically when Star Citizen starts:\n\n" +
                "1. Open or create USER.cfg in:\n" +
                "   Roberts Space Industries\\StarCitizen\\LIVE\\USER.cfg\n\n" +
                "2. Add the line:\n" +
                "   r_DisplayInfo = 3\n\n" +
                "3. In Options > Graphics: Window Mode = Borderless.\n" +
                "4. In Options > Comms, FOIP & Head Tracking:\n" +
                "   - Game Telemetry: Enabled\n" +
                "   - Game Telemetry Debug Info: Enabled\n" +
                "   - Game Telemetry Actions: Disabled (read-only)\n\n" +
                "The line 'r_DisplayInfo = 3' has been copied to your clipboard.";
            d["dlg_about_title"] = "About — Apsil Agent " + AppInfo.TagVersion;
            d["dlg_about_msg"] =
                "Apsil Agent " + AppInfo.TagVersion + "\n" +
                "Copyright (c) 2026 skollatine & Apsil Contributors\n" +
                "Site: https://apsil.eu | Repo: https://github.com/apsil-eu/apsil-agent\n" +
                "Contact: contact@apsil.eu\n" +
                "License (code & OCR weights models/ocr_mini_cnn_*.bin): GNU AGPL-3.0 (see LICENSE — redistributable under AGPL-3.0; provided \"as is\", without warranty)\n" +
                "Gate G7 notice: zero Microsoft fonts redistributed; independent Windows.Media.Ocr fallback.\n" +
                "Chakra Petch & IBM Plex fonts: SIL Open Font License 1.1 (fonts/OFL.txt)\n" +
                "100% self-funded, free, ad-free, no donations.\n\n" +
                "Passive local modules (public-local): OcrShareExporter, SoloHud (disabled by default), PCM Audio (disabled by default), Local Perf & Diag Overlay (disabled by default).\n" +
                "Local catalog: flightlog.index.json (strictly outside .apreplay, zero mission/aUEC/CrimeStat).\n\n" +
                "EN: Apsil is an independent community tool, not affiliated with, endorsed, sponsored, or supported by Roberts Space Industries (RSI) or Cloud Imperium Games (CIG).\n" +
                "Zero admin rights, zero memory reading, zero DLL injection, strictly read-only gRPC.\n" +
                "Local secrets encrypted via Windows DPAPI (CurrentUser).\n\n" +
                "FR: Outil communautaire indépendant, gratuit et autofinancé (GNU AGPL-3.0, sans garantie, voir LICENSE), non affilié à RSI ni CIG.";

            // Share export dialog
            d["dlg_share_title"] = "Export share-safe replay (OCR only)";
            d["dlg_share_alias_lbl"] = "Free display alias written to exported file (never client_id or game handle):";
            d["dlg_share_clock_sync_optin"] = "Enable clock sync (/time) to align multi-pilot replays";
            d["dlg_share_ok"] = "Export";
            d["dlg_share_cancel"] = "Cancel";
            d["dlg_share_done"] = "OCR-only share export saved: ";
            d["err_grpc_host_rejected"] = "gRPC host rejected: only loopback, private LAN (RFC 1918 / ULA), Tailscale (100.64/10), or link-local addresses are allowed.";
            d["btn_regen_alias_tip"] = "Generate a new tactical callsign";
            d["capture_callsign_prefix"] = "Local callsign: ";
            d["dlg_callsign_title"] = "Local Pilot Callsign";
            d["dlg_callsign_desc"] = "Used in local replays and exports (zero RSI handle written to disk).";

            // Account dialog
            d["dlg_acc_title"] = "Apsil Account — Link PC (RFC 8628)";
            d["dlg_acc_header"] = "Optional PC pairing via OAuth 2.0 Device Flow (RFC 8628). Refresh tokens are stored encrypted with Windows DPAPI (CurrentUser), strictly isolated from local game gRPC credentials.";
            d["dlg_acc_code_hint"] = "Pairing code (enter at https://portal.apsil.eu/):";
            d["dlg_acc_copy"] = "Copy";
            d["dlg_acc_connect"] = "Connect this PC";
            d["dlg_acc_open_portal"] = "Open portal.apsil.eu";
            d["dlg_acc_verify"] = "Verify / Refresh";
            d["dlg_acc_unlink"] = "Unlink Local";
            d["dlg_acc_close"] = "Close";
            d["dlg_acc_not_linked"] = "Status: Not linked (local standalone mode)";
            d["dlg_acc_linked"] = "Status: Linked as ";

            // Overlay
            d["ovl_adjust"] = "ADJUST";
            d["ovl_idle"] = "IDLE";
            d["ovl_rec"] = "REC";
            d["ovl_toast_saved"] = "REPLAY SAVED";
            d["ovl_toast_empty"] = "BUFFER EMPTY";
            d["ovl_toast_bookmark"] = "BOOKMARK";
            d["ovl_toast_formation"] = "FORMATION LAP";
            d["ovl_toast_split"] = "MENU SPLIT";
            d["ovl_toast_region"] = "REGION UPDATED";

            // Wave 3 SoloHud + Cloak / Hotkey polish
            d["lbl_hk_formation"] = "Formation lap:";
            d["cloak_dock_pill_tr"] = "Dock status pill top-right (over handle)";
            d["cloak_cov_lbl"] = "Coverage:";
            d["cloak_cov_compact"] = "Compact strip (3–5 lines)";
            d["cloak_cov_full"] = "Full OCR region";
            d["cloak_hide_menu"] = "Hide in menu";
            d["cloak_obs_preset_full"] = "OBS: Full mask";
            d["cloak_obs_preset_banner"] = "OBS: Top banner (Handle/Shard)";
            d["solo_formation_lap"] = "FORMATION LAP";
            d["solo_lbl_armor"] = "G-TOL profile:";
            d["solo_chk_fps_speed"] = "FPS ground speed";
            d["solo_chk_race_delta"] = "Racing Δt";
            d["solo_chk_race_bank"] = "Bank angle";
            d["solo_chk_race_bank_tip"] = "Shows the lateral bank dial in Racing (computed from OCR CamDir; inaccurate during head-tracking / freelook).";
            d["solo_prev_flag_inv"] = "Inverted";

            // Wave 2 OBS Video Folder & Session Folder Bridge
            d["obs_vid_folder_lbl"] = "OBS Videos:";
            d["obs_vid_folder_tip"] = "Optional OBS / ShadowPlay recordings folder (passive local timestamp matching, 0 uploads).";
            d["obs_vid_folder_desc"] = "Select your OBS / ShadowPlay recordings folder (optional)";
            d["replays_obs_video_found"] = "Video found";
            d["replays_obs_video_tip"] = "Matched local video: {0} (estimated pre-sync {1:+#;-#;0} ms)";
            d["replays_create_session_btn"] = "Create 1-Drop Session Folder";
            d["replays_create_session_tip"] = "Creates a 1-drop folder for Apsil Replay (.apreplay + matched OBS video + pre-synced .apsil-session.json).";
            d["replays_session_created_title"] = "Session Folder Ready";
            d["replays_session_created_msg"] = "Session folder created ({0}) with {1}. Drag and drop this folder into Apsil Replay.";
            d["replays_session_created_no_vid"] = "replay only (.apreplay + .apsil-session.json)";
            d["replays_session_created_with_vid"] = "replay + pre-synced video {0} ({1:+#;-#;0} ms)";

            // v0.7.20 OCR, Settings & SoloHUD UX polish
            d["tip_target_hz"] = "Max OCR capture rate (capped at 30 Hz in UI to keep CPU/GPU overhead low).";
            d["tip_workers"] = "Default: 1 Mini-CNN worker (an elastic 2nd rescue worker spawns automatically under load).";
            d["lbl_hk_solo_hud"] = "Solo HUD (ON/OFF):";
            d["lbl_hk_ext_overlay"] = "Tactical overlay:";
            d["lbl_hk_ext_ping"] = "Quick ping:";
            d["solo_card_activation"] = "ACTIVATION & PLACEMENT";
            d["solo_card_appearance"] = "APPEARANCE & MODULES";
            d["solo_card_audio"] = "AVIONICS AUDIO ALERTS (PCM)";
            d["solo_lbl_pos_preset"] = "Position";
            d["solo_pos_bl"] = "Bottom-left MFD";
            d["solo_pos_br"] = "Bottom-right MFD";
            d["solo_pos_tc"] = "Top-center";
            d["solo_pos_bc"] = "Bottom-center";
            d["solo_pos_custom"] = "Custom";
            d["solo_lbl_monitor"] = "Target monitor";
            d["solo_monitor_auto"] = "Auto (game)";
            d["solo_lbl_bg_alpha"] = "Bg opacity";
            d["solo_lbl_txt_alpha"] = "Text opacity";
            d["solo_lbl_eff_scale"] = "Effective scale: {0:0}%";
            d["solo_autosave_hint"] = "Auto-saved";
            d["solo_warn_master_off"] = "Master overlay is OFF in Capture — Solo HUD stays hidden until re-enabled.";
            d["solo_warn_move_active"] = "Move mode active (Esc to cancel).";
            d["solo_prev_bg_dark"] = "Dark";
            d["solo_prev_bg_cockpit"] = "Cockpit";
            d["solo_prev_bg_snow"] = "HDR Snow";
            d["solo_prev_flag_eva"] = "EVA";
            d["solo_prev_flag_form"] = "Formation";
            d["solo_prev_flag_terrain"] = "Terrain";
            d["solo_fmt_wing"] = "WingCompact (recommended)";
            d["solo_fmt_v3"] = "Minimal V3 (1-line strip)";

            // Lot 2B onboarding, diagnostics & session hardlink guard
            d["lbl_borderless_hint"] = "Game display: use Borderless Windowed mode for WGC capture and overlay.";
            d["btn_export_diag"] = "Export diagnostic";
            d["diag_export_title"] = "Redacted Diagnostic";
            d["diag_export_saved"] = "Diagnostic report saved (redacted, 0 secrets): ";
            d["replays_session_copy_confirm_title"] = "Large video copy";
            d["replays_session_copy_confirm_msg"] = "The video cannot be hardlinked (different or non-NTFS volume): {0} will be copied to:\n{1}\n\nContinue?";
            d["replays_session_onedrive_confirm_msg"] = "The target folder is inside OneDrive ({0} of video):\n{1}\n\nThis may trigger a large cloud sync. Continue?";
            d["replays_session_creating_toast"] = "CREATING SESSION...";
            d["replays_session_created_hardlink"] = "hardlinked instantly (NTFS, 0 extra bytes)";

            return d;
        }
    }
}

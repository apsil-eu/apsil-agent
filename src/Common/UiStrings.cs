using System;
using System.Collections.Generic;

namespace Apsil.Agent.Common
{
    public static partial class UiStrings
    {
        private static readonly Dictionary<string, string> Fr = BuildFr();
        private static readonly Dictionary<string, string> En = BuildEn();

        public static string NormalizeLang(string lang)
        {
            if (string.Equals(lang, "fr", StringComparison.OrdinalIgnoreCase)) return "fr";
            return "en";
        }

        public static string Get(string lang, string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            string norm = NormalizeLang(lang);
            Dictionary<string, string> primary = norm == "fr" ? Fr : En;
            Dictionary<string, string> fallback = norm == "fr" ? En : Fr;
            string val;
            if (primary.TryGetValue(key, out val)) return val;
            if (fallback.TryGetValue(key, out val)) return val;
            return key;
        }

        private static Dictionary<string, string> BuildFr()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal);
            d["app_title"] = "Apsil Agent " + AppInfo.TagVersion;
            d["app_title_lab"] = "Apsil Agent Lab " + AppInfo.TagVersion;
            d["app_subtitle"] = "Enregistreur local passif · gRPC lecture seule";
            d["app_subtitle_lab"] = "Mode Lab authentifié · Accès restreint";
            d["btn_account"] = "Compte...";
            d["btn_account_linked"] = "Compte \u2713";
            d["btn_about"] = "À propos";
            d["btn_debug_toggle"] = "Avancé / Debug (Ctrl+Shift+D)";
            d["btn_cb_toggle"] = "Daltonien";
            d["btn_user_cfg"] = "Aide USER.cfg";

            // Onboarding & Health strip
            d["pill_ocr"] = "1. OCR";
            d["pill_grpc"] = "2. gRPC RO";
            d["pill_rec"] = "3. Capture";
            d["pill_not_ready"] = "À configurer";
            d["pill_ready"] = "Prêt";
            d["pill_connected"] = "Connecté";
            d["pill_disconnected"] = "Hors ligne";
            d["pill_recording"] = "REC";
            d["pill_buffering"] = "RAM";
            d["pill_idle"] = "Inactif";

            // Lab lock banner
            d["lab_lock_title"] = "Accès Lab verrouillé";
            d["lab_lock_desc"] = "Ce binaire interne nécessite un compte Apsil avec le rôle 'tester' ou 'admin'.";
            d["lab_lock_checking"] = "Vérification des droits Lab auprès de api.apsil.eu...";
            d["lab_btn_connect"] = "Connecter un compte";
            d["lab_btn_retry"] = "Réessayer";
            d["lab_badge_ok"] = "Lab autorisé";

            // Quick Setup card
            d["card_setup"] = "Configuration rapide";
            d["lbl_zone_hint"] = "Étape 1 : activez r_DisplayInfo = 3 dans Star Citizen. La zone OCR s'adapte et se redimensionne automatiquement.";
            d["btn_autodetect"] = "Auto-Détection OCR";
            d["btn_adjust_visual"] = "Ajuster visuellement";
            d["chk_auto_manage_region"] = "Zone OCR auto-adaptative (résolution / multi-écrans)";
            d["btn_enable_usercfg"] = "Activer r_DisplayInfo = 3";
            d["btn_choose_sc_dir"] = "Choisir dossier LIVE...";
            d["usercfg_ok"] = "USER.cfg prêt (r_DisplayInfo = ";
            d["usercfg_low"] = "USER.cfg : r_DisplayInfo trop bas (";
            d["usercfg_missing_line"] = "USER.cfg trouvé — ligne r_DisplayInfo manquante";
            d["usercfg_missing_file"] = "Dossier LIVE trouvé — USER.cfg absent";
            d["usercfg_missing_dir"] = "Dossier Star Citizen LIVE introuvable (manuel ou Parcourir)";
            d["usercfg_applied"] = "USER.cfg mis à jour (r_DisplayInfo = 3, sauvegarde USER.cfg.bak créée). Relancez le jeu si déjà ouvert.";
            d["lbl_setup_auto_note"] = "Auto-enveloppe haut-droite active : aucune calibration manuelle requise en 1080p / 1440p / 4K / ultrawide.";
            d["lbl_detect_scanning"] = "Recherche de r_DisplayInfo sur tous les écrans...";
            d["lbl_detect_idle"] = "Multi-écrans & 4K pris en charge.";
            d["warn_displayinfo_low"] = "r_DisplayInfo < 2 ? Tapez r_DisplayInfo 2 ou 3 en jeu";
            d["warn_grpc_non_loopback"] = "Hôte gRPC non-loopback : flux h2c non chiffré. À réserver à un LAN privé double-PC.";
            d["lbl_grpc_hint"] = "Étape 2 (fortement recommandé) : Options > Comms, FOIP & Head Tracking \u2192 activez \u00ab Game Telemetry \u00bb et \u00ab Game Telemetry Debug Info \u00bb (laissez \u00ab Actions \u00bb d\u00e9sactiv\u00e9), puis collez la passphrase.";
            d["lbl_grpc_optional_note"] = "Fortement recommandé : sans gRPC, l'OCR seul enregistre vos positions mais modes AC/Gunrush, boucliers, vitaux FPS et événements combat restent indisponibles.";
            d["lbl_passphrase"] = "Passphrase gRPC :";
            d["chk_show"] = "Afficher";
            d["btn_test_grpc"] = "Tester";
            d["lbl_test_idle"] = "Non testé";
            d["lbl_test_testing"] = "Test en cours...";
            d["badge_readonly"] = "LECTURE SEULE";
            d["lbl_dpapi_note"] = "Chiffrée localement (Windows DPAPI CurrentUser), jamais envoyée ni journalisée.";
            d["btn_save_cfg"] = "Enregistrer";
            d["lbl_saved"] = "Configuration enregistrée";

            // Recording & Actions card
            d["card_rec"] = "Enregistrement & Replays";
            d["btn_start"] = "Démarrer la capture";
            d["btn_stop"] = "Arrêter la capture";
            d["chk_auto_record"] = "Capture auto en jeu (IN_GAME / OCR)";
            d["auto_record_started"] = "AUTO-REC DÉMARRÉ";
            d["auto_record_stopped"] = "AUTO-REC ARRÊTÉ";
            d["auto_record_manual_paused"] = "Auto-Rec en pause après arrêt manuel";
            d["auto_rec_paused_overlay"] = "Auto-Rec suspendu tant que « Déplacer l'overlay » est actif.";
            d["btn_move_overlay"] = "Déplacer l'overlay";
            d["btn_reset_overlay_pos"] = "Réinit. positions";
            d["chk_instant_replay"] = "Replay instantané (RAM)";
            d["lbl_sec"] = "s";
            d["btn_save_ir"] = "Sauver replay";
            d["btn_bookmark"] = "Marqueur";
            d["chk_autosplit"] = "Découpe auto au menu";
            d["chk_autobookmark"] = "Auto-marqueurs combat";
            d["lbl_output_dir"] = "Dossier :";
            d["lbl_player_alias"] = "Alias local (replays) :";
            d["btn_browse"] = "Parcourir...";
            d["btn_open_folder"] = "Ouvrir dossier";
            d["btn_open_viewer"] = "Ouvrir Viewer";
            d["chk_backend_time"] = "Synchro horloge Apsil /time (opt-in)";
            d["settings_clock_sync_note"] = "Optionnel : aligne vos horodatages pour superposer plusieurs replays.";
            d["chk_overlay_hud"] = "HUD overlay en jeu";
            d["chk_ocr_alerts"] = "Alertes qualité OCR";
            d["chk_min_tray"] = "Réduire dans le tray";
            d["chk_min_on_rec"] = "Réduire auto en capture";
            d["btn_share_export"] = "Exporter pour partage (OCR seul)...";
            d["btn_ext_panel"] = "Session Live...";

            // Debug / Advanced card
            d["card_debug"] = "Avancé & Diagnostic (Ctrl+Shift+D)";
            d["lbl_region_manual"] = "Zone brute (px VirtualScreen)";
            d["btn_preset_tr"] = "Preset haut-droit";
            d["chk_guide_box"] = "Afficher le cadre OCR";
            d["chk_detailed_hud"] = "HUD détaillé (Hz/ms)";
            d["lbl_host"] = "Adresse API :";
            d["lbl_port"] = "Port :";
            d["lbl_target_hz"] = "Hz cible :";
            d["lbl_workers"] = "Workers :";
            d["lbl_ocr_engine"] = "Moteur OCR :";
            d["chk_jsonl"] = ".jsonl (debug)";
            d["chk_sntp"] = "SNTP manuel (opt-in)";
            d["lbl_hotkeys"] = "Raccourcis globaux (Retour arrière = Aucun) :";
            d["lbl_hk_rec"] = "Rec :";
            d["lbl_hk_ir"] = "Sauver IR :";
            d["lbl_hk_mark"] = "Marqueur :";
            d["hk_single_key_err"] = "Modificateur requis (Ctrl, Alt ou Shift) — Retour arrière = Aucun.";
            d["hk_conflict_prefix"] = "Conflit raccourcis : ";
            d["hk_win32_fail_fmt"] = "Impossible d'enregistrer : {0} (déjà pris par Windows ou un autre outil)";
            d["lbl_ocr_preview"] = "Aperçu OCR brut :";
            d["lbl_probe_title"] = "Campaign Debug Probe (Lab)";
            d["chk_probe"] = "Activer Debug Probe";
            d["lbl_probe_tag"] = "Tag :";
            d["lbl_probe_max"] = "Max :";
            d["btn_open_probe"] = "Ouvrir Probe";

            // Tray menu
            d["tray_show"] = "Afficher le panneau";
            d["tray_open_short"] = "Ouvrir";
            d["tray_start"] = "Démarrer";
            d["tray_stop"] = "Arrêter";
            d["tray_toggle_rec"] = "Démarrer / Arrêter la capture";
            d["tray_save_ir"] = "Instant Replay";
            d["tray_bookmark"] = "Marqueur";
            d["tray_about"] = "À propos";
            d["tray_viewer"] = "Ouvrir le Viewer";
            d["tray_folder"] = "Ouvrir le dossier de captures";
            d["tray_exit"] = "Quitter";

            // Centralized shell & view strings
            d["footer_ready"] = "SC · PRÊT";
            d["nav_settings"] = "Réglages";
            d["nav_solo_hud"] = "HUD Solo";
            d["capture_card_title"] = "CONTRÔLE DE CAPTURE";
            d["capture_latest_title"] = "DERNIÈRE SESSION";
            d["capture_auto_rec"] = "Capture auto en jeu";
            d["capture_overlay_hud"] = "HUD Overlay";
            d["capture_min_tray"] = "Réduire au tray";
            d["capture_share_export"] = "Exporter OCR seul (.share.apreplay)";
            d["capture_ocr_only_badge"] = "OCR seul · 0 gRPC / 0 ID";
            d["capture_latest_share"] = "Export OCR seul";
            d["capture_open_replays"] = "Carnet \u2192";
            d["capture_no_sessions"] = "Aucune session enregistrée.";
            d["capture_busy_start"] = "DÉMARRAGE...";
            d["capture_busy_stop"] = "ARRÊT...";
            d["capture_busy_export"] = "EXPORT...";
            d["viewer_drag_drop_hint"] = "Astuce : glissez-déposez un .apreplay sur https://replay.apsil.eu/";
            d["preflight_action_req"] = "À activer";
            d["settings_backend"] = "Backend :";
            d["settings_overlay_scale"] = "Overlay :";
            d["settings_ui_scale"] = "UI :";
            d["settings_instant_replay"] = "Replay RAM (s)";
            d["settings_min_on_rec"] = "Réduire en REC";
            d["settings_auto_region"] = "Zone OCR auto";
            d["settings_backend_time"] = "Apsil /time";
            d["settings_sntp"] = "SNTP";
            d["settings_dpapi_badge"] = "Windows DPAPI CurrentUser";
            d["replays_sort_recent"] = "Récents";
            d["replays_sort_duration"] = "Durée";
            d["replays_sort_size"] = "Taille";
            d["replays_count_fmt"] = "Affichés {0} / {1} sessions";
            d["replays_count_disk_fmt"] = "{0} sessions · {1}";
            d["replays_count_filtered_disk_fmt"] = "{0} / {1} sessions · {2}";
            d["replays_selected_suffix"] = " · {0} sél.";
            d["replays_index_badge"] = "Index local flightlog.index.json (strictement hors .apreplay)";
            d["replays_empty_detail"] = "Aucun replay indexé dans le dossier de captures.";
            d["replays_folder"] = "Dossier";
            d["replays_refresh"] = "Rafraîchir";
            d["replays_reveal"] = "Révéler";
            d["replays_delete"] = "Supprimer";
            d["replays_delete_selected_fmt"] = "Supprimer ({0})";
            d["replays_delete_title"] = "Supprimer le replay";
            d["replays_delete_confirm"] = "Supprimer définitivement ce fichier ?\n\n{0}";
            d["replays_delete_batch_confirm"] = "Supprimer définitivement {0} fichiers ({1}) ?";
            d["replays_search_tip"] = "Rechercher par titre, vaisseau, lieu, note ou fichier...";
            d["replays_drag_hint"] = "Astuce : glissez une session directement depuis la liste sur https://replay.apsil.eu/";
            d["replays_edit_meta"] = "Modifier";
            d["replays_edit_meta_tip"] = "Cliquez pour personnaliser le titre et la note (stockés uniquement dans flightlog.index.json)";
            d["replays_fav_tip"] = "Ajouter ou retirer des favoris";
            d["replays_drag_badge"] = "Drag-out \u2192 replay.apsil.eu";
            d["replays_title_lbl"] = "Titre :";
            d["replays_note_lbl"] = "Note :";
            d["replays_note_placeholder"] = "Ajouter un titre personnalisé ou une note courte...";
            d["replays_all"] = "Tous";
            d["replays_race"] = "Course";
            d["replays_favs"] = "\u2605 Favoris";
            d["replays_ev_all"] = "Tout";
            d["replays_ev_death"] = "Morts";
            d["replays_ev_trans"] = "Jalons";
            d["replays_ships_lbl"] = "Vaisseaux : ";
            d["replays_deaths_lbl"] = "morts";
            d["replays_laps_fmt"] = "{0} tour(s) · meilleur {1}";
            d["cloak_card_title"] = "OVERLAY PERF & DIAG (LOCAL)";
            d["streamer_obs_card_title"] = "STREAMER OBS (MASQUE OPAQUE)";
            d["cloak_enable"] = "Activer l'overlay Perf & Diag local (Borderless)";
            d["cloak_mode_lbl"] = "Mode :";
            d["cloak_mode_compact"] = "Compact (Dark Cockpit)";
            d["cloak_mode_diag"] = "Diag (GPU/CPU/VRAM/SRV/30K)";
            d["cloak_margin_lbl"] = "Marge (px) :";
            d["cloak_show_log"] = "Mini-journal anomalies (mode Diag)";
            d["cloak_export_diag"] = "Exporter <session>.diag.jsonl (hors .apreplay)";
            d["cloak_obs_warn"] = "OBS Game Capture / Window Capture : l'overlay local utilise HideWindow (anti-hook) et reste donc INVISIBLE pour OBS. Ajoutez le masque PNG opaque ci-dessous dans votre scène OBS.";
            d["btn_formation_lap"] = "Tour formation";
            d["replays_obs_videos_found"] = "vidéos trouvées";
            d["replays_obs_detail_fmt"] = "OBS : {0} \u00B7 offset calculé : {1:+#;-#;0} ms";
            d["replays_obs_detail_multi_fmt"] = "OBS : {0} clips ({1}, +{2}) \u00B7 offset : {3:+#;-#;0} ms";
            d["replays_session_reused_toast"] = "Dossier session existant ouvert (aucune recopie)";
            d["cloak_obs_copy"] = "Copier coords OBS";
            d["cloak_obs_copied"] = "Coordonnées OBS copiées";
            d["cloak_obs_export_png"] = "Exporter masque PNG OBS";
            d["cloak_obs_png_saved"] = "Masque PNG OBS enregistré : ";
            d["cloak_diag_unavailable"] = "Diag indisponible";
            d["cloak_diag_enable_hint"] = "Activez Game Telemetry Debug Info";
            d["cloak_no_anomalies"] = "0 anomalie";
            d["solo_cfg_title"] = "CONFIGURATION";
            d["solo_preview_title"] = "APERÇU TEMPS RÉEL";
            d["solo_enable"] = "Activer le HUD Solo (opt-in)";
            d["solo_preview"] = "Preview hors-jeu (données synthétiques)";
            d["solo_move"] = "Déplacer / redimensionner le HUD";
            d["solo_move_tip"] = "Déverrouille l'overlay pour glisser le HUD, tirer le coin bas-droit ou zoomer (Ctrl+Molette).";
            d["solo_save"] = "Enregistrer";
            d["solo_saved_badge"] = "Enregistré";
            d["solo_reset_pos"] = "RAZ pos./taille";
            d["solo_audio_enable"] = "Alertes audio avionique (PCM, OFF par défaut)";
            d["solo_audio_test"] = "Test";
            d["solo_lbl_fmt"] = "Format";
            d["solo_lbl_preset"] = "Preset / Lentille";
            d["solo_lbl_opacity"] = "Opacité";
            d["solo_lbl_scale"] = "Taille bloc";
            d["solo_lbl_aud_vol"] = "Volume audio";
            d["auto_rec_paused_toast"] = "AUTO-REC EN PAUSE (arrêt manuel)";

            // Dialogs
            d["dlg_folder_desc"] = "Choisissez le dossier de sortie des replays .apreplay";
            d["dlg_usercfg_title"] = "Aide USER.cfg — Star Citizen";
            d["dlg_usercfg_msg"] =
                "Pour activer r_DisplayInfo = 3 automatiquement au lancement de Star Citizen :\n\n" +
                "1. Ouvrez ou créez le fichier USER.cfg dans :\n" +
                "   Roberts Space Industries\\StarCitizen\\LIVE\\USER.cfg\n\n" +
                "2. Ajoutez la ligne :\n" +
                "   r_DisplayInfo = 3\n\n" +
                "3. Dans Options > Graphics : Window Mode = Borderless.\n" +
                "4. Dans Options > Comms, FOIP & Head Tracking :\n" +
                "   - Game Telemetry : Enabled\n" +
                "   - Game Telemetry Debug Info : Enabled\n" +
                "   - Game Telemetry Actions : Disabled (lecture seule)\n\n" +
                "La ligne « r_DisplayInfo = 3 » a été copiée dans le presse-papiers.";
            d["dlg_about_title"] = "À propos — Apsil Agent " + AppInfo.TagVersion;
            d["dlg_about_msg"] =
                "Apsil Agent " + AppInfo.TagVersion + "\n" +
                "Copyright (c) 2026 skollatine & Apsil Contributors\n" +
                "Site : https://apsil.eu | Dépôt : https://github.com/apsil-eu/apsil-agent\n" +
                "Contact : contact@apsil.eu\n" +
                "Licence (code & poids OCR models/ocr_mini_cnn_*.bin) : GNU AGPL-3.0 (voir LICENSE — redistribution autorisée selon AGPL-3.0 ; fourni « en l'état », sans garantie)\n" +
                "Notice Gate G7 : zéro police Microsoft redistribuée ; fallback Windows.Media.Ocr indépendant.\n" +
                "Polices Chakra Petch & IBM Plex : SIL Open Font License 1.1 (fonts/OFL.txt)\n" +
                "Projet 100 % autofinancé, gratuit, sans pub, sans dons.\n\n" +
                "Modules locaux passifs (public-local) : OcrShareExporter, SoloHud (désactivé par défaut), Audio PCM (désactivé par défaut), Overlay Perf & Diag (local, désactivé par défaut).\n" +
                "Catalogue local : flightlog.index.json (strictement hors .apreplay, zéro mission/aUEC/CrimeStat).\n\n" +
                "FR : Apsil est un outil communautaire indépendant, ni affilié, ni approuvé, ni sponsorisé, ni supporté par Roberts Space Industries (RSI) ou Cloud Imperium Games (CIG).\n" +
                "Zéro droit admin, zéro lecture mémoire, zéro injection DLL, gRPC strictement lecture seule.\n" +
                "Secrets locaux chiffrés par Windows DPAPI (CurrentUser).\n\n" +
                "EN: Independent, free, self-funded open-source tool (GNU AGPL-3.0, no warranty, see LICENSE) not affiliated with or endorsed by RSI or CIG.";

            // Share export dialog
            d["dlg_share_title"] = "Exporter pour partage (OCR seul)";
            d["dlg_share_alias_lbl"] = "Pseudo libre affiché dans le fichier exporté (jamais votre client_id ni pseudo jeu) :";
            d["dlg_share_clock_sync_optin"] = "Synchroniser l'horloge (/time) pour aligner les replays multi-pilotes";
            d["dlg_share_ok"] = "Exporter";
            d["dlg_share_cancel"] = "Annuler";
            d["dlg_share_done"] = "Export OCR seul terminé : ";
            d["err_grpc_host_rejected"] = "Hôte gRPC refusé : seules les adresses locales, LAN privé (RFC 1918 / ULA), Tailscale (100.64/10) ou link-local sont autorisées.";
            d["btn_regen_alias_tip"] = "Générer un nouvel indicatif tactique";
            d["capture_callsign_prefix"] = "Indicatif local : ";
            d["dlg_callsign_title"] = "Indicatif pilote local";
            d["dlg_callsign_desc"] = "Utilisé dans vos replays locaux et exports (zéro pseudo RSI écrit sur disque).";

            // Account dialog
            d["dlg_acc_title"] = "Compte Apsil — Appairer ce PC (RFC 8628)";
            d["dlg_acc_header"] = "Appairage optionnel par code (OAuth 2.0 Device Flow RFC 8628). Le refresh token est chiffré par Windows DPAPI (CurrentUser), strictement isolé de la passphrase gRPC du jeu.";
            d["dlg_acc_code_hint"] = "Code d'appairage (à saisir sur https://portal.apsil.eu/) :";
            d["dlg_acc_copy"] = "Copier";
            d["dlg_acc_connect"] = "Connecter ce PC";
            d["dlg_acc_open_portal"] = "Ouvrir portal.apsil.eu";
            d["dlg_acc_verify"] = "Vérifier / Rafraîchir";
            d["dlg_acc_unlink"] = "Dissocier";
            d["dlg_acc_close"] = "Fermer";
            d["dlg_acc_not_linked"] = "Statut : Non lié (mode local autonome)";
            d["dlg_acc_linked"] = "Statut : Lié à ";

            // Overlay
            d["ovl_adjust"] = "AJUSTEMENT";
            d["ovl_idle"] = "INACTIF";
            d["ovl_rec"] = "REC";
            d["ovl_toast_saved"] = "REPLAY SAUVÉ";
            d["ovl_toast_empty"] = "TAMPON VIDE";
            d["ovl_toast_bookmark"] = "MARQUEUR";
            d["ovl_toast_formation"] = "TOUR DE FORMATION";
            d["ovl_toast_split"] = "DÉCOUPE MENU";
            d["ovl_toast_region"] = "ZONE MAJ";

            // Wave 3 SoloHud + Cloak / Hotkey polish
            d["lbl_hk_formation"] = "Tour de formation :";
            d["cloak_dock_pill_tr"] = "Pilule statut haut-droite (sur pseudo)";
            d["cloak_cov_lbl"] = "Surface :";
            d["cloak_cov_compact"] = "Bandeau fin (3–5 lignes)";
            d["cloak_cov_full"] = "Zone OCR complète";
            d["cloak_hide_menu"] = "Masquer au menu";
            d["cloak_obs_preset_full"] = "OBS : Masque complet";
            d["cloak_obs_preset_banner"] = "OBS : Bandeau haut (Pseudo/Shard)";
            d["solo_formation_lap"] = "TOUR DE FORMATION";
            d["solo_lbl_armor"] = "Profil G-TOL :";
            d["solo_chk_fps_speed"] = "Vitesse sol FPS";
            d["solo_chk_race_delta"] = "Racing Δt";
            d["solo_chk_race_bank"] = "Inclinaison";
            d["solo_chk_race_bank_tip"] = "Affiche l'inclinomètre latéral en Course (calculé depuis CamDir OCR ; imprécis en head-tracking / freelook).";
            d["solo_prev_flag_inv"] = "Inversé";

            // Wave 2 OBS Video Folder & Session Folder Bridge
            d["obs_vid_folder_lbl"] = "Vidéos OBS :";
            d["obs_vid_folder_tip"] = "Dossier optionnel de captures vidéo OBS / ShadowPlay (détection passive locale par horodatage, 0 upload).";
            d["obs_vid_folder_desc"] = "Choisissez votre dossier de captures vidéo OBS / ShadowPlay (optionnel)";
            d["replays_obs_video_found"] = "Vidéo trouvée";
            d["replays_obs_video_tip"] = "Vidéo locale détectée : {0} (pré-sync estimé {1:+#;-#;0} ms)";
            d["replays_create_session_btn"] = "Créer Dossier Session 1-Drop";
            d["replays_create_session_tip"] = "Crée un dossier prêt à glisser dans Apsil Replay (.apreplay + vidéo OBS si présente + .apsil-session.json pré-sync).";
            d["replays_session_created_title"] = "Dossier session prêt";
            d["replays_session_created_msg"] = "Dossier session créé ({0}) avec {1}. Glissez-déposez ce dossier dans Apsil Replay.";
            d["replays_session_created_no_vid"] = "le replay seul (.apreplay + .apsil-session.json)";
            d["replays_session_created_with_vid"] = "le replay + la vidéo {0} pré-sync ({1:+#;-#;0} ms)";

            // v0.7.20 OCR, Settings & SoloHUD UX polish
            d["tip_target_hz"] = "Fréquence max de capture OCR (plafonnée à 30 Hz pour préserver le CPU/GPU).";
            d["tip_workers"] = "Défaut : 1 worker Mini-CNN (un 2e worker de secours se lance automatiquement en cas de surcharge).";
            d["lbl_hk_solo_hud"] = "HUD Solo (ON/OFF) :";
            d["lbl_hk_ext_overlay"] = "Overlay tactique :";
            d["lbl_hk_ext_ping"] = "Ping rapide :";
            d["solo_card_activation"] = "ACTIVATION & PLACEMENT";
            d["solo_card_appearance"] = "APPARENCE & MODULES";
            d["solo_card_audio"] = "ALERTES AUDIO AVIONIQUE (PCM)";
            d["solo_lbl_pos_preset"] = "Position";
            d["solo_pos_bl"] = "Bas-gauche MFD";
            d["solo_pos_br"] = "Bas-droite MFD";
            d["solo_pos_tc"] = "Haut-centre";
            d["solo_pos_bc"] = "Bas-centre";
            d["solo_pos_custom"] = "Libre";
            d["solo_lbl_monitor"] = "Écran cible";
            d["solo_monitor_auto"] = "Auto (jeu)";
            d["solo_lbl_bg_alpha"] = "Opacité fond";
            d["solo_lbl_txt_alpha"] = "Opacité texte";
            d["solo_lbl_eff_scale"] = "Échelle effective : {0:0}%";
            d["solo_autosave_hint"] = "Sauvegarde auto";
            d["solo_warn_master_off"] = "Overlay global désactivé dans Capture — le HUD Solo reste masqué jusqu'à réactivation.";
            d["solo_warn_move_active"] = "Mode déplacement actif (Échap pour annuler).";
            d["solo_prev_bg_dark"] = "Sombre";
            d["solo_prev_bg_cockpit"] = "Cockpit";
            d["solo_prev_bg_snow"] = "Neige HDR";
            d["solo_prev_flag_eva"] = "EVA";
            d["solo_prev_flag_form"] = "Formation";
            d["solo_prev_flag_terrain"] = "Terrain";
            d["solo_fmt_wing"] = "WingCompact (recommandé)";
            d["solo_fmt_v3"] = "Minimal V3 (bandeau 1 ligne)";

            // Lot 2B onboarding, diagnostics & session hardlink guard
            d["lbl_borderless_hint"] = "Affichage jeu : utilisez Fenêtré sans bordure (Borderless) pour la capture WGC et l'overlay.";
            d["btn_export_diag"] = "Exporter diagnostic";
            d["diag_export_title"] = "Diagnostic expurgé";
            d["diag_export_saved"] = "Rapport diagnostic enregistré (expurgé, 0 secret) : ";
            d["replays_session_copy_confirm_title"] = "Copie vidéo volumineuse";
            d["replays_session_copy_confirm_msg"] = "La vidéo ne peut pas être liée instantanément (volume différent ou non-NTFS) : {0} vont être copiés dans :\n{1}\n\nContinuer ?";
            d["replays_session_onedrive_confirm_msg"] = "Le dossier cible est dans OneDrive ({0} de vidéo) :\n{1}\n\nCela peut déclencher une synchronisation cloud importante. Continuer ?";
            d["replays_session_creating_toast"] = "CRÉATION SESSION...";
            d["replays_session_created_hardlink"] = "lié instantanément (hardlink NTFS, 0 octet dupliqué)";

            return d;
        }
    }
}

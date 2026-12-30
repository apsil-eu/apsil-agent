using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using Apsil.Agent.Common;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.App.Theme;
#if BUILD_FULL_LAB
using Apsil.Agent.Extensions.Live;
using Apsil.Agent.Extensions.LiveUi;
#endif

namespace Apsil.Agent.Tests
{
    public static class V075W2bTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V075.ApsilPaletteCicRoleTokensAndOkabeIto", TestPaletteRoleTokens);
#if BUILD_FULL_LAB
            ctx.Run("V075.WoWRaidCellRendererDensityModesShieldsRolesAndRedOverride", TestWoWRaidCellRenderer);
            ctx.Run("V075.LocalQrCodeEncoderIso18004Compliance", TestLocalQrCodeEncoder);
            ctx.Run("V075.ModeA4KNormalizedAnchorsBlockZoomSnapAndSafeZones", TestModeA4KAndSafeZones);
            ctx.Run("V075.ConsoleHoldToCloseRadarPolarAndOneShotJoinSmoke", TestConsoleModalsAndRadar);
#endif
        }

        private static void TestPaletteRoleTokens()
        {
            string[] roles = { "LEAD", "ESC", "GUN", "MED", "FPS", "ENG" };
            for (int i = 0; i < roles.Length; i++)
            {
                Color std = ApsilPalette.RoleBarColor(roles[i], false);
                Color cb = ApsilPalette.RoleBarColor(roles[i], true);
                if (std.IsEmpty || cb.IsEmpty) throw new InvalidOperationException("Missing role token for " + roles[i]);
                if (std.ToArgb() == cb.ToArgb()) throw new InvalidOperationException("Expected distinct Okabe-Ito color for " + roles[i]);
            }
            if (!ApsilPalette.RoleBarColor("UNKNOWN", false).IsEmpty)
                throw new InvalidOperationException("Unknown role must return Color.Empty for Health fallback.");
            if (ApsilPalette.HealthCritBarColor(false).ToArgb() == ApsilPalette.HealthCritBarColor(true).ToArgb())
                throw new InvalidOperationException("Expected distinct Okabe-Ito critical health color.");
        }

#if BUILD_FULL_LAB
        private static void TestWoWRaidCellRenderer()
        {
            if (!WoWRaidCellRenderer.ShouldUseDetailedMode(6)) throw new InvalidOperationException("<= 6 must use detailed mode.");
            if (WoWRaidCellRenderer.ShouldUseDetailedMode(7)) throw new InvalidOperationException("> 6 must use compact mode.");

            // Role fallback & universal red override (<35% or DOWN)
            LiveMemberEntry lead = new LiveMemberEntry { Slot = 1, DisplayName = "Lead", IsSquadLead = true, Online = true, StatusBits = ((LiveStatusBits.LocoSeated & 0x07u) << LiveStatusBits.LocomotionShift) | ((LiveStatusBits.RolePilot & 0x07u) << LiveStatusBits.CrewRoleShift), Vitals = new LiveVitals { Hull = 90, ShieldPct = 80 } };
            if (WoWRaidCellRenderer.ResolveEffectiveRole(lead) != "LEAD") throw new InvalidOperationException("IsSquadLead must fallback to LEAD.");
            Color critCol = WoWRaidCellRenderer.ResolveBarFillColor(lead, 28, false, RaidBarStyle.CicRole, false);
            if (critCol.ToArgb() != ApsilPalette.HealthCritBarColor(false).ToArgb())
                throw new InvalidOperationException("Below 35% must override CIC role color with red.");
            Color downCol = WoWRaidCellRenderer.ResolveBarFillColor(lead, 90, true, RaidBarStyle.CicRole, false);
            if (downCol.ToArgb() != ApsilPalette.HealthCritBarColor(false).ToArgb())
                throw new InvalidOperationException("DOWN must override CIC role color with red.");

            // Render across all 3 shield modes and bar styles
            RaidShieldDisplayMode[] sModes = { RaidShieldDisplayMode.TopSplit6px, RaidShieldDisplayMode.AbsorbHatch, RaidShieldDisplayMode.Split35_65 };
            RaidBarStyle[] bStyles = { RaidBarStyle.CicRole, RaidBarStyle.Health, RaidBarStyle.DarkDeficit };
            LiveMemberEntry fpsLowO2 = new LiveMemberEntry { Slot = 2, DisplayName = "Medic", RoleCode = "MED", Online = true, StatusBits = ((LiveStatusBits.LocoFps & 0x07u) << LiveStatusBits.LocomotionShift) | ((LiveStatusBits.RoleNone & 0x07u) << LiveStatusBits.CrewRoleShift), Vitals = new LiveVitals { ActorHp = 75, OxygenPct = 55 } };
            LiveUiSnapshot snap = new LiveUiSnapshot { LocalSlot = 1, DataMode = SessionDataMode.FullTelemetry, Members = new List<LiveMemberEntry> { lead, fpsLowO2 } };

            using (Bitmap bmp = new Bitmap(260, 120))
            using (Graphics g = Graphics.FromImage(bmp))
            using (Font fb = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (Font fs = new Font("Consolas", 7.5f))
            {
                for (int si = 0; si < sModes.Length; si++)
                {
                    for (int bi = 0; bi < bStyles.Length; bi++)
                    {
                        var st = new WoWRaidCellStyle { ShieldMode = sModes[si], BarStyle = bStyles[bi], Scale = 1.0f, DetailedMode = true, FlashOn = true };
                        WoWRaidCellRenderer.DrawMemberCell(g, new Rectangle(4, 4, 214, 52), lead, snap, true, fb, fs, st);
                        WoWRaidCellRenderer.DrawMemberCell(g, new Rectangle(4, 60, 214, 52), fpsLowO2, snap, false, fb, fs, st);
                        st.DetailedMode = false;
                        WoWRaidCellRenderer.DrawMemberCell(g, new Rectangle(4, 4, 152, 37), lead, snap, false, fb, fs, st);
                    }
                }
                WoWRaidCellRenderer.DrawMultiCrewHeader(g, new Rectangle(4, 4, 214, 26), "CARRACK", 4, 88, 64, fb, fs, new WoWRaidCellStyle { Scale = 1.0f });
            }
        }

        private static void TestLocalQrCodeEncoder()
        {
            bool[,] qHello = LocalQrCodeEncoder.Encode("HELLO WORLD");
            if (qHello.GetLength(0) != 21 || qHello.GetLength(1) != 21)
                throw new InvalidOperationException("HELLO WORLD should encode as Version 1 (21x21).");
            // Top-left finder pattern corners & dark module
            if (!qHello[0, 0] || !qHello[0, 6] || !qHello[6, 0] || !qHello[3, 3] || qHello[1, 1])
                throw new InvalidOperationException("Invalid top-left QR finder pattern.");
            if (!qHello[13, 8]) throw new InvalidOperationException("Missing ISO/IEC 18004 dark module at (4*v+9, 8).");

            string url = "https://example.invalid/?join=APS-7K2M";
            bool[,] qUrl = LocalQrCodeEncoder.Encode(url);
            int n = qUrl.GetLength(0);
            if (n < 29) throw new InvalidOperationException("URL expected >= Version 3 (29x29), got " + n);
            if (!qUrl[0, 0] || !qUrl[0, n - 1] || !qUrl[n - 1, 0])
                throw new InvalidOperationException("URL QR missing finder corner modules.");

            using (Bitmap bmp = LocalQrCodeEncoder.RenderBitmap(url, 4, 4))
            {
                if (bmp.Width != (n + 8) * 4 || bmp.Height != bmp.Width)
                    throw new InvalidOperationException("Unexpected QR bitmap dimensions.");
            }
        }

        private static void TestModeA4KAndSafeZones()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_w2b_modea_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string layoutPath = Path.Combine(tmpDir, "live_layout.local.json");
                LiveStateStore store = new LiveStateStore();
                using (RaidOverlayLayer layer = new RaidOverlayLayer(store, null, layoutPath))
                {
                    layer.ShowCompass = true;
                    layer.ShowRadar = true;
                    layer.ShowStatusBar = true;
                    layer.LayoutUnlocked = true;

                    // Drag snaps to 8 px & zoom clamps to [0.75, 1.50]
                    layer.OnBlockZoomed(RaidOverlayLayer.DragBlockRadar, 5.0, new Rectangle(0, 0, 1920, 1080));
                    if (Math.Abs(layer.CurrentLayout.RadarScale - 1.50) > 0.001) throw new InvalidOperationException("RadarScale max clamp failed.");
                    layer.OnBlockZoomed(RaidOverlayLayer.DragBlockRadar, -5.0, new Rectangle(0, 0, 1920, 1080));
                    if (Math.Abs(layer.CurrentLayout.RadarScale - 0.75) > 0.001) throw new InvalidOperationException("RadarScale min clamp failed.");
                    layer.OnBlockZoomed(RaidOverlayLayer.DragBlockRadar, 0.25, new Rectangle(0, 0, 1920, 1080));

                    layer.OnBlockDragged(RaidOverlayLayer.DragBlockRaid, new Point(19, 13), new Rectangle(0, 0, 1920, 1080));
                    layer.OnInteractionEnded(RaidOverlayLayer.DragBlockRaid, true);
                    if ((layer.CurrentLayout.RaidX % RaidOverlayLayer.SnapGridPx) != 0)
                        throw new InvalidOperationException("Expected 8px snap on RaidX, got " + layer.CurrentLayout.RaidX);

                    // Render across 1080p, 1440p, 3440x1440, 4K 2160p
                    Size[] screens = { new Size(1920, 1080), new Size(2560, 1440), new Size(3440, 1440), new Size(3840, 2160) };
                    for (int i = 0; i < screens.Length; i++)
                    {
                        Size sz = screens[i];
                        using (Bitmap bmp = new Bitmap(sz.Width, sz.Height))
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            var rctx = new OverlayRenderContext
                            {
                                ScreenBounds = new Rectangle(Point.Empty, sz), HostOrigin = Point.Empty, FrameSize = sz,
                                EffectiveScale = OverlayRenderContext.ComputeAutoScale(new Rectangle(Point.Empty, sz)),
                                Language = "fr", LayoutUnlocked = true, Zones = new OverlayZoneRegistry()
                            };
                            layer.Render(g, rctx);
                            if (layer.LastRadarBoundsLocal.IsEmpty || layer.LastRadarBoundsLocal.Right > sz.Width)
                                throw new InvalidOperationException("Radar out of bounds at " + sz);
                            if (layer.LastCompassBoundsLocal.IsEmpty || layer.LastCompassBoundsLocal.Right > sz.Width)
                                throw new InvalidOperationException("Compass out of bounds at " + sz);
                        }
                    }
                }
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private static void TestConsoleModalsAndRadar()
        {
            // HoldToCloseButton requires full 1200ms continuous press & shows "Maintenir" only while holding
            using (HoldToCloseButton btn = new HoldToCloseButton())
            {
                int confirmed = 0;
                btn.HoldConfirmed += delegate { confirmed++; };
                if (btn.DisplayedText != "Clore" || btn.DisplayedText.IndexOf("Maintenir", StringComparison.OrdinalIgnoreCase) >= 0)
                    throw new InvalidOperationException("HoldToCloseButton idle text must be 'Clore', got '" + btn.DisplayedText + "'.");
                if (btn.DisplayedText.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length > 2)
                    throw new InvalidOperationException("HoldToCloseButton idle text must be <= 2 words.");
                btn.SimulateHoldProgressForTest(600);
                if (confirmed != 0 || Math.Abs(btn.HoldProgress - 0.5) > 0.01)
                    throw new InvalidOperationException("HoldToCloseButton must NOT fire at 600ms.");
                if (!btn.IsHolding || btn.DisplayedText != "Maintenir")
                    throw new InvalidOperationException("HoldToCloseButton must display 'Maintenir' while holding, got '" + btn.DisplayedText + "'.");
                btn.SimulateHoldProgressForTest(0); // early release resets
                if (confirmed != 0 || btn.HoldProgress > 0.001 || btn.IsHolding || btn.DisplayedText != "Clore")
                    throw new InvalidOperationException("Early release must reset hold progress and restore 'Clore'.");
                btn.SimulateHoldProgressForTest(1200);
                if (confirmed != 1 || btn.IsHolding || btn.DisplayedText != "Clore")
                    throw new InvalidOperationException("HoldToCloseButton must fire once at 1200ms and restore 'Clore'.");
            }

            // Invite URL extraction
            if (LiveRestExtras.ExtractInviteCode("https://example.invalid/?join=aps-7k2m") != "APS-7K2M")
                throw new InvalidOperationException("Failed to extract invite code from ?join= URL.");

            // OneShotJoinDialog & QrCodePopupDialog construction smoke
            using (ApsilFonts fonts = new ApsilFonts())
            using (OneShotJoinDialog d1 = new OneShotJoinDialog(new PendingJoinResult { HasPending = true, InviteCode = "APS-7K2M", Profile = "quick_squad", DataMode = "full_telemetry", AllowLocalLiveRec = true }, "Mav", "fr", false, fonts))
            using (QrCodePopupDialog d2 = new QrCodePopupDialog("APS-7K2M", "fr", false, fonts))
            {
                if (d1.Controls.Count < 8 || d2.Controls.Count < 4)
                    throw new InvalidOperationException("Modal dialogs missing expected controls.");
            }
        }
#endif
    }
}

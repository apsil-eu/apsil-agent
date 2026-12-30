using System;
using System.Drawing;
using System.IO;
using Apsil.Agent.Common;
using Apsil.Agent.App.Overlay;
using Apsil.Agent.App.Theme;
using Apsil.Agent.App.SoloHud;

namespace Apsil.Agent.Tests
{
    public static class V073CoreAndScaleTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V073.PublicLocalCapturePolicyLocksAutoSplitAndDisablesRamReplay", TestPublicLocalCapturePolicy);
            ctx.Run("V073.OverlayAutoScaleAndStatusPill4K", TestOverlayAutoScaleAndStatusPill4K);
            ctx.Run("V073.UserCfgMultiChannelDiscovery", TestUserCfgMultiChannelDiscovery);
            ctx.Run("V073.SoloHudContextResolverHandlesAllQtStatesAndModeBadges", TestSoloHudQtAndModeBadges);
        }

        private static void TestPublicLocalCapturePolicy()
        {
            ClientConfig cfg = new ClientConfig();
            cfg.Output.AutoSplitOnMainMenu = false;
            cfg.Output.InstantReplayMode = true;
            cfg.Output.InstantReplaySeconds = 300;

            // public-local locks AutoSplit=true and disables InstantReplay
            ExtensionHost.ApplyProfileCapturePolicy(cfg, false);
            if (!cfg.Output.AutoSplitOnMainMenu)
                throw new InvalidOperationException("public-local must force AutoSplitOnMainMenu = true.");
            if (cfg.Output.InstantReplayMode)
                throw new InvalidOperationException("public-local must force InstantReplayMode = false.");

            // full-lab keeps user choices intact
            cfg.Output.AutoSplitOnMainMenu = false;
            cfg.Output.InstantReplayMode = true;
            ExtensionHost.ApplyProfileCapturePolicy(cfg, true);
            if (cfg.Output.AutoSplitOnMainMenu)
                throw new InvalidOperationException("full-lab must allow AutoSplitOnMainMenu = false.");
            if (!cfg.Output.InstantReplayMode)
                throw new InvalidOperationException("full-lab must allow InstantReplayMode = true.");

            // Verify UiScale normalization & OverlayConfig.GlobalScale clamping
            if (Math.Abs(UiScale.NormalizeUserScale(0.0) - 1.0) > 0.001)
                throw new InvalidOperationException("UiScale 0.0 (Auto) must normalize to 1.0.");
            if (Math.Abs(UiScale.NormalizeUserScale(0.5) - UiScale.MinUserScale) > 0.001)
                throw new InvalidOperationException("UiScale below min must clamp to MinUserScale.");
            if (Math.Abs(UiScale.NormalizeUserScale(2.5) - UiScale.MaxUserScale) > 0.001)
                throw new InvalidOperationException("UiScale above max must clamp to MaxUserScale.");

            cfg.Overlay.GlobalScale = 5.0;
            cfg.Ui.UiScale = 2.0;
            cfg.NormalizeAndClamp();
            if (cfg.Overlay.GlobalScale > 1.601 || cfg.Overlay.GlobalScale < 0.749)
                throw new InvalidOperationException("Overlay.GlobalScale must clamp to [0.75, 1.60], got " + cfg.Overlay.GlobalScale);
            if (cfg.Ui.UiScale > 1.301)
                throw new InvalidOperationException("Ui.UiScale must clamp to <= 1.30, got " + cfg.Ui.UiScale);
        }

        private static void TestOverlayAutoScaleAndStatusPill4K()
        {
            float s1080 = OverlayRenderContext.ComputeAutoScale(new Rectangle(0, 0, 1920, 1080));
            float s1440 = OverlayRenderContext.ComputeAutoScale(new Rectangle(0, 0, 2560, 1440));
            float s3440 = OverlayRenderContext.ComputeAutoScale(new Rectangle(0, 0, 3440, 1440));
            float s4k = OverlayRenderContext.ComputeAutoScale(new Rectangle(0, 0, 3840, 2160));
            float sTiny = OverlayRenderContext.ComputeAutoScale(new Rectangle(0, 0, 800, 600));

            if (Math.Abs(s1080 - 1.0f) > 0.01f) throw new InvalidOperationException("1080p scale expected 1.0, got " + s1080);
            if (Math.Abs(s1440 - 1.333f) > 0.02f) throw new InvalidOperationException("1440p scale expected ~1.33, got " + s1440);
            if (Math.Abs(s3440 - 1.333f) > 0.02f) throw new InvalidOperationException("3440x1440 scale expected ~1.33, got " + s3440);
            if (Math.Abs(s4k - 2.0f) > 0.01f) throw new InvalidOperationException("4K scale expected 2.0, got " + s4k);
            if (Math.Abs(sTiny - 0.85f) > 0.01f) throw new InvalidOperationException("Tiny scale expected clamp 0.85, got " + sTiny);

            // Render StatusPillLayer across 1080p and 4K with global scale 0.8x and 1.5x
            double[] globals = { 0.8, 1.0, 1.5 };
            Size[] screens = { new Size(1920, 1080), new Size(3840, 2160) };
            using (StatusPillLayer pill = new StatusPillLayer())
            {
                for (int si = 0; si < screens.Length; si++)
                {
                    Size sz = screens[si];
                    float autoScale = OverlayRenderContext.ComputeAutoScale(new Rectangle(Point.Empty, sz));
                    for (int gi = 0; gi < globals.Length; gi++)
                    {
                        float eff = autoScale * (float)globals[gi];
                        using (Bitmap bmp = new Bitmap(sz.Width, Math.Min(240, sz.Height)))
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            OverlayRenderContext ctx = new OverlayRenderContext
                            {
                                ScreenBounds = new Rectangle(Point.Empty, sz),
                                HostOrigin = Point.Empty,
                                FrameSize = bmp.Size,
                                EffectiveScale = eff,
                                OverlayOpacity = 0.9,
                                Language = "fr",
                                Zones = new OverlayZoneRegistry(),
                                Snapshot = new PipelineSnapshot
                                {
                                    IsRunning = true,
                                    CaptureHz = 30.0,
                                    GrpcHz = 20.0,
                                    OcrOk = true
                                }
                            };
                            pill.Render(g, ctx);
                            if (pill.LastBoundsLocal.Width <= 0 || pill.LastBoundsLocal.Height <= 0)
                                throw new InvalidOperationException("StatusPill failed to render at " + sz + " scale=" + eff);
                        }
                    }
                }
            }
        }

        private static void TestUserCfgMultiChannelDiscovery()
        {
            string tmpRoot = Path.Combine(Path.GetTempPath(), "apsil_sc_channels_" + Guid.NewGuid().ToString("N"));
            try
            {
                string scBase = Path.Combine(tmpRoot, "StarCitizen");
                string dirTech = Path.Combine(scBase, "TECH-PREVIEW");
                string dirEptu = Path.Combine(scBase, "EPTU");
                string dirPtu = Path.Combine(scBase, "PTU");
                string dirLive = Path.Combine(scBase, "LIVE");
                Directory.CreateDirectory(dirTech);
                Directory.CreateDirectory(dirEptu);
                Directory.CreateDirectory(dirPtu);
                Directory.CreateDirectory(dirLive);

                string[] found = StarCitizenUserCfgHelper.FindCandidateChannelDirectories(new string[] { scBase });
                if (found.Length < 4)
                    throw new InvalidOperationException("Expected 4 discovered SC channels, got " + found.Length);
                if (!found[0].EndsWith(Path.DirectorySeparatorChar + "LIVE", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("LIVE must be prioritized first, got: " + found[0]);

                bool hasTech = false, hasPtu = false, hasEptu = false;
                for (int i = 0; i < found.Length; i++)
                {
                    if (found[i].EndsWith(Path.DirectorySeparatorChar + "TECH-PREVIEW", StringComparison.OrdinalIgnoreCase)) hasTech = true;
                    if (found[i].EndsWith(Path.DirectorySeparatorChar + "PTU", StringComparison.OrdinalIgnoreCase)) hasPtu = true;
                    if (found[i].EndsWith(Path.DirectorySeparatorChar + "EPTU", StringComparison.OrdinalIgnoreCase)) hasEptu = true;
                }
                if (!hasTech || !hasPtu || !hasEptu)
                    throw new InvalidOperationException("Expected PTU, EPTU, and TECH-PREVIEW in discovered channel list.");
            }
            finally
            {
                try { Directory.Delete(tmpRoot, true); } catch { }
            }
        }

        private static void TestSoloHudQtAndModeBadges()
        {
            string[] inactiveStates = {
                "", "0", "QUANTUM_TRAVEL_STATE_OFF", "QUANTUM_TRAVEL_STATE_IDLE",
                "QUANTUM_TRAVEL_STATE_UNSPECIFIED", "QUANTUM_TRAVEL_STATE_NONE",
                "DISABLED", "INACTIVE"
            };
            for (int i = 0; i < inactiveStates.Length; i++)
            {
                UnifiedTelemetryFrame f = new UnifiedTelemetryFrame();
                f.Game.State = "IN_GAME";
                f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                f.Vehicle.MasterMode = "SCM";
                f.Vehicle.QtState = inactiveStates[i];
                SoloHudLens lens = SoloHudContextResolver.Resolve(f, SoloHudLensMode.Auto);
                if (lens != SoloHudLens.Dogfight)
                    throw new InvalidOperationException("Expected Dogfight for inactive QtState='" + inactiveStates[i] + "', got " + lens);
            }

            string[] activeStates = {
                "QUANTUM_TRAVEL_STATE_ALIGNING", "QUANTUM_TRAVEL_STATE_SPOOLING",
                "QUANTUM_TRAVEL_STATE_CALIBRATING", "QUANTUM_TRAVEL_STATE_TRAVELING",
                "CALIBRATING 68%", "ENGAGED"
            };
            for (int i = 0; i < activeStates.Length; i++)
            {
                UnifiedTelemetryFrame f = new UnifiedTelemetryFrame();
                f.Game.State = "IN_GAME";
                f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                f.Vehicle.MasterMode = "SCM";
                f.Vehicle.QtState = activeStates[i];
                SoloHudLens lens = SoloHudContextResolver.Resolve(f, SoloHudLensMode.Auto);
                if (lens != SoloHudLens.NavQuantum)
                    throw new InvalidOperationException("Expected NavQuantum for active QtState='" + activeStates[i] + "', got " + lens);
                string badge = SoloHudContextResolver.ResolveModeBadge(f);
                if (badge != "NAV \u00B7 QT")
                    throw new InvalidOperationException("Expected NAV · QT badge for active QtState='" + activeStates[i] + "', got " + badge);
            }

            UnifiedTelemetryFrame turretFrame = new UnifiedTelemetryFrame();
            turretFrame.Actor.OperatorMode = "OPERATOR_MODE_TURRET";
            turretFrame.Vehicle.MasterMode = "SCM";
            if (SoloHudContextResolver.ResolveModeBadge(turretFrame) != "SCM \u00B7 TURRET")
                throw new InvalidOperationException("Expected SCM · TURRET mode badge.");

            UnifiedTelemetryFrame mslFrame = new UnifiedTelemetryFrame();
            mslFrame.Actor.OperatorMode = "OPERATOR_MODE_MISSILE";
            mslFrame.Vehicle.MasterMode = "SCM";
            if (SoloHudContextResolver.ResolveModeBadge(mslFrame) != "SCM \u00B7 MSL")
                throw new InvalidOperationException("Expected SCM · MSL mode badge.");
        }
    }
}

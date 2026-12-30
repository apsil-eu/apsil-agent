using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using Apsil.Agent.App.Audio;
using Apsil.Agent.App.SoloHud;
using Apsil.Agent.App.Theme;
using Apsil.Agent.Common;

namespace Apsil.Agent.Tests
{
    public static class V077W4SoloAndAudioTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V077.SoloHudGraduatedPublicOptInOffByDefault", TestSoloHudPublicOptIn);
            ctx.Run("V077.AvionicPcmSynthesizerValidWavHeadersAndVolumeScaling", TestPcmSynthesizer);
            ctx.Run("V077.AudioAlertControllerOffByDefaultPriorityCooldownsAndPersistence", TestAudioController);
            ctx.Run("V077.AudioAlertControllerAnnunciatorMajTokens", TestAnnunciatorMajTokens);
            ctx.Run("V077.WingetManifestsAndSignPathDistributionFilesValid", delegate { TestDistributionFiles(repoRoot); });
        }

        private static void TestSoloHudPublicOptIn()
        {
            SoloHudConfig cfg = new SoloHudConfig();
            if (cfg.Enabled) throw new InvalidOperationException("SoloHudConfig must default to Enabled = false.");
            SoloHudLayer layer = new SoloHudLayer(cfg);
            if (layer.IsVisible) throw new InvalidOperationException("SoloHudLayer must be hidden by default.");

            using (SoloHudConfigView view = new SoloHudConfigView(cfg, "fr", false, null, new AudioAlertConfig()))
            {
                if (view.CurrentConfig.Enabled) throw new InvalidOperationException("View default SoloHud must be OFF.");
                if (view.CurrentAudioConfig.Enabled) throw new InvalidOperationException("View default Audio alerts must be OFF.");
            }
        }

        private static void TestPcmSynthesizer()
        {
            AvionicAlertKind[] kinds =
            {
                AvionicAlertKind.AllSystemsGo,
                AvionicAlertKind.MissileIncoming,
                AvionicAlertKind.ShieldCritical,
                AvionicAlertKind.HullHit,
                AvionicAlertKind.TerrainPullUp,
                AvionicAlertKind.LowOxygen
            };
            HashSet<string> sigs = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < kinds.Length; i++)
            {
                byte[] zero = AvionicPcmSynthesizer.BuildWavBytes(kinds[i], 0.0);
                if (zero.Length <= AvionicPcmSynthesizer.WavHeaderBytes)
                    throw new InvalidOperationException("WAV too short for " + kinds[i]);
                if (Encoding.ASCII.GetString(zero, 0, 4) != "RIFF" ||
                    Encoding.ASCII.GetString(zero, 8, 4) != "WAVE" ||
                    Encoding.ASCII.GetString(zero, 12, 4) != "fmt " ||
                    Encoding.ASCII.GetString(zero, 36, 4) != "data")
                    throw new InvalidOperationException("Invalid RIFF/WAVE header for " + kinds[i]);

                int dataBytes = BitConverter.ToInt32(zero, 40);
                int riffSize = BitConverter.ToInt32(zero, 4);
                short audioFmt = BitConverter.ToInt16(zero, 20);
                short channels = BitConverter.ToInt16(zero, 22);
                int sr = BitConverter.ToInt32(zero, 24);
                short bps = BitConverter.ToInt16(zero, 34);
                if (dataBytes != zero.Length - 44 || riffSize != zero.Length - 8 ||
                    audioFmt != 1 || channels != 1 || sr != 22050 || bps != 16)
                    throw new InvalidOperationException("Unexpected PCM format fields for " + kinds[i]);

                for (int b = 44; b < zero.Length; b++)
                    if (zero[b] != 0) throw new InvalidOperationException("Volume 0 must produce silence for " + kinds[i]);

                byte[] loud = AvionicPcmSynthesizer.BuildWavBytes(kinds[i], 0.8);
                int maxAmp = 0;
                long energy = 0;
                for (int off = 44; off + 1 < loud.Length; off += 2)
                {
                    int s = Math.Abs(BitConverter.ToInt16(loud, off));
                    if (s > maxAmp) maxAmp = s;
                    energy += s;
                }
                if (maxAmp < 5000) throw new InvalidOperationException("Volume 0.8 amplitude too low for " + kinds[i]);
                sigs.Add(loud.Length + ":" + (energy / 1000));
            }
            if (sigs.Count < 4) throw new InvalidOperationException("Expected distinct waveform signatures across alert kinds.");
        }

        private static void TestAudioController()
        {
            List<AvionicAlertKind> played = new List<AvionicAlertKind>();
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_w4_audio_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string cfgPath = Path.Combine(tmpDir, "audio_alerts.local.json");
                AudioAlertConfig cfg = new AudioAlertConfig();
                if (cfg.Enabled) throw new InvalidOperationException("AudioAlertConfig must default to Enabled = false.");

                using (AudioAlertController ctrl = new AudioAlertController(cfg, cfgPath, delegate(AvionicAlertKind k, byte[] w) { played.Add(k); }))
                {
                    UnifiedTelemetryFrame missileAndLow = new UnifiedTelemetryFrame();
                    missileAndLow.CombatEvents.Add("MISSILE_INCOMING");
                    missileAndLow.CombatEvents.Add("HIT_HULL");
                    missileAndLow.Vehicle.ShieldLevel = 0.15;
                    missileAndLow.Actor.Oxygen = 0.20;

                    // OFF by default -> zero alerts
                    if (ctrl.TriggerPreFlightAllSystemsGo(1000)) throw new InvalidOperationException("Must not play when disabled.");
                    if (ctrl.EvaluateFrame(missileAndLow, true, 1000).HasValue || played.Count != 0)
                        throw new InvalidOperationException("Must not emit telemetry alerts when disabled.");

                    // Enable -> priority order Missile > Terrain > HullHit > Shield > LowO2
                    cfg.Enabled = true;
                    cfg.VolumePct = 70;
                    ctrl.ApplyConfig(cfg);
                    if (!ctrl.TriggerPreFlightAllSystemsGo(2000)) throw new InvalidOperationException("Expected AllSystemsGo cue.");
                    if (ctrl.TriggerPreFlightAllSystemsGo(2500)) throw new InvalidOperationException("Cooldown must suppress repeat AllSystemsGo.");

                    if (ctrl.EvaluateFrame(missileAndLow, true, 3000) != AvionicAlertKind.MissileIncoming)
                        throw new InvalidOperationException("Missile must win highest priority.");
                    // Missile on cooldown -> Terrain next
                    if (ctrl.EvaluateFrame(missileAndLow, true, 3100) != AvionicAlertKind.TerrainPullUp)
                        throw new InvalidOperationException("Terrain must follow Missile when on cooldown.");
                    // Disable HullHit -> Shield next
                    cfg.EnableHullHit = false;
                    ctrl.ApplyConfig(cfg);
                    if (ctrl.EvaluateFrame(missileAndLow, true, 3200) != AvionicAlertKind.ShieldCritical)
                        throw new InvalidOperationException("ShieldLow must follow when HullHit disabled.");
                    if (ctrl.EvaluateFrame(missileAndLow, true, 3300) != AvionicAlertKind.LowOxygen)
                        throw new InvalidOperationException("LowOxygen must be last enabled alert.");

                    // Preview plays cleanly even when disabled
                    cfg.Enabled = false;
                    ctrl.ApplyConfig(cfg);
                    int before = played.Count;
                    ctrl.PreviewAlert(AvionicAlertKind.AllSystemsGo);
                    if (played.Count != before + 1) throw new InvalidOperationException("PreviewAlert must play immediately.");
                }

                // Persistence round-trip
                cfg.Enabled = true;
                cfg.VolumePct = 82;
                cfg.EnableLowOxygen = false;
                AudioAlertConfig.Save(cfgPath, cfg);
                AudioAlertConfig loaded = AudioAlertConfig.LoadOrDefault(cfgPath);
                if (!loaded.Enabled || loaded.VolumePct != 82 || loaded.EnableLowOxygen)
                    throw new InvalidOperationException("AudioAlertConfig round-trip mismatch.");
            }
            finally { try { Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestAnnunciatorMajTokens()
        {
            List<AvionicAlertKind> played = new List<AvionicAlertKind>();
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_maj_audio_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                AudioAlertConfig cfg = new AudioAlertConfig { Enabled = true, VolumePct = 60 };
                using (AudioAlertController ctrl = new AudioAlertController(cfg, Path.Combine(tmpDir, "audio.json"), delegate(AvionicAlertKind k, byte[] w) { played.Add(k); }))
                {
                    UnifiedTelemetryFrame offFrame = new UnifiedTelemetryFrame();
                    offFrame.Combat.AnnMisl = "OFF";
                    offFrame.Combat.AnnHit = "NOM";
                    offFrame.Combat.AnnShld = "MIN";
                    if (ctrl.EvaluateFrame(offFrame, false, 1000).HasValue)
                        throw new InvalidOperationException("OFF/NOM/MIN must not trigger audio alerts.");

                    UnifiedTelemetryFrame majMisl = new UnifiedTelemetryFrame();
                    majMisl.Combat.AnnMisl = "MAJ";
                    if (ctrl.EvaluateFrame(majMisl, false, 2000) != AvionicAlertKind.MissileIncoming)
                        throw new InvalidOperationException("AnnMisl='MAJ' must trigger MissileIncoming.");

                    UnifiedTelemetryFrame majFlashHit = new UnifiedTelemetryFrame();
                    majFlashHit.Combat.AnnHit = "MAJ_F";
                    if (ctrl.EvaluateFrame(majFlashHit, false, 3000) != AvionicAlertKind.HullHit)
                        throw new InvalidOperationException("AnnHit='MAJ_F' must trigger HullHit.");
                }
            }
            finally { try { Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestDistributionFiles(string repoRoot)
        {
            string[] reqFiles =
            {
                @"packaging\signpath\README.md",
                @".github\workflows\release-public.yml",
                @"packaging\winget\Generate-WingetManifests.ps1",
                @"packaging\winget\Apsil.ApsilAgent\Apsil.ApsilAgent.yaml",
                @"packaging\winget\Apsil.ApsilAgent\Apsil.ApsilAgent.installer.yaml",
                @"packaging\winget\Apsil.ApsilAgent\Apsil.ApsilAgent.locale.en-US.yaml",
                @"packaging\winget\Apsil.ApsilAgent\Apsil.ApsilAgent.locale.fr-FR.yaml"
            };
            for (int i = 0; i < reqFiles.Length; i++)
            {
                string full = Path.Combine(repoRoot, reqFiles[i]);
                if (!File.Exists(full)) throw new InvalidOperationException("Missing distribution file: " + reqFiles[i]);
                string txt = File.ReadAllText(full, Encoding.UTF8);
                if (txt.IndexOf("restricted/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    reqFiles[i].IndexOf("signpath", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new InvalidOperationException("Unexpected restricted/ reference in " + reqFiles[i]);
            }
            string inst = File.ReadAllText(Path.Combine(repoRoot, @"packaging\winget\Apsil.ApsilAgent\Apsil.ApsilAgent.installer.yaml"), Encoding.UTF8);
            if (inst.IndexOf("ManifestVersion: 1.6.0", StringComparison.Ordinal) < 0 ||
                inst.IndexOf("Microsoft.DotNet.DesktopRuntime.10", StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("Winget installer manifest missing required 1.6.0 or .NET 10 dependency.");
        }
    }
}

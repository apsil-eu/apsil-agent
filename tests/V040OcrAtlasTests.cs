using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using Apsil.Agent.Common;
using Apsil.Agent.Ocr;
using Apsil.Agent.Pipeline;

namespace Apsil.Agent.Tests
{
    // Cleaned in v0.5.0 (Gate G6) & v0.6.2: pure Auto-Atlas, GlyphGeometry/GlyphFeatureMap purged.
    public static class V040OcrAtlasTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("OcrConfig.RoundTripAndDefaults", delegate()
            {
                TestOcrConfigRoundTrip();
            });

            ctx.Run("Filter.PlanetCoarseFallbackAndCamPosPrior", delegate()
            {
                TestPlanetCoarseFallbackAndCamPosPrior();
            });

            ctx.Run("Filter.StaleBaselineResync", delegate()
            {
                TestStaleBaselineResync();
            });
        }

        private static void TestOcrConfigRoundTrip()
        {
            ClientConfig cfg = new ClientConfig();
            cfg.Ocr.EngineMode = "WinRtOnly";

            string json = JsonUtil.SerializePretty(cfg.ToJsonObject());
            ClientConfig parsed = ClientConfig.FromJsonObject(JsonUtil.ParseObject(json));
            AssertEqual("WinRtOnly", parsed.Ocr.EngineMode, "EngineMode round-trip");

            // Legacy JSON containing purged EnableRetryOnGlitch must be ignored cleanly.
            ClientConfig legacy = ClientConfig.FromJsonObject(JsonUtil.ParseObject("{\"Ocr\":{\"EngineMode\":\"MiniCnn\",\"EnableRetryOnGlitch\":true}}"));
            AssertEqual("MiniCnn", legacy.Ocr.EngineMode, "Legacy EnableRetryOnGlitch ignored cleanly");
        }

        private static void TestPlanetCoarseFallbackAndCamPosPrior()
        {
            string[] lines = new string[]
            {
                "Zone: OOC_Stanton_2a_Cellin Pos: 11.4902km -420.1939km 200.3463km",
                "CamPos Planet Zone: 11493.44 -420198.32 200846.86"
            };
            DisplayInfoSnapshot snap = DisplayInfoParser.ParseLines(lines);
            AssertEqual("PLANET_FIXED", snap.WorldFrame, "Primary frame should be PLANET_FIXED");
            AssertTrue(snap.PlanetCoarsePosM != null, "PlanetCoarsePosM must be preserved alongside PLANET_FIXED");
            AssertClose(200346.30, snap.PlanetCoarsePosM.Z, 0.01, "PlanetCoarsePosM Z preserved");

            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5);
            bool rej;
            Vec3 pos, vel;
            double? spd;
            filter.Apply("PLANET_FIXED", new Vec3(11485.0, -420193.0, 200341.0), "Cellin", 100.0, 145.0, 20.0, null, 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Baseline accepted");

            filter.Apply(snap.WorldFrame, snap.WorldPosM, "Cellin", 133.0, 145.0, 20.0, null, 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(rej, "Glitched CamPos Z (+500m) rejected");

            Vec3 altPos, altVel;
            double? altSpd;
            bool altOk = filter.TryAcceptAlternate("PLANET_COARSE", snap.PlanetCoarsePosM, "Cellin", 133.0, 145.0, 20.0, null, 1.0, out altPos, out altVel, out altSpd);
            AssertTrue(altOk, "Clean same-frame PLANET_COARSE fallback should be accepted");
            AssertClose(200346.30, altPos.Z, 0.01, "Fallback Z matches PLANET_COARSE");
            AssertTrue(altVel != null && altSpd.HasValue, "Fallback computes valid velocity");

            bool badAlt = filter.TryAcceptAlternate("PLANET_COARSE", new Vec3(11490.20, -420193.90, 200999.0), "Cellin", 166.0, 145.0, 20.0, null, 1.0, out altPos, out altVel, out altSpd);
            AssertTrue(!badAlt, "Glitched alternate should be rejected");

            OcrConfig defCfg = new OcrConfig();
            AssertTrue(!defCfg.SaveOcrDebugCrops, "SaveOcrDebugCrops defaults to false");
            defCfg.SaveOcrDebugCrops = true;
            OcrConfig round = OcrConfig.FromJsonObject(defCfg.ToJsonObject());
            AssertTrue(round.SaveOcrDebugCrops, "SaveOcrDebugCrops round-trips true");
        }

        private static void TestStaleBaselineResync()
        {
            PhysicsOutlierFilter filter = new PhysicsOutlierFilter(1.5, 5);
            bool rej;
            Vec3 pos, vel;
            double? spd;

            filter.Apply("PLANET_FIXED", new Vec3(1000.0, 2000.0, 3000.0), "planet", 0.0, 0.0, 20.0, null, 1.0, out rej, out pos, out vel, out spd);
            AssertTrue(!rej, "Baseline accepted");

            for (int i = 1; i <= 6; i++)
            {
                filter.Apply("PLANET_FIXED", new Vec3(6000.0, 2000.0, 3000.0), "planet", i * 33.0, 0.0, 20.0, null, 1.0, out rej, out pos, out vel, out spd);
                AssertTrue(rej, "Normal-cadence digit glitch must remain rejected at frame " + i);
            }

            double baseT = 5000.0;
            bool resynced = false;
            for (int i = 0; i < 6; i++)
            {
                filter.Apply("PLANET_FIXED", new Vec3(6000.0, 2000.0, 3000.0), "planet", baseT + i * 33.0, 0.0, 20.0, null, 1.0, out rej, out pos, out vel, out spd);
                if (!rej)
                {
                    resynced = true;
                    break;
                }
            }
            AssertTrue(resynced, "Stale baseline (dt > 2.5s) must resync cleanly after consecutive rejects");
            AssertClose(6000.0, pos.X, 0.01, "Resynced X matches new position");
        }

        private static void AssertTrue(bool cond, string message)
        {
            if (!cond) throw new InvalidOperationException("Assertion failed: " + message);
        }

        private static void AssertEqual(string expected, string actual, string label)
        {
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(label + ": expected '" + expected + "', got '" + actual + "'");
            }
        }

        private static void AssertClose(double expected, double actual, double tol, string label)
        {
            if (Math.Abs(expected - actual) > tol)
            {
                throw new InvalidOperationException(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: expected {1}, got {2} (tol {3})",
                    label, expected, actual, tol));
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Apsil.Agent.Common;
using Apsil.Agent.Extensions;
using Apsil.Agent.App.Theme;
#if BUILD_FULL_LAB
using Apsil.Agent.Extensions.Debrief;
#endif

namespace Apsil.Agent.Tests
{
    public static class V076W3DebriefShareTests
    {
        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("V076.PublicLocalHidesSignedDebriefAndCertBadge", TestProfileGating);
#if BUILD_FULL_LAB
            ctx.Run("V076.InstallKeyStoreDpapiRoundTripAndNoPlaintextPrivateKey", TestInstallKeyStoreDpapi);
            ctx.Run("V076.DebriefV1AllowlistStripsClientShardAndPrivateFields", TestDebriefV1Allowlist);
            ctx.Run("V076.PostSessionGuardAnd30DayExpiryCap", TestPostSessionAndExpiryCap);
            ctx.Run("V076.EndToEndSignVerifyTamperExpiryAndConsentDialog", TestEndToEndSignVerifyAndDialog);
#endif
        }

        private static void TestProfileGating()
        {
            IAgentExtension[] exts = ExtensionRegistry.CreateExtensions();
            bool hasSigned = ExtensionHost.SupportsSignedDebrief(exts);
            bool warn;
            string badge = ExtensionHost.GetHeaderCertBadge(exts, "fr", out warn);
#if BUILD_FULL_LAB
            if (!hasSigned) throw new InvalidOperationException("full-lab must enable SupportsSignedDebrief.");
            if (string.IsNullOrEmpty(badge)) throw new InvalidOperationException("full-lab must expose a header cert badge.");
#else
            if (hasSigned) throw new InvalidOperationException("public-local must NOT expose SupportsSignedDebrief.");
            if (!string.IsNullOrEmpty(badge)) throw new InvalidOperationException("public-local must hide header cert badge.");
            ShareExportResult r = ExtensionHost.ExportSignedDebrief(exts, null, "x.apreplay", new ClientConfig(), false);
            if (r == null || r.Success) throw new InvalidOperationException("public-local must reject ExportSignedDebrief.");
#endif
        }

#if BUILD_FULL_LAB
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private static string MintTestCert(ECDsa rootEc, string rootKid, string installX, string installY, string installKid, DateTime issuedUtc, DateTime expiresUtc)
        {
            string hJson = JsonUtil.Serialize(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["alg"] = "ES256",
                ["typ"] = "apsil_install_cert/1",
                ["kid"] = rootKid
            });
            string pJson = JsonUtil.Serialize(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["schema"] = "apsil_install_cert/1",
                ["iss"] = DebriefShareExporter.ExpectedIss,
                ["aud"] = DebriefShareExporter.ExpectedAud,
                ["sub"] = "install:" + installKid,
                ["kid"] = installKid,
                ["iat"] = new DateTimeOffset(issuedUtc.ToUniversalTime()).ToUnixTimeSeconds(),
                ["exp"] = new DateTimeOffset(expiresUtc.ToUniversalTime()).ToUnixTimeSeconds(),
                ["jwk"] = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["kty"] = "EC",
                    ["crv"] = "P-256",
                    ["x"] = installX,
                    ["y"] = installY
                }
            });
            string h = DebriefInstallKeyStore.Base64UrlEncode(Utf8.GetBytes(hJson));
            string p = DebriefInstallKeyStore.Base64UrlEncode(Utf8.GetBytes(pJson));
            byte[] sig = rootEc.SignData(Utf8.GetBytes(h + "." + p), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return h + "." + p + "." + DebriefInstallKeyStore.Base64UrlEncode(sig);
        }

        private static void WriteSyntheticReplay(string path)
        {
            UnifiedTelemetryFrame f = new UnifiedTelemetryFrame
            {
                FrameSeq = 1,
                TimestampUtc = "2026-12-26T02:00:00Z",
                MonotonicMs = 100.0
            };
            f.Identity.PlayerName = "RealSecretHandle";
            f.Identity.ClientId = "secret-client-id-999";
            f.Identity.ShardId = "eu1b-private-shard";
            f.Game.State = "GAME_STATE_IN_GAME";
            f.Game.GameMode = "SC_Default";
            f.Game.ShardName = "eu1b_shard_name";
            f.Location.WorldFrame = "PLANET_FIXED";
            f.Location.Planet = "Daymar";
            f.Location.WorldPosM = new Vec3(100, 200, 300);
            f.Location.WorldPosRawM = new Vec3(111, 222, 333);
            f.Location.Jurisdiction = "Crusader Security";
            f.Location.Hierarchy = new List<string> { "SolarSystem", "Stanton" };
            f.Movement.GrpcSpeedMps = 180.0;
            f.Vehicle.Name = "ANVL_Arrow";
            f.Vehicle.Health = 0.85;
            f.CombatEvents.Add("HIT_SHIELD");

            using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(path, 60, true))
            {
                sink.OnFrame(f);
                sink.Flush();
            }
        }

        private static void TestInstallKeyStoreDpapi()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_w3_ks_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string keyPath = Path.Combine(tmpDir, "debrief_key.local.json");
                string kid1, pubX1;
                using (DebriefInstallKeyStore ks1 = new DebriefInstallKeyStore(keyPath))
                {
                    ks1.EnsureKeyPair();
                    kid1 = ks1.KeyId;
                    pubX1 = ks1.PublicX;
                    if (kid1.Length != 16) throw new InvalidOperationException("Expected 16-hex key id.");
                    bool warn;
                    if (ks1.FormatCertBadge("fr", DateTime.UtcNow, out warn) != "Cert --" || !warn)
                        throw new InvalidOperationException("Unprovisioned cert badge must warn Cert --.");
                }

                string rawJson = File.ReadAllText(keyPath, Utf8);
                if (rawJson.IndexOf("dpapi:", StringComparison.Ordinal) < 0)
                    throw new InvalidOperationException("Private key must be DPAPI-protected on disk.");
                if (rawJson.IndexOf("BEGIN PRIVATE KEY", StringComparison.OrdinalIgnoreCase) >= 0)
                    throw new InvalidOperationException("Plaintext PEM private key leaked on disk.");

                using (DebriefInstallKeyStore ks2 = new DebriefInstallKeyStore(keyPath))
                {
                    ks2.EnsureKeyPair();
                    if (ks2.KeyId != kid1 || ks2.PublicX != pubX1)
                        throw new InvalidOperationException("DPAPI round-trip changed installation keypair.");
                }
            }
            finally { try { Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestDebriefV1Allowlist()
        {
            UnifiedTelemetryFrame src = new UnifiedTelemetryFrame { FrameSeq = 1, TimestampUtc = "2026-12-26T02:00:00Z", GrpcGameTimeUnixMs = 12345L };
            src.Identity.PlayerName = "PrivateName";
            src.Identity.ClientId = "secret-cid";
            src.Identity.ShardId = "secret-sid";
            src.Game.ShardName = "secret-sname";
            src.Location.Jurisdiction = "Crusader Sec";
            src.Location.Hierarchy = new List<string> { "Stanton" };
            src.Location.WorldPosRawM = new Vec3(1, 2, 3);
            src.Look.CamDirRaw = new Vec3(4, 5, 6);
            src.Look.FocalMm = 28.0;
            src.Vehicle.Name = "AEGS_Gladius";
            src.Combat.DecoyCount = 16;

            UnifiedTelemetryFrame f = DebriefShareExporter.FilterToDebriefV1(src, "DebriefAlias", "debrief-001");
            if (f.Identity.PlayerName != "DebriefAlias" || f.Identity.ClientId != null || f.Identity.ShardId != null)
                throw new InvalidOperationException("Identity privacy fields were not stripped.");
            if (f.Game.ShardName != null || f.Location.Jurisdiction != null || f.Location.Hierarchy.Count != 0 || f.Location.WorldPosRawM != null)
                throw new InvalidOperationException("Game/Location private fields were not stripped.");
            if (f.GrpcGameTimeUnixMs.HasValue || f.Look.CamDirRaw != null || f.Look.FocalMm.HasValue)
                throw new InvalidOperationException("Internal gRPC/raw OCR fields leaked.");
            if (f.Vehicle.Name != "AEGS_Gladius" || f.Combat.DecoyCount != 16)
                throw new InvalidOperationException("Allowed debrief_v1 telemetry was unexpectedly dropped.");
        }

        private static void TestPostSessionAndExpiryCap()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_w3_guard_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string srcPath = Path.Combine(tmpDir, "s.apreplay");
                string outPath = Path.Combine(tmpDir, "out.apdebrief");
                WriteSyntheticReplay(srcPath);
                using (ECDsa root = ECDsa.Create(ECCurve.NamedCurves.nistP256))
                using (DebriefInstallKeyStore ks = new DebriefInstallKeyStore(Path.Combine(tmpDir, "k.json")))
                {
                    ks.EnsureKeyPair();
                    ECParameters rPub = root.ExportParameters(false);
                    string rX = DebriefInstallKeyStore.Base64UrlEncode(rPub.Q.X);
                    string rY = DebriefInstallKeyStore.Base64UrlEncode(rPub.Q.Y);
                    string rKid = DebriefInstallKeyStore.ComputeKeyId(rX, rY);
                    DateTime now = DateTime.UtcNow;
                    ks.SetCachedCertForTest(MintTestCert(root, rKid, ks.PublicX, ks.PublicY, ks.KeyId, now.AddMinutes(-5), now.AddDays(90)), rKid, now.AddMinutes(-5), now.AddDays(90));

                    // Post-session guard rejects while capture is running
                    ShareExportResult activeErr = DebriefShareExporter.Export(srcPath, outPath, "Alias", 30, true, ks, now);
                    if (activeErr.Success) throw new InvalidOperationException("Export must fail while capture is active.");

                    // Asking for 365 days is clamped to 30 days max
                    ShareExportResult clamped = DebriefShareExporter.Export(srcPath, outPath, "Alias", 365, false, ks, now);
                    if (!clamped.Success) throw new InvalidOperationException("Export failed: " + clamped.Error);
                    var pkg = JsonUtil.ParseObject(File.ReadAllText(outPath, Utf8));
                    var man = pkg["manifest"] as Dictionary<string, object>;
                    DateTime c = DebriefInstallKeyStore.ParseIsoUtc(man["created_utc"].ToString()).Value;
                    DateTime e = DebriefInstallKeyStore.ParseIsoUtc(man["expires_utc"].ToString()).Value;
                    if ((e - c).TotalDays > 30.01) throw new InvalidOperationException("TTL exceeded 30-day cap: " + (e - c).TotalDays);
                }
            }
            finally { try { Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestEndToEndSignVerifyAndDialog()
        {
            string canon = DebriefShareExporter.CanonicalizeManifestForSigning(new Dictionary<string, object>
            {
                ["z"] = 1,
                ["signature"] = new Dictionary<string, object> { ["alg"] = "ES256" },
                ["a"] = new Dictionary<string, object> { ["d"] = 2, ["c"] = 3 }
            });
            if (canon != "{\"a\":{\"c\":3,\"d\":2},\"z\":1}")
                throw new InvalidOperationException("Canonical JSON mismatch: " + canon);

            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_w3_e2e_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string srcPath = Path.Combine(tmpDir, "match.apreplay");
                string outPath = Path.Combine(tmpDir, "match.apdebrief");
                WriteSyntheticReplay(srcPath);

                using (ECDsa root = ECDsa.Create(ECCurve.NamedCurves.nistP256))
                using (DebriefInstallKeyStore ks = new DebriefInstallKeyStore(Path.Combine(tmpDir, "k.json")))
                {
                    ks.EnsureKeyPair();
                    ECParameters rPub = root.ExportParameters(false);
                    string rX = DebriefInstallKeyStore.Base64UrlEncode(rPub.Q.X);
                    string rY = DebriefInstallKeyStore.Base64UrlEncode(rPub.Q.Y);
                    string rKid = DebriefInstallKeyStore.ComputeKeyId(rX, rY);
                    DateTime now = new DateTime(2026, 12, 26, 2, 0, 0, DateTimeKind.Utc);
                    string cert = MintTestCert(root, rKid, ks.PublicX, ks.PublicY, ks.KeyId, now.AddMinutes(-5), now.AddDays(90));
                    ks.SetCachedCertForTest(cert, rKid, now.AddMinutes(-5), now.AddDays(90));

                    bool warn;
                    string badge = ks.FormatCertBadge("fr", now, out warn);
                    if (badge != "Cert 90j" || warn) throw new InvalidOperationException("Unexpected cert badge: " + badge);

                    ShareExportResult exp = DebriefShareExporter.Export(srcPath, outPath, "WingLead", 7, false, ks, now);
                    if (!exp.Success) throw new InvalidOperationException("Export failed: " + exp.Error);

                    string json = File.ReadAllText(outPath, Utf8);
                    DebriefVerifyResult ok = DebriefShareExporter.VerifyPackageOffline(json, rX, rY, rKid, now.AddDays(1));
                    if (!ok.Ok || ok.Code != "OK") throw new InvalidOperationException("Offline verify failed: " + ok.Code + " " + ok.Error);

                    // Tampered manifest -> SIG_INVALID
                    string badMan = json.Replace("WingLead", "SpooferX");
                    if (DebriefShareExporter.VerifyPackageOffline(badMan, rX, rY, rKid, now.AddDays(1)).Code != "SIG_INVALID")
                        throw new InvalidOperationException("Tampered manifest must fail SIG_INVALID.");

                    // Expired -> EXPIRED
                    if (DebriefShareExporter.VerifyPackageOffline(json, rX, rY, rKid, now.AddDays(8)).Code != "EXPIRED")
                        throw new InvalidOperationException("Expired package must fail EXPIRED.");

                    // Untrusted root -> CERT_UNTRUSTED_ROOT
                    if (DebriefShareExporter.VerifyPackageOffline(json, rX, rY, "0000000000000000", now.AddDays(1)).Code != "CERT_UNTRUSTED_ROOT")
                        throw new InvalidOperationException("Untrusted root must fail CERT_UNTRUSTED_ROOT.");

                    // Optional C# -> Node WebCrypto interop export hook
                    string interopPath = Environment.GetEnvironmentVariable("APSIL_W3_INTEROP_OUT");
                    if (!string.IsNullOrWhiteSpace(interopPath))
                    {
                        Dictionary<string, object> interopObj = new Dictionary<string, object>(StringComparer.Ordinal)
                        {
                            ["package_json"] = json,
                            ["root"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["kid"] = rKid, ["kty"] = "EC", ["crv"] = "P-256", ["x"] = rX, ["y"] = rY },
                            ["now_ms"] = new DateTimeOffset(now.AddDays(1)).ToUnixTimeMilliseconds()
                        };
                        File.WriteAllText(interopPath, JsonUtil.Serialize(interopObj), Utf8);
                    }
                }

                // Consent dialog blocks confirm until checkbox ticked
                using (ApsilFonts fonts = new ApsilFonts())
                using (DebriefConsentDialog dlg = new DebriefConsentDialog("WingLead", "Cert 90j", "0123456789abcdef", true, false, "fr", false, fonts))
                {
                    if (dlg.IsConfirmEnabledForTest) throw new InvalidOperationException("Confirm must start disabled.");
                    dlg.SetConsentForTest(true);
                    if (!dlg.IsConfirmEnabledForTest) throw new InvalidOperationException("Confirm must enable after consent.");
                }
            }
            finally { try { Directory.Delete(tmpDir, true); } catch { } }
        }
#endif
    }
}

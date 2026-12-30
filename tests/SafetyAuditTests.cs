using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Apsil.Agent.Common;
using Apsil.Agent.Telemetry;

namespace Apsil.Agent.Tests
{
    public static class SafetyAuditTests
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private static string ForbiddenActionName()
        {
            return "Trigger" + "Game" + "Action";
        }

        private static string ForbiddenRpcPath()
        {
            return "/sc.game.telemetry.v1.GameTelemetryService/" + ForbiddenActionName();
        }

        private static string[] ForbiddenMemoryAndHookApis()
        {
            return new string[]
            {
                "Open" + "Process",
                "ReadProcess" + "Memory",
                "WriteProcess" + "Memory",
                "VirtualAlloc" + "Ex",
                "CreateRemote" + "Thread",
                "SetWindows" + "HookEx",
                "NtReadVirtual" + "Memory",
                "De" + "tours",
                "Min" + "Hook"
            };
        }

        private static string[] ForbiddenPrivilegeAndRegistryPatterns()
        {
            return new string[]
            {
                "require" + "Administrator",
                "\"run" + "as\"",
                "'run" + "as'",
                "Registry.SetValue",
                "Registry.CurrentUser",
                "Registry.LocalMachine",
                "Registry.ClassesRoot",
                "SetSystem" + "Time",
                "SetLocal" + "Time"
            };
        }

        public static void RunAll(TestRunnerContext ctx, string repoRoot)
        {
            ctx.Run("SafetyAudit.StaticSourceAndScriptScan", delegate()
            {
                VerifyStaticScan(repoRoot);
            });

            ctx.Run("SafetyAudit.SecretsAndSessionLogClean", delegate()
            {
                VerifySecretsAndSessionLogClean(repoRoot);
            });

            ctx.Run("SafetyAudit.H2GrpcClientRejectsForbiddenRpcPath", delegate()
            {
                VerifyClientRejectsForbiddenPaths();
            });

            ctx.Run("SafetyAudit.GrpcErrorRedaction", delegate()
            {
                VerifyGrpcErrorRedaction();
            });

            ctx.Run("SafetyAudit.DecompressGrpcPayloadCap", delegate()
            {
                VerifyDecompressGrpcPayloadCap();
            });

            ctx.Run("SafetyAudit.ViewerOfflineZeroExternalUrls", delegate()
            {
                VerifyViewerOfflineZeroExternalUrls(repoRoot);
            });

            ctx.Run("SafetyAudit.DpapiRoundTripAndNoPlaintextJson", delegate()
            {
                VerifyDpapiRoundTripAndNoPlaintextJson();
            });

            ctx.Run("SafetyAudit.SourceIsolationCheck", delegate()
            {
                VerifySourceIsolationCheck(repoRoot);
            });

            ctx.Run("SafetyAudit.BinaryReplayAntiBomb64MiB", delegate()
            {
                VerifyBinaryReplayAntiBomb64MiB();
            });

            ctx.Run("SafetyAudit.OcrOnlyExportZeroGrpcLeak", delegate()
            {
                VerifyOcrOnlyExportZeroGrpcLeak();
            });
        }

        private static void VerifyStaticScan(string repoRoot)
        {
            string srcDir = Path.Combine(repoRoot, "src");
            if (!Directory.Exists(srcDir))
            {
                throw new InvalidOperationException("src directory not found at " + srcDir);
            }

            string forbiddenName = ForbiddenActionName();
            string forbiddenPath = ForbiddenRpcPath();
            string[] forbiddenSymbols = new string[]
            {
                forbiddenPath,
                "Call" + forbiddenName,
                forbiddenName + "Request",
                forbiddenName + "Response",
                forbiddenName + "Status"
            };
            string[] forbiddenApis = ForbiddenMemoryAndHookApis();
            string[] forbiddenPrivReg = ForbiddenPrivilegeAndRegistryPatterns();
            bool sawStrictAllowlistInClient = false;

            string[] csFiles = Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories);
            for (int i = 0; i < csFiles.Length; i++)
            {
                string file = csFiles[i];
                string text = File.ReadAllText(file, Utf8);
                string fileName = Path.GetFileName(file);

                for (int s = 0; s < forbiddenSymbols.Length; s++)
                {
                    if (text.IndexOf(forbiddenSymbols[s], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new InvalidOperationException("Forbidden RPC symbol '" + forbiddenSymbols[s] + "' found in " + file);
                    }
                }

                for (int a = 0; a < forbiddenApis.Length; a++)
                {
                    if (text.IndexOf(forbiddenApis[a], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new InvalidOperationException("Forbidden memory/hook API '" + forbiddenApis[a] + "' found in " + file);
                    }
                }

                for (int p = 0; p < forbiddenPrivReg.Length; p++)
                {
                    if (text.IndexOf(forbiddenPrivReg[p], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new InvalidOperationException("Forbidden privilege/registry pattern '" + forbiddenPrivReg[p] + "' found in " + file);
                    }
                }

                if (text.IndexOf(forbiddenName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new InvalidOperationException("Unexpected reference to '" + forbiddenName + "' in " + file);
                }

                if (string.Equals(fileName, "DeviceFlowAuthClient.cs", StringComparison.OrdinalIgnoreCase))
                {
                    if (text.IndexOf("Passphrase", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        text.IndexOf("H2GrpcClient", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new InvalidOperationException("DeviceFlowAuthClient.cs must stay isolated from local gRPC Passphrase and H2GrpcClient.");
                    }
                }

                if (string.Equals(fileName, "H2GrpcClient.cs", StringComparison.OrdinalIgnoreCase))
                {
                    if (text.IndexOf("ValidateRpcPath", StringComparison.Ordinal) < 0 ||
                        text.IndexOf("TelemetryStreamRpcPath", StringComparison.Ordinal) < 0 ||
                        text.IndexOf("ListTriggerableActionsRpcPath", StringComparison.Ordinal) < 0 ||
                        text.IndexOf("StringComparison.Ordinal", StringComparison.Ordinal) < 0)
                    {
                        throw new InvalidOperationException("H2GrpcClient.cs missing strict allowlist ValidateRpcPath guard.");
                    }
                    sawStrictAllowlistInClient = true;
                }
            }

            if (!sawStrictAllowlistInClient)
            {
                throw new InvalidOperationException("H2GrpcClient.cs was not scanned.");
            }

            string[] psFiles = Directory.GetFiles(repoRoot, "*.ps1", SearchOption.AllDirectories);
            for (int i = 0; i < psFiles.Length; i++)
            {
                string text = File.ReadAllText(psFiles[i], Utf8);
                if (text.IndexOf(forbiddenName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new InvalidOperationException("PowerShell script must not contain literal '" + forbiddenName + "': " + psFiles[i]);
                }
                for (int a = 0; a < forbiddenApis.Length; a++)
                {
                    if (text.IndexOf(forbiddenApis[a], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new InvalidOperationException("Forbidden API '" + forbiddenApis[a] + "' in script: " + psFiles[i]);
                    }
                }
                for (int p = 0; p < forbiddenPrivReg.Length; p++)
                {
                    if (text.IndexOf(forbiddenPrivReg[p], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new InvalidOperationException("Forbidden privilege/registry pattern '" + forbiddenPrivReg[p] + "' in script: " + psFiles[i]);
                    }
                }
            }

            string cfgDir = Path.Combine(repoRoot, "config");
            if (Directory.Exists(cfgDir))
            {
                string[] cfgFiles = Directory.GetFiles(cfgDir, "*", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < cfgFiles.Length; i++)
                {
                    string text = File.ReadAllText(cfgFiles[i], Utf8);
                    if (text.IndexOf(forbiddenName, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new InvalidOperationException("Config file must not reference forbidden RPC: " + cfgFiles[i]);
                    }
                    for (int a = 0; a < forbiddenApis.Length; a++)
                    {
                        if (text.IndexOf(forbiddenApis[a], StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            throw new InvalidOperationException("Config file must not reference forbidden API: " + cfgFiles[i]);
                        }
                    }
                }
            }
        }

        private static void VerifySecretsAndSessionLogClean(string repoRoot)
        {
            string exampleCfg = Path.Combine(Path.Combine(repoRoot, "config"), "client.example.json");
            if (!File.Exists(exampleCfg))
            {
                throw new InvalidOperationException("Missing config/client.example.json at " + exampleCfg);
            }
            string exText = File.ReadAllText(exampleCfg, Utf8);
            Dictionary<string, object> exObj = JsonUtil.ParseObject(exText);
            ClientConfig parsed = ClientConfig.FromJsonObject(exObj);
            string pass = parsed.Grpc != null ? (parsed.Grpc.Passphrase ?? string.Empty) : string.Empty;
            if (!string.IsNullOrEmpty(pass) &&
                !string.Equals(pass, "<YOUR_PASSPHRASE_FROM_SC_OPTIONS>", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("config/client.example.json appears to contain a non-placeholder passphrase!");
            }

            string sessionLog = Path.Combine(Path.Combine(repoRoot, "captures"), "session.log");
            if (File.Exists(sessionLog))
            {
                string logText = File.ReadAllText(sessionLog, Utf8);
                if (logText.IndexOf(ForbiddenActionName(), StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new InvalidOperationException("captures/session.log contains forbidden RPC name.");
                }
                if (logText.IndexOf("Bearer ", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new InvalidOperationException("captures/session.log leaked Authorization Bearer token.");
                }
                if (logText.IndexOf("Passphrase", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    logText.IndexOf("Passphrase=", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new InvalidOperationException("captures/session.log appears to log passphrase value.");
                }
            }
        }

        private static void VerifyClientRejectsForbiddenPaths()
        {
            // Verify allowlisted read-only paths pass
            H2GrpcClient.ValidateRpcPath(H2GrpcClient.TelemetryStreamRpcPath);
            H2GrpcClient.ValidateRpcPath(H2GrpcClient.ListTriggerableActionsRpcPath);

            string forbiddenPath = ForbiddenRpcPath();
            string[] badPaths = new string[]
            {
                forbiddenPath,
                forbiddenPath.ToLowerInvariant(),
                forbiddenPath.ToUpperInvariant(),
                "/other.Service/" + ForbiddenActionName(),
                "/sc.game.telemetry.v1.GameTelemetryService/Trigger%47ameAction",
                "/sc.game.telemetry.v1.GameTelemetryService/UnknownRpc",
                "/sc.game.telemetry.v1.GameTelemetryService/TelemetryStream?extra=1",
                "/arbitrary/write"
            };

            for (int i = 0; i < badPaths.Length; i++)
            {
                bool threw = false;
                try
                {
                    H2GrpcClient.ValidateRpcPath(badPaths[i]);
                }
                catch (InvalidOperationException)
                {
                    threw = true;
                }
                if (!threw)
                {
                    throw new InvalidOperationException("ValidateRpcPath did not reject forbidden path: " + badPaths[i]);
                }
            }

            using (H2GrpcClient client = new H2GrpcClient("127.0.0.1", 2942, "test-pass"))
            {
                bool threwUnary = false;
                try
                {
                    client.CallUnary(forbiddenPath, new byte[0], 100);
                }
                catch (InvalidOperationException)
                {
                    threwUnary = true;
                }
                if (!threwUnary)
                {
                    throw new InvalidOperationException("CallUnary did not reject forbidden RPC path.");
                }

                bool threwStream = false;
                try
                {
                    client.CallServerStream(forbiddenPath, new byte[0], delegate(byte[] b) { }, delegate() { return true; });
                }
                catch (InvalidOperationException)
                {
                    threwStream = true;
                }
                if (!threwStream)
                {
                    throw new InvalidOperationException("CallServerStream did not reject forbidden RPC path.");
                }
            }
        }

        private static void VerifyGrpcErrorRedaction()
        {
            string secret = "s3cr3t-passphrase-xyz";
            string raw = "GOAWAY debug: authorization failed for Bearer " + secret + " and Passphrase=" + secret + " and raw=" + secret;
            string redacted = SecretRedactor.Redact(raw, secret);
            if (redacted.IndexOf(secret, StringComparison.Ordinal) >= 0)
            {
                throw new InvalidOperationException("SecretRedactor leaked passphrase.");
            }
            if (redacted.IndexOf("Bearer [REDACTED]", StringComparison.Ordinal) < 0)
            {
                throw new InvalidOperationException("SecretRedactor did not redact Bearer token.");
            }
            if (redacted.IndexOf("Passphrase=[REDACTED]", StringComparison.Ordinal) < 0)
            {
                throw new InvalidOperationException("SecretRedactor did not redact Passphrase= value.");
            }

            string bearerOnly = GrpcTelemetryMonitor.RedactSensitiveText("header bearer other_token_123 invalid", "");
            if (bearerOnly.IndexOf("other_token_123", StringComparison.Ordinal) >= 0)
            {
                throw new InvalidOperationException("RedactSensitiveText did not redact Bearer token when passphrase is empty.");
            }

            string jsonAndForm = "{\"RefreshToken\":\"rt-json-1\",\"refresh_token\":\"rt-snake-2\",\"access_token\":\"at-json-3\",\"client_secret\":\"cs-4\",\"device_code\":\"dc-5\"} device_code=dc-form-6&refresh_token=rt-form-7&access_token=at-form-8&client_secret=cs-form-9";
            string redJson = SecretRedactor.Redact(jsonAndForm, (string)null);
            string[] leakedVals = new string[] { "rt-json-1", "rt-snake-2", "at-json-3", "cs-4", "dc-5", "dc-form-6", "rt-form-7", "at-form-8", "cs-form-9" };
            for (int i = 0; i < leakedVals.Length; i++)
            {
                if (redJson.IndexOf(leakedVals[i], StringComparison.Ordinal) >= 0)
                {
                    throw new InvalidOperationException("SecretRedactor leaked sensitive JSON/form token: " + leakedVals[i]);
                }
            }
        }

        private static void VerifyDecompressGrpcPayloadCap()
        {
            // Small valid gzip payload must still succeed
            byte[] smallPlain = Utf8.GetBytes("hello-grpc-payload");
            byte[] smallCompressed;
            using (MemoryStream ms = new MemoryStream())
            {
                using (GZipStream gz = new GZipStream(ms, CompressionMode.Compress, true))
                {
                    gz.Write(smallPlain, 0, smallPlain.Length);
                }
                smallCompressed = ms.ToArray();
            }
            byte[] roundTrip = H2GrpcClient.DecompressGrpcPayload(smallCompressed, 0, smallCompressed.Length, "gzip");
            if (!string.Equals(Utf8.GetString(roundTrip), "hello-grpc-payload", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Small gzip decompression round-trip failed.");
            }

            // Bomb payload > 64 MiB uncompressed must be rejected
            byte[] chunk = new byte[1024 * 1024];
            byte[] bombCompressed;
            using (MemoryStream ms = new MemoryStream())
            {
                using (GZipStream gz = new GZipStream(ms, CompressionMode.Compress, true))
                {
                    for (int i = 0; i < 65; i++)
                    {
                        gz.Write(chunk, 0, chunk.Length);
                    }
                }
                bombCompressed = ms.ToArray();
            }

            bool rejected = false;
            try
            {
                H2GrpcClient.DecompressGrpcPayload(bombCompressed, 0, bombCompressed.Length, "gzip");
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }
            if (!rejected)
            {
                throw new InvalidOperationException("DecompressGrpcPayload failed to reject >64 MiB payload.");
            }
        }

        private static void VerifyViewerOfflineZeroExternalUrls(string repoRoot)
        {
            string viewerDir = Path.Combine(repoRoot, "viewer");
            if (!Directory.Exists(viewerDir))
            {
                Console.WriteLine("    [Skip] viewer/ not present in this repository (hosted in apsil-web).");
                return;
            }

            string indexHtml = Path.Combine(viewerDir, "index.html");
            if (!File.Exists(indexHtml))
            {
                throw new InvalidOperationException("viewer/index.html not found at " + indexHtml);
            }

            List<string> viewerFiles = new List<string>();
            viewerFiles.AddRange(Directory.GetFiles(viewerDir, "*.html", SearchOption.AllDirectories));
            viewerFiles.AddRange(Directory.GetFiles(viewerDir, "*.css", SearchOption.AllDirectories));
            viewerFiles.AddRange(Directory.GetFiles(viewerDir, "*.js", SearchOption.AllDirectories));

            if (viewerFiles.Count == 0)
            {
                throw new InvalidOperationException("No viewer HTML/CSS/JS files found under " + viewerDir);
            }

            Regex protoRelAttrRegex = new Regex(@"(?:src|href)\s*=\s*[""']\s*//", RegexOptions.IgnoreCase);
            Regex protoRelCssUrlRegex = new Regex(@"url\s*\(\s*[""']?\s*//", RegexOptions.IgnoreCase);
            Regex protoRelQuoteRegex = new Regex(@"[""']\s*//");
            Regex scriptModuleRegex = new Regex(@"<\s*script\b[^>]*\btype\s*=\s*[""']?\s*module\b", RegexOptions.IgnoreCase);
            Regex fetchRegex = new Regex(@"\bfetch\s*\(", RegexOptions.IgnoreCase);
            Regex dynamicImportRegex = new Regex(@"\bimport\s*\(", RegexOptions.IgnoreCase);
            string[] forbiddenViewerTokens = new string[]
            {
                "XMLHttpRequest",
                "WebSocket",
                "EventSource",
                "ws://",
                "wss://",
                "ftp://"
            };
            Regex blockCommentRegex = new Regex(@"/\*[\s\S]*?\*/|<!--[\s\S]*?-->");
            Regex lineCommentRegex = new Regex(@"^\s*//.*$", RegexOptions.Multiline);

            for (int i = 0; i < viewerFiles.Count; i++)
            {
                string file = viewerFiles[i];
                string text = File.ReadAllText(file, Utf8);

                if (text.IndexOf("http://", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new InvalidOperationException("External http:// URL found in viewer file: " + file);
                }
                if (text.IndexOf("https://", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new InvalidOperationException("External https:// URL found in viewer file: " + file);
                }
                if (protoRelAttrRegex.IsMatch(text))
                {
                    throw new InvalidOperationException("Protocol-relative src/href // URL found in viewer file: " + file);
                }
                if (protoRelCssUrlRegex.IsMatch(text))
                {
                    throw new InvalidOperationException("Protocol-relative url(//) found in viewer file: " + file);
                }
                if (protoRelQuoteRegex.IsMatch(text))
                {
                    throw new InvalidOperationException("Protocol-relative quoted // URL string found in viewer file: " + file);
                }
                if (scriptModuleRegex.IsMatch(text))
                {
                    throw new InvalidOperationException("ES module <script type=\"module\"> (incompatible with file://) found in viewer file: " + file);
                }

                string codeOnly = blockCommentRegex.Replace(text, string.Empty);
                codeOnly = lineCommentRegex.Replace(codeOnly, string.Empty);
                if (fetchRegex.IsMatch(codeOnly))
                {
                    throw new InvalidOperationException("fetch() call (incompatible with file://) found in viewer file: " + file);
                }
                if (dynamicImportRegex.IsMatch(codeOnly))
                {
                    throw new InvalidOperationException("Dynamic import() (incompatible with file://) found in viewer file: " + file);
                }
                for (int t = 0; t < forbiddenViewerTokens.Length; t++)
                {
                    if (codeOnly.IndexOf(forbiddenViewerTokens[t], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new InvalidOperationException("Forbidden network/API token '" + forbiddenViewerTokens[t] + "' found in viewer file: " + file);
                    }
                }
            }
        }

        private static void VerifyDpapiRoundTripAndNoPlaintextJson()
        {
            string plainPass = "apsil-dpapi-test-pass-98765";
            string plainRefresh = "apsil-dpapi-refresh-token-abcde";

            string encrypted = DpapiSecretStore.Protect(plainPass);
            if (!DpapiSecretStore.IsProtected(encrypted))
            {
                throw new InvalidOperationException("Protected secret missing dpapi: prefix.");
            }
            if (encrypted.IndexOf(plainPass, StringComparison.Ordinal) >= 0)
            {
                throw new InvalidOperationException("Protected secret contains plaintext.");
            }
            string decrypted = DpapiSecretStore.Unprotect(encrypted);
            if (!string.Equals(plainPass, decrypted, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("DPAPI round-trip mismatch.");
            }

            // Placeholder must stay untouched
            string ph = DpapiSecretStore.Protect(DpapiSecretStore.PlaceholderPassphrase);
            if (!string.Equals(DpapiSecretStore.PlaceholderPassphrase, ph, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Placeholder passphrase should remain unchanged.");
            }

            // Save & reload config JSON: never write plaintext passphrase or refresh token
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_dpapi_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string cfgPath = Path.Combine(tmpDir, "client.local.json");
                ClientConfig cfg = new ClientConfig();
                cfg.Grpc.Passphrase = plainPass;
                cfg.Grpc.RefreshToken = plainRefresh;
                ConfigStore.Save(cfgPath, cfg);

                string rawJson = File.ReadAllText(cfgPath, Utf8);
                if (rawJson.IndexOf(plainPass, StringComparison.Ordinal) >= 0)
                {
                    throw new InvalidOperationException("Saved config JSON leaked plaintext Passphrase!");
                }
                if (rawJson.IndexOf(plainRefresh, StringComparison.Ordinal) >= 0)
                {
                    throw new InvalidOperationException("Saved config JSON leaked plaintext RefreshToken!");
                }
                if (rawJson.IndexOf(DpapiSecretStore.Prefix, StringComparison.Ordinal) < 0)
                {
                    throw new InvalidOperationException("Saved config JSON missing dpapi: encrypted marker.");
                }

                ClientConfig reloaded = ConfigStore.LoadOrDefault(cfgPath);
                if (!string.Equals(plainPass, reloaded.Grpc.Passphrase, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Reloaded DPAPI Passphrase mismatch.");
                }
                if (!string.Equals(plainRefresh, reloaded.Grpc.RefreshToken, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Reloaded DPAPI RefreshToken mismatch.");
                }

                // Legacy plaintext migration on load -> encrypts on next Save
                string legacyPath = Path.Combine(tmpDir, "legacy.local.json");
                File.WriteAllText(legacyPath, "{\"Grpc\":{\"Host\":\"127.0.0.1\",\"Port\":2942,\"Passphrase\":\"" + plainPass + "\"}}", Utf8);
                ClientConfig migrated = ConfigStore.LoadOrDefault(legacyPath);
                if (!string.Equals(plainPass, migrated.Grpc.Passphrase, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Legacy plaintext migration failed on load.");
                }
                ConfigStore.Save(legacyPath, migrated);
                string migratedJson = File.ReadAllText(legacyPath, Utf8);
                if (migratedJson.IndexOf(plainPass, StringComparison.Ordinal) >= 0 ||
                    migratedJson.IndexOf(DpapiSecretStore.Prefix, StringComparison.Ordinal) < 0)
                {
                    throw new InvalidOperationException("Legacy plaintext config was not encrypted on save.");
                }
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private static void VerifySourceIsolationCheck(string repoRoot)
        {
            string srcDir = Path.Combine(repoRoot, "src");
            string[] forbiddenTokens = new string[]
            {
                "restric" + "ted",
                "FEATURE_" + "LIVE_RELAY",
                "FEATURE_" + "UPLOAD_30HZ",
                "FEATURE_" + "DEBRIEF_SHARE",
                "LiveRelay" + "Sink",
                "Extension" + "Bootstrap",
                "FullLab" + "Extension",
                "ApsilFull" + "Lab",
                "DebugProbe" + "Recorder",
                "LabAccess" + "Gate"
            };

            string[] csFiles = Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories);
            for (int i = 0; i < csFiles.Length; i++)
            {
                string text = File.ReadAllText(csFiles[i], Utf8);
                for (int t = 0; t < forbiddenTokens.Length; t++)
                {
                    if (text.IndexOf(forbiddenTokens[t], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new InvalidOperationException(
                            "Isolation violation: forbidden token '" + forbiddenTokens[t] + "' found in " + csFiles[i]);
                    }
                }
            }
        }

        private static void VerifyBinaryReplayAntiBomb64MiB()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_bomb_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string[] extensions = new string[] { ".apreplay" };
                for (int e = 0; e < extensions.Length; e++)
                {
                    string filePath = Path.Combine(tmpDir, "bomb" + extensions[e]);
                    using (FileStream fs = new FileStream(filePath, FileMode.Create, FileAccess.Write))
                    {
                        // 16-byte v4 header with valid APREPLAY magic
                        byte[] header = new byte[16];
                        Array.Copy(BinaryDeltaReplaySink.FileMagic, 0, header, 0, 8);
                        header[8] = 4; // version LE ushort = 4
                        header[9] = 0;
                        fs.Write(header, 0, 16);

                        // 15-byte chunk header declaring uncompressedLen = 65 MiB (> 64 MiB cap)
                        byte[] chunkHeader = new byte[15];
                        uint chunkMagic = BinaryDeltaReplaySink.ChunkMagic;
                        chunkHeader[0] = (byte)(chunkMagic & 0xFF);
                        chunkHeader[1] = (byte)((chunkMagic >> 8) & 0xFF);
                        chunkHeader[2] = (byte)((chunkMagic >> 16) & 0xFF);
                        chunkHeader[3] = (byte)((chunkMagic >> 24) & 0xFF);
                        chunkHeader[4] = 1; // deflate flag
                        chunkHeader[5] = 1; // frameCount = 1
                        chunkHeader[6] = 0;
                        uint bombLen = 65U * 1024U * 1024U;
                        chunkHeader[7] = (byte)(bombLen & 0xFF);
                        chunkHeader[8] = (byte)((bombLen >> 8) & 0xFF);
                        chunkHeader[9] = (byte)((bombLen >> 16) & 0xFF);
                        chunkHeader[10] = (byte)((bombLen >> 24) & 0xFF);
                        chunkHeader[11] = 16; // small storedLen
                        fs.Write(chunkHeader, 0, 15);
                    }

                    bool rejected = false;
                    try
                    {
                        BinaryDeltaReplayReader.ReadAll(filePath);
                    }
                    catch (InvalidDataException)
                    {
                        rejected = true;
                    }
                    if (!rejected)
                    {
                        throw new InvalidOperationException("BinaryDeltaReplayReader failed to reject >64 MiB chunk in " + extensions[e]);
                    }
                }
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private static void VerifyOcrOnlyExportZeroGrpcLeak()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_ocr_share_audit_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string srcPath = Path.Combine(tmpDir, "source.apreplay");
                string dstPath = Path.Combine(tmpDir, "source.share.apreplay");

                UnifiedTelemetryFrame f = new UnifiedTelemetryFrame();
                f.SessionId = "audit-share-001";
                f.FrameSeq = 1UL;
                f.TimestampUtc = "2026-12-24T12:00:00.0000000Z";
                f.MonotonicMs = 100.0;
                f.GrpcGameTimeUnixMs = 1700000000123L;
                f.UniverseTimeUnixMs = 1700000000456L;

                f.SourceStatus.OcrOk = true;
                f.SourceStatus.OcrLatencyMs = 18.5;
                f.SourceStatus.OcrConfidence = 0.94;
                f.SourceStatus.OcrOutlierRejected = true;
                f.SourceStatus.GrpcConnected = true;
                f.SourceStatus.GrpcSeq = 42UL;
                f.SourceStatus.GrpcAgeMs = 12.0;
                f.SourceStatus.IsDuplicatePixelFrame = true;
                f.SourceStatus.OcrPosCtcConf = 0.912;
                f.SourceStatus.OcrCamDirCtcConf = 0.845;
                f.SourceStatus.CamDirGlitchDetected = true;
                f.Look.CamDir = new Vec3(10.0, 2.0, -30.0);
                f.Look.FovDeg = 70.0;
                f.Look.CamDirRaw = new Vec3(15.0, 3.0, -35.0);
                f.Look.FocalMm = 24.5;

                f.Identity.ClientId = "secret-client-id-123";
                f.Identity.ShardId = "eu1b-private-shard";
                f.Identity.PlayerName = "RealPilotHandle";

                f.Location.WorldFrame = "PLANET_FIXED";
                f.Location.WorldPosM = new Vec3(100.0, 200.0, 300.0);
                f.Location.WorldPosRawM = new Vec3(111.0, 222.0, 333.0);
                f.Location.AltitudeM = 500.0;
                f.Location.ElevationM = 120.0;
                f.Location.AglM = 999.0;
                f.Location.Hierarchy = new List<string> { "SolarSystem", "Stanton" };
                f.Location.Jurisdiction = "Crusader Security";
                f.Location.ArmisticeZone = true;

                f.Movement.OcrSpeedMps = 45.0;
                f.Movement.GrpcSpeedMps = 55.0;
                f.Movement.GCurrent = 4.2;
                f.Movement.BoostEngaged = true;

                f.Vehicle.Name = "ANVL_Arrow_1";
                f.Vehicle.Health = 0.8;
                f.Vehicle.ShieldLevel = 0.5;
                f.Vehicle.DoorsOpen = "DOOR_OPEN_STATE_OPENED";
                f.Vehicle.GravityGenerators = true;
                f.Vehicle.LifeSupport = true;

                f.Actor.Locomotion = "ACTOR_LOCOMOTION_STATE_SEATED";
                f.Actor.Health = 95.0;
                f.Actor.HealthMax = 100.0;
                f.Actor.Oxygen = 99.0;
                f.Actor.Gravity = 1.0;
                f.Actor.Pressure = 1.0;

                f.Combat.DecoyCount = 24;
                f.Combat.NoiseCount = 5;
                f.Combat.AnnHit = "ACTIVE";
                f.Combat.WeaponsTotal = 4;
                f.Combat.WeaponsPowered = 4;
                f.Combat.WeaponsReady = 4;
                f.Combat.WeaponPreset = "Default";

                f.Game.State = "GAME_STATE_IN_GAME";
                f.Game.GameMode = "SC_Default";
                f.Game.MenuOpen = false;
                f.Game.ShardName = "eu1b_private";

                f.Events.Add("GAME_EVENT_TYPE_ACTOR_DEAD");
                f.CombatEvents.Add("COMBAT_EVENT_HIT");

                using (BinaryDeltaReplaySink sink = new BinaryDeltaReplaySink(srcPath, 60, true))
                {
                    sink.OnFrame(f);
                    sink.Flush();
                }

                Apsil.Agent.Common.ShareExportResult res = OcrShareExporter.Export(srcPath, dstPath, "ShareAlias");
                if (res == null || !res.Success || res.FrameCount != 1)
                {
                    throw new InvalidOperationException("OcrShareExporter.Export failed: " + (res != null ? res.Error : "null"));
                }

                IList<UnifiedTelemetryFrame> read = BinaryDeltaReplayReader.ReadAll(dstPath);
                if (read == null || read.Count != 1)
                {
                    throw new InvalidOperationException("Expected 1 frame in exported .share.apreplay");
                }

                UnifiedTelemetryFrame o = read[0];
                if (o.GrpcGameTimeUnixMs.HasValue || o.UniverseTimeUnixMs.HasValue)
                    throw new InvalidOperationException("gRPC/universe timestamps leaked.");
                if (o.SourceStatus.GrpcConnected || o.SourceStatus.GrpcSeq.HasValue || o.SourceStatus.GrpcAgeMs.HasValue || o.SourceStatus.OcrOutlierRejected)
                    throw new InvalidOperationException("gRPC SourceStatus fields leaked.");
                if (o.SourceStatus.IsDuplicatePixelFrame != true ||
                    !o.SourceStatus.OcrPosCtcConf.HasValue || Math.Abs(o.SourceStatus.OcrPosCtcConf.Value - 0.90) > 1e-6 ||
                    !o.SourceStatus.OcrCamDirCtcConf.HasValue || Math.Abs(o.SourceStatus.OcrCamDirCtcConf.Value - 0.85) > 1e-6 ||
                    o.SourceStatus.CamDirGlitchDetected != true)
                    throw new InvalidOperationException("Pure OCR v6 SourceStatus metadata was not quantized/preserved.");
                if (o.SourceStatus.OcrLatencyMs != 0.0 || o.SourceStatus.OcrConfidence != 0.0)
                    throw new InvalidOperationException("OcrLatencyMs/OcrConfidence fingerprint must be zeroed on share export.");
                if (string.Equals(o.SessionId, "audit-share-001", StringComparison.Ordinal) || !o.SessionId.StartsWith("share-", StringComparison.Ordinal))
                    throw new InvalidOperationException("Share export must replace SessionId with a fresh random id.");
                if (o.SourceStatus.ClockOffsetMs != 0.0 || !string.Equals(o.SourceStatus.ClockSyncSource, "local_utc", StringComparison.Ordinal))
                    throw new InvalidOperationException("Share export must fold ClockOffsetMs to 0.0 and normalize ClockSyncSource.");
                if (o.TimestampUtc != "2026-12-24T12:00:00.000Z" || o.MonotonicMs != 0.0)
                    throw new InvalidOperationException("Share export must truncate TimestampUtc to ms and rebase MonotonicMs to 0.0.");
                if (o.Look == null || o.Look.CamDirRaw == null ||
                    Math.Abs(o.Look.CamDirRaw.X - 15.0) > 1e-6 ||
                    !o.Look.FocalMm.HasValue || Math.Abs(o.Look.FocalMm.Value - 24.5) > 1e-6)
                    throw new InvalidOperationException("Pure OCR v6 Look metadata was not preserved.");
                if (o.Identity.ClientId != null || o.Identity.ShardId != null)
                    throw new InvalidOperationException("Identity ClientId/ShardId leaked.");
                if (!string.Equals("ShareAlias", o.Identity.PlayerName, StringComparison.Ordinal))
                    throw new InvalidOperationException("PlayerName alias mismatch: " + (o.Identity.PlayerName ?? "<null>"));
                if (o.Location.WorldPosM == null ||
                    Math.Abs(o.Location.WorldPosM.X - 111.0) > 1e-6 ||
                    Math.Abs(o.Location.WorldPosM.Y - 222.0) > 1e-6 ||
                    Math.Abs(o.Location.WorldPosM.Z - 333.0) > 1e-6)
                    throw new InvalidOperationException("WorldPosM was not restored from WorldPosRawM.");
                if (o.Location.WorldPosRawM != null)
                    throw new InvalidOperationException("WorldPosRawM was not cleared.");
                if (!o.Location.AglM.HasValue || Math.Abs(o.Location.AglM.Value - 380.0) > 1e-6)
                    throw new InvalidOperationException("AglM was not recomputed from AltitudeM - ElevationM.");
                if ((o.Location.Hierarchy != null && o.Location.Hierarchy.Count > 0) ||
                    !string.IsNullOrEmpty(o.Location.Jurisdiction) ||
                    o.Location.ArmisticeZone.HasValue)
                    throw new InvalidOperationException("gRPC location metadata leaked.");
                if (o.Movement.GrpcSpeedMps.HasValue || o.Movement.GCurrent.HasValue || o.Movement.BoostEngaged.HasValue)
                    throw new InvalidOperationException("gRPC Movement fields leaked.");
                if (o.Movement.OcrSpeedMps.HasValue || o.Movement.OcrVelocityMps != null)
                    throw new InvalidOperationException("Single-frame share export must not retain pre-export OcrSpeedMps/OcrVelocityMps.");
                if (o.Vehicle != null && (!string.IsNullOrEmpty(o.Vehicle.Name) || o.Vehicle.Health.HasValue || o.Vehicle.ShieldLevel.HasValue || !string.IsNullOrEmpty(o.Vehicle.DoorsOpen) || o.Vehicle.GravityGenerators.HasValue || o.Vehicle.LifeSupport.HasValue))
                    throw new InvalidOperationException("Vehicle section leaked.");
                if (o.Actor != null && (!string.IsNullOrEmpty(o.Actor.Locomotion) || o.Actor.Health.HasValue || o.Actor.HealthMax.HasValue || o.Actor.Oxygen.HasValue || o.Actor.Gravity.HasValue || o.Actor.Pressure.HasValue))
                    throw new InvalidOperationException("Actor section leaked.");
                if (o.Combat != null && (o.Combat.DecoyCount.HasValue || o.Combat.NoiseCount.HasValue || !string.IsNullOrEmpty(o.Combat.AnnHit) || o.Combat.WeaponsTotal.HasValue || o.Combat.WeaponsPowered.HasValue || o.Combat.WeaponsReady.HasValue || !string.IsNullOrEmpty(o.Combat.WeaponPreset)))
                    throw new InvalidOperationException("Combat section leaked.");
                if (o.Game != null && o.Game.HasAnyData)
                    throw new InvalidOperationException("Game section leaked.");
                if ((o.Events != null && o.Events.Count > 0) || (o.CombatEvents != null && o.CombatEvents.Count > 0))
                    throw new InvalidOperationException("Events/CombatEvents leaked.");

                string jsonLine = o.ToJsonLine();
                string[] forbiddenValues = new string[]
                {
                    "secret-client-id-123",
                    "eu1b-private-shard",
                    "RealPilotHandle",
                    "ANVL_Arrow_1",
                    "Crusader Security",
                    "GAME_EVENT_TYPE_ACTOR_DEAD",
                    "COMBAT_EVENT_HIT"
                };
                for (int i = 0; i < forbiddenValues.Length; i++)
                {
                    if (jsonLine.IndexOf(forbiddenValues[i], StringComparison.Ordinal) >= 0)
                    {
                        throw new InvalidOperationException("Exported JSON leaked forbidden value: " + forbiddenValues[i]);
                    }
                }

                // FUNC-A-ENG-002 leak #1: ShipZoneRaw preserved separately from gRPC-enriched ShipZone.
                Apsil.Agent.Pipeline.ShipLocalFilter slf = new Apsil.Agent.Pipeline.ShipLocalFilter();
                string pureOcr1;
                string enriched1 = slf.StabilizeShipZone("AEGS_G1adius_200000999888", "AEGS_Gladius", out pureOcr1);
                if (!string.Equals(enriched1, "AEGS_Gladius_200000999888", StringComparison.Ordinal))
                    throw new InvalidOperationException("Expected enriched ShipZone for full telemetry.");
                if (!string.Equals(pureOcr1, "AEGS_G1adius_200000999888", StringComparison.Ordinal))
                    throw new InvalidOperationException("Pure OCR ShipZone was polluted by gRPC Vehicle.ClassName: " + pureOcr1);
                string pureOcr2;
                slf.StabilizeShipZone("AEGS_G1adius_200000999888", null, out pureOcr2);
                if (pureOcr2.IndexOf("AEGS_Gladius", StringComparison.Ordinal) >= 0)
                    throw new InvalidOperationException("Pure OCR cache leaked gRPC Vehicle.ClassName across frames: " + pureOcr2);

                UnifiedTelemetryFrame zoneLeakFrame = new UnifiedTelemetryFrame();
                zoneLeakFrame.Location.ShipZone = "AEGS_Gladius_200000999888";
                zoneLeakFrame.Location.ShipZoneRaw = "AEGS_G1adius_200000999888";
                // FUNC-A-ENG-002 leak #2: WorldPosRawM restored even when OcrOutlierRejected == false (e.g., gRPC-assisted repair).
                zoneLeakFrame.SourceStatus.OcrOutlierRejected = false;
                zoneLeakFrame.Location.WorldFrame = "PLANET_FIXED";
                zoneLeakFrame.Location.WorldPosM = new Vec3(500.0, 600.0, 700.0);
                zoneLeakFrame.Location.WorldPosRawM = new Vec3(501.0, 601.0, 701.0);
                UnifiedTelemetryFrame strippedRepaired = OcrShareExporter.StripToOcrOnly(zoneLeakFrame, "SafePilot");
                if (!string.Equals(strippedRepaired.Location.ShipZone, "AEGS_G1adius_200000999888", StringComparison.Ordinal) ||
                    strippedRepaired.Location.ShipZoneRaw != null)
                    throw new InvalidOperationException("StripToOcrOnly failed to restore raw OCR ShipZone or clear ShipZoneRaw.");
                if (strippedRepaired.Location.WorldPosM == null ||
                    Math.Abs(strippedRepaired.Location.WorldPosM.X - 501.0) > 1e-6 ||
                    strippedRepaired.Location.WorldPosRawM != null)
                    throw new InvalidOperationException("StripToOcrOnly failed to restore WorldPosRawM when OcrOutlierRejected==false.");

                // Verify WorldPositionFusion records WorldPosRawM on non-rejecting sign-flip/repair modification.
                Apsil.Agent.Pipeline.WorldPositionFusion wpf = new Apsil.Agent.Pipeline.WorldPositionFusion(1.5);
                UnifiedTelemetryFrame uf1 = new UnifiedTelemetryFrame();
                uf1.Location.WorldFrame = "PLANET_FIXED";
                Apsil.Agent.Ocr.DisplayInfoSnapshot s1 = new Apsil.Agent.Ocr.DisplayInfoSnapshot
                {
                    WorldFrame = "PLANET_FIXED",
                    Planet = "stanton4",
                    WorldPosM = new Vec3(-811597.5, 578733.5, -103952.3)
                };
                wpf.ApplyWorldPosition(uf1, s1, true, 120.0, 10.0, null, 1000.0, null);
                UnifiedTelemetryFrame uf2 = new UnifiedTelemetryFrame();
                uf2.Location.WorldFrame = "PLANET_FIXED";
                Apsil.Agent.Ocr.DisplayInfoSnapshot s2 = new Apsil.Agent.Ocr.DisplayInfoSnapshot
                {
                    WorldFrame = "PLANET_FIXED",
                    Planet = "stanton4",
                    WorldPosM = new Vec3(811598.0, 578733.5, -103952.3)
                };
                wpf.ApplyWorldPosition(uf2, s2, true, 120.0, 10.0, null, 1050.0, null);
                if (uf2.SourceStatus.OcrOutlierRejected)
                    throw new InvalidOperationException("Expected sign-flip repair to succeed without outlier rejection.");
                if (uf2.Location.WorldPosRawM == null || Math.Abs(uf2.Location.WorldPosRawM.X - 811598.0) > 1e-6)
                    throw new InvalidOperationException("WorldPositionFusion failed to preserve WorldPosRawM after gRPC-assisted sign-flip repair.");
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }
    }
}

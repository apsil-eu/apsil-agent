using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Apsil.Agent.Common;

namespace Apsil.Agent.Tests
{
    public static class DeviceFlowAuthTests
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static void RunAll(TestRunnerContext ctx)
        {
            ctx.Run("DeviceAuth.AllowlistValidation", TestAllowlistValidation);
            ctx.Run("DeviceAuth.JsonParsingAndRedaction", TestJsonParsingAndRedaction);
            ctx.Run("DeviceAuth.AccountConfigDpapiRoundTrip", TestAccountConfigDpapiRoundTrip);
            ctx.Run("DeviceAuth.LocalHttpEndToEndFlow", TestLocalHttpEndToEndFlow);
        }

        private static void TestAllowlistValidation()
        {
            Uri uri;
            string reason;

            AssertTrue(DeviceFlowAuthClient.TryValidateApiBaseUrl("https://api.apsil.eu", out uri, out reason), "https://api.apsil.eu must be allowed");
            AssertTrue(DeviceFlowAuthClient.TryValidateApiBaseUrl("https://api.apsil.eu/", out uri, out reason), "https://api.apsil.eu/ must be allowed");
            AssertTrue(DeviceFlowAuthClient.TryValidateApiBaseUrl("http://127.0.0.1:5000", out uri, out reason), "loopback http must be allowed for local tests");
            AssertTrue(DeviceFlowAuthClient.TryValidateApiBaseUrl("https://localhost:5001", out uri, out reason), "localhost https must be allowed for local tests");

            AssertTrue(!DeviceFlowAuthClient.TryValidateApiBaseUrl("http://api.apsil.eu", out uri, out reason), "http://api.apsil.eu must be rejected");
            AssertTrue(!DeviceFlowAuthClient.TryValidateApiBaseUrl("https://api.apsil.eu:8443", out uri, out reason), "non-443 port on api.apsil.eu must be rejected");
            AssertTrue(!DeviceFlowAuthClient.TryValidateApiBaseUrl("https://evil.example", out uri, out reason), "external host must be rejected");
            AssertTrue(!DeviceFlowAuthClient.TryValidateApiBaseUrl("https://user:pass@api.apsil.eu", out uri, out reason), "userinfo must be rejected");
            AssertTrue(!DeviceFlowAuthClient.TryValidateApiBaseUrl("https://api.apsil.eu/oauth/device", out uri, out reason), "non-root base path must be rejected");
            AssertTrue(!DeviceFlowAuthClient.TryValidateApiBaseUrl("https://api.apsil.eu/?a=1", out uri, out reason), "query string must be rejected");
            AssertTrue(!DeviceFlowAuthClient.TryValidateApiBaseUrl("https://api.apsil.eu/#frag", out uri, out reason), "fragment must be rejected");

            AssertTrue(DeviceFlowAuthClient.IsSafePortalUrl("https://portal.apsil.eu/"), "portal.apsil.eu root must be allowed");
            AssertTrue(DeviceFlowAuthClient.IsSafePortalUrl("https://portal.apsil.eu/?user_code=ABCD-EFGH"), "portal.apsil.eu user_code URL must be allowed");
            AssertTrue(!DeviceFlowAuthClient.IsSafePortalUrl("http://portal.apsil.eu/"), "http portal URL must be rejected");
            AssertTrue(!DeviceFlowAuthClient.IsSafePortalUrl("https://evil.example/?user_code=ABCD-EFGH"), "external portal URL must be rejected");
            AssertTrue(!DeviceFlowAuthClient.IsSafePortalUrl("cmd.exe"), "non-URL executable must be rejected");
        }

        private static void TestJsonParsingAndRedaction()
        {
            DeviceCodeStartResult start;
            string startJson = "{\"device_code\":\"dev_secret_123\",\"user_code\":\"K7M2-P9QW\",\"verification_uri\":\"https://portal.apsil.eu/\",\"verification_uri_complete\":\"https://portal.apsil.eu/?user_code=K7M2-P9QW\",\"expires_in\":600,\"interval\":5}";
            AssertTrue(DeviceFlowAuthClient.TryParseDeviceStartJson(startJson, out start), "Device start JSON should parse");
            AssertEqual("dev_secret_123", start.DeviceCode, "DeviceCode mismatch");
            AssertEqual("K7M2-P9QW", start.UserCode, "UserCode mismatch");
            AssertEqual(600, start.ExpiresIn, "ExpiresIn mismatch");
            AssertEqual(5, start.IntervalSeconds, "IntervalSeconds mismatch");

            DeviceTokenResult tok;
            string tokJson = "{\"access_token\":\"jwt_access_abc\",\"token_type\":\"Bearer\",\"expires_in\":900,\"refresh_token\":\"rt_secret_xyz\",\"scope\":\"agent:identity\",\"device_id\":\"11111111-1111-1111-1111-111111111111\",\"display_name\":\"Wingman\"}";
            AssertTrue(DeviceFlowAuthClient.TryParseTokenJson(tokJson, out tok), "Token JSON should parse");
            AssertEqual("jwt_access_abc", tok.AccessToken, "AccessToken mismatch");
            AssertEqual("rt_secret_xyz", tok.RefreshToken, "RefreshToken mismatch");
            AssertEqual("Wingman", tok.DisplayName, "DisplayName mismatch");

            string err;
            string desc;
            AssertTrue(DeviceFlowAuthClient.TryParseErrorJson("{\"error\":\"authorization_pending\",\"error_description\":\"Waiting\"}", out err, out desc), "Error JSON should parse");
            AssertEqual("authorization_pending", err, "Error code mismatch");
            AssertEqual("Waiting", desc, "Error description mismatch");

            AccountIdentityResult id;
            AssertTrue(DeviceFlowAuthClient.TryParseIdentityJson("{\"sub\":\"u-1\",\"device_id\":\"d-1\",\"display_name\":\"Wingman\",\"role\":\"tester\",\"scope\":\"agent:identity lab:access\"}", out id), "Identity JSON should parse");
            AssertEqual("u-1", id.UserId, "UserId mismatch");
            AssertEqual("d-1", id.DeviceId, "DeviceId mismatch");
            AssertEqual("Wingman", id.DisplayName, "DisplayName mismatch");
            AssertEqual("tester", id.Role, "Role mismatch");
            AssertEqual("agent:identity lab:access", id.Scope, "Scope mismatch");

            AssertTrue(!DeviceFlowAuthClient.TryParseTokenJson("{\"access_token\":\"only_access\"}", out tok), "Missing refresh_token must fail");
            AssertTrue(!DeviceFlowAuthClient.TryParseDeviceStartJson(new string('a', DeviceFlowAuthClient.MaxResponseBytes + 1), out start), "Oversized payload must fail");

            string leaked = "POST failed with Bearer jwt_access_abc RefreshToken=rt_secret_xyz raw=rt_secret_xyz";
            string safe = SecretRedactor.Redact(leaked, "jwt_access_abc", "rt_secret_xyz");
            AssertTrue(safe.IndexOf("jwt_access_abc", StringComparison.Ordinal) < 0, "Access token leaked after redaction");
            AssertTrue(safe.IndexOf("rt_secret_xyz", StringComparison.Ordinal) < 0, "Refresh token leaked after redaction");
        }

        private static void TestAccountConfigDpapiRoundTrip()
        {
            string secretRt = "apsil-account-rt-987654321";
            string legacyRt = "apsil-legacy-grpc-rt-111222";
            string tmpDir = Path.Combine(Path.GetTempPath(), "apsil_account_cfg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string cfgPath = Path.Combine(tmpDir, "client.local.json");
                ClientConfig cfg = new ClientConfig();
                cfg.Account.ApiBaseUrl = "https://api.apsil.eu/";
                cfg.Account.DeviceId = "dev-uuid-01";
                cfg.Account.DisplayName = "PilotOne";
                cfg.Account.RefreshToken = secretRt;
                ConfigStore.Save(cfgPath, cfg);

                string raw = File.ReadAllText(cfgPath, Utf8);
                AssertTrue(raw.IndexOf(secretRt, StringComparison.Ordinal) < 0, "Account.RefreshToken must NOT be written in plaintext");
                AssertTrue(raw.IndexOf(DpapiSecretStore.Prefix, StringComparison.Ordinal) >= 0, "Saved JSON must contain dpapi: prefix");

                ClientConfig reloaded = ConfigStore.LoadOrDefault(cfgPath);
                AssertEqual("https://api.apsil.eu", reloaded.Account.ApiBaseUrl, "ApiBaseUrl should trim trailing slash");
                AssertEqual("dev-uuid-01", reloaded.Account.DeviceId, "DeviceId mismatch");
                AssertEqual("PilotOne", reloaded.Account.DisplayName, "DisplayName mismatch");
                AssertEqual(secretRt, reloaded.Account.RefreshToken, "Account.RefreshToken DPAPI round-trip mismatch");

                // Transparent migration from legacy Grpc.RefreshToken when Account.RefreshToken is empty.
                string legacyPath = Path.Combine(tmpDir, "legacy.local.json");
                ClientConfig legacy = new ClientConfig();
                legacy.Grpc.RefreshToken = legacyRt;
                legacy.Account.RefreshToken = string.Empty;
                ConfigStore.Save(legacyPath, legacy);

                ClientConfig migrated = ConfigStore.LoadOrDefault(legacyPath);
                AssertEqual(legacyRt, migrated.Account.RefreshToken, "Legacy Grpc.RefreshToken should migrate into Account.RefreshToken");
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private static void TestLocalHttpEndToEndFlow()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string baseUrl = "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);

            int pollCalls = 0;
            int meCalls = 0;
            bool rt1Used = false;
            bool stop = false;
            Exception serverError = null;

            Thread serverThread = new Thread(delegate()
            {
                try
                {
                    while (!stop)
                    {
                        TcpClient client;
                        try
                        {
                            client = listener.AcceptTcpClient();
                        }
                        catch (SocketException)
                        {
                            break;
                        }
                        catch (ObjectDisposedException)
                        {
                            break;
                        }

                        using (client)
                        {
                            client.ReceiveTimeout = 3000;
                            client.SendTimeout = 3000;
                            using (NetworkStream ns = client.GetStream())
                            {
                                string path;
                                string authHeader;
                                string body;
                                if (!TryReadHttpRequest(ns, out path, out authHeader, out body))
                                {
                                    continue;
                                }

                                if (string.Equals(path, "/oauth/device", StringComparison.Ordinal))
                                {
                                    WriteHttpJson(ns, 200, "OK",
                                        "{\"device_code\":\"dc_1\",\"user_code\":\"ABCD-EFGH\",\"verification_uri\":\"https://portal.apsil.eu/\",\"verification_uri_complete\":\"https://portal.apsil.eu/?user_code=ABCD-EFGH\",\"expires_in\":600,\"interval\":1}");
                                }
                                else if (string.Equals(path, "/oauth/token", StringComparison.Ordinal))
                                {
                                    if (body.IndexOf("device_code", StringComparison.Ordinal) >= 0)
                                    {
                                        pollCalls++;
                                        if (pollCalls == 1)
                                        {
                                            WriteHttpJson(ns, 400, "Bad Request", "{\"error\":\"authorization_pending\",\"error_description\":\"Waiting\"}");
                                        }
                                        else
                                        {
                                            WriteHttpJson(ns, 200, "OK",
                                                "{\"access_token\":\"at_1\",\"token_type\":\"Bearer\",\"expires_in\":900,\"refresh_token\":\"rt_1\",\"scope\":\"agent:identity\",\"device_id\":\"dev-1\",\"display_name\":\"TestPilot\"}");
                                        }
                                    }
                                    else if (!rt1Used && body.IndexOf("refresh_token=rt_1", StringComparison.Ordinal) >= 0)
                                    {
                                        rt1Used = true;
                                        WriteHttpJson(ns, 200, "OK",
                                            "{\"access_token\":\"at_2\",\"token_type\":\"Bearer\",\"expires_in\":900,\"refresh_token\":\"rt_2\",\"scope\":\"agent:identity\",\"device_id\":\"dev-1\",\"display_name\":\"TestPilot\"}");
                                    }
                                    else
                                    {
                                        WriteHttpJson(ns, 400, "Bad Request", "{\"error\":\"invalid_grant\",\"error_description\":\"Invalid or reused refresh token\"}");
                                    }
                                }
                                else if (string.Equals(path, "/me", StringComparison.Ordinal))
                                {
                                    meCalls++;
                                    if (meCalls == 1 && string.Equals(authHeader, "Bearer at_2", StringComparison.Ordinal))
                                    {
                                        WriteHttpJson(ns, 200, "OK",
                                            "{\"sub\":\"user-1\",\"device_id\":\"dev-1\",\"display_name\":\"TestPilot\",\"scope\":\"agent:identity\"}");
                                    }
                                    else
                                    {
                                        WriteHttpJson(ns, 401, "Unauthorized", "{\"error\":\"unauthorized\"}");
                                    }
                                }
                                else
                                {
                                    WriteHttpJson(ns, 404, "Not Found", "{\"error\":\"not_found\"}");
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    serverError = ex;
                }
            });
            serverThread.IsBackground = true;
            serverThread.Start();

            try
            {
                DeviceCodeStartResult start = DeviceFlowAuthClient.StartDeviceAuthorization(baseUrl, 3000);
                AssertTrue(start.Success, "StartDeviceAuthorization failed: " + start.ErrorDescription);
                AssertEqual("ABCD-EFGH", start.UserCode, "Start UserCode mismatch");

                DeviceTokenResult pending = DeviceFlowAuthClient.PollDeviceTokenOnce(baseUrl, start.DeviceCode, 3000);
                AssertTrue(!pending.Success && pending.Pending, "First poll must return authorization_pending");

                DeviceTokenResult approved = DeviceFlowAuthClient.PollDeviceTokenOnce(baseUrl, start.DeviceCode, 3000);
                AssertTrue(approved.Success, "Second poll must succeed: " + approved.ErrorDescription);
                AssertEqual("rt_1", approved.RefreshToken, "Initial refresh token mismatch");

                DeviceTokenResult rotated = DeviceFlowAuthClient.RefreshAccessToken(baseUrl, approved.RefreshToken, 3000);
                AssertTrue(rotated.Success, "Refresh rotation must succeed: " + rotated.ErrorDescription);
                AssertEqual("rt_2", rotated.RefreshToken, "Rotated refresh token mismatch");
                AssertEqual("at_2", rotated.AccessToken, "Rotated access token mismatch");

                AccountIdentityResult meOk = DeviceFlowAuthClient.GetIdentity(baseUrl, rotated.AccessToken, 3000);
                AssertTrue(meOk.Success && !meOk.Revoked, "First /me call must succeed");
                AssertEqual("TestPilot", meOk.DisplayName, "/me display_name mismatch");

                AccountIdentityResult meRevoked = DeviceFlowAuthClient.GetIdentity(baseUrl, rotated.AccessToken, 3000);
                AssertTrue(!meRevoked.Success && meRevoked.Revoked && meRevoked.HttpStatusCode == 401, "Second /me call must report revoked 401");

                DeviceTokenResult reused = DeviceFlowAuthClient.RefreshAccessToken(baseUrl, "rt_1", 3000);
                AssertTrue(!reused.Success && reused.InvalidGrant, "Reusing old refresh token must return invalid_grant");

                if (serverError != null)
                {
                    throw new InvalidOperationException("Mock server error: " + serverError.Message);
                }
            }
            finally
            {
                stop = true;
                try { listener.Stop(); } catch { }
                serverThread.Join(1000);
            }
        }

        private static bool TryReadHttpRequest(NetworkStream ns, out string path, out string authHeader, out string body)
        {
            path = string.Empty;
            authHeader = string.Empty;
            body = string.Empty;

            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[1024];
            int headerEnd = -1;
            while (headerEnd < 0 && ms.Length < 16384)
            {
                int read = ns.Read(buf, 0, buf.Length);
                if (read <= 0)
                {
                    return false;
                }
                ms.Write(buf, 0, read);
                byte[] all = ms.ToArray();
                headerEnd = FindHeaderEnd(all);
            }
            if (headerEnd < 0)
            {
                return false;
            }

            byte[] data = ms.ToArray();
            string headerText = Encoding.ASCII.GetString(data, 0, headerEnd);
            string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0)
            {
                return false;
            }

            string[] reqParts = lines[0].Split(' ');
            if (reqParts.Length < 2)
            {
                return false;
            }
            path = reqParts[1];
            int qIdx = path.IndexOf('?');
            if (qIdx >= 0) path = path.Substring(0, qIdx);

            int contentLength = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;
                string name = lines[i].Substring(0, colon).Trim();
                string val = lines[i].Substring(colon + 1).Trim();
                if (string.Equals(name, "Authorization", StringComparison.OrdinalIgnoreCase))
                {
                    authHeader = val;
                }
                else if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out contentLength);
                }
            }

            int bodyStart = headerEnd + 4;
            int bodyAvail = data.Length - bodyStart;
            if (contentLength > 0 && contentLength <= 16384)
            {
                byte[] bodyBytes = new byte[contentLength];
                int copied = Math.Min(bodyAvail, contentLength);
                if (copied > 0)
                {
                    Buffer.BlockCopy(data, bodyStart, bodyBytes, 0, copied);
                }
                int offset = copied;
                while (offset < contentLength)
                {
                    int read = ns.Read(bodyBytes, offset, contentLength - offset);
                    if (read <= 0) break;
                    offset += read;
                }
                body = Utf8.GetString(bodyBytes, 0, offset);
            }

            return true;
        }

        private static int FindHeaderEnd(byte[] data)
        {
            for (int i = 0; i <= data.Length - 4; i++)
            {
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10)
                {
                    return i;
                }
            }
            return -1;
        }

        private static void WriteHttpJson(NetworkStream ns, int statusCode, string reason, string json)
        {
            byte[] bodyBytes = Utf8.GetBytes(json);
            string headers =
                "HTTP/1.1 " + statusCode.ToString(CultureInfo.InvariantCulture) + " " + reason + "\r\n" +
                "Content-Type: application/json; charset=utf-8\r\n" +
                "Content-Length: " + bodyBytes.Length.ToString(CultureInfo.InvariantCulture) + "\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
            ns.Write(headerBytes, 0, headerBytes.Length);
            ns.Write(bodyBytes, 0, bodyBytes.Length);
            ns.Flush();
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void AssertEqual(object expected, object actual, string message)
        {
            if (!object.Equals(expected, actual))
            {
                throw new InvalidOperationException(message + " (expected=" + expected + ", actual=" + actual + ")");
            }
        }
    }
}

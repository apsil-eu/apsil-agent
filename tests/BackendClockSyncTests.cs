using System;
using System.Collections.Generic;
using Apsil.Agent.Common;

namespace Apsil.Agent.Tests
{
    public static class BackendClockSyncTests
    {
        public static void RunAll(TestRunnerContext ctx)
        {
            ctx.Run("BackendTime.AllowlistValidation", TestAllowlistValidation);
            ctx.Run("BackendTime.ParseCristianResponse", TestParseCristianResponse);
            ctx.Run("BackendTime.ConfigRoundTrip", TestConfigRoundTrip);
        }

        private static void TestAllowlistValidation()
        {
            Uri uri;
            string reason;

            AssertTrue(BackendClockSyncClient.TryValidateTimeEndpoint("https://api.apsil.eu/time", out uri, out reason), "https://api.apsil.eu/time must be allowed");
            AssertTrue(uri != null && string.Equals(uri.Host, "api.apsil.eu", StringComparison.OrdinalIgnoreCase), "Parsed host mismatch");

            AssertTrue(BackendClockSyncClient.TryValidateTimeEndpoint("http://127.0.0.1:5000/time", out uri, out reason), "loopback HTTP /time must be allowed for local tests");
            AssertTrue(BackendClockSyncClient.TryValidateTimeEndpoint("https://localhost:5001/time", out uri, out reason), "localhost HTTPS /time must be allowed for local tests");

            AssertTrue(!BackendClockSyncClient.TryValidateTimeEndpoint("http://api.apsil.eu/time", out uri, out reason), "http://api.apsil.eu/time must be rejected");
            AssertTrue(!BackendClockSyncClient.TryValidateTimeEndpoint("https://evil.example/time", out uri, out reason), "external host must be rejected");
            AssertTrue(!BackendClockSyncClient.TryValidateTimeEndpoint("https://api.apsil.eu/health", out uri, out reason), "non-/time path must be rejected");
            AssertTrue(!BackendClockSyncClient.TryValidateTimeEndpoint("https://user:pass@api.apsil.eu/time", out uri, out reason), "userinfo must be rejected");
            AssertTrue(!BackendClockSyncClient.TryValidateTimeEndpoint("https://api.apsil.eu/time?x=1", out uri, out reason), "query string must be rejected");
            AssertTrue(!BackendClockSyncClient.TryValidateTimeEndpoint("https://api.apsil.eu:8443/time", out uri, out reason), "non-default port on api.apsil.eu must be rejected");
            AssertTrue(!BackendClockSyncClient.TryValidateTimeEndpoint("/time", out uri, out reason), "relative URL must be rejected");
        }

        private static void TestParseCristianResponse()
        {
            DateTime unixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            long serverMs = 1798021918010L;
            DateTime t1 = unixEpoch.AddMilliseconds(serverMs - 40.0);
            DateTime t4 = unixEpoch.AddMilliseconds(serverMs + 20.0);

            string sampleJson = "{\"server_utc_ms\":1798021918010,\"iso_utc\":\"2026-12-23T10:31:58.010Z\",\"protocol\":\"cristian-v1\"}";
            ClockSyncResult res;
            AssertTrue(BackendClockSyncClient.TryParseTimeResponse(sampleJson, t1, t4, out res), "Valid backend JSON should parse");
            AssertTrue(res != null, "Parsed result must not be null");
            AssertEqual("backend", res.Source, "ClockSync source must be backend");
            AssertTrue(Math.Abs(res.RttMs - 60.0) < 0.01, "Expected RTT ~60ms, got " + res.RttMs);
            AssertTrue(Math.Abs(res.OffsetMs - 10.0) < 0.01, "Expected offset ~+10ms, got " + res.OffsetMs);

            AssertTrue(!BackendClockSyncClient.TryParseTimeResponse("{\"server_utc_ms\":1798021918010,\"protocol\":\"other\"}", t1, t4, out res), "Unexpected protocol must be rejected");
            AssertTrue(!BackendClockSyncClient.TryParseTimeResponse("{not json", t1, t4, out res), "Invalid JSON must be rejected");
            AssertTrue(!BackendClockSyncClient.TryParseTimeResponse("{\"server_utc_ms\":0,\"protocol\":\"cristian-v1\"}", t1, t4, out res), "Zero timestamp must be rejected");
            AssertTrue(!BackendClockSyncClient.TryParseTimeResponse(new string('x', BackendClockSyncClient.MaxResponseBytes + 1), t1, t4, out res), "Oversized payload must be rejected");
        }

        private static void TestConfigRoundTrip()
        {
            ClockSyncConfig cfg = new ClockSyncConfig();
            AssertTrue(!cfg.EnableBackendTime, "EnableBackendTime must default to false (opt-in)");
            AssertEqual(BackendClockSyncClient.DefaultTimeUrl, cfg.BackendTimeUrl, "Default BackendTimeUrl mismatch");
            AssertEqual(1500, cfg.BackendTimeoutMs, "Default BackendTimeoutMs mismatch");

            cfg.EnableBackendTime = true;
            cfg.BackendTimeUrl = "https://api.apsil.eu/time";
            cfg.BackendTimeoutMs = 99999;
            cfg.NormalizeAndClamp();
            AssertEqual(5000, cfg.BackendTimeoutMs, "BackendTimeoutMs should clamp <= 5000");

            Dictionary<string, object> obj = cfg.ToJsonObject();
            ClockSyncConfig reloaded = ClockSyncConfig.FromJsonObject(obj);
            AssertTrue(reloaded.EnableBackendTime, "EnableBackendTime round-trip failed");
            AssertEqual("https://api.apsil.eu/time", reloaded.BackendTimeUrl, "BackendTimeUrl round-trip failed");
            AssertEqual(5000, reloaded.BackendTimeoutMs, "BackendTimeoutMs round-trip failed");

            ClockSyncConfig snake = ClockSyncConfig.FromJsonObject(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "enable_backend_time", true },
                { "backend_time_url", "http://127.0.0.1:5000/time" },
                { "backend_timeout_ms", 50 }
            });
            AssertTrue(snake.EnableBackendTime, "snake_case enable_backend_time failed");
            AssertEqual("http://127.0.0.1:5000/time", snake.BackendTimeUrl, "snake_case backend_time_url failed");
            AssertEqual(200, snake.BackendTimeoutMs, "BackendTimeoutMs should clamp >= 200");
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

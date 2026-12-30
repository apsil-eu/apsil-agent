using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;

namespace Apsil.Agent.Common
{
    /// <summary>
    /// Opt-in stateless HTTPS Cristian time client for Tier 1 "backend" clock sync.
    /// Sends zero player identity, zero telemetry, and zero passphrase/authorization headers.
    /// </summary>
    public static class BackendClockSyncClient
    {
        public const string DefaultTimeUrl = "https://api.apsil.eu/time";
        public const int MaxResponseBytes = 4096;
        private static readonly DateTime UnixEpochUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly HttpClient SharedHttpClient = CreateHttpClient(true);
        private static readonly HttpClient LoopbackHttpClient = CreateHttpClient(false);

        private static HttpClient CreateHttpClient(bool useProxy)
        {
            SocketsHttpHandler handler = new SocketsHttpHandler();
            handler.AllowAutoRedirect = false;
            handler.PooledConnectionLifetime = TimeSpan.FromMinutes(2);
            handler.UseCookies = false;
            handler.UseProxy = useProxy;
            if (!useProxy) handler.Proxy = null;
            HttpClient client = new HttpClient(handler, true);
            client.Timeout = Timeout.InfiniteTimeSpan;
            return client;
        }

        public static bool TryValidateTimeEndpoint(string url, out Uri validatedUri, out string reason)
        {
            validatedUri = null;
            reason = null;

            if (string.IsNullOrWhiteSpace(url))
            {
                reason = "URL must not be empty.";
                return false;
            }

            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri))
            {
                reason = "URL must be absolute.";
                return false;
            }

            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                reason = "URL userinfo is forbidden.";
                return false;
            }

            if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            {
                reason = "URL query strings and fragments are forbidden.";
                return false;
            }

            if (!string.Equals(uri.AbsolutePath, "/time", StringComparison.Ordinal))
            {
                reason = "Path must be exactly /time.";
                return false;
            }

            string host = uri.Host ?? string.Empty;
            string scheme = uri.Scheme ?? string.Empty;

            if (string.Equals(host, "api.apsil.eu", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase))
                {
                    reason = "api.apsil.eu requires HTTPS.";
                    return false;
                }
                if (uri.Port != 443 && !uri.IsDefaultPort)
                {
                    reason = "api.apsil.eu must use default HTTPS port 443.";
                    return false;
                }
                validatedUri = uri;
                return true;
            }

            if (string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase))
                {
                    reason = "Loopback endpoint requires HTTP or HTTPS.";
                    return false;
                }
                validatedUri = uri;
                return true;
            }

            reason = "Host is not in the strict allowlist (api.apsil.eu, 127.0.0.1, localhost).";
            return false;
        }

        public static bool TryParseTimeResponse(string json, DateTime t1Utc, DateTime t4Utc, out ClockSyncResult result)
        {
            result = null;
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxResponseBytes)
            {
                return false;
            }

            object parsed;
            try
            {
                parsed = JsonUtil.Parse(json);
            }
            catch
            {
                return false;
            }

            IDictionary<string, object> obj = parsed as IDictionary<string, object>;
            if (obj == null)
            {
                return false;
            }

            object protoObj;
            if (!obj.TryGetValue("protocol", out protoObj) || protoObj == null)
            {
                return false;
            }
            string proto = protoObj as string;
            if (!string.Equals(proto, "cristian-v1", StringComparison.Ordinal))
            {
                return false;
            }

            object serverObj;
            if (!obj.TryGetValue("server_utc_ms", out serverObj) || serverObj == null)
            {
                return false;
            }

            double serverMs;
            if (serverObj is double)
            {
                serverMs = (double)serverObj;
            }
            else if (serverObj is long)
            {
                serverMs = (double)(long)serverObj;
            }
            else if (serverObj is int)
            {
                serverMs = (double)(int)serverObj;
            }
            else
            {
                return false;
            }

            if (double.IsNaN(serverMs) || double.IsInfinity(serverMs) || serverMs <= 0.0)
            {
                return false;
            }

            double t1Ms = (EnsureUtc(t1Utc) - UnixEpochUtc).TotalMilliseconds;
            double t4Ms = (EnsureUtc(t4Utc) - UnixEpochUtc).TotalMilliseconds;
            double rawRttMs = t4Ms - t1Ms;
            if (double.IsNaN(rawRttMs) || double.IsInfinity(rawRttMs) || rawRttMs < 0.0 || rawRttMs > 30000.0)
            {
                return false;
            }
            ClockSyncResult candidate = ClockSyncHelper.ComputeCristianSample(t1Ms, serverMs, serverMs, t4Ms, "backend");
            if (candidate == null ||
                double.IsNaN(candidate.OffsetMs) || double.IsInfinity(candidate.OffsetMs) ||
                Math.Abs(candidate.OffsetMs) > 86400000.0)
            {
                return false;
            }
            result = candidate;
            return true;
        }

        public static ClockSyncResult Query(string url, int timeoutMs, int sampleCount = 3)
        {
            return Query(url, timeoutMs, sampleCount, ClockSyncHelper.GlobalBudgetMs);
        }

        public static ClockSyncResult Query(string url, int timeoutMs, int sampleCount, int totalBudgetMs)
        {
            Uri targetUri;
            string reason;
            if (!TryValidateTimeEndpoint(url, out targetUri, out reason))
            {
                return null;
            }

            if (timeoutMs < 200) timeoutMs = 200;
            else if (timeoutMs > 5000) timeoutMs = 5000;
            if (sampleCount < 1) sampleCount = 1;
            else if (sampleCount > 5) sampleCount = 5;

            int budgetMs = totalBudgetMs < ClockSyncHelper.MinAttemptTimeoutMs
                ? ClockSyncHelper.MinAttemptTimeoutMs
                : Math.Min(totalBudgetMs, ClockSyncHelper.GlobalBudgetMs);
            Stopwatch budgetSw = Stopwatch.StartNew();

            List<ClockSyncResult> samples = new List<ClockSyncResult>(sampleCount);
            for (int i = 0; i < sampleCount; i++)
            {
                int remBudget = budgetMs - (int)budgetSw.ElapsedMilliseconds;
                if (remBudget <= 0) break;
                int attemptTimeout = Math.Min(timeoutMs, Math.Max(50, remBudget));
                try
                {
                    DateTime t1Utc = DateTime.UtcNow;
                    string body = ExecuteSingleGet(targetUri, attemptTimeout);
                    DateTime t4Utc = DateTime.UtcNow;

                    ClockSyncResult sample;
                    if (TryParseTimeResponse(body, t1Utc, t4Utc, out sample) && sample != null)
                    {
                        samples.Add(sample);
                    }
                }
                catch
                {
                }
            }

            return ClockSyncHelper.SelectBestSample(samples);
        }

        private static string ExecuteSingleGet(Uri targetUri, int timeoutMs)
        {
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, targetUri))
            using (CancellationTokenSource cts = new CancellationTokenSource(timeoutMs))
            {
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                req.Headers.TryAddWithoutValidation("User-Agent", AppInfo.UserAgent);
                req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };

                HttpClient httpClient = targetUri.IsLoopback ? LoopbackHttpClient : SharedHttpClient;
                using (HttpResponseMessage resp = httpClient.Send(req, HttpCompletionOption.ResponseHeadersRead, cts.Token))
                {
                    if (resp.StatusCode != HttpStatusCode.OK)
                    {
                        return null;
                    }

                    using (Stream stream = resp.Content.ReadAsStream(cts.Token))
                    {
                        if (stream == null)
                        {
                            return null;
                        }

                        byte[] buffer = new byte[MaxResponseBytes + 1];
                        int totalRead = 0;
                        while (totalRead < buffer.Length)
                        {
                            int read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
                            if (read <= 0)
                            {
                                break;
                            }
                            totalRead += read;
                        }

                        if (totalRead > MaxResponseBytes)
                        {
                            return null;
                        }

                        return Utf8NoBom.GetString(buffer, 0, totalRead);
                    }
                }
            }
        }

        private static DateTime EnsureUtc(DateTime dt)
        {
            if (dt.Kind == DateTimeKind.Utc) return dt;
            return DateTime.SpecifyKind(dt.ToUniversalTime(), DateTimeKind.Utc);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;

namespace Apsil.Agent.Common
{
    /// <summary>
    /// Opt-in RFC 8628 OAuth 2.0 Device Authorization Grant client for linking this PC
    /// to an Apsil account (apsil.eu). Strictly isolated from local game gRPC credentials.
    /// </summary>
    public static class DeviceFlowAuthClient
    {
        public const string DefaultApiBaseUrl = "https://api.apsil.eu";
        public const string DefaultPortalBaseUrl = "https://portal.apsil.eu";
        public const string ClientId = "apsil-agent";
        public const string DeviceCodeGrantType = "urn:ietf:params:oauth:grant-type:device_code";
        public const int MaxResponseBytes = 16384;
        public const int DefaultTimeoutMs = 5000;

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

        public static bool TryValidateApiBaseUrl(string url, out Uri validatedBaseUri, out string reason)
        {
            validatedBaseUri = null;
            reason = null;

            if (string.IsNullOrWhiteSpace(url)) { reason = "API base URL must not be empty."; return false; }
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) { reason = "API base URL must be absolute."; return false; }
            if (!string.IsNullOrEmpty(uri.UserInfo)) { reason = "URL userinfo is forbidden."; return false; }
            if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) { reason = "URL query strings and fragments are forbidden."; return false; }
            string path = uri.AbsolutePath ?? string.Empty;
            if (!string.Equals(path, "/", StringComparison.Ordinal) && !string.IsNullOrEmpty(path)) { reason = "API base URL must not contain a path."; return false; }

            string host = uri.Host ?? string.Empty;
            string scheme = uri.Scheme ?? string.Empty;
            if (string.Equals(host, "api.apsil.eu", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase)) { reason = "api.apsil.eu requires HTTPS."; return false; }
                if (uri.Port != 443 && !uri.IsDefaultPort) { reason = "api.apsil.eu must use default HTTPS port 443."; return false; }
                validatedBaseUri = new Uri("https://api.apsil.eu");
                return true;
            }
            // Loopback HTTP/HTTPS is allowed strictly for local integration tests (127.0.0.1/localhost)
            // and never applies to remote hosts.
            if (string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase))
                {
                    reason = "Loopback endpoint requires HTTP or HTTPS.";
                    return false;
                }
                validatedBaseUri = new Uri(scheme.ToLowerInvariant() + "://" + host.ToLowerInvariant() + ":" + uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return true;
            }
            reason = "Host is not in the strict allowlist (api.apsil.eu, 127.0.0.1, localhost).";
            return false;
        }

        public static bool IsSafePortalUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
            // Remote portal URLs strictly require HTTPS on portal.apsil.eu:443.
            return string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(uri.Host, "portal.apsil.eu", StringComparison.OrdinalIgnoreCase) &&
                   (uri.Port == 443 || uri.IsDefaultPort);
        }

        public static DeviceCodeStartResult StartDeviceAuthorization(string apiBaseUrl, int timeoutMs)
        {
            DeviceCodeStartResult fail = new DeviceCodeStartResult { Success = false };
            Uri baseUri;
            string reason;
            if (!TryValidateApiBaseUrl(apiBaseUrl, out baseUri, out reason))
            {
                fail.Error = "invalid_endpoint";
                fail.ErrorDescription = reason;
                return fail;
            }
            Uri endpoint = new Uri(baseUri, "/oauth/device");
            string formBody = "client_id=" + Uri.EscapeDataString(ClientId);
            int status;
            string body;
            string netError;
            if (!ExecuteHttp(endpoint, "POST", "application/x-www-form-urlencoded", formBody, null, ClampTimeout(timeoutMs), out status, out body, out netError))
            {
                fail.Error = "network_error";
                fail.ErrorDescription = SecretRedactor.Redact(netError, formBody);
                return fail;
            }
            if (status >= 200 && status < 300)
            {
                DeviceCodeStartResult parsed;
                if (TryParseDeviceStartJson(body, out parsed)) return parsed;
                fail.Error = "invalid_response";
                fail.ErrorDescription = "Could not parse device authorization response.";
                return fail;
            }
            string err;
            string desc;
            bool parsedErr = TryParseErrorJson(body, out err, out desc);
            fail.Error = string.IsNullOrEmpty(err) ? ("http_" + status.ToString(System.Globalization.CultureInfo.InvariantCulture)) : err;
            string defaultDesc = status == 429
                ? "HTTP 429: Too many requests (slow_down). Please wait before retrying."
                : ("HTTP " + status.ToString(System.Globalization.CultureInfo.InvariantCulture) + (parsedErr && !string.IsNullOrEmpty(err) ? (": " + err) : ": Device authorization failed (non-JSON response)."));
            fail.ErrorDescription = SecretRedactor.Redact(string.IsNullOrEmpty(desc) ? defaultDesc : desc);
            return fail;
        }

        public static DeviceTokenResult PollDeviceTokenOnce(string apiBaseUrl, string deviceCode, int timeoutMs)
        {
            DeviceTokenResult fail = new DeviceTokenResult { Success = false };
            if (string.IsNullOrWhiteSpace(deviceCode)) { fail.Error = "invalid_request"; fail.ErrorDescription = "Missing device_code."; return fail; }
            Uri baseUri;
            string reason;
            if (!TryValidateApiBaseUrl(apiBaseUrl, out baseUri, out reason)) { fail.Error = "invalid_endpoint"; fail.ErrorDescription = reason; return fail; }
            Uri endpoint = new Uri(baseUri, "/oauth/token");
            string formBody = "grant_type=" + Uri.EscapeDataString(DeviceCodeGrantType) + "&client_id=" + Uri.EscapeDataString(ClientId) + "&device_code=" + Uri.EscapeDataString(deviceCode.Trim());
            return ExecuteTokenRequest(endpoint, formBody, timeoutMs, deviceCode.Trim());
        }

        public static DeviceTokenResult RefreshAccessToken(string apiBaseUrl, string refreshToken, int timeoutMs)
        {
            DeviceTokenResult fail = new DeviceTokenResult { Success = false };
            if (string.IsNullOrWhiteSpace(refreshToken)) { fail.Error = "invalid_grant"; fail.InvalidGrant = true; fail.ErrorDescription = "Missing refresh token."; return fail; }
            Uri baseUri;
            string reason;
            if (!TryValidateApiBaseUrl(apiBaseUrl, out baseUri, out reason)) { fail.Error = "invalid_endpoint"; fail.ErrorDescription = reason; return fail; }
            Uri endpoint = new Uri(baseUri, "/oauth/token");
            string formBody = "grant_type=refresh_token&client_id=" + Uri.EscapeDataString(ClientId) + "&refresh_token=" + Uri.EscapeDataString(refreshToken.Trim());
            return ExecuteTokenRequest(endpoint, formBody, timeoutMs, refreshToken.Trim());
        }

        public static AccountIdentityResult GetIdentity(string apiBaseUrl, string accessToken, int timeoutMs)
        {
            AccountIdentityResult fail = new AccountIdentityResult { Success = false };
            if (string.IsNullOrWhiteSpace(accessToken)) { fail.Revoked = true; fail.Error = "missing_access_token"; return fail; }
            Uri baseUri;
            string reason;
            if (!TryValidateApiBaseUrl(apiBaseUrl, out baseUri, out reason)) { fail.Error = reason; return fail; }
            string cleanToken = accessToken.Trim();
            Uri endpoint = new Uri(baseUri, "/me");
            int status;
            string body;
            string netError;
            if (!ExecuteHttp(endpoint, "GET", null, null, cleanToken, ClampTimeout(timeoutMs), out status, out body, out netError))
            {
                fail.Error = SecretRedactor.Redact(netError, cleanToken);
                return fail;
            }
            fail.HttpStatusCode = status;
            if (status == 401 || status == 403) { fail.Revoked = true; fail.Error = "unauthorized"; return fail; }
            if (status >= 200 && status < 300)
            {
                AccountIdentityResult parsed;
                if (TryParseIdentityJson(body, out parsed)) { parsed.HttpStatusCode = status; return parsed; }
                fail.Error = "invalid_response";
                return fail;
            }
            string err;
            string desc;
            bool parsedErr = TryParseErrorJson(body, out err, out desc);
            string defaultErr = status == 429
                ? "HTTP 429: Too many requests (slow_down). Please wait before retrying."
                : ("HTTP " + status.ToString(System.Globalization.CultureInfo.InvariantCulture) + (parsedErr && !string.IsNullOrEmpty(err) ? (": " + err) : ": Unexpected non-JSON response."));
            fail.Error = SecretRedactor.Redact(string.IsNullOrEmpty(desc) ? defaultErr : desc, cleanToken);
            return fail;
        }

        public static bool TryParseDeviceStartJson(string json, out DeviceCodeStartResult result)
        {
            result = null;
            IDictionary<string, object> obj = ParseObjectSafe(json);
            if (obj == null) return false;
            string deviceCode;
            string userCode;
            if (!ConfigJsonHelper.TryGetString(obj, "device_code", out deviceCode) || string.IsNullOrWhiteSpace(deviceCode)) return false;
            if (!ConfigJsonHelper.TryGetString(obj, "user_code", out userCode) || string.IsNullOrWhiteSpace(userCode)) return false;
            string verifyUri;
            string verifyUriComplete;
            int expiresIn;
            int interval;
            ConfigJsonHelper.TryGetString(obj, "verification_uri", out verifyUri);
            ConfigJsonHelper.TryGetString(obj, "verification_uri_complete", out verifyUriComplete);
            if (!ConfigJsonHelper.TryGetInt(obj, "expires_in", out expiresIn) || expiresIn <= 0) expiresIn = 600;
            if (!ConfigJsonHelper.TryGetInt(obj, "interval", out interval) || interval < 1) interval = 5;
            if (interval > 60) interval = 60;
            string safeVerifyUri = IsSafePortalUrl(verifyUri)
                ? verifyUri.Trim()
                : (DefaultPortalBaseUrl + "/device");
            string safeVerifyUriComplete = string.Empty;
            if (!string.IsNullOrWhiteSpace(verifyUriComplete) && IsSafePortalUrl(verifyUriComplete))
            {
                safeVerifyUriComplete = verifyUriComplete.Trim();
            }
            result = new DeviceCodeStartResult
            {
                Success = true,
                DeviceCode = deviceCode.Trim(),
                UserCode = userCode.Trim(),
                VerificationUri = safeVerifyUri,
                VerificationUriComplete = safeVerifyUriComplete,
                ExpiresIn = expiresIn,
                IntervalSeconds = interval
            };
            return true;
        }

        public static bool TryParseTokenJson(string json, out DeviceTokenResult result)
        {
            result = null;
            IDictionary<string, object> obj = ParseObjectSafe(json);
            if (obj == null) return false;
            string accessToken;
            string refreshToken;
            if (!ConfigJsonHelper.TryGetString(obj, "access_token", out accessToken) || string.IsNullOrWhiteSpace(accessToken)) return false;
            if (!ConfigJsonHelper.TryGetString(obj, "refresh_token", out refreshToken) || string.IsNullOrWhiteSpace(refreshToken)) return false;
            int expiresIn;
            string scope;
            string deviceId;
            string displayName;
            if (!ConfigJsonHelper.TryGetInt(obj, "expires_in", out expiresIn) || expiresIn <= 0) expiresIn = 900;
            ConfigJsonHelper.TryGetString(obj, "scope", out scope);
            ConfigJsonHelper.TryGetString(obj, "device_id", out deviceId);
            ConfigJsonHelper.TryGetString(obj, "display_name", out displayName);
            result = new DeviceTokenResult
            {
                Success = true,
                HttpStatusCode = 200,
                AccessToken = accessToken.Trim(),
                RefreshToken = refreshToken.Trim(),
                ExpiresIn = expiresIn,
                Scope = scope ?? string.Empty,
                DeviceId = deviceId ?? string.Empty,
                DisplayName = displayName ?? string.Empty
            };
            return true;
        }

        public static bool TryParseErrorJson(string json, out string error, out string errorDescription)
        {
            error = string.Empty;
            errorDescription = string.Empty;
            IDictionary<string, object> obj = ParseObjectSafe(json);
            if (obj == null) return false;
            string errVal;
            string descVal;
            bool gotErr = ConfigJsonHelper.TryGetString(obj, "error", out errVal);
            bool gotDesc = ConfigJsonHelper.TryGetString(obj, "error_description", out descVal);
            if (gotErr && errVal != null) error = errVal.Trim();
            if (gotDesc && descVal != null) errorDescription = descVal.Trim();
            return gotErr || gotDesc;
        }

        public static bool TryParseIdentityJson(string json, out AccountIdentityResult result)
        {
            result = null;
            IDictionary<string, object> obj = ParseObjectSafe(json);
            if (obj == null) return false;
            string sub;
            string deviceId;
            string displayName;
            string role;
            string scope;
            if (!ConfigJsonHelper.TryGetString(obj, "sub", out sub) || string.IsNullOrWhiteSpace(sub)) return false;
            ConfigJsonHelper.TryGetString(obj, "device_id", out deviceId);
            ConfigJsonHelper.TryGetString(obj, "display_name", out displayName);
            ConfigJsonHelper.TryGetString(obj, "role", out role);
            ConfigJsonHelper.TryGetString(obj, "scope", out scope);
            result = new AccountIdentityResult
            {
                Success = true,
                UserId = sub.Trim(),
                DeviceId = deviceId ?? string.Empty,
                DisplayName = displayName ?? string.Empty,
                Role = role ?? string.Empty,
                Scope = scope ?? string.Empty
            };
            return true;
        }

        private static DeviceTokenResult ExecuteTokenRequest(Uri endpoint, string formBody, int timeoutMs, string secretToRedact)
        {
            DeviceTokenResult result = new DeviceTokenResult { Success = false };
            int status;
            string body;
            string netError;
            if (!ExecuteHttp(endpoint, "POST", "application/x-www-form-urlencoded", formBody, null, ClampTimeout(timeoutMs), out status, out body, out netError))
            {
                result.Error = "network_error";
                result.ErrorDescription = SecretRedactor.Redact(netError, secretToRedact, formBody);
                return result;
            }
            result.HttpStatusCode = status;
            if (status >= 200 && status < 300)
            {
                DeviceTokenResult parsed;
                if (TryParseTokenJson(body, out parsed)) { parsed.HttpStatusCode = status; return parsed; }
                result.Error = "invalid_response";
                result.ErrorDescription = "Could not parse OAuth token response.";
                return result;
            }
            string err;
            string desc;
            bool parsedErr = TryParseErrorJson(body, out err, out desc);
            result.Error = string.IsNullOrEmpty(err) ? ("http_" + status.ToString(System.Globalization.CultureInfo.InvariantCulture)) : err;
            if (string.Equals(result.Error, "authorization_pending", StringComparison.OrdinalIgnoreCase)) result.Pending = true;
            else if (string.Equals(result.Error, "slow_down", StringComparison.OrdinalIgnoreCase) || status == 429) { result.SlowDown = true; result.Pending = true; }
            else if (string.Equals(result.Error, "expired_token", StringComparison.OrdinalIgnoreCase)) result.Expired = true;
            else if (string.Equals(result.Error, "access_denied", StringComparison.OrdinalIgnoreCase)) result.AccessDenied = true;
            else if (string.Equals(result.Error, "invalid_grant", StringComparison.OrdinalIgnoreCase) || status == 401) result.InvalidGrant = true;
            string defaultDesc = (status == 429 || result.SlowDown)
                ? ("HTTP " + status.ToString(System.Globalization.CultureInfo.InvariantCulture) + ": Rate limited (slow_down). Backing off before retrying.")
                : ("HTTP " + status.ToString(System.Globalization.CultureInfo.InvariantCulture) + (parsedErr && !string.IsNullOrEmpty(err) ? (": " + err) : ": Token request failed (non-JSON response)."));
            result.ErrorDescription = SecretRedactor.Redact(string.IsNullOrEmpty(desc) ? defaultDesc : desc, secretToRedact);
            return result;
        }

        private static IDictionary<string, object> ParseObjectSafe(string json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxResponseBytes) return null;
            try { return JsonUtil.Parse(json) as IDictionary<string, object>; }
            catch { return null; }
        }

        private static int ClampTimeout(int timeoutMs)
        {
            if (timeoutMs < 500) return 500;
            if (timeoutMs > 15000) return 15000;
            return timeoutMs;
        }

        private static bool ExecuteHttp(
            Uri targetUri, string method, string contentType, string bodyText, string bearerToken,
            int timeoutMs, out int statusCode, out string responseBody, out string errorMessage)
        {
            statusCode = 0;
            responseBody = string.Empty;
            errorMessage = string.Empty;
            try
            {
                using (HttpRequestMessage req = new HttpRequestMessage(new HttpMethod(method), targetUri))
                using (CancellationTokenSource cts = new CancellationTokenSource(timeoutMs))
                {
                    req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    req.Headers.TryAddWithoutValidation("User-Agent", AppInfo.UserAgent);
                    req.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
                    if (!string.IsNullOrEmpty(bearerToken))
                        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
                    if (bodyText != null)
                    {
                        ByteArrayContent content = new ByteArrayContent(Utf8NoBom.GetBytes(bodyText));
                        content.Headers.ContentType = new MediaTypeHeaderValue(contentType ?? "application/x-www-form-urlencoded");
                        req.Content = content;
                    }
                    HttpClient httpClient = targetUri.IsLoopback ? LoopbackHttpClient : SharedHttpClient;
                    using (HttpResponseMessage resp = httpClient.Send(req, HttpCompletionOption.ResponseHeadersRead, cts.Token))
                    {
                        statusCode = (int)resp.StatusCode;
                        string readBody;
                        if (!TryReadCapped(resp, cts.Token, out readBody))
                        {
                            errorMessage = statusCode >= 400 ? "Error response exceeded maximum allowed size." : "Response exceeded maximum allowed size.";
                            return false;
                        }
                        responseBody = readBody;
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                errorMessage = SecretRedactor.SafeErrorMessage(ex, bearerToken);
                return false;
            }
        }

        private static bool TryReadCapped(HttpResponseMessage resp, CancellationToken cancellationToken, out string content)
        {
            content = string.Empty;
            using (Stream stream = resp.Content.ReadAsStream(cancellationToken))
            {
                if (stream == null) return true;
                byte[] buffer = new byte[MaxResponseBytes + 1];
                int totalRead = 0;
                while (totalRead < buffer.Length)
                {
                    int read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
                    if (read <= 0) break;
                    totalRead += read;
                }
                if (totalRead > MaxResponseBytes) return false;
                content = Utf8NoBom.GetString(buffer, 0, totalRead);
                return true;
            }
        }
    }
}

using System;
using System.Text.RegularExpressions;

namespace Apsil.Agent.Common
{
    public static class SecretRedactor
    {
        private static readonly Regex BearerTokenRegex = new Regex(
            @"Bearer\s+\S+",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex DpapiBlobRegex = new Regex(
            @"dpapi:[A-Za-z0-9+/=]{8,}",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex PassphraseKvRegex = new Regex(
            @"(\b(?:passphrase|password|secret)\s*[=:]\s*)(?:""[^""]*""|'[^']*'|[^\r\n;&,}]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex PassphraseJsonRegex = new Regex(
            @"(""(?:Passphrase|password|secret)""\s*:\s*"")([^""]*)("")",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RefreshTokenKvRegex = new Regex(
            @"(\b(?:RefreshToken|refresh_token|accessToken|access_token|idToken|id_token|clientSecret|client_secret|deviceCode|device_code|userCode|user_code)\s*[=:]\s*)(?:""[^""]*""|'[^']*'|[^\s;,&""']+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex SensitiveJsonRegex = new Regex(
            @"(""(?:RefreshToken|refresh_token|accessToken|access_token|idToken|id_token|clientSecret|client_secret|deviceCode|device_code|userCode|user_code)""\s*:\s*"")([^""]*)("")",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex QueryCodeRegex = new Regex(
            @"(?<=^|[?&;\s])(code\s*=\s*)([^&\s\r\n;""']+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex UrlEncodedKvRegex = new Regex(
            @"(\b(?:passphrase|refresh_token|refreshToken|access_token|accessToken|id_token|idToken|client_secret|clientSecret|device_code|deviceCode|user_code|userCode|code)%3[dD])([^&\s\r\n]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string Redact(string message, string secret)
        {
            if (string.IsNullOrEmpty(message))
            {
                return message ?? string.Empty;
            }

            string result = BearerTokenRegex.Replace(message, "Bearer [REDACTED]");
            result = DpapiBlobRegex.Replace(result, "dpapi:[REDACTED]");
            result = PassphraseJsonRegex.Replace(result, "$1[REDACTED]$3");
            result = SensitiveJsonRegex.Replace(result, "$1[REDACTED]$3");
            result = UrlEncodedKvRegex.Replace(result, "$1[REDACTED]");
            result = PassphraseKvRegex.Replace(result, "$1[REDACTED]");
            result = RefreshTokenKvRegex.Replace(result, "$1[REDACTED]");
            result = QueryCodeRegex.Replace(result, "$1[REDACTED]");

            if (!string.IsNullOrEmpty(secret))
            {
                result = result.Replace(secret, "[REDACTED]");
            }
            return result;
        }

        public static string Redact(string message, params string[] secrets)
        {
            if (string.IsNullOrEmpty(message))
            {
                return message ?? string.Empty;
            }

            string result = Redact(message, (string)null);
            if (secrets != null)
            {
                for (int i = 0; i < secrets.Length; i++)
                {
                    if (!string.IsNullOrEmpty(secrets[i]))
                    {
                        result = result.Replace(secrets[i], "[REDACTED]");
                    }
                }
            }
            return result;
        }

        public static string SafeErrorMessage(Exception ex, params string[] secrets)
        {
            if (ex == null)
            {
                return "Unknown error";
            }
            string msg = ex.Message ?? ex.GetType().Name;
            string innerMsg = null;
            Exception cur = ex.InnerException;
            while (cur != null)
            {
                if (!string.IsNullOrWhiteSpace(cur.Message) &&
                    !string.Equals(cur.Message, msg, StringComparison.Ordinal))
                {
                    innerMsg = cur.Message;
                }
                cur = cur.InnerException;
            }
            if (!string.IsNullOrWhiteSpace(innerMsg))
            {
                msg = msg + " (" + innerMsg + ")";
            }
            return Redact(msg, secrets);
        }
    }
}

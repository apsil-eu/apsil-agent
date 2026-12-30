namespace Apsil.Agent.Common
{
    public sealed class DeviceCodeStartResult
    {
        public bool Success { get; set; }
        public string DeviceCode { get; set; }
        public string UserCode { get; set; }
        public string VerificationUri { get; set; }
        public string VerificationUriComplete { get; set; }
        public int ExpiresIn { get; set; }
        public int IntervalSeconds { get; set; }
        public string Error { get; set; }
        public string ErrorDescription { get; set; }
    }

    public sealed class DeviceTokenResult
    {
        public bool Success { get; set; }
        public bool Pending { get; set; }
        public bool SlowDown { get; set; }
        public bool Expired { get; set; }
        public bool AccessDenied { get; set; }
        public bool InvalidGrant { get; set; }
        public int HttpStatusCode { get; set; }
        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }
        public int ExpiresIn { get; set; }
        public string Scope { get; set; }
        public string DeviceId { get; set; }
        public string DisplayName { get; set; }
        public string Error { get; set; }
        public string ErrorDescription { get; set; }
    }

    public sealed class AccountIdentityResult
    {
        public bool Success { get; set; }
        public bool Revoked { get; set; }
        public int HttpStatusCode { get; set; }
        public string UserId { get; set; }
        public string DeviceId { get; set; }
        public string DisplayName { get; set; }
        public string Role { get; set; }
        public string Scope { get; set; }
        public string Error { get; set; }
    }
}

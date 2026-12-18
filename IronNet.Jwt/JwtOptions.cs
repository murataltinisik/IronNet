namespace IronNet.Jwt;

/// <summary>Bound from "IronNet:Services:Jwt".</summary>
public class JwtOptions
{
    /// <summary>HMAC-SHA256 signing secret; at least 32 bytes (UTF-8). Keep it out of source control.</summary>
    public string Secret { get; set; } = string.Empty;
    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public int ExpirationInMinutes { get; set; } = 60;
    public int RefreshTokenExpirationInDays { get; set; } = 7;
}

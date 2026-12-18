using IronNet.Core.Options;
namespace IronNet.Jwt;

/// <summary>Bound from "IronNet:Services:Jwt".</summary>
public class JwtOptions : IValidatedOptions
{
    /// <summary>HMAC-SHA256 signing secret; at least 32 bytes (UTF-8). Keep it out of source control.</summary>
    public string Secret { get; set; } = string.Empty;
    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public int ExpirationInMinutes { get; set; } = 60;
    public int RefreshTokenExpirationInDays { get; set; } = 7;

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(Secret, "Secret")
        .When(!string.IsNullOrWhiteSpace(Secret) && System.Text.Encoding.UTF8.GetByteCount(Secret) < 32, "Secret: must be at least 32 bytes (HS256).")
        .Required(Issuer, "Issuer")
        .Required(Audience, "Audience")
        .AtLeast(ExpirationInMinutes, 1, "ExpirationInMinutes")
        .AtLeast(RefreshTokenExpirationInDays, 1, "RefreshTokenExpirationInDays");
}

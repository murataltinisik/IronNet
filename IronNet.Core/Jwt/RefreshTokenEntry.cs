namespace IronNet.Core.Jwt;

/// <summary>
/// Represents a single refresh token's state in the cache, used to
/// implement rotation and reuse detection: each token belongs to a
/// "family" (all tokens descended from one login), and once used, is
/// marked rather than deleted, so a later attempt to reuse it can be
/// detected as a sign of theft.
/// </summary>
public class RefreshTokenEntry
{
    public string UserId { get; set; } = string.Empty;
    public string FamilyId { get; set; } = string.Empty;
    public bool IsUsed { get; set; }
}
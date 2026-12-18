namespace IronNet.Core.Sessions;

/// <summary>
/// One signed-in device: a refresh token family, from the login that created
/// it until it is revoked or its last refresh token expires.
/// </summary>
public class UserSession
{
    /// <summary>The refresh token family id (the access token's "fid" claim).</summary>
    public string Id { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    /// <summary>Desktop, Mobile, Tablet… when an IUserAgentService is registered.</summary>
    public string? Device { get; set; }
    public string? Browser { get; set; }
    public string? OperatingSystem { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Time of the login or of the last refresh token rotation.</summary>
    public DateTimeOffset LastSeenAt { get; set; }
    /// <summary>Set when listing: the session of the calling request.</summary>
    public bool IsCurrent { get; set; }
}

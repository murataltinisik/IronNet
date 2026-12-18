using System.Security.Claims;

namespace IronNet.Web.Options;

/// <summary>
/// Claim types CurrentUserService reads. Bound from "IronNet:Services:Claims".
/// Change them when tokens come from an identity provider with other names
/// (e.g. Keycloak puts the user id in "sub" and permissions in "scope").
/// </summary>
public class CurrentUserClaims
{
    /// <summary>User id claim. When missing, "sub" is tried as well.</summary>
    public string UserId { get; set; } = ClaimTypes.NameIdentifier;

    public string Role { get; set; } = ClaimTypes.Role;

    public string Permission { get; set; } = "permission";

    /// <summary>Refresh token family id (one per login session).</summary>
    public string FamilyId { get; set; } = "fid";

    /// <summary>Authentication methods claim (RFC 8176 "amr").</summary>
    public string AuthenticationMethod { get; set; } = "amr";

    /// <summary>"amr" values that mean a second factor was used.</summary>
    public string[] TwoFactorMethods { get; set; } = ["mfa", "otp", "hwk"];

    /// <summary>Claim holding the permission version (see IPermissionVersionService).</summary>
    public string PermissionVersion { get; set; } = "pv";
}

using IronNet.Core.Interfaces;

namespace IronNet.Testing;

/// <summary>
/// A current user a test can switch at will: anonymous until <see cref="SignIn"/>
/// is called. The host registers one instance, so changing it between two
/// SendAsync calls changes who sends the next request.
/// <para>
/// UserVerificationBehavior only lets users in whose id is a GUID and whose
/// status the application cached at login; the test host writes an active
/// status on every <see cref="SignIn"/>, so use GUID ids (<see cref="NewId"/>).
/// </para>
/// </summary>
public sealed class TestUser : ICurrentUserService
{
    private readonly HashSet<string> _roles = new(StringComparer.Ordinal);
    private readonly HashSet<string> _permissions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _claims = new(StringComparer.Ordinal);

    /// <summary>Called after every sign in; the host uses it to cache the user's status.</summary>
    internal Action<TestUser>? SignedIn { get; set; }

    /// <summary>A fresh user id in the format IronNet expects (a GUID).</summary>
    public static string NewId() => Guid.NewGuid().ToString();

    public string? UserId { get; private set; }
    public string? FamilyId { get; set; }
    public bool IsAuthenticated => UserId is not null;
    public bool IsTwoFactorAuthenticated { get; set; }
    public IReadOnlyCollection<string> Roles => _roles;
    public IReadOnlyCollection<string> Permissions => _permissions;

    public bool IsInRole(string role) => _roles.Contains(role);
    public bool HasPermission(string permission) => _permissions.Contains(permission);
    public string? GetClaim(string claimType) => _claims.GetValueOrDefault(claimType);

    /// <summary>Becomes the given user; earlier roles, permissions, claims and 2FA state are cleared.</summary>
    public TestUser SignIn(string userId, IEnumerable<string>? roles = null, IEnumerable<string>? permissions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        SignOut();
        UserId = userId;
        FamilyId = Guid.NewGuid().ToString("N");
        _roles.UnionWith(roles ?? []);
        _permissions.UnionWith(permissions ?? []);
        SignedIn?.Invoke(this);
        return this;
    }

    /// <summary>Back to an anonymous request.</summary>
    public TestUser SignOut()
    {
        UserId = null;
        FamilyId = null;
        IsTwoFactorAuthenticated = false;
        _roles.Clear();
        _permissions.Clear();
        _claims.Clear();
        return this;
    }

    public TestUser WithRoles(params string[] roles) { _roles.UnionWith(roles); return this; }
    public TestUser WithPermissions(params string[] permissions) { _permissions.UnionWith(permissions); return this; }

    /// <summary>Sets a token claim such as "pv" (permission version) or "tenant".</summary>
    public TestUser WithClaim(string type, string value) { _claims[type] = value; return this; }

    /// <summary>The token says the user passed a second factor (the "amr" claim of a real token).</summary>
    public TestUser WithTwoFactor(bool passed = true) { IsTwoFactorAuthenticated = passed; return this; }
}

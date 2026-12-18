namespace IronNet.Authentication.ExternalLogins;

public enum ExternalProviderType { Google, Microsoft, GitHub, OpenIdConnect }

public class ExternalProviderOptions
{
    public ExternalProviderType Type { get; set; }
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    /// <summary>Microsoft: "common", "organizations", "consumers" or a tenant id.</summary>
    public string Tenant { get; set; } = "common";
    /// <summary>Extra or replacement scopes; empty uses the provider's defaults.</summary>
    public List<string> Scopes { get; set; } = [];
    /// <summary>OpenIdConnect: endpoints of the provider (Google, Microsoft and GitHub have built-in ones).</summary>
    public string? AuthorizationEndpoint { get; set; }
    public string? TokenEndpoint { get; set; }
    public string? UserInfoEndpoint { get; set; }
}

/// <summary>Where to send the browser, and the state that comes back with the code.</summary>
public sealed record ExternalLoginChallenge(string Url, string State);

/// <summary>The user as the provider knows them.</summary>
public sealed class ExternalIdentity
{
    public string Provider { get; init; } = string.Empty;
    /// <summary>The provider's stable user id; link accounts by (Provider, Subject), never by e-mail alone.</summary>
    public string Subject { get; init; } = string.Empty;
    public string? Email { get; init; }
    /// <summary>True only when the provider states the address is verified.</summary>
    public bool EmailVerified { get; init; }
    public string? Name { get; init; }
    public string? PictureUrl { get; init; }
}

/// <summary>A user's linked external account.</summary>
public class ExternalLoginRecord
{
    public string Provider { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string? Email { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

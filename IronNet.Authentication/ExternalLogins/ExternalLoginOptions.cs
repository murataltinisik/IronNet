using IronNet.Core.Options;

namespace IronNet.Authentication.ExternalLogins;

/// <summary>Bound from "IronNet:Services:ExternalLogins".</summary>
public class ExternalLoginOptions : IValidatedOptions
{
    /// <summary>Providers by the name used in URLs ("google", "microsoft", "github", "company-sso").</summary>
    public Dictionary<string, ExternalProviderOptions> Providers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The only redirect URIs a challenge may use (the client's callback pages).
    /// Without this list an attacker could start a login that sends the code to their site.
    /// </summary>
    public List<string> AllowedRedirectUris { get; set; } = [];

    /// <summary>How long a started login can be completed.</summary>
    public int StateLifetimeMinutes { get; set; } = 10;

    public IEnumerable<string> Validate()
    {
        var errors = new OptionErrors()
            .AtLeast(StateLifetimeMinutes, 1, "StateLifetimeMinutes")
            .When(Providers.Count > 0 && AllowedRedirectUris.Count == 0, "AllowedRedirectUris: at least one callback URI is required.");

        foreach (var uri in AllowedRedirectUris)
            errors.When(!Uri.TryCreate(uri, UriKind.Absolute, out _), $"AllowedRedirectUris: '{uri}' is not an absolute URI.");

        foreach (var (name, provider) in Providers)
        {
            errors.Required(provider.ClientId, $"Providers:{name}:ClientId")
                .Required(provider.ClientSecret, $"Providers:{name}:ClientSecret");
            if (provider.Type == ExternalProviderType.OpenIdConnect)
                errors.Required(provider.AuthorizationEndpoint, $"Providers:{name}:AuthorizationEndpoint")
                    .Required(provider.TokenEndpoint, $"Providers:{name}:TokenEndpoint")
                    .Required(provider.UserInfoEndpoint, $"Providers:{name}:UserInfoEndpoint");
        }
        return errors;
    }
}

using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace IronNet.Authentication.ExternalLogins;

/// <summary>
/// Authorization code flow with PKCE for API backends:
/// <list type="number">
/// <item><see cref="ChallengeAsync"/> returns the provider URL; the client navigates there.</item>
/// <item>The provider redirects to the client's callback with code and state; the client posts them to the API.</item>
/// <item><see cref="CompleteAsync"/> checks the state (one use, same provider), exchanges the code and reads the user.</item>
/// </list>
/// The application then finds or creates its user (IExternalLoginStore) and issues its own tokens.
/// </summary>
public interface IExternalLoginService
{
    IReadOnlyCollection<string> Providers { get; }
    Task<ExternalLoginChallenge> ChallengeAsync(string provider, string redirectUri, CancellationToken cancellationToken = default);
    Task<ExternalIdentity> CompleteAsync(string provider, string code, string state, CancellationToken cancellationToken = default);
}

public sealed class ExternalLoginService(
    IOptions<ExternalLoginOptions> options,
    ICacheService cache,
    IHttpClientFactory httpClients) : IExternalLoginService
{
    public const string HttpClientName = "IronNet.ExternalLogins";

    private sealed record PendingLogin(string Provider, string RedirectUri, string Verifier);

    private ExternalLoginOptions Options => options.Value;

    public IReadOnlyCollection<string> Providers => Options.Providers.Keys;

    public async Task<ExternalLoginChallenge> ChallengeAsync(string provider, string redirectUri, CancellationToken cancellationToken = default)
    {
        var config = Provider(provider);
        if (!Options.AllowedRedirectUris.Contains(redirectUri, StringComparer.Ordinal))
            throw new AuthenticationFailedException("The redirect URI is not allowed.");

        string state = RandomToken();
        string verifier = RandomToken();
        string challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        await cache.SetAsync(StateKey(state), new PendingLogin(provider.ToLowerInvariant(), redirectUri, verifier),
            TimeSpan.FromMinutes(Options.StateLifetimeMinutes), cancellationToken);

        var query = new Dictionary<string, string?>
        {
            ["client_id"] = config.ClientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = string.Join(' ', Scopes(config)),
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256"
        };
        // Google returns no refresh token and Microsoft shows the account picker only when asked.
        if (config.Type == ExternalProviderType.Microsoft) query["prompt"] = "select_account";

        return new ExternalLoginChallenge(QueryHelpers.AddQueryString(Endpoints(config).Authorize, query), state);
    }

    public async Task<ExternalIdentity> CompleteAsync(string provider, string code, string state, CancellationToken cancellationToken = default)
    {
        var config = Provider(provider);
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state))
            throw new AuthenticationFailedException("The login was not completed.");

        // Pull: a state works once, so a replayed callback is refused.
        var pending = await cache.PullAsync<PendingLogin>(StateKey(state), cancellationToken);
        if (pending is null || pending.Provider != provider.ToLowerInvariant())
            throw new AuthenticationFailedException("The login has expired or was started elsewhere. Please try again.");

        var http = httpClients.CreateClient(HttpClientName);
        var endpoints = Endpoints(config);

        using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, endpoints.Token)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = pending.RedirectUri,
                ["client_id"] = config.ClientId,
                ["client_secret"] = config.ClientSecret,
                ["code_verifier"] = pending.Verifier
            })
        };
        tokenRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var tokenResponse = await http.SendAsync(tokenRequest, cancellationToken);
        using var tokenJson = await ReadJsonAsync(tokenResponse, cancellationToken);
        if (!tokenResponse.IsSuccessStatusCode || !tokenJson.RootElement.TryGetProperty("access_token", out var accessToken) || accessToken.ValueKind != JsonValueKind.String)
            throw new AuthenticationFailedException("The provider did not accept the login.");

        string token = accessToken.GetString()!;
        return config.Type == ExternalProviderType.GitHub
            ? await GitHubUserAsync(http, provider, token, cancellationToken)
            : await OidcUserAsync(http, provider, endpoints.UserInfo, token, cancellationToken);
    }

    private static async Task<ExternalIdentity> OidcUserAsync(HttpClient http, string provider, string endpoint, string token, CancellationToken cancellationToken)
    {
        using var json = await GetAsync(http, endpoint, token, cancellationToken);
        var root = json.RootElement;
        string? subject = String(root, "sub");
        if (string.IsNullOrEmpty(subject)) throw new AuthenticationFailedException("The provider returned no user.");

        bool verified = root.TryGetProperty("email_verified", out var v)
            && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.String && v.GetString() == "true");

        return new ExternalIdentity
        {
            Provider = provider.ToLowerInvariant(),
            Subject = subject,
            Email = String(root, "email"),
            EmailVerified = verified,
            Name = String(root, "name"),
            PictureUrl = String(root, "picture")
        };
    }

    private static async Task<ExternalIdentity> GitHubUserAsync(HttpClient http, string provider, string token, CancellationToken cancellationToken)
    {
        using var user = await GetAsync(http, "https://api.github.com/user", token, cancellationToken);
        var root = user.RootElement;
        if (!root.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number)
            throw new AuthenticationFailedException("The provider returned no user.");

        // The profile e-mail is public and unverified; the verified primary address is in /user/emails.
        string? email = null;
        using (var emails = await GetAsync(http, "https://api.github.com/user/emails", token, cancellationToken))
        {
            if (emails.RootElement.ValueKind == JsonValueKind.Array)
                foreach (var item in emails.RootElement.EnumerateArray())
                    if (item.TryGetProperty("primary", out var p) && p.ValueKind == JsonValueKind.True
                        && item.TryGetProperty("verified", out var ok) && ok.ValueKind == JsonValueKind.True)
                        email = String(item, "email");
        }

        return new ExternalIdentity
        {
            Provider = provider.ToLowerInvariant(),
            Subject = id.GetRawText(),
            Email = email ?? String(root, "email"),
            EmailVerified = email is not null,
            Name = String(root, "name") ?? String(root, "login"),
            PictureUrl = String(root, "avatar_url")
        };
    }

    private static async Task<JsonDocument> GetAsync(HttpClient http, string url, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        // GitHub refuses requests without a User-Agent.
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("IronNet", "1.0"));
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new AuthenticationFailedException("The provider did not return the user.");
        return await ReadJsonAsync(response, cancellationToken);
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try { return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken); }
        catch (JsonException) { throw new AuthenticationFailedException("The provider returned an invalid response."); }
    }

    private static string? String(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private ExternalProviderOptions Provider(string name)
        => Options.Providers.TryGetValue(name ?? "", out var config) ? config : throw new AuthenticationFailedException("Unknown login provider.");

    private static IEnumerable<string> Scopes(ExternalProviderOptions config) => config.Scopes.Count > 0 ? config.Scopes : config.Type switch
    {
        ExternalProviderType.GitHub => ["read:user", "user:email"],
        _ => ["openid", "email", "profile"]
    };

    private static (string Authorize, string Token, string UserInfo) Endpoints(ExternalProviderOptions config) => config.Type switch
    {
        ExternalProviderType.Google => ("https://accounts.google.com/o/oauth2/v2/auth", "https://oauth2.googleapis.com/token", "https://openidconnect.googleapis.com/v1/userinfo"),
        ExternalProviderType.Microsoft => ($"https://login.microsoftonline.com/{config.Tenant}/oauth2/v2.0/authorize", $"https://login.microsoftonline.com/{config.Tenant}/oauth2/v2.0/token", "https://graph.microsoft.com/oidc/userinfo"),
        ExternalProviderType.GitHub => ("https://github.com/login/oauth/authorize", "https://github.com/login/oauth/access_token", "https://api.github.com/user"),
        _ => (config.AuthorizationEndpoint!, config.TokenEndpoint!, config.UserInfoEndpoint!)
    };

    private static string StateKey(string state) => $"ExternalLogin:{state}";

    private static string RandomToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
}

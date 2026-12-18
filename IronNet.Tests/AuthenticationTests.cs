using System.Formats.Cbor;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IronNet.Authentication;
using IronNet.Authentication.ExternalLogins;
using IronNet.Authentication.Passkeys;
using IronNet.Caching.Memory;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

/// <summary>A software authenticator: makes the structures a browser and a security key would.</summary>
internal sealed class FakeAuthenticator(string rpId, string origin, bool rsa = false)
{
    private readonly ECDsa _ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly RSA _rsa = RSA.Create(2048);
    public byte[] CredentialId { get; } = RandomNumberGenerator.GetBytes(16);
    public uint Counter { get; set; }
    public byte Flags { get; set; } = 0x01 | 0x04;
    public string Origin { get; set; } = origin;

    public string Id => WebEncoders.Base64UrlEncode(CredentialId);

    public PasskeyAttestation Create(JsonElement options)
    {
        string challenge = options.GetProperty("challenge").GetString()!;
        byte[] authData = [.. AuthData((byte)(Flags | 0x40)), .. new byte[16], (byte)(CredentialId.Length >> 8), (byte)CredentialId.Length, .. CredentialId, .. CoseKey()];

        var att = new CborWriter(CborConformanceMode.Ctap2Canonical);
        att.WriteStartMap(3);
        att.WriteTextString("fmt"); att.WriteTextString("none");
        att.WriteTextString("attStmt"); att.WriteStartMap(0); att.WriteEndMap();
        att.WriteTextString("authData"); att.WriteByteString(authData);
        att.WriteEndMap();

        return new PasskeyAttestation
        {
            Id = Id, Type = "public-key",
            Response = new() { ClientDataJSON = ClientData("webauthn.create", challenge), AttestationObject = WebEncoders.Base64UrlEncode(att.Encode()), Transports = ["internal", "hybrid"] }
        };
    }

    public PasskeyAssertion Get(JsonElement options, string? userHandle = null)
    {
        string challenge = options.GetProperty("challenge").GetString()!;
        string clientData = ClientData("webauthn.get", challenge);
        byte[] authData = AuthData(Flags);
        byte[] signed = [.. authData, .. SHA256.HashData(WebEncoders.Base64UrlDecode(clientData))];
        byte[] signature = rsa
            ? _rsa.SignData(signed, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            : _ec.SignData(signed, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        return new PasskeyAssertion
        {
            Id = Id, Type = "public-key",
            Response = new()
            {
                ClientDataJSON = clientData, AuthenticatorData = WebEncoders.Base64UrlEncode(authData),
                Signature = WebEncoders.Base64UrlEncode(signature), UserHandle = userHandle
            }
        };
    }

    private byte[] AuthData(byte flags)
    {
        Counter = Counter == 0 ? 0 : Counter;
        byte[] count = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(count, Counter);
        return [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), flags, .. count];
    }

    private string ClientData(string type, string challenge)
        => WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(new { type, challenge, origin = Origin, crossOrigin = false }));

    private byte[] CoseKey()
    {
        var w = new CborWriter(CborConformanceMode.Ctap2Canonical);
        if (rsa)
        {
            var p = _rsa.ExportParameters(false);
            w.WriteStartMap(4);
            w.WriteInt32(1); w.WriteInt32(3);
            w.WriteInt32(3); w.WriteInt32(-257);
            w.WriteInt32(-1); w.WriteByteString(p.Modulus!);
            w.WriteInt32(-2); w.WriteByteString(p.Exponent!);
        }
        else
        {
            var p = _ec.ExportParameters(false);
            w.WriteStartMap(5);
            w.WriteInt32(1); w.WriteInt32(2);
            w.WriteInt32(3); w.WriteInt32(-7);
            w.WriteInt32(-1); w.WriteInt32(1);
            w.WriteInt32(-2); w.WriteByteString(p.Q.X!);
            w.WriteInt32(-3); w.WriteByteString(p.Q.Y!);
        }
        w.WriteEndMap();
        return w.Encode();
    }
}

public sealed class AuthContext(DbContextOptions<AuthContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetAuthentication();
}

public class PasskeyTests
{
    private const string Rp = "shop.example";
    private const string Origin = "https://app.shop.example";

    private static PasskeyService Create(IPasskeyStore? store = null, string verification = "required") => new(
        Options.Create(new PasskeyOptions { RelyingPartyId = Rp, RelyingPartyName = "Shop", Origins = [Origin], UserVerification = verification }),
        new MemoryCacheService(), store ?? new InMemoryPasskeyStore());

    private static JsonElement Json(object options) => JsonSerializer.SerializeToElement(options);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Register_and_log_in_with_es256_and_rs256(bool rsa)
    {
        var passkeys = Create();
        var device = new FakeAuthenticator(Rp, Origin, rsa) { Counter = 5 };

        var creation = Json(await passkeys.BeginRegistrationAsync("user-1", "ali@shop.example", "Ali"));
        Assert.Equal(Rp, creation.GetProperty("rp").GetProperty("id").GetString());
        var credential = await passkeys.CompleteRegistrationAsync("user-1", device.Create(creation), "Laptop");
        Assert.Equal(("Laptop", 5u, "internal,hybrid"), (credential.Name, credential.SignCount, credential.Transports));

        // The registered device is excluded from a second registration.
        var again = Json(await passkeys.BeginRegistrationAsync("user-1", "ali@shop.example", "Ali"));
        Assert.Equal(device.Id, again.GetProperty("excludeCredentials")[0].GetProperty("id").GetString());

        device.Counter = 6;
        var result = await passkeys.CompleteLoginAsync(device.Get(Json(await passkeys.BeginLoginAsync()), WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes("user-1"))));
        Assert.Equal(("user-1", credential.Id), (result.UserId, result.CredentialId));
        Assert.Equal(6u, (await passkeys.ListAsync("user-1"))[0].SignCount);
    }

    [Fact]
    public async Task Replayed_challenges_foreign_origins_and_wrong_sites_are_refused()
    {
        var passkeys = Create();
        var device = new FakeAuthenticator(Rp, Origin);
        await passkeys.CompleteRegistrationAsync("u", device.Create(Json(await passkeys.BeginRegistrationAsync("u", "u", "u"))));

        var options = Json(await passkeys.BeginLoginAsync("u"));
        var assertion = device.Get(options);
        await passkeys.CompleteLoginAsync(assertion);
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => passkeys.CompleteLoginAsync(assertion));

        device.Origin = "https://evil.example";
        await Assert.ThrowsAsync<AuthenticationFailedException>(async () => await passkeys.CompleteLoginAsync(device.Get(Json(await passkeys.BeginLoginAsync()))));

        var phished = new FakeAuthenticator("evil.example", Origin);
        await Assert.ThrowsAsync<AuthenticationFailedException>(async () =>
            await passkeys.CompleteRegistrationAsync("u", phished.Create(Json(await passkeys.BeginRegistrationAsync("u", "u", "u")))));

        // A registration challenge cannot be finished as another user.
        var other = new FakeAuthenticator(Rp, Origin);
        await Assert.ThrowsAsync<AuthenticationFailedException>(async () =>
            await passkeys.CompleteRegistrationAsync("attacker", other.Create(Json(await passkeys.BeginRegistrationAsync("u", "u", "u")))));
    }

    [Fact]
    public async Task Bad_signatures_missing_verification_clones_and_other_users_are_refused()
    {
        var passkeys = Create();
        var mine = new FakeAuthenticator(Rp, Origin) { Counter = 10 };
        var theirs = new FakeAuthenticator(Rp, Origin);
        await passkeys.CompleteRegistrationAsync("u1", mine.Create(Json(await passkeys.BeginRegistrationAsync("u1", "a", "a"))));
        await passkeys.CompleteRegistrationAsync("u2", theirs.Create(Json(await passkeys.BeginRegistrationAsync("u2", "b", "b"))));

        var tampered = mine.Get(Json(await passkeys.BeginLoginAsync()));
        mine.Counter = 11;
        tampered.Response.AuthenticatorData = WebEncoders.Base64UrlEncode([.. WebEncoders.Base64UrlDecode(tampered.Response.AuthenticatorData)[..33], 0, 0, 0, 99]);
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => passkeys.CompleteLoginAsync(tampered));

        mine.Flags = 0x01;
        await Assert.ThrowsAsync<AuthenticationFailedException>(async () => await passkeys.CompleteLoginAsync(mine.Get(Json(await passkeys.BeginLoginAsync()))));
        mine.Flags = 0x05;

        // Counter went back: a copy of the key is in use.
        mine.Counter = 3;
        await Assert.ThrowsAsync<AuthenticationFailedException>(async () => await passkeys.CompleteLoginAsync(mine.Get(Json(await passkeys.BeginLoginAsync()))));

        // A login started for u1 cannot be finished with u2's passkey.
        await Assert.ThrowsAsync<AuthenticationFailedException>(async () => await passkeys.CompleteLoginAsync(theirs.Get(Json(await passkeys.BeginLoginAsync("u1")))));

        Assert.False(await passkeys.DeleteAsync("u2", (await passkeys.ListAsync("u1"))[0].Id));
    }

    [Fact]
    public async Task Credentials_are_stored_with_ef_core()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var context = new AuthContext(new DbContextOptionsBuilder<AuthContext>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();
        var passkeys = Create(new EfPasskeyStore<AuthContext>(context));
        var device = new FakeAuthenticator(Rp, Origin) { Counter = 1 };

        await passkeys.CompleteRegistrationAsync("u", device.Create(Json(await passkeys.BeginRegistrationAsync("u", "u", "u"))));
        context.ChangeTracker.Clear();
        device.Counter = 2;
        Assert.Equal("u", (await passkeys.CompleteLoginAsync(device.Get(Json(await passkeys.BeginLoginAsync())))).UserId);

        await Assert.ThrowsAsync<AuthenticationFailedException>(async () =>
            await passkeys.CompleteRegistrationAsync("u", device.Create(Json(await passkeys.BeginRegistrationAsync("u", "u", "u")))));
    }
}

public class ExternalLoginTests
{
    private sealed class FakeProvider : HttpMessageHandler
    {
        public readonly List<string> Calls = [];
        public string? LastTokenBody;
        public Func<string, (HttpStatusCode, object)>? Respond;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            Calls.Add($"{request.Method} {url} {request.Headers.Authorization}");
            if (request.Content is not null) LastTokenBody = await request.Content.ReadAsStringAsync(cancellationToken);
            var (status, body) = Respond!(url);
            return new HttpResponseMessage(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        }
    }

    private static (IExternalLoginService Service, FakeProvider Provider) Build()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IronNet:Services:ExternalLogins:AllowedRedirectUris:0"] = "https://app.example/auth/callback",
            ["IronNet:Services:ExternalLogins:Providers:google:Type"] = "Google",
            ["IronNet:Services:ExternalLogins:Providers:google:ClientId"] = "gid",
            ["IronNet:Services:ExternalLogins:Providers:google:ClientSecret"] = "gsecret",
            ["IronNet:Services:ExternalLogins:Providers:github:Type"] = "GitHub",
            ["IronNet:Services:ExternalLogins:Providers:github:ClientId"] = "hid",
            ["IronNet:Services:ExternalLogins:Providers:github:ClientSecret"] = "hsecret",
        }).Build();
        var provider = new FakeProvider();
        var services = new ServiceCollection();
        services.AddSingleton<IronNet.Core.Interfaces.ICacheService, MemoryCacheService>();
        services.AddIronNetExternalLogins(config);
        services.AddHttpClient(ExternalLoginService.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => provider);
        return (services.BuildServiceProvider().GetRequiredService<IExternalLoginService>(), provider);
    }

    [Fact]
    public async Task Google_login_uses_pkce_and_a_one_time_state()
    {
        var (logins, provider) = Build();
        provider.Respond = url => url.Contains("token")
            ? (HttpStatusCode.OK, new { access_token = "at-1", token_type = "Bearer" })
            : (HttpStatusCode.OK, new { sub = "1098", email = "ali@gmail.com", email_verified = true, name = "Ali", picture = "https://p/1.png" });

        var challenge = await logins.ChallengeAsync("google", "https://app.example/auth/callback");
        var query = QueryHelpers.ParseQuery(new Uri(challenge.Url).Query);
        Assert.StartsWith("https://accounts.google.com/", challenge.Url);
        Assert.Equal(("S256", challenge.State, "gid"), (query["code_challenge_method"].ToString(), query["state"].ToString(), query["client_id"].ToString()));

        var user = await logins.CompleteAsync("google", "code-1", challenge.State);
        Assert.Equal(("google", "1098", "ali@gmail.com", true, "Ali"), (user.Provider, user.Subject, user.Email, user.EmailVerified, user.Name));

        // The verifier sent with the code matches the challenge of the URL.
        var form = QueryHelpers.ParseQuery(provider.LastTokenBody);
        Assert.Equal(query["code_challenge"].ToString(), WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]!))));
        Assert.Contains(provider.Calls, c => c.Contains("userinfo") && c.EndsWith("Bearer at-1"));

        await Assert.ThrowsAsync<AuthenticationFailedException>(() => logins.CompleteAsync("google", "code-1", challenge.State));
    }

    [Fact]
    public async Task Redirects_states_and_providers_are_checked()
    {
        var (logins, provider) = Build();
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => logins.ChallengeAsync("google", "https://evil.example/cb"));
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => logins.ChallengeAsync("facebook", "https://app.example/auth/callback"));
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => logins.CompleteAsync("google", "c", "made-up-state"));

        // A state started for GitHub cannot complete a Google login.
        var github = await logins.ChallengeAsync("github", "https://app.example/auth/callback");
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => logins.CompleteAsync("google", "c", github.State));

        provider.Respond = _ => (HttpStatusCode.BadRequest, new { error = "invalid_grant" });
        var google = await logins.ChallengeAsync("google", "https://app.example/auth/callback");
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => logins.CompleteAsync("google", "bad", google.State));
    }

    [Fact]
    public async Task GitHub_uses_the_verified_primary_address()
    {
        var (logins, provider) = Build();
        provider.Respond = url => url switch
        {
            _ when url.Contains("access_token") => (HttpStatusCode.OK, new { access_token = "gh-1" }),
            _ when url.EndsWith("/user/emails") => (HttpStatusCode.OK, new object[]
            {
                new { email = "old@x.dev", primary = false, verified = true },
                new { email = "me@x.dev", primary = true, verified = true }
            }),
            _ => (HttpStatusCode.OK, new { id = 42, login = "octo", name = (string?)null, email = "public@x.dev", avatar_url = "https://a/42" })
        };

        var challenge = await logins.ChallengeAsync("github", "https://app.example/auth/callback");
        var user = await logins.CompleteAsync("github", "c", challenge.State);
        Assert.Equal(("42", "me@x.dev", true, "octo"), (user.Subject, user.Email, user.EmailVerified, user.Name));
    }

    [Fact]
    public async Task Account_links_belong_to_one_user()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var context = new AuthContext(new DbContextOptionsBuilder<AuthContext>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();
        var store = new EfExternalLoginStore<AuthContext>(context);
        var identity = new ExternalIdentity { Provider = "google", Subject = "1098", Email = "a@b.c" };

        Assert.Null(await store.FindUserAsync("google", "1098"));
        Assert.True(await store.LinkAsync("u1", identity));
        Assert.True(await store.LinkAsync("u1", identity));
        Assert.False(await store.LinkAsync("u2", identity));
        Assert.Equal("u1", await store.FindUserAsync("google", "1098"));
        Assert.Single(await store.ListAsync("u1"));
        Assert.True(await store.UnlinkAsync("u1", "google"));
        Assert.Empty(await store.ListAsync("u1"));
    }

    [Fact]
    public void Settings_are_validated_at_startup()
    {
        var errors = new ExternalLoginOptions
        {
            Providers = { ["sso"] = new ExternalProviderOptions { Type = ExternalProviderType.OpenIdConnect, ClientId = "x" } }
        }.Validate().ToList();
        Assert.Contains(errors, e => e.StartsWith("AllowedRedirectUris"));
        Assert.Contains(errors, e => e.Contains("sso:ClientSecret"));
        Assert.Contains(errors, e => e.Contains("sso:TokenEndpoint"));
    }
}

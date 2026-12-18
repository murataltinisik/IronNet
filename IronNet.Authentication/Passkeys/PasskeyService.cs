using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace IronNet.Authentication.Passkeys;

/// <summary>
/// Passkey registration and login. The Begin methods return the options object
/// for navigator.credentials.create/get (pass it to
/// PublicKeyCredential.parseCreationOptionsFromJSON / parseRequestOptionsFromJSON);
/// the Complete methods take credential.toJSON().
/// <para>
/// Attestation is not requested ("none"), so any authenticator is accepted;
/// what is checked: one-time challenge, origin, RP id, user presence and
/// verification, the signature, and a sign counter that must not go back
/// (a cloned authenticator).
/// </para>
/// </summary>
public interface IPasskeyService
{
    Task<object> BeginRegistrationAsync(string userId, string userName, string displayName, CancellationToken cancellationToken = default);
    Task<PasskeyCredential> CompleteRegistrationAsync(string userId, PasskeyAttestation response, string? name = null, CancellationToken cancellationToken = default);
    /// <summary>Without a user: discoverable login, the browser offers the site's passkeys.</summary>
    Task<object> BeginLoginAsync(string? userId = null, CancellationToken cancellationToken = default);
    Task<PasskeyLoginResult> CompleteLoginAsync(PasskeyAssertion response, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PasskeyCredential>> ListAsync(string userId, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(string userId, Guid id, CancellationToken cancellationToken = default);
}

public sealed class PasskeyService(IOptions<PasskeyOptions> options, ICacheService cache, IPasskeyStore store, TimeProvider? clock = null) : IPasskeyService
{
    private sealed record PendingCeremony(string Type, string? UserId);

    private PasskeyOptions Options => options.Value;
    private DateTime Now => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<object> BeginRegistrationAsync(string userId, string userName, string displayName, CancellationToken cancellationToken = default)
    {
        string challenge = await NewChallengeAsync(new PendingCeremony("create", userId), cancellationToken);
        var existing = await store.ListAsync(userId, cancellationToken);

        return new
        {
            challenge,
            rp = new { id = Options.RelyingPartyId, name = Options.RelyingPartyName },
            user = new { id = WebEncoders.Base64UrlEncode(UserHandle(userId)), name = userName, displayName },
            pubKeyCredParams = new[] { new { type = "public-key", alg = -7 }, new { type = "public-key", alg = -257 } },
            timeout = Options.TimeoutSeconds * 1000,
            attestation = "none",
            // Already registered authenticators are not offered a second time.
            excludeCredentials = existing.Select(c => new { type = "public-key", id = WebEncoders.Base64UrlEncode(c.CredentialId) }),
            authenticatorSelection = new { residentKey = "required", requireResidentKey = true, userVerification = Options.UserVerification }
        };
    }

    public async Task<PasskeyCredential> CompleteRegistrationAsync(string userId, PasskeyAttestation response, string? name = null, CancellationToken cancellationToken = default)
    {
        if (response.Type != "public-key") throw WebAuthn.Invalid();
        byte[] clientData = Decode(response.Response.ClientDataJSON);
        await CheckClientDataAsync(clientData, "webauthn.create", userId, cancellationToken);

        WebAuthn.AuthenticatorData auth;
        try { auth = WebAuthn.ParseAuthenticatorData(WebAuthn.AuthDataOfAttestation(Decode(response.Response.AttestationObject))); }
        catch (Exception ex) when (ex is CborContentException or InvalidOperationException or FormatException) { throw WebAuthn.Invalid(); }

        CheckFlags(auth);
        if (auth.CredentialId is null || auth.PublicKey is null) throw WebAuthn.Invalid();
        if (WebEncoders.Base64UrlEncode(auth.CredentialId) != response.Id.TrimEnd('=')) throw WebAuthn.Invalid();
        WebAuthn.EnsureSupported(auth.PublicKey);

        if (await store.FindAsync(auth.CredentialId, cancellationToken) is not null)
            throw new AuthenticationFailedException("This passkey is already registered.");

        var credential = new PasskeyCredential
        {
            UserId = userId,
            CredentialId = auth.CredentialId,
            PublicKey = auth.PublicKey,
            SignCount = auth.SignCount,
            BackedUp = (auth.Flags & WebAuthn.BackupState) != 0,
            Transports = response.Response.Transports is { Count: > 0 } t ? string.Join(',', t) : null,
            Name = string.IsNullOrWhiteSpace(name) ? "Passkey" : name.Trim()[..Math.Min(name.Trim().Length, 100)],
            CreatedAt = Now
        };
        await store.AddAsync(credential, cancellationToken);
        return credential;
    }

    public async Task<object> BeginLoginAsync(string? userId = null, CancellationToken cancellationToken = default)
    {
        string challenge = await NewChallengeAsync(new PendingCeremony("get", userId), cancellationToken);
        var allowed = userId is null ? [] : await store.ListAsync(userId, cancellationToken);

        return new
        {
            challenge,
            rpId = Options.RelyingPartyId,
            timeout = Options.TimeoutSeconds * 1000,
            userVerification = Options.UserVerification,
            allowCredentials = allowed.Select(c => new
            {
                type = "public-key",
                id = WebEncoders.Base64UrlEncode(c.CredentialId),
                transports = c.Transports?.Split(',') ?? []
            })
        };
    }

    public async Task<PasskeyLoginResult> CompleteLoginAsync(PasskeyAssertion response, CancellationToken cancellationToken = default)
    {
        if (response.Type != "public-key") throw WebAuthn.Invalid();
        byte[] clientData = Decode(response.Response.ClientDataJSON);
        var pending = await CheckClientDataAsync(clientData, "webauthn.get", expectedUser: null, cancellationToken);

        var credential = await store.FindAsync(Decode(response.Id), cancellationToken)
            ?? throw new AuthenticationFailedException("This passkey is not registered.");

        // A login started for one user cannot be finished with another user's passkey.
        if (pending.UserId is not null && pending.UserId != credential.UserId) throw WebAuthn.Invalid();
        if (!string.IsNullOrEmpty(response.Response.UserHandle) && !Decode(response.Response.UserHandle).AsSpan().SequenceEqual(UserHandle(credential.UserId)))
            throw WebAuthn.Invalid();

        byte[] authData = Decode(response.Response.AuthenticatorData);
        var auth = WebAuthn.ParseAuthenticatorData(authData);
        CheckFlags(auth);

        byte[] signed = [.. authData, .. SHA256.HashData(clientData)];
        bool valid;
        try { valid = WebAuthn.Verify(credential.PublicKey, signed, Decode(response.Response.Signature)); }
        catch (CryptographicException) { valid = false; }
        if (!valid) throw new AuthenticationFailedException("The passkey signature is invalid.");

        // Counters only grow; synced passkeys always send 0.
        if (auth.SignCount != 0 || credential.SignCount != 0)
        {
            if (auth.SignCount <= credential.SignCount)
                throw new AuthenticationFailedException("This passkey may have been cloned. Sign in another way and remove it.");
            credential.SignCount = auth.SignCount;
        }
        credential.BackedUp = (auth.Flags & WebAuthn.BackupState) != 0;
        credential.LastUsedAt = Now;
        await store.UpdateAsync(credential, cancellationToken);

        return new PasskeyLoginResult(credential.UserId, credential.Id);
    }

    public Task<IReadOnlyList<PasskeyCredential>> ListAsync(string userId, CancellationToken cancellationToken = default)
        => store.ListAsync(userId, cancellationToken);

    public Task<bool> DeleteAsync(string userId, Guid id, CancellationToken cancellationToken = default)
        => store.DeleteAsync(userId, id, cancellationToken);

    private async Task<string> NewChallengeAsync(PendingCeremony ceremony, CancellationToken cancellationToken)
    {
        string challenge = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        await cache.SetAsync(Key(challenge), ceremony, TimeSpan.FromSeconds(Options.TimeoutSeconds), cancellationToken);
        return challenge;
    }

    private async Task<PendingCeremony> CheckClientDataAsync(byte[] clientDataJson, string type, string? expectedUser, CancellationToken cancellationToken)
    {
        string? actualType, challenge, origin;
        bool crossOrigin;
        try
        {
            using var json = JsonDocument.Parse(clientDataJson);
            var root = json.RootElement;
            actualType = root.GetProperty("type").GetString();
            challenge = root.GetProperty("challenge").GetString();
            origin = root.GetProperty("origin").GetString();
            crossOrigin = root.TryGetProperty("crossOrigin", out var co) && co.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { throw WebAuthn.Invalid(); }

        if (actualType != type || string.IsNullOrEmpty(challenge)) throw WebAuthn.Invalid();

        // Pulled: a challenge is accepted once, whatever the outcome.
        var pending = await cache.PullAsync<PendingCeremony>(Key(challenge), cancellationToken);
        if (pending is null || pending.Type != type[9..] || expectedUser is not null && pending.UserId != expectedUser)
            throw new AuthenticationFailedException("The passkey request has expired. Please try again.");

        if (crossOrigin || !Options.Origins.Contains(origin ?? "", StringComparer.Ordinal))
            throw new AuthenticationFailedException("The passkey was used on another site.");

        return pending;
    }

    private void CheckFlags(WebAuthn.AuthenticatorData auth)
    {
        if (!auth.RpIdHash.AsSpan().SequenceEqual(SHA256.HashData(Encoding.UTF8.GetBytes(Options.RelyingPartyId))))
            throw new AuthenticationFailedException("The passkey belongs to another site.");
        if ((auth.Flags & WebAuthn.UserPresent) == 0) throw WebAuthn.Invalid();
        if (Options.UserVerification == "required" && (auth.Flags & WebAuthn.UserVerified) == 0)
            throw new AuthenticationFailedException("The passkey did not verify the user.");
    }

    /// <summary>The WebAuthn user handle: the user id, at most 64 bytes, no personal data.</summary>
    private static byte[] UserHandle(string userId)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(userId);
        return bytes.Length <= 64 ? bytes : SHA256.HashData(bytes);
    }

    private static byte[] Decode(string base64Url)
    {
        try { return WebEncoders.Base64UrlDecode(base64Url.TrimEnd('=')); }
        catch (FormatException) { throw WebAuthn.Invalid(); }
    }

    private static string Key(string challenge) => $"Passkey:{challenge}";
}

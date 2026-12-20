<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Authentication

## Registration

- `IServiceCollection AddIronNetExternalLogins(this IServiceCollection services, IConfiguration configuration)`: External logins from "IronNet:Services:ExternalLogins". With a DbContext the account links are stored there (map with `ApplyIronNetAuthentication`).
- `IServiceCollection AddIronNetExternalLoginStore<TContext>(this IServiceCollection services)`
- `IServiceCollection AddIronNetPasskeys<TContext>(this IServiceCollection services, IConfiguration configuration)`: Passkeys from "IronNet:Services:Passkeys", stored in `TContext`.
- `IServiceCollection AddIronNetPasskeys(this IServiceCollection services, IConfiguration configuration)`: Passkeys kept in memory (tests, demos) unless an IPasskeyStore is registered.
- `ModelBuilder ApplyIronNetAuthentication(this ModelBuilder modelBuilder)`: Maps "ExternalLogins" and "Passkeys". Add a migration afterwards.

## `IExternalLoginService`

Authorization code flow with PKCE for API backends: `ChallengeAsync` returns the provider URL; the client navigates there. The provider redirects to the client's callback with code and state; the client posts them to the API. `CompleteAsync` checks the state (one use, same provider), exchanges the code and reads the user. The application then finds or creates its user (IExternalLoginStore) and issues its own tokens.

- `IReadOnlyCollection<string> Providers { get; }`
- `Task<ExternalLoginChallenge> ChallengeAsync(string provider, string redirectUri, CancellationToken cancellationToken = default)`
- `Task<ExternalIdentity> CompleteAsync(string provider, string code, string state, CancellationToken cancellationToken = default)`

## `IExternalLoginStore`

Links between application users and external accounts.

- `Task<string?> FindUserAsync(string provider, string subject, CancellationToken cancellationToken = default)`: The user linked to this external account (and records the use), or null.
- `Task<bool> LinkAsync(string userId, ExternalIdentity identity, CancellationToken cancellationToken = default)`: Links; refuses (false) when the account is already linked to another user.
- `Task<bool> UnlinkAsync(string userId, string provider, CancellationToken cancellationToken = default)`
- `Task<IReadOnlyList<ExternalLoginRecord>> ListAsync(string userId, CancellationToken cancellationToken = default)`

## `IPasskeyService`

Passkey registration and login. The Begin methods return the options object for navigator.credentials.create/get (pass it to PublicKeyCredential.parseCreationOptionsFromJSON / parseRequestOptionsFromJSON); the Complete methods take credential.toJSON(). Attestation is not requested ("none"), so any authenticator is accepted; what is checked: one-time challenge, origin, RP id, user presence and verification, the signature, and a sign counter that must not go back (a cloned authenticator).

- `Task<object> BeginRegistrationAsync(string userId, string userName, string displayName, CancellationToken cancellationToken = default)`
- `Task<PasskeyCredential> CompleteRegistrationAsync(string userId, PasskeyAttestation response, string? name = null, CancellationToken cancellationToken = default)`
- `Task<object> BeginLoginAsync(string? userId = null, CancellationToken cancellationToken = default)`: Without a user: discoverable login, the browser offers the site's passkeys.
- `Task<PasskeyLoginResult> CompleteLoginAsync(PasskeyAssertion response, CancellationToken cancellationToken = default)`
- `Task<IReadOnlyList<PasskeyCredential>> ListAsync(string userId, CancellationToken cancellationToken = default)`
- `Task<bool> DeleteAsync(string userId, Guid id, CancellationToken cancellationToken = default)`

## `IPasskeyStore`

- `Task<PasskeyCredential?> FindAsync(byte[] credentialId, CancellationToken cancellationToken)`
- `Task<IReadOnlyList<PasskeyCredential>> ListAsync(string userId, CancellationToken cancellationToken)`
- `Task AddAsync(PasskeyCredential credential, CancellationToken cancellationToken)`
- `Task UpdateAsync(PasskeyCredential credential, CancellationToken cancellationToken)`
- `Task<bool> DeleteAsync(string userId, Guid id, CancellationToken cancellationToken)`

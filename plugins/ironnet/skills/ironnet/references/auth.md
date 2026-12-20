<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# Authentication: 2FA, sessions, external logins, passkeys, impersonation

## Two-factor authentication

```csharp
// setup: show the QR code, store the secret encrypted after the first valid code
var setup = _twoFactor.BeginSetup("Shop", user.Email);
var recovery = _twoFactor.GenerateRecoveryCodes();      // show Codes once, store Hashes

// login, after the password check
if (!_twoFactor.IsDeviceRemembered(cookie, user.Id, user.SecurityStamp)
    && !await _twoFactor.VerifyCodeAsync(user.Id, secret, request.Code))
    throw new InvalidCredentialsException(...);
claims.Add(new Claim("amr", "mfa"));
claims.Add(new Claim("pv", await _permissionVersions.GetVersionAsync(user.Id)));
```

Mark sensitive requests with `[RequireTwoFactor]` or require it per role
(`IronNet:Behaviors:TwoFactor:RequiredForRoles`). After changing a user's roles call
`_permissionVersions.InvalidateUserAsync(userId)` (`InvalidateAllAsync()` after changing a role):
with `pipeline.UsePermissionVersion = true` older tokens get 401 and the client refreshes them.

## Sessions and devices

`AddIronNetJwt` records a session for every refresh token family: device, browser, OS and IP of
the login, updated on each refresh. Users can see where they are signed in and sign devices out:

```csharp
var sessions = await _sessions.ListAsync(userId);          // IsCurrent marks the caller's device
await _sessions.RevokeAsync(userId, sessionId);             // false if it is not the user's session
await _sessions.RevokeOthersAsync(userId, _currentUser.FamilyId);
await _sessions.RevokeAllAsync(userId);                     // e.g. after a password change
```

A revoked session's refresh token stops working at once. Its access token is refused by
`UserVerificationBehavior` from the next request (it checks the family's revoked marker), so a
stolen token does not live until it expires. Device names come from `IUserAgentService` when one is
registered.

## External logins and passkeys

```json
"ExternalLogins": {
  "AllowedRedirectUris": [ "https://app.example.com/auth/callback" ],
  "Providers": {
    "google":    { "Type": "Google",    "ClientId": "...", "ClientSecret": "..." },
    "microsoft": { "Type": "Microsoft", "ClientId": "...", "ClientSecret": "...", "Tenant": "common" },
    "github":    { "Type": "GitHub",    "ClientId": "...", "ClientSecret": "..." }
  }
}
```

```csharp
services.AddIronNetExternalLogins(configuration).AddIronNetExternalLoginStore<AppDbContext>();

// GET /auth/external/{provider}?redirectUri=...  -> the client navigates to Url
var challenge = await _logins.ChallengeAsync(provider, redirectUri);
// POST /auth/external/{provider} { code, state }  (from the callback page)
var identity = await _logins.CompleteAsync(provider, code, state);
string? userId = await _loginStore.FindUserAsync(identity.Provider, identity.Subject);
// none: create the user (or ask to sign in and link); only trust identity.Email when EmailVerified
```

The flow uses PKCE and a one-time state bound to the provider, and only the configured redirect
URIs. Other OpenID Connect providers: `"Type": "OpenIdConnect"` with the three endpoints.

Passkeys (`services.AddIronNetPasskeys<AppDbContext>(configuration)`, settings
`RelyingPartyId`, `RelyingPartyName`, `Origins`):

```csharp
var options = await _passkeys.BeginRegistrationAsync(userId, user.Email, user.FullName);
// browser: navigator.credentials.create({ publicKey: PublicKeyCredential.parseCreationOptionsFromJSON(options) })
await _passkeys.CompleteRegistrationAsync(userId, credential /* credential.toJSON() */, "MacBook");

var request = await _passkeys.BeginLoginAsync();          // no user: the browser offers the site's passkeys
var result = await _passkeys.CompleteLoginAsync(assertion); // result.UserId is verified
```

Checked: one-time challenge, origin, RP id, user presence and verification, ES256/RS256 signature,
and the sign counter (a counter going back means a cloned key). Attestation is not requested, so
every authenticator (phone, security key, password manager) works. Map both tables with
`modelBuilder.ApplyIronNetAuthentication()`.

## Impersonation

Support staff can see the application as a user, with a short-lived token and an audit trail:

```csharp
services.AddIronNetImpersonation(configuration);   // IronNet:Impersonation: MaxMinutes, ProtectedRoles, ReadOnly

[RequirePermission("Users.Impersonate")]
public sealed record ImpersonateCommand(Guid UserId, string Reason) : ICommand<ImpersonationToken>;
// handler:
var token = await _impersonation.StartAsync(new ImpersonationStart
{
    ActorId = _currentUser.UserId!, TargetUserId = user.Id.ToString(), Reason = request.Reason,
    TargetClaims = await _claims.BuildAsync(user)      // what the user's own login would get
});
await _impersonation.EndAsync(token.SessionId);         // or let it expire (no refresh token)
```

The token carries the admin in the `act` claim (`ICurrentUserService.ImpersonatorId`). Refused:
yourself, nested sessions, users with protected roles, a missing reason. `ImpersonationBehavior`
refuses ended sessions, `[DenyWhileImpersonating]` requests (password, 2FA, payments) and, with
`ReadOnly`, every command; commands that run are written to `IImpersonationAuditSink` (and the log).
Write the target's user status to the cache as at login, `UserVerificationBehavior` checks it.

<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Jwt

## Registration

- `void AddIronNetJwt(this IServiceCollection services, IConfiguration configuration)`: Registers `JwtService` along with its configuration, bound from the consuming application's configuration.
- `void AddIronNetImpersonation(this IServiceCollection services, IConfiguration configuration)`: Admin impersonation (`IImpersonationService`), settings from "IronNet:Impersonation". Needs AddIronNetJwt and a cache.

## `IImpersonationService`

Lets an admin see the application as a user: a short-lived access token for the user with the admin in the "act" claim. No refresh token is issued. ImpersonationBehavior refuses ended sessions and [DenyWhileImpersonating] requests and audits every command.

- `Task<ImpersonationToken> StartAsync(ImpersonationStart start, CancellationToken cancellationToken = default)`
- `Task<bool> EndAsync(string sessionId, CancellationToken cancellationToken = default)`: Ends the session now; its token is refused from the next request.

<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# HTTP and API surface: outgoing HTTP, ETags, versions, OpenAPI, settings, flags, telemetry

## Outgoing HTTP

`IronNet.Http` gives every `HttpClient` of the application, IronNet's own included (captcha, SMS,
push, external logins, webhooks), the standard resilience pipeline:

```csharp
builder.Services.AddIronNetHttpDefaults(builder.Configuration);

// or for one client, with its own adjustments
builder.Services.AddHttpClient<PaymentClient>().AddIronNetResilience(o => o.Retries = 1);
```

- **Retries** on network errors, 5xx, 408, 429 and attempt timeouts, with exponential backoff and jitter;
  a `Retry-After` header is honored.
- **Only safe methods are retried** (GET, HEAD, OPTIONS…). A POST whose answer was lost may already have
  happened (an SMS sent, an OAuth code used); set `RetryUnsafeMethods` for idempotent APIs.
- **Timeouts** per attempt and for the whole request, and a **circuit breaker** that fails fast
  (`BrokenCircuitException`) while a service is down.
- The incoming request's `X-Correlation-Id` is sent with outgoing calls.

```json
"IronNet": { "Services": { "Http": {
  "Retries": 3, "RetryDelaySeconds": 1, "RetryUnsafeMethods": false,
  "AttemptTimeoutSeconds": 10, "TotalTimeoutSeconds": 30,
  "BreakerFailureRatio": 0.5, "BreakerMinimumThroughput": 20, "BreakDurationSeconds": 15
} } }
```

## ETags and conditional requests

```csharp
app.UseRouting();
app.UseIronNetETags();
```

- A successful GET with a JSON body gets a weak `ETag` hashed from the body; when the client sends it back
  as `If-None-Match` and nothing changed, the answer is `304 Not Modified` without a body.
- A JSON object with a top-level `concurrencyStamp` (an `IConcurrencyAware` entity, or a DTO that carries
  its stamp) gets the strong ETag of that stamp, on GET and on the response of an update.
- Updates and deletes check the client's version with `If-Match`:

```csharp
public async Task<UpdateProductResponse> Handle(UpdateProductCommand request, CancellationToken ct)
{
    var product = await _products.GetAsync(p => p.Id == request.Id, cancellationToken: ct) ?? throw ...;
    _preconditions.Check(product); // IRequestPreconditions: 412 when If-Match names another version
    ...
}
```

`If-Match: *` and requests without the header pass; `"IronNet:Services:Preconditions": { "RequireIfMatch": true }`
answers PUT, PATCH and DELETE without it with 428. Weak tags never satisfy `If-Match`. Streamed endpoints
opt out with `[NoETag]`; responses over `IronNet:Services:ETag:MaxBodyBytes` (1 MB) are passed through
without an ETag. Language keys: `Exceptions.Precondition.Failed`, `Exceptions.Precondition.Required`.

## API versions

```csharp
builder.Services.AddIronNetApiVersioning(builder.Configuration);
...
app.UseRouting();
app.UseIronNetApiVersioning();
```

```csharp
[ApiController, ApiVersion("2.0"), Route("api/v{version:apiVersion}/products")]
public class ProductsV2Controller : ControllerBase { ... }
```

The version comes from the URL segment, the `X-Api-Version` header or `?api-version=`; a request without one
uses `DefaultVersion`. Responses list `api-supported-versions` and `api-deprecated-versions`. Retirement is
planned in configuration:

```json
"IronNet": { "Services": { "ApiVersioning": {
  "DefaultVersion": "1.0",
  "Versions": [
    { "Version": "1.0", "DeprecatedAt": "2027-01-01", "SunsetAt": "2027-07-01", "Link": "https://docs.example.com/v2" }
  ]
} } }
```

From `DeprecatedAt` responses carry `Deprecation` (RFC 9745), `Sunset` (RFC 8594) and `Link` headers and
calls are logged, so the last clients can be found; after `SunsetAt` the version answers 410 Gone
(`RejectAfterSunset`, key `Exceptions.Api.VersionRetired`). Swagger/OpenAPI documents can be grouped per
version (`'v'VVV`).

## OpenAPI

```csharp
builder.Services.AddOpenApi(o => o.AddIronNet());
```

IronNet's rules live on the MediatR requests, not on the controllers, so a plain OpenAPI document does not know
them. `AddIronNet` finds the request each action sends (a request parameter, a request created in the action's
body, or `[HandlesRequest(typeof(...))]`) and writes into the operation what IronNet enforces:

- the Bearer security requirement (none for `[AllowAnonymousRequest]`, the API key scheme as an alternative for
  `[AllowApiKey]`) and a 401 response;
- `[RequirePermission]`, `[RequireRole]`, `[RequireTwoFactor]` → description lines and a 403 response;
- `[RateLimit]` → 429, `[Idempotent]` → 409, `[Cacheable]`, `[RequireRecaptcha]`, `[FeatureGate]` → description;
- everything as an `x-ironnet` extension for tools and generated clients.

Responses documented with XML comments or `[ProducesResponseType]` keep their own text.

## Runtime settings

Configuration values an admin can change without a redeploy. Overrides live in the database and sit on top of
appsettings and environment variables, so `IConfiguration`, `IOptionsMonitor<T>` and `IOptionsSnapshot<T>`
see them (a singleton `IOptions<T>` keeps its startup value).

```csharp
builder.Services.AddIronNetRuntimeSettings<AppDbContext>(builder.Configuration); // after other config sources
// OnModelCreating: modelBuilder.ApplyIronNetRuntimeSettings();

await runtimeSettings.SetAsync("IronNet:Services:Http:Retries", "5");   // null removes the override
var banner = runtimeSettings.Get("Shop:Banner");
```

- Only `AllowedKeys` can change (`"Shop:*"`, exact keys); `DeniedKeys` win over them and by default cover
  connection strings, JWT settings and anything named like a secret, password, token or key.
- A value is checked against the IronNet options bound to its section before it is saved: `Retries = 500`
  or `"many"` for a number is refused (`RuntimeSettingInvalidException`, with the option errors).
- Other instances read changes every `RefreshSeconds` (30); a missing table only logs a warning.
- Each override records when and by whom it was changed (`Overrides`).

```json
"IronNet": { "Services": { "RuntimeSettings": { "AllowedKeys": [ "Shop:*", "IronNet:Services:Http:*" ] } } }
```

Language keys: `Exceptions.Settings.NotAllowed`, `Exceptions.Settings.Invalid`.

## Feature flags

```csharp
builder.Services.AddIronNetFeatureFlags(builder.Configuration);

[FeatureGate("NewCheckout")] public class PlaceOrderCommand : IRequest<OrderDto> { ... }

if (await _features.IsEnabledAsync("Reports")) { ... }
await _flagManager.SetAsync(new FeatureFlag { Name = "NewCheckout", Enabled = true, Percentage = 10, Roles = ["BETA"] });
```

```json
"FeatureFlags": { "Flags": { "NewCheckout": { "Enabled": true, "Percentage": 20, "Users": ["42"], "Tenants": ["acme"] } } }
```

## Telemetry

```csharp
builder.Services.AddIronNetTelemetry(builder.Configuration);   // IronNet:Telemetry:OtlpEndpoint = http://collector:4317
```

Traces: HTTP requests, outgoing HTTP calls, every MediatR request, background jobs, webhook deliveries.
Metrics: `ironnet.request.duration`, `ironnet.outbox.messages`, `ironnet.jobs.runs` / `.duration`,
`ironnet.webhooks.deliveries`, `ironnet.security.refusals`, `ironnet.features.evaluations`, plus ASP.NET
Core, HttpClient and runtime metrics. Without an endpoint nothing is exported.

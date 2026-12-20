using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using IronNet.Core.Attributes;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace IronNet.OpenApi;

public class IronNetOpenApiOptions
{
    /// <summary>Header of the application's API keys, shown for [AllowApiKey] requests.</summary>
    public string ApiKeyHeader { get; set; } = "X-Api-Key";
    /// <summary>Write the requirements into each operation's description too (Scalar shows them there).</summary>
    public bool DescribeRequirements { get; set; } = true;
}

/// <summary>What IronNet enforces for one endpoint, merged over the requests it sends.</summary>
public sealed record EndpointRequirements(
    bool Anonymous,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<string> Roles,
    bool ApiKey,
    RateLimitAttribute? RateLimit,
    bool TwoFactor,
    bool Captcha,
    IdempotentAttribute? Idempotent,
    CacheableAttribute? Cacheable,
    IReadOnlyList<string> Features,
    IReadOnlyList<string> Requests,
    SingleInstanceAttribute? SingleInstance = null,
    IReadOnlyList<string>? PlanFeatures = null,
    IReadOnlyList<string>? Quotas = null)
{
    public static EndpointRequirements? For(MethodInfo action)
    {
        var requests = RequestTypes.Of(action);
        if (requests.Count == 0) return null;
        T? One<T>() where T : Attribute => requests.Select(r => r.GetCustomAttribute<T>(inherit: true)).FirstOrDefault(a => a is not null);
        return new EndpointRequirements(
            requests.All(r => r.IsDefined(typeof(AllowAnonymousRequestAttribute), inherit: true)),
            requests.SelectMany(r => r.GetCustomAttribute<RequirePermissionAttribute>(inherit: true)?.Permissions ?? []).Distinct().ToList(),
            requests.SelectMany(r => r.GetCustomAttribute<RequireRoleAttribute>(inherit: true)?.Roles ?? []).Distinct().ToList(),
            requests.Any(r => r.IsDefined(typeof(AllowApiKeyAttribute), inherit: true)),
            One<RateLimitAttribute>(),
            requests.Any(r => r.IsDefined(typeof(RequireTwoFactorAttribute), inherit: true)),
            requests.Any(r => r.IsDefined(typeof(RequireRecaptchaAttribute), inherit: true)),
            One<IdempotentAttribute>(),
            One<CacheableAttribute>(),
            requests.SelectMany(r => r.GetCustomAttributes<FeatureGateAttribute>(inherit: true).Select(f => f.Feature)).Distinct().ToList(),
            requests.Select(r => r.Name).ToList(),
            One<SingleInstanceAttribute>(),
            requests.SelectMany(r => r.GetCustomAttributes<RequiresPlanFeatureAttribute>(inherit: true).Select(f => f.Feature)).Distinct().ToList(),
            requests.SelectMany(r => r.GetCustomAttributes<ConsumesQuotaAttribute>(inherit: true).Select(q => q.Metric)).Distinct().ToList());
    }
}

public sealed class IronNetOperationTransformer(IronNetOpenApiOptions options) : IOpenApiOperationTransformer
{
    public const string BearerScheme = "Bearer";
    public const string ApiKeyScheme = "ApiKey";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is not ControllerActionDescriptor action) return Task.CompletedTask;
        var r = EndpointRequirements.For(action.MethodInfo);
        if (r is null) return Task.CompletedTask;

        operation.Responses ??= new OpenApiResponses();
        var notes = new List<string>();
        if (!r.Anonymous)
        {
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(BearerScheme, context.Document)] = [] });
            if (r.ApiKey)
            {
                operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(ApiKeyScheme, context.Document)] = [] });
                notes.Add($"Also callable with an API key (`{options.ApiKeyHeader}`).");
            }
            Respond(operation, "401", "Not signed in, or the token expired.");
        }
        else notes.Add("Anonymous.");

        if (r.Permissions.Count > 0) notes.Add($"Permission (any of): {Codes(r.Permissions)}.");
        if (r.Roles.Count > 0) notes.Add($"Role (any of): {Codes(r.Roles)}.");
        if (r.Permissions.Count > 0 || r.Roles.Count > 0 || r.TwoFactor) Respond(operation, "403", "Missing permission, role or second factor.");
        if (r.TwoFactor) notes.Add("Requires a second factor (two-factor sign-in).");
        if (r.Captcha) notes.Add("Requires a CAPTCHA token.");
        if (r.RateLimit is { } limit)
        {
            notes.Add($"Rate limit: {limit.MaxRequests} requests per {limit.WindowSeconds} s.");
            Respond(operation, "429", "Too many requests; retry after the Retry-After header.");
        }
        if (r.Idempotent is { } idempotent)
        {
            notes.Add($"Idempotent: the same IdempotencyKey within {idempotent.ExpirationInMinutes} min returns the first response.");
            Respond(operation, "409", "The same request is still running.");
        }
        if (r.SingleInstance is { } single)
        {
            notes.Add(single.WaitSeconds > 0
                ? $"One at a time{(single.Key.Length > 0 ? $" per {single.Key}" : "")}; a second call waits up to {single.WaitSeconds} s."
                : $"One at a time{(single.Key.Length > 0 ? $" per {single.Key}" : "")}; a second call is refused.");
            Respond(operation, "409", "The same operation is already running.");
        }
        if (r.Cacheable is { } cache) notes.Add($"Cached for {cache.ExpirationInMinutes} min{(cache.PerUser ? " per user" : "")}.");
        if (r.Features.Count > 0) notes.Add($"Behind feature flag {Codes(r.Features)}.");
        if (r.PlanFeatures is { Count: > 0 } plan) notes.Add($"Needs plan feature {Codes(plan)}.");
        if (r.Quotas is { Count: > 0 } quotas) notes.Add($"Uses plan quota {Codes(quotas)}.");
        if (r.PlanFeatures is { Count: > 0 } || r.Quotas is { Count: > 0 })
            Respond(operation, "402", "The plan does not include this, or its limit is reached.");

        if (options.DescribeRequirements && notes.Count > 0)
        {
            var text = new StringBuilder(operation.Description?.TrimEnd() ?? "");
            if (text.Length > 0) text.Append("\n\n");
            text.Append(string.Join("\n", notes.Select(n => "- " + n)));
            operation.Description = text.ToString();
        }

        operation.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        operation.Extensions["x-ironnet"] = new JsonNodeExtension(Extension(r));
        return Task.CompletedTask;
    }

    private static string Codes(IEnumerable<string> values) => string.Join(", ", values.Select(v => $"`{v}`"));

    // An existing response (from XML comments or [ProducesResponseType]) keeps its description.
    private static void Respond(OpenApiOperation operation, string status, string description)
    {
        if (!operation.Responses!.ContainsKey(status)) operation.Responses[status] = new OpenApiResponse { Description = description };
    }

    private static JsonObject Extension(EndpointRequirements r)
    {
        var json = new JsonObject
        {
            ["anonymous"] = r.Anonymous,
            ["requests"] = new JsonArray(r.Requests.Select(x => (JsonNode)x).ToArray())
        };
        if (r.Permissions.Count > 0) json["permissions"] = new JsonArray(r.Permissions.Select(x => (JsonNode)x).ToArray());
        if (r.Roles.Count > 0) json["roles"] = new JsonArray(r.Roles.Select(x => (JsonNode)x).ToArray());
        if (r.ApiKey) json["apiKey"] = true;
        if (r.TwoFactor) json["twoFactor"] = true;
        if (r.Captcha) json["captcha"] = true;
        if (r.RateLimit is { } l) json["rateLimit"] = new JsonObject { ["requests"] = l.MaxRequests, ["windowSeconds"] = l.WindowSeconds };
        if (r.SingleInstance is { } si) json["singleInstance"] = new JsonObject { ["key"] = si.Key, ["waitSeconds"] = si.WaitSeconds };
        if (r.Idempotent is { } i) json["idempotent"] = new JsonObject { ["minutes"] = i.ExpirationInMinutes };
        if (r.Cacheable is { } c) json["cache"] = new JsonObject { ["minutes"] = c.ExpirationInMinutes, ["perUser"] = c.PerUser };
        if (r.Features.Count > 0) json["features"] = new JsonArray(r.Features.Select(x => (JsonNode)x).ToArray());
        if (r.PlanFeatures is { Count: > 0 } p) json["planFeatures"] = new JsonArray(p.Select(x => (JsonNode)x).ToArray());
        if (r.Quotas is { Count: > 0 } q) json["quotas"] = new JsonArray(q.Select(x => (JsonNode)x).ToArray());
        return json;
    }
}

/// <summary>Declares the Bearer (JWT) and API key schemes the operations refer to.</summary>
public sealed class IronNetDocumentTransformer(IronNetOpenApiOptions options) : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes.TryAdd(IronNetOperationTransformer.BearerScheme, new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "The access token from the login endpoint."
        });
        document.Components.SecuritySchemes.TryAdd(IronNetOperationTransformer.ApiKeyScheme, new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = options.ApiKeyHeader,
            Description = "For endpoints that allow API keys."
        });
        return Task.CompletedTask;
    }
}

public static class IronNetOpenApiExtensions
{
    /// <summary>
    /// <c>builder.Services.AddOpenApi(o => o.AddIronNet());</c> — every operation
    /// shows what IronNet enforces for the request it sends.
    /// </summary>
    public static OpenApiOptions AddIronNet(this OpenApiOptions openApi, Action<IronNetOpenApiOptions>? configure = null)
    {
        var options = new IronNetOpenApiOptions();
        configure?.Invoke(options);
        openApi.AddDocumentTransformer(new IronNetDocumentTransformer(options));
        openApi.AddOperationTransformer(new IronNetOperationTransformer(options));
        return openApi;
    }
}

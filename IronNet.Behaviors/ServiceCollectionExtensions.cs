using IronNet.Core.Options;
using IronNet.Behaviors.Options;
using MediatR;
using Microsoft.Extensions.Configuration;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.Behaviors;

/// <summary>Application-specific behaviors that AddIronNetBehaviors slots into the framework order.</summary>
public sealed class IronNetPipeline
{
    /// <summary>
    /// Run before AuthorizationBehavior: authentication steps such as an API
    /// key verifier (it must call IApiKeyContext.MarkAuthenticated).
    /// </summary>
    public List<Type> Authentication { get; } = [];

    /// <summary>Run right after the user was verified (e.g. a session check).</summary>
    public List<Type> AfterAuthentication { get; } = [];

    /// <summary>Run after validation and caching, just outside the transaction.</summary>
    public List<Type> BeforeTransaction { get; } = [];

    /// <summary>
    /// Add the framework's AuditLogBehavior (requires an IAuditLogWriter
    /// registration). Named differently from the template's own AuditBehavior
    /// so both can be referenced from one file.
    /// </summary>
    public bool UseAuditBehavior { get; set; }

    /// <summary>
    /// Add PermissionVersionBehavior (tokens with an outdated "pv" claim get
    /// 401). Needs IPermissionVersionService (AddIronNetBehaviorOptions registers it).
    /// </summary>
    public bool UsePermissionVersion { get; set; }
}

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Binds behavior options from "IronNet:Behaviors" (RateLimit, BruteForce,
    /// Pagination, Performance). Without this call the defaults apply.
    /// </summary>
    public static IServiceCollection AddIronNetBehaviorOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<RateLimitOptions>(configuration, "IronNet:Behaviors:RateLimit");
        services.AddIronNetOptions<BruteForceOptions>(configuration, "IronNet:Behaviors:BruteForce");
        services.AddIronNetOptions<PaginationOptions>(configuration, "IronNet:Behaviors:Pagination");
        services.AddIronNetOptions<PerformanceOptions>(configuration, "IronNet:Behaviors:Performance");
        services.AddIronNetOptions<TwoFactorOptions>(configuration, "IronNet:Behaviors:TwoFactor");
        services.TryAddScoped<IPermissionVersionService, PermissionVersionService>();
        return services;
    }

    /// <summary>
    /// Feature flags from "IronNet:FeatureFlags:Flags", overridable at run
    /// time through ICacheService: IFeatureFlags for checks in code,
    /// IFeatureFlagManager for an admin panel, [FeatureGate] on requests.
    /// </summary>
    public static IServiceCollection AddIronNetFeatureFlags(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<Features.FeatureFlagOptions>(configuration, "IronNet:FeatureFlags");
        services.TryAddScoped<Features.FeatureFlagService>();
        services.TryAddScoped<IronNet.Core.Features.IFeatureFlags>(sp => sp.GetRequiredService<Features.FeatureFlagService>());
        services.TryAddScoped<IronNet.Core.Features.IFeatureFlagManager>(sp => sp.GetRequiredService<Features.FeatureFlagService>());
        return services;
    }

    /// <summary>
    /// Registers every IronNet behavior in the order the framework is designed
    /// for. The first registered runs outermost. Order matters for security
    /// and correctness, which is why it is fixed here instead of copied into
    /// each application:
    /// <list type="number">
    /// <item>Performance — measures everything below.</item>
    /// <item>RateLimit — cheapest rejection, before any work.</item>
    /// <item>BruteForceProtection — before reCAPTCHA so a locked account does not cost a Google call.</item>
    /// <item>RequireRecaptcha — bots out before validation and database access.</item>
    /// <item>pipeline.Authentication (e.g. API key verifier), PermissionVersion (opt-in), Authorization, UserVerification, Impersonation, TwoFactor, pipeline.AfterAuthentication.</item>
    /// <item>FeatureGate — [FeatureGate] requests, once the user (and tenant) is known.</item>
    /// <item>XssSanitization, SqlInjectionGuard, PaginationGuard, Validation — input is clean and valid from here on.</item>
    /// <item>SingleInstance — [SingleInstance] requests take their lock; held until after the commit.</item>
    /// <item>Idempotency, Caching — may answer without running the handler.</item>
    /// <item>Audit, CacheRemove — outside the transaction: they act only after the commit.</item>
    /// <item>pipeline.BeforeTransaction, then Transaction (innermost, wraps the handler).</item>
    /// </list>
    /// <example>
    /// services.AddMediatR(cfg =>
    /// {
    ///     cfg.RegisterServicesFromAssembly(typeof(Program).Assembly);
    ///     cfg.AddIronNetBehaviors(p =>
    ///     {
    ///         p.Authentication.Add(typeof(ApiKeyVerificationBehavior&lt;,&gt;));
    ///         p.AfterAuthentication.Add(typeof(SessionBehavior&lt;,&gt;));
    ///     });
    /// });
    /// </example>
    /// </summary>
    public static MediatRServiceConfiguration AddIronNetBehaviors(this MediatRServiceConfiguration config, Action<IronNetPipeline>? configure = null)
    {
        var pipeline = new IronNetPipeline();
        configure?.Invoke(pipeline);

        void Add(Type behavior) => config.AddOpenBehavior(behavior);

        Add(typeof(PerformanceBehavior<,>));
        Add(typeof(RateLimitBehavior<,>));
        Add(typeof(BruteForceProtectionBehavior<,>));
        Add(typeof(RequireRecaptchaBehavior<,>));

        pipeline.Authentication.ForEach(Add);
        if (pipeline.UsePermissionVersion) Add(typeof(PermissionVersionBehavior<,>));
        Add(typeof(AuthorizationBehavior<,>));
        Add(typeof(UserVerificationBehavior<,>));
        Add(typeof(ImpersonationBehavior<,>));
        Add(typeof(TwoFactorBehavior<,>));
        pipeline.AfterAuthentication.ForEach(Add);
        Add(typeof(FeatureGateBehavior<,>));
        Add(typeof(PlanFeatureBehavior<,>));

        Add(typeof(XssSanitizationBehavior<,>));
        Add(typeof(SqlInjectionGuardBehavior<,>));
        Add(typeof(PaginationGuardBehavior<,>));
        Add(typeof(ValidationBehavior<,>));
        Add(typeof(SingleInstanceBehavior<,>));

        Add(typeof(IdempotencyBehavior<,>));
        Add(typeof(CachingBehavior<,>));

        if (pipeline.UseAuditBehavior) Add(typeof(AuditLogBehavior<,>));
        Add(typeof(CacheRemoveBehavior<,>));

        pipeline.BeforeTransaction.ForEach(Add);
        Add(typeof(TransactionBehavior<,>));
        // Inside the transaction: a failed command gives its quota back.
        Add(typeof(QuotaBehavior<,>));

        return config;
    }
}

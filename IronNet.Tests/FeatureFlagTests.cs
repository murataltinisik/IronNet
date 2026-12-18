using System.Diagnostics.Metrics;
using IronNet.Behaviors;
using IronNet.Behaviors.Features;
using IronNet.Caching.Memory;
using IronNet.Core.Attributes;
using IronNet.Core.Diagnostics;
using IronNet.Core.Exceptions;
using IronNet.Core.Features;
using IronNet.Core.Interfaces;
using IronNet.Core.MultiTenancy;
using IronNet.Telemetry;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace IronNet.Tests;

public sealed class RoleUser(string id, params string[] roles) : ICurrentUserService
{
    public string? FamilyId => null;
    public string? UserId => id;
    public bool IsAuthenticated => true;
    public bool IsInRole(string role) => roles.Contains(role);
    public bool HasPermission(string permission) => false;
    public IReadOnlyCollection<string> Roles => roles;
    public IReadOnlyCollection<string> Permissions => [];
}

[FeatureGate("Beta")]
public sealed class BetaQuery : IRequest<string>;

public class FeatureFlagTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Targeting_rules()
    {
        var admin = new RoleUser("u1", "ADMIN");
        var member = new RoleUser("u2", "USER");

        Assert.False(FeatureFlagService.Evaluate(null, admin, null, Now));
        Assert.False(FeatureFlagService.Evaluate(new FeatureFlag { Name = "f" }, admin, null, Now));
        Assert.True(FeatureFlagService.Evaluate(new FeatureFlag { Name = "f", Enabled = true }, null, null, Now));

        var roles = new FeatureFlag { Name = "f", Enabled = true, Roles = ["ADMIN"] };
        Assert.True(FeatureFlagService.Evaluate(roles, admin, null, Now));
        Assert.False(FeatureFlagService.Evaluate(roles, member, null, Now));

        var tenants = new FeatureFlag { Name = "f", Enabled = true, Tenants = ["acme"] };
        Assert.True(FeatureFlagService.Evaluate(tenants, member, "acme", Now));
        Assert.False(FeatureFlagService.Evaluate(tenants, member, "bolt", Now));

        var pilot = new FeatureFlag { Name = "f", Enabled = true, Percentage = 0, Users = ["u2"] };
        Assert.True(FeatureFlagService.Evaluate(pilot, member, null, Now));
        Assert.False(FeatureFlagService.Evaluate(pilot, admin, null, Now));

        var window = new FeatureFlag { Name = "f", Enabled = true, StartsAt = Now.AddDays(1) };
        Assert.False(FeatureFlagService.Evaluate(window, admin, null, Now));
        Assert.True(FeatureFlagService.Evaluate(window, admin, null, Now.AddDays(2)));
    }

    [Fact]
    public void Percentage_rollout_is_sticky_and_proportional()
    {
        var flag = new FeatureFlag { Name = "checkout", Enabled = true, Percentage = 30 };
        int on = Enumerable.Range(0, 10_000).Count(i => FeatureFlagService.Evaluate(flag, new RoleUser($"user-{i}"), null, Now));
        Assert.InRange(on, 2700, 3300);

        bool first = FeatureFlagService.Evaluate(flag, new RoleUser("same"), null, Now);
        Assert.All(Enumerable.Range(0, 20), _ => Assert.Equal(first, FeatureFlagService.Evaluate(flag, new RoleUser("same"), null, Now)));
        Assert.False(FeatureFlagService.Evaluate(flag, null, null, Now));
    }

    private static FeatureFlagService Service(ICacheService cache, ICurrentUserService? user = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IronNet:FeatureFlags:Flags:Beta:Enabled"] = "false",
            ["IronNet:FeatureFlags:Flags:Reports:Enabled"] = "true",
        }).Build();
        var services = new ServiceCollection();
        services.Configure<FeatureFlagOptions>(configuration.GetSection("IronNet:FeatureFlags"));
        var monitor = services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<FeatureFlagOptions>>();
        return new FeatureFlagService(monitor, cache, user ?? new RoleUser("u1"), new TenantContext());
    }

    [Fact]
    public async Task Runtime_overrides_and_gate()
    {
        var cache = new MemoryCacheService();
        var flags = Service(cache);
        Assert.False(await flags.IsEnabledAsync("beta"));
        Assert.True(await flags.IsEnabledAsync("Reports"));

        var gate = new FeatureGateBehavior<BetaQuery, string>(Service(cache), null);
        await Assert.ThrowsAsync<NotFoundException>(() => gate.Handle(new BetaQuery(), _ => Task.FromResult("ok"), default));

        await flags.SetAsync(new FeatureFlag { Name = "Beta", Enabled = true });
        Assert.Equal("ok", await new FeatureGateBehavior<BetaQuery, string>(Service(cache), null).Handle(new BetaQuery(), _ => Task.FromResult("ok"), default));
        Assert.Equal(["Beta", "Reports"], (await flags.GetAllAsync()).Select(f => f.Name));

        await flags.ResetAsync("Beta");
        Assert.False(await Service(cache).IsEnabledAsync("Beta"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => new FeatureGateBehavior<BetaQuery, string>().Handle(new BetaQuery(), _ => Task.FromResult("ok"), default));
    }

    [Fact]
    public async Task Request_metrics_are_recorded()
    {
        var seen = new List<(double Value, string? Outcome)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == IronNetTelemetry.Name && instrument.Name == "ironnet.request.duration") l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
        {
            string? request = null, outcome = null;
            foreach (var tag in tags)
            {
                if (tag.Key == "request") request = tag.Value as string;
                if (tag.Key == "outcome") outcome = tag.Value as string;
            }
            if (request == nameof(BetaQuery)) lock (seen) seen.Add((value, outcome));
        });
        listener.Start();

        var behavior = new PerformanceBehavior<BetaQuery, string>(NullLogger<PerformanceBehavior<BetaQuery, string>>.Instance);
        await behavior.Handle(new BetaQuery(), _ => Task.FromResult("ok"), default);
        await Assert.ThrowsAsync<TimeoutException>(() => behavior.Handle(new BetaQuery(), _ => throw new TimeoutException(), default));

        Assert.Contains(seen, s => s.Outcome == "ok");
        Assert.Contains(seen, s => s.Outcome == "error");
    }

    [Fact]
    public void Telemetry_registers_providers_without_an_endpoint()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IronNet:Telemetry:ServiceName"] = "test-api",
            ["IronNet:Telemetry:SamplingRatio"] = "0.5",
        }).Build();

        var services = new ServiceCollection().AddLogging();
        services.AddIronNetTelemetry(configuration);
        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetService<TracerProvider>());
        Assert.NotNull(provider.GetService<MeterProvider>());
    }
}

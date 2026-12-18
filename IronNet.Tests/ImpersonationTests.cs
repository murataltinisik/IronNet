using System.Security.Claims;
using IronNet.Caching.Memory;
using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Impersonation;
using IronNet.Core.Interfaces;
using IronNet.Jwt;
using IronNet.Testing;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IronNet.Tests.Impersonation;

public sealed record ViewOrdersQuery : IRequest<string>;
public sealed class ViewOrdersHandler(ICurrentUserService user) : IRequestHandler<ViewOrdersQuery, string>
{
    public Task<string> Handle(ViewOrdersQuery request, CancellationToken cancellationToken) => Task.FromResult($"orders of {user.UserId}");
}

public sealed record RenameCartCommand(string Name) : ICommand<bool>;
public sealed class RenameCartHandler : IRequestHandler<RenameCartCommand, bool>
{
    public Task<bool> Handle(RenameCartCommand request, CancellationToken cancellationToken) => Task.FromResult(true);
}

[DenyWhileImpersonating]
public sealed record ChangePasswordCommand(string Password) : ICommand<bool>;
public sealed class ChangePasswordHandler : IRequestHandler<ChangePasswordCommand, bool>
{
    public Task<bool> Handle(ChangePasswordCommand request, CancellationToken cancellationToken) => Task.FromResult(true);
}

public sealed class AuditLog : IImpersonationAuditSink
{
    public readonly List<ImpersonationEvent> Events = [];
    public Task WriteAsync(ImpersonationEvent entry, CancellationToken cancellationToken)
    {
        lock (Events) Events.Add(entry);
        return Task.CompletedTask;
    }
}

public class ImpersonationTests
{
    private static readonly IOptions<JwtOptions> Jwt = Options.Create(new JwtOptions { Secret = new string('k', 32), Issuer = "t", Audience = "t" });

    private static ImpersonationService Service(ICacheService cache, AuditLog audit, ICurrentUserService? caller = null, ImpersonationOptions? options = null)
        => new(new JwtService(Jwt, cache), cache, Options.Create(options ?? new ImpersonationOptions()), caller, audit);

    private static ImpersonationStart Start(string actor = "admin-1", string target = "user-9", params Claim[] claims) => new()
    {
        ActorId = actor, TargetUserId = target, Reason = "Ticket #4512: invoices missing",
        TargetClaims = claims.Length > 0 ? claims : [new Claim(ClaimTypes.NameIdentifier, target), new Claim("permission", "Orders.Read"), new Claim("amr", "mfa")],
        Duration = TimeSpan.FromHours(5)
    };

    [Fact]
    public async Task Token_is_short_lived_carries_the_actor_and_drops_two_factor()
    {
        var cache = new MemoryCacheService();
        var audit = new AuditLog();
        var token = await Service(cache, audit).StartAsync(Start());

        var principal = new JwtService(Jwt, cache).ValidateToken(token.AccessToken)!;
        Assert.Equal("admin-1", principal.FindFirst(ImpersonationClaims.Actor)!.Value);
        Assert.Equal(token.SessionId, principal.FindFirst(ImpersonationClaims.Session)!.Value);
        Assert.Equal("user-9", principal.FindFirst(ClaimTypes.NameIdentifier)!.Value);
        Assert.Null(principal.FindFirst("amr"));

        // Capped at MaxMinutes (30) although five hours were asked for.
        var exp = DateTimeOffset.FromUnixTimeSeconds(long.Parse(principal.FindFirst("exp")!.Value));
        Assert.InRange(exp - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(29), TimeSpan.FromMinutes(31));

        var started = Assert.Single(audit.Events);
        Assert.Equal((ImpersonationEventKind.Started, "admin-1", "user-9", "Ticket #4512: invoices missing"), (started.Kind, started.ActorId, started.TargetUserId, started.Reason));
    }

    [Fact]
    public async Task Self_nested_protected_and_unexplained_impersonation_is_refused()
    {
        var cache = new MemoryCacheService();
        var audit = new AuditLog();
        var service = Service(cache, audit);

        await Assert.ThrowsAsync<ForbiddenException>(() => service.StartAsync(Start("a", "a")));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.StartAsync(new ImpersonationStart { ActorId = "a", TargetUserId = "b", Reason = "x" }));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.StartAsync(Start(claims: [new Claim(ClaimTypes.Role, "super_admin")])));

        var impersonating = new TestUser().SignIn("admin-1").WithClaim(ImpersonationClaims.Actor, "admin-0");
        await Assert.ThrowsAsync<ForbiddenException>(() => Service(cache, audit, impersonating).StartAsync(Start()));

        // The signed-in admin cannot start a session in another admin's name.
        await Assert.ThrowsAsync<ForbiddenException>(() => Service(cache, audit, new TestUser().SignIn("admin-2")).StartAsync(Start()));
        Assert.Empty(audit.Events);
    }

    [Fact]
    public async Task The_pipeline_audits_commands_denies_marked_requests_and_honours_ending()
    {
        var audit = new AuditLog();
        await using var host = IronNetTestHost.Create(b =>
        {
            b.AddAssemblyOf<ViewOrdersQuery>();
            b.Services.AddSingleton<IImpersonationAuditSink>(audit);
        });
        var cache = host.Cache;
        string user = TestUser.NewId();
        var token = await Service(cache, new AuditLog()).StartAsync(Start(target: user));

        host.User.SignIn(user).WithClaim(ImpersonationClaims.Actor, "admin-1").WithClaim(ImpersonationClaims.Session, token.SessionId);
        Assert.Equal($"orders of {user}", await host.SendAsync(new ViewOrdersQuery()));
        Assert.True(await host.SendAsync(new RenameCartCommand("x")));
        await Assert.ThrowsAsync<ForbiddenException>(() => host.SendAsync(new ChangePasswordCommand("p")));

        Assert.Equal([(ImpersonationEventKind.Request, "RenameCartCommand"), (ImpersonationEventKind.Denied, "ChangePasswordCommand")],
            audit.Events.Select(e => (e.Kind, e.Request!)));
        Assert.All(audit.Events, e => Assert.Equal(("admin-1", user), (e.ActorId, e.TargetUserId)));

        Assert.True(await Service(cache, new AuditLog()).EndAsync(token.SessionId));
        await Assert.ThrowsAsync<UnauthenticatedException>(() => host.SendAsync(new ViewOrdersQuery()));

        // Without the impersonation claims the user works normally.
        host.User.SignIn(user);
        Assert.True(await host.SendAsync(new ChangePasswordCommand("p")));
    }

    [Fact]
    public async Task Read_only_mode_allows_queries_only()
    {
        await using var host = IronNetTestHost.Create(b =>
        {
            b.AddAssemblyOf<ViewOrdersQuery>();
            b.Services.AddSingleton(Options.Create(new ImpersonationOptions { ReadOnly = true }));
        });
        string user = TestUser.NewId();
        host.User.SignIn(user).WithClaim(ImpersonationClaims.Actor, "admin-1").WithClaim(ImpersonationClaims.Session, "s1");
        Assert.Equal($"orders of {user}", await host.SendAsync(new ViewOrdersQuery()));
        await Assert.ThrowsAsync<ForbiddenException>(() => host.SendAsync(new RenameCartCommand("x")));
    }
}

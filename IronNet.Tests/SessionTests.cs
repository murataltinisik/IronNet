using IronNet.Caching.Memory;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Jwt;
using IronNet.Testing;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public class SessionTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Agents : IUserAgentService
    {
        public string? GetDeviceType(string? userAgent) => userAgent?.Contains("iPhone") == true ? "Mobile" : "Desktop";
        public string? GetBrowser(string? userAgent) => "Safari";
        public string? GetOperatingSystem(string? userAgent) => userAgent?.Contains("iPhone") == true ? "iOS" : "macOS";
    }

    private sealed class Current : ICurrentUserService
    {
        public string? FamilyId { get; set; }
        public bool IsAuthenticated => UserId is not null;
        public string? UserId { get; set; }
        public bool IsInRole(string role) => false;
        public bool HasPermission(string permission) => false;
        public IReadOnlyCollection<string> Roles => [];
        public IReadOnlyCollection<string> Permissions => [];
    }

    private static readonly IOptions<JwtOptions> Jwt = Options.Create(new JwtOptions
    {
        Secret = new string('s', 32), Issuer = "t", Audience = "t", RefreshTokenExpirationInDays = 7
    });

    private static (JwtService Jwt, SessionService Sessions, TestIpService Ip, Clock Clock, Current User) Create(MemoryCacheService cache)
    {
        var ip = new TestIpService();
        var clock = new Clock();
        var user = new Current();
        var store = new SessionStore(cache, Jwt, ip, new Agents(), clock);
        var jwt = new JwtService(Jwt, cache, null, store);
        return (jwt, new SessionService(store, jwt, user), ip, clock, user);
    }

    [Fact]
    public async Task Logins_and_refreshes_are_listed_with_device_and_last_seen()
    {
        var cache = new MemoryCacheService();
        var (jwt, sessions, ip, clock, user) = Create(cache);

        ip.IpAddress = "10.0.0.1";
        ip.UserAgent = "Mozilla (Macintosh)";
        string laptop = jwt.GenerateRefreshToken();
        await jwt.StoreRefreshTokenAsync(laptop, "u1", "fam-laptop");

        clock.Now = clock.Now.AddMinutes(5);
        ip.IpAddress = "10.0.0.2";
        ip.UserAgent = "Mozilla (iPhone)";
        await jwt.StoreRefreshTokenAsync(jwt.GenerateRefreshToken(), "u1", "fam-phone");

        clock.Now = clock.Now.AddMinutes(5);
        ip.IpAddress = "10.0.0.9";
        ip.UserAgent = "Mozilla (Macintosh)";
        await jwt.RotateRefreshTokenAsync(laptop);

        user.UserId = "u1";
        user.FamilyId = "fam-phone";
        var list = await sessions.ListAsync("u1");

        Assert.Equal(["fam-phone", "fam-laptop"], list.Select(s => s.Id));
        Assert.True(list[0].IsCurrent);
        Assert.Equal(("Mobile", "iOS"), (list[0].Device, list[0].OperatingSystem));
        Assert.Equal("10.0.0.9", list[1].IpAddress);
        Assert.Equal(clock.Now, list[1].LastSeenAt);
        Assert.True(list[1].CreatedAt < list[1].LastSeenAt);
        Assert.Empty(await sessions.ListAsync("u2"));
    }

    [Fact]
    public async Task Revoking_a_session_kills_its_refresh_token_and_only_the_owner_can()
    {
        var cache = new MemoryCacheService();
        var (jwt, sessions, _, _, _) = Create(cache);
        string a = jwt.GenerateRefreshToken();
        string b = jwt.GenerateRefreshToken();
        await jwt.StoreRefreshTokenAsync(a, "u1", "fa");
        await jwt.StoreRefreshTokenAsync(b, "u1", "fb");

        Assert.False(await sessions.RevokeAsync("u2", "fa"));
        Assert.True(await sessions.RevokeAsync("u1", "fa"));

        await Assert.ThrowsAsync<RefreshTokenReuseException>(() => jwt.RotateRefreshTokenAsync(a));
        await jwt.RotateRefreshTokenAsync(b);
        Assert.Equal(["fb"], (await sessions.ListAsync("u1")).Select(s => s.Id));
    }

    [Fact]
    public async Task Revoke_others_keeps_the_current_device_and_expired_sessions_drop_out()
    {
        var cache = new MemoryCacheService();
        var (jwt, sessions, _, clock, _) = Create(cache);
        foreach (var f in new[] { "f1", "f2", "f3" })
            await jwt.StoreRefreshTokenAsync(jwt.GenerateRefreshToken(), "u1", f);

        Assert.Equal(2, await sessions.RevokeOthersAsync("u1", "f2"));
        Assert.Equal(["f2"], (await sessions.ListAsync("u1")).Select(s => s.Id));

        // A family whose refresh tokens expired is no longer a session.
        clock.Now = clock.Now.AddDays(8);
        Assert.Empty(await sessions.ListAsync("u1"));
        Assert.Equal(0, await sessions.RevokeAllAsync("u1"));
    }

    [Fact]
    public async Task A_revoked_session_is_refused_by_the_pipeline_before_its_access_token_expires()
    {
        await using var host = IronNetTestHost.Create(b => b.AddAssemblyOf<TestingHost.PingQuery>().UseSqlite<TestingHost.ShopContext>());
        var user = host.User.SignIn(TestUser.NewId(), permissions: ["Shelves.Create"]);
        await host.SendAsync(new TestingHost.CreateShelfCommand { Name = "A" });

        await host.Cache.SetAsync(IronNet.Core.Caching.CacheKeys.TokenFamilyRevokedKey(user.FamilyId!), true);
        await Assert.ThrowsAsync<UnauthenticatedException>(() => host.SendAsync(new TestingHost.CreateShelfCommand { Name = "B" }));
    }
}

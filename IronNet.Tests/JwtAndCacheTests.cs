using IronNet.Caching.Memory;
using IronNet.Core.Exceptions;
using IronNet.Jwt;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public class JwtTests
{
    private static JwtService Create(MemoryCacheService cache) => new(Options.Create(new JwtOptions
    {
        Secret = new string('s', 32),
        Issuer = "test",
        Audience = "test"
    }), cache);

    [Fact]
    public void Short_secret_is_refused()
        => Assert.Throws<InvalidOperationException>(() => new JwtService(
            Options.Create(new JwtOptions { Secret = "short" }), new MemoryCacheService()));

    [Fact]
    public async Task Rotation_and_reuse_detection()
    {
        var cache = new MemoryCacheService();
        var jwt = Create(cache);
        string token = jwt.GenerateRefreshToken();
        await jwt.StoreRefreshTokenAsync(token, "user-1", "family-1");

        Assert.False(await cache.HasAsync($"RefreshToken:{token}"), "the raw token must not be a cache key");

        var (userId, familyId, next) = await jwt.RotateRefreshTokenAsync(token);
        Assert.Equal(("user-1", "family-1"), (userId, familyId));

        // Reusing the old token revokes the whole family, including the new token.
        await Assert.ThrowsAsync<RefreshTokenReuseException>(() => jwt.RotateRefreshTokenAsync(token));
        await Assert.ThrowsAsync<RefreshTokenReuseException>(() => jwt.RotateRefreshTokenAsync(next));
    }

    [Fact]
    public async Task Concurrent_rotations_cannot_both_succeed()
    {
        var cache = new MemoryCacheService();
        var jwt = Create(cache);
        string token = jwt.GenerateRefreshToken();
        await jwt.StoreRefreshTokenAsync(token, "user-1", "family-2");

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            try { await jwt.RotateRefreshTokenAsync(token); return true; }
            catch (RefreshTokenReuseException) { return false; }
        })));

        Assert.True(results.Count(r => r) <= 1);
    }
}

public class MemoryCacheTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Expiry_increment_and_set_if_not_exists()
    {
        var clock = new Clock();
        var cache = new MemoryCacheService(clock);

        Assert.Equal(1, await cache.IncrementAsync("c", 1, TimeSpan.FromSeconds(10)));
        Assert.Equal(2, await cache.IncrementAsync("c", 1, TimeSpan.FromSeconds(10)));
        Assert.True(await cache.SetIfNotExistsAsync("lock", true, TimeSpan.FromSeconds(5)));
        Assert.False(await cache.SetIfNotExistsAsync("lock", true, TimeSpan.FromSeconds(5)));

        clock.Now = clock.Now.AddSeconds(11);
        Assert.Equal(1, await cache.IncrementAsync("c", 1, TimeSpan.FromSeconds(10)));
        Assert.True(await cache.SetIfNotExistsAsync("lock", true, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Remember_runs_the_factory_once_under_concurrency()
    {
        var cache = new MemoryCacheService();
        int calls = 0;

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => cache.RememberAsync("k", async () =>
        {
            Interlocked.Increment(ref calls);
            await Task.Delay(20);
            return 42;
        })));

        Assert.Equal(1, calls);
    }
}

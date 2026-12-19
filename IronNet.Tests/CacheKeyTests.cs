using IronNet.Caching.Memory;
using IronNet.Core.Caching;

namespace IronNet.Tests;

/// <summary>
/// [CacheRemove(group, true)] clears every key that starts with the group's
/// name; framework keys must survive the groups an application uses.
/// </summary>
public class CacheKeyTests
{
    [Theory]
    [InlineData("Users")]
    [InlineData("User")]
    [InlineData("UserSessions")]
    public async Task GroupRemovalKeepsSessionKeys(string group)
    {
        var cache = new MemoryCacheService();
        var id = Guid.NewGuid();
        await cache.SetAsync(CacheKeys.User(id), "status");
        await cache.SetAsync(CacheKeys.UserSessions(id.ToString()), "devices");
        await cache.SetAsync($"{group}-page-1-size-10", "page");

        await cache.RemoveByPrefixAsync(group);

        Assert.Equal("status", await cache.GetAsync<string>(CacheKeys.User(id)));
        Assert.Equal("devices", await cache.GetAsync<string>(CacheKeys.UserSessions(id.ToString())));
        Assert.Null(await cache.GetAsync<string>($"{group}-page-1-size-10"));
    }
}

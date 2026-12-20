using IronNet.Behaviors;
using IronNet.Caching.Memory;
using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Tests;

public class SanitizerTests
{
    public class Address { public string? Street { get; set; } public Address? Self { get; set; } }

    public class Command : IRequest<string>
    {
        public string? Name { get; set; }
        [SensitiveData] public string? Password { get; set; }
        [NoSanitize] public string? Markdown { get; set; }
        [AllowedHtml("b")] public string? Bio { get; set; }
        public string[] Tags { get; set; } = [];
        public IReadOnlyList<string> ReadOnlyTags { get; set; } = new List<string>();
        public List<Address> Addresses { get; set; } = [];
        public byte[] File { get; set; } = new byte[1024];
        public string this[int i] => "indexer";
    }

    private static Task<string> Run<T>(IPipelineBehavior<T, string> behavior, T request) where T : IRequest<string>
        => behavior.Handle(request, _ => Task.FromResult("ok"), CancellationToken.None);

    [Fact]
    public async Task Xss_strips_tags_but_keeps_plain_text_intact()
    {
        var address = new Address { Street = "<img src=x onerror=alert(1)>Main & 5th" };
        address.Self = address; // cycle
        var command = new Command
        {
            Name = "Tom & Jerry <script>alert(1)</script>",
            Password = "p<a>ss&;--",
            Markdown = "<b>kept</b>",
            Bio = "<b>bold</b><i>gone</i>",
            Tags = ["a < b", "<u>x</u>"],
            ReadOnlyTags = new List<string> { "<i>y</i>" }.AsReadOnly(),
            Addresses = [address]
        };

        await Run(new XssSanitizationBehavior<Command, string>(), command);

        Assert.Equal("Tom & Jerry ", command.Name);
        Assert.Equal("p<a>ss&;--", command.Password);
        Assert.Equal("<b>kept</b>", command.Markdown);
        // Disallowed elements are removed together with their content (HtmlSanitizer default).
        Assert.Equal("<b>bold</b>", command.Bio);
        Assert.Equal(["a < b", ""], command.Tags);
        Assert.Equal([""], command.ReadOnlyTags);
        Assert.Equal("Main & 5th", address.Street);
    }

    [Fact]
    public async Task Encoded_payloads_do_not_survive()
    {
        var command = new Command { Name = "&lt;script&gt;alert(1)&lt;/script&gt;hi" };
        await Run(new XssSanitizationBehavior<Command, string>(), command);
        Assert.Equal("hi", command.Name);
    }

    [Theory]
    [InlineData("Table for two; window seat -- thanks")]
    [InlineData("SELECT the best option; update me later")]
    [InlineData("It's 'red' or blue")]
    [InlineData("Rock 'n' roll")]
    public async Task Sql_guard_lets_ordinary_text_through(string text)
    {
        var command = new Command { Name = text };
        await Run(new SqlInjectionGuardBehavior<Command, string>(), command);
        Assert.Equal(text, command.Name);
    }

    [Theory]
    [InlineData("' OR 1=1 --")]
    [InlineData("x' UNION SELECT password FROM users")]
    [InlineData("1; DROP TABLE Users")]
    [InlineData("admin'--")]
    [InlineData("1; WAITFOR DELAY '0:0:5'")]
    public async Task Sql_guard_rejects_attacks(string text)
    {
        var command = new Command { Name = text };
        var exception = await Assert.ThrowsAsync<SuspiciousInputException>(() => Run(new SqlInjectionGuardBehavior<Command, string>(), command));
        Assert.Equal("Name", exception.PropertyPath);
    }
}

public class CacheBehaviorTests
{
    private sealed class FakeUser(string? id) : ICurrentUserService
    {
        public string? FamilyId => null;
        public bool IsAuthenticated => id is not null;
        public string? UserId => id;
        public bool IsInRole(string role) => false;
        public bool HasPermission(string permission) => false;
        public IReadOnlyCollection<string> Roles => [];
        public IReadOnlyCollection<string> Permissions => [];
    }

    [Cacheable("Orders:{Page}", PerUser = true)]
    public class MyOrders : IRequest<Box> { public int Page { get; set; } }

    [Cacheable("Orders-page-{Page}")]
    public class FilteredOrders : IRequest<Box>, IronNet.Core.Querying.IFilterableRequest
    {
        public int Page { get; set; }
        public string? Filter { get; set; }
        public string? Sort { get; set; }
    }

    [Idempotent]
    public class Pay : IRequest<Box>, IIdempotentRequest { public string IdempotencyKey { get; set; } = "k1"; }

    public class Box { public string Value { get; set; } = string.Empty; }

    [Fact]
    public async Task Per_user_cache_does_not_leak_between_users()
    {
        var cache = new MemoryCacheService();
        var request = new MyOrders { Page = 1 };

        var ali = await new CachingBehavior<MyOrders, Box>(cache, new FakeUser("ali"))
            .Handle(request, _ => Task.FromResult(new Box { Value = "ali's" }), default);
        var ayse = await new CachingBehavior<MyOrders, Box>(cache, new FakeUser("ayse"))
            .Handle(request, _ => Task.FromResult(new Box { Value = "ayse's" }), default);

        Assert.Equal("ali's", ali.Value);
        Assert.Equal("ayse's", ayse.Value);
        Assert.True(await cache.HasAsync("Orders:1:user:ali"));
    }

    [Fact]
    public async Task Filtered_lists_do_not_share_a_cached_page()
    {
        var cache = new MemoryCacheService();
        var behavior = new CachingBehavior<FilteredOrders, Box>(cache);
        Task<Box> Run(string? filter, string? sort, string value)
            => behavior.Handle(new FilteredOrders { Page = 1, Filter = filter, Sort = sort }, _ => Task.FromResult(new Box { Value = value }), default);

        Assert.Equal("all", (await Run(null, null, "all")).Value);
        Assert.Equal("paid", (await Run("status eq 'Paid'", null, "paid")).Value);
        Assert.Equal("sorted", (await Run("status eq 'Paid'", "-total", "sorted")).Value);
        Assert.Equal("paid", (await Run("status eq 'Paid'", null, "other")).Value);

        // The unfiltered page keeps the plain key, and every key keeps the prefix [CacheRemove] clears.
        Assert.True(await cache.HasAsync("Orders-page-1"));
        await cache.RemoveByPrefixAsync("Orders");
        Assert.Equal("fresh", (await Run("status eq 'Paid'", null, "fresh")).Value);
    }

    [Fact]
    public async Task Concurrent_duplicate_is_rejected_and_result_is_replayed()
    {
        var cache = new MemoryCacheService();
        var behavior = new IdempotencyBehavior<Pay, Box>(cache, new FakeUser("ali"), null);
        var release = new TaskCompletionSource();
        int executions = 0;

        Task<Box> first = behavior.Handle(new Pay(), async _ =>
        {
            Interlocked.Increment(ref executions);
            await release.Task;
            return new Box { Value = "paid" };
        }, default);

        await Assert.ThrowsAsync<ConflictException>(() =>
            behavior.Handle(new Pay(), _ => Task.FromResult(new Box { Value = "twice" }), default));

        release.SetResult();
        Assert.Equal("paid", (await first).Value);

        var replay = await behavior.Handle(new Pay(), _ => Task.FromResult(new Box { Value = "twice" }), default);
        Assert.Equal("paid", replay.Value);
        Assert.Equal(1, executions);
    }
}

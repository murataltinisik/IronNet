using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Storage;
using IronNet.Data.Collaboration;
using IronNet.Data.Conventions;
using IronNet.Data.Outbox;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IronNet.Tests;

public class CollabDb(DbContextOptions<CollabDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.ApplyIronNetCollaboration().ApplyIronNetOutbox().ApplyIronNetConventions();
}

public sealed class CollaborationTests : IDisposable
{
    private sealed class User : ICurrentUserService
    {
        public string? FamilyId => null;
        public string? UserId { get; set; } = "ayse";
        public bool IsAuthenticated => UserId is not null;
        public bool Moderator { get; set; }
        public bool IsInRole(string role) => false;
        public bool HasPermission(string permission) => Moderator && permission == "Comments.Moderate";
        public IReadOnlyCollection<string> Roles => [];
        public IReadOnlyCollection<string> Permissions => [];
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Storage : IStorageService
    {
        public readonly Dictionary<string, byte[]> Files = [];

        public async Task<FileResult> SaveAsync(Stream fileStream, string fileName, string newFileName, string? subFolder = null, CancellationToken cancellationToken = default)
        {
            using var copy = new MemoryStream();
            await fileStream.CopyToAsync(copy, cancellationToken);
            var location = $"{subFolder}/{newFileName}{Path.GetExtension(fileName)}";
            Files[location] = copy.ToArray();
            return new FileResult { FileLocation = location, FileName = fileName, NewFileName = newFileName, FileSize = copy.Length };
        }

        public Task<Stream?> GetAsync(string fileLocation, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream?>(Files.TryGetValue(fileLocation, out var b) ? new MemoryStream(b) : null);

        public Task DeleteAsync(string fileLocation, CancellationToken cancellationToken = default) => Task.FromResult(Files.Remove(fileLocation));

        public Task<bool> ExistsAsync(string fileLocation, CancellationToken cancellationToken = default) => Task.FromResult(Files.ContainsKey(fileLocation));
    }

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly User _user = new();
    private readonly Clock _clock = new();
    private readonly Storage _storage = new();
    private readonly ServiceProvider _services;

    public CollaborationTests()
    {
        _connection.Open();
        var services = new ServiceCollection();
        services.AddDbContext<CollabDb>(o => o.UseSqlite(_connection).UseIronNet());
        services.AddSingleton<ICurrentUserService>(_user);
        services.AddSingleton<TimeProvider>(_clock);
        services.AddSingleton<IStorageService>(_storage);
        services.AddIronNetCollaboration<CollabDb>();
        _services = services.BuildServiceProvider();
        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<CollabDb>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    private sealed class Order { }

    private static readonly EntityRef Target = EntityRef.Of<Order>(42);

    private async Task<T> In<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = _services.CreateAsyncScope();
        var result = await work(scope.ServiceProvider);
        await scope.ServiceProvider.GetRequiredService<CollabDb>().SaveChangesAsync();
        return result;
    }

    [Fact]
    public void A_reference_names_the_type_and_the_id()
    {
        Assert.Equal(new EntityRef("Order", "42"), Target);
        Assert.Equal("Order:42", Target.ToString());
    }

    [Fact]
    public async Task Comments_form_threads_and_mentions_go_through_the_outbox()
    {
        var first = await In(s => s.GetRequiredService<IComments>().AddAsync(Target, "  Kargo ne zaman çıkar?  ", mentions: ["mehmet", "ayse", "mehmet"]));
        _user.UserId = "mehmet";
        _clock.Now = _clock.Now.AddMinutes(5);
        var reply = await In(s => s.GetRequiredService<IComments>().AddAsync(Target, "Yarın", first.Id));
        _clock.Now = _clock.Now.AddMinutes(1);
        // A reply to a reply joins the top-level thread.
        var nested = await In(s => s.GetRequiredService<IComments>().AddAsync(Target, "Teşekkürler", reply.Id));
        _clock.Now = _clock.Now.AddMinutes(1);
        await In(s => s.GetRequiredService<IComments>().AddAsync(EntityRef.Of<Order>(7), "Başka sipariş"));

        var threads = await In(s => s.GetRequiredService<IComments>().ListAsync(Target));
        var thread = Assert.Single(threads);
        Assert.Equal("Kargo ne zaman çıkar?", thread.Comment.Body);
        Assert.Equal(["mehmet"], thread.Comment.MentionIds());
        Assert.Equal([reply.Id, nested.Id], thread.Replies.Select(r => r.Id));
        Assert.Equal(first.Id, nested.ParentId);
        Assert.Equal(3, await In(s => s.GetRequiredService<IComments>().CountAsync(Target)));

        var events = await In(s => s.GetRequiredService<CollabDb>().Set<OutboxMessage>().ToListAsync());
        Assert.Equal(4, events.Count);
        Assert.Contains(events, e => e.Type.Contains(nameof(CommentAdded)) && e.Content.Contains("mehmet"));

        var feed = await In(s => s.GetRequiredService<IActivityFeed>().ForAsync(Target));
        Assert.Equal(3, feed.Count);
        Assert.All(feed, e => Assert.Equal(ActivityVerbs.Commented, e.Verb));
        Assert.Equal("mehmet", feed[0].ActorId);
    }

    [Fact]
    public async Task Only_the_author_or_a_moderator_changes_a_comment()
    {
        var comment = await In(s => s.GetRequiredService<IComments>().AddAsync(Target, "ilk"));
        var reply = await In(s => s.GetRequiredService<IComments>().AddAsync(Target, "cevap", comment.Id));

        _user.UserId = "mehmet";
        await Assert.ThrowsAsync<ForbiddenException>(() => In(s => s.GetRequiredService<IComments>().EditAsync(comment.Id, "değişti")));

        _user.UserId = "ayse";
        var edited = await In(s => s.GetRequiredService<IComments>().EditAsync(comment.Id, "düzeltildi"));
        Assert.Equal("düzeltildi", edited.Body);
        Assert.NotNull(edited.EditedAt);

        _user.UserId = "mehmet";
        _user.Moderator = true;
        await In(async s => { await s.GetRequiredService<IComments>().DeleteAsync(comment.Id); return 0; });

        Assert.Empty(await In(s => s.GetRequiredService<IComments>().ListAsync(Target)));
        var rows = await In(s => s.GetRequiredService<CollabDb>().Set<EntityComment>().IgnoreQueryFilters().ToListAsync());
        Assert.All(rows, r => Assert.True(r.IsDeleted));
        await Assert.ThrowsAsync<NotFoundException>(() => In(s => s.GetRequiredService<IComments>().EditAsync(reply.Id, "x")));
    }

    [Fact]
    public async Task Bad_comments_are_refused()
    {
        await Assert.ThrowsAsync<SafeException>(() => In(s => s.GetRequiredService<IComments>().AddAsync(Target, "   ")));
        await Assert.ThrowsAsync<SafeException>(() => In(s => s.GetRequiredService<IComments>().AddAsync(Target, new string('a', 10_001))));
        var other = await In(s => s.GetRequiredService<IComments>().AddAsync(EntityRef.Of<Order>(7), "başka"));
        await Assert.ThrowsAsync<SafeException>(() => In(s => s.GetRequiredService<IComments>().AddAsync(Target, "cevap", other.Id)));
        _user.UserId = null;
        await Assert.ThrowsAsync<UnauthenticatedException>(() => In(s => s.GetRequiredService<IComments>().AddAsync(Target, "anonim")));
    }

    [Fact]
    public async Task Attachments_are_stored_opened_and_purged_after_delete()
    {
        var attachment = await In(s => s.GetRequiredService<IAttachments>().AddAsync(Target, new MemoryStream([1, 2, 3]), @"C:\fake\fatura.pdf", "application/pdf"));
        Assert.Equal("fatura.pdf", attachment.FileName);
        Assert.Equal(3, attachment.Size);
        Assert.StartsWith("attachments/", attachment.FileLocation);

        var listed = Assert.Single(await In(s => s.GetRequiredService<IAttachments>().ListAsync(Target)));
        Assert.Equal("ayse", listed.UploadedBy);
        var opened = await In(s => s.GetRequiredService<IAttachments>().OpenAsync(attachment.Id));
        using (var content = new MemoryStream())
        {
            await opened.Content.CopyToAsync(content);
            Assert.Equal([1, 2, 3], content.ToArray());
        }
        Assert.Null(await In(s => s.GetRequiredService<IAttachments>().UrlAsync(attachment.Id, TimeSpan.FromMinutes(5))));

        _user.UserId = "mehmet";
        await Assert.ThrowsAsync<ForbiddenException>(() => In(async s => { await s.GetRequiredService<IAttachments>().DeleteAsync(attachment.Id); return 0; }));
        _user.UserId = "ayse";
        _clock.Now = _clock.Now.AddMinutes(1);
        await In(async s => { await s.GetRequiredService<IAttachments>().DeleteAsync(attachment.Id); return 0; });
        Assert.Empty(await In(s => s.GetRequiredService<IAttachments>().ListAsync(Target)));
        Assert.Single(_storage.Files);

        Assert.Equal(0, await In(s => s.GetRequiredService<IAttachments>().PurgeDeletedAsync(TimeSpan.FromDays(7))));
        _clock.Now = _clock.Now.AddDays(8);
        Assert.Equal(1, await In(s => s.GetRequiredService<IAttachments>().PurgeDeletedAsync(TimeSpan.FromDays(7))));
        Assert.Empty(_storage.Files);

        var verbs = (await In(s => s.GetRequiredService<IActivityFeed>().ForAsync(Target))).Select(e => e.Verb);
        Assert.Equal([ActivityVerbs.AttachmentDeleted, ActivityVerbs.Attached], verbs);
    }

    [Fact]
    public async Task The_feed_pages_by_time_and_lists_by_actor()
    {
        for (int i = 0; i < 5; i++)
        {
            _clock.Now = _clock.Now.AddMinutes(1);
            await In(s => Task.FromResult(s.GetRequiredService<IActivityFeed>().Record(Target, "status.changed", new { to = $"S{i}" })));
        }
        _user.UserId = null;
        _clock.Now = _clock.Now.AddMinutes(1);
        await In(s => Task.FromResult(s.GetRequiredService<IActivityFeed>().Record(Target, "synced")));

        var first = await In(s => s.GetRequiredService<IActivityFeed>().ForAsync(Target, take: 2));
        Assert.Equal(["synced", "status.changed"], first.Select(e => e.Verb));
        Assert.Null(first[0].ActorId);
        Assert.Equal("{\"to\":\"S4\"}", first[1].Data);
        var next = await In(s => s.GetRequiredService<IActivityFeed>().ForAsync(Target, take: 2, before: first[^1].At));
        Assert.Equal(["{\"to\":\"S3\"}", "{\"to\":\"S2\"}"], next.Select(e => e.Data));
        Assert.Equal(5, (await In(s => s.GetRequiredService<IActivityFeed>().ByActorAsync("ayse"))).Count);

    }

    [Fact]
    public async Task Works_on_the_in_memory_provider()
    {
        var services = new ServiceCollection();
        string name = Guid.NewGuid().ToString();
        services.AddDbContext<CollabDb>(o => o.UseInMemoryDatabase(name).UseIronNet());
        services.AddSingleton<ICurrentUserService>(_user);
        services.AddSingleton<IStorageService>(_storage);
        services.AddIronNetCollaboration<CollabDb>();
        await using var provider = services.BuildServiceProvider();
        await using (var scope = provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IComments>().AddAsync(Target, "merhaba");
            await scope.ServiceProvider.GetRequiredService<CollabDb>().SaveChangesAsync();
        }
        await using (var scope = provider.CreateAsyncScope())
            Assert.Single(await scope.ServiceProvider.GetRequiredService<IComments>().ListAsync(Target));
        Assert.Empty(new CollaborationOptions { MaxCommentLength = 10 }.Validate());
        Assert.NotEmpty(new CollaborationOptions { MaxCommentLength = 0 }.Validate());
    }
}

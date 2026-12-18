using FluentValidation;
using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Jobs;
using IronNet.Core.Mail;
using IronNet.Testing;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Tests.TestingHost;

public sealed class Shelf
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Shelf> Shelves => Set<Shelf>();
}

public sealed record ShelfCreated(int Id, string Owner) : IBackgroundJob;

[RequirePermission("Shelves.Create")]
public sealed class CreateShelfCommand : IRequest<int>
{
    public string Name { get; set; } = "";
}

public sealed class CreateShelfValidator : AbstractValidator<CreateShelfCommand>
{
    public CreateShelfValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(20);
}

public sealed class CreateShelfHandler(ShopContext db, IMailService mail, IBackgroundJobQueue jobs, ICurrentUserService user)
    : IRequestHandler<CreateShelfCommand, int>
{
    public async Task<int> Handle(CreateShelfCommand request, CancellationToken cancellationToken)
    {
        var shelf = new Shelf { Name = request.Name };
        db.Shelves.Add(shelf);
        await db.SaveChangesAsync(cancellationToken);

        await mail.SendAsync(new SmtpMailMessage { To = ["owner@example.com"], Subject = "Shelf " + shelf.Name }, cancellationToken);
        await jobs.ScheduleAsync(new ShelfCreated(shelf.Id, user.UserId!), TimeSpan.FromMinutes(5), cancellationToken);
        return shelf.Id;
    }
}

public sealed class ShelfCreatedHandler(ShopContext db) : IBackgroundJobHandler<ShelfCreated>
{
    public static readonly List<string> Seen = [];

    public async Task ExecuteAsync(ShelfCreated job, CancellationToken cancellationToken)
    {
        Shelf shelf = await db.Shelves.SingleAsync(s => s.Id == job.Id, cancellationToken);
        lock (Seen) Seen.Add($"{shelf.Name} by {job.Owner}");
    }
}

[AllowAnonymousRequest, RateLimit(2, 60)]
public sealed class PingQuery : IRequest<string>;

public sealed class PingHandler : IRequestHandler<PingQuery, string>
{
    public Task<string> Handle(PingQuery request, CancellationToken cancellationToken) => Task.FromResult("pong");
}

[AllowAnonymousRequest, Cacheable("shelf-count", 1)]
public sealed class CountShelvesQuery : IRequest<CountResult>;

public sealed record CountResult(int Count);

public sealed class CountShelvesHandler(ShopContext db) : IRequestHandler<CountShelvesQuery, CountResult>
{
    public async Task<CountResult> Handle(CountShelvesQuery request, CancellationToken cancellationToken)
        => new(await db.Shelves.CountAsync(cancellationToken));
}

public sealed class TestingHostTests : IAsyncLifetime
{
    private static readonly string Owner = TestUser.NewId();
    private IronNetTestHost _host = null!;

    public Task InitializeAsync()
    {
        _host = IronNetTestHost.Create(b => b.AddAssemblyOf<CreateShelfCommand>().UseSqlite<ShopContext>());
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Requests_run_through_authorization_and_validation()
    {
        await Assert.ThrowsAsync<UnauthenticatedException>(() => _host.SendAsync(new CreateShelfCommand { Name = "A" }));

        _host.User.SignIn(Owner);
        await Assert.ThrowsAsync<ForbiddenException>(() => _host.SendAsync(new CreateShelfCommand { Name = "A" }));

        _host.User.WithPermissions("Shelves.Create");
        await Assert.ThrowsAsync<ValidationException>(() => _host.SendAsync(new CreateShelfCommand { Name = "" }));

        int id = await _host.SendAsync(new CreateShelfCommand { Name = "Books" });
        Assert.True(id > 0);

        // A banned account is refused although its token is still valid.
        _host.SetUserStatus(Owner, active: false);
        await Assert.ThrowsAsync<UnauthenticatedException>(() => _host.SendAsync(new CreateShelfCommand { Name = "Again" }));
    }

    [Fact]
    public async Task Handlers_use_a_real_database_mail_and_delayed_jobs()
    {
        _host.User.SignIn(Owner, permissions: ["Shelves.Create"]);
        int id = await _host.SendAsync(new CreateShelfCommand { Name = "Garden" });

        string name = await _host.ScopeAsync(sp => sp.GetRequiredService<ShopContext>().Shelves.Where(s => s.Id == id).Select(s => s.Name).SingleAsync());
        Assert.Equal("Garden", name);
        Assert.Equal("Shelf Garden", Assert.Single(_host.Mail.Sent).Subject);
        Assert.Equal(1, _host.Mail.CountTo("OWNER@example.com"));

        ShelfCreated job = Assert.Single(_host.Jobs.Of<ShelfCreated>());
        Assert.Equal(new ShelfCreated(id, Owner), job);

        // Not due yet: scheduled five minutes ahead of the test clock.
        Assert.Equal(0, await _host.RunDueJobsAsync());
        _host.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(1, await _host.RunDueJobsAsync());
        Assert.Contains($"Garden by {Owner}", ShelfCreatedHandler.Seen);
        Assert.Equal(0, await _host.RunDueJobsAsync());
    }

    [Fact]
    public async Task Rate_limits_follow_the_client_address_and_the_clock()
    {
        Assert.Equal("pong", await _host.SendAsync(new PingQuery()));
        Assert.Equal("pong", await _host.SendAsync(new PingQuery()));
        await Assert.ThrowsAsync<RateLimitExceededException>(() => _host.SendAsync(new PingQuery()));

        _host.Client.IpAddress = "198.51.100.4";
        Assert.Equal("pong", await _host.SendAsync(new PingQuery()));

        _host.Client.IpAddress = "203.0.113.10";
        _host.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal("pong", await _host.SendAsync(new PingQuery()));
    }

    [Fact]
    public async Task Cached_responses_expire_with_the_test_clock()
    {
        Assert.Equal(0, (await _host.SendAsync(new CountShelvesQuery())).Count);

        await _host.ScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ShopContext>();
            db.Shelves.Add(new Shelf { Name = "Hidden" });
            await db.SaveChangesAsync();
        });

        Assert.Equal(0, (await _host.SendAsync(new CountShelvesQuery())).Count);
        _host.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, (await _host.SendAsync(new CountShelvesQuery())).Count);
    }

    [Fact]
    public void Test_user_and_localization_behave_like_the_real_services()
    {
        TestUser user = _host.User.SignIn("9", roles: ["ADMIN"]).WithClaim("pv", "3").WithTwoFactor();
        Assert.True(user.IsInRole("ADMIN"));
        Assert.Equal("3", user.GetClaim("pv"));
        Assert.True(user.IsTwoFactorAuthenticated);
        user.SignOut();
        Assert.False(user.IsAuthenticated);
        Assert.Empty(user.Roles);

        _host.Localization.Add("Hello", "Merhaba {0}", "tr").Add("Hello", "Hello {0}");
        _host.Localization.SetLocale("tr");
        // With one string argument Translate(key, language) is chosen: pass format arguments as an array.
        Assert.Equal("Merhaba Ali", _host.Localization.Translate("Hello", new object[] { "Ali" }));
        Assert.Equal("Hello Ali", _host.Localization.Translate("Hello", "de", "Ali"));
        Assert.Equal("Missing.Key", _host.Localization.Translate("Missing.Key"));
    }

    [Fact]
    public async Task Storage_keeps_files_in_memory()
    {
        var file = await _host.Storage.SaveAsync(new MemoryStream([1, 2, 3]), "Photo.PNG", "42", "avatars");
        Assert.Equal("avatars/42.png", file.FileLocation);
        Assert.True(await _host.Storage.ExistsAsync(file.FileLocation));
        await _host.Storage.DeleteAsync(file.FileLocation);
        Assert.Empty(_host.Storage.Files);
    }

    [Fact]
    public async Task Registrations_made_by_the_test_win_over_the_doubles()
    {
        var mail = new TestMailbox();
        await using var host = IronNetTestHost.Create(b =>
        {
            b.Services.AddSingleton<IMailService>(mail);
            b.Setting("IronNet:Behaviors:TwoFactor:RequiredForRoles:0", "ADMIN");
        });
        Assert.Same(mail, host.Services.GetRequiredService<IMailService>());
        Assert.NotSame(mail, host.Mail);
    }
}

public sealed record ValueResult;

/// <summary>Requests with value-type responses used to skip every behavior (the behaviors required a class response).</summary>
public sealed class ValueResponseTests
{
    [RequireRole("ADMIN")]
    public sealed class ToggleCommand : IRequest<bool>;

    [RequireRole("ADMIN")]
    public sealed class DeleteCommand : IRequest;

    [AllowAnonymousRequest, Idempotent]
    public sealed class FlipCommand : IRequest<bool>, IIdempotentRequest
    {
        public string IdempotencyKey { get; set; } = "";
    }

    public sealed class Handlers : IRequestHandler<ToggleCommand, bool>, IRequestHandler<DeleteCommand>, IRequestHandler<FlipCommand, bool>
    {
        public static int Flips;

        public Task<bool> Handle(ToggleCommand request, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task Handle(DeleteCommand request, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> Handle(FlipCommand request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Flips);
            return Task.FromResult(false);
        }
    }

    [Fact]
    public async Task Bool_and_void_commands_are_authorized()
    {
        await using var host = IronNetTestHost.Create(b => b.AddAssemblyOf<ToggleCommand>());

        await Assert.ThrowsAsync<UnauthenticatedException>(() => host.SendAsync(new ToggleCommand()));
        await Assert.ThrowsAsync<UnauthenticatedException>(() => host.SendAsync(new DeleteCommand()));

        host.User.SignIn(TestUser.NewId(), roles: ["USER"]);
        await Assert.ThrowsAsync<ForbiddenException>(() => host.SendAsync(new ToggleCommand()));
        await Assert.ThrowsAsync<ForbiddenException>(() => host.SendAsync(new DeleteCommand()));

        host.User.WithRoles("ADMIN");
        Assert.True(await host.SendAsync(new ToggleCommand()));
        await host.SendAsync(new DeleteCommand());
    }

    [Fact]
    public async Task Idempotency_replays_a_false_response()
    {
        await using var host = IronNetTestHost.Create(b => b.AddAssemblyOf<FlipCommand>());
        int before = Handlers.Flips;

        Assert.False(await host.SendAsync(new FlipCommand { IdempotencyKey = "k1" }));
        Assert.False(await host.SendAsync(new FlipCommand { IdempotencyKey = "k1" }));
        Assert.Equal(before + 1, Handlers.Flips);
    }
}

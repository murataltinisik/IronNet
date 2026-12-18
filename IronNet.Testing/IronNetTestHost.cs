using System.Reflection;
using IronNet.Behaviors;
using IronNet.Caching.Memory;
using IronNet.Core.Caching;
using IronNet.Core.Interfaces;
using IronNet.Core.Jobs;
using IronNet.Core.MultiTenancy;
using IronNet.Data.UnitOfWork;
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.Testing;

/// <summary>What <see cref="IronNetTestHost.Create"/> builds: assemblies, settings, pipeline and extra services.</summary>
public sealed class IronNetTestHostBuilder
{
    internal List<Assembly> Assemblies { get; } = [];
    internal Dictionary<string, string?> Settings { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal Action<IronNetPipeline>? Pipeline { get; private set; }
    internal List<Action<IServiceProvider>> Initializers { get; } = [];
    internal SqliteConnection? Connection { get; private set; }

    /// <summary>
    /// The services of the host. Anything registered here wins over the test
    /// doubles, so a test can plug in a real implementation (or its own fake).
    /// </summary>
    public IServiceCollection Services { get; } = new ServiceCollection();

    /// <summary>The clock every TimeProvider consumer sees; starts at 2026-01-01 09:00 UTC.</summary>
    public TestClock Clock { get; set; } = new();

    /// <summary>Registers the handlers, validators and job handlers of the assembly that contains <typeparamref name="T"/>.</summary>
    public IronNetTestHostBuilder AddAssemblyOf<T>()
    {
        Assemblies.Add(typeof(T).Assembly);
        return this;
    }

    /// <summary>A configuration value, e.g. Setting("IronNet:Behaviors:RateLimit:PermitLimit", "2").</summary>
    public IronNetTestHostBuilder Setting(string key, string? value)
    {
        Settings[key] = value;
        return this;
    }

    /// <summary>Same as AddIronNetBehaviors' callback: application behaviors and opt-in framework behaviors.</summary>
    public IronNetTestHostBuilder ConfigurePipeline(Action<IronNetPipeline> configure)
    {
        Pipeline += configure;
        return this;
    }

    /// <summary>
    /// A real database for the test: SQLite in memory, schema created from the
    /// model, alive until the host is disposed. Unlike EF Core's InMemory
    /// provider it translates queries to SQL, enforces keys and runs
    /// transactions, so it catches what would fail on a real server.
    /// Registers <typeparamref name="TContext"/> and IUnitOfWork for it.
    /// </summary>
    public IronNetTestHostBuilder UseSqlite<TContext>(Action<DbContextOptionsBuilder>? configure = null) where TContext : DbContext
    {
        Connection ??= new SqliteConnection("Data Source=:memory:");
        SqliteConnection connection = Connection;

        Services.AddDbContext<TContext>(options =>
        {
            options.UseSqlite(connection);
            configure?.Invoke(options);
        });
        Services.TryAddScoped<IUnitOfWork, UnitOfWork<TContext>>();
        Initializers.Add(services =>
        {
            using IServiceScope scope = services.CreateScope();
            scope.ServiceProvider.GetRequiredService<TContext>().Database.EnsureCreated();
        });
        return this;
    }
}

/// <summary>
/// Runs MediatR requests through the real IronNet pipeline (authorization,
/// validation, rate limiting, caching, idempotency, transactions…) with test
/// doubles for everything outside the process. Each SendAsync is its own scope,
/// like an HTTP request.
/// <example>
/// await using var host = IronNetTestHost.Create(b => b.AddAssemblyOf&lt;CreateProductCommand&gt;().UseSqlite&lt;AppDbContext&gt;());
/// host.User.SignIn("1", permissions: ["Products.Create"]);
/// var id = await host.SendAsync(new CreateProductCommand { Name = "Pen" });
/// </example>
/// </summary>
public sealed class IronNetTestHost : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly SqliteConnection? _connection;

    private IronNetTestHost(ServiceProvider services, SqliteConnection? connection, TestClock clock)
    {
        _services = services;
        _connection = connection;
        Clock = clock;
    }

    /// <summary>The root service provider; resolve scoped services through <see cref="ScopeAsync"/> instead.</summary>
    public IServiceProvider Services => _services;

    public TestClock Clock { get; }
    public TestUser User => Get<TestUser>();
    public TestLocalization Localization => Get<TestLocalization>();
    public TestMailbox Mail => Get<TestMailbox>();
    public TestJobQueue Jobs => Get<TestJobQueue>();
    public TestIpService Client => Get<TestIpService>();
    public TestRecaptcha Recaptcha => Get<TestRecaptcha>();
    public TestSmsSender Sms => Get<TestSmsSender>();
    public TestPushSender Push => Get<TestPushSender>();
    public InMemoryStorageService Storage => Get<InMemoryStorageService>();

    /// <summary>The tenant of the next requests (null: host level). Requests read it through ITenantContext.</summary>
    public TenantContext Tenant => Get<TenantContext>();

    /// <summary>The memory cache behind ICacheService: rate limit counters, cached responses, idempotency keys.</summary>
    public ICacheService Cache => _services.GetRequiredService<ICacheService>();

    private T Get<T>() where T : notnull => _services.GetRequiredService<T>();

    public static IronNetTestHost Create(Action<IronNetTestHostBuilder>? configure = null)
    {
        var builder = new IronNetTestHostBuilder();
        configure?.Invoke(builder);
        IServiceCollection services = builder.Services;

        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(builder.Settings).Build();
        services.TryAddSingleton(configuration);
        services.AddLogging();

        // Test doubles as concrete singletons, so the host's properties and the
        // services the pipeline resolves are the same objects. TryAdd: the
        // test's own registrations above win.
        services.TryAddSingleton(builder.Clock);
        services.TryAddSingleton<TimeProvider>(builder.Clock);
        services.TryAddSingleton<TestUser>();
        services.TryAddSingleton<ICurrentUserService>(sp => sp.GetRequiredService<TestUser>());
        services.TryAddSingleton<TestLocalization>();
        services.TryAddSingleton<ILocalizationService>(sp => sp.GetRequiredService<TestLocalization>());
        services.TryAddSingleton<TestMailbox>();
        services.TryAddSingleton<IMailService>(sp => sp.GetRequiredService<TestMailbox>());
        services.TryAddSingleton<ITemplatedMailService>(sp => sp.GetRequiredService<TestMailbox>());
        services.TryAddSingleton<TestJobQueue>();
        services.TryAddSingleton<IBackgroundJobQueue>(sp => sp.GetRequiredService<TestJobQueue>());
        services.TryAddSingleton<TestIpService>();
        services.TryAddSingleton<IIpService>(sp => sp.GetRequiredService<TestIpService>());
        services.TryAddSingleton<TestRecaptcha>();
        services.TryAddSingleton<IRecaptchaService>(sp => sp.GetRequiredService<TestRecaptcha>());
        services.TryAddSingleton<TestSmsSender>();
        services.TryAddSingleton<IronNet.Core.Messaging.ISmsSender>(sp => sp.GetRequiredService<TestSmsSender>());
        services.TryAddSingleton<TestPushSender>();
        services.TryAddSingleton<IronNet.Core.Messaging.IPushSender>(sp => sp.GetRequiredService<TestPushSender>());
        services.TryAddSingleton<InMemoryStorageService>();
        services.TryAddSingleton<IStorageService>(sp => sp.GetRequiredService<InMemoryStorageService>());
        services.TryAddSingleton<TenantContext>();
        services.TryAddSingleton<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.TryAddSingleton<ICacheService>(sp => new MemoryCacheService(sp.GetRequiredService<TimeProvider>()));
        services.TryAddScoped<IApiKeyContext, ApiKeyContext>();
        services.TryAddScoped<IUnitOfWork, TestUnitOfWork>();
        services.AddIronNetBehaviorOptions(configuration);

        Assembly[] assemblies = builder.Assemblies.Distinct().ToArray();
        services.AddMediatR(cfg =>
        {
            if (assemblies.Length > 0) cfg.RegisterServicesFromAssemblies(assemblies);
            else cfg.RegisterServicesFromAssembly(typeof(IronNetTestHost).Assembly);
            cfg.AddIronNetBehaviors(builder.Pipeline);
        });
        RegisterImplementations(services, assemblies, typeof(FluentValidation.IValidator<>));
        RegisterImplementations(services, assemblies, typeof(IBackgroundJobHandler<>));

        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        builder.Connection?.Open();
        foreach (var initialize in builder.Initializers) initialize(provider);

        var host = new IronNetTestHost(provider, builder.Connection, builder.Clock);
        if (provider.GetService<TestUser>() is { } user) user.SignedIn = u => host.SetUserStatus(u.UserId!, active: true, locked: false);
        return host;
    }

    /// <summary>Sends a request through the whole pipeline in a new scope, as the current <see cref="User"/>.</summary>
    public async Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(request, cancellationToken);
    }

    /// <summary>Sends a request without a response (IRequest).</summary>
    public async Task SendAsync(IRequest request, CancellationToken cancellationToken = default)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMediator>().Send(request, cancellationToken);
    }

    /// <summary>Runs code with services of a fresh scope, e.g. to seed or read the database.</summary>
    public async Task<T> ScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    /// <inheritdoc cref="ScopeAsync{T}"/>
    public async Task ScopeAsync(Func<IServiceProvider, Task> action)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        await action(scope.ServiceProvider);
    }

    /// <summary>
    /// Writes the account status UserVerificationBehavior checks, as the
    /// application does at login. SignIn sets an active status by itself; call
    /// this to test a banned (inactive) or locked account. Ids that are not
    /// GUIDs are ignored: the behavior refuses them anyway.
    /// </summary>
    public void SetUserStatus(string userId, bool active = true, bool locked = false)
    {
        if (!Guid.TryParse(userId, out Guid id)) return;
        var entry = new UserStatusCacheEntry { UserId = id, IsActive = active, IsLocked = locked };
        // Sync wait: SignIn is synchronous, and the default cache completes at once.
        Cache.SetAsync(CacheKeys.User(id), entry).GetAwaiter().GetResult();
    }

    /// <summary>Runs the background jobs that are due by <see cref="Clock"/> with their registered handlers.</summary>
    public Task<int> RunDueJobsAsync(CancellationToken cancellationToken = default) => Jobs.RunDueAsync(_services, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        if (_connection is not null) await _connection.DisposeAsync();
    }

    /// <summary>
    /// Scoped registrations for every closed implementation of an open generic
    /// interface in the assemblies (validators, job handlers), as the
    /// application's own assembly scanning would do.
    /// </summary>
    private static void RegisterImplementations(IServiceCollection services, Assembly[] assemblies, Type openInterface)
    {
        foreach (Type type in assemblies.SelectMany(SafeTypes))
        {
            if (type.IsAbstract || type.IsInterface || type.IsGenericTypeDefinition) continue;
            foreach (Type contract in type.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == openInterface))
            {
                services.TryAddEnumerable(ServiceDescriptor.Scoped(contract, type));
            }
        }
    }

    private static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t is not null)!;
        }
    }
}

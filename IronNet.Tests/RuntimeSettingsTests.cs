using IronNet.Core.Interfaces;
using IronNet.Core.Options;
using IronNet.Core.Settings;
using IronNet.Data.Settings;
using IronNet.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace IronNet.Tests;

public class SettingsContext(DbContextOptions<SettingsContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetRuntimeSettings();
}

public class ShopOptions : IValidatedOptions
{
    public int MaxCartItems { get; set; } = 10;
    public string Banner { get; set; } = "";

    public IEnumerable<string> Validate() => new OptionErrors().Between(MaxCartItems, 1, 100, "MaxCartItems");
}

public class RuntimeSettingsTests : IAsyncLifetime
{
    private readonly SqliteConnection _db = new("DataSource=:memory:");

    public async Task InitializeAsync()
    {
        await _db.OpenAsync();
        await using var context = new SettingsContext(new DbContextOptionsBuilder<SettingsContext>().UseSqlite(_db).Options);
        await context.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    private ServiceProvider Build(Dictionary<string, string?>? extra = null)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Shop:MaxCartItems"] = "20",
            ["Shop:Banner"] = "from file",
            ["ConnectionStrings:Default"] = "Data Source=real.db",
            ["IronNet:Services:RuntimeSettings:AllowedKeys:0"] = "Shop:*",
            ["IronNet:Services:RuntimeSettings:AllowedKeys:1"] = "ConnectionStrings:*",
            ["IronNet:Services:RuntimeSettings:AllowedKeys:2"] = "Shop:*Password*"
        });
        if (extra is not null) configuration.AddInMemoryCollection(extra);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<ILocalizationService, TestLocalization>();
        services.AddDbContext<SettingsContext>(o => o.UseSqlite(_db));
        services.AddIronNetOptions<ShopOptions>(configuration, "Shop");
        services.AddIronNetRuntimeSettings<SettingsContext>(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task An_override_changes_configuration_and_options_monitor_at_once()
    {
        await using var services = Build();
        var settings = services.GetRequiredService<IRuntimeSettings>();
        var monitor = services.GetRequiredService<IOptionsMonitor<ShopOptions>>();
        Assert.Equal(20, monitor.CurrentValue.MaxCartItems);

        await settings.SetAsync("Shop:MaxCartItems", "50");
        Assert.Equal(50, monitor.CurrentValue.MaxCartItems);
        Assert.Equal(50, settings.Get<int>("Shop:MaxCartItems"));
        Assert.Equal("50", services.GetRequiredService<IConfiguration>()["Shop:MaxCartItems"]);
        Assert.Equal("50", settings.Overrides["Shop:MaxCartItems"].Value);

        await settings.SetAsync("Shop:MaxCartItems", null);
        Assert.Equal(20, monitor.CurrentValue.MaxCartItems);
        Assert.Empty(settings.Overrides);
    }

    [Fact]
    public async Task Invalid_values_are_refused_before_saving()
    {
        await using var services = Build();
        var settings = services.GetRequiredService<IRuntimeSettings>();
        var ex = await Assert.ThrowsAsync<RuntimeSettingInvalidException>(() => settings.SetAsync("Shop:MaxCartItems", "500"));
        Assert.Contains(ex.Errors, e => e.StartsWith("Shop:MaxCartItems"));
        var notNumber = await Assert.ThrowsAsync<RuntimeSettingInvalidException>(() => settings.SetAsync("Shop:MaxCartItems", "many"));
        Assert.Single(notNumber.Errors);
        Assert.Equal(20, settings.Get<int>("Shop:MaxCartItems"));
        Assert.Empty(services.GetRequiredService<SettingsContext>().Set<RuntimeSetting>());
    }

    [Fact]
    public async Task Only_allowed_keys_and_never_secrets()
    {
        await using var services = Build();
        var settings = services.GetRequiredService<IRuntimeSettings>();
        await Assert.ThrowsAsync<RuntimeSettingNotAllowedException>(() => settings.SetAsync("Other:Value", "1"));
        // Allowed explicitly, still denied.
        await Assert.ThrowsAsync<RuntimeSettingNotAllowedException>(() => settings.SetAsync("ConnectionStrings:Default", "Data Source=evil.db"));
        await Assert.ThrowsAsync<RuntimeSettingNotAllowedException>(() => settings.SetAsync("Shop:SmtpPassword", "x"));
        await settings.SetAsync("Shop:Banner", "Sale!");
        Assert.Equal("Sale!", settings.Get("Shop:Banner"));
    }

    [Fact]
    public async Task Other_instances_see_changes_on_refresh_and_at_startup()
    {
        await using var first = Build();
        await using var second = Build();
        foreach (var hosted in second.GetServices<IHostedService>()) await hosted.StartAsync(CancellationToken.None);

        await first.GetRequiredService<IRuntimeSettings>().SetAsync("Shop:Banner", "changed elsewhere");
        var settings = second.GetRequiredService<IRuntimeSettings>();
        Assert.Equal("from file", settings.Get("Shop:Banner"));
        await settings.RefreshAsync();
        Assert.Equal("changed elsewhere", settings.Get("Shop:Banner"));

        await using var third = Build();
        foreach (var hosted in third.GetServices<IHostedService>()) await hosted.StartAsync(CancellationToken.None);
        Assert.Equal("changed elsewhere", third.GetRequiredService<IRuntimeSettings>().Get("Shop:Banner"));
        foreach (var hosted in second.GetServices<IHostedService>().Concat(third.GetServices<IHostedService>())) await hosted.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_missing_table_does_not_stop_the_application()
    {
        await using var empty = new SqliteConnection("DataSource=:memory:");
        await empty.OpenAsync();
        var services = new ServiceCollection();
        var configuration = new ConfigurationManager();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<ILocalizationService, TestLocalization>();
        services.AddDbContext<SettingsContext>(o => o.UseSqlite(empty));
        services.AddIronNetRuntimeSettings<SettingsContext>(configuration);
        await using var provider = services.BuildServiceProvider();
        var refresher = provider.GetServices<IHostedService>().Single();
        await refresher.StartAsync(CancellationToken.None);
        await refresher.StopAsync(CancellationToken.None);
    }
}

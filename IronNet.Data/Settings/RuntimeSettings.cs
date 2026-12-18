using System.Text.RegularExpressions;
using IronNet.Core.Interfaces;
using IronNet.Core.Options;
using IronNet.Core.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Data.Settings;

/// <summary>One configuration override.</summary>
public class RuntimeSetting
{
    /// <summary>Configuration key, e.g. "IronNet:Services:Http:Retries".</summary>
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>Bound from "IronNet:Services:RuntimeSettings".</summary>
public class RuntimeSettingsOptions : IValidatedOptions
{
    /// <summary>
    /// Keys that may be changed: exact keys or patterns with * ("Features:*",
    /// "IronNet:Services:Http:*"). Nothing is changeable until listed.
    /// </summary>
    public List<string> AllowedKeys { get; set; } = [];

    /// <summary>
    /// Never changeable, even when allowed: connection strings, JWT settings and
    /// anything named like a secret. A stolen admin session must not be able to
    /// swap the signing key or point the application at another database.
    /// </summary>
    public List<string> DeniedKeys { get; set; } =
        ["ConnectionStrings:*", "IronNet:Services:Jwt:*", "*Secret*", "*Password*", "*ApiKey*", "*Token*", "*PrivateKey*", "*:Key"];

    /// <summary>How often other instances' changes are read.</summary>
    public int RefreshSeconds { get; set; } = 30;

    public int MaxValueLength { get; set; } = 4000;

    public IEnumerable<string> Validate() => new OptionErrors()
        .AtLeast(RefreshSeconds, 1, "RefreshSeconds")
        .Between(MaxValueLength, 1, 1_000_000, "MaxValueLength")
        .When(AllowedKeys.Any(string.IsNullOrWhiteSpace), "AllowedKeys: empty pattern.");

    internal bool Allows(string key)
        => AllowedKeys.Any(p => Matches(p, key)) && !DeniedKeys.Any(p => Matches(p, key));

    private static bool Matches(string pattern, string key)
        => Regex.IsMatch(key, "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
}

/// <summary>Holds the overrides inside IConfiguration; fed by the database, not by files.</summary>
public sealed class RuntimeSettingsConfigurationProvider : ConfigurationProvider, IConfigurationSource
{
    private readonly Lock _gate = new();

    public IConfigurationProvider Build(IConfigurationBuilder builder) => this;

    /// <summary>Replaces all overrides; reloads only when something changed.</summary>
    public bool Replace(IReadOnlyDictionary<string, string> values)
    {
        lock (_gate)
        {
            var same = Data.Count == values.Count && values.All(v => Data.TryGetValue(v.Key, out var old) && old == v.Value);
            if (same) return false;
            Data = new Dictionary<string, string?>(values.ToDictionary(v => v.Key, v => (string?)v.Value), StringComparer.OrdinalIgnoreCase);
        }
        OnReload();
        return true;
    }

    internal Dictionary<string, string?> Snapshot()
    {
        lock (_gate) return new Dictionary<string, string?>(Data, StringComparer.OrdinalIgnoreCase);
    }
}

public sealed class RuntimeSettingsService<TContext>(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    RuntimeSettingsConfigurationProvider provider,
    IOptions<RuntimeSettingsOptions> options,
    IEnumerable<IronNetOptionSection> sections,
    TimeProvider clock) : IRuntimeSettings where TContext : DbContext
{
    private volatile IReadOnlyDictionary<string, RuntimeSettingValue> _overrides = new Dictionary<string, RuntimeSettingValue>();
    private readonly SemaphoreSlim _writes = new(1, 1);

    public string? Get(string key) => configuration[key];

    public T? Get<T>(string key, T? fallback = default) => configuration.GetValue(key, fallback);

    public IReadOnlyDictionary<string, RuntimeSettingValue> Overrides => _overrides;

    public async Task SetAsync(string key, string? value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        key = key.Trim();
        await using var scope = scopes.CreateAsyncScope();
        var localization = scope.ServiceProvider.GetRequiredService<ILocalizationService>();
        if (!options.Value.Allows(key) || key.Length > 300)
            throw new RuntimeSettingNotAllowedException(localization.Translate("Exceptions.Settings.NotAllowed", (object)key));
        if (value is not null && value.Length > options.Value.MaxValueLength)
            throw new RuntimeSettingInvalidException(localization.Translate("Exceptions.Settings.Invalid", (object)key), [$"{key}: longer than {options.Value.MaxValueLength} characters."]);

        await _writes.WaitAsync(cancellationToken);
        try
        {
            var errors = Check(key, value);
            if (errors.Count > 0)
                throw new RuntimeSettingInvalidException(localization.Translate("Exceptions.Settings.Invalid", (object)key), errors);

            var context = scope.ServiceProvider.GetRequiredService<TContext>();
            var set = context.Set<RuntimeSetting>();
            var row = await set.FirstOrDefaultAsync(s => s.Key == key, cancellationToken);
            if (value is null)
            {
                if (row is not null) set.Remove(row);
            }
            else
            {
                if (row is null) set.Add(row = new RuntimeSetting { Key = key });
                row.Value = value;
                row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
                row.UpdatedBy = scope.ServiceProvider.GetService<ICurrentUserService>()?.UserId;
            }
            await context.SaveChangesAsync(cancellationToken);
            await LoadAsync(context, cancellationToken);
        }
        finally
        {
            _writes.Release();
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        await LoadAsync(scope.ServiceProvider.GetRequiredService<TContext>(), cancellationToken);
    }

    private async Task LoadAsync(TContext context, CancellationToken cancellationToken)
    {
        var rows = await context.Set<RuntimeSetting>().AsNoTracking().ToListAsync(cancellationToken);
        // A key that stopped being allowed (or became a denied one) is ignored, not applied.
        var usable = rows.Where(r => options.Value.Allows(r.Key)).ToList();
        _overrides = usable.ToDictionary(r => r.Key, r => new RuntimeSettingValue(r.Value, r.UpdatedAt, r.UpdatedBy), StringComparer.OrdinalIgnoreCase);
        provider.Replace(usable.ToDictionary(r => r.Key, r => r.Value, StringComparer.OrdinalIgnoreCase));
    }

    // Binds every IronNet options type whose section contains the key from the
    // configuration as it would be, and runs its validation.
    private List<string> Check(string key, string? value)
    {
        var relevant = sections
            .Where(s => key.StartsWith(s.Section + ":", StringComparison.OrdinalIgnoreCase) || key.Equals(s.Section, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(s => (s.OptionsType, s.Section))
            .ToList();
        if (relevant.Count == 0) return [];

        var overrides = provider.Snapshot();
        if (value is null) overrides.Remove(key); else overrides[key] = value;
        // Without the current overrides the root shows only the files and the environment.
        var candidate = new ConfigurationBuilder()
            .AddConfiguration(configuration)
            .AddInMemoryCollection(Removed(key, value))
            .AddInMemoryCollection(overrides)
            .Build();

        var errors = new List<string>();
        foreach (var section in relevant)
        {
            try
            {
                var instance = Activator.CreateInstance(section.OptionsType)!;
                candidate.GetSection(section.Section).Bind(instance, o => o.ErrorOnUnknownConfiguration = false);
                if (instance is IValidatedOptions validated)
                    errors.AddRange(validated.Validate().Select(e => $"{section.Section}:{e}"));
            }
            catch (InvalidOperationException ex)
            {
                errors.Add($"{key}: {ex.InnerException?.Message ?? ex.Message}");
            }
        }
        return errors;
    }

    // Removing an override must show the underlying value again; the root still
    // holds the old override, so put the value from the other providers back.
    private Dictionary<string, string?> Removed(string key, string? value)
    {
        if (value is not null || configuration is not IConfigurationRoot root) return [];
        string? underlying = null;
        foreach (var p in root.Providers)
            if (!ReferenceEquals(p, provider) && p.TryGet(key, out var v)) underlying = v;
        return new() { [key] = underlying };
    }
}

/// <summary>Loads the overrides before the application serves requests and then every RefreshSeconds.</summary>
public sealed class RuntimeSettingsRefresher(IRuntimeSettings settings, IOptions<RuntimeSettingsOptions> options, ILogger<RuntimeSettingsRefresher> logger) : IHostedService, IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await Refresh(cancellationToken);
        _loop = Loop();
    }

    private async Task Loop()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.RefreshSeconds));
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token)) await Refresh(_stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task Refresh(CancellationToken cancellationToken)
    {
        try
        {
            await settings.RefreshAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A missing table (migration not applied yet) or a database hiccup keeps the last values.
            logger.LogWarning(ex, "Runtime settings could not be read; keeping the current values");
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stop.CancelAsync();
        if (_loop is not null) await _loop;
    }

    public void Dispose() => _stop.Dispose();
}

public static class RuntimeSettingsExtensions
{
    public static ModelBuilder ApplyIronNetRuntimeSettings(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RuntimeSetting>(b =>
        {
            b.ToTable("RuntimeSettings");
            b.HasKey(s => s.Key);
            b.Property(s => s.Key).HasMaxLength(300);
            b.Property(s => s.Value).IsRequired();
            b.Property(s => s.UpdatedBy).HasMaxLength(200);
        });
        return modelBuilder;
    }

    /// <summary>
    /// Database overrides on top of the configuration. Pass builder.Configuration
    /// and call this after the other configuration sources, so overrides win:
    /// <c>builder.Services.AddIronNetRuntimeSettings&lt;AppDbContext&gt;(builder.Configuration);</c>
    /// </summary>
    public static IServiceCollection AddIronNetRuntimeSettings<TContext>(this IServiceCollection services, IConfigurationBuilder configuration)
        where TContext : DbContext
    {
        var provider = new RuntimeSettingsConfigurationProvider();
        configuration.Add(provider);
        services.AddSingleton(provider);
        services.AddIronNetOptions<RuntimeSettingsOptions>(configuration as IConfiguration, "IronNet:Services:RuntimeSettings");
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IRuntimeSettings, RuntimeSettingsService<TContext>>();
        services.AddHostedService<RuntimeSettingsRefresher>();
        return services;
    }
}

using System.Reflection;
using IronNet.Core.Options;
using IronNet.Core.Sagas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Data.Sagas;

public static class SagaExtensions
{
    /// <summary>Maps the "Sagas" and "SagaSignals" tables. Call in OnModelCreating, then add a migration.</summary>
    public static ModelBuilder ApplyIronNetSagas(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SagaInstance>(b =>
        {
            b.ToTable("Sagas");
            b.HasKey(s => s.Id);
            b.Property(s => s.Type).HasMaxLength(500).IsRequired();
            b.Property(s => s.CorrelationKey).HasMaxLength(200);
            b.Property(s => s.Data).IsRequired();
            b.Property(s => s.LastError).HasMaxLength(4000);
            b.HasIndex(s => new { s.Status, s.NextAttemptAt });
            b.HasIndex(s => s.LockId);
            // One saga of a type per key (an order is not charged by two sagas); null keys repeat freely.
            b.HasIndex(s => new { s.Type, s.CorrelationKey }).IsUnique();
        });
        modelBuilder.Entity<SagaSignal>(b =>
        {
            b.ToTable("SagaSignals");
            b.HasKey(s => s.Id);
            b.Property(s => s.Name).HasMaxLength(200).IsRequired();
            b.HasIndex(s => new { s.SagaId, s.ConsumedAt });
        });
        return modelBuilder;
    }

    /// <summary>
    /// Registers <see cref="ISagaRunner"/>, every <c>Saga&lt;T&gt;</c> in <paramref name="assemblies"/> and the
    /// background service that runs them. Requires <c>ApplyIronNetSagas()</c> in the model.
    /// Options: "IronNet:Services:Sagas".
    /// </summary>
    public static IServiceCollection AddIronNetSagas<TContext>(this IServiceCollection services, IConfiguration? configuration,
        params Assembly[] assemblies)
        where TContext : DbContext
    {
        if (configuration is not null) services.AddIronNetOptions<SagaOptions>(configuration, "IronNet:Services:Sagas");
        else services.AddOptions<SagaOptions>();

        var registry = new SagaRegistry();
        foreach (var type in assemblies.SelectMany(a => a.GetTypes()).Where(t => t.IsSaga()))
            registry.Add(type);
        services.AddSingleton(registry);

        services.AddScoped<ISagaRunner>(sp => new SagaRunner<TContext>(sp.GetRequiredService<TContext>(), registry, sp,
            sp.GetService<TimeProvider>()));
        services.AddScoped(sp => new SagaProcessor<TContext>(sp.GetRequiredService<TContext>(), registry, sp,
            sp.GetRequiredService<IOptions<SagaOptions>>(), sp.GetRequiredService<ILogger<SagaProcessor<TContext>>>(),
            sp.GetService<TimeProvider>()));
        services.AddHostedService<SagaBackgroundService<TContext>>();
        return services;
    }
}

/// <summary>Runs <see cref="SagaProcessor{TContext}"/> rounds for the lifetime of the app.</summary>
public sealed class SagaBackgroundService<TContext>(
    IServiceScopeFactory scopeFactory,
    IOptions<SagaOptions> options,
    ILogger<SagaBackgroundService<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            int taken = 0;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                taken = await scope.ServiceProvider.GetRequiredService<SagaProcessor<TContext>>().ProcessAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Saga round failed");
            }
            if (taken < options.Value.BatchSize)
                await Task.Delay(TimeSpan.FromSeconds(options.Value.PollingIntervalSeconds), stoppingToken).ContinueWith(_ => { });
        }
    }
}

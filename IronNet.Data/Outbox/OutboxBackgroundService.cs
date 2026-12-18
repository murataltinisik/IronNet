using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Data.Outbox;

/// <summary>
/// Runs <see cref="OutboxProcessor{TContext}"/> for the lifetime of the app.
/// Full batches are followed immediately by the next one; otherwise it waits
/// PollingIntervalSeconds. A failing round (database down) is logged and
/// retried, it never stops the host.
/// </summary>
public sealed class OutboxBackgroundService<TContext>(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    ILogger<OutboxBackgroundService<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;

        while (!stoppingToken.IsCancellationRequested)
        {
            int taken = 0;

            try
            {
                // A new scope (and DbContext) per round: a long-lived context
                // would keep every message it ever loaded in its change tracker.
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<OutboxProcessor<TContext>>();
                taken = await processor.ProcessAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Outbox round failed");
            }

            if (taken < settings.BatchSize)
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, settings.PollingIntervalSeconds)), stoppingToken).ContinueWith(_ => { });
        }
    }
}

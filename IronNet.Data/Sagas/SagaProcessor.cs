using System.Text.Json;
using IronNet.Core.Sagas;
using IronNet.Data.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Data.Sagas;

/// <summary>
/// One round: takes the due sagas (atomically, so two instances never run the same saga) and moves
/// each as far as it can: steps forward until one fails or waits, compensations backward after a
/// failure. Progress is saved after every step.
/// </summary>
public sealed class SagaProcessor<TContext>(
    TContext context,
    SagaRegistry registry,
    IServiceProvider services,
    IOptions<SagaOptions> options,
    ILogger<SagaProcessor<TContext>> logger,
    TimeProvider? time = null)
    where TContext : DbContext
{
    private const string InMemoryProvider = "Microsoft.EntityFrameworkCore.InMemory";
    private const int MaxErrorLength = 4000;
    private readonly SagaOptions _options = options.Value;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <returns>The number of sagas taken.</returns>
    public async Task<int> ProcessAsync(CancellationToken cancellationToken = default)
    {
        var batch = await ClaimAsync(cancellationToken);
        foreach (var saga in batch)
        {
            try
            {
                await RunAsync(saga, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // A saga whose type or data cannot be read: park it instead of retrying forever.
                logger.LogError(exception, "Saga {SagaId} ({Type}) cannot run", saga.Id, saga.Type);
                saga.Status = SagaStatus.Failed;
                saga.LastError = Truncate(exception.ToString());
            }
            saga.LockId = null;
            saga.LockedUntil = null;
            saga.UpdatedAt = Now;
            await context.SaveChangesAsync(CancellationToken.None);
        }
        if (batch.Count < _options.BatchSize) await CleanupAsync(cancellationToken);
        return batch.Count;
    }

    private async Task RunAsync(SagaInstance saga, CancellationToken cancellationToken)
    {
        if (!registry.TryFindByName(saga.Type, out var registration))
            throw new InvalidOperationException($"Saga type \"{saga.Type}\" is not registered.");

        var plan = registry.Plan(registration, services);
        object data = JsonSerializer.Deserialize(saga.Data, registration.DataType, SagaRunner<TContext>.Json)
                      ?? Activator.CreateInstance(registration.DataType)!;

        while (saga.Status is SagaStatus.Running or SagaStatus.Waiting)
        {
            if (saga.StepIndex >= plan.Steps.Count)
            {
                saga.Status = SagaStatus.Completed;
                saga.CompletedAt = Now;
                logger.LogInformation("Saga {SagaId} ({Type}) completed", saga.Id, saga.Type);
                return;
            }

            var step = plan.Steps[saga.StepIndex];
            var sagaContext = NewContext(registration.DataType, saga, step, data);
            try
            {
                if (step.Signal is not null)
                {
                    if (!await TryConsumeSignalAsync(saga, step, sagaContext, cancellationToken)) return;
                }
                else
                {
                    await step.Do!(sagaContext, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                Failed(saga, step, exception);
                break;
            }

            saga.Data = JsonSerializer.Serialize(data, registration.DataType, SagaRunner<TContext>.Json);
            saga.StepIndex++;
            saga.Attempts = 0;
            saga.Status = SagaStatus.Running;
            saga.WaitingSince = null;
            saga.LastError = null;
            saga.UpdatedAt = Now;
            await context.SaveChangesAsync(cancellationToken);
        }

        if (saga.Status == SagaStatus.Compensating) await CompensateAsync(saga, plan, registration, data, cancellationToken);
    }

    private async Task<bool> TryConsumeSignalAsync(SagaInstance saga, SagaStep step, SagaContext sagaContext, CancellationToken cancellationToken)
    {
        var signal = await context.Set<SagaSignal>()
            .Where(s => s.SagaId == saga.Id && s.Name == step.Signal && s.ConsumedAt == null)
            .OrderBy(s => s.ReceivedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (signal is null)
        {
            saga.WaitingSince ??= Now;
            var deadline = saga.WaitingSince.Value + step.Timeout;
            if (Now >= deadline) throw new SagaAbortedException($"No \"{step.Signal}\" signal within {step.Timeout}.");
            saga.Status = SagaStatus.Waiting;
            // Checked again at the deadline; a signal makes the saga due earlier (see ClaimAsync).
            saga.NextAttemptAt = deadline;
            return false;
        }

        if (step.OnSignal is not null)
        {
            using var payload = JsonDocument.Parse(signal.Payload ?? "null");
            await step.OnSignal(sagaContext, payload.RootElement.Clone(), cancellationToken);
        }
        signal.ConsumedAt = Now;
        return true;
    }

    private void Failed(SagaInstance saga, SagaStep step, Exception exception)
    {
        saga.Attempts++;
        saga.LastError = Truncate($"{step.Name}: {exception.Message}");
        int maxAttempts = step.MaxAttempts ?? _options.MaxAttempts;
        bool aborted = exception is SagaAbortedException;

        if (!aborted && saga.Attempts < maxAttempts)
        {
            saga.Status = SagaStatus.Running;
            saga.NextAttemptAt = Now + (step.Delay ?? OutboxProcessor<TContext>.Backoff(saga.Attempts));
            logger.LogWarning(exception, "Saga {SagaId} step {Step} failed (attempt {Attempt}/{Max})", saga.Id, step.Name, saga.Attempts, maxAttempts);
            return;
        }

        logger.LogWarning(exception, "Saga {SagaId} step {Step} failed; compensating", saga.Id, step.Name);
        saga.Status = SagaStatus.Compensating;
        saga.StepIndex--;               // the failed step did not complete: start with the one before
        saga.Attempts = 0;
        saga.WaitingSince = null;
        saga.NextAttemptAt = Now;
    }

    private async Task CompensateAsync(SagaInstance saga, SagaPlan plan, SagaRegistration registration, object data, CancellationToken cancellationToken)
    {
        while (saga.StepIndex >= 0)
        {
            var step = plan.Steps[saga.StepIndex];
            if (step.Compensate is not null)
            {
                try
                {
                    await step.Compensate(NewContext(registration.DataType, saga, step, data), cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    saga.Attempts++;
                    saga.LastError = Truncate($"compensate {step.Name}: {exception.Message}");
                    if (saga.Attempts >= _options.MaxCompensationAttempts)
                    {
                        saga.Status = SagaStatus.Failed;
                        logger.LogError(exception, "Saga {SagaId} could not compensate {Step}; marked Failed", saga.Id, step.Name);
                    }
                    else
                    {
                        saga.NextAttemptAt = Now + OutboxProcessor<TContext>.Backoff(saga.Attempts);
                    }
                    return;
                }
            }

            saga.Data = JsonSerializer.Serialize(data, registration.DataType, SagaRunner<TContext>.Json);
            saga.StepIndex--;
            saga.Attempts = 0;
            saga.UpdatedAt = Now;
            await context.SaveChangesAsync(cancellationToken);
        }

        saga.Status = SagaStatus.Compensated;
        saga.CompletedAt = Now;
        logger.LogInformation("Saga {SagaId} ({Type}) compensated", saga.Id, saga.Type);
    }


    private static SagaContext NewContext(Type dataType, SagaInstance saga, SagaStep step, object data)
        => (SagaContext)Activator.CreateInstance(typeof(SagaContext<>).MakeGenericType(dataType),
            saga.Id, step.Name, saga.Attempts + 1, data)!;

    private async Task<List<SagaInstance>> ClaimAsync(CancellationToken cancellationToken)
    {
        var now = Now;
        var signals = context.Set<SagaSignal>();
        IQueryable<SagaInstance> due = context.Set<SagaInstance>()
            .Where(s => (s.Status == SagaStatus.Running || s.Status == SagaStatus.Compensating || s.Status == SagaStatus.Waiting)
                        && (s.LockedUntil == null || s.LockedUntil < now)
                        && (s.NextAttemptAt <= now
                            || (s.Status == SagaStatus.Waiting && signals.Any(g => g.SagaId == s.Id && g.ConsumedAt == null))))
            .OrderBy(s => s.NextAttemptAt)
            .Take(Math.Max(1, _options.BatchSize));

        Guid lockId = Guid.NewGuid();
        DateTime lockedUntil = now.AddSeconds(_options.LockSeconds);

        if (context.Database.ProviderName == InMemoryProvider)
        {
            var rows = await due.ToListAsync(cancellationToken);
            rows.ForEach(s => { s.LockId = lockId; s.LockedUntil = lockedUntil; });
            await context.SaveChangesAsync(cancellationToken);
            return rows;
        }

        await due.ExecuteUpdateAsync(setters => setters
            .SetProperty(s => s.LockId, lockId)
            .SetProperty(s => s.LockedUntil, lockedUntil), cancellationToken);
        return await context.Set<SagaInstance>().Where(s => s.LockId == lockId).OrderBy(s => s.NextAttemptAt).ToListAsync(cancellationToken);
    }

    private async Task CleanupAsync(CancellationToken cancellationToken)
    {
        if (_options.RetentionDays <= 0 || context.Database.ProviderName == InMemoryProvider) return;
        var cutoff = Now.AddDays(-_options.RetentionDays);
        var finished = context.Set<SagaInstance>()
            .Where(s => (s.Status == SagaStatus.Completed || s.Status == SagaStatus.Compensated) && s.CompletedAt < cutoff);
        await context.Set<SagaSignal>().Where(g => finished.Any(s => s.Id == g.SagaId)).ExecuteDeleteAsync(cancellationToken);
        await finished.ExecuteDeleteAsync(cancellationToken);
    }

    private static string Truncate(string text) => text.Length <= MaxErrorLength ? text : text[..MaxErrorLength];
}

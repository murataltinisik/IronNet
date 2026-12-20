using System.Text.Json;
using IronNet.Core.Sagas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Data.Sagas;

/// <summary>Starts and signals sagas inside the caller's unit of work.</summary>
public sealed class SagaRunner<TContext>(TContext context, SagaRegistry registry, IServiceProvider services, TimeProvider? time = null) : ISagaRunner
    where TContext : DbContext
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<Guid> StartAsync<TSaga>(object data, string? correlationKey = null, CancellationToken cancellationToken = default)
        where TSaga : ISaga
    {
        ArgumentNullException.ThrowIfNull(data);
        var registration = registry.Find(typeof(TSaga));
        if (!registration.DataType.IsInstanceOfType(data))
            throw new ArgumentException($"{typeof(TSaga).Name} takes {registration.DataType.Name}, not {data.GetType().Name}.", nameof(data));

        if (correlationKey is not null && await context.Set<SagaInstance>()
                .AnyAsync(s => s.Type == registration.Name && s.CorrelationKey == correlationKey, cancellationToken))
            throw new InvalidOperationException($"A {typeof(TSaga).Name} with the key \"{correlationKey}\" already exists.");

        var now = _time.GetUtcNow().UtcDateTime;
        var saga = new SagaInstance
        {
            Id = Guid.NewGuid(),
            Type = registration.Name,
            CorrelationKey = correlationKey,
            Status = SagaStatus.Running,
            Data = JsonSerializer.Serialize(data, registration.DataType, Json),
            CreatedAt = now,
            UpdatedAt = now,
            NextAttemptAt = now
        };
        context.Add(saga);
        return saga.Id;
    }

    public Task SignalAsync(Guid sagaId, string signal, object? payload = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        context.Add(new SagaSignal
        {
            Id = Guid.NewGuid(),
            SagaId = sagaId,
            Name = signal,
            Payload = payload is null ? null : JsonSerializer.Serialize(payload, payload.GetType(), Json),
            ReceivedAt = _time.GetUtcNow().UtcDateTime
        });
        return Task.CompletedTask;
    }

    public async Task<bool> SignalAsync<TSaga>(string correlationKey, string signal, object? payload = null, CancellationToken cancellationToken = default)
        where TSaga : ISaga
    {
        string name = registry.Find(typeof(TSaga)).Name;
        var id = await context.Set<SagaInstance>()
            .Where(s => s.Type == name && s.CorrelationKey == correlationKey)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (id is null) return false;
        await SignalAsync(id.Value, signal, payload, cancellationToken);
        return true;
    }

    public async Task<SagaState?> GetAsync(Guid sagaId, CancellationToken cancellationToken = default)
    {
        var saga = await context.Set<SagaInstance>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == sagaId, cancellationToken);
        if (saga is null) return null;
        string? step = null;
        if (registry.TryFindByName(saga.Type, out var registration))
        {
            var steps = registry.Plan(registration, services).Steps;
            if (saga.StepIndex >= 0 && saga.StepIndex < steps.Count) step = steps[saga.StepIndex].Name;
        }
        return new SagaState(saga.Id, saga.Type, saga.CorrelationKey, saga.Status, step, saga.Attempts, saga.LastError,
            saga.Data, saga.CreatedAt, saga.CompletedAt);
    }
}

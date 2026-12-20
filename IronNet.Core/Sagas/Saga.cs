using System.Text.Json;

namespace IronNet.Core.Sagas;

/// <summary>
/// A business process of several steps that must either all happen or be undone: charge the card,
/// reserve stock, create the shipment. Each step has an optional compensation that undoes it. The
/// saga runs in the background (AddIronNetSagas); a failing step is retried, and when it keeps
/// failing (or calls <see cref="SagaContext.Abort"/>) the completed steps are compensated
/// in reverse order.
/// <code>
/// public sealed class OrderSaga(IPaymentGateway payments, IStockService stock) : Saga&lt;OrderSagaData&gt;
/// {
///     protected override void Define(SagaDefinition&lt;OrderSagaData&gt; saga)
///     {
///         saga.Step("reserve-stock")
///             .Do((ctx, ct) => stock.ReserveAsync(ctx.Data.OrderId, ct))
///             .Compensate((ctx, ct) => stock.ReleaseAsync(ctx.Data.OrderId, ct));
///         saga.WaitFor("paid", TimeSpan.FromMinutes(30));
///         saga.Step("ship").Do(...).Retry(10, TimeSpan.FromMinutes(1));
///     }
/// }
/// </code>
/// Steps run at least once: a crash between a step and the save of its progress runs it again.
/// Pass <see cref="SagaContext.IdempotencyKey"/> to services that accept one.
/// </summary>
/// <typeparam name="TData">The saga's state, stored as JSON after every step.</typeparam>
public abstract class Saga<TData> : ISaga where TData : class, new()
{
    /// <summary>Declares the steps. Called each time the saga runs; keep it free of side effects.</summary>
    protected abstract void Define(SagaDefinition<TData> saga);

    Type ISaga.DataType => typeof(TData);

    SagaPlan ISaga.Plan()
    {
        var definition = new SagaDefinition<TData>();
        Define(definition);
        return definition.Build();
    }
}

/// <summary>Non-generic view used by the runner.</summary>
public interface ISaga
{
    Type DataType { get; }
    SagaPlan Plan();
}

public sealed class SagaDefinition<TData> where TData : class, new()
{
    private readonly List<SagaStepBuilder<TData>> _steps = [];

    /// <summary>A step that does work and may undo it.</summary>
    public SagaStepBuilder<TData> Step(string name)
    {
        var step = new SagaStepBuilder<TData>(name);
        _steps.Add(step);
        return step;
    }

    /// <summary>
    /// Waits for <c>ISagaRunner.SignalAsync(..., signal, payload)</c>, e.g. a payment callback.
    /// When it does not come within <paramref name="timeout"/>, the saga is compensated.
    /// </summary>
    public SagaStepBuilder<TData> WaitFor(string signal, TimeSpan timeout,
        Func<SagaContext<TData>, JsonElement, CancellationToken, Task>? onSignal = null)
    {
        var step = new SagaStepBuilder<TData>(signal) { Signal = signal, Timeout = timeout, OnSignal = onSignal };
        _steps.Add(step);
        return step;
    }

    internal SagaPlan Build()
    {
        var duplicate = _steps.GroupBy(s => s.Name).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new InvalidOperationException($"Saga step \"{duplicate.Key}\" is declared twice.");
        return new SagaPlan(_steps.Select(s => s.ToStep()).ToList());
    }
}

public sealed class SagaStepBuilder<TData> where TData : class, new()
{
    internal SagaStepBuilder(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    internal string Name { get; }
    internal string? Signal { get; init; }
    internal TimeSpan Timeout { get; init; }
    internal Func<SagaContext<TData>, JsonElement, CancellationToken, Task>? OnSignal { get; init; }
    private Func<SagaContext<TData>, CancellationToken, Task>? _do;
    private Func<SagaContext<TData>, CancellationToken, Task>? _compensate;
    private int? _maxAttempts;
    private TimeSpan? _delay;

    public SagaStepBuilder<TData> Do(Func<SagaContext<TData>, CancellationToken, Task> action)
    {
        _do = action;
        return this;
    }

    /// <summary>Undoes the step when a later step fails. Runs at least once, so make it idempotent.</summary>
    public SagaStepBuilder<TData> Compensate(Func<SagaContext<TData>, CancellationToken, Task> action)
    {
        _compensate = action;
        return this;
    }

    /// <summary>Attempts before the saga is compensated, and the pause between them
    /// (default: the options' MaxAttempts with exponential backoff).</summary>
    public SagaStepBuilder<TData> Retry(int maxAttempts, TimeSpan? delay = null)
    {
        if (maxAttempts < 1) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        _maxAttempts = maxAttempts;
        _delay = delay;
        return this;
    }

    internal SagaStep ToStep()
    {
        if (Signal is null && _do is null) throw new InvalidOperationException($"Saga step \"{Name}\" has no Do(...).");
        return new SagaStep(Name, Signal, Timeout, _maxAttempts, _delay,
            _do is null ? null : (context, ct) => _do((SagaContext<TData>)context, ct),
            _compensate is null ? null : (context, ct) => _compensate((SagaContext<TData>)context, ct),
            OnSignal is null ? null : (context, payload, ct) => OnSignal((SagaContext<TData>)context, payload, ct),
            typeof(TData));
    }
}

/// <summary>The steps of one saga type, as the runner executes them.</summary>
public sealed record SagaPlan(IReadOnlyList<SagaStep> Steps);

public sealed record SagaStep(
    string Name,
    string? Signal,
    TimeSpan Timeout,
    int? MaxAttempts,
    TimeSpan? Delay,
    Func<SagaContext, CancellationToken, Task>? Do,
    Func<SagaContext, CancellationToken, Task>? Compensate,
    Func<SagaContext, JsonElement, CancellationToken, Task>? OnSignal,
    Type DataType);

/// <summary>What a step sees.</summary>
public abstract class SagaContext
{
    protected SagaContext(Guid sagaId, string step, int attempt)
    {
        SagaId = sagaId;
        StepName = step;
        Attempt = attempt;
    }

    public Guid SagaId { get; }
    public string StepName { get; }

    /// <summary>1 on the first run of the step.</summary>
    public int Attempt { get; }

    /// <summary>The same for every attempt of this step: pass it to payment and other services
    /// that accept an idempotency key, so a repeated step does not charge twice.</summary>
    public string IdempotencyKey => $"{SagaId:N}-{StepName}";

    /// <summary>Stops retrying and compensates the completed steps (a business failure such as
    /// "card declined", where trying again is useless).</summary>
    public void Abort(string reason) => throw new SagaAbortedException(reason);

    /// <summary>The data as an object, for the runner.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public abstract object DataObject { get; }
}

public sealed class SagaContext<TData> : SagaContext where TData : class, new()
{
    public SagaContext(Guid sagaId, string step, int attempt, TData data) : base(sagaId, step, attempt) => Data = data;

    /// <summary>The saga's state. Changes are saved after the step.</summary>
    public TData Data { get; }

    public override object DataObject => Data;
}

/// <summary>Thrown by <see cref="SagaContext.Abort"/>: compensate without further attempts.</summary>
public sealed class SagaAbortedException(string reason) : Exception(reason);

public enum SagaStatus
{
    Running = 0,
    Waiting = 1,
    Compensating = 2,
    Completed = 3,
    Compensated = 4,
    /// <summary>A compensation kept failing: someone has to look at it (LastError).</summary>
    Failed = 5
}

/// <summary>A saga's state as <see cref="ISagaRunner.GetAsync"/> reports it.</summary>
public sealed record SagaState(
    Guid Id,
    string Type,
    string? CorrelationKey,
    SagaStatus Status,
    string? Step,
    int Attempts,
    string? LastError,
    string Data,
    DateTime CreatedAt,
    DateTime? CompletedAt);

public interface ISagaRunner
{
    /// <summary>
    /// Starts <typeparamref name="TSaga"/> with <paramref name="data"/>. The saga is added to the
    /// DbContext and saved with the current command's transaction (outside a command, call
    /// IUnitOfWork.SaveChangesAsync), so it starts only if the command commits.
    /// <paramref name="correlationKey"/> (e.g. the order id) finds it later and refuses a second
    /// saga of the same type with the same key.
    /// </summary>
    Task<Guid> StartAsync<TSaga>(object data, string? correlationKey = null, CancellationToken cancellationToken = default)
        where TSaga : ISaga;

    /// <summary>Delivers a signal that a WaitFor step waits for. Saved like StartAsync.</summary>
    Task SignalAsync(Guid sagaId, string signal, object? payload = null, CancellationToken cancellationToken = default);

    /// <summary>Delivers a signal to the saga of <typeparamref name="TSaga"/> with the correlation key;
    /// false when there is none.</summary>
    Task<bool> SignalAsync<TSaga>(string correlationKey, string signal, object? payload = null, CancellationToken cancellationToken = default)
        where TSaga : ISaga;

    Task<SagaState?> GetAsync(Guid sagaId, CancellationToken cancellationToken = default);
}

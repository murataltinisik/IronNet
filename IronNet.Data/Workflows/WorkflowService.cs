using IronNet.Core.Events;
using IronNet.Core.Interfaces;
using IronNet.Core.Workflows;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.Data.Workflows;

/// <summary>One transition of one entity: who moved it, from where to where, and why.</summary>
public class WorkflowTransition
{
    public Guid Id { get; set; }
    public string Workflow { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string? UserId { get; set; }
    public string? ImpersonatorId { get; set; }
    public string? Comment { get; set; }
    public DateTime At { get; set; }
}

public interface IWorkflowService
{
    /// <summary>
    /// Fires the trigger as the current user, adds the history row and raises
    /// <see cref="WorkflowStateChanged"/>. Nothing is saved: the handler's
    /// SaveChanges stores the new state, the history and the event together.
    /// </summary>
    StateChange<TState, TTrigger> Fire<TEntity, TState, TTrigger>(Workflow<TEntity, TState, TTrigger> workflow, TEntity entity, TTrigger trigger, string? comment = null)
        where TEntity : class, IHasState<TState> where TState : struct, Enum where TTrigger : struct, Enum;

    /// <summary>Triggers the current user may fire on the entity now.</summary>
    IReadOnlyList<TTrigger> Available<TEntity, TState, TTrigger>(Workflow<TEntity, TState, TTrigger> workflow, TEntity entity)
        where TEntity : class, IHasState<TState> where TState : struct, Enum where TTrigger : struct, Enum;

    /// <summary>The transitions of one entity, oldest first.</summary>
    Task<IReadOnlyList<WorkflowTransition>> HistoryAsync(string workflow, object entityId, CancellationToken cancellationToken = default);
}

public sealed class WorkflowService<TContext>(TContext context, ICurrentUserService user, ILocalizationService localization, TimeProvider clock)
    : IWorkflowService where TContext : DbContext
{
    public StateChange<TState, TTrigger> Fire<TEntity, TState, TTrigger>(Workflow<TEntity, TState, TTrigger> workflow, TEntity entity, TTrigger trigger, string? comment = null)
        where TEntity : class, IHasState<TState> where TState : struct, Enum where TTrigger : struct, Enum
    {
        var change = workflow.Fire(entity, trigger, user, localization, comment, clock);
        var id = KeyOf(entity);
        context.Set<WorkflowTransition>().Add(new WorkflowTransition
        {
            Id = Guid.CreateVersion7(),
            Workflow = workflow.Name,
            EntityId = id,
            From = change.From.ToString(),
            To = change.To.ToString(),
            Trigger = change.Trigger.ToString(),
            UserId = change.UserId,
            ImpersonatorId = user.ImpersonatorId,
            Comment = change.Comment,
            At = change.At
        });
        if (entity is IHasDomainEvents && entity.GetType().GetMethod("AddDomainEvent") is { } add)
            add.Invoke(entity, [new WorkflowStateChanged(workflow.Name, id, change.From.ToString(), change.To.ToString(), change.Trigger.ToString(), change.UserId, change.Comment)]);
        return change;
    }

    public IReadOnlyList<TTrigger> Available<TEntity, TState, TTrigger>(Workflow<TEntity, TState, TTrigger> workflow, TEntity entity)
        where TEntity : class, IHasState<TState> where TState : struct, Enum where TTrigger : struct, Enum
        => workflow.Available(entity, user);

    public async Task<IReadOnlyList<WorkflowTransition>> HistoryAsync(string workflow, object entityId, CancellationToken cancellationToken = default)
    {
        var id = Convert.ToString(entityId, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        return await context.Set<WorkflowTransition>().AsNoTracking()
            .Where(t => t.Workflow == workflow && t.EntityId == id)
            .OrderBy(t => t.At).ThenBy(t => t.Id)
            .ToListAsync(cancellationToken);
    }

    // The primary key as text, from the EF model, so any key type and name works.
    private string KeyOf(object entity)
    {
        var type = context.Model.FindEntityType(entity.GetType())
            ?? throw new InvalidOperationException($"{entity.GetType().Name} is not an entity of {typeof(TContext).Name}.");
        var key = type.FindPrimaryKey() ?? throw new InvalidOperationException($"{entity.GetType().Name} has no primary key.");
        var values = key.Properties.Select(p => p.PropertyInfo?.GetValue(entity) ?? context.Entry(entity).Property(p.Name).CurrentValue);
        return string.Join("|", values.Select(v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)));
    }
}

public static class WorkflowExtensions
{
    public static ModelBuilder ApplyIronNetWorkflows(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WorkflowTransition>(b =>
        {
            b.ToTable("WorkflowTransitions");
            b.HasKey(t => t.Id);
            b.Property(t => t.Workflow).HasMaxLength(100).IsRequired();
            b.Property(t => t.EntityId).HasMaxLength(200).IsRequired();
            b.Property(t => t.From).HasMaxLength(100);
            b.Property(t => t.To).HasMaxLength(100);
            b.Property(t => t.Trigger).HasMaxLength(100);
            b.Property(t => t.UserId).HasMaxLength(200);
            b.Property(t => t.ImpersonatorId).HasMaxLength(200);
            b.Property(t => t.Comment).HasMaxLength(2000);
            b.HasIndex(t => new { t.Workflow, t.EntityId, t.At });
        });
        return modelBuilder;
    }

    /// <summary>The workflow service and every <see cref="Workflow{TEntity,TState,TTrigger}"/> of the assemblies, as singletons.</summary>
    public static IServiceCollection AddIronNetWorkflows<TContext>(this IServiceCollection services, params System.Reflection.Assembly[] assemblies)
        where TContext : DbContext
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IWorkflowService, WorkflowService<TContext>>();
        foreach (var type in assemblies.SelectMany(a => a.GetTypes()).Where(t => t is { IsAbstract: false, IsClass: true } && IsWorkflow(t)))
            services.TryAddSingleton(type);
        return services;
    }

    private static bool IsWorkflow(Type? type)
    {
        for (; type is not null; type = type.BaseType)
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Workflow<,,>)) return true;
        return false;
    }
}

using IronNet.Core.Events;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;

namespace IronNet.Core.Workflows;

/// <summary>An entity whose life is a set of states (Draft, Pending, Approved…).</summary>
public interface IHasState<TState> where TState : struct, Enum
{
    TState State { get; set; }
}

/// <summary>
/// The allowed moves of an entity between states, with who may make them.
/// Define one per entity and register it as a singleton:
/// <code>
/// public sealed class ExpenseWorkflow : Workflow&lt;Expense, ExpenseState, ExpenseAction&gt;
/// {
///     public ExpenseWorkflow()
///     {
///         Permit(ExpenseState.Draft, ExpenseAction.Submit, ExpenseState.Pending);
///         Permit(ExpenseState.Pending, ExpenseAction.Approve, ExpenseState.Approved)
///             .RequirePermission("Expenses.Approve")
///             .When((expense, user) => expense.OwnerId != user.UserId, "Exceptions.Expense.OwnApproval");
///         Permit(ExpenseState.Pending, ExpenseAction.Reject, ExpenseState.Rejected)
///             .RequirePermission("Expenses.Approve").RequireComment();
///     }
/// }
/// </code>
/// The state only changes through <see cref="Fire"/> (or IWorkflowService in
/// IronNet.Data, which also writes the history and raises an event), so a
/// request cannot jump from Draft to Approved by sending the field.
/// </summary>
public abstract class Workflow<TEntity, TState, TTrigger>
    where TEntity : class, IHasState<TState>
    where TState : struct, Enum
    where TTrigger : struct, Enum
{
    private readonly List<Transition> _transitions = [];

    /// <summary>The name in the history and in events; the class name without "Workflow" by default.</summary>
    public virtual string Name => GetType().Name.EndsWith("Workflow", StringComparison.Ordinal) && GetType().Name.Length > 8
        ? GetType().Name[..^8]
        : GetType().Name;

    public IReadOnlyList<Transition> Transitions => _transitions;

    /// <summary>Allows <paramref name="trigger"/> to move an entity from <paramref name="from"/> to <paramref name="to"/>.</summary>
    protected Transition Permit(TState from, TTrigger trigger, TState to)
    {
        if (_transitions.Any(t => t.From.Equals(from) && t.Trigger.Equals(trigger)))
            throw new InvalidOperationException($"{GetType().Name}: {from} already has a transition for {trigger}.");
        var transition = new Transition(from, trigger, to);
        _transitions.Add(transition);
        return transition;
    }

    /// <summary>The same trigger from several states (e.g. Cancel from Draft and Pending).</summary>
    protected void Permit(IEnumerable<TState> from, TTrigger trigger, TState to, Action<Transition>? configure = null)
    {
        foreach (var state in from)
        {
            var transition = Permit(state, trigger, to);
            configure?.Invoke(transition);
        }
    }

    /// <summary>Triggers <paramref name="user"/> may fire on <paramref name="entity"/> now (for the buttons of a UI).</summary>
    public IReadOnlyList<TTrigger> Available(TEntity entity, ICurrentUserService user)
        => _transitions.Where(t => t.From.Equals(entity.State) && t.Allows(user) && t.Fails(entity, user) is null)
            .Select(t => t.Trigger).ToList();

    public bool CanFire(TEntity entity, TTrigger trigger, ICurrentUserService user)
        => Find(entity.State, trigger) is { } t && t.Allows(user) && t.Fails(entity, user) is null;

    /// <summary>
    /// Moves the entity or throws: 409 when the trigger is not possible in the
    /// current state (someone else moved it), 403 without the permission, 400
    /// when a rule fails or a required comment is missing.
    /// </summary>
    public StateChange<TState, TTrigger> Fire(TEntity entity, TTrigger trigger, ICurrentUserService user, ILocalizationService localization,
        string? comment = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var from = entity.State;
        var transition = Find(from, trigger)
            ?? throw new InvalidTransitionException(localization.Translate("Exceptions.Workflow.InvalidTransition", (object)trigger.ToString(), from.ToString()));
        if (!transition.Allows(user))
            throw new ForbiddenException(localization.Translate("Exceptions.Workflow.NotPermitted"));
        if (transition.Fails(entity, user) is { } failedKey)
            throw new WorkflowRuleException(localization.Translate(failedKey));
        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (transition.CommentRequired && comment is null)
            throw new WorkflowRuleException(localization.Translate("Exceptions.Workflow.CommentRequired"));

        entity.State = transition.To;
        return new StateChange<TState, TTrigger>(from, transition.To, trigger, user.UserId, comment, (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime);
    }

    private Transition? Find(TState from, TTrigger trigger)
        => _transitions.FirstOrDefault(t => t.From.Equals(from) && t.Trigger.Equals(trigger));

    public sealed class Transition(TState from, TTrigger trigger, TState to)
    {
        private readonly List<string> _permissions = [];
        private readonly List<string> _roles = [];
        private readonly List<(Func<TEntity, ICurrentUserService, bool> Rule, string MessageKey)> _rules = [];

        public TState From { get; } = from;
        public TTrigger Trigger { get; } = trigger;
        public TState To { get; } = to;
        public bool CommentRequired { get; private set; }
        public IReadOnlyList<string> Permissions => _permissions;
        public IReadOnlyList<string> Roles => _roles;

        /// <summary>The user needs one of these permissions.</summary>
        public Transition RequirePermission(params string[] permissions) { _permissions.AddRange(permissions); return this; }

        /// <summary>The user needs one of these roles.</summary>
        public Transition RequireRole(params string[] roles) { _roles.AddRange(roles); return this; }

        /// <summary>A rule on the entity and user; when it fails, the text of <paramref name="messageKey"/> is the error.</summary>
        public Transition When(Func<TEntity, ICurrentUserService, bool> rule, string messageKey) { _rules.Add((rule, messageKey)); return this; }

        /// <summary>The user must say why (rejections, cancellations).</summary>
        public Transition RequireComment() { CommentRequired = true; return this; }

        internal bool Allows(ICurrentUserService user)
            => (_permissions.Count == 0 || _permissions.Any(user.HasPermission))
               && (_roles.Count == 0 || _roles.Any(user.IsInRole));

        internal string? Fails(TEntity entity, ICurrentUserService user)
            => _rules.FirstOrDefault(r => !r.Rule(entity, user)).MessageKey;
    }
}

public sealed record StateChange<TState, TTrigger>(TState From, TState To, TTrigger Trigger, string? UserId, string? Comment, DateTime At)
    where TState : struct, Enum where TTrigger : struct, Enum;

/// <summary>Raised on the entity (when it collects domain events) after every transition.</summary>
public sealed record WorkflowStateChanged(string Workflow, string EntityId, string From, string To, string Trigger, string? UserId, string? Comment) : IDomainEvent;

/// <summary>The trigger is not possible in the entity's current state. 409: it was probably moved meanwhile.</summary>
public class InvalidTransitionException(string message) : SafeException(message)
{
    public override int StatusCode => 409;
}

/// <summary>A workflow rule failed or a required comment is missing. 400.</summary>
public class WorkflowRuleException(string message) : SafeException(message);

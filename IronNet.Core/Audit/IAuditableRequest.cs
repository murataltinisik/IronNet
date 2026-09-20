namespace IronNet.Core.Interfaces;

/// <summary>
/// Implemented by commands that want to record an entity's state before
/// and after being modified. The handler is responsible for populating
/// both properties — typically by fetching the entity before mutating
/// it, and capturing its state again afterward — since AuditBehavior has
/// no way to know which entity/repository a given command touches.
/// </summary>
public interface IAuditableRequest
{
    /// <summary>
    /// The entity's state immediately before this command modified it.
    /// Set by the handler; read by AuditBehavior after the handler
    /// completes. Left null for creation commands, where no "before"
    /// state exists.
    /// </summary>
    object? PreviousState { get; set; }

    /// <summary>
    /// The entity's state immediately after this command modified it.
    /// Set by the handler; read by AuditBehavior after the handler
    /// completes. Populated for all actions, including creation.
    /// </summary>
    object? CurrentState { get; set; }
}
namespace IronNet.Core.Interfaces;

/// <summary>
/// Implemented by commands that want to record the entity's state before
/// it was modified (e.g. for Update/Delete operations). The handler is
/// responsible for populating PreviousState — typically by fetching the
/// entity before mutating it — since AuditBehavior has no way to know
/// which entity/repository a given command touches.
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
}
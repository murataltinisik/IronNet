namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a MediatR request as audit-worthy, instructing AuditBehavior
/// to record its execution once it completes successfully.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class AuditLogAttribute : Attribute
{
    /// <summary>
    /// A short description of the action performed (e.g. "Created",
    /// "Approved", "Refunded"), recorded as-is in the audit entry.
    /// </summary>
    public string Action { get; }

    public AuditLogAttribute(string action)
    {
        Action = action;
    }
}
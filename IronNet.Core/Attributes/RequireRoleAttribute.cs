namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a MediatR request as requiring the current user to belong to
/// at least one of the specified roles. Checked by AuthorizationBehavior
/// against the roles present in the user's authenticated claims. Has no
/// effect on requests marked with <see cref="AllowAnonymousRequestAttribute"/>,
/// which bypass authorization checks entirely.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class RequireRoleAttribute : Attribute
{
    /// <summary>
    /// The roles allowed to execute this request. The user must have
    /// at least one of these roles — not all of them.
    /// </summary>
    public string[] Roles { get; }

    public RequireRoleAttribute(params string[] roles)
    {
        Roles = roles;
    }
}
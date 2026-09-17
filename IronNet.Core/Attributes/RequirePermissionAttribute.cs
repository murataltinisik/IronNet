namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a MediatR request as requiring the current user to hold at
/// least one of the specified fine-grained permissions (e.g.
/// "categories.create"), as opposed to a coarse-grained role. Checked
/// by AuthorizationBehavior against the permission claims present in
/// the user's authenticated identity.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class RequirePermissionAttribute : Attribute
{
    /// <summary>
    /// The permissions allowed to execute this request. The user must
    /// have at least one of these permissions — not all of them.
    /// </summary>
    public string[] Permissions { get; }

    public RequirePermissionAttribute(params string[] permissions)
    {
        Permissions = permissions;
    }
}
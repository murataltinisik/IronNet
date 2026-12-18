namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a MediatR request as accessible via a server-to-server API key.
/// Intended for integrations (partner services, batch jobs) that call
/// this API directly rather than on behalf of an interactively logged-in
/// user, and therefore can't supply a JWT.
/// <para>
/// The framework does not know how keys are stored, so the application
/// verifies the key in its own pipeline behavior (registered before
/// AuthorizationBehavior) and, on success, calls
/// <see cref="Interfaces.IApiKeyContext.MarkAuthenticated"/>.
/// AuthorizationBehavior lets the request through only when that happened;
/// otherwise the normal JWT/role/permission checks apply. Forgetting to
/// register the verifying behavior therefore closes the endpoint instead
/// of leaving it open to everyone.
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class AllowApiKeyAttribute : Attribute {}

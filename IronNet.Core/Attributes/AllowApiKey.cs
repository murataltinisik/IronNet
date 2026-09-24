namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a MediatR request as accessible via a server-to-server API key,
/// checked by ApiKeyMiddleware against the configured API key header.
/// Intended for integrations (partner services, batch jobs) that call
/// this API directly rather than on behalf of an interactively logged-in
/// user, and therefore can't supply a JWT.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class AllowApiKeyAttribute : Attribute {}